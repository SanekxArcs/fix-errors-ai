package com.sanekxarcs.fixerrors.service

import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import com.sanekxarcs.fixerrors.voice.SilenceDetector
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * Records the microphone into memory as 16 kHz mono WAV, the smallest format
 * Gemini reads without an encoder. Nothing is written to disk.
 */
class VoiceRecorder {
    companion object {
        private const val SAMPLE_RATE = 16_000
        private const val BYTES_PER_SECOND = SAMPLE_RATE * 2
        const val MAX_SECONDS = 120
        private const val MIN_BYTES = BYTES_PER_SECOND * 3 / 10
    }

    private var record: AudioRecord? = null
    private var thread: Thread? = null
    private val pcm = ByteArrayOutputStream()
    @Volatile private var running = false

    private val silence = SilenceDetector()

    /** The pause that ends the recording, or 0 to go on until it is stopped. Can be set while recording. */
    @Volatile var stopAfterSilenceMs = 0

    val isRecording: Boolean get() = running

    /**
     * Starts recording. The caller has checked the microphone permission.
     * @param onLimit called on the recording thread when MAX_SECONDS is reached.
     * @param onSilence called there once after `stopAfterSilenceMs`; `heard` is false when nobody spoke at all.
     */
    @SuppressLint("MissingPermission")
    fun start(onLimit: () -> Unit, onSilence: (heard: Boolean) -> Unit): Boolean {
        if (running) return true
        val minBuffer = AudioRecord.getMinBufferSize(SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
        if (minBuffer <= 0) return false
        val recorder = runCatching {
            AudioRecord(MediaRecorder.AudioSource.MIC, SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, maxOf(minBuffer, BYTES_PER_SECOND / 2))
        }.getOrNull() ?: return false
        if (recorder.state != AudioRecord.STATE_INITIALIZED || runCatching { recorder.startRecording() }.isFailure ||
            recorder.recordingState != AudioRecord.RECORDSTATE_RECORDING
        ) {
            recorder.release()
            return false
        }
        pcm.reset()
        silence.reset()
        stopAfterSilenceMs = 0
        record = recorder
        running = true
        thread = Thread {
            val chunk = ByteArray(4096)
            while (running) {
                val read = recorder.read(chunk, 0, chunk.size)
                if (read <= 0) break
                synchronized(pcm) { pcm.write(chunk, 0, read) }
                if (pcm.size() >= MAX_SECONDS * BYTES_PER_SECOND) {
                    onLimit()
                    break
                }
                silence.write(chunk, read)
                val pause = stopAfterSilenceMs
                val verdict = if (pause > 0) silence.verdict(pause) else SilenceDetector.Verdict.LISTENING
                if (verdict != SilenceDetector.Verdict.LISTENING) {
                    onSilence(verdict == SilenceDetector.Verdict.FINISHED)
                    break
                }
            }
        }.also { it.start() }
        return true
    }

    /** Stops and returns the recording as a WAV file, or null when it is too short to hold speech. */
    fun stop(): ByteArray? {
        if (record == null) return null
        running = false
        runCatching { record?.stop() }
        runCatching { thread?.join(1000) }
        record?.release()
        record = null
        thread = null
        val data = synchronized(pcm) { pcm.toByteArray().also { pcm.reset() } }
        if (data.size < MIN_BYTES) return null
        val header = ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN)
            .put("RIFF".toByteArray()).putInt(36 + data.size).put("WAVE".toByteArray())
            .put("fmt ".toByteArray()).putInt(16).putShort(1).putShort(1)
            .putInt(SAMPLE_RATE).putInt(BYTES_PER_SECOND).putShort(2).putShort(16)
            .put("data".toByteArray()).putInt(data.size)
        return header.array() + data
    }

    fun cancel() {
        stop()
    }
}
