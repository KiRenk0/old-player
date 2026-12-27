package com.oldplayer.app

import com.oldplayer.app.ui.*
import com.oldplayer.core.AutoBrowser
import com.oldplayer.core.library.*
import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.shadows.ShadowLooper

/** The views, filters, groups, folders of playlists and queues, as the pages of the app show them. One test, because [Ui] lives as long as the process. */
@RunWith(RobolectricTestRunner::class)
class ShelfTest {
    private lateinit var ui: Ui

    private fun until(what: String, ok: () -> Boolean) {
        val end = System.currentTimeMillis() + 10_000
        while (!ok()) {
            ShadowLooper.idleMainLooper()
            androidx.compose.runtime.snapshots.Snapshot.sendApplyNotifications()
            check(System.currentTimeMillis() < end) { "$what: ${ui.page.section} ${ui.page.group?.title} ${ui.page.groups?.map { it.title }} ${ui.page.songs.map { it.title }} ${ui.page.problem}" }
            Thread.sleep(5)
        }
    }
    private fun groups(vararg names: String) = until("groups ${names.toList()}") { ui.page.groups?.map { it.title } == names.toList() }
    private fun songs(vararg names: String) = until("songs ${names.toList()}") { ui.page.groups == null && ui.page.songs.map { it.title } == names.toList() }
    private fun tap(name: String) = ui.open(ui.page.groups!!.first { it.title == name })
    private fun act(name: String) { val m = ui.menu!!; ui.menu = null; m.actions.first { it.text.startsWith(name) }.run() }
    private fun menu(open: () -> Unit) { ui.menu = null; open(); until("menu") { ui.menu != null } }
    private fun answer(text: String) { val w = ui.windows.last() as Window.Name; assertNull(w.check?.invoke(text)); w.done(text); ui.back() }

    @Test fun library() {
        ui = Ui.of(RuntimeEnvironment.getApplication())
        ui.speak("en")
        runBlocking { ui.music.ensureRestored() }
        fun song(path: String, title: String, artist: String, genre: String, year: Int, sec: Int = 200, composer: String = "") = Track(uri = "/m/$path", title = title, artist = artist, album = "Album $year", genre = genre, year = year, durationMs = sec * 1000L, composer = composer, trackNo = 1, codec = "FLAC")
        ui.music.db.upsert(listOf(song("Rock/Old/a.flac", "Alpha", "Ann & Bob", "Rock", 1991, composer = "Cy"), song("Rock/New/b.flac", "Beta", "Bob", "Rock", 2004), song("Jazz/c.flac", "Gamma", "Cleo", "Jazz", 2009), song("Jazz/d.flac", "Delta", "Ann", "Jazz", 0, sec = 20)))
        runBlocking { ui.music.reload() }
        until("ready") { ui.ready && ui.tracks.size == 4 }

        // Views.
        ui.go(Section.Decades); groups("1990s", "2000s", "Unknown year")
        ui.go(Section.Composers); groups("Cy", "Unknown composer")
        ui.go(Section.Folders); groups("All Songs", "Jazz", "Rock")
        tap("Rock"); groups("All Songs", "New", "Old")
        tap("New"); songs("Beta")
        ui.up(); groups("All Songs", "New", "Old")
        tap("All Songs"); songs("Beta", "Alpha")
        ui.up(); ui.up(); groups("All Songs", "Jazz", "Rock")

        // Search.
        ui.go(Section.Songs); songs("Alpha", "Beta", "Delta", "Gamma")
        ui.search = "bob"; songs("Alpha", "Beta")
        ui.search = "genre IS rock SORT BY %date%"; songs("Alpha", "Beta")
        ui.search = "genre IS rock SORT DESCENDING BY %date%"; songs("Beta", "Alpha")
        ui.search = "genre IS rock AND"; until("problem") { ui.page.problem.isNotEmpty() && ui.page.songs.isEmpty() }
        ui.search = ""; songs("Alpha", "Beta", "Delta", "Gamma")

        // Filter: each column lists what the one before leaves; a choice that is not there does not count.
        ui.shelf.openFilters(true); until("filter") { ui.page.filters?.size == 3 }
        fun value(column: Int, title: String, more: Boolean = false) { val c = ui.page.filters!![column]; ui.shelf.choose(c, c.values.first { it.title == title }, more) }
        value(0, "Jazz"); songs("Delta", "Gamma")
        assertEquals(listOf("All (2)", "Ann", "Cleo"), ui.page.filters!![1].values.map { it.title })
        value(1, "Cleo"); songs("Gamma")
        value(0, "Rock"); songs("Alpha", "Beta")
        value(0, "Jazz", more = true); songs("Gamma")
        value(0, "All (2)"); songs("Gamma")
        value(1, "Cleo"); songs("Alpha", "Beta", "Delta", "Gamma") // a second tap lets go
        ui.shelf.openFilters(false); until("closed") { ui.page.filters == null }

        // Groups bring songs together, and the headings stand at the first of each.
        menu { ui.shelf.groupingMenu() }; act("Genre"); until("grouped") { ui.page.heads == mapOf(0 to "Rock", 2 to "Jazz") }; songs("Alpha", "Beta", "Delta", "Gamma")
        menu { ui.shelf.groupingMenu() }; act("Custom"); assertNotNull((ui.windows.last() as Window.Name).check!!("%artist%[")); answer("\$left(%title%,0)")
        until("no text") { ui.page.heads == mapOf(0 to "(none)") }
        menu { ui.shelf.groupingMenu() }; act("None"); until("plain") { ui.page.heads.isEmpty() }
        menu { ui.shelf.lineMenu() }; act("Year and genre")
        assertEquals("1991 · Rock", ui.shelf.lineOf(ui.page.songs[0]))
        menu { ui.shelf.lineMenu() }; act("Artist and album"); assertNull(ui.shelf.lineOf(ui.page.songs[0]))

        // Rules hide and split, in the car as well.
        ui.shelf.use(LibraryRules(listOf("&"), shortestSeconds = 60, excludedFolders = listOf("/m/Rock/New")))
        until("hidden") { ui.tracks.map { it.title }.toSet() == setOf("Alpha", "Gamma") }
        ui.go(Section.Artists); groups("Ann", "Bob", "Cleo")
        assertEquals(listOf("Ann", "Bob", "Cleo"), AutoBrowser.children(ui.music.db, AutoBrowser.ARTISTS_ID, rules = ui.settings.rules).map { it.title })
        assertEquals(1, AutoBrowser.children(ui.music.db, AutoBrowser.children(ui.music.db, AutoBrowser.ARTISTS_ID, rules = ui.settings.rules)[1].id, rules = ui.settings.rules).size)
        ui.shelf.use(LibraryRules.NONE); groups("Ann", "Ann & Bob", "Bob", "Cleo")

        // Folders of playlists and tabs.
        val byTitle = ui.music.db.allTracks().associateBy { it.title }
        val one = ui.music.db.createPlaylist("One"); ui.music.db.addToPlaylist(one, listOf(byTitle["Alpha"]!!.id))
        val two = ui.music.db.createPlaylist("Two"); ui.music.db.addToPlaylist(two, listOf(byTitle["Beta"]!!.id))
        runBlocking { ui.music.reload() }
        ui.go(Section.Playlists); groups("One", "Two")
        menu { ui.shelf.moveMenu(ui.page.groups!![1]) }; act("New folder"); answer("Box"); groups("Box", "One")
        tap("Box"); groups("Two"); tap("Two"); songs("Beta")
        assertEquals(emptyList<String>(), ui.page.tabs.map { it.title })
        ui.shelf.showTabs(true); until("tabs") { ui.page.tabs.map { it.title } == listOf("One", "Two") }
        ui.up(); groups("Two"); ui.up(); groups("Box", "One")
        menu { ui.groupMenu(ui.page.groups!![0]) }; act("Delete folder"); groups("One", "Two")

        // Queues: what is replaced is kept under a name.
        ui.player.restore(listOf(byTitle["Alpha"]!!, byTitle["Beta"]!!), 1, 30.0)
        until("queue") { ui.queue.size == 2 }
        menu { ui.shelf.queues() }; act("New empty queue"); answer("Second"); until("empty") { ui.queue.isEmpty() }
        ui.player.restore(listOf(byTitle["Gamma"]!!), 0); until("one") { ui.queue.size == 1 }
        menu { ui.shelf.queues() }; assertEquals("Second", ui.menu!!.actions.first { it.on }.text)
        act("Earlier queue"); until("back") { ui.queue.map { it.track.title } == listOf("Alpha", "Beta") }
        assertEquals("Beta" to 30.0, ui.player.current.value!!.track.title to ui.player.position)
        assertEquals(listOf(byTitle["Gamma"]!!.id), ui.music.db.savedQueues().first { it.name == "Second" }.trackIds)
        menu { ui.shelf.queues() }; act("Delete a queue"); act("Second"); until("deleted") { ui.music.db.savedQueues().map { it.name } == listOf("Earlier queue") }

        assertTrue(SongFacts.of(byTitle["Alpha"]!!).flatMap { it.facts }.contains("Path" to "/m/Rock/Old/a.flac"))
    }
}
