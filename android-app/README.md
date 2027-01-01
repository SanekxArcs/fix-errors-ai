<p align="center">
  <img src="docs/icon.png" width="96" alt="Fix Errors AI icon" />
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://shieldcn.dev/header/transparent.svg?title=Fix+Errors+AI+for+Android&subtitle=Type+anywhere.+Tap+the+button.+The+text+is+fixed+in+place.&mode=dark&align=center" />
    <img alt="Fix Errors AI for Android" src="https://shieldcn.dev/header/transparent.svg?title=Fix+Errors+AI+for+Android&subtitle=Type+anywhere.+Tap+the+button.+The+text+is+fixed+in+place.&mode=light&align=center" />
  </picture>
</p>

<p align="center">
  <img alt="Android 8.0 and newer" src="https://shieldcn.dev/badge/Android-8.0%2B-3DDC84.svg?variant=secondary&logo=android" />
  <img alt="Kotlin and Jetpack Compose" src="https://shieldcn.dev/badge/Kotlin-Compose-7F52FF.svg?variant=secondary&logo=kotlin" />
  <img alt="Bring your own AI" src="https://shieldcn.dev/badge/AI-bring%20your%20own-F59E0B.svg?variant=secondary&logo=googlegemini" />
  <img alt="No servers" src="https://shieldcn.dev/badge/servers-none-7C3AED.svg?variant=secondary&logo=shield" />
</p>

<p align="center">
  A small floating button sits next to any text field on the phone.<br/>
  Tap it and the text is corrected in place, using <b>your</b> Gemini key or a local LM Studio model.
</p>

---

The Android version of [Fix Errors AI](https://github.com/SanekxArcs/fix-errors-ai). It is a personal build: it is installed from the APK in this repository's Releases, not from Google Play.

## Screenshots

<table>
<tr>
<td align="center"><img src="docs/screenshots/action-menu.png" width="210" alt="The action menu over another app" /></td>
<td align="center"><img src="docs/screenshots/compose.png" width="210" alt="The Compose tab" /></td>
<td align="center"><img src="docs/screenshots/history.png" width="210" alt="The History tab" /></td>
<td align="center"><img src="docs/screenshots/mistakes.png" width="210" alt="The Mistakes tab" /></td>
</tr>
<tr><td align="center"><sub><b>Action menu</b><br/>Hold the button, or pick AI Text Tools in the selection menu</sub></td><td align="center"><sub><b>Compose</b><br/>Type or paste, pick an action, copy the result</sub></td><td align="center"><sub><b>History</b><br/>Every edit with the changes highlighted</sub></td><td align="center"><sub><b>Mistakes</b><br/>What gets corrected most often</sub></td></tr>
<tr>
<td align="center"><img src="docs/screenshots/prompts.png" width="210" alt="The Prompts tab" /></td>
<td align="center"><img src="docs/screenshots/settings-button.png" width="210" alt="Button look settings" /></td>
<td align="center"><img src="docs/screenshots/settings-message.png" width="210" alt="Result message settings" /></td>
<td align="center"><img src="docs/screenshots/theme-light.png" width="210" alt="The light theme" /></td>
</tr>
<tr><td align="center"><sub><b>Prompts</b><br/>Your own list of actions</sub></td><td align="center"><sub><b>Button look</b><br/>Size, opacity, shape and picture</sub></td><td align="center"><sub><b>Result message</b><br/>Place, colours, text size and time</sub></td><td align="center"><sub><b>Themes</b><br/>Light and dark, four colour sets</sub></td></tr>
</table>

<details>
<summary><b>More themes</b></summary>

<br/>

<table>
<tr>
<td align="center"><img src="docs/screenshots/theme-mono.png" width="210" alt="Black and white theme, dark" /></td>
<td align="center"><img src="docs/screenshots/theme-violet.png" width="210" alt="Violet theme, dark" /></td>
</tr>
<tr><td align="center"><sub>Black &amp; white</sub></td><td align="center"><sub>Violet</sub></td></tr>
</table>

</details>

## How you use it

| Where | How |
|---|---|
| **Floating button** | **Tap** fixes spelling and grammar in the field, or only in the selected text. **Hold** opens every action, the review panel and Reply Assist. **Drag** moves the button; drop it on a target at the bottom of the screen to hide it for 15 minutes or in that app. While it is working it shows **✕**: a tap cancels. After a change it shows **↶** for a few seconds: a tap undoes it. |
| **Microphone button** (beta, off by default) | **Hold** it and speak, then let go, or **tap** once to start and again to finish. After a tap it can also end by itself when you are silent for 1 to 10 seconds (**Settings → Voice input → Stop by itself**). It sits on the side of the button you choose: left, right, top or bottom. What you said is written down by Gemini or an [offline model](#speech-recognition), the grammar is fixed, and it is typed at the cursor. |
| **Text selection menu** | Select text in any app and pick **Fix grammar (AI)** or **AI Text Tools** next to Copy and Paste. |
| **Share** | Share text from any app to Fix Errors AI to open it in the review panel. |
| **Compose tab** | Type or paste text inside the app, pick an action, copy the result. |

## What it can do

Everything the browser extension does. The list starts with the same actions and the same prompts, and it is yours to change.

| Action | Result |
|---|---|
| Fix spelling and grammar | Corrected text, same language, same meaning |
| Add polish | More professional, more eloquent |
| Change tone | Formal, Casual, Empathetic, or with emojis |
| Official email | Rewritten as a business email |
| Shorter / longer | Condensed or expanded |
| Translate | Polish, Ukrainian, English (US), and any language you add |
| Format | Markdown or a Slack message |
| Fix keyboard layout | Ukrainian and English layout mix-ups, done locally with no AI call |
| Reply Assist | Refines your reply to match the tone of the conversation |
| Use as an AI prompt | Uses the text as a one-off prompt |
| Your own actions | Any number of prompts with your own names |

Around the actions:

- **Review before applying.** See the result, edit it, run another action on it, then apply.
- **Undo.** Right after a change the button turns into an undo button; later the hold menu has it.
- **Your own action list.** Rename, rewrite, reorder or delete any action, add prompts and translations of your own, and restore the defaults when you want them back.
- **Your own look.** Themes for light and dark (the extension's colours, black and white, violet, Material You); the floating button's size, opacity, shape and picture; where the result message shows, its colours, text size and time on screen.
- **Words to keep.** Names, brands and terms the AI must not change, in every prompt and in voice input.
- **A button that stays out of the way.** It can stick to the edge, shrink when it is not used, and be switched on and off from a quick settings tile.
- **Fallback provider.** If Gemini fails, the request goes to LM Studio, or the other way round.
- **Retry with another model** when a model is overloaded or too slow.
- **Per-model budgets.** Requests and tokens per minute and per day, so a free key is not burned by accident.
- **History.** The last 500 edits with the changes highlighted, plus token and time totals.
- **Mistakes dictionary.** What gets corrected most often, with an AI summary of the patterns.
- **JSON export** of history and mistakes. Settings and the API key are never part of it.

## Install

1. Download `fix-errors-ai.apk` from the [latest release](https://github.com/SanekxArcs/fix-errors-ai/releases/latest).
2. Install it (see the Play Protect note below).
3. Open the app, go to **Settings** and paste a Gemini API key from [Google AI Studio](https://aistudio.google.com/apikey).
4. In **Settings**, tap **Open Accessibility settings** and turn on **Fix Errors AI**.

<details>
<summary><b>Google Play Protect blocks the installation</b></summary>

<br/>

The app needs the Accessibility permission to read and replace text in other apps. Play Protect blocks APKs that ask for it when they are opened from a browser, a messenger or a file manager, and it offers no "install anyway" button. Two ways around it:

- **Install from a computer.** Turn on USB debugging on the phone, connect it with a cable and run `adb install fix-errors-ai.apk`, or press Run in Android Studio.
- **Pause Play Protect.** Play Store → your avatar → **Play Protect** → gear icon → turn off **Scan apps with Play Protect**. Install the APK, then turn scanning back on.

</details>

<details>
<summary><b>The Accessibility switch says "Restricted setting"</b></summary>

<br/>

Android asks for this once for apps installed from a file.

1. Try to turn the switch on once, so Android shows the restriction message.
2. Open the app's **App info** (hold the app icon → App info).
3. Tap the **⋮** menu in the top right corner and choose **Allow restricted settings**.
4. Go back to Accessibility and turn the switch on.

</details>

<details>
<summary><b>Using LM Studio</b></summary>

<br/>

On a phone, `localhost` is the phone itself. Enter the address of the computer that runs LM Studio on your Wi-Fi network, for example `http://192.168.1.20:1234`, and turn on **Serve on Local Network** in LM Studio.

</details>

The floating button does not appear in password fields, and some banking apps block it. A few apps hide their fields from Android: there the button can still appear while the keyboard is open, but it cannot read anything.

## Speech recognition

Choose what writes your speech down in **Settings → Voice input**:

| Engine | Where | Download | Languages |
| --- | --- | --- | --- |
| Gemini | Online, with your Gemini API key (also when LM Studio is the provider) | None | Recognised by itself |
| [TinyASR](https://github.com/dkaraush/tinyasr), used by Telegram | On the phone | 67 MB | Ukrainian, Polish or English: you choose, also while recording |
| [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) by NVIDIA | On the phone: 64-bit, with 6 GB of memory or more | 672 MB | 25 European languages, recognised by itself |

The offline models write down the words as you said them. If grammar fixing is on, the text then goes to your AI provider; without a connection the words are typed as they are. History shows the engine and time of each dictation, and **Compare** writes the last recording down with every engine that is ready.

TinyASR and its models are under GPL-3.0-or-later, so the released APK is too, while the app's own code stays MIT: see [LICENSING.md](LICENSING.md). Your own builds have TinyASR only after you build its library: see [`tinyasr-jni`](tinyasr-jni/README.md). Parakeet is licensed under CC-BY-4.0 and runs with [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache-2.0).

## Privacy

- The text of a field is read only when you use the button. Nothing is watched or logged while you type.
- Text is sent only to the provider you configured: Google Gemini, or your own LM Studio server.
- With voice input on, the microphone records only between pressing and releasing the microphone button. The recording goes to Gemini with your key, or stays on the phone when you use an offline model. It is never saved: the last one is kept in memory for **Try again** and **Compare**, and Compare also sends it to Gemini when there is a key.
- Speech models are downloaded from GitHub and Hugging Face, only when you tap Download.
- Settings, prompts, history and the mistakes dictionary stay on the phone.

## Build

Open the folder in Android Studio and press Run, or from a terminal:

```sh
./gradlew assembleRelease     # app/build/outputs/apk/release/app-release.apk
./gradlew testDebugUnitTest   # tests, also of the floating button itself, without a phone
```

The screenshots above are drawn from the real screens with sample data, without a phone:

```sh
./gradlew testDebugUnitTest -Pscreenshots   # writes docs/screenshots/
```

When the user folder has a space in its name, Robolectric keeps its files in the temp folder instead. To choose another one: `-Pscreenshots=C:/robolectric`.

Built with Android Gradle Plugin 9.5, Gradle 9.9 and Kotlin 2.4. Gradle runs on JDK 25, the one bundled with Android Studio, and downloads it by itself when it is missing.

### Releases

Pushing a tag builds the APK on GitHub Actions and attaches it to a new Release:

```sh
git tag v1.3.0
git push origin v1.3.0
```

The tag sets the version: `v1.3.0` gives versionName 1.3.0 and versionCode 10300, so each release installs over the previous one. The app's **Settings → Updates** offers the new release to everyone who has the app; this only works while this repository is public. The full checklist is in [AGENTS.md](AGENTS.md).

### Signing key

Android only updates an app when the new APK is signed with the same key. That key is `release.p12` in this folder, with its password in `keystore.properties`. Both are ignored by git; GitHub Actions has a copy in the repository secrets. **Keep a backup of these two files.** Without them an update can only be installed after uninstalling the app, which deletes its history.

A build started with Run in Android Studio is signed with a debug key instead. Uninstall it before installing a release APK.

## Layout

```
app/src/main/java/com/sanekxarcs/fixerrors/
  core/      Actions and prompts, layout fixer, text diff, mistakes dictionary
  data/      Settings, history and budgets stored on the phone
  ai/        Gemini and LM Studio requests, fallback, timeouts
  voice/     Speech recognition: the engines, their model downloads, and writing a recording down
  service/   The accessibility service: floating button, microphone, reading and replacing text
  ui/        The app screens and the panel that opens over other apps
```

The default actions, their prompts and the model list mirror `extension for browsers/public/constants.js` in the main repository. Update both when you change one.
