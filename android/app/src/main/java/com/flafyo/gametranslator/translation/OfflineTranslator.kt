package com.flafyo.gametranslator.translation

import android.content.Context
import com.google.mlkit.common.model.DownloadConditions
import com.google.mlkit.nl.translate.TranslateLanguage
import com.google.mlkit.nl.translate.Translation
import com.google.mlkit.nl.translate.Translator
import com.google.mlkit.nl.translate.TranslatorOptions
import kotlinx.coroutines.tasks.await
import java.security.MessageDigest

/**
 * Translation resolver: built-in game glossary -> persistent translation cache
 * -> on-device ML Kit model. Network is needed only when the model is first
 * downloaded by Google Play services.
 */
class OfflineTranslator(context: Context) : AutoCloseable {
    private val preferences = context.applicationContext
        .getSharedPreferences("flafyo_translation_memory", Context.MODE_PRIVATE)

    private val userGlossaryPreferences = context.applicationContext
        .getSharedPreferences("flafyo_user_game_glossary", Context.MODE_PRIVATE)

    private val translator: Translator = Translation.getClient(
        TranslatorOptions.Builder()
            .setSourceLanguage(TranslateLanguage.ENGLISH)
            .setTargetLanguage(TranslateLanguage.ARABIC)
            .build()
    )

    private val gameGlossary = mapOf(
        "new game" to "لعبة جديدة",
        "continue" to "متابعة",
        "load game" to "تحميل اللعبة",
        "save game" to "حفظ اللعبة",
        "settings" to "الإعدادات",
        "resume" to "استئناف",
        "pause" to "إيقاف مؤقت",
        "game over" to "انتهت اللعبة",
        "mission complete" to "اكتملت المهمة",
        "mission failed" to "فشلت المهمة",
        "inventory" to "المخزون",
        "quest" to "مهمة",
        "objective" to "الهدف",
        "checkpoint" to "نقطة حفظ",
        "health" to "الصحة",
        "ammo" to "الذخيرة",
        "reload" to "إعادة التلقيم",
        "multiplayer" to "اللعب الجماعي"
    )

    suspend fun prepare() {
        translator.downloadModelIfNeeded(DownloadConditions.Builder().build()).await()
    }

    suspend fun translate(text: String): String {
        val clean = text.trim()
        if (clean.isBlank()) return ""
        val normalized = clean.lowercase().replace(Regex("\\s+"), " ").trim()
        // User terminology overrides built-in terms and cached machine translations.
        userGlossaryPreferences.getString(normalized, null)?.let { return it }
        gameGlossary[normalized]?.let { return it }

        val key = cacheKey(normalized)
        preferences.getString(CACHE_PREFIX + key, null)?.let { stored ->
            val separator = stored.indexOf('|')
            if (separator > 0) return stored.substring(separator + 1)
        }

        prepare()
        val translated = translator.translate(clean).await()
        if (translated.isNotBlank()) {
            preferences.edit()
                .putString(CACHE_PREFIX + key, "${System.currentTimeMillis()}|$translated")
                .apply()
            trimCacheIfNeeded()
        }
        return translated
    }

    private fun cacheKey(value: String): String =
        MessageDigest.getInstance("SHA-256")
            .digest(value.toByteArray(Charsets.UTF_8))
            .joinToString("") { "%02x".format(it) }

    private fun trimCacheIfNeeded() {
        val entries = preferences.all
            .filterKeys { it.startsWith(CACHE_PREFIX) }
            .mapNotNull { (key, value) ->
                val stored = value as? String ?: return@mapNotNull null
                val timestamp = stored.substringBefore('|').toLongOrNull() ?: 0L
                key to timestamp
            }
        if (entries.size <= MAX_CACHE_ENTRIES) return
        val removeCount = entries.size - MAX_CACHE_ENTRIES
        preferences.edit().also { editor ->
            entries.sortedBy { it.second }.take(removeCount).forEach { (key, _) ->
                editor.remove(key)
            }
        }.apply()
    }

    override fun close() {
        translator.close()
    }

    companion object {
        private const val CACHE_PREFIX = "translation_"
        private const val MAX_CACHE_ENTRIES = 500
    }
}
