package com.sanekxarcs.fixerrors.data

import android.content.Context
import android.content.SharedPreferences
import android.util.AtomicFile
import com.sanekxarcs.fixerrors.core.ActionDef
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.core.HISTORY_LIMIT
import com.sanekxarcs.fixerrors.core.Learning
import com.sanekxarcs.fixerrors.core.Mistakes
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.time.Instant

/**
 * Everything the app remembers, kept on the device only. Small values live in
 * SharedPreferences; the edit history and the mistakes dictionary are JSON files.
 */
object Store {
    private lateinit var app: Context
    private lateinit var prefs: SharedPreferences
    private val mutex = Mutex()

    /** Bumped after every write so screens know to reload. */
    val version = MutableStateFlow(0)

    @Volatile private var settingsCache: Settings? = null
    @Volatile private var actionsCache: List<ActionDef>? = null
    private var historyCache: MutableList<HistoryEntry>? = null
    private var mistakesCache: Mistakes? = null

    fun init(context: Context) {
        if (::app.isInitialized) return
        app = context.applicationContext
        prefs = app.getSharedPreferences("store", Context.MODE_PRIVATE)
    }

    private fun changed() { version.value = version.value + 1 }

    private fun jsonPref(key: String): JSONObject? =
        prefs.getString(key, null)?.let { runCatching { JSONObject(it) }.getOrNull() }

    // ── Settings ─────────────────────────────────────────────────────────────

    var settings: Settings
        get() = settingsCache ?: (jsonPref("settings")?.let(Settings::fromJson) ?: Settings()).also { settingsCache = it }
        set(value) {
            settingsCache = value
            prefs.edit().putString("settings", value.toJson().toString()).apply()
            changed()
        }

    /** Where the floating button was left, in pixels. -1 until it is first moved. */
    var bubbleX: Int
        get() = prefs.getInt("bubbleX", -1)
        set(value) = prefs.edit().putInt("bubbleX", value).apply()
    var bubbleY: Int
        get() = prefs.getInt("bubbleY", -1)
        set(value) = prefs.edit().putInt("bubbleY", value).apply()

    /** The button is hidden everywhere until this moment (wall clock, ms). 0: not hidden. */
    var hiddenUntil: Long
        get() = prefs.getLong("hiddenUntil", 0)
        set(value) {
            prefs.edit().putLong("hiddenUntil", value).apply()
            changed()
        }

    // ── Actions and prompts ──────────────────────────────────────────────────

    /** The user's action list, in menu order. Starts as the defaults. */
    var actions: List<ActionDef>
        get() = actionsCache ?: loadActions().also { actionsCache = it }
        set(value) {
            actionsCache = value
            val array = JSONArray()
            for (action in value) {
                array.put(JSONObject().put("id", action.id).put("label", action.label).put("prompt", action.prompt))
            }
            prefs.edit().putString("actions", array.toString()).apply()
            changed()
        }

    private fun loadActions(): List<ActionDef> {
        val saved = prefs.getString("actions", null)?.let { runCatching { JSONArray(it) }.getOrNull() }
        if (saved == null) {
            // Version 1.0 kept only the edited prompts of a fixed action list.
            val legacy = jsonPref("customPrompts")
            return Actions.withLegacyPrompts(legacy?.keys()?.asSequence()?.associateWith { legacy.optString(it) } ?: emptyMap())
        }
        val list = ArrayList<ActionDef>()
        for (i in 0 until saved.length()) {
            val item = saved.optJSONObject(i) ?: continue
            val id = item.optString("id")
            if (id.isNotEmpty() && list.none { it.id == id }) list.add(ActionDef(id, item.optString("label"), item.optString("prompt")))
        }
        return list
    }

    /** A deleted default action still works where something refers to it, like the tap on the button. */
    fun findAction(id: String?): ActionDef? = actions.firstOrNull { it.id == id } ?: Actions.default(id)

    fun actionLabel(id: String?): String = when (id) {
        null -> actionLabel(Actions.FIX_GRAMMAR)
        Actions.VOICE -> "Voice input"
        else -> findAction(id)?.label?.ifBlank { "Untitled action" } ?: "Deleted action"
    }

    fun promptFor(action: String): String =
        findAction(action)?.prompt?.takeIf { it.isNotBlank() }
            ?: Actions.default(action)?.prompt?.takeIf { it.isNotBlank() }
            ?: Actions.default(Actions.FIX_GRAMMAR)!!.prompt

    // ── Model limits ─────────────────────────────────────────────────────────

    /** null until the switch is first used: then budgets are on only if some were saved. */
    var modelLimitsEnabled: Boolean?
        get() = if (prefs.contains("modelLimitsEnabled")) prefs.getBoolean("modelLimitsEnabled", false) else null
        set(value) {
            prefs.edit().apply { if (value == null) remove("modelLimitsEnabled") else putBoolean("modelLimitsEnabled", value) }.apply()
            changed()
        }

    var modelLimits: Map<String, LimitProfile>
        get() {
            val json = jsonPref("modelLimits") ?: return emptyMap()
            val result = linkedMapOf<String, LimitProfile>()
            for (key in json.keys()) json.optJSONObject(key)?.let { result[key] = LimitProfile.fromJson(it) }
            return result
        }
        set(value) {
            val json = JSONObject()
            for ((key, profile) in value) json.put(key, profile.toJson())
            prefs.edit().putString("modelLimits", json.toString()).apply()
            changed()
        }

    var modelUsage: Map<String, ModelUsage>
        get() {
            val json = jsonPref("modelUsage") ?: return emptyMap()
            val result = linkedMapOf<String, ModelUsage>()
            for (key in json.keys()) json.optJSONObject(key)?.let { result[key] = ModelUsage.fromJson(it) }
            return result
        }
        set(value) {
            val json = JSONObject()
            for ((key, usage) in value) json.put(key, usage.toJson())
            // commit(): a reservation must be on disk before the request is sent.
            prefs.edit().putString("modelUsage", json.toString()).commit()
        }

    // ── History ──────────────────────────────────────────────────────────────

    var lifetimeStats: LifetimeStats
        get() = LifetimeStats.fromJson(jsonPref("lifetimeStats"))
        private set(value) { prefs.edit().putString("lifetimeStats", value.toJson().toString()).apply() }

    var mistakesSummary: MistakesSummary?
        get() = MistakesSummary.fromJson(jsonPref("mistakesSummary"))
        set(value) {
            prefs.edit().apply { if (value == null) remove("mistakesSummary") else putString("mistakesSummary", value.toJson().toString()) }.apply()
            changed()
        }

    private fun historyFile() = File(app.filesDir, "history.json")
    private fun mistakesFile() = File(app.filesDir, "mistakes.json")

    /** Replaces the file in one step, so an app killed half way leaves the old content and not half of the new. */
    private fun writeSafely(file: File, text: String) {
        val atomic = AtomicFile(file)
        val stream = atomic.startWrite()
        try {
            stream.write(text.toByteArray(Charsets.UTF_8))
            atomic.finishWrite(stream)
        } catch (error: Exception) {
            atomic.failWrite(stream)
            throw error
        }
    }

    private fun readSafely(file: File): String = AtomicFile(file).readFully().toString(Charsets.UTF_8)

    private fun loadHistoryLocked(): MutableList<HistoryEntry> {
        historyCache?.let { return it }
        val list = mutableListOf<HistoryEntry>()
        val file = historyFile()
        if (file.exists()) {
            runCatching {
                val array = JSONArray(readSafely(file))
                for (i in 0 until array.length()) array.optJSONObject(i)?.let { list.add(HistoryEntry.fromJson(it)) }
            }.onFailure {
                // The next edit writes a new file. Keep the unreadable one instead of losing it.
                runCatching { file.copyTo(File(app.filesDir, "history.broken.json"), overwrite = true) }
            }
        }
        historyCache = list
        return list
    }

    private fun saveHistoryLocked(list: List<HistoryEntry>) {
        val array = JSONArray()
        for (entry in list) array.put(entry.toJson())
        writeSafely(historyFile(), array.toString())
    }

    private fun loadMistakesLocked(): Mistakes {
        mistakesCache?.let { return it }
        val file = mistakesFile()
        val loaded = if (file.exists()) runCatching { mistakesFromJson(JSONObject(readSafely(file))) }.getOrNull() else null
        // The first time, the dictionary is built from the saved history.
        val mistakes = loaded ?: buildMistakes(loadHistoryLocked()).also { saveMistakesLocked(it) }
        mistakesCache = mistakes
        return mistakes
    }

    private fun saveMistakesLocked(mistakes: Mistakes) {
        writeSafely(mistakesFile(), mistakes.toJson().toString())
    }

    private fun buildMistakes(history: List<HistoryEntry>): Mistakes {
        val mistakes = Mistakes()
        // History is stored newest first; learn in the order the edits happened.
        for (entry in history.asReversed()) {
            if (Learning.isLearningAction(entry.action)) Learning.addEdit(mistakes, entry.original, entry.fixed, entry.timestamp)
        }
        return mistakes
    }

    suspend fun history(): List<HistoryEntry> = withContext(Dispatchers.IO) {
        mutex.withLock { loadHistoryLocked().toList() }
    }

    // Detailed history only keeps the most recent HISTORY_LIMIT entries. Anything
    // older is folded into lifetimeStats so aggregate totals survive forever.
    suspend fun addHistoryEntry(entry: HistoryEntry) = withContext(Dispatchers.IO) {
        mutex.withLock {
            val history = loadHistoryLocked()
            history.add(0, entry)
            if (history.size > HISTORY_LIMIT) {
                val stats = lifetimeStats
                while (history.size > HISTORY_LIMIT) {
                    val evicted = history.removeAt(history.size - 1)
                    stats.count += 1
                    stats.totalTimeMs += evicted.responseTimeMs
                    stats.totalTokens += evicted.tokens?.total ?: 0
                }
                lifetimeStats = stats
            }
            saveHistoryLocked(history)
            // The mistakes dictionary is a bonus; a failure there must not lose the edit.
            runCatching {
                if (Learning.isLearningAction(entry.action)) {
                    // With no dictionary yet, loading builds it from history, this entry included.
                    val existed = mistakesCache != null || mistakesFile().exists()
                    val mistakes = loadMistakesLocked()
                    if (existed) {
                        Learning.addEdit(mistakes, entry.original, entry.fixed, entry.timestamp)
                        saveMistakesLocked(mistakes)
                    }
                }
            }
        }
        changed()
    }

    /** Clears the list but keeps the all-time totals. */
    suspend fun clearHistory() = withContext(Dispatchers.IO) {
        mutex.withLock {
            val history = loadHistoryLocked()
            val stats = lifetimeStats
            for (item in history) {
                stats.count += 1
                stats.totalTimeMs += item.responseTimeMs
                stats.totalTokens += item.tokens?.total ?: 0
            }
            lifetimeStats = stats
            // Build the dictionary first if it does not exist, or the edits are lost to it.
            loadMistakesLocked()
            history.clear()
            saveHistoryLocked(history)
        }
        changed()
    }

    // ── Mistakes ─────────────────────────────────────────────────────────────

    suspend fun mistakes(): Mistakes = withContext(Dispatchers.IO) { mutex.withLock { loadMistakesLocked() } }

    /** An empty dictionary (rather than none) stops it being rebuilt from history. */
    suspend fun resetMistakes() = withContext(Dispatchers.IO) {
        mutex.withLock {
            val empty = Mistakes()
            mistakesCache = empty
            saveMistakesLocked(empty)
        }
        mistakesSummary = null
        changed()
    }

    // ── Export ───────────────────────────────────────────────────────────────

    // One JSON document with the edit history, the all-time totals and the mistakes
    // dictionary. Settings and the API key are never part of it.
    class Export(val json: String, val edits: Int, val mistakes: Int)

    suspend fun export(appVersion: String): Export? = withContext(Dispatchers.IO) {
        mutex.withLock {
            val history = loadHistoryLocked()
            val mistakes = loadMistakesLocked()
            if (history.isEmpty() && mistakes.items.isEmpty()) return@withLock null
            val historyJson = JSONArray()
            for (entry in history) historyJson.put(entry.toJson())
            val payload = JSONObject()
                .put("app", "Fix Errors AI")
                .put("appVersion", appVersion)
                .put("platform", "android")
                .put("exportVersion", 1)
                .put("exportedAt", Instant.now().toString())
                .put("lifetimeStats", lifetimeStats.toJson())
                .put("mistakes", mistakes.toJson())
                .put("mistakesSummary", mistakesSummary?.toJson() ?: JSONObject.NULL)
                .put("history", historyJson)
            Export(payload.toString(2), history.size, mistakes.items.size)
        }
    }
}
