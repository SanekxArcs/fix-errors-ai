package com.sanekxarcs.fixerrors

import android.content.ClipboardManager
import android.content.ComponentName
import android.content.Context
import android.graphics.Rect
import android.os.Looper
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import android.view.accessibility.AccessibilityNodeInfo
import android.view.accessibility.AccessibilityWindowInfo
import android.widget.TextView
import androidx.test.core.app.ApplicationProvider
import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.service.ButtonTile
import com.sanekxarcs.fixerrors.service.FixAccessibilityService
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ServiceController
import org.robolectric.annotation.Config
import org.robolectric.shadow.api.Shadow
import org.robolectric.shadows.ShadowAudioRecord
import org.robolectric.shadows.ShadowWindowManagerImpl
import java.net.InetAddress
import java.net.ServerSocket
import java.time.Duration

/** The floating button from the outside: what appears on the screen and what ends up in the field. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w412dp-h892dp-420dpi")
class ServiceTest {
    private lateinit var controller: ServiceController<FixAccessibilityService>
    private lateinit var service: FixAccessibilityService
    private var focus: AccessibilityNodeInfo? = null

    @Before
    fun start() {
        Store.init(ApplicationProvider.getApplicationContext())
        Store.settings = Settings()
        Store.hiddenUntil = 0
        Store.bubbleX = -1
        Store.bubbleY = -1
        controller = Robolectric.buildService(FixAccessibilityService::class.java).create()
        service = controller.get()
        service.inputFocus = { focus }
        // What the system calls when the service is switched on.
        FixAccessibilityService::class.java.getDeclaredMethod("onServiceConnected").apply { isAccessible = true }.invoke(service)
        pass(1000)
    }

    @After
    fun stop() {
        controller.destroy()
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /** Lets time pass. History is written on another thread, so give that a moment too. */
    private fun pass(ms: Long) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(ms))

    private fun waitUntil(what: String, condition: () -> Boolean) {
        repeat(100) {
            if (condition()) return
            Thread.sleep(10)
            pass(50)
        }
        throw AssertionError("Never happened: $what. On the screen: ${messages()}")
    }

    private fun views(): List<View> =
        Shadow.extract<ShadowWindowManagerImpl>(service.getSystemService(Context.WINDOW_SERVICE) as WindowManager).views

    private fun button(): View? = views().firstOrNull { it.contentDescription?.startsWith("Fix Errors AI") == true }

    private fun allViews(view: View): List<View> =
        listOf(view) + ((view as? android.view.ViewGroup)?.let { group -> (0 until group.childCount).flatMap { allViews(group.getChildAt(it)) } } ?: emptyList())

    private fun messages(): List<String> = views().flatMap(::allViews).filterIsInstance<TextView>().map { it.text.toString() }

    private fun clipboard(): String? =
        (service.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).primaryClip?.getItemAt(0)?.text?.toString()

    private fun event() {
        service.onAccessibilityEvent(AccessibilityEvent(AccessibilityEvent.TYPE_WINDOWS_CHANGED))
        pass(1000)
    }

    private fun touch(view: View, action: Int, x: Float = 10f, y: Float = 10f) {
        val event = MotionEvent.obtain(0, 0, action, x, y, 0)
        view.dispatchTouchEvent(event)
        event.recycle()
    }

    /** A text field of another app. `accepts` is asked before a change is taken over. */
    private fun field(text: String, accepts: (Int) -> Boolean = { true }): AccessibilityNodeInfo {
        val node = AccessibilityNodeInfo.obtain(View(service))
        node.packageName = "com.example.chat"
        node.isEditable = true
        node.text = text
        node.setTextSelection(text.length, text.length)
        shadowOf(node).setRefreshReturnValue(true)
        shadowOf(node).setOnPerformActionListener { action, arguments ->
            if (accepts(action)) {
                when (action) {
                    AccessibilityNodeInfo.ACTION_SET_TEXT ->
                        node.text = arguments.getCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE)
                    AccessibilityNodeInfo.ACTION_SET_SELECTION -> node.setTextSelection(
                        arguments.getInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_START_INT),
                        arguments.getInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_END_INT),
                    )
                    AccessibilityNodeInfo.ACTION_PASTE ->
                        node.text = node.text.toString().replaceRange(node.textSelectionStart, node.textSelectionEnd, clipboard().orEmpty())
                }
            }
            true
        }
        return node
    }

    private fun keyboard(height: Int) {
        val window = AccessibilityWindowInfo()
        shadowOf(window).setType(AccessibilityWindowInfo.TYPE_INPUT_METHOD)
        shadowOf(window).setBoundsInScreen(Rect(0, 2340 - height, 1080, 2340))
        shadowOf(service).setWindows(listOf(window))
    }

    /** Holds the button and picks the keyboard layout fix, the one action that needs no network. */
    private fun fixLayout() {
        val button = button()!!
        touch(button, MotionEvent.ACTION_DOWN)
        pass(1000)
        touch(button, MotionEvent.ACTION_UP)
        service.runOnTarget(Actions.TRANSLIT, "")
        pass(300)
    }

    // ── The button ───────────────────────────────────────────────────────────

    @Test
    fun buttonFollowsTheTextField() {
        assertNull(button())
        focus = field("text")
        event()
        assertNotNull(button())
        focus = null
        event()
        assertNull(button())
    }

    @Test
    fun buttonAppearsWhileEventsKeepComing() {
        focus = field("text")
        repeat(10) {
            service.onAccessibilityEvent(AccessibilityEvent(AccessibilityEvent.TYPE_VIEW_TEXT_CHANGED))
            pass(100)
        }
        assertNotNull(button())
    }

    @Test
    fun openKeyboardIsEnough() {
        keyboard(height = 900)
        event()
        assertNotNull(button())
        // The strip shown with a hardware keyboard is not an open keyboard.
        keyboard(height = 60)
        event()
        assertNull(button())
    }

    @Test
    fun noButtonForPasswords() {
        focus = field("secret").apply { isPassword = true }
        keyboard(height = 900)
        event()
        assertNull(button())

        // The focus is not reported, but the password field is on the screen.
        focus = null
        val root = AccessibilityNodeInfo().apply { packageName = "com.example.bank" }
        shadowOf(root).addChild(field("").apply { isPassword = true; isVisibleToUser = true })
        shadowOf(service).setRootInActiveWindow(root)
        event()
        assertNull(button())
    }

    // ── Replacing text ───────────────────────────────────────────────────────

    @Test
    fun textIsReplacedInTheField() {
        val field = field("ghbdsn")
        focus = field
        event()
        fixLayout()
        waitUntil("the text was replaced") { field.text.toString() == "привіт" }
        waitUntil("the message") { messages().any { it.contains("Layout fixed!") } }
    }

    @Test
    fun fieldThatIgnoresSetTextGetsAPaste() {
        val field = field("ghbdsn") { it != AccessibilityNodeInfo.ACTION_SET_TEXT }
        focus = field
        event()
        fixLayout()
        waitUntil("the text was pasted") { field.text.toString() == "привіт" }
        waitUntil("the message") { messages().any { it.contains("Layout fixed!") } }
    }

    @Test
    fun fieldThatIgnoresEverythingIsReportedAndTheResultIsCopied() {
        val field = field("ghbdsn") { false }
        focus = field
        event()
        fixLayout()
        waitUntil("the error") { messages().any { it.contains("did not accept") } }
        assertEquals("ghbdsn", field.text.toString())
        assertEquals("привіт", clipboard())
        assertTrue(messages().none { it.contains("Layout fixed!") })
    }

    private fun offersUndo() = button()?.contentDescription?.contains("undo") == true

    private fun tapButton() {
        touch(button()!!, MotionEvent.ACTION_DOWN)
        touch(button()!!, MotionEvent.ACTION_UP)
    }

    // ── Undo ─────────────────────────────────────────────────────────────────

    private fun tap(label: String) = views().flatMap(::allViews).filterIsInstance<TextView>().first { it.text.toString() == label }.performClick()

    @Test
    fun undoPutsTheTextBack() {
        val field = field("ghbdsn")
        focus = field
        event()
        fixLayout()
        waitUntil("the undo button") { offersUndo() }
        assertTrue(service.canUndo())
        // More was typed in the meantime. That stays.
        field.text = "привіт, Tom"
        // It is on the button, not in the message.
        assertFalse("Undo" in messages())
        tapButton()
        waitUntil("the text is back") { field.text.toString() == "ghbdsn, Tom" }
        assertFalse(service.canUndo())
    }

    @Test
    fun undoAfterTheTextIsGoneCopiesIt() {
        val field = field("ghbdsn")
        focus = field
        event()
        fixLayout()
        waitUntil("the undo button") { offersUndo() }
        field.text = "something else"
        tapButton()
        waitUntil("the error") { messages().any { it.startsWith("Not undone") } }
        assertEquals("something else", field.text.toString())
        assertEquals("ghbdsn", clipboard())
    }

    // ── Hiding the button ────────────────────────────────────────────────────

    /** Drags the button onto the target with this text and lets go. */
    private fun dropOn(target: String) {
        val button = button()!!
        touch(button, MotionEvent.ACTION_DOWN)
        touch(button, MotionEvent.ACTION_MOVE, 200f, 200f)
        val zone = views().flatMap(::allViews).filterIsInstance<TextView>().first { target in it.text }
        val row = zone.parent as View
        row.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY), View.MeasureSpec.UNSPECIFIED)
        row.layout(0, 0, 1080, row.measuredHeight)
        val place = IntArray(2).also(row::getLocationOnScreen)
        val x = place[0] + zone.left + zone.width / 2f
        val y = place[1] + zone.top + zone.height / 2f
        touch(button, MotionEvent.ACTION_MOVE, x, y)
        touch(button, MotionEvent.ACTION_UP, x, y)
        pass(1000)
    }

    @Test
    fun buttonCanBeHiddenInOneApp() {
        focus = field("text")
        event()
        dropOn("Not in")
        assertEquals(listOf("com.example.chat"), Store.settings.hiddenApps)
        assertNull(button())
        focus = field("text").apply { packageName = "com.example.mail" }
        event()
        assertNotNull(button())
    }

    @Test
    fun buttonCanBeHiddenForAWhile() {
        focus = field("text")
        event()
        dropOn("Hide for")
        assertNull(button())
        assertTrue(Store.hiddenUntil > System.currentTimeMillis())
        tap("Undo")
        pass(1000)
        assertNotNull(button())
    }

    @Test
    fun draggingElsewhereOnlyMovesTheButton() {
        focus = field("text")
        event()
        val button = button()!!
        touch(button, MotionEvent.ACTION_DOWN)
        touch(button, MotionEvent.ACTION_MOVE, -300f, 200f)
        assertTrue(messages().any { "Not in" in it })
        touch(button, MotionEvent.ACTION_UP, -300f, 200f)
        event()
        assertNotNull(button())
        assertTrue(messages().none { "Not in" in it })
        assertTrue(Store.settings.hiddenApps.isEmpty())
    }

    private fun place() = (button()!!.layoutParams as WindowManager.LayoutParams).x

    @Test
    fun buttonSticksToTheEdge() {
        Store.settings = Settings(bubbleSnap = true)
        focus = field("text")
        event()
        val right = place()
        assertEquals(service.resources.displayMetrics.widthPixels, right + button()!!.layoutParams.width)
        fun drag(dx: Float) {
            touch(button()!!, MotionEvent.ACTION_DOWN)
            touch(button()!!, MotionEvent.ACTION_MOVE, 10f + dx, 10f)
            touch(button()!!, MotionEvent.ACTION_UP, 10f + dx, 10f)
            pass(300)
        }
        drag(-200f)
        assertEquals(right, place())
        drag(-800f)
        assertEquals(0, place())
        drag(800f)
        assertEquals(right, place())
    }

    @Test
    fun buttonShrinksUntilItIsTouched() {
        Store.settings = Settings(bubbleShrink = true)
        focus = field("text")
        event()
        assertEquals(1f, button()!!.scaleX)
        pass(6000)
        assertEquals(0.5f, button()!!.scaleX)
        touch(button()!!, MotionEvent.ACTION_DOWN)
        pass(300)
        assertEquals(1f, button()!!.scaleX)
        touch(button()!!, MotionEvent.ACTION_CANCEL)
    }

    @Test
    fun tileShowsAndHidesTheButton() {
        android.provider.Settings.Secure.putString(
            service.contentResolver, android.provider.Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES,
            ComponentName(service, FixAccessibilityService::class.java).flattenToString(),
        )
        focus = field("text")
        event()
        val tile = Robolectric.buildService(ButtonTile::class.java).create().get()
        tile.onClick()
        pass(1000)
        assertNull(button())
        tile.onClick()
        pass(1000)
        assertNotNull(button())
        // Hidden for a while counts as off, so one tap brings it back.
        Store.hiddenUntil = System.currentTimeMillis() + 60_000
        pass(1000)
        assertNull(button())
        tile.onClick()
        pass(1000)
        assertNotNull(button())
    }

    @Test
    fun wordsToKeepAreInThePrompt() {
        assertFalse(AiClient.buildPrompt(Actions.FIX_GRAMMAR, "text", "").contains("never correct"))
        Store.settings = Settings(keepWords = "GitHub")
        assertTrue(AiClient.buildPrompt(Actions.FIX_GRAMMAR, "text", "").contains("never correct, translate or replace them: GitHub."))
        assertTrue(AiClient.buildPrompt(Actions.REPLY_ASSIST, "text", "hi").contains("GitHub"))
        // The text itself is the prompt here, so nothing is added.
        assertEquals("text", AiClient.buildPrompt(Actions.AI_PROMPT, "text", ""))
    }

    @Test
    fun undoIsOfferedOnlyForAWhileAndOnlyInItsField() {
        focus = field("ghbdsn")
        event()
        fixLayout()
        waitUntil("the undo button") { offersUndo() }
        pass(7000)
        assertFalse(offersUndo())
        assertTrue(service.canUndo())

        focus = field("ghbdsn")
        event()
        fixLayout()
        waitUntil("the undo button") { offersUndo() }
        focus = field("another field")
        event()
        assertFalse(offersUndo())
    }

    @Test
    fun workingButtonCancels() {
        // A server that accepts the request and never answers.
        ServerSocket(0, 5, InetAddress.getByName("127.0.0.1")).use { server ->
            Store.settings = Settings(aiProvider = "lmstudio", lmStudioUrl = "http://127.0.0.1:${server.localPort}")
            val field = field("teh cat")
            focus = field
            event()
            tapButton()
            waitUntil("the cancel sign") { button()!!.contentDescription.contains("cancel") }
            val connection = server.accept()
            tapButton()
            // On a phone the cancel closes the connection. The plain Java client here waits for the other side.
            connection.close()
            server.close()
            waitUntil("the message") { messages().any { it.startsWith("Cancelled") } }
            waitUntil("the normal button") { button()!!.contentDescription.contains("Tap to fix") }
            assertEquals("teh cat", field.text.toString())
        }
    }

    // ── The microphone ───────────────────────────────────────────────────────

    /** A microphone that hears two seconds of speech, or nothing, and then silence. It runs faster than real time. */
    private fun microphone(speech: Boolean) {
        shadowOf(service.application).grantPermissions(android.Manifest.permission.RECORD_AUDIO)
        var heard = 0
        ShadowAudioRecord.setSource(object : ShadowAudioRecord.AudioRecordSource {
            override fun readInByteArray(audioData: ByteArray, offsetInBytes: Int, sizeInBytes: Int, isBlocking: Boolean): Int {
                Thread.sleep(2)
                for (i in 0 until sizeInBytes) audioData[offsetInBytes + i] = if (speech && heard < 64_000 && i % 4 == 1) 0x20 else 0
                heard += sizeInBytes
                return sizeInBytes
            }
        })
    }

    /** Presses the microphone, for long enough to count as holding or not. */
    private fun pressMicrophone(letGo: Boolean) {
        focus = field("")
        event()
        val mic = views().first { it.contentDescription?.startsWith("Voice input") == true }
        touch(mic, MotionEvent.ACTION_DOWN)
        if (letGo) touch(mic, MotionEvent.ACTION_UP)
    }

    @Test
    fun silenceEndsATappedRecording() {
        Store.settings = Settings(voiceEnabled = true, voiceSilenceMs = 1000)
        microphone(speech = true)
        pressMicrophone(letGo = true)
        assertTrue(messages().any { "ends after 1 s of silence" in it })
        // There is no API key, so writing it down fails. That it was tried is enough.
        waitUntil("the recording ended") { messages().any { it.startsWith("Could not write down") } }
    }

    @Test
    fun recordingWithoutSpeechIsDropped() {
        Store.settings = Settings(voiceEnabled = true, voiceSilenceMs = 1000)
        microphone(speech = false)
        pressMicrophone(letGo = true)
        waitUntil("the recording was dropped") { "No speech was heard." in messages() }
    }

    @Test
    fun silenceDoesNotEndAHeldRecording() {
        Store.settings = Settings(voiceEnabled = true, voiceSilenceMs = 1000)
        microphone(speech = true)
        pressMicrophone(letGo = false)
        Thread.sleep(300)
        pass(300)
        assertTrue(messages().any { "release when you are done" in it })
    }

    // ── The message ──────────────────────────────────────────────────────────

    /** The window of the message with this text. */
    private fun messageWindow(text: String): WindowManager.LayoutParams =
        views().first { view -> allViews(view).any { it is TextView && text in it.text } }.layoutParams as WindowManager.LayoutParams

    /** Shows a message with these settings and tells where it is: gravity and y. */
    private fun messagePlace(settings: Settings): Pair<Int, Int> {
        Store.settings = settings
        event()
        service.showMessage("Hello")
        return messageWindow("Hello").let { it.gravity to it.y }
    }

    /** 420 dpi, rounded down as in the service. */
    private fun dp(value: Int) = (value * 2.625f).toInt()

    @Test
    fun messageGoesToTheChosenPlace() {
        assertEquals((Gravity.TOP or Gravity.CENTER_HORIZONTAL) to dp(56), messagePlace(Settings(toastPosition = "top")))
        assertEquals(Gravity.CENTER to 0, messagePlace(Settings(toastPosition = "center")))
        assertEquals((Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL) to dp(96), messagePlace(Settings(toastPosition = "bottom")))
        assertEquals(1, messages().count { it == "Hello" })
    }

    @Test
    fun messageStaysNearTheButton() {
        val top = Gravity.TOP or Gravity.CENTER_HORIZONTAL
        // No button on the screen: as if it was at its first place.
        val usual = (service.resources.displayMetrics.heightPixels * 0.36f).toInt()
        assertEquals(top to usual + dp(48) + dp(8), messagePlace(Settings()))

        focus = field("text")
        Store.bubbleY = 300
        assertEquals(top to 300 + dp(60) + dp(8), messagePlace(Settings(bubbleSize = 60)))
        // Under the microphone, which is under the button.
        assertEquals(top to 300 + 2 * (dp(48) + dp(8)), messagePlace(Settings(voiceEnabled = true)))

        // Low on the screen: above both.
        focus = null
        event()
        focus = field("text")
        Store.bubbleY = 2000
        assertEquals(top to 2000 - dp(120), messagePlace(Settings()))
        assertEquals(top to 2000 - dp(48) - dp(8) - dp(120), messagePlace(Settings(voiceEnabled = true, micSide = "top")))
    }

    @Test
    fun onlyAMessageWithButtonsTakesTaps() {
        fun letsTapsThrough(text: String) = messageWindow(text).flags and WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE != 0
        service.showMessage("Hello")
        assertTrue(letsTapsThrough("Hello"))
        focus = field("text")
        event()
        dropOn("Hide for")
        assertFalse(letsTapsThrough("is hidden for"))
    }

    @Test
    fun messageGoesAwayByItself() {
        Store.settings = Settings(toastSeconds = 3)
        service.showMessage("First")
        pass(2000)
        // A new message starts its own time.
        service.showMessage("Second")
        assertFalse("First" in messages())
        pass(2000)
        assertTrue("Second" in messages())
        pass(1500)
        assertFalse("Second" in messages())
    }

    @Test
    fun tappedButtonClosesItsMessageBeforeItActs() {
        // Nothing listens there, so the action fails at once.
        val port = ServerSocket(0, 5, InetAddress.getByName("127.0.0.1")).use { it.localPort }
        Store.settings = Settings(aiProvider = "lmstudio", lmStudioUrl = "http://127.0.0.1:$port")
        focus = field("teh cat")
        Store.bubbleY = 2000
        event()
        tapButton()
        waitUntil("the error") { "Try again" in messages() }
        // Buttons make the message higher, so it keeps more distance.
        assertEquals(2000 - dp(190), messageWindow("Error: ").y)
        // The new attempt gets a server that never answers: a refused one can fail before the check below.
        ServerSocket(0, 5, InetAddress.getByName("127.0.0.1")).use { server ->
            Store.settings = Store.settings.copy(lmStudioUrl = "http://127.0.0.1:${server.localPort}")
            tap("Try again")
            // The message of the new attempt is not the one that was closed.
            assertFalse("Try again" in messages())
            assertTrue(messages().any { it.startsWith("Waiting for") })
        }
    }
}
