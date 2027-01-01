package com.sanekxarcs.fixerrors.ai

import android.util.Log
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.core.Learning
import com.sanekxarcs.fixerrors.core.TextOps
import com.sanekxarcs.fixerrors.data.HistoryEntry
import com.sanekxarcs.fixerrors.data.MistakesSummary
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.data.Tokens
import kotlinx.coroutines.CancellationException
import java.time.Instant

/** What one action produced, before it is written anywhere. */
class Generated(val text: String, val tokens: Tokens?, val responseTimeMs: Long)

/** Runs an action on a text and keeps the history. Shared by every entry point. */
object Processor {
    private const val SUMMARY_MIN_MISTAKES = 3

    /**
     * Returns the new text with the original's edge whitespace kept.
     * The keyboard layout fix runs locally; everything else asks the AI.
     */
    suspend fun generate(
        text: String,
        action: String,
        context: String = "",
        override: ModelOverride? = null,
        onFallback: ((AiTarget) -> Unit)? = null,
    ): Generated {
        if (Store.findAction(action) == null) throw Exception("This action no longer exists. Pick another one.")
        if (text.isBlank()) throw Exception("Enter some text to refine first.")
        if (action == Actions.TRANSLIT) {
            val swapped = TextOps.translitKeyboard(text)
            if (swapped == text) throw Exception("No keyboard layout change was detected.")
            return Generated(swapped, null, 0)
        }
        val startedAt = System.currentTimeMillis()
        val result = AiClient.callConfigured(text, Store.settings, action, context, override, onFallback)
        if (result.text.isEmpty()) throw Exception("The AI returned no text. Your original text is unchanged.")
        return Generated(TextOps.matchEdgeWhitespace(text, result.text), result.tokens, System.currentTimeMillis() - startedAt)
    }

    /** Adds an edit to the history. A failure here (a full disk) must not turn an applied edit into an error. */
    suspend fun record(
        original: String,
        fixed: String,
        action: String,
        applied: Boolean,
        applyError: String?,
        tokens: Tokens?,
        responseTimeMs: Long,
        voiceEngine: String? = null,
    ) {
        val entry =
            HistoryEntry(
                timestamp = Instant.now().toString(),
                original = original,
                fixed = fixed,
                action = action,
                applied = applied,
                applyError = applyError,
                tokens = tokens,
                responseTimeMs = responseTimeMs,
                voiceEngine = voiceEngine,
            )
        try {
            Store.addHistoryEntry(entry)
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            Log.w("FixErrors", "Could not save the edit to the history", error)
        }
    }

    /** After a grammar fix the message names what was wrong, e.g. "teh → the". */
    fun doneMessage(action: String, original: String, fixed: String): String = when (action) {
        Actions.FIX_GRAMMAR -> Learning.fixSummaryMessage(original, fixed)
        Actions.TRANSLIT -> "Layout fixed!"
        else -> "Done!"
    }

    // Asks the configured AI what the most frequent corrections have in common.
    // Only the correction pairs and their counts are sent, never whole messages.
    suspend fun summarizeMistakes(): MistakesSummary {
        val mistakes = Store.mistakes()
        val top = Learning.topMistakes(mistakes, 40)
        if (top.size < SUMMARY_MIN_MISTAKES) throw Exception("Not enough corrections yet. Fix a few more texts first.")
        val lines = top.joinToString("\n") {
            "- ${Learning.KIND_LABELS[it.kind] ?: it.kind}: ${Learning.correctionText(it.kind, it.from, it.to)} (${it.count}x)"
        }
        val prompt = "These are the corrections most often made to my writing, with how many times each happened. " +
            "The texts can be in several languages.\n\n" + lines + "\n\n" +
            "In at most 5 short bullet points starting with \"• \", tell me which mistakes I repeat and give one practical tip for each. " +
            "Group similar corrections into one pattern. Write in English, plain text only, no Markdown, no introduction."
        val result = AiClient.callConfigured(prompt, Store.settings, Actions.AI_PROMPT)
        if (result.text.isEmpty()) throw Exception("The AI returned no summary. Please try again.")
        val summary = MistakesSummary(result.text, Instant.now().toString(), mistakes.analyzed)
        // Saved so the summary is still there if the screen closed while waiting.
        Store.mistakesSummary = summary
        return summary
    }
}
