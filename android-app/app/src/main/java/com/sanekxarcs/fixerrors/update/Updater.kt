package com.sanekxarcs.fixerrors.update

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.widget.Toast
import com.sanekxarcs.fixerrors.BuildConfig
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import kotlin.coroutines.coroutineContext

/** A newer version published on GitHub Releases. */
class Release(val version: String, val notes: String, val apkUrl: String, val apkSize: Long, val pageUrl: String)

/**
 * Updates without Google Play: the app reads the newest Android release on GitHub, downloads
 * its APK and hands it to Android's package installer. Android asks the user to
 * confirm, and only accepts an APK signed with the same key and a higher versionCode.
 */
object Updater {
    private const val REPO = "SanekxArcs/fix-errors-ai"
    // The repository also holds the other apps, so "latest" may not be Android's. Android's tags
    // are plain vX.Y.Z, which versions up to 1.7.0 rely on; the other apps use windows-v… and extension-v….
    private const val RELEASES = "https://api.github.com/repos/$REPO/releases?per_page=100"
    private val ANDROID_TAG = Regex("""^v\d+\.\d+\.\d+$""")
    private const val APK_NAME = "update.apk"

    /** The latest release if it is newer than this build, otherwise null. */
    suspend fun check(): Release? = withContext(Dispatchers.IO) {
        val connection = open(RELEASES)
        connection.setRequestProperty("Accept", "application/vnd.github+json")
        try {
            when (val code = connection.responseCode) {
                200 -> Unit
                // Also what GitHub answers for a private repository.
                404 -> throw IOException("No published version was found on GitHub. The release page may be private.")
                403, 429 -> throw IOException("GitHub is limiting requests right now. Try again in a few minutes.")
                else -> throw IOException("GitHub answered with error $code.")
            }
            val json = newestAndroid(JSONArray(connection.inputStream.bufferedReader().use { it.readText() }))
                ?: throw IOException("No published Android version was found on GitHub.")
            val version = json.optString("tag_name").removePrefix("v")
            if (!isNewer(version, BuildConfig.VERSION_NAME)) return@withContext null
            val assets = json.optJSONArray("assets")
            val apk = (0 until (assets?.length() ?: 0)).map { assets!!.getJSONObject(it) }
                .firstOrNull { it.optString("name").endsWith(".apk") }
                ?: throw IOException("Version $version has no APK attached yet.")
            Release(
                version = version,
                notes = json.optString("body").trim(),
                apkUrl = apk.getString("browser_download_url"),
                apkSize = apk.optLong("size"),
                pageUrl = json.optString("html_url"),
            )
        } finally {
            connection.disconnect()
        }
    }

    /** The Android release with the highest version, ignoring other apps, drafts and pre-releases. */
    fun newestAndroid(releases: JSONArray): JSONObject? =
        (0 until releases.length()).map { releases.getJSONObject(it) }
            .filter { ANDROID_TAG.matches(it.optString("tag_name")) && !it.optBoolean("draft") && !it.optBoolean("prerelease") }
            .reduceOrNull { best, next ->
                if (isNewer(next.getString("tag_name").removePrefix("v"), best.getString("tag_name").removePrefix("v"))) next else best
            }

    /** Compares "1.2.0"-style versions number by number. */
    fun isNewer(candidate: String, current: String): Boolean {
        fun parts(v: String) = v.substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }
        val a = parts(candidate)
        val b = parts(current)
        for (i in 0 until maxOf(a.size, b.size)) {
            val x = a.getOrElse(i) { 0 }
            val y = b.getOrElse(i) { 0 }
            if (x != y) return x > y
        }
        return false
    }

    /** Downloads the APK into the app's cache, reporting progress from 0 to 1. */
    suspend fun download(context: Context, release: Release, onProgress: (Float) -> Unit): File = withContext(Dispatchers.IO) {
        val file = File(context.cacheDir, APK_NAME)
        val connection = open(release.apkUrl) // GitHub redirects to its file host; followed automatically
        try {
            if (connection.responseCode != 200) throw IOException("Download failed with error ${connection.responseCode}.")
            val total = connection.contentLengthLong.takeIf { it > 0 } ?: release.apkSize
            connection.inputStream.use { input ->
                file.outputStream().use { output ->
                    val buffer = ByteArray(64 * 1024)
                    var done = 0L
                    while (true) {
                        coroutineContext.ensureActive()
                        val read = input.read(buffer)
                        if (read < 0) break
                        output.write(buffer, 0, read)
                        done += read
                        if (total > 0) onProgress((done.toFloat() / total).coerceIn(0f, 1f))
                    }
                }
            }
            file
        } catch (failure: Exception) {
            file.delete()
            throw failure
        } finally {
            connection.disconnect()
        }
    }

    /** Whether the user has allowed this app to install updates ("Install unknown apps"). */
    fun canInstall(context: Context): Boolean = context.packageManager.canRequestPackageInstalls()

    /** Opens the system switch that allows this app to install updates. */
    fun openInstallPermission(context: Context) {
        runCatching {
            context.startActivity(
                Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            )
        }
    }

    /** Hands the APK to Android's installer. Android then shows its own "Update this app?" dialog. */
    suspend fun install(context: Context, apk: File) = withContext(Dispatchers.IO) {
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(context.packageName)
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED)
            }
        }
        val sessionId = installer.createSession(params)
        try {
            installer.openSession(sessionId).use { session ->
                session.openWrite("app.apk", 0, apk.length()).use { out ->
                    apk.inputStream().use { it.copyTo(out) }
                    session.fsync(out)
                }
                val intent = Intent(context, InstallResultReceiver::class.java)
                val flags = PendingIntent.FLAG_UPDATE_CURRENT or
                    (if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) PendingIntent.FLAG_MUTABLE else 0)
                val pending = PendingIntent.getBroadcast(context, sessionId, intent, flags)
                session.commit(pending.intentSender)
            }
        } catch (failure: Exception) {
            runCatching { installer.abandonSession(sessionId) }
            throw failure
        }
    }

    private fun open(url: String): HttpURLConnection =
        (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 15_000
            readTimeout = 30_000
            instanceFollowRedirects = true
            setRequestProperty("User-Agent", "FixErrorsAI-Android/${BuildConfig.VERSION_NAME}")
        }
}

/** Receives the installer's answer: show the confirmation dialog, or report a failure. */
class InstallResultReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                @Suppress("DEPRECATION")
                val confirm = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    intent.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java)
                } else {
                    intent.getParcelableExtra(Intent.EXTRA_INTENT)
                }
                confirm?.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)?.let { runCatching { context.startActivity(it) } }
            }
            PackageInstaller.STATUS_SUCCESS -> Unit // the app is restarted by the update
            PackageInstaller.STATUS_FAILURE_ABORTED -> Unit // the user tapped Cancel
            PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE ->
                toast(context, "Update failed: this APK is signed with a different key. Uninstall the app and install the new version by hand.")
            else -> {
                val message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)
                toast(context, "Update failed" + (message?.let { ": $it" } ?: "."))
            }
        }
    }

    private fun toast(context: Context, text: String) = Toast.makeText(context, text, Toast.LENGTH_LONG).show()
}
