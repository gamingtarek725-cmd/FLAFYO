package com.flafyo.gametranslator.ocr

import android.content.Context

object OcrEngineFactory {
    fun create(context: Context, id: OcrEngineId): OcrEngine = when (id) {
        OcrEngineId.ML_KIT -> MlKitOcrEngine.latin()
        OcrEngineId.ML_KIT_CHINESE -> MlKitOcrEngine.chinese()
        OcrEngineId.ML_KIT_JAPANESE -> MlKitOcrEngine.japanese()
        OcrEngineId.ML_KIT_KOREAN -> MlKitOcrEngine.korean()
        OcrEngineId.ML_KIT_DEVANAGARI -> MlKitOcrEngine.devanagari()
        OcrEngineId.TESSERACT -> TesseractOcrEngine(context.applicationContext)
        OcrEngineId.PADDLE -> error("PaddleOCR is not integrated in this build yet.")
    }
}
