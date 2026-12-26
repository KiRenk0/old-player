package com.oldplayer.app.ui

import android.annotation.SuppressLint
import android.content.Intent
import android.graphics.*
import android.provider.Settings
import android.text.TextPaint
import android.view.*
import androidx.compose.ui.graphics.asAndroidPath
import com.oldplayer.app.MainActivity
import com.oldplayer.core.t
import kotlin.math.abs
import kotlin.math.min

/** The line being sung, floating above other apps. Drag to move; a touch also shows a lock and a cross for a moment. */
class FloatingLyrics(private val ui: Ui) {
    private val windows = ui.context.getSystemService(WindowManager::class.java)
    private var view: LineView? = null
    val allowed get() = Settings.canDrawOverlays(ui.context)

    /** Shows, hides or changes the window after a setting was changed. Main thread only. */
    fun update() {
        val wanted = ui.settings.floatingLyrics && allowed
        view?.let { old -> if (!wanted) { windows.removeView(old); view = null } else { old.setUp(); windows.updateViewLayout(old, place(old)) } }
        if (wanted && view == null) view = LineView().also { windows.addView(it, place(it)) }
    }

    private fun place(v: LineView) = ((v.layoutParams as? WindowManager.LayoutParams) ?: WindowManager.LayoutParams()).apply {
        val locked = ui.settings.floatingLocked
        type = WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
        flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or if (locked) WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE else 0
        // Only a window this faint lets touches through on newer Androids.
        alpha = if (locked) 0.8f else 1f
        format = PixelFormat.TRANSLUCENT
        gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
        width = WindowManager.LayoutParams.MATCH_PARENT
        height = WindowManager.LayoutParams.WRAP_CONTENT
        y = ui.settings.floatingY.takeIf { it >= 0 } ?: (120 * v.resources.displayMetrics.density).toInt()
    }

    @SuppressLint("ViewConstructor")
    private inner class LineView : View(ui.context) {
        private val dp = resources.displayMetrics.density
        private val big = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Typeface.DEFAULT_BOLD }
        private val small = TextPaint(Paint.ANTI_ALIAS_FLAG)
        private val plain = Paint(Paint.ANTI_ALIAS_FLAG)
        private var toolsUntil = 0L
        private var grabbed = 0f
        private var moved = false
        private val showsTools get() = System.currentTimeMillis() < toolsUntil

        init { setUp() }

        fun setUp() {
            big.textSize = ui.settings.floatingSize * dp
            small.textSize = big.textSize * 0.68f
            for (p in listOf(big, small)) p.setShadowLayer(2.5f * dp, 0f, dp, 0xE0000000.toInt())
            requestLayout()
            invalidate()
        }

        override fun onMeasure(w: Int, h: Int) = setMeasuredDimension(MeasureSpec.getSize(w), (big.fontSpacing + small.fontSpacing + 16 * dp).toInt())

        override fun onDraw(c: Canvas) {
            if (showsTools) {
                plain.color = 0x90101418.toInt()
                c.drawRoundRect(4 * dp, 0f, width - 4 * dp, height.toFloat(), 8 * dp, 8 * dp, plain)
                icon(c, Icons.Lock, 24 * dp)
                icon(c, Icons.Close, width - 24 * dp)
            }
            val doc = ui.lyrics
            val ms = (ui.exactPosition() * 1000).toInt() + ui.lyricOffsetMs
            val i = if (doc.synced) doc.indexAt(ms) else -1
            val line = doc.lines.getOrNull(i)
            val text = line?.text ?: ui.track?.let { "${it.displayTitle} - ${it.displayArtist}" } ?: ""
            val under = line?.translation?.lineSequence()?.firstOrNull() ?: if (doc.synced) doc.lines.getOrNull(i + 1)?.text.orEmpty() else ""
            val top = 6 * dp - big.ascent()
            val style = com.oldplayer.core.lyrics.LyricStyle.parse(ui.settings.lyricStyle)
            val progress = if (line == null) 0f else if (style == com.oldplayer.core.lyrics.LyricStyle.Standard) line.progress(ms).toFloat() else line.karaokeProgress(ms).toFloat()
            val sungColor = when (style) {
                com.oldplayer.core.lyrics.LyricStyle.RetroKaraoke -> 0xFFFFE066.toInt()
                com.oldplayer.core.lyrics.LyricStyle.AppleMusic -> 0xFFFFF4CC.toInt()
                com.oldplayer.core.lyrics.LyricStyle.Standard -> 0xFF6FD3FF.toInt()
            }
            write(c, big, text, top, 0xFFFFFFFF.toInt(), progress, sungColor)
            write(c, small, under, top + big.descent() - small.ascent() + 2 * dp, 0xFFE4E8EC.toInt(), 0f, sungColor)
            // Words light up smoothly; whole lines only need a look now and then.
            if (windowVisibility == VISIBLE && isAttachedToWindow) if (ui.playing && (line?.hasWords == true || style != com.oldplayer.core.lyrics.LyricStyle.Standard)) postInvalidateOnAnimation() else postInvalidateDelayed(if (ui.playing || showsTools) 120 else 600)
        }

        private fun write(c: Canvas, p: TextPaint, text: String, y: Float, ink: Int, sung: Float, sungColor: Int) {
            if (text.isEmpty()) return
            val room = width - 32 * dp
            val normal = p.textSize
            val w = p.measureText(text)
            if (w > room) p.textSize = normal * maxOf(0.55f, room / w) // long lines shrink a little, then lose their end
            val shown = android.text.TextUtils.ellipsize(text, p, room, android.text.TextUtils.TruncateAt.END).toString()
            val wide = p.measureText(shown)
            val x = (width - wide) / 2
            p.color = ink
            c.drawText(shown, x, y, p)
            if (sung > 0) {
                c.save()
                c.clipRect(x, 0f, x + wide * min(1f, sung), height.toFloat())
                p.color = sungColor
                c.drawText(shown, x, y, p)
                c.restore()
            }
            p.textSize = normal
        }

        private fun icon(c: Canvas, path: androidx.compose.ui.graphics.Path, x: Float) {
            plain.color = 0xFFE8ECF0.toInt()
            c.save()
            c.translate(x - 10 * dp, height / 2f - 10 * dp)
            c.scale(20 * dp / 24, 20 * dp / 24)
            c.drawPath(path.asAndroidPath(), plain)
            c.restore()
        }

        @SuppressLint("ClickableViewAccessibility") // a caption, not a control; the same choices are in the settings
        override fun onTouchEvent(e: MotionEvent): Boolean {
            val at = layoutParams as WindowManager.LayoutParams
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> { grabbed = e.rawY - at.y; moved = false }
                MotionEvent.ACTION_MOVE -> {
                    val y = (e.rawY - grabbed).toInt().coerceIn(0, resources.displayMetrics.heightPixels - height)
                    if (moved || abs(y - at.y) > 8 * dp) { moved = true; at.y = y; windows.updateViewLayout(this, at) }
                }
                MotionEvent.ACTION_UP -> {
                    if (moved) ui.settings.floatingY = at.y
                    else if (showsTools && e.x < 48 * dp) { ui.settings.floatingLocked = true; ui.music.message(t("已锁定，可在设置里解锁", "Locked. Unlock it in the settings")); update(); return true }
                    else if (showsTools && e.x > width - 48 * dp) { ui.settings.floatingLyrics = false; update(); return true }
                    else if (showsTools) ui.context.startActivity(Intent(ui.context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                    toolsUntil = System.currentTimeMillis() + 3000
                    invalidate()
                }
            }
            return true
        }
    }
}
