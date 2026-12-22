package com.sanekxarcs.fixerrors

import com.sanekxarcs.fixerrors.ai.LiveTranscriber
import com.sanekxarcs.fixerrors.data.Settings
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.io.IOException
import java.util.concurrent.CopyOnWriteArrayList

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class LiveTranscriberTest {
    private val partial = CopyOnWriteArrayList<String>()

    private fun speak(settings: Settings) = runBlocking {
        val writer = LiveTranscriber(settings) { partial += it }
        try {
            writer.start()
            // Sent before the connection is ready: nothing may be lost or reordered.
            writer.send(byteArrayOf(1, 2, 3, 4), 2)
            writer.send(byteArrayOf(5, 6), 2)
            withTimeout(10_000) { writer.finish() }
        } finally {
            writer.close()
        }
    }

    private fun kind(message: org.json.JSONObject) = message.optJSONObject("realtimeInput")?.keys()?.next() ?: message.keys().next()

    @Test
    fun smartModeReplacesAndSendsEverythingInOrder() {
        FakeLiveServer { message, reply, _ ->
            when (kind(message)) {
                "setup" -> reply("""{"setupComplete":{}}""")
                "activityEnd" -> {
                    reply("""{"serverContent":{"interimInputTranscription":{"text":"hello um wor"}}}""")
                    reply("""{"serverContent":{"inputTranscription":{"text":"Hello"}}}""")
                    // The end may come before the last text.
                    reply("""{"serverContent":{"inputTranscription":{"text":"Hello, world."}},"usageMetadata":{"promptTokenCount":7,"responseTokenCount":3,"totalTokenCount":10}}""")
                    reply("""{"serverContent":{"turnComplete":true}}""")
                }
            }
        }.use { server ->
            val result = speak(Settings(geminiApiKey = " key ", keepWords = "GitHub, Kotlin"))!!
            assertEquals("Hello, world.", result.text)
            assertEquals(10, result.tokens?.total)
            assertEquals("hello um wor", partial.first())
            assertEquals(listOf("setup", "activityStart", "audio", "audio", "activityEnd"), server.received.map(::kind))
            // Only the filled part of the buffer.
            assertEquals("AQI=", server.received[2].getJSONObject("realtimeInput").getJSONObject("audio").getString("data"))
            val setup = server.received[0].getJSONObject("setup")
            assertEquals("models/gemini-transcribe-live-1", setup.getString("model"))
            val transcription = setup.getJSONObject("inputAudioTranscription")
            assertEquals("SMART", transcription.getString("mode"))
            assertEquals("""["GitHub","Kotlin"]""", transcription.getJSONArray("customVocabulary").toString())
            val request = server.request()
            assertEquals("key", request.headers["x-goog-api-key"])
            assertTrue("key" !in request.url.toString())
        }
    }

    @Test
    fun verbatimModeAppends() {
        FakeLiveServer { message, reply, _ ->
            when (kind(message)) {
                "setup" -> reply("""{"setupComplete":{}}""")
                "activityEnd" -> {
                    reply("""{"serverContent":{"inputTranscription":{"text":"One."}}}""")
                    reply("""{"serverContent":{"interimInputTranscription":{"text":"two"}}}""")
                    reply("""{"serverContent":{"inputTranscription":{"text":"Two."},"turnComplete":true}}""")
                }
            }
        }.use {
            assertEquals("One. Two.", speak(Settings(geminiApiKey = "key", voiceFixGrammar = false))!!.text)
            assertEquals(listOf("One.", "One. two", "One. Two."), partial.toList())
        }
    }

    @Test
    fun textAfterTheEndOfTheTurnStillCounts() {
        FakeLiveServer { message, reply, _ ->
            when (kind(message)) {
                "setup" -> reply("""{"setupComplete":{}}""")
                "activityEnd" -> {
                    reply("""{"serverContent":{"turnComplete":true}}""")
                    Thread.sleep(200)
                    reply("""{"serverContent":{"inputTranscription":{"text":"Late."}}}""")
                }
            }
        }.use { assertEquals("Late.", speak(Settings(geminiApiKey = "key"))!!.text) }
    }

    @Test
    fun silenceIsNull() {
        FakeLiveServer { message, reply, _ ->
            when (kind(message)) {
                "setup" -> reply("""{"setupComplete":{}}""")
                "activityEnd" -> reply("""{"serverContent":{"turnComplete":true}}""")
            }
        }.use { assertNull(speak(Settings(geminiApiKey = "key"))) }
    }

    @Test
    fun refusedConnectionIsAnError() {
        FakeLiveServer { _, _, socket -> socket.close(1008, "API key not valid") }.use {
            val error = runCatching { speak(Settings(geminiApiKey = "bad")) }.exceptionOrNull()
            assertTrue("$error", error is IOException && error.message == "API key not valid")
        }
    }
}
