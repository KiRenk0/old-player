package com.oldplayer.app.viz

import android.content.Context
import android.graphics.SurfaceTexture
import android.view.TextureView
import com.oldplayer.app.ui.Ui

/** A TextureView rather than a SurfaceView, so that it slides, fades and lies under other things like any picture. */
class VizSurface(context: Context, private val ui: Ui, private val failed: (String) -> Unit) : TextureView(context), TextureView.SurfaceTextureListener {
    private var worker: VizThread? = null

    init { surfaceTextureListener = this; isOpaque = true }

    private fun start(s: SurfaceTexture, w: Int, h: Int) {

        // Phones have far more pixels than the soft trails need; the width of a small tablet is plenty.
        val (rw, rh) = scaled(w, h)
        s.setDefaultBufferSize(rw, rh)
        worker = VizThread(context, s, rw, rh, ui.book, ui.player.engine, { ui.viz }, { ui.vizLowRes }) { why -> post { failed(why) } }
    }

    private fun scaled(w: Int, h: Int): Pair<Int, Int> { val k = minOf(1f, 1080f / minOf(w, h)); return (w * k).toInt() to (h * k).toInt() }

    override fun onSurfaceTextureAvailable(s: SurfaceTexture, w: Int, h: Int) = start(s, w, h)
    override fun onSurfaceTextureSizeChanged(s: SurfaceTexture, w: Int, h: Int) { scaled(w, h).let { s.setDefaultBufferSize(it.first, it.second); worker?.resize(it.first, it.second) } }
    override fun onSurfaceTextureUpdated(s: SurfaceTexture) {}
    /** The drawing thread may be in the middle of a frame, so it releases the texture itself when done. */
    override fun onSurfaceTextureDestroyed(s: SurfaceTexture): Boolean { worker?.close(); worker = null; return false }
}
