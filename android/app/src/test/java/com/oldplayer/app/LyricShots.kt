package com.oldplayer.app

import android.graphics.Bitmap
import com.oldplayer.app.ui.*
import com.oldplayer.core.lyrics.*
import org.junit.Assert.*
import org.junit.Test
import org.robolectric.annotation.Config
import java.io.File

/** Lyrics with transliterations in several looks, the editor, the picture to share, and that edited lyrics are kept. */
@Config(qualifiers = "zh-w411dp-h891dp-xhdpi")
class LyricShots : SkinShots() {
    private val text = "[00:01.00]<00:01.00>夜<00:01.60>の<00:02.00>窓<00:02.60>に<00:03.20>星<00:05.50>\n[00:01.00]夜晚的窗边有星星\n[00:01.00]yoru no mado ni hoshi\n[00:06.00]静かな海を見て\n[00:06.00]望着安静的海\n[00:06.00]shizuka na umi wo mite\n" +
        "[00:12.00]v2:Lanterns on the water\n[00:12.00]水面上的灯笼\n[00:18.00]v1:遠くの町へ\n[00:18.00]去远方的小镇\n[00:18.00]tooku no machi e\n[00:24.00]また明日\n[00:24.00]明天见\n[00:24.00]mata ashita"

    private fun wait(what: String, ok: () -> Boolean) {
        val end = System.currentTimeMillis() + 8000
        while (!ok()) { check(System.currentTimeMillis() < end) { what }; settle() }
    }

    @Test fun all() {
        val song = ui.track!!
        val doc = LyricParser.parse(text)
        val w = Window.LyricEdit(song, doc)
        // Kept in the library, shown at once, and the listener's shift is gone.
        rule.runOnUiThread { ui.setLyricOffset(500); ui.windows.add(w); w.change { moveAll(500) }; ui.keepMenu(w) }
        wait("no menu") { ui.menu != null }
        rule.runOnUiThread { ui.menu!!.actions[0].run(); ui.menu = null }
        wait("not shown") { ui.lyrics.lines.size == 5 }
        assertEquals(LyricWriter.lrc(ui.lyrics, true), LyricWriter.lrc(LyricParser.parse(ui.music.db.ownLyrics(song.id)!!), true))
        assertEquals(1500, ui.lyrics.lines[0].startMs)
        assertEquals("yoru no mado ni hoshi", ui.lyrics.lines[0].roman)
        assertEquals(0, ui.lyricOffsetMs)
        assertFalse(w in ui.windows)

        ui.player.seek(4.0)
        shot("lyr-ip", Skin.Iphone) { press("正在播放"); settle(); tap("歌词") }
        shot("lyr-menu", Skin.Iphone) { rule.runOnUiThread { ui.lyricMenu() } }
        for ((id, skin) in listOf("ip" to Skin.Iphone, "w11" to Skin.Wmp11, "zu" to Skin.Zune)) {
            shot("lyr-edit-$id", skin) { rule.runOnUiThread { ui.editLyrics(song); (ui.windows.last() as Window.LyricEdit).change { setByWord(true); select(1); tap(6000); tap(6500) } } }
            shot("lyr-look-$id", skin) { rule.runOnUiThread { ui.windows.add(Window.LyricLooks) } }
        }
        // An edit is not lost by going back.
        rule.runOnUiThread { val e = Window.LyricEdit(song, doc); ui.windows.add(e); e.change { remove(0) }; ui.back() }
        settle()
        assertTrue(ui.windows.last() is Window.LyricEdit && ui.menu != null)
        shot("lyr-card", Skin.Iphone) { rule.runOnUiThread { ui.lyricCard(song) }; Thread.sleep(600) }

        val folder = File(System.getProperty("shots")!!)
        fun save(name: String, b: Bitmap) = File(folder, "$name.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 100, it) }
        val cover = Bitmap.createBitmap(400, 400, Bitmap.Config.ARGB_8888).apply { for (y in 0 until 400) for (x in 0 until 400) setPixel(x, y, android.graphics.Color.rgb(x * 255 / 400, 120, y * 255 / 400)) }
        for (s in LyricCard.Style.entries) save("card-$s", LyricCard.render(song, cover, doc.lines.take(4), s, LyricLook(centered = s == LyricCard.Style.Light)))
        save("card-many", LyricCard.render(song, null, List(12) { doc.lines[it % 5] }, LyricCard.Style.Dark, LyricLook(translation = false, roman = false)))
        for ((name, look) in listOf("usual" to LyricLook(), "centre" to LyricLook(scale = 1.3f, centered = true, spacing = 1.5f), "bare" to LyricLook(font = "serif", blur = false, glow = false, translation = false, roman = false))) {
            val b = Bitmap.createBitmap(800, 1000, Bitmap.Config.ARGB_8888).apply { eraseColor(0xFF20242C.toInt()) }
            val em = 56f * look.scale
            val p = LyricPainter(doc, 800f, em, android.graphics.Color.WHITE, 32f, plain = true, look = look)
            repeat(200) { p.motion.step(0.016, 4000.0, 0.0, 1000.0, em.toDouble(), false) }
            p.draw(android.graphics.Canvas(b), 1000f, true)
            save("words-$name", b)
        }
        assertEquals("夜" to "起风的时候 - 北辰", SessionWords.Title.about(com.oldplayer.core.library.Track(uri = "x", title = "起风的时候", artist = "北辰"), "夜"))
        assertEquals("A" to "夜", SessionWords.Artist.about(com.oldplayer.core.library.Track(uri = "x", title = "A", artist = "B"), "夜"))
        assertEquals("A" to "B", SessionWords.Title.about(com.oldplayer.core.library.Track(uri = "x", title = "A", artist = "B"), " "))
    }
}
