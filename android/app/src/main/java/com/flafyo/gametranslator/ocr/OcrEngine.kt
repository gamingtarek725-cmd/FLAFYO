package com.flafyo.gametranslator.ocr

import android.graphics.Bitmap

enum class OcrEngineId(val title: String, val description: String) {
    ML_KIT("Google ML Kit Latin", "تعرّف النصوص اللاتينية عبر خدمات Google Play"),
    ML_KIT_CHINESE("Google ML Kit Chinese", "تعرّف النصوص الصينية"),
    ML_KIT_JAPANESE("Google ML Kit Japanese", "تعرّف النصوص اليابانية"),
    ML_KIT_KOREAN("Google ML Kit Korean", "تعرّف النصوص الكورية"),
    ML_KIT_DEVANAGARI("Google ML Kit Devanagari", "تعرّف نصوص الديفاناغاري"),
    TESSERACT("Tesseract 5", "محرك محلي يدعم العربية ولغات أخرى بعد تنزيل ملفات اللغة"),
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
