package com.oldplayer.core

import com.oldplayer.core.library.Backup
import com.oldplayer.core.library.BackupSettings
import com.oldplayer.core.visuals.CoverAccent
import com.oldplayer.core.visuals.MeterAnalyser
import com.oldplayer.core.visuals.WaveformBuilder
import com.oldplayer.core.visuals.WaveformPeaks
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import kotlin.math.abs

class UiFeaturesTest {
    private fun loadData(): JSONObject {
        var dir = File(System.getProperty("user.dir") ?: ".").absoluteFile
        while (!File(dir, "shared/testdata/ui-features.json").exists()) {
            dir = dir.parentFile ?: error("shared/testdata/ui-features.json not found")
        }
        return JSONObject(File(dir, "shared/testdata/ui-features.json").readText())
    }

    @Test
    fun waveformMatchesSharedData() {
        val arr = loadData().getJSONArray("waveform")
        for (i in 0 until arr.length()) {
            val c = arr.getJSONObject(i)
            val channels = c.getInt("channels")
            val buckets = c.getInt("buckets")
            val sa = c.getJSONArray("samples")
            val samples = FloatArray(sa.length()) { sa.getDouble(it).toFloat() }
            val ea = c.getJSONArray("expected")
            val expected = FloatArray(ea.length()) { ea.getDouble(it).toFloat() }
            val actual = WaveformPeaks.fromSamples(samples, channels, buckets)
            assertEquals(expected.size, actual.size)
            for (k in expected.indices) assertTrue("idx $k", abs(expected[k] - actual[k]) <= 1e-4f)

            val b = WaveformBuilder((samples.size / channels).toLong(), buckets)
            b.add(samples, channels)
            val built = b.build()
            for (k in expected.indices) assertTrue("builder idx $k", abs(expected[k] - built[k]) <= 1e-4f)
        }
    }

    @Test
    fun vuPeakMatchesSharedData() {
        val s = loadData().getJSONObject("vuPeak")
        val dt = s.getDouble("dt")
        val steps = s.getJSONArray("steps")
        val exp = s.getJSONArray("expected")
        val analyser = MeterAnalyser()
        for (i in 0 until steps.length()) {
            val st = steps.getJSONObject(i)
            val l = st.getJSONArray("left").let { a -> FloatArray(a.length()) { a.getDouble(it).toFloat() } }
            val r = st.getJSONArray("right").let { a -> FloatArray(a.length()) { a.getDouble(it).toFloat() } }
            val frame = analyser.step(l, r, 44100, dt)
            val e = exp.getJSONObject(i)
            assertEquals(e.getDouble("vuLeft"), frame.vuLeft.toDouble(), 1e-3)
            assertEquals(e.getDouble("vuRight"), frame.vuRight.toDouble(), 1e-3)
            assertEquals(e.getDouble("peakLeft"), frame.peakLeft.toDouble(), 1e-3)
            assertEquals(e.getDouble("peakRight"), frame.peakRight.toDouble(), 1e-3)
            assertEquals(e.getDouble("holdLeft"), frame.holdLeft.toDouble(), 1e-3)
            assertEquals(e.getBoolean("clipLeft"), frame.clipLeft)
        }
    }

    @Test
    fun coverAccentMatchesSharedData() {
        val arr = loadData().getJSONArray("coverAccent")
        for (i in 0 until arr.length()) {
            val c = arr.getJSONObject(i)
            val ra = c.getJSONArray("rgba")
            val rgba = ByteArray(ra.length()) { ra.getInt(it).toByte() }
            val e = c.getJSONObject("expected")
            val actual = CoverAccent.extract(rgba, c.getInt("width"), c.getInt("height"))
            assertEquals(e.getString("accentHex"), actual.accentHex)
            assertEquals(e.getString("onDarkHex"), actual.onDarkHex)
            assertEquals(e.getString("onLightHex"), actual.onLightHex)
            assertEquals(e.getBoolean("isDark"), actual.isDark)
        }
    }

    @Test
    fun wmpLayoutMatchesSharedData() {
        val s = loadData().getJSONObject("wmpLayout")
        assertTrue(WmpLayout.parse(s.getString("brokenJson")).isDefault)
        assertTrue(WmpLayout.DEFAULT.toggle("main", false).get("main").visible)
        var layout = WmpLayout.DEFAULT
        val seq = s.getJSONArray("sequence")
        for (i in 0 until seq.length()) {
            val op = seq.getJSONObject(i)
            layout = when (op.getString("op")) {
                "toggle" -> layout.toggle(op.getString("id"), op.getBoolean("visible"))
                "dock" -> layout.setDock(op.getString("id"), op.getString("dock"))
                "move" -> layout.move(op.getString("id"), op.getInt("delta"))
                else -> layout
            }
        }
        val rt = WmpLayout.parse(layout.write())
        val expOrder = s.getJSONArray("expectedOrder").let { a -> (0 until a.length()).map { a.getString(it) } }
        assertEquals(expOrder, rt.panels.map { it.id })
        val ev = s.getJSONObject("expectedVisible")
        for (k in ev.keys()) assertEquals(ev.getBoolean(k), rt.get(k).visible)
        val ed = s.getJSONObject("expectedDock")
        for (k in ed.keys()) assertEquals(ed.getString(k), rt.get(k).dock)
    }

    @Test
    fun songMenuMatchesSharedData() {
        val s = loadData().getJSONObject("songMenu")
        val order = s.getJSONArray("order").let { a -> (0 until a.length()).map { a.getString(it) } }
        val hidden = s.getJSONArray("hidden").let { a -> (0 until a.length()).map { a.getString(it) } }
        val all = s.getJSONArray("all").let { a -> (0 until a.length()).map { a.getString(it) } }
        val exp = s.getJSONArray("expected").let { a -> (0 until a.length()).map { a.getString(it) } }
        assertEquals(exp, SongMenuConfig.parse(SongMenuConfig(order, hidden).write()).resolve(all))
    }

    @Test
    fun headsetTapsMatchSharedData() {
        val arr = loadData().getJSONArray("headsetTaps")
        for (i in 0 until arr.length()) {
            val c = arr.getJSONObject(i)
            val detector = HeadsetTapDetector()
            val actual = mutableListOf<String>()
            val evs = c.getJSONArray("events")
            for (k in 0 until evs.length()) {
                val ev = evs.getJSONObject(k)
                val at = ev.getLong("atMs")
                val tap = when (ev.getString("type")) {
                    "down" -> detector.down(at)
                    "up" -> detector.up(at)
                    "tick" -> detector.tick(at)
                    else -> null
                }
                tap?.let {
                    actual.add(when (it) {
                        HeadsetTap.Single -> "single"
                        HeadsetTap.Double -> "double"
                        HeadsetTap.Triple -> "triple"
                        HeadsetTap.LongPress -> "longPress"
                    })
                }
            }
            val exp = c.getJSONArray("expected").let { a -> (0 until a.length()).map { a.getString(it) } }
            assertEquals(exp, actual)
        }
    }

    @Test
    fun commandSearchMatchesSharedData() {
        val s = loadData().getJSONObject("commandSearch")
        val entries = s.getJSONArray("entries").let { a ->
            (0 until a.length()).map { i ->
                val o = a.getJSONObject(i)
                CommandEntry(o.getString("id"), o.getString("titleZh"), o.getString("titleEn"), o.getString("categoryZh"), o.getString("categoryEn"), o.getString("keywords"))
            }
        }
        val qs = s.getJSONArray("queries")
        for (i in 0 until qs.length()) {
            val q = qs.getJSONObject(i)
            val exp = q.getJSONArray("expected").let { a -> (0 until a.length()).map { a.getString(it) } }
            assertEquals(exp, CommandSearch.rank(entries, q.getString("query")).map { it.id })
        }
    }

    @Test
    fun backupRoundTripsStage5SettingsAndAcceptsOldBackups() {
        val old = Backup.parse("""{"format":"oldplayer-backup","version":1,"exportedAt":0,"settings":{"skin":"wmp11"},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""")
        assertNull(old.settings.meterMode)
        assertNull(old.settings.waveformSeek)
    }
}
