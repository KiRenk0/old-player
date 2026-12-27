package com.oldplayer.app

import android.graphics.*
import androidx.activity.ComponentActivity
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import com.oldplayer.app.ui.*
import com.oldplayer.core.audio.*
import com.oldplayer.core.audio.CheckResult
import com.oldplayer.core.library.*
import com.oldplayer.core.sources.*
import com.oldplayer.core.t
import com.oldplayer.core.lyrics.LyricParser
import org.junit.*
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import java.io.File
import kotlin.random.Random

/**
 * Draws every skin on the PC, so its looks can be judged without a phone. Pictures go to the folder in the "shots" property.
 * One class per screen shape, each run in a process of its own, because the app keeps its state for the life of the process.
 */
@RunWith(RobolectricTestRunner::class)
abstract class SkinShots {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()
    protected lateinit var ui: Ui

    private val albums = listOf("夜航星" to "北辰", "Blue Hour" to "The Lanterns", "春日来信" to "林间", "Glass Garden" to "Aki Mori", "海の記憶" to "汐里", "Static Bloom" to "Neon Finch", "旧时光" to "沈舟", "Paper Moons" to "Ida Vale",
        "雨巷" to "江南", "Zero Hour" to "Kite", "远山" to "北辰", "Midsummer" to "Ola")

    private fun picture(seed: Int): Bitmap {
        val r = Random(seed * 77 + 5)
        val b = Bitmap.createBitmap(480, 480, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        val hue = seed * 47f % 360
        val p = Paint(Paint.ANTI_ALIAS_FLAG)
        p.shader = LinearGradient(0f, 0f, 480f, 480f, Color.HSVToColor(floatArrayOf(hue, 0.7f, 0.95f)), Color.HSVToColor(floatArrayOf((hue + 70) % 360, 0.85f, 0.35f)), Shader.TileMode.CLAMP)
        c.drawPaint(p)
        p.shader = null
        repeat(7) { p.color = Color.HSVToColor(150, floatArrayOf((hue + 180 + r.nextInt(60)) % 360, 0.5f, 1f)); c.drawCircle(r.nextFloat() * 480, r.nextFloat() * 480, 20f + r.nextFloat() * 110, p) }
        return Bitmap.createScaledBitmap(b, 300, 300, true) // all of them must fit the app's picture memory at once
    }

    @Before fun fill() {
        ui = Ui.of(RuntimeEnvironment.getApplication())
        val tracks = albums.flatMapIndexed { a, (album, artist) -> (1..5).map { n -> Track(uri = "/x/$album/$n.flac", title = listOf("起风的时候", "Lantern Street", "第三首歌", "A Rather Long Title for a Song That Never Ends", "回家")[n - 1], artist = artist, album = album, albumArtist = artist,
            genre = if (a % 2 == 0) "流行" else "Ambient", trackNo = n, durationMs = 180_000L + n * 21_000, codec = "FLAC", sampleRate = 44100, bitDepth = 16) } }
        ui.music.db.upsert(tracks)
        kotlinx.coroutines.runBlocking { ui.music.reload() }
        val stored = ui.music.db.allTracks()
        val pictures = albums.indices.map { picture(it).asImageBitmap() }
        for (t in stored) for (size in intArrayOf(Covers.SMALL, Covers.MIDDLE, Covers.LARGE)) ui.covers.put(t, size, pictures[albums.indexOfFirst { it.first == t.album }])
        if (ui.current == null) ui.player.restore(stored.take(12), 2)
        // Nobody but the test turns the main thread's queue here.
        val end = System.currentTimeMillis() + 10_000
        while (!(ui.ready && ui.current != null)) {
            check(System.currentTimeMillis() < end) {
                "ready=${ui.ready} current=${ui.current} tracks=${ui.music.tracks.value?.size}\n" + Thread.getAllStackTraces().filter { it.key.name.startsWith("DefaultDispatcher") }
                    .map { (t, at) -> "${t.name} ${t.state}\n" + at.take(14).joinToString("\n") { "    $it" } }.joinToString("\n")
            }
            Thread.sleep(10)
            org.robolectric.shadows.ShadowLooper.idleMainLooper()
        }
        rule.mainClock.autoAdvance = false
        rule.setContent { CompositionLocalProvider(LocalUi provides ui) { androidx.compose.runtime.key(round) { Skins() } } }
    }
    private var round by androidx.compose.runtime.mutableIntStateOf(0)

    protected fun shot(name: String, skin: Skin, act: () -> Unit = {}) {
        rule.runOnUiThread { ui.wear(skin); ui.go(Section.Albums); ui.menu = null; ui.windows.clear(); ui.preview(0.37f); round++ }
        settle()
        act()
        settle()
        val folder = File(System.getProperty("shots")!!).apply { mkdirs() }
        val image = rule.onRoot().captureToImage().asAndroidBitmap()
        File(folder, "$name.png").outputStream().use { image.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    /** Lets background work land and the animations that follow it run out. */
    protected fun settle() = repeat(12) { Thread.sleep(25); org.robolectric.shadows.ShadowLooper.idleMainLooper(); rule.mainClock.advanceTimeBy(100) }
    protected fun tap(text: String) = rule.onAllNodesWithText(text).onFirst().performClick()
    protected fun press(name: String) = rule.onAllNodesWithContentDescription(name).onFirst().performClick()
}

private const val PHONE = "zh-rCN-w411dp-h891dp-xhdpi"
private const val TURNED = "zh-rCN-w891dp-h411dp-xhdpi"
private const val TABLET = "zh-rCN-w1000dp-h700dp-xhdpi"

@org.robolectric.annotation.Config(qualifiers = PHONE)
class PhoneShots : SkinShots() {
    @Test fun all() {
        shot("w9-now", Skin.Wmp9)
        shot("w9-lib", Skin.Wmp9) { tap("媒体库"); settle(); tap("歌曲") }
        shot("w9-menu", Skin.Wmp9) { tap("皮肤 ▾") }
        shot("w10-now", Skin.Wmp10)
        shot("w10-lib", Skin.Wmp10) { tap("媒体库"); settle(); tap("歌曲") }
        shot("w11-now", Skin.Wmp11)
        shot("w11-lib", Skin.Wmp11) { tap("媒体库") }
        shot("w11-menu", Skin.Wmp11) { tap("皮肤 ▾") }
        shot("w12-now", Skin.Wmp12)
        shot("w12-lib", Skin.Wmp12) { tap("媒体库"); settle(); tap("Blue Hour") }
        shot("ip-albums", Skin.Iphone)
        shot("ip-songs", Skin.Iphone) { tap("歌曲") }
        shot("ip-album", Skin.Iphone) { tap("Blue Hour") }
        shot("ip-now", Skin.Iphone) { press("正在播放") }
        shot("ip-menu", Skin.Iphone) { tap("更多"); settle(); tap("皮肤") }
        shot("pod-menu", Skin.Ipod)
    }
}

@org.robolectric.annotation.Config(qualifiers = PHONE)
class PageShots : SkinShots() {
    private fun page(name: String, skin: Skin, w: () -> Window) = shot(name, skin) { rule.runOnUiThread { ui.windows.add(w()) } }
    private fun zip(id: String) = java.io.ByteArrayOutputStream().also { out ->
        java.util.zip.ZipOutputStream(out).use { z -> for (f in File("../../plugins/$id").listFiles()!!) { z.putNextEntry(java.util.zip.ZipEntry(f.name)); z.write(f.readBytes()) } }
    }.toByteArray()
    @Test fun all() {
        page("set-ip", Skin.Iphone) { Window.Settings }
        page("set-w9", Skin.Wmp9) { Window.Settings }
        page("set-w11", Skin.Wmp11) { Window.Settings }
        page("set-w10", Skin.Wmp10) { Window.Settings }
        page("eq-ip", Skin.Iphone) { Window.Equalizer }
        page("eq-w12", Skin.Wmp12) { Window.Equalizer }
        page("add-ip", Skin.Iphone) { Window.AddSource }
        page("tags-ip", Skin.Iphone) { Window.Tags(ui.tracks.take(1)) }
        page("tags-w12", Skin.Wmp12) { Window.Tags(ui.tracks.take(5)) }
        page("name-w11", Skin.Wmp11) { Window.Rename(ui.tracks.take(5)) }
        shot("group-ip", Skin.Iphone) { rule.runOnUiThread { ui.groupMenu(ui.albums[0]) } }
        val book = ui.music.plugins
        val zip = zip("listenbrainz")
        page("plug-ask", Skin.Iphone) { com.oldplayer.core.plugins.PluginManifest.run { Window.InstallPlugin(zip, parse(unzip(zip.inputStream()).first), true) } }
        for (id in listOf("aurora", "listenbrainz", "web-search")) book.install(zip(id))
        Thread.sleep(1500) // the scripts start
        page("plug-ip", Skin.Iphone) { Window.AboutPlugin("listenbrainz") }
        page("plug-w11", Skin.Wmp11) { Window.AboutPlugin("listenbrainz") }
        page("plug-w12", Skin.Wmp12) { Window.AboutPlugin("aurora") }
        shot("plug-list", Skin.Iphone) { rule.runOnUiThread { ui.openSettings() }; settle(); rule.onRoot().performTouchInput { swipeUp(durationMillis = 100) }; settle(); rule.onRoot().performTouchInput { swipeUp(durationMillis = 100) } }
        shot("plug-menu", Skin.Iphone) { rule.runOnUiThread { ui.songMenu(ui.tracks[0], null) } }
        shot("plug-viz", Skin.Iphone) { rule.runOnUiThread { ui.vizMenu() } }
        Assert.assertEquals(listOf("", "", ""), book.all.map { it.trouble })
    }
}

/** The pages for files. Nothing is read or written: the results are made up. */
abstract class ToolShots(private val ending: String) : SkinShots() {
    private fun page(name: String, skin: Skin, w: () -> Window) = shot("tool-$name$ending", skin) { rule.runOnUiThread { ui.windows.add(w()) }; Thread.sleep(300); settle(); settle() }
    protected fun pages(first: Skin, second: Skin) {
        val songs = ui.tracks.take(5)
        page("menu", first) { ui.fileMenu(ui.tracks.take(2)); Window.Bookmarks }
        page("convert", first) { ConvertWork(ui, songs) }
        page("tags", second) { TagToolsWork(songs).apply { steps.clear(); steps.add(TagStep(TagAction.Set, "TITLE", "%tracknumber%. \$upper(%title%)")); steps.add(TagStep(TagAction.Number, "TRACKNUMBER", "11", "album")) } }
        page("move", first) { MoveWork(ui, songs) }
        page("copy", first) { MoveWork(ui, songs).apply { copy = true } }
        page("delete", second) { DeleteWork(songs) }
        page("custom", second) { Window.Tags(songs.take(1)).apply { extras.add("MOOD") } }
        page("check", second) { CheckWork(songs).apply {
            results.add(songs[0] to CheckResult(CheckVerdict.Good, t("与文件内的 MD5 一致", "Matches the MD5 in the file"), true)); results.add(songs[1] to CheckResult(CheckVerdict.Damaged, t("3 处无法解码", "3 places did not decode"))); results.add(songs[2] to CheckResult(CheckVerdict.Good))
        } }
        page("compare", first) { CompareWork(songs[0], songs[1]).apply { result = CompareResult(1000000, 1000000, 0, 2000000, 1234, 12.5, 0.01); rounds = 3 } }
        page("lookup", second) { LookupWork(songs).apply {
            hits = listOf(ReleaseHit("r", songs[0].album, songs[0].artist, "2021-05-01", "CN", "CD", 5, 100), ReleaseHit("s", songs[0].album, songs[0].artist, "2022", "JP", "Digital Media", 7, 90))
            take(ReleaseInfo("r", "g", songs[0].album, songs[0].artist, "", "2021-05-01", "CN", "Label", "", "", "Folk", songs.mapIndexed { i, s -> ReleaseTrack(1, i + 1, s.title, s.artist, s.durationMs, "x", "y") }))
        } }
    }
}

@org.robolectric.annotation.Config(qualifiers = PHONE)
class ToolPhoneShots : ToolShots("") {
    @Test fun all() {
        pages(Skin.Iphone, Skin.Wmp11)
        rule.runOnUiThread { ui.speak("en") }
        shot("tool-convert-en", Skin.Wmp12) { rule.runOnUiThread { ui.windows.add(ConvertWork(ui, ui.tracks.take(3))) }; Thread.sleep(300); settle() }
        rule.runOnUiThread { ui.speak("zh") }
    }
}

@org.robolectric.annotation.Config(qualifiers = TABLET)
class ToolTabletShots : ToolShots("-tablet") { @Test fun all() = pages(Skin.Wmp9, Skin.Iphone) }

@org.robolectric.annotation.Config(qualifiers = PHONE)
class StreamingShots : SkinShots() {
    @Test fun all() {
        for (skin in listOf(Skin.Iphone, Skin.Ipod, Skin.Wmp9, Skin.Wmp11, Skin.Wmp12)) shot("stream-${skin.name.lowercase()}", skin) { rule.runOnUiThread { ui.windows.add(Window.Streaming) } }
        rule.runOnUiThread { ui.speak("en") }
        shot("stream-en", Skin.Iphone) { rule.runOnUiThread { ui.windows.add(Window.Streaming) } }
        rule.runOnUiThread { ui.speak("zh") }
    }
}

@org.robolectric.annotation.Config(qualifiers = TABLET)
class StreamingTabletShot : SkinShots() {
    @Test fun all() = shot("stream-tablet", Skin.Iphone) { rule.runOnUiThread { ui.windows.add(Window.Streaming) } }
}

@org.robolectric.annotation.Config(qualifiers = TURNED)
class TurnedShots : SkinShots() {
    @Test fun all() {
        shot("ip-flow", Skin.Iphone)
        shot("ip-flow-back", Skin.Iphone) { press("Cover Flow") }
        shot("pod-wide", Skin.Ipod)
    }
}

@org.robolectric.annotation.Config(qualifiers = TABLET)
class TabletShots : SkinShots() {
    @Test fun all() {
        shot("w9-wide", Skin.Wmp9)
        shot("w9-wide-lib", Skin.Wmp9) { tap("媒体库") }
        shot("w11-wide", Skin.Wmp11)
        shot("w10-wide", Skin.Wmp10) { tap("媒体库") }
        shot("ip-wide", Skin.Iphone)
    }
}

@org.robolectric.annotation.Config(qualifiers = "zh-rCN-w960dp-h540dp-xhdpi")
class CarLifeShots : SkinShots() {
    private val sampleLrc = """
        [00:00.00]夜航星划过安静的车窗
        [00:04.00]路灯把城市拉成温暖的光带
        [00:08.00]沿着海风一直向前开去
        [00:12.00]旋律在夜色里轻轻回响
        [00:16.00]不用赶时间 慢慢听完这首歌
        [00:20.00]远处的灯火正为我们点亮
    """.trimIndent()

    private fun setSampleLyrics() {
        val doc = LyricParser.parse(sampleLrc)
        runCatching {
            val m = ui.javaClass.getDeclaredMethod("setLyrics", com.oldplayer.core.lyrics.LyricDocument::class.java)
            m.isAccessible = true
            m.invoke(ui, doc)
        }
    }

    @Test fun all() {
        try {
            shot("car-wmp9", Skin.Wmp9) { rule.runOnUiThread { ui.speak("zh"); ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-wmp10", Skin.Wmp10) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-wmp11", Skin.Wmp11) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-wmp12", Skin.Wmp12) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-winamp", Skin.Winamp) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-zune", Skin.Zune) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-iphone", Skin.Iphone) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-ipod", Skin.Ipod) { rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() } }
            shot("car-lib", Skin.Wmp11) {
                rule.runOnUiThread { ui.updateCarDisplay("CarLife") }
                settle()
                press("曲库")
            }
            shot("car-artists", Skin.Zune) {
                rule.runOnUiThread { ui.updateCarDisplay("CarLife") }
                settle()
                press("曲库")
                settle()
                press("艺术家")
            }
            shot("car-album", Skin.Iphone) {
                rule.runOnUiThread { ui.updateCarDisplay("CarLife") }
                settle()
                press("曲库")
                settle()
                press("Blue Hour")
            }
            shot("car-queue", Skin.Wmp12) {
                rule.runOnUiThread { ui.updateCarDisplay("CarLife") }
                settle()
                press("待播")
            }
            shot("car-menu", Skin.Wmp11) {
                rule.runOnUiThread { ui.updateCarDisplay("CarLife"); setSampleLyrics() }
                settle()
                press("更多")
            }
            shot("car-plain", Skin.Wmp10) { rule.runOnUiThread { ui.updateCarDisplay("CarLife") } }
            shot("car-en", Skin.Winamp) {
                rule.runOnUiThread { ui.speak("en"); ui.updateCarDisplay("CarLife"); setSampleLyrics() }
            }
        } finally {
            rule.runOnUiThread { ui.speak(""); ui.updateCarDisplay(null); ui.exitCarMode() }
        }
    }
}

@org.robolectric.annotation.Config(qualifiers = PHONE)
class CarLifePortraitShot : SkinShots() {
    @Test fun portrait() {
        try {
            shot("car-portrait", Skin.Iphone) {
                rule.runOnUiThread { ui.speak("zh"); ui.enterCarMode() }
            }
            shot("car-portrait-ipod", Skin.Ipod) {
                rule.runOnUiThread { ui.speak("zh"); ui.enterCarMode() }
            }
        } finally {
            rule.runOnUiThread { ui.speak(""); ui.exitCarMode() }
        }
    }
}

/** The small screens many cars have. */
@org.robolectric.annotation.Config(qualifiers = "zh-rCN-w800dp-h480dp-mdpi")
class CarSmallShot : SkinShots() {
    @Test fun small() {
        try {
            shot("car-small", Skin.Wmp11) {
                rule.runOnUiThread { ui.speak("en"); ui.enterCarMode() }
                settle()
                press("Library")
            }
            shot("car-small-now", Skin.Wmp12) { rule.runOnUiThread { ui.enterCarMode() }; settle(); press("Now playing") }
        } finally {
            rule.runOnUiThread { ui.speak(""); ui.exitCarMode() }
        }
    }
}
