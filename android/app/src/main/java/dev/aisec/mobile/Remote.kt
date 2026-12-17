package dev.aisec.mobile

import android.content.Context
import androidx.compose.ui.unit.IntSize
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.webrtc.DataChannel
import org.webrtc.DefaultVideoDecoderFactory
import org.webrtc.EglBase
import org.webrtc.MediaStreamTrack
import org.webrtc.RtpTransceiver
import org.webrtc.VideoTrack
import org.webrtc.IceCandidate
import org.webrtc.MediaConstraints
import org.webrtc.MediaStream
import org.webrtc.PeerConnection
import org.webrtc.PeerConnectionFactory
import org.webrtc.RtpReceiver
import org.webrtc.SdpObserver
import org.webrtc.SessionDescription
import java.io.IOException
import java.net.URI
import java.nio.ByteBuffer
import java.security.GeneralSecurityException
import java.security.SecureRandom
import javax.net.ssl.HttpsURLConnection
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

internal sealed interface Link {
    data object Connecting : Link
    data class Reconnecting(val attempt: Int, val max: Int, val reason: String) : Link
    data object Connected : Link
    data class Closed(val reason: String, val canRetry: Boolean) : Link
}

internal data class RemoteDisplay(val index: Int, val name: String, val width: Int, val height: Int)

private sealed interface Outcome {
    data class Retry(val reason: String) : Outcome
    data class Stop(val reason: String, val canRetry: Boolean = true) : Outcome
}

internal object WebRtc {
    @Volatile private var factory: PeerConnectionFactory? = null
    val egl: EglBase by lazy { EglBase.create() }

    @Synchronized
    fun factory(context: Context): PeerConnectionFactory = factory ?: run {
        PeerConnectionFactory.initialize(
            PeerConnectionFactory.InitializationOptions.builder(context.applicationContext).createInitializationOptions())
        PeerConnectionFactory.builder()
            .setVideoDecoderFactory(DefaultVideoDecoderFactory(egl.eglBaseContext))
            .createPeerConnectionFactory().also { factory = it }
    }
}

internal object Sessions {
    val current = MutableStateFlow<RemoteSession?>(null)

    fun open(context: Context, computer: Computer, retries: Int) {
        current.value?.close()
        current.value = RemoteSession(context.applicationContext, computer, retries).also { it.start() }
    }

    fun dismiss() {
        current.value?.close()
        current.value = null
    }
}

internal class RemoteSession(private val context: Context, val computer: Computer, private val maxRetries: Int) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val service = URI(SERVICE)
    private var peer: PeerConnection? = null
    private var channel: DataChannel? = null
    private var ended: CompletableDeferred<Outcome>? = null
    @Volatile private var userClosed = false

    val link = MutableStateFlow<Link>(Link.Connecting)
    val video = MutableStateFlow<VideoTrack?>(null)
    val videoSize = MutableStateFlow<IntSize?>(null)
    val displays = MutableStateFlow<List<RemoteDisplay>>(emptyList())
    val display = MutableStateFlow(0)
    val latency = MutableStateFlow<Long?>(null)
    val locked = MutableStateFlow(false)

    fun start() {
        SessionLog.add(context, computer.name, "Bağlantı başlatıldı")
        scope.launch { run() }
    }

    fun retry() {
        if (link.value is Link.Closed) { userClosed = false; scope.launch { run() } }
    }

    private suspend fun run() {
        var attempt = 0
        while (!userClosed) {
            link.value = if (attempt == 0) Link.Connecting
                         else Link.Reconnecting(attempt, maxRetries, (link.value as? Link.Reconnecting)?.reason ?: "")
            var requestSent = false
            val outcome = try { connectOnce { requestSent = true } }
                catch (_: IOException) { Outcome.Retry("İnternet bağlantısı yok veya servise ulaşılamıyor.") }
                catch (_: GeneralSecurityException) { Outcome.Stop("Telefon anahtarı kullanılamadı.") }
            closePeer()
            if (userClosed) return
            when (outcome) {
                is Outcome.Stop -> {
                    SessionLog.add(context, computer.name, "Oturum bitti: ${outcome.reason}")
                    link.value = Link.Closed(outcome.reason, outcome.canRetry)
                    return
                }
                is Outcome.Retry -> {
                    if (requestSent || attempt >= maxRetries) {
                        SessionLog.add(context, computer.name, "Bağlanılamadı: ${outcome.reason}")
                        link.value = Link.Closed(outcome.reason, canRetry = true)
                        return
                    }
                    attempt++
                    link.value = Link.Reconnecting(attempt, maxRetries, outcome.reason)
                    delay(1500L * attempt)
                }
            }
        }
    }

    private suspend fun connectOnce(onRequestSent: () -> Unit): Outcome {
        val key = unb64(computer.key ?: return Outcome.Stop("Bu kayıt eşleştirilmemiş.", false))
        val done = CompletableDeferred<Outcome>().also { ended = it }
        val gathered = CompletableDeferred<Unit>()
        val opened = CompletableDeferred<Unit>()
        val config = PeerConnection.RTCConfiguration(STUN.map { PeerConnection.IceServer.builder(it).createIceServer() }).apply {
            sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN
        }
        val connection = WebRtc.factory(context).createPeerConnection(config, object : PeerConnectionObserver() {
            override fun onTrack(transceiver: RtpTransceiver) {
                (transceiver.receiver.track() as? VideoTrack)?.let { video.value = it }
            }
            override fun onIceGatheringChange(state: PeerConnection.IceGatheringState) {
                if (state == PeerConnection.IceGatheringState.COMPLETE) gathered.complete(Unit)
            }
            override fun onConnectionChange(state: PeerConnection.PeerConnectionState) {
                when (state) {
                    PeerConnection.PeerConnectionState.FAILED -> done.complete(Outcome.Retry("Bağlantı koptu."))
                    PeerConnection.PeerConnectionState.DISCONNECTED -> scope.launch {
                        delay(6000)
                        if (peer?.connectionState() == PeerConnection.PeerConnectionState.DISCONNECTED)
                            done.complete(Outcome.Retry("Bağlantı koptu."))
                    }
                    else -> {}
                }
            }
        }) ?: throw IOException("WebRTC başlatılamadı")
        peer = connection
        connection.addTransceiver(MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO,
            RtpTransceiver.RtpTransceiverInit(RtpTransceiver.RtpTransceiverDirection.RECV_ONLY))
        val data = connection.createDataChannel("control", DataChannel.Init().apply { ordered = true })
        channel = data
        data.registerObserver(object : DataChannel.Observer {
            override fun onBufferedAmountChange(previous: Long) {}
            override fun onStateChange() {
                when (data.state()) {
                    DataChannel.State.OPEN -> opened.complete(Unit)
                    DataChannel.State.CLOSED -> done.complete(Outcome.Retry("Bağlantı koptu."))
                    else -> {}
                }
            }
            override fun onMessage(buffer: DataChannel.Buffer) {
                val bytes = ByteArray(buffer.data.remaining()).also { buffer.data.get(it) }
                if (!buffer.binary) onText(String(bytes, Charsets.UTF_8), done)
            }
        })

        connection.setLocal(connection.offer())
        withTimeoutOrNull(12000) { gathered.await() }
        val offer = connection.localDescription?.description ?: throw IOException("Teklif oluşturulamadı")

        val session = ByteArray(16).also { SecureRandom().nextBytes(it) }.let(::hexOf)
        val request = withContext(Dispatchers.IO) {
            seal(computer.alias, "AISEC-SESSION-1", JSONObject()
                .put("type", "connect").put("phone", phoneFingerprint(computer.alias)).put("computer", computer.id)
                .put("session", session).put("time", System.currentTimeMillis() / 1000).put("offer", offer))
        }
        onRequestSent()
        withContext(Dispatchers.IO) { ringBell(service, bellRoom(computer.id), request) }

        var reply: JSONObject? = null
        for (i in 0 until 35) {
            delay(1000)
            val text = try { withContext(Dispatchers.IO) { readSlot(service, session, "accept") } } catch (_: IOException) { null }
            if (text != null) {
                reply = openSealed(text, "AISEC-ANSWER-1", key)
                    ?: return Outcome.Stop("Bilgisayarın yanıtı doğrulanamadı.", false)
                break
            }
        }
        if (reply == null) return Outcome.Retry("Windows’ta Genel bakış ekranından uzaktan erişimi açın. Telefonlar listesinde bu cihaz yoksa yeni davetle eşleştirin.")
        if (reply.optString("session") != session || reply.optString("phone") != phoneFingerprint(computer.alias) ||
            reply.optString("computer") != computer.id) return Outcome.Stop("Bilgisayarın yanıtı bu isteğe ait değil.", false)
        when (reply.optString("type")) {
            "busy" -> return Outcome.Stop("Bilgisayarda başka bir uzak oturum açık.")
            "denied" -> return Outcome.Stop("Uzaktan erişim bilgisayarda kapalı. Windows uygulamasının Ayarlar sekmesinden açın.")
            "answer" -> {}
            else -> return Outcome.Retry("Bilgisayar bağlantıyı başlatamadı.")
        }
        connection.setRemote(SessionDescription(SessionDescription.Type.ANSWER, reply.getString("answer")))
        if (withTimeoutOrNull(25_000) { opened.await() } == null)
            return Outcome.Retry("Doğrudan bağlantı kurulamadı. Ağınız bu tür bağlantıları engelliyor olabilir.")

        link.value = Link.Connected
        SessionLog.add(context, computer.name, "Bağlandı")
        val pings = scope.launch {
            while (true) {
                send(JSONObject().put("t", "ping").put("id", android.os.SystemClock.elapsedRealtime()))
                delay(2000)
            }
        }
        return try { done.await() } finally { pings.cancel() }
    }

    private fun onText(text: String, done: CompletableDeferred<Outcome>) {
        val m = try { JSONObject(text) } catch (_: JSONException) { return }
        when (m.optString("t")) {
            "hello" -> {
                val list = m.optJSONArray("displays") ?: JSONArray()
                displays.value = (0 until list.length()).mapNotNull { list.optJSONObject(it) }.map {
                    RemoteDisplay(it.optInt("i"), it.optString("name"), it.optInt("w"), it.optInt("h"))
                }
                display.value = m.optInt("display")
            }
            "pong" -> if (m.has("id")) latency.value = (android.os.SystemClock.elapsedRealtime() - m.getLong("id")).coerceAtLeast(0L)
            "state" -> locked.value = m.optBoolean("locked")
            "bye" -> done.complete(Outcome.Stop(m.optString("reason").ifBlank { "Bilgisayar bağlantıyı kesti." }))
        }
    }

    fun send(message: JSONObject) {
        val data = channel ?: return
        if (data.state() != DataChannel.State.OPEN) return
        data.send(DataChannel.Buffer(ByteBuffer.wrap(message.toString().toByteArray(Charsets.UTF_8)), false))
    }

    fun move(x: Float, y: Float) = send(JSONObject().put("t", "move").put("x", x.toDouble()).put("y", y.toDouble()))
    fun click(x: Float, y: Float, button: Int = 0, count: Int = 1) =
        send(JSONObject().put("t", "click").put("x", x.toDouble()).put("y", y.toDouble()).put("b", button).put("n", count))
    fun button(button: Int, down: Boolean) = send(JSONObject().put("t", "button").put("b", button).put("down", down))
    fun scroll(dy: Int, dx: Int = 0) = send(JSONObject().put("t", "scroll").put("dy", dy).put("dx", dx))
    fun type(text: String) = send(JSONObject().put("t", "text").put("s", text))
    fun key(name: String, modifiers: Collection<String> = emptyList()) =
        send(JSONObject().put("t", "key").put("k", name).put("mods", JSONArray(modifiers)))
    fun command(name: String) = send(JSONObject().put("t", name))
    fun quality(width: Int, quality: Int) = send(JSONObject().put("t", "quality").put("w", width).put("q", quality))
    fun selectDisplay(index: Int) = send(JSONObject().put("t", "display").put("i", index))

    fun close() {
        if (userClosed) return
        userClosed = true
        send(JSONObject().put("t", "bye"))
        SessionLog.add(context, computer.name, "Bağlantı telefondan kesildi")
        ended?.complete(Outcome.Stop("Bağlantı kesildi.", true))
        scope.cancel()
        closePeer()
    }

    private var attachedTrack: VideoTrack? = null
    private var attachedSink: org.webrtc.VideoSink? = null

    fun showVideo(track: VideoTrack, sink: org.webrtc.VideoSink) {
        if (attachedTrack === track && attachedSink === sink) return
        if (userClosed || track !== video.value) return
        attachedSink?.let(::hideVideo)
        track.addSink(sink)
        attachedSink = sink
        attachedTrack = track
    }

    fun hideVideo(sink: org.webrtc.VideoSink) {
        if (sink !== attachedSink) return
        attachedTrack?.removeSink(sink)
        attachedSink = null
        attachedTrack = null
    }

    private fun closePeer() {
        attachedSink?.let(::hideVideo)
        channel?.let { it.unregisterObserver(); it.close(); it.dispose() }
        channel = null
        peer?.let { it.close(); it.dispose() }
        peer = null
        video.value = null
        videoSize.value = null
    }

    private companion object {
        val STUN = listOf("stun:stun.l.google.com:19302", "stun:stun.cloudflare.com:3478")
    }
}

private suspend fun PeerConnection.offer(): SessionDescription = suspendCancellableCoroutine { result ->
    createOffer(object : SdpObserver {
        override fun onCreateSuccess(description: SessionDescription) = result.resume(description)
        override fun onCreateFailure(error: String?) = result.resumeWithException(IOException(error))
        override fun onSetSuccess() {}
        override fun onSetFailure(error: String?) {}
    }, MediaConstraints())
}

private suspend fun PeerConnection.setLocal(description: SessionDescription) = suspendCancellableCoroutine { result ->
    setLocalDescription(SetObserver(result), description)
}

private suspend fun PeerConnection.setRemote(description: SessionDescription) = suspendCancellableCoroutine { result ->
    setRemoteDescription(SetObserver(result), description)
}

private class SetObserver(private val result: kotlinx.coroutines.CancellableContinuation<Unit>) : SdpObserver {
    override fun onSetSuccess() = result.resume(Unit)
    override fun onSetFailure(error: String?) = result.resumeWithException(IOException(error))
    override fun onCreateSuccess(description: SessionDescription) {}
    override fun onCreateFailure(error: String?) {}
}

private open class PeerConnectionObserver : PeerConnection.Observer {
    override fun onSignalingChange(state: PeerConnection.SignalingState) {}
    override fun onIceConnectionChange(state: PeerConnection.IceConnectionState) {}
    override fun onIceConnectionReceivingChange(receiving: Boolean) {}
    override fun onIceGatheringChange(state: PeerConnection.IceGatheringState) {}
    override fun onIceCandidate(candidate: IceCandidate) {}
    override fun onIceCandidatesRemoved(candidates: Array<out IceCandidate>) {}
    override fun onAddStream(stream: MediaStream) {}
    override fun onRemoveStream(stream: MediaStream) {}
    override fun onDataChannel(channel: DataChannel) {}
    override fun onRenegotiationNeeded() {}
    override fun onAddTrack(receiver: RtpReceiver, streams: Array<out MediaStream>) {}
}

internal fun lastSeen(computer: Computer): Long? = try {
    val connection = URI(SERVICE).resolve("/v1/bell/${bellRoom(computer.id)}/seen").toURL().openConnection() as HttpsURLConnection
    try {
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 8000
        connection.readTimeout = 8000
        if (connection.responseCode == 200) connection.inputStream.use { it.readLimited(32) }?.trim()?.toLongOrNull() else null
    } finally { connection.disconnect() }
} catch (_: IOException) { null }

internal fun sendRevoke(computer: Computer) {
    val message = seal(computer.alias, "AISEC-SESSION-1", JSONObject()
        .put("type", "revoke").put("phone", phoneFingerprint(computer.alias)).put("computer", computer.id)
        .put("session", hexOf(ByteArray(16).also { SecureRandom().nextBytes(it) }))
        .put("time", System.currentTimeMillis() / 1000))
    ringBell(URI(SERVICE), bellRoom(computer.id), message)
}
