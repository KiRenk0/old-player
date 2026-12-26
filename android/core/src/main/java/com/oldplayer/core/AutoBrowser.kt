package com.oldplayer.core

import com.oldplayer.core.library.LibraryDb
import com.oldplayer.core.library.SmartPlaylistEngine
import com.oldplayer.core.library.SmartSpec
import com.oldplayer.core.library.Track
import java.net.URLDecoder
import java.net.URLEncoder

/** Pure library tree and queue resolver shared by Android Auto, Baidu CarLife, HiCar (MediaLibraryService) and unit tests. */
object AutoBrowser {
    const val ROOT_ID = "root"
    const val RECENT_ID = "recent"
    const val FAVORITES_ID = "favorites"
    const val SONGS_ID = "songs"
    const val ALBUMS_ID = "albums"
    const val ARTISTS_ID = "artists"
    const val GENRES_ID = "genres"
    const val PLAYLISTS_ID = "playlists"
    const val SUGGESTED_ID = "suggested"
    const val CAR_RECENT_ID = "car_recent"

    enum class NodeKind { Root, Folder, Album, Artist, Genre, Playlist, SmartPlaylist, Song }

    data class Node(
        val id: String,
        val title: String,
        val subtitle: String = "",
        val browsable: Boolean,
        val playable: Boolean,
        val track: Track? = null,
        val kind: NodeKind = if (playable) NodeKind.Song else NodeKind.Folder,
        val coverTrack: Track? = track,
    )

    private fun enc(s: String) = URLEncoder.encode(s, "UTF-8")
    private fun dec(s: String) = URLDecoder.decode(s, "UTF-8")

    private fun songNode(ctx: String, track: Track) = Node(
        id = "ctx:$ctx/${track.id}",
        title = track.displayTitle,
        subtitle = track.displayArtist,
        browsable = false,
        playable = true,
        track = track,
        kind = NodeKind.Song,
        coverTrack = track,
    )

    fun rootNode() = Node(ROOT_ID, "Old Player", "", browsable = true, playable = false, kind = NodeKind.Root)
    fun carRecentRootNode() = Node(CAR_RECENT_ID, t("最近播放", "Recently played"), "", browsable = true, playable = false, kind = NodeKind.Folder)
    fun suggestedRootNode() = Node(SUGGESTED_ID, t("推荐播放", "Suggested"), "", browsable = true, playable = false, kind = NodeKind.Folder)

    fun children(db: LibraryDb, parentId: String, page: Int = 0, pageSize: Int = Int.MAX_VALUE): List<Node> {
        val all = when (parentId) {
            ROOT_ID -> listOf(
                Node(RECENT_ID, t("最近播放", "Recently played"), browsable = true, playable = false, kind = NodeKind.Folder),
                Node(FAVORITES_ID, t("我喜欢的", "Favorites"), browsable = true, playable = false, kind = NodeKind.Folder),
                Node(ALBUMS_ID, t("专辑", "Albums"), browsable = true, playable = false, kind = NodeKind.Folder),
                Node(ARTISTS_ID, t("艺术家", "Artists"), browsable = true, playable = false, kind = NodeKind.Folder),
                Node(PLAYLISTS_ID, t("播放列表", "Playlists"), browsable = true, playable = false, kind = NodeKind.Folder),
            )
            RECENT_ID -> db.recent(100).map { songNode(RECENT_ID, it) }
            CAR_RECENT_ID -> db.recent(10).map { songNode(CAR_RECENT_ID, it) }
            SUGGESTED_ID -> {
                val favs = db.allTracks().filter { it.rating >= 4 }.sortedByDescending { it.rating }
                val rec = db.recent(12)
                (favs + rec).distinctBy { it.id }.take(20).map { songNode(SUGGESTED_ID, it) }
            }
            FAVORITES_ID -> db.allTracks().filter { it.rating >= 4 }.sortedByDescending { it.rating }.map { songNode(FAVORITES_ID, it) }
            SONGS_ID -> db.allTracks().sortedBy { it.displayTitle.lowercase() }.map { songNode(SONGS_ID, it) }
            ALBUMS_ID -> db.allTracks().groupBy { it.albumKey }.values.map { list ->
                val sorted = list.sortedWith(compareBy<Track> { it.discNo }.thenBy { it.trackNo }.thenBy { it.cueStartMs })
                val sample = sorted[0]
                Node(
                    id = "album:${enc(sample.albumKey)}",
                    title = sample.displayAlbum,
                    subtitle = sample.groupArtist,
                    browsable = true,
                    playable = false,
                    kind = NodeKind.Album,
                    coverTrack = sample,
                )
            }.sortedBy { it.title.lowercase() }
            ARTISTS_ID -> db.allTracks().groupBy { it.groupArtist.lowercase() }.values.map { list ->
                val sample = list[0]
                val name = sample.groupArtist
                Node(
                    id = "artist:${enc(name.lowercase())}",
                    title = name,
                    subtitle = t("${list.size} 首", "${list.size} songs"),
                    browsable = true,
                    playable = false,
                    kind = NodeKind.Artist,
                    coverTrack = sample,
                )
            }.sortedBy { it.title.lowercase() }
            GENRES_ID -> db.allTracks().groupBy { it.genre.trim().ifEmpty { t("未知流派", "Unknown genre") }.lowercase() }.values.map { list ->
                val sample = list[0]
                val label = sample.genre.trim().ifEmpty { t("未知流派", "Unknown genre") }
                Node(
                    id = "genre:${enc(label.lowercase())}",
                    title = label,
                    subtitle = t("${list.size} 首", "${list.size} songs"),
                    browsable = true,
                    playable = false,
                    kind = NodeKind.Genre,
                    coverTrack = sample,
                )
            }.sortedBy { it.title.lowercase() }
            PLAYLISTS_ID -> db.playlists().map { p ->
                val tracks = db.playlistTracks(p.id)
                Node(
                    id = "playlist:${p.id}",
                    title = p.name,
                    subtitle = t("${p.count} 首", "${p.count} songs"),
                    browsable = true,
                    playable = false,
                    kind = NodeKind.Playlist,
                    coverTrack = tracks.firstOrNull(),
                )
            } + db.smartPlaylists().map { sp ->
                val tracks = SmartPlaylistEngine.evaluate(db.allTracks(), SmartSpec.parse(sp.rulesJson))
                Node(
                    id = "smart:${sp.id}",
                    title = sp.name,
                    subtitle = t("智能 · ${tracks.size} 首", "Smart · ${tracks.size} songs"),
                    browsable = true,
                    playable = false,
                    kind = NodeKind.SmartPlaylist,
                    coverTrack = tracks.firstOrNull(),
                )
            }
            else -> when {
                parentId.startsWith("album:") -> {
                    val key = dec(parentId.removePrefix("album:"))
                    db.allTracks().filter { it.albumKey == key }
                        .sortedWith(compareBy<Track> { it.discNo }.thenBy { it.trackNo }.thenBy { it.cueStartMs })
                        .map { songNode(parentId, it) }
                }
                parentId.startsWith("artist:") -> {
                    val key = dec(parentId.removePrefix("artist:"))
                    db.allTracks().filter { it.groupArtist.lowercase() == key }
                        .sortedWith(compareBy<Track> { it.displayAlbum.lowercase() }.thenBy { it.discNo }.thenBy { it.trackNo })
                        .map { songNode(parentId, it) }
                }
                parentId.startsWith("genre:") -> {
                    val key = dec(parentId.removePrefix("genre:"))
                    db.allTracks().filter { it.genre.trim().ifEmpty { t("未知流派", "Unknown genre") }.lowercase() == key }
                        .sortedWith(compareBy<Track> { it.displayAlbum.lowercase() }.thenBy { it.discNo }.thenBy { it.trackNo })
                        .map { songNode(parentId, it) }
                }
                parentId.startsWith("playlist:") -> {
                    val id = parentId.removePrefix("playlist:").toLongOrNull() ?: return emptyList()
                    db.playlistTracks(id).map { songNode(parentId, it) }
                }
                parentId.startsWith("smart:") -> {
                    val id = parentId.removePrefix("smart:").toLongOrNull() ?: return emptyList()
                    val sp = db.smartPlaylists().firstOrNull { it.id == id } ?: return emptyList()
                    SmartPlaylistEngine.evaluate(db.allTracks(), SmartSpec.parse(sp.rulesJson)).map { songNode(parentId, it) }
                }
                else -> emptyList()
            }
        }
        if (pageSize <= 0 || pageSize == Int.MAX_VALUE) return all
        val from = (page * pageSize).coerceAtLeast(0)
        if (from >= all.size) return emptyList()
        return all.subList(from, minOf(all.size, from + pageSize))
    }

    fun item(db: LibraryDb, mediaId: String): Node? {
        if (mediaId == ROOT_ID) return rootNode()
        if (mediaId == CAR_RECENT_ID) return carRecentRootNode()
        if (mediaId == SUGGESTED_ID) return suggestedRootNode()
        if (mediaId == SONGS_ID) return Node(SONGS_ID, t("歌曲", "Songs"), browsable = true, playable = false, kind = NodeKind.Folder)
        if (mediaId == GENRES_ID) return Node(GENRES_ID, t("流派", "Genres"), browsable = true, playable = false, kind = NodeKind.Folder)
        if (mediaId.startsWith("ctx:")) {
            val ctx = mediaId.removePrefix("ctx:").substringBeforeLast('/')
            return if (ctx.startsWith("search:")) {
                val q = dec(ctx.removePrefix("search:"))
                search(db, q).firstOrNull { it.id == mediaId }
            } else {
                children(db, ctx).firstOrNull { it.id == mediaId }
            }
        }
        return children(db, ROOT_ID).firstOrNull { it.id == mediaId }
            ?: children(db, ALBUMS_ID).firstOrNull { it.id == mediaId }
            ?: children(db, ARTISTS_ID).firstOrNull { it.id == mediaId }
            ?: children(db, GENRES_ID).firstOrNull { it.id == mediaId }
            ?: children(db, PLAYLISTS_ID).firstOrNull { it.id == mediaId }
    }

    fun search(db: LibraryDb, query: String, page: Int = 0, pageSize: Int = Int.MAX_VALUE): List<Node> {
        val q = query.trim()
        if (q.isEmpty()) return emptyList()
        val matches = db.allTracks().filter {
            it.displayTitle.contains(q, true) || it.artist.contains(q, true) || it.album.contains(q, true)
        }.map { songNode("search:${enc(q)}", it) }
        if (pageSize <= 0 || pageSize == Int.MAX_VALUE) return matches
        val from = (page * pageSize).coerceAtLeast(0)
        if (from >= matches.size) return emptyList()
        return matches.subList(from, minOf(matches.size, from + pageSize))
    }

    /** Resolves a voice-search query (CarLife 小度语音 / Assistant) to a playable queue. */
    fun resolveSearchQueue(db: LibraryDb, query: String): Pair<List<Track>, Int>? {
        val q = query.trim()
        if (q.isNotEmpty()) {
            val found = search(db, q).mapNotNull { it.track }
            if (found.isNotEmpty()) return found to 0
        }
        val fallback = db.recent(50).ifEmpty { db.allTracks().sortedBy { it.displayTitle.lowercase() } }
        return if (fallback.isNotEmpty()) fallback to 0 else null
    }

    /** Resolves a playable mediaId (e.g. "ctx:album:xyz/42" or plain "42") to (queue, startIndex). */
    fun resolveQueue(db: LibraryDb, mediaId: String): Pair<List<Track>, Int>? {
        if (mediaId.startsWith("ctx:")) {
            val body = mediaId.removePrefix("ctx:")
            val ctx = body.substringBeforeLast('/')
            val trackId = body.substringAfterLast('/').toLongOrNull() ?: return null
            val list = if (ctx.startsWith("search:")) {
                val q = dec(ctx.removePrefix("search:"))
                search(db, q).mapNotNull { it.track }
            } else {
                children(db, ctx).mapNotNull { it.track }
            }
            val idx = list.indexOfFirst { it.id == trackId }
            if (list.isNotEmpty() && idx >= 0) return list to idx
        }
        val id = mediaId.toLongOrNull() ?: return null
        val t = db.allTracks().firstOrNull { it.id == id } ?: return null
        return listOf(t) to 0
    }
}
