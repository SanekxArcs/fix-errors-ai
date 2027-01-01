package com.sanekxarcs.fixerrors.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.BuildConfig
import com.sanekxarcs.fixerrors.core.DiffOp
import com.sanekxarcs.fixerrors.core.DiffType
import com.sanekxarcs.fixerrors.data.Store
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/** One side of a diff: the original with removals marked, or the result with additions marked. */
fun diffSide(ops: List<DiffOp>, side: DiffType, mark: SpanStyle): AnnotatedString = buildAnnotatedString {
    for (op in ops) {
        if (op.type == DiffType.EQ) append(op.token)
        else if (op.type == side) withStyle(mark) { append(op.token) }
    }
}

// ── Small building blocks ────────────────────────────────────────────────────

class Option(val value: String, val label: String)

@Composable
fun Dropdown(
    label: String,
    options: List<Option>,
    selected: String,
    onSelect: (String) -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
) {
    var expanded by remember { mutableStateOf(false) }
    Column(modifier) {
        if (label.isNotEmpty()) {
            Text(label, style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(bottom = 4.dp))
        }
        Box {
            OutlinedButton(
                onClick = { expanded = true },
                enabled = enabled,
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(10.dp),
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp),
            ) {
                Text(
                    options.firstOrNull { it.value == selected }?.label ?: selected,
                    modifier = Modifier.weight(1f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    textAlign = TextAlign.Start,
                )
                Icon(Icons.Default.KeyboardArrowDown, contentDescription = null)
            }
            DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
                for (option in options) {
                    DropdownMenuItem(
                        text = { Text(option.label) },
                        onClick = {
                            expanded = false
                            onSelect(option.value)
                        },
                    )
                }
            }
        }
    }
}

/** All choices side by side, for a few with short names. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ButtonGroup(label: String, options: List<Option>, selected: String, onSelect: (String) -> Unit) {
    Column {
        Text(label, style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(bottom = 4.dp))
        SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
            options.forEachIndexed { index, option ->
                SegmentedButton(
                    selected = option.value == selected,
                    onClick = { onSelect(option.value) },
                    shape = SegmentedButtonDefaults.itemShape(index, options.size, RoundedCornerShape(10.dp)),
                    icon = {},
                ) { Text(option.label, maxLines = 1, overflow = TextOverflow.Ellipsis) }
            }
        }
    }
}

@Composable
fun SectionHeader(title: String, subtitle: String = "") {
    Column(Modifier.padding(top = 8.dp, bottom = 2.dp)) {
        Text(title, style = MaterialTheme.typography.titleMedium)
        if (subtitle.isNotEmpty()) {
            Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
fun SectionCard(content: @Composable ColumnScope.() -> Unit) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.45f)),
        shape = RoundedCornerShape(14.dp),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(12.dp), content = content)
    }
}

@Composable
fun SwitchRow(label: String, checked: Boolean, onChange: (Boolean) -> Unit, description: String = "") {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(end = 12.dp)) {
            Text(label, style = MaterialTheme.typography.bodyLarge)
            if (description.isNotEmpty()) {
                Text(description, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

/** A slider with its name and current value on one line above it. */
@Composable
fun SliderRow(label: String, value: Int, range: IntRange, valueText: String, onChange: (Int) -> Unit, step: Int = 1) {
    Column {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(label, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
            Muted(valueText)
        }
        Slider(
            value = value.toFloat(),
            onValueChange = { onChange((Math.round(it / step) * step).coerceIn(range.first, range.last)) },
            valueRange = range.first.toFloat()..range.last.toFloat(),
        )
    }
}

@Composable
fun Muted(text: String, modifier: Modifier = Modifier) {
    Text(text, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = modifier)
}

/** A small outlined label, like "Editable" or "Custom". */
@Composable
fun Tag(text: String, color: Color = MaterialTheme.colorScheme.onSurfaceVariant) {
    Surface(shape = RoundedCornerShape(50), border = BorderStroke(1.dp, color.copy(alpha = 0.5f)), color = Color.Transparent) {
        Text(text, style = MaterialTheme.typography.labelSmall, color = color, modifier = Modifier.padding(horizontal = 8.dp, vertical = 2.dp))
    }
}

@Composable
fun EmptyState(title: String, body: String) {
    Column(Modifier.fillMaxWidth().padding(vertical = 28.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Text(title, style = MaterialTheme.typography.titleSmall)
        Text(
            body,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
            modifier = Modifier.padding(top = 4.dp, start = 24.dp, end = 24.dp),
        )
    }
}

// ── Helpers ──────────────────────────────────────────────────────────────────

fun Context.copyText(text: String): Boolean = runCatching {
    val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
    clipboard.setPrimaryClip(ClipData.newPlainText("Fix Errors AI", text))
}.isSuccess

fun Context.pasteText(): String = runCatching {
    val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
    clipboard.primaryClip?.getItemAt(0)?.coerceToText(this)?.toString().orEmpty()
}.getOrDefault("")

fun Context.toast(message: String, long: Boolean = false) {
    Toast.makeText(applicationContext, message, if (long) Toast.LENGTH_LONG else Toast.LENGTH_SHORT).show()
}

fun Context.openUrl(url: String) {
    runCatching { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
}

fun formatDuration(totalMs: Long): String {
    val totalSeconds = totalMs / 1000.0
    if (totalSeconds < 60) return String.format(Locale.US, "%.1fs", totalSeconds)
    val minutes = (totalSeconds / 60).toInt()
    val seconds = Math.round(totalSeconds % 60)
    return "${minutes}m ${seconds}s"
}

/** 1500 as "1.5 s", 2000 as "2 s". */
fun silenceLabel(ms: Int): String = if (ms % 1000 == 0) "${ms / 1000} s" else "${ms / 1000.0} s"

/** "Just now" / "5 min ago" / "2 h ago" / "Yesterday" / short date. */
fun formatRelativeTime(iso: String, now: Instant = Instant.now()): String {
    val date = runCatching { Instant.parse(iso) }.getOrNull() ?: return ""
    val diffMs = now.toEpochMilli() - date.toEpochMilli()
    if (diffMs < 60_000) return "Just now"
    val minutes = diffMs / 60_000
    if (minutes < 60) return "$minutes min ago"
    val hours = minutes / 60
    if (hours < 24) return "$hours h ago"
    val zone = ZoneId.systemDefault()
    val day = date.atZone(zone).toLocalDate()
    val today = LocalDate.now(zone)
    if (day == today.minusDays(1)) return "Yesterday"
    val pattern = if (day.year == today.year) "MMM d" else "MMM d, yyyy"
    return day.format(DateTimeFormatter.ofPattern(pattern, Locale.getDefault()))
}

/**
 * Returns a function that saves the edit history and the mistakes dictionary to
 * a JSON file the user picks. Settings and the API key are never exported.
 */
@Composable
fun rememberExporter(): () -> Unit {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var pending by remember { mutableStateOf<Store.Export?>(null) }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        val export = pending
        pending = null
        if (uri != null && export != null) {
            scope.launch {
                val saved = withContext(Dispatchers.IO) {
                    runCatching {
                        context.contentResolver.openOutputStream(uri)?.use { it.write(export.json.toByteArray(Charsets.UTF_8)) }
                    }.isSuccess
                }
                context.toast(
                    if (saved) {
                        "Exported ${export.edits} edit${if (export.edits == 1) "" else "s"} and ${export.mistakes} mistake${if (export.mistakes == 1) "" else "s"}."
                    } else {
                        "Could not export. Please try again."
                    },
                    long = true,
                )
            }
        }
    }
    return {
        scope.launch {
            val export = Store.export(BuildConfig.VERSION_NAME)
            if (export == null) {
                context.toast("Nothing to export yet.")
            } else {
                pending = export
                runCatching { launcher.launch("fix-errors-ai-export-${LocalDate.now()}.json") }
                    .onFailure { context.toast("No app on this phone can save files.") }
            }
        }
    }
}
