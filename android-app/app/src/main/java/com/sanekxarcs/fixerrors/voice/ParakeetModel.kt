package com.sanekxarcs.fixerrors.voice

import com.k2fsa.sherpa.onnx.OfflineModelConfig
import com.k2fsa.sherpa.onnx.OfflineRecognizer
import com.k2fsa.sherpa.onnx.OfflineRecognizerConfig
import com.k2fsa.sherpa.onnx.OfflineTransducerModelConfig
import java.io.File

/** NVIDIA Parakeet TDT 0.6B v3 (25 European languages) through sherpa-onnx. */
class ParakeetModel(folder: File) : SpeechModel {
    companion object {
        /** Memory grows with the length of one piece. */
        private const val MAX_PIECE_SECONDS = 15

        val isIncluded: Boolean by lazy { runCatching { System.loadLibrary("sherpa-onnx-jni") }.isSuccess }
    }

    private val recognizer = OfflineRecognizer(
        config = OfflineRecognizerConfig(
            modelConfig = OfflineModelConfig(
                transducer = OfflineTransducerModelConfig(
                    encoder = File(folder, VoiceEngines.PARAKEET_ENCODER).path,
                    decoder = File(folder, VoiceEngines.PARAKEET_DECODER).path,
                    joiner = File(folder, VoiceEngines.PARAKEET_JOINER).path,
                ),
                tokens = File(folder, VoiceEngines.PARAKEET_TOKENS).path,
                modelType = "nemo_transducer",
                numThreads = (Runtime.getRuntime().availableProcessors() / 2).coerceIn(1, 4),
            ),
        ),
    )

    override fun recognize(samples: FloatArray, language: String): String =
        SpeechPieces.split(samples, MAX_PIECE_SECONDS).map { piece ->
            val stream = recognizer.createStream()
            try {
                stream.acceptWaveform(samples.sliceArray(piece), SpeechPieces.SAMPLE_RATE)
                recognizer.decode(stream)
                recognizer.getResult(stream).text.trim()
            } finally {
                stream.release()
            }
        }.filter { it.isNotEmpty() }.joinToString(" ")

    override fun close() = recognizer.release()
}
