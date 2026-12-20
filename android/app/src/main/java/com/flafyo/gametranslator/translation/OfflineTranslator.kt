package com.flafyo.gametranslator.translation

import com.google.mlkit.common.model.DownloadConditions
import com.google.mlkit.nl.translate.TranslateLanguage
import com.google.mlkit.nl.translate.Translation
import com.google.mlkit.nl.translate.Translator
import com.google.mlkit.nl.translate.TranslatorOptions
import kotlinx.coroutines.tasks.await

/**
 * On-device English-to-Arabic translation.
 * ML Kit downloads its translation model on first use; subsequent translations
 * run locally while the model remains installed by Google Play services.
 */
class OfflineTranslator : AutoCloseable {
    private val translator: Translator = Translation.getClient(
        TranslatorOptions.Builder()
            .setSourceLanguage(TranslateLanguage.ENGLISH)
            .setTargetLanguage(TranslateLanguage.ARABIC)
            .build()
    )

    suspend fun prepare() {
        translator.downloadModelIfNeeded(DownloadConditions.Builder().build()).await()
    }

    suspend fun translate(text: String): String {
        if (text.isBlank()) return ""
        prepare()
        return translator.translate(text).await()
    }

    override fun close() {
        translator.close()
    }
}
