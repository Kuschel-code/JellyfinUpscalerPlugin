'use strict';
// The player's filter panel and master switch.
const test = require('node:test');
const assert = require('node:assert/strict');
const harness = require('./player-harness.cjs');

function player(server = {}) {
  const h = harness.loadPlayer();
  const posted = [];
  h.sandbox.ApiClient.ajax = (o) => {
    if (o.type === 'POST') { posted.push(JSON.parse(o.data)); return Promise.resolve({}); }
    return Promise.resolve({ enabled: true, preset: 'none', brightness: 0, contrast: 1, saturation: 1, ...server });
  };
  const P = h.sandbox.PlayerIntegration;
  P.findVideoElement = () => h.video;
  h.video.style = {};
  h.video.parentElement.querySelectorAll = () => [];
  return { h, P, posted };
}
const menu = { querySelector: () => null, querySelectorAll: () => [] };
const slider = (attr, key, value) => ({ value: String(value), getAttribute: (a) => (a === attr ? key : null), style: { setProperty() {} }, min: '-50', max: '50' });

test('saving the panel unchanged keeps the stored custom look', async () => {
  const stored = { preset: 'custom', brightness: 0.1, contrast: 1.2, saturation: 0.8, gamma: 1.1, sharpness: 1, colorTemperature: 5000, vignette: 2, filmGrain: 7, denoise: 3 };
  const { P, posted } = player(stored);
  P._loadFilterConfig();
  await harness.flush();
  P._saveFilterConfig(menu, null);
  assert.equal(posted.length, 1);
  for (const [key, value] of Object.entries(stored)) {
    if (typeof value === 'number') assert.ok(Math.abs(posted[0][key] - value) < 1e-9, `${key}: ${posted[0][key]}`);
    else assert.equal(posted[0][key], value);
  }
});

test('full brightness on the slider does not store a white picture', async () => {
  const { P, posted } = player();
  P._onSliderInput(menu, slider('data-slider', 'brightness', 50));
  P._saveFilterConfig(menu, null);
  assert.ok(posted[0].brightness <= 0.25, String(posted[0].brightness));
});

test('an advanced slider makes the look custom, the only one the server applies it to', () => {
  const { P, posted } = player();
  P._pickPreset(menu, 'noir');
  P._onAdvSliderChange(menu, slider('data-adv-slider', 'sharpness', 2));
  P._saveFilterConfig(menu, null);
  assert.equal(posted[0].preset, 'custom');
  assert.equal(posted[0].enabled, true);
  assert.equal(posted[0].sharpness, 2);
});

test('edits that are not saved yet survive the answer from the server', async () => {
  const { P } = player({ preset: 'noir' });
  P._onAdvSliderChange(menu, slider('data-adv-slider', 'gamma', 1.5));
  P._loadFilterConfig();
  await harness.flush();
  assert.equal(P._filterState.gamma, 1.5);
  assert.equal(P._filterState.canSave, true);
});

for (const [enabled, starts] of [[false, 0], [true, 1]]) {
  test(`with the master switch ${enabled ? 'on' : 'off'} realtime upscaling ${starts ? 'starts' : 'stays off'}`, async () => {
    const { h, P } = player();
    let started = 0, stopped = 0;
    P.getPluginConfig = () => Promise.resolve({ EnablePlugin: enabled, EnableRealtimeUpscaling: true, ClientDriverUpscalingActive: true });
    P._startRtWithConfig = () => { started++; return Promise.resolve(); };
    h.rt.stop = () => { stopped++; };
    await P.startRealtimeUpscaling();
    assert.equal(started, starts);
    assert.equal(stopped, 1);
  });
}

test('the switch in the panel acts on the running video', async () => {
  const { P } = player();
  let restarted = 0;
  P.getPluginConfig = () => Promise.resolve({ EnablePlugin: true });
  P.updatePluginConfig = () => Promise.resolve();
  P.startRealtimeUpscaling = () => { restarted++; };
  P.toggleUpscaling();
  await harness.flush();
  assert.equal(restarted, 1);
});
