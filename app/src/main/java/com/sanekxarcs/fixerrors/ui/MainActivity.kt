package com.sanekxarcs.fixerrors.ui

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Create
import androidx.compose.material.icons.filled.DateRange
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.R
import com.sanekxarcs.fixerrors.ai.Processor
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.service.FixAccessibilityService

class MainActivity : ComponentActivity() {

    companion object {
        /** The tab to open on, by its index in the bottom bar. */
        const val EXTRA_TAB = "tab"
        const val TAB_PROMPTS = 3
        const val TAB_SETTINGS = 4
    }

    /** A tab asked for by the intent that opened or reopened the app. */
    private var requestedTab by mutableStateOf<Int?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        Store.init(applicationContext)
        if (savedInstanceState == null) readTab(intent)
        setContent {
            FixTheme {
                MainScreen(requestedTab) { requestedTab = null }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        readTab(intent)
    }

    private fun readTab(intent: Intent?) {
        val tab = intent?.getIntExtra(EXTRA_TAB, -1) ?: -1
        if (tab in TABS.indices) requestedTab = tab
    }
}

private class Tab(val label: String, val icon: ImageVector)

private val TABS = listOf(
    Tab("Compose", Icons.Default.Create),
    Tab("History", Icons.Default.DateRange),
    Tab("Mistakes", Icons.Default.Warning),
    Tab("Prompts", Icons.Default.Edit),
    Tab("Settings", Icons.Default.Settings),
)

@Composable
private fun MainScreen(requestedTab: Int?, onTabShown: () -> Unit) {
    // A first launch starts on Settings: nothing works before the key and the button are set up.
    val needsSetup = remember {
        Store.settings.let { it.aiProvider == "gemini" && it.geminiApiKey.isBlank() }
    }
    var tab by rememberSaveable { mutableIntStateOf(if (needsSetup) MainActivity.TAB_SETTINGS else 0) }
    LaunchedEffect(requestedTab) {
        if (requestedTab != null) {
            tab = requestedTab
            onTabShown()
        }
    }

    Scaffold(
        bottomBar = {
            NavigationBar {
                TABS.forEachIndexed { index, item ->
                    NavigationBarItem(
                        selected = tab == index,
                        onClick = { tab = index },
                        icon = { Icon(item.icon, contentDescription = null) },
                        label = { Text(item.label, maxLines = 1) },
                    )
                }
            }
        },
    ) { padding ->
        Box(
            Modifier
                .fillMaxSize()
                .padding(padding)
                .consumeWindowInsets(padding)
                .imePadding()
        ) {
            when (tab) {
                0 -> ComposeTab()
                1 -> HistoryTab()
                2 -> MistakesTab()
                3 -> PromptsTab()
                else -> SettingsTab()
            }
        }
    }
}

/** Paste or type text, pick an action, copy the result. Works without the floating button. */
@Composable
private fun ComposeTab() {
    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Image(painterResource(R.drawable.logo_full), contentDescription = null, modifier = Modifier.size(40.dp))
            Text("Fix Errors AI", style = MaterialTheme.typography.headlineSmall)
        }
        Muted(
            if (FixAccessibilityService.instance != null) {
                "Type or paste text here, or use the floating button in any other app."
            } else {
                "Type or paste text here. To fix text inside other apps, turn on the floating button in Settings."
            }
        )
        ReviewPanel(
            initialText = "",
            showPaste = true,
            onDone = { done ->
                Processor.record(done.sourceText, done.resultText, done.action, false, null, done.tokens, done.responseTimeMs)
                "Copied to your clipboard. Paste it where you need it."
            },
        )
    }
}
