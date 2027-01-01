package com.sanekxarcs.fixerrors.ui

import android.content.Intent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.voice.Voice
import com.sanekxarcs.fixerrors.voice.VoiceEngine
import com.sanekxarcs.fixerrors.voice.VoiceEngines

// The part of "Voice input" about what writes the speech down, and the offline models.

private val ENGINES = VoiceEngines.ALL.map { Option(it.id, it.label) }
private val LANGUAGES = VoiceEngines.LANGUAGES.map { Option(it.code, it.label) }

@Composable
fun VoiceEngineSettings(settings: Settings, update: (Settings) -> Unit) {
    val context = LocalContext.current
    val downloads by Voice.downloads.collectAsState()
    val engine = VoiceEngines.get(settings.voiceEngine)

    Dropdown("Speech recognition", ENGINES, engine.id, { update(settings.copy(voiceEngine = it)) })
    if (engine.isLocal && !Voice.isReady(engine)) {
        Text(
            if (Voice.missing(engine) == null) "Download its model below before you use it." else "It does not work here. Choose another one.",
            color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
    }
    if (engine.id == VoiceEngines.TINY_ASR) {
        Dropdown("Spoken language", LANGUAGES, VoiceEngines.language(settings.voiceLanguage).code, { update(settings.copy(voiceLanguage = it)) })
        Muted("You can also change it on the message while you are recording.")
    }
    for (offline in VoiceEngines.ALL.filter { it.isLocal }) ModelRow(offline, downloads[offline.id])
    OutlinedButton(
        enabled = Voice.canCompare(),
        onClick = { context.startActivity(Intent(context, VoiceCompareActivity::class.java)) },
    ) { Text("Compare on the last recording") }
    Muted("Writes your last dictation down with every engine that is ready, also with Gemini when there is a key.")
}

@Composable
private fun ModelRow(engine: VoiceEngine, download: Voice.Download?) {
    val installed = Voice.models.isInstalled(engine)
    val missing = Voice.missing(engine)
    val share = download?.share
    val size = "${(engine.downloadSize + 500_000) / 1_000_000} MB"
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(engine.label, style = MaterialTheme.typography.bodyLarge)
            when {
                share != null -> {
                    Muted("Downloading ${(share * 100).toInt()}% of $size")
                    LinearProgressIndicator(progress = { share }, modifier = Modifier.fillMaxWidth())
                }
                download?.error != null -> Text(download.error, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                missing != null -> Muted(missing)
                else -> Muted((if (installed) "Downloaded, " else "Not downloaded, ") + "$size. ${engine.description}")
            }
        }
        when {
            share != null -> TextButton(onClick = { Voice.cancelDownload(engine) }) { Text("Cancel") }
            installed -> TextButton(onClick = { Voice.delete(engine) }) { Text("Delete") }
            missing == null -> TextButton(onClick = { Voice.download(engine) }) { Text("Download") }
        }
    }
}
