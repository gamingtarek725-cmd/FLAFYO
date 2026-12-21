package com.flafyo.gametranslator.capture

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.view.MotionEvent
import android.view.View
import kotlin.math.max
import kotlin.math.min

/**
 * Full-screen touch layer used only while the user chooses an OCR region.
 * Coordinates are normalized to 0..10000 so they remain aligned if Android
 * reports slightly different overlay and MediaProjection dimensions.
 */
internal class RegionSelectionView(
    context: Context,
    private val onSelected: (left: Int, top: Int, right: Int, bottom: Int) -> Unit
) : View(context) {
    private val density = resources.displayMetrics.density
    private val shadePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x99050B13.toInt()
    }
    private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF00D9A5.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 3f * density
    }
    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x3300D9A5
        style = Paint.Style.FILL
    }
    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = android.graphics.Color.WHITE
        textSize = 16f * density
        textAlign = Paint.Align.CENTER
        typeface = android.graphics.Typeface.DEFAULT_BOLD
    }
    private var startX = 0f
    private var startY = 0f
    private var currentX = 0f
    private var currentY = 0f
    private var dragging = false

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        canvas.drawRect(0f, 0f, width.toFloat(), height.toFloat(), shadePaint)
        canvas.drawText("اسحب لتحديد منطقة الترجمة", width / 2f, 54f * density, textPaint)
        canvas.drawText("ارفع إصبعك لحفظ المنطقة", width / 2f, 80f * density, textPaint)
        if (dragging) {
            val rect = selectionRect()
            canvas.drawRect(rect, fillPaint)
            canvas.drawRect(rect, borderPaint)
        }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                startX = event.x.coerceIn(0f, width.toFloat())
                startY = event.y.coerceIn(0f, height.toFloat())
                currentX = startX
                currentY = startY
                dragging = true
                invalidate()
                return true
            }
            MotionEvent.ACTION_MOVE -> {
                if (dragging) {
                    currentX = event.x.coerceIn(0f, width.toFloat())
                    currentY = event.y.coerceIn(0f, height.toFloat())
                    invalidate()
                }
                return true
            }
            MotionEvent.ACTION_UP -> {
                if (!dragging) return true
                currentX = event.x.coerceIn(0f, width.toFloat())
                currentY = event.y.coerceIn(0f, height.toFloat())
                val rect = selectionRect()
                dragging = false
                val minimum = 36f * density
                if (rect.width() >= minimum && rect.height() >= minimum) {
                    onSelected(
                        (rect.left / width * 10000f).toInt().coerceIn(0, 9999),
                        (rect.top / height * 10000f).toInt().coerceIn(0, 9999),
                        (rect.right / width * 10000f).toInt().coerceIn(1, 10000),
                        (rect.bottom / height * 10000f).toInt().coerceIn(1, 10000)
                    )
                } else {
                    invalidate()
                }
                return true
            }
            MotionEvent.ACTION_CANCEL -> {
                dragging = false
                invalidate()
                return true
            }
        }
        return true
    }

    private fun selectionRect(): RectF = RectF(
        min(startX, currentX),
        min(startY, currentY),
        max(startX, currentX),
        max(startY, currentY)
    )
}
