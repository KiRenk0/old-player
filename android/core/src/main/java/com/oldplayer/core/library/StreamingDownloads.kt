package com.oldplayer.core.library

import com.oldplayer.core.t

/**
 * @param locked extensions of downloads that only the client itself can play
 * @param folders folder names that give the client away wherever they are in a path, in lower case
 * @param places where its Android app is known or believed to put downloads, below the shared storage. They change
 *   between versions, so they only decide where the folder picker opens.
 */
class StreamingApp(val id: String, private val zh: String, private val en: String, val locked: Set<String>, val folders: Set<String>, val places: List<String>) {
    val name get() = t(zh, en)
}

/**
 * Knows the downloads of streaming clients. Ordinary audio among them is played like any other file. Protected files
 * are only recognised, so the user learns why they are missing; nothing here decrypts them.
 * Kept in step with StreamingDownloads.cs and .swift through shared/testdata/streaming.json.
 */
object StreamingDownloads {
    val apps = listOf(
        StreamingApp("qq", "QQ音乐", "QQ Music", setOf("qmc0", "qmc2", "qmc3", "qmcflac", "qmcogg", "mflac", "mflac0", "mgg", "mgg0", "mgg1", "mggl"), setOf("qqmusic"),
            listOf("qqmusic/song", "Music/qqmusic/song")),
        StreamingApp("netease", "网易云音乐", "NetEase Cloud Music", setOf("ncm"), setOf("cloudmusic", "netease"), listOf("Download/netease/cloudmusic/Music", "netease/cloudmusic/Music")),
        StreamingApp("kugou", "酷狗音乐", "KuGou", setOf("kgm", "kgma", "vpr", "kgg"), setOf("kugou", "kugoumusic", "kgmusic"), listOf("Download/kgmusic/download", "kgmusic/download")),
        StreamingApp("kuwo", "酷我音乐", "Kuwo", setOf("kwm"), setOf("kuwo", "kuwomusic", "kwdownload"), listOf("KuwoMusic/music", "Download/KuwoMusic/music")),
        StreamingApp("youtube", "YouTube Music", "YouTube Music", setOf("exo"), setOf("youtube music", "youtube and youtube music", "youtube 和 youtube music"), listOf("Download/Takeout")),
        StreamingApp("apple", "Apple Music / iTunes", "Apple Music / iTunes", setOf("m4p"), setOf("itunes", "apple music"), emptyList()),
    )

    /** The client whose protected format this is, null for anything else. */
    fun lockedBy(name: String): StreamingApp? {
        val extension = name.substringAfterLast('.', "").lowercase()
        return apps.firstOrNull { extension in it.locked }
    }

    /** The client whose folder this file is in, judged by the names of the folders. */
    fun placeOf(path: String): StreamingApp? {
        val parts = path.lowercase().split('/', '\\').dropLast(1)
        return apps.firstOrNull { a -> parts.any { it in a.folders } }
    }

    /** "3 from QQ Music, 1 from KuGou" */
    fun describe(locked: Map<String, Int>) = apps.filter { (locked[it.id] ?: 0) > 0 }
        .joinToString(t("、", ", ")) { t("${it.name} ${locked[it.id]} 个", "${locked[it.id]} from ${it.name}") }
}
