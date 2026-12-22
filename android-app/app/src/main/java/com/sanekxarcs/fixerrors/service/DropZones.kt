package com.sanekxarcs.fixerrors.service

import android.content.Context
import android.graphics.PixelFormat
import android.graphics.drawable.GradientDrawable
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.TextView

/**
 * The two "hide" targets at the bottom of the screen while the floating button is
 * dragged. Dropping the button on one hides it; dropping it anywhere else moves it.
 *
 * @param appLabel the app being typed in, or null when it is not known: then only "for a while" is offered.
 */
class DropZones(context: Context, private val windowManager: WindowManager, appLabel: String?) {
    enum class Drop { FOR_NOW, THIS_APP }

    private class Zone(val drop: Drop, val view: TextView)

    private val density = context.resources.displayMetrics.density
    private fun dp(value: Int): Int = (value * density).toInt()

    private val zones: List<Zone> = buildList {
        add(Zone(Drop.FOR_NOW, label(context, "✕  Hide for ${FixAccessibilityService.HIDE_MINUTES} min")))
        if (appLabel != null) add(Zone(Drop.THIS_APP, label(context, "✕  Not in $appLabel")))
    }
    private var over: Zone? = null

    private val row = LinearLayout(context).apply {
        orientation = LinearLayout.HORIZONTAL
        setPadding(dp(12), 0, dp(12), 0)
        for ((index, zone) in zones.withIndex()) {
            val params = LinearLayout.LayoutParams(0, dp(64), 1f)
            if (index > 0) params.marginStart = dp(12)
            addView(zone.view, params)
        }
    }

    init {
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT, WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
            // The finger stays on the button; the targets only show where to let go.
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE,
            PixelFormat.TRANSLUCENT,
        )
        params.gravity = Gravity.BOTTOM
        params.y = dp(32)
        runCatching { windowManager.addView(row, params) }
    }

    private fun label(context: Context, text: String) = TextView(context).apply {
        this.text = text
        setTextColor(0xFFFFFFFF.toInt())
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f)
        gravity = Gravity.CENTER
        maxLines = 2
        ellipsize = TextUtils.TruncateAt.END
        setPadding(dp(10), 0, dp(10), 0)
        paint(this, active = false)
    }

    private fun paint(view: View, active: Boolean) {
        view.background = GradientDrawable().apply {
            cornerRadius = dp(20).toFloat()
            setColor(if (active) Look.Kind.ERROR.fill else 0xE6181F2A.toInt())
            setStroke(dp(1), if (active) 0xFFFFFFFF.toInt() else 0x55FFFFFF)
        }
    }

    /** Follows the finger. Returns true when it has just arrived over a target. */
    fun hover(rawX: Float, rawY: Float): Boolean {
        val place = IntArray(2)
        row.getLocationOnScreen(place)
        val x = rawX - place[0]
        val y = rawY - place[1]
        val now = zones.firstOrNull { x >= it.view.left && x < it.view.right && y >= it.view.top && y < it.view.bottom }
        if (now === over) return false
        over?.let { paint(it.view, active = false) }
        now?.let { paint(it.view, active = true) }
        over = now
        return now != null
    }

    /** Takes the targets off the screen and tells which one the button was dropped on. */
    fun close(): Drop? {
        runCatching { windowManager.removeView(row) }
        return over?.drop
    }
}
