package com.flafyo.gametranslator

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.provider.OpenableColumns
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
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
import org.xmlpull.v1.XmlPullParser
import org.xmlpull.v1.XmlPullParserFactory
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.util.zip.ZipInputStream

/** Reads TXT/DOCX and OCRs PDF pages locally, with limits for low-memory phones. */
@Composable
internal fun DocumentTextTools(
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
    DisposableEffect(translator) { onDispose { translator.close() } }

    var documentUri by remember { mutableStateOf<Uri?>(null) }
    var documentName by remember { mutableStateOf("") }
    var extractedText by remember { mutableStateOf("") }
    var translatedText by remember { mutableStateOf("") }
    var status by remember { mutableStateOf("يدعم TXT وDOCX وPDF النصي أو الممسوح ضوئياً.") }
    var working by remember { mutableStateOf(false) }

    val openDocument = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        documentUri = uri
        extractedText = ""
        translatedText = ""
        documentName = uri?.let { queryDisplayName(context, it) }.orEmpty()
        status = if (uri == null) "لم يتم اختيار مستند." else "تم اختيار $documentName. اضغط استخراج النص."
    }

    val saveDocument = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("text/plain")) { uri ->
        if (uri != null) scope.launch {
            try {
                withContext(Dispatchers.IO) {
                    context.contentResolver.openOutputStream(uri, "wt")?.bufferedWriter(Charsets.UTF_8)?.use {
                        it.write(translatedText)
                    } ?: error("تعذر إنشاء ملف الإخراج.")
                }
                status = "تم حفظ الترجمة في ملف نصي."
            } catch (error: Exception) {
                status = error.message ?: "تعذر حفظ الملف."
            }
        }
    }

    Surface(
        color = androidx.compose.material3.MaterialTheme.colorScheme.surface,
        shape = RoundedCornerShape(16.dp),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(9.dp)) {
            Text("ترجمة المستندات", fontSize = 16.sp)
            Text("TXT وDOCX: استخراج مباشر. PDF: تحويل الصفحات إلى صور ثم OCR محلي. الحد الأقصى 20 صفحة.", fontSize = 11.sp)
            Button(
                onClick = { openDocument.launch(arrayOf("text/plain", "application/pdf", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")) },
                enabled = !working,
                modifier = Modifier.fillMaxWidth().height(44.dp),
                shape = RoundedCornerShape(12.dp)
            ) { Text(if (documentName.isBlank()) "اختيار مستند" else "تغيير المستند") }
            if (documentName.isNotBlank()) Text(documentName, fontSize = 11.sp)

            Button(
                onClick = {
                    val uri = documentUri ?: return@Button
                    scope.launch {
                        working = true
                        status = "جارٍ استخراج النص..."
                        try {
                            val result = withContext(Dispatchers.IO) {
                                when (documentName.substringAfterLast('.', "").lowercase()) {
                                    "txt" -> readTextFile(context, uri)
                                    "docx" -> readDocx(context, uri)
                                    "pdf" -> readPdfWithOcr(context, uri, selectedEngine, selectedLanguage)
                                    else -> error("الصيغ المدعومة: TXT وDOCX وPDF.")
                                }
                            }.trim()
                            extractedText = result
                            onRecognized(result)
                            status = if (result.isBlank()) "لم يتم العثور على نص قابل للاستخراج." else "تم استخراج \${result.length} حرفاً."
                        } catch (error: Exception) {
                            status = error.message ?: "فشل استخراج المستند."
                            onStatus(status)
                        } finally {
                            working = false
                        }
                    }
                },
                enabled = !working && documentUri != null,
                modifier = Modifier.fillMaxWidth().height(44.dp),
                shape = RoundedCornerShape(12.dp)
            ) { Text(if (working) "جارٍ المعالجة..." else "استخراج النص") }

            Button(
                onClick = {
                    if (extractedText.isBlank()) return@Button
                    if (selectedLanguage != "eng") {
                        status = "الترجمة الحالية متاحة من الإنجليزية إلى العربية فقط. غيّر لغة OCR إلى الإنجليزية."
                        return@Button
                    }
                    scope.launch {
                        working = true
                        status = "جارٍ ترجمة المستند..."
                        try {
                            val paragraphs = extractedText.replace("\r\n", "\n")
                                .split(Regex("\n{2,}")).map { it.trim() }.filter { it.isNotBlank() }
                            val output = ArrayList<String>(paragraphs.size)
                            paragraphs.forEachIndexed { index, paragraph ->
                                output += splitForTranslation(paragraph).map { translator.translate(it) }.joinToString(" ")
                                status = "ترجمة الفقرات: \${index + 1}/\${paragraphs.size}"
                            }
                            translatedText = output.joinToString("\n\n")
                            onTranslated(translatedText)
                            onHistory(extractedText, translatedText)
                            status = "اكتملت ترجمة المستند."
                        } catch (error: Exception) {
                            status = error.message ?: "فشلت ترجمة المستند."
                            onStatus(status)
                        } finally {
                            working = false
                        }
                    }
                },
                enabled = !working && extractedText.isNotBlank(),
                modifier = Modifier.fillMaxWidth().height(44.dp),
                shape = RoundedCornerShape(12.dp)
            ) { Text("ترجمة المستند إلى العربية") }

            if (translatedText.isNotBlank()) {
                OutlinedTextField(
                    value = translatedText,
                    onValueChange = { translatedText = it },
                    readOnly = true,
                    label = { Text("النص المترجم") },
                    modifier = Modifier.fillMaxWidth(),
                    minLines = 3,
                    maxLines = 8
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                    Button(onClick = { saveDocument.launch("FLAFYO-document-translation.txt") }, enabled = !working, modifier = Modifier.weight(1f)) {
                        Text("حفظ TXT")
                    }
                    Button(
                        onClick = {
                            val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as android.content.ClipboardManager
                            clipboard.setPrimaryClip(android.content.ClipData.newPlainText("FLAFYO translation", translatedText))
                            status = "تم نسخ الترجمة."
                        },
                        enabled = !working,
                        modifier = Modifier.weight(1f)
                    ) { Text("نسخ الترجمة") }
                }
            }
            Text(status, fontSize = 11.sp)
        }
    }
}

private fun queryDisplayName(context: Context, uri: Uri): String {
    context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
        if (cursor.moveToFirst()) {
            val index = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
            if (index >= 0) return cursor.getString(index) ?: "document"
        }
    }
    return uri.lastPathSegment?.substringAfterLast('/') ?: "document"
}

private fun readTextFile(context: Context, uri: Uri): String {
    return context.contentResolver.openInputStream(uri)?.use { input ->
        val output = ByteArrayOutputStream()
        val buffer = ByteArray(16 * 1024)
        var total = 0
        while (true) {
            val count = input.read(buffer)
            if (count < 0) break
            total += count
            check(total <= 2 * 1024 * 1024) { "الملف النصي أكبر من الحد المسموح (2 ميجابايت)." }
            output.write(buffer, 0, count)
        }
        output.toByteArray().toString(Charsets.UTF_8)
    } ?: error("تعذر قراءة الملف النصي.")
}

private fun readDocx(context: Context, uri: Uri): String {
    return context.contentResolver.openInputStream(uri)?.use { source ->
        ZipInputStream(source).use { zip ->
            var xml: ByteArray? = null
            while (true) {
                val entry = zip.nextEntry ?: break
                if (entry.name == "word/document.xml") {
                    val output = ByteArrayOutputStream()
                    val buffer = ByteArray(16 * 1024)
                    var total = 0
                    while (true) {
                        val count = zip.read(buffer)
                        if (count < 0) break
                        total += count
                        check(total <= 10 * 1024 * 1024) { "محتوى DOCX أكبر من الحد المسموح." }
                        output.write(buffer, 0, count)
                    }
                    xml = output.toByteArray()
                    break
                }
                zip.closeEntry()
            }
            val bytes = xml ?: error("ملف DOCX لا يحتوي على مستند Word قابل للقراءة.")
            val parser = XmlPullParserFactory.newInstance().newPullParser()
            parser.setFeature(XmlPullParser.FEATURE_PROCESS_DOCDECL, false)
            parser.setFeature(XmlPullParser.FEATURE_PROCESS_NAMESPACES, true)
            parser.setInput(ByteArrayInputStream(bytes), "UTF-8")
            val paragraphs = mutableListOf<String>()
            val current = StringBuilder()
            var event = parser.eventType
            while (event != XmlPullParser.END_DOCUMENT) {
                when (event) {
                    XmlPullParser.START_TAG -> if (parser.name == "p") current.clear()
                    XmlPullParser.TEXT -> current.append(parser.text)
                    XmlPullParser.END_TAG -> if (parser.name == "p") {
                        current.toString().trim().takeIf { it.isNotBlank() }?.let(paragraphs::add)
                        current.clear()
                    }
                }
                event = parser.next()
            }
            paragraphs.joinToString("\n\n")
        }
    } ?: error("تعذر فتح مستند DOCX.")
}

private suspend fun readPdfWithOcr(context: Context, uri: Uri, engineName: String, language: String): String {
    val descriptor = context.contentResolver.openFileDescriptor(uri, "r") ?: error("تعذر فتح ملف PDF.")
    return descriptor.use { pfd ->
        PdfRenderer(pfd).use { renderer ->
            require(renderer.pageCount <= 20) { "هذا الإصدار يعالج حتى 20 صفحة PDF في العملية الواحدة." }
            val engineId = runCatching { OcrEngineId.valueOf(engineName) }.getOrDefault(OcrEngineId.ML_KIT)
            val engine = OcrEngineFactory.create(context, engineId)
            try {
                val pages = mutableListOf<String>()
                for (index in 0 until renderer.pageCount) {
                    renderer.openPage(index).use { page ->
                        val scale = minOf(1.8, 1800.0 / maxOf(page.width, page.height).toDouble())
                        val bitmap = Bitmap.createBitmap(
                            (page.width * scale).toInt().coerceAtLeast(1),
                            (page.height * scale).toInt().coerceAtLeast(1),
                            Bitmap.Config.ARGB_8888
                        )
                        try {
                            Canvas(bitmap).drawColor(Color.WHITE)
                            page.render(bitmap, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                            val result = engine.recognize(bitmap, language).text.trim()
                            if (result.isNotBlank()) pages += "صفحة \${index + 1}\n$result"
                        } finally {
                            bitmap.recycle()
                        }
                    }
                }
                pages.joinToString("\n\n")
            } finally {
                if (engine is MlKitOcrEngine) engine.close()
            }
        }
    }
}

internal fun splitForTranslation(text: String, maxLength: Int = 600): List<String> {
    val remaining = text.trim()
    if (remaining.isBlank()) return emptyList()
    require(maxLength > 0) { "maxLength must be positive" }
    if (remaining.length <= maxLength) return listOf(remaining)
    val result = mutableListOf<String>()
    var rest = remaining
    while (rest.length > maxLength) {
        var cut = rest.lastIndexOf(' ', maxLength)
        if (cut < maxLength / 2) cut = maxLength
        result += rest.substring(0, cut).trim()
        rest = rest.substring(cut).trim()
    }
    if (rest.isNotBlank()) result += rest
    return result
}
