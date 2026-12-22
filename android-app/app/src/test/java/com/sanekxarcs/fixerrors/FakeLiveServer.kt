package com.sanekxarcs.fixerrors

import com.sanekxarcs.fixerrors.ai.LiveTranscriber
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString.Companion.encodeUtf8
import org.json.JSONObject
import java.util.concurrent.CopyOnWriteArrayList

/** Stands in for Gemini's Live API. `answer` gets each message of the app and may reply. */
class FakeLiveServer(private val answer: (JSONObject, (String) -> Unit, WebSocket) -> Unit) : AutoCloseable {
    val received = CopyOnWriteArrayList<JSONObject>()
    private val server = MockWebServer()

    init {
        server.enqueue(MockResponse.Builder().webSocketUpgrade(object : WebSocketListener() {
            override fun onMessage(webSocket: WebSocket, text: String) {
                val message = JSONObject(text)
                received += message
                // Binary frames, as Gemini sends them.
                answer(message, { webSocket.send(it.encodeUtf8()) }, webSocket)
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) { webSocket.close(code, null) }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) = Unit
        }).build())
        server.start()
        LiveTranscriber.url = server.url("/live").toString()
    }

    fun request() = server.takeRequest()

    override fun close() {
        LiveTranscriber.url = LiveTranscriber.GEMINI_URL
        server.close()
    }
}
