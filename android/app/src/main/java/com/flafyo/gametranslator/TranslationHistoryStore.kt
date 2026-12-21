package com.flafyo.gametranslator

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

/** Private on-device history, limited to the newest 100 successful translations. */
object TranslationHistoryStore {
    private const val PREFS = "flafyo_translation_history"
    private const val KEY_ITEMS = "items"
    private const val MAX_ITEMS = 100

    fun load(context: Context): List<String> {
        val raw = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .getString(KEY_ITEMS, "[]") ?: "[]"
        return runCatching {
            val array = JSONArray(raw)
            (0 until array.length()).mapNotNull { index ->
                array.optJSONObject(index)?.let { item ->
                    val source = item.optString("source").trim()
                    val translated = item.optString("translated").trim()
                    if (source.isBlank() || translated.isBlank()) null
                    else "$source\n↓\n$translated"
                }
            }
        }.getOrDefault(emptyList())
    }

    fun add(context: Context, source: String, translated: String) {
        val cleanSource = source.trim()
        val cleanTranslation = translated.trim()
        if (cleanSource.isBlank() || cleanTranslation.isBlank()) return
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val old = runCatching { JSONArray(prefs.getString(KEY_ITEMS, "[]") ?: "[]") }
            .getOrDefault(JSONArray())
        val next = JSONArray()
        next.put(JSONObject().put("source", cleanSource).put("translated", cleanTranslation)
            .put("savedAt", System.currentTimeMillis()))
        for (index in 0 until old.length()) {
            val item = old.optJSONObject(index) ?: continue
            if (item.optString("source") == cleanSource &&
                item.optString("translated") == cleanTranslation) continue
            if (next.length() >= MAX_ITEMS) break
            next.put(item)
        }
        prefs.edit().putString(KEY_ITEMS, next.toString()).apply()
    }

    fun clear(context: Context) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().remove(KEY_ITEMS).apply()
    }
}
