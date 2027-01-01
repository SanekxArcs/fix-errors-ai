package com.sanekxarcs.fixerrors.voice

import kotlin.math.log10
import kotlin.math.max
import kotlin.math.sqrt

/**
 * Tells when someone who was speaking has gone quiet. It compares each short
 * piece of sound with the background noise of the last seconds, so it works in
 * a loud room too. Time is counted in recorded sound. The Windows app has the
 * same rules in SilenceDetector.cs.
 */
class SilenceDetector {
    enum class Verdict { LISTENING, FINISHED, NOTHING_HEARD }

    companion object {
        /** How long to wait for the first word, whatever the setting is. */
        const val FIRST_WORD_MS = 8000
        private const val WINDOW_MS = 50
        private const val WINDOW_SAMPLES = 16 * WINDOW_MS // 16 kHz
        private const val NOISE_WINDOWS = 3000 / WINDOW_MS
        /** A word is at least this long; a tap on the phone is shorter. */
        private const val WORD_WINDOWS = 4
    }

    private val recent = DoubleArray(NOISE_WINDOWS)
    private var windows = 0
    private var sum = 0.0
    private var count = 0
    private var peak = -100.0
    private var loudRun = 0
    private var loudTotal = 0
    private var lastLoud = 0

    fun reset() {
        windows = 0
        sum = 0.0
        count = 0
        peak = -100.0
        loudRun = 0
        loudTotal = 0
        lastLoud = 0
    }

    /** Takes the first `length` bytes of 16 kHz mono 16-bit little-endian sound. */
    fun write(pcm: ByteArray, length: Int) {
        for (i in 0 until length - 1 step 2) {
            val sample = ((pcm[i].toInt() and 0xFF) or (pcm[i + 1].toInt() shl 8)) / 32768.0
            sum += sample * sample
            if (++count == WINDOW_SAMPLES) {
                window(20 * log10(max(sqrt(sum / count), 1e-5)))
                sum = 0.0
                count = 0
            }
        }
    }

    private fun window(level: Double) {
        recent[windows % NOISE_WINDOWS] = level
        windows++
        var noise = level
        for (i in 0 until minOf(windows, NOISE_WINDOWS)) noise = minOf(noise, recent[i])
        // Speech is clearly louder than the noise, and not much quieter than the speech before it.
        peak = max(level, peak - 0.15)
        val loud = level > max(noise.coerceIn(-65.0, -35.0) + 10, peak - 25)
        loudRun = if (loud) loudRun + 1 else 0
        if (loud) loudTotal++
        // One loud piece alone is a click.
        if (loudRun >= 2) lastLoud = windows
    }

    /** @param afterMs the pause that ends a recording. */
    fun verdict(afterMs: Int): Verdict = when {
        loudTotal < WORD_WINDOWS -> if (windows * WINDOW_MS >= max(afterMs, FIRST_WORD_MS)) Verdict.NOTHING_HEARD else Verdict.LISTENING
        (windows - lastLoud) * WINDOW_MS >= afterMs -> Verdict.FINISHED
        else -> Verdict.LISTENING
    }
}
