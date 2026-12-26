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

const defaults = { backend: 'cpu', connection: 'local', port: '5000', network: 'jf_net' };
const BACKENDS = ['cpu', 'nvidia', 'intel', 'amd', 'vulkan', 'apple', 'converter'];
test('every generated command is complete and picks the image and devices of the card', () => {
  for (const backend of BACKENDS) {
    const { command, url } = configure({ ...defaults, backend });
    assert.ok(command.endsWith(':docker7' + (backend === 'nvidia' ? '' : '-' + backend)));
    // Without these the service is gone after a restart, forgets its keys or refuses every request.
    for (const part of ['--restart unless-stopped', '--env-file upscaler.env', ':/app/models', ':/app/config'])
      assert.ok(command.includes(part), backend + ' lacks ' + part);
    assert.doesNotMatch(command, /--privileged|--network host|group-add|stat -c/);
    assert.equal(command.includes('--device=/dev/kfd'), backend === 'amd');
    assert.equal(command.includes('--device=/dev/dri'), ['intel', 'amd', 'vulkan'].includes(backend));
    assert.equal(command.includes('--gpus all'), backend === 'nvidia');
    assert.equal(url, 'http://127.0.0.1:5000');
  }
});
test('the port is only as open as the way Jellyfin reaches it', () => {
  const at = connection => configure({ ...defaults, connection });
  assert.match(at('local').command, /-p 127\.0\.0\.1:5000:5000/);
  assert.match(at('lan').command, /-p 5000:5000/);
  assert.doesNotMatch(at('shared').command, /-p /);
  assert.match(at('shared').command, /--network jf_net/);
  assert.equal(at('shared').url, 'http://jellyfin-ai-upscaler:5000');
  assert.match(at('lan').url, /this machine/);
});
test('rejects unsafe command arguments', () => {
  for (const network of ['--help', 'host', 'bridge', 'none', 'test;id', 'test\nhello', '$(pwd)'])
    assert.throws(() => configure({ ...defaults, connection: 'shared', network }));
  for (const port of ['65536', '80', '5000;id', '0x500', '1e4'])
    assert.throws(() => configure({ ...defaults, port }));
  assert.throws(() => configure({ ...defaults, backend: '__proto__' }));
  assert.throws(() => configure({ ...defaults, connection: 'anything' }));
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
  assert.doesNotMatch(answer(channels([release('v1.8.3.43', '2026-12-24')])), /Alpha/);
  assert.match(html, /releases\/tag\/v1\.8\.3\.40-alpha\.3/);
});

test('known issues use only real issue numbers and project links, never supplied URLs', () => {
  const { select } = require('../site/assets/known-issues.js');
  const item = {number: 102, state: 'open', title: 'AMD report', html_url: 'https://example.com/'};
  const rows = select([item, null, {...item, number: '1'}, {...item, pull_request: {}}, {...item, state: 'closed'}]);
  assert.equal(rows.length, 1);
  assert.equal(rows[0].href, 'https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/102');
  assert.throws(() => select({}));
});

test('a test version older than the stable one is not offered', () => {
  const alpha = release('v1.8.3.42-alpha.5', '2026-12-22', true);
  assert.equal(channels([alpha, release('v1.8.3.43', '2026-12-24')]).alpha, null);
  assert.equal(channels([alpha, release('v1.8.3.41', '2026-12-20')]).alpha.version, '1.8.3.42-alpha.5');
});

test('the advisor suggests only images and models that exist, light ones for weak hardware', () => {
  const { suggest } = require('../site/assets/advisor.js');
  const catalog = fs.readFileSync(path.join(__dirname, '../docker-ai-service/app/main.py'), 'utf8');
  const small = ['fsrcnn-x2', 'nomosuni-compact-x2', 'ncnn-animevideo-x2'];
  for (const gpu of ['cpu', 'nvidia', 'intel', 'amd', 'vulkan'])
    for (const service of ['docker', 'native'])
      for (const vram of [0, 8])
        for (const content of ['film', 'anime'])
          for (const os of ['linux', 'windows', 'mac']) {
            const advice = suggest({ os, gpu, service, vram, content, install: 'docker', resolution: 480 });
            for (const { model, dockerTag } of [advice.settings, advice.comparison]) {
              assert.ok(catalog.includes(`"${model}": {`), model);
              assert.match(String(dockerTag), /^(null|docker7(-(cpu|intel|amd|vulkan|apple))?)$/);
            }
            if (!vram || gpu === 'cpu' && os !== 'mac') assert.ok(small.includes(advice.settings.model), advice.settings.model);
          }
});
