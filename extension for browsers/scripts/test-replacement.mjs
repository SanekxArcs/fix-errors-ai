import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

const content = await readFile(new URL('../content.js', import.meta.url), 'utf8');
const background = await readFile(new URL('../background.js', import.meta.url), 'utf8');
const context = vm.createContext({ setTimeout, NodeFilter: { SHOW_TEXT: 4 } });
vm.runInContext(`let savedSelectionInfo = null; ${content.slice(content.indexOf('  function removeBuffers'), content.indexOf('  function showInlineReviewPanel'))}`, context);
context.getSelectionFor = () => ({ rangeCount: 0 });
context.document = { execCommand: () => true };
let userTypes;
context.el = { isConnected: true, innerText: 'typo', addEventListener: (type, listener) => { userTypes = listener; }, removeEventListener() {} };

// Editors can report a successful command but reject/revert the change.
await assert.rejects(vm.runInContext('insertTextGuarded(el, "fixed", "typo")', context), /did not keep/);
context.document.execCommand = () => {
  context.el.innerText = 'fixed';
  setTimeout(() => { context.el.innerText = 'typo'; }, 0);
  return true;
};
await assert.rejects(vm.runInContext('insertTextGuarded(el, "fixed", "typo")', context), /did not keep/);
context.document.execCommand = () => { context.el.innerText = 'fixed'; return true; };
assert.equal((await vm.runInContext('insertTextGuarded(el, "fixed", "typo")', context)).typed, false);
// A revert is still noticed when the user types right after it.
context.el.innerText = 'typo';
context.document.execCommand = () => {
  context.el.innerText = 'fixed';
  setTimeout(() => { context.el.innerText = 'typo'; userTypes({ isTrusted: true }); context.el.innerText = 'typox'; }, 0);
  return true;
};
await assert.rejects(vm.runInContext('insertTextGuarded(el, "fixed", "typo")', context), /did not keep/);
await assert.rejects(vm.runInContext('replaceSelectedText("typo", "fixed")', context), /selection is no longer/);
vm.runInContext('savedSelectionInfo = { text: "different request" }', context);
await assert.rejects(vm.runInContext('replaceSelectedText("typo", "fixed")', context), /Another selection/);

// Recover a range after Slack rebuilds unchanged text nodes, including a partial
// selection across two nodes. Refuse changed or ambiguous messages.
const nodes = [{ length: 4 }, { length: 4 }];
context.info = { element: { isConnected: true, textContent: 'say typo' }, value: 'say typo', text: 'typo' };
context.document.createTreeWalker = () => {
  let i = 0;
  return { nextNode: () => nodes[i++] || null };
};
context.document.createRange = () => ({
  setStart(node, offset) { this.start = [node, offset]; },
  setEnd(node, offset) { this.end = [node, offset]; }
});
let range = vm.runInContext('recoverEditableRange(info)', context);
assert.deepEqual(range.start, [nodes[1], 0]);
assert.deepEqual(range.end, [nodes[1], 4]);
context.info.text = 'y ty';
range = vm.runInContext('recoverEditableRange(info)', context);
assert.deepEqual(range.start, [nodes[0], 2]);
assert.deepEqual(range.end, [nodes[1], 2]);
context.info.element.textContent = 'changed';
assert.equal(vm.runInContext('recoverEditableRange(info)', context), null);
context.info = { element: { isConnected: true, textContent: 'typo typo' }, value: 'typo typo', text: 'typo' };
assert.equal(vm.runInContext('recoverEditableRange(info)', context), null);

// Never treat a missing acknowledgement or a lost connection as successful.
vm.runInContext(background.slice(background.indexOf('async function applyGeneratedText'), background.indexOf('// ─────', background.indexOf('async function applyGeneratedText'))), context);
context.chrome = { tabs: { sendMessage: async () => ({ replaced: false, error: 'Slack rejected it' }) } };
assert.equal((await vm.runInContext('applyGeneratedText(1, "typo", "fixed")', context)).replaced, false);
context.chrome.tabs.sendMessage = async () => undefined;
assert.equal((await vm.runInContext('applyGeneratedText(1, "typo", "fixed")', context)).replaced, false);
context.chrome.tabs.sendMessage = async () => { throw new Error('Tab closed'); };
assert.equal((await vm.runInContext('applyGeneratedText(1, "typo", "fixed")', context)).replaced, false);
context.chrome.tabs.sendMessage = async () => ({ replaced: true });
assert.equal((await vm.runInContext('applyGeneratedText(1, "typo", "fixed")', context)).replaced, true);

// Only quotes the model added are removed.
vm.runInContext(background.slice(background.indexOf('function stripSurroundingQuotes'), background.indexOf('function configuredFallback')), context);
for (const [answer, original, expected] of [
  ['"The cat."', 'teh cat', 'The cat.'],
  ["'The cat.'", 'teh cat', 'The cat.'],
  ['"The cat."', ' "teh cat"\n', '"The cat."'],
  ['"Yes" or "No"', 'yes or no', '"Yes" or "No"'],
  ['"', 'x', '"'],
  ['', 'x', '']
]) assert.equal(context.stripSurroundingQuotes(answer, original), expected);

// Provider answers: only a complete answer is used, with its token counts.
vm.runInContext(background.slice(background.indexOf('function emptyGeminiReason'), background.indexOf('async function callGeminiAI')), context);
vm.runInContext(background.slice(background.indexOf('function readLmStudioAnswer'), background.indexOf('async function callLMStudioAI')), context);
// Objects from the vm context have other prototypes, so they are compared as JSON.
const checkAnswer = (read, data, text, tokens) => assert.equal(JSON.stringify(read(data, 'teh cat')), JSON.stringify({ text, tokens }));
const noTokens = { input: null, output: null, total: null };
const gemini = (finishReason, ...parts) => ({ candidates: [{ finishReason, content: { parts } }] });
const answer = { text: ' "The cat."\n' };
checkAnswer(context.readGeminiAnswer, {
  ...gemini('STOP', { text: 'Let me think.', thought: true }, { text: 'The ' }, { text: 'cat.' }),
  usageMetadata: { promptTokenCount: 5, candidatesTokenCount: 0, totalTokenCount: 9 }
}, 'The cat.', { input: 5, output: 0, total: 9 });
for (const finish of [undefined, 'STOP', 'FINISH_REASON_UNSPECIFIED']) checkAnswer(context.readGeminiAnswer, gemini(finish, answer), 'The cat.', noTokens);
for (const [data, error] of [
  [gemini('MAX_TOKENS'), /whole output limit before writing/],
  [gemini('MAX_TOKENS', answer), /cut off at the output limit/],
  [gemini('SAFETY'), /declined to answer \(SAFETY\)/],
  [gemini('SAFETY', answer), /stopped before the end of the answer \(SAFETY\)/],
  [gemini('STOP', { text: 'Only a thought', thought: true }), /returned no text \(STOP\)/],
  [{ promptFeedback: { blockReason: 'OTHER' } }, /blocked this request \(OTHER\)/],
  [{}, /returned no text\. Your text/]
]) assert.throws(() => context.readGeminiAnswer(data, 'teh cat'), error);

const lmStudio = (content, finish_reason = 'stop') => ({ choices: [{ message: { content }, finish_reason }] });
checkAnswer(context.readLmStudioAnswer, {
  ...lmStudio('<think>Fix\nit.</think>\n"The cat."'),
  usage: { prompt_tokens: 5, completion_tokens: 0, total_tokens: 9 }
}, 'The cat.', { input: 5, output: 0, total: 9 });
checkAnswer(context.readLmStudioAnswer, lmStudio('The cat.'), 'The cat.', noTokens);
for (const [data, error] of [
  [lmStudio('<think>Still thinking'), /answer was cut off/],
  [lmStudio('The c', 'length'), /answer was cut off/],
  [lmStudio('<think>Done.</think>', 'length'), /output limit before writing/],
  [lmStudio('<think>Done.</think>'), /empty answer/],
  [{}, /empty answer/]
]) assert.throws(() => context.readLmStudioAnswer(data, 'teh cat'), error);
console.log('Replacement regression checks passed.');
