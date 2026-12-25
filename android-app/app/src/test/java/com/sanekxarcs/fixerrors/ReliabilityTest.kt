package com.sanekxarcs.fixerrors

import com.sanekxarcs.fixerrors.ai.AiClient
import com.sanekxarcs.fixerrors.ai.AiException
import com.sanekxarcs.fixerrors.core.ButtonRules
import com.sanekxarcs.fixerrors.core.FieldState
import com.sanekxarcs.fixerrors.core.TextOps
import com.sanekxarcs.fixerrors.core.TextOps.Written
import com.sanekxarcs.fixerrors.data.ModelLimitException
import com.sanekxarcs.fixerrors.data.Settings
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/** The user's text must never be replaced by something broken. */
class ReliabilityTest {
    private fun gemini(text: String, finish: String) = JSONObject(
        """{"candidates":[{"content":{"parts":[{"text":"hidden","thought":true},{"text":"$text"}]},"finishReason":"$finish"}],"usageMetadata":{"totalTokenCount":7}}"""
    )

    private fun lmStudio(text: String, finish: String) = JSONObject("""{"choices":[{"message":{"content":"$text"},"finish_reason":"$finish"}]}""")

    @Test
    fun completeAnswersAreUsed() {
        val answer = AiClient.readGemini(gemini("Fixed text.", "STOP"), "Fixd text.")
        assertEquals("Fixed text.", answer.text)
        assertEquals(7, answer.tokens?.total)
        assertEquals("Fixed.", AiClient.readLmStudio(lmStudio("<think>hm</think> Fixed.", "stop"), "Fixd.").text)
    }

    @Test
    fun answersThatWereCutOffAreRejected() {
        val error = assertThrows(AiException::class.java) { AiClient.readGemini(gemini("Fixed te", "MAX_TOKENS"), "Fixd text.") }
        assertTrue(AiClient.isRetryable(error))
        assertThrows(AiException::class.java) { AiClient.readGemini(gemini("Fixed te", "SAFETY"), "Fixd text.") }
        assertThrows(AiException::class.java) { AiClient.readLmStudio(lmStudio("Fixed te", "length"), "Fixd text.") }
        assertThrows(AiException::class.java) { AiClient.readLmStudio(lmStudio("<think>I should", "stop"), "Fixd text.") }
    }

    @Test
    fun anotherModelIsOfferedWhenItCanHelp() {
        assertTrue(AiClient.isRetryable(ModelLimitException("This model is cooling down.")))
        assertFalse(AiClient.isRetryable(AiException("API key not valid.", false)))
    }

    @Test
    fun theDefaultFallbackIsAnotherModel() {
        val settings = Settings(fallbackProvider = "gemini")
        assertNotEquals(AiClient.primaryTarget(settings), AiClient.fallbackTarget(settings))
    }

    @Test
    fun writingIsCheckedAgainstTheField() {
        assertEquals(Written.YES, TextOps.checkWritten("teh cat", "the cat", "the cat\n"))
        assertEquals(Written.NO, TextOps.checkWritten("teh cat", "the cat", "teh cat"))
        assertEquals(Written.NO, TextOps.checkWritten("teh cat", "the cat", ""))
        assertEquals(Written.PARTLY, TextOps.checkWritten("teh cat", "the cat sat down", "the cat sat"))
        // An app that turns Markdown into formatting did take the text.
        assertEquals(Written.YES, TextOps.checkWritten("bold", "**bold** text", "bold text"))
    }

    @Test
    fun buttonFollowsTheFieldAndTheKeyboard() {
        assertTrue(ButtonRules.shouldShow(FieldState(textField = true)))
        assertTrue(ButtonRules.shouldShow(FieldState(keyboardOpen = true)))
        assertTrue(ButtonRules.shouldShow(FieldState(textField = true, screenLocked = true)))
        assertFalse(ButtonRules.shouldShow(FieldState()))
        assertFalse(ButtonRules.shouldShow(FieldState(keyboardOpen = true, screenLocked = true)))
        assertFalse(ButtonRules.shouldShow(FieldState(textField = true, password = true)))
        assertFalse(ButtonRules.shouldShow(FieldState(keyboardOpen = true, password = true)))
        assertFalse(ButtonRules.shouldShow(FieldState(textField = true, ownApp = true)))
    }

    @Test
    fun microphoneSitsOnTheChosenSide() {
        fun place(side: String, x: Int, y: Int) = ButtonRules.micPlace(side, x, y, size = 100, gap = 10, screenWidth = 1000, screenHeight = 2000)
        assertEquals(500 to 610, place("bottom", 500, 500))
        assertEquals(500 to 390, place("top", 500, 500))
        assertEquals(390 to 500, place("left", 500, 500))
        assertEquals(610 to 500, place("right", 500, 500))
        // No room there: the opposite side.
        assertEquals(500 to 1790, place("bottom", 500, 1900))
        assertEquals(500 to 110, place("top", 500, 0))
        assertEquals(110 to 500, place("left", 0, 500))
        assertEquals(790 to 500, place("right", 900, 500))
    }

    @Test
    fun messageStaysClearOfTheButtons() {
        fun place(buttonY: Int, micY: Int = buttonY, room: Int = 300) =
            ButtonRules.messageY(buttonY, micY, size = 100, gap = 10, room = room, top = 50, screenHeight = 2000)
        assertEquals(610, place(500))
        assertEquals(720, place(500, micY = 610))
        assertEquals(610, place(500, micY = 390))
        // Low on the screen: above the higher one of the two.
        assertEquals(1310, place(1200))
        assertEquals(901, place(1201))
        assertEquals(1490, place(1900, micY = 1790))
        // Never off the top.
        assertEquals(50, place(1201, room = 1200))
    }
}
