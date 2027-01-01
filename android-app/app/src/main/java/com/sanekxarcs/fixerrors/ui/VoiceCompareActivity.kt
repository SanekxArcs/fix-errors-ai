package com.sanekxarcs.fixerrors.ui

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.voice.LocalTranscript
import com.sanekxarcs.fixerrors.voice.LocalVoice
import com.sanekxarcs.fixerrors.voice.SpeechPieces
import com.sanekxarcs.fixerrors.voice.Voice
import com.sanekxarcs.fixerrors.voice.VoiceEngine
import com.sanekxarcs.fixerrors.voice.VoiceEngines
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch
import java.util.Locale

/** The last recording written down by every engine that is ready, word for word, with the time each took. */
class VoiceCompareActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        Store.init(applicationContext)
        val wav = Voice.lastRecording
        if (wav == null) {
            // The recording is only in memory: gone when Android has restarted the app.
            toast("There is no recording to compare. Dictate something first.")
            finish()
            return
        }
        setContent { FixTheme { CompareScreen(wav, ::finish) } }
    }
}

private class Outcome(val text: String, val milliseconds: Long? = null)

/** What an engine made of the recording, or why it did not run. */
private suspend fun writeDown(engine: VoiceEngine, language: String, wav: ByteArray): Outcome = try {
    val result = if (engine.isLocal) Voice.local.transcribe(engine, language, wav) else {
        val startedAt = System.nanoTime()
        val answer = AiClient.transcribe(wav, Store.settings, cleanUp = false)
        LocalTranscript(answer.text.trim(), (System.nanoTime() - startedAt) / 1_000_000)
    }
    Outcome(result.text, result.milliseconds)
} catch (error: CancellationException) {
    throw error
} catch (error: Exception) {
    Outcome(error.message ?: "It did not work.")
}

private fun notReady(engine: VoiceEngine): String? = when {
    !engine.isLocal -> if (Store.settings.geminiApiKey.isBlank()) "Needs an API key." else null
    Voice.isReady(engine) -> null
    else -> Voice.missing(engine) ?: "Not downloaded."
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CompareScreen(wav: ByteArray, close: () -> Unit) {
    val language = remember { VoiceEngines.language(Store.settings.voiceLanguage) }
    val outcomes = remember { mutableStateMapOf<String, Outcome>() }
    LaunchedEffect(wav) {
        val (local, online) = VoiceEngines.ALL.partition { it.isLocal }
        for (engine in VoiceEngines.ALL) notReady(engine)?.let { outcomes[engine.id] = Outcome(it) }
        for (engine in online.filter { it.id !in outcomes }) launch { outcomes[engine.id] = writeDown(engine, language.code, wav) }
        // One after another, so they do not slow each other down.
        for (engine in local.filter { it.id !in outcomes }) outcomes[engine.id] = writeDown(engine, language.code, wav)
    }

    Scaffold(
        topBar = { TopAppBar(title = { Text("Compare speech recognition") }, actions = { TextButton(onClick = close) { Text("Close") } }) },
    ) { padding ->
        Column(
            Modifier.padding(padding).fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            val seconds = LocalVoice.samples(wav).size.toFloat() / SpeechPieces.SAMPLE_RATE
            Muted(String.format(Locale.US, "Your last recording, %.1f s, written down word for word. The grammar is not fixed here.", seconds))
            for (engine in VoiceEngines.ALL) {
                val title = if (engine.id == VoiceEngines.TINY_ASR) "${engine.label}, ${language.label}" else engine.label
                OutcomeCard(title, outcomes[engine.id])
            }
        }
    }
}

@Composable
private fun OutcomeCard(title: String, outcome: Outcome?) {
    val context = LocalContext.current
    SectionCard {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
            outcome?.milliseconds?.let { Muted(String.format(Locale.US, "%.2f s", it / 1000f)) }
        }
        when {
            outcome == null -> LinearProgressIndicator(Modifier.fillMaxWidth())
            outcome.milliseconds == null -> Muted(outcome.text)
            outcome.text.isEmpty() -> Muted("Nothing heard.")
            else -> {
                SelectionContainer { Text(outcome.text, style = MaterialTheme.typography.bodyLarge) }
                TextButton(onClick = { if (context.copyText(outcome.text)) context.toast("Copied.") }) { Text("Copy") }
            }
        }
    }
}
