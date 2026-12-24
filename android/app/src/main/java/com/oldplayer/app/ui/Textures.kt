package com.oldplayer.app.ui

import android.graphics.Bitmap
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import kotlin.math.floor
import kotlin.math.min
import kotlin.math.sqrt
import kotlin.random.Random

/** Cloth and leather computed at start; tiles without a seam. A port of Textures.cs. */
object Textures {
    private const val N = 256
    private val table by lazy { val r = Random(7); FloatArray(N * N) { r.nextFloat() } }
    private fun noise(x: Int, y: Int) = table[(y and N - 1) * N + (x and N - 1)].toDouble()

    val linen: Brush by lazy {
        tile { x, y ->
            // Long threads: noise stretched along each direction, crossing in a fine weave.
            var across = 0.0
            var down = 0.0
            for (k in -7..7) { across += noise(x + k, y); down += noise(x, y + k + 97) }
            val v = 52 + (across / 15 - 0.5) * 46 + (down / 15 - 0.5) * 46 + if (x + y and 1 == 0) 3 else -3
            rgb(v, v + 2, v + 6)
        }
    }

    val leather: Brush by lazy {
        tile { x, y ->
            val h = pebble(x, y)
            val v = 0.72 + h * 0.28 - (pebble(x - 1, y - 1) - h) * 0.38 + (noise(x, y) - 0.5) * 0.05
            rgb(112 * v, 66 * v, 38 * v)
        }
    }

    /** Cells around scattered points give the pebbled grain; the slope between neighbours gives the light. */
    private fun pebble(px: Int, py: Int): Double {
        val cell = 8
        var first = 99.0
        var second = 99.0
        val cx = floor(px / 8.0).toInt()
        val cy = floor(py / 8.0).toInt()
        for (j in -1..1) for (i in -1..1) {
            val gx = cx + i and 31 // cells wrap with the tile
            val gy = cy + j and 31
            val dx = (cx + i + noise(gx * 31, gy * 17)) * cell - px
            val dy = (cy + j + noise(gx * 13 + 5, gy * 29 + 3)) * cell - py
            val d = sqrt(dx * dx + dy * dy)
            if (d < first) { second = first; first = d } else if (d < second) second = d
        }
        return min(1.0, (second - first) / 3.5)
    }

    private fun rgb(r: Double, g: Double, b: Double) = 0xFF shl 24 or (r.toInt().coerceIn(0, 255) shl 16) or (g.toInt().coerceIn(0, 255) shl 8) or b.toInt().coerceIn(0, 255)

    private fun tile(shade: (Int, Int) -> Int): Brush {
        val pixels = IntArray(N * N) { shade(it % N, it / N) }
        val image = Bitmap.createBitmap(pixels, N, N, Bitmap.Config.ARGB_8888).asImageBitmap()
        return object : ShaderBrush() { override fun createShader(size: Size) = ImageShader(image, TileMode.Repeated, TileMode.Repeated) }
    }
}
