package dev.aisec.mobile

import kotlinx.coroutines.flow.collect
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import io.getstream.webrtc.android.ui.VideoTextureViewRenderer
import org.webrtc.RendererCommon
import org.webrtc.VideoTrack
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

private const val SENTINEL = "  "

private fun imageRect(view: IntSize, image: IntSize?, zoom: Float, pan: Offset): Rect {
    if (image == null || image.width == 0 || view.width == 0 || view.height == 0) return Rect.Zero
    val scale = min(view.width / image.width.toFloat(), view.height / image.height.toFloat()) * zoom
    val w = image.width * scale
    val h = image.height * scale
    return Rect(Offset((view.width - w) / 2 + pan.x, (view.height - h) / 2 + pan.y), Size(w, h))
}

private fun clampPan(view: IntSize, image: IntSize?, zoom: Float, pan: Offset): Offset {
    val rect = imageRect(view, image, zoom, Offset.Zero)
    val maxX = max(0f, (rect.width - view.width) / 2)
    val maxY = max(0f, (rect.height - view.height) / 2)
    return Offset(pan.x.coerceIn(-maxX, maxX), pan.y.coerceIn(-maxY, maxY))
}

@Composable
internal fun ControlScreen(session: RemoteSession, onExit: () -> Unit) {
    val link by session.link.collectAsState()
    val track by session.video.collectAsState()
    val videoSize by session.videoSize.collectAsState()
    val displays by session.displays.collectAsState()
    val display by session.display.collectAsState()
    val latency by session.latency.collectAsState()
    val locked by session.locked.collectAsState()
    var mouseMode by rememberSaveable { mutableStateOf(false) }
    var keyboard by rememberSaveable { mutableStateOf(false) }
    var confirmExit by remember { mutableStateOf(false) }
    var zoom by remember { mutableFloatStateOf(1f) }
    var pan by remember { mutableStateOf(Offset.Zero) }
    var cursor by remember { mutableStateOf(Offset(0.5f, 0.5f)) }
    var viewSize by remember { mutableStateOf(IntSize.Zero) }
    val modifiers = remember { mutableStateListOf<String>() }
    val haptics = LocalHapticFeedback.current
    val view = LocalView.current
    val activity = view.context as? android.app.Activity
    val landscape = androidx.compose.ui.platform.LocalConfiguration.current.orientation == android.content.res.Configuration.ORIENTATION_LANDSCAPE
    var toolsVisible by remember(landscape) { mutableStateOf(false) }
    var preset by rememberSaveable { mutableIntStateOf(0) }
    var congested by remember(session) { mutableStateOf(false) }
    LaunchedEffect(session, link) {
        if (link == Link.Connected) {
            var goodSince = 0L
            session.latency.collect { sample ->
                val now = android.os.SystemClock.elapsedRealtime()
                when {
                    sample == null || sample >= 150 -> {
                        goodSince = 0L
                        if (sample != null) congested = true
                    }
                    sample > 85 -> goodSince = 0L
                    goodSince == 0L -> goodSince = now
                    now - goodSince >= 6000 -> congested = false
                }
            }
        }
    }
    val width = when {
        preset != 0 -> preset
        congested -> 960
        zoom > 1.1f -> 1920
        else -> 1280
    }
    LaunchedEffect(session, link, width) {
        if (link == Link.Connected) session.quality(width, when (width) { 960 -> 40; 1280 -> 55; 1920 -> 70; else -> 90 })
    }
    DisposableEffect(activity, landscape) {
        val controller = activity?.let { androidx.core.view.WindowCompat.getInsetsController(it.window, view) }
        val bars = androidx.core.view.WindowInsetsCompat.Type.systemBars()
        val previous = controller?.systemBarsBehavior
        if (landscape && controller != null) {
            controller.systemBarsBehavior = androidx.core.view.WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            controller.hide(bars)
        }
        onDispose {
            if (landscape && controller != null) {
                controller.show(bars)
                if (previous != null) controller.systemBarsBehavior = previous
            }
        }
    }
    DisposableEffect(activity) {
        val previous = activity?.requestedOrientation
        activity?.requestedOrientation = android.content.pm.ActivityInfo.SCREEN_ORIENTATION_FULL_SENSOR
        onDispose { if (previous != null) activity.requestedOrientation = previous }
    }
    DisposableEffect(Unit) {
        view.keepScreenOn = true
        onDispose { view.keepScreenOn = false }
    }
    BackHandler { confirmExit = true }

    fun exit() { Sessions.dismiss(); onExit() }
    fun pressKey(name: String) { session.key(name, modifiers.toList()); modifiers.clear() }

    if (confirmExit) AlertDialog(onDismissRequest = { confirmExit = false },
        title = { Text("Bağlantı kesilsin mi?") },
        text = { Text("${session.computer.name} ile uzak oturum kapanacak.") },
        confirmButton = { TextButton(onClick = ::exit) { Text("Bağlantıyı kes") } },
        dismissButton = { TextButton(onClick = { confirmExit = false }) { Text("Vazgeç") } })

    Surface(color = Color.Black, contentColor = Color.White, modifier = Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().systemBarsPadding().imePadding()) {
            if (!landscape || toolsVisible) Toolbar(session, link, latency, mouseMode, keyboard, displays, display, preset, { preset = it },
                onDisconnect = { confirmExit = true },
                onMode = { mouseMode = !mouseMode },
                onKeyboard = { keyboard = !keyboard },
                onResetZoom = { zoom = 1f; pan = Offset.Zero })
            Box(Modifier.weight(1f).fillMaxWidth().clipToBounds().onSizeChanged { viewSize = it }) {
                var lastMove = 0L
                fun moveThrottled(x: Float, y: Float, force: Boolean = false) {
                    val now = System.currentTimeMillis()
                    if (force || now - lastMove >= 16) { session.move(x, y); lastMove = now }
                }
                fun toRemote(p: Offset, clamp: Boolean): Offset? {
                    val r = imageRect(viewSize, session.videoSize.value, zoom, pan)
                    if (r.width <= 0f) return null
                    val x = (p.x - r.left) / r.width
                    val y = (p.y - r.top) / r.height
                    if (!clamp && (x !in 0f..1f || y !in 0f..1f)) return null
                    return Offset(x.coerceIn(0f, 1f), y.coerceIn(0f, 1f))
                }
                if (track != null) RemoteVideo(session, track!!, viewSize, videoSize, zoom, pan)
                Canvas(Modifier.fillMaxSize()
                    .semantics {
                        contentDescription = "${session.computer.name} uzak ekranı. " +
                            if (mouseMode) "Fare modu: parmağınızı kaydırarak imleci taşıyın, dokunarak tıklayın."
                            else "Dokunmatik mod: dokunduğunuz yere tıklanır, uzun basınca sağ tıklanır."
                    }
                    .pointerInput(mouseMode, session) {
                        var lastTapTime = -10000L
                        var lastTapScreen = Offset.Zero
                        var lastTapRemote = Offset.Zero
                        awaitEachGesture {
                            val first = awaitFirstDown(requireUnconsumed = false)
                            val start = first.position
                            val longPress = viewConfiguration.longPressTimeoutMillis
                            val slop = viewConfiguration.touchSlop
                            var dragging = false
                            var multi = false
                            var multiMoved = 0f
                            var longPressed = false
                            var scrollRemainder = 0f
                            var last = start
                            while (true) {
                                val event = if (!dragging && !multi && !longPressed)
                                    withTimeoutOrNull(longPress) { awaitPointerEvent() } else awaitPointerEvent()
                                if (event == null) {
                                    longPressed = true
                                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                                    val at = if (mouseMode) cursor else toRemote(start, clamp = false)
                                    at?.let { session.click(it.x, it.y, button = 1) }
                                    continue
                                }
                                val pressed = event.changes.filter { it.pressed }
                                if (pressed.size >= 2) {
                                    if (!multi && dragging && !mouseMode) session.button(0, false)
                                    multi = true
                                    val zoomChange = event.calculateZoom()
                                    val panChange = event.calculatePan()
                                    multiMoved += panChange.getDistance()
                                    if (mouseMode && abs(zoomChange - 1f) < 0.015f) {
                                        scrollRemainder += panChange.y
                                        while (abs(scrollRemainder) >= 24f) {
                                            session.scroll(if (scrollRemainder > 0) 120 else -120)
                                            scrollRemainder -= if (scrollRemainder > 0) 24f else -24f
                                        }
                                    } else {
                                        zoom = (zoom * zoomChange).coerceIn(1f, 5f)
                                        pan = clampPan(viewSize, session.videoSize.value, zoom, pan + panChange)
                                    }
                                    event.changes.forEach { it.consume() }
                                    continue
                                }
                                val change = event.changes.firstOrNull { it.id == first.id } ?: event.changes.first()
                                if (!change.pressed) {
                                    when {
                                        multi -> if (mouseMode && multiMoved < slop * 2) session.click(cursor.x, cursor.y, button = 1)
                                        dragging -> if (!mouseMode) {
                                            toRemote(change.position, clamp = true)?.let { moveThrottled(it.x, it.y, force = true) }
                                            session.button(0, false)
                                        }
                                        !longPressed -> {
                                            val at = if (mouseMode) cursor else toRemote(start, clamp = false)
                                            at?.let {
                                                val sameTarget = change.uptimeMillis - lastTapTime <= viewConfiguration.doubleTapTimeoutMillis &&
                                                    (start - lastTapScreen).getDistance() <= slop * 2
                                                val target = if (sameTarget) lastTapRemote else it
                                                session.click(target.x, target.y)
                                                lastTapTime = if (sameTarget) -10000L else change.uptimeMillis
                                                lastTapRemote = target
                                                lastTapScreen = start
                                            }
                                        }
                                    }
                                    break
                                }
                                if (multi || longPressed) continue
                                val delta = change.position - last
                                last = change.position
                                if (!dragging && (change.position - start).getDistance() > slop) {
                                    dragging = true
                                    if (!mouseMode) toRemote(start, clamp = true)?.let {
                                        session.move(it.x, it.y)
                                        session.button(0, true)
                                    }
                                }
                                if (dragging) {
                                    val r = imageRect(viewSize, session.videoSize.value, zoom, pan)
                                    if (mouseMode && r.width > 0f) {
                                        cursor = Offset((cursor.x + delta.x / r.width * 1.5f).coerceIn(0f, 1f),
                                            (cursor.y + delta.y / r.height * 1.5f).coerceIn(0f, 1f))
                                        moveThrottled(cursor.x, cursor.y)
                                    } else toRemote(change.position, clamp = true)?.let { moveThrottled(it.x, it.y) }
                                    change.consume()
                                }
                            }
                        }
                    }) {
                    val r = imageRect(IntSize(size.width.toInt(), size.height.toInt()), videoSize, zoom, pan)
                    if (mouseMode && r.width > 0f) {
                        val c = Offset(r.left + cursor.x * r.width, r.top + cursor.y * r.height)
                        drawCircle(Color.White, 16f, c, style = Stroke(4f))
                        drawCircle(Color(0xFF1E88E5), 12f, c, style = Stroke(3f))
                    }
                }
                if (landscape) FilledTonalButton(onClick = { toolsVisible = !toolsVisible }, modifier = Modifier.align(Alignment.TopEnd).padding(end = 8.dp)) { Text(if (toolsVisible) "Gizle" else "Araçlar") }
                StatusOverlay(session, link, videoSize != null, locked, onExit = ::exit)
            }
            if (keyboard) KeyboardBar(session, modifiers, ::pressKey)
        }
    }
}

@Composable
private fun RemoteVideo(session: RemoteSession, track: VideoTrack, view: IntSize, videoSize: IntSize?, zoom: Float, pan: Offset) {
    val density = LocalDensity.current
    val target = imageRect(view, videoSize, zoom, pan)
    val extra = if (videoSize != null && videoSize.width > 0) max(1f, target.width / videoSize.width) else 1f
    val fit = imageRect(view, videoSize, zoom / extra, pan)
    val layout = if (fit.width > 0f) with(density) {
        Modifier.offset { IntOffset(fit.left.roundToInt(), fit.top.roundToInt()) }.wrapContentSize(Alignment.TopStart, unbounded = true).size(fit.width.toDp(), fit.height.toDp()).graphicsLayer { scaleX = extra; scaleY = extra }
    } else Modifier.fillMaxSize()
    AndroidView(factory = { context ->
        VideoTextureViewRenderer(context).apply {
            init(WebRtc.egl.eglBaseContext, object : RendererCommon.RendererEvents {
                override fun onFirstFrameRendered() {}
                override fun onFrameResolutionChanged(width: Int, height: Int, rotation: Int) {
                    session.videoSize.value = if (rotation % 180 == 0) IntSize(width, height) else IntSize(height, width)
                }
            })
            setScalingType(RendererCommon.ScalingType.SCALE_ASPECT_FIT)
        }
    }, update = { session.showVideo(track, it) }, onRelease = { session.hideVideo(it) }, modifier = layout)
}

@Composable
private fun Toolbar(
    session: RemoteSession, link: Link, latency: Long?, mouseMode: Boolean, keyboard: Boolean,
    displays: List<RemoteDisplay>, display: Int, selectedWidth: Int, setWidth: (Int) -> Unit,
    onDisconnect: () -> Unit, onMode: () -> Unit, onKeyboard: () -> Unit, onResetZoom: () -> Unit,
) {
    var menu by remember { mutableStateOf(false) }
    var displayMenu by remember { mutableStateOf(false) }
    Row(Modifier.fillMaxWidth().background(Color(0xFF1B1B1F)).horizontalScroll(rememberScrollState()).padding(horizontal = 4.dp),
        verticalAlignment = Alignment.CenterVertically) {
        TextButton(onClick = onDisconnect, colors = ButtonDefaults.textButtonColors(contentColor = Color(0xFFFF8A80))) { Text("Bağlantıyı kes") }
        val status = when (link) {
            Link.Connected -> "Bağlı" + (latency?.let { " · $it ms" } ?: "")
            Link.Connecting -> "Bağlanıyor…"
            is Link.Reconnecting -> "Yeniden bağlanıyor…"
            is Link.Closed -> "Bağlantı yok"
        }
        Text("${session.computer.name} · $status", Modifier.padding(horizontal = 8.dp).semantics { liveRegion = LiveRegionMode.Polite },
            style = MaterialTheme.typography.labelLarge)
        TextButton(onClick = { session.key("E", listOf("Win")) }) { Text("Dosya Gezgini") }
        TextButton(onClick = { session.key("Enter") }) { Text("Seçileni aç") }
        TextButton(onClick = onMode) { Text(if (mouseMode) "Mod: Fare" else "Mod: Dokunmatik") }
        TextButton(onClick = onKeyboard) { Text(if (keyboard) "Klavyeyi gizle" else "Klavye") }
        if (displays.size > 1) Box {
            TextButton(onClick = { displayMenu = true }) { Text(displays.firstOrNull { it.index == display }?.name ?: "Ekran") }
            DropdownMenu(displayMenu, { displayMenu = false }) {
                displays.forEach { d ->
                    DropdownMenuItem(text = { Text("${d.name} · ${d.width}×${d.height}") },
                        onClick = { session.selectDisplay(d.index); onResetZoom(); displayMenu = false })
                }
            }
        }
        Box {
            TextButton(onClick = { menu = true }) { Text("Diğer") }
            DropdownMenu(menu, { menu = false }) {
                DropdownMenuItem(text = { Text("Bilgisayarı kilitle") }, onClick = { session.command("lock"); menu = false })
                DropdownMenuItem(text = { Text("PC ekranını kapat ve oturumu bitir") }, onClick = { session.command("displayoff"); menu = false })
                DropdownMenuItem(text = { Text("Sesi kapat / aç") }, onClick = { session.command("mute"); menu = false })
                DropdownMenuItem(text = { Text("Görev Yöneticisi") }, onClick = { session.key("Escape", listOf("Ctrl", "Shift")); menu = false })
                DropdownMenuItem(text = { Text("Masaüstünü göster") }, onClick = { session.key("D", listOf("Win")); menu = false })
                HorizontalDivider()
                listOf(Triple(0, 0, "Otomatik · ağa göre"), Triple(960, 40, "Hızlı · 960 px"), Triple(1280, 55, "Dengeli · 1280 px"),
                    Triple(1920, 70, "Net metin · 1920 px"), Triple(2560, 90, "İnce ayrıntı · 2560 px")).forEach { (width, _, title) ->
                    DropdownMenuItem(text = { Text(title) }, trailingIcon = { if (selectedWidth == width) Text("✓") },
                        onClick = { setWidth(width); menu = false })
                }
                DropdownMenuItem(text = { Text("Yakınlaştırmayı sıfırla") }, onClick = { onResetZoom(); menu = false })
            }
        }
    }
}

@Composable
private fun BoxScope.StatusOverlay(session: RemoteSession, link: Link, hasFrame: Boolean, locked: Boolean, onExit: () -> Unit) {
    val announce = Modifier.semantics { liveRegion = LiveRegionMode.Assertive }
    when (link) {
        Link.Connecting, is Link.Reconnecting -> Card(Modifier.align(Alignment.Center).padding(24.dp)) {
            Column(Modifier.padding(20.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                CircularProgressIndicator()
                Text(if (link is Link.Reconnecting) "${link.reason}\nYeniden bağlanılıyor (${link.attempt}/${link.max})…"
                     else "${session.computer.name} bilgisayarına bağlanılıyor…", announce)
                OutlinedButton(onClick = onExit) { Text("İptal") }
            }
        }
        is Link.Closed -> Card(Modifier.align(Alignment.Center).padding(24.dp)) {
            Column(Modifier.padding(20.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(link.reason, announce, style = MaterialTheme.typography.titleMedium)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (link.canRetry) Button(onClick = session::retry) { Text("Tekrar dene") }
                    OutlinedButton(onClick = onExit) { Text("Kapat") }
                }
            }
        }
        Link.Connected -> if (!hasFrame) Text("Ekran görüntüsü bekleniyor…", Modifier.align(Alignment.Center))
    }
    if (locked && link == Link.Connected) Text(
        "Bilgisayar kilitli veya bir güvenlik ekranı açık. Bu sırada görüntü ve kontrol kullanılamaz.",
        Modifier.align(Alignment.TopCenter).fillMaxWidth().background(Color(0xCC8A1C12)).padding(12.dp).then(announce))
}

@Composable
private fun KeyboardBar(session: RemoteSession, modifiers: MutableList<String>, press: (String) -> Unit) {
    var field by remember { mutableStateOf(TextFieldValue(SENTINEL, TextRange(SENTINEL.length))) }
    val focus = remember { FocusRequester() }
    val keyboard = LocalSoftwareKeyboardController.current
    LaunchedEffect(Unit) { focus.requestFocus(); keyboard?.show() }
    BasicTextField(field, { next ->
        val text = next.text
        when {
            text.startsWith(SENTINEL) && text.length > SENTINEL.length -> {
                val added = text.substring(SENTINEL.length)
                if (modifiers.isNotEmpty() && added.length == 1 && added[0].isLetterOrDigit()) press(added.uppercase())
                else session.type(added)
            }
            text.length < SENTINEL.length -> repeat(SENTINEL.length - text.length) { press("Backspace") }
        }
        field = TextFieldValue(SENTINEL, TextRange(SENTINEL.length))
    }, Modifier.size(1.dp).alpha(0f).focusRequester(focus),
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, imeAction = ImeAction.Send),
        keyboardActions = KeyboardActions(onSend = { press("Enter") }))
    Row(Modifier.fillMaxWidth().background(Color(0xFF1B1B1F)).horizontalScroll(rememberScrollState()).padding(4.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp), verticalAlignment = Alignment.CenterVertically) {
        listOf("Ctrl", "Alt", "Shift", "Win").forEach { mod ->
            FilterChip(selected = mod in modifiers, onClick = { if (mod in modifiers) modifiers.remove(mod) else modifiers.add(mod) },
                label = { Text(mod) })
        }
        listOf("Escape" to "Esc", "Tab" to "Tab", "Enter" to "Enter", "Backspace" to "⌫ Sil", "Delete" to "Del",
            "Left" to "←", "Up" to "↑", "Down" to "↓", "Right" to "→", "Home" to "Home", "End" to "End",
            "PageUp" to "PgUp", "PageDown" to "PgDn", "F5" to "F5", "F11" to "F11").forEach { (key, label) ->
            OutlinedButton(onClick = { press(key) }, contentPadding = PaddingValues(horizontal = 12.dp),
                modifier = Modifier.heightIn(min = 48.dp)) { Text(label) }
        }
        listOf(listOf("Ctrl") to "C", listOf("Ctrl") to "V", listOf("Ctrl") to "Z", listOf("Alt") to "Tab", listOf("Alt") to "F4")
            .forEach { (mods, key) ->
                OutlinedButton(onClick = { session.key(key, mods); modifiers.clear() }, contentPadding = PaddingValues(horizontal = 12.dp),
                    modifier = Modifier.heightIn(min = 48.dp)) { Text("${mods.joinToString("+")}+$key") }
            }
        TextButton(onClick = { focus.requestFocus(); keyboard?.show() }) { Text("Klavyeyi aç") }
    }
}
