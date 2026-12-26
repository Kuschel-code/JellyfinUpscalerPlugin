'use strict';
// Behaviour tests for site/assets/support-diagnose.js - the part of the support chatbots that
// reads pasted /doctor, /status and /gpu-verify output and logs. Runs the real file in a vm
// sandbox with the real knowledge base, so a renamed KB entry or a changed signature fails here.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.join(__dirname, '..', 'site', 'assets');
const KB = JSON.parse(fs.readFileSync(path.join(root, 'support-kb.json'), 'utf8'));
function load() {
  const sandbox = { window: {}, console };
  sandbox.window.window = sandbox.window;
  vm.createContext(sandbox);
  for (const file of ['log-rules.js', 'support-diagnose.js']) vm.runInContext(fs.readFileSync(path.join(root, file), 'utf8'), sandbox);
  return sandbox.window.SupportDiagnose;
}
const D = load();
const LATEST = { version: '1.8.3.36' };
const ids = r => r.entries.map(e => e.id);

test('module exposes analyze and is loadable without a DOM', () => {
  assert.equal(typeof D.analyze, 'function');
});

test('plain questions are not treated as diagnostics', () => {
  for (const q of ['how do i install the plugin', 'what is the latest version', 'hi', '', 'is amd supported?']) {
    assert.equal(D.analyze(q, KB, LATEST), null, q);
  }
});

// ---- the log from issue #90 ---------------------------------------------------------------
const LOG_90 = [
  "2026-09-28 18:17:45,381 | INFO | Trying chain 1/2: OpenVINO GPU (['OpenVINOExecutionProvider', 'CPUExecutionProvider'])",
  '[E:onnxruntime:Default, provider_bridge_ort.cc:2197 Create] [ERROR] [OpenVINO] Device GPU is not available',
  '*************** EP Error ***************',
  "Falling back to ['CPUExecutionProvider'] and retrying.",
].join('\n');

test('issue #90 log -> the GPU-device entry, with the render-group explanation', () => {
  const r = D.analyze(LOG_90, KB, LATEST);
  assert.ok(r, 'a diagnosis');
  assert.equal(ids(r)[0], 'gpu-device-not-available');
  assert.match(r.markdown, /finds the group of the GPU by itself/);
});

test('a log that already names the device GID gets the personal fix, not a generic one', () => {
  const log = LOG_90 + '\n[entrypoint] WARNING: /dev/dri/renderD128 exists but this container user cannot open it (uid=1000, groups=1001 1000).\n[entrypoint]   The device belongs to GID 105. Give the container the HOST\'s numeric GID:';
  const r = D.analyze(log, KB, LATEST);
  assert.match(r.markdown, /group_add: \["105"\]/);
  assert.equal(r.facts.gid, '105');
});

test('a closed GPU is solved by the new image first, the group number is only the way around it', () => {
  const log = '[entrypoint] WARNING: /dev/dri/renderD128 exists but this container user cannot open it (uid=1000, groups=1000).\n[entrypoint]   The device belongs to GID 105. Remove \'user:\' so that the container finds the group itself, or add';
  for (const lang of ['en', 'de']) {
    const text = D.analyze(log, KB, LATEST, lang).markdown;
    assert.ok(text.indexOf('docker compose pull') < text.indexOf('group_add: ["105"]'), text);
    assert.match(text, /`user:`/);
  }
});

test('the service-side warning text names the GID too (startup log wording)', () => {
  const log = '/dev/dri/renderD128 exists, but this container process (uid=1000, groups=[1000, 1001]) may not open it; the device is owned by GID [105]. Fix: give the container the HOST\'s numeric GID';
  const r = D.analyze(log, KB, LATEST);
  assert.equal(r.facts.gid, '105');
  assert.equal(ids(r)[0], 'gpu-device-not-available');
});

test('other known signatures map to the right entry', () => {
  const cases = [
    ['Video color metadata unavailable; realtime processing cannot be validated', 'realtime-standby'],
    ['AI service is busy (HTTP 429); waiting 4s before retry 2/6', 'service-busy'],
    ['Docker AI service did not produce an upscaled frame: HTTP 503 Busy', 'service-busy'],
    ['CUDA driver version is insufficient for CUDA runtime version', 'nvidia-error'],
    ['BUILD FAIL: ROCMExecutionProvider missing', 'amd-vulkan'],
    ['AMD ROCm GPU is not usable: no /dev/kfd in the container', 'amd-vulkan'],
    ['HIP failure 100: no ROCm-capable device is detected ; GPU=-1', 'amd-vulkan'],
    ['libamdhip64.so.7 => not found', 'amd-vulkan'],
    ["onnx_providers: ['AzureExecutionProvider', 'CPUExecutionProvider']", 'gpu-on-cpu'],
    ['sha256 mismatch for model realesrgan-x4', 'model-sha256-mismatch'],
  ];
  for (const [text, want] of cases) {
    const r = D.analyze(text, KB, LATEST);
    assert.ok(r, text);
    assert.ok(ids(r).includes(want), `${text} -> ${r && ids(r)} (wanted ${want})`);
  }
});

test('a ROCm log gets the AMD answer first, not the Intel render-group one', () => {
  const log = "Trying chain 2/3: ROCm\n*************** EP Error ***************\nEP Error rocm_call.cc HIP failure 100: no ROCm-capable device is detected\nFalling back to ['CPUExecutionProvider'] and retrying.";
  const r = D.analyze(log, KB, LATEST);
  assert.equal(ids(r)[0], 'amd-vulkan');
});

test('each GPU-device phrase is recognised on its own (not only inside the full #90 log)', () => {
  const alone = [
    '[ERROR] [OpenVINO] Device GPU is not available',
    "Falling back to ['CPUExecutionProvider'] and retrying.",
    'OpenVINO is running on the CPU device, NOT the GPU (see reason above)',
    'OpenVINO GPU is not usable: no /dev/dri render node in the container',
    'permission denied: /dev/dri/renderD128',
    'cannot open /dev/dri/renderD128',
    'The device belongs to GID 105. Give the container the HOST numeric GID',
  ];
  for (const text of alone) {
    const r = D.analyze(text, KB, LATEST);
    assert.ok(r, text);
    assert.equal(ids(r)[0], 'gpu-device-not-available', text);
  }
});

test('every KB entry id the signatures point at really exists', () => {
  const known = new Set(KB.entries.map(e => e.id));
  for (const id of D.signatureEntryIds()) assert.ok(known.has(id), 'unknown KB id in signatures: ' + id);
});

// ---- one answer that says what to do ---------------------------------------------------------
const Rules = (() => {
  const box = { window: {} };
  vm.runInNewContext(fs.readFileSync(path.join(root, 'log-rules.js'), 'utf8'), box);
  return box.window.LogRules;
})();

test('every rule is complete in both languages and points at things that exist', () => {
  const known = new Set(Rules.rules.map(r => r.id));
  assert.equal(known.size, Rules.rules.length, 'duplicate id');
  for (const rule of Rules.rules) {
    assert.ok(Rules.areas[rule.at], rule.id + ' area');
    assert.ok(!rule.check || Rules.checks[rule.check], rule.id + ' check');
    assert.ok(!rule.re.global, rule.id + ' must not keep state between texts');
    for (const id of rule.hides || []) assert.ok(known.has(id), rule.id + ' hides unknown ' + id);
    for (const [problem, cause, steps] of [rule.en, rule.de]) {
      assert.ok(problem && cause, rule.id);
      assert.ok(rule.ok ? !steps.length : steps.length >= 2, rule.id + ' steps');
    }
    assert.equal(rule.en[2].length, rule.de[2].length, rule.id + ' steps differ');
    // Commands and settings must be the same in both languages, apart from <placeholders>.
    const code = list => list.join(' ').match(/`[^`]+`/g)?.map(c => c.replace(/<[^>]+>/g, '<>')).sort().join() || '';
    assert.equal(code(rule.en[2]), code(rule.de[2]), rule.id + ' commands differ');
  }
});

// Lines from GitHub issues, Docker, Jellyfin, the service and the plugin -> the rule that must win.
const LINES = [
  ['gpu-lxc', '[entrypoint] WARNING: /dev/dri/renderD128 exists but this container user cannot open it (uid=1000, groups=1000).\n[entrypoint]   The GPU came without a group (GID 65534), as in an unprivileged LXC. Proxmox: replace its'],
  ['cap-drop', '[entrypoint] WARNING: this container may not switch to user 1000 (cap_drop: ALL?). Add to compose: user: "1000:1000"'],
  ['hdr', 'HDR output requires libx265 and a 10-bit pixel format.'],
  ['hdr', 'The comparison only works with SDR films.'],
  ['ffmpeg-encoder', '[ERR] Video processing failed: ffmpeg failed (exit code 218): [h264_nvenc @ 0x55] No capable devices found'],
  ['ffmpeg-exit', '[ERR] Queue job 4 failed: ffmpeg failed (exit code 1): something new'],
  ['write-denied', "[ERR] Video processing failed: Access to the path '/media/film_upscaled.mkv' is denied."],
  ['connection', '[WRN] AI service request /upscale failed (attempt 1): Connection refused (ai:5000)'],
  ['port-in-use', 'Error response from daemon: Bind for 0.0.0.0:5000 failed: port is already allocated'],
  ['tag-missing', 'Error response from daemon: manifest for kuscheltier/jellyfin-ai-upscaler:docker5-amd not found: manifest unknown'],
  ['wrong-cpu-arch', 'no matching manifest for linux/arm64/v8 in the manifest list entries'],
  ['nvidia-toolkit', 'docker: Error response from daemon: could not select device driver "" with capabilities: [[gpu]].'],
  ['no-dri-windows', 'error gathering device information while adding custom device "/dev/dri": no such file or directory'],
  ['disk-full', '[ERR] FFmpeg frame extraction failed: exit=228, stderr(tail)=[path]: No space left on device'],
  ['disk-full', '[ERR] Insufficient disk space. Need ~420GB, have 31GB'],
  ['gpu-memory', 'CUDA OOM at tile_size=128 and cannot reduce further (min=128). Giving up.'],
  ['ram', '"OOMKilled": true, "ExitCode": 137'],
  ['kfd-missing', 'AMD ROCm GPU is not usable: no /dev/kfd in the container - ROCm needs both devices'],
  ['dri-missing', 'OpenVINO GPU is not usable: no /dev/dri render node in the container - pass `devices`'],
  ['nvml-mismatch', 'Failed to initialize NVML: Driver/library version mismatch'],
  ['cuda-library', 'libcuda.so.1: cannot open shared object file: No such file or directory'],
  ['tensorrt', 'Failed to load library libonnxruntime_providers_tensorrt.so with error: libnvinfer.so.10: cannot open shared object file: No such file or directory\nFalling back to [\'CPUExecutionProvider\'] and retrying.'],
  ['wrong-image', "UserWarning: Specified provider 'OpenVINOExecutionProvider' is not in available provider names.Available providers: 'CUDAExecutionProvider, CPUExecutionProvider'"],
  ['intel-old-gpu', '[GPU] ProgramBuilder build failed!'],
  ['gpu-test-failed', '2026-12-22 | WARNING | GPU inference verification failed: runtime switched to CPU during test inference'],
  ['token-none', 'No API auth configured (no API_TOKEN env var and no managed tokens) — rejecting request.'],
  ['token-wrong', 'INFO:     172.17.0.1:53464 - "POST /models/load HTTP/1.1" 403 Forbidden'],
  ['localhost', '[WRN] AI Upscaler: Docker AI service not reachable at http://localhost:5000, aborting scan.'],
  ['dns', 'System.Net.Http.HttpRequestException: Name or service not known (jellyfin-ai-upscaler:5000)'],
  ['connection', '[ERR] HTTP error communicating with AI service at [address] (attempt 3)'],
  ['plugin-checksum', "The checksums didn't match while installing AI Upscaler, expected: x, got: y"],
  ['plugin-abi', 'System.MissingMethodException: Method not found: MediaBrowser.Controller.Library'],
  ['player-script', "[WRN] AI Upscaler: Cannot write to /usr/share/jellyfin/web (read-only): Access to the path '/usr/share/jellyfin/web/index.html' is denied."],
  ['model-type', 'Warmup failed: [ONNXRuntimeError] : 2 : INVALID_ARGUMENT : Unexpected input data type. Actual: (tensor(float16)) , expected: (tensor(float))'],
  ['model-size', 'Frame upscale failed: [ONNXRuntimeError] : 2 : INVALID_ARGUMENT : Got invalid dimensions for input: input index: 2 Got: 180 Expected: 256'],
  ['ncnn-image', 'ncnn is not installed; only the Vulkan image (docker7-vulkan) ships it'],
  ['no-model', '{"detail":"No model loaded. Please load a model first."}'],
  ['outside-library', '[WRN] ProcessVideo rejected: input path is outside every media library'],
  ['ffmpeg-input', '[path]: Invalid data found when processing input'],
  ['ffmpeg-encoder', 'Cannot load libcuda.so.1\nError while opening encoder for output stream'],
  ['webgpu', 'AI Upscaler RT/WebGPU: requestAdapter() returned null.'],
  ['too-slow', 'AI Upscaler RT/WebGPU: 30 consecutive slow frames - hardware too weak. Stopping.'],
];
test('each known line gives one main problem with proof, place, steps and a language', () => {
  for (const [want, line] of LINES) {
    const de = D.analyze(line, KB, LATEST, 'de'), en = D.analyze(line, KB, LATEST, 'en');
    assert.ok(de && en, line);
    assert.equal(de.rules[0], want, line);
    assert.match(de.markdown, /^\*\*Problem: [\s\S]*\*\*Wo:\*\* [\s\S]*\*\*Ursache:\*\* [\s\S]*Beweis in deinem Log[\s\S]*Das musst du tun:\*\*\n1\. /, want);
    assert.match(en.markdown, /^\*\*Problem: [\s\S]*\*\*Where:\*\* [\s\S]*\*\*Cause:\*\* [\s\S]*Proof in your log[\s\S]*Do this:\*\*\n1\. /, want);
    assert.ok(de.known && !/\{gid|undefined/.test(de.markdown + en.markdown), want);
  }
});

test('the cause wins over its consequences and harmless lines never become the problem', () => {
  const log = [
    '[2026-12-20 20:39:27] [WRN] StaticFileMiddleware: The WebRootPath was not found: "/wwwroot".',
    '2026-12-20 20:39:28 | WARNING | [entrypoint] /dev/dri/renderD128 exists but this container user cannot open it. The device belongs to GID 992.',
    '2026-12-20 20:39:29 | ERROR | [OpenVINO] Device GPU is not available',
    "Falling back to ['CPUExecutionProvider'] and retrying."].join('\n');
  const r = D.analyze(log, KB, LATEST, 'de');
  assert.equal(r.rules.filter(id => id !== 'webroot').join(), 'gpu-group');
  assert.match(r.markdown, /group_add: \["992"\]/);
  const calm = D.analyze(log.split('\n')[0] + '\n[2026-12-20 20:39:28] [INF] started', KB, LATEST, 'en');
  assert.match(calm.markdown, /^\*\*No blocking error/);
});

test('a healthy service start is reported as healthy, with the working GPU', () => {
  const log = `[entrypoint]  Backend:     vulkan-or-intel
2026-12-22 00:32:41,198 | INFO | Intel GPU: clinfo platforms:
2026-12-22 00:32:41,235 | INFO | FP16 auto: no CUDA/TensorRT provider, disabling FP16
2026-12-22 00:32:41,236 | INFO | ncnn-Vulkan Available: False
2026-12-22 00:32:41,854 | INFO | GPU device ID: 0, SKIP_TENSORRT: True
2026-12-22 00:32:45,696 | INFO | Session created with providers: ['OpenVINOExecutionProvider', 'CPUExecutionProvider']
2026-12-22 00:32:50,696 | INFO | GPU inference verification passed (OpenVINOExecutionProvider) input_shape=[1, 3, 256, 256]
INFO:     172.17.0.1:53464 - "POST /models/load HTTP/1.1" 200 OK`;
  const r = D.analyze(log, KB, LATEST, 'de');
  assert.match(r.markdown, /steht kein Fehler[\s\S]*GPU, OpenVINO/);
  assert.deepEqual([...r.rules], []);
});

test('an unknown error is admitted, with the first suspicious line', () => {
  const r = D.analyze('2026-12-22 10:00:00 | INFO | ok\n2026-12-22 10:00:01 | ERROR | Frobnicator exploded: 17\n2026-12-22 10:00:02 | ERROR | later', KB, LATEST, 'en');
  assert.equal(r.known, false);
  assert.match(r.markdown, /not in the list[\s\S]*Frobnicator exploded: 17/);
});

test('the answer follows the language of the person, not of the log', () => {
  assert.equal(D.human('Warum geht das nicht?\n[12:00:00] [ERR] Connection refused with error').trim(), 'Warum geht das nicht?');
});

// ---- /doctor ---------------------------------------------------------------------------------
const DOCTOR = {
  version: '1.8.3.36', backend: 'intel', overall: 'fail',
  checks: [
    { check: 'backend', status: 'ok', detail: 'detected backend: intel', fix: null },
    { check: 'gpu_provider_active', status: 'fail', detail: 'GPU device present ...', fix: 'GPU runtime failed to initialise -- almost always a HOST driver/toolkit version mismatch' },
    { check: 'device_passthrough', status: 'ok', detail: '/dev/dri renderD*=True', fix: null },
    { check: 'gpu_device_access', status: 'fail', detail: '/dev/dri/renderD128 gid=105 mode=0o660 accessible=False',
      fix: '/dev/dri/renderD128 exists, but ... Fix: give the container the HOST\'s numeric GID - compose `group_add: ["105"]`' },
    { check: 'api_token', status: 'warn', detail: 'API_TOKEN not set', fix: 'Set `API_TOKEN=disable` for a trusted LAN' },
  ],
};

test('pasted /doctor JSON -> every failing check with its own fix, the most specific one first', () => {
  const r = D.analyze(JSON.stringify(DOCTOR, null, 2), KB, LATEST);
  assert.ok(r); assert.equal(r.kind, 'doctor');
  assert.match(r.markdown, /gpu_device_access/);
  assert.match(r.markdown, /group_add: \["105"\]/);
  assert.match(r.markdown, /api_token/i);
  // the generic "driver mismatch" advice would mislead here; it must come AFTER the device-access fix
  assert.ok(r.markdown.indexOf('gpu_device_access') < r.markdown.indexOf('gpu_provider_active'));
  assert.equal(r.facts.gid, '105');
});

test('/doctor JSON with surrounding text (curl command, trailing prompt) still parses', () => {
  const text = '$ curl http://nas:5000/doctor\n' + JSON.stringify(DOCTOR) + '\nroot@nas:~#';
  assert.equal(D.analyze(text, KB, LATEST).kind, 'doctor');
});

test('a healthy /doctor says so instead of inventing problems', () => {
  const ok = { version: '1.8.3.36', backend: 'nvidia', overall: 'ok', checks: [{ check: 'backend', status: 'ok', detail: 'x', fix: null }] };
  const r = D.analyze(JSON.stringify(ok), KB, LATEST);
  assert.equal(r.kind, 'doctor');
  assert.match(r.markdown, /no problems|all checks passed|healthy/i);
  assert.doesNotMatch(r.markdown, /\bfix\b/i);
});

test('truncated or malformed JSON does not throw and is not mistaken for a diagnosis', () => {
  assert.doesNotThrow(() => D.analyze('{"overall": "fail", "checks": [ {"check": "x"', KB, LATEST));
  assert.equal(D.analyze('{"unrelated": true}', KB, LATEST), null);
});

// ---- /status and /gpu-verify -------------------------------------------------------------------
test('/status with using_gpu false and a reason -> shows the reason', () => {
  const st = { status: 'running', version: '1.8.3.36', using_gpu: false, available_providers: ['OpenVINOExecutionProvider', 'CPUExecutionProvider'],
    gpu_unavailable_reason: '/dev/dri/renderD128 exists, but ... the device is owned by GID [105]. Fix: group_add: ["105"]' };
  const r = D.analyze(JSON.stringify(st), KB, LATEST);
  assert.equal(r.kind, 'status');
  assert.match(r.markdown, /group_add: \["105"\]/);
});

test('/gpu-verify with an unopenable render node -> numeric GID fix', () => {
  const gv = { onnx_providers: ['OpenVINOExecutionProvider', 'CPUExecutionProvider'], active_providers: ['OpenVINOExecutionProvider', 'CPUExecutionProvider'],
    using_gpu: false, gpu_requested: false, render_nodes: [{ path: '/dev/dri/renderD128', gid: 105, mode: '0o660', accessible: false }] };
  const r = D.analyze(JSON.stringify(gv), KB, LATEST);
  assert.equal(r.kind, 'gpu-verify');
  assert.match(r.markdown, /group_add: \["105"\]/);
});

test('/gpu-verify with only Azure+CPU providers -> wrong image, not a permission problem', () => {
  const gv = { onnx_providers: ['AzureExecutionProvider', 'CPUExecutionProvider'], active_providers: ['CPUExecutionProvider'], using_gpu: false };
  const r = D.analyze(JSON.stringify(gv), KB, LATEST);
  assert.ok(ids(r).includes('gpu-on-cpu'));
  assert.doesNotMatch(r.markdown, /group_add/);
});

test('/health with the circuit breaker open -> the service-busy entry', () => {
  const r = D.analyze(JSON.stringify({ status: 'degraded', model_loaded: true, circuit_open: true }), KB, LATEST);
  assert.equal(r.kind, 'health');
  assert.ok(ids(r).includes('service-busy'));
});

// ---- version awareness ---------------------------------------------------------------------------
test('an older version in the pasted text triggers an update hint with the installed version named', () => {
  const r = D.analyze('AI Upscaler v1.8.3.30 starting\n' + LOG_90, KB, LATEST);
  assert.match(r.markdown, /1\.8\.3\.30/);
  assert.match(r.markdown, /1\.8\.3\.36/);
  assert.match(r.markdown, /update/i);
});

test('the current version produces no update hint', () => {
  const r = D.analyze('AI Upscaler v1.8.3.36 starting\n' + LOG_90, KB, LATEST);
  assert.doesNotMatch(r.markdown, /newer version|update first/i);
});

test('no update hint when the latest version is unknown (feed not loaded)', () => {
  const r = D.analyze('AI Upscaler v1.8.3.30 starting\n' + LOG_90, KB, null);
  assert.doesNotMatch(r.markdown, /newer version|update first/i);
});

test('output is bounded: a huge pasted log does not produce a huge answer', () => {
  const big = LOG_90 + '\n' + 'noise line with error text\n'.repeat(5000);
  const r = D.analyze(big, KB, LATEST);
  assert.ok(r.markdown.length < 4000, 'markdown length ' + r.markdown.length);
});
