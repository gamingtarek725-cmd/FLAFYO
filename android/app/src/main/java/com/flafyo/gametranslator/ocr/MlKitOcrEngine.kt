package com.flafyo.gametranslator.ocr

import android.graphics.Bitmap
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Uses the Play-services delivered Latin recognizer.
 * The first use may require Google Play services to download its model.
 */
class MlKitOcrEngine : OcrEngine {
    override val id = OcrEngineId.ML_KIT

    override suspend fun recognize(bitmap: Bitmap, language: String): OcrResult =
        suspendCancellableCoroutine { continuation ->
            val recognizer = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS)
            val task = recognizer.process(InputImage.fromBitmap(bitmap, 0))

            task.addOnSuccessListener { result ->
                if (continuation.isActive) {
                    continuation.resume(OcrResult(result.text, id))
                }
                recognizer.close()
            }.addOnFailureListener { error ->
                if (continuation.isActive) continuation.resumeWithException(error)
                recognizer.close()
            }

            continuation.invokeOnCancellation { recognizer.close() }
        }
}
