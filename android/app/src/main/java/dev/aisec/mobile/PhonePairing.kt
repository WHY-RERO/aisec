package dev.aisec.mobile

import android.os.Build
import android.os.SystemClock
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.sp
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning
import java.io.IOException
import java.net.URI
import java.nio.ByteBuffer
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.Signature
import java.security.spec.X509EncodedKeySpec
import java.util.Locale

private const val approvalTimeoutMs = 150_000L
private const val pollMs = 2_000L
private val p256Header = "3059301306072A8648CE3D020106082A8648CE3D030107034200"
    .chunked(2).map { it.toInt(16).toByte() }.toByteArray()

private fun encode(bytes: ByteArray) = b64(bytes)
private fun decode(text: String) = unb64(text)
private fun hex(bytes: ByteArray) = hexOf(bytes)

private class PendingPairing(val code: String, val fingerprint: String, val response: String, val alias: String)

@Synchronized
private fun signInvitation(code: String, name: String, alias: String): PendingPairing {
    val entry = phoneKey(alias, create = true)
    val publicKey = entry.certificate.publicKey.encoded
    val fields = encode(name.toByteArray()) + "." + encode(publicKey)
    val signature = Signature.getInstance("SHA256withECDSA").run {
        initSign(entry.privateKey)
        update(("AISEC-PAIR-1." + code + "." + fields).toByteArray(Charsets.US_ASCII))
        sign()
    }
    val fingerprint = hex(MessageDigest.getInstance("SHA-256").digest(publicKey))
    return PendingPairing(code, fingerprint, fields + "." + encode(signature), alias)
}

private fun verifyAcceptance(pending: PendingPairing, acceptance: String): Computer? {
    val parts = acceptance.trim().split('.')
    if (parts.size != 3 || acceptance.length > 1024) return null
    return try {
        val name = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(decode(parts[0]))).toString()
        if (name.length !in 1..60 || name.isBlank() ||
            name.any { Character.isISOControl(it) || Character.getType(it) == Character.FORMAT.toInt() }) return null
        val key = decode(parts[1])
        if (key.size != 91 || !key.copyOf(p256Header.size).contentEquals(p256Header)) return null
        val publicKey = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(key))
        val valid = Signature.getInstance("SHA256withECDSA").run {
            initVerify(publicKey)
            update("AISEC-ACCEPT-1.${pending.code}.${pending.fingerprint}.${parts[0]}.${parts[1]}"
                .toByteArray(Charsets.US_ASCII))
            verify(decode(parts[2]))
        }
        if (!valid) return null
        Computer(hex(MessageDigest.getInstance("SHA-256").digest(key)), name, favorite = false,
            key = encode(key), pairedAt = System.currentTimeMillis(), alias = pending.alias)
    } catch (_: GeneralSecurityException) { null }
    catch (_: IllegalArgumentException) { null }
    catch (_: java.nio.charset.CharacterCodingException) { null }
}

private sealed interface Step {
    data object Form : Step
    data object Sending : Step
    data class Waiting(val fingerprint: String, val retrying: Boolean) : Step
    data class Done(val computer: Computer) : Step
    data class Failed(val message: String) : Step
}

internal fun pairingCode(link: String?): String? {
    val text = link?.trim() ?: return null
    if (!text.startsWith(PAIRING_LINK)) return null
    return text.removePrefix(PAIRING_LINK).takeIf { it.matches(Regex("[0-9A-F]{32}")) }
}

@Composable
internal fun PhonePairing(initialCode: String?, onPaired: (Computer) -> Unit, onClose: () -> Unit) {
    val context = LocalContext.current
    var code by remember { mutableStateOf(initialCode ?: "") }
    var scanError by remember { mutableStateOf("") }
    var name by remember { mutableStateOf(Build.MODEL.take(60)) }
    var step by remember { mutableStateOf<Step>(Step.Form) }
    var job by remember { mutableStateOf<Job?>(null) }
    val scope = rememberCoroutineScope()
    val paired by rememberUpdatedState(onPaired)

    fun start() {
        val service = URI(SERVICE)
        step = Step.Sending
        job = scope.launch {
            val alias = "aisec-grant-" + java.util.UUID.randomUUID()
            var saved = false
            try {
                val pending = withContext(Dispatchers.IO) { signInvitation(code, name.trim(), alias) }
                withContext(Dispatchers.IO) { writeSlot(service, code, "response", pending.response) }
                val shown = pending.fingerprint.take(16)
                step = Step.Waiting(shown, retrying = false)
                val deadline = SystemClock.elapsedRealtime() + approvalTimeoutMs
                var acceptance: String? = null
                while (acceptance == null) {
                    if (SystemClock.elapsedRealtime() > deadline) {
                        step = Step.Failed("Windows onayı zamanında gelmedi. Bilgisayarda yeni kod oluşturun.")
                        return@launch
                    }
                    delay(pollMs)
                    acceptance = try {
                        withContext(Dispatchers.IO) { readSlot(service, code, "accept") }
                            .also { step = Step.Waiting(shown, retrying = false) }
                    } catch (_: IOException) {
                        step = Step.Waiting(shown, retrying = true)
                        null
                    }
                }
                val signed = checkNotNull(acceptance)
                val computer = withContext(Dispatchers.Default) { verifyAcceptance(pending, signed) }
                if (computer == null) step = Step.Failed("Windows yanıtı doğrulanamadı. Eşleştirme kaydedilmedi.")
                else { paired(computer); saved = true; step = Step.Done(computer) }
            } catch (_: GeneralSecurityException) { step = Step.Failed("Telefon anahtarı kullanılamadı.") }
            catch (_: IOException) { step = Step.Failed("Yanıt gönderilemedi. Kodu, süreyi ve internet bağlantısını kontrol edin.") }
            finally { if (!saved) runCatching { forgetPairKey(alias) } }
        }
    }

    fun scan() {
        scanError = ""
        val options = GmsBarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build()
        GmsBarcodeScanning.getClient(context, options).startScan()
            .addOnSuccessListener { barcode ->
                val scanned = pairingCode(barcode.rawValue)
                if (scanned == null) scanError = "Bu bir AISEC eşleştirme kodu değil."
                else if (name.isNotBlank()) { code = scanned; start() }
                else code = scanned
            }
            .addOnFailureListener { scanError = "QR tarayıcı açılamadı. Kodu elle girebilirsiniz." }
    }

    LaunchedEffect(initialCode) {
        if (initialCode != null && step == Step.Form && name.isNotBlank()) { code = initialCode; start() }
    }

    fun cancel() {
        job?.cancel()
        job = null
        step = Step.Form
    }

    GlassCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconBadge(Icons.Default.AddToQueue, Brand.Cyan, 40.dp)
            Text("Bilgisayar ekle", Modifier.padding(start = 12.dp).weight(1f), style = MaterialTheme.typography.titleLarge)
        }
        Spacer(Modifier.height(14.dp))
        val status = Modifier.semantics { liveRegion = LiveRegionMode.Polite }
        AnimatedContent(step, label = "step", transitionSpec = {
            (fadeIn(tween(300)) + scaleIn(tween(300), initialScale = 0.96f)).togetherWith(fadeOut(tween(150)))
        }, contentKey = { it::class }) { current ->
            Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                when (current) {
                    Step.Form -> {
                        Text("Windows uygulamasında “Eşleştirme kodu oluştur” düğmesine basın ve ekrandaki QR kodu tarayın.",
                            style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        GradientButton("QR kodu tara", ::scan, Modifier.fillMaxWidth(), icon = Icons.Default.QrCodeScanner, shimmer = true)
                        if (scanError.isNotEmpty()) Text(scanError, color = MaterialTheme.colorScheme.error)
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            HorizontalDivider(Modifier.weight(1f))
                            Text("ya da kodu elle girin", Modifier.padding(horizontal = 10.dp), style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant)
                            HorizontalDivider(Modifier.weight(1f))
                        }
                        OutlinedTextField(code, { code = it.trim().uppercase(Locale.ROOT).filter { c -> c.isLetterOrDigit() }.take(32) },
                            singleLine = true, label = { Text("Windows eşleştirme kodu") }, shape = RoundedCornerShape(16.dp),
                            textStyle = LocalTextStyle.current.copy(fontFamily = FontFamily.Monospace),
                            supportingText = { Text("${code.length}/32 karakter") }, modifier = Modifier.fillMaxWidth())
                        OutlinedTextField(name, { name = it.take(60) }, singleLine = true, shape = RoundedCornerShape(16.dp),
                            label = { Text("Bu telefonun adı") },
                            supportingText = { Text("Bilgisayarda bu ad görünür.") }, modifier = Modifier.fillMaxWidth())
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                            GradientButton("Eşleştir", ::start, Modifier.weight(1f),
                                enabled = code.matches(Regex("[0-9A-F]{32}")) && name.isNotBlank())
                            TextButton(onClick = onClose) { Text("Vazgeç") }
                        }
                    }
                    Step.Sending -> Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        StatusOrb(Brand.Cyan, active = true, size = 120.dp)
                        Text("Yanıt imzalanıp gönderiliyor…", status, style = MaterialTheme.typography.titleMedium)
                    }
                    is Step.Waiting -> Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        StatusOrb(if (current.retrying) Brand.Warning else Brand.Cyan, active = true, size = 120.dp)
                        Text(if (current.retrying) "Bağlantı kesildi. Yeniden deneniyor…" else "Windows'ta onay bekleniyor…", status,
                            style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center)
                        FingerprintPanel("Telefon kimliği", current.fingerprint)
                        Text("Onaylamadan önce bilgisayarda gösterilen kimliğin bununla aynı olduğunu kontrol edin.",
                            style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
                        OutlinedButton(onClick = ::cancel, shape = RoundedCornerShape(16.dp)) { Text("İptal") }
                    }
                    is Step.Done -> Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        val pop = remember { Animatable(0.4f) }
                        LaunchedEffect(Unit) { pop.animateTo(1f, spring(dampingRatio = 0.45f, stiffness = 300f)) }
                        Box(Modifier.size(84.dp).graphicsLayer { scaleX = pop.value; scaleY = pop.value }
                            .clip(CircleShape).background(Brush.linearGradient(listOf(Brand.Online, Brand.Cyan))),
                            contentAlignment = Alignment.Center) {
                            Icon(Icons.Default.Check, null, tint = Color.White, modifier = Modifier.size(48.dp))
                        }
                        Text("${current.computer.name} eşleştirildi.", status, style = MaterialTheme.typography.titleLarge, textAlign = TextAlign.Center)
                        FingerprintPanel("Bilgisayar kimliği", current.computer.id.take(16))
                        Text("Bu değer Windows'taki “Bu bilgisayarın kimliği” ile aynı olmalı. Farklıysa kaydı silin.",
                            style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
                        GradientButton("Tamam", onClose, Modifier.fillMaxWidth(), icon = Icons.Default.Done)
                    }
                    is Step.Failed -> Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        IconBadge(Icons.Default.ErrorOutline, Brand.Danger, 64.dp)
                        Text(current.message, status, color = MaterialTheme.colorScheme.error, textAlign = TextAlign.Center)
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                            GradientButton("Yeniden dene", { code = ""; step = Step.Form }, icon = Icons.Default.Refresh)
                            TextButton(onClick = onClose) { Text("Kapat") }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun FingerprintPanel(title: String, fingerprint: String) {
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(Brand.Cyan.copy(alpha = 0.1f))
        .border(1.dp, Brand.Cyan.copy(alpha = 0.35f), RoundedCornerShape(16.dp)).padding(14.dp),
        horizontalAlignment = Alignment.CenterHorizontally) {
        Overline(title)
        Text(groups(fingerprint), Modifier.padding(top = 6.dp), fontFamily = FontFamily.Monospace, fontSize = 22.sp,
            fontWeight = FontWeight.SemiBold, letterSpacing = 1.sp)
    }
}
