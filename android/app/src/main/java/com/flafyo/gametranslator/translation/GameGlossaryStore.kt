package com.flafyo.gametranslator.translation

import android.content.Context

/**
 * User-owned game terminology. Values are stored locally and never uploaded.
 */
object GameGlossaryStore {
    private const val PREFS = "flafyo_user_game_glossary"
    private const val MAX_ENTRIES = 300

    fun load(context: Context): Map<String, String> {
        return context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .all.mapNotNull { (key, value) ->
                val translation = value as? String ?: return@mapNotNull null
                if (key.isBlank() || translation.isBlank()) null else key to translation
            }.toMap()
    }

    fun save(context: Context, entries: Map<String, String>) {
        val cleaned = entries.mapNotNull { (source, target) ->
            val key = normalize(source)
            val value = target.trim()
            if (key.isBlank() || value.isBlank()) null else key to value
        }.take(MAX_ENTRIES)
        val prefs = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        prefs.edit().clear().also { editor ->
            cleaned.forEach { (source, target) -> editor.putString(source, target) }
        }.apply()
    }

    fun normalize(value: String): String =
        value.trim().lowercase().replace(Regex("\\s+"), " ")
}
