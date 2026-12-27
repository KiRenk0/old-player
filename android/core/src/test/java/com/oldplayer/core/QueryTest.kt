package com.oldplayer.core

import com.oldplayer.core.library.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.time.ZoneOffset

/** Checks shared/testdata/query.json, which the C# tests write and check too. */
class QueryTest {
    private val data = JSONObject(File("../../shared/testdata/query.json").readText())
    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }
    private fun JSONObject.strings() = keys().asSequence().associateWith { getString(it) }
    private fun JSONArray.all() = (0 until length()).map { get(it) }
    private fun JSONObject.longOrNull(name: String) = if (isNull(name)) null else getLong(name)
    private fun JSONObject.doubleOrNull(name: String) = if (isNull(name)) null else getDouble(name)

    private val scene = FormatScene(ZoneOffset.ofTotalSeconds(data.getInt("zoneMinutes") * 60), data.getJSONObject("extra").strings())
    internal val songs = data.getJSONArray("tracks").objects().map { o ->
        Track(o.getLong("id"), o.getString("uri"), o.getString("title"), o.getString("artist"), o.getString("album"), o.getString("albumArtist"), o.getString("genre"), o.getString("composer"),
            o.getInt("year"), o.getInt("trackNo"), o.getInt("discNo"), o.getLong("durationMs"), o.getString("codec"), o.getInt("sampleRate"), o.getInt("bitDepth"), o.getInt("channels"), o.getInt("bitRate"),
            size = o.getLong("size"), addedAt = o.getLong("addedAt"), modifiedAt = o.getLong("modifiedAt"), playCount = o.getInt("playCount"), skipCount = o.getInt("skipCount"),
            firstPlayedAt = o.longOrNull("firstPlayedAt"), lastPlayedAt = o.longOrNull("lastPlayedAt"), rating = o.getInt("rating"),
            trackGain = o.doubleOrNull("trackGain"), albumGain = o.doubleOrNull("albumGain"), trackPeak = o.doubleOrNull("trackPeak"), tags = TagSet.stored(o.getJSONObject("tags").strings()))
    }

    @Test fun patterns() {
        for (case in data.getJSONArray("formats").objects()) {
            val pattern = case.getString("pattern")
            val f = TitleFormat.parseOrNull(pattern)
            assertEquals(pattern, case.getBoolean("error"), f == null)
            if (f == null) continue
            assertEquals(pattern, case.getJSONArray("results").all(), songs.map { f.apply(it, scene) })
            assertEquals(pattern, case.getJSONArray("found").all(), songs.map { f.find(it, scene) != null })
        }
    }

    @Test fun searches() {
        val names = TrackQuery.namesIn(songs)
        for (case in data.getJSONArray("searches").objects()) {
            val text = case.getString("text")
            val q = TrackQuery.parse(text, names, scene)
            assertEquals(text, case.getString("kind"), if (q.query != null) "query" else if (q.error != null) "error" else "plain")
            assertEquals(text, case.getJSONArray("ids").let { a -> (0 until a.length()).map { a.getLong(it) } }, q.query?.apply(songs, data.getLong("now")).orEmpty().map { it.id })
        }
    }

    @Test fun tags() {
        val case = data.getJSONObject("tags")
        val raw = case.getJSONArray("raw").let { a -> (0 until a.length()).map { a.getJSONArray(it).let { r -> r.getString(0) to r.getString(1) } } }
        assertEquals(case.getJSONObject("kept").strings(), TagSet.from(raw).items.associate { it.key to it.value })
    }

    @Test fun smartListsCombineRulesWithASearch() {
        val spec = SmartSpec(true, listOf(SmartRule("rating", ">=", "3")), query = "NOT artist IS queen SORT BY %year%")
        assertEquals(listOf(4L, 2L), SmartPlaylistEngine.evaluate(songs, spec).map { it.id })
        assertEquals(spec, SmartSpec.parse(spec.toJson()))
        assertEquals("", SmartSpec.parse("""{"matchAll":true,"rules":[]}""").query)
        assertEquals(emptyList<Track>(), SmartPlaylistEngine.evaluate(songs, SmartSpec(true, emptyList(), query = "artist IS"))) // unfinished: nothing, not everything
        assertEquals(listOf(1L), SmartPlaylistEngine.evaluate(songs, SmartSpec(true, emptyList(), query = "epic")).map { it.id })
    }

    @Test fun renamingTakesBothKindsOfPattern() {
        assertEquals("11 - Queen.flac", TagWriter.plan(songs.take(1), "{track} - {artist}")[0].name)
        assertEquals("Queen - 1975-11-21 - \$5.flac", TagWriter.plan(songs.take(1), "%artist% - [%date% - ]'\$5'")[0].name)
        assertEquals("a_b.flac", TagWriter.plan(songs.take(1), "\$left(a/b,9)")[0].name)
    }
}
