package com.flafyo.gametranslator.capture

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.PixelFormat
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.Image
import android.media.ImageReader
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.IBinder
import android.util.DisplayMetrics
import android.view.WindowManager
import android.view.Gravity
import android.view.View
import android.widget.TextView
import androidx.core.app.NotificationCompat
import com.flafyo.gametranslator.ocr.OcrEngine
import com.flafyo.gametranslator.ocr.OcrEngineFactory
import com.flafyo.gametranslator.ocr.OcrEngineId
import com.flafyo.gametranslator.ocr.MlKitOcrEngine
import com.flafyo.gametranslator.translation.OfflineTranslator
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import java.nio.ByteBuffer
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Owns the user-approved MediaProjection session and throttles OCR work.
 * Frames are copied before the Image is closed; only one OCR job may run at a time.
 */
class ScreenCaptureService : Service() {
    private var projection: MediaProjection? = null
    private var virtualDisplay: VirtualDisplay? = null
    private var imageReader: ImageReader? = null
    private var workerThread: HandlerThread? = null
    private var workerHandler: Handler? = null
    private var ocrScope: CoroutineScope? = null
    private var ocrEngine: OcrEngine? = null
    private var offlineTranslator: OfflineTranslator? = null
    private val translationInFlight = AtomicBoolean(false)
    @Volatile private var lastTranslationSource: String = ""
    private var lastOcrAt = 0L
    // Accessed by the frame callback and OCR coroutine; atomics keep diagnostics consistent.
    private var lastFrameSamples: IntArray? = null
    private val skippedUnchangedFrames = java.util.concurrent.atomic.AtomicLong(0)
    private val processedFrames = java.util.concurrent.atomic.AtomicLong(0)
    private val ocrInFlight = AtomicBoolean(false)
    private var overlayView: TextView? = null
    private var overlayWindowManager: WindowManager? = null
    @Volatile private var selectingRegion = false
    private var selectorView: RegionSelectionView? = null
    private var selectorWindowManager: WindowManager? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopCapture()
            stopSelf()
            return START_NOT_STICKY
        }

        val resultCode = intent?.getIntExtra(EXTRA_RESULT_CODE, 0) ?: 0
        val resultData = if (Build.VERSION.SDK_INT >= 33) {
            intent?.getParcelableExtra(EXTRA_RESULT_DATA, Intent::class.java)
        } else {
            @Suppress("DEPRECATION")
            intent?.getParcelableExtra(EXTRA_RESULT_DATA)
        }

        if (resultCode == 0 || resultData == null) {
            stopSelf()
            return START_NOT_STICKY
        }

        createNotificationChannel()
        val notification = buildNotification()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            startForeground(NOTIFICATION_ID, notification, android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        } else {
            startForeground(NOTIFICATION_ID, notification)
        }

        startProjection(resultCode, resultData)
        return START_NOT_STICKY
    }

    private fun startProjection(resultCode: Int, data: Intent) {
        if (projection != null) return

        val prefs = getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
        val engineId = runCatching {
            OcrEngineId.valueOf(prefs.getString(KEY_ENGINE, OcrEngineId.ML_KIT.name)!!)
        }.getOrDefault(OcrEngineId.ML_KIT)
        val language = prefs.getString(KEY_LANGUAGE, "eng") ?: "eng"
        ocrEngine = runCatching { OcrEngineFactory.create(applicationContext, engineId) }
            .getOrElse {
                sendOcrResult("", "محرك OCR غير متاح: ${it.message}")
                null
            }
        ocrScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        offlineTranslator = OfflineTranslator(applicationContext)
        lastTranslationSource = ""
        showOcrOverlay()

        val manager = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        projection = manager.getMediaProjection(resultCode, data).also { media ->
            media.registerCallback(projectionCallback, Handler(mainLooper))
        }

        val metrics = DisplayMetrics()
        @Suppress("DEPRECATION")
        (getSystemService(Context.WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(metrics)

        migrateRegionCoordinates(prefs, metrics.widthPixels, metrics.heightPixels)
        if (prefs.getBoolean(KEY_FREEFORM_REGION, false)) {
            showRegionSelector()
        }

        workerThread = HandlerThread("FlafyoScreenFrames").also { it.start() }
        workerHandler = Handler(workerThread!!.looper)
        imageReader = ImageReader.newInstance(
            metrics.widthPixels,
            metrics.heightPixels,
            PixelFormat.RGBA_8888,
            2
        ).also { reader ->
            reader.setOnImageAvailableListener({ source ->
                // Do not allocate or crop full-screen bitmaps while the user is
                // interacting with the region selector overlay.
                if (selectingRegion) {
                    source.acquireLatestImage()?.close()
                    return@setOnImageAvailableListener
                }
                val now = android.os.SystemClock.elapsedRealtime()
                if (now - lastOcrAt < currentOcrIntervalMs() || !ocrInFlight.compareAndSet(false, true)) {
                    source.acquireLatestImage()?.close()
                    return@setOnImageAvailableListener
                }

                val image = source.acquireLatestImage() ?: run {
                    ocrInFlight.set(false)
                    return@setOnImageAvailableListener
                }
                val bitmap = try {
                    val fullFrame = imageToBitmap(image)
                    val prefs = getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
                    val freeform = prefs.getBoolean(KEY_FREEFORM_REGION, false)
                    val centerOnly = prefs.getBoolean(KEY_CENTER_REGION, false)
                    val left: Int
                    val top: Int
                    val cropWidth: Int
                    val cropHeight: Int
                    if (freeform) {
                        // Stored coordinates are normalized to 0..10000 by the
                        // selector; scale them to the actual MediaProjection frame.
                        val leftN = prefs.getInt(KEY_REGION_LEFT, 0).coerceIn(0, 9999)
                        val topN = prefs.getInt(KEY_REGION_TOP, 0).coerceIn(0, 9999)
                        val rightN = prefs.getInt(KEY_REGION_RIGHT, 10000).coerceIn(leftN + 1, 10000)
                        val bottomN = prefs.getInt(KEY_REGION_BOTTOM, 10000).coerceIn(topN + 1, 10000)
                        left = (leftN * fullFrame.width / 10000).coerceIn(0, fullFrame.width - 1)
                        top = (topN * fullFrame.height / 10000).coerceIn(0, fullFrame.height - 1)
                        val right = (rightN * fullFrame.width / 10000).coerceIn(left + 1, fullFrame.width)
                        val bottom = (bottomN * fullFrame.height / 10000).coerceIn(top + 1, fullFrame.height)
                        cropWidth = right - left
                        cropHeight = bottom - top
                    } else if (centerOnly) {
                        cropWidth = (fullFrame.width * 0.5f).toInt().coerceAtLeast(1)
                        cropHeight = (fullFrame.height * 0.5f).toInt().coerceAtLeast(1)
                        left = (fullFrame.width - cropWidth) / 2
                        top = (fullFrame.height - cropHeight) / 2
                    } else {
                        left = 0
                        top = 0
                        cropWidth = fullFrame.width
                        cropHeight = fullFrame.height
                    }
                    if (left == 0 && top == 0 && cropWidth == fullFrame.width && cropHeight == fullFrame.height) {
                        fullFrame
                    } else {
                        Bitmap.createBitmap(fullFrame, left, top, cropWidth, cropHeight).also {
                            fullFrame.recycle()
                        }
                    }
                } catch (error: Exception) {
                    sendOcrResult("", "تعذر تجهيز صورة الشاشة: ${error.message}")
                    null
                } finally {
                    image.close()
                }

                if (bitmap == null) {
                    ocrInFlight.set(false)
                    return@setOnImageAvailableListener
                }

                if (selectingRegion) {
                    bitmap.recycle()
                    ocrInFlight.set(false)
                    return@setOnImageAvailableListener
                }
                val samples = frameSamples(bitmap)
                if (!hasMeaningfulFrameChange(lastFrameSamples, samples)) {
                    skippedUnchangedFrames.incrementAndGet()
                    bitmap.recycle()
                    ocrInFlight.set(false)
                    return@setOnImageAvailableListener
                }
                lastFrameSamples = samples
                lastOcrAt = now
                processedFrames.incrementAndGet()
                val ocrStartedAt = android.os.SystemClock.elapsedRealtime()
                val engine = ocrEngine
                val scope = ocrScope
                if (engine == null || scope == null) {
                    bitmap.recycle()
                    ocrInFlight.set(false)
                    return@setOnImageAvailableListener
                }

                scope.launch {
                    try {
                        val result = engine.recognize(bitmap, language)
                        val ocrDuration = android.os.SystemClock.elapsedRealtime() - ocrStartedAt
                        val diagnostics = "OCR ${ocrDuration}ms • إطارات ${processedFrames.get()} • متشابهة متخطاة ${skippedUnchangedFrames.get()}"
                        sendOcrResult(result.text, null, result.engine.name, diagnostics = diagnostics)
                        val sourceText = result.text.trim()
                        val translator = offlineTranslator
                        val activeScope = ocrScope
                        if (sourceText.isNotBlank() && sourceText != lastTranslationSource &&
                            translator != null && activeScope != null &&
                            translationInFlight.compareAndSet(false, true)
                        ) {
                            lastTranslationSource = sourceText
                            activeScope.launch {
                                try {
                                    val translated = translator.translate(sourceText)
                                    sendOcrResult(sourceText, null, result.engine.name, translated)
                                } catch (cancelled: CancellationException) {
                                    throw cancelled
                                } catch (error: Exception) {
                                    // Allow the same unchanged source text to retry
                                    // on a later frame after a transient model failure.
                                    lastTranslationSource = ""
                                    sendOcrResult(
                                        sourceText,
                                        "تعذر تجهيز/تشغيل نموذج الترجمة: " + (error.message ?: "خطأ غير معروف"),
                                        result.engine.name
                                    )
                                } finally {
                                    translationInFlight.set(false)
                                }
                            }
                        }
                    } catch (cancelled: CancellationException) {
                        throw cancelled
                    } catch (error: Exception) {
                        sendOcrResult("", error.message ?: "فشل OCR", engine.id.name)
                    } finally {
                        if (!bitmap.isRecycled) bitmap.recycle()
                        ocrInFlight.set(false)
                    }
                }
            }, workerHandler)
        }

        virtualDisplay = projection?.createVirtualDisplay(
            "FLAFYO-Screen-Capture",
            metrics.widthPixels,
            metrics.heightPixels,
            metrics.densityDpi,
            DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
            imageReader?.surface,
            null,
            workerHandler
        )
    }

    /**
     * ImageReader RGBA buffers may include row padding. Copy into a padded bitmap
     * using rowStride/pixelStride, then crop to the actual display width.
     */
    private fun imageToBitmap(image: Image): Bitmap {
        require(image.format == PixelFormat.RGBA_8888) { "صيغة إطار الشاشة غير مدعومة" }
        val plane = image.planes.first()
        val pixelStride = plane.pixelStride
        val rowStride = plane.rowStride
        require(pixelStride >= 4 && rowStride >= image.width * pixelStride) {
            "بيانات إطار الشاشة غير صالحة"
        }

        val paddedWidth = rowStride / pixelStride
        val paddedBitmap = Bitmap.createBitmap(paddedWidth, image.height, Bitmap.Config.ARGB_8888)
        val buffer: ByteBuffer = plane.buffer
        buffer.rewind()
        paddedBitmap.copyPixelsFromBuffer(buffer)
        // createBitmap may return the source object when no crop is needed.
        // Recycling paddedBitmap unconditionally would then recycle the frame
        // that is about to be passed to OCR on devices without row padding.
        if (paddedWidth == image.width) return paddedBitmap
        val cropped = Bitmap.createBitmap(paddedBitmap, 0, 0, image.width, image.height)
        paddedBitmap.recycle()
        return cropped
    }

    /**
     * Samples luminance on a denser grid. Comparing samples rather than a hash
     * tolerates tiny rendering noise while detecting meaningful local changes.
     * The baseline is updated only when a frame is accepted for OCR.
     */
    private fun frameSamples(bitmap: Bitmap): IntArray {
        val xSteps = 32
        val ySteps = 24
        val samples = IntArray(xSteps * ySteps)
        var index = 0
        for (y in 0 until ySteps) {
            val py = ((y + 0.5f) * bitmap.height / ySteps).toInt().coerceIn(0, bitmap.height - 1)
            for (x in 0 until xSteps) {
                val px = ((x + 0.5f) * bitmap.width / xSteps).toInt().coerceIn(0, bitmap.width - 1)
                val color = bitmap.getPixel(px, py)
                val red = (color ushr 16) and 0xFF
                val green = (color ushr 8) and 0xFF
                val blue = color and 0xFF
                samples[index++] = (red * 299 + green * 587 + blue * 114) / 1000
            }
        }
        return samples
    }

    private fun hasMeaningfulFrameChange(previous: IntArray?, current: IntArray): Boolean {
        if (previous == null || previous.size != current.size) return true
        var changedSamples = 0
        var totalDifference = 0L
        for (index in current.indices) {
            val difference = kotlin.math.abs(current[index] - previous[index])
            totalDifference += difference
            if (difference >= 12) changedSamples++
        }
        val meanDifference = totalDifference.toDouble() / current.size
        // A few changed grid points catch small text changes; mean difference
        // also catches broad, subtle scene transitions.
        return changedSamples >= 4 || meanDifference >= 3.5
    }

    /**
     * Earlier development builds stored freeform bounds as raw overlay pixels.
     * Convert those once to normalized coordinates so app updates do not turn
     * a previously selected region into a tiny or misplaced crop.
     */
    private fun migrateRegionCoordinates(prefs: android.content.SharedPreferences, frameWidth: Int, frameHeight: Int) {
        if (prefs.getInt(KEY_REGION_COORDINATE_VERSION, 0) >= 1) return
        if (prefs.contains(KEY_REGION_LEFT) && prefs.contains(KEY_REGION_TOP) &&
            prefs.contains(KEY_REGION_RIGHT) && prefs.contains(KEY_REGION_BOTTOM)
        ) {
            val oldLeft = prefs.getInt(KEY_REGION_LEFT, 0).coerceIn(0, frameWidth - 1)
            val oldTop = prefs.getInt(KEY_REGION_TOP, 0).coerceIn(0, frameHeight - 1)
            val oldRight = prefs.getInt(KEY_REGION_RIGHT, frameWidth).coerceIn(oldLeft + 1, frameWidth)
            val oldBottom = prefs.getInt(KEY_REGION_BOTTOM, frameHeight).coerceIn(oldTop + 1, frameHeight)
            prefs.edit()
                .putInt(KEY_REGION_LEFT, oldLeft * 10000 / frameWidth)
                .putInt(KEY_REGION_TOP, oldTop * 10000 / frameHeight)
                .putInt(KEY_REGION_RIGHT, (oldRight * 10000 / frameWidth).coerceIn(1, 10000))
                .putInt(KEY_REGION_BOTTOM, (oldBottom * 10000 / frameHeight).coerceIn(1, 10000))
                .putInt(KEY_REGION_COORDINATE_VERSION, 1)
                .apply()
        } else {
            prefs.edit().putInt(KEY_REGION_COORDINATE_VERSION, 1).apply()
        }
    }

    private fun showRegionSelector() {
        if (!android.provider.Settings.canDrawOverlays(this)) return
        selectingRegion = true
        val manager = getSystemService(WINDOW_SERVICE) as WindowManager
        val selector = RegionSelectionView(this) { left, top, right, bottom ->
            getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE).edit()
                .putInt(KEY_REGION_LEFT, left)
                .putInt(KEY_REGION_TOP, top)
                .putInt(KEY_REGION_RIGHT, right)
                .putInt(KEY_REGION_BOTTOM, bottom)
                .putInt(KEY_REGION_COORDINATE_VERSION, 1)
                .apply()
            selectingRegion = false
            removeRegionSelector()
        }
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
            PixelFormat.TRANSLUCENT
        ).apply { gravity = Gravity.TOP or Gravity.START }
        selectorWindowManager = manager
        selectorView = selector
        runCatching { manager.addView(selector, params) }
            .onFailure {
                selectingRegion = false
                selectorView = null
                selectorWindowManager = null
                sendOcrResult("", "تعذر فتح أداة تحديد المنطقة: ${it.message}")
            }
    }

    private fun removeRegionSelector() {
        val view = selectorView ?: return
        runCatching { selectorWindowManager?.removeView(view) }
        selectorView = null
        selectorWindowManager = null
    }

    private fun showOcrOverlay() {
        if (!android.provider.Settings.canDrawOverlays(this) || overlayView != null) return
        val density = resources.displayMetrics.density
        val label = TextView(this).apply {
            text = "FLAFYO  •  في انتظار النص..."
            setTextColor(Color.WHITE)
            textSize = 14f
            typeface = Typeface.DEFAULT_BOLD
            setPadding((14 * density).toInt(), (10 * density).toInt(), (14 * density).toInt(), (10 * density).toInt())
            maxLines = 4
            ellipsize = android.text.TextUtils.TruncateAt.END
            background = GradientDrawable().apply {
                setColor(0xE817202C.toInt())
                cornerRadius = 14 * density
                setStroke((1 * density).toInt(), 0xFF00D9A5.toInt())
            }
            alpha = 0.94f
        }
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or
                WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
            y = (28 * density).toInt()
        }
        overlayWindowManager = getSystemService(WINDOW_SERVICE) as WindowManager
        runCatching {
            overlayWindowManager?.addView(label, params)
            overlayView = label
        }.onFailure {
            sendOcrResult("", "تعذر إظهار النافذة العائمة: ${it.message}")
        }
    }

    private fun updateOcrOverlay(text: String, error: String?, translatedText: String? = null) {
        Handler(mainLooper).post {
            val label = overlayView ?: return@post
            label.text = when {
                error != null -> "FLAFYO  •  $error"
                !translatedText.isNullOrBlank() -> "FLAFYO  •  $translatedText"
                text.isBlank() -> "FLAFYO  •  لم يتم العثور على نص"
                else -> "FLAFYO  •  $text"
            }
        }
    }

    private fun removeOcrOverlay() {
        val view = overlayView ?: return
        runCatching { overlayWindowManager?.removeView(view) }
        overlayView = null
        overlayWindowManager = null
    }

    private fun sendOcrResult(
        text: String,
        error: String?,
        engine: String? = null,
        translatedText: String? = null,
        diagnostics: String? = null
    ) {
        updateOcrOverlay(text, error, translatedText)
        sendBroadcast(Intent(ACTION_OCR_RESULT).apply {
            setPackage(packageName)
            putExtra(EXTRA_OCR_TEXT, text)
            putExtra(EXTRA_OCR_ERROR, error)
            putExtra(EXTRA_OCR_ENGINE, engine)
            putExtra(EXTRA_TRANSLATED_TEXT, translatedText)
            putExtra(EXTRA_DIAGNOSTICS, diagnostics)
        })
    }

    private fun currentOcrIntervalMs(): Long {
        val mode = getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
            .getString(KEY_PERFORMANCE_MODE, PERFORMANCE_BALANCED)
        return when (mode) {
            PERFORMANCE_FAST -> 500L
            PERFORMANCE_BATTERY -> 1600L
            else -> 900L
        }
    }

    private fun stopCapture() {
        ocrScope?.cancel()
        ocrScope = null
        (ocrEngine as? MlKitOcrEngine)?.close()
        ocrEngine = null
        offlineTranslator?.close()
        offlineTranslator = null
        translationInFlight.set(false)
        lastTranslationSource = ""
        lastFrameSamples = null
        skippedUnchangedFrames.set(0)
        processedFrames.set(0)
        ocrInFlight.set(false)
        selectingRegion = false
        removeRegionSelector()
        removeOcrOverlay()

        virtualDisplay?.release()
        virtualDisplay = null
        imageReader?.setOnImageAvailableListener(null, null)
        imageReader?.close()
        imageReader = null
        projection?.unregisterCallback(projectionCallback)
        projection?.stop()
        projection = null
        workerThread?.quitSafely()
        workerThread = null
        workerHandler = null
        stopForeground(STOP_FOREGROUND_REMOVE)
    }

    private val projectionCallback = object : MediaProjection.Callback() {
        override fun onStop() {
            stopCapture()
            stopSelf()
        }
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(CHANNEL_ID, "FLAFYO screen translation", NotificationManager.IMPORTANCE_LOW)
            getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
        }
    }

    private fun buildNotification(): Notification =
        NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.ic_menu_view)
            .setContentTitle("FLAFYO Game Translator")
            .setContentText("التقاط الشاشة وقراءة النصوص مفعّلان")
            .setOngoing(true)
            .build()

    override fun onDestroy() {
        stopCapture()
        super.onDestroy()
    }

    companion object {
        const val ACTION_START = "com.flafyo.gametranslator.capture.START"
        const val ACTION_STOP = "com.flafyo.gametranslator.capture.STOP"
        const val ACTION_OCR_RESULT = "com.flafyo.gametranslator.capture.OCR_RESULT"
        const val EXTRA_RESULT_CODE = "capture_result_code"
        const val EXTRA_RESULT_DATA = "capture_result_data"
        const val EXTRA_OCR_TEXT = "ocr_text"
        const val EXTRA_OCR_ERROR = "ocr_error"
        const val EXTRA_OCR_ENGINE = "ocr_engine"
        const val EXTRA_TRANSLATED_TEXT = "translated_text"
        const val EXTRA_DIAGNOSTICS = "diagnostics"
        const val PREFS_NAME = "flafyo_ocr_settings"
        const val KEY_ENGINE = "selected_engine"
        const val KEY_LANGUAGE = "selected_language"
        const val KEY_PERFORMANCE_MODE = "performance_mode"
        const val PERFORMANCE_FAST = "fast"
        const val PERFORMANCE_BALANCED = "balanced"
        const val PERFORMANCE_BATTERY = "battery"
        const val KEY_CENTER_REGION = "ocr_center_region"
        const val KEY_FREEFORM_REGION = "ocr_freeform_region"
        const val KEY_REGION_LEFT = "ocr_region_left"
        const val KEY_REGION_TOP = "ocr_region_top"
        const val KEY_REGION_RIGHT = "ocr_region_right"
        const val KEY_REGION_BOTTOM = "ocr_region_bottom"
        const val KEY_REGION_COORDINATE_VERSION = "ocr_region_coordinate_version"
        private const val CHANNEL_ID = "flafyo_screen_capture"
        private const val NOTIFICATION_ID = 4107
    }
}
