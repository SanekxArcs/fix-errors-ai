package com.sanekxarcs.fixerrors.voice

import org.json.JSONArray
import java.io.File
import java.util.zip.GZIPInputStream

/**
 * The bridge to TinyASR (tinyasr-jni/). The library is GPL-licensed and built separately:
 * the releases have it for 64-bit phones, a local build only after tinyasr-jni/build.sh.
 */
object TinyAsr {
    val isIncluded: Boolean by lazy { runCatching { System.loadLibrary("tinyasr_jni") }.isSuccess }

    @JvmStatic external fun load(model: ByteArray, vad: ByteArray): Long
    @JvmStatic external fun recognize(models: Long, samples: FloatArray, language: String): String
    @JvmStatic external fun free(models: Long)

    /** Reads the answer: per line a JSON array of {"text", "start", "end"}. */
    fun words(answer: String): String = answer.lineSequence().filter { it.isNotBlank() }.flatMap { line ->
        val words = JSONArray(line)
        (0 until words.length()).map { words.getJSONObject(it).optString("text").trim() }
    }.filter { it.isNotEmpty() }.joinToString(" ")
}

class TinyAsrModel(model: File, vad: File) : SpeechModel {
    private var handle = TinyAsr.load(unzip(model), unzip(vad))

    private fun unzip(file: File): ByteArray = GZIPInputStream(file.inputStream()).use { it.readBytes() }

    override fun recognize(samples: FloatArray, language: String): String = TinyAsr.words(TinyAsr.recognize(handle, samples, language))

    override fun close() {
        if (handle != 0L) TinyAsr.free(handle)
        handle = 0
    }
}
