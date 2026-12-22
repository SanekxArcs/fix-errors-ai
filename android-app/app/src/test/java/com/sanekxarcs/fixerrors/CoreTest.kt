package com.sanekxarcs.fixerrors

import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.core.KeepWords
import com.sanekxarcs.fixerrors.core.Learning
import com.sanekxarcs.fixerrors.core.Mistakes
import com.sanekxarcs.fixerrors.core.TextOps
import com.sanekxarcs.fixerrors.update.Updater
import org.junit.Assert.assertFalse
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CoreTest {
    @Test
    fun translitSwapsLatinTypedInUkrainianLayout() {
        assertEquals("привіт", TextOps.translitKeyboard("ghbdsn"))
        assertEquals("hello", TextOps.translitKeyboard("руддщ"))
        assertEquals("123 !?", TextOps.translitKeyboard("123 !?"))
    }

    @Test
    fun edgeWhitespaceOfTheSelectionIsKept() {
        assertEquals(" fixed ", TextOps.matchEdgeWhitespace(" word ", "fixed"))
        assertEquals("fixed\n", TextOps.matchEdgeWhitespace("word\n", "  fixed  "))
    }

    @Test
    fun surroundingQuotesAreStripped() {
        assertEquals("text", TextOps.stripSurroundingQuotes("\"text\""))
        assertEquals("it's", TextOps.stripSurroundingQuotes("it's"))
        // Quotes that belong to the text stay.
        assertEquals("\"Yes\" or \"No\"", TextOps.stripSurroundingQuotes("\"Yes\" or \"No\""))
        assertEquals("\"Hello\"", TextOps.stripSurroundingQuotes("\"Hello\"", " \"Helo\" "))
    }

    @Test
    fun tokensJoinBackToTheText() {
        val text = "Привіт, world!  It's a well-known  fact…\n"
        assertEquals(text, Learning.tokenize(text).joinToString(""))
    }

    @Test
    fun grammarFixIsSummarised() {
        assertEquals("Done! 1 fix: teh → the", Learning.fixSummaryMessage("teh cat", "the cat"))
        assertEquals("Done! Nothing needed fixing.", Learning.fixSummaryMessage("the cat", "the cat"))
    }

    @Test
    fun rewriteIsNotTreatedAsCorrections() {
        val result = Learning.extractCorrections("see you tomorrow at noon", "Dear Sir, I look forward to our meeting.")
        assertNotNull(result)
        assertTrue(result!!.similarity < Learning.MIN_SIMILARITY)
        assertEquals("Done!", Learning.fixSummaryMessage("see you tomorrow at noon", "Dear Sir, I look forward to our meeting."))
    }

    @Test
    fun mistakesDictionaryCountsRepeatedCorrections() {
        val mistakes = Mistakes()
        Learning.addEdit(mistakes, "teh cat sat", "the cat sat", "2026-01-01T00:00:00Z")
        Learning.addEdit(mistakes, "teh dog ran", "the dog ran", "2026-01-02T00:00:00Z")
        assertEquals(2, mistakes.analyzed)
        val top = Learning.topMistakes(mistakes)
        assertEquals(1, top.size)
        assertEquals("spelling", top[0].kind)
        assertEquals(2, top[0].count)
        assertEquals("2026-01-02T00:00:00Z", top[0].last)
    }

    @Test
    fun promptsEditedInTheFirstVersionAreKept() {
        val actions = Actions.withLegacyPrompts(mapOf("makeShorter" to "Shorter!", "translit" to "ignored", "gone" to "x"))
        assertEquals(Actions.DEFAULTS.map { it.id }, actions.map { it.id })
        assertEquals("Shorter!", actions.first { it.id == "makeShorter" }.prompt)
        assertEquals("", actions.first { it.id == Actions.TRANSLIT }.prompt)
        assertEquals(Actions.default(Actions.FIX_GRAMMAR), actions.first())
    }

    @Test
    fun dictationIsSpacedFromTheWordsAroundIt() {
        assertEquals("Hello there" to "Hello there", TextOps.insertAt("", 0, 0, " Hello there "))
        assertEquals(" see you" to "Hi, see you", TextOps.insertAt("Hi,", 3, 3, "see you"))
        assertEquals("new " to "a new car", TextOps.insertAt("a old car", 2, 6, "new"))
        assertEquals("fine" to "I am fine.", TextOps.insertAt("I am .", 5, 5, "fine"))
    }

    @Test
    fun wordsToKeepAreListedOnce() {
        assertEquals(listOf("GitHub", "Łódź", "Levi's"), KeepWords.parse(" GitHub\nŁódź, GitHub\n\nLevi's ,"))
        assertEquals("", KeepWords.instruction(" \n, "))
        assertTrue(KeepWords.instruction("GitHub\nŁódź").endsWith(": GitHub, Łódź."))
    }

    @Test
    fun updaterComparesVersionsNumberByNumber() {
        assertTrue(Updater.isNewer("1.2.0", "1.1.0"))
        assertTrue(Updater.isNewer("1.10.0", "1.9.3"))
        assertTrue(Updater.isNewer("2.0", "1.99.99"))
        assertFalse(Updater.isNewer("1.1.0", "1.1.0"))
        assertFalse(Updater.isNewer("1.1", "1.1.0"))
        assertFalse(Updater.isNewer("1.0.9", "1.1.0"))
    }

    @Test
    fun updaterPicksTheNewestAndroidReleaseOnly() {
        val releases = org.json.JSONArray(
            """[{"tag_name":"windows-v9.0.0"},{"tag_name":"v1.8.2"},{"tag_name":"android-v1.9.0"},
                {"tag_name":"android-v1.10.0"},{"tag_name":"android-v2.0.0","prerelease":true}]"""
        )
        assertEquals("android-v1.10.0", Updater.newestAndroid(releases)?.getString("tag_name"))
        assertNull(Updater.newestAndroid(org.json.JSONArray("""[{"tag_name":"windows-v9.0.0"}]""")))
    }
}
