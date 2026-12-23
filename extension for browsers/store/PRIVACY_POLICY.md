# Privacy Policy — Fix Errors AI

**Effective date:** September 14, 2026

Fix Errors AI ("the extension") is a Chrome extension that lets you apply AI-powered
text actions (fix grammar, change tone, translate, format, draft a reply, etc.) to text
you select on any webpage. This policy explains what data the extension handles and
how.

## Who runs this

Fix Errors AI is developed and maintained by Oleksandr Dzisiak. Contact:
oleksandr.dzisiak@gmail.com.

## What the extension does with your data

**Text you select.** When you trigger an action (via the right-click menu or a keyboard
shortcut), the extension sends the text you selected — and, optionally, the text of the
message you're replying to, if you use Reply Assist and enable "include context" — to
the AI provider you have configured:

- **Google Gemini**, using the API key you provide, over HTTPS directly to
  `generativelanguage.googleapis.com`, or
- **LM Studio**, a server you run yourself, typically on your own computer or local
  network.

The extension does not run its own backend server. It does not see, log, or store your
text anywhere except as described below. We do not have access to the text you process
— it goes straight from your browser to the AI provider you chose.

**Your API key and settings.** Your Gemini API key, chosen models, LM Studio server
address, and preferences (e.g. auto-select, words to keep, your action list and its
prompts) are stored only in `chrome.storage.local` on your own device. They are never transmitted to us and
are only sent to the AI provider as part of making the request you asked for.

**Words to keep.** If you list names or terms the AI must not change, that list is added to
the prompt of each request and so is sent to the AI provider you configured.

**Edit history and usage stats.** The extension keeps a local record of your last 500
text edits (original text, result, action used, response time, token usage) and
running all-time totals (number of corrections, total time, total tokens), so you can
review past edits and see your usage at a glance. This history is stored only in
`chrome.storage.local` on your device. It is never sent to us, and you can clear it at
any time from the extension's popup ("Clear History" button removes the detailed list;
uninstalling the extension removes everything).

**Frequent mistakes.** By comparing each original text with its fixed version, the
extension builds a list of the corrections made most often to your writing (for example
"teh → the", with a count and a short example from your text). The comparison runs on
your device and the list is stored only in `chrome.storage.local`. You can clear it with
the "Reset mistakes" button. If you press "Explain my mistakes", the most frequent
corrections and their counts (not your messages and not the examples) are sent to the AI
provider you configured, to write a short summary.

**Export.** The "Export" button saves your edit history, usage totals and mistakes list
as a JSON file on your own device. Your API key and settings are not included, and the
file is not sent anywhere.

## What we do not do

- We do not operate any server that receives or stores your text, your API key, or your
  history.
- We do not sell, rent, or share your data with third parties.
- We do not use your data for advertising.
- We do not use your data for any purpose other than performing the text action you
  requested.

## Third-party AI providers

When you use Google Gemini, your selected text and (optionally) recent history used as
context are subject to Google's own terms and privacy policy for the Gemini API. When
you use LM Studio, your text is sent only to the server address you configured — which
you control.

## Permissions

The extension requests browser permissions (storage, active tab, script injection,
context menus, and access to the Gemini API / your local LM Studio host) solely to read
your text selection, call the AI provider you configured, and write the result back
into the page. See `PERMISSIONS_JUSTIFICATION.md` for a permission-by-permission
explanation.

## Children's privacy

Fix Errors AI is not directed at children under 13 and does not knowingly collect data
from them.

## Changes to this policy

If this policy changes, the updated version will be published at the same URL with a
new effective date.

## Contact

Questions about this policy or your data: oleksandr.dzisiak@gmail.com.
