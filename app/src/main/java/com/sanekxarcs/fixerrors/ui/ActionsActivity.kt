package com.sanekxarcs.fixerrors.ui

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.ai.ModelOverride
import com.sanekxarcs.fixerrors.ai.Processor
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.core.GEMINI_MODELS
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.service.FixAccessibilityService
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/**
 * The panel that slides up over another app. It is opened by holding the
 * floating button, from the text selection menu of other apps, or by sharing
 * text to Fix Errors AI.
 */
class ActionsActivity : ComponentActivity() {

    companion object {
        const val EXTRA_MODE = "mode"
        const val EXTRA_SINK = "sink"

        const val MODE_MENU = "menu"
        const val MODE_REVIEW = "review"
        const val MODE_RETRY = "retry"
        const val MODE_FIX = "fix"

        /** The result goes back into the text field the floating button was used on. */
        const val SINK_FIELD = "field"

        /** The result is returned to the app whose selection menu opened this panel. */
        const val SINK_PROCESS = "process"

        /** There is nowhere to write to: the result is copied. */
        const val SINK_CLIPBOARD = "clipboard"
    }

    private class Request(val mode: String, val sink: String, val text: String)

    private sealed interface Screen {
        data object Menu : Screen
        data class Working(val label: String) : Screen
        data object Reply : Screen
        data class Review(val action: String, val autoRun: Boolean, val preset: ReviewPreset?) : Screen
        data class Failed(val message: String, val retryable: Boolean) : Screen
        data object Retry : Screen
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        Store.init(applicationContext)
        val request = readRequest()
        setContent {
            FixTheme(systemBars = false) {
                Flow(request)
            }
        }
    }

    private fun readRequest(): Request = when (intent.action) {
        Intent.ACTION_PROCESS_TEXT -> {
            val text = intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT)?.toString().orEmpty()
            val readOnly = intent.getBooleanExtra(Intent.EXTRA_PROCESS_TEXT_READONLY, false)
            val fixNow = intent.component?.className?.endsWith("FixNowAlias") == true
            Request(if (fixNow) MODE_FIX else MODE_MENU, if (readOnly) SINK_CLIPBOARD else SINK_PROCESS, text)
        }
        Intent.ACTION_SEND -> Request(MODE_REVIEW, SINK_CLIPBOARD, intent.getStringExtra(Intent.EXTRA_TEXT).orEmpty())
        else -> {
            val sink = intent.getStringExtra(EXTRA_SINK) ?: SINK_CLIPBOARD
            val text = if (sink == SINK_FIELD) FixAccessibilityService.instance?.menuText().orEmpty() else ""
            Request(intent.getStringExtra(EXTRA_MODE) ?: MODE_REVIEW, sink, text)
        }
    }

    /** Leaves the panel for the app itself, on one of its tabs. */
    private fun openApp(tab: Int) {
        val intent = Intent(this, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)
            .putExtra(MainActivity.EXTRA_TAB, tab)
        runCatching { startActivity(intent) }
            .onFailure { toast("Could not open Fix Errors AI.", long = false) }
        finish()
    }

    private fun finishWithText(text: String) {
        setResult(Activity.RESULT_OK, Intent().putExtra(Intent.EXTRA_PROCESS_TEXT, text))
        finish()
    }

    @Composable
    private fun Flow(request: Request) {
        val scope = rememberCoroutineScope()
        val service = FixAccessibilityService.instance
        var job by remember { mutableStateOf<Job?>(null) }
        var lastAction by remember { mutableStateOf(Actions.FIX_GRAMMAR) }
        var lastContext by remember { mutableStateOf("") }
        var screen by remember {
            mutableStateOf<Screen>(
                when {
                    request.mode == MODE_RETRY -> Screen.Retry
                    request.mode == MODE_FIX && request.text.isNotBlank() -> Screen.Working("Starting…")
                    request.mode == MODE_MENU && request.text.isNotBlank() -> Screen.Menu
                    else -> Screen.Review(Actions.FIX_GRAMMAR, autoRun = request.text.isNotBlank(), preset = null)
                }
            )
        }

        // Runs one action without a review step.
        fun runDirect(action: String, context: String = "", override: ModelOverride? = null) {
            if (request.sink == SINK_FIELD) {
                // The service owns the text field: it shows progress next to the
                // floating button and writes the result once this panel is gone.
                if (override != null) service?.retryWith(override) else service?.runOnTarget(action, context)
                finish()
                return
            }
            lastAction = action
            lastContext = context
            job?.cancel()
            job = scope.launch {
                screen = Screen.Working(
                    if (action == Actions.TRANSLIT) "Fixing the layout…"
                    else "Waiting for ${AiClient.firstProviderName(Store.settings, override)}…"
                )
                try {
                    val generated = Processor.generate(request.text, action, context, override) { fallback ->
                        screen = Screen.Working("Trying ${fallback.displayName} fallback…")
                    }
                    if (request.sink == SINK_PROCESS) {
                        Processor.record(request.text, generated.text, action, true, null, generated.tokens, generated.responseTimeMs)
                        val message = Processor.doneMessage(action, request.text, generated.text)
                        // The styled message of the floating button when it is on, a plain toast otherwise.
                        service?.showMessage(message) ?: toast(message, long = true)
                        finishWithText(generated.text)
                    } else {
                        // Nothing to write into, so show the result for copying.
                        screen = Screen.Review(action, false, ReviewPreset(action, generated.text, generated.tokens, generated.responseTimeMs))
                    }
                } catch (error: CancellationException) {
                    throw error
                } catch (error: Exception) {
                    screen = Screen.Failed(error.message ?: "Something went wrong while processing your text.", AiClient.isRetryable(error))
                }
            }
        }

        LaunchedEffect(Unit) {
            if (request.mode == MODE_FIX && request.text.isNotBlank()) runDirect(Actions.FIX_GRAMMAR)
        }

        val close: () -> Unit = {
            job?.cancel()
            finish()
        }

        Sheet(onDismiss = close) {
            when (val current = screen) {
                is Screen.Menu -> MenuScreen(
                    text = request.text,
                    onUndo = if (request.sink == SINK_FIELD && service?.canUndo() == true) {
                        {
                            service.undoFromMenu()
                            finish()
                        }
                    } else null,
                    onReview = { screen = Screen.Review(Actions.FIX_GRAMMAR, true, null) },
                    onReply = { screen = Screen.Reply },
                    onAction = { runDirect(it) },
                    onOpenApp = { openApp(MainActivity.TAB_PROMPTS) },
                    onSettings = { openApp(MainActivity.TAB_SETTINGS) },
                )

                is Screen.Working -> Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.5.dp)
                        Spacer(Modifier.width(12.dp))
                        Text(current.label, style = MaterialTheme.typography.bodyLarge)
                    }
                    Row {
                        Spacer(Modifier.weight(1f))
                        TextButton(onClick = close) { Text("Cancel") }
                    }
                }

                is Screen.Reply -> ReplyScreen(
                    text = request.text,
                    onCancel = close,
                    onRefine = { context -> runDirect(Actions.REPLY_ASSIST, context) },
                )

                is Screen.Review -> {
                    SheetTitle("Review text", "Refine, review, then copy or apply.", onSettings = { openApp(MainActivity.TAB_SETTINGS) })
                    ReviewPanel(
                        initialText = request.text,
                        initialAction = current.action,
                        preset = current.preset,
                        autoRun = current.autoRun,
                        doneLabel = if (request.sink == SINK_CLIPBOARD) "Done & copy" else "Apply & copy",
                        showPaste = request.text.isEmpty(),
                        onClose = close,
                        onDone = { done ->
                            when (request.sink) {
                                SINK_FIELD -> service?.applyReviewed(done.sourceText, done.resultText, done.action, done.tokens, done.responseTimeMs)
                                SINK_PROCESS -> {
                                    Processor.record(done.sourceText, done.resultText, done.action, true, null, done.tokens, done.responseTimeMs)
                                    setResult(Activity.RESULT_OK, Intent().putExtra(Intent.EXTRA_PROCESS_TEXT, done.resultText))
                                }
                                else -> {
                                    Processor.record(done.sourceText, done.resultText, done.action, false, null, done.tokens, done.responseTimeMs)
                                    toast("Copied to your clipboard. Paste it where you need it.", long = true)
                                }
                            }
                            finish()
                            null
                        },
                    )
                }

                is Screen.Failed -> Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    SheetTitle("Could not finish", "Your text was left unchanged.")
                    Text(current.message, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodyMedium)
                    Button(onClick = { runDirect(lastAction, lastContext) }, modifier = Modifier.fillMaxWidth()) { Text("Try again") }
                    // Busy or slow: another model often works straight away.
                    if (current.retryable) {
                        OutlinedButton(onClick = { screen = Screen.Retry }, modifier = Modifier.fillMaxWidth()) { Text("Try another model") }
                    }
                    TextButton(onClick = close, modifier = Modifier.align(Alignment.End)) { Text("Close") }
                }

                is Screen.Retry -> RetryScreen(
                    onCancel = close,
                    onPick = { override -> runDirect(lastAction, lastContext, override) },
                )
            }
        }
    }
}

/** A bottom sheet drawn over the app underneath. Tapping outside closes it. */
@Composable
private fun Sheet(onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    Box(
        Modifier
            .fillMaxSize()
            .background(Color(0x66000000))
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onDismiss)
            .statusBarsPadding(),
        contentAlignment = Alignment.BottomCenter,
    ) {
        Surface(
            modifier = Modifier
                .fillMaxWidth()
                .navigationBarsPadding()
                .imePadding(),
            shape = RoundedCornerShape(topStart = 22.dp, topEnd = 22.dp),
            tonalElevation = 2.dp,
        ) {
            Column(
                Modifier
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 18.dp, vertical = 16.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
                content = content,
            )
        }
    }
}

@Composable
private fun SheetTitle(title: String, subtitle: String, onSettings: (() -> Unit)? = null) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleMedium)
            Muted(subtitle)
        }
        if (onSettings != null) {
            IconButton(onClick = onSettings) { Icon(Icons.Default.Settings, contentDescription = "Settings") }
        }
    }
}

@Composable
private fun TextPreview(text: String) {
    Surface(shape = RoundedCornerShape(10.dp), color = MaterialTheme.colorScheme.surfaceVariant, modifier = Modifier.fillMaxWidth()) {
        Text(
            text.trim(),
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
        )
    }
}

@Composable
private fun MenuItem(label: String, onClick: () -> Unit) {
    Text(
        label,
        style = MaterialTheme.typography.bodyLarge,
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(horizontal = 6.dp, vertical = 12.dp),
    )
}

@Composable
private fun MenuScreen(text: String, onUndo: (() -> Unit)?, onReview: () -> Unit, onReply: () -> Unit, onAction: (String) -> Unit, onOpenApp: () -> Unit, onSettings: () -> Unit) {
    SheetTitle("AI Text Tools", "Pick what to do with this text.", onSettings)
    TextPreview(text)
    Column {
        if (onUndo != null) MenuItem("Undo the last change", onUndo)
        MenuItem("Review before applying…", onReview)
        HorizontalDivider()
        // The user's own list, in their order: Settings → Prompts.
        for (action in Store.actions) {
            val label = Store.actionLabel(action.id)
            if (action.id == Actions.REPLY_ASSIST) MenuItem("$label…", onReply) else MenuItem(label) { onAction(action.id) }
        }
        HorizontalDivider()
        MenuItem("Open the app to edit prompts", onOpenApp)
    }
}

@Composable
private fun ReplyScreen(text: String, onCancel: () -> Unit, onRefine: (String) -> Unit) {
    var context by remember { mutableStateOf("") }
    SheetTitle("Reply Assist", "Refine the selected text in context.")
    Text("Refining", style = MaterialTheme.typography.labelLarge)
    TextPreview(text)
    Text("Context (optional)", style = MaterialTheme.typography.labelLarge)
    OutlinedTextField(
        value = context,
        onValueChange = { context = it },
        placeholder = { Text("Paste conversation, describe tone, or add instructions…") },
        minLines = 3,
        maxLines = 8,
        modifier = Modifier.fillMaxWidth(),
    )
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Spacer(Modifier.weight(1f))
        TextButton(onClick = onCancel) { Text("Cancel") }
        Button(onClick = { onRefine(context.trim()) }) { Text("Refine") }
    }
}

@Composable
private fun RetryScreen(onCancel: () -> Unit, onPick: (ModelOverride) -> Unit) {
    val settings = Store.settings
    SheetTitle("Retry with another model", "The model was busy or too slow. Pick a different one.")
    Column {
        for (model in GEMINI_MODELS) {
            MenuItem(model.label) { onPick(ModelOverride.Gemini(model.id)) }
        }
        if (settings.aiProvider == "lmstudio" || settings.fallbackProvider == "lmstudio") {
            HorizontalDivider()
            MenuItem("LM Studio (configured local model)") { onPick(ModelOverride.LmStudio) }
        }
    }
    Row {
        Spacer(Modifier.weight(1f))
        TextButton(onClick = onCancel) { Text("Cancel") }
    }
}
