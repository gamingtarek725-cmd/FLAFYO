package com.flafyo.gametranslator

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

data class GameProfile(
    val name: String,
    val ocrEngine: String,
    val ocrLanguage: String,
    val centerOnly: Boolean,
    val freeformRegion: Boolean
)

/** Small, private on-device game profile store. */
object GameProfileStore {
    private const val PREFS = "flafyo_game_profiles"
    private const val KEY_PROFILES = "profiles"
    private const val MAX_PROFILES = 30

    fun load(context: Context): List<GameProfile> {
        val raw = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .getString(KEY_PROFILES, "[]") ?: "[]"
        return runCatching {
            val array = JSONArray(raw)
            (0 until array.length()).mapNotNull { index ->
                val item = array.optJSONObject(index) ?: return@mapNotNull null
                val name = item.optString("name").trim()
                val engine = item.optString("engine", "ML_KIT")
                val language = item.optString("language", "eng")
                if (name.isBlank()) null else GameProfile(
                    name = name,
                    ocrEngine = engine,
                    ocrLanguage = language,
                    centerOnly = item.optBoolean("centerOnly", false),
                    freeformRegion = item.optBoolean("freeformRegion", false)
                )
            }
        }.getOrDefault(emptyList())
    }

    fun save(context: Context, profile: GameProfile): List<GameProfile> {
        val cleanName = profile.name.trim().take(40)
        require(cleanName.isNotBlank()) { "اكتب اسم اللعبة أولاً." }
        val updated = load(context).filterNot { it.name.equals(cleanName, ignoreCase = true) }
            .toMutableList()
        updated.add(0, profile.copy(name = cleanName))
        val bounded = updated.take(MAX_PROFILES)
        val array = JSONArray()
        bounded.forEach { item ->
            array.put(
                JSONObject()
                    .put("name", item.name)
                    .put("engine", item.ocrEngine)
                    .put("language", item.ocrLanguage)
                    .put("centerOnly", item.centerOnly)
                    .put("freeformRegion", item.freeformRegion)
            )
        }
        check(context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .edit().putString(KEY_PROFILES, array.toString()).commit()) {
            "تعذر حفظ إعدادات اللعبة."
        }
        return bounded
    }

    fun delete(context: Context, name: String): List<GameProfile> {
        val updated = load(context).filterNot { it.name == name }
        val array = JSONArray()
        updated.forEach { item ->
            array.put(
                JSONObject()
                    .put("name", item.name)
                    .put("engine", item.ocrEngine)
                    .put("language", item.ocrLanguage)
                    .put("centerOnly", item.centerOnly)
                    .put("freeformRegion", item.freeformRegion)
            )
        }
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .edit().putString(KEY_PROFILES, array.toString()).apply()
        return updated
    }
}
