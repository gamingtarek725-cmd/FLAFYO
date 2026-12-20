package com.flafyo.gametranslator.ocr

import android.graphics.Bitmap

enum class OcrEngineId(val title: String, val description: String) {
    ML_KIT("Google ML Kit", "سريع للنصوص اللاتينية — يحتاج خدمات Google Play وتنزيل نموذج"),
    TESSERACT("Tesseract 5", "محرك محلي يدعم العربية والإنجليزية بعد تنزيل ملفات اللغة"),
    PADDLE("PaddleOCR", "محرك إضافي مخطط له — غير متاح في هذا الإصدار")
}

data class OcrResult(
    val text: String,
    val engine: OcrEngineId
)

interface OcrEngine {
    val id: OcrEngineId
    suspend fun recognize(bitmap: Bitmap, language: String = "eng"): OcrResult
}
