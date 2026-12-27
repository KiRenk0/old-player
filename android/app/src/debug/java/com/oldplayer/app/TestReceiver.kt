package com.oldplayer.app

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.oldplayer.app.ui.*
import com.oldplayer.core.Music
import com.oldplayer.core.audio.*
import com.oldplayer.core.library.SongFiles
import com.oldplayer.core.library.Track
import java.io.File
import java.security.MessageDigest
import kotlin.concurrent.thread
import kotlin.math.*

/** Knows the screen being shown. A provider only because those start with the app. */
class TestScreen : android.content.ContentProvider() {
    companion object { var now: android.app.Activity? = null }
    override fun onCreate(): Boolean {
        (context!!.applicationContext as android.app.Application).registerActivityLifecycleCallbacks(object : android.app.Application.ActivityLifecycleCallbacks {
            override fun onActivityCreated(a: android.app.Activity, s: android.os.Bundle?) { now = a }
            override fun onActivityStarted(a: android.app.Activity) {}
            override fun onActivityResumed(a: android.app.Activity) {}
            override fun onActivityPaused(a: android.app.Activity) {}
            override fun onActivityStopped(a: android.app.Activity) {}
            override fun onActivitySaveInstanceState(a: android.app.Activity, s: android.os.Bundle) {}
            override fun onActivityDestroyed(a: android.app.Activity) { if (now === a) now = null }
        })
        return true
    }
    override fun query(u: android.net.Uri, p: Array<String>?, s: String?, a: Array<String>?, o: String?) = null
    override fun getType(u: android.net.Uri) = null
    override fun insert(u: android.net.Uri, v: android.content.ContentValues?) = null
    override fun delete(u: android.net.Uri, s: String?, a: Array<String>?) = 0
    override fun update(u: android.net.Uri, v: android.content.ContentValues?, s: String?, a: Array<String>?) = 0
}

/** Lets adb drive the app: am broadcast -n com.oldplayer.app/.TestReceiver --es do NAME --es arg TEXT. Answers go to files/test/NAME.txt. */
class TestReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val music = Music.of(context)
        val what = intent.getStringExtra("do") ?: return
        val arg = intent.getStringExtra("arg") ?: ""
        val answer = File(context.filesDir, "test").apply { mkdirs() }.resolve("$what.txt")
        val pending = goAsync()
        thread(name = "test-$what") {
            answer.delete()
            // Reading every sample takes longer than a broadcast may, so let go of it at once.
            if (what == "decode") pending.finish()
            val text = try { run(music, what, arg) } catch (e: Throwable) { "FAILED ${e.stackTraceToString()}" }
            val part = File(answer.path + ".part")
            part.writeText(text)
            part.renameTo(answer)
            if (what != "decode") pending.finish()
        }
    }

    private fun run(music: Music, what: String, arg: String): String {
        val player = music.player
        when (what) {
            "decode" -> return File(music.context.filesDir, "samples").walk().filter { it.isFile && it.extension != "lrc" }.sorted().joinToString("\n") { decode(music.files, it) }
            "play" -> {
                val all = File(music.context.filesDir, "samples")
                player.playAll(arg.split(',').map { name ->
                    val f = File(all, name)
                    music.files.open(f.path).use { SongFiles.read(it, Track(uri = f.path), f.name) }
                })
            }
            "library" -> music.tracks.value!!.let { t -> player.playAll(t.filter { arg in it.displayTitle || arg in it.uri }.take(20)) }
            "output" -> player.apply(music.settings.engine.copy(output = OutputMode.valueOf(arg)))
            "crossfade" -> player.apply(music.settings.engine.copy(crossfadeSeconds = arg.toDouble()))
            "mix" -> player.apply(music.settings.engine.copy(smartMix = arg == "on"))
            "car" -> screen(music) { if (arg == "off") exitCarMode() else enterCarMode() }
            "pause" -> player.pause()
            "resume" -> player.play()
            "next" -> player.next()
            "stop" -> player.stop()
            "seek" -> player.seek(arg.toDouble())
            "scan" -> music.rescan(true)
            "add" -> arg.split('|').let { (kind, name, address, user, word) -> music.addSource(com.oldplayer.core.sources.SourceKind.valueOf(kind), name, address, user, word) }
            "remove" -> music.sources.all.filter { it.name == arg }.forEach { music.removeSource(it.id) }
            "skin" -> screen(music) { wear(Skin.entries.first { it.id == arg }) }
            "viz" -> screen(music) { show(effects.first { it.id == arg }) }
            "viz-quality" -> screen(music) { setVizLowRes(arg.equals("low", ignoreCase = true)) }
            "plugin" -> screen(music) { offerPlugin { File(context.cacheDir, arg).inputStream() } } // waits for a tap on "Install"
            "turn" -> TestScreen.now?.let { a -> a.runOnUiThread { a.requestedOrientation = arg.toInt() } } // 0 landscape, 1 portrait
            "update" -> screen(music) { updater.tap() }
            "install" -> Ui.of(music.context).updater.install(File(music.context.cacheDir, "update/$arg"))
            "lang" -> screen(music) { speak(arg) }
            "sing" -> screen(music) { if (arg == "off") setSing(false) else setSing(true, arg.toFloat()) }
            "selfie" -> screen(music) { SelfieStage.cameraOff = arg != "camera"; openSelfieSing() } // the camera would be the PC's
            "window" -> screen(music) {
                windows.clear()
                val songs = tracks.filter { !it.isNetwork }.take(5)
                when (arg) {
                    "settings" -> openSettings(); "eq" -> windows.add(Window.Equalizer); "source" -> windows.add(Window.AddSource)
                    "licences" -> windows.add(Window.Licences); "tag" -> windows.add(Window.Tags(songs.take(1))); "tags" -> windows.add(Window.Tags(songs)); "rename" -> windows.add(Window.Rename(songs))
                }
            }
            "status" -> {}
            else -> return "unknown"
        }
        if (what != "status") Thread.sleep(400)
        val i = player.playing.value?.second
        return "mix=[${player.engine.lastMix}] sing=${player.engine.singState} state=${player.state.value} pos=%.3f clock=${System.nanoTime() / 1_000_000} title=${player.current.value?.track?.displayTitle} source=${i?.codec}/${i?.sampleRate}/${i?.bitDepth} output=${player.output.value} tracks=${music.tracks.value?.size} scanning=${music.scanning.value}"
            .format(player.engine.position)
    }

    private fun screen(music: Music, change: Ui.() -> Unit) = android.os.Handler(android.os.Looper.getMainLooper()).post { Ui.of(music.context).change() }

    /** name|codec|rate|channels|bits|seconds|frames|loudness|md5 of the samples as integers|loudness after a jump to the middle|ms */
    private fun decode(files: SongFiles, f: File): String = try {
        val began = System.nanoTime()
        files.open(f.path).use { d ->
            val bytes = if (d.info.bitDepth in 1..16) 2 else 3
            val scale = (1L shl (bytes * 8 - 1)).toDouble()
            val buffer = FloatArray(8192 * d.outputChannels)
            val packed = ByteArray(buffer.size * bytes)
            val md5 = MessageDigest.getInstance("MD5")
            var samples = 0L
            var sum = 0.0
            while (true) {
                val n = d.read(buffer)
                if (n <= 0) break
                for (i in 0 until n) {
                    sum += buffer[i] * buffer[i]
                    val v = Math.round(buffer[i] * scale).coerceIn(-scale.toLong(), scale.toLong() - 1)
                    for (b in 0 until bytes) packed[i * bytes + b] = (v shr (8 * b)).toByte()
                }
                md5.update(packed, 0, n * bytes)
                samples += n
            }
            val ms = (System.nanoTime() - began) / 1_000_000
            d.seek(d.info.seconds / 2)
            val n = d.read(buffer)
            val after = sqrt((0 until max(n, 0)).sumOf { (buffer[it] * buffer[it]).toDouble() } / max(n, 1))
            listOf(f.name, d.info.codec, d.info.sampleRate, d.outputChannels, d.info.bitDepth, "%.3f".format(d.info.seconds), samples / d.outputChannels,
                "%.4f".format(sqrt(sum / max(samples, 1))), md5.digest().joinToString("") { "%02x".format(it) }, "%.4f".format(after), ms).joinToString("|")
        }
    } catch (e: Exception) { "${f.name}|FAILED|${e.message}" }
}
