package com.flafyo.gametranslator

import android.app.Activity
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.projection.MediaProjectionManager
import android.net.Uri
import android.provider.Settings
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.flafyo.gametranslator.capture.ScreenCaptureService
import com.flafyo.gametranslator.ocr.OcrEngineId

class MainActivity : ComponentActivity() {
    private val captureStatus = mutableStateOf("التقاط الشاشة متوقف")
    private val recognizedText = mutableStateOf("النص المستخرج من الشاشة سيظهر هنا بعد بدء الالتقاط.")
    private val translatedText = mutableStateOf("الترجمة العربية ستظهر هنا بعد تجهيز نموذج الترجمة.")
    private val ocrStatus = mutableStateOf("في انتظار إطار الشاشة الأول")
    private val centerRegion = mutableStateOf(false)

    private val ocrReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action != ScreenCaptureService.ACTION_OCR_RESULT) return
            val error = intent.getStringExtra(ScreenCaptureService.EXTRA_OCR_ERROR)
            val text = intent.getStringExtra(ScreenCaptureService.EXTRA_OCR_TEXT).orEmpty()
            val engine = intent.getStringExtra(ScreenCaptureService.EXTRA_OCR_ENGINE)
            val translated = intent.getStringExtra(ScreenCaptureService.EXTRA_TRANSLATED_TEXT)
            if (translated != null) translatedText.value = translated
            if (error != null) {
                ocrStatus.value = "خطأ OCR: $error"
            } else {
                recognizedText.value = text.ifBlank { "لم يتم العثور على نص في الإطار الحالي." }
                ocrStatus.value = "المحرك: ${engine ?: "غير معروف"}"
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        ContextCompat.registerReceiver(
            this,
            ocrReceiver,
            IntentFilter(ScreenCaptureService.ACTION_OCR_RESULT),
            ContextCompat.RECEIVER_NOT_EXPORTED
        )

        val preferences = getSharedPreferences(ScreenCaptureService.PREFS_NAME, Context.MODE_PRIVATE)
        val initialEngine = preferences.getString(
            ScreenCaptureService.KEY_ENGINE,
            OcrEngineId.ML_KIT.name
        ) ?: OcrEngineId.ML_KIT.name
        val initialLanguage = preferences.getString(ScreenCaptureService.KEY_LANGUAGE, "eng") ?: "eng"

        setContent {
            FlafyoAndroidTheme {
                OcrSetupScreen(
                    initialEngine = initialEngine,
                    initialLanguage = initialLanguage,
                    initialCenterRegion = preferences.getBoolean(ScreenCaptureService.KEY_CENTER_REGION, false),
                    captureStatus = captureStatus.value,
                    ocrStatus = ocrStatus.value,
                    recognizedText = recognizedText.value,
                    translatedText = translatedText.value,
                    onEngineSelected = { engine ->
                        preferences.edit().putString(ScreenCaptureService.KEY_ENGINE, engine).apply()
                    },
                    onLanguageSelected = { language ->
                        preferences.edit().putString(ScreenCaptureService.KEY_LANGUAGE, language).apply()
                    },
                    onRegionSelected = { center ->
                        preferences.edit().putBoolean(ScreenCaptureService.KEY_CENTER_REGION, center).apply()
                    },
                    onStartCapture = { engine -> requestScreenCapture(engine) },
                    onStopCapture = { stopScreenCapture() }
                )
            }
        }
    }

    private fun requestScreenCapture(engine: String) {
        getSharedPreferences(ScreenCaptureService.PREFS_NAME, Context.MODE_PRIVATE)
            .edit()
            .putString(ScreenCaptureService.KEY_ENGINE, engine)
            .apply()
        if (!Settings.canDrawOverlays(this)) {
            captureStatus.value = "اسمح بظهور النافذة العائمة ثم ارجع للتطبيق"
            @Suppress("DEPRECATION")
            startActivityForResult(
                Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")),
                REQUEST_OVERLAY
            )
            return
        }
        requestProjectionPermission()
    }

    private fun requestProjectionPermission() {
        val manager = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        @Suppress("DEPRECATION")
        startActivityForResult(manager.createScreenCaptureIntent(), REQUEST_CAPTURE)
    }

    @Deprecated("Uses platform permission activities")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQUEST_OVERLAY) {
            if (Settings.canDrawOverlays(this)) {
                requestProjectionPermission()
            } else {
                captureStatus.value = "لم يتم منح إذن النافذة العائمة"
            }
            return
        }
        if (requestCode != REQUEST_CAPTURE) return
        if (resultCode != Activity.RESULT_OK || data == null) {
            captureStatus.value = "تم إلغاء إذن التقاط الشاشة"
            return
        }

        val serviceIntent = Intent(this, ScreenCaptureService::class.java).apply {
            action = ScreenCaptureService.ACTION_START
            putExtra(ScreenCaptureService.EXTRA_RESULT_CODE, resultCode)
            putExtra(ScreenCaptureService.EXTRA_RESULT_DATA, data)
        }
        ContextCompat.startForegroundService(this, serviceIntent)
        captureStatus.value = "التقاط الشاشة نشط — نافذة OCR عائمة أعلى الشاشة"
    }

    private fun stopScreenCapture() {
        startService(Intent(this, ScreenCaptureService::class.java).apply {
            action = ScreenCaptureService.ACTION_STOP
        })
        captureStatus.value = "تم إرسال طلب إيقاف التقاط الشاشة"
    }

    override fun onDestroy() {
        runCatching { unregisterReceiver(ocrReceiver) }
        super.onDestroy()
    }

    companion object {
        private const val REQUEST_CAPTURE = 4108
        private const val REQUEST_OVERLAY = 4109
    }
}

@Composable
private fun FlafyoAndroidTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            primary = Color(0xFF00D9A5),
            secondary = Color(0xFF4DE1FF),
            background = Color(0xFF080B12),
            surface = Color(0xFF111722)
        ),
        content = content
    )
}

@Composable
private fun OcrSetupScreen(
    initialEngine: String,
    initialLanguage: String,
    initialCenterRegion: Boolean,
    captureStatus: String,
    ocrStatus: String,
    recognizedText: String,
    translatedText: String,
    onEngineSelected: (String) -> Unit,
    onLanguageSelected: (String) -> Unit,
    onRegionSelected: (Boolean) -> Unit,
    onStartCapture: (String) -> Unit,
    onStopCapture: () -> Unit
) {
    val selectedEngine = rememberSaveable { mutableStateOf(initialEngine) }
    val selectedLanguage = rememberSaveable { mutableStateOf(initialLanguage) }
    val centerOnly = rememberSaveable { mutableStateOf(initialCenterRegion) }

    Surface(modifier = Modifier.fillMaxSize(), color = Color(0xFF080B12)) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(22.dp),
            horizontalAlignment = Alignment.Start,
            verticalArrangement = Arrangement.Center
        ) {
            Text("FLAFYO", color = Color(0xFF00D9A5), fontSize = 16.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            Text("GAME TRANSLATOR", color = Color.White, fontSize = 27.sp, fontWeight = FontWeight.ExtraBold)
            Text("Android Edition", color = Color(0xFF4DE1FF), fontSize = 17.sp)
            Spacer(Modifier.height(26.dp))
            Text("لغة النص داخل اللعبة", color = Color.White, fontSize = 19.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            EngineChoice(
                title = "English",
                description = "قراءة النصوص الإنجليزية.",
                selected = selectedLanguage.value == "eng",
                enabled = true,
                onClick = {
                    selectedLanguage.value = "eng"
                    onLanguageSelected("eng")
                }
            )
            Spacer(Modifier.height(8.dp))
            EngineChoice(
                title = "العربية",
                description = "يتطلب Tesseract مع ملف اللغة العربية. اختيار العربية يحدد Tesseract تلقائياً.",
                selected = selectedLanguage.value == "ara",
                enabled = true,
                onClick = {
                    selectedLanguage.value = "ara"
                    selectedEngine.value = OcrEngineId.TESSERACT.name
                    onLanguageSelected("ara")
                    onEngineSelected(OcrEngineId.TESSERACT.name)
                }
            )
            Spacer(Modifier.height(20.dp))
            Text("اختار محرك قراءة النصوص OCR", color = Color.White, fontSize = 19.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            Text(
                "تقدر تغيّر المحرك حسب اللغة وسرعة جهازك. اختيار المحرك بيتحفظ تلقائياً.",
                color = Color(0xFFB9C4D3), fontSize = 14.sp, lineHeight = 21.sp
            )
            Spacer(Modifier.height(18.dp))

            EngineChoice(
                title = "Google ML Kit",
                description = "مناسب لقراءة النصوص اللاتينية بسرعة. يعتمد على Google Play services وقد يحتاج تنزيل النموذج أول مرة.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT.name,
                enabled = true,
                onClick = {
                    selectedEngine.value = OcrEngineId.ML_KIT.name
                    onEngineSelected(OcrEngineId.ML_KIT.name)
                }
            )
            Spacer(Modifier.height(10.dp))
            EngineChoice(
                title = "Tesseract OCR 5",
                description = "محرك محلي يدعم العربية والإنجليزية بعد تثبيت ملفات اللغة داخل التطبيق.",
                selected = selectedEngine.value == OcrEngineId.TESSERACT.name,
                enabled = true,
                onClick = {
                    selectedEngine.value = OcrEngineId.TESSERACT.name
                    onEngineSelected(OcrEngineId.TESSERACT.name)
                }
            )
            Spacer(Modifier.height(10.dp))
            EngineChoice(
                title = "PaddleOCR",
                description = "مخطط لإضافته بعد تجهيز نماذج Android واختبار الأداء والحجم؛ غير متاح للاختيار حالياً.",
                selected = false,
                enabled = false,
                onClick = {}
            )

            Spacer(Modifier.height(24.dp))
            Text("منطقة قراءة النص OCR", color = Color.White, fontSize = 19.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            Text(
                "اختار قراءة الشاشة كاملة أو التركيز على منتصف الشاشة لتقليل النصوص غير المهمة.",
                color = Color(0xFFB9C4D3), fontSize = 13.sp, lineHeight = 19.sp
            )
            Spacer(Modifier.height(8.dp))
            EngineChoice(
                title = "الشاشة كاملة",
                description = "قراءة كل مساحة اللعبة.",
                selected = !centerOnly.value,
                enabled = true,
                onClick = {
                    centerOnly.value = false
                    onRegionSelected(false)
                }
            )
            Spacer(Modifier.height(8.dp))
            EngineChoice(
                title = "منتصف الشاشة",
                description = "قراءة المنطقة الوسطى فقط (نصف العرض ونصف الارتفاع).",
                selected = centerOnly.value,
                enabled = true,
                onClick = {
                    centerOnly.value = true
                    onRegionSelected(true)
                }
            )
            Spacer(Modifier.height(20.dp))
            Text("التقاط الشاشة وقراءة النص", color = Color.White, fontSize = 19.sp, fontWeight = FontWeight.Bold)
            Text(
                "Android سيطلب موافقتك قبل مشاركة الشاشة. تتم معالجة إطار واحد في كل مرة لتقليل استهلاك المعالج. منطقة القراءة المختارة تطبق قبل OCR.",
                color = Color(0xFFB9C4D3), fontSize = 13.sp, lineHeight = 19.sp
            )
            Spacer(Modifier.height(10.dp))
            Text(captureStatus, color = Color(0xFF00D9A5), fontSize = 13.sp)
            Spacer(Modifier.height(8.dp))
            Button(
                onClick = { onStartCapture(selectedEngine.value) },
                modifier = Modifier.fillMaxWidth(),
                colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF123D38))
            ) { Text("السماح بالتقاط الشاشة وبدء OCR") }
            Spacer(Modifier.height(8.dp))
            Button(
                onClick = onStopCapture,
                modifier = Modifier.fillMaxWidth(),
                colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF4A2630))
            ) { Text("إيقاف التقاط الشاشة") }

            Spacer(Modifier.height(20.dp))
            Text(ocrStatus, color = Color(0xFF4DE1FF), fontSize = 13.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            Text(
                recognizedText,
                color = Color.White,
                fontSize = 14.sp,
                lineHeight = 21.sp,
                modifier = Modifier.fillMaxWidth().padding(12.dp)
            )
            Spacer(Modifier.height(14.dp))
            Text("الترجمة العربية (Offline)", color = Color(0xFF00D9A5), fontSize = 17.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(6.dp))
            Text(
                translatedText,
                color = Color.White,
                fontSize = 15.sp,
                lineHeight = 22.sp,
                modifier = Modifier.fillMaxWidth().padding(12.dp)
            )

            Spacer(Modifier.height(18.dp))
            Text(
                "الترجمة تستخدم نموذج ML Kit يتم تنزيله عند أول تشغيل. منطقة OCR قابلة للتبديل بين الشاشة كاملة ومنتصف الشاشة.",
                color = Color(0xFF8793A5), fontSize = 12.sp, lineHeight = 18.sp
            )
        }
    }
}

@Composable
private fun EngineChoice(
    title: String,
    description: String,
    selected: Boolean,
    enabled: Boolean,
    onClick: () -> Unit
) {
    Button(
        onClick = onClick,
        enabled = enabled,
        modifier = Modifier.fillMaxWidth(),
        colors = ButtonDefaults.buttonColors(
            containerColor = if (selected) Color(0xFF123D38) else Color(0xFF151E2B),
            contentColor = Color.White,
            disabledContainerColor = Color(0xFF10151D),
            disabledContentColor = Color(0xFF758092)
        )
    ) {
        Column(modifier = Modifier.fillMaxWidth().padding(vertical = 5.dp)) {
            Text(
                text = (if (selected) "✓  " else "") + title,
                fontWeight = FontWeight.Bold,
                fontSize = 15.sp
            )
            Spacer(Modifier.height(4.dp))
            Text(description, fontSize = 12.sp, lineHeight = 17.sp)
        }
    }
}
