package dev.aisec.mobile

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

internal object SessionLog {
    private const val LIMIT = 100

    data class Entry(val at: Long, val computer: String, val event: String)

    @Synchronized
    fun add(context: Context, computer: String, event: String) {
        val preferences = context.getSharedPreferences("history", Context.MODE_PRIVATE)
        val rows = JSONArray(preferences.getString("events", "[]"))
        rows.put(JSONObject().put("at", System.currentTimeMillis()).put("computer", computer).put("event", event))
        val kept = JSONArray()
        for (i in maxOf(0, rows.length() - LIMIT) until rows.length()) kept.put(rows.get(i))
        preferences.edit().putString("events", kept.toString()).apply()
    }

    fun recent(context: Context): List<Entry> {
        val rows = JSONArray(context.getSharedPreferences("history", Context.MODE_PRIVATE).getString("events", "[]"))
        return (rows.length() - 1 downTo 0).mapNotNull { rows.optJSONObject(it) }
            .map { Entry(it.optLong("at"), it.optString("computer"), it.optString("event")) }
    }
}
