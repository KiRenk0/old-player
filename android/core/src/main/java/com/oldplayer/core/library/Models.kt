package com.oldplayer.core.library

import com.oldplayer.core.t
import com.oldplayer.core.audio.ReplayGain

/**
 * A row in the library. [uri] is a path, a content:// document, or src://{sourceId}/{path} for network songs.
 * CUE tracks share their file's uri and differ by [cueStartMs].
 */
data class Track(
    val id: Long = 0, val uri: String, val title: String = "", val artist: String = "", val album: String = "", val albumArtist: String = "",
    val genre: String = "", val composer: String = "", val year: Int = 0, val trackNo: Int = 0, val discNo: Int = 0, val durationMs: Long = 0,
    val codec: String = "", val sampleRate: Int = 0, val bitDepth: Int = 0, val channels: Int = 0, val bitRate: Int = 0,
    val cueStartMs: Long = 0, val cueEndMs: Long? = null, val trackGain: Double? = null, val trackPeak: Double? = null,
    val albumGain: Double? = null, val albumPeak: Double? = null, val size: Long = 0, val modifiedAt: Long = 0, val addedAt: Long = 0,
    val playCount: Int = 0, val lastPlayedAt: Long? = null, val rating: Int = 0, val lyricOffsetMs: Int = 0,
    /** [skipCount] is how often it was passed over soon after it began; [resumeMs] where to go on, for songs that remember their place. */
    val firstPlayedAt: Long? = null, val skipCount: Int = 0, val resumeMs: Long = 0, val tags: TagSet = TagSet.EMPTY,
) {
    val isNetwork get() = uri.startsWith("src://")
    val isCue get() = cueStartMs > 0 || cueEndMs != null
    val displayTitle get() = title.ifEmpty { nameOf(uri).substringBeforeLast('.') }
    val displayArtist get() = artist.ifEmpty { t("未知艺术家", "Unknown artist") }
    val displayAlbum get() = album.ifEmpty { t("未知专辑", "Unknown album") }
    val groupArtist get() = albumArtist.ifEmpty { displayArtist }
    /** Without an album artist, songs of one album in one folder belong together even when the singers differ. */
    val albumKey get() = (if (albumArtist.isNotEmpty() || album.isEmpty()) albumArtist else folderOf(uri)) + '\u001f' + displayAlbum
    val durationText get() = formatTime(durationMs)
    val gain get() = ReplayGain(trackGain, trackPeak, albumGain, albumPeak)

    companion object {
        /** Document uris encode the path inside their last segment. */
        internal fun plain(uri: String) = if (uri.startsWith("content:")) java.net.URLDecoder.decode(uri.replace("+", "%2B"), "UTF-8") else uri
        fun nameOf(uri: String) = plain(uri).substringAfterLast('/')
        fun folderOf(uri: String) = plain(uri).substringBeforeLast('/', "")
        fun formatTime(ms: Long): String {
            val s = maxOf(0, ms) / 1000
            return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
        }
    }
}

data class Playlist(val id: Long, val name: String, val count: Int, val folderId: Long? = null)
data class SmartPlaylist(val id: Long, val name: String, val rulesJson: String, val createdAt: Long, val folderId: Long? = null)
data class PlaylistFolder(val id: Long, val name: String)
data class Bookmark(val id: Long, val trackId: Long, val positionMs: Long, val name: String, val createdAt: Long)
/** A queue that was set aside, to be taken up again where it was left. */
data class SavedQueue(val id: Long, val name: String, val trackIds: List<Long>, val index: Int, val positionMs: Long, val updatedAt: Long)
data class HistoryRow(val trackId: Long, val playedAt: Long, val listenedMs: Long)
data class PlayStat(val label: String, val plays: Int, val listenedMs: Long)

object AudioFiles {
    val extensions = setOf(
        "mp3", "mp2", "mp1", "aac", "m4a", "m4b", "mp4", "alac", "flac", "wav", "w64", "rf64", "aif", "aiff", "aifc", "au", "snd", "caf",
        "ogg", "oga", "opus", "spx", "wma", "asf", "ape", "wv", "tta", "tak", "mpc", "mp+", "mpp", "dsf", "dff", "dts", "dtshd", "ac3",
        "eac3", "ec3", "thd", "mlp", "amr", "awb", "3gp", "ra", "rm", "mka", "webm", "shn", "voc", "gsm", "at3", "oma", "aa3",
        // Tracker music, played by libopenmpt.
        "mod", "xm", "it", "s3m", "mptm", "stm", "mtm", "med", "okt", "mo3", "umx", "ult", "far", "mdl", "dbm", "amf", "ptm", "psm", "669",
    )
    fun isAudio(name: String) = name.substringAfterLast('.', "").lowercase() in extensions
}
