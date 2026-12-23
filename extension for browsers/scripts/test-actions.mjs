import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

const context = vm.createContext({});
for (const file of ['constants.js', 'actions.js']) vm.runInContext(await readFile(new URL(`../${file}`, import.meta.url), 'utf8'), context);
// Values cross the vm boundary as JSON, so prototypes don't get in the way of deepEqual.
const call = (name, ...args) => JSON.parse(vm.runInContext(`JSON.stringify(${name}(...${JSON.stringify(args)})) ?? 'null'`, context));

// Words to keep.
assert.deepEqual(call('parseKeepWords', ' GitHub,\nLM Studio\r\n\n,GitHub'), ['GitHub', 'LM Studio']);
assert.equal(call('keepWordsInstruction', ' \n,'), '');
assert.equal(call('parseKeepWords', Array.from({ length: 300 }, (_, i) => `w${i}`).join('\n')).length, 200);
assert.match(call('buildPrompt', { keepWords: 'Luma' }, 'fixGrammar', 'teh'), /replace them: Luma\.\n\nText: "teh"$/);
assert.equal(call('buildPrompt', { keepWords: 'Luma' }, 'aiPrompt', 'as is'), 'as is');
assert.match(call('buildPrompt', { keepWords: 'Luma' }, 'replyAssist', 'yes', 'chat'), /Luma\.\n\nContext \(surrounding conversation\):\n"chat"\n\nText to refine:\n"yes"$/);

// The list: defaults, prompts edited before 2.3, and broken or duplicate entries.
assert.equal(call('actionList', {}).length, 16);
assert.equal(call('actionList', { customPrompts: { makeShorter: 'Mine' } }).find(a => a.id === 'makeShorter').prompt, 'Mine');
assert.deepEqual(call('actionList', { actions: [{ id: 'a', label: 'A' }, null, { id: 'a', label: 'B' }, { label: 'C' }] }), [{ id: 'a', label: 'A', prompt: '' }]);
assert.equal(call('findAction', { actions: [] }, 'fixGrammar').id, 'fixGrammar');
assert.equal(call('findAction', { actions: [] }, 'custom_1'), null);
assert.equal(call('findAction', {}, 'toString'), null);
assert.equal(call('actionLabel', { actions: [] }, 'custom_1'), 'Deleted action');
assert.equal(call('actionLabel', { actions: [{ id: 'x', label: ' ' }] }, 'x'), 'Untitled action');

// Neighbours with the same group share a submenu; a lone one keeps its full name.
const list = labels => labels.map((label, i) => ({ id: String(i), label, prompt: '' }));
assert.deepEqual(call('actionMenu', list(['Fix', 'Translate → Polish', 'Translate → German', 'Tone → Formal', 'Translate → Czech', '→ odd', 'Odd →'])), [
  { id: '0', title: 'Fix' },
  { title: 'Translate', children: [{ id: '1', title: 'Polish' }, { id: '2', title: 'German' }] },
  { id: '3', title: 'Tone → Formal' }, { id: '4', title: 'Translate → Czech' }, { id: '5', title: '→ odd' }, { id: '6', title: 'Odd →' }
]);
console.log('Action list checks passed.');
