package com.oldplayer.core

import com.oldplayer.core.audio.*
import com.oldplayer.core.library.*
import com.oldplayer.core.sources.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.IOException
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.util.Random
import kotlin.math.sin

/** File names, tag scripts, formats and lookups against shared/testdata/tools.json, which the C# tests write; conversion with made-up files. */
class ToolsTest {
    @get:Rule val folder = TemporaryFolder()
    private val data = JSONObject(File("../../shared/testdata/tools.json").readText())
    private val songs = QueryTest().songs
    private fun JSONObject.array(name: String) = getJSONArray(name)
    private fun JSONArray.strings() = (0 until length()).map { getString(it) }
    private fun JSONArray.numbers() = (0 until length()).map { getInt(it) }
    private fun JSONArray.arrays() = (0 until length()).map { getJSONArray(it) }
    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }

    @Test fun namesOfFiles() {
        val names = data.getJSONObject("names")
        names.array("patterns").strings().zip(names.array("answers").arrays()).forEach { (p, answers) -> assertEquals(p, answers.strings(), TitleFormat.parse(p).let { f -> songs.map { FileNames.build(it, f, mapOf("list_index" to "07")) } }) }
        for (c in data.array("clean").arrays()) assertEquals(c.getString(0), c.getString(1), FileNames.clean(c.getString(0)))
        val taken = setOf("/a/x.flac", "/a/x (2).flac", "/a.b/c")
        assertEquals("/a/x (3).flac", FileNames.free("/a/x.flac") { it in taken })
        assertEquals("/a.b/c (2)", FileNames.free("/a.b/c") { it in taken })
    }

    @Test fun tagScripts() {
        for (c in data.array("scripts").objects()) {
            val steps = TagScript.read(c.getString("script"))
            assertEquals(c.getString("script"), c.array("changes").strings(), TagScript.run(songs, steps).map { "${it.track.id} ${it.field}: ${it.old} -> ${it.new}" })
            assertEquals(steps, TagScript.read(TagScript.write(steps)))
        }
        for (g in data.array("guesses").arrays()) assertEquals(g.getString(0), g.getString(2), NameGuess.parse(g.getString(0)).read(g.getString(1))?.joinToString("|") { "${it.first}=${it.second}" } ?: "none")
        for (bad in listOf(TagStep(TagAction.Set, "", "x"), TagStep(TagAction.Set, "*", "x"), TagStep(TagAction.Set, "TITLE", "\$nosuch()"), TagStep(TagAction.Replace, "TITLE"), TagStep(TagAction.Guess, "", "no fields"), TagStep(TagAction.Guess, "", "%open")))
            assertThrows(PatternException::class.java) { TagScript.run(songs, listOf(bad)) }
    }

    @Test fun formatsAndPresets() {
        val rates = data.array("rates").numbers()
        assertEquals(data.array("formats").objects().map { it.getString("name") }, FileFormat.entries.map { it.name })
        for (f in data.array("formats").objects()) {
            val format = FileFormat.valueOf(f.getString("name"))
            assertEquals(listOf(f.getString("shown"), f.getString("ending"), f.array("qualities").strings(), f.array("bits").numbers(), f.array("rates").numbers()), listOf(format.shown, format.ending, format.qualities, format.bits, rates.map(format::fitRate)))
        }
        val sources = listOf(SourceInfo("x", "x", 44100, 2, 16, 0, 0.0, false, true), SourceInfo("x", "x", 96000, 6, 24, 0, 0.0, false, true), SourceInfo("x", "x", 48000, 2, 0, 0, 0.0), SourceInfo("x", "x", 2822400, 2, 1, 0, 0.0, true, true),
            SourceInfo("x", "x", 192000, 1, 32, 0, 0.0, false, true), SourceInfo("x", "x", 44100, 2, 20, 0, 0.0, false, true))
        assertEquals(data.array("specs").strings(), FileFormat.entries.flatMap { f -> sources.map { s ->
            val p = ConvertPreset("x", f)
            p.specFor(s).let { "$f ${s.sampleRate}/${s.channels}/${s.bitDepth} -> ${it.rate}/${it.channels}/${it.bits}/${it.quality} ${if (p.isExact(s, false)) "exact" else "changed"}" }
        } })
        for (p in data.array("presets").arrays()) {
            val read = ConvertPreset.read(p.getString(0))
            assertEquals(read, ConvertPreset.read(p.getString(1)))
            fun plain(json: String) = JSONArray(json).objects().map { o -> o.keys().asSequence().associateWith { "${o.get(it)}" } }
            assertEquals(plain(p.getString(1)), plain(ConvertPreset.write(read)))
        }
    }

    @Test fun cueSheetsAndChances() {
        assertEquals(data.getString("cue"), CueSheet.write("a \"b\".flac", "Album", "Band", "Rock", 1999, listOf(CueSheet.Part("One", "Band", 0.0), CueSheet.Part("Two \"2\"", "", 201.4), CueSheet.Part("", "Guest", 6000.0133))))
        for (c in data.array("chances").arrays()) assertEquals(c.getDouble(2), AbxTest.chanceOf(c.getInt(0), c.getInt(1)), 1e-9)
        val turns = ArrayDeque(listOf(true, false, false, true, true))
        val test = AbxTest { turns.removeFirst() }
        for (says in listOf(true, true, false, true)) test.answer(says)
        assertEquals(4 to 3, test.rounds to test.right)
    }

    @Test fun lookups() {
        val replies = data.getJSONObject("replies")
        fun hit(h: ReleaseHit) = "${h.id}|${h.title}|${h.artist}|${h.date}|${h.country}|${h.format}|${h.tracks}|${h.score}"
        assertEquals(data.array("queries").strings(), listOf(TagLookup.queryFor("Queen", "Hot \"Space\"", 11), TagLookup.queryFor(" ", "a\\b", 0), TagLookup.queryFor("", "", 3), TagLookup.songQueryFor("x", " y "), TagLookup.songQueryFor("", "y")))
        assertEquals(data.array("hits").strings(), TagLookup.hits(replies.getString("releases")).map(::hit))
        assertEquals(data.array("songHits").strings(), TagLookup.songHits(replies.getString("songs")).map(::hit))
        val r = TagLookup.readRelease(replies.getString("release"))!!
        assertEquals(data.getString("release"), listOf(r.id, r.groupId, r.title, r.artist, r.artistId, r.date, r.country, r.label, r.catalogNumber, r.barcode, r.genre).joinToString("|"))
        assertEquals(data.array("tracks").strings(), r.tracks.map { "${it.disc}|${it.no}|${it.title}|${it.artist}|${it.lengthMs}|${it.recordingId}|${it.trackId}" })
        assertEquals(data.array("tags").strings(), r.tracks.map { x -> TagLookup.tagsOf(r, x).entries.joinToString("|") { "${it.key}=${it.value}" } })
        assertEquals(data.array("match").numbers(), TagLookup.match(songs, r).toList())
        data.array("likeness").arrays().forEachIndexed { s, row -> r.tracks.forEachIndexed { x, track -> assertEquals(row.getDouble(x), TagLookup.likeness(songs[s], track), 1e-6) } }
        assertEquals(data.array("sound").strings(), TagLookup.readSound(replies.getString("sound")).map { "${it.id}|${it.score}|${it.recordingId}|${it.title}|${it.artist}|${it.releaseIds.joinToString(",")}" })
        assertEquals("AcoustID: invalid API key", assertThrows(IOException::class.java) { TagLookup.readSound("""{"status":"error","error":{"message":"invalid API key"}}""") }.message)
        assertThrows(IOException::class.java) { TagLookup.readSound("<html>") }
        assertNull(TagLookup.readRelease("{}"))
        assertTrue(TagLookup.hits("[1]").isEmpty())
    }

    @Test fun numbersOfTracksGoWhereTheFormatHasThem() {
        val edit = mapOf("TITLE" to "x", "TRACKNUMBER" to "3", "TOTALTRACKS" to "12")
        assertEquals(mapOf("TITLE" to "x", "TRACKNUMBER" to "3", "TRACKTOTAL" to "12"), TagEdit.counted(edit, emptyMap(), "FLAC"))
        assertEquals(mapOf("TITLE" to "x", "TRACKNUMBER" to "3/12"), TagEdit.counted(edit, emptyMap(), "mp3"))
        assertEquals(mapOf("TRACKNUMBER" to "4/9"), TagEdit.counted(mapOf("TRACKNUMBER" to "4"), mapOf("TRACKNUMBER" to "3/9"), "m4a"))
        assertEquals(mapOf("DISCNUMBER" to "1/2"), TagEdit.counted(mapOf("TOTALDISCS" to "2"), mapOf("DISCNUMBER" to "1"), "mp3"))
        assertEquals(mapOf("TRACKNUMBER" to ""), TagEdit.counted(mapOf("TRACKNUMBER" to ""), mapOf("TRACKNUMBER" to "3"), "mp3"))
    }

    // ---- converting, with files that are nothing but numbers -------------------------------------

    /** A song in memory. */
    private class Pcm(val samples: FloatArray, val rate: Int = 44100, val channels: Int = 2, bits: Int = 16, override val damage: Int = 0, override val streamInfo: ByteArray? = null, seconds: Double? = null) : PcmSource {
        override val info = SourceInfo("flac", "x", rate, channels, bits, 0, seconds ?: (samples.size / channels / rate.toDouble()), isLossless = true)
        override var outputRate = rate
        override var outputChannels = channels
        private var at = 0
        override fun configure(rate: Int, channels: Int) { outputRate = rate; outputChannels = channels }
        override fun read(target: FloatArray, samples: Int): Int { val n = minOf(samples, this.samples.size - at, 5000 * channels); this.samples.copyInto(target, 0, at, at + n); at += n; return n }
        override fun seek(seconds: Double) { at = Math.round(seconds * rate).toInt() * channels }
        override fun close() { }
    }

    private fun noise(seconds: Double, seed: Long = 1) = Random(seed).let { r -> FloatArray((seconds * 44100).toInt() * 2) { i -> (((sin(i / 2 * 0.05) * 0.4 + (r.nextDouble() - 0.5) * 0.1) * 32768).toInt() / 32768f) } }

    private inner class Scene(val music: Map<String, FloatArray>, override val sound: SoundPreset? = null, val spoil: Boolean = false) : ConvertScene {
        val written = HashMap<String, TagEdit>()
        var last: TagEdit? = null
        override fun open(t: Track) = Pcm(music.getValue(t.uri))
        override fun encoder(file: File, spec: EncodeSpec) = object : PcmSink {
            val out = file.outputStream().buffered()
            override fun write(samples: FloatArray, count: Int) { val b = ByteBuffer.allocate(count * 4); for (i in 0 until count) b.putFloat(samples[i]); out.write(b.array()) }
            override fun finish() { if (spoil) out.write(ByteArray(8)); out.flush() }
            override fun close() = out.close()
        }
        override fun reader(file: File) = ByteBuffer.wrap(file.readBytes()).let { b -> Pcm(FloatArray(b.remaining() / 4) { b.getFloat() }) }
        override fun cover(t: Track) = byteArrayOf(1, 2)
        override fun lyrics(t: Track) = "la"
        override fun tags(t: Track): Map<String, String> = TagFields.of(t)
        override fun write(file: File, edit: TagEdit) { last = edit }
        override fun impulse(file: String, rate: Int): Array<FloatArray>? = null
    }

    private class Folder(val root: File) : Shelf {
        override fun has(path: String) = File(root, path).exists()
        override fun put(path: String, file: File, replace: Boolean): String { val to = File(root, path); if (to.exists() && !replace) throw IOException("taken"); to.parentFile!!.mkdirs(); file.copyTo(to, replace); return to.path }
    }

    @Test fun convertsPartsAndPutsThemTogetherAgain() {
        val whole = noise(6.0)
        val scene = Scene(mapOf("/m/a.flac" to whole))
        val desk = folder.newFolder("desk")
        val shelf = Folder(folder.newFolder("out"))
        val converter = Converter(scene, desk, shelf)
        fun part(no: Int, from: Long, to: Long?) = Track(uri = "/m/a.flac", title = "Part $no", album = "Whole", trackNo = no, cueStartMs = from, cueEndMs = to, trackGain = -3.0)
        val parts = listOf(part(1, 0, 2000), part(2, 2000, 4000), part(3, 4000, null))
        val preset = ConvertPreset("x", pattern = "%album%/%tracknumber% %title%")
        val plan = Converter.plan(parts, preset, shelf::has)
        assertEquals(listOf("Whole/01 Part 1.flac", "Whole/02 Part 2.flac", "Whole/03 Part 3.flac"), plan.map { it.to })
        for (p in plan) assertTrue(converter.one(p, preset).exact)
        assertEquals("la", scene.last!!.fields["LYRICS"])
        assertEquals("-3.00 dB", scene.last!!.fields["REPLAYGAIN_TRACK_GAIN"])
        assertArrayEquals(whole.copyOfRange(2 * 88200, 4 * 88200), scene.reader(File(shelf.root, plan[1].to)).samples, 0f)
        assertTrue(Converter.plan(parts, preset, shelf::has).all { it.problem != null })
        assertEquals("Whole/01 Part 1 (2).flac", Converter.plan(parts, preset.copy(exists = WhenExists.Number), shelf::has)[0].to)
        assertNotNull(Converter.plan(parts, preset.copy(exists = WhenExists.Replace), { false }, { it.endsWith("Part 1.flac") })[0].problem)

        val merge = preset.copy(merge = true)
        val joined = Converter.plan(parts, merge, shelf::has).single()
        assertEquals("Whole.flac", joined.to)
        assertTrue(converter.merge(joined.to, parts, merge).exact)
        assertArrayEquals(whole, scene.reader(File(shelf.root, "Whole.flac")).samples, 0f)
        assertEquals(mapOf("ALBUM" to "Whole", "TITLE" to "Whole"), scene.last!!.fields)
        assertEquals(listOf(0.0, 2.0, 4.0), CueSheet.parse(TextFile.decode(File(shelf.root, "Whole.cue").readBytes())).tracks.map { it.start })
        assertEquals(0, desk.list()!!.size)
    }

    @Test fun nothingWrongOrHalfFinishedIsLeftBehind() {
        val desk = folder.newFolder("desk")
        val shelf = Folder(folder.newFolder("out"))
        val song = Track(uri = "a", title = "A")
        val item = ConvertItem(song, "A.flac")
        assertThrows(IOException::class.java) { Converter(Scene(mapOf("a" to noise(1.0)), spoil = true), desk, shelf).one(item, ConvertPreset("x")) }
        var asked = 0
        assertThrows(Converter.Stopped::class.java) { Converter(Scene(mapOf("a" to noise(3.0))), desk, shelf).one(item, ConvertPreset("x"), goOn = { ++asked < 5 }) }
        assertEquals(0, desk.list()!!.size + shelf.root.list()!!.size)
        // Effects and loudness change the music, and say so.
        val quiet = SoundPreset("q", eqOn = true, eqPreamp = -12.0)
        assertFalse(Converter(Scene(mapOf("a" to noise(1.0)), quiet), desk, shelf).one(item, ConvertPreset("x", effects = true)).exact)
        assertFalse(Converter(Scene(mapOf("a" to noise(1.0))), desk, shelf).one(ConvertItem(song.copy(trackGain = -6.0), "B.flac"), ConvertPreset("x", gain = ReplayGainMode.Track)).exact)
    }

    @Test fun damageAndDifferencesAreFound() {
        val music = noise(4.0)
        val raw = ByteArray(music.size * 2).also { b -> music.forEachIndexed { i, v -> val n = (v * 32768).toInt(); b[i * 2] = n.toByte(); b[i * 2 + 1] = (n shr 8).toByte() } }
        val about = ByteArray(18) + MessageDigest.getInstance("MD5").digest(raw)
        assertEquals(CheckResult(CheckVerdict.Good, t("与文件内的 MD5 一致", "Matches the MD5 in the file"), true), FileCheck.run({ Pcm(music, streamInfo = about) }))
        assertEquals(CheckVerdict.Damaged, FileCheck.run({ Pcm(music, streamInfo = about.clone().also { it[20]++ }) })!!.verdict)
        assertEquals(CheckVerdict.Damaged, FileCheck.run({ Pcm(music, damage = 1) })!!.verdict)
        assertEquals(CheckVerdict.Short, FileCheck.run({ Pcm(music, seconds = 9.0) })!!.verdict)
        assertEquals(CheckVerdict.Unreadable, FileCheck.run({ throw DecoderException("x") })!!.verdict)
        assertTrue(FileCheck.run({ Pcm(music) }).let { it!!.verdict == CheckVerdict.Good && !it.proven })
        assertNull(FileCheck.run({ Pcm(music) }, goOn = { false }))

        assertTrue(BitCompare.run({ Pcm(music) }, { Pcm(music) })!!.same)
        val changed = music.clone().also { it[88200] += 1 / 32768f }
        val one = BitCompare.run({ Pcm(music) }, { Pcm(changed) })!!
        assertEquals(listOf(1L, 1.0, 0), listOf(one.different, one.firstAt, one.offset))
        val late = FloatArray(200) + music
        val r = BitCompare.run({ Pcm(music) }, { Pcm(late) })!!
        assertTrue(r.offset == 100 && r.sameMusic && !r.same)
        assertEquals(-100, BitCompare.run({ Pcm(late) }, { Pcm(music) })!!.offset)
        assertNotNull(BitCompare.run({ Pcm(music) }, { Pcm(music, 48000) })!!.problem)
    }

    @Test fun interruptedTagWritesRestoreOriginalAndNeverClobberLaterEdits() {
        val target = folder.newFile("music").apply { writeText("original song") }
        val copy = folder.newFolder().resolve("copy")
        val journal = TagJournal(copy)
        journal.begin { target.inputStream() }
        copy.writeText("edited song")
        assertThrows(IOException::class.java) {
            journal.commit(target.path, { target.inputStream() }) { file ->
                if (file == copy) { target.writeText("edit"); throw IOException("interrupted") }
                file.copyTo(target, overwrite = true)
            }
        }
        assertEquals("original song", target.readText())
        journal.clean()
        assertFalse(copy.exists())
        journal.begin { target.inputStream() }
        copy.writeText("second version")
        assertThrows(IOException::class.java) { journal.commit(target.path, { target.inputStream() }) { target.writeText(""); throw IOException("offline") } }
        journal.clean()
        assertTrue(copy.exists())
        target.writeText("another editor")
        journal.recover({ target.inputStream() }) { fail("unsafe recovery") }
        assertEquals("another editor", target.readText())
    }

    @Test fun copyPreviewUndoAndCueCollisions() {
        val shelf = FolderShelf(folder.newFolder("destination"))
        val source = folder.newFile("source.mp3").apply { writeText("song") }
        val song = Track(uri = source.path, title = "One", album = "Album")
        val plan = FileMover.copyPlan(listOf(song, song.copy(uri = "other.mp3")), "%title%", shelf)
        assertEquals(listOf(false, true), plan.map { it.problem != null })
        val uri = shelf.put(plan.first().to, source, false)
        assertThrows(IOException::class.java) { shelf.put(plan.first().to, source, true) }
        assertThrows(IOException::class.java) { shelf.put("../escaped", source, false) }
        val receipt = CopyReceipt(shelf, plan.first().to, uri, source.inputStream().checksum())
        File(uri).writeText("edit")
        assertThrows(IOException::class.java) { receipt.undo() }
        assertEquals("edit", File(uri).readText())
        File(uri).writeText("song")
        receipt.undo()
        assertFalse(File(uri).exists())
        assertTrue(source.exists())
        val preset = ConvertPreset("merge", merge = true, exists = WhenExists.Replace)
        assertNotNull(Converter.plan(listOf(song), preset, { it == "Album.cue" }).single().problem)
        assertEquals("Album (2).flac", Converter.plan(listOf(song), preset.copy(exists = WhenExists.Number), { it == "Album.cue" }).single().to)
    }

    @Test fun cuePartsDoNotPlayOrCompareOutsideTheirBounds() {
        val whole = noise(3.0)
        val part = { Passage(Pcm(whole), 1000, 2000) }
        val result = BitCompare.run(part, { Pcm(whole.copyOfRange(88200, 176400)) })!!
        assertTrue(result.same)
        assertEquals(44100L, result.framesA)
        assertFalse(BitCompare.run(part, { Passage(Pcm(whole), 0, 1000) })!!.same)
        assertFalse(BitCompare.run({ Pcm(whole, damage = 1) }, { Pcm(whole) })!!.same)
    }
}
