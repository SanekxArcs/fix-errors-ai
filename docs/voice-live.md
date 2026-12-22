# Live voice input

How voice input works in every Fix Errors AI app. The Android app is the reference: `android-app/app/src/main/java/com/sanekxarcs/fixerrors/ai/LiveTranscriber.kt`.

| App | State |
|---|---|
| Android | Live |
| Windows | Sends the whole recording to Gemini after you stop |
| Browser extension | The browser's own speech recognition, then an AI cleanup |

## Behaviour

- The text appears in the status message while you speak. Nothing is typed into the field until you finish, so the field never holds a half-finished guess.
- The app also keeps the recording in memory. If the live connection fails, returns nothing, or takes more than 6 seconds to finish, the recording is sent to the normal Gemini model instead.
- "Fix grammar" on is `SMART` mode, off is `VERBATIM`. `SMART` also follows spoken edits such as "delete the last sentence".
- "Words to keep" are sent as `customVocabulary`.
- With custom model budgets on, live mode is not used: a budget needs the token count before the request.

## Protocol

[Google's documentation](https://ai.google.dev/gemini-api/docs/live-api/live-transcribe). Model `gemini-transcribe-live-1`, WebSocket `v1beta.GenerativeService.BidiGenerateContent`, API key in the `x-goog-api-key` header (browsers cannot set it and need `?key=`).

1. Send `setup` with automatic activity detection disabled, because the button marks the start and the end.
2. Wait for `setupComplete`. Queue the sound until then, so the first word is not lost.
3. Send `activityStart`, then 16 kHz 16-bit mono PCM pieces of about 100 ms, then `activityEnd`.
4. `interimInputTranscription` is a guess, for display only. `inputTranscription` is final: in `SMART` it **replaces** the text so far, in `VERBATIM` it is **appended**.
5. `turnComplete` or `generationComplete` ends the turn, but the final text may still arrive just after it.

Messages from Gemini are JSON in binary frames.
