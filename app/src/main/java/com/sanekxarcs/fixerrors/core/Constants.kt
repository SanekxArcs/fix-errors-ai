package com.sanekxarcs.fixerrors.core

// The default actions, prompts and the model list mirror `extension for browsers/public/constants.js`
// in the fix-errors-ex repository. Update both when you change one.

object Actions {
    const val FIX_GRAMMAR = "fixGrammar"
    const val TRANSLIT = "translit"
    const val REPLY_ASSIST = "replyAssist"
    const val AI_PROMPT = "aiPrompt"

    /** Dictation with the microphone button. Not in the action list. */
    const val VOICE = "voice"

    private const val REPLY_ASSIST_PROMPT = """You are a writing refinement assistant.
Your only task is to take user-written text and refine it so it becomes clear, professional, and well-structured while:
- Preserving the original intent, meaning, and personal voice
- Matching the tone of the surrounding conversation (given as context)

You must never add new ideas, facts, or content that wasn't in the user text.

Rules:
1. Preserve the intent and emotional nuance of the user text.
2. Refer the message tone and context from given messages and include it in answer.
3. Output only the refined text. Do not include explanations or notes."""

    /**
     * The actions a new install starts with. The user's own list (renamed, edited,
     * deleted, added to) is kept by the Store; this is what "restore" goes back to.
     * An empty prompt means the action has no editable instruction.
     */
    val DEFAULTS: List<ActionDef> = listOf(
        ActionDef("fixGrammar", "Fix spelling & grammar", "Fix the typos and grammar in the following text. Keep the language the same. If the text looks like a message, use a casual but correct style. Only return the fixed text without quotes or explanations."),
        ActionDef("addPolish", "Add polish", "Polish and refine the following text to make it more professional and eloquent while preserving the original meaning and language. Only return the polished text without quotes or explanations."),
        ActionDef("toneFormal", "Change tone → Formal", "Rewrite the following text in a formal tone. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ActionDef("toneCasual", "Change tone → Casual", "Rewrite the following text in a casual, friendly tone. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ActionDef("toneEmpathetic", "Change tone → Empathetic", "Rewrite the following text in an empathetic, warm, and understanding tone. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ActionDef("toneEmojis", "Change tone → Add emojis", "Rewrite the following text and add relevant emojis to make it more expressive and engaging. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ActionDef("emailStyle", "Rewrite → Official email", "Rewrite the following text as a professional, official business email. Fix any grammar issues. Use proper email structure and formal language. Only return the email body without quotes or explanations."),
        ActionDef("makeShorter", "Make shorter", "Shorten the following text while preserving the key message. Fix any grammar issues. Keep the same language. Only return the shortened text without quotes or explanations."),
        ActionDef("makeLonger", "Make longer", "Expand the following text with more detail and context while preserving the original meaning. Fix any grammar issues. Keep the same language. Only return the expanded text without quotes or explanations."),
        ActionDef("translatePolish", "Translate → Polish", "Translate the following text to Polish. Ensure correct grammar and natural-sounding Polish. Only return the translated text without quotes or explanations."),
        ActionDef("translateUkrainian", "Translate → Ukrainian", "Translate the following text to Ukrainian. Ensure correct grammar and natural-sounding Ukrainian. Only return the translated text without quotes or explanations."),
        ActionDef("translateEnglish", "Translate → English (US)", "Translate the following text to American English. Ensure correct grammar and natural-sounding American English. Only return the translated text without quotes or explanations."),
        ActionDef("formatMarkdown", "Format → Markdown", "Format the following text using proper Markdown syntax (headings, lists, bold, italic, code blocks, etc. where relevant). Fix any grammar issues. Only return the formatted Markdown text without explanations."),
        ActionDef("formatSlack", "Format → Slack message", "Format the following text as a well-structured Slack message using Slack formatting (*bold*, _italic_, `code`, and bullet points). Fix any grammar issues. Keep it concise and clear. Only return the formatted message without explanations."),
        ActionDef("translit", "Fix keyboard layout (UA↔EN)", ""),
        ActionDef("aiPrompt", "Use the text as an AI prompt", ""),
        ActionDef("replyAssist", "Reply Assist", REPLY_ASSIST_PROMPT),
    )

    val NO_PROMPT_NOTES: Map<String, String> = linkedMapOf(
        TRANSLIT to "Works offline — swaps characters typed in the wrong keyboard layout. No AI prompt involved.",
        AI_PROMPT to "Your selected text is sent to the AI as the prompt.",
    )

    fun default(id: String?): ActionDef? = DEFAULTS.firstOrNull { it.id == id }

    fun isBuiltIn(id: String): Boolean = default(id) != null

    fun hasPrompt(id: String): Boolean = id !in NO_PROMPT_NOTES

    fun translatePrompt(language: String): String =
        "Translate the following text to $language. Ensure correct grammar and natural-sounding $language. " +
            "Only return the translated text without quotes or explanations."

    /** The default list with the prompts edited in version 1.0 (a map of id to prompt) applied. */
    fun withLegacyPrompts(custom: Map<String, String>): List<ActionDef> =
        DEFAULTS.map { action ->
            val edited = custom[action.id]?.takeIf { it.isNotBlank() && hasPrompt(action.id) }
            if (edited != null) action.copy(prompt = edited) else action
        }
}

/** The user's own names and terms, which the AI has to leave as they are. */
object KeepWords {
    private const val MAX_WORDS = 200

    /** One per line or separated by commas, as typed in the Prompts tab. */
    fun parse(text: String): List<String> =
        text.split('\n', ',').map { it.trim() }.filter { it.isNotEmpty() }.distinct().take(MAX_WORDS)

    /** The sentence added to a prompt, or "" when there are no words. */
    fun instruction(text: String): String {
        val words = parse(text)
        if (words.isEmpty()) return ""
        return "Spell these names and terms exactly as written here, and never correct, translate or replace them: ${words.joinToString(", ")}."
    }
}

/** One entry of the action list: its name in the menus and the instruction sent to the AI. */
data class ActionDef(val id: String, val label: String, val prompt: String)

data class GeminiModel(val id: String, val label: String)

// Flash-Lite is the sweet spot for short rewrites: fast, cheap, and more than
// capable enough for grammar and tone work.
const val DEFAULT_GEMINI_MODEL = "gemini-3.5-flash-lite"

// Not the default model: a fallback to the same model is no fallback.
const val DEFAULT_GEMINI_FALLBACK_MODEL = "gemini-3.5-flash"

// How many edits the History tab keeps in full. Older ones are folded into the
// all-time totals; the mistakes dictionary keeps what it learned from them.
const val HISTORY_LIMIT = 500

const val DEFAULT_LM_STUDIO_URL = "http://localhost:1234"

// How long one provider attempt may take before the request fails with a
// retryable error.
const val DEFAULT_REQUEST_TIMEOUT_SECONDS = 30

// Ordered with the recommended default first, then newest to oldest.
val GEMINI_MODELS: List<GeminiModel> = listOf(
    GeminiModel("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite (recommended)"),
    GeminiModel("gemini-3.8-flash", "Gemini 3.8 Flash (most capable)"),
    GeminiModel("gemini-3.7-flash", "Gemini 3.7 Flash"),
    GeminiModel("gemini-3.6-flash", "Gemini 3.6 Flash"),
    GeminiModel("gemini-3.5-flash", "Gemini 3.5 Flash"),
    GeminiModel("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite"),
    GeminiModel("gemini-3.1-pro-preview", "Gemini 3.1 Pro (preview)"),
    GeminiModel("gemini-3-flash-preview", "Gemini 3 Flash (preview)"),
    GeminiModel("gemini-2.5-pro", "Gemini 2.5 Pro (legacy)"),
    GeminiModel("gemini-2.5-flash", "Gemini 2.5 Flash (legacy)"),
    GeminiModel("gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite (legacy)"),
)
