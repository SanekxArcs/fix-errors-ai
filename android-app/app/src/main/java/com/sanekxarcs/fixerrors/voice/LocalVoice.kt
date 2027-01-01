package com.sanekxarcs.fixerrors.voice

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** A loaded speech model. Not thread-safe. */
interface SpeechModel {
    fun recognize(samples: FloatArray, language: String): String
    fun close()
}

class LocalTranscript(val text: String, val milliseconds: Long)

/**
 * Writes speech down on this phone. Models are loaded when first needed (or ahead of
 * time with [prepare]), used one at a time, and unloaded after a while without use.
 * Only one stays loaded, because together they could take more memory than a phone has.
 */
class LocalVoice(
    private val idleMs: Long = 3 * 60_000L,
    private val load: (VoiceEngine, pack: String) -> SpeechModel,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val mutex = Mutex()
    private var loadedKey: String? = null
    private var loaded: SpeechModel? = null
    @Volatile private var unload: Job? = null

    private fun model(engine: VoiceEngine, language: String): SpeechModel {
        val pack = packFor(engine, language)
        val key = "${engine.id}/$pack"
        loaded?.takeIf { loadedKey == key }?.let { return it }
        drop()
        return load(engine, pack).also {
            loaded = it
            loadedKey = key
        }
    }

    private fun drop() {
        loaded?.close()
        loaded = null
        loadedKey = null
    }

    // The native code cannot be interrupted: a cancel stops the waiting, and the
    // lock opens when the work ends. So the work runs in its own scope.
    private suspend fun <T> use(work: () -> T): T = scope.async {
        mutex.withLock {
            unload?.cancel()
            try {
                work()
            } finally {
                unload = scope.launch {
                    delay(idleMs)
                    mutex.withLock { drop() }
                }
            }
        }
    }.await()

    /** Loads the model now, so the wait is over when the recording is. */
    suspend fun prepare(engine: VoiceEngine, language: String) = use { model(engine, language); Unit }

    /** Writes down a 16 kHz mono 16-bit WAV. The time does not include loading the model. */
    suspend fun transcribe(engine: VoiceEngine, language: String, wav: ByteArray): LocalTranscript = use {
        val model = model(engine, language)
        val startedAt = System.nanoTime()
        val text = model.recognize(samples(wav), language).trim()
        LocalTranscript(text, (System.nanoTime() - startedAt) / 1_000_000)
    }

    /** Frees the model, e.g. before its files are deleted. */
    suspend fun unloadNow() = use { drop() }

    companion object {
        private const val WAV_HEADER = 44

        /** TinyASR has one model for English and Ukrainian and another for Polish. */
        fun packFor(engine: VoiceEngine, language: String): String = when {
            engine.id != VoiceEngines.TINY_ASR -> ""
            language == "pl" -> VoiceEngines.TINY_PL_CS_SK
            else -> VoiceEngines.TINY_EN_RU_UK
        }

        /** The sound of a WAV from VoiceRecorder as numbers between -1 and 1. */
        fun samples(wav: ByteArray): FloatArray = FloatArray(((wav.size - WAV_HEADER) / 2).coerceAtLeast(0)) { i ->
            val at = WAV_HEADER + 2 * i
            ((wav[at].toInt() and 0xFF) or (wav[at + 1].toInt() shl 8)) / 32768f
        }
    }
}

/** Cuts a long recording into pieces, in the quietest moment near the end of each. */
object SpeechPieces {
    const val SAMPLE_RATE = 16_000
    private const val STEP = SAMPLE_RATE / 50 // 20 ms
    private const val PAUSE = 10 * STEP // 0.2 s

    fun split(samples: FloatArray, maxSeconds: Int): List<IntRange> {
        val max = maxSeconds * SAMPLE_RATE
        val pieces = mutableListOf<IntRange>()
        var start = 0
        while (samples.size - start > max) {
            // Look for the pause in the last 40% of the piece.
            val cut = quietestMoment(samples, start + max * 3 / 5, start + max)
            pieces.add(start until cut)
            start = cut
        }
        pieces.add(start until samples.size)
        return pieces
    }

    private fun quietestMoment(samples: FloatArray, from: Int, to: Int): Int {
        var best = to
        var quietest = Double.MAX_VALUE
        for (at in from..to - PAUSE step STEP) {
            var energy = 0.0
            for (i in at until at + PAUSE) energy += samples[i] * samples[i]
            if (energy < quietest) {
                quietest = energy
                best = at + PAUSE / 2
            }
        }
        return best
    }
}
