package com.sanekxarcs.fixerrors.ui

import androidx.compose.foundation.layout.*
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.ai.Processor
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.core.TextOps
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.data.Tokens
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/** What the user accepted in the review panel. */
class ReviewDone(val sourceText: String, val resultText: String, val action: String, val tokens: Tokens?, val responseTimeMs: Long)

/** A result that was already generated before the panel opened. */
class ReviewPreset(val action: String, val resultText: String, val tokens: Tokens?, val responseTimeMs: Long)

private class ResultMeta(val tokens: Tokens?, val responseTimeMs: Long, val action: String, val sourceText: String)

private enum class Tone { NEUTRAL, GOOD, BAD }

@Composable
private fun toneColor(tone: Tone): Color = when (tone) {
    Tone.GOOD -> successColor()
    Tone.BAD -> MaterialTheme.colorScheme.error
    Tone.NEUTRAL -> MaterialTheme.colorScheme.onSurfaceVariant
}

/**
 * Your text, an editable result, and a choice of action. The same panel is the
 * Compose tab of the app and the "Review before applying" step over other apps.
 *
 * @param onDone runs after the result was copied; returns a status line to show, or null when the panel closes.
 */
@Composable
fun ReviewPanel(
    initialText: String,
    onDone: suspend (ReviewDone) -> String?,
    modifier: Modifier = Modifier,
    initialAction: String = Actions.FIX_GRAMMAR,
    preset: ReviewPreset? = null,
    autoRun: Boolean = false,
    doneLabel: String = "Done & copy",
    showPaste: Boolean = false,
    onClose: (() -> Unit)? = null,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    var source by rememberSaveable { mutableStateOf(initialText) }
    var result by rememberSaveable { mutableStateOf(preset?.resultText ?: "") }
    var action by rememberSaveable { mutableStateOf(preset?.action ?: initialAction) }
    var processing by remember { mutableStateOf(false) }
    var applying by remember { mutableStateOf(false) }
    var meta by remember {
        mutableStateOf(preset?.let { ResultMeta(it.tokens, it.responseTimeMs, it.action, initialText) })
    }
    var badge by remember { mutableStateOf(if (preset != null) "Editable" to Tone.GOOD else "Ready" to Tone.NEUTRAL) }
    var status by remember {
        mutableStateOf(if (preset != null) "Ready. Make any final changes, then copy it." to Tone.GOOD else "" to Tone.NEUTRAL)
    }
    var job by remember { mutableStateOf<Job?>(null) }

    val options = remember(action) {
        val known = Store.actions.filter { it.id != Actions.REPLY_ASSIST }.map { Option(it.id, Store.actionLabel(it.id)) }
        // Reply Assist needs its context step, and a deleted action is not in the list,
        // but a result made with either can still be reviewed here.
        if (known.any { it.value == action }) known else known + Option(action, Store.actionLabel(action))
    }

    fun generate() {
        if (source.isBlank()) {
            status = "Add or paste some text above to begin." to Tone.BAD
            return
        }
        job?.cancel()
        job = scope.launch {
            processing = true
            meta = null
            badge = "Processing" to Tone.NEUTRAL
            status = "Working on your text…" to Tone.NEUTRAL
            val sourceText = source
            val actionId = action
            try {
                val generated = Processor.generate(sourceText, actionId)
                result = generated.text
                meta = ResultMeta(generated.tokens, generated.responseTimeMs, actionId, sourceText)
                badge = "Editable" to Tone.GOOD
                status = "Ready. Make any final changes, then apply it." to Tone.GOOD
            } catch (error: CancellationException) {
                badge = "Ready" to Tone.NEUTRAL
                status = "Processing cancelled." to Tone.NEUTRAL
                throw error
            } catch (error: Exception) {
                badge = "Try again" to Tone.BAD
                status = (error.message ?: "Something went wrong. Please try again.") to Tone.BAD
            } finally {
                processing = false
            }
        }
    }

    LaunchedEffect(Unit) {
        if (autoRun && preset == null && source.isNotBlank()) generate()
    }

    Column(modifier, verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Dropdown(
            label = "Editing action",
            options = options,
            selected = action,
            enabled = !processing,
            onSelect = {
                action = it
                if (source.isNotBlank()) generate()
            },
        )

        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Your text", style = MaterialTheme.typography.labelLarge, modifier = Modifier.weight(1f))
                if (showPaste) {
                    TextButton(
                        onClick = {
                            val pasted = context.pasteText()
                            if (pasted.isBlank()) context.toast("The clipboard has no text.") else source = pasted
                        },
                        enabled = !processing,
                    ) { Text("Paste") }
                    TextButton(
                        onClick = {
                            source = ""
                            result = ""
                            meta = null
                            badge = "Ready" to Tone.NEUTRAL
                            status = "" to Tone.NEUTRAL
                        },
                        enabled = !processing && (source.isNotEmpty() || result.isNotEmpty()),
                    ) { Text("Clear") }
                }
                Muted("${TextOps.formatNumber(source.length.toLong())} characters")
            }
            OutlinedTextField(
                value = source,
                onValueChange = { source = it },
                enabled = !processing,
                placeholder = { Text("Type or paste text to refine…") },
                minLines = 3,
                maxLines = 8,
                modifier = Modifier.fillMaxWidth(),
            )
        }

        Column {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(bottom = 4.dp)) {
                Text("Improved version", style = MaterialTheme.typography.labelLarge)
                Spacer(Modifier.width(8.dp))
                Tag(badge.first, toneColor(badge.second))
                Spacer(Modifier.weight(1f))
                Muted("${TextOps.formatNumber(result.length.toLong())} characters")
            }
            OutlinedTextField(
                value = result,
                onValueChange = { result = it },
                placeholder = { Text("Your refined text will appear here…") },
                minLines = 4,
                maxLines = 10,
                modifier = Modifier.fillMaxWidth(),
            )
        }

        if (status.first.isNotEmpty()) {
            Text(status.first, style = MaterialTheme.typography.bodySmall, color = toneColor(status.second))
        }

        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            if (onClose != null) {
                TextButton(onClick = {
                    job?.cancel()
                    onClose()
                }) { Text("Cancel") }
            }
            Spacer(Modifier.weight(1f))
            if (processing) {
                OutlinedButton(onClick = { job?.cancel() }) {
                    CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp)
                    Spacer(Modifier.width(8.dp))
                    Text("Stop")
                }
            } else {
                OutlinedButton(onClick = { generate() }) {
                    Icon(Icons.Default.Refresh, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(if (badge.second == Tone.BAD) "Try again" else if (meta == null) "Generate" else "Regenerate")
                }
            }
            Button(
                enabled = !processing && !applying && meta != null && result.isNotBlank(),
                onClick = {
                    val accepted = meta ?: return@Button
                    scope.launch {
                        applying = true
                        try {
                            if (!context.copyText(result)) throw Exception("Could not copy the result. Select it above and copy it manually.")
                            val message = onDone(ReviewDone(accepted.sourceText, result, accepted.action, accepted.tokens, accepted.responseTimeMs))
                            if (message != null) {
                                badge = "Applied" to Tone.GOOD
                                status = message to Tone.GOOD
                            }
                        } catch (error: CancellationException) {
                            throw error
                        } catch (error: Exception) {
                            status = (error.message ?: "Could not apply the result.") to Tone.BAD
                        } finally {
                            applying = false
                        }
                    }
                },
            ) { Text(if (applying) "Applying…" else doneLabel) }
        }
    }
}
