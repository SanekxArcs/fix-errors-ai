package com.sanekxarcs.fixerrors.data

import com.sanekxarcs.fixerrors.core.CorrectionExample
import com.sanekxarcs.fixerrors.core.DEFAULT_GEMINI_FALLBACK_MODEL
import com.sanekxarcs.fixerrors.core.DEFAULT_GEMINI_MODEL
import com.sanekxarcs.fixerrors.core.DEFAULT_LM_STUDIO_URL
import com.sanekxarcs.fixerrors.core.DEFAULT_REQUEST_TIMEOUT_SECONDS
import com.sanekxarcs.fixerrors.core.MistakeItem
import com.sanekxarcs.fixerrors.core.Mistakes
import com.sanekxarcs.fixerrors.voice.VoiceEngines
import org.json.JSONArray
import org.json.JSONObject

// The JSON shapes match the browser extension, so an export from the phone looks
// like an export from the extension.

data class Settings(
    val aiProvider: String = "gemini",
    val geminiApiKey: String = "",
    val geminiModel: String = DEFAULT_GEMINI_MODEL,
    val geminiFallbackModel: String = DEFAULT_GEMINI_FALLBACK_MODEL,
    val fallbackProvider: String = "none",
    val lmStudioUrl: String = DEFAULT_LM_STUDIO_URL,
    val lmStudioModel: String = "",
    val fallbackLmStudioUrl: String = DEFAULT_LM_STUDIO_URL,
    val fallbackLmStudioModel: String = "",
    val requestTimeoutSeconds: Int = DEFAULT_REQUEST_TIMEOUT_SECONDS,
    // On a phone there is no "select all" shortcut, so the floating button takes
    // the whole field unless part of it is selected.
    val autoSelectAll: Boolean = true,
    val bubbleEnabled: Boolean = true,
    /** Package names of the apps the button stays out of. */
    val hiddenApps: List<String> = emptyList(),
    // Look of the app: a theme id from ui/Theme.kt and "system", "light" or "dark".
    val theme: String = "brand",
    val themeMode: String = "system",
    // Look of the floating button.
    val bubbleSize: Int = 48,
    val bubbleOpacity: Int = 100,
    val bubbleShape: String = "circle",
    val bubbleIcon: String = "logo",
    /** Changes when a new custom image is picked, so the button is redrawn. */
    val bubbleIconStamp: Long = 0,
    /** The button always sits at the left or right edge of the screen. */
    val bubbleSnap: Boolean = false,
    /** The button gets small and pale when it was not used for a few seconds. */
    val bubbleShrink: Boolean = false,
    /** Where the microphone sits next to the button: "bottom", "top", "left" or "right". */
    val micSide: String = "bottom",
    /** Names and terms the AI must not change, one per line. */
    val keepWords: String = "",
    // Look of the message shown after an action.
    val toastPosition: String = "button",
    val toastStyle: String = "color",
    val toastBackground: String = "",
    val toastTextColor: String = "",
    val toastTextSize: Int = 14,
    val toastSeconds: Int = 5,
    // Dictation with the microphone button.
    val voiceEnabled: Boolean = false,
    val voiceFixGrammar: Boolean = true,
    /** An id from voice/VoiceEngines.kt. */
    val voiceEngine: String = VoiceEngines.GEMINI,
    /** The spoken language, for an engine that has to be told. */
    val voiceLanguage: String = "uk",
    /** A tapped recording ends by itself after this much silence; 0 turns that off. */
    val voiceSilenceMs: Int = 0,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("aiProvider", aiProvider)
        .put("geminiApiKey", geminiApiKey)
        .put("geminiModel", geminiModel)
        .put("geminiFallbackModel", geminiFallbackModel)
        .put("fallbackProvider", fallbackProvider)
        .put("lmStudioUrl", lmStudioUrl)
        .put("lmStudioModel", lmStudioModel)
        .put("fallbackLmStudioUrl", fallbackLmStudioUrl)
        .put("fallbackLmStudioModel", fallbackLmStudioModel)
        .put("requestTimeoutSeconds", requestTimeoutSeconds)
        .put("autoSelectAll", autoSelectAll)
        .put("bubbleEnabled", bubbleEnabled)
        .put("hiddenApps", JSONArray(hiddenApps))
        .put("theme", theme)
        .put("themeMode", themeMode)
        .put("bubbleSize", bubbleSize)
        .put("bubbleOpacity", bubbleOpacity)
        .put("bubbleShape", bubbleShape)
        .put("bubbleIcon", bubbleIcon)
        .put("bubbleIconStamp", bubbleIconStamp)
        .put("bubbleSnap", bubbleSnap)
        .put("bubbleShrink", bubbleShrink)
        .put("micSide", micSide)
        .put("keepWords", keepWords)
        .put("toastPosition", toastPosition)
        .put("toastStyle", toastStyle)
        .put("toastBackground", toastBackground)
        .put("toastTextColor", toastTextColor)
        .put("toastTextSize", toastTextSize)
        .put("toastSeconds", toastSeconds)
        .put("voiceEnabled", voiceEnabled)
        .put("voiceFixGrammar", voiceFixGrammar)
        .put("voiceEngine", voiceEngine)
        .put("voiceLanguage", voiceLanguage)
        .put("voiceSilenceMs", voiceSilenceMs)

    companion object {
        val BUBBLE_SIZES = 32..96
        val BUBBLE_OPACITIES = 20..100
        val TOAST_TEXT_SIZES = 11..24
        val TOAST_SECONDS = 1..15
        val VOICE_SILENCES_MS = listOf(0, 1000, 1500, 2000, 3000, 5000, 10_000)

        fun fromJson(json: JSONObject): Settings {
            val defaults = Settings()
            return Settings(
                aiProvider = json.optString("aiProvider", defaults.aiProvider),
                geminiApiKey = json.optString("geminiApiKey", ""),
                geminiModel = json.optString("geminiModel", defaults.geminiModel).ifBlank { defaults.geminiModel },
                geminiFallbackModel = json.optString("geminiFallbackModel", defaults.geminiFallbackModel),
                fallbackProvider = json.optString("fallbackProvider", defaults.fallbackProvider),
                lmStudioUrl = json.optString("lmStudioUrl", defaults.lmStudioUrl),
                lmStudioModel = json.optString("lmStudioModel", ""),
                fallbackLmStudioUrl = json.optString("fallbackLmStudioUrl", defaults.fallbackLmStudioUrl),
                fallbackLmStudioModel = json.optString("fallbackLmStudioModel", ""),
                requestTimeoutSeconds = json.optInt("requestTimeoutSeconds", defaults.requestTimeoutSeconds),
                autoSelectAll = json.optBoolean("autoSelectAll", defaults.autoSelectAll),
                bubbleEnabled = json.optBoolean("bubbleEnabled", defaults.bubbleEnabled),
                hiddenApps = json.optJSONArray("hiddenApps")?.let { list -> (0 until list.length()).map { list.optString(it) }.filter { it.isNotEmpty() } }.orEmpty(),
                theme = json.optString("theme", defaults.theme),
                themeMode = json.optString("themeMode", defaults.themeMode),
                bubbleSize = json.optInt("bubbleSize", defaults.bubbleSize).coerceIn(BUBBLE_SIZES),
                bubbleOpacity = json.optInt("bubbleOpacity", defaults.bubbleOpacity).coerceIn(BUBBLE_OPACITIES),
                bubbleShape = json.optString("bubbleShape", defaults.bubbleShape),
                bubbleIcon = json.optString("bubbleIcon", defaults.bubbleIcon),
                bubbleIconStamp = json.optLong("bubbleIconStamp", 0),
                bubbleSnap = json.optBoolean("bubbleSnap", defaults.bubbleSnap),
                bubbleShrink = json.optBoolean("bubbleShrink", defaults.bubbleShrink),
                micSide = json.optString("micSide", defaults.micSide),
                keepWords = json.optString("keepWords", ""),
                toastPosition = json.optString("toastPosition", defaults.toastPosition),
                toastStyle = json.optString("toastStyle", defaults.toastStyle),
                toastBackground = json.optString("toastBackground", ""),
                toastTextColor = json.optString("toastTextColor", ""),
                toastTextSize = json.optInt("toastTextSize", defaults.toastTextSize).coerceIn(TOAST_TEXT_SIZES),
                toastSeconds = json.optInt("toastSeconds", defaults.toastSeconds).coerceIn(TOAST_SECONDS),
                voiceEnabled = json.optBoolean("voiceEnabled", defaults.voiceEnabled),
                voiceFixGrammar = json.optBoolean("voiceFixGrammar", defaults.voiceFixGrammar),
                voiceEngine = json.optString("voiceEngine", defaults.voiceEngine),
                voiceLanguage = json.optString("voiceLanguage", defaults.voiceLanguage),
                voiceSilenceMs = json.optInt("voiceSilenceMs", defaults.voiceSilenceMs).takeIf { it in VOICE_SILENCES_MS } ?: defaults.voiceSilenceMs,
            )
        }
    }
}

class Tokens(val input: Int?, val output: Int?, val total: Int?) {
    fun toJson(): JSONObject = JSONObject()
        .put("input", input ?: JSONObject.NULL)
        .put("output", output ?: JSONObject.NULL)
        .put("total", total ?: JSONObject.NULL)

    companion object {
        fun fromJson(json: JSONObject?): Tokens? {
            if (json == null) return null
            fun int(name: String): Int? = if (json.isNull(name)) null else json.optInt(name)
            return Tokens(int("input"), int("output"), int("total"))
        }
    }
}

class HistoryEntry(
    val timestamp: String,
    val original: String,
    val fixed: String,
    val action: String?,
    val applied: Boolean,
    val applyError: String?,
    val tokens: Tokens?,
    val responseTimeMs: Long,
    /** What wrote a dictation down; null for everything else. */
    val voiceEngine: String? = null,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("timestamp", timestamp)
        .put("original", original)
        .put("fixed", fixed)
        .put("action", action ?: JSONObject.NULL)
        .put("applied", applied)
        .put("applyError", applyError ?: JSONObject.NULL)
        .put("tokens", tokens?.toJson() ?: JSONObject.NULL)
        .put("responseTimeMs", responseTimeMs)
        .apply { if (voiceEngine != null) put("voiceEngine", voiceEngine) }

    companion object {
        fun fromJson(json: JSONObject): HistoryEntry = HistoryEntry(
            timestamp = json.optString("timestamp", ""),
            original = json.optString("original", ""),
            fixed = json.optString("fixed", ""),
            action = if (json.isNull("action")) null else json.optString("action"),
            applied = json.optBoolean("applied", true),
            applyError = if (json.isNull("applyError")) null else json.optString("applyError"),
            tokens = Tokens.fromJson(json.optJSONObject("tokens")),
            responseTimeMs = json.optLong("responseTimeMs", 0),
            voiceEngine = json.optString("voiceEngine").ifEmpty { null },
        )
    }
}

class LifetimeStats(var count: Long = 0, var totalTimeMs: Long = 0, var totalTokens: Long = 0) {
    fun toJson(): JSONObject = JSONObject().put("count", count).put("totalTimeMs", totalTimeMs).put("totalTokens", totalTokens)

    companion object {
        fun fromJson(json: JSONObject?): LifetimeStats =
            if (json == null) LifetimeStats()
            else LifetimeStats(json.optLong("count"), json.optLong("totalTimeMs"), json.optLong("totalTokens"))
    }
}

class MistakesSummary(val text: String, val at: String, val analyzed: Int) {
    fun toJson(): JSONObject = JSONObject().put("text", text).put("at", at).put("analyzed", analyzed)

    companion object {
        fun fromJson(json: JSONObject?): MistakesSummary? =
            if (json == null) null else MistakesSummary(json.optString("text"), json.optString("at"), json.optInt("analyzed"))
    }
}

/** A personal budget for one model. `tpd` 0 means no daily token cap. */
data class LimitProfile(
    val rpm: Long,
    val tpm: Long,
    val rpd: Long,
    val tpd: Long,
    val maxInputTokens: Long,
    val maxOutputTokens: Long,
    val enabled: Boolean = true,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("rpm", rpm).put("tpm", tpm).put("rpd", rpd).put("tpd", tpd)
        .put("maxInputTokens", maxInputTokens).put("maxOutputTokens", maxOutputTokens)

    companion object {
        fun fromJson(json: JSONObject): LimitProfile = LimitProfile(
            rpm = json.optLong("rpm"), tpm = json.optLong("tpm"), rpd = json.optLong("rpd"), tpd = json.optLong("tpd"),
            maxInputTokens = json.optLong("maxInputTokens"), maxOutputTokens = json.optLong("maxOutputTokens"),
        )
    }
}

class UsageEntry(val at: Long, val tokens: Long)

class ModelUsage(
    var day: String = "",
    var requestsDay: Long = 0,
    var tokensDay: Long = 0,
    var entries: MutableList<UsageEntry> = mutableListOf(),
    var cooldownUntil: Long = 0,
) {
    fun toJson(): JSONObject {
        val list = JSONArray()
        for (entry in entries) list.put(JSONObject().put("at", entry.at).put("tokens", entry.tokens))
        return JSONObject().put("day", day).put("requestsDay", requestsDay).put("tokensDay", tokensDay)
            .put("entries", list).put("cooldownUntil", cooldownUntil)
    }

    companion object {
        fun fromJson(json: JSONObject): ModelUsage {
            val entries = mutableListOf<UsageEntry>()
            val list = json.optJSONArray("entries")
            if (list != null) {
                for (i in 0 until list.length()) {
                    val item = list.optJSONObject(i) ?: continue
                    entries.add(UsageEntry(item.optLong("at"), item.optLong("tokens")))
                }
            }
            return ModelUsage(json.optString("day"), json.optLong("requestsDay"), json.optLong("tokensDay"), entries, json.optLong("cooldownUntil"))
        }
    }
}

private fun CorrectionExample.toJson(): JSONObject =
    JSONObject().put("before", before).put("del", del).put("ins", ins).put("after", after)

fun Mistakes.toJson(): JSONObject {
    val totalsJson = JSONObject()
    for ((kind, count) in totals) totalsJson.put(kind, count)
    val itemsJson = JSONObject()
    for ((key, item) in items) {
        itemsJson.put(
            key,
            JSONObject()
                .put("kind", item.kind).put("from", item.from).put("to", item.to)
                .put("count", item.count).put("first", item.first).put("last", item.last)
                .put("example", item.example?.toJson() ?: JSONObject.NULL),
        )
    }
    return JSONObject().put("version", version).put("analyzed", analyzed).put("totals", totalsJson).put("items", itemsJson)
}

fun mistakesFromJson(json: JSONObject): Mistakes {
    val mistakes = Mistakes(version = json.optInt("version", 1), analyzed = json.optInt("analyzed", 0))
    json.optJSONObject("totals")?.let { totals ->
        for (kind in totals.keys()) mistakes.totals[kind] = totals.optInt(kind)
    }
    json.optJSONObject("items")?.let { items ->
        for (key in items.keys()) {
            val item = items.optJSONObject(key) ?: continue
            val example = item.optJSONObject("example")?.let {
                CorrectionExample(it.optString("before"), it.optString("del"), it.optString("ins"), it.optString("after"))
            }
            mistakes.items[key] = MistakeItem(
                kind = item.optString("kind"), from = item.optString("from"), to = item.optString("to"),
                count = item.optInt("count"), first = item.optString("first"), last = item.optString("last"),
                example = example,
            )
        }
    }
    return mistakes
}
