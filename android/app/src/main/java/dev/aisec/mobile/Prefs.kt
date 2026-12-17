package dev.aisec.mobile

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.setValue

internal enum class ThemeMode(val label: String) { System("Sistem"), Dark("Koyu"), Light("Açık") }

internal enum class Quality(val label: String, val width: Int, val level: Int) {
    Low("Düşük · hızlı", 960, 40), Medium("Orta", 1280, 55), High("Yüksek", 1920, 70)
}

internal class Prefs private constructor(context: Context) {
    private val store = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    var theme by mutableStateOf(enumOr(store.getString("theme", null), ThemeMode.System))
        private set
    var quality by mutableStateOf(enumOr(store.getString("quality", null), Quality.Medium))
        private set
    var mouseMode by mutableStateOf(store.getBoolean("mouse_mode", false))
        private set
    var reconnect by mutableIntStateOf(store.getInt("reconnect", 0))
        private set
    var autoUpdate by mutableStateOf(store.getBoolean("auto_update", true))
        private set
    var requireUnlock by mutableStateOf(store.getBoolean("require_unlock", false))
        private set
    var gestureHelpSeen by mutableStateOf(store.getBoolean("gesture_help_seen", false))
        private set

    fun theme(value: ThemeMode) { theme = value; store.edit().putString("theme", value.name).apply() }
    fun quality(value: Quality) { quality = value; store.edit().putString("quality", value.name).apply() }
    fun mouseMode(value: Boolean) { mouseMode = value; store.edit().putBoolean("mouse_mode", value).apply() }
    fun reconnect(value: Int) { reconnect = value; store.edit().putInt("reconnect", value).apply() }
    fun autoUpdate(value: Boolean) { autoUpdate = value; store.edit().putBoolean("auto_update", value).apply() }
    fun requireUnlock(value: Boolean) { requireUnlock = value; store.edit().putBoolean("require_unlock", value).apply() }
    fun gestureHelpSeen() { gestureHelpSeen = true; store.edit().putBoolean("gesture_help_seen", true).apply() }

    companion object {
        @Volatile private var instance: Prefs? = null
        fun get(context: Context): Prefs = instance ?: synchronized(this) {
            instance ?: Prefs(context.applicationContext).also { instance = it }
        }

        private inline fun <reified T : Enum<T>> enumOr(name: String?, fallback: T): T =
            enumValues<T>().firstOrNull { it.name == name } ?: fallback
    }
}
