package com.sanekxarcs.fixerrors.voice

/** One file of a speech model, pinned by size and SHA-256. */
class VoiceFile(val name: String, val url: String, val size: Long, val sha256: String)

/** What can turn speech into text. An engine with files runs on this phone, without the internet. */
class VoiceEngine(val id: String, val label: String, val description: String, val files: List<VoiceFile> = emptyList()) {
    val isLocal: Boolean get() = files.isNotEmpty()
    val downloadSize: Long get() = files.sumOf { it.size }
}

class VoiceLanguage(val code: String, val label: String)

/** The same engines and model files as in the Windows app. */
object VoiceEngines {
    const val GEMINI = "gemini"
    const val TINY_ASR = "tinyasr"
    const val PARAKEET = "parakeet"

    const val TINY_EN_RU_UK = "en-ru-uk.tzf.gz"
    const val TINY_PL_CS_SK = "pl-cs-sk.tzf.gz"
    const val TINY_VAD = "silero_vad.onnx.gz"
    const val PARAKEET_ENCODER = "encoder.int8.onnx"
    const val PARAKEET_DECODER = "decoder.int8.onnx"
    const val PARAKEET_JOINER = "joiner.int8.onnx"
    const val PARAKEET_TOKENS = "tokens.txt"

    private const val TINY = "https://raw.githubusercontent.com/dkaraush/tinyasr/39021c5372df3d311c9968583c60331e03ab097b/models/"
    private const val NEMO = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0/"

    val ALL = listOf(
        VoiceEngine(GEMINI, "Gemini", "Online, with your API key."),
        VoiceEngine(
            TINY_ASR, "TinyASR (used by Telegram)", "Offline, small and fast. You choose the language.",
            listOf(
                VoiceFile(TINY_EN_RU_UK, TINY + TINY_EN_RU_UK, 33400935, "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53"),
                VoiceFile(TINY_PL_CS_SK, TINY + TINY_PL_CS_SK, 31813790, "571550b959e5214de3d8426db75cf108eda63bb532795200c32f0838fbb91849"),
                VoiceFile(TINY_VAD, TINY + TINY_VAD, 1936861, "4f4fd094f7d05a852d037c5c190c91fd2c0b87047f4f788da63ad7322e7fbc13"),
            ),
        ),
        VoiceEngine(
            PARAKEET, "Parakeet v3 (NVIDIA)", "Offline, recognises the language itself. Needs over 1 GB of free memory.",
            listOf(
                VoiceFile(PARAKEET_ENCODER, NEMO + PARAKEET_ENCODER, 653312901, "75746d7d8c3c386eb12e4a853f97bc821c577f2635aba078777ed3466c5dfd2f"),
                VoiceFile(PARAKEET_DECODER, NEMO + PARAKEET_DECODER, 11845274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
                VoiceFile(PARAKEET_JOINER, NEMO + PARAKEET_JOINER, 6355277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
                VoiceFile(PARAKEET_TOKENS, NEMO + PARAKEET_TOKENS, 93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
            ),
        ),
    )

    /** The languages offered for an engine that has to be told which one is spoken. */
    val LANGUAGES = listOf(VoiceLanguage("uk", "Ukrainian"), VoiceLanguage("pl", "Polish"), VoiceLanguage("en", "English"))

    /**
     * For Gemini, which recognises the language itself: without this it took short Ukrainian
     * phrases for Czech or Slovak and wrote them in Latin letters.
     */
    val LANGUAGE_HINT =
        "The speaker most likely uses ${LANGUAGES.dropLast(1).joinToString { it.label }} or ${LANGUAGES.last().label}, sometimes mixed. A short phrase is easy to take for a similar language: " +
            "choose the most likely of these, and another one only when it is clearly spoken. " +
            "Write every language in its own alphabet, so Ukrainian in Cyrillic and never in Latin letters. "

    /** The engine with this id; Gemini for an unknown one. */
    fun get(id: String?): VoiceEngine = ALL.firstOrNull { it.id == id } ?: ALL[0]

    fun language(code: String?): VoiceLanguage = LANGUAGES.firstOrNull { it.code == code } ?: LANGUAGES[0]

    /** The language after this one, for a button that steps through them. */
    fun nextLanguage(code: String?): VoiceLanguage = LANGUAGES[(LANGUAGES.indexOf(language(code)) + 1) % LANGUAGES.size]
}
