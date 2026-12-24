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
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import android.os.Handler
import android.os.Looper
import com.flafyo.gametranslator.ocr.TesseractLanguagePackImporter
import com.flafyo.gametranslator.ocr.TesseractLanguagePackManager
import kotlinx.coroutines.launch
import androidx.activity.compose.setContent
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.flafyo.gametranslator.capture.ScreenCaptureService
import com.flafyo.gametranslator.ocr.OcrEngineId
import com.flafyo.gametranslator.translation.GameGlossaryStore
import com.flafyo.gametranslator.translation.OfflineTranslator

private val FlafyoBg = Color(0xFF080C13)
private val FlafyoPanel = Color(0xFF111A27)
private val FlafyoPanelAlt = Color(0xFF172333)
private val FlafyoMint = Color(0xFF00D9A5)
private val FlafyoCyan = Color(0xFF4DE1FF)
private val FlafyoText = Color(0xFFF2F6FC)
private val FlafyoMuted = Color(0xFF9AA8BA)
private val FlafyoStroke = Color(0xFF293747)

class MainActivity : ComponentActivity() {
    private val captureStatus = mutableStateOf("جاهز للإعداد")
    private val recognizedText = mutableStateOf("النص المستخرج من الشاشة سيظهر هنا بعد بدء الالتقاط.")
    private val translatedText = mutableStateOf("الترجمة العربية ستظهر هنا بعد تجهيز نموذج الترجمة.")
    private val ocrStatus = mutableStateOf("في انتظار إطار الشاشة الأول")
    private val translationHistory = mutableStateOf<List<String>>(emptyList())
    private val userGlossary = mutableStateOf<Map<String, String>>(emptyMap())

    private val ocrReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action != ScreenCaptureService.ACTION_OCR_RESULT) return
            val error = intent.getStringExtra(ScreenCaptureService.EXTRA_OCR_ERROR)
            val text = intent.getStringExtra(ScreenCaptureService.EXTRA_OCR_TEXT).orEmpty()
            val engine = intent.getStringExtra(ScreenCaptureService.EXTRA_OCR_ENGINE)
            val translated = intent.getStringExtra(ScreenCaptureService.EXTRA_TRANSLATED_TEXT)
            val diagnostics = intent.getStringExtra(ScreenCaptureService.EXTRA_DIAGNOSTICS)
            if (translated != null) {
                translatedText.value = translated
                if (text.isNotBlank() && translated.isNotBlank()) {
                    TranslationHistoryStore.add(this@MainActivity, text, translated)
                    translationHistory.value = TranslationHistoryStore.load(this@MainActivity)
                }
            }
            if (error != null) {
                ocrStatus.value = "خطأ OCR: " + error
            } else {
                recognizedText.value = text.ifBlank { "لم يتم العثور على نص في الإطار الحالي." }
                ocrStatus.value = "المحرك: " + (engine ?: "غير معروف") + (diagnostics?.let { " • $it" } ?: "")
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
        translationHistory.value = TranslationHistoryStore.load(this)
        userGlossary.value = GameGlossaryStore.load(this)

        setContent {
            FlafyoAndroidTheme {
                OcrSetupScreen(
                    initialEngine = initialEngine,
                    initialLanguage = initialLanguage,
                    initialPerformanceMode = preferences.getString(ScreenCaptureService.KEY_PERFORMANCE_MODE, ScreenCaptureService.PERFORMANCE_BALANCED) ?: ScreenCaptureService.PERFORMANCE_BALANCED,
                    initialCenterRegion = preferences.getBoolean(ScreenCaptureService.KEY_CENTER_REGION, false),
                    initialFreeformRegion = preferences.getBoolean(ScreenCaptureService.KEY_FREEFORM_REGION, false),
                    captureStatus = captureStatus.value,
                    ocrStatus = ocrStatus.value,
                    recognizedText = recognizedText.value,
                    translatedText = translatedText.value,
                    translationHistory = translationHistory.value,
                    initialUserGlossary = userGlossary.value,
                    onSaveUserGlossary = { entries ->
                        GameGlossaryStore.save(this, entries)
                        userGlossary.value = GameGlossaryStore.load(this)
                    },
                    onClearHistory = {
                        TranslationHistoryStore.clear(this)
                        translationHistory.value = emptyList()
                    },
                    onToolRecognized = { recognizedText.value = it },
                    onToolTranslated = { translatedText.value = it },
                    onToolStatus = { ocrStatus.value = it },
                    onToolHistory = { source, translated ->
                        TranslationHistoryStore.add(this, source, translated)
                        translationHistory.value = TranslationHistoryStore.load(this)
                    },
                    onEngineSelected = { engine ->
                        preferences.edit().putString(ScreenCaptureService.KEY_ENGINE, engine).apply()
                    },
                    onLanguageSelected = { language ->
                        preferences.edit().putString(ScreenCaptureService.KEY_LANGUAGE, language).apply()
                    },
                    onPerformanceModeSelected = { mode ->
                        preferences.edit().putString(ScreenCaptureService.KEY_PERFORMANCE_MODE, mode).apply()
                    },
                    onRegionSelected = { center ->
                        preferences.edit()
                            .putBoolean(ScreenCaptureService.KEY_CENTER_REGION, center)
                            .putBoolean(ScreenCaptureService.KEY_FREEFORM_REGION, false)
                            .apply()
                    },
                    onFreeformRegionSelected = {
                        preferences.edit()
                            .putBoolean(ScreenCaptureService.KEY_CENTER_REGION, false)
                            .putBoolean(ScreenCaptureService.KEY_FREEFORM_REGION, true)
                            .apply()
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
        captureStatus.value = "التقاط الشاشة نشط — النافذة العائمة جاهزة"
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
            primary = FlafyoMint,
            secondary = FlafyoCyan,
            background = FlafyoBg,
            surface = FlafyoPanel
        ),
        content = content
    )
}

@Composable
private fun OcrSetupScreen(
    initialEngine: String,
    initialLanguage: String,
    initialPerformanceMode: String,
    initialCenterRegion: Boolean,
    initialFreeformRegion: Boolean,
    captureStatus: String,
    ocrStatus: String,
    recognizedText: String,
    translatedText: String,
    translationHistory: List<String>,
    initialUserGlossary: Map<String, String>,
    onSaveUserGlossary: (Map<String, String>) -> Unit,
    onClearHistory: () -> Unit,
    onToolRecognized: (String) -> Unit,
    onToolTranslated: (String) -> Unit,
    onToolStatus: (String) -> Unit,
    onToolHistory: (String, String) -> Unit,
    onEngineSelected: (String) -> Unit,
    onLanguageSelected: (String) -> Unit,
    onPerformanceModeSelected: (String) -> Unit,
    onRegionSelected: (Boolean) -> Unit,
    onFreeformRegionSelected: () -> Unit,
    onStartCapture: (String) -> Unit,
    onStopCapture: () -> Unit
) {
    val context = androidx.compose.ui.platform.LocalContext.current
    val selectedEngine = rememberSaveable { mutableStateOf(initialEngine) }
    val selectedLanguage = rememberSaveable { mutableStateOf(initialLanguage) }
    val performanceMode = rememberSaveable { mutableStateOf(initialPerformanceMode) }
    val profileName = rememberSaveable { mutableStateOf("") }
    val gameProfiles = androidx.compose.runtime.remember { mutableStateOf(GameProfileStore.load(context)) }
    val centerOnly = rememberSaveable { mutableStateOf(initialCenterRegion) }
    val freeformOnly = rememberSaveable { mutableStateOf(initialFreeformRegion) }
    val editableGlossary = androidx.compose.runtime.remember { mutableStateOf(initialUserGlossary) }
    val glossarySource = rememberSaveable { mutableStateOf("") }
    val glossaryTarget = rememberSaveable { mutableStateOf("") }

    Surface(modifier = Modifier.fillMaxSize(), color = FlafyoBg) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp, vertical = 18.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp)
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Image(
                    painter = painterResource(id = R.drawable.ic_flafyo_logo),
                    contentDescription = "FLAFYO Game Translator logo",
                    modifier = Modifier.size(48.dp)
                )
                Column(modifier = Modifier.padding(start = 10.dp), verticalArrangement = Arrangement.spacedBy(1.dp)) {
                    Text("FLAFYO", color = FlafyoText, fontSize = 19.sp, fontWeight = FontWeight.Black)
                    Text("GAME TRANSLATOR", color = FlafyoMuted, fontSize = 9.sp, fontWeight = FontWeight.Bold, letterSpacing = 1.4.sp)
                }
                Spacer(Modifier.weight(1f))
                Surface(color = FlafyoPanelAlt, shape = RoundedCornerShape(20.dp), border = BorderStroke(1.dp, FlafyoStroke)) {
                    Text("ANDROID", color = FlafyoMint, fontSize = 10.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp))
                }
            }

            Surface(
                color = Color(0xFF0D2928),
                shape = RoundedCornerShape(24.dp),
                border = BorderStroke(1.dp, Color(0xFF176052)),
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(
                    modifier = Modifier.padding(20.dp),
                    horizontalAlignment = Alignment.End,
                    verticalArrangement = Arrangement.spacedBy(7.dp)
                ) {
                    Text("ترجمة فورية للألعاب", color = FlafyoMint, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                    Text("افهم كل كلمة…", color = FlafyoText, fontSize = 25.sp, fontWeight = FontWeight.ExtraBold, textAlign = TextAlign.End)
                    Text("من غير ما توقف اللعب", color = FlafyoText, fontSize = 19.sp, fontWeight = FontWeight.Bold, textAlign = TextAlign.End)
                    Text("قراءة OCR وترجمة على جهازك", color = Color(0xFFB5D1CE), fontSize = 12.sp, textAlign = TextAlign.End)
                }
            }

            Surface(
                color = FlafyoPanel,
                shape = RoundedCornerShape(16.dp),
                border = BorderStroke(1.dp, FlafyoStroke),
                modifier = Modifier.fillMaxWidth()
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 14.dp, vertical = 13.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Surface(color = FlafyoMint, shape = CircleShape, modifier = Modifier.size(9.dp)) {}
                    Text("جاهز للإعداد", color = FlafyoText, fontSize = 13.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 9.dp))
                    Spacer(Modifier.weight(1f))
                    Text("ابدأ جلسة ترجمة جديدة", color = FlafyoMuted, fontSize = 11.sp)
                }
            }

            SectionHeading("إعداد الترجمة", "اختار اللغة والمحرك المناسبين")
            Surface(
                color = FlafyoPanel,
                shape = RoundedCornerShape(17.dp),
                border = BorderStroke(1.dp, FlafyoStroke),
                modifier = Modifier.fillMaxWidth()
            ) {
                Row(
                    modifier = Modifier.padding(15.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(horizontalAlignment = Alignment.Start) {
                        Text("لغة اللعبة", color = FlafyoMuted, fontSize = 11.sp)
                        Text("English", color = FlafyoText, fontSize = 16.sp, fontWeight = FontWeight.Bold)
                    }
                    Text("→", color = FlafyoCyan, fontSize = 20.sp, fontWeight = FontWeight.Bold)
                    Column(horizontalAlignment = Alignment.End) {
                        Text("الترجمة", color = FlafyoMuted, fontSize = 11.sp)
                        Text("العربية", color = FlafyoMint, fontSize = 16.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }

            SectionHeading("لغة النص داخل اللعبة", "اختار لغة النص اللي بيظهر في اللعبة")
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
                LanguageChoice(
                    title = "English",
                    selected = selectedLanguage.value == "eng",
                    modifier = Modifier.weight(1f),
                    onClick = {
                        selectedLanguage.value = "eng"
                        onLanguageSelected("eng")
                    }
                )
                LanguageChoice(
                    title = "العربية",
                    selected = selectedLanguage.value == "ara",
                    modifier = Modifier.weight(1f),
                    onClick = {
                        selectedLanguage.value = "ara"
                        selectedEngine.value = OcrEngineId.TESSERACT.name
                        onLanguageSelected("ara")
                        onEngineSelected(OcrEngineId.TESSERACT.name)
                    }
                )
            }

            SectionHeading("محرك قراءة النص OCR", "المحركات المتاحة حاليًا في نسخة التطوير")
            EngineChoice(
                title = "Google ML Kit — Latin",
                description = "للنصوص الإنجليزية واللاتينية؛ قد يحتاج تنزيل نموذج أول مرة.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT.name,
                enabled = true,
                badge = "ML KIT",
                onClick = {
                    selectedEngine.value = OcrEngineId.ML_KIT.name
                    onEngineSelected(OcrEngineId.ML_KIT.name)
                }
            )
            EngineChoice(
                title = "Google ML Kit — Chinese",
                description = "محرك مخصص للنصوص الصينية.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT_CHINESE.name,
                enabled = true,
                badge = "ML KIT",
                onClick = {
                    selectedEngine.value = OcrEngineId.ML_KIT_CHINESE.name
                    onEngineSelected(OcrEngineId.ML_KIT_CHINESE.name)
                }
            )
            EngineChoice(
                title = "Google ML Kit — Japanese",
                description = "محرك مخصص للنصوص اليابانية.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT_JAPANESE.name,
                enabled = true,
                badge = "ML KIT",
                onClick = {
                    selectedEngine.value = OcrEngineId.ML_KIT_JAPANESE.name
                    onEngineSelected(OcrEngineId.ML_KIT_JAPANESE.name)
                }
            )
            EngineChoice(
                title = "Google ML Kit — Korean",
                description = "محرك مخصص للنصوص الكورية.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT_KOREAN.name,
                enabled = true,
                badge = "ML KIT",
                onClick = {
                    selectedEngine.value = OcrEngineId.ML_KIT_KOREAN.name
                    onEngineSelected(OcrEngineId.ML_KIT_KOREAN.name)
                }
            )
            EngineChoice(
                title = "Google ML Kit — Devanagari",
                description = "محرك مخصص لنصوص الديفاناغاري.",
                selected = selectedEngine.value == OcrEngineId.ML_KIT_DEVANAGARI.name,
                enabled = true,
                badge = "ML KIT",
                onClick = {
                    selectedEngine.value = OcrEngineId.ML_KIT_DEVANAGARI.name
                    onEngineSelected(OcrEngineId.ML_KIT_DEVANAGARI.name)
                }
            )
            EngineChoice(
                title = "Tesseract OCR 5",
                description = "محرك محلي يدعم العربية والإنجليزية بعد تثبيت ملفات اللغة.",
                selected = selectedEngine.value == OcrEngineId.TESSERACT.name,
                enabled = true,
                badge = "LOCAL OCR",
                onClick = {
                    selectedEngine.value = OcrEngineId.TESSERACT.name
                    onEngineSelected(OcrEngineId.TESSERACT.name)
                }
            )
            TesseractLanguagePacksPanel()
            TranslationModelPanel()

            EngineChoice(
                title = "PaddleOCR",
                description = "قيد الدراسة — غير متاح للاختيار في هذا الإصدار.",
                selected = false,
                enabled = false,
                badge = "COMING LATER",
                onClick = {}
            )

            SectionHeading("نطاق القراءة", "حدد الجزء الذي تريد استخراج النص منه")
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
                RegionChoice(
                    title = "الشاشة كاملة",
                    selected = !centerOnly.value && !freeformOnly.value,
                    modifier = Modifier.weight(1f),
                    onClick = {
                        centerOnly.value = false
                        freeformOnly.value = false
                        onRegionSelected(false)
                    }
                )
                RegionChoice(
                    title = "منتصف الشاشة",
                    selected = centerOnly.value && !freeformOnly.value,
                    modifier = Modifier.weight(1f),
                    onClick = {
                        centerOnly.value = true
                        freeformOnly.value = false
                        onRegionSelected(true)
                    }
                )
                RegionChoice(
                    title = "تحديد بالسحب",
                    selected = freeformOnly.value,
                    modifier = Modifier.weight(1f),
                    onClick = {
                        centerOnly.value = false
                        freeformOnly.value = true
                        onFreeformRegionSelected()
                    }
                )
            }

            SectionHeading("وضع الأداء", "وازن بين سرعة الترجمة واستهلاك البطارية")
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                LanguageChoice(
                    title = "توفير البطارية",
                    selected = performanceMode.value == ScreenCaptureService.PERFORMANCE_BATTERY,
                    modifier = Modifier.weight(1f),
                    onClick = {
                        performanceMode.value = ScreenCaptureService.PERFORMANCE_BATTERY
                        onPerformanceModeSelected(performanceMode.value)
                    }
                )
                LanguageChoice(
                    title = "متوازن",
                    selected = performanceMode.value == ScreenCaptureService.PERFORMANCE_BALANCED,
                    modifier = Modifier.weight(1f),
                    onClick = {
                        performanceMode.value = ScreenCaptureService.PERFORMANCE_BALANCED
                        onPerformanceModeSelected(performanceMode.value)
                    }
                )
                LanguageChoice(
                    title = "سريع",
                    selected = performanceMode.value == ScreenCaptureService.PERFORMANCE_FAST,
                    modifier = Modifier.weight(1f),
                    onClick = {
                        performanceMode.value = ScreenCaptureService.PERFORMANCE_FAST
                        onPerformanceModeSelected(performanceMode.value)
                    }
                )
            }

            SectionHeading("ملفات تعريف الألعاب", "احفظ إعدادات OCR والمنطقة لكل لعبة")
            Surface(color = FlafyoPanel, shape = RoundedCornerShape(17.dp), border = BorderStroke(1.dp, FlafyoStroke), modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(9.dp)) {
                    OutlinedTextField(
                        value = profileName.value,
                        onValueChange = { profileName.value = it.take(40) },
                        label = { Text("اسم اللعبة، مثل PUBG أو Minecraft") },
                        modifier = Modifier.fillMaxWidth(),
                        singleLine = true
                    )
                    Button(
                        onClick = {
                            val name = profileName.value.trim()
                            if (name.isNotBlank()) {
                                gameProfiles.value = GameProfileStore.save(
                                    context,
                                    GameProfile(name, selectedEngine.value, selectedLanguage.value, centerOnly.value, freeformOnly.value)
                                )
                                profileName.value = ""
                            }
                        },
                        enabled = profileName.value.isNotBlank(),
                        modifier = Modifier.fillMaxWidth().height(44.dp),
                        shape = RoundedCornerShape(12.dp)
                    ) { Text("حفظ الإعدادات الحالية للعبة") }
                    if (gameProfiles.value.isEmpty()) {
                        Text("لم تحفظ أي ملف لعبة بعد.", color = FlafyoMuted, fontSize = 11.sp)
                    } else {
                        gameProfiles.value.forEach { profile ->
                            Surface(color = FlafyoPanelAlt, shape = RoundedCornerShape(10.dp), modifier = Modifier.fillMaxWidth()) {
                                Row(modifier = Modifier.padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
                                    Text(
                                        "حذف",
                                        color = Color(0xFFFF8A9A),
                                        fontSize = 11.sp,
                                        modifier = Modifier.clickable {
                                            gameProfiles.value = GameProfileStore.delete(context, profile.name)
                                        }.padding(6.dp)
                                    )
                                    Spacer(Modifier.weight(1f))
                                    Column(horizontalAlignment = Alignment.End, modifier = Modifier.weight(1f)) {
                                        Text(profile.name, color = FlafyoText, fontSize = 13.sp, fontWeight = FontWeight.Bold)
                                        Text("${profile.ocrLanguage} • ${profile.ocrEngine}", color = FlafyoMuted, fontSize = 10.sp)
                                    }
                                    Text(
                                        "تطبيق",
                                        color = FlafyoMint,
                                        fontSize = 11.sp,
                                        fontWeight = FontWeight.Bold,
                                        modifier = Modifier.clickable {
                                            selectedEngine.value = profile.ocrEngine
                                            selectedLanguage.value = profile.ocrLanguage
                                            centerOnly.value = profile.centerOnly
                                            freeformOnly.value = profile.freeformRegion
                                            onEngineSelected(profile.ocrEngine)
                                            onLanguageSelected(profile.ocrLanguage)
                                            onRegionSelected(profile.centerOnly)
                                            if (profile.freeformRegion) onFreeformRegionSelected()
                                        }.padding(6.dp)
                                    )
                                }
                            }
                        }
                    }
                }
            }

            SectionHeading("أدوات النصوص والصور", "ترجمة نصوص مكتوبة واستخراج النص من الصور")
            ImageTextTools(
                selectedEngine = selectedEngine.value,
                selectedLanguage = selectedLanguage.value,
                onRecognized = onToolRecognized,
                onTranslated = onToolTranslated,
                onStatus = onToolStatus,
                onHistory = onToolHistory
            )

            DocumentTextTools(
                selectedEngine = selectedEngine.value,
                selectedLanguage = selectedLanguage.value,
                onRecognized = onToolRecognized,
                onTranslated = onToolTranslated,
                onStatus = onToolStatus,
                onHistory = onToolHistory
            )

            SectionHeading("قاموس اللعبة الخاص بك", "أضف ترجمة ثابتة للمصطلحات التي تريدها — تُحفظ على الجهاز")
            Surface(color = FlafyoPanel, shape = RoundedCornerShape(17.dp), border = BorderStroke(1.dp, FlafyoStroke), modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(9.dp)) {
                    OutlinedTextField(value = glossarySource.value, onValueChange = { glossarySource.value = it }, label = { Text("النص الأصلي بالإنجليزية") }, modifier = Modifier.fillMaxWidth(), singleLine = true)
                    OutlinedTextField(value = glossaryTarget.value, onValueChange = { glossaryTarget.value = it }, label = { Text("الترجمة العربية") }, modifier = Modifier.fillMaxWidth(), singleLine = true)
                    Button(
                        onClick = {
                            val source = glossarySource.value.trim().lowercase().replace(Regex("\\s+"), " ")
                            val target = glossaryTarget.value.trim()
                            if (source.isNotBlank() && target.isNotBlank()) {
                                val updated = editableGlossary.value.toMutableMap().apply { put(source, target) }.toMap()
                                editableGlossary.value = updated
                                onSaveUserGlossary(updated)
                                glossarySource.value = ""
                                glossaryTarget.value = ""
                            }
                        },
                        enabled = glossarySource.value.isNotBlank() && glossaryTarget.value.isNotBlank() && (editableGlossary.value.size < 300 || editableGlossary.value.containsKey(glossarySource.value.trim().lowercase())),
                        modifier = Modifier.fillMaxWidth().height(44.dp),
                        shape = RoundedCornerShape(12.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = FlafyoMint, contentColor = FlafyoBg)
                    ) { Text("حفظ المصطلح", fontWeight = FontWeight.Bold) }
                    Text("المصطلحات المضافة: ${editableGlossary.value.size}/300", color = FlafyoMuted, fontSize = 11.sp)
                    editableGlossary.value.toSortedMap().forEach { (source, target) ->
                        Surface(color = FlafyoPanelAlt, shape = RoundedCornerShape(10.dp), modifier = Modifier.fillMaxWidth()) {
                            Row(modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                                Text("حذف", color = Color(0xFFFF8A9A), fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.clickable {
                                    val updated = editableGlossary.value.toMutableMap().apply { remove(source) }.toMap()
                                    editableGlossary.value = updated
                                    onSaveUserGlossary(updated)
                                }.padding(6.dp))
                                Spacer(Modifier.weight(1f))
                                Column(horizontalAlignment = Alignment.End, modifier = Modifier.weight(4f)) {
                                    Text(source, color = FlafyoText, fontSize = 12.sp, fontWeight = FontWeight.Bold, textAlign = TextAlign.End)
                                    Text(target, color = FlafyoMint, fontSize = 12.sp, textAlign = TextAlign.End)
                                }
                                Text("تعديل", color = FlafyoCyan, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.clickable { glossarySource.value = source; glossaryTarget.value = target }.padding(6.dp))
                            }
                        }
                    }
                }
            }
            SectionHeading("الترجمة المباشرة", "اسمح بأذونات Android لبدء مشاركة الشاشة")
            Text(captureStatus, color = FlafyoMint, fontSize = 12.sp, textAlign = TextAlign.End, modifier = Modifier.fillMaxWidth())
            Button(
                onClick = { onStartCapture(selectedEngine.value) },
                modifier = Modifier.fillMaxWidth().height(54.dp),
                shape = RoundedCornerShape(16.dp),
                colors = ButtonDefaults.buttonColors(containerColor = FlafyoMint, contentColor = FlafyoBg)
            ) {
                Text("ابدأ الترجمة المباشرة", fontSize = 15.sp, fontWeight = FontWeight.ExtraBold)
            }
            Button(
                onClick = onStopCapture,
                modifier = Modifier.fillMaxWidth().height(48.dp),
                shape = RoundedCornerShape(15.dp),
                colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF40232D), contentColor = FlafyoText)
            ) {
                Text("إيقاف التقاط الشاشة", fontSize = 13.sp, fontWeight = FontWeight.Bold)
            }

            Surface(
                color = FlafyoPanel,
                shape = RoundedCornerShape(17.dp),
                border = BorderStroke(1.dp, FlafyoStroke),
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(15.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(ocrStatus, color = FlafyoCyan, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                    Text("النص المستخرج", color = FlafyoMuted, fontSize = 11.sp, modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.End)
                    Text(recognizedText, color = FlafyoText, fontSize = 13.sp, lineHeight = 20.sp, modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.End)
                    Surface(color = FlafyoPanelAlt, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                            Text("الترجمة العربية (Offline)", color = FlafyoMint, fontSize = 13.sp, fontWeight = FontWeight.Bold, modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.End)
                            Text(translatedText, color = FlafyoText, fontSize = 14.sp, lineHeight = 22.sp, modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.End)
                        }
                    }
                }
            }

            SectionHeading("سجل الترجمة", "آخر الترجمات محفوظة على الجهاز فقط — بحد أقصى 100 عنصر")
            Surface(
                color = FlafyoPanel,
                shape = RoundedCornerShape(17.dp),
                border = BorderStroke(1.dp, FlafyoStroke),
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    if (translationHistory.isEmpty()) {
                        Text("لا توجد ترجمات محفوظة حتى الآن.", color = FlafyoMuted, fontSize = 12.sp, modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.End)
                    } else {
                        translationHistory.take(5).forEachIndexed { index, item ->
                            Text(item, color = FlafyoText, fontSize = 12.sp, lineHeight = 18.sp, modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.End)
                            if (index < translationHistory.take(5).lastIndex) {
                                Surface(color = FlafyoStroke, modifier = Modifier.fillMaxWidth().height(1.dp)) {}
                            }
                        }
                    }
                    Button(
                        onClick = onClearHistory,
                        enabled = translationHistory.isNotEmpty(),
                        modifier = Modifier.fillMaxWidth().height(42.dp),
                        shape = RoundedCornerShape(12.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = FlafyoPanelAlt, contentColor = FlafyoText)
                    ) { Text("مسح سجل الترجمة", fontSize = 12.sp, fontWeight = FontWeight.Bold) }
                }
            }

            Text(
                "FLAFYO Android • نسخة تطويرية",
                color = FlafyoMuted,
                fontSize = 10.sp,
                modifier = Modifier.fillMaxWidth().padding(bottom = 10.dp),
                textAlign = TextAlign.Center
            )
        }
    }
}


@Composable
private fun TesseractLanguagePacksPanel() {
    val context = androidx.compose.ui.platform.LocalContext.current
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    val manager = androidx.compose.runtime.remember(context) { TesseractLanguagePackManager(context) }
    val importer = androidx.compose.runtime.remember(context) { TesseractLanguagePackImporter(context) }
    val languageCode = rememberSaveable { mutableStateOf("eng") }
    val installed = androidx.compose.runtime.remember { mutableStateOf(manager.installedLanguages()) }
    val status = rememberSaveable { mutableStateOf("استورد ملف .traineddata من جهازك لتفعيل Tesseract.") }
    val progress = androidx.compose.runtime.remember { mutableStateOf<Pair<Long, Long?>>(0L to null) }
    val busy = androidx.compose.runtime.remember { mutableStateOf(false) }
    val mainHandler = androidx.compose.runtime.remember { Handler(Looper.getMainLooper()) }

    val picker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument()
    ) { uri ->
        if (uri != null && !busy.value) {
            val code = languageCode.value.trim().lowercase()
            busy.value = true
            progress.value = 0L to null
            status.value = "جارٍ استيراد حزمة $code..."
            scope.launch {
                try {
                    val file = importer.import(uri, code) { current, total ->
                        mainHandler.post { progress.value = current to total }
                    }
                    installed.value = manager.installedLanguages()
                    status.value = "تم استيراد ${file.name}. اختر Tesseract من محركات OCR."
                } catch (error: Exception) {
                    status.value = error.message ?: "فشل استيراد ملف اللغة."
                } finally {
                    busy.value = false
                }
            }
        }
    }

    Surface(
        color = FlafyoPanel,
        shape = RoundedCornerShape(17.dp),
        border = BorderStroke(1.dp, FlafyoStroke),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(9.dp),
            horizontalAlignment = Alignment.End
        ) {
            Text("إدارة حزم Tesseract", color = FlafyoText, fontSize = 15.sp, fontWeight = FontWeight.ExtraBold)
            Text(
                "ملفات OCR تُحفظ داخل التطبيق ولا تُضمّن في APK. اسم الملف لازم يطابق كود اللغة.",
                color = FlafyoMuted,
                fontSize = 11.sp,
                textAlign = TextAlign.End
            )
            OutlinedTextField(
                value = languageCode.value,
                onValueChange = { languageCode.value = it.filter { ch -> ch.isLowerCase() || ch == '_' }.take(12) },
                label = { Text("كود اللغة: eng أو ara") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth()
            )
            Button(
                onClick = { picker.launch(arrayOf("*/*")) },
                enabled = !busy.value && languageCode.value.matches(Regex("[a-z_]{3,12}")),
                modifier = Modifier.fillMaxWidth().height(44.dp),
                shape = RoundedCornerShape(12.dp)
            ) {
                Text(if (busy.value) "جارٍ الاستيراد..." else "اختيار ملف اللغة من الجهاز")
            }
            if (busy.value) {
                val (done, total) = progress.value
                val detail = if (total != null && total > 0L) {
                    "${(done * 100L / total).coerceIn(0L, 100L)}% • ${done / 1024} KB"
                } else {
                    "${done / 1024} KB"
                }
                Text("تقدم النسخ: $detail", color = FlafyoCyan, fontSize = 11.sp)
            }
            Text(status.value, color = if (status.value.startsWith("تم")) FlafyoMint else FlafyoMuted, fontSize = 11.sp, textAlign = TextAlign.End)
            Text("الحزم المثبتة", color = FlafyoText, fontSize = 12.sp, fontWeight = FontWeight.Bold)
            if (installed.value.isEmpty()) {
                Text("لا توجد حزم مثبتة حتى الآن.", color = FlafyoMuted, fontSize = 11.sp)
            } else {
                installed.value.forEach { code ->
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            "حذف",
                            color = Color(0xFFFF8A9A),
                            fontSize = 11.sp,
                            modifier = Modifier.clickable(enabled = !busy.value) {
                                scope.launch {
                                    try {
                                        manager.remove(code)
                                        installed.value = manager.installedLanguages()
                                        status.value = "تم حذف حزمة $code."
                                    } catch (error: Exception) {
                                        status.value = error.message ?: "تعذر حذف الحزمة."
                                    }
                                }
                            }.padding(6.dp)
                        )
                        Spacer(Modifier.weight(1f))
                        Text(code, color = FlafyoMint, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }
        }
    }
}



@Composable
private fun TranslationModelPanel() {
    val context = androidx.compose.ui.platform.LocalContext.current
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    val translator = androidx.compose.runtime.remember(context) { OfflineTranslator(context) }
    val busy = androidx.compose.runtime.remember { mutableStateOf(false) }
    val status = rememberSaveable {
        mutableStateOf("يمكنك تجهيز نموذج الإنجليزية ← العربية مسبقاً، وبعدها تعمل الترجمة دون إنترنت.")
    }

    androidx.compose.runtime.DisposableEffect(translator) {
        onDispose { translator.close() }
    }

    Surface(
        color = FlafyoPanel,
        shape = RoundedCornerShape(17.dp),
        border = BorderStroke(1.dp, FlafyoStroke),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(9.dp),
            horizontalAlignment = Alignment.End
        ) {
            Text("نموذج الترجمة دون إنترنت", color = FlafyoText, fontSize = 15.sp, fontWeight = FontWeight.ExtraBold)
            Text(
                "اضغط للتأكد من تنزيل نموذج ML Kit للترجمة من الإنجليزية إلى العربية. يلزم اتصال إنترنت أثناء التنزيل الأول فقط.",
                color = FlafyoMuted,
                fontSize = 11.sp,
                textAlign = TextAlign.End
            )
            Button(
                onClick = {
                    if (!busy.value) {
                        busy.value = true
                        status.value = "جارٍ تجهيز نموذج الترجمة..."
                        scope.launch {
                            try {
                                translator.prepare()
                                status.value = "تم تجهيز النموذج. يمكن استخدام الترجمة محلياً بعد ذلك."
                            } catch (error: Exception) {
                                status.value = "تعذر تنزيل النموذج: " + (error.message ?: "تحقق من اتصال الإنترنت.")
                            } finally {
                                busy.value = false
                            }
                        }
                    }
                },
                enabled = !busy.value,
                modifier = Modifier.fillMaxWidth().height(44.dp),
                shape = RoundedCornerShape(12.dp)
            ) {
                Text(if (busy.value) "جارٍ تجهيز النموذج..." else "تجهيز نموذج الترجمة")
            }
            Text(
                status.value,
                color = if (status.value.startsWith("تم")) FlafyoMint else FlafyoMuted,
                fontSize = 11.sp,
                textAlign = TextAlign.End
            )
        }
    }
}


@Composable
private fun SectionHeading(title: String, subtitle: String) {
    Column(horizontalAlignment = Alignment.End, verticalArrangement = Arrangement.spacedBy(3.dp), modifier = Modifier.fillMaxWidth()) {
        Text(title, color = FlafyoText, fontSize = 17.sp, fontWeight = FontWeight.ExtraBold, textAlign = TextAlign.End)
        Text(subtitle, color = FlafyoMuted, fontSize = 11.sp, textAlign = TextAlign.End)
    }
}

@Composable
private fun LanguageChoice(title: String, selected: Boolean, modifier: Modifier = Modifier, onClick: () -> Unit) {
    Surface(
        modifier = modifier.clickable(onClick = onClick),
        color = if (selected) Color(0xFF103A34) else FlafyoPanel,
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, if (selected) FlafyoMint else FlafyoStroke)
    ) {
        Box(contentAlignment = Alignment.Center, modifier = Modifier.padding(vertical = 14.dp, horizontal = 10.dp)) {
            Text(title, color = if (selected) FlafyoMint else FlafyoText, fontSize = 14.sp, fontWeight = FontWeight.Bold)
        }
    }
}

@Composable
private fun EngineChoice(
    title: String,
    description: String,
    selected: Boolean,
    enabled: Boolean,
    badge: String,
    onClick: () -> Unit
) {
    Surface(
        modifier = Modifier.fillMaxWidth().clickable(enabled = enabled, onClick = onClick),
        color = if (selected) Color(0xFF103A34) else FlafyoPanel,
        shape = RoundedCornerShape(16.dp),
        border = BorderStroke(1.dp, if (selected) Color(0xFF00A982) else FlafyoStroke)
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 14.dp, vertical = 13.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Surface(
                color = if (selected) FlafyoMint else FlafyoPanelAlt,
                shape = CircleShape,
                modifier = Modifier.size(19.dp)
            ) {
                if (selected) {
                    Box(contentAlignment = Alignment.Center) {
                        Surface(color = FlafyoBg, shape = CircleShape, modifier = Modifier.size(7.dp)) {}
                    }
                }
            }
            Column(modifier = Modifier.weight(1f).padding(start = 11.dp), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Text(title, color = if (enabled) FlafyoText else FlafyoMuted, fontSize = 14.sp, fontWeight = FontWeight.Bold)
                Text(description, color = FlafyoMuted, fontSize = 11.sp, lineHeight = 16.sp)
            }
            Text(badge, color = if (selected) FlafyoMint else FlafyoCyan, fontSize = 8.sp, fontWeight = FontWeight.Bold)
        }
    }
}

@Composable
private fun RegionChoice(title: String, selected: Boolean, modifier: Modifier = Modifier, onClick: () -> Unit) {
    Surface(
        modifier = modifier.clickable(onClick = onClick),
        color = if (selected) Color(0xFF103A34) else FlafyoPanel,
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, if (selected) FlafyoMint else FlafyoStroke)
    ) {
        Box(contentAlignment = Alignment.Center, modifier = Modifier.padding(vertical = 14.dp, horizontal = 8.dp)) {
            Text(title, color = if (selected) FlafyoMint else FlafyoText, fontSize = 12.sp, fontWeight = FontWeight.Bold)
        }
    }
}
