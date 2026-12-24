package com.flafyo.gametranslator

import android.graphics.BitmapFactory
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.flafyo.gametranslator.ocr.MlKitOcrEngine
import com.flafyo.gametranslator.ocr.OcrEngineFactory
import com.flafyo.gametranslator.ocr.OcrEngineId
import com.flafyo.gametranslator.translation.OfflineTranslator
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * On-device text and image tools. Image OCR uses the same selected OCR provider
 * as live capture; the current translation model is English -> Arabic.
 */
@Composable
internal fun ImageTextTools(
    selectedEngine: String,
    selectedLanguage: String,
    onRecognized: (String) -> Unit,
    onTranslated: (String) -> Unit,
    onStatus: (String) -> Unit,
    onHistory: (String, String) -> Unit
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val translator = remember(context) { OfflineTranslator(context.applicationContext) }
    DisposableEffect(translator) {
        onDispose { translator.close() }
    }

    var inputText by remember { mutableStateOf("") }
    var toolStatus by remember { mutableStateOf("يمكنك ترجمة نص مكتوب أو استخراج النص من صورة.") }
    var working by remember { mutableStateOf(false) }

    val imagePicker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.GetContent()
    ) { uri ->
        if (uri == null) {
            toolStatus = "لم يتم اختيار صورة."
            return@rememberLauncherForActivityResult
        }
        scope.launch {
            working = true
            toolStatus = "جارٍ قراءة الصورة..."
            try {
                val bitmap = withContext(Dispatchers.IO) {
                    decodeImageForOcr(context, uri)
                }
                val engineId = runCatching { OcrEngineId.valueOf(selectedEngine) }
                    .getOrDefault(OcrEngineId.ML_KIT)
                val engine = OcrEngineFactory.create(context, engineId)
                try {
                    val result = engine.recognize(bitmap, selectedLanguage)
                    val extracted = result.text.trim()
                    onRecognized(extracted)
                    if (extracted.isBlank()) {
                        toolStatus = "لم يتم العثور على نص واضح في الصورة."
                    } else if (selectedLanguage == "eng") {
                        val translated = translator.translate(extracted)
                        onTranslated(translated)
                        onHistory(extracted, translated)
                        toolStatus = "تم استخراج النص وترجمته دون اتصال بعد تجهيز النموذج."
                    } else {
                        toolStatus = "تم استخراج النص. الترجمة الآلية الحالية متاحة من الإنجليزية إلى العربية فقط."
                    }
                } finally {
                    if (engine is MlKitOcrEngine) engine.close()
                    bitmap.recycle()
                }
            } catch (error: Exception) {
                toolStatus = error.message ?: "حدث خطأ أثناء معالجة الصورة."
                onStatus(toolStatus)
            } finally {
                working = false
            }
        }
    }

    Surface(
        color = androidx.compose.material3.MaterialTheme.colorScheme.surface,
        shape = RoundedCornerShape(16.dp),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            Text("أدوات النصوص والصور", fontSize = 16.sp)
            OutlinedTextField(
                value = inputText,
                onValueChange = { inputText = it },
                label = { Text("اكتب نصًا بالإنجليزية لترجمته") },
                modifier = Modifier.fillMaxWidth(),
                minLines = 2,
                maxLines = 5
            )
            Button(
                onClick = {
                    scope.launch {
                        working = true
                        toolStatus = "جارٍ تجهيز الترجمة..."
                        try {
                            val translated = translator.translate(inputText)
                            onTranslated(translated)
                            onHistory(inputText, translated)
                            toolStatus = "اكتملت الترجمة."
                        } catch (error: Exception) {
                            toolStatus = error.message ?: "تعذرت الترجمة."
                            onStatus(toolStatus)
                        } finally {
                            working = false
                        }
                    }
                },
                enabled = !working && inputText.isNotBlank(),
                modifier = Modifier.fillMaxWidth().height(46.dp),
                shape = RoundedCornerShape(12.dp),
                colors = ButtonDefaults.buttonColors()
            ) { Text("ترجمة النص إلى العربية") }

            Button(
                onClick = { imagePicker.launch("image/*") },
                enabled = !working,
                modifier = Modifier.fillMaxWidth().height(46.dp),
                shape = RoundedCornerShape(12.dp)
            ) { Text("اختيار صورة واستخراج النص OCR") }

            Text(toolStatus, fontSize = 12.sp)
        }
    }
}


/** Decode large photos at a bounded resolution to avoid exhausting low-memory phones. */
private fun decodeImageForOcr(context: android.content.Context, uri: android.net.Uri): android.graphics.Bitmap {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    context.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, bounds) }
        ?: error("تعذر فتح الصورة المحددة.")
    check(bounds.outWidth > 0 && bounds.outHeight > 0) { "ملف الصورة غير صالح." }

    var sample = 1
    while (bounds.outWidth / sample > 2400 ||
        bounds.outHeight / sample > 2400 ||
        (bounds.outWidth.toLong() / sample) * (bounds.outHeight.toLong() / sample) > 12_000_000L
    ) {
        sample *= 2
    }
    val options = BitmapFactory.Options().apply {
        inSampleSize = sample
        inPreferredConfig = android.graphics.Bitmap.Config.ARGB_8888
    }
    return context.contentResolver.openInputStream(uri)?.use {
        BitmapFactory.decodeStream(it, null, options)
    } ?: error("تعذر فك ترميز الصورة.")
}
