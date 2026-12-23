# Chrome Web Store Listing — Fix Errors AI

Copy-paste these into the Developer Dashboard fields. Anything in `[BRACKETS]` needs
a real value from you before submitting.

---

## Store listing tab

**Extension name** (must match `manifest.json` "name", 45 char max)
```
Fix Errors AI
```

**Summary** (132 char max — shown in search results)
```
Fix grammar, change tone, translate, or draft replies on any site — powered by Gemini AI or your own local LM Studio.
```
(117 characters)

**Category**
```
Productivity
```

**Language**
```
English
```

**Detailed description** (up to 16,000 characters; plain text, no Markdown — line
breaks are preserved, so bullets use "•")

```
Fix Errors AI fixes, rewrites and translates the text you select on any website, right where you typed it. No copying into a separate chat window and back.

Select text in an email, chat, comment box or any other editable field. Pick an action from the "AI Text Tools" right-click menu or press a keyboard shortcut. The result replaces your selection in place.

WHAT IT CAN DO
• Fix spelling and grammar
• Add polish: more professional, more eloquent
• Change tone: formal, casual, empathetic, or with emojis
• Rewrite as an official business email
• Make shorter or make longer
• Translate to Polish, Ukrainian or American English, with grammar fixed on the way
• Format as Markdown or as a Slack message
• Fix keyboard-layout mix-ups (Ukrainian ↔ English) when you typed in the wrong layout. This runs on your device and makes no AI request.

REVIEW BEFORE YOU APPLY
Choose "Review before applying…" or press Alt+Shift+R to open a small editing panel on the page. Pick any action, read and edit the improved version, regenerate it if you like, then press "Done & copy" to copy it and put it back into the field. The panel also opens with nothing selected, so you can type or paste text, and it can send your text to the AI as a one-off prompt.

REPLY ASSIST
Select your draft reply and press Alt+Shift+A. Paste the message you're answering, or describe the tone you want, and Reply Assist rewrites your draft to fit the conversation without adding ideas you didn't write.

MAKE IT YOURS
Build your own action list: add prompts and translations, rename, rewrite, reorder or delete any action. List the names and terms the AI must never change. If you do not like a result, press Undo on the notification to get your original text back.

KEYBOARD SHORTCUTS
• Alt+Shift+F: fix spelling and grammar (optionally selects the whole field first)
• Alt+Shift+G: fix the selected text immediately
• Alt+Shift+A: Reply Assist
• Alt+Shift+R: review before applying
• Alt+Shift+Esc: cancel a running request and leave your text unchanged
These are suggested defaults. If Chrome or another extension already uses one, it shows as "Not set": assign or change any of them at chrome://extensions/shortcuts.

BRING YOUR OWN AI
Fix Errors AI has no AI service or server of its own. Choose the provider:
• Google Gemini with your own API key. Google's terms, quotas and any charges apply.
• LM Studio running on your own computer (localhost), so your text never leaves your machine.
Set an optional fallback provider for when the main model fails, set personal request and token budgets per model, and edit the instruction behind every action in the Prompts tab. If a model is busy or times out, a retry picker lets you try another model without selecting the text again.

HISTORY ON YOUR DEVICE
The History tab keeps your last 500 edits and all-time totals (edits, time, tokens) so you can review or copy a past result. Clear it at any time.

PRIVACY
• Your API key, settings, prompts and history are stored only in this browser (chrome.storage.local).
• The text you select, any context you type into Reply Assist and your list of words to keep are sent only to the provider you chose, only when you run an action.
• The extension runs on a page only after you use it there. It does not read pages in the background, and there are no analytics, ads or tracking.
Privacy policy: https://sanekxarcs.github.io/fix-errors-ai/landing-page/privacy.html

Some sites block programmatic editing. When a result can't be written back, Fix Errors AI keeps your original text and offers a "Copy result" button instead.
```

**Single purpose description** (required in the "Privacy practices" tab —
one sentence explaining what the extension does)
```
Lets the user apply an AI action (fix grammar, change tone, translate, format, or draft a reply) to text they select on any webpage, sending it to the AI provider (Google Gemini or the user's own local LM Studio server) the user has configured, and replacing the selection with the result.
```

---

## Graphic assets checklist (not text — you still need to produce these)

| Asset | Requirement | Status |
|---|---|---|
| Store icon | 128×128 PNG | ✅ `icons/icon128.png` already exists |
| Screenshot(s) | 1280×800 or 640×400, at least 1, up to 5 | ❌ need real screenshots of the popup and the context menu / toast in action |
| Small promo tile | 440×280 | ❌ optional but recommended for discoverability |
| Marquee promo tile | 1400×560 | ❌ optional, only shown if Google features the extension |

Suggested screenshots: (1) the in-page refine panel with an original selection and an
editable result, (2) the "AI Text Tools" menu, (3) the popup's History tab, and
(4) the Settings tab.

---

## Before you submit

- [x] Enable GitHub Pages for `SanekxArcs/fix-errors-ai` (Settings → Pages → deploy from
      `main`, root) so `landing-page/privacy.html` is publicly reachable, then confirm
      `https://sanekxarcs.github.io/fix-errors-ai/landing-page/privacy.html` loads
- [x] Paste that URL into the dashboard's "Privacy policy" field
- [ ] Capture and upload screenshots
- [ ] Fill in the "Privacy practices" tab using `PERMISSIONS_JUSTIFICATION.md`
- [ ] Build the upload package: `bash zip-extension.sh` → `fix-errors-ai-v<version>.zip`
- [ ] Double-check the CWS Developer Dashboard field labels against this doc — Google adjusts wording occasionally

## After it goes live

- [ ] Replace the `href="#"` on the "Add to Chrome" button in `landing-page/index.html`
      with the real Web Store listing URL

## Packaging

```sh
cd "extension for browsers"
npm run zip
```

Produces a WXT-built Chrome ZIP under `.output/`. Upload that file in the dashboard's
"Package" tab. Bump `version` in `wxt.config.ts` before every new upload — the Web
Store rejects a package whose version is not higher than the published one.
