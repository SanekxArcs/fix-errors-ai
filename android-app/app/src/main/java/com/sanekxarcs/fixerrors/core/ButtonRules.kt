package com.sanekxarcs.fixerrors.core

/** What the accessibility service can tell about the place the user is typing in. */
class FieldState(
    /** A text field that can be read and written has the focus. */
    val textField: Boolean = false,
    val password: Boolean = false,
    val keyboardOpen: Boolean = false,
    /** The screen being typed in belongs to this app. */
    val ownApp: Boolean = false,
    val screenLocked: Boolean = false,
    /** The user hid the button: in this app, or everywhere for a while. */
    val hidden: Boolean = false,
)

object ButtonRules {
    /**
     * An open keyboard is enough, because some apps do not report their text field.
     * But then nobody says whether it is a password, so not on the lock screen.
     */
    fun shouldShow(state: FieldState): Boolean = when {
        state.password || state.ownApp || state.hidden -> false
        state.textField -> true
        else -> state.keyboardOpen && !state.screenLocked
    }

    /**
     * Where the microphone goes: on the chosen side of the button, or on the
     * opposite one when the screen ends there. All in pixels; both are `size` wide.
     */
    fun micPlace(side: String, x: Int, y: Int, size: Int, gap: Int, screenWidth: Int, screenHeight: Int): Pair<Int, Int> {
        val step = size + gap
        fun along(at: Int, forward: Boolean, end: Int): Int {
            val after = at + step
            val before = at - step
            return if (forward) (if (after + size <= end) after else before) else (if (before >= 0) before else after)
        }
        return when (side) {
            "left" -> along(x, false, screenWidth) to y
            "right" -> along(x, true, screenWidth) to y
            "top" -> x to along(y, false, screenHeight)
            else -> x to along(y, true, screenHeight)
        }
    }

    /**
     * Where the message near the buttons goes: under them, or above when they sit
     * low on the screen. `room` is kept for the message there, and it never goes
     * higher than `top`. All in pixels.
     */
    fun messageY(buttonY: Int, micY: Int, size: Int, gap: Int, room: Int, top: Int, screenHeight: Int): Int =
        if (buttonY > screenHeight * 0.6f) maxOf(top, minOf(buttonY, micY) - room)
        else maxOf(buttonY, micY) + size + gap
}
