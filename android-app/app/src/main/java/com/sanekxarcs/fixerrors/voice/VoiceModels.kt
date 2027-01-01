package com.sanekxarcs.fixerrors.voice

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.SocketTimeoutException
import java.net.URL
import java.security.MessageDigest
import kotlin.coroutines.coroutineContext

/** The downloaded speech models, one folder per engine. */
class VoiceModels(private val directory: File) {
    fun folder(engine: VoiceEngine) = File(directory, engine.id)

    fun file(engine: VoiceEngine, name: String) = File(folder(engine), name)

    // The contents were checked when the file was downloaded.
    private fun has(engine: VoiceEngine, file: VoiceFile) = file(engine, file.name).length() == file.size

    fun isInstalled(engine: VoiceEngine): Boolean = engine.files.all { has(engine, it) }

    /**
     * Downloads what is missing. Files finished before a failure or cancel are kept for the next try.
     * @param onProgress bytes present so far, out of [VoiceEngine.downloadSize].
     */
    suspend fun download(engine: VoiceEngine, onProgress: (Long) -> Unit) = withContext(Dispatchers.IO) {
        val folder = folder(engine)
        folder.mkdirs()
        val missing = engine.files.filterNot { has(engine, it) }.sumOf { it.size }
        if (folder.usableSpace in 1 until missing) throw IOException("Not enough free space: ${missing / 1_000_000} MB are needed.")
        var done = 0L
        for (file in engine.files) {
            if (!has(engine, file)) download(file, file(engine, file.name)) { onProgress(done + it) }
            done += file.size
            onProgress(done)
        }
    }

    private suspend fun download(file: VoiceFile, target: File, onProgress: (Long) -> Unit) {
        val part = File(target.path + ".part")
        val connection = URL(file.url).openConnection() as HttpURLConnection
        connection.connectTimeout = 20_000
        connection.readTimeout = 60_000
        try {
            if (connection.responseCode != 200) throw IOException("The download server answered ${connection.responseCode} for ${file.name}.")
            val hash = MessageDigest.getInstance("SHA-256")
            var received = 0L
            connection.inputStream.use { input ->
                part.outputStream().use { output ->
                    val buffer = ByteArray(128 * 1024)
                    while (received <= file.size) {
                        coroutineContext.ensureActive()
                        val read = input.read(buffer)
                        if (read < 0) break
                        output.write(buffer, 0, read)
                        hash.update(buffer, 0, read)
                        received += read
                        onProgress(minOf(received, file.size))
                    }
                }
            }
            if (received != file.size || hash.digest().joinToString("") { "%02x".format(it) } != file.sha256) {
                throw IOException("${file.name} did not arrive correctly. Try the download again.")
            }
            if (!part.renameTo(target)) throw IOException("Could not save ${file.name}.")
        } catch (error: SocketTimeoutException) {
            throw IOException("The download stopped sending data. Check your connection and try again.")
        } finally {
            part.delete()
            connection.disconnect()
        }
    }

    /** Deletes the engine's model files. */
    fun delete(engine: VoiceEngine) {
        for (file in engine.files) file(engine, file.name).delete()
    }
}
