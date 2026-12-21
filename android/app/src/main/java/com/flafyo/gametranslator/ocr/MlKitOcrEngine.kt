package com.flafyo.gametranslator.ocr

import android.graphics.Bitmap
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.TextRecognizer
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import com.google.mlkit.vision.text.chinese.ChineseTextRecognizerOptions
import com.google.mlkit.vision.text.japanese.JapaneseTextRecognizerOptions
import com.google.mlkit.vision.text.korean.KoreanTextRecognizerOptions
import com.google.mlkit.vision.text.devanagari.DevanagariTextRecognizerOptions
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * ML Kit recognizer wrapper. Script-specific models are delivered by Google Play
 * services; first use may require a model download. Arabic uses Tesseract instead.
 */
class MlKitOcrEngine(
    override val id: OcrEngineId,
    private val recognizer: TextRecognizer
) : OcrEngine {
    override suspend fun recognize(bitmap: Bitmap, language: String): OcrResult =
        suspendCancellableCoroutine { continuation ->
            val task = recognizer.process(InputImage.fromBitmap(bitmap, 0))
            task.addOnSuccessListener { result ->
                if (continuation.isActive) continuation.resume(OcrResult(result.text, id))
            }.addOnFailureListener { error ->
                if (continuation.isActive) continuation.resumeWithException(error)
            }
            continuation.invokeOnCancellation { recognizer.close() }
        }

    fun close() = recognizer.close()

    companion object {
        fun latin() = MlKitOcrEngine(
            OcrEngineId.ML_KIT,
            TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS)
        )
        fun chinese() = MlKitOcrEngine(
            OcrEngineId.ML_KIT_CHINESE,
            TextRecognition.getClient(ChineseTextRecognizerOptions.Builder().build())
        )
        fun japanese() = MlKitOcrEngine(
            OcrEngineId.ML_KIT_JAPANESE,
            TextRecognition.getClient(JapaneseTextRecognizerOptions.Builder().build())
        )
        fun korean() = MlKitOcrEngine(
            OcrEngineId.ML_KIT_KOREAN,
            TextRecognition.getClient(KoreanTextRecognizerOptions.Builder().build())
        )
        fun devanagari() = MlKitOcrEngine(
            OcrEngineId.ML_KIT_DEVANAGARI,
            TextRecognition.getClient(DevanagariTextRecognizerOptions.Builder().build())
        )
    }
}
