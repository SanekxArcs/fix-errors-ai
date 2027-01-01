package com.sanekxarcs.fixerrors.ui

import android.app.StatusBarManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.net.Uri
import android.os.Build
import android.os.PowerManager
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.BuildConfig
import com.sanekxarcs.fixerrors.R
import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.core.DEFAULT_GEMINI_MODEL
import com.sanekxarcs.fixerrors.core.DEFAULT_LM_STUDIO_URL
import com.sanekxarcs.fixerrors.core.GEMINI_MODELS
import com.sanekxarcs.fixerrors.core.TextOps.formatNumber
import com.sanekxarcs.fixerrors.data.LimitProfile
import com.sanekxarcs.fixerrors.data.ModelLimits
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.service.ButtonTile
import com.sanekxarcs.fixerrors.service.FixAccessibilityService
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlin.math.ceil

private val PROVIDERS = listOf(Option("gemini", "Google Gemini"), Option("lmstudio", "LM Studio (local network)"))
private val FALLBACK_PROVIDERS = listOf(Option("none", "None")) + PROVIDERS

private fun geminiOptions(saved: String): List<Option> {
    val options = GEMINI_MODELS.map { Option(it.id, it.label) }
    return if (saved.isBlank() || options.any { it.value == saved }) options else options + Option(saved, "$saved (saved)")
}

@Composable
fun SettingsTab() {
    val context = LocalContext.current
    var settings by remember { mutableStateOf(Store.settings) }
    fun update(changed: Settings) {
        settings = changed
        Store.settings = changed
    }

    // The accessibility switch lives in system settings; check it while this screen is open.
    var serviceOn by remember { mutableStateOf(FixAccessibilityService.isEnabled(context)) }
    // On in the settings but not started by Android. Right after opening the app that is normal for a moment.
    var stopped by remember { mutableStateOf(false) }
    var hiddenUntil by remember { mutableLongStateOf(Store.hiddenUntil) }
    var batteryLimited by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        var missing = 0
        while (true) {
            serviceOn = FixAccessibilityService.isEnabled(context)
            missing = if (serviceOn && FixAccessibilityService.instance == null) missing + 1 else 0
            stopped = missing > 3
            hiddenUntil = Store.hiddenUntil
            // The button can be hidden in an app while this screen is open in the background.
            settings = Store.settings
            batteryLimited = (context.getSystemService(Context.POWER_SERVICE) as PowerManager).isIgnoringBatteryOptimizations(context.packageName).not()
            delay(1000)
        }
    }
    fun openSystem(intent: Intent) {
        runCatching { context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
            .onFailure { context.toast("This phone has no such settings screen.") }
    }

    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Settings", style = MaterialTheme.typography.headlineSmall)

        // ── Floating button ──────────────────────────────────────────────────
        SectionHeader("Floating button", "Fix text inside any app without leaving it.")
        SectionCard {
            if (stopped) {
                Text("Android has stopped the floating button", style = MaterialTheme.typography.titleSmall, color = MaterialTheme.colorScheme.error)
                Muted("It is switched on in the Accessibility settings, but it is not running. Switch “Fix Errors AI” off and on again there.")
                Button(onClick = { openSystem(Intent(android.provider.Settings.ACTION_ACCESSIBILITY_SETTINGS)) }) { Text("Open Accessibility settings") }
            } else if (serviceOn) {
                Text("The floating button is on.", color = successColor(), style = MaterialTheme.typography.bodyLarge)
            } else {
                Text("The floating button is off", style = MaterialTheme.typography.titleSmall)
                Muted(
                    "Turn on “Fix Errors AI” in the Accessibility settings. Android needs this permission so the app can " +
                        "read the text field you are typing in and write the corrected text back."
                )
                Button(onClick = {
                    runCatching {
                        context.startActivity(Intent(android.provider.Settings.ACTION_ACCESSIBILITY_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                    }
                }) { Text("Open Accessibility settings") }
                Muted(
                    "If the switch is greyed out as a “Restricted setting”: open App info below, tap the ⋮ menu in the " +
                        "top right corner and choose “Allow restricted settings”. Android asks for this once for apps " +
                        "installed from a file instead of Google Play."
                )
                OutlinedButton(onClick = {
                    runCatching {
                        context.startActivity(
                            Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${context.packageName}"))
                                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                        )
                    }
                }) { Text("Open App info") }
            }
            if (serviceOn && batteryLimited) {
                Muted("If the button disappears after a while, Android may be stopping the app to save battery. Find “Fix Errors AI” in the battery list and allow it to run in the background.")
                OutlinedButton(onClick = { openSystem(Intent(android.provider.Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) }) { Text("Open battery settings") }
            }
            val minutesHidden = ceil((hiddenUntil - System.currentTimeMillis()) / 60_000.0).toInt()
            if (minutesHidden > 0) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Hidden for $minutesHidden more min", modifier = Modifier.weight(1f))
                    TextButton(onClick = {
                        Store.hiddenUntil = 0
                        hiddenUntil = 0
                    }) { Text("Show now") }
                }
            }
            HorizontalDivider()
            SwitchRow(
                "Show the floating button",
                settings.bubbleEnabled,
                { update(settings.copy(bubbleEnabled = it)) },
                "Appears while a text field is focused or the keyboard is open.",
            )
            SwitchRow(
                "Use the whole field",
                settings.autoSelectAll,
                { update(settings.copy(autoSelectAll = it)) },
                "When nothing is selected, a tap fixes all the text in the field. Selected text always wins.",
            )
            Muted("Tap: fix spelling and grammar. Hold: all actions, review and Reply Assist. Drag: move the button, or drop it on a target at the bottom to hide it. Tap while it shows ✕: cancel. Tap while it shows ↶: undo.")
            Muted("Its size, shape and picture are under “Button look” below.")
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                OutlinedButton(onClick = {
                    context.getSystemService(StatusBarManager::class.java).requestAddTileService(
                        ComponentName(context, ButtonTile::class.java), context.getString(R.string.tile_label),
                        Icon.createWithResource(context, R.drawable.ic_bubble), context.mainExecutor,
                    ) { result ->
                        if (result == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED) context.toast("The tile is already in the quick settings.")
                    }
                }) { Text("Add a quick settings tile") }
            } else {
                Muted("There is also a quick settings tile that shows and hides the button: pull the panel down, tap the pencil and drag “${context.getString(R.string.tile_label)}” in.")
            }
            if (settings.hiddenApps.isNotEmpty()) {
                HorizontalDivider()
                Text("Hidden in these apps", style = MaterialTheme.typography.bodyLarge)
                for (app in settings.hiddenApps) {
                    val name = remember(app) {
                        runCatching { context.packageManager.run { getApplicationLabel(getApplicationInfo(app, 0)).toString() } }.getOrDefault(app)
                    }
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(name, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
                        TextButton(onClick = { update(settings.copy(hiddenApps = settings.hiddenApps - app)) }) { Text("Show again") }
                    }
                }
            }
        }

        // ── Provider ─────────────────────────────────────────────────────────
        SectionHeader("AI provider", "Choose where your text is processed.")
        SectionCard {
            Dropdown("Provider", PROVIDERS, settings.aiProvider, { update(settings.copy(aiProvider = it)) })
            if (settings.aiProvider == "gemini" || settings.fallbackProvider == "gemini") {
                ApiKeyField(settings.geminiApiKey) { update(settings.copy(geminiApiKey = it.trim())) }
            }
            if (settings.aiProvider == "gemini") {
                Dropdown("Primary model", geminiOptions(settings.geminiModel), settings.geminiModel, { update(settings.copy(geminiModel = it)) })
            } else {
                OutlinedTextField(
                    value = settings.lmStudioUrl,
                    onValueChange = { update(settings.copy(lmStudioUrl = it.trim())) },
                    label = { Text("Server URL") },
                    placeholder = { Text("http://192.168.1.20:1234") },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = settings.lmStudioModel,
                    onValueChange = { update(settings.copy(lmStudioModel = it.trim())) },
                    label = { Text("Model identifier") },
                    placeholder = { Text("e.g. qwen2.5-7b-instruct") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Muted(
                    "On a phone, “localhost” is the phone itself. Enter the address of the computer that runs LM Studio " +
                        "on your Wi-Fi network, and turn on “Serve on Local Network” in LM Studio."
                )
            }
        }

        AppearanceSection(settings, ::update)
        ButtonLookSection(settings, ::update)
        MessageSection(settings, ::update)
        VoiceSection(settings, ::update)

        // ── Advanced ─────────────────────────────────────────────────────────
        SectionHeader("Advanced", "Optional. The defaults work for most people.")
        SectionCard {
            Dropdown("Fallback provider", FALLBACK_PROVIDERS, settings.fallbackProvider, { update(settings.copy(fallbackProvider = it)) })
            when (settings.fallbackProvider) {
                "gemini" -> Dropdown(
                    "Fallback model",
                    geminiOptions(settings.geminiFallbackModel),
                    settings.geminiFallbackModel.ifBlank { DEFAULT_GEMINI_MODEL },
                    { update(settings.copy(geminiFallbackModel = it)) },
                )
                "lmstudio" -> {
                    OutlinedTextField(
                        value = settings.fallbackLmStudioUrl,
                        onValueChange = { update(settings.copy(fallbackLmStudioUrl = it.trim())) },
                        label = { Text("Fallback server URL") },
                        placeholder = { Text(DEFAULT_LM_STUDIO_URL) },
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = settings.fallbackLmStudioModel,
                        onValueChange = { update(settings.copy(fallbackLmStudioModel = it.trim())) },
                        label = { Text("Fallback model identifier") },
                        placeholder = { Text("Use the model loaded on the server") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
            val primary = AiClient.primaryTarget(settings)
            val fallback = AiClient.fallbackTarget(settings)
            if (fallback != null && fallback == primary) {
                Text(
                    "The fallback is the same model as the primary one, so it is never used. Choose another model.",
                    color = MaterialTheme.colorScheme.error,
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            Muted("Used when the primary model fails or reaches its budget. If custom budgets are enabled, configure the fallback budget too.")
            HorizontalDivider()
            var timeoutText by remember { mutableStateOf(settings.requestTimeoutSeconds.toString()) }
            OutlinedTextField(
                value = timeoutText,
                onValueChange = { value ->
                    timeoutText = value.filter(Char::isDigit).take(3)
                    timeoutText.toIntOrNull()?.takeIf { it in 1..300 }?.let { update(settings.copy(requestTimeoutSeconds = it)) }
                },
                label = { Text("Request timeout, seconds") },
                supportingText = { Text("How long one attempt may take before the fallback is tried. 1–300.") },
                singleLine = true,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                modifier = Modifier.fillMaxWidth(),
            )
        }

        LimitsSection(settings)

        // ── About ────────────────────────────────────────────────────────────
        SectionHeader("About", "Free and open source, made by one developer.")
        SectionCard {
            Muted(
                "Fix Errors AI fixes spelling, grammar and tone in any text field, using your own Gemini key or a local " +
                    "LM Studio model. Settings, prompts and history stay on this phone."
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = { context.openUrl("https://github.com/SanekxArcs/fix-errors-ai") }) { Text("GitHub") }
                OutlinedButton(onClick = { context.openUrl("https://pay.o-d.dev/?project=fix-errors-ai&lang=en") }) { Text("Leave a tip") }
            }
            TextButton(onClick = { context.openUrl("https://github.com/SanekxArcs/fix-errors-ai/blob/main/android-app/LICENSING.md") }) { Text("Licences") }
            Muted("Changes are saved automatically.")
        }

        // ── Updates ──────────────────────────────────────────────────────────
        SectionHeader("Updates", "New versions come from GitHub, not Google Play.")
        SectionCard { UpdateSection() }
        Spacer(Modifier.height(8.dp))
    }
}

@Composable
private fun ApiKeyField(value: String, onChange: (String) -> Unit) {
    val context = LocalContext.current
    var visible by remember { mutableStateOf(false) }
    if (value.isBlank()) {
        Text("Add your Gemini API key to get started", style = MaterialTheme.typography.titleSmall)
        Muted("Free from Google AI Studio, takes about a minute. Your key stays on this phone.")
        Button(onClick = { context.openUrl("https://aistudio.google.com/apikey") }) { Text("Get a free key") }
    }
    OutlinedTextField(
        value = value,
        onValueChange = onChange,
        label = { Text("Gemini API key") },
        placeholder = { Text("Paste your API key here") },
        singleLine = true,
        visualTransformation = if (visible) VisualTransformation.None else PasswordVisualTransformation(),
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
        trailingIcon = { TextButton(onClick = { visible = !visible }) { Text(if (visible) "Hide" else "Show") } },
        modifier = Modifier.fillMaxWidth(),
    )
}

private val LIMIT_FIELDS = listOf(
    "rpm" to "Requests / minute",
    "rpd" to "Requests / day",
    "tpm" to "Input tokens / minute",
    "tpd" to "Input tokens / day (optional)",
    "maxInputTokens" to "Max input / request",
    "maxOutputTokens" to "Max output / reply",
)

private fun LimitProfile.field(name: String): Long = when (name) {
    "rpm" -> rpm
    "rpd" -> rpd
    "tpm" -> tpm
    "tpd" -> tpd
    "maxInputTokens" -> maxInputTokens
    else -> maxOutputTokens
}

/** Optional personal budgets per model: requests and tokens per minute and per day. */
@Composable
private fun LimitsSection(settings: Settings) {
    val storeVersion by Store.version.collectAsState()

    val models = remember(settings) {
        val list = ArrayList<Option>()
        fun add(key: String, label: String) { if (list.none { it.value == key }) list.add(Option(key, label)) }
        for (option in geminiOptions(settings.geminiModel)) add(ModelLimits.key("gemini", option.value), option.label)
        if (settings.fallbackProvider == "gemini" && settings.geminiFallbackModel.isNotBlank()) {
            add(ModelLimits.key("gemini", settings.geminiFallbackModel), settings.geminiFallbackModel)
        }
        if (settings.aiProvider == "lmstudio") {
            add(ModelLimits.key("lmstudio", settings.lmStudioModel, settings.lmStudioUrl.ifBlank { DEFAULT_LM_STUDIO_URL }), "LM Studio: ${settings.lmStudioModel.ifBlank { "server default" }}")
        }
        if (settings.fallbackProvider == "lmstudio") {
            add(ModelLimits.key("lmstudio", settings.fallbackLmStudioModel, settings.fallbackLmStudioUrl.ifBlank { DEFAULT_LM_STUDIO_URL }), "LM Studio fallback: ${settings.fallbackLmStudioModel.ifBlank { "server default" }}")
        }
        list
    }
    val preferredKey = AiClient.primaryTarget(settings).let { ModelLimits.key(it.provider, it.model, it.url) }
    var chosenKey by remember { mutableStateOf(preferredKey) }
    val key = if (models.any { it.value == chosenKey }) chosenKey else preferredKey
    val local = key.startsWith("lmstudio:")

    val enabled = remember(storeVersion) { ModelLimits.budgetsEnabled() }
    val profile = remember(storeVersion, key) { Store.modelLimits[key] }
    val values = remember(key, profile) {
        mutableStateMapOf<String, String>().apply {
            for ((name, _) in LIMIT_FIELDS) {
                val saved = profile?.field(name)
                put(name, if (saved == null || (name == "tpd" && saved == 0L)) "" else saved.toString())
            }
        }
    }
    var automatic by remember(key) { mutableStateOf("") }
    var error by remember(key) { mutableStateOf("") }

    // Gemini publishes each model's input and output maximums; fill them in.
    LaunchedEffect(key, settings.geminiApiKey, enabled) {
        if (local) {
            automatic = "Local models use the context window configured in LM Studio."
            return@LaunchedEffect
        }
        if (settings.geminiApiKey.isBlank()) {
            automatic = "Add your Gemini API key to load model input/output limits automatically."
            return@LaunchedEffect
        }
        automatic = "Loading this model's input/output limits…"
        try {
            // Wait until the key is no longer being typed.
            delay(700)
            val caps = AiClient.geminiCaps(key.removePrefix("gemini:"), settings.geminiApiKey)
            automatic = "Automatic model limits: ${formatNumber(caps.inputTokenLimit)} input tokens · ${formatNumber(caps.outputTokenLimit)} output tokens."
            if (values["maxInputTokens"].isNullOrEmpty()) values["maxInputTokens"] = caps.inputTokenLimit.toString()
            if (values["maxOutputTokens"].isNullOrEmpty()) values["maxOutputTokens"] = caps.outputTokenLimit.toString()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: Exception) {
            automatic = failure.message ?: "Could not load model token limits."
        }
    }

    SectionHeader("Model limits & budgets", if (!enabled) "Off" else if (profile != null) "On" else "On · not set")
    SectionCard {
        SwitchRow(
            "Enable custom budget limits",
            enabled,
            { Store.modelLimitsEnabled = it },
            "Turn off to use models without setting personal budgets. Provider limits and rate-limit cooldowns still apply.",
        )
        Dropdown("Model to configure", models, key, { chosenKey = it })
        if (automatic.isNotEmpty()) Muted(automatic)
        Muted(
            if (local) {
                "Use personal budgets for your local server. Token usage is estimated conservatively from text size. " +
                    "Set max input below the loaded context window, leaving room for the output cap."
            } else {
                "For custom budgets, copy your project's rates from Google AI Studio (aistudio.google.com/rate-limit)."
            }
        )
        if (enabled) {
            for ((name, label) in LIMIT_FIELDS) {
                OutlinedTextField(
                    value = values[name].orEmpty(),
                    onValueChange = { values[name] = it.filter(Char::isDigit).take(15) },
                    label = { Text(label) },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        }

        val usage = ModelLimits.currentUsage(Store.modelUsage[key])
        val now = System.currentTimeMillis()
        Muted(
            (if (!enabled) "Custom budgets off — no setup required. " else if (profile != null) "Budget saved. " else "Budget not configured — requests are blocked while enabled. ") +
                "This minute: ${usage.entries.size} requests · ${formatNumber(usage.entries.sumOf { it.tokens })} input tokens. " +
                "Today: ${usage.requestsDay} requests · ${formatNumber(usage.tokensDay)} input tokens." +
                (if (usage.cooldownUntil > now) " Cooling down for ${ceil((usage.cooldownUntil - now) / 1000.0).toLong()} seconds." else "")
        )
        Muted(
            "Counts cover this app on this phone only, including prompts and context. Other apps may share your project " +
                "quota. Daily budgets reset at midnight Pacific time. Failed attempts count too."
        )
        if (error.isNotEmpty()) Text(error, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
        if (enabled) {
            Button(onClick = {
                val numbers = LIMIT_FIELDS.associate { (name, _) ->
                    val text = values[name].orEmpty()
                    name to (if (text.isEmpty() && name == "tpd") 0L else text.toLongOrNull())
                }
                val invalid = numbers.any { (name, value) -> value == null || value < (if (name == "tpd") 0 else 1) }
                if (invalid) {
                    error = "Enter positive whole numbers. Daily input tokens can be blank or zero."
                } else {
                    error = ""
                    Store.modelLimits = Store.modelLimits + (key to LimitProfile(
                        rpm = numbers.getValue("rpm")!!, tpm = numbers.getValue("tpm")!!, rpd = numbers.getValue("rpd")!!,
                        tpd = numbers.getValue("tpd")!!, maxInputTokens = numbers.getValue("maxInputTokens")!!,
                        maxOutputTokens = numbers.getValue("maxOutputTokens")!!,
                    ))
                }
            }) { Text("Save custom budget") }
        }
    }
}
