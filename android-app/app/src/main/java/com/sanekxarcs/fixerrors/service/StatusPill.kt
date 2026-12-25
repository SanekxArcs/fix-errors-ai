package com.sanekxarcs.fixerrors.service

import android.content.Context
import android.graphics.PixelFormat
import android.graphics.drawable.GradientDrawable
import android.os.Handler
import android.os.Looper
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.TextView
import com.sanekxarcs.fixerrors.core.ButtonRules
import com.sanekxarcs.fixerrors.data.Settings

/** A button inside the status message, such as "Try again". */
class PillAction(val label: String, val onTap: () -> Unit)

/** The status message near the floating button. There is one at a time: a new one replaces the old one. */
class StatusPill(private val context: Context, private val windowManager: WindowManager) {
    /** Where the buttons are, in pixels. Null for a button that is not on the screen. */
    class Anchor(val buttonY: Int?, val buttonSize: Int?, val micY: Int?)

    /** The look of one message: its colours, and sizes that grow with the text. */
    private inner class Style(kind: Look.Kind, settings: Settings) {
        val look = Look.message(kind, settings)
        val textSize = settings.toastTextSize.coerceIn(Settings.TOAST_TEXT_SIZES)
        val faint = (look.text and 0x00FFFFFF) or 0x33000000
        fun scaled(value: Int): Int = dp(value) * textSize / 14
    }

    private val handler = Handler(Looper.getMainLooper())
    private val hide = Runnable { dismiss() }
    private var shown: View? = null

    private fun dp(value: Int): Int =
        TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, value.toFloat(), context.resources.displayMetrics).toInt()

    /**
     * @param durationMs how long the message stays; 0 keeps it until the next one.
     * @param actions buttons such as "Try again" under the text.
     */
    fun show(message: String, kind: Look.Kind, durationMs: Long, actions: List<PillAction>, settings: Settings, anchor: Anchor) {
        dismiss()
        val view = messageView(message, actions, Style(kind, settings))
        val params = windowParams(settings.toastPosition, anchor, hasActions = actions.isNotEmpty())
        if (runCatching { windowManager.addView(view, params) }.isSuccess) shown = view
        if (durationMs > 0) handler.postDelayed(hide, durationMs)
    }

    fun dismiss() {
        handler.removeCallbacks(hide)
        shown?.let { view -> runCatching { windowManager.removeView(view) } }
        shown = null
    }

    // ── The view ─────────────────────────────────────────────────────────────

    private fun messageView(message: String, actions: List<PillAction>, style: Style) = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(style.scaled(14), style.scaled(9), style.scaled(14), style.scaled(9))
        background = GradientDrawable().apply {
            cornerRadius = style.scaled(14).toFloat()
            setColor(style.look.background)
            if (style.look.dot != null) setStroke(dp(1), style.faint)
        }
        addView(label(message, style))
        if (actions.isNotEmpty()) addView(buttonRow(actions, style))
    }

    private fun label(message: String, style: Style) = TextView(context).apply {
        text = message
        setTextColor(style.look.text)
        setTextSize(TypedValue.COMPLEX_UNIT_SP, style.textSize.toFloat())
        maxLines = 5
        ellipsize = TextUtils.TruncateAt.END
        maxWidth = context.resources.displayMetrics.widthPixels - dp(32) - style.scaled(28)
        if (style.look.dot != null) {
            val dot = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(style.look.dot)
                setBounds(0, 0, style.scaled(8), style.scaled(8))
            }
            setCompoundDrawablesRelative(dot, null, null, null)
            compoundDrawablePadding = style.scaled(8)
        }
    }

    private fun buttonRow(actions: List<PillAction>, style: Style) = LinearLayout(context).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.END
        setPadding(0, style.scaled(8), 0, 0)
        for ((index, action) in actions.withIndex()) {
            val params = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
            if (index > 0) params.marginStart = style.scaled(8)
            // The first button is the main one: filled. The others are outlined.
            addView(button(action, style, filled = index == 0), params)
        }
    }

    private fun button(action: PillAction, style: Style, filled: Boolean) = TextView(context).apply {
        text = action.label
        setTextColor(style.look.text)
        setTextSize(TypedValue.COMPLEX_UNIT_SP, style.textSize.toFloat())
        paint.isFakeBoldText = true
        gravity = Gravity.CENTER
        minHeight = dp(40)
        setPadding(style.scaled(14), style.scaled(6), style.scaled(14), style.scaled(6))
        background = GradientDrawable().apply {
            cornerRadius = style.scaled(10).toFloat()
            if (filled) setColor(style.faint)
            setStroke(dp(1), (style.look.text and 0x00FFFFFF) or 0x66000000)
        }
        setOnClickListener {
            // First, because the action may show a message of its own.
            dismiss()
            action.onTap()
        }
    }

    // ── The window ───────────────────────────────────────────────────────────

    private fun windowParams(position: String, anchor: Anchor, hasActions: Boolean): WindowManager.LayoutParams {
        var flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS
        // A message without buttons lets taps pass through to the app below.
        if (!hasActions) flags = flags or WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT, WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY, flags, PixelFormat.TRANSLUCENT,
        )
        when (position) {
            "top" -> {
                params.gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
                params.y = dp(56)
            }
            "center" -> params.gravity = Gravity.CENTER
            "bottom" -> {
                params.gravity = Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
                params.y = dp(96)
            }
            else -> {
                params.gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
                params.y = nearButtons(anchor, hasActions)
            }
        }
        return params
    }

    private fun nearButtons(anchor: Anchor, hasActions: Boolean): Int {
        val screenHeight = context.resources.displayMetrics.heightPixels
        val buttonY = anchor.buttonY ?: (screenHeight * 0.36f).toInt()
        return ButtonRules.messageY(
            buttonY, anchor.micY ?: buttonY, size = anchor.buttonSize ?: dp(48), gap = dp(8),
            room = dp(if (hasActions) 190 else 120), top = dp(32), screenHeight = screenHeight,
        )
    }
}
