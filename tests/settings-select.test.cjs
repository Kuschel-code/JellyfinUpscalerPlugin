'use strict';
// Opening the settings while the AI service was offline and saving anything wiped the model:
// a <select> without the option reports '' and that was stored.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const html = fs.readFileSync(path.join(__dirname, '../Configuration/configurationpage.html'), 'utf8').replace(/\r\n/g, '\n');
const source = html.match(/function setSelectValue\(select, value\) \{[\s\S]*?\n        \}/)[0];
const box = { document: { createElement: () => ({}) } };
vm.runInNewContext(source, box);

function select(...values) {
  return {
    options: values.map((value) => ({ value })), current: values[0] ?? '',
    appendChild(o) { this.options.push(o); },
    get value() { return this.current; },
    set value(v) { this.current = this.options.some((o) => o.value === v) ? v : ''; },
  };
}

test('a saved model that is not listed right now is kept', () => {
  const s = select('');
  box.setSelectValue(s, 'my-import-x2');
  assert.equal(s.value, 'my-import-x2');
  box.setSelectValue(s, 'my-import-x2');
  assert.equal(s.options.length, 2, 'added once');
});

test('a listed value adds nothing and auto stays auto', () => {
  const s = select('', 'span-x4');
  box.setSelectValue(s, 'span-x4');
  assert.equal(s.value, 'span-x4');
  box.setSelectValue(s, '');
  assert.equal(s.value, '');
  assert.equal(s.options.length, 2);
});

test('no code path of the page sets these selects without it', () => {
  const load = html.slice(html.indexOf('function loadConfig(page)'), html.indexOf('function saveConfig(page)'));
  assert.match(load, /if \(el && config\[f\]\) setSelectValue\(el, config\[f\]\)/);
  assert.match(load, /el\.tagName === 'SELECT'\) setSelectValue\(el, config\[f\]\)/);
  assert.doesNotMatch(html, /hasSaved/);
});
