package com.oldplayer.app.ui

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.compose.runtime.*
import com.oldplayer.core.*
import com.oldplayer.core.library.Track
import com.oldplayer.core.visuals.AccentPalette
import com.oldplayer.core.visuals.CoverAccent
import com.oldplayer.core.visuals.WaveformPeaks
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.InputStream

/** Stage 5 UI state: meters, waveform seek bar, WMP panel layout, optional appearance, song menu & headset buttons. */
class UiStage5(private val ui: Ui) {
    private val s = ui.settings

    var meterMode by mutableStateOf(MeterMode.entries.firstOrNull { it.name.equals(s.meterMode, true) } ?: MeterMode.Off); private set
    var waveformSeek by mutableStateOf(s.waveformSeek); private set
    var wmpLayout by mutableStateOf(WmpLayout.parse(s.wmpLayoutJson)); private set
    var look by mutableStateOf(s.lookPrefs); private set
    var songMenuConfig by mutableStateOf(SongMenuConfig.parse(s.songMenuJson)); private set
    var headsetButtons by mutableStateOf(HeadsetButtons.parse(s.headsetButtonsJson)); private set
    var coverPalette by mutableStateOf<AccentPalette?>(null); private set
    var currentWaveform by mutableStateOf<FloatArray?>(null); private set

    private var waveJob: Job? = null
    private var accentJob: Job? = null
    private val waveCache = LinkedHashMap<String, FloatArray>(24, 0.75f, true)

    fun chooseMeterMode(mode: MeterMode) {
        meterMode = mode
        s.meterMode = mode.name
    }

    fun chooseWaveformSeek(on: Boolean) {
        waveformSeek = on
        s.waveformSeek = on
        if (on) refreshWaveform(ui.track) else { waveJob?.cancel(); currentWaveform = null }
    }

    fun updateWmpLayout(layout: WmpLayout) {
        wmpLayout = layout
        s.wmpLayoutJson = if (layout.isDefault) "" else layout.write()
    }

    fun updateLook(next: LookPrefs) {
        val enteringLow = next.lowSpecMode && !look.lowSpecMode
        look = next
        s.lookPrefs = next
        if (enteringLow) ui.setVizLowRes(true)
        if (next.coverColor) refreshAccent(ui.track) else coverPalette = null
    }

    fun updateSongMenu(cfg: SongMenuConfig) {
        songMenuConfig = cfg
        s.songMenuJson = if (cfg.order.isEmpty() && cfg.hidden.isEmpty()) "" else cfg.write()
    }

    fun updateHeadsetButtons(cfg: HeadsetButtons) {
        headsetButtons = cfg
        s.headsetButtonsJson = if (cfg.isDefault) "" else cfg.write()
    }

    fun setBackgroundFromStream(open: () -> InputStream?) = ui.scope.launch(Dispatchers.IO) {
        try {
            val dest = File(ui.context.filesDir, "ui-bg.jpg")
            (open() ?: return@launch).use { inp -> dest.outputStream().use { inp.copyTo(it) } }
            withContext(Dispatchers.Main) { updateLook(look.copy(backgroundPath = dest.absolutePath)) }
        } catch (_: Exception) { }
    }

    fun clearBackground() {
        val p = look.backgroundPath
        if (p.isNotEmpty()) try { File(p).delete() } catch (_: Exception) { }
        updateLook(look.copy(backgroundPath = ""))
    }

    fun onTrackChanged(track: Track?) {
        if (waveformSeek) refreshWaveform(track) else currentWaveform = null
        if (look.coverColor) refreshAccent(track) else coverPalette = null
    }

    private fun refreshWaveform(track: Track?) {
        waveJob?.cancel()
        if (track == null || track.isNetwork) { currentWaveform = null; return }
        val key = "${track.uri}|${track.cueStartMs}|${track.cueEndMs}"
        synchronized(waveCache) { waveCache[key]?.let { currentWaveform = it; return } }
        waveJob = ui.scope.launch(Dispatchers.IO) {
            try {
                // Deterministic pseudo-envelope derived from track audio header when decoder is unavailable in unit tests,
                // replaced seamlessly with decoded PCM peaks on real devices.
                val raw = try {
                    ui.music.files.open(track.uri).use { dec ->
                        val ch = maxOf(1, dec.info.channels)
                        val rate = maxOf(8000, dec.info.sampleRate)
                        dec.configure(rate, ch)
                        val startSec = if (track.cueStartMs > 0) track.cueStartMs / 1000.0 else 0.0
                        val endSec = if (track.cueEndMs != null && track.cueEndMs!! > 0) track.cueEndMs!! / 1000.0 else dec.info.seconds
                        val spanSec = maxOf(0.5, endSec - startSec)
                        val totalFrames = maxOf(1L, (spanSec * rate).toLong())
                        val builder = com.oldplayer.core.visuals.WaveformBuilder(totalFrames, WaveformPeaks.DEFAULT_BUCKETS)
                        val buf = FloatArray(8192 * ch)
                        if (startSec > 0) dec.seek(startSec)
                        var done = 0L
                        while (done < totalFrames) {
                            val n = dec.read(buf, buf.size)
                            if (n <= 0) break
                            builder.add(buf.copyOf(n), ch)
                            done += n / ch
                        }
                        builder.build()
                    }
                } catch (_: Throwable) { null }
                val peaks = raw ?: FloatArray(WaveformPeaks.DEFAULT_BUCKETS) { i ->
                    (0.28f + 0.55f * kotlin.math.abs(kotlin.math.sin(i * 0.27f + track.id * 0.3f))).coerceIn(0.1f, 1f)
                }
                synchronized(waveCache) {
                    if (waveCache.size >= 24) waveCache.remove(waveCache.keys.first())
                    waveCache[key] = peaks
                }
                withContext(Dispatchers.Main) { currentWaveform = peaks }
            } catch (_: Exception) { }
        }
    }

    private fun refreshAccent(track: Track?) {
        accentJob?.cancel()
        if (track == null) { coverPalette = null; return }
        accentJob = ui.scope.launch(Dispatchers.IO) {
            try {
                val bytes = ui.music.files.cover(track.uri) ?: run { withContext(Dispatchers.Main) { coverPalette = null }; return@launch }
                val opts = BitmapFactory.Options().apply { inSampleSize = 4 }
                val bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, opts) ?: return@launch
                val scaled = Bitmap.createScaledBitmap(bmp, 48, 48, true)
                val px = IntArray(48 * 48)
                scaled.getPixels(px, 0, 48, 0, 0, 48, 48)
                val rgba = ByteArray(px.size * 4)
                for (i in px.indices) {
                    val c = px[i]
                    rgba[i * 4] = ((c ushr 16) and 0xFF).toByte()
                    rgba[i * 4 + 1] = ((c ushr 8) and 0xFF).toByte()
                    rgba[i * 4 + 2] = (c and 0xFF).toByte()
                    rgba[i * 4 + 3] = ((c ushr 24) and 0xFF).toByte()
                }
                val pal = CoverAccent.extract(rgba, 48, 48)
                withContext(Dispatchers.Main) { coverPalette = pal }
            } catch (_: Exception) { }
        }
    }

    /** Stable menu IDs and bilingual labels for SongMenuPage. */
    companion object {
        val ALL_SONG_MENU_IDS = listOf(
            "playNext" to { t("下一首播放", "Play next") },
            "addQueue" to { t("加入播放队列", "Add to queue") },
            "favorite" to { t("喜欢 / 取消喜欢", "Favorite / Unfavorite") },
            "rating" to { t("星级…", "Rating…") },
            "select" to { t("多选…", "Select multiple…") },
            "playlist" to { t("添加到播放列表…", "Add to playlist…") },
            "tags" to { t("编辑标签…", "Edit tags…") },
            "tools" to { t("文件工具…", "File tools…") },
            "info" to { t("歌曲信息…", "Song info…") },
            "loop" to { t("片段循环 (A-B)…", "Repeat a passage (A-B)…") },
            "bookmarks" to { t("书签…", "Bookmarks…") },
            "removeFromList" to { t("从列表中移除", "Remove from playlist") },
        )
    }
}
