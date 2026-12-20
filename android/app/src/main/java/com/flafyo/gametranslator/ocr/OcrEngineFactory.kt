package com.flafyo.gametranslator.ocr

import android.content.Context

object OcrEngineFactory {
    fun create(context: Context, id: OcrEngineId): OcrEngine = when (id) {
        OcrEngineId.ML_KIT -> MlKitOcrEngine()
        OcrEngineId.TESSERACT -> TesseractOcrEngine(context.applicationContext)
        OcrEngineId.PADDLE -> error("PaddleOCR is not integrated in this build yet.")
    }
}
