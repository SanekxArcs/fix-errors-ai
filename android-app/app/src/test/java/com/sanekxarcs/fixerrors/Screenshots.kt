package com.sanekxarcs.fixerrors

import android.content.Context
import android.content.Intent
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onFirst
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextInput
import androidx.test.core.app.ActivityScenario
import androidx.test.core.app.ApplicationProvider
import com.github.takahirom.roborazzi.ExperimentalRoborazziApi
import com.github.takahirom.roborazzi.captureScreenRoboImage
import com.sanekxarcs.fixerrors.ai.Processor
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.data.Settings
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.data.Tokens
import com.sanekxarcs.fixerrors.ui.ActionsActivity
import com.sanekxarcs.fixerrors.ui.MainActivity
import kotlinx.coroutines.runBlocking
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

/**
 * Draws the screenshots of the README from the real screens, with sample data
 * and without a phone. Not part of the normal test run:
 *
 *     ./gradlew testDebugUnitTest -Pscreenshots
 *
 * writes docs/screenshots/.
 */
@OptIn(ExperimentalRoborazziApi::class)
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35], qualifiers = "w412dp-h892dp-420dpi")
class Screenshots {
    @get:Rule
    val compose = createEmptyComposeRule()

    private fun shot(name: String) {
        compose.waitForIdle()
        captureScreenRoboImage("../docs/screenshots/$name.png")
    }

    private fun tab(name: String) {
        compose.onNode(hasText(name) and hasClickAction()).performClick()
        compose.waitForIdle()
    }

    private fun scrollTo(text: String) {
        compose.onAllNodesWithText(text, substring = true).onFirst().performScrollTo()
    }

    private fun waitFor(text: String) {
        compose.waitUntil(10_000) { compose.onAllNodesWithText(text, substring = true).fetchSemanticsNodes().isNotEmpty() }
    }

    @Test
    fun readme() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        Store.init(context)
        val dark = Settings(geminiApiKey = "sample", themeMode = "dark", voiceEnabled = true)
        Store.settings = dark
        runBlocking {
            val edits = listOf(
                Triple(Actions.FIX_GRAMMAR, "i dont know if its definately posible", "I don't know if it's definitely possible"),
                Triple(Actions.FIX_GRAMMAR, "we definately recieved teh invoice", "We definitely received the invoice"),
                Triple(Actions.FIX_GRAMMAR, "teh meeting is tomorow, dont be late", "The meeting is tomorrow, don't be late"),
                Triple("translatePolish", "See you at the station at nine.", "Do zobaczenia na dworcu o dziewiątej."),
                Triple(Actions.FIX_GRAMMAR, "Hi Tom, i recieved you're mesage but didnt had time to anwser.", "Hi Tom, I received your message but didn't have time to answer."),
            )
            for ((action, before, after) in edits) {
                Processor.record(before, after, action, true, null, Tokens(64, 22, 86), 940)
            }
        }

        ActivityScenario.launch(MainActivity::class.java).use {
            compose.onAllNodes(hasSetTextAction()).onFirst()
                .performTextInput("Hi Tom, i recieved you're mesage but didnt had time to anwser.")
            shot("compose")

            tab("History")
            waitFor("Copy result")
            shot("history")

            tab("Mistakes")
            waitFor("recieved")
            shot("mistakes")

            tab("Prompts")
            shot("prompts")

            tab("Settings")
            scrollTo("Shrink when not used")
            shot("settings-button")
            scrollTo("Show it on the screen")
            shot("settings-message")

            tab("Compose")
            Store.settings = dark.copy(themeMode = "light")
            shot("theme-light")
            Store.settings = dark.copy(theme = "mono")
            shot("theme-mono")
            Store.settings = dark.copy(theme = "violet")
            shot("theme-violet")
        }

        Store.settings = dark
        val menu = Intent(context, ActionsActivity::class.java)
            .setAction(Intent.ACTION_PROCESS_TEXT)
            .putExtra(Intent.EXTRA_PROCESS_TEXT, "Hi Tom, i recieved you're mesage but didnt had time to anwser.")
        ActivityScenario.launch<ActionsActivity>(menu).use {
            waitFor("AI Text Tools")
            shot("action-menu")
        }
    }
}
