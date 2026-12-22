package com.sanekxarcs.fixerrors.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.BuildConfig
import com.sanekxarcs.fixerrors.update.Release
import com.sanekxarcs.fixerrors.update.Updater
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

private sealed interface UpdateState {
    data object Idle : UpdateState
    data object Checking : UpdateState
    data object UpToDate : UpdateState
    class Available(val release: Release, val hint: String = "") : UpdateState
    class Downloading(val release: Release, val progress: Float) : UpdateState
    class Installing(val release: Release) : UpdateState
    class Failed(val message: String) : UpdateState
}

/** "Check for updates" in Settings: finds, downloads and installs a new version from GitHub Releases. */
@Composable
fun UpdateSection() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var state by remember { mutableStateOf<UpdateState>(UpdateState.Idle) }
    var job by remember { mutableStateOf<Job?>(null) }

    fun check() {
        job = scope.launch {
            state = UpdateState.Checking
            state = try {
                Updater.check()?.let { UpdateState.Available(it) } ?: UpdateState.UpToDate
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                UpdateState.Failed(failure.message ?: "Could not reach GitHub. Check your connection.")
            }
        }
    }

    fun update(release: Release) {
        if (!Updater.canInstall(context)) {
            state = UpdateState.Available(release, "Allow “Install unknown apps” for Fix Errors AI, then come back and tap Update again.")
            Updater.openInstallPermission(context)
            return
        }
        job = scope.launch {
            try {
                state = UpdateState.Downloading(release, 0f)
                val apk = Updater.download(context, release) { state = UpdateState.Downloading(release, it) }
                state = UpdateState.Installing(release)
                Updater.install(context, apk)
            } catch (cancel: CancellationException) {
                state = UpdateState.Available(release)
                throw cancel
            } catch (failure: Exception) {
                state = UpdateState.Failed(failure.message ?: "The download failed. Try again.")
            }
        }
    }

    when (val current = state) {
        UpdateState.Idle -> Muted("Version ${BuildConfig.VERSION_NAME}.")
        UpdateState.Checking -> Muted("Checking for updates…")
        UpdateState.UpToDate -> Text("Version ${BuildConfig.VERSION_NAME} is the latest.", color = successColor(), style = MaterialTheme.typography.bodyMedium)
        is UpdateState.Failed -> Text(current.message, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
        is UpdateState.Available -> {
            Text("Version ${current.release.version} is available", style = MaterialTheme.typography.titleSmall)
            Muted("You have ${BuildConfig.VERSION_NAME}.")
            if (current.release.notes.isNotBlank()) Muted(current.release.notes.take(1200))
            if (current.hint.isNotEmpty()) Text(current.hint, color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.bodySmall)
        }
        is UpdateState.Downloading -> {
            Muted("Downloading version ${current.release.version}… ${(current.progress * 100).toInt()}%")
            LinearProgressIndicator(progress = { current.progress }, modifier = Modifier.fillMaxWidth())
        }
        is UpdateState.Installing -> Muted("Confirm the update in the Android dialog. The app restarts when it is done.")
    }

    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        when (val current = state) {
            is UpdateState.Available -> {
                Button(onClick = { update(current.release) }) { Text("Update") }
                if (current.release.pageUrl.isNotBlank()) {
                    TextButton(onClick = { context.openUrl(current.release.pageUrl) }) { Text("Release page") }
                }
            }
            is UpdateState.Downloading -> OutlinedButton(onClick = { job?.cancel() }) { Text("Cancel") }
            is UpdateState.Installing -> OutlinedButton(onClick = { update(current.release) }) { Text("Install again") }
            UpdateState.Checking -> OutlinedButton(onClick = {}, enabled = false) { Text("Checking…") }
            else -> OutlinedButton(onClick = ::check) { Text("Check for updates") }
        }
    }
}
