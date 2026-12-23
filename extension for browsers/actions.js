// The user's own action list and words to keep. Pure functions over what is in
// chrome.storage.local, shared by the service worker and the popup.
//   actions        [{ id, label, prompt }] in menu order; missing until first changed
//   customPrompts  edited prompts by id. Before 2.3 for every action, now only for PROMPT_ONLY_ACTIONS
//   keepWords      names and terms the AI must not change, one per line

const ACTION_STORAGE_KEYS = ["actions", "customPrompts", "keepWords"];

// Not in the menus: they have their own shortcuts, but their prompts can be edited.
const PROMPT_ONLY_ACTIONS = ["replyAssist", "voiceCleanup"];

// Actions that never send an editable instruction, with the note shown instead.
const NO_PROMPT_ACTIONS = {
  translit: "Works offline: swaps characters typed in the wrong keyboard layout. No AI prompt involved.",
  aiPrompt: "Your selected text is sent to the AI as the prompt."
};

const KEEP_WORDS_LIMIT = 200;

function defaultActions(customPrompts = {}) {
  return Object.keys(ACTION_LABELS)
    .filter(id => !PROMPT_ONLY_ACTIONS.includes(id))
    .map(id => ({ id, label: ACTION_LABELS[id], prompt: id in NO_PROMPT_ACTIONS ? "" : customPrompts?.[id] || DEFAULT_PROMPTS[id] }));
}

function isBuiltInAction(id) {
  return Object.hasOwn(ACTION_LABELS, id);
}

function isEditedAction(action) {
  if (!isBuiltInAction(action.id)) return false;
  return action.label.trim() !== ACTION_LABELS[action.id] || action.prompt.trim() !== (DEFAULT_PROMPTS[action.id] || "").trim();
}

// The list as the menus show it: the user's own, or the defaults.
function actionList(stored) {
  if (!Array.isArray(stored?.actions)) return defaultActions(stored?.customPrompts);
  const seen = new Set();
  return stored.actions
    .filter(action => action && typeof action.id === "string" && action.id && !seen.has(action.id) && seen.add(action.id))
    .map(({ id, label, prompt }) => ({ id, label: String(label ?? ""), prompt: String(prompt ?? "") }));
}

// A deleted default action still works where something refers to it, like the fix shortcut.
function findAction(stored, id) {
  const own = actionList(stored).find(action => action.id === id);
  if (own) return own;
  if (!isBuiltInAction(id)) return null;
  return { id, label: ACTION_LABELS[id], prompt: stored?.customPrompts?.[id] || DEFAULT_PROMPTS[id] || "" };
}

function actionLabel(stored, id) {
  if (!id) return ACTION_LABELS.fixGrammar;
  const action = findAction(stored, id);
  return action ? action.label.trim() || "Untitled action" : "Deleted action";
}

function promptFor(stored, id) {
  return findAction(stored, id)?.prompt.trim() || DEFAULT_PROMPTS[id] || DEFAULT_PROMPTS.fixGrammar;
}

function translatePrompt(language) {
  return `Translate the following text to ${language}. Ensure correct grammar and natural-sounding ${language}. Only return the translated text without quotes or explanations.`;
}

// One per line or separated by commas. The same rules and wording as the Windows and Android apps.
function parseKeepWords(text) {
  const words = String(text || "").split(/[\r\n,]/).map(word => word.trim()).filter(Boolean);
  return [...new Set(words)].slice(0, KEEP_WORDS_LIMIT);
}

function keepWordsInstruction(text) {
  const words = parseKeepWords(text);
  return words.length ? `Spell these names and terms exactly as written here, and never correct, translate or replace them: ${words.join(", ")}.` : "";
}

function buildPrompt(stored, action, text, context = "") {
  if (action === "aiPrompt") return text;
  const keep = keepWordsInstruction(stored?.keepWords);
  const template = promptFor(stored, action) + (keep ? `\n\n${keep}` : "");
  if (action === "replyAssist") {
    const contextPart = context ? `\n\nContext (surrounding conversation):\n"${context}"` : "";
    return `${template}${contextPart}\n\nText to refine:\n"${text}"`;
  }
  return `${template}\n\nText: "${text}"`;
}

// Neighbours that share a "Group → " prefix, like "Translate → Polish", go into one submenu.
// Returns [{ id, title }] and [{ title, children: [{ id, title }] }] in order.
function actionMenu(actions) {
  const split = action => {
    const label = action.label.trim() || "Untitled action";
    const at = label.indexOf("→");
    const group = at > 0 ? label.slice(0, at).trim() : "";
    const name = at > 0 ? label.slice(at + 1).trim() : "";
    return group && name ? { id: action.id, label, group, name } : { id: action.id, label, group: "" };
  };
  const items = actions.map(split);
  const menu = [];
  for (let i = 0; i < items.length;) {
    let end = i + 1;
    while (items[i].group && end < items.length && items[end].group === items[i].group) end += 1;
    if (end - i > 1) menu.push({ title: items[i].group, children: items.slice(i, end).map(item => ({ id: item.id, title: item.name })) });
    else menu.push({ id: items[i].id, title: items[i].label });
    i = end;
  }
  return menu;
}
