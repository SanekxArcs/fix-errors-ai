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
}
