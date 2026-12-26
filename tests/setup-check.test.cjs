'use strict';
// The System tab, the comparison in motion and the settings of single libraries.
const test = require('node:test');
const assert = require('node:assert/strict');
const { browser } = require('./config-page-harness.cjs');

const online = { available: true, tokenState: 'ok', latencyMs: 3, usingGpu: false, providers: ['CPUExecutionProvider'],
  server: { cores: 4, architecture: 'X64', system: 'Debian 13', container: true } };
const missing = Object.assign(new Error('Not Found'), { status: 404 });

async function opened(answers, fetchAnswer) {
  const b = browser({ 'Upscaler/service-health': online, ...answers }, fetchAnswer);
  const page = b.open();
  await b.settle();
  return { b, page, $: (id) => page.querySelector('#' + id) };
}

test('the setup check shows what the service found and how to fix it', async () => {
  const { b, page, $ } = await opened({
    CONFIG: { EnableAutoModelSelection: false, Model: 'realesrgan-x4', WebhookUrl: 'https://keep.example' },
    'Upscaler/doctor': { checks: [
      { check: 'gpu_provider_active', status: 'ok', detail: 'active' },
      { check: 'storage', status: 'fail', detail: 'uid 999 may not write', fix: 'chown -R 999:999 <folder>' }] },
    'Upscaler/recommend': { recommended_model: 'span-x2', recommended_scale: 2, reason: 'Small and quick.' },
  });
  $('btn-setup-check').emit('click');
  await b.settle();
  assert.equal($('setup-state').textContent, '1 point needs attention.');
  assert.match($('setup-checks').innerHTML, /Storage for models[\s\S]*chown -R 999:999 &lt;folder&gt;/);
  assert.match($('setup-model-text').textContent, /span-x2\. Small and quick\./);

  $('btn-use-model').onclick();
  await b.settle();
  assert.deepEqual(b.saved, [{ EnableAutoModelSelection: false, Model: 'span-x2', ScaleFactor: 2, WebhookUrl: 'https://keep.example' }]);
});

test('in automatic mode there is no model to take over', async () => {
  const { b, $ } = await opened({ CONFIG: { EnableAutoModelSelection: true }, 'Upscaler/doctor': { checks: [] }, 'Upscaler/recommend': { recommended_model: 'span-x2' } });
  $('btn-setup-check').emit('click');
  await b.settle();
  assert.equal($('setup-state').textContent, 'Everything is fine.');
  assert.equal($('btn-use-model').hidden, true);
});

test('a refused token is reported before anything else is asked', async () => {
  const { b, $ } = await opened({ 'Upscaler/service-health': { ...online, tokenState: 'wrong' } });
  $('btn-setup-check').emit('click');
  await b.settle();
  assert.match($('setup-state').textContent, /same value as API_TOKEN/);
  assert.equal(b.count('GET Upscaler/doctor'), 0);
});

test('a service without the self check is told to be updated', async () => {
  const { b, $ } = await opened({ 'Upscaler/doctor': () => Promise.reject(missing) });
  $('btn-setup-check').emit('click');
  await b.settle();
  assert.match($('setup-state').textContent, /Update its image/);
});

test('the measured speed can be shared, but not the name of an imported model', async () => {
  const measured = { model: 'span-x2', scale: 2, input_size: '256x256', avg_time_ms: 41.5, fps: 24.1, using_gpu: true };
  const answers = { 'Upscaler/models': { models: [{ id: 'span-x2' }, { id: 'my-secret', custom: true }] }, 'Upscaler/model-benchmark': () => measured };
  const { b, $ } = await opened(answers);
  $('btn-measure').emit('click');
  await b.settle();
  assert.equal($('measure-result').textContent, 'span-x2: 41.5 ms for 256x256 pixels on the graphics card.');
  assert.equal(JSON.parse($('measure-json').value).model, 'span-x2');
  assert.equal($('measure-share').hidden, false);

  measured.model = 'my-secret';
  $('btn-measure').emit('click');
  await b.settle();
  assert.equal($('measure-share').hidden, true);
});

test('a comparison plays the clip and says how long the film would take', async () => {
  const clip = { ok: true, blob: async () => new Blob(['mp4']), headers: { get: (name) => (name === 'X-Film-Seconds' ? '11800' : null) } };
  const { b, $ } = await opened({ 'Upscaler/models': { models: [{ id: 'span-x2', name: 'SPAN x2', scale: [2], downloaded: true }, { id: 'edsr-x2', scale: [2], downloaded: false }] } }, () => clip);
  assert.deepEqual($('clip-a').options.map((o) => o.value), ['', 'span-x2']);
  $('comparison-item').value = 'abc';
  $('clip-a').value = 'span-x2';
  $('clip-b').value = '';
  $('clip-run').emit('click');
  await b.settle();
  const [request] = b.fetches;
  assert.equal(request.url, 'Upscaler/preview/abc?model=span-x2&scale=2');
  assert.equal(request.options.method, 'POST');
  assert.equal($('clip-results').children[0].textContent, 'Left: original. Right: SPAN x2. The whole film would take about 3 hours.');
  assert.equal($('clip-status').textContent, '');
});

test('the reason why there is no comparison is shown', async () => {
  const { b, $ } = await opened({ 'Upscaler/models': { models: [{ id: 'span-x2', name: 'SPAN x2', scale: 2, downloaded: true }] } },
    () => ({ ok: false, status: 409, json: async () => ({ message: 'Wait until the running video job has finished.' }) }));
  $('comparison-item').value = 'abc';
  $('clip-a').value = 'span-x2';
  $('clip-run').emit('click');
  await b.settle();
  assert.equal($('clip-status').textContent, 'No comparison: Wait until the running video job has finished.');
});

test('a library keeps its own model, and clearing both fields removes it', async () => {
  const { b, page, $ } = await opened({
    CONFIG: { LibraryScanProfiles: [{ LibraryId: 'AA-11', Model: 'anime-compact-x4', QualityLevel: '' }], EnableSmartNightMode: true, NightStartHour: 23, NightEndHour: 5 },
    'Upscaler/libraries': { libraries: [{ id: 'aa11', name: 'Anime' }, { id: 'bb22', name: 'Films' }] },
    'Upscaler/models': { models: [{ id: 'anime-compact-x4', name: 'Anime Compact', scale: 4 }] },
  });
  const rows = $('LibraryScanProfiles').children;
  const [model, quality] = rows[0].children.map((label) => label.children[0]);
  assert.deepEqual([rows.length, model.value, quality.value], [2, 'anime-compact-x4', '']);
  assert.deepEqual([$('night-hours').hidden, $('NightStartHour').value, $('NightEndHour').value], [false, 23, 5]);

  const [filmModel, filmQuality] = rows[1].children.map((label) => label.children[0]);
  filmModel.value = 'auto';
  filmQuality.value = 'high';
  rows[1].emit('change');
  model.value = '';
  rows[0].emit('change');
  assert.equal(JSON.stringify([...page._scanProfiles.values()]), JSON.stringify([{ LibraryId: 'bb22', Model: 'auto', QualityLevel: 'high' }]));
});

test('every point the service checks has a readable name', () => {
  const read = (file) => require('node:fs').readFileSync(require('node:path').join(__dirname, '..', file), 'utf8');
  const names = read('Configuration/configurationpage.html').match(/var CHECK_NAMES = \{([\s\S]*?)\};/)[1];
  const checks = [...new Set([...read('docker-ai-service/app/main.py').matchAll(/"check": "([a-z_]+)"/g)].map((m) => m[1]))];
  assert.ok(checks.length > 6);
  assert.deepEqual(checks.filter((id) => !names.includes(id + ':')), []);
});

test('the status line follows the mode as soon as it is known or changed', async () => {
  // The list of jobs was drawn before the settings arrived and then said "Custom mode" for a while.
  const { b, $ } = await opened({ CONFIG: { EnableAutoModelSelection: true }, 'Upscaler/jobs': { success: true, jobs: [] } });
  assert.match($('activity-strip').innerHTML, /Auto mode active/);
  $('DashboardAutoMode').checked = false;
  $('DashboardAutoMode').emit('change');
  await b.settle();
  assert.match($('activity-strip').innerHTML, /Custom mode/);
});
