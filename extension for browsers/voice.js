// Voice input (beta). Registered on every page only after the user turns it on
// in Settings (see syncVoiceInputScript in background.js). When a text field is
// focused, a small mic button appears under it. Speech is transcribed by the
// browser's speech recognition, cleaned up by the configured AI, and typed in
// at the caret.
(() => {
  if (window.__lbxVoiceInput) return;
  window.__lbxVoiceInput = true;

  const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
  // Speech recognition needs a secure page; without it there is nothing to show,
  // but the shortcut still deserves an answer.
  if (!Recognition || !window.isSecureContext) {
    chrome.runtime.onMessage.addListener((request, sender, sendResponse) => {
      if (request.action !== "voiceShortcut") return;
      sendResponse({ ok: false, error: Recognition
        ? "Voice input only works on secure (https) pages."
        : "This browser doesn't support speech recognition. Voice input works in Chrome and Edge." });
    });
    return;
  }

  // Fields that can take dictated text. The automatic mic button only shows on
  // the plain ones; the shortcut works on all of them.
  const TEXT_INPUT_TYPES = new Set(["text", "search", "url", "tel", ""]);
  const BUTTON_INPUT_TYPES = new Set(["text", "search", ""]);
  // Sizes, label styles and flags of the dial live in voice-look.js, shared
  // with the preview in Settings.
  const LOOK = globalThis.LBX_VOICE_LOOK;
  const MAX_EXTRA_LANGUAGES = 2;
  const GAP = 4;

  // Colors and font, shared with the dial (voice-look.js).
  const UI = LOOK.UI;

  const ICON = {
    mic: LOOK.MIC_ICON,
    stop: '<svg width="12" height="12" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><rect x="5" y="5" width="14" height="14" rx="2"/></svg>',
    spinner: '<svg class="spin" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M21 12a9 9 0 1 1-6.219-8.56"/></svg>'
  };

  let settings = { enabled: false, language: "", extraLanguages: [], cleanup: true, silenceMs: 0, look: LOOK.normalize() };
  const SETTING_KEYS = ["voiceInputEnabled", "voiceLanguage", "voiceExtraLanguages", "voiceAiCleanup", "voiceSilenceMs", ...Object.values(LOOK.STORAGE_KEYS)];
  let field = null;          // the focused field the button belongs to
  let host = null, shadow = null, dial = null, button = null, segments = [], bubble = null, bubbleText = null, bubbleHint = null, bubbleActions = null;
  let state = "idle";        // idle | listening | processing
  let recognition = null;
  let session = null;        // { field, snapshot, finalText, interimText, requestId, cancelled }
  let hideTimer = 0, bubbleTimer = 0, positionFrame = 0;
  let pointer = null;        // last mouse position, for the shortcut picker
  let anchor = null;         // where the shortcut opened the dial, if it did
  let picking = false;       // the shortcut picker is waiting for a language
  const resizeObserver = typeof ResizeObserver === "function" ? new ResizeObserver(schedulePosition) : null;

  // ─── Settings ──────────────────────────────────────────────────────────────

  function applySettings(values) {
    const wasEnabled = settings.enabled;
    settings = {
      enabled: Boolean(values.voiceInputEnabled),
      language: typeof values.voiceLanguage === "string" ? values.voiceLanguage : "",
      // Only languages dictation still offers (English was dropped).
      extraLanguages: Array.isArray(values.voiceExtraLanguages) ? values.voiceExtraLanguages.filter(LOOK.isSupported) : [],
      cleanup: values.voiceAiCleanup !== false,
      silenceMs: Number(values.voiceSilenceMs) || 0,  // 0: only the user ends a dictation
      look: LOOK.normalize(values)
    };
    // The main language already has the mic button; don't offer it twice.
    settings.extraLanguages = settings.extraLanguages.filter(id => !sameLanguage(id, mainLanguage())).slice(0, MAX_EXTRA_LANGUAGES);
    renderDial();
    positionUI();
    // Only switching the beta off ends a dictation; a shortcut-started one
    // runs with the beta off from the start.
    if (!settings.enabled && wasEnabled) {
      cancelSession();
      detach();
    } else if (settings.enabled && !field) {
      const active = deepActiveElement();
      if (isVoiceField(active)) attach(active);
    }
  }

  function extensionAlive() {
    try { return Boolean(chrome.runtime?.id); } catch { return false; }
  }

  chrome.storage.local.get(SETTING_KEYS).then(applySettings).catch(() => {});
  chrome.storage.onChanged.addListener((changes, area) => {
    if (area !== "local" || !SETTING_KEYS.some(key => key in changes)) return;
    chrome.storage.local.get(SETTING_KEYS).then(applySettings).catch(() => {});
  });

  // ─── Languages ─────────────────────────────────────────────────────────────

  function mainLanguage() {
    return LOOK.mainLanguage(settings.language, navigator.languages?.length ? navigator.languages : [navigator.language]);
  }

  // "uk" and "uk-UA" are the same language; two regions of one language are not.
  function sameLanguage(a, b) {
    const x = a.toLowerCase(), y = b.toLowerCase();
    return x === y || (!x.includes("-") && y.startsWith(`${x}-`)) || (!y.includes("-") && x.startsWith(`${y}-`));
  }

  const displayNames = (() => {
    try { return new Intl.DisplayNames(["en"], { type: "language" }); } catch { return null; }
  })();

  // "Polish", not "Polish (Poland)"; the region only when it tells two apart.
  function languageName(id) {
    const base = id.split("-")[0];
    const shown = [mainLanguage(), ...settings.extraLanguages];
    const name = shown.filter(other => other.split("-")[0] === base).length > 1 ? id : base;
    try { return displayNames?.of(name) || id; } catch { return id; }
  }

  // ─── Which fields get the button ───────────────────────────────────────────

  function deepActiveElement() {
    let el = document.activeElement;
    while (el && el.shadowRoot && el.shadowRoot.activeElement) el = el.shadowRoot.activeElement;
    return el;
  }

  function isTextControl(el) {
    if (!el || el.disabled || el.readOnly) return false;
    if (el.tagName === "TEXTAREA") return true;
    return el.tagName === "INPUT" && TEXT_INPUT_TYPES.has((el.getAttribute("type") || "").toLowerCase());
  }

  // The element that owns editing for a node inside a contenteditable region.
  function editingHost(el) {
    if (!el || !el.isContentEditable) return null;
    let current = el;
    while (current.parentElement && current.parentElement.isContentEditable) current = current.parentElement;
    return current;
  }

  function isVoiceField(el) {
    if (!el || (host && (el === host || host.contains(el)))) return false;
    if (!isTextControl(el) && !editingHost(el)) return false;
    if (el.tagName === "INPUT" && !BUTTON_INPUT_TYPES.has((el.getAttribute("type") || "").toLowerCase())) return false;
    const rect = el.getBoundingClientRect();
    return rect.width >= 60 && rect.height >= 14;
  }

  // ─── Button and bubble ─────────────────────────────────────────────────────

  // With extra languages the mic becomes a small dial: the main language in the
  // middle, the first extra language on the top half of the ring, the second on
  // the bottom half.
  function dialSize() {
    const m = LOOK.metrics(settings.look);
    return settings.extraLanguages.length ? m.dial : m.plain;
  }

  function ensureUI() {
    if (host?.isConnected) return;
    host = document.createElement("div");
    host.id = "lbx-voice-input";
    host.setAttribute("data-lbx-ui", "");
    host.style.cssText = "all:initial;position:fixed;top:0;left:0;width:0;height:0;z-index:2147483647;";
    shadow = host.attachShadow({ mode: "open" });
    shadow.innerHTML = `
      <style>
        :host { all: initial; }
        * { box-sizing: border-box; }
        ${LOOK.css(UI)}
        .bubble {
          position: fixed; max-width: min(360px, calc(100vw - 16px)); min-width: 180px;
          padding: 8px 10px; border-radius: 10px; border: 1px solid ${UI.border};
          background: ${UI.bg}; color: ${UI.fg}; box-shadow: ${UI.shadow};
          font: 400 13px/1.4 ${UI.font}; letter-spacing: normal; text-transform: none; text-align: left;
          white-space: pre-wrap; overflow-wrap: anywhere;
        }
        .bubble[hidden] { display: none; }
        .text { max-height: 120px; overflow: auto; }
        .text .interim { color: ${UI.mutedFg}; }
        .text[data-tone="error"] { color: ${UI.recording}; }
        .text[data-tone="success"] { color: ${UI.success}; }
        .hint { margin-top: 6px; color: ${UI.mutedFg}; font-size: 12px; }
        .hint[hidden] { display: none; }
        .actions { display: flex; gap: 6px; margin-top: 8px; }
        .actions[hidden] { display: none; }
        .action {
          height: 24px; padding: 0 10px; margin: 0; border-radius: 6px; border: 1px solid ${UI.border};
          background: transparent; color: ${UI.fg}; font: 500 12px/1 ${UI.font}; letter-spacing: normal;
          text-transform: none; cursor: pointer; transition: background-color .15s, color .15s;
        }
        .action:hover { background: ${UI.primary}; color: ${UI.primaryFg}; border-color: ${UI.primary}; }
        .action:focus-visible { outline: 2px solid ${UI.ring}; outline-offset: 2px; }
        .spin { animation: spin .8s linear infinite; }
        @keyframes spin { to { transform: rotate(360deg); } }
        @media (prefers-reduced-motion: reduce) {
          .spin { animation: none !important; }
        }
      </style>
      ${LOOK.dialMarkup()}
      <div class="bubble" role="status" aria-live="polite" hidden><div class="text"></div><div class="hint"></div><div class="actions" hidden></div></div>`;
    dial = shadow.querySelector(".dial");
    button = shadow.querySelector(".mic");
    segments = [...shadow.querySelectorAll(".seg")];
    bubble = shadow.querySelector(".bubble");
    bubbleText = shadow.querySelector(".text");
    bubbleHint = shadow.querySelector(".hint");
    bubbleActions = shadow.querySelector(".actions");
    // Keep focus (and the caret) in the field while a bubble button is pressed.
    bubbleActions.addEventListener("pointerdown", event => event.preventDefault());
    bubbleActions.addEventListener("mousedown", event => event.preventDefault());
    // Keep focus (and the caret) in the field while the dial is pressed.
    dial.addEventListener("pointerdown", event => event.preventDefault());
    dial.addEventListener("mousedown", event => event.preventDefault());
    button.addEventListener("click", onButtonClick);
    for (const segment of segments) {
      segment.addEventListener("click", event => {
        event.preventDefault();
        const lang = segment.dataset.lang;
        if (lang && state === "idle") pickLanguage(lang);
      });
    }
    (document.documentElement || document.body).appendChild(host);
    renderButton();
    renderDial();
  }

  // Labels for the ring: first extra language on top, second at the bottom.
  function renderDial() {
    if (!dial) return;
    const extras = settings.extraLanguages;
    const all = [mainLanguage(), ...extras];
    LOOK.applyLook(dial, settings.look);
    dial.dataset.extras = String(extras.length);
    segments.forEach((segment, index) => {
      const id = extras[index];
      segment.disabled = !id;
      LOOK.setPart(segment, id, all);
      if (id) {
        segment.dataset.lang = id;
        segment.title = `Dictate in ${languageName(id)}`;
        segment.setAttribute("aria-label", segment.title);
      } else {
        delete segment.dataset.lang;
        segment.removeAttribute("title");
        segment.removeAttribute("aria-label");
      }
    });
    renderButton();
  }

  function renderButton() {
    if (!button) return;
    dial.dataset.state = state;
    const labels = {
      idle: `Dictate in ${languageName(mainLanguage())} (beta)`,
      listening: "Stop and insert",
      processing: "Polishing your text…"
    };
    button.title = labels[state];
    button.setAttribute("aria-label", labels[state]);
    const main = mainLanguage();
    button.textContent = "";
    if (state === "idle" && settings.extraLanguages.length) {
      LOOK.setPart(button, main, [main, ...settings.extraLanguages]);
      return;
    }
    LOOK.setPart(button, "", []);
    button.innerHTML = state === "listening" ? ICON.stop : state === "processing" ? ICON.spinner : ICON.mic;
  }

  // actions: [{ label, onClick(button) }], small buttons under the text.
  function showBubble(content, { tone = "", hint = "", autoHideMs = 0, actions = [] } = {}) {
    ensureUI();
    clearTimeout(bubbleTimer);
    bubbleText.textContent = "";
    if (typeof content === "string") bubbleText.textContent = content;
    else bubbleText.append(...content);
    if (tone) bubbleText.dataset.tone = tone; else delete bubbleText.dataset.tone;
    bubbleHint.textContent = hint;
    bubbleHint.hidden = !hint;
    bubbleActions.textContent = "";
    for (const action of actions) {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "action";
      item.tabIndex = -1;
      item.textContent = action.label;
      item.addEventListener("click", event => {
        event.preventDefault();
        action.onClick(item);
      });
      bubbleActions.appendChild(item);
    }
    bubbleActions.hidden = !actions.length;
    bubble.hidden = false;
    positionUI();
    if (autoHideMs) bubbleTimer = setTimeout(() => {
      hideBubble();
      if (state === "idle" && field && !fieldHasFocus(field)) detach();
    }, autoHideMs);
  }

  function fieldHasFocus(el) {
    const active = deepActiveElement();
    return active === el || el.contains(active);
  }

  function hideBubble() {
    clearTimeout(bubbleTimer);
    if (bubble) bubble.hidden = true;
  }

  function schedulePosition() {
    if (positionFrame) return;
    positionFrame = requestAnimationFrame(() => {
      positionFrame = 0;
      positionUI();
    });
  }

  // ─── Placement ─────────────────────────────────────────────────────────────

  // Things on the page the dial must not sit on top of.
  const INTERACTIVE = 'button, a[href], input, select, textarea, summary, label, [contenteditable=""], [contenteditable="true"], ' +
    '[role="button"], [role="link"], [role="menuitem"], [role="tab"], [role="checkbox"], [role="switch"], [role="combobox"], [role="option"], ' +
    '[tabindex]:not([tabindex="-1"])';

  // The page element under a point, looking through open shadow roots and
  // ignoring our own UI.
  function pageElementAt(x, y) {
    let el = document.elementsFromPoint(x, y).find(node => node !== host);
    for (let depth = 0; el?.shadowRoot && depth < 8; depth++) {
      const inner = el.shadowRoot.elementsFromPoint?.(x, y).find(node => node !== el && node !== host);
      if (!inner || inner === el) break;
      el = inner;
    }
    return el || null;
  }

  // 0 when the spot is free. Covering a button or link costs much more than
  // covering the field's own text.
  function overlapScore(target, left, top, size) {
    const c = size / 2, r = size / 2 - 3;
    const points = [[c, c], [c, c - r], [c, c + r], [c - r, c], [c + r, c]];
    let score = 0;
    for (const [dx, dy] of points) {
      const el = pageElementAt(left + dx, top + dy);
      if (!el) continue;
      if (el === target || target.contains(el)) { score += 0.2; continue; }
      const control = el.closest?.(INTERACTIVE);
      if ((control && !control.contains(target)) || getComputedStyle(el).cursor === "pointer") score += 1;
    }
    return score;
  }

  const clamp = (value, min, max) => Math.max(min, Math.min(value, max));

  // Tries a few spots around the field's right side and takes the first that
  // covers nothing clickable; otherwise the one that covers the least. Always
  // fully inside the window.
  function placeNearField(target, rect, size) {
    const maxLeft = innerWidth - size - GAP, maxTop = innerHeight - size - GAP;
    const spots = [
      [rect.right - size, rect.bottom + GAP],             // under the bottom-right corner
      [rect.right + GAP, rect.bottom - size],             // right of the field, bottom
      [rect.right + GAP, rect.top],                       // right of the field, top
      [rect.right - size, rect.top - size - GAP],         // above the top-right corner
      [rect.right - size - GAP, rect.top + GAP],          // inside, top-right
      [rect.right - size - GAP, rect.bottom - size - GAP],// inside, bottom-right
      [rect.left, rect.bottom + GAP]                      // under the bottom-left corner
    ];
    let best = null;
    for (const [wantLeft, wantTop] of spots) {
      const left = clamp(wantLeft, GAP, maxLeft), top = clamp(wantTop, GAP, maxTop);
      // A spot pushed far back into the window is not the spot we meant.
      const moved = Math.abs(left - wantLeft) + Math.abs(top - wantTop) > size / 2 ? 0.5 : 0;
      const score = overlapScore(target, left, top, size) + moved;
      if (!best || score < best.score) best = { left, top, score };
      if (score === 0) break;
    }
    return best;
  }

  function positionUI() {
    const target = session?.field || field;
    if (!host || !target) return;
    if (!target.isConnected) {
      if (state === "idle") detach();
      return;
    }
    const rect = target.getBoundingClientRect();
    const offscreen = rect.width === 0 || rect.bottom < 0 || rect.top > innerHeight || rect.right < 0 || rect.left > innerWidth;
    dial.hidden = offscreen && !anchor;
    dial.style.display = dial.hidden ? "none" : "";
    if (dial.hidden) { bubble.hidden = true; return; }

    const size = dialSize();
    let left, top;
    if (anchor) {
      // Opened by the shortcut: centered on the mouse pointer.
      left = clamp(anchor.x - size / 2, GAP, innerWidth - size - GAP);
      top = clamp(anchor.y - size / 2, GAP, innerHeight - size - GAP);
    } else {
      ({ left, top } = placeNearField(target, rect, size));
    }
    dial.style.top = `${Math.round(top)}px`;
    dial.style.left = `${Math.round(left)}px`;

    if (!bubble.hidden) {
      const bubbleRect = bubble.getBoundingClientRect();
      const right = left + size;
      let bubbleTop = top + size + 6;
      if (bubbleTop + bubbleRect.height > innerHeight - GAP) bubbleTop = Math.max(GAP, top - bubbleRect.height - 6);
      const bubbleLeft = clamp(right - bubbleRect.width, GAP, innerWidth - bubbleRect.width - GAP);
      bubble.style.top = `${Math.round(bubbleTop)}px`;
      bubble.style.left = `${Math.round(Math.max(GAP, bubbleLeft))}px`;
    }
  }

  // ─── Shortcut language picker ──────────────────────────────────────────────

  // With extra languages, the shortcut opens the dial at the mouse pointer so
  // the language can be picked there: click, or Enter / ↑ / ↓.
  function openPicker() {
    ensureUI();
    picking = true;
    anchor = pointer && pointer.x >= 0 && pointer.y >= 0 && pointer.x <= innerWidth && pointer.y <= innerHeight ? { ...pointer } : null;
    dial.dataset.picking = "";
    const all = [mainLanguage(), ...settings.extraLanguages];
    const keys = [`Enter ${LOOK.shortLabel(all[0], all)}`, `↑ ${LOOK.shortLabel(all[1], all)}`];
    if (all[2]) keys.push(`↓ ${LOOK.shortLabel(all[2], all)}`);
    showBubble("Pick a language to dictate in.", { hint: `${keys.join(" · ")} · Esc to cancel` });
  }

  function closePicker({ keepAnchor = false } = {}) {
    if (!picking) return;
    picking = false;
    if (!keepAnchor) anchor = null;
    if (dial) delete dial.dataset.picking;
    hideBubble();
    positionUI();
  }

  function pickLanguage(lang) {
    closePicker({ keepAnchor: true });
    startListening(lang);
  }

  function attach(el) {
    clearTimeout(hideTimer);
    if (field !== el) {
      closePicker();
      if (field) resizeObserver?.unobserve(field);
      field = el;
      resizeObserver?.observe(el);
    }
    ensureUI();
    host.style.display = "";
    positionUI();
  }

  function detach() {
    clearTimeout(hideTimer);
    if (field) resizeObserver?.unobserve(field);
    field = null;
    if (state === "idle" && host) {
      picking = false;
      anchor = null;
      if (dial) delete dial.dataset.picking;
      hideBubble();
      host.style.display = "none";
    }
  }

  // ─── Focus tracking ────────────────────────────────────────────────────────

  document.addEventListener("focusin", event => {
    if (!settings.enabled) return;
    const target = event.composedPath?.()[0] || event.target;
    if (host && (host.contains(target) || target.getRootNode?.() === shadow)) return;
    const el = isTextControl(target) ? target : editingHost(target);
    if (el && isVoiceField(el)) attach(el);
    else if (state === "idle") detach();
  }, true);

  document.addEventListener("focusout", () => {
    if (!field) return;
    clearTimeout(hideTimer);
    // Wait for the next focus to land; keep the button while a dictation runs.
    hideTimer = setTimeout(() => {
      if (state !== "idle" || (bubble && !bubble.hidden)) return;
      if (!field || !fieldHasFocus(field)) detach();
    }, 150);
  }, true);

  addEventListener("scroll", schedulePosition, { capture: true, passive: true });
  addEventListener("resize", schedulePosition, { passive: true });
  // Pages often show their own send button once there is text; move out of its way.
  document.addEventListener("input", () => { if (field) schedulePosition(); }, true);

  addEventListener("pointermove", event => { pointer = { x: event.clientX, y: event.clientY }; }, { capture: true, passive: true });
  addEventListener("pointerdown", event => {
    pointer = { x: event.clientX, y: event.clientY };
    if (picking && !event.composedPath().includes(host)) closePicker();
  }, { capture: true, passive: true });

  document.addEventListener("keydown", event => {
    if (picking) {
      const extras = settings.extraLanguages;
      const lang = event.key === "Enter" ? mainLanguage() : event.key === "ArrowUp" ? extras[0] : event.key === "ArrowDown" ? extras[1] : null;
      if (lang || event.key === "Escape") {
        event.preventDefault();
        event.stopPropagation();
        if (lang) pickLanguage(lang); else closePicker();
      } else if (!["Shift", "Control", "Alt", "Meta"].includes(event.key)) {
        closePicker();  // typing on: the picker is not wanted
      }
      return;
    }
    if (event.key === "Escape" && state !== "idle") {
      event.preventDefault();
      event.stopPropagation();
      cancelSession();
      showBubble("Voice input cancelled.", { autoHideMs: 1800 });
    }
  }, true);

  // ─── Dictation ─────────────────────────────────────────────────────────────

  // The keyboard shortcut (background.js → handleCommand) starts dictation in
  // whatever field has focus, even where the button doesn't appear or the
  // beta switch is off. Pressing it again finishes.
  chrome.runtime.onMessage.addListener((request, sender, sendResponse) => {
    if (request.action !== "voiceShortcut") return;
    if (state === "listening") {
      stopListening();
    } else if (picking) {
      pickLanguage(mainLanguage());  // pressed twice: the main language
    } else if (state === "idle") {
      const active = deepActiveElement();
      const target = isTextControl(active) ? active : editingHost(active);
      if (!target || (host && host.contains(target))) {
        sendResponse({ ok: false, error: "Click into a text field first, then press the shortcut." });
        return;
      }
      attach(target);
      if (settings.extraLanguages.length) openPicker();
      else startListening();
    }
    sendResponse({ ok: true });
  });

  function onButtonClick(event) {
    event.preventDefault();
    if (state === "idle") pickLanguage(mainLanguage());
    else if (state === "listening") stopListening();
  }

  // Finish the dictation. Works between retries too, and does not wait for a
  // browser that never ends a stuck run.
  function stopListening() {
    const current = session;
    if (!current || state !== "listening") return;
    const run = recognition;
    if (!run) { finishListening(current); return; }
    try { run.stop(); } catch {}
    setTimeout(() => {
      if (session !== current || state !== "listening" || recognition !== run) return;
      recognition = null;
      try { run.abort(); } catch {}
      finishListening(current);
    }, 1500);
  }

  // Where to type the result, captured when dictation starts.
  function captureSnapshot(el) {
    if (isTextControl(el)) {
      return { kind: "control", value: el.value, start: el.selectionStart ?? el.value.length, end: el.selectionEnd ?? el.value.length };
    }
    const selection = selectionFor(el);
    const range = selection?.rangeCount ? selection.getRangeAt(0) : null;
    return { kind: "editable", range: range && el.contains(range.commonAncestorContainer) ? range.cloneRange() : null };
  }

  function selectionFor(el) {
    const root = el.getRootNode?.();
    return root && root.getSelection ? root.getSelection() : getSelection();
  }

  function startListening(language = mainLanguage()) {
    if (!field || !extensionAlive()) {
      anchor = null;
      showBubble("Fix Errors AI was updated. Reload the page to use voice input.", { tone: "error", autoHideMs: 4000 });
      return;
    }
    session = { field, language, snapshot: captureSnapshot(field), finalText: "", interimText: "", error: "", cancelled: false, requestId: "", retried: false };
    const current = session;
    try {
      startRecognizer(current);
    } catch (error) {
      session = null;
      recognition = null;
      anchor = null;
      showBubble(`Could not start voice input: ${error.message}`, { tone: "error", autoHideMs: 4000 });
      return;
    }
    state = "listening";
    renderButton();
    showBubble(listeningMessage(current), { hint: listeningHint() });
  }

  // One recognizer run for the session. Throws when the browser refuses to start.
  function startRecognizer(current) {
    const language = current.language;
    recognition = new Recognition();
    recognition.lang = language;
    recognition.continuous = true;
    recognition.interimResults = true;
    recognition.maxAlternatives = 1;
    // Newer Chrome can recognize some languages on the device.
    // Ask for the regular cloud service, which every language uses.
    if ("processLocally" in recognition) recognition.processLocally = false;

    recognition.onresult = event => {
      if (session !== current) return;
      current.heard.results++;
      let interim = "";
      for (let i = event.resultIndex; i < event.results.length; i++) {
        const result = event.results[i];
        if (result.isFinal) current.finalText += result[0].transcript;
        else interim += result[0].transcript;
      }
      current.interimText = interim;
      restartSilenceTimer(current);
      renderTranscript(current);
    };
    // What the recognizer got this far, to explain an empty result.
    current.heard = { audio: false, sound: false, speech: false, results: 0, errorCode: "" };
    const trace = (name, extra) => console.debug(`Fix Errors AI voice [${language}]: ${name}`, extra ?? "");
    recognition.onstart = () => trace("start");
    recognition.onaudiostart = () => { current.heard.audio = true; trace("audio start"); };
    recognition.onsoundstart = () => { current.heard.sound = true; trace("sound start"); };
    recognition.onspeechstart = () => { current.heard.speech = true; trace("speech start"); };
    recognition.onnomatch = () => trace("no match");
    recognition.onerror = event => {
      trace("error", event.error);
      if (session !== current) return;
      current.heard.errorCode = event.error;
      current.error = recognitionErrorMessage(event.error);
    };
    const run = recognition;
    recognition.onend = () => {
      trace("end", current.heard);
      if (session !== current || state !== "listening" || recognition !== run) return;
      recognition = null;
      // The browser dropped the run before the mic even opened, and not
      // because we asked: try once more before giving up.
      if (current.heard.errorCode === "aborted" && !current.heard.audio && !current.retried) {
        current.retried = true;
        current.error = "";
        trace("retrying");
        setTimeout(() => {
          if (session !== current || state !== "listening") return;
          try { startRecognizer(current); } catch { finishListening(current); }
        }, 300);
        return;
      }
      finishListening(current);
    };
    recognition.start();
    // A run that never opens the microphone would leave the button stuck.
    setTimeout(() => {
      if (session !== current || state !== "listening" || recognition !== run || current.heard.audio) return;
      trace("no audio after 6 s");
      current.heard.errorCode ||= "timeout";
      recognition = null;
      try { run.abort(); } catch {}
      finishListening(current);
    }, 6000);
  }

  // Words keep arriving while the user speaks, so no new ones for the chosen
  // time means they went quiet. Waits for the first words; if none come, the
  // browser ends the run itself.
  function restartSilenceTimer(current) {
    const heard = (current.finalText + current.interimText).replace(/\s+/g, " ").trim().toLowerCase();
    // The same words again, now marked final, are not new speech.
    if (!heard || heard === current.heardText) return;
    current.heardText = heard;
    clearTimeout(current.silenceTimer);
    if (!settings.silenceMs) return;
    current.silenceTimer = setTimeout(() => {
      if (session === current && state === "listening") stopListening();
    }, settings.silenceMs);
  }

  function listeningHint() {
    return `${settings.silenceMs ? `Stops after ${settings.silenceMs / 1000} s of silence · ` : ""}Click the mic to finish · Esc to cancel`;
  }

  function renderTranscript(current) {
    const finalNode = document.createTextNode(current.finalText);
    const interimNode = document.createElement("span");
    interimNode.className = "interim";
    interimNode.textContent = current.interimText;
    const hasText = (current.finalText + current.interimText).trim();
    showBubble(hasText ? [finalNode, interimNode] : listeningMessage(current), { hint: listeningHint() });
  }

  function listeningMessage(current) {
    return `Listening in ${languageName(current.language)}… start speaking.`;
  }

  function recognitionErrorMessage(code) {
    switch (code) {
      case "not-allowed":
      case "service-not-allowed":
        return "Microphone access is blocked for this site. Allow it from the icon in the address bar, then try again.";
      case "audio-capture": return "No microphone was found. Check that one is connected.";
      case "network": return "Speech recognition needs an internet connection, and some browsers (for example Brave) don't provide it.";
      case "language-not-supported": return "This language isn't supported by speech recognition. Pick another one in the extension settings.";
      case "no-speech": return "";
      case "aborted": return "";
      default: return `Voice input stopped (${code}).`;
    }
  }

  // Says which step failed, so a silent mic, the wrong input device and a
  // language mismatch don't all look the same.
  function emptyResultReason(current) {
    const heard = current.heard || {};
    const lang = languageName(current.language);
    const code = heard.errorCode ? ` [${heard.errorCode}]` : "";
    if (!heard.audio && heard.errorCode === "aborted") return `The browser stopped ${lang} recognition before the microphone opened [aborted]. This comes from the browser, not the page: check whether ${lang} works on google.com/chrome/demos/speech.html.`;
    if (!heard.audio) return `The microphone never started (${heard.errorCode || "no audio"}). Another app may be using it, or the browser picked the wrong one. Check the mic in the address bar.`;
    if (!heard.sound) return "The microphone is on but sends silence" + code + ". Check that it isn't muted and that the browser uses the right input device (chrome://settings/content/microphone).";
    if (!heard.speech) return `Sound came in, but no speech was recognized in ${lang}${code}.`;
    return `Speech was heard but nothing was recognized in ${lang}${code}. Are you speaking ${lang}? Pick another language on the ring if not.`;
  }

  // What newer Chrome says about recognizing this language, in the cloud and
  // on the device. Empty when the browser can't tell.
  async function recognitionSupport(language) {
    if (typeof Recognition.available !== "function") return "";
    const ask = processLocally => Promise.race([
      Promise.resolve().then(() => Recognition.available({ langs: [language], processLocally })).catch(() => "error"),
      new Promise(resolve => setTimeout(() => resolve("no answer"), 1500))
    ]);
    const [cloud, local] = await Promise.all([ask(false), ask(true)]);
    console.debug(`Fix Errors AI voice [${language}]: available`, { cloud, onDevice: local });
    return `(Browser support for ${language}: cloud ${cloud}, on-device ${local}.)`;
  }

  async function finishListening(current) {
    const raw = (current.finalText || current.interimText).replace(/\s+/g, " ").trim();
    if (!raw) {
      endSession();
      let reason = current.error || emptyResultReason(current);
      if (!current.heard?.audio) {
        const support = await recognitionSupport(current.language);
        if (support) reason += ` ${support}`;
      }
      showBubble(reason, { tone: "error", autoHideMs: 9000 });
      return;
    }

    let text = raw;
    let notice = "";
    if (settings.cleanup && extensionAlive()) {
      state = "processing";
      renderButton();
      current.requestId = crypto.randomUUID();
      // The transcript is ready long before the AI is; let the user take it as is.
      let skip;
      const skipped = new Promise(resolve => { skip = resolve; });
      showBubble(raw, {
        hint: "Polishing grammar and structure…",
        actions: [
          { label: "Copy", onClick: copyButton => { copyToClipboard(raw); copyButton.textContent = "Copied"; } },
          { label: "Skip polish", onClick: () => {
            if (current.cancelled || session !== current) return;
            if (extensionAlive()) chrome.runtime.sendMessage({ action: "voiceCancel", requestId: current.requestId }).catch(() => {});
            skip({ skipped: true });
          } }
        ]
      });
      const startedAt = Date.now();
      const response = await Promise.race([
        chrome.runtime.sendMessage({ action: "voiceCleanup", requestId: current.requestId, text: raw })
          .catch(error => ({ ok: false, error: error.message })),
        skipped
      ]);
      if (current.cancelled) return;
      if (response?.skipped) {
        // Inserted as heard, on purpose: no notice.
      } else if (response?.ok && response.text?.trim()) {
        text = response.text.trim();
        current.log = { tokens: response.tokens || null, responseTimeMs: Date.now() - startedAt };
      } else {
        notice = `AI cleanup failed, so the text was inserted as heard. ${response?.error || ""}`.trim();
      }
    }

    const inserted = insertText(current.field, current.snapshot, text);
    endSession();
    if (current.log && extensionAlive()) {
      chrome.runtime.sendMessage({ action: "voiceLog", original: raw, fixed: text, applied: inserted, ...current.log }).catch(() => {});
    }
    if (!inserted) {
      copyToClipboard(text);
      showBubble("This field didn't accept the text, so it was copied to your clipboard. Paste it with Ctrl+V.", { tone: "error", autoHideMs: 6000 });
    } else if (notice) {
      showBubble(notice, { tone: "error", autoHideMs: 6000 });
    } else {
      showBubble("Inserted.", { tone: "success", autoHideMs: 1200 });
    }
  }

  function endSession() {
    state = "idle";
    anchor = null;
    session = null;
    recognition = null;
    renderButton();
    positionUI();
  }

  function cancelSession() {
    if (!session) return;
    session.cancelled = true;
    if (session.requestId && extensionAlive()) chrome.runtime.sendMessage({ action: "voiceCancel", requestId: session.requestId }).catch(() => {});
    const active = recognition;
    session = null;
    recognition = null;
    try { active?.abort(); } catch {}
    state = "idle";
    anchor = null;
    renderButton();
    hideBubble();
    positionUI();
  }

  // ─── Typing the result into the field ──────────────────────────────────────

  // Add a space when the text lands right after a word.
  function withLeadingSpace(before, text) {
    return before && !/\s$/.test(before) && !/^[\s.,!?;:)]/.test(text) ? ` ${text}` : text;
  }

  function insertText(el, snapshot, text) {
    if (!el?.isConnected) return false;
    try {
      return snapshot.kind === "control" ? insertIntoControl(el, snapshot, text) : insertIntoEditable(el, snapshot, text);
    } catch (error) {
      console.warn("Fix Errors AI: voice input could not type into the field.", error);
      return false;
    }
  }

  function insertIntoControl(el, snapshot, text) {
    let start, end;
    if (deepActiveElement() === el) {
      start = el.selectionStart; end = el.selectionEnd;
    } else if (el.value === snapshot.value) {
      start = snapshot.start; end = snapshot.end;
    } else {
      start = end = el.value.length;
    }
    const insert = withLeadingSpace(el.value.slice(0, start), text);
    const expected = el.value.slice(0, start) + insert + el.value.slice(end);
    el.focus();
    el.setSelectionRange(start, end);
    // execCommand keeps the browser's undo history and fires the page's input events.
    if (!document.execCommand("insertText", false, insert) || el.value !== expected) {
      const setter = Object.getOwnPropertyDescriptor(el.tagName === "TEXTAREA" ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype, "value").set;
      setter.call(el, expected);
      el.dispatchEvent(new Event("input", { bubbles: true, composed: true }));
      el.dispatchEvent(new Event("change", { bubbles: true }));
      el.setSelectionRange(start + insert.length, start + insert.length);
    }
    return el.value === expected;
  }

  function insertIntoEditable(el, snapshot, text) {
    const selection = selectionFor(el);
    const current = selection?.rangeCount ? selection.getRangeAt(0) : null;
    let range = current && el.contains(current.commonAncestorContainer) ? current.cloneRange() : null;
    if (!range && snapshot.range && el.contains(snapshot.range.commonAncestorContainer)) range = snapshot.range;
    if (!range) {
      range = document.createRange();
      range.selectNodeContents(el);
      range.collapse(false);
    }
    const before = document.createRange();
    before.selectNodeContents(el);
    before.setEnd(range.startContainer, range.startOffset);
    const insert = withLeadingSpace(before.toString(), text);
    const previous = el.textContent;
    el.focus();
    selection.removeAllRanges();
    selection.addRange(range);
    if (!document.execCommand("insertText", false, insert)) return false;
    return el.textContent !== previous;
  }

  function copyToClipboard(text) {
    navigator.clipboard?.writeText(text).catch(() => {});
  }
})();
