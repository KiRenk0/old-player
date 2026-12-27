package com.oldplayer.core.library

import com.oldplayer.core.t
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** What the song info page lists, in groups. Facts a song does not have are left out or shown as a dash. The same as SongFacts.cs. */
object SongFacts {
    class Part(val heading: String, val facts: List<Pair<String, String>>)

    fun of(t: Track): List<Part> {
        fun fixed(pattern: String, v: Double) = String.format(Locale.ROOT, pattern, v)
        fun db(v: Double?) = if (v == null) "—" else (if (v > 0) "+" else "") + fixed("%.2f", v) + " dB"
        fun peak(v: Double?) = if (v == null) "—" else fixed("%.4f", v)
        fun day(ms: Long?) = if (ms == null || ms <= 0) "—" else SimpleDateFormat("yyyy-MM-dd HH:mm", Locale.ROOT).format(Date(ms))

        val song = listOfNotNull(
            t("标题", "Title") to t.displayTitle, t("艺术家", "Artist") to t.displayArtist, t("专辑", "Album") to t.displayAlbum,
            if (t.albumArtist.isNotEmpty()) t("专辑艺术家", "Album artist") to t.albumArtist else null,
            if (t.genre.isNotEmpty()) t("流派", "Genre") to t.genre else null,
            if (t.composer.isNotEmpty()) t("作曲", "Composer") to t.composer else null,
            if (t.year > 0) t("年份", "Year") to "${t.year}" else null,
            if (t.trackNo > 0) t("音轨 / 碟号", "Track / disc") to "${t.trackNo} / ${maxOf(1, t.discNo)}" else null,
        )
        val sound = listOf(
            t("格式", "Format") to t.codec.ifEmpty { "—" }, t("采样率", "Sample rate") to if (t.sampleRate > 0) "${t.sampleRate} Hz" else "—",
            t("位深", "Bit depth") to if (t.bitDepth > 0) "${t.bitDepth} bit" else "—", t("声道", "Channels") to if (t.channels > 0) "${t.channels}" else "—",
            t("码率", "Bit rate") to if (t.bitRate > 0) "${t.bitRate} kbps" else "—", t("时长", "Length") to t.durationText,
            t("单曲增益 / 峰值", "Track gain / peak") to "${db(t.trackGain)} / ${peak(t.trackPeak)}", t("专辑增益 / 峰值", "Album gain / peak") to "${db(t.albumGain)} / ${peak(t.albumPeak)}",
        )
        val listening = listOf(
            t("星级", "Rating") to if (t.rating > 0) "★".repeat(minOf(5, t.rating)) else "—", t("播放次数", "Plays") to "${t.playCount}", t("跳过次数", "Skips") to "${t.skipCount}",
            t("首次播放", "First played") to day(t.firstPlayedAt), t("上次播放", "Last played") to day(t.lastPlayedAt), t("添加时间", "Date added") to day(t.addedAt),
            t("歌词偏移", "Lyric offset") to "${t.lyricOffsetMs} ms",
        )
        val file = listOfNotNull(
            t("文件大小", "File size") to if (t.size >= 1 shl 20) fixed("%.2f", t.size / 1048576.0) + " MB" else if (t.size > 0) fixed("%.0f", t.size / 1024.0) + " KB" else "—",
            t("修改时间", "Date modified") to day(t.modifiedAt),
            if (t.isCue) t("CUE 分轨区间", "CUE range") to "${Track.formatTime(t.cueStartMs)} → ${t.cueEndMs?.let { Track.formatTime(it) } ?: t("文件结尾", "end of file")}" else null,
            t("路径", "Path") to LibraryViews.pathOf(t.uri),
        )
        return listOfNotNull(
            Part(t("歌曲", "Song"), song), Part(t("声音", "Sound"), sound), Part(t("播放", "Listening"), listening), Part(t("文件", "File"), file),
            if (t.tags.items.isNotEmpty()) Part(t("其他标签", "Other tags"), t.tags.items.map { it.key to it.value }) else null,
        )
    }
}
