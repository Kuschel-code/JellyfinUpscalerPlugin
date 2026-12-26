'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { browser, button } = require('./config-page-harness.cjs');

const film = () => button({ 'data-action': 'enqueue-video', 'data-path': '/films/a.mkv', 'data-name': 'Film A' });

// ---- Jellyfin runs the script again on every visit and keeps the pages of earlier visits.

test('one click queues a film once, however often the settings were opened', async () => {
  const b = browser();
  let page;
  for (let visit = 0; visit < 5; visit++) {
    if (page) b.announce('viewbeforehide', page);
    page = b.open();
    b.runTimers();
  }
  b.click(page, film());
  await b.settle();
  assert.equal(b.count('POST Upscaler/queue/add'), 1);
});

test('a page that is shown again does not answer every click twice', async () => {
  const b = browser();
  const page = b.open();
  b.runTimers();
  b.runTimers();
  b.announce('viewbeforehide', page);
  b.announce('viewshow', page);
  b.runTimers();
  await b.settle();
  b.requests.length = 0;
  page.querySelector('#btn-refresh-jobs').emit('click');
  assert.equal(b.count('GET Upscaler/jobs'), 1);
});

test('the newest page is the one that is filled', async () => {
  const b = browser({ 'Upscaler/service-health': { available: true, tokenState: 'ok', latencyMs: 3 } });
  const first = b.open();
  await b.settle();
  b.announce('viewbeforehide', first);
  first.querySelector('#service-badge').textContent = 'old';
  const second = b.open();
  await b.settle();
  assert.equal(second.querySelector('#service-badge').textContent, 'Online');
  assert.equal(first.querySelector('#service-badge').textContent, 'old');
});

test('a page that is left stops asking the server', () => {
  const b = browser();
  const page = b.open();
  b.runTimers();
  assert.ok(b.intervals.size > 0);
  b.announce('viewbeforehide', page);
  b.runTimers();
  assert.equal(b.intervals.size, 0);
});

test('the page is loaded once per visit, also when the show event came too early', () => {
  const b = browser();
  b.open();
  b.runTimers();
  assert.equal(b.count('GET Upscaler/jobs'), 1);
});

// ---- the Jobs tab showed running jobs only

const jobs = {
  jobs: [{ jobId: 'r1', inputPath: 'running.mkv', status: 'Processing', progress: 42, phase: 'Upscaling', currentFrame: 120, totalFrames: 2400, fps: 3.1, etaSeconds: 700, model: 'span-x2', duration: 90 }],
  waiting: [
    { jobId: 'w1', name: 'Film A', waitingFor: 'playback', priority: 5, enqueuedAt: new Date().toISOString() },
    { jobId: 'w2', name: 'Film <b>', waitingFor: null, priority: 5, enqueuedAt: new Date().toISOString() },
  ],
  finished: [
    { name: 'bad.mkv', status: 'Failed', error: 'No AI model could be loaded (span-x2: HTTP 403: Invalid or missing <API> token)', model: 'span-x2', seconds: 3, finishedUtc: new Date().toISOString() },
    { name: 'good.mkv', status: 'Completed', error: null, model: 'span-x2', seconds: 3700, finishedUtc: new Date().toISOString() },
  ],
  history: { completed: 7, failed: 2, lastFinishedUtc: new Date().toISOString() },
  queuePaused: false,
};

async function opened(answers, fetchAnswer) {
  const b = browser(answers, fetchAnswer);
  const page = b.open();
  await b.settle();
  return { b, page, text: (id) => page.querySelector(id).textContent, html: (id) => page.querySelector(id).innerHTML };
}

test('waiting, running and failed films are all listed', async () => {
  const { html } = await opened({ 'Upscaler/jobs': jobs });
  const rows = html('#jobs-tbody');
  assert.match(rows, /running\.mkv[\s\S]*42%[\s\S]*frame 120 of 2400/);
  assert.match(rows, /Film A[\s\S]*playback/);
  assert.match(rows, /bad\.mkv[\s\S]*Failed[\s\S]*Invalid or missing &lt;API&gt; token[\s\S]*API_TOKEN/);
  assert.match(rows, /good\.mkv[\s\S]*Completed/);
  assert.doesNotMatch(rows, /<b>|<API>/, 'names and errors are text');
});

test('the dashboard counts what finished since the server started', async () => {
  const { text } = await opened({ 'Upscaler/jobs': jobs });
  assert.equal(String(text('#stat-active')), '1');
  assert.equal(String(text('#stat-completed')), '7');
  assert.equal(String(text('#stat-failed')), '2');
});

test('an empty list says so', async () => {
  const { html } = await opened({ 'Upscaler/jobs': { jobs: [], waiting: [], finished: [], history: {} } });
  assert.match(html('#jobs-tbody'), /No jobs/);
});

test('the buttons of a waiting film reach the queue and those of a running one the job', async () => {
  const { b, page } = await opened({ 'Upscaler/jobs': jobs });
  for (const [action, id, url] of [
    ['queue-cancel', 'w1', 'POST Upscaler/queue/w1/cancel'],
    ['queue-first', 'w2', 'POST Upscaler/queue/w2/priority?priority=1'],
    ['cancel', 'r1', 'POST Upscaler/jobs/r1/cancel'],
    ['pause', 'r1', 'POST Upscaler/jobs/r1/pause'],
  ]) {
    b.click(page, button({ 'data-action': action, 'data-jobid': id }));
    assert.equal(b.count(url), 1, url);
  }
  b.click(page, button({ 'data-action': 'cancel', 'data-jobid': '../x' }));
  assert.equal(b.requests.some((r) => r.includes('..')), false);
});

test('a film that is already queued is not reported as added', async () => {
  const { b, page } = await opened({ 'Upscaler/queue/add': { success: true, already_queued: true } });
  const btn = film();
  b.click(page, btn);
  await b.settle();
  assert.match(btn.textContent, /Already queued/);
});

test('the queue can be paused and continued from the Jobs tab', async () => {
  for (const [queuePaused, url] of [[false, 'POST Upscaler/queue/pause'], [true, 'POST Upscaler/queue/resume']]) {
    const { b, page } = await opened({ 'Upscaler/jobs': { ...jobs, queuePaused } });
    page.querySelector('#btn-pause-queue').emit('click');
    assert.equal(b.count(url), 1);
  }
});

// ---- a service that refuses the token was "Online" and "Connected"

for (const [tokenState, advice] of [['unset', /API_TOKEN=/], ['missing', /AI Service API Token/], ['wrong', /same value/]]) {
  test(`a refused token (${tokenState}) is not called online`, async () => {
    const { page, text } = await opened({ 'Upscaler/service-health': { available: true, tokenState, latencyMs: 3 } });
    assert.notEqual(text('#service-badge'), 'Online');
    assert.match(text('#banner-text') + text('#banner-details'), advice);
    page.querySelector('#btn-test-connection').emit('click');
    await new Promise((r) => setImmediate(r));
    assert.doesNotMatch(text('#connection-status'), /^Connected/);
    assert.match(text('#connection-status'), advice);
  });
}

test('an older service that does not know the token check still counts as connected', async () => {
  const { page, text } = await opened({ 'Upscaler/service-health': { available: true, tokenState: null, latencyMs: 3 } });
  page.querySelector('#btn-test-connection').emit('click');
  await new Promise((r) => setImmediate(r));
  assert.match(text('#connection-status'), /^Connected/);
});

// ---- "Test Upscale" sent a damaged picture and only knew success or a status code

test('a failed test names the reason and what to do', async () => {
  const { b, page, text } = await opened({}, () => ({ ok: false, status: 502, headers: { get: () => null },
    json: () => Promise.resolve({ error: 'HTTP 403: Invalid or missing API token' }) }));
  page.querySelector('#btn-test-upscale').emit('click');
  await b.settle();
  assert.match(text('#connection-status'), /Invalid or missing API token[\s\S]*API_TOKEN/);
});

test('a successful test shows the model that really ran and both sizes', async () => {
  const { b, page, text } = await opened({}, () => ({ ok: true, status: 200, headers: { get: (h) => (h === 'X-Upscaler-Model' ? 'span-x2' : null) },
    blob: () => Promise.resolve({ size: 9000 }) }));
  page.querySelector('#btn-test-upscale').emit('click');
  await b.settle();
  assert.match(text('#connection-status'), /64×64[\s\S]*128×128[\s\S]*span-x2/);
  assert.equal(b.fetches[0].options.body.size, 1234, 'the picture comes from the canvas');
});

test('a failed comparison shows what the server says', async () => {
  const { b, page } = await opened({ 'Upscaler/compare/': () => Promise.reject({ status: 502, json: () => Promise.resolve({ message: 'The model could not be loaded' }) }) });
  page.querySelector('#comparison-item').value = '0123';
  page.querySelector('#btn-compare').emit('click');
  await b.settle();
  const toast = b.document.querySelector('.upscaler-toast-host') ?? b.document.body.children[0];
  assert.match(toast.children.map((t) => t.textContent).join(), /The model could not be loaded/);
});

test('what the page marks as hidden stays hidden, whatever its layout class says', () => {
  const html = require('node:fs').readFileSync(require('node:path').join(__dirname, '../Configuration/configurationpage.html'), 'utf8');
  const rule = html.match(/#UpscalerConfigurationPage \[hidden\] *\{([^}]*)\}/);
  assert.ok(rule && /display: *none *!important/.test(rule[1]));
});
