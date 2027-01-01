package com.sanekxarcs.fixerrors

import com.sanekxarcs.fixerrors.data.HistoryEntry
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.voice.LocalVoice
import com.sanekxarcs.fixerrors.voice.SilenceDetector
import com.sanekxarcs.fixerrors.voice.SilenceDetector.Verdict
import com.sanekxarcs.fixerrors.voice.SpeechModel
import com.sanekxarcs.fixerrors.voice.SpeechPieces
import com.sanekxarcs.fixerrors.voice.TinyAsr
import com.sanekxarcs.fixerrors.voice.VoiceEngine
import com.sanekxarcs.fixerrors.voice.VoiceEngines
import com.sanekxarcs.fixerrors.voice.VoiceFile
import com.sanekxarcs.fixerrors.voice.VoiceModels
import com.sun.net.httpserver.HttpServer
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.IOException
import java.net.InetSocketAddress
import java.security.MessageDigest

/** The parts of offline voice input that run without a phone. */
class VoiceTest {
    @get:Rule val folder = TemporaryFolder()
    private lateinit var server: HttpServer
    private var served = mutableMapOf<String, ByteArray>()
    private val asked = mutableListOf<String>()

    @Before fun start() {
        server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/") { exchange ->
            val name = exchange.requestURI.path.removePrefix("/")
            asked.add(name)
            val body = served[name]
            if (body == null) exchange.sendResponseHeaders(404, -1)
            else {
                exchange.sendResponseHeaders(200, body.size.toLong())
                exchange.responseBody.use { it.write(body) }
            }
            exchange.close()
        }
        server.start()
    }

    @After fun stop() = server.stop(0)

    /** Noise of about this loudness, in 20 ms pieces like a microphone gives. */
    private fun SilenceDetector.hear(ms: Int, amplitude: Int) {
        val random = java.util.Random(1)
        repeat(ms / 20) {
            val pcm = ByteArray(640)
            for (i in 0 until 320) {
                val sample = ((random.nextDouble() * 2 - 1) * amplitude).toInt()
                pcm[2 * i] = sample.toByte()
                pcm[2 * i + 1] = (sample shr 8).toByte()
            }
            write(pcm, pcm.size)
        }
    }

    @Test fun silenceEndsARecordingOnlyAfterSpeech() {
        for (noise in listOf(0, 30, 600)) {
            val detector = SilenceDetector()
            detector.hear(3000, noise)
            assertEquals(Verdict.LISTENING, detector.verdict(1000))
            detector.hear(1500, 8000)
            detector.hear(800, noise)
            assertEquals("noise $noise", Verdict.LISTENING, detector.verdict(1000))
            detector.hear(500, 8000)
            assertEquals(Verdict.LISTENING, detector.verdict(1000))
            detector.hear(1100, noise)
            assertEquals("noise $noise", Verdict.FINISHED, detector.verdict(1000))
            assertEquals(Verdict.LISTENING, detector.verdict(2000))
        }
    }

    @Test fun aClickIsNotSpeech() {
        val detector = SilenceDetector()
        detector.hear(1000, 30)
        detector.hear(60, 8000)
        detector.hear(6500, 30)
        assertEquals(Verdict.LISTENING, detector.verdict(1000))
        detector.hear(1000, 30)
        assertEquals(Verdict.NOTHING_HEARD, detector.verdict(1000))
        detector.reset()
        assertEquals(Verdict.LISTENING, detector.verdict(1000))
    }

    @Test fun silenceSettingIsKeptAndChecked() {
        assertEquals(0, Settings.fromJson(JSONObject()).voiceSilenceMs)
        assertEquals(1500, Settings.fromJson(Settings(voiceSilenceMs = 1500).toJson()).voiceSilenceMs)
        assertEquals(0, Settings.fromJson(JSONObject().put("voiceSilenceMs", 7)).voiceSilenceMs)
    }

    private fun engine(vararg files: Pair<String, ByteArray>) = VoiceEngine(
        "test", "Test", "",
        files.map { (name, bytes) ->
            val hash = MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }
            VoiceFile(name, "http://127.0.0.1:${server.address.port}/$name", bytes.size.toLong(), hash)
        },
    )

    private val one = ByteArray(300_000) { (it % 251).toByte() }
    private val two = "tokens".toByteArray()

    @Test fun `downloads a model and deletes it`() = runBlocking {
        served = mutableMapOf("one" to one, "two" to two)
        val engine = engine("one" to one, "two" to two)
        val models = VoiceModels(folder.root)
        assertFalse(models.isInstalled(engine))
        var last = 0L
        models.download(engine) { last = it }
        assertTrue(models.isInstalled(engine))
        assertEquals(engine.downloadSize, last)
        assertArrayEquals(one, models.file(engine, "one").readBytes())
        models.delete(engine)
        assertFalse(models.isInstalled(engine))
    }

    @Test fun `refuses a changed file, keeps the good one and fetches only the rest again`() = runBlocking {
        served = mutableMapOf("one" to one, "two" to "tokenz".toByteArray())
        val engine = engine("one" to one, "two" to two)
        val models = VoiceModels(folder.root)
        val error = runCatching { models.download(engine) {} }.exceptionOrNull()
        assertTrue(error is IOException)
        assertFalse(models.isInstalled(engine))
        assertEquals(listOf("one"), models.folder(engine).list()!!.toList())
        served["two"] = two
        asked.clear()
        models.download(engine) {}
        assertEquals(listOf("two"), asked)
        assertTrue(models.isInstalled(engine))
    }

    @Test fun `says when the server does not have a file`() = runBlocking {
        val error = runCatching { VoiceModels(folder.root).download(engine("one" to one)) {} }.exceptionOrNull()
        assertTrue(error!!.message!!, error.message!!.contains("404"))
    }

    private class FakeModel(val name: String, val log: MutableList<String>) : SpeechModel {
        override fun recognize(samples: FloatArray, language: String): String = " $name $language ${samples.size} "
        override fun close() { log.add("close $name") }
    }

    @Test fun `keeps one model loaded and unloads it when idle`() = runBlocking {
        val log = java.util.Collections.synchronizedList(mutableListOf<String>())
        val tiny = VoiceEngines.get(VoiceEngines.TINY_ASR)
        val voice = LocalVoice(idleMs = 200) { _, pack -> log.add("load $pack"); FakeModel(pack, log) }
        val wav = ByteArray(44 + 20)
        assertEquals("${VoiceEngines.TINY_EN_RU_UK} uk 10", voice.transcribe(tiny, "uk", wav).text)
        assertEquals("${VoiceEngines.TINY_EN_RU_UK} en 10", voice.transcribe(tiny, "en", wav).text)
        assertEquals("${VoiceEngines.TINY_PL_CS_SK} pl 10", voice.transcribe(tiny, "pl", wav).text)
        assertEquals(listOf("load ${VoiceEngines.TINY_EN_RU_UK}", "close ${VoiceEngines.TINY_EN_RU_UK}", "load ${VoiceEngines.TINY_PL_CS_SK}"), log.toList())
        delay(1000)
        assertEquals("close ${VoiceEngines.TINY_PL_CS_SK}", log.last())
    }

    @Test fun `a model that fails to load does not block the next try`() = runBlocking {
        var fail = true
        val voice = LocalVoice { _, _ -> if (fail) throw IllegalStateException("broken") else FakeModel("m", mutableListOf()) }
        val engine = VoiceEngines.get(VoiceEngines.PARAKEET)
        assertEquals("broken", runCatching { voice.transcribe(engine, "uk", ByteArray(46)) }.exceptionOrNull()?.message)
        fail = false
        assertEquals("m uk 1", voice.transcribe(engine, "uk", ByteArray(46)).text)
    }

    @Test fun `reads the samples of a recording`() {
        val wav = ByteArray(44) + byteArrayOf(0, 0, 0, 0x40, 0, 0x80.toByte(), 0xFF.toByte(), 0x7F)
        assertArrayEquals(floatArrayOf(0f, 0.5f, -1f, 32767 / 32768f), LocalVoice.samples(wav), 0f)
    }

    @Test fun `cuts long recordings in a pause and loses nothing`() {
        val rate = SpeechPieces.SAMPLE_RATE
        val samples = FloatArray(40 * rate) { 0.5f }
        for (i in 12 * rate until 12 * rate + rate / 2) samples[i] = 0f
        val pieces = SpeechPieces.split(samples, 15)
        assertTrue(pieces[0].last in 12 * rate..12 * rate + rate / 2)
        assertEquals(0, pieces.first().first)
        assertEquals(samples.lastIndex, pieces.last().last)
        pieces.zipWithNext { a, b -> assertEquals(a.last + 1, b.first) }
        assertTrue(pieces.all { it.count() <= 15 * rate })
        assertEquals(listOf(0 until 5), SpeechPieces.split(FloatArray(5), 15))
    }

    @Test fun `joins the words of TinyASR`() {
        val answer = """[{"text":"Добрий","start":0,"end":1},{"text":" день ","start":1,"end":2}]""" + "\n" + """[{"text":"","start":2,"end":2},{"text":"всім.","start":2,"end":3}]"""
        assertEquals("Добрий день всім.", TinyAsr.words(answer))
        assertEquals("", TinyAsr.words(""))
    }

    @Test fun `engine and language survive saving, and unknown ones fall back`() {
        val settings = Settings.fromJson(JSONObject(Settings(voiceEngine = "parakeet", voiceLanguage = "pl").toJson().toString()))
        assertEquals("parakeet", settings.voiceEngine)
        assertEquals("pl", settings.voiceLanguage)
        assertEquals("gemini", Settings.fromJson(JSONObject()).voiceEngine)
        assertEquals("gemini", VoiceEngines.get("other").id)
        assertEquals("uk", VoiceEngines.language("xx").code)
        assertEquals("uk", VoiceEngines.nextLanguage("en").code)
        assertTrue(VoiceEngines.LANGUAGE_HINT, VoiceEngines.LANGUAGE_HINT.contains("Ukrainian, Polish or English"))
    }

    @Test fun `history remembers the engine of a dictation only`() {
        fun entry(engine: String?) = HistoryEntry("t", "", "x", "voice", true, null, null, 5, engine)
        assertEquals("tinyasr", HistoryEntry.fromJson(JSONObject(entry("tinyasr").toJson().toString())).voiceEngine)
        assertFalse(entry(null).toJson().has("voiceEngine"))
        assertNull(HistoryEntry.fromJson(entry(null).toJson()).voiceEngine)
    }
}
