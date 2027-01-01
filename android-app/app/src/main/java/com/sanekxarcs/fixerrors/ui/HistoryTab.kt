package com.sanekxarcs.fixerrors.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.core.DiffType
import com.sanekxarcs.fixerrors.core.HISTORY_LIMIT
import com.sanekxarcs.fixerrors.core.Learning
import com.sanekxarcs.fixerrors.core.TextOps.formatNumber
import com.sanekxarcs.fixerrors.data.HistoryEntry
import com.sanekxarcs.fixerrors.data.LifetimeStats
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.voice.VoiceEngines
import kotlinx.coroutines.launch

// The history can hold hundreds of edits; show them a page at a time.
private const val HISTORY_PAGE_SIZE = 30

@Composable
fun HistoryTab() {
    val scope = rememberCoroutineScope()
    val storeVersion by Store.version.collectAsState()
    var history by remember { mutableStateOf<List<HistoryEntry>>(emptyList()) }
    var stats by remember { mutableStateOf(LifetimeStats()) }
    var shown by remember { mutableIntStateOf(HISTORY_PAGE_SIZE) }
    var confirmClear by remember { mutableStateOf(false) }
    val export = rememberExporter()

    LaunchedEffect(storeVersion) {
        history = Store.history()
        stats = Store.lifetimeStats
    }

    // All-time stats include the entries that already aged out of the list.
    val totalCount = stats.count + history.size
    val totalTimeMs = stats.totalTimeMs + history.sumOf { it.responseTimeMs }
    val totalTokens = stats.totalTokens + history.sumOf { (it.tokens?.total ?: 0).toLong() }

    LazyColumn(
        Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item {
            Text("History", style = MaterialTheme.typography.headlineSmall)
            SectionHeader("All-time stats", "Totals across every edit you've made.")
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 6.dp)) {
                StatCard(formatNumber(totalCount), "Corrected", Modifier.weight(1f))
                StatCard(formatDuration(totalTimeMs), "Total time", Modifier.weight(1f))
                StatCard(formatNumber(totalTokens), "Tokens", Modifier.weight(1f))
            }
            SectionHeader("Recent edits", "Your last $HISTORY_LIMIT edits are kept, with the changes highlighted.")
        }

        if (history.isEmpty()) {
            item { EmptyState("No edits yet", "Fix some text with the floating button or on the Compose tab to see it here.") }
        } else {
            items(history.take(shown)) { entry -> HistoryCard(entry) }
            if (shown < history.size) {
                item {
                    OutlinedButton(onClick = { shown += HISTORY_PAGE_SIZE }, modifier = Modifier.fillMaxWidth()) {
                        Text("Show older edits")
                    }
                }
            }
        }

        item {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = export, modifier = Modifier.weight(1f)) { Text("Export") }
                Button(
                    onClick = { confirmClear = true },
                    enabled = history.isNotEmpty(),
                    colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                    modifier = Modifier.weight(1f),
                ) { Text("Clear history") }
            }
        }
    }

    if (confirmClear) {
        AlertDialog(
            onDismissRequest = { confirmClear = false },
            title = { Text("Clear history?") },
            text = { Text("The list of edits is removed. The all-time totals and the learned mistakes are kept.") },
            confirmButton = {
                TextButton(onClick = {
                    confirmClear = false
                    scope.launch { Store.clearHistory() }
                }) { Text("Clear") }
            },
            dismissButton = { TextButton(onClick = { confirmClear = false }) { Text("Cancel") } },
        )
    }
}

@Composable
private fun StatCard(value: String, label: String, modifier: Modifier = Modifier) {
    Surface(modifier = modifier, shape = RoundedCornerShape(12.dp), color = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.6f)) {
        Column(Modifier.padding(vertical = 12.dp, horizontal = 8.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Text(value, style = MaterialTheme.typography.titleMedium, maxLines = 1)
            Muted(label)
        }
    }
}

private class HistoryTexts(val original: AnnotatedString, val fixed: AnnotatedString)

// Shows the two texts with the differences highlighted. A rewrite (tone change,
// translation) has nothing in common to highlight and stays plain.
private fun historyTexts(entry: HistoryEntry, deleted: SpanStyle, inserted: SpanStyle): HistoryTexts {
    val result = if (entry.original != entry.fixed) Learning.extractCorrections(entry.original, entry.fixed) else null
    if (result == null || result.similarity < Learning.MIN_SIMILARITY) {
        return HistoryTexts(AnnotatedString(entry.original), AnnotatedString(entry.fixed))
    }
    return HistoryTexts(diffSide(result.ops, DiffType.DEL, deleted), diffSide(result.ops, DiffType.INS, inserted))
}

@Composable
private fun HistoryCard(entry: HistoryEntry) {
    val context = LocalContext.current
    val deleted = deletedStyle()
    val inserted = insertedStyle()
    val texts = remember(entry, deleted, inserted) { historyTexts(entry, deleted, inserted) }
    var expanded by remember(entry) { mutableStateOf(false) }
    val lines = if (expanded) Int.MAX_VALUE else 5

    Card(
        modifier = Modifier.fillMaxWidth().clickable { expanded = !expanded },
        shape = RoundedCornerShape(14.dp),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.45f)),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(Store.actionLabel(entry.action), style = MaterialTheme.typography.labelLarge, modifier = Modifier.weight(1f))
                Muted(formatRelativeTime(entry.timestamp))
            }
            val meta = buildList {
                entry.voiceEngine?.let { add(VoiceEngines.get(it).label) }
                if (entry.responseTimeMs > 0) add(formatDuration(entry.responseTimeMs))
                entry.tokens?.total?.let { add("${formatNumber(it.toLong())} tokens") }
            }
            if (meta.isNotEmpty() || !entry.applied) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    if (meta.isNotEmpty()) Muted(meta.joinToString(" · "))
                    if (!entry.applied) Tag(if (entry.applyError != null) "Not applied" else "Copied")
                }
            }
            // Dictation has no "before" text.
            if (entry.original.isNotEmpty()) {
                Text(texts.original, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = lines, overflow = TextOverflow.Ellipsis)
                HorizontalDivider()
            }
            Text(texts.fixed, style = MaterialTheme.typography.bodyMedium, maxLines = lines, overflow = TextOverflow.Ellipsis)
            Row {
                Spacer(Modifier.weight(1f))
                if (entry.original.isNotEmpty()) {
                    TextButton(onClick = {
                        if (context.copyText(entry.original)) context.toast("Copied.")
                    }) { Text("Copy original") }
                }
                TextButton(onClick = {
                    if (context.copyText(entry.fixed)) context.toast("Copied.")
                }) { Text("Copy result") }
            }
        }
    }
}
