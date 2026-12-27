package com.oldplayer.app

import com.oldplayer.app.ui.*
import com.oldplayer.core.library.*
import kotlinx.coroutines.flow.update
import org.junit.*

/** Pictures of the further views, filters, groups, tabs, queues and the pages that belong to them. */
abstract class LibraryPictures(private val tag: String) : SkinShots() {
    protected fun look(name: String, skin: Skin, act: () -> Unit = {}) = shot("lib-$tag-$name", skin) { rule.runOnUiThread { act() } }
    protected fun page(name: String, skin: Skin, w: () -> Window) = look(name, skin) { ui.windows.add(w()) }
    protected fun library(name: String, skin: Skin, act: () -> Unit) = shot("lib-$tag-$name", skin) { tap(com.oldplayer.core.t("媒体库", "Library")); settle(); rule.runOnUiThread { act() } }

    protected fun lists() {
        val db = ui.music.db
        val all = db.allTracks()
        if (db.playlists().isEmpty()) {
            val folder = db.createPlaylistFolder(com.oldplayer.core.t("旅行", "Travel"))
            for ((i, n) in listOf("清晨", "公路", "Late Night", "雨天").withIndex()) db.createPlaylist(n).let { id -> db.addToPlaylist(id, all.drop(i * 5).take(6).map { it.id }); if (i < 2) db.movePlaylist(id, false, folder) }
        }
        ui.music.changes.update { it + 1 }
    }
}

@org.robolectric.annotation.Config(qualifiers = "zh-w411dp-h891dp-xhdpi")
class LibraryPhoneShots : LibraryPictures("p") {
    @Test fun all() {
        lists()
        library("w11-folders", Skin.Wmp11) { ui.go(Section.Folders) }
        library("w12-artists", Skin.Wmp12) { ui.go(Section.AlbumArtists) }
        library("w9-more", Skin.Wmp9) { ui.shelf.moreViews() }
        library("w10-lists", Skin.Wmp10) { ui.go(Section.Playlists) }
        look("ip-more", Skin.Iphone) { }
        look("ip-folders", Skin.Iphone) { ui.go(Section.Folders) }
        shot("lib-p-ip-more", Skin.Iphone) { tap("更多") }
        ui.shelf.showTabs(true)
        fun openList() { ui.go(Section.Playlists); ui.open(ui.groups(Section.Playlists, ui.tracks)[1]) }
        library("w11-tabs", Skin.Wmp11) { openList() }
        look("ip-tabs", Skin.Iphone) { openList() }
        ui.shelf.showTabs(false)
        rule.runOnUiThread { ui.shelf.openFilters(true) }
        library("w12-filter", Skin.Wmp12) { ui.go(Section.Songs) }
        library("wa-filter", Skin.Winamp) { ui.go(Section.Songs); ui.page.filters?.let { ui.shelf.choose(it[0], it[0].values[1], false) } }
        look("ip-filter", Skin.Iphone) { ui.go(Section.Songs) }
        rule.runOnUiThread { ui.shelf.openFilters(false); ui.shelf.groupingMenu(); ui.menu!!.actions[1].run(); ui.menu = null }
        library("zu-groups", Skin.Zune) { ui.go(Section.Songs) }
        look("ip-groups", Skin.Iphone) { ui.go(Section.Songs) }
        rule.runOnUiThread { ui.shelf.groupingMenu(); ui.menu!!.actions[0].run(); ui.menu = null }
        look("ip-problem", Skin.Iphone) { ui.go(Section.Songs); ui.search = "genre IS" }
        library("w10-problem", Skin.Wmp10) { ui.go(Section.Songs); ui.search = "genre IS" }
        library("w12-sort", Skin.Wmp12) { ui.go(Section.Songs); ui.sortMenu() }
        page("ip-info", Skin.Iphone) { Window.Info(ui.tracks[2]) }
        page("w11-info", Skin.Wmp11) { Window.Info(ui.tracks[2]) }
        ui.shelf.use(LibraryRules(LibraryRules.usualSeparators))
        page("ip-rules", Skin.Iphone) { Window.Rules }
        page("w9-rules", Skin.Wmp9) { Window.Rules }
        ui.shelf.use(LibraryRules.NONE)
        page("w12-smart", Skin.Wmp12) { Window.SmartPlaylistEdit(null) }
        look("w11-queues", Skin.Wmp11) { ui.shelf.queues() }
        look("pod", Skin.Ipod) { }
    }
}

@org.robolectric.annotation.Config(qualifiers = "en-w1280dp-h800dp-land-xhdpi")
class LibraryTabletShots : LibraryPictures("t") {
    @Test fun all() {
        rule.runOnUiThread { ui.speak("en"); lists() }
        library("w9-folders", Skin.Wmp9) { ui.go(Section.Folders) }
        library("w11-decades", Skin.Wmp11) { ui.go(Section.Decades) }
        rule.runOnUiThread { ui.shelf.openFilters(true) }
        library("w12-filter", Skin.Wmp12) { ui.go(Section.Songs) }
        look("ip-filter", Skin.Iphone) { ui.go(Section.Songs) }
        rule.runOnUiThread { ui.shelf.openFilters(false) }
        look("w10-now", Skin.Wmp10) { }
        page("wa-info", Skin.Winamp) { Window.Info(ui.tracks[2]) }
        page("zu-rules", Skin.Zune) { Window.Rules }
        look("pod", Skin.Ipod) { }
    }
}
