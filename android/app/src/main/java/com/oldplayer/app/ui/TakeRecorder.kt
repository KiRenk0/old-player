package com.oldplayer.app.ui

import android.annotation.SuppressLint
import android.content.ContentValues
import android.content.Context
import android.graphics.*
import android.media.*
import android.media.audiofx.AcousticEchoCanceler
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.ParcelFileDescriptor
import android.provider.MediaStore
import androidx.core.content.FileProvider
import com.oldplayer.core.ErrorLog
import com.oldplayer.core.audio.AudioTap
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.audio.TakeMixer
import com.oldplayer.core.lyrics.LyricDocument
import java.io.File
import java.io.IOException
import java.nio.ByteBuffer
import kotlin.concurrent.thread
import kotlin.math.max
import kotlin.math.min

/**
 * Records Selfie Sing into an MP4: the picture of [SelfieStage] with the lyrics on it, the song as it is heard, and the
 * microphone. Everything stays on this device. [onDone] gets the finished file, or null when it failed; on any thread.
 */
class TakeRecorder(private val ui: Ui, private val stage: SelfieStage, wide: Boolean, private val onDone: (Uri?) -> Unit) {
    private val width = if (wide) 1280 else 720
    private val height = if (wide) 720 else 1280
    private val engine = ui.player.engine
    private val rate = engine.tap.sampleRate.takeIf { it == 44100 || it == 48000 } ?: 48000
    private val mixer = TakeMixer(rate)
    private var video: MediaCodec? = null
    private var audio: MediaCodec? = null
    private var file: Target? = null
    private var muxer: MediaMuxer? = null
    private var microphone: AudioRecord? = null
    private var echo: AcousticEchoCanceler? = null
    private var start = 0L
    @Volatile private var length = Long.MAX_VALUE // ns
    @Volatile private var failed = false

    val seconds get() = (System.nanoTime() - start) / 1e9
    var hasMicrophone = false; private set

    /** A new file among the user's videos. */
    private class Target(private val context: Context, name: String) {
        val uri: Uri
        val handle: ParcelFileDescriptor
        private val path: File?

        init {
            if (Build.VERSION.SDK_INT >= 29) {
                path = null
                uri = context.contentResolver.insert(MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), ContentValues().apply {
                    put(MediaStore.Video.Media.DISPLAY_NAME, name)
                    put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
                    put(MediaStore.Video.Media.RELATIVE_PATH, "${Environment.DIRECTORY_MOVIES}/Old Player")
                    put(MediaStore.Video.Media.IS_PENDING, 1)
                }) ?: throw IOException("MediaStore")
                handle = context.contentResolver.openFileDescriptor(uri, "rw") ?: throw IOException("MediaStore")
            } else {
                val made = File(context.getExternalFilesDir(Environment.DIRECTORY_MOVIES), name)
                path = made
                handle = ParcelFileDescriptor.open(made, ParcelFileDescriptor.MODE_CREATE or ParcelFileDescriptor.MODE_READ_WRITE or ParcelFileDescriptor.MODE_TRUNCATE)
                uri = FileProvider.getUriForFile(context, "${context.packageName}.files", made)
            }
        }

        fun finish(ok: Boolean) {
            handle.close()
            if (!ok) { if (path != null) path.delete() else context.contentResolver.delete(uri, null, null) }
            else if (path == null) context.contentResolver.update(uri, ContentValues().apply { put(MediaStore.Video.Media.IS_PENDING, 0) }, null, null)
        }
    }

    /** Throws when something needed is missing; then nothing is left behind. */
    fun start(name: String, microphone: Boolean) {
        try {
            val target = Target(ui.context, name).also { file = it }
            muxer = MediaMuxer(target.handle.fileDescriptor, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
            val film = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_VIDEO_AVC).also { video = it }
            film.configure(MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, width, height).apply {
                setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
                setInteger(MediaFormat.KEY_BIT_RATE, 6_000_000)
                setInteger(MediaFormat.KEY_FRAME_RATE, 30)
                setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1)
            }, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            val into = film.createInputSurface()
            val sound = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_AUDIO_AAC).also { audio = it }
            sound.configure(MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, rate, 2).apply {
                setInteger(MediaFormat.KEY_AAC_PROFILE, MediaCodecInfo.CodecProfileLevel.AACObjectLC)
                setInteger(MediaFormat.KEY_BIT_RATE, 192_000)
                setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, FRAMES * 4)
            }, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            film.start()
            sound.start()
            if (microphone) openMicrophone()
            start = System.nanoTime()
            thread(name = "take", isDaemon = true) { record(film, sound) }
            stage.record(into, Pictures(film, into))
        } catch (e: Exception) {
            release(false)
            throw e
        }
    }

    fun stop() { if (length == Long.MAX_VALUE) length = System.nanoTime() - start }

    // ---- picture -------------------------------------------------------------------------------

    private inner class Pictures(private val film: MediaCodec, private val into: android.view.Surface) : SelfieStage.Film {
        override val width get() = this@TakeRecorder.width
        override val height get() = this@TakeRecorder.height
        private val high = if (width > height) height * 2 / 3 else height * 3 / 5
        private val picture = Bitmap.createBitmap(width, high, Bitmap.Config.ARGB_8888)
        private val canvas = Canvas(picture)
        private val shade = Paint().apply { shader = LinearGradient(0f, 0f, 0f, high.toFloat(), 0, 0x99000000.toInt(), Shader.TileMode.CLAMP) }
        private var document: LyricDocument? = null
        private var painter: LyricPainter? = null
        private var last = 0L

        override fun words(): Bitmap {
            val doc = ui.lyrics
            val em = if (width > height) 46f else 50f
            val lines = if (doc === document) painter else LyricPainter(doc, width.toFloat(), em, Color.WHITE, 40f, plain = true, reading = ui.showReading, translation = ui.showTranslation).takeIf { doc.synced }.also { document = doc; painter = it }
            val now = System.nanoTime()
            val dt = if (last == 0L) 0.0 else ((now - last) / 1e9).coerceIn(0.0, 0.1)
            last = now
            picture.eraseColor(0)
            canvas.drawPaint(shade)
            if (lines != null) {
                val top = high * 0.18f
                val tall = high - top - 24
                val speed = if (ui.playing) ui.settings.engine.playbackSpeed else 0.0
                lines.motion.step(dt, engine.position * 1000 + ui.lyricOffsetMs, speed, tall.toDouble(), em.toDouble(), false)
                canvas.save()
                canvas.translate(0f, top)
                lines.draw(canvas, tall, ui.singEnabled)
                canvas.restore()
            }
            return picture
        }

        override fun time() = (System.nanoTime() - start).let { if (it > length || failed) -1 else it }
        override fun drawn() = Unit
        override fun over() {
            try { film.signalEndOfInputStream() } catch (_: IllegalStateException) { }
            into.release()
        }
    }

    // ---- sound and file ------------------------------------------------------------------------

    @SuppressLint("MissingPermission") // whoever starts with a microphone has it
    private fun openMicrophone() {
        try {
            val system = ui.context.getSystemService(AudioManager::class.java)
            val headphones = system.getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.type in HEADPHONES }
            val least = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
            // Out of the loudspeaker the song would be recorded twice, so what comes back is taken out as well as the device can.
            val m = AudioRecord(if (headphones) MediaRecorder.AudioSource.MIC else MediaRecorder.AudioSource.VOICE_COMMUNICATION, rate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, max(least * 2, rate / 5 * 2))
            if (m.state != AudioRecord.STATE_INITIALIZED) { m.release(); return }
            if (!headphones && AcousticEchoCanceler.isAvailable()) echo = AcousticEchoCanceler.create(m.audioSessionId)?.apply { enabled = true }
            m.startRecording()
            microphone = m
            hasMicrophone = true
        } catch (e: Exception) { // the song alone is still worth something
            ErrorLog.write("take", "microphone: ${e.message}", e)
        }
    }

    private fun listen(m: AudioRecord) {
        val mono = ShortArray(rate / 50)
        val stereo = FloatArray(mono.size * 2)
        val stamp = AudioTimestamp()
        var total = 0L
        while (System.nanoTime() - start < length && !failed) {
            val count = m.read(mono, 0, mono.size)
            if (count <= 0) { if (count < 0) return; continue }
            total += count
            // When the last of it reached the microphone, not when it reached us.
            val at = if (m.getTimestamp(stamp, AudioTimestamp.TIMEBASE_MONOTONIC) == AudioRecord.SUCCESS) stamp.nanoTime + (total - stamp.framePosition) * 1_000_000_000 / rate else System.nanoTime()
            for (i in 0 until count) { val v = mono[i] / 32768f; stereo[2 * i] = v; stereo[2 * i + 1] = v }
            mixer.addVoice(stereo, count * 2, (min(at, System.nanoTime()) - start) / 1e9)
        }
    }

    private var phase = 0.0
    /** Any other rate than the device's two usual ones is brought to 48 kHz. */
    private fun converted(stereo: FloatArray, frames: Int): FloatArray {
        val step = engine.tap.sampleRate / rate.toDouble()
        val out = FloatArray(((frames / step).toInt() + 2) * 2)
        var n = 0
        while (phase < frames - 1) {
            val i = phase.toInt()
            val part = (phase - i).toFloat()
            for (c in 0..1) out[n++] = stereo[2 * i + c] + (stereo[2 * i + 2 + c] - stereo[2 * i + c]) * part
            phase += step
        }
        phase = max(0.0, phase - frames)
        return out.copyOf(n)
    }

    private fun record(film: MediaCodec, sound: MediaCodec) {
        val listener = microphone?.let { m -> thread(name = "take-voice", isDaemon = true) { listen(m) } }
        val writer = Writer(muxer!!)
        val ear = AudioTap.Ear()
        val piece = FloatArray(rate)
        val block = FloatArray(FRAMES * 2)
        var sent = 0L // frames
        var soundEnded = false
        var ok = false
        try {
            while (!writer.complete) {
                val now = System.nanoTime() - start
                if (engine.state != PlaybackState.Playing) ear.from = -1
                else if (now < length) {
                    val frames = engine.heard(ear, piece)
                    if (frames > 0) {
                        if (engine.tap.sampleRate == rate) mixer.addMusic(piece, frames * 2, now / 1e9)
                        else converted(piece, frames).let { mixer.addMusic(it, it.size, now / 1e9) }
                    }
                }
                while (!soundEnded && (sent * 1_000_000_000 / rate >= length || mixer.take(block, now / 1e9))) {
                    val at = sound.dequeueInputBuffer(20_000)
                    if (at < 0) throw IOException("audio encoder")
                    val time = sent * 1_000_000 / rate
                    if (sent * 1_000_000_000 / rate >= length) {
                        sound.queueInputBuffer(at, 0, 0, time, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                        soundEnded = true
                        break
                    }
                    val into = sound.getInputBuffer(at)!!
                    into.clear()
                    for (v in block) into.putShort((v.coerceIn(-1f, 1f) * 32767).toInt().toShort())
                    sound.queueInputBuffer(at, 0, block.size * 2, time, 0)
                    sent += FRAMES
                    writer.drain(sound, 1)
                }
                writer.drain(film, 0)
                writer.drain(sound, 1)
                if (length != Long.MAX_VALUE && now > length + 6_000_000_000) throw IOException("encoder did not finish")
                Thread.sleep(8)
            }
            ok = true
        } catch (e: Exception) {
            ErrorLog.write("take", e.message ?: "$e", e)
        }
        failed = !ok
        stop()
        try { microphone?.stop() } catch (_: IllegalStateException) { }
        listener?.join(1000)
        release(ok)
    }

    /** Two encoders, one file. Nothing can be written before both have told their format. */
    private class Writer(private val muxer: MediaMuxer) {
        private class Piece(val track: Int, val data: ByteBuffer, val info: MediaCodec.BufferInfo)
        private val ids = intArrayOf(-1, -1)
        private val ended = booleanArrayOf(false, false)
        private var waiting: ArrayList<Piece>? = ArrayList()
        private val info = MediaCodec.BufferInfo()
        private val lastTime = longArrayOf(-1, -1)
        val complete get() = ended[0] && ended[1]

        fun drain(codec: MediaCodec, track: Int) {
            while (!ended[track]) {
                val at = codec.dequeueOutputBuffer(info, 0)
                if (at == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    ids[track] = muxer.addTrack(codec.outputFormat)
                    if (ids.all { it >= 0 }) {
                        muxer.start()
                        waiting?.forEach { muxer.writeSampleData(ids[it.track], it.data, it.info) }
                        waiting = null
                    }
                    continue
                }
                if (at < 0) return
                val data = codec.getOutputBuffer(at)!!
                if (info.size > 0 && info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG == 0) {
                    info.presentationTimeUs = max(info.presentationTimeUs, lastTime[track] + 1)
                    lastTime[track] = info.presentationTimeUs
                    val kept = waiting
                    if (kept == null) muxer.writeSampleData(ids[track], data, info)
                    else {
                        data.position(info.offset).limit(info.offset + info.size)
                        val copy = ByteBuffer.allocate(info.size).apply { put(data); flip() }
                        kept.add(Piece(track, copy, MediaCodec.BufferInfo().also { it.set(0, info.size, info.presentationTimeUs, info.flags) }))
                    }
                }
                if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) ended[track] = true
                codec.releaseOutputBuffer(at, false)
            }
        }
    }

    private fun release(ok: Boolean) {
        fun quietly(work: () -> Unit) = try { work(); true } catch (e: Exception) { ErrorLog.write("take", e.message ?: "$e", e); false }
        echo?.release()
        microphone?.release()
        microphone = null
        for (c in listOf(video, audio)) if (c != null) quietly { c.release() }
        video = null
        audio = null
        // An unfinished file cannot be closed; it is thrown away.
        val written = muxer.let { m -> if (m == null) false else { val done = ok && quietly { m.stop() }; try { m.release() } catch (_: Exception) { }; done } }
        muxer = null
        val target = file
        file = null
        if (target != null) quietly { target.finish(written) }
        if (start != 0L) onDone(target?.uri?.takeIf { written })
    }

    private companion object {
        const val FRAMES = 1024
        val HEADPHONES = setOf(AudioDeviceInfo.TYPE_WIRED_HEADPHONES, AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_USB_HEADSET,
            AudioDeviceInfo.TYPE_HEARING_AID, 26 /* TYPE_BLE_HEADSET */)
    }
}
