package com.oldplayer.app.ui

import android.graphics.*
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import com.oldplayer.core.library.Track
import com.oldplayer.core.lyrics.LyricLine
import com.oldplayer.core.lyrics.LyricLook

/** Some lines of a song with its cover, as a picture 1080 points wide and as high as the words need. */
object LyricCard {
    enum class Style { Cover, Dark, Light }
    const val MOST = 12
    private const val WIDTH = 1080
    private const val SIDE = 84f
    private const val COVER = 168f

    fun typeface(look: LyricLook): Typeface = if (look.font.isEmpty()) Typeface.DEFAULT_BOLD else Typeface.create(look.font, Typeface.BOLD)

    fun render(track: Track, art: Bitmap?, lines: List<LyricLine>, style: Style, look: LyricLook): Bitmap {
        val cover = if (art?.config == Bitmap.Config.HARDWARE) art.copy(Bitmap.Config.ARGB_8888, false) else art // this is drawn by the processor
        val ink = if (style == Style.Light) 0x1C1F26 else 0xFFFFFF
        fun paint(size: Float, alpha: Float) = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { color = ink or ((alpha * 255).toInt() shl 24); textSize = size; typeface = typeface(look) }
        fun text(s: String, size: Float, alpha: Float) = StaticLayout.Builder.obtain(s, 0, s.length, paint(size, alpha), (WIDTH - 2 * SIDE).toInt())
            .setAlignment(if (look.centered) Layout.Alignment.ALIGN_CENTER else Layout.Alignment.ALIGN_NORMAL).setLineSpacing(0f, 1.12f).setIncludePad(false).build()

        val size = if (lines.size > 8) 46f else if (lines.sumOf { it.text.length } > 160) 50f else 58f
        val parts = ArrayList<Pair<StaticLayout, Float>>()
        for (l in lines) {
            parts.add(text(l.text, size, 1f) to if (parts.isEmpty()) 0f else size * 0.55f)
            (l.reading?.text ?: l.roman)?.takeIf { look.roman }?.let { parts.add(text(it, size * 0.52f, 0.7f) to size * 0.1f) }
            l.translation?.takeIf { look.translation }?.let { parts.add(text(it, size * 0.6f, 0.72f) to size * 0.14f) }
        }
        val words = parts.sumOf { (it.first.height + it.second).toDouble() }.toFloat()
        val top = SIDE + COVER + 72
        val height = maxOf(WIDTH.toFloat(), top + words + 72 + 40 + SIDE).toInt()
        val picture = Bitmap.createBitmap(WIDTH, height, Bitmap.Config.ARGB_8888)
        val c = Canvas(picture)
        val all = RectF(0f, 0f, WIDTH.toFloat(), height.toFloat())
        val smooth = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        val (from, to) = if (style == Style.Light) 0xFFFBFCFD.toInt() to 0xFFE4E8EE.toInt() else 0xFF232733.toInt() to 0xFF0D0F15.toInt()
        c.drawRect(all, Paint().apply { shader = LinearGradient(0f, 0f, 0f, all.bottom, from, to, Shader.TileMode.CLAMP) })
        fun fill(b: Bitmap, into: RectF) { // covers the place and keeps its shape
            val scale = maxOf(into.width() / b.width, into.height() / b.height)
            val w = into.width() / scale
            val h = into.height() / scale
            c.drawBitmap(b, Rect(((b.width - w) / 2).toInt(), ((b.height - h) / 2).toInt(), ((b.width + w) / 2).toInt(), ((b.height + h) / 2).toInt()), into, smooth)
        }
        if (style == Style.Cover && cover != null) {
            fill(blurred(cover), all)
            c.drawColor(0x40000000) // light covers too must leave white letters readable
        }
        val place = RectF(SIDE, SIDE, SIDE + COVER, SIDE + COVER)
        if (cover == null) c.drawRoundRect(place, 14f, 14f, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = ink or (30 shl 24) })
        else { c.save(); c.clipPath(Path().apply { addRoundRect(place, 14f, 14f, Path.Direction.CW) }); fill(cover, place); c.restore() }
        val beside = SIDE + COVER + 36
        val title = paint(42f, 1f)
        val artist = paint(32f, 0.75f)
        fun one(s: String, p: TextPaint, y: Float) = c.drawText(TextUtils.ellipsize(s, p, WIDTH - SIDE - beside, TextUtils.TruncateAt.END).toString(), beside, y, p)
        val high = title.fontSpacing + artist.fontSpacing
        one(track.displayTitle, title, SIDE + (COVER - high) / 2 - title.ascent())
        one(track.displayArtist, artist, SIDE + (COVER - high) / 2 + title.fontSpacing - artist.ascent())
        // The words stand in the middle of what is left when the picture is higher than they need.
        var y = top + maxOf(0f, (height - SIDE - 112 - top - words) / 2)
        for ((t, gap) in parts) {
            y += gap
            c.save(); c.translate(SIDE, y); t.draw(c); c.restore()
            y += t.height
        }
        val name = text("Old Player", 26f, 0.5f)
        c.save(); c.translate(SIDE, height - SIDE - 34); name.draw(c); c.restore()
        return picture
    }
}

/** Small, soft and, below 1, darker, for backgrounds. The graphics chip makes it large again. */
internal fun blurred(cover: Bitmap, light: Float = 0.7f): Bitmap {
    val side = 96
    val keep = (light * 256).toInt()
    val soft = if (cover.config == Bitmap.Config.HARDWARE) cover.copy(Bitmap.Config.ARGB_8888, false) else cover
    val small = Bitmap.createScaledBitmap(soft, side, side, true)
    var from = IntArray(side * side).also { small.getPixels(it, 0, side, 0, 0, side, side) }
    var to = IntArray(from.size)
    // Three passes of a moving average in both directions come close to a true blur. Each pass turns the picture over its diagonal.
    repeat(6) {
        for (y in 0 until side) for (x in 0 until side) {
            var r = 0; var g = 0; var b = 0
            for (k in -RADIUS..RADIUS) from[y * side + (x + k).coerceIn(0, side - 1)].let { r += it shr 16 and 255; g += it shr 8 and 255; b += it and 255 }
            val n = 2 * RADIUS + 1
            to[x * side + y] = 255 shl 24 or (r / n shl 16) or (g / n shl 8) or b / n
        }
        from = to.also { to = from }
    }
    fun part(v: Int) = (v and 255) * keep shr 8
    for (i in from.indices) from[i].let { c -> from[i] = 255 shl 24 or (part(c shr 16) shl 16) or (part(c shr 8) shl 8) or part(c) }
    return Bitmap.createBitmap(from, side, side, Bitmap.Config.ARGB_8888)
}

private const val RADIUS = 7
