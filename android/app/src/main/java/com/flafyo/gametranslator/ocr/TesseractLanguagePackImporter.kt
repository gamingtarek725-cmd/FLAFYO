package com.flafyo.gametranslator.ocr

import android.content.Context
import android.net.Uri
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.io.FileOutputStream

/**
 * Imports a user-selected .traineddata file through Android's Storage Access
 * Framework. The source is copied into app-private storage using an atomic
 * temporary file; no broad storage permission is required.
 *
 * Tesseract performs the definitive format validation when it initializes
 * the selected language. This importer only validates the code, extension,
 * non-empty content, and a conservative maximum file size.
 */
class TesseractLanguagePackImporter(context: Context) {
    private val resolver = context.applicationContext.contentResolver
    private val tessdata = File(context.applicationContext.filesDir, "tesseract/tessdata")

    suspend fun import(
        uri: Uri,
        languageCode: String,
        onProgress: (Long, Long?) -> Unit = { _, _ -> }
    ): File = withContext(Dispatchers.IO) {
        require(languageCode.matches(Regex("[a-z_]{3,12}"))) {
            "Invalid Tesseract language code"
        }

        val displayName = resolver.query(
            uri,
            arrayOf(android.provider.OpenableColumns.DISPLAY_NAME),
            null,
            null,
            null
        )?.use { cursor ->
            if (cursor.moveToFirst()) {
                cursor.getString(cursor.getColumnIndexOrThrow(android.provider.OpenableColumns.DISPLAY_NAME))
            } else null
        }.orEmpty()

        require(displayName.equals("$languageCode.traineddata", ignoreCase = true)) {
            "اختر ملف اللغة المطابق: $languageCode.traineddata"
        }

        val announcedSize = resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }
            ?.takeIf { it >= 0L }
        announcedSize?.let { size ->
            require(size in 1..MAX_PACK_BYTES) { "حجم ملف اللغة غير مقبول" }
        }

        check(tessdata.exists() || tessdata.mkdirs()) {
            "Cannot create OCR data directory"
        }

        val temporary = File(tessdata, "$languageCode.traineddata.importing")
        val target = File(tessdata, "$languageCode.traineddata")
        val backup = File(tessdata, "$languageCode.traineddata.previous")
        var previousMoved = false
        try {
            var total = 0L
            resolver.openInputStream(uri)?.use { input ->
                FileOutputStream(temporary).use { output ->
                    val buffer = ByteArray(64 * 1024)
                    while (true) {
                        val count = input.read(buffer)
                        if (count < 0) break
                        total += count
                        require(total <= MAX_PACK_BYTES) { "Language pack exceeds maximum size" }
                        output.write(buffer, 0, count)
                        onProgress(total, announcedSize)
                    }
                    output.fd.sync()
                }
            } ?: error("تعذر فتح ملف اللغة")

            require(total > 0L) { "ملف اللغة فارغ" }
            announcedSize?.let { require(total == it) { "ملف اللغة غير مكتمل" } }

            if (backup.exists()) check(backup.delete()) { "Cannot clear previous backup" }
            if (target.exists()) {
                check(target.renameTo(backup)) { "Cannot preserve previous language pack" }
                previousMoved = true
            }
            check(temporary.renameTo(target)) { "Cannot install language pack" }
            backup.delete()
            target
        } catch (error: Throwable) {
            temporary.delete()
            if (!target.exists() && previousMoved && backup.exists() && !backup.renameTo(target)) {
                error.addSuppressed(IllegalStateException("Could not restore the previous language pack"))
            }
            throw error
        }
    }

    companion object {
        const val MAX_PACK_BYTES = 100L * 1024L * 1024L
    }
}
