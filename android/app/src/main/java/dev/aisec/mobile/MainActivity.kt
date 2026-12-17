package dev.aisec.mobile

import android.content.Context
import android.content.Intent
import android.graphics.Color as AndroidColor
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.animation.*
import androidx.compose.animation.core.*
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.net.URI
import javax.net.ssl.HttpsURLConnection
import kotlin.math.roundToInt

class MainActivity : ComponentActivity() {
    private val linkCode = mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (updateState.value !is UpdateState.Ready && updateState.value !is UpdateState.Downloading && updateState.value != UpdateState.Checking)
            updateJobs.launch { runUpdate(applicationContext) }
        linkCode.value = pairingCode(intent?.dataString)
        val prefs = Prefs.get(this)
        setContent {
            val dark = when (prefs.theme) {
                ThemeMode.System -> isSystemInDarkTheme()
                ThemeMode.Dark -> true
                ThemeMode.Light -> false
            }
            LaunchedEffect(dark) {
                val bars = if (dark) SystemBarStyle.dark(AndroidColor.TRANSPARENT)
                    else SystemBarStyle.light(AndroidColor.TRANSPARENT, AndroidColor.TRANSPARENT)
                enableEdgeToEdge(bars, bars)
            }
            AisecTheme(prefs.theme) {
                val entrance = remember { Animatable(if (savedInstanceState == null) 0f else 1f) }
                LaunchedEffect(Unit) { entrance.animateTo(1f, tween(520, easing = FastOutSlowInEasing)) }
                Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
                    Box(Modifier.fillMaxSize().graphicsLayer {
                        alpha = entrance.value
                        translationY = (1f - entrance.value) * 24.dp.toPx()
                    }) { Home(linkCode.value) { linkCode.value = null } }
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        pairingCode(intent.dataString)?.let { linkCode.value = it }
    }

    override fun onStop() {
        super.onStop()
        if (!isChangingConfigurations) Sessions.dismiss()
    }

    override fun onDestroy() {
        super.onDestroy()
        if (isFinishing && !isChangingConfigurations) Sessions.dismiss()
    }
}

private fun serviceReachable(): Boolean = try {
    val connection = URI(SERVICE).resolve("/v1/health").toURL().openConnection() as HttpsURLConnection
    try {
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 5000
        connection.readTimeout = 5000
        connection.responseCode == 200 && connection.inputStream.use { it.readLimited(32)?.trim() == "aisec-ready-v1" }
    } finally { connection.disconnect() }
} catch (_: IOException) { false }

private enum class Page(val title: String, val icon: ImageVector) {
    Devices("Cihazlar", Icons.Default.Computer),
    History("Geçmiş", Icons.Default.History),
    Settings("Ayarlar", Icons.Default.Settings),
    About("Hakkımda", Icons.Default.Info),
}

@Composable
private fun Home(linkCode: String?, onLinkUsed: () -> Unit) {
    val context = LocalContext.current
    val store = remember(context) { ComputerStore(context) }
    var computers by remember(store) { mutableStateOf(store.load()) }
    var page by rememberSaveable { mutableStateOf(Page.Devices) }
    var pairing by rememberSaveable { mutableStateOf(false) }
    var online by remember { mutableStateOf<Boolean?>(null) }
    val scope = rememberCoroutineScope()
    fun update(next: List<Computer>) {
        store.save(next)
        computers = next
    }
    fun checkOnline() {
        online = null
        scope.launch { online = withContext(Dispatchers.IO) { serviceReachable() } }
    }
    LaunchedEffect(Unit) { checkOnline() }
    LaunchedEffect(linkCode) { if (linkCode != null) { page = Page.Devices; pairing = true } }
    val active by Sessions.current.collectAsState()
    var seen by remember { mutableStateOf<Map<String, Long?>>(emptyMap()) }
    var history by remember { mutableStateOf(SessionLog.recent(context)) }
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(computers, active, owner) {
        if (active != null) return@LaunchedEffect
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
          while (true) {
            seen = withContext(Dispatchers.IO) { computers.filter { it.key != null }.associate { it.id to lastSeen(it) } }
            history = SessionLog.recent(context)
            kotlinx.coroutines.delay(15_000)
          }
        }
    }
    active?.let { session ->
        ControlScreen(session) { history = SessionLog.recent(context) }
        return
    }

    androidx.activity.compose.BackHandler(page != Page.Devices) { page = Page.Devices }
    AuroraBackground(Modifier.fillMaxSize()) {
        Scaffold(containerColor = Color.Transparent, contentColor = MaterialTheme.colorScheme.onBackground, bottomBar = { GlassNavBar(page) { page = it } }) { padding ->
            AnimatedContent(page, Modifier.fillMaxSize().padding(padding), label = "page",
                transitionSpec = {
                    val forward = targetState.ordinal > initialState.ordinal
                    (fadeIn(tween(320)) + slideInHorizontally(tween(380, easing = FastOutSlowInEasing)) { w -> (if (forward) w else -w) / 6 })
                        .togetherWith(fadeOut(tween(180)) + slideOutHorizontally(tween(320)) { w -> (if (forward) -w else w) / 8 })
                }) { shown ->
                Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 16.dp),
                    verticalArrangement = Arrangement.spacedBy(16.dp)) {
                    TopBar(online, ::checkOnline)
                    UpdateCard()
                    when (shown) {
                        Page.Devices -> {
                            val total = computers.count { it.key != null }
                            val live = computers.count { c -> seen[c.id]?.let { it <= 15 } == true }
                            Hero(total, live, online)
                            fun retire(old: Computer) {
                                updateJobs.launch(Dispatchers.IO) {
                                    try { sendRevoke(old) } catch (_: Exception) { }
                                    finally { runCatching { forgetPairKey(old.alias) } }
                                }
                            }
                            AnimatedContent(pairing, label = "pairing", transitionSpec = {
                                (fadeIn() + expandVertically()).togetherWith(fadeOut() + shrinkVertically())
                            }) { open ->
                                if (open) PhonePairing(linkCode, onPaired = { fresh ->
                                    val old = computers.firstOrNull { it.id == fresh.id }
                                    update(computers.withPaired(fresh))
                                    if (old != null && old.alias != fresh.alias) retire(old)
                                }, onClose = { pairing = false; onLinkUsed() })
                                else GradientButton("Bilgisayar ekle", { pairing = true }, Modifier.fillMaxWidth(),
                                    icon = Icons.Default.QrCodeScanner, shimmer = computers.isEmpty())
                            }
                            SavedComputers(computers, ::update, seen,
                                onConnect = { Sessions.open(context, it, reconnectAttempts(context)) },
                                onRemoved = { removed -> retire(removed) })
                        }
                        Page.History -> {
                            PageTitle("Geçmiş", "Bu telefondan yapılan son bağlantılar.")
                            HistorySection(history)
                        }
                        Page.Settings -> {
                            PageTitle("Ayarlar", "Bağlantı, görünüm ve güncellemeler.")
                            GlassCard(Modifier.fillMaxWidth()) {
                                Overline("Bağlantı")
                                Spacer(Modifier.height(12.dp))
                                ReconnectSetting()
                            }
                            GlassCard(Modifier.fillMaxWidth()) {
                                Overline("Görünüm")
                                Spacer(Modifier.height(12.dp))
                                ThemeSetting()
                            }
                            GlassCard(Modifier.fillMaxWidth()) {
                                Overline("Güncellemeler")
                                Spacer(Modifier.height(12.dp))
                                UpdateSettings()
                            }
                        }
                        Page.About -> About()
                    }
                    Spacer(Modifier.height(8.dp))
                }
            }
        }
    }
}

@Composable
private fun TopBar(online: Boolean?, retry: () -> Unit) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(40.dp).clip(RoundedCornerShape(13.dp)).background(Brand.Blue.copy(alpha = 0.18f))
            .border(1.dp, Brand.Cyan.copy(alpha = 0.4f), RoundedCornerShape(13.dp)), contentAlignment = Alignment.Center) {
            Image(painterResource(R.drawable.brand_mark), null, Modifier.size(28.dp))
        }
        Column(Modifier.padding(start = 12.dp).weight(1f)) {
            Text("AISEC", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
            Text("Güvenli uzak erişim", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        val (text, color) = when (online) {
            null -> "Denetleniyor…" to Brand.Warning
            true -> "Servise bağlı" to Brand.Online
            false -> "Çevrimdışı · tekrar dene" to Brand.Danger
        }
        StatusChip(text, color, pulsing = online != false,
            modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite },
            onClick = if (online == false) retry else null)
    }
}

@Composable
private fun Hero(total: Int, live: Int, online: Boolean?) {
    val tint = when {
        online == false -> Color(0xFF64748B)
        live > 0 -> Brand.Online
        else -> Brand.Cyan
    }
    val brush = Brush.linearGradient(listOf(Color(0xFF0E1C48), Color(0xFF0A3348)))
    GlassCard(Modifier.fillMaxWidth(), brush = brush, padding = 18.dp) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            StatusOrb(tint, active = online != false, size = 112.dp)
            Column(Modifier.padding(start = 14.dp).weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text("BİLGİSAYARLARIM", color = Color(0xFF9FB3D9), style = MaterialTheme.typography.labelMedium, letterSpacing = 1.2.sp)
                Text(when {
                    total == 0 -> "Başlamaya hazır"
                    live > 0 -> "$live çevrimiçi"
                    else -> "Hepsi çevrimdışı"
                }, color = Color.White, style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold)
                Text(if (total == 0) "İlk bilgisayarınızı QR kodla saniyeler içinde ekleyin."
                     else "$total eşleşmiş bilgisayar · uçtan uca şifreli",
                    color = Color(0xFFC9D6F2), style = MaterialTheme.typography.bodyMedium)
            }
        }
    }
}

@Composable
private fun PageTitle(title: String, subtitle: String) {
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Text(title, style = MaterialTheme.typography.headlineMedium)
        Text(subtitle, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
private fun GlassNavBar(selected: Page, onSelect: (Page) -> Unit) {
    val dark = isDarkScheme()
    val shape = RoundedCornerShape(26.dp)
    Row(Modifier
        .navigationBarsPadding()
        .padding(horizontal = 16.dp, vertical = 10.dp)
        .fillMaxWidth()
        .height(64.dp)
        .clip(shape)
        .background(if (dark) Color(0xFF0A1230).copy(alpha = 0.88f) else Color.White.copy(alpha = 0.92f))
        .border(1.dp, (if (dark) Color.White else Color(0xFF0D1530)).copy(alpha = 0.1f), shape)
        .padding(6.dp)) {
        Page.entries.forEach { item ->
            val isSelected = item == selected
            val weight by animateFloatAsState(if (isSelected) 1.7f else 1f, spring(dampingRatio = 0.7f, stiffness = 400f), label = "w")
            val tint by animateColorAsState(if (isSelected) Color.White else MaterialTheme.colorScheme.onSurfaceVariant, label = "c")
            Box(Modifier
                .weight(weight)
                .fillMaxHeight()
                .clip(RoundedCornerShape(20.dp))
                .then(if (isSelected) Modifier.background(AccentBrush) else Modifier)
                .selectable(isSelected, role = Role.Tab) { onSelect(item) }
                .semantics { contentDescription = item.title },
                contentAlignment = Alignment.Center) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(item.icon, null, tint = tint, modifier = Modifier.size(22.dp))
                    AnimatedVisibility(isSelected, enter = fadeIn() + expandHorizontally(), exit = fadeOut() + shrinkHorizontally()) {
                        Text(item.title, color = Color.White, style = MaterialTheme.typography.labelLarge,
                            fontWeight = FontWeight.SemiBold, maxLines = 1, modifier = Modifier.padding(start = 8.dp))
                    }
                }
            }
        }
    }
}

internal fun reconnectAttempts(context: Context) =
    context.getSharedPreferences("settings", Context.MODE_PRIVATE).getInt("reconnect", 0)

@Composable
private fun ReconnectSetting() {
    val context = LocalContext.current
    var attempts by remember { mutableIntStateOf(reconnectAttempts(context)) }
    Text("İlk bağlantı kurulamazsa yeniden dene", style = MaterialTheme.typography.titleMedium)
    Text(if (attempts == 0) "Kapalı" else "$attempts kez", color = Brand.Cyan, style = MaterialTheme.typography.bodyMedium)
    Slider(attempts.toFloat(), {
        attempts = it.roundToInt()
        context.getSharedPreferences("settings", Context.MODE_PRIVATE).edit().putInt("reconnect", attempts).apply()
    }, valueRange = 0f..5f, steps = 4,
        modifier = Modifier.semantics { contentDescription = "Otomatik yeniden bağlanma deneme sayısı" })
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ThemeSetting() {
    val prefs = Prefs.get(LocalContext.current)
    Text("Tema", style = MaterialTheme.typography.titleMedium)
    Spacer(Modifier.height(10.dp))
    SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
        ThemeMode.entries.forEachIndexed { i, mode ->
            SegmentedButton(selected = prefs.theme == mode, onClick = { prefs.theme(mode) },
                shape = SegmentedButtonDefaults.itemShape(i, ThemeMode.entries.size)) { Text(mode.label) }
        }
    }
}

@Composable
private fun HistorySection(entries: List<SessionLog.Entry>) {
    if (entries.isEmpty()) {
        GlassCard(Modifier.fillMaxWidth()) {
            Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(10.dp)) {
                IconBadge(Icons.Default.History, Brand.Cyan, 56.dp)
                Text("Henüz bağlantı yok.", style = MaterialTheme.typography.titleMedium)
                Text("Bir bilgisayara bağlandığınızda oturumlar burada görünür.", textAlign = TextAlign.Center,
                    style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        return
    }
    val line = MaterialTheme.colorScheme.outlineVariant
    GlassCard(Modifier.fillMaxWidth(), padding = 16.dp) {
        val shown = entries.take(30)
        shown.forEachIndexed { i, entry ->
            val color = when {
                "bağlan" in entry.event.lowercase() && "kes" !in entry.event.lowercase() -> Brand.Online
                "kes" in entry.event.lowercase() || "hata" in entry.event.lowercase() || "red" in entry.event.lowercase() -> Brand.Warning
                else -> Brand.Blue
            }
            Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min)) {
                Box(Modifier.width(22.dp).fillMaxHeight().drawBehind {
                    val x = size.width / 2
                    if (i > 0) drawLine(line, androidx.compose.ui.geometry.Offset(x, 0f), androidx.compose.ui.geometry.Offset(x, size.height / 2), 2.dp.toPx())
                    if (i < shown.lastIndex) drawLine(line, androidx.compose.ui.geometry.Offset(x, size.height / 2), androidx.compose.ui.geometry.Offset(x, size.height), 2.dp.toPx())
                    drawCircle(color, 5.dp.toPx())
                    drawCircle(color.copy(alpha = 0.25f), 9.dp.toPx())
                })
                Column(Modifier.padding(start = 10.dp, top = 8.dp, bottom = 8.dp).weight(1f)) {
                    Text(entry.event, style = MaterialTheme.typography.bodyLarge)
                    Text("${entry.computer} · ${android.text.format.DateFormat.format("dd.MM HH:mm", entry.at)}",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

@Composable
private fun About() {
    Column(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(10.dp)) {
        val glow = rememberInfiniteTransition(label = "glow")
            .animateFloat(0.55f, 1f, infiniteRepeatable(tween(2200, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "g")
        Box(Modifier.size(150.dp).drawBehind {
            drawCircle(Brush.radialGradient(listOf(Brand.Blue.copy(alpha = 0.6f * glow.value), Color.Transparent)), size.minDimension / 2)
        }, contentAlignment = Alignment.Center) {
            Box(Modifier.size(96.dp).clip(RoundedCornerShape(30.dp)).background(Color(0xFF0A1636))
                .border(1.dp, Brand.Cyan.copy(alpha = 0.5f), RoundedCornerShape(30.dp)), contentAlignment = Alignment.Center) {
                Image(painterResource(R.drawable.brand_mark), null, Modifier.size(66.dp))
            }
        }
        Text("AISEC", style = TextStyle(brush = AccentBrush, fontSize = 42.sp, fontWeight = FontWeight.Black, letterSpacing = 2.sp))
        Text("Bilgisayarınız artık cebinizde. Güvenle.", style = MaterialTheme.typography.titleMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
        val context = LocalContext.current
        val version = remember(context) { context.packageManager.getPackageInfo(context.packageName, 0).versionName }
        StatusChip("Sürüm $version", Brand.Cyan, pulsing = false)
        Spacer(Modifier.height(6.dp))
        listOf(
            Triple(Icons.Default.Shield, Brand.Cyan, "Uçtan uca şifreli" to "Her cihaz kendi anahtarıyla imzalar; görüntü doğrudan ve şifreli akar."),
            Triple(Icons.Default.QrCodeScanner, Brand.Blue, "QR ile eşleştirme" to "Kodu tarayın, iki ekrandaki kimliği karşılaştırın, hazırsınız."),
            Triple(Icons.Default.Speed, Brand.Online, "Akıcı canlı ekran" to "Donanım hızlandırmalı video ile düşük gecikmeli kontrol."),
            Triple(Icons.Default.TouchApp, Color(0xFFA78BFA), "Dokunmatik ve fare modu" to "Yakınlaştırma, klavye ve özel tuşlarla tam kontrol."),
            Triple(Icons.Default.SystemUpdate, Brand.Warning, "İmzalı güncellemeler" to "Yeni sürümler doğrulanarak indirilir."),
            Triple(Icons.Default.Lock, Brand.Danger, "Kontrol sizde" to "Bilgisayardan tek tuşla kesin, eşleşmeleri kaldırın."),
        ).forEach { (icon, color, text) ->
            GlassCard(Modifier.fillMaxWidth(), padding = 16.dp) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconBadge(icon, color)
                    Column(Modifier.padding(start = 14.dp)) {
                        Text(text.first, style = MaterialTheme.typography.titleMedium)
                        Text(text.second, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
        }
        Text("Bu proje RERO tarafından yapılmış ve geliştirilmiştir.", style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.padding(top = 8.dp))
    }
}

private val updateJobs = kotlinx.coroutines.CoroutineScope(kotlinx.coroutines.SupervisorJob() + Dispatchers.Main.immediate)


private sealed interface UpdateState {
    data object Idle : UpdateState
    data object Checking : UpdateState
    data object Current : UpdateState
    data class Downloading(val update: AppUpdate, val progress: Float) : UpdateState
    data class Ready(val update: AppUpdate, val apk: File) : UpdateState
    data class Failed(val message: String) : UpdateState
}

private val updateState = mutableStateOf<UpdateState>(UpdateState.Idle)

private suspend fun runUpdate(context: Context) {
    updateState.value = UpdateState.Checking
    updateState.value = try {
        val update = withContext(Dispatchers.IO) { fetchUpdate(installedBuild(context)) }
        if (update == null) UpdateState.Current
        else {
            updateState.value = UpdateState.Downloading(update, 0f)
            val apk = withContext(Dispatchers.IO) {
                downloadUpdate(context, update) { p -> updateState.value = UpdateState.Downloading(update, p) }
            }
            UpdateState.Ready(update, apk)
        }
    } catch (e: UpdateRejected) { UpdateState.Failed("Güncelleme doğrulanamadı, kurulmadı. ${e.message}") }
    catch (_: java.security.GeneralSecurityException) { UpdateState.Failed("Güncelleme doğrulanamadı, kurulmadı.") }
    catch (_: org.json.JSONException) { UpdateState.Failed("Güncelleme bilgisi okunamadı.") }
    catch (_: IOException) { UpdateState.Failed("Güncelleme sunucusuna ulaşılamadı.") }
}

@Composable
private fun UpdateCard() {
    val context = LocalContext.current
    val state by updateState
    var asked by remember { mutableStateOf(false) }
    var needsPermission by remember { mutableStateOf(false) }


    fun install(apk: File) {
        if (!canInstall(context)) {
            needsPermission = true
            context.startActivity(installPermissionIntent(context))
            return
        }
        needsPermission = false
        context.startActivity(installIntent(context, apk))
    }
    LifecycleResumeEffect(state, needsPermission) {
        val ready = state as? UpdateState.Ready
        if (ready != null && (!asked || (needsPermission && canInstall(context)))) { asked = true; install(ready.apk) }
        onPauseOrDispose { }
    }

    when (val current = state) {
        is UpdateState.Downloading -> GlassCard(Modifier.fillMaxWidth()) {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconBadge(Icons.Default.SystemUpdate, Brand.Cyan, 40.dp)
                    Text("Sürüm ${current.update.version} indiriliyor… %${(current.progress * 100).toInt()}",
                        Modifier.padding(start = 12.dp).semantics { liveRegion = LiveRegionMode.Polite },
                        style = MaterialTheme.typography.titleSmall)
                }
                LinearProgressIndicator({ current.progress }, Modifier.fillMaxWidth().height(6.dp).clip(RoundedCornerShape(3.dp)),
                    color = Brand.Cyan, trackColor = Brand.Cyan.copy(alpha = 0.15f))
                if (current.update.notes.isNotBlank()) Text("Sürüm notları: ${current.update.notes}",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        is UpdateState.Ready -> GlassCard(Modifier.fillMaxWidth()) {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconBadge(Icons.Default.NewReleases, Brand.Online, 40.dp)
                    Text("Sürüm ${current.update.version} hazır", Modifier.padding(start = 12.dp), style = MaterialTheme.typography.titleMedium)
                }
                if (current.update.notes.isNotBlank()) Text("Sürüm notları: ${current.update.notes}", style = MaterialTheme.typography.bodyMedium)
                Text(if (needsPermission) "Ayarlarda bu uygulamaya “Bu kaynaktan izin ver” iznini verip geri dönün."
                     else "Android kurulum onayı isteyecek. Açık uzak oturum varsa kesilir; eşleştirmeler korunur.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                GradientButton("Güncellemeyi kur", { install(current.apk) }, Modifier.fillMaxWidth(), icon = Icons.Default.Download)
            }
        }
        else -> {}
    }
}

@Composable
private fun UpdateSettings() {
    val context = LocalContext.current
    val state by updateState
    val version = remember(context) { context.packageManager.getPackageInfo(context.packageName, 0).versionName }
    Text("Sürüm $version", style = MaterialTheme.typography.titleMedium)
    Text("Güncellemeler açılışta otomatik alınır.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
    Text(when (val current = state) {
        UpdateState.Checking -> "Denetleniyor…"
        UpdateState.Current -> "Uygulama güncel."
        is UpdateState.Failed -> current.message
        else -> ""
    }, Modifier.semantics { liveRegion = LiveRegionMode.Polite }, style = MaterialTheme.typography.bodyMedium)
}
