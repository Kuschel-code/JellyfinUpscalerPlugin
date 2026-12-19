const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { channels } = require('../site/assets/releases.js');
const { configure } = require('../site/assets/configurator.js');
const { rank } = require('../site/assets/lab.js');

const release = (tag_name, date, prerelease = false) => ({
  tag_name, draft: false, prerelease, published_at: date + 'T12:00:00Z'
});

test('release channels use publication time independently and ignore drafts, mismatched labels and unsafe tags', () => {
  const values = channels([
    release('v1.8.3.40-alpha.3', '2026-12-19', true), release('v1.8.3.37', '2026-12-01'),
    release('v1.8.3.39-alpha.2', '2026-12-18', true),
    { ...release('v1.8.3.41', '2026-12-20'), draft: true },
    release('v1.8.3.41-alpha.4', '2026-12-20'), release('v1.8.3.42', '2026-12-21', true),
    release('v1.8.3.43"/><script>', '2026-12-22')
  ]);
  assert.equal(values.alpha.version, '1.8.3.40-alpha.3');
  assert.equal(values.stable.version, '1.8.3.37');
  assert.equal(channels([]).alpha, null);
  assert.equal(channels([release('v1.8.3.37', '2026-12-01')]).alpha, null);
});

const defaults = { backend: 'cpu', shared: false, port: '5000', network: 'jf_net', node: 'renderD129' };
test('generated commands keep local and shared services private and select the correct image', () => {
  for (const backend of ['cpu', 'nvidia', 'intel', 'amd', 'vulkan', 'apple', 'converter']) {
    const { command, url } = configure({ ...defaults, backend });
    assert.ok(command.endsWith(':docker7' + (backend === 'nvidia' ? '' : '-' + backend)));
    assert.match(command, /-p 127\.0\.0\.1:5000:5000/);
    assert.equal(url, 'http://127.0.0.1:5000');
    assert.doesNotMatch(command, /--privileged|--network host/);
    assert.equal(command.includes('/dev/kfd'), backend === 'amd');
    assert.equal(command.includes('stat -c %g /dev/dri/renderD129'), ['intel', 'amd', 'vulkan'].includes(backend));
    assert.equal(command.includes('--gpus all'), backend === 'nvidia');
    const shared = configure({ ...defaults, backend, shared: true });
    assert.match(shared.command, /--network jf_net/);
    assert.doesNotMatch(shared.command, /-p /);
    assert.equal(shared.url, 'http://jellyfin-ai-upscaler:5000');
  }
});
test('rejects unsafe command arguments', () => {
  for (const network of ['--help', 'host', 'bridge', 'none', 'test;id', 'test\nhello', '$(pwd)'])
    assert.throws(() => configure({ ...defaults, shared: true, network }));
  for (const port of ['65536', '80', '5000;id', '0x500', '1e4'])
    assert.throws(() => configure({ ...defaults, port }));
  assert.throws(() => configure({ ...defaults, backend: 'amd', node: 'renderD128 && pwd' }));
  assert.throws(() => configure({ ...defaults, backend: '__proto__' }));
});
test('benchmark data resolves to local images and supports both sorting directions', () => {
  const data = require('../site/bench.json');
  assert.ok(data.models.length >= 2);
  for (const file of [data.reference, data.original, ...data.models.map(m => m.image)]) {
    assert.match(file, /^assets\/lab\/[\w.-]+\.png$/);
    assert.ok(fs.statSync(path.join(__dirname, '../site', file)).size > 0);
  }
  for (const model of data.models) {
    assert.equal(model.timesMs.length, data.samples);
    assert.equal(model.vramMB, null);
    assert.equal(model.scale, 2);
  }
  for (const key of ['ms', 'ssim', 'psnr']) {
    const values = data.models.map(model => model[key]);
    assert.equal(rank(data.models, key, true)[0][key], Math.min(...values));
    assert.equal(rank(data.models, key, false)[0][key], Math.max(...values));
  }
});
test('both assistants distinguish release channels and explain missing data', () => {
  const { versionQuestion, answer } = require('../site/assets/releases.js');
  for (const q of ['What is the latest alpha?', 'Latest stable version?', 'Which version is available?', 'Newest release?'])
    assert.ok(versionQuestion(q));
  assert.equal(versionQuestion('How do I enable AMD Vulkan?'), false);
  const html = answer(channels([release('v1.8.3.40-alpha.3', '2026-12-19', true)]));
  assert.match(html, /Stable<\/strong> could not be verified/);
  assert.match(html, /releases\/tag\/v1\.8\.3\.40-alpha\.3/);
});
