package com.sanekxarcs.fixerrors.voice

import android.app.ActivityManager
import android.content.Context
import android.util.Log
import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Tokens
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.io.File

/** A recording as text. @param problem why the grammar was not fixed, or "". */
class Spoken(val text: String, val tokens: Tokens?, val problem: String = "")

/** Voice input: which engines this phone has, their downloads, and writing a recording down. */
object Voice {
    /** Parakeet takes over a gigabyte; phones sold with 6 GB report a little less. */
    private const val PARAKEET_MEMORY = 5_000_000_000L

    lateinit var models: VoiceModels
        private set
    lateinit var local: LocalVoice
        private set
    private var enoughForParakeet = true

    /** The last dictation, kept in memory only, for comparing the engines. */
    @Volatile var lastRecording: ByteArray? = null

    fun init(context: Context) {
        if (::models.isInitialized) return
        val memory = ActivityManager.MemoryInfo()
        context.getSystemService(ActivityManager::class.java)?.getMemoryInfo(memory)
        enoughForParakeet = memory.totalMem >= PARAKEET_MEMORY
        models = VoiceModels(File(context.noBackupFilesDir, "voice"))
        local = LocalVoice { engine, pack ->
            when (engine.id) {
                VoiceEngines.TINY_ASR -> TinyAsrModel(models.file(engine, pack), models.file(engine, VoiceEngines.TINY_VAD))
                VoiceEngines.PARAKEET -> ParakeetModel(models.folder(engine))
                else -> throw IllegalStateException("${engine.label} does not run on this phone.")
            }
        }
    }

    /** Why this phone or this build cannot run an engine, or null when it can. */
    fun missing(engine: VoiceEngine): String? = when (engine.id) {
        VoiceEngines.TINY_ASR -> if (TinyAsr.isIncluded) null else "Not available: it needs a 64-bit phone and a build of the app that includes it."
        VoiceEngines.PARAKEET -> when {
            !enoughForParakeet -> "This phone does not have enough memory for it."
            !ParakeetModel.isIncluded -> "It does not support this phone's processor."
            else -> null
        }
        else -> null
    }

    fun isReady(engine: VoiceEngine): Boolean = engine.isLocal && models.isInstalled(engine) && missing(engine) == null

    /** True once something was dictated and there is an offline engine to compare with. */
    fun canCompare(): Boolean = lastRecording != null && VoiceEngines.ALL.any(::isReady)

    /** Loads the offline model while the user is still speaking. */
    fun prepare(settings: Settings) {
        val engine = VoiceEngines.get(settings.voiceEngine)
        if (!isReady(engine)) return
        scope.launch {
            // A failure is reported when the recording is written down.
            runCatching { local.prepare(engine, VoiceEngines.language(settings.voiceLanguage).code) }
                .onFailure { Log.w("FixErrors", "Could not load ${engine.label}", it) }
        }
    }

    /**
     * Writes a recording down with the chosen engine. An offline one writes the words as they
     * were said; the configured AI then fixes them if wanted, and when it cannot, they stay as they are.
     */
    suspend fun writeDown(wav: ByteArray, settings: Settings): Spoken {
        val engine = VoiceEngines.get(settings.voiceEngine)
        if (!engine.isLocal) return AiClient.transcribe(wav, settings, settings.voiceFixGrammar).let { Spoken(it.text, it.tokens) }
        val said = local.transcribe(engine, VoiceEngines.language(settings.voiceLanguage).code, wav).text
        if (said.isEmpty() || !settings.voiceFixGrammar) return Spoken(said, null)
        return try {
            val fixed = AiClient.callConfigured(said, settings, Actions.FIX_GRAMMAR)
            if (fixed.text.isBlank()) Spoken(said, fixed.tokens, "the AI returned no text.") else Spoken(fixed.text.trim(), fixed.tokens)
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            Spoken(said, null, error.message ?: "the AI did not answer.")
        }
    }

    // ── Model downloads ──────────────────────────────────────────────────────

    /** @param share how much has arrived, 0 to 1; null when nothing is being downloaded. */
    data class Download(val share: Float? = null, val error: String? = null)

    // Downloads go on when the settings screen is closed.
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val jobs = mutableMapOf<String, Job>()
    private val states = MutableStateFlow<Map<String, Download>>(emptyMap())

    /** By engine id. An engine that is not in the map has nothing to report. */
    val downloads: StateFlow<Map<String, Download>> = states

    private fun report(engine: VoiceEngine, state: Download) = states.update { it + (engine.id to state) }

    fun download(engine: VoiceEngine) {
        if (jobs[engine.id]?.isActive == true) return
        report(engine, Download(share = 0f))
        jobs[engine.id] = scope.launch {
            var percent = 0L
            try {
                models.download(engine) { done ->
                    val now = done * 100 / engine.downloadSize
                    if (now != percent) {
                        percent = now
                        report(engine, Download(share = now / 100f))
                    }
                }
                report(engine, Download())
            } catch (error: CancellationException) {
                report(engine, Download())
                throw error
            } catch (error: Exception) {
                report(engine, Download(error = error.message ?: "The download failed. Try again."))
            }
        }
    }

    fun cancelDownload(engine: VoiceEngine) {
        jobs[engine.id]?.cancel()
    }

    fun delete(engine: VoiceEngine) {
        scope.launch {
            local.unloadNow()
            models.delete(engine)
            // A new object, so the settings screen looks at the files again.
            states.update { it - engine.id }
        }
    }
}
