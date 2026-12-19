const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { redact, diagnostic, language, read, draft } = require('../site/assets/chat-tools.js');
const { suggest } = require('../site/assets/advisor.js');

test('redacts private values without destroying diagnostic JSON or public issue references', () => {
  const clean = JSON.parse(redact(JSON.stringify({
    version: '1.8.3.37', model: 'fsrcnn-x2', using_gpu: false,
    api_token: 'mySecret', nested: { username: 'Alice', password: 'pass phrase', device_id: 'private' },
    error: 'Authorization: Bearer password123', host: 'nas.local', media_path: '/mnt/TV/Film.mkv'
  })));
  assert.equal(clean.version, '1.8.3.37');
  assert.equal(clean.using_gpu, false);
  assert.equal(clean.model, 'fsrcnn-x2');
  assert.doesNotMatch(JSON.stringify(clean), /mySecret|Alice|pass phrase|password123|nas\.local|Film\.mkv/);
  const issue = 'https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/98';
  assert.equal(redact(issue + '?api_key=SECRET'), issue);
});

test('both the preview and issue draft filter credentials, network and filesystem details', () => {
  const input = [
    'Authorization: Bearer egSecret', 'Cookie: device=abc; private=xyz',
    'http://user:pass@nas.lan:8096/logs?api_key=egSecret', 'alice@private.org',
    'X-Emby-Token: egSecret', 'API_TOKEN=egSecret', 'api_key="egSecret secret"',
    '192.168.3.22:5000', 'fe80::a1b2', '/home/alice/private.txt', 'C:\\Users\\Alice\\Video.mkv'
  ].join('\n');
  for (const value of [draft(input), redact(input)]) {
    assert.doesNotMatch(value, /egSecret|device=abc|xyz|nas\.lan|alice|192\.168|fe80|Video\.mkv/i);
    assert.ok(diagnostic(value));
  }
  assert.equal(language('Wie funktioniert das mit AMD?', 'en'), 'de');
  assert.equal(language('Which model should I use?', 'de'), 'en');
  assert.equal(language('GPU', 'fr-FR'), 'fr');
});

test('rejects invalid files without reading oversized input, filters accepted files', async () => {
  const fake = (name, value) => ({ name, size: value.length, arrayBuffer: () => new TextEncoder().encode(value) });
  await assert.rejects(read(fake('a.bin', 'log')));
  await assert.rejects(read(fake('a.log', 'abc\0def')));
  await assert.rejects(read({ name: 'big.log', size: 96 * 1024 + 1 }), /96 KiB/);
  assert.equal(await read(fake('tiny.LOG', 'API_TOKEN=egSecret')), 'API_TOKEN=[private]');
});

test('recommendations cover each platform and use only catalogued models', () => {
  const catalog = fs.readFileSync(require.resolve('../site/models.html'), 'utf8');
  for (const os of ['windows', 'mac', 'linux']) for (const gpu of ['amd','vulkan','intel','nvidia','cpu']) {
    const data = suggest({ os, gpu, resolution: '720', content: 'anime', vram: '8', install: 'docker' });
    for (const item of [data.settings, data.comparison]) assert.ok(catalog.includes('<code>' + item.model + '</code>'));
    assert.match(data.settings.network, /private Docker network/);
    if (os === 'mac') assert.equal(data.settings.dockerTag, 'docker7-apple');
    if (os === 'windows' && gpu === 'amd') assert.equal(data.settings.dockerTag, 'docker7-cpu');
    if (os === 'linux' && gpu === 'vulkan') assert.match(data.settings.model, /^ncnn-/);
  }
  const input = { os: 'linux', gpu: 'amd', resolution: '720', content: 'anime', vram: '8', install: 'native' };
  const first = suggest(input);
  assert.equal(first.settings.model, 'apisr-anime-x2');
  assert.notEqual(suggest({...input, vram:'2'}).settings.model, first.settings.model);
  assert.notEqual(suggest({...input, content:'film'}).settings.model, first.settings.model);
  assert.equal(suggest({...input, resolution:'2160'}).settings.mode, 'original');
});

test('native service and Jellyfin installation are independent', () => {
  const input = { service:'native', install:'docker', gpu:'amd', vram:'8', resolution:'720', content:'anime' };
  const expected = { windows:'DirectML', mac:'CoreML', linux:'cpu' };
  for (const [os, backend] of Object.entries(expected)) {
    const { settings } = suggest({ ...input, os });
    assert.equal(settings.dockerTag, null);
    assert.equal(settings.backend, backend);
    assert.match(settings.network, /protected connection/);
    assert.match(suggest({ ...input, os, install:'native' }).settings.network, /127\.0\.0\.1/);
  }
});
