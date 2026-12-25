package com.oldplayer.core.library

import com.oldplayer.core.t
import kotlin.math.abs

data class DuplicateGroup(val reason: String, val tracks: List<Track>, val recommended: Track)

object DuplicateFinder {
    private val lossless = setOf("FLAC", "ALAC", "WAV", "W64", "RF64", "AIFF", "AIF", "APE", "WV", "WAVPACK", "TTA", "TAK", "DSD", "DSF", "DFF", "SHN", "MLP", "TRUEHD")

    fun find(tracks: List<Track>): List<DuplicateGroup> {
        val groups = ArrayList<DuplicateGroup>()
        val claimed = HashSet<Long>()

        for (bucket in tracks.filter { it.title.isNotBlank() }.groupBy { "${it.title.trim().lowercase()}\u001f${it.artist.trim().lowercase()}" }.values) {
            val sorted = bucket.sortedBy { it.durationMs }
            var cluster = ArrayList<Track>()
            for (t in sorted) {
                if (cluster.isEmpty() || abs(t.durationMs - cluster[0].durationMs) <= 3000) cluster.add(t)
                else {
                    emit(cluster, t("标题与艺术家相同", "Same title and artist"), groups, claimed)
                    cluster = arrayListOf(t)
                }
            }
            emit(cluster, t("标题与艺术家相同", "Same title and artist"), groups, claimed)
        }

        for (bucket in tracks.filter { it.id !in claimed && it.size > 0 }.groupBy { it.size }.values) {
            val sorted = bucket.sortedBy { it.durationMs }
            var cluster = ArrayList<Track>()
            for (t in sorted) {
                if (cluster.isEmpty() || abs(t.durationMs - cluster[0].durationMs) <= 1000) cluster.add(t)
                else {
                    emit(cluster, t("文件大小与时长相同", "Same size and length"), groups, claimed)
                    cluster = arrayListOf(t)
                }
            }
            emit(cluster, t("文件大小与时长相同", "Same size and length"), groups, claimed)
        }
        return groups
    }

    private fun emit(cluster: List<Track>, reason: String, groups: MutableList<DuplicateGroup>, claimed: MutableSet<Long>) {
        if (cluster.map { it.uri.lowercase() }.distinct().size < 2) return
        val ranked = cluster.sortedByDescending(::qualityScore)
        groups.add(DuplicateGroup(reason, ranked, ranked[0]))
        for (t in ranked) claimed.add(t.id)
    }

    fun qualityScore(t: Track): Long {
        val l = if (t.codec.uppercase() in lossless) 1_000_000_000L else 0L
        return l + t.bitDepth * 1_000_000L + t.sampleRate * 10L + t.bitRate * 100L + t.rating * 10L + t.playCount
    }
}
