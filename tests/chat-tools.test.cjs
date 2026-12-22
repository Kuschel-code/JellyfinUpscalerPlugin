const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { redact, diagnostic, language, condense, read, draft, facts, logPrompt, spoken, dictation } = require('../site/assets/chat-tools.js');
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
  await assert.rejects(read({ name: 'big.log', size: 20 * 1024 * 1024 + 1 }), /20 MB/);
  await assert.rejects(read({ name: 'big.json', size: 96 * 1024 + 1 }), /96 KiB/);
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

function microphone(text = '') {
  const field = { value: text, on: [], done: [] };
  class Speech {
    start() { Speech.last = this; }
    stop() { this.onend(); }
    abort() { this.aborted = true; this.onend(); }
    hear(...parts) { this.onresult({ results: parts.map(transcript => [{ transcript }]) }); }
  }
  const voice = dictation(Speech, {
    lang: () => 'de-DE', continuous: true, read: () => field.value,
    write: value => { field.value = value; }, state: on => field.on.push(on),
    done: (heard, problem) => field.done.push([heard, problem])
  });
  return { field, voice, Speech };
}

test('dictation shows words live and adds them behind the typed text', () => {
  const { field, voice, Speech } = microphone('Hallo. ');
  voice.start();
  assert.equal(Speech.last.lang, 'de-DE');
  assert.ok(Speech.last.interimResults && Speech.last.continuous && voice.active());
  Speech.last.hear('meine');
  assert.equal(field.value, 'Hallo. meine');
  Speech.last.hear('meine Grafikkarte', ' läuft nicht');
  assert.equal(field.value, 'Hallo. meine Grafikkarte läuft nicht');
  voice.stop();
  assert.ok(!voice.active());
  assert.deepEqual(field.on, [true, false]);
  assert.deepEqual(field.done, [['meine Grafikkarte läuft nicht', '']]);
  assert.equal(spoken([[{ transcript: '你好' }], [{ transcript: '世界' }]], 'zh-CN'), '你好世界');
});

test('late words from a cancelled dictation do not refill the field', () => {
  const { field, voice, Speech } = microphone();
  voice.start();
  Speech.last.hear('eins');
  field.value = '';                       // the question was sent
  voice.cancel();
  Speech.last.hear('eins zwei');
  assert.equal(field.value, '');
  assert.ok(Speech.last.aborted && !voice.active());
  assert.deepEqual(field.done, []);
  assert.deepEqual(field.on, [true, false]);
});

test('dictation problems name the next step and keep the text', () => {
  for (const [code, hint] of [['not-allowed', /blocked/], ['audio-capture', /No microphone/], ['network', /speech service/], ['no-speech', /Nothing heard/], ['new-code', /Type your question/]]) {
    const { field, voice, Speech } = microphone('getippt');
    voice.start();
    Speech.last.onerror({ error: code });
    Speech.last.onend();
    assert.match(field.done[0][1], hint);
    assert.equal(field.value, 'getippt');
    assert.ok(!voice.active());
  }
});

test('a spoken question stays a question, a log stays a log', () => {
  const memo = 'Meine Grafikkarte wird vom Dienst nicht erkannt und ich weiss nicht warum. '.repeat(10);
  assert.ok(memo.length > 500 && !diagnostic(memo));
  assert.ok(diagnostic('[ERR] boom') && diagnostic('a\nb'));
});

test('the AI gets the live versions and leaves room for the matching notes', () => {
  const text = facts({ version: '1.8.3.43' }, { version: '1.8.3.42-alpha.5' });
  assert.match(text, /v1\.8\.3\.43 .*v1\.8\.3\.42-alpha\.5/);
  assert.match(facts(null, null), /unknown/);
  assert.ok(text.length < 2000);
});

test('a big server log is reduced to the lines that explain the fault', async () => {
  const noise = Array.from({ length: 60000 }, (_, i) => `[12:00:${i % 60}] [INF] Request ${i} finished`);
  noise[30000] = '[12:30:00] [ERR] AI Upscaler: Error processing Film';
  noise[30001] = 'System.IO.IOException: No space left on device';
  for (let i = 100; i < 5000; i += 2) noise[i] = `[12:00:01] [WRN] Slow request ${i}`;
  const text = noise.join('\n'), size = Buffer.byteLength(text);
  assert.ok(size > 1024 * 1024);
  const short = await read({ name: 'jellyfin.log', size, arrayBuffer: () => new TextEncoder().encode(text) });
  assert.ok(short.length < 5000);
  assert.match(short, /AI Upscaler: Error processing Film\nSystem\.IO\.IOException: No space left on device/);
  assert.ok(short.match(/Slow request/g).length <= 2);
  assert.equal(condense('short'), 'short');
});

test('the filter removes the path but keeps the error behind it', () => {
  assert.equal(redact('/mnt/tv/Secret Film.mkv: No space left on device'), '[path]: No space left on device');
  assert.equal(redact("Access to the path '/config/data/alice' is denied."), "Access to the path '[path]' is denied.");
  assert.equal(redact('GET http://localhost:5000/models?api_key=egSecret failed'), 'GET http://localhost:5000 failed');
  assert.equal(redact('connect 127.0.0.1:5000 and 192.168.1.9:5000'), 'connect 127.0.0.1:5000 and [ip]:5000');
  assert.equal(redact('http://localhost.example.org/x and http://user:pw@localhost:5000/'), '[address] and [address]');
});

test('the AI question names the wanted parts and always fits the review field', () => {
  const log = Array.from({ length: 900 }, (_, i) => `2026-12-22 | ERROR | upscaler case ${'x'.repeat(i % 90)}`).join('\n');
  const text = logPrompt(log, 'known '.repeat(200), 'de');
  assert.ok(text.length <= 4000, String(text.length));
  assert.match(text, /Answer in German[\s\S]*Problem[\s\S]*Cause[\s\S]*Steps[\s\S]*Check[\s\S]*\nLOG:\n2026/);
  assert.match(logPrompt('[ERR] x', '', 'xx'), /Answer in English/);
});
