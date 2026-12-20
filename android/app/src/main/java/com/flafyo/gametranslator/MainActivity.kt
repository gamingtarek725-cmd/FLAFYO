package com.flafyo.gametranslator

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.media.projection.MediaProjectionManager
import android.os.Build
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

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            FlafyoAndroidTheme {
                OcrSetupScreen(
                    captureStatus = captureStatus.value,
                    onStartCapture = { requestScreenCapture() },
                    onStopCapture = { stopScreenCapture() }
                )
            }
        }
    }

    private fun requestScreenCapture() {
        val manager = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        @Suppress("DEPRECATION")
        startActivityForResult(manager.createScreenCaptureIntent(), REQUEST_CAPTURE)
    }

    @Deprecated("Uses the platform MediaProjection consent activity")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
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
        captureStatus.value = "جلسة التقاط الشاشة نشطة"
    }

    private fun stopScreenCapture() {
        startService(Intent(this, ScreenCaptureService::class.java).apply {
            action = ScreenCaptureService.ACTION_STOP
        })
        captureStatus.value = "تم إرسال طلب إيقاف التقاط الشاشة"
    }

    companion object {
        private const val REQUEST_CAPTURE = 4108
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
    captureStatus: String,
    onStartCapture: () -> Unit,
    onStopCapture: () -> Unit
) {
    val selectedEngine = rememberSaveable { mutableStateOf(OcrEngineId.ML_KIT.name) }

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
            Text("اختار محرك قراءة النصوص OCR", color = Color.White, fontSize = 19.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            Text(
                "تقدر تغيّر المحرك حسب اللغة وسرعة جهازك. المحركات تحتاج إعداد حزمها قبل بدء الترجمة من الشاشة.",
                color = Color(0xFFB9C4D3), fontSize = 14.sp, lineHeight = 21.sp
            )
            Spacer(Modifier.height(18.dp))

            EngineChoice(
                title = "Google ML Kit",
                description = "مناسب لقراءة النصوص اللاتينية بسرعة. يعتمد على Google Play services وقد يحتاج تنزيل النموذج أول مرة.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT.name,
                enabled = true,
                onClick = { selectedEngine.value = OcrEngineId.ML_KIT.name }
            )
            Spacer(Modifier.height(10.dp))
            EngineChoice(
                title = "Tesseract OCR 5",
                description = "محرك محلي يعمل دون إنترنت بعد تثبيت ملفات اللغة العربية أو الإنجليزية.",
                selected = selectedEngine.value == OcrEngineId.TESSERACT.name,
                enabled = true,
                onClick = { selectedEngine.value = OcrEngineId.TESSERACT.name }
            )
            Spacer(Modifier.height(10.dp))
            EngineChoice(
                title = "PaddleOCR",
                description = "مخطط لإضافته بعد تجهيز نماذج Android واختبار الأداء والحجم.",
                selected = false,
                enabled = false,
                onClick = {}
            )

            Spacer(Modifier.height(24.dp))
            Text("التقاط الشاشة", color = Color.White, fontSize = 19.sp, fontWeight = FontWeight.Bold)
            Text(
                "Android سيطلب موافقتك قبل مشاركة الشاشة. يمكنك إيقاف الالتقاط من هنا أو من إشعار التطبيق.",
                color = Color(0xFFB9C4D3), fontSize = 13.sp, lineHeight = 19.sp
            )
            Spacer(Modifier.height(10.dp))
            Text(captureStatus, color = Color(0xFF00D9A5), fontSize = 13.sp)
            Spacer(Modifier.height(8.dp))
            Button(
                onClick = onStartCapture,
                modifier = Modifier.fillMaxWidth(),
                colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF123D38))
            ) { Text("السماح بالتقاط الشاشة") }
            Spacer(Modifier.height(8.dp))
            Button(
                onClick = onStopCapture,
                modifier = Modifier.fillMaxWidth(),
                colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF4A2630))
            ) { Text("إيقاف التقاط الشاشة") }

            Spacer(Modifier.height(18.dp))
            Text(
                "المرحلة الحالية: اختيار OCR وخدمة التقاط الشاشة قيد التطوير. لم يتم توصيل إطارات الشاشة بمحرك OCR أو نافذة الترجمة بعد.",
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
