package com.poormanspedal.surface

import android.content.Context
import android.graphics.BitmapFactory
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.util.AttributeSet
import android.view.MotionEvent
import android.view.View
import kotlin.math.min

/**
 * Native renderer and touch capture for a PC-supplied screen.
 *
 * The PC owns semantics; this view only draws the definition and reports normalized
 * multi-touch samples. Pressed feedback is local and immediate, independent of the link.
 */
class SurfaceCanvasView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null,
) : View(context, attrs) {

    var onTouchSamples: ((List<TouchSample>) -> Unit)? = null
    var onSurfaceResized: ((width: Int, height: Int, densityDpi: Int) -> Unit)? = null

    var vibrateWhilePressed: Boolean = false
        set(value) {
            field = value
            updateVibration()
        }

    @Suppress("DEPRECATION")
    private val vibrator = context.getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
    private var vibrating = false
    private var screen: ScreenDefinition? = null
    private val captured = HashMap<Int, RegionDefinition>()

    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val woodPaint = Paint().apply {
        shader = BitmapShader(
            BitmapFactory.decodeResource(resources, R.drawable.wood_light),
            Shader.TileMode.REPEAT,
            Shader.TileMode.REPEAT,
        )
    }
    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        typeface = Typeface.create(Typeface.DEFAULT, Typeface.BOLD)
    }
    private val rect = RectF()

    val hasScreen: Boolean
        get() = screen != null

    fun setScreen(definition: ScreenDefinition?) {
        screen = definition
        if (definition == null) captured.clear()
        updateVibration()
        invalidate()
    }

    override fun onSizeChanged(width: Int, height: Int, oldWidth: Int, oldHeight: Int) {
        super.onSizeChanged(width, height, oldWidth, oldHeight)
        if (width > 0 && height > 0) {
            onSurfaceResized?.invoke(width, height, resources.displayMetrics.densityDpi)
        }
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)

        val current = screen
        if (current == null) {
            canvas.drawColor(Color.BLACK)
            return
        }

        canvas.drawColor(current.background)
        if (current.backgroundTexture == "wood") canvas.drawPaint(woodPaint)
        val viewWidth = width.toFloat()
        val viewHeight = height.toFloat()

        for (region in current.regions) {
            val normalized = region.rect
            rect.set(
                normalized.x * viewWidth,
                normalized.y * viewHeight,
                (normalized.x + normalized.width) * viewWidth,
                (normalized.y + normalized.height) * viewHeight,
            )

            val pressed = captured.values.any { it.id == region.id }
            fillPaint.style = Paint.Style.FILL
            fillPaint.color = if (pressed) region.pressedColor else region.color

            when (region.shape) {
                "rounded" -> {
                    val radius = region.radius * min(rect.width(), rect.height())
                    canvas.drawRoundRect(rect, radius, radius, fillPaint)
                }
                "circle" -> {
                    val radius = min(rect.width(), rect.height()) / 2f
                    canvas.drawCircle(rect.centerX(), rect.centerY(), radius, fillPaint)
                }
                "ellipse" -> canvas.drawOval(rect, fillPaint)
                else -> canvas.drawRect(rect, fillPaint)
            }

            val label = region.label
            if (!label.isNullOrEmpty()) {
                textPaint.color = region.labelColor
                textPaint.textSize = (region.labelSize * rect.height()).coerceAtLeast(1f)
                val labelWidth = textPaint.measureText(label)
                val availableWidth = rect.width() * 0.9f
                if (labelWidth > availableWidth && availableWidth > 0f) {
                    textPaint.textSize *= availableWidth / labelWidth
                }
                val metrics = textPaint.fontMetrics
                val baseline = rect.centerY() - (metrics.ascent + metrics.descent) / 2f
                canvas.drawText(label, rect.centerX(), baseline, textPaint)
            }
        }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val current = screen

        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                captured.clear()
                emitDown(event, event.actionIndex, current)
                invalidate()
            }

            MotionEvent.ACTION_POINTER_DOWN -> {
                emitDown(event, event.actionIndex, current)
                invalidate()
            }

            MotionEvent.ACTION_MOVE -> emitMove(event)

            MotionEvent.ACTION_POINTER_UP -> {
                val pointerId = event.getPointerId(event.actionIndex)
                emitSample(event, event.actionIndex, TouchAction.UP, 0, event.eventTime)
                captured.remove(pointerId)
                invalidate()
            }

            MotionEvent.ACTION_UP -> {
                val pointerId = event.getPointerId(event.actionIndex)
                emitSample(event, event.actionIndex, TouchAction.UP, 0, event.eventTime)
                captured.remove(pointerId)
                invalidate()
            }

            MotionEvent.ACTION_CANCEL -> {
                val samples = ArrayList<TouchSample>(event.pointerCount)
                for (index in 0 until event.pointerCount) {
                    samples += currentSample(event, index, TouchAction.CANCEL, 0)
                }
                captured.clear()
                invalidate()
                if (samples.isNotEmpty()) onTouchSamples?.invoke(samples)
            }
        }

        updateVibration()
        return true
    }

    override fun onWindowFocusChanged(hasWindowFocus: Boolean) {
        super.onWindowFocusChanged(hasWindowFocus)
        if (!hasWindowFocus && captured.isNotEmpty()) {
            captured.clear()
            invalidate()
        }
        updateVibration()
    }

    override fun onDetachedFromWindow() {
        super.onDetachedFromWindow()
        if (vibrating) vibrator.cancel()
        vibrating = false
    }

    @Suppress("DEPRECATION")
    private fun updateVibration() {
        val shouldVibrate = vibrateWhilePressed && captured.isNotEmpty() && hasWindowFocus() && vibrator.hasVibrator()
        if (shouldVibrate == vibrating) return
        if (shouldVibrate) {
            val pattern = longArrayOf(0, 100)
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                vibrator.vibrate(VibrationEffect.createWaveform(pattern, 0))
            } else {
                vibrator.vibrate(pattern, 0)
            }
        } else {
            vibrator.cancel()
        }
        vibrating = shouldVibrate
    }

    private fun emitDown(event: MotionEvent, index: Int, current: ScreenDefinition?) {
        if (current != null) {
            val x = normalized(event.getX(index), width)
            val y = normalized(event.getY(index), height)
            val region = current.hitTest(x, y)
            if (region != null) {
                captured[event.getPointerId(index)] = region
            }
        }

        emitSample(event, index, TouchAction.DOWN, 0, event.eventTime)
    }

    private fun emitMove(event: MotionEvent) {
        val samples = ArrayList<TouchSample>(
            event.pointerCount * (event.historySize + 1),
        )

        for (historyIndex in 0 until event.historySize) {
            val eventTime = event.getHistoricalEventTime(historyIndex)
            for (pointerIndex in 0 until event.pointerCount) {
                samples += historicalSample(event, pointerIndex, historyIndex, eventTime)
            }
        }

        for (pointerIndex in 0 until event.pointerCount) {
            samples += currentSample(event, pointerIndex, TouchAction.MOVE, 0)
        }

        if (samples.isNotEmpty()) onTouchSamples?.invoke(samples)
    }

    private fun emitSample(
        event: MotionEvent,
        index: Int,
        action: Int,
        extraFlags: Int,
        eventTime: Long,
    ) {
        val sample = TouchSample(
            action = action,
            pointerId = event.getPointerId(index),
            flags = extraFlags or TouchFlags.PRESSURE_VALID,
            x = quantize(event.getX(index), width),
            y = quantize(event.getY(index), height),
            pressure = pressure(event.getPressure(index)),
            timestampMs = eventTime.toInt(),
        )
        onTouchSamples?.invoke(listOf(sample))
    }

    private fun currentSample(
        event: MotionEvent,
        index: Int,
        action: Int,
        extraFlags: Int,
    ): TouchSample = TouchSample(
        action = action,
        pointerId = event.getPointerId(index),
        flags = extraFlags or TouchFlags.PRESSURE_VALID,
        x = quantize(event.getX(index), width),
        y = quantize(event.getY(index), height),
        pressure = pressure(event.getPressure(index)),
        timestampMs = event.eventTime.toInt(),
    )

    private fun historicalSample(
        event: MotionEvent,
        index: Int,
        historyIndex: Int,
        eventTime: Long,
    ): TouchSample = TouchSample(
        action = TouchAction.MOVE,
        pointerId = event.getPointerId(index),
        flags = TouchFlags.PRESSURE_VALID or TouchFlags.HISTORICAL,
        x = quantize(event.getHistoricalX(index, historyIndex), width),
        y = quantize(event.getHistoricalY(index, historyIndex), height),
        pressure = pressure(event.getHistoricalPressure(index, historyIndex)),
        timestampMs = eventTime.toInt(),
    )

    private fun normalized(value: Float, size: Int): Float =
        if (size <= 0) 0f else (value / size).coerceIn(0f, 1f)

    private fun quantize(value: Float, size: Int): Int =
        (normalized(value, size) * 65535f).toInt().coerceIn(0, 65535)

    private fun pressure(value: Float): Int =
        (value.coerceIn(0f, 1f) * 255f).toInt()
}
