package com.sanekxarcs.fixerrors.service

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.ImageDecoder
import android.net.Uri
import android.os.Build
import com.sanekxarcs.fixerrors.data.Settings
import java.io.File

/** How the floating button and the result message look, from the settings. */
object Look {
    const val LOGO_BACKGROUND = 0xFF0A1121.toInt()
    const val CLASSIC_BACKGROUND = 0xFF5B43E6.toInt()
    private const val CUSTOM_ICON_PIXELS = 256

    // ── Floating button ──────────────────────────────────────────────────────

    /** Corner radius of a button `size` wide, as a share of that size. */
    fun cornerFraction(shape: String): Float = when (shape) {
        "square" -> 0.08f
        "rounded" -> 0.28f
        else -> 0.5f
    }

    fun customIconFile(context: Context): File = File(context.filesDir, "bubble_icon.png")

    fun customIcon(context: Context): Bitmap? =
        runCatching { BitmapFactory.decodeFile(customIconFile(context).path) }.getOrNull()

    /** Copies a picked picture into the app, scaled down to button size. */
    fun saveCustomIcon(context: Context, uri: Uri): Boolean = runCatching {
        val picked = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            ImageDecoder.decodeBitmap(ImageDecoder.createSource(context.contentResolver, uri)) { decoder, info, _ ->
                decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
                val largest = maxOf(info.size.width, info.size.height)
                if (largest > CUSTOM_ICON_PIXELS * 2) decoder.setTargetSampleSize(largest / (CUSTOM_ICON_PIXELS * 2))
            }
        } else {
            context.contentResolver.openInputStream(uri)!!.use { BitmapFactory.decodeStream(it) }
        }
        // Centre-crop to a square, so every shape shows the middle of the picture.
        val side = minOf(picked.width, picked.height)
        val square = Bitmap.createBitmap(picked, (picked.width - side) / 2, (picked.height - side) / 2, side, side)
        val scaled = if (side > CUSTOM_ICON_PIXELS) Bitmap.createScaledBitmap(square, CUSTOM_ICON_PIXELS, CUSTOM_ICON_PIXELS, true) else square
        customIconFile(context).outputStream().use { scaled.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }.getOrDefault(false)

    // ── Result message ───────────────────────────────────────────────────────

    enum class Kind(val fill: Int, val accent: Int) {
        WORKING(0xFF27335C.toInt(), 0xFFB3C8FF.toInt()),
        SUCCESS(0xFF1B7A4E.toInt(), 0xFF76CB9A.toInt()),
        ERROR(0xFFB3261E.toInt(), 0xFFEF8F8F.toInt()),
        INFO(0xFF394150.toInt(), 0xFF97A1AF.toInt()),
        RECORDING(0xFFC62F2F.toInt(), 0xFFEF8F8F.toInt()),
    }

    /** @param dot colour of the status dot before the text, or null when the whole message is filled with the status colour. */
    class Message(val background: Int, val text: Int, val dot: Int?)

    /** "#RRGGBB" or "RRGGBB" (also with alpha in front) to a colour, or null. */
    fun parseColor(text: String): Int? {
        val hex = text.trim().removePrefix("#")
        if (hex.length != 6 && hex.length != 8) return null
        return runCatching { Color.parseColor("#$hex") }.getOrNull()
    }

    private fun isLight(color: Int): Boolean =
        (0.299 * Color.red(color) + 0.587 * Color.green(color) + 0.114 * Color.blue(color)) > 150

    fun message(kind: Kind, settings: Settings): Message {
        fun neutral(background: Int, text: Int?): Message {
            val light = isLight(background)
            return Message(background, text ?: if (light) 0xFF10151E.toInt() else 0xFFE8EBF3.toInt(), if (light) kind.fill else kind.accent)
        }
        return when (settings.toastStyle) {
            "dark" -> neutral(0xFF181F2A.toInt(), null)
            "light" -> neutral(Color.WHITE, null)
            "custom" -> neutral(parseColor(settings.toastBackground) ?: 0xFF181F2A.toInt(), parseColor(settings.toastTextColor))
            else -> Message(kind.fill, Color.WHITE, null)
        }
    }
}
