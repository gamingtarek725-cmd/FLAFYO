package com.flafyo.gametranslator.ocr

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

data class LanguagePack(
    val code: String,
    val displayName: String,
    val downloadUrl: String,
    val sha256: String,
    val expectedBytes: Long
)

/**
 * Installs Tesseract traineddata files into app-private storage.
 * A pinned SHA-256 is mandatory: the file is never made visible to Tesseract
 * until its size and digest have both been checked.
 */
class TesseractLanguagePackManager(context: Context) {
    private companion object {
        val TRUSTED_DOWNLOAD_HOSTS = setOf(
            "github.com",
            "raw.githubusercontent.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        )
    }
    private val root = File(context.applicationContext.filesDir, "tesseract")
    private val tessdata = File(root, "tessdata")

    fun isInstalled(pack: LanguagePack): Boolean {
        val file = File(tessdata, "${pack.code}.traineddata")
        return file.isFile &&
            file.length() == pack.expectedBytes &&
            hasExpectedDigest(file, pack.sha256)
    }

    suspend fun install(pack: LanguagePack, onProgress: (Long, Long) -> Unit = { _, _ -> }) {
        require(pack.code.matches(Regex("[a-z_]{3,12}"))) { "Invalid language code" }
        require(pack.sha256.matches(Regex("[a-fA-F0-9]{64}"))) { "A valid SHA-256 is required" }
        val url = URL(pack.downloadUrl)
        require(url.protocol == "https" && url.host in TRUSTED_DOWNLOAD_HOSTS) {
            "Only trusted HTTPS model hosts are allowed"
        }

        withContext(Dispatchers.IO) {
            check(tessdata.exists() || tessdata.mkdirs()) { "Cannot create OCR data directory" }
            val temporary = File(tessdata, "${pack.code}.traineddata.download")
            val target = File(tessdata, "${pack.code}.traineddata")
            var connection: HttpURLConnection? = null
            try {
                connection = (url.openConnection() as HttpURLConnection).apply {
                    connectTimeout = 15_000
                    readTimeout = 30_000
                    instanceFollowRedirects = true
                    setRequestProperty("User-Agent", "FLAFYO-Game-Translator-Android")
                }
                connection.connect()
                val finalUrl = connection.url
                check(finalUrl.protocol == "https" && finalUrl.host in TRUSTED_DOWNLOAD_HOSTS) {
                    "Language pack redirected to an untrusted host"
                }
                check(connection.responseCode in 200..299) {
                    "Language pack download failed: HTTP ${connection.responseCode}"
                }
                val announced = connection.contentLengthLong
                if (announced > 0) check(announced == pack.expectedBytes) { "Unexpected language pack size" }

                val digest = MessageDigest.getInstance("SHA-256")
                var total = 0L
                connection.inputStream.use { input ->
                    FileOutputStream(temporary).use { output ->
                        val buffer = ByteArray(64 * 1024)
                        while (true) {
                            val count = input.read(buffer)
                            if (count < 0) break
                            total += count
                            check(total <= pack.expectedBytes) { "Language pack exceeds expected size" }
                            digest.update(buffer, 0, count)
                            output.write(buffer, 0, count)
                            onProgress(total, pack.expectedBytes)
                        }
                        output.fd.sync()
                    }
                }
                check(total == pack.expectedBytes) { "Incomplete language pack download" }
                val actual = digest.digest().joinToString("") { "%02x".format(it) }
                check(actual.equals(pack.sha256, ignoreCase = true)) { "Language pack checksum mismatch" }

                val backup = File(tessdata, "${pack.code}.traineddata.previous")
                if (backup.exists()) check(backup.delete()) { "Cannot clear previous language pack backup" }
                var previousMoved = false
                try {
                    if (target.exists()) {
                        check(target.renameTo(backup)) { "Cannot preserve old language pack" }
                        previousMoved = true
                    }
                    check(temporary.renameTo(target)) { "Cannot finalize language pack" }
                    backup.delete()
                } catch (installError: Throwable) {
                    if (!target.exists() && previousMoved && backup.exists() && !backup.renameTo(target)) {
                        installError.addSuppressed(IllegalStateException("Could not restore the previous language pack"))
                    }
                    throw installError
                }
            } catch (error: Throwable) {
                temporary.delete()
                throw error
            } finally {
                connection?.disconnect()
            }
        }
    }

    suspend fun remove(languageCode: String) = withContext(Dispatchers.IO) {
        require(languageCode.matches(Regex("[a-z_]{3,12}")))
        File(tessdata, "$languageCode.traineddata").let { file ->
            if (file.exists()) check(file.delete()) { "Could not delete language pack" }
        }
    }

    private fun hasExpectedDigest(file: File, expectedSha256: String): Boolean {
        if (!expectedSha256.matches(Regex("[a-fA-F0-9]{64}"))) return false
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().buffered().use { input ->
            val buffer = ByteArray(64 * 1024)
            while (true) {
                val count = input.read(buffer)
                if (count < 0) break
                digest.update(buffer, 0, count)
            }
        }
        val actual = digest.digest().joinToString("") { "%02x".format(it) }
        return actual.equals(expectedSha256, ignoreCase = true)
    }

    fun installedLanguages(): List<String> =
        tessdata.listFiles()?.filter {
            it.isFile && it.name.endsWith(".traineddata")
        }?.map { it.name.removeSuffix(".traineddata") }?.sorted().orEmpty()
}
