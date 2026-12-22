package com.sanekxarcs.fixerrors.service

import android.Manifest
import android.accessibilityservice.AccessibilityService
import android.annotation.SuppressLint
import android.app.KeyguardManager
import android.content.ClipData
import android.content.ClipboardManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Outline
import android.graphics.PixelFormat
import android.graphics.Rect
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewOutlineProvider
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import android.view.accessibility.AccessibilityNodeInfo
import android.view.accessibility.AccessibilityWindowInfo
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import com.sanekxarcs.fixerrors.R
import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.ai.AiResult
import com.sanekxarcs.fixerrors.ai.LiveTranscriber
import com.sanekxarcs.fixerrors.ai.ModelOverride
import com.sanekxarcs.fixerrors.ai.Processor
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.core.ButtonRules
import com.sanekxarcs.fixerrors.core.FieldState
import com.sanekxarcs.fixerrors.core.TextOps
import com.sanekxarcs.fixerrors.core.TextOps.Written
import com.sanekxarcs.fixerrors.data.ModelLimits
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.data.Tokens
import com.sanekxarcs.fixerrors.ui.ActionsActivity
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.math.abs

/**
 * Shows the floating button while a text field is focused or the on-screen
 * keyboard is open, reads that field when the button is used, and writes the
 * result back. The text of a field is read only at that moment; nothing is
 * watched or logged while you type.
 *
 * With voice input on, a microphone button sits next to it: what you say while
 * it is held is written down by Gemini and typed at the cursor.
 */
class FixAccessibilityService : AccessibilityService() {

    /** The part of a text field an action works on. */
    class FieldTarget(val node: AccessibilityNodeInfo, val start: Int, val end: Int, val original: String)

    private class PendingRetry(val target: FieldTarget, val action: String, val context: String)

    /** @param start where the replaced part begins in the field. */
    private class ApplyOutcome(val replaced: Boolean, val error: String? = null, val start: Int = 0)

    /** The last change that was written: `target` is what is in the field now, `before` what was there. */
    private class LastEdit(val target: FieldTarget, val before: String)

    /** A button inside the status message, such as "Try again". */
    private class PillAction(val label: String, val onTap: () -> Unit)

    /** The settings the buttons are built from. A change rebuilds them. */
    private data class ButtonLook(val size: Int, val opacity: Int, val shape: String, val icon: String, val stamp: Long, val voice: Boolean, val snap: Boolean, val shrink: Boolean, val micSide: String)

    companion object {
        @Volatile
        var instance: FixAccessibilityService? = null
            private set

        const val HIDE_MINUTES = 15
        private const val IDLE_MS = 5_000L
        private const val UNDO_MS = 6_000L

        /** Saved as the place of a button at the right edge: any screen is narrower. */
        private const val RIGHT_EDGE = 1_000_000

        fun isEnabled(context: Context): Boolean {
            val enabled = android.provider.Settings.Secure.getString(
                context.contentResolver, android.provider.Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES
            ) ?: return false
            val me = ComponentName(context, FixAccessibilityService::class.java)
            return enabled.split(':').any { ComponentName.unflattenFromString(it) == me }
        }
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var windowManager: WindowManager

    private var bubble: FrameLayout? = null
    private var bubbleSpinner: ProgressBar? = null

    /** Drawn over the button's picture when a tap means something else: cancel or undo. */
    private var bubbleSign: ImageView? = null
    private var working = false
    private var undoOffered = false
    private var undoOfferedAt = 0L
    private var bubbleParams: WindowManager.LayoutParams? = null
    private var shownLook: ButtonLook? = null
    private var bubbleShownAt = 0L
    private var pill: View? = null
    private var pillLabel: TextView? = null

    private var mic: FrameLayout? = null
    private var micParams: WindowManager.LayoutParams? = null
    private val recorder = VoiceRecorder()

    /** Writes the current recording down while it is made. Null when that is off. */
    private var live: LiveTranscriber? = null
    private var voiceJob: Job? = null

    /** The last recording that could not be written down, kept so "Try again" does not need a new one. */
    private var failedVoice: ByteArray? = null

    private var job: Job? = null
    private var menuTarget: FieldTarget? = null
    private var pendingRetry: PendingRetry? = null
    private var lastEdit: LastEdit? = null

    /** The app being typed in, for "Hide in this app". */
    private var currentApp: String? = null
    private var dropZones: DropZones? = null

    private var focusCheckPending = false
    private val focusCheck = Runnable {
        focusCheckPending = false
        checkFocus()
    }
    private val settledCheck = Runnable { checkFocus() }
    private val hiddenEnds = Runnable { scheduleFocusCheck() }
    private val endUndoOffer = Runnable { withdrawUndo() }
    private val becomeIdle = Runnable { if (isBusy() || undoOffered) stayAwake() else setIdle(true) }
    private val hidePill = Runnable { removePill() }

    // ── Lifecycle ────────────────────────────────────────────────────────────

    override fun onServiceConnected() {
        super.onServiceConnected()
        Store.init(applicationContext)
        windowManager = getSystemService(Context.WINDOW_SERVICE) as WindowManager
        instance = this
        // Settings changes (the button switch) take effect straight away.
        scope.launch { Store.version.collect { scheduleFocusCheck() } }
    }

    override fun onAccessibilityEvent(event: AccessibilityEvent?) {
        scheduleFocusCheck()
        val type = event?.eventType ?: return
        // Typing goes on, so the next tap is meant to fix and not to undo. Only that something
        // was typed counts, not what. The first moment is skipped: that is the change itself.
        if (undoOffered && type == AccessibilityEvent.TYPE_VIEW_TEXT_CHANGED && SystemClock.uptimeMillis() - undoOfferedAt > 1000 &&
            event.source?.let(::isTextField) == true
        ) withdrawUndo()
        if (type == AccessibilityEvent.TYPE_WINDOWS_CHANGED || type == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) {
            // The keyboard slides in and may send nothing once it is fully open, so look again then.
            handler.removeCallbacks(settledCheck)
            handler.postDelayed(settledCheck, 600)
        }
    }

    override fun onInterrupt() = Unit

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        placeBubble()
        scheduleFocusCheck()
    }

    override fun onDestroy() {
        if (instance === this) instance = null
        handler.removeCallbacksAndMessages(null)
        scope.cancel()
        recorder.cancel()
        dropLive()
        removePill()
        hideBubble()
        super.onDestroy()
    }

    private fun dp(value: Int): Int =
        TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, value.toFloat(), resources.displayMetrics).toInt()

    // ── Finding the text field ───────────────────────────────────────────────

    /** Never postpones a check that is already waiting: a steady stream of events would hold it back forever. */
    private fun scheduleFocusCheck() {
        if (focusCheckPending) return
        focusCheckPending = true
        handler.postDelayed(focusCheck, 150)
    }

    /** Some apps draw their own fields, which take text without being marked as editable. */
    private fun isTextField(node: AccessibilityNodeInfo): Boolean =
        node.isEditable || node.actionList.contains(AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_TEXT)

    /** Replaced in tests, where there is no system to ask. */
    internal var inputFocus: () -> AccessibilityNodeInfo? = { findFocus(AccessibilityNodeInfo.FOCUS_INPUT) }

    /** The focused text field, or whatever else has the focus when no text field does. */
    private fun focusedNode(): AccessibilityNodeInfo? {
        val focused = runCatching { inputFocus() }.getOrNull()
        if (focused != null && isTextField(focused)) return focused
        // The system-wide search can miss a field that the active window does know about.
        val inWindow = runCatching { rootInActiveWindow?.findFocus(AccessibilityNodeInfo.FOCUS_INPUT) }.getOrNull()
        return if (inWindow != null && isTextField(inWindow)) inWindow else focused ?: inWindow
    }

    /** True while the on-screen keyboard is open. A thin strip, as with a hardware keyboard, does not count. */
    private fun keyboardOpen(): Boolean = runCatching {
        val bounds = Rect()
        windows.any { window ->
            window.type == AccessibilityWindowInfo.TYPE_INPUT_METHOD && run {
                window.getBoundsInScreen(bounds)
                bounds.height() >= dp(100)
            }
        }
    }.getOrDefault(false)

    /** Looks through the screen for a password field. Stops after a few hundred elements to stay quick. */
    private fun passwordOnScreen(): Boolean = runCatching {
        val queue = ArrayDeque<AccessibilityNodeInfo>()
        rootInActiveWindow?.let(queue::add)
        var seen = 0
        while (queue.isNotEmpty() && seen < 300) {
            val node = queue.removeFirst()
            seen++
            if (node.isPassword && node.isVisibleToUser) return@runCatching true
            for (i in 0 until node.childCount) node.getChild(i)?.let(queue::add)
        }
        false
    }.getOrDefault(false)

    private fun checkFocus() {
        if (instance !== this) return
        // Android can take the window away without telling. Then the button only looks shown from here.
        val lost = bubble?.let { !it.isAttachedToWindow && SystemClock.uptimeMillis() - bubbleShownAt > 1000 } == true
        if (lost && !recorder.isRecording) hideBubble()
        val node = focusedNode()
        val textField = node != null && isTextField(node)
        val keyboard = !textField && keyboardOpen()
        val app = node?.packageName ?: runCatching { rootInActiveWindow?.packageName }.getOrNull()
        // In another field a tap has to fix that one.
        if (undoOffered && textField && node != lastEdit?.target?.node) withdrawUndo()
        if (node != null || keyboard) currentApp = app?.toString()
        val hiddenFor = Store.hiddenUntil - System.currentTimeMillis()
        if (hiddenFor > 0) {
            handler.removeCallbacks(hiddenEnds)
            handler.postDelayed(hiddenEnds, hiddenFor)
        }
        val wanted = ButtonRules.shouldShow(
            FieldState(
                textField = textField,
                // Without a readable field, a password field anywhere on the screen counts.
                password = node?.isPassword == true || (keyboard && passwordOnScreen()),
                keyboardOpen = keyboard,
                ownApp = app?.toString() == packageName,
                screenLocked = keyboard && (getSystemService(Context.KEYGUARD_SERVICE) as KeyguardManager).isKeyguardLocked,
                hidden = hiddenFor > 0 || app?.toString() in Store.settings.hiddenApps,
            )
        )
        val busy = isBusy()
        if (wanted && Store.settings.bubbleEnabled) {
            // A changed size, shape, icon or voice switch takes effect straight away.
            if (bubble != null && shownLook != wantedLook() && !recorder.isRecording) hideBubble()
            showBubble()
        } else if (!busy) {
            hideBubble()
        }
    }

    private fun fieldText(node: AccessibilityNodeInfo): String =
        if (node.isShowingHintText) "" else node.text?.toString().orEmpty()

    /** The selection of the focused field, or the whole field when nothing is selected. */
    private fun capture(allowWholeField: Boolean, quiet: Boolean = false): FieldTarget? {
        fun fail(message: String): FieldTarget? {
            if (!quiet) showPill(message, Look.Kind.ERROR, errorMs(5000))
            return null
        }
        val node = focusedNode()
        if (node?.isPassword == true) return fail("Password fields are never read.")
        if (node == null || !isTextField(node)) {
            return fail(if (keyboardOpen()) "This app does not let me read its text field." else "Tap into a text field first.")
        }
        val full = fieldText(node)
        val start = minOf(node.textSelectionStart, node.textSelectionEnd)
        val end = maxOf(node.textSelectionStart, node.textSelectionEnd)
        if (start >= 0 && end > start && end <= full.length) {
            val selected = full.substring(start, end)
            if (selected.isNotBlank()) return FieldTarget(node, start, end, selected)
        }
        if (!allowWholeField) return fail("Nothing selected. Select some text, or turn on “Use the whole field” in the app settings.")
        if (full.isBlank()) return fail("That field is empty — nothing to fix.")
        return FieldTarget(node, 0, full.length, full)
    }

    // ── Floating button ──────────────────────────────────────────────────────

    private fun wantedLook(): ButtonLook = Store.settings.let {
        ButtonLook(
            it.bubbleSize.coerceIn(Settings.BUBBLE_SIZES), it.bubbleOpacity.coerceIn(Settings.BUBBLE_OPACITIES),
            it.bubbleShape, it.bubbleIcon, it.bubbleIconStamp, it.voiceEnabled, it.bubbleSnap, it.bubbleShrink, it.micSide,
        )
    }

    /** An empty button of the chosen size, shape and opacity. */
    private fun buttonFrame(look: ButtonLook, size: Int, color: Int, outlined: Boolean): FrameLayout {
        val radius = size * Look.cornerFraction(look.shape)
        return FrameLayout(this).apply {
            background = GradientDrawable().apply {
                cornerRadius = radius
                setColor(color)
                if (outlined) setStroke(dp(1), 0x55FFFFFF)
            }
            // Clips a picture to the shape too.
            outlineProvider = object : ViewOutlineProvider() {
                override fun getOutline(view: View, outline: Outline) = outline.setRoundRect(0, 0, view.width, view.height, radius)
            }
            clipToOutline = true
            alpha = look.opacity / 100f
        }
    }

    private fun overlayParams(size: Int) = WindowManager.LayoutParams(
        size, size,
        WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
        WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
        PixelFormat.TRANSLUCENT,
    ).apply { gravity = Gravity.TOP or Gravity.START }

    @SuppressLint("ClickableViewAccessibility")
    private fun showBubble() {
        if (bubble != null) return
        val look = wantedLook()
        val size = dp(look.size)
        val custom = if (look.icon == "custom") Look.customIcon(this) else null
        val icon = ImageView(this)
        val view: FrameLayout
        when {
            custom != null -> {
                view = buttonFrame(look, size, Color.TRANSPARENT, outlined = false)
                icon.setImageBitmap(custom)
                icon.scaleType = ImageView.ScaleType.CENTER_CROP
                view.addView(icon, FrameLayout.LayoutParams(size, size))
            }
            look.icon == "check" -> {
                view = buttonFrame(look, size, Look.CLASSIC_BACKGROUND, outlined = true)
                icon.setImageResource(R.drawable.ic_bubble)
                view.addView(icon, FrameLayout.LayoutParams(size * 54 / 100, size * 54 / 100, Gravity.CENTER))
            }
            else -> {
                // The logo of the browser extension.
                view = buttonFrame(look, size, Look.LOGO_BACKGROUND, outlined = true)
                icon.setImageResource(R.drawable.logo_mark)
                view.addView(icon, FrameLayout.LayoutParams(size, size))
            }
        }
        // Dims whatever the icon is, so the spinner shows on any picture.
        val spinner = ProgressBar(this).apply {
            isIndeterminate = true
            indeterminateTintList = ColorStateList.valueOf(Color.WHITE)
            setBackgroundColor(0x99000000.toInt())
            setPadding(size / 12, size / 12, size / 12, size / 12)
            visibility = View.GONE
        }
        view.addView(spinner, FrameLayout.LayoutParams(size, size))
        val sign = ImageView(this).apply { visibility = View.GONE }
        view.addView(sign, FrameLayout.LayoutParams(size, size))

        val params = overlayParams(size)
        moveToSavedPlace(params)

        var downRawX = 0f
        var downRawY = 0f
        var startX = 0
        var startY = 0
        var dragging = false
        var longPressed = false
        val slop = ViewConfiguration.get(this).scaledTouchSlop
        val longPress = Runnable {
            if (!dragging) {
                longPressed = true
                view.performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
                onBubbleLongPress()
            }
        }
        view.setOnTouchListener { _, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    downRawX = event.rawX
                    downRawY = event.rawY
                    startX = params.x
                    startY = params.y
                    dragging = false
                    longPressed = false
                    stayAwake()
                    handler.postDelayed(longPress, ViewConfiguration.getLongPressTimeout().toLong())
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = (event.rawX - downRawX).toInt()
                    val dy = (event.rawY - downRawY).toInt()
                    if (!dragging && !longPressed && (abs(dx) > slop || abs(dy) > slop)) {
                        dragging = true
                        handler.removeCallbacks(longPress)
                        removePill()
                        dropZones = DropZones(this, windowManager, currentApp?.let(::appLabel))
                    }
                    if (dragging) {
                        val screen = resources.displayMetrics
                        params.x = (startX + dx).coerceIn(0, maxOf(0, screen.widthPixels - size))
                        params.y = (startY + dy).coerceIn(0, maxOf(0, screen.heightPixels - size))
                        runCatching { windowManager.updateViewLayout(view, params) }
                        placeMic()
                        if (dropZones?.hover(event.rawX, event.rawY) == true) view.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                    }
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    handler.removeCallbacks(longPress)
                    val drop = dropZones?.close()
                    dropZones = null
                    if (dragging && drop != null && event.actionMasked == MotionEvent.ACTION_UP) {
                        // The old place is kept for when the button comes back.
                        hideByUser(drop)
                    } else if (dragging) {
                        val right = params.x + size / 2 >= resources.displayMetrics.widthPixels / 2
                        Store.bubbleX = if (!look.snap) params.x else if (right) RIGHT_EDGE else 0
                        Store.bubbleY = params.y
                        if (look.snap) placeBubble()
                    } else if (!longPressed && event.actionMasked == MotionEvent.ACTION_UP) {
                        onBubbleTap()
                    }
                }
            }
            true
        }

        if (runCatching { windowManager.addView(view, params) }.isSuccess) {
            bubble = view
            bubbleShownAt = SystemClock.uptimeMillis()
            bubbleSpinner = spinner
            bubbleSign = sign
            bubbleParams = params
            shownLook = look
            setWorking(job?.isActive == true || voiceJob?.isActive == true)
            if (look.voice) showMic(look, size)
            stayAwake()
        }
    }

    /** Where the button was left, or as close to it as the screen allows. */
    private fun moveToSavedPlace(params: WindowManager.LayoutParams) {
        val metrics = resources.displayMetrics
        val savedX = Store.bubbleX
        val savedY = Store.bubbleY
        val rightmost = maxOf(0, metrics.widthPixels - params.width)
        val x = (if (savedX >= 0) savedX else rightmost - dp(10)).coerceIn(0, rightmost)
        params.x = if (!Store.settings.bubbleSnap) x else if (x >= rightmost / 2) rightmost else 0
        params.y = (if (savedY >= 0) savedY else (metrics.heightPixels * 0.36f).toInt()).coerceIn(0, maxOf(0, metrics.heightPixels - params.height))
    }

    /** After a rotation the old position can be outside the screen. Moves the button without interrupting what it is doing. */
    private fun placeBubble() {
        val view = bubble ?: return
        val params = bubbleParams ?: return
        moveToSavedPlace(params)
        runCatching { windowManager.updateViewLayout(view, params) }
        placeMic()
    }

    private fun appLabel(app: String): String = runCatching {
        packageManager.getApplicationLabel(packageManager.getApplicationInfo(app, 0)).toString()
    }.getOrDefault(app)

    /** The button was dropped on one of the two "hide" targets. */
    private fun hideByUser(drop: DropZones.Drop) {
        val app = currentApp
        hideBubble()
        if (drop == DropZones.Drop.THIS_APP && app != null) {
            Store.settings = Store.settings.copy(hiddenApps = (Store.settings.hiddenApps + app).distinct())
            showPill("The button stays out of ${appLabel(app)}. You can change this in Settings.", Look.Kind.INFO, errorMs(6000), listOf(
                PillAction("Undo") { Store.settings = Store.settings.copy(hiddenApps = Store.settings.hiddenApps - app) },
            ))
        } else {
            Store.hiddenUntil = System.currentTimeMillis() + HIDE_MINUTES * 60_000L
            showPill("The button is hidden for $HIDE_MINUTES minutes.", Look.Kind.INFO, errorMs(6000), listOf(
                PillAction("Undo") { Store.hiddenUntil = 0 },
            ))
        }
    }

    private fun hideBubble() {
        dropZones?.close()
        dropZones = null
        if (recorder.isRecording) {
            recorder.cancel()
            dropLive()
            removePill()
        }
        handler.removeCallbacks(becomeIdle)
        mic?.let { view -> runCatching { windowManager.removeView(view) } }
        mic = null
        micParams = null
        bubble?.let { view -> runCatching { windowManager.removeView(view) } }
        bubble = null
        bubbleSpinner = null
        bubbleSign = null
        bubbleParams = null
        shownLook = null
    }

    private fun isBusy(): Boolean = job?.isActive == true || voiceJob?.isActive == true || recorder.isRecording

    /** The button at its full size, until it has not been used for a while. */
    private fun stayAwake() {
        setIdle(false)
        handler.removeCallbacks(becomeIdle)
        if (shownLook?.shrink == true) handler.postDelayed(becomeIdle, IDLE_MS)
    }

    /** Small and pale, towards the nearer edge. The area that can be tapped stays the same. */
    private fun setIdle(idle: Boolean) {
        val params = bubbleParams ?: return
        val opacity = (shownLook?.opacity ?: 100) / 100f
        val atLeft = params.x + params.width / 2 < resources.displayMetrics.widthPixels / 2
        for (view in listOfNotNull(bubble, mic)) {
            view.pivotX = if (atLeft) 0f else params.width.toFloat()
            view.pivotY = params.height / 2f
            view.animate().scaleX(if (idle) 0.5f else 1f).scaleY(if (idle) 0.5f else 1f)
                .alpha(if (idle) opacity * 0.6f else opacity).setDuration(150).start()
        }
    }

    private fun setWorking(working: Boolean) {
        this.working = working
        if (working) withdrawUndo()
        stayAwake()
        drawState()
    }

    /** Shows on the button itself what a tap does now: fix, cancel or undo. */
    private fun drawState() {
        val view = bubble ?: return
        val sign = bubbleSign ?: return
        bubbleSpinner?.visibility = if (working) View.VISIBLE else View.GONE
        sign.visibility = if (working || undoOffered) View.VISIBLE else View.GONE
        sign.setImageResource(if (working) R.drawable.ic_cancel else R.drawable.ic_undo)
        // The spinner already dims the picture. The cross is small enough to leave the ring around it free.
        sign.setBackgroundColor(if (working) Color.TRANSPARENT else 0xCC0A1121.toInt())
        val space = view.layoutParams.width * (if (working) 33 else 24) / 100
        sign.setPadding(space, space, space, space)
        view.contentDescription = when {
            working -> "Fix Errors AI is working. Tap to cancel."
            undoOffered -> "Fix Errors AI. Tap to undo the last change, hold for more actions."
            else -> "Fix Errors AI. Tap to fix the text, hold for more actions."
        }
    }

    /**
     * For a few seconds after a change a tap on the button takes it back. Returns
     * what to add to the message instead when the button is not on the screen.
     */
    private fun offerUndo(): List<PillAction> {
        if (lastEdit == null) return emptyList()
        if (bubble == null) return listOf(PillAction("Undo") { undo() })
        undoOffered = true
        undoOfferedAt = SystemClock.uptimeMillis()
        handler.removeCallbacks(endUndoOffer)
        handler.postDelayed(endUndoOffer, maxOf(UNDO_MS, doneMs()))
        drawState()
        return emptyList()
    }

    /** The button fixes text again. The change can still be taken back from the hold menu. */
    private fun withdrawUndo() {
        handler.removeCallbacks(endUndoOffer)
        if (!undoOffered) return
        undoOffered = false
        drawState()
    }

    // ── Microphone button ────────────────────────────────────────────────────

    @SuppressLint("ClickableViewAccessibility")
    private fun showMic(look: ButtonLook, size: Int) {
        val view = buttonFrame(look, size, Look.LOGO_BACKGROUND, outlined = true)
        view.contentDescription = "Voice input. Hold and speak, or tap to start and tap again to finish."
        val icon = ImageView(this).apply { setImageResource(R.drawable.ic_mic) }
        view.addView(icon, FrameLayout.LayoutParams(size / 2, size / 2, Gravity.CENTER))

        var downAt = 0L
        var ignore = false
        var finishOnUp = false
        view.setOnTouchListener { _, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    stayAwake()
                    downAt = event.eventTime
                    ignore = false
                    finishOnUp = false
                    when {
                        // While the recording is being written down, a tap cancels it.
                        voiceJob?.isActive == true -> {
                            ignore = true
                            voiceJob?.cancel()
                        }
                        job?.isActive == true -> ignore = true
                        recorder.isRecording -> finishOnUp = true
                        else -> startRecording()
                    }
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    if (!ignore && recorder.isRecording) {
                        // Held: release ends it. A short tap keeps recording until the next tap.
                        if (finishOnUp || event.eventTime - downAt >= 500) stopAndTranscribe()
                        else showPill("Listening… tap the microphone again when you are done.", Look.Kind.RECORDING, 0)
                    }
                }
            }
            true
        }

        val params = overlayParams(size)
        if (runCatching { windowManager.addView(view, params) }.isSuccess) {
            mic = view
            micParams = params
            placeMic()
        }
    }

    /** On the side chosen in the settings, or the opposite one when there is no room. */
    private fun placeMic() {
        val view = mic ?: return
        val params = micParams ?: return
        val anchor = bubbleParams ?: return
        val screen = resources.displayMetrics
        val (x, y) = ButtonRules.micPlace(Store.settings.micSide, anchor.x, anchor.y, anchor.height, dp(8), screen.widthPixels, screen.heightPixels)
        params.x = x
        params.y = y
        runCatching { windowManager.updateViewLayout(view, params) }
    }

    private fun setMicRecording(recording: Boolean) {
        (mic?.background as? GradientDrawable)?.setColor(if (recording) Look.Kind.RECORDING.fill else Look.LOGO_BACKGROUND)
    }

    private fun startRecording() {
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            showPill("The microphone is not allowed yet. Open Fix Errors AI → Settings → Voice input and turn it on again.", Look.Kind.ERROR, errorMs(7000))
            return
        }
        // Reaching the length limit ends the recording as if the button was released.
        dropLive()
        val writer = startLive()
        live = writer
        val started = recorder.start({ sound, size -> writer?.send(sound, size) }) { handler.post { if (recorder.isRecording) stopAndTranscribe() } }
        if (!started) {
            dropLive()
            showPill("Could not start the microphone. Another app may be using it.", Look.Kind.ERROR, errorMs(6000))
            return
        }
        mic?.performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
        setMicRecording(true)
        showPill("Listening… release when you are done.", Look.Kind.RECORDING, 0)
    }

    /** Budgets count tokens before a request is sent, which is not possible for speech that is still being spoken. */
    private fun startLive(): LiveTranscriber? {
        val settings = Store.settings
        if (!settings.voiceLive || settings.geminiApiKey.isBlank() || ModelLimits.budgetsEnabled()) return null
        lateinit var writer: LiveTranscriber
        writer = LiveTranscriber(settings) { text -> handler.post { if (live === writer) showSpoken(text) } }
        return writer.takeIf { runCatching { it.start() }.isSuccess }
    }

    private fun dropLive() {
        live?.close()
        live = null
    }

    /** What was heard so far, in the message that is already on the screen. The newest words matter, so the start is cut. */
    private fun showSpoken(text: String) {
        if (text.isBlank()) return
        spokenShown = true
        pillLabel?.text = if (text.length <= SPOKEN_SHOWN) text else "…" + text.takeLast(SPOKEN_SHOWN).substringAfter(' ')
    }

    private fun cancelRecording() {
        recorder.cancel()
        dropLive()
        setMicRecording(false)
        showPill("Recording discarded.", Look.Kind.INFO, 2500)
    }

    private fun stopAndTranscribe() {
        val wav = recorder.stop()
        setMicRecording(false)
        if (wav == null) {
            dropLive()
            showPill("That was too short. Hold the microphone while you speak.", Look.Kind.INFO, 3500)
            return
        }
        transcribe(wav, live)
    }

    /** The text of the live connection, or null when it failed or heard nothing. Then the recording is sent instead. */
    private suspend fun finishLive(writer: LiveTranscriber): AiResult? = try {
        withTimeoutOrNull(LIVE_FINISH_MS) { writer.finish() }
    } catch (error: CancellationException) {
        throw error
    } catch (_: Exception) {
        null
    }

    /** Gets the text of a recording, from `writer` when it was heard live, and types it. On failure the recording is kept for "Try again". */
    private fun transcribe(wav: ByteArray, writer: LiveTranscriber? = null) {
        voiceJob?.cancel()
        failedVoice = null
        val settings = Store.settings
        val launched = scope.launch(start = CoroutineStart.LAZY) {
            val mine = coroutineContext[Job]
            setWorking(true)
            // Live text stays on the screen until the final one is there.
            if (!spokenShown || writer == null) showPill("Writing down what you said…", Look.Kind.WORKING, 0)
            val startedAt = System.currentTimeMillis()
            var writing = false
            try {
                val result = writer?.let { finishLive(it) } ?: AiClient.transcribe(wav, settings, settings.voiceFixGrammar)
                ensureActive()
                if (result.text.isBlank()) showPill("No speech was heard.", Look.Kind.INFO, 3500)
                else {
                    writing = true
                    withContext(NonCancellable) { typeSpoken(result.text, result.tokens, System.currentTimeMillis() - startedAt) }
                }
            } catch (error: CancellationException) {
                if (voiceJob === mine && !writing) showPill("Cancelled — nothing was typed.", Look.Kind.INFO, 3000)
                throw error
            } catch (error: Exception) {
                failedVoice = wav
                showPill(
                    "Could not write down what you said: ${error.message}\nYour recording is kept.",
                    Look.Kind.ERROR,
                    RETRY_MS,
                    listOf(
                        PillAction("Try again") { failedVoice?.let { transcribe(it) } },
                        PillAction("Discard") { failedVoice = null },
                    ),
                )
            } finally {
                writer?.close()
                if (live === writer) live = null
                if (voiceJob === mine) {
                    setWorking(job?.isActive == true)
                    scheduleFocusCheck()
                }
            }
        }
        voiceJob = launched
        launched.start()
    }

    /** Puts dictated text at the cursor of the focused field, replacing a selection. */
    private suspend fun typeSpoken(spoken: String, tokens: Tokens?, responseTimeMs: Long) {
        val node = focusedNode()
        var error: String? = null
        if (node == null || !isTextField(node) || node.isPassword) {
            error = "no text field is open."
        } else {
            val current = fieldText(node)
            var start = minOf(node.textSelectionStart, node.textSelectionEnd)
            var end = maxOf(node.textSelectionStart, node.textSelectionEnd)
            if (start < 0 || end > current.length) {
                start = current.length
                end = current.length
            }
            val (piece, _) = TextOps.insertAt(current, start, end, spoken)
            error = writeField(node, current, start, end, piece)
            if (error == null) rememberEdit(node, start, current.substring(start, end), piece)
        }
        Processor.record("", spoken, Actions.VOICE, error == null, error, tokens, responseTimeMs)
        if (error == null) {
            showPill("Typed what you said.", Look.Kind.SUCCESS, doneMs(), offerUndo())
        } else {
            copyToClipboard(spoken)
            showPill("Not typed: $error The text was copied — paste it where you need it.", Look.Kind.ERROR, errorMs(9000))
        }
    }

    // ── Status message ───────────────────────────────────────────────────────

    /** How long a "done" message stays, from the settings. */
    private fun doneMs(): Long = Store.settings.toastSeconds.coerceIn(Settings.TOAST_SECONDS) * 1000L

    /** Errors with a "Try again" button stay long enough to reach it. */
    private val RETRY_MS = 20_000L

    /** How long the final text of live voice input may take before the recording is sent instead. */
    private val LIVE_FINISH_MS = 6_000L

    /** Live text longer than this shows only its end. */
    private val SPOKEN_SHOWN = 120

    /** The message on the screen shows live text. */
    private var spokenShown = false

    /** Errors stay at least as long as they take to read. */
    private fun errorMs(atLeast: Long): Long = maxOf(atLeast, doneMs())

    /** A "done" message for results that were applied outside this service. */
    fun showMessage(message: String) = showPill(message, Look.Kind.SUCCESS, doneMs())

    /** The status message near the buttons. `actions` adds buttons such as "Try again" under the text. */
    private fun showPill(message: String, kind: Look.Kind, durationMs: Long, actions: List<PillAction> = emptyList()) {
        if (instance !== this) return
        removePill()
        val settings = Store.settings
        val look = Look.message(kind, settings)
        val textSize = settings.toastTextSize.coerceIn(Settings.TOAST_TEXT_SIZES)
        fun scaled(value: Int): Int = dp(value) * textSize / 14
        val metrics = resources.displayMetrics
        val faint = (look.text and 0x00FFFFFF) or 0x33000000
        val label = TextView(this).apply {
            text = message
            setTextColor(look.text)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, textSize.toFloat())
            maxLines = 5
            ellipsize = TextUtils.TruncateAt.END
            maxWidth = metrics.widthPixels - dp(32) - scaled(28)
            if (look.dot != null) {
                val dot = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(look.dot)
                    setBounds(0, 0, scaled(8), scaled(8))
                }
                setCompoundDrawablesRelative(dot, null, null, null)
                compoundDrawablePadding = scaled(8)
            }
        }
        val view = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(scaled(14), scaled(9), scaled(14), scaled(9))
            background = GradientDrawable().apply {
                cornerRadius = scaled(14).toFloat()
                setColor(look.background)
                if (look.dot != null) setStroke(dp(1), faint)
            }
            addView(label)
        }
        if (actions.isNotEmpty()) {
            val row = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.END
                setPadding(0, scaled(8), 0, 0)
            }
            for ((index, action) in actions.withIndex()) {
                val button = TextView(this).apply {
                    text = action.label
                    setTextColor(look.text)
                    setTextSize(TypedValue.COMPLEX_UNIT_SP, textSize.toFloat())
                    paint.isFakeBoldText = true
                    gravity = Gravity.CENTER
                    minHeight = dp(40)
                    setPadding(scaled(14), scaled(6), scaled(14), scaled(6))
                    background = GradientDrawable().apply {
                        cornerRadius = scaled(10).toFloat()
                        // The first button is the main one: filled. The others are outlined.
                        if (index == 0) setColor(faint)
                        setStroke(dp(1), (look.text and 0x00FFFFFF) or 0x66000000)
                    }
                    setOnClickListener {
                        removePill()
                        action.onTap()
                    }
                }
                val params = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
                if (index > 0) params.marginStart = scaled(8)
                row.addView(button, params)
            }
            view.addView(row)
        }
        var flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS
        // A message without buttons lets taps pass through to the app below.
        if (actions.isEmpty()) flags = flags or WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT, WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY, flags, PixelFormat.TRANSLUCENT,
        )
        when (settings.toastPosition) {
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
                // Under the buttons, or above them when they sit low on the screen.
                params.gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
                val anchor = bubbleParams
                val size = anchor?.height ?: dp(48)
                val bubbleY = anchor?.y ?: (metrics.heightPixels * 0.36f).toInt()
                val micY = micParams?.y ?: bubbleY
                params.y = if (bubbleY > metrics.heightPixels * 0.6f) maxOf(dp(32), minOf(bubbleY, micY) - dp(if (actions.isEmpty()) 120 else 190))
                else maxOf(bubbleY, micY) + size + dp(8)
            }
        }
        if (runCatching { windowManager.addView(view, params) }.isSuccess) {
            pill = view
            pillLabel = label
        }
        handler.removeCallbacks(hidePill)
        if (durationMs > 0) handler.postDelayed(hidePill, durationMs)
    }

    private fun removePill() {
        handler.removeCallbacks(hidePill)
        pill?.let { view -> runCatching { windowManager.removeView(view) } }
        pill = null
        pillLabel = null
        spokenShown = false
    }

    // ── Button gestures ──────────────────────────────────────────────────────

    /** Tap: fix spelling and grammar straight away. While working, tap cancels; right after a change, it undoes. */
    private fun onBubbleTap() {
        if (job?.isActive == true) {
            job?.cancel()
            return
        }
        if (voiceJob?.isActive == true) {
            voiceJob?.cancel()
            return
        }
        if (recorder.isRecording) {
            cancelRecording()
            return
        }
        if (undoOffered) {
            undo()
            return
        }
        val target = capture(Store.settings.autoSelectAll) ?: return
        launchAction(target, Actions.FIX_GRAMMAR, "", null)
    }

    /** Hold: open the full action menu for the field. */
    private fun onBubbleLongPress() {
        if (job?.isActive == true || voiceJob?.isActive == true || recorder.isRecording) return
        val target = capture(allowWholeField = true, quiet = true)
        menuTarget = target
        openSheet(if (target != null) ActionsActivity.MODE_MENU else ActionsActivity.MODE_REVIEW, target != null)
    }

    private fun openSheet(mode: String, hasTarget: Boolean) {
        val intent = Intent(this, ActionsActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP)
            .putExtra(ActionsActivity.EXTRA_MODE, mode)
            .putExtra(ActionsActivity.EXTRA_SINK, if (hasTarget) ActionsActivity.SINK_FIELD else ActionsActivity.SINK_CLIPBOARD)
        runCatching { startActivity(intent) }
            .onFailure { showPill("Could not open the action menu.", Look.Kind.ERROR, errorMs(4000)) }
    }

    // ── Called by the action panel ───────────────────────────────────────────

    /** The text the open action panel works on. */
    fun menuText(): String? = menuTarget?.original

    /** Runs an action on the field the menu was opened for, after the panel has closed. */
    fun runOnTarget(action: String, context: String) {
        val target = menuTarget
        if (target == null) {
            showPill("The text field is no longer available.", Look.Kind.ERROR, errorMs(4000))
            return
        }
        handler.postDelayed({ launchAction(target, action, context, null) }, 250)
    }

    fun hasPendingRetry(): Boolean = pendingRetry != null

    fun retryWith(override: ModelOverride) {
        val retry = pendingRetry
        if (retry == null) {
            showPill("This retry expired. Run the action again.", Look.Kind.ERROR, errorMs(4000))
            return
        }
        handler.postDelayed({ launchAction(retry.target, retry.action, retry.context, override) }, 250)
    }

    /** "Try again" in the error message: the same action, text and model. */
    private fun retrySame() {
        val retry = pendingRetry
        if (retry == null) {
            showPill("This retry expired. Run the action again.", Look.Kind.ERROR, errorMs(4000))
            return
        }
        launchAction(retry.target, retry.action, retry.context, null)
    }

    /** Writes a result the user reviewed and edited in the panel. */
    fun applyReviewed(sourceText: String, resultText: String, action: String, tokens: Tokens?, responseTimeMs: Long) {
        val target = menuTarget ?: return
        scope.launch {
            delay(300)
            finish(target, TextOps.matchEdgeWhitespace(target.original, resultText), action, tokens, responseTimeMs, sourceText)
        }
    }

    // ── Running an action ────────────────────────────────────────────────────

    private fun launchAction(target: FieldTarget, action: String, context: String, override: ModelOverride?) {
        job?.cancel()
        pendingRetry = null
        // Lazy, so `job` already points at this coroutine when its body starts.
        val launched = scope.launch(start = CoroutineStart.LAZY) {
            val mine = coroutineContext[Job]
            setWorking(true)
            // From here on a tap no longer cancels: half a replacement would be worse than a whole one.
            var writing = false
            try {
                if (action != Actions.TRANSLIT) {
                    showPill("Waiting for ${AiClient.firstProviderName(Store.settings, override)}…", Look.Kind.WORKING, 0)
                }
                val generated = Processor.generate(target.original, action, context, override) { fallback ->
                    handler.post { if (job === mine) showPill("Trying ${fallback.displayName} fallback…", Look.Kind.WORKING, 0) }
                }
                // A cancel that arrived with the answer still means "leave my text alone".
                ensureActive()
                writing = true
                withContext(NonCancellable) { finish(target, generated.text, action, generated.tokens, generated.responseTimeMs, target.original) }
            } catch (error: CancellationException) {
                // Quiet when a newer request replaced this one, and when the text is already in the field.
                if (job === mine && !writing) showPill("Cancelled — your text was left unchanged.", Look.Kind.INFO, 3000)
                throw error
            } catch (error: Exception) {
                pendingRetry = PendingRetry(target, action, context)
                val actions = buildList {
                    add(PillAction("Try again") { retrySame() })
                    // Busy or slow: another model often works straight away.
                    if (AiClient.isRetryable(error)) add(PillAction("Other model") { openSheet(ActionsActivity.MODE_RETRY, true) })
                }
                showPill("Error: ${error.message}\nYour text was left unchanged.", Look.Kind.ERROR, RETRY_MS, actions)
            } finally {
                if (job === mine) {
                    setWorking(voiceJob?.isActive == true)
                    scheduleFocusCheck()
                }
            }
        }
        job = launched
        launched.start()
    }

    private suspend fun finish(target: FieldTarget, fixed: String, action: String, tokens: Tokens?, responseTimeMs: Long, historyOriginal: String) {
        val outcome = applyText(target, fixed)
        Processor.record(historyOriginal, fixed, action, outcome.replaced, outcome.error, tokens, responseTimeMs)
        if (outcome.replaced) {
            rememberEdit(target.node, outcome.start, target.original, fixed)
            showPill(Processor.doneMessage(action, target.original, fixed), Look.Kind.SUCCESS, doneMs(), offerUndo())
        } else {
            copyToClipboard(fixed)
            showPill("Not applied: ${outcome.error} The result was copied — paste it where you need it.", Look.Kind.ERROR, errorMs(9000))
        }
    }

    private fun rememberEdit(node: AccessibilityNodeInfo, start: Int, before: String, after: String) {
        // Nothing changed, or nothing left to look for in the field.
        lastEdit = if (before == after || after.isEmpty()) null
        else LastEdit(FieldTarget(node, start, start + after.length, after), before)
    }

    /** For the action panel: the field it was opened for still has a change to take back. */
    fun canUndo(): Boolean = lastEdit != null && lastEdit?.target?.node == menuTarget?.node

    /** Called by the panel, which closes first. */
    fun undoFromMenu() {
        handler.postDelayed({ undo() }, 250)
    }

    /** Puts back the text from before the last change, also when more was typed around it since. */
    private fun undo() {
        val edit = lastEdit ?: return
        if (job?.isActive == true || voiceJob?.isActive == true) return
        lastEdit = null
        withdrawUndo()
        scope.launch {
            val outcome = applyText(edit.target, edit.before)
            if (outcome.replaced) {
                showPill("Your text is back.", Look.Kind.INFO, 2500)
            } else if (edit.before.isEmpty()) {
                showPill("Not undone: ${outcome.error}", Look.Kind.ERROR, errorMs(6000))
            } else {
                copyToClipboard(edit.before)
                showPill("Not undone: ${outcome.error} Your earlier text was copied — paste it where you need it.", Look.Kind.ERROR, errorMs(9000))
            }
        }
    }

    private suspend fun applyText(target: FieldTarget, fixed: String): ApplyOutcome {
        val node = target.node
        if (!runCatching { node.refresh() }.getOrDefault(false)) return ApplyOutcome(false, "the text field is no longer available.")
        val current = fieldText(node)
        var start = target.start
        var end = target.end
        if (end > current.length || current.substring(start, end) != target.original) {
            // The field changed while the AI was working; replace only if the
            // original text can still be found in exactly one place.
            val first = if (target.original.isEmpty()) -1 else current.indexOf(target.original)
            if (first < 0 || current.indexOf(target.original, first + 1) >= 0) {
                return ApplyOutcome(false, "the text changed while the AI was working.")
            }
            start = first
            end = first + target.original.length
        }
        val error = writeField(node, current, start, end, fixed)
        return ApplyOutcome(error == null, error, start)
    }

    /**
     * Replaces `start..end` of the field, which holds `current`, with `piece`.
     * Returns null when the field took it, or what went wrong.
     */
    private suspend fun writeField(node: AccessibilityNodeInfo, current: String, start: Int, end: Int, piece: String): String? {
        val updated = current.substring(0, start) + piece + current.substring(end)
        // Nothing to change: leave the field, and any formatting in it, alone.
        if (updated == current) return null
        val arguments = Bundle().apply {
            putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, updated)
        }
        var written = Written.NO
        if (runCatching { node.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, arguments) }.getOrDefault(false)) {
            written = awaitWritten(node, current, updated)
        }
        if (written == Written.NO) {
            // Some fields refuse "set text", or say yes and ignore it, but accept a paste over a selection.
            val selection = Bundle().apply {
                putInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_START_INT, start)
                putInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_END_INT, end)
            }
            if (runCatching { node.performAction(AccessibilityNodeInfo.ACTION_SET_SELECTION, selection) }.getOrDefault(false)) {
                copyToClipboard(piece)
                if (runCatching { node.performAction(AccessibilityNodeInfo.ACTION_PASTE) }.getOrDefault(false)) {
                    written = awaitWritten(node, current, updated)
                }
            }
        }
        if (written == Written.NO) return "this field did not accept the text."
        if (written == Written.PARTLY) return "only a part of the text fits in this field."
        // Leave the cursor at the end of what was written.
        val cursor = Bundle().apply {
            putInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_START_INT, start + piece.length)
            putInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_END_INT, start + piece.length)
        }
        runCatching { node.performAction(AccessibilityNodeInfo.ACTION_SET_SELECTION, cursor) }
        return null
    }

    /** Reads the field back until the new text is there. Some apps answer "done" and change nothing. */
    private suspend fun awaitWritten(node: AccessibilityNodeInfo, before: String, wanted: String): Written {
        var result = Written.NO
        repeat(10) {
            // A field that is gone cannot be checked. It said yes, so believe it.
            if (!runCatching { node.refresh() }.getOrDefault(false)) return Written.YES
            result = TextOps.checkWritten(before, wanted, fieldText(node))
            if (result == Written.YES) return result
            delay(100)
        }
        return result
    }

    private fun copyToClipboard(text: String) {
        runCatching {
            val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            clipboard.setPrimaryClip(ClipData.newPlainText("Fix Errors AI", text))
        }
    }
}
