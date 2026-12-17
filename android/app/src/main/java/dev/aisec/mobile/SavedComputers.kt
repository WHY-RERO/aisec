package dev.aisec.mobile

import android.content.Context
import android.text.format.DateUtils
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.*
import androidx.compose.animation.fadeIn
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import org.json.JSONArray
import org.json.JSONObject

internal data class Computer(val id: String, val name: String, val favorite: Boolean, val key: String?, val pairedAt: Long, val alias: String = KEY_ALIAS)

internal class ComputerStore(context: Context) {
    private val preferences = context.getSharedPreferences("computer_directory", Context.MODE_PRIVATE)

    fun load(): List<Computer> {
        val rows = JSONArray(preferences.getString("computers", "[]"))
        return buildList {
            for (i in 0 until rows.length()) {
                val row = rows.optJSONObject(i) ?: continue
                val id = row.optString("id")
                val name = row.optString("name")
                val key = row.optString("key").ifBlank { null }
                if (id.isNotBlank() && name.isNotBlank())
                    add(Computer(id, name, row.optBoolean("favorite"), key, row.optLong("pairedAt"), row.optString("alias", KEY_ALIAS)))
            }
        }
    }

    fun save(computers: List<Computer>) {
        val rows = JSONArray()
        computers.forEach {
            rows.put(JSONObject().put("id", it.id).put("name", it.name).put("favorite", it.favorite)
                .put("key", it.key ?: "").put("pairedAt", it.pairedAt).put("alias", it.alias))
        }
        preferences.edit().putString("computers", rows.toString()).apply()
    }
}

internal fun List<Computer>.withPaired(computer: Computer): List<Computer> {
    val existing = firstOrNull { it.id == computer.id }
        ?: return this + computer
    return map { if (it.id == computer.id) computer.copy(name = existing.name, favorite = existing.favorite) else it }
}

@Composable
internal fun SavedComputers(
    computers: List<Computer>, update: (List<Computer>) -> Unit,
    seen: Map<String, Long?>, onConnect: (Computer) -> Unit, onRemoved: (Computer) -> Unit,
) {
    var search by rememberSaveable { mutableStateOf("") }
    var favoritesOnly by rememberSaveable { mutableStateOf(false) }
    var renaming by remember { mutableStateOf<Computer?>(null) }
    var removing by remember { mutableStateOf<Computer?>(null) }

    renaming?.let { target ->
        var name by remember(target.id) { mutableStateOf(target.name) }
        val trimmed = name.trim()
        val duplicate = computers.any { it.id != target.id && it.name.equals(trimmed, ignoreCase = true) }
        AlertDialog(onDismissRequest = { renaming = null }, title = { Text("Adı değiştir") },
            text = {
                OutlinedTextField(name, { name = it.take(60) }, singleLine = true,
                    label = { Text("Bilgisayar adı") }, isError = duplicate,
                    supportingText = { Text(if (duplicate) "Bu ad zaten kayıtlı." else "Ad yalnızca bu telefonda değişir.") })
            },
            confirmButton = {
                TextButton(enabled = trimmed.isNotEmpty() && !duplicate, onClick = {
                    update(computers.map { if (it.id == target.id) it.copy(name = trimmed) else it })
                    renaming = null
                }) { Text("Kaydet") }
            },
            dismissButton = { TextButton(onClick = { renaming = null }) { Text("Vazgeç") } })
    }
    removing?.let { target ->
        AlertDialog(onDismissRequest = { removing = null }, title = { Text("${target.name} kaldırılsın mı?") },
            text = { Text("Kayıt bu telefondan silinir ve bilgisayara bu telefonun erişimini kaldırması bildirilir. Bilgisayar o sırada kapalıysa Windows uygulamasından da kontrol edin.") },
            confirmButton = {
                TextButton(onClick = {
                    update(computers.filter { it.id != target.id })
                    onRemoved(target)
                    removing = null
                }) { Text("Kaldır") }
            },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("Vazgeç") } })
    }

    if (computers.isEmpty()) {
        GlassCard(Modifier.fillMaxWidth()) {
            val float = rememberInfiniteTransition(label = "float")
                .animateFloat(-6f, 6f, infiniteRepeatable(tween(2200, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "y")
            Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Image(painterResource(R.drawable.device_pair), contentDescription = null,
                    modifier = Modifier.height(110.dp).graphicsLayer { translationY = float.value.dp.toPx() })
                Text("Henüz eşleştirilmiş bilgisayar yok", style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center)
                Text("Windows'ta “Eşleştirme kodu oluştur”a basın, ardından Bilgisayar ekle ile QR kodu tarayın.",
                    style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
            }
        }
        return
    }
    OutlinedTextField(search, { search = it }, placeholder = { Text("Bilgisayar ara") },
        leadingIcon = { Icon(Icons.Default.Search, null) }, shape = RoundedCornerShape(18.dp),
        singleLine = true, modifier = Modifier.fillMaxWidth().semantics { contentDescription = "Bilgisayar ara" })
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        FilterChip(selected = favoritesOnly, onClick = { favoritesOnly = !favoritesOnly },
            leadingIcon = { Icon(if (favoritesOnly) Icons.Default.Star else Icons.Default.StarBorder, null, Modifier.size(18.dp)) },
            label = { Text("Yalnızca favoriler") }, shape = RoundedCornerShape(50))
    }
    val visible = computers.filter { it.name.contains(search.trim(), ignoreCase = true) && (!favoritesOnly || it.favorite) }
        .sortedWith(compareByDescending<Computer> { it.favorite }.thenBy(String.CASE_INSENSITIVE_ORDER) { it.name })
    if (visible.isEmpty()) Text("Eşleşen kayıt yok.", color = MaterialTheme.colorScheme.onSurfaceVariant)
    visible.forEachIndexed { index, computer ->
        key(computer.id) {
            val shown = remember { MutableTransitionState(false) }.apply { targetState = true }
            AnimatedVisibility(shown, enter = fadeIn(tween(400, delayMillis = 60 * index)) +
                slideInVertically(tween(450, delayMillis = 60 * index, easing = FastOutSlowInEasing)) { it / 3 }) {
                ComputerCard(computer, seen,
                    onConnect = { onConnect(computer) },
                    onFavorite = { update(computers.map { if (it.id == computer.id) it.copy(favorite = !it.favorite) else it }) },
                    onRename = { renaming = computer },
                    onRemove = { removing = computer })
            }
        }
    }
}

@Composable
private fun ComputerCard(
    computer: Computer, seen: Map<String, Long?>,
    onConnect: () -> Unit, onFavorite: () -> Unit, onRename: () -> Unit, onRemove: () -> Unit,
) {
    var menu by remember { mutableStateOf(false) }
    val since = seen[computer.id]
    val checking = computer.key != null && !seen.containsKey(computer.id)
    val online = since != null && since <= 15
    val tint = when {
        computer.key == null -> Brand.Warning
        online -> Brand.Online
        checking -> Brand.Cyan
        else -> Color(0xFF64748B)
    }
    GlassCard(Modifier.fillMaxWidth().animateContentSize(), padding = 16.dp) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(52.dp).clip(RoundedCornerShape(16.dp))
                .background(Brush.linearGradient(listOf(Brand.Blue.copy(alpha = 0.35f), Brand.Cyan.copy(alpha = 0.2f))))
                .border(1.dp, tint.copy(alpha = 0.5f), RoundedCornerShape(16.dp)), contentAlignment = Alignment.Center) {
                Icon(Icons.Default.DesktopWindows, null, tint = Color.White, modifier = Modifier.size(26.dp))
                Box(Modifier.align(Alignment.BottomEnd).offset(6.dp, 6.dp)) { PulseDot(tint, pulsing = online || checking, size = 8.dp) }
            }
            Column(Modifier.padding(start = 14.dp).weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(computer.name, style = MaterialTheme.typography.titleMedium, maxLines = 1,
                        overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                    if (computer.favorite) Icon(Icons.Default.Star, "Favori", tint = Brand.Warning, modifier = Modifier.padding(start = 6.dp).size(18.dp))
                }
                Text(when {
                    computer.key == null -> "Eşleştirilmemiş eski kayıt. Kaldırıp yeniden ekleyin."
                    checking -> "Durum denetleniyor…"
                    online -> "Çevrimiçi"
                    since != null -> "Çevrimdışı · son görülme " +
                        DateUtils.getRelativeTimeSpanString(System.currentTimeMillis() - since * 1000)
                    else -> "Çevrimdışı"
                }, color = if (online) Brand.Online else MaterialTheme.colorScheme.onSurfaceVariant,
                    style = MaterialTheme.typography.bodyMedium)
            }
            Box {
                IconButton(onClick = { menu = true }) { Icon(Icons.Default.MoreVert, "${computer.name} seçenekleri") }
                DropdownMenu(menu, { menu = false }) {
                    DropdownMenuItem(text = { Text(if (computer.favorite) "Favorilerden çıkar" else "Favorilere ekle") },
                        leadingIcon = { Icon(if (computer.favorite) Icons.Default.StarBorder else Icons.Default.Star, null) },
                        onClick = { menu = false; onFavorite() })
                    DropdownMenuItem(text = { Text("Adı değiştir") }, leadingIcon = { Icon(Icons.Default.Edit, null) },
                        onClick = { menu = false; onRename() })
                    DropdownMenuItem(text = { Text("Kaldır") }, leadingIcon = { Icon(Icons.Default.Delete, null, tint = Brand.Danger) },
                        onClick = { menu = false; onRemove() })
                }
            }
        }
        if (computer.key != null) {
            Spacer(Modifier.height(12.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Default.Fingerprint, null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(16.dp))
                Text(groups(computer.id.take(16)), Modifier.padding(start = 6.dp), fontFamily = FontFamily.Monospace,
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Spacer(Modifier.height(12.dp))
            if (online) GradientButton("Bağlan", onConnect, Modifier.fillMaxWidth(), icon = Icons.Default.PlayArrow)
            else OutlinedButton(onClick = onConnect, modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = RoundedCornerShape(18.dp)) {
                Text("Bağlanmayı dene")
            }
        }
    }
}
