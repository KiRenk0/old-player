package com.oldplayer.app.ui

import android.annotation.SuppressLint
import android.graphics.*
import android.os.Build
import android.provider.Settings
import android.text.TextPaint
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.WindowManager

/** The line being sung, small, on the status bar of the phone. Touches go through. */
class StatusLyrics(private val ui: Ui) {
    private val windows = ui.context.getSystemService(WindowManager::class.java)
    private var view: LineView? = null

    /** Shows, hides or changes the window after a setting was changed. Main thread only. */
    fun update() {
        val wanted = ui.settings.statusLyrics && Settings.canDrawOverlays(ui.context)
        view?.let { old -> if (!wanted) { windows.removeView(old); view = null } else { windows.updateViewLayout(old, place()); old.invalidate() } }
        if (wanted && view == null) view = LineView().also { windows.addView(it, place()) }
    }

    @SuppressLint("DiscouragedApi", "InternalInsetResource") // there is no other way to ask without a window of one's own
    private fun height(): Int {
        val r = ui.context.resources
        val id = r.getIdentifier("status_bar_height", "dimen", "android")
        return if (id > 0) r.getDimensionPixelSize(id) else (24 * r.displayMetrics.density).toInt()
    }

    private fun place() = WindowManager.LayoutParams().apply {
        type = WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
        flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
            WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS
        if (Build.VERSION.SDK_INT >= 28) layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
        alpha = 0.8f // only a window this faint lets touches through on newer Androids
        format = PixelFormat.TRANSLUCENT
        gravity = Gravity.TOP or when (ui.settings.statusLyricsPlace) { 0 -> Gravity.START; 2 -> Gravity.END; else -> Gravity.CENTER_HORIZONTAL }
        val screen = ui.context.resources.displayMetrics
        width = (screen.widthPixels * 0.42f).toInt()
        height = this@StatusLyrics.height()
        // Beside the clock at the left, beside the battery at the right.
        x = if (ui.settings.statusLyricsPlace == 1) 0 else (64 * screen.density).toInt()
        y = 0
    }

    private inner class LineView : View(ui.context) {
        private val dp = resources.displayMetrics.density
        private val paint = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Typeface.DEFAULT_BOLD; setShadowLayer(2f * dp, 0f, 0f, 0xE0000000.toInt()) }

        override fun onDraw(c: Canvas) {
            val line = ui.lineNow()
            val text = line?.text ?: if (ui.playing) ui.track?.displayTitle.orEmpty() else ""
            if (ui.playing && text.isNotEmpty()) {
                paint.textSize = minOf(13 * dp, height * 0.62f)
                val shown = TextUtils.ellipsize(text, paint, width.toFloat(), TextUtils.TruncateAt.END).toString()
                val wide = paint.measureText(shown)
                val x = when (ui.settings.statusLyricsPlace) { 0 -> 0f; 2 -> width - wide; else -> (width - wide) / 2 }
                val y = (height - paint.ascent() - paint.descent()) / 2
                val sung = if (line == null || !line.hasWords && !ui.singEnabled) 1f else line.karaokeProgress(ui.lyricMs()).toFloat()
                paint.color = 0x90FFFFFF.toInt()
                if (sung < 1) c.drawText(shown, x, y, paint)
                c.save()
                c.clipRect(x, 0f, x + wide * sung, height.toFloat())
                paint.color = Color.WHITE
                c.drawText(shown, x, y, paint)
                c.restore()
            }
            if (windowVisibility == VISIBLE && isAttachedToWindow) postInvalidateDelayed(if (ui.playing) 80 else 600)
        }
    }
}
