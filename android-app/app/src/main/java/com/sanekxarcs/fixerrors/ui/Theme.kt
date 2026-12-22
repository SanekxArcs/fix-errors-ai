package com.sanekxarcs.fixerrors.ui

import android.app.Activity
import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.style.TextDecoration
import androidx.core.view.WindowCompat
import com.sanekxarcs.fixerrors.data.Store

/** A named pair of colour schemes. The user picks one in Settings → Appearance. */
class ThemeDef(val id: String, val label: String, val light: ColorScheme, val dark: ColorScheme)

/** Follows the phone's wallpaper colours. Needs Android 12. */
const val THEME_DYNAMIC = "dynamic"

/** Surface tones from the lowest container to the highest. */
private class Tones(val lowest: Long, val low: Long, val mid: Long, val high: Long, val highest: Long)

private fun scheme(
    dark: Boolean,
    primary: Long, onPrimary: Long, primaryContainer: Long, onPrimaryContainer: Long,
    secondary: Long, onSecondary: Long, secondaryContainer: Long, onSecondaryContainer: Long,
    background: Long, onBackground: Long, surfaceVariant: Long, onSurfaceVariant: Long,
    outline: Long, outlineVariant: Long, error: Long, onError: Long, tones: Tones,
): ColorScheme {
    val base = if (dark) darkColorScheme() else lightColorScheme()
    return base.copy(
        primary = Color(primary), onPrimary = Color(onPrimary),
        primaryContainer = Color(primaryContainer), onPrimaryContainer = Color(onPrimaryContainer),
        secondary = Color(secondary), onSecondary = Color(onSecondary),
        secondaryContainer = Color(secondaryContainer), onSecondaryContainer = Color(onSecondaryContainer),
        tertiary = Color(secondary), onTertiary = Color(onSecondary),
        background = Color(background), onBackground = Color(onBackground),
        surface = Color(background), onSurface = Color(onBackground),
        surfaceVariant = Color(surfaceVariant), onSurfaceVariant = Color(onSurfaceVariant),
        surfaceTint = Color(primary),
        outline = Color(outline), outlineVariant = Color(outlineVariant),
        error = Color(error), onError = Color(onError),
        surfaceContainerLowest = Color(tones.lowest), surfaceContainerLow = Color(tones.low),
        surfaceContainer = Color(tones.mid), surfaceContainerHigh = Color(tones.high),
        surfaceContainerHighest = Color(tones.highest),
        surfaceBright = Color(tones.highest), surfaceDim = Color(tones.lowest),
    )
}

// The colours of the Fix Errors AI browser extension (popup.css): dark navy
// surfaces, periwinkle accent, green for success. The light scheme is the same
// palette turned around.
private val BrandTheme = ThemeDef(
    "brand", "Fix Errors (extension colours)",
    light = scheme(
        dark = false,
        primary = 0xFF3355C8, onPrimary = 0xFFFFFFFF, primaryContainer = 0xFFDCE5FF, onPrimaryContainer = 0xFF0F2466,
        secondary = 0xFF1F7A4D, onSecondary = 0xFFFFFFFF, secondaryContainer = 0xFFDBE4F8, onSecondaryContainer = 0xFF172136,
        background = 0xFFF6F8FC, onBackground = 0xFF10151E, surfaceVariant = 0xFFE6EAF2, onSurfaceVariant = 0xFF55606F,
        outline = 0xFF8A94A6, outlineVariant = 0xFFCBD2DE, error = 0xFFB3261E, onError = 0xFFFFFFFF,
        tones = Tones(0xFFFFFFFF, 0xFFF0F3F9, 0xFFEAEEF6, 0xFFE4E9F2, 0xFFDEE4EE),
    ),
    dark = scheme(
        dark = true,
        primary = 0xFFB3C8FF, onPrimary = 0xFF172136, primaryContainer = 0xFF2A3A66, onPrimaryContainer = 0xFFDCE5FF,
        secondary = 0xFF76CB9A, onSecondary = 0xFF0B2E1C, secondaryContainer = 0xFF263348, onSecondaryContainer = 0xFFE8EBF3,
        background = 0xFF10151E, onBackground = 0xFFE8EBF3, surfaceVariant = 0xFF1F2937, onSurfaceVariant = 0xFF97A1AF,
        outline = 0xFF4A5568, outlineVariant = 0xFF303B4A, error = 0xFFEF8F8F, onError = 0xFF4A0F0F,
        tones = Tones(0xFF0A1121, 0xFF141A24, 0xFF181F2A, 0xFF1C2430, 0xFF222B3A),
    ),
)

private val MonoTheme = ThemeDef(
    "mono", "Black & white",
    light = scheme(
        dark = false,
        primary = 0xFF000000, onPrimary = 0xFFFFFFFF, primaryContainer = 0xFFE6E6E6, onPrimaryContainer = 0xFF000000,
        secondary = 0xFF333333, onSecondary = 0xFFFFFFFF, secondaryContainer = 0xFFE2E2E2, onSecondaryContainer = 0xFF000000,
        background = 0xFFFFFFFF, onBackground = 0xFF000000, surfaceVariant = 0xFFEFEFEF, onSurfaceVariant = 0xFF555555,
        outline = 0xFF8A8A8A, outlineVariant = 0xFFD0D0D0, error = 0xFFB3261E, onError = 0xFFFFFFFF,
        tones = Tones(0xFFFFFFFF, 0xFFF7F7F7, 0xFFF2F2F2, 0xFFECECEC, 0xFFE6E6E6),
    ),
    dark = scheme(
        dark = true,
        primary = 0xFFFFFFFF, onPrimary = 0xFF000000, primaryContainer = 0xFF2A2A2A, onPrimaryContainer = 0xFFFFFFFF,
        secondary = 0xFFE0E0E0, onSecondary = 0xFF000000, secondaryContainer = 0xFF2E2E2E, onSecondaryContainer = 0xFFFFFFFF,
        background = 0xFF000000, onBackground = 0xFFFFFFFF, surfaceVariant = 0xFF1C1C1C, onSurfaceVariant = 0xFFB0B0B0,
        outline = 0xFF6E6E6E, outlineVariant = 0xFF333333, error = 0xFFFF8A80, onError = 0xFF000000,
        tones = Tones(0xFF000000, 0xFF0E0E0E, 0xFF151515, 0xFF1C1C1C, 0xFF242424),
    ),
)

/** The colours of version 1.0. */
private val VioletTheme = ThemeDef(
    "violet", "Violet",
    light = scheme(
        dark = false,
        primary = 0xFF5B43E6, onPrimary = 0xFFFFFFFF, primaryContainer = 0xFFE7E2FF, onPrimaryContainer = 0xFF1B0F66,
        secondary = 0xFF16845B, onSecondary = 0xFFFFFFFF, secondaryContainer = 0xFFE3DFF7, onSecondaryContainer = 0xFF1B0F66,
        background = 0xFFFAF9FF, onBackground = 0xFF1B1A22, surfaceVariant = 0xFFECEAF6, onSurfaceVariant = 0xFF5A5868,
        outline = 0xFF8E8BA0, outlineVariant = 0xFFCFCCDF, error = 0xFFB3261E, onError = 0xFFFFFFFF,
        tones = Tones(0xFFFFFFFF, 0xFFF4F2FC, 0xFFEFECF9, 0xFFE9E6F5, 0xFFE3E0F0),
    ),
    dark = scheme(
        dark = true,
        primary = 0xFFB9ADFF, onPrimary = 0xFF22127A, primaryContainer = 0xFF3F2BB8, onPrimaryContainer = 0xFFE7E2FF,
        secondary = 0xFF5FD9A9, onSecondary = 0xFF003824, secondaryContainer = 0xFF332F4A, onSecondaryContainer = 0xFFE7E2FF,
        background = 0xFF13121A, onBackground = 0xFFE7E5F0, surfaceVariant = 0xFF2A2836, onSurfaceVariant = 0xFFB0ADC0,
        outline = 0xFF6C697D, outlineVariant = 0xFF3A3848, error = 0xFFF2B8B5, onError = 0xFF601410,
        tones = Tones(0xFF0E0D14, 0xFF18171F, 0xFF1D1B26, 0xFF24222E, 0xFF2B2937),
    ),
)

val THEMES: List<ThemeDef> = listOf(BrandTheme, MonoTheme, VioletTheme)

/** Whether the app is drawn dark right now, after the user's light/dark choice. */
val LocalDark = staticCompositionLocalOf { false }

/**
 * @param systemBars also switches the status and navigation bar icons to match.
 * Off for the panel over other apps, whose bars belong to the app underneath.
 */
@Composable
fun FixTheme(systemBars: Boolean = true, content: @Composable () -> Unit) {
    val version by Store.version.collectAsState()
    val settings = remember(version) { Store.settings }
    val dark = when (settings.themeMode) {
        "light" -> false
        "dark" -> true
        else -> isSystemInDarkTheme()
    }
    val colors = if (settings.theme == THEME_DYNAMIC && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        val context = LocalContext.current
        if (dark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
    } else {
        (THEMES.firstOrNull { it.id == settings.theme } ?: BrandTheme).let { if (dark) it.dark else it.light }
    }
    if (systemBars) {
        val view = LocalView.current
        SideEffect {
            val window = (view.context as? Activity)?.window ?: return@SideEffect
            WindowCompat.getInsetsController(window, view).apply {
                isAppearanceLightStatusBars = !dark
                isAppearanceLightNavigationBars = !dark
            }
        }
    }
    CompositionLocalProvider(LocalDark provides dark) {
        MaterialTheme(colorScheme = colors, content = content)
    }
}

/** Colours for removed and added text. */
@Composable
fun deletedStyle(): SpanStyle = SpanStyle(
    background = if (LocalDark.current) Color(0xFF5C1F1B) else Color(0xFFFDE2E0),
    textDecoration = TextDecoration.LineThrough,
)

@Composable
fun insertedStyle(): SpanStyle = SpanStyle(
    background = if (LocalDark.current) Color(0xFF14432B) else Color(0xFFD3F3E0),
)

@Composable
fun successColor(): Color = if (LocalDark.current) Color(0xFF76CB9A) else Color(0xFF1F7A4D)
