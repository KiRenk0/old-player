package com.oldplayer.core

import com.oldplayer.core.library.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

/** Checks shared/testdata/views.json, which the C# tests write and check too. Its songs are those of query.json. */
class ViewsTest {
    private val data = JSONObject(File("../../shared/testdata/views.json").readText())
    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }
    private fun JSONArray.strings() = (0 until length()).map { getString(it) }
    private fun JSONArray.ids() = (0 until length()).map { getLong(it) }
    private fun JSONObject.fields() = keys().asSequence().toList()

    private val songs = JSONObject(File("../../shared/testdata/query.json").readText()).getJSONArray("tracks").objects().map { o ->
        Track(o.getLong("id"), o.getString("uri"), o.getString("title"), o.getString("artist"), o.getString("album"), o.getString("albumArtist"), o.getString("genre"), o.getString("composer"),
            o.getInt("year"), durationMs = o.getLong("durationMs"), codec = o.getString("codec"))
    }
    private val rules = LibraryRules(data.getJSONArray("separators").strings(), data.getJSONArray("exceptions").strings(), true, data.getJSONArray("excluded").strings(), data.getInt("shortestSeconds"))

    @Test fun artistsAreSplit() {
        for (case in data.getJSONArray("split").objects()) assertEquals(case.getString("text"), case.getJSONArray("parts").strings(), rules.split(case.getString("text")))
    }

    @Test fun someSongsAreHidden() = assertEquals(data.getJSONArray("shown").ids(), songs.filter { rules.shows(it) }.map { it.id })

    @Test fun groups() {
        for ((name, by) in listOf("plain" to LibraryRules.NONE, "ruled" to rules)) for (facet in Facet.entries) {
            val wanted = data.getJSONObject(name).getJSONObject(facet.name)
            assertEquals("$name $facet", wanted.fields().associateWith { wanted.getJSONArray(it).ids() }, LibraryViews.group(songs, facet, by).associate { g -> g.key to g.tracks.map { it.id } })
        }
        assertEquals("", LibraryViews.group(songs, Facet.Album, rules).last().key)
    }

    @Test fun narrowing() {
        for (case in data.getJSONArray("narrow").objects()) {
            val chosen = case.getJSONObject("chosen").let { c -> c.fields().associate { Facet.valueOf(it) to c.getJSONArray(it).strings() } }
            assertEquals("$chosen", case.getJSONArray("ids").ids(), LibraryViews.narrow(songs, chosen, rules).map { it.id })
        }
    }

    @Test fun folders() {
        fun check(wanted: JSONObject, got: FolderNode) {
            assertEquals(wanted.getString("name"), got.name)
            assertEquals(wanted.getString("path"), got.path)
            assertEquals(got.path, wanted.getJSONArray("ids").ids(), got.tracks.map { it.id })
            val below = wanted.getJSONArray("folders").objects()
            assertEquals(got.path, below.size, got.folders.size)
            below.zip(got.folders.sortedBy { it.name }).forEach { (w, g) -> check(w, g) }
        }
        check(data.getJSONObject("folders"), FolderNode.tree(songs))
        assertEquals(songs.map { it.id }.toSet(), FolderNode.tree(songs).allTracks.map { it.id }.toSet())
    }
}
