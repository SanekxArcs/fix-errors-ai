// How the voice input dial looks: sizes, label styles and flags. Shared by
// voice.js (the dial on the page) and the popup (the preview in Settings), so
// both always draw the same thing.
(() => {
  if (globalThis.LBX_VOICE_LOOK) return;

  // Colors and font, the same as content.js and popup.css.
  const UI = {
    bg: "#181f2a", fg: "#e8ebf3", mutedFg: "#97a1af", border: "#303b4a",
    primary: "#b3c8ff", primaryFg: "#172136", recording: "#ef8f8f", recordingFg: "#2a1313",
    success: "#76cb9a", ring: "#7e9dec",
    font: 'ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif',
    shadow: "0 12px 28px -6px rgba(0,0,0,.45), 0 4px 10px -4px rgba(0,0,0,.35)"
  };

  const MIC_ICON = '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 2a3 3 0 0 0-3 3v7a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3Z"/><path d="M19 10v2a7 7 0 0 1-14 0v-2"/><line x1="12" x2="12" y1="19" y2="22"/></svg>';

  // Languages that dictation offers. English is left out on purpose: Chrome
  // stopped English recognition right away on our machines (error "aborted").
  const LANGUAGES = [
    { id: "uk-UA", label: "Ukrainian" },
    { id: "pl-PL", label: "Polish" },
    { id: "cs-CZ", label: "Czech" },
    { id: "sk-SK", label: "Slovak" },
    { id: "de-DE", label: "German" }
  ];
  const isSupported = id => LANGUAGES.some(language => language.id === id);

  // The saved main language, or the first offered one the browser is set to,
  // or Ukrainian.
  function mainLanguage(saved, browserLanguages = []) {
    if (isSupported(saved)) return saved;
    for (const preferred of browserLanguages) {
      const base = String(preferred).split("-")[0].toLowerCase();
      const match = LANGUAGES.find(language => language.id.split("-")[0] === base);
      if (match) return match.id;
    }
    return LANGUAGES[0].id;
  }

  // dial: the ring with extra languages; center: the main-language button in
  // its middle; plain: the mic alone (no extra languages, or while dictating).
  const SIZES = {
    small: { dial: 46, center: 24, plain: 28 },
    medium: { dial: 60, center: 28, plain: 30 },
    large: { dial: 74, center: 34, plain: 36 }
  };
  const TEXT_SIZES = { small: 9, medium: 11, large: 13 };
  // text: language codes; tint: codes on a faded flag; flag-text: codes on a
  // full flag; flag: flags only (the name is in the tooltip).
  const STYLES = ["text", "tint", "flag-text", "flag"];
  const DEFAULTS = { size: "medium", style: "text", text: "medium" };
  const STORAGE_KEYS = { size: "voiceDialSize", style: "voiceDialStyle", text: "voiceDialText" };

  function normalize(values = {}) {
    const size = values[STORAGE_KEYS.size], style = values[STORAGE_KEYS.style], text = values[STORAGE_KEYS.text];
    return {
      size: size in SIZES ? size : DEFAULTS.size,
      style: STYLES.includes(style) ? style : DEFAULTS.style,
      text: text in TEXT_SIZES ? text : DEFAULTS.text
    };
  }

  // Pixel sizes for a look. Text is capped so it always fits the ring.
  function metrics(look) {
    const size = SIZES[look.size] || SIZES.medium;
    const ring = (size.dial - size.center) / 2;
    const wanted = TEXT_SIZES[look.text] || TEXT_SIZES.medium;
    return { ...size, segmentFont: Math.min(wanted, ring - 3), centerFont: Math.min(wanted, Math.round(size.center * 0.42)) };
  }

  // ─── Flags ─────────────────────────────────────────────────────────────────
  // Drawn as small SVGs: Windows doesn't show flag emoji.

  const FLAG_SVGS = {
    UA: "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 3 2'><rect width='3' height='1' fill='#0057b7'/><rect y='1' width='3' height='1' fill='#ffd700'/></svg>",
    PL: "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 8 5'><rect width='8' height='2.5' fill='#fff'/><rect y='2.5' width='8' height='2.5' fill='#dc143c'/></svg>",
    DE: "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 5 3'><rect width='5' height='1' fill='#000'/><rect y='1' width='5' height='1' fill='#d00'/><rect y='2' width='5' height='1' fill='#ffce00'/></svg>",
    CZ: "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 6 4'><rect width='6' height='2' fill='#fff'/><rect y='2' width='6' height='2' fill='#d7141a'/><path d='M0 0L3 2L0 4z' fill='#11457e'/></svg>",
    SK: "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 6'><rect width='9' height='2' fill='#fff'/><rect y='2' width='9' height='2' fill='#0b4ea2'/><rect y='4' width='9' height='2' fill='#ee1c25'/>" +
        "<path d='M1.6 1.2h2.6v2.2c0 1-.6 1.6-1.3 2-.7-.4-1.3-1-1.3-2z' fill='#ee1c25' stroke='#fff' stroke-width='.15'/>" +
        "<path d='M2.75 1.6h.4v2.6h-.4zM2.3 2.2h1.3v.3H2.3zM2.45 2.8h1v.3h-1z' fill='#fff'/>" +
        "<path d='M1.8 4.2c.3-.4.6-.4.85-.1.25-.3.55-.3.8 0 .25-.3.55-.3.85.1-.3.5-.8.85-1.25 1.1-.45-.25-.95-.6-1.25-1.1z' fill='#0b4ea2'/></svg>"
  };
  // A language without a region gets its usual country.
  const BASE_COUNTRY = { uk: "UA", pl: "PL", de: "DE", cs: "CZ", sk: "SK" };

  // CSS url() for the language's flag, or "" when we don't draw one.
  function flagUrl(id) {
    const [base = "", region = ""] = String(id || "").split("-");
    const svg = FLAG_SVGS[region.toUpperCase()] || FLAG_SVGS[BASE_COUNTRY[base.toLowerCase()]];
    return svg ? `url("data:image/svg+xml,${encodeURIComponent(svg)}")` : "";
  }

  // ─── Labels ────────────────────────────────────────────────────────────────

  // "PL", "UA", or the region when two chosen languages share a base.
  function shortLabel(id, all) {
    const [base, region] = id.split("-");
    if (region && all.filter(other => other.split("-")[0] === base).length > 1) return region.toUpperCase();
    // "uk" reads as the United Kingdom; people know Ukrainian as UA.
    return base === "uk" ? "UA" : base.toUpperCase();
  }

  // ─── Styles ────────────────────────────────────────────────────────────────

  // Rules for .dial and its parts. Sizes come from CSS variables that
  // applyLook() sets, so a look change needs no new stylesheet.
  function css(UI) {
    return `
      .dial {
        position: fixed; width: var(--plain); height: var(--plain); pointer-events: none;
        --flag-shade: rgba(10, 14, 20, .72);
      }
      .dial[data-extras="1"], .dial[data-extras="2"] { width: var(--dial); height: var(--dial); }
      .ring {
        position: absolute; inset: 0; display: none; flex-direction: column; overflow: hidden;
        border-radius: 999px; border: 1px solid ${UI.border}; background: ${UI.bg};
        box-shadow: 0 4px 10px -4px rgba(0,0,0,.35); pointer-events: auto; opacity: .94;
      }
      .dial[data-extras="1"][data-state="idle"] .ring,
      .dial[data-extras="2"][data-state="idle"] .ring { display: flex; }
      .seg {
        position: relative; flex: 1 1 50%; width: 100%; margin: 0; padding: 0; border: 0; border-radius: 0;
        display: flex; justify-content: center; background: transparent; color: ${UI.mutedFg};
        font: 700 var(--seg-font)/1 ${UI.font}; letter-spacing: .02em; text-transform: none; cursor: pointer;
        transition: background-color .15s, color .15s;
      }
      .seg.top { align-items: flex-start; padding-top: calc(((var(--dial) - var(--center)) / 2 - var(--seg-font)) / 2); border-bottom: 1px solid ${UI.border}; }
      .seg.bottom { align-items: flex-end; padding-bottom: calc(((var(--dial) - var(--center)) / 2 - var(--seg-font)) / 2); }
      .seg:hover:not(:disabled) { background: ${UI.primary}; color: ${UI.primaryFg}; }
      .seg:disabled { cursor: default; }
      /* One extra language takes the whole ring. */
      .dial[data-extras="1"] .seg.bottom { display: none; }
      .dial[data-extras="1"] .seg.top { flex-basis: 100%; border-bottom: 0; }
      .label { position: relative; z-index: 1; }
      .mic {
        position: absolute; top: 50%; left: 50%; transform: translate(-50%, -50%);
        width: var(--plain); height: var(--plain); padding: 0; margin: 0; overflow: hidden;
        display: inline-flex; align-items: center; justify-content: center; pointer-events: auto;
        border-radius: 999px; border: 1px solid ${UI.border}; background: ${UI.bg}; color: ${UI.fg};
        font: 700 var(--center-font)/1 ${UI.font}; letter-spacing: .02em; text-transform: none;
        box-shadow: 0 4px 10px -4px rgba(0,0,0,.35); cursor: pointer; opacity: .94;
        transition: opacity .15s, background-color .15s, color .15s;
      }
      .dial[data-extras="1"][data-state="idle"] .mic,
      .dial[data-extras="2"][data-state="idle"] .mic { width: var(--center); height: var(--center); box-shadow: none; }
      .mic:hover { opacity: 1; background: ${UI.primary}; color: ${UI.primaryFg}; border-color: ${UI.primary}; }
      .mic:focus-visible { outline: 2px solid ${UI.ring}; outline-offset: 2px; }
      .dial[data-state="listening"] .mic {
        opacity: 1; background: ${UI.recording}; color: ${UI.recordingFg}; border-color: ${UI.recording};
        animation: pulse 1.4s ease-out infinite;
      }
      .dial[data-state="processing"] .mic { opacity: 1; cursor: progress; }
      .dial[data-picking] .ring, .dial[data-picking] .mic { opacity: 1; }

      /* Flags: only on parts that have one (data-flag), only while idle. */
      .dial[data-state="idle"]:not([data-look="text"]) [data-flag]::before {
        content: ""; position: absolute; inset: 0; background: var(--flag) center / cover no-repeat;
      }
      .dial[data-look="tint"][data-state="idle"] [data-flag]::before { opacity: .4; }
      .dial[data-state="idle"]:not([data-look="text"]) [data-flag] .label { color: #fff; text-shadow: 0 1px 2px rgba(0,0,0,.9); }
      .dial[data-look="flag-text"][data-state="idle"] [data-flag] .label {
        text-shadow: none; background: var(--flag-shade); padding: 1px 3px; border-radius: 4px;
      }
      .dial[data-look="flag"][data-state="idle"] [data-flag] .label { display: none; }
      .dial[data-look="flag-text"] .seg.top, .dial[data-look="flag"] .seg.top { border-bottom-color: rgba(0,0,0,.45); }
      /* On a flag, hover brightens instead of repainting. */
      .dial[data-state="idle"]:not([data-look="text"]) [data-flag]:hover:not(:disabled) { background: transparent; }
      .dial[data-state="idle"]:not([data-look="text"]) [data-flag]:hover:not(:disabled)::after {
        content: ""; position: absolute; inset: 0; background: rgba(255,255,255,.28);
      }
      .dial[data-state="idle"]:not([data-look="text"]) [data-flag]:hover:not(:disabled) .label { color: #fff; }

      @keyframes pulse {
        0% { box-shadow: 0 0 0 0 rgba(239,143,143,.55); }
        100% { box-shadow: 0 0 0 10px rgba(239,143,143,0); }
      }
      @media (prefers-reduced-motion: reduce) {
        .mic, .seg { animation: none !important; transition: none !important; }
      }`;
  }

  // Puts the look on a .dial element; markup is the one dialMarkup() makes.
  function applyLook(dial, look) {
    const m = metrics(look);
    dial.dataset.look = look.style;
    dial.style.setProperty("--dial", `${m.dial}px`);
    dial.style.setProperty("--center", `${m.center}px`);
    dial.style.setProperty("--plain", `${m.plain}px`);
    dial.style.setProperty("--seg-font", `${m.segmentFont}px`);
    dial.style.setProperty("--center-font", `${m.centerFont}px`);
  }

  // Sets the flag (if any) and the visible code on one part of the dial.
  function setPart(element, id, all) {
    const label = element.querySelector(".label") || element.appendChild(document.createElement("span"));
    label.className = "label";
    label.textContent = id ? shortLabel(id, all) : "";
    const flag = id ? flagUrl(id) : "";
    if (flag) {
      element.dataset.flag = "";
      element.style.setProperty("--flag", flag);
    } else {
      delete element.dataset.flag;
      element.style.removeProperty("--flag");
    }
  }

  function dialMarkup() {
    return `
      <div class="dial" data-state="idle" data-extras="0">
        <div class="ring">
          <button type="button" class="seg top" tabindex="-1"></button>
          <button type="button" class="seg bottom" tabindex="-1"></button>
        </div>
        <button type="button" class="mic" tabindex="-1"></button>
      </div>`;
  }

  globalThis.LBX_VOICE_LOOK = { LANGUAGES, isSupported, mainLanguage, UI, MIC_ICON, SIZES, TEXT_SIZES, STYLES, DEFAULTS, STORAGE_KEYS, normalize, metrics, flagUrl, shortLabel, css, applyLook, setPart, dialMarkup };
})();
