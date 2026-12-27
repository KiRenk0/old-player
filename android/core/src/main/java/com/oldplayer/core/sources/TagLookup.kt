package com.oldplayer.core.sources

import com.oldplayer.core.library.*
import com.oldplayer.core.t
import okhttp3.FormBody
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.util.TreeMap
import java.util.concurrent.TimeUnit
import kotlin.math.abs

/** A release that may be the one. */
data class ReleaseHit(val id: String, val title: String, val artist: String, val date: String, val country: String, val format: String, val tracks: Int, val score: Int)
data class ReleaseTrack(val disc: Int, val no: Int, val title: String, val artist: String, val lengthMs: Long, val recordingId: String, val trackId: String)
data class ReleaseInfo(val id: String, val groupId: String, val title: String, val artist: String, val artistId: String, val date: String, val country: String, val label: String, val catalogNumber: String,
    val barcode: String, val genre: String, val tracks: List<ReleaseTrack>)
/** What a fingerprint is known as. */
data class SoundHit(val id: String, val score: Double, val recordingId: String, val title: String, val artist: String, val releaseIds: List<String>)

/**
 * Looks tags up at MusicBrainz, and songs by their sound at AcoustID. Both are asked only after the user has switched this on:
 * MusicBrainz gets the artist, album and title, AcoustID a fingerprint and the length. The same as TagLookup.cs;
 * shared/testdata/tools.json checks how the answers are read. The functions that ask block.
 */
object TagLookup {
    fun search(artist: String, album: String, tracks: Int) = hits(OnlineCovers.askMusicBrainz("release/", "query" to queryFor(artist, album, tracks), "limit" to "15"))
    fun searchSong(artist: String, title: String) = songHits(OnlineCovers.askMusicBrainz("recording/", "query" to songQueryFor(artist, title), "limit" to "15"))
    fun release(id: String) = readRelease(OnlineCovers.askMusicBrainz("release/$id", "inc" to "recordings artist-credits labels release-groups genres"))
    fun cover(releaseId: String): ByteArray? = OnlineCovers.front("release/$releaseId/front-500")

    private val http by lazy { OkHttpClient.Builder().callTimeout(20, TimeUnit.SECONDS).build() }

    /** [key] is the user's own application key from acoustid.org. */
    fun bySound(key: String, fingerprint: String, seconds: Int): List<SoundHit> {
        val form = FormBody.Builder().add("client", key).add("format", "json").add("duration", "$seconds").add("fingerprint", fingerprint).add("meta", "recordings releaseids compress").build()
        return http.newCall(Request.Builder().url("https://api.acoustid.org/v2/lookup").post(form).build()).execute().use { readSound(it.body.string()) }
    }

    fun queryFor(artist: String, album: String, tracks: Int): String {
        val parts = listOfNotNull(album.trim().takeIf { it.isNotEmpty() }?.let { "release:\"${OnlineCovers.escape(it)}\"" }, artist.trim().takeIf { it.isNotEmpty() }?.let { "artist:\"${OnlineCovers.escape(it)}\"" }).joinToString(" AND ")
        // Only moves the right edition up; a wrong number must not hide the album.
        return parts + if (tracks > 0 && parts.isNotEmpty()) " OR ($parts AND tracks:$tracks)" else ""
    }
    fun songQueryFor(artist: String, title: String) = "recording:\"${OnlineCovers.escape(title.trim())}\"" + if (artist.isNotBlank()) " AND artist:\"${OnlineCovers.escape(artist.trim())}\"" else ""

    // ---- reading the answers -------------------------------------------------------------------

    private fun JSONObject?.text(name: String) = this?.opt(name) as? String ?: ""
    private fun JSONObject?.number(name: String) = (this?.opt(name) as? Number)?.toInt() ?: 0
    private fun JSONObject?.inner(name: String) = this?.optJSONObject(name)
    private fun JSONObject?.list(name: String): List<JSONObject> = this?.optJSONArray(name).orEmpty()
    private fun JSONArray?.orEmpty(): List<JSONObject> = if (this == null) emptyList() else (0 until length()).mapNotNull { optJSONObject(it) }
    private fun parse(json: String) = try { JSONObject(json) } catch (_: JSONException) { null }

    /** "Queen feat. David Bowie": names and what stands between them. */
    private fun credit(o: JSONObject?) = o.list("artist-credit").joinToString("") { c -> c.text("name").ifEmpty { c.inner("artist").text("name") } + c.text("joinphrase") }

    private fun hit(r: JSONObject, score: Int) = ReleaseHit(r.text("id"), r.text("title"), credit(r), r.text("date"), r.text("country"), r.list("media").map { it.text("format") }.filter { it.isNotEmpty() }.joinToString(" + "),
        r.number("track-count").takeIf { it > 0 } ?: r.list("media").sumOf { it.number("track-count") }, score)

    fun hits(json: String): List<ReleaseHit> = parse(json).list("releases").filter { it.text("id").isNotEmpty() }.map { hit(it, it.number("score")) }

    /** The releases a song is on, each once, in the order they came. */
    fun songHits(json: String): List<ReleaseHit> = parse(json).list("recordings").flatMap { s ->
        s.list("releases").filter { it.text("id").isNotEmpty() }.map { r -> hit(r, s.number("score")).let { if (it.artist.isEmpty()) it.copy(artist = credit(s)) else it } }
    }.distinctBy { it.id }

    fun readRelease(json: String): ReleaseInfo? {
        val r = parse(json) ?: return null
        val id = r.text("id").ifEmpty { return null }
        val tracks = r.list("media").flatMapIndexed { i, m ->
            m.list("tracks").map { x ->
                val song = x.inner("recording")
                ReleaseTrack(m.number("position").takeIf { it > 0 } ?: (i + 1), x.number("position"), x.text("title").ifEmpty { song.text("title") }, credit(x).ifEmpty { credit(song).ifEmpty { credit(r) } },
                    (x.number("length").takeIf { it > 0 } ?: song.number("length")).toLong(), song.text("id"), x.text("id"))
            }
        }
        val label = r.list("label-info").firstOrNull()
        val group = r.inner("release-group")
        fun genre(o: JSONObject?) = o.list("genres").sortedByDescending { it.number("count") }.firstOrNull().text("name")
        return ReleaseInfo(id, group.text("id"), r.text("title"), credit(r), r.list("artist-credit").firstOrNull().inner("artist").text("id"), r.text("date"), r.text("country"), label.inner("label").text("name"),
            label.text("catalog-number"), r.text("barcode"), TitleFormat.caps(genre(r).ifEmpty { genre(group) }, true), tracks)
    }

    /** Throws an IOException with what AcoustID did not like, such as a wrong key. */
    fun readSound(json: String): List<SoundHit> {
        val root = parse(json)
        if (root.text("status") != "ok") throw IOException(root.inner("error").text("message").let { if (it.isEmpty()) t("AcoustID 的回复无法识别", "The answer from AcoustID makes no sense") else "AcoustID: $it" })
        return root.list("results").flatMap { r ->
            r.list("recordings").filter { it.text("title").isNotEmpty() }.map { s ->
                SoundHit(r.text("id"), (r.opt("score") as? Number)?.toDouble() ?: 0.0, s.text("id"), s.text("title"), s.list("artists").joinToString("") { it.text("name") + it.text("joinphrase") }, s.list("releases").map { it.text("id") }.filter { it.isNotEmpty() })
            }
        }.sortedByDescending { it.score }
    }

    // ---- which song is which -------------------------------------------------------------------

    /** For each song the place of its track in the release, or -1. No track is given twice. */
    fun match(songs: List<Track>, release: ReleaseInfo): IntArray {
        val pairs = songs.indices.flatMap { s -> release.tracks.indices.map { x -> Triple(likeness(songs[s], release.tracks[x]), s, x) } }.filter { it.first >= 0.4 }
        val result = IntArray(songs.size) { -1 }
        val used = HashSet<Int>()
        for ((_, s, x) in pairs.sortedByDescending { it.first }) if (result[s] < 0 && used.add(x)) result[s] = x
        return result
    }

    /** From 0 to 1: half for the title, the rest for length and number. */
    internal fun likeness(song: Track, track: ReleaseTrack): Double {
        val title = similar(song.title.ifEmpty { TitleFields.bare(TitleFields.nameOf(Track.plain(song.uri))) }, track.title)
        val length = if (song.durationMs <= 0 || track.lengthMs <= 0) 0.5 else maxOf(0.0, 1 - abs(song.durationMs - track.lengthMs) / 15000.0)
        val number = if (song.trackNo != track.no) 0.0 else if (song.discNo == 0 || song.discNo == track.disc) 1.0 else 0.5
        return Math.rint((0.5 * title + 0.3 * length + 0.2 * number) * 1e6) / 1e6
    }

    /** How alike two titles are, whatever their case and punctuation. */
    internal fun similar(a: String, b: String): Double {
        fun plain(s: String) = s.lowercase().codePoints().filter { Character.isLetterOrDigit(it) }.limit(200).toArray()
        val x = plain(a)
        val y = plain(b)
        if (x.isEmpty() || y.isEmpty()) return 0.0
        val row = IntArray(y.size + 1) { it }
        for (i in 1..x.size) {
            var corner = row[0]
            row[0] = i
            for (j in 1..y.size) {
                val above = row[j]
                row[j] = minOf(minOf(above, row[j - 1]) + 1, corner + if (x[i - 1] == y[j - 1]) 0 else 1)
                corner = above
            }
        }
        return 1 - row[y.size] / maxOf(x.size, y.size).toDouble()
    }

    /** The tags a song gets as this track. Only what the release knows is in it. */
    fun tagsOf(r: ReleaseInfo, x: ReleaseTrack): TreeMap<String, String> {
        val tags = TreeMap<String, String>()
        fun put(name: String, value: String) { if (value.isNotEmpty()) tags[name] = value }
        put(TagFields.TITLE, x.title); put(TagFields.ARTIST, x.artist); put(TagFields.ALBUM, r.title); put(TagFields.ALBUM_ARTIST, r.artist); put(TagFields.DATE, r.date); put(TagFields.GENRE, r.genre)
        put(TagFields.TRACK, if (x.no > 0) "${x.no}" else ""); put("TOTALTRACKS", "${r.tracks.count { it.disc == x.disc }}"); put(TagFields.DISC, "${x.disc}"); put("TOTALDISCS", "${r.tracks.maxOf { it.disc }}")
        put("LABEL", r.label); put("CATALOGNUMBER", r.catalogNumber); put("BARCODE", r.barcode)
        put("MUSICBRAINZ_ALBUMID", r.id); put("MUSICBRAINZ_ALBUMARTISTID", r.artistId); put("MUSICBRAINZ_RELEASEGROUPID", r.groupId); put("MUSICBRAINZ_TRACKID", x.recordingId); put("MUSICBRAINZ_RELEASETRACKID", x.trackId)
        return tags
    }
}
