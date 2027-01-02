<p align="center">
  <img src="extension%20for%20browsers/icons/icon128.png" width="96" alt="Fix Errors AI icon" />
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://shieldcn.dev/header/transparent.svg?title=Fix+Errors+AI&subtitle=Select+text+anywhere.+Fix+it,+rewrite+it,+translate+it,+reply+to+it.&mode=dark&align=center" />
    <img alt="Fix Errors AI" src="https://shieldcn.dev/header/transparent.svg?title=Fix+Errors+AI&subtitle=Select+text+anywhere.+Fix+it,+rewrite+it,+translate+it,+reply+to+it.&mode=light&align=center" />
  </picture>
</p>

<p align="center">
  <a href="https://github.com/SanekxArcs/fix-errors-ai/stargazers"><img alt="GitHub stars" src="https://shieldcn.dev/github/stars/SanekxArcs/fix-errors-ai.svg?variant=secondary" /></a>
  <a href="https://github.com/SanekxArcs/fix-errors-ai/commits/main"><img alt="Last commit" src="https://shieldcn.dev/github/last-commit/SanekxArcs/fix-errors-ai.svg?variant=secondary" /></a>
  <img alt="Extension 2.3.0" src="https://shieldcn.dev/badge/extension-2.3.0-16A34A.svg?variant=secondary&logo=googlechrome" />
  <img alt="Windows app 1.3.0" src="https://shieldcn.dev/badge/windows-1.3.0-0078D4.svg?variant=secondary" />
  <img alt="Bring your own AI" src="https://shieldcn.dev/badge/AI-bring%20your%20own-F59E0B.svg?variant=secondary&logo=googlegemini" />
  <img alt="No servers" src="https://shieldcn.dev/badge/servers-none-7C3AED.svg?variant=secondary&logo=shield" />
</p>

<p align="center">
  Highlight any text, press a shortcut or right-click, and the improved version lands back in place.<br/>
  Grammar, tone, translation, formatting, a drafted reply. Powered by <b>your</b> Gemini key or a local LM Studio model.
</p>

---

## One idea, every platform

| | What it is | Where it works |
|---|---|---|
| [**Browser extension**](extension%20for%20browsers/) | Chrome and Edge, Manifest V3, built with WXT | Any website: inputs, textareas, rich editors |
| [**Windows app**](windows-app/) | Native WinUI 3 app with a tray icon | Any application, through global hotkeys or a Compose window |
| [**Android app**](android-app/) | Kotlin and Jetpack Compose, with a floating button | Any text field on the phone |
| [**Electron app**](desktop-app/) (discontinued) | The first Windows version, replaced by the native app | Any application |

They share the same actions, the same prompts and the same "bring your own AI" model, and none depends on another. Install any of them.

## Why people like it

- **It edits in place.** The result replaces your selection right inside Gmail, Slack, Jira, Notion, a form, anything. No copy and paste round trip.
- **Your key, your data.** There is no service in the middle. Text goes straight from your browser to Google Gemini or to LM Studio on your own machine. Settings, prompts and history never leave the device.
- **Zero footprint until you ask.** While voice input is off, there is no content script on every page: the extension injects itself into the active tab only when you trigger an action, inside an isolated shadow root. Voice input is off by default. Turning it on asks for access to all websites, because the mic button has to appear on every page.
- **Budget guard rails.** Optional per-minute and per-day limits on requests and tokens, reserved before each call, so retries and parallel requests cannot blow past your quota.
- **Fallback provider.** Gemini can fall back to LM Studio, and LM Studio to Gemini or another local model, when the primary fails or hits its budget.
- **Your own action list.** Add prompts and translations, rename, rewrite, reorder or delete any action. The menus follow your list.
- **Words to keep.** Names, brands and terms the AI must leave exactly as you write them.
- **Undo.** One click on the notification puts your original text back, as long as you have not edited it since.
- **It shows what was wrong.** After a grammar fix the toast names the corrections, History highlights the changed words, and the Mistakes tab lists what you get wrong most often. All of it is worked out on your device and can be exported as JSON.
- **Voice input (beta).** Dictate into a text field and let AI fix the grammar. The extension uses the browser's speech recognition; the Windows and Android apps use Gemini or an offline model. Off by default everywhere.
- **Review mode.** `Alt+Shift+R` opens a panel with your text and an editable result before anything is applied.

## What it can do

| Action | Result |
|---|---|
| Fix spelling and grammar | Corrected text, same language, same meaning |
| Add polish | More professional, more eloquent |
| Change tone | Formal, Casual, Empathetic, or with emojis |
| Official email | Rewritten as a business email |
| Shorter / longer | Condensed or expanded |
| Translate | Polish, Ukrainian, English (US) |
| Format | Markdown or a Slack message |
| Fix keyboard layout | Ukrainian and English layout mix-ups, done locally with no AI call |
| **Reply Assist** | Drafts a reply that matches the tone of the conversation |
| **Custom prompt** | Uses the selection as a one-off prompt |

## Quick start

### Browser extension

```sh
cd "extension for browsers"
npm install
npm run build
```

1. Open `chrome://extensions/`, turn on **Developer mode**, click **Load unpacked** and pick `extension for browsers/.output/chrome-mv3`.
2. Open the popup and paste a Gemini API key from [Google AI Studio](https://aistudio.google.com/apikey), or switch the provider to **LM Studio** and enter the server URL (default `http://localhost:1234`).
3. Confirm the shortcuts at `chrome://extensions/shortcuts`.

Select text on any page, then right-click → **AI Text Tools**, or press:

| Shortcut | Action |
|---|---|
| `Alt+Shift+F` | Fix spelling and grammar now, using the auto-select setting |
| `Alt+Shift+G` | Fix only the manually selected text now |
| `Alt+Shift+A` | Reply Assist with optional conversation context |
| `Alt+Shift+R` | Review panel: edit the result before applying |
| `Alt+Shift+Esc` | Cancel the running request; your text stays untouched |
| not set | Undo the last change (set the keys at `chrome://extensions/shortcuts`) |
| not set | Voice input (beta): dictate into the clicked text field (turn it on in Settings, set the keys on the same page) |

### Windows and Android

See [`windows-app/README.md`](windows-app/README.md) and [`android-app/README.md`](android-app/README.md).

### Electron app (discontinued)

```sh
cd desktop-app
npm install
npm start          # development
npm run build      # NSIS installer under dist/
```

Paste into the Compose tab or run selected text through a global shortcut. Each action can have its own hotkey, the layout fixer defaults to `Shift+Alt+L`, and the app can start hidden in the tray with Windows. Details in [`desktop-app/README.md`](desktop-app/README.md).

## How it works

```
select text ──► background worker ──► Gemini API  or  LM Studio (localhost)
                      │                              │
                      ◄──────── result ──────────────┘
                      ▼
      content script replaces the selection, fires input/change events,
      shows a toast, saves the entry to local history (last 500)
```

Requests carry a 30-second timeout. The content script handles `<input>`, `<textarea>` and `contenteditable` editors and fires the events frameworks like React and Vue listen for, so the page sees the change as if you typed it.

<details>
<summary><b>Model limits and budgets</b></summary>

Settings → Model limits has an **Enable custom budget limits** switch. New setups work without it; existing saved budgets stay enabled after an upgrade.

Gemini's input and output maximums load automatically with your API key. Google no longer publishes a universal free-tier table, so copy your project's active rates from [Google AI Studio](https://aistudio.google.com/rate-limit?timeRange=last-28-days) into the primary and fallback model profiles, or set smaller personal caps.

When enabled, the extension enforces requests per minute and per day, input tokens per minute, an optional daily input-token cap, and per-request input and output caps. Reservations are saved before generation, so concurrent requests, retries, worker restarts and failed attempts cannot bypass them. Daily budgets reset at midnight Pacific time. Local models use a conservative text-size estimate; set their input cap below the loaded context window.

Usage covers this extension in this browser only. Google quotas are shared across the project, so calls from other apps are not visible here.

</details>

<details>
<summary><b>Why <code>Alt+Shift+Esc</code> is different</b></summary>

Chrome reserves `Esc` and will not bind it through `chrome.commands`, so the cancel shortcut is handled by the content script. It fires only while the page has focus, not from the address bar or another window, and it does not appear on the shortcuts page.

</details>

<details>
<summary><b>Repository layout</b></summary>

```
extension for browsers/
  wxt.config.ts       WXT-generated MV3 manifest and permissions
  entrypoints/        Background service worker
  public/             Popup, content script, icons, shared prompts and provider logic
  store/              Chrome Web Store listing, privacy policy, permission rationale
  test/               Mock AI server, test page and Playwright end-to-end run
  zip-extension.sh    Builds the upload package
windows-app/          Native Windows app (C#, WinUI 3) and its tests
android-app/          Android app (Kotlin, Compose) and its tests
desktop-app/          Discontinued Electron app
landing-page/         Public site and hosted privacy policy for GitHub Pages
.github/copilot-instructions.md   Architecture and data flow in depth
```

</details>

<details>
<summary><b>Publishing to the Chrome Web Store</b></summary>

```sh
cd "extension for browsers"
npm run zip
```

The version comes from `manifest.json`; bump it and `package.json` before every upload, since the store rejects a package that is not newer than the published one. Listing copy, the privacy policy and the per-permission justifications live in [`extension for browsers/store/`](extension%20for%20browsers/store/), starting with `STORE_LISTING.md`.

The privacy policy must be reachable at a public URL. Enable GitHub Pages for this repository (Settings → Pages → deploy from `main`, root) and the copy in [`landing-page/`](landing-page/) is served at `https://sanekxarcs.github.io/fix-errors-ai/landing-page/privacy.html`.

</details>

## Testing

```sh
cd "extension for browsers"
npm test            # text replacement and action list logic
npm run test:env    # local mock AI server and a page with every editor type
npm run test:e2e    # builds the extension and drives it with Playwright
```

## Privacy

- Settings, prompts and history live on your device only: `chrome.storage.local` in the extension, `%LOCALAPPDATA%\FixErrorsAI` on Windows, app storage on Android.
- Text you act on is sent only to the provider you configured: Google Gemini, or your own LM Studio server.
- Voice input in the Windows and Android apps: with Gemini, the recording is sent to Google. With an offline model, the audio stays on your device; if grammar fixing is on, the text then goes to your AI provider.
- Voice input in the extension: your browser's speech recognition handles the audio (Chrome sends it to Google). If AI cleanup is on, the text then goes to your AI provider.
- Nothing is collected, sold or shared. There are no servers in this project.

Full text: [`extension for browsers/store/PRIVACY_POLICY.md`](extension%20for%20browsers/store/PRIVACY_POLICY.md).

## Support the project

Fix Errors AI is free, open source and built by one developer in their spare time. If it saves you time:

- ⭐ **[Star the repo on GitHub](https://github.com/SanekxArcs/fix-errors-ai)**: it's free and helps other people find the project.
- 💜 **[Leave a tip](https://pay.o-d.dev/?project=fix-errors-ai)** if you like Fix Errors AI.
- 🐛 **[Open an issue](https://github.com/SanekxArcs/fix-errors-ai/issues)** to report a bug or suggest a feature.

<a href="https://pay.o-d.dev/?project=fix-errors-ai"><img alt="Leave a tip" src="https://img.shields.io/badge/Leave%20a%20tip-6d28d9?style=for-the-badge" /></a>

## Contributing

The Gemini model list and the default prompts are duplicated in `extension for browsers/constants.js`, `windows-app/src/FixErrors.Core/Catalog.cs` and `android-app/app/src/main/java/com/sanekxarcs/fixerrors/core/Constants.kt`. Update all of them when you change one. `.github/copilot-instructions.md` documents the architecture and data flow in more detail than this file.

## License

[MIT](LICENSE). The released Android APK also contains TinyASR and is passed on under GPL-3.0-or-later: see [android-app/LICENSING.md](android-app/LICENSING.md).
