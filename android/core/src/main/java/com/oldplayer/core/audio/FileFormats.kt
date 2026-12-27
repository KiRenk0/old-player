package com.oldplayer.core.audio

/** What music can be converted to. The same as in AudioEncoder.cs. */
enum class FileFormat(val shown: String, val ending: String) {
    Flac("FLAC", ".flac"), Alac("ALAC", ".m4a"), Wav("WAV", ".wav"), WavPack("WavPack", ".wv"), Mp3("MP3", ".mp3"), Aac("AAC", ".m4a"), Opus("Opus", ".opus"), Vorbis("Ogg Vorbis", ".ogg");

    val isLossless get() = this == Flac || this == Alac || this == Wav || this == WavPack

    /** The first is the usual one. Numbers are kbit/s, V and Q the encoder's own scales, L how hard it tries to save space. */
    val qualities get() = when (this) {
        Flac -> listOf("L8", "L0", "L5", "L12"); WavPack -> listOf("L1", "L0", "L3", "L6"); Mp3 -> listOf("V0", "V2", "V4", "320", "256", "192", "128")
        Aac -> listOf("256", "320", "192", "160", "128", "96"); Opus -> listOf("160", "256", "192", "128", "96", "64"); Vorbis -> listOf("Q6", "Q10", "Q8", "Q5", "Q3", "Q0"); else -> listOf("")
    }
    fun quality(wanted: String) = if (wanted in qualities) wanted else qualities[0]

    /** Bit depths a lossless format takes; 32 is floating point. */
    val bits get() = when (this) { Wav, WavPack -> listOf(16, 24, 32); Flac, Alac -> listOf(16, 24); else -> emptyList() }
    val mostChannels get() = if (this == Mp3) 2 else 8

    private val rates get() = when (this) {
        Mp3 -> listOf(8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000)
        Aac -> listOf(8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 64000, 88200, 96000)
        Opus -> listOf(48000)
        else -> emptyList()
    }

    /** The rate itself if the format has it, or else one that divides it evenly, or else the nearest above, or the highest. shared/testdata/tools.json checks it. */
    fun fitRate(rate: Int): Int {
        val cd = rate % 44100 == 0
        if (this == Vorbis) return if (rate > 192000) (if (cd) 176400 else 192000) else rate
        if (this == Flac || this == Alac) return minOf(rate, if (cd) 352800 else 384000)
        if (rates.isEmpty() || rate in rates) return rate
        return rates.lastOrNull { it >= 44100 && rate % it == 0 } ?: rates.firstOrNull { it >= rate } ?: rates.last()
    }
}

/** What to write. The music must already have this rate and number of channels. */
data class EncodeSpec(val format: FileFormat, val rate: Int, val channels: Int, val bits: Int, val quality: String)
