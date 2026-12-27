package com.oldplayer.core.library

import com.oldplayer.core.audio.*
import com.oldplayer.core.t
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.Closeable
import java.io.File
import java.io.IOException
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.MessageDigest
import java.util.UUID
import kotlin.math.abs

enum class WhenExists { Skip, Number, Replace }

/** How to convert, under a name. Zeros and empty text mean "as in the source" or "the usual". The same as in Converter.cs. */
data class ConvertPreset(
    val name: String, val format: FileFormat = FileFormat.Flac, val quality: String = "", val bits: Int = 0, val rate: Int = 0, val channels: Int = 0,
    val pattern: String = "[%tracknumber% - ]%title%",
    /** Tags and lyrics. */
    val tags: Boolean = true, val cover: Boolean = true,
    /** Applies the effects and equalisers in use. */
    val effects: Boolean = false,
    /** Applies the measured loudness to the music itself. */
    val gain: ReplayGainMode = ReplayGainMode.Off,
    /** One file for all, with a CUE sheet. */
    val merge: Boolean = false, val exists: WhenExists = WhenExists.Skip,
) {
    /** What a source becomes. Lossy music has no bit depth of its own and gets 16. */
    fun specFor(source: SourceInfo) = EncodeSpec(format, format.fitRate(if (rate > 0) rate else if (source.isDsd) 176400 else source.sampleRate), (if (channels > 0) channels else source.channels).coerceIn(1, format.mostChannels),
        when { !format.isLossless -> 0; bits > 0 -> bits; source.isDsd -> 24; source.bitDepth <= 16 -> 16; source.bitDepth <= 24 || 32 !in format.bits -> 24; else -> 32 }, format.quality(quality))

    /** Whether the music comes out exactly as it went in. Whole numbers of 32 bits do not fit into the floats everything passes through. */
    fun isExact(source: SourceInfo, changesSound: Boolean): Boolean {
        val s = specFor(source)
        return !changesSound && gain == ReplayGainMode.Off && source.isLossless && !source.isDsd && format.isLossless && s.rate == source.sampleRate && s.channels == source.channels && s.bits >= source.bitDepth &&
            (source.bitDepth <= 24 || source.codec.startsWith("pcm_f32"))
    }

    companion object {
        val usual = listOf(ConvertPreset("FLAC"), ConvertPreset("ALAC", FileFormat.Alac), ConvertPreset("MP3 V0", FileFormat.Mp3, "V0"), ConvertPreset("MP3 320", FileFormat.Mp3, "320"),
            ConvertPreset("AAC 256", FileFormat.Aac, "256"), ConvertPreset("Opus 160", FileFormat.Opus, "160"), ConvertPreset("WAV", FileFormat.Wav))

        fun write(presets: List<ConvertPreset>): String = JSONArray().apply {
            for (p in presets) put(JSONObject().put("name", p.name).put("format", p.format.name).put("quality", p.quality).put("bits", p.bits).put("rate", p.rate).put("channels", p.channels).put("pattern", p.pattern)
                .put("tags", p.tags).put("cover", p.cover).put("effects", p.effects).put("gain", p.gain.name).put("merge", p.merge).put("exists", p.exists.name))
        }.toString()

        /** What cannot be read has its usual value. Presets without a name or of an unknown format are left out. */
        fun read(json: String): List<ConvertPreset> {
            val all = try { JSONArray(json) } catch (_: JSONException) { return emptyList() }
            val list = ArrayList<ConvertPreset>()
            for (i in 0 until all.length()) {
                val o = all.optJSONObject(i) ?: continue
                fun text(key: String) = o.opt(key) as? String ?: ""
                fun switch(key: String, usual: Boolean) = o.opt(key) as? Boolean ?: usual
                fun number(key: String, most: Int) = (o.opt(key) as? Number)?.toDouble()?.takeIf { it >= 0 && it <= most }?.toInt() ?: 0
                val name = text("name").trim()
                val format = FileFormat.entries.find { it.name == text("format") } ?: continue
                if (name.isEmpty() || list.any { it.name == name }) continue
                val usual = ConvertPreset(name)
                list.add(ConvertPreset(name, format, format.quality(text("quality")), number("bits", 32).takeIf { it in format.bits } ?: 0, number("rate", 384000), number("channels", 8), text("pattern").ifEmpty { usual.pattern },
                    switch("tags", true), switch("cover", true), switch("effects", false), ReplayGainMode.entries.find { it.name == text("gain") } ?: ReplayGainMode.Off, switch("merge", false),
                    WhenExists.entries.find { it.name == text("exists") } ?: WhenExists.Skip))
            }
            return list
        }
    }
}

/** [to] is a path below the place where files go, with folders separated by "/". */
data class ConvertItem(val track: Track, val to: String, val problem: String? = null)
/** [uri] is where the new file can be found. */
class ConvertResult(val uri: String, val exact: Boolean)

/** Where finished files go: a folder of the media library or one the user picked. Paths are relative, with "/". */
interface Shelf {
    fun has(path: String): Boolean
    /** [replace] is retained for preset compatibility. Android providers cannot replace safely. */
    fun put(path: String, file: File, replace: Boolean): String
    fun discard(path: String, uri: String, digest: ByteArray): Boolean = false
    val supportsCue: Boolean get() = true
}

/** What a conversion needs from around it. */
interface ConvertScene {
    fun open(t: Track): PcmSource
    fun encoder(file: File, spec: EncodeSpec): PcmSink
    fun reader(file: File): PcmSource
    fun cover(t: Track): ByteArray?
    fun lyrics(t: Track): String?
    /** Everything the song's file says. */
    fun tags(t: Track): Map<String, String>
    fun write(file: File, edit: TagEdit)
    /** Effects to apply; null for none. */
    val sound: SoundPreset?
    fun impulse(file: String, rate: Int): Array<FloatArray>?
}

/**
 * Turns songs into other formats. A file is made in the app's own folder, tagged, read back and compared with what went in,
 * and only then goes to its place, so a file that is there is a file that is right. The same as Converter.cs.
 */
class Converter(private val scene: ConvertScene, private val desk: File, private val shelf: Shelf) {
    class Stopped : IOException()

    /** Blocks. [progress] is from 0 to 1; when [goOn] says no, a Stopped is thrown and nothing is left behind. */
    fun one(item: ConvertItem, preset: ConvertPreset, progress: (Double) -> Unit = {}, goOn: () -> Boolean = { true }) = make(item.to, listOf(item.track), preset, progress, goOn)

    /** All songs one after the other in one file, with a CUE sheet next to it. */
    fun merge(to: String, songs: List<Track>, preset: ConvertPreset, progress: (Double) -> Unit = {}, goOn: () -> Boolean = { true }) = make(to, songs, preset, progress, goOn)

    private fun make(to: String, songs: List<Track>, preset: ConvertPreset, progress: (Double) -> Unit, goOn: () -> Boolean): ConvertResult {
        validatePath(to)
        val cue = to.substringBeforeLast('.') + ".cue"
        if (preset.merge && !shelf.supportsCue) throw IOException(t("保存 CUE 需要选择文件夹", "Choose a folder to save a CUE sheet"))
        if (shelf.has(to) || preset.merge && shelf.has(cue)) throw IOException(t("目标已存在", "The file already exists"))
        desk.mkdirs()
        val temp = File(desk, "${UUID.randomUUID()}${preset.format.ending}")
        val sound = if (preset.effects) scene.sound else null
        val starts = ArrayList<Double>()
        val hash = MessageDigest.getInstance("MD5")
        var spec: EncodeSpec? = null
        var sink: PcmSink? = null
        var exact = true
        var frames = 0L
        try {
            songs.forEachIndexed { i, song ->
                scene.open(song).use { source ->
                    // The first song decides what the file is like.
                    val s = spec ?: preset.specFor(source.info).also { spec = it; sink = scene.encoder(temp, it) }
                    exact = exact && preset.isExact(source.info, sound != null) && source.info.sampleRate == s.rate && source.info.channels == s.channels && s.bits >= source.info.bitDepth
                    starts.add(frames / s.rate.toDouble())
                    frames += pour(song, source, sink!!, s, preset, sound, exact, hash, { progress((i + it) / songs.size * 0.9) }, goOn)
                }
            }
            sink!!.finish()
            sink!!.close()
            sink = null
            scene.write(temp, tagsFor(songs, preset, sound != null || preset.gain != ReplayGainMode.Off))
            check(temp, spec!!, frames, hash.digest(), goOn)
            if (!goOn()) throw Stopped()
            val uri = shelf.put(to, temp, false)
            if (preset.merge) try { writeCue(to, songs, starts) } catch (failure: IOException) {
                val undone = try { shelf.discard(to, uri, temp.inputStream().checksum()) } catch (_: IOException) { false }
                if (!undone) throw IOException(t("音频已保存，CUE 写入失败", "Audio saved, but the CUE sheet could not be written"), failure)
                throw failure
            }
            progress(1.0)
            return ConvertResult(uri, exact)
        } finally {
            sink?.close()
            temp.delete()
        }
    }

    private fun pour(song: Track, source: PcmSource, sink: PcmSink, spec: EncodeSpec, preset: ConvertPreset, sound: SoundPreset?, exact: Boolean, hash: MessageDigest, progress: (Double) -> Unit, goOn: () -> Boolean): Long {
        val rate = spec.rate
        val channels = spec.channels
        if (source.outputRate != rate || source.outputChannels != channels) source.configure(rate, channels)
        val start = song.cueStartMs / 1000.0
        if (start > 0) source.seek(start)
        val length = (song.cueEndMs?.let { it / 1000.0 } ?: source.info.seconds) - start
        var left = if (song.cueEndMs == null) Long.MAX_VALUE else Math.round(length * rate)
        val total = maxOf(1.0, length * rate)

        val gain = song.gain.linear(preset.gain, 0.0)
        val chain = sound?.let { s ->
            val eq = Equalizer(rate, channels).apply { set(s.eqOn, s.eqPreamp, s.eqGains) }
            val peq = ParametricEqualizer(rate, channels).apply { set(s.peqOn, s.peqPreamp, s.peqBands) }
            EffectChain(rate, channels, eq, peq, scene::impulse).apply { set(s.effects) }
        }
        val limiter = if (chain != null || gain > 1) Limiter(rate, channels) else null
        val scale = if (spec.bits in 1..24) (1L shl (spec.bits - 1)).toDouble() else 0.0
        // Fewer bits than the music had: a trace of noise lets quiet passages fade away instead of crumbling.
        val dither = !exact && spec.bits == 16
        var state = 0
        fun noise(): Double { state = state * 1664525 + 1013904223; return (state.toLong() and 0xFFFFFFFFL) / 4294967296.0 }

        val buffer = FloatArray(8192 * channels)
        var done = 0L
        while (left > 0) {
            if (!goOn()) throw Stopped()
            val n = source.read(buffer, (minOf(left, 8192L) * channels).toInt())
            if (n <= 0) break
            if (gain != 1f) for (i in 0 until n) buffer[i] *= gain
            chain?.process(buffer, n)
            limiter?.process(buffer, n)
            for (i in 0 until n)
                buffer[i] = (if (scale > 0) (Math.rint(buffer[i] * scale + if (dither) noise() - noise() else 0.0).coerceIn(-scale, scale - 1) / scale).toFloat() else buffer[i]) + 0f // never minus zero
            sink.write(buffer, n)
            digest(hash, buffer, n)
            left -= n / channels
            done += n / channels
            progress(minOf(1.0, done / total))
        }
        if (source.damage > 0 || song.cueEndMs != null && left > rate / 10) throw IOException(t("源音频损坏或不完整", "Damaged or incomplete source audio"))
        if (done == 0L) throw IOException(t("没有解码出声音", "No sound came out of this song"))
        return done
    }

    private val bytes = ThreadLocal<ByteBuffer>()
    private fun digest(hash: MessageDigest, x: FloatArray, n: Int) {
        val b = bytes.get()?.takeIf { it.capacity() >= n * 4 } ?: ByteBuffer.allocate(x.size * 4).order(ByteOrder.LITTLE_ENDIAN).also { bytes.set(it) }
        b.clear()
        b.asFloatBuffer().put(x, 0, n)
        hash.update(b.array(), 0, n * 4)
    }

    /** Reads the finished file. Lossless ones have to hold every sample that went in. */
    private fun check(file: File, spec: EncodeSpec, frames: Long, sent: ByteArray, goOn: () -> Boolean) = scene.reader(file).use { d ->
        val hash = MessageDigest.getInstance("MD5")
        val buffer = FloatArray(8192 * d.outputChannels)
        var got = 0L
        while (true) {
            if (!goOn()) throw Stopped()
            val n = d.read(buffer)
            if (n <= 0) break
            for (i in 0 until n) buffer[i] += 0f
            digest(hash, buffer, n)
            got += n / d.outputChannels
        }
        val good = if (spec.format.isLossless) got == frames && hash.digest().contentEquals(sent) else d.damage == 0 && abs(got / d.outputRate.toDouble() - frames / spec.rate.toDouble()) < 0.2
        if (!good || d.damage > 0 || d.outputChannels != spec.channels || d.outputRate != spec.rate) throw IOException(t("转换后的文件没有通过校验，已删除", "The converted file did not verify and was removed"))
    }

    private fun tagsFor(songs: List<Track>, preset: ConvertPreset, changed: Boolean): TagEdit {
        val first = songs[0]
        val tags = LinkedHashMap<String, String>()
        if (preset.tags) {
            for ((name, value) in scene.tags(first)) if (name !in setOf("ENCODING", "ENCODEDBY", "ENCODER OPTIONS", "CUESHEET")) tags[name] = value
            if (preset.merge) {
                val all = songs.map(TagFields::of)
                tags.entries.removeAll { (name, value) -> name == TagFields.TRACK || name == "TOTALTRACKS" || all.any { it[name] != value } }
                tags[TagFields.TITLE] = first.displayAlbum
            } else {
                scene.lyrics(first)?.takeIf { it.isNotEmpty() }?.let { tags["LYRICS"] = it }
                // Measured on music that sounds different now.
                if (!changed) tags.putAll(TagEdit.gainTags(first.gain))
            }
        }
        return TagEdit(tags, if (preset.cover) scene.cover(first)?.takeIf { it.isNotEmpty() } else null)
    }

    private fun writeCue(to: String, songs: List<Track>, starts: List<Double>) {
        val first = songs[0]
        val text = CueSheet.write(to.substringAfterLast('/'), first.album, first.groupArtist, first.genre, first.year, songs.mapIndexed { i, t -> CueSheet.Part(t.displayTitle, t.artist, starts[i]) })
        val file = File(desk, "${UUID.randomUUID()}.cue")
        try {
            file.writeText("\uFEFF$text")
            shelf.put(to.substringBeforeLast('.') + ".cue", file, false)
        } finally { file.delete() }
    }

    companion object {
        /** [exists] says whether a path is taken; [isSource] whether it is one of the songs themselves. */
        fun plan(songs: List<Track>, preset: ConvertPreset, exists: (String) -> Boolean, isSource: (String) -> Boolean = { false }): List<ConvertItem> {
            val format = TitleFormat.parse(if (preset.merge) "\$if3([%album artist% - ]%album%,%title%)" else preset.pattern)
            val taken = HashSet<String>()
            return (if (preset.merge) songs.take(1) else songs).mapIndexed { i, song ->
                val name = FileNames.build(song, format, mapOf("list_index" to "${i + 1}".padStart(if (songs.size > 99) 3 else 2, '0')))
                var to = name + preset.format.ending
                fun blocked(path: String) = exists(path) || (preset.merge && exists(path.substringBeforeLast('.') + ".cue"))
                var problem: String? = null
                when {
                    name.isEmpty() -> problem = t("文件名为空", "The name is empty")
                    preset.exists == WhenExists.Number -> to = FileNames.free(to) { it.lowercase() in taken || isSource(it) || blocked(it) }
                    to.lowercase() in taken -> problem = t("与另一首重名", "Same name as another song")
                    isSource(to) -> problem = t("会覆盖原来的歌曲", "Would replace one of the songs themselves")
                    blocked(to) -> problem = t("目标已存在", "The file already exists")
                }
                if (problem == null) taken.add(to.lowercase())
                ConvertItem(song, to, problem)
            }
        }
    }
}
