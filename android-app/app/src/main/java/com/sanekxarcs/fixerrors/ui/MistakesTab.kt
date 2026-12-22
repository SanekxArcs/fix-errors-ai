package com.sanekxarcs.fixerrors.ui

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.ai.Processor
import com.sanekxarcs.fixerrors.core.Learning
import com.sanekxarcs.fixerrors.core.MistakeItem
import com.sanekxarcs.fixerrors.core.Mistakes
import com.sanekxarcs.fixerrors.core.TextOps.formatNumber
import com.sanekxarcs.fixerrors.data.MistakesSummary
import com.sanekxarcs.fixerrors.data.Store
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

private const val MISTAKES_SHOWN = 50

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MistakesTab() {
    val scope = rememberCoroutineScope()
    val storeVersion by Store.version.collectAsState()
    var mistakes by remember { mutableStateOf(Mistakes()) }
    var summary by remember { mutableStateOf<MistakesSummary?>(null) }
    var kind by remember { mutableStateOf("") }
    var asking by remember { mutableStateOf(false) }
    var summaryError by remember { mutableStateOf("") }
    var confirmReset by remember { mutableStateOf(false) }
    val export = rememberExporter()

    // The dictionary object is reused between loads, so the version is part of the state key.
    var loadedVersion by remember { mutableIntStateOf(-1) }
    LaunchedEffect(storeVersion) {
        mistakes = Store.mistakes()
        summary = Store.mistakesSummary
        loadedVersion = storeVersion
    }

    // Spacing fixes are counted but have no words to list, so no filter for them.
    val kinds = remember(loadedVersion) {
        Learning.KIND_LABELS.keys
            .filter { it != "spacing" && (mistakes.totals[it] ?: 0) > 0 }
            .sortedByDescending { mistakes.totals[it] ?: 0 }
    }
    val activeKind = if (kind in kinds) kind else ""
    val items = remember(loadedVersion, activeKind) { Learning.topMistakes(mistakes, MISTAKES_SHOWN, activeKind) }
    val learnedCount = mistakes.items.size

    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Mistakes", style = MaterialTheme.typography.headlineSmall)
        SectionHeader(
            "Frequent mistakes",
            if (mistakes.analyzed > 0) {
                "Learned from ${formatNumber(mistakes.analyzed.toLong())} “Fix spelling & grammar” edit${if (mistakes.analyzed == 1) "" else "s"}. Stays on this device."
            } else {
                "Learned from your “Fix spelling & grammar” edits. Stays on this device."
            },
        )

        if (kinds.size >= 2) {
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                val total = kinds.sumOf { mistakes.totals[it] ?: 0 }
                FilterChip(selected = activeKind.isEmpty(), onClick = { kind = "" }, label = { Text("All ${formatNumber(total.toLong())}") })
                for (item in kinds) {
                    FilterChip(
                        selected = activeKind == item,
                        onClick = { kind = item },
                        label = { Text("${Learning.KIND_LABELS[item]} ${formatNumber((mistakes.totals[item] ?: 0).toLong())}") },
                    )
                }
            }
        }

        if (items.isEmpty()) {
            EmptyState("No mistakes learned yet", "Run “Fix spelling & grammar” on your text. What gets corrected most often will show up here.")
        } else {
            for (item in items) MistakeCard(item)
        }

        SectionHeader("AI summary", "Sends your most frequent corrections (not your messages) to your AI provider and explains the patterns.")
        SectionCard {
            summary?.let { current ->
                Text(current.text, style = MaterialTheme.typography.bodyMedium)
                val written = formatRelativeTime(current.at)
                if (written.isNotEmpty()) Muted("Written ${written.lowercase()}.")
            }
            if (summaryError.isNotEmpty()) {
                Text(summaryError, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
            }
            OutlinedButton(
                enabled = !asking && learnedCount >= 3,
                onClick = {
                    scope.launch {
                        asking = true
                        summaryError = ""
                        try {
                            summary = Processor.summarizeMistakes()
                        } catch (cancel: CancellationException) {
                            throw cancel
                        } catch (failure: Exception) {
                            summaryError = failure.message ?: "Could not summarize your mistakes."
                        } finally {
                            asking = false
                        }
                    }
                },
            ) { Text(if (asking) "Asking the AI…" else if (summary != null) "Refresh summary" else "Explain my mistakes") }
            if (learnedCount < 3) Muted("Needs at least 3 learned corrections.")
        }

        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = export, modifier = Modifier.weight(1f)) { Text("Export") }
            Button(
                onClick = { confirmReset = true },
                enabled = mistakes.analyzed > 0 || learnedCount > 0,
                colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                modifier = Modifier.weight(1f),
            ) { Text("Reset mistakes") }
        }
    }

    if (confirmReset) {
        AlertDialog(
            onDismissRequest = { confirmReset = false },
            title = { Text("Forget all learned mistakes?") },
            text = { Text("Your edit history is kept.") },
            confirmButton = {
                TextButton(onClick = {
                    confirmReset = false
                    scope.launch { Store.resetMistakes() }
                }) { Text("Reset") }
            },
            dismissButton = { TextButton(onClick = { confirmReset = false }) { Text("Cancel") } },
        )
    }
}

private fun oneLine(text: String): String = text.replace(Regex("\\s+"), " ")

@Composable
private fun MistakeCard(item: MistakeItem) {
    val deleted = deletedStyle()
    val inserted = insertedStyle()
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(14.dp),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.45f)),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    buildAnnotatedString {
                        when {
                            item.from.isEmpty() -> {
                                append("Add ")
                                withStyle(inserted) { append(item.to) }
                            }
                            item.to.isEmpty() -> {
                                append("Remove ")
                                withStyle(deleted) { append(item.from) }
                            }
                            else -> {
                                withStyle(deleted) { append(item.from) }
                                append(" → ")
                                withStyle(inserted) { append(item.to) }
                            }
                        }
                    },
                    style = MaterialTheme.typography.bodyLarge,
                    modifier = Modifier.weight(1f),
                )
                Tag(Learning.KIND_LABELS[item.kind] ?: item.kind)
                Text("×${item.count}", style = MaterialTheme.typography.labelLarge)
            }
            item.example?.let { example ->
                Text(
                    buildAnnotatedString {
                        append("…" + oneLine(example.before))
                        if (example.del.isNotEmpty()) withStyle(deleted) { append(oneLine(example.del)) }
                        if (example.ins.isNotEmpty()) withStyle(inserted) { append(oneLine(example.ins)) }
                        append(oneLine(example.after) + "…")
                    },
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}
