package com.sanekxarcs.fixerrors.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sanekxarcs.fixerrors.R
import com.sanekxarcs.fixerrors.core.DEFAULT_GEMINI_MODEL
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.service.FixAccessibilityService
import com.sanekxarcs.fixerrors.service.Look
import com.sanekxarcs.fixerrors.service.VoiceRecorder
import com.sanekxarcs.fixerrors.voice.VoiceEngines
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

// The parts of the Settings tab about looks: theme, floating button, result
// message, and the voice input switch.

private val MODES = listOf(Option("system", "Same as the phone"), Option("light", "Light"), Option("dark", "Dark"))

@Composable
fun AppearanceSection(settings: Settings, update: (Settings) -> Unit) {
    val themes = remember {
        THEMES.map { Option(it.id, it.label) } +
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) listOf(Option(THEME_DYNAMIC, "Material You (wallpaper colours)")) else emptyList()
    }
    SectionHeader("Appearance", "Colours of the app and of the panel over other apps.")
    SectionCard {
        Dropdown("Theme", themes, settings.theme, { update(settings.copy(theme = it)) })
        Dropdown("Light or dark", MODES, settings.themeMode, { update(settings.copy(themeMode = it)) })
    }
}

private val SHAPES = listOf(Option("circle", "Circle"), Option("rounded", "Rounded square"), Option("square", "Square"))
private val ICONS = listOf(
    Option("logo", "Fix Errors AI logo"),
    Option("check", "Check mark (first version)"),
    Option("custom", "My own picture"),
)

private val MIC_SIDES = listOf(
    Option("left", "Left"),
    Option("right", "Right"),
    Option("top", "Top"),
    Option("bottom", "Bottom"),
)
private val VERTICAL_SIDES = setOf("bottom", "top")

@Composable
fun ButtonLookSection(settings: Settings, update: (Settings) -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val current by rememberUpdatedState(settings)
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) {
            scope.launch {
                val saved = withContext(Dispatchers.IO) { Look.saveCustomIcon(context, uri) }
                if (saved) update(current.copy(bubbleIcon = "custom", bubbleIconStamp = System.currentTimeMillis()))
                else context.toast("Could not read that picture. Try another one.")
            }
        }
    }
    fun pick() {
        runCatching { picker.launch("image/*") }.onFailure { context.toast("No app on this phone can pick pictures.") }
    }

    SectionHeader("Button look", "Size, shape and picture of the floating button.")
    SectionCard {
        Box(
            Modifier
                .fillMaxWidth()
                .height(if (settings.voiceEnabled && settings.micSide in VERTICAL_SIDES) maxOf(128, settings.bubbleSize * 2 + 32).dp else 128.dp)
                .clip(RoundedCornerShape(10.dp))
                .background(MaterialTheme.colorScheme.surfaceContainerHighest),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                "The quick brown fox jumps over the lazy dog. ".repeat(6),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(10.dp),
            )
            val buttons: @Composable () -> Unit = {
                val micFirst = settings.micSide == "top" || settings.micSide == "left"
                if (settings.voiceEnabled && micFirst) ButtonPreview(settings, mic = true)
                ButtonPreview(settings, mic = false)
                if (settings.voiceEnabled && !micFirst) ButtonPreview(settings, mic = true)
            }
            if (settings.micSide in VERTICAL_SIDES) Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { buttons() }
            else Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { buttons() }
        }
        SliderRow("Size", settings.bubbleSize, Settings.BUBBLE_SIZES, "${settings.bubbleSize} dp", { update(settings.copy(bubbleSize = it)) }, step = 2)
        SliderRow("Opacity", settings.bubbleOpacity, Settings.BUBBLE_OPACITIES, "${settings.bubbleOpacity}%", { update(settings.copy(bubbleOpacity = it)) }, step = 5)
        Dropdown("Shape", SHAPES, settings.bubbleShape, { update(settings.copy(bubbleShape = it)) })
        Dropdown("Picture", ICONS, settings.bubbleIcon, {
            // "My own picture" needs a picture first.
            if (it == "custom" && !Look.customIconFile(context).exists()) pick() else update(settings.copy(bubbleIcon = it))
        })
        if (settings.voiceEnabled) {
            ButtonGroup("Microphone position", MIC_SIDES, settings.micSide, { update(settings.copy(micSide = it)) })
            Muted("Goes to the opposite side when there is no room on the screen.")
        }
        SwitchRow("Stick to the edge", settings.bubbleSnap, { update(settings.copy(bubbleSnap = it)) }, "Moves to the nearer side of the screen when you let go.")
        SwitchRow("Shrink when not used", settings.bubbleShrink, { update(settings.copy(bubbleShrink = it)) }, "Gets small and pale after a few seconds, so it covers less text. A tap still works.")
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (settings.bubbleIcon == "custom") OutlinedButton(onClick = { pick() }) { Text("Choose another picture") }
            val defaults = Settings()
            TextButton(
                enabled = settings.bubbleSize != defaults.bubbleSize || settings.bubbleOpacity != defaults.bubbleOpacity ||
                    settings.bubbleShape != defaults.bubbleShape || settings.bubbleIcon != defaults.bubbleIcon,
                onClick = {
                    update(settings.copy(bubbleSize = defaults.bubbleSize, bubbleOpacity = defaults.bubbleOpacity, bubbleShape = defaults.bubbleShape, bubbleIcon = defaults.bubbleIcon))
                },
            ) { Text("Reset the look") }
        }
        Muted("A picture is cropped to the shape. One with a transparent background keeps it.")
    }
}

/** The floating button (or the microphone next to it) as the service draws it. */
@Composable
private fun ButtonPreview(settings: Settings, mic: Boolean) {
    val context = LocalContext.current
    val custom = remember(settings.bubbleIcon, settings.bubbleIconStamp) {
        if (settings.bubbleIcon == "custom") Look.customIcon(context)?.asImageBitmap() else null
    }
    val shape = RoundedCornerShape(percent = (Look.cornerFraction(settings.bubbleShape) * 100).toInt())
    val color = when {
        mic -> Color(Look.LOGO_BACKGROUND)
        custom != null -> Color.Transparent
        settings.bubbleIcon == "check" -> Color(Look.CLASSIC_BACKGROUND)
        else -> Color(Look.LOGO_BACKGROUND)
    }
    Box(
        Modifier
            .size(settings.bubbleSize.dp)
            .alpha(settings.bubbleOpacity / 100f)
            .clip(shape)
            .background(color),
        contentAlignment = Alignment.Center,
    ) {
        when {
            mic -> Image(painterResource(R.drawable.ic_mic), contentDescription = null, modifier = Modifier.fillMaxSize(0.5f))
            custom != null -> Image(custom, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
            settings.bubbleIcon == "check" -> Image(painterResource(R.drawable.ic_bubble), contentDescription = null, modifier = Modifier.fillMaxSize(0.54f))
            else -> Image(painterResource(R.drawable.logo_mark), contentDescription = null, modifier = Modifier.fillMaxSize())
        }
    }
}

private val POSITIONS = listOf(
    Option("button", "Next to the floating button"),
    Option("top", "Top of the screen"),
    Option("center", "Middle of the screen"),
    Option("bottom", "Bottom of the screen"),
)
private val STYLES = listOf(
    Option("color", "Filled with the status colour"),
    Option("dark", "Dark"),
    Option("light", "Light"),
    Option("custom", "My own colours"),
)
private val SWATCHES = listOf("#181F2A", "#000000", "#FFFFFF", "#1B7A4E", "#3355C8", "#5B43E6", "#B3261E", "#FFCA68")
private const val SAMPLE_MESSAGE = "Done! 2 fixes: teh → the, recieve → receive"

@Composable
fun MessageSection(settings: Settings, update: (Settings) -> Unit) {
    val context = LocalContext.current
    SectionHeader("Result message", "The note that appears when an action is done, is working, or fails.")
    SectionCard {
        Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) { MessagePreview(settings) }
        Dropdown("Where", POSITIONS, settings.toastPosition, { update(settings.copy(toastPosition = it)) })
        Dropdown("Style", STYLES, settings.toastStyle, { update(settings.copy(toastStyle = it)) })
        if (settings.toastStyle == "custom") {
            ColorField("Background colour", settings.toastBackground, "#181F2A") { update(settings.copy(toastBackground = it)) }
            ColorField("Text colour", settings.toastTextColor, "Automatic") { update(settings.copy(toastTextColor = it)) }
            Muted("Colours are written as #RRGGBB. Leave the text colour empty to have black or white picked for you.")
        }
        SliderRow("Text size", settings.toastTextSize, Settings.TOAST_TEXT_SIZES, "${settings.toastTextSize} sp", { update(settings.copy(toastTextSize = it)) })
        SliderRow("Time on screen", settings.toastSeconds, Settings.TOAST_SECONDS, "${settings.toastSeconds} s", { update(settings.copy(toastSeconds = it)) })
        Muted("Error messages stay longer when they take longer to read.")
        OutlinedButton(onClick = {
            val service = FixAccessibilityService.instance
            if (service != null) service.showMessage(SAMPLE_MESSAGE)
            else context.toast("Turn on the floating button first — the message is drawn by it.")
        }) { Text("Show it on the screen") }
    }
}

@Composable
private fun MessagePreview(settings: Settings) {
    val look = Look.message(Look.Kind.SUCCESS, settings)
    val scale = settings.toastTextSize / 14f
    val shape = RoundedCornerShape((14 * scale).dp)
    Row(
        Modifier
            .clip(shape)
            .background(Color(look.background))
            .then(if (look.dot != null) Modifier.border(1.dp, Color(look.text).copy(alpha = 0.2f), shape) else Modifier)
            .padding(horizontal = (14 * scale).dp, vertical = (9 * scale).dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy((8 * scale).dp),
    ) {
        if (look.dot != null) Box(Modifier.size((8 * scale).dp).clip(CircleShape).background(Color(look.dot)))
        Text(SAMPLE_MESSAGE, color = Color(look.text), fontSize = settings.toastTextSize.sp)
    }
}

@Composable
private fun ColorField(label: String, value: String, placeholder: String, onChange: (String) -> Unit) {
    val parsed = Look.parseColor(value)
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        OutlinedTextField(
            value = value,
            onValueChange = { onChange(it.trim().take(9)) },
            label = { Text(label) },
            placeholder = { Text(placeholder) },
            singleLine = true,
            isError = value.isNotEmpty() && parsed == null,
            leadingIcon = {
                Box(
                    Modifier
                        .size(22.dp)
                        .clip(CircleShape)
                        .background(parsed?.let { Color(it) } ?: Color.Transparent)
                        .border(1.dp, MaterialTheme.colorScheme.outline, CircleShape)
                )
            },
            modifier = Modifier.fillMaxWidth(),
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            for (swatch in SWATCHES) {
                Box(
                    Modifier
                        .size(28.dp)
                        .clip(CircleShape)
                        .background(Color(Look.parseColor(swatch)!!))
                        .border(1.dp, MaterialTheme.colorScheme.outline, CircleShape)
                        .clickable { onChange(swatch) }
                )
            }
        }
    }
}

private val SILENCES = Settings.VOICE_SILENCES_MS.map { Option(it.toString(), if (it == 0) "Off" else "After ${silenceLabel(it)} of silence") }

@Composable
fun VoiceSection(settings: Settings, update: (Settings) -> Unit) {
    val context = LocalContext.current
    val current by rememberUpdatedState(settings)
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) update(current.copy(voiceEnabled = true))
        else context.toast("Voice input needs the microphone. You can allow it in App info → Permissions.", long = true)
    }
    SectionHeader("Voice input (beta)", "Speak instead of typing.")
    SectionCard {
        SwitchRow(
            "Show the microphone button",
            settings.voiceEnabled,
            { on ->
                val allowed = context.checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
                if (on && !allowed) permission.launch(Manifest.permission.RECORD_AUDIO) else update(settings.copy(voiceEnabled = on))
            },
            "Appears next to the floating button. Choose the side under “Button look”.",
        )
        VoiceEngineSettings(settings, update)
        val local = VoiceEngines.get(settings.voiceEngine).isLocal
        SwitchRow(
            "Fix grammar and punctuation",
            settings.voiceFixGrammar,
            { update(settings.copy(voiceFixGrammar = it)) },
            if (local) "The text (not the recording) goes to your AI provider. Off, or without a connection: typed word for word."
            else "Also leaves out filler words and false starts. Off: written down word for word.",
        )
        Dropdown("Stop by itself", SILENCES, settings.voiceSilenceMs.toString(), { update(settings.copy(voiceSilenceMs = it.toInt())) })
        Muted("When you started with a tap: once you stop speaking for this long, the text is written down. While you hold the microphone, only letting go ends it.")
        Muted(
            "Hold the microphone and speak, then let go — or tap it once to start and again to finish. " +
                (if (local) "The recording stays on this phone: it is " else "The recording is sent to Gemini (${settings.geminiModel.ifBlank { DEFAULT_GEMINI_MODEL }}) with your API key, ") +
                "written down and typed at the cursor. Up to ${VoiceRecorder.MAX_SECONDS / 60} minutes at a time. " +
                "A tap on either button while it is working cancels."
        )
        if (!local && settings.geminiApiKey.isBlank()) {
            Text(
                "Gemini needs an API key, also when LM Studio is your provider. The offline models do not.",
                color = MaterialTheme.colorScheme.error,
                style = MaterialTheme.typography.bodySmall,
            )
        }
    }
}
