# Fix Errors AI for Windows

A native Windows app (WinUI 3) that fixes, rewrites and translates the text you select **in any application**, using Google Gemini or a local LM Studio model.

It is the desktop counterpart of the [Fix Errors AI browser extension](https://github.com/SanekxArcs/fix-errors-ai) and replaces the discontinued Electron app: same actions, prompts, history and mistakes dictionary, without a bundled browser engine.

## How it works

Select text anywhere, press a shortcut, and the selection is replaced with the result. The app lives in the system tray; a small notification in the corner shows progress and what changed, and never takes the focus away from where you type.

| Shortcut | What it does |
| --- | --- |
| `Alt+Shift+F` | Fix spelling & grammar (optionally auto-selects the whole field) |
| `Alt+Shift+G` | Fix the selected text immediately |
| `Alt+Shift+R` | Review window: see the result, edit it, then apply |
| `Alt+Shift+A` | Reply Assist: refine your reply using the conversation as context |
| `Alt+Shift+M` | Menu with all AI text tools at the cursor |
| `Alt+Shift+L` | Fix keyboard layout (UA↔EN), works offline |
| `Alt+Shift+V` | Voice input (beta, off by default): hold while you speak, or click to start and click again to finish. `Esc` cancels. The trigger can also be a mouse button |
| `Alt+Shift+Z` | Undo the last change, while the text has not been touched since (up to 60 seconds) |
| `Alt+Shift+Esc` | Cancel the running request |

Every shortcut can be changed in **Settings**, and each action can get its own shortcut. The voice trigger is learned by pressing the new key combination or mouse button (middle, X1 or X2, with Ctrl/Alt/Shift/Win if you like) twice.

## Features

- **17 built-in actions**: grammar, polish, four tones, official email, shorter/longer, translate to Polish/Ukrainian/English, Markdown and Slack formatting, layout fix, a free-form AI prompt and Reply Assist.
- **Your own action list**: add prompts and translations, rename, rewrite, reorder or delete any action, reset one or restore the defaults. Menus, shortcuts and the Compose page follow the list.
- **Words to keep**: names, brands and terms the AI must leave exactly as you write them, in every action and in voice input (**Prompts → Words to keep**).
- **Undo**: the notification after a change has **Undo** and **Copy** buttons. The offer is withdrawn as soon as you type, click elsewhere or switch windows, so it never undoes something else.
- **Providers**: Google Gemini or LM Studio, with an optional fallback provider, a per-request timeout, and "retry with another model" when a model is overloaded.
- **Model budgets**: optional per-model request and token limits so you stay inside your quota.
- **History**: the last 500 edits with search, highlighted changes, time and token totals.
- **Frequent mistakes**: learned locally from your grammar fixes, with an optional AI summary of the patterns.
- **Themes**: Windows accent, the extension's colours, black & white or violet, each in light or dark. A new theme is applied after a restart (there is a button for it).
- **Notifications**: a title with the details below and buttons that fit the case (Undo, Copy, Retry). They wait while the pointer is on them. You choose where they appear (four screen positions, the middle, or next to the mouse pointer), their style or your own colours, text size and time on screen.
- **Voice input (beta)**: push-to-talk dictation. Hold the trigger (a key combination or a mouse button) while you speak, or click it to start and again to finish. The recording is written down by Gemini and pasted at the cursor, optionally with grammar fixed and a trailing space. A small indicator shows the live level and time, stays out of screenshots and screen sharing, and never takes the focus. Optional: keep the microphone ready so the half second before the press is kept, a beep on start and stop. It needs a Gemini API key even when LM Studio is the provider, lasts up to 2 minutes and is never saved.
- **Apps where it stays off**: a list of programs (for example `chrome.exe`) in which the shortcuts do nothing and the program receives the keys itself.
- **Compose page** for pasting text and working inside the app.
- **JSON export** in the same format as the extension.
- Starts with Windows (optional), single instance.

## Privacy

Your text is sent only to the provider you configure. Settings, history and mistakes stay on this device in `%LOCALAPPDATA%\FixErrorsAI`. The Gemini API key is encrypted with Windows DPAPI for your user account.

## Build and run

Requires Windows 10 version 2004 or newer and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build FixErrorsAI.sln -c Debug
dotnet test tests/FixErrors.Core.Tests
dotnet run --project src/FixErrors.App -p:Platform=x64
```

To try a build next to the installed app, give it its own data folder. It then runs as a separate copy and does not touch your settings or autostart:

```powershell
$env:FIXERRORS_DATA = "$env:TEMP\fix-errors-test"
dotnet run --project src/FixErrors.App -p:Platform=x64
```

Create a self-contained build that runs without installing .NET or the Windows App SDK:

```powershell
dotnet publish src/FixErrors.App -c Release -p:Platform=x64 -o publish
```

Then start `publish\FixErrorsAI.exe`.

## Install and update

Releases are on the [releases page](https://github.com/SanekxArcs/fix-errors-ai/releases) as `fix-errors-ai-windows.zip`: unzip the folder anywhere and start `FixErrorsAI.exe`. **Settings → About → Check for updates** asks GitHub for a newer version, only when you press it. To update, quit the app from the tray and replace the folder; settings and history are kept elsewhere.

A tag such as `windows-v1.2.0` makes GitHub Actions build and publish that version. Plain `vX.Y.Z` tags belong to the Android app.

## Project layout

| Path | Contents |
| --- | --- |
| `src/FixErrors.Core` | UI-free logic: actions and prompts, AI providers, model limits, history, learning, layout fix, settings storage |
| `src/FixErrors.App` | WinUI 3 app: windows and pages, global hotkeys, voice trigger hooks and microphone, tray icon, selection capture and paste |
| `tests/FixErrors.Core.Tests` | Unit tests for the core library |

Actions, default prompts and the model list mirror `extension for browsers/constants.js` in this repository. Update both when one changes.

## Known limitations

- The selection is read with a simulated `Ctrl+C` and written back with `Ctrl+V`. The result is kept out of the clipboard history, and once the app in front has read it, what the clipboard held before (text, pictures, files, rich text) is put back. If the app does not read it within 1.5 seconds, the result stays on the clipboard so you can press `Ctrl+V` yourself.
- The voice trigger is watched with low-level keyboard and mouse hooks, so it works with any key or the middle and side mouse buttons, but not inside apps running as Administrator.
- Apps running as Administrator cannot be read unless Fix Errors AI is also started as Administrator.
- Terminals treat `Ctrl+C` as "interrupt", and some editors (for example VS Code) copy the whole line when nothing is selected.
- The shortcuts are global, so with the browser extension installed too they take priority inside the browser. To keep both, add the browser to **Settings → General → Apps where it stays off**, or change the shortcuts.
- "Apps where it stays off" matches the program that owns the window in front. Microsoft Store apps often share one host program (`ApplicationFrameHost.exe`), so they cannot be told apart.
