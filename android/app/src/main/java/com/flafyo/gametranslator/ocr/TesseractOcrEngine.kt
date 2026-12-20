package com.flafyo.gametranslator.ocr

import android.content.Context
import android.graphics.Bitmap
import com.googlecode.tesseract.android.TessBaseAPI
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File

/**
 * Fully on-device OCR. Language data is intentionally kept outside the APK
 * and must be downloaded into files/tesseract/tessdata first.
 */
class TesseractOcrEngine(context: Context) : OcrEngine {
    override val id = OcrEngineId.TESSERACT
    private val dataRoot = File(context.filesDir, "tesseract")

    fun isLanguageInstalled(language: String): Boolean =
        File(File(dataRoot, "tessdata"), "$language.traineddata").isFile

    override suspend fun recognize(bitmap: Bitmap, language: String): OcrResult =
        withContext(Dispatchers.IO) {
            check(isLanguageInstalled(language)) {
                "ملف لغة Tesseract غير مثبت: $language. نزّل حزمة اللغة أولاً."
            }

            val api = TessBaseAPI()
            try {
                check(api.init(dataRoot.absolutePath, language)) {
                    "تعذر تشغيل Tesseract. تحقق من سلامة حزمة اللغة."
                }
                api.setImage(bitmap)
                OcrResult(api.getUTF8Text().orEmpty(), id)
            } finally {
                api.recycle()
            }
        }
}
