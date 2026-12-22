package com.sanekxarcs.fixerrors.ai

import com.sanekxarcs.fixerrors.core.KeepWords
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Tokens
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.util.Base64
import java.util.concurrent.TimeUnit

/**
 * Writes speech down while it is spoken, through Gemini's Live API. One object is
 * one recording: feed it 16 kHz 16-bit mono sound with [send], then ask for the
 * text with [finish]. Sound that arrives before the connection is ready waits.
 *
 * The protocol and the behaviour shared with the other apps: docs/voice-live.md.
 *
 * @param onPartial the text heard so far, on a network thread. It may still change.
 */
class LiveTranscriber(private val settings: Settings, private val onPartial: (String) -> Unit) {
    companion object {
        const val MODEL = "gemini-transcribe-live-1"
        internal const val GEMINI_URL =
            "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent"

        /** Changed only by tests. */
        internal var url = GEMINI_URL

        /** The end of a turn may overtake its text. */
        private const val LATE_TEXT_MS = 1500L

        private val client by lazy { OkHttpClient.Builder().connectTimeout(10, TimeUnit.SECONDS).build() }

        internal fun setupMessage(settings: Settings): JSONObject {
            val transcription = JSONObject().put("mode", if (settings.voiceFixGrammar) "SMART" else "VERBATIM")
            val words = KeepWords.parse(settings.keepWords)
            if (words.isNotEmpty()) transcription.put("customVocabulary", JSONArray(words))
            return JSONObject().put(
                "setup",
                JSONObject()
                    .put("model", "models/$MODEL")
                    .put("generationConfig", JSONObject().put("responseModalities", JSONArray().put("TEXT")))
                    // The button says when speech starts and ends, so a pause does not.
                    .put("realtimeInputConfig", JSONObject().put("automaticActivityDetection", JSONObject().put("disabled", true)))
                    .put("inputAudioTranscription", transcription),
            )
        }
    }

    // SMART sends the whole text again each time, VERBATIM only the next piece.
    private val replaces = settings.voiceFixGrammar

    private val lock = Any()
    private val waiting = ArrayList<String>()
    private var ready = false
    private var socket: WebSocket? = null
    private var finalText = ""
    private var tokens: Tokens? = null
    private val finalArrived = CompletableDeferred<Unit>()
    private val turnEnded = CompletableDeferred<Unit>()

    fun start() {
        // In a header, so the key is not part of an address that could end up in a log.
        val request = Request.Builder().url(url).header("x-goog-api-key", settings.geminiApiKey.trim()).build()
        waiting += realtime("activityStart", JSONObject())
        socket = client.newWebSocket(request, Listener())
    }

    fun send(pcm: ByteArray, size: Int) {
        val data = Base64.getEncoder().encodeToString(if (size == pcm.size) pcm else pcm.copyOf(size))
        post(realtime("audio", JSONObject().put("data", data).put("mimeType", "audio/pcm;rate=16000")))
    }

    /** Ends the speech and waits for the final text. Null when nothing was heard. Throws when the connection failed. */
    suspend fun finish(): AiResult? {
        post(realtime("activityEnd", JSONObject()))
        turnEnded.await()
        withTimeoutOrNull(LATE_TEXT_MS) { finalArrived.await() }
        return synchronized(lock) { finalText.trim().takeIf { it.isNotEmpty() }?.let { AiResult(it, tokens) } }
    }

    fun close() {
        socket?.cancel()
        turnEnded.completeExceptionally(IOException("closed"))
    }

    private fun realtime(name: String, value: JSONObject): String =
        JSONObject().put("realtimeInput", JSONObject().put(name, value)).toString()

    private fun post(message: String) = synchronized(lock) {
        if (ready) socket?.send(message) else waiting += message
        Unit
    }

    private inner class Listener : WebSocketListener() {
        override fun onOpen(webSocket: WebSocket, response: Response) {
            webSocket.send(setupMessage(settings).toString())
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            val message = runCatching { JSONObject(text) }.getOrNull() ?: return
            if (message.has("setupComplete")) synchronized(lock) {
                waiting.forEach(webSocket::send)
                waiting.clear()
                ready = true
            }
            message.optJSONObject("usageMetadata")?.let { usage ->
                fun int(name: String) = if (usage.has(name)) usage.optInt(name) else null
                synchronized(lock) { tokens = Tokens(int("promptTokenCount"), int("responseTokenCount"), int("totalTokenCount")) }
            }
            val content = message.optJSONObject("serverContent") ?: return
            content.optJSONObject("interimInputTranscription")?.optString("text")?.takeIf { it.isNotBlank() }?.let { interim ->
                onPartial(synchronized(lock) { join(finalText, interim) })
            }
            content.optJSONObject("inputTranscription")?.let { final ->
                val piece = final.optString("text")
                onPartial(synchronized(lock) {
                    finalText = if (replaces) piece else join(finalText, piece)
                    finalText
                })
                finalArrived.complete(Unit)
            }
            if (content.optBoolean("turnComplete") || content.optBoolean("generationComplete")) turnEnded.complete(Unit)
        }

        // Gemini sends its JSON in binary frames.
        override fun onMessage(webSocket: WebSocket, bytes: ByteString) = onMessage(webSocket, bytes.utf8())

        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
            webSocket.close(1000, null)
            turnEnded.completeExceptionally(IOException(reason.ifBlank { "The connection was closed ($code)." }))
        }

        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
            turnEnded.completeExceptionally(IOException(t.message ?: "The connection failed.", t))
        }
    }

    private fun join(before: String, next: String): String =
        if (before.isEmpty() || next.isEmpty() || before.last().isWhitespace() || next.first().isWhitespace()) before + next else "$before $next"
}
