package com.oldplayer.app.ui

import android.graphics.*
import com.oldplayer.core.library.PlayStat
import com.oldplayer.core.library.YearReportData
import com.oldplayer.core.t
import java.io.ByteArrayOutputStream

/** Renders a 1080×1920 shareable listening year-in-review card on Android Canvas. */
object YearReportRenderer {
    const val WIDTH = 1080
    const val HEIGHT = 1920

    fun render(data: YearReportData): Bitmap {
        val bmp = Bitmap.createBitmap(WIDTH, HEIGHT, Bitmap.Config.ARGB_8888)
        val c = Canvas(bmp)

        val bg = Paint().apply {
            shader = LinearGradient(0f, 0f, WIDTH.toFloat(), HEIGHT.toFloat(), Color.rgb(18, 22, 36), Color.rgb(10, 12, 20), Shader.TileMode.CLAMP)
        }
        c.drawRect(0f, 0f, WIDTH.toFloat(), HEIGHT.toFloat(), bg)

        val g1 = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            shader = RadialGradient(180f, 260f, 420f, Color.argb(90, 56, 180, 240), Color.TRANSPARENT, Shader.TileMode.CLAMP)
        }
        c.drawCircle(180f, 260f, 420f, g1)
        val g2 = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            shader = RadialGradient(920f, 1520f, 460f, Color.argb(70, 229, 46, 113), Color.TRANSPARENT, Shader.TileMode.CLAMP)
        }
        c.drawCircle(920f, 1520f, 460f, g2)

        val accent = Color.rgb(86, 200, 245)
        val pink = Color.rgb(235, 90, 145)
        val dim = Color.rgb(176, 190, 210)
        fun textPaint(color: Int, size: Float, bold: Boolean = false) = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.color = color
            textSize = size
            typeface = if (bold) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
        }

        c.drawText("OLD PLAYER", 80f, 115f, textPaint(accent, 30f, true))
        c.drawText(t("${data.year} 听歌年报", "${data.year} Year in Music"), 80f, 210f, textPaint(Color.WHITE, 72f, true))

        val card = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(40, 255, 255, 255) }
        c.drawRoundRect(RectF(80f, 270f, 1000f, 480f), 24f, 24f, card)
        val hours = "%.1f".format(data.totalMs / 3_600_000.0)
        c.drawText("${data.totalPlays}", 130f, 375f, textPaint(Color.WHITE, 66f, true))
        c.drawText(t("播放次数", "Plays"), 130f, 425f, textPaint(dim, 26f))
        c.drawText("${hours}h", 430f, 375f, textPaint(accent, 66f, true))
        c.drawText(t("聆听时长", "Hours"), 430f, 425f, textPaint(dim, 26f))
        c.drawText("${data.uniqueArtists}", 730f, 375f, textPaint(pink, 66f, true))
        c.drawText(t("位艺术家", "Artists"), 730f, 425f, textPaint(dim, 26f))

        c.drawText(t("每月听歌", "Monthly plays"), 80f, 570f, textPaint(Color.WHITE, 34f, true))
        val barAccent = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = accent }
        val barPink = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = pink }
        val maxMonth = maxOf(1, data.monthlyPlays.maxOrNull() ?: 1)
        for (m in 0 until 12) {
            val x = 88f + m * 76f
            val h = maxOf(8f, 200f * data.monthlyPlays[m] / maxMonth)
            c.drawRoundRect(RectF(x, 810f - h, x + 46f, 810f), 8f, 8f, barAccent)
            c.drawText("${m + 1}", x + if (m >= 9) 8f else 15f, 845f, textPaint(dim, 22f))
        }

        fun section(title: String, items: List<PlayStat>, startY: Float, bar: Paint): Float {
            var y = startY
            c.drawText(title, 80f, y, textPaint(Color.WHITE, 34f, true))
            y += 56f
            val max = maxOf(1, items.firstOrNull()?.plays ?: 1)
            for (i in 0 until minOf(5, items.size)) {
                val item = items[i]
                val label = "${i + 1}. ${item.label}".let { if (it.length > 26) it.take(25) + "…" else it }
                c.drawText(label, 80f, y, textPaint(Color.WHITE, 28f))
                c.drawText(t("${item.plays} 次", "${item.plays}"), 860f, y, textPaint(dim, 26f))
                c.drawRoundRect(RectF(80f, y + 14f, 80f + maxOf(20f, 920f * item.plays / max), y + 22f), 4f, 4f, bar)
                y += 66f
            }
            if (items.isEmpty()) {
                c.drawText(t("暂无记录", "No data yet"), 80f, y, textPaint(dim, 26f))
                y += 52f
            }
            return y + 40f
        }

        var y = 945f
        y = section(t("最常听的艺术家", "Top artists"), data.topArtists, y, barAccent)
        section(t("最常听的歌曲", "Top songs"), data.topSongs, y, barPink)

        if (data.topGenre.isNotBlank()) c.drawText(t("最爱流派：${data.topGenre}", "Top genre: ${data.topGenre}"), 80f, 1765f, textPaint(accent, 32f, true))
        c.drawText(t("由 Old Player 本地数据生成", "Generated locally by Old Player"), 80f, 1840f, textPaint(dim, 24f))
        return bmp
    }

    fun toPng(bmp: Bitmap): ByteArray = ByteArrayOutputStream().also { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
}
