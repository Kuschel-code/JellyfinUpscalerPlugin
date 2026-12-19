const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const html = fs.readFileSync(path.join(__dirname, '../Configuration/configurationpage.html'), 'utf8');
const script = html.match(/<script type="text\/javascript">([\s\S]*)<\/script>/)[1];
const end = script.lastIndexOf('})();');

function harness() {
    const calls = [], nodes = {}, copied = [], files = [];
    function element() {
        let value = '';
        return {get value() { return value; }, set value(v) { value = String(v); }, checked: false, children: [], options: [], textContent: '',
            appendChild(child) { this.children.push(child); this.options.push(child); },
            click() { files.push(this.download); }};
    }
    for (const [, id] of html.matchAll(/\bid="([^"]+)"/g)) nodes[id] = element();
    const page = {querySelector: selector => nodes[selector.slice(1)] || null};
    const wizard = key => nodes['wiz-' + key];
    const current = {id: 'realesrgan-x4', type: 'onnx', category: 'realesrgan', loaded: true,
        available: true, downloaded: true, custom: false, scale: [4]};
    const gpu = {gpu_requested: true, using_gpu: false, active_providers: ['CPUExecutionProvider'],
        onnx_providers: ['ROCMExecutionProvider', 'CPUExecutionProvider'], inference_test: {status: 'ok'},
        render_nodes: [{gid: 992, accessible: false}]};
    const timing = {model: current.id, input_size: '64x64', scale: 4, fps: 12.5, avg_time_ms: 80,
        using_gpu: false, username: 'secret', service_url: 'private', gpu_name: 'serial'};
    const responses = {
        models: {models: [current]}, recommend: {recommended_model: current.id, recommended_scale: 4},
        'service-health': {Available: true, LatencyMs: 42}, 'gpu-verify': gpu,
        gpus: {gpus: [{type: 'amd', name: 'AMD Radeon'}]}, 'model-benchmark': timing
    };
    wizard('target').value = 'auto';
    nodes.EnableAutoModelSelection.checked = nodes.DashboardAutoMode.checked = true;
    nodes.Model.options = [{value: current.id}];
    nodes.Model.value = 'fsrcnn-x2';
    nodes.ScaleFactor.value = '2';
    const sandbox = {console, _aiUpscalerLoaded: true, confirm: () => false,
        document: {addEventListener() {}, createElement: element, querySelector: () => null},
        ApiClient: {getUrl: url => url, ajax: async ({url, type}) => {
            calls.push([type, url]); return responses[url.slice('Upscaler/'.length)];
        }},
        navigator: {clipboard: {writeText: async text => copied.push(text)}},
        URL: {createObjectURL: () => 'blob:local'}, Blob, setTimeout() {},
        models: responses.models.models, page};
    sandbox.window = sandbox;
    vm.runInNewContext(script.slice(0, end) + 'modelsData = models; initWizard(page); initWizard(page);' + script.slice(end), sandbox);
    return {wizard, nodes, calls, responses, current, gpu, timing, sandbox, copied, files,
        diagnostic: () => wizard('diagnostics').children.map(li => li.textContent).join(' ')};
}

test('wizard checks only on demand and suggests ROCm device permissions without reporting a GPU success', async () => {
    const h = harness();
    assert.deepEqual(h.calls, []);
    await h.wizard('check').onclick();
    assert.match(h.wizard('health').textContent, /42 ms/);
    assert.match(h.diagnostic(), /CPU fallback/);
    assert.match(h.diagnostic(), /992.*group_add/);
    assert.match(h.diagnostic(), /\/dev\/kfd/);
    assert.doesNotMatch(h.diagnostic(), /reported active/);
    assert.equal(h.nodes.Model.value, 'fsrcnn-x2');
    h.wizard('apply').onclick();
    assert.equal(h.nodes.EnableAutoModelSelection.checked, true);
    h.sandbox.confirm = () => true;
    h.wizard('apply').onclick();
    assert.equal(h.nodes.Model.value, h.current.id);
    assert.equal(h.nodes.ScaleFactor.value, '4');
    assert.equal(h.nodes.EnableAutoModelSelection.checked, false);
    assert.equal(h.nodes.DashboardAutoMode.checked, false);
    assert.ok(h.calls.every(([method]) => method === 'GET'));
    assert.equal(h.calls.length, 5);
});

test('ROCm success requires a loaded model, a GPU signal and a passed inference test', async () => {
    for (const [loaded, status, active] of [[false, 'ok', false], [true, 'failed', false], [true, 'ok', true]]) {
        const h = harness();
        Object.assign(h.gpu, {using_gpu: true, active_providers: ['ROCMExecutionProvider'], render_nodes: [], inference_test: {status}});
        h.current.loaded = loaded;
        await h.wizard('check').onclick();
        assert.equal(h.diagnostic().includes('AMD ROCm reported active'), active);
    }
});

test('Vulkan selected on AMD is distinct from an ONNX test and ROCm repair', async () => {
    const h = harness();
    Object.assign(h.current, {type: 'ncnn', id: 'ncnn-realesrgan-x4'});
    h.gpu.active_providers = ['VulkanComputeProvider'];
    h.gpu.inference_test.status = 'no_model_loaded';
    await h.wizard('check').onclick();
    assert.match(h.diagnostic(), /Vulkan \/ ncnn selected/);
    assert.doesNotMatch(h.diagnostic(), /CPU fallback|AMD ROCm|reported active/);
});

test('offline service, embedded fallback catalog and stale choices cannot overwrite settings', async () => {
    const offline = harness();
    offline.responses['service-health'] = {available: false};
    await offline.wizard('check').onclick();
    assert.equal(offline.calls.length, 1);
    assert.equal(offline.wizard('apply').disabled, true);
    const fallback = harness();
    Object.assign(fallback.current, {downloaded: false, loaded: false});
    await fallback.wizard('check').onclick();
    assert.equal(fallback.wizard('apply').disabled, true);
    const h = harness();
    await h.wizard('check').onclick();
    h.sandbox.confirm = () => true;
    h.nodes.Model.value = 'espcn-x3';
    h.wizard('apply').onclick();
    assert.equal(h.nodes.Model.value, 'espcn-x3');
});

test('benchmark previews only allowlisted fields, with separate copy and download actions', async () => {
    const h = harness();
    await h.wizard('measure').onclick();
    assert.deepEqual(h.calls, [['GET', 'Upscaler/models'], ['GET', 'Upscaler/model-benchmark']]);
    assert.deepEqual(h.copied, []);
    assert.deepEqual(h.files, []);
    const json = h.wizard('json').value;
    assert.deepEqual(JSON.parse(json), {schema: 'jellyfin-upscaler-benchmark-v1', model: 'realesrgan-x4',
        input_size: '64x64', scale: 4, samples: 5, avg_time_ms: 80, fps: 12.5, using_gpu: false});
    await h.wizard('copy').onclick();
    h.wizard('download').onclick();
    assert.deepEqual(h.copied, [json]);
    assert.deepEqual(h.files, ['jellyfin-upscaler-benchmark.json']);
    assert.equal(h.calls.length, 2);
});

test('benchmark blocks custom IDs, stale results and invalid timings', async () => {
    for (const bad of [{custom: true}, {id: 'private-model'}, {loaded: false}]) {
        const h = harness();
        Object.assign(h.current, bad);
        await h.wizard('measure').onclick();
        assert.equal(h.calls.length, 1);
        assert.equal(h.wizard('export').hidden, true);
    }
    for (const bad of [{fps: Infinity}, {avg_time_ms: -1}, {input_size: 'private'}, {model: 'fsrcnn-x2'}, {error: 'failed'}]) {
        const h = harness();
        await h.wizard('measure').onclick();
        Object.assign(h.timing, bad);
        await h.wizard('measure').onclick();
        assert.equal(h.wizard('json').value, '');
        assert.equal(h.wizard('export').hidden, true);
    }
});

test('CoreML and Windows DirectML take precedence over Linux device advice', async () => {
    for (const [provider, title, instruction] of [
        ['CoreMLExecutionProvider', 'Apple CoreML', /arm64 Python.*Docker on macOS uses the CPU/],
        ['DmlExecutionProvider', 'Windows DirectML', /DirectX 12.*DmlExecutionProvider.*automatically/]
    ]) {
        const h = harness();
        h.gpu.onnx_providers = [provider, 'CPUExecutionProvider'];
        await h.wizard('check').onclick();
        assert.match(h.diagnostic(), instruction);
        assert.doesNotMatch(h.diagnostic(), /group_add|\/dev\/kfd|reported active/);
        const live = harness();
        Object.assign(live.gpu, {using_gpu: true, active_providers: [provider], onnx_providers: [provider]});
        await live.wizard('check').onclick();
        assert.ok(live.diagnostic().includes(title + ' reported active'));
        assert.doesNotMatch(live.diagnostic(), instruction);
    }
});

test('live OpenCV scalar scales and camelCase health work without a GPU or a model switch', async () => {
    const h = harness();
    Object.assign(h.current, {id: 'fsrcnn-x2', type: 'pb', category: 'fast', scale: 2});
    h.responses['service-health'] = {available: true, latencyMs: 8};
    h.responses.recommend = {recommended_model: 'fsrcnn-x2', recommended_scale: 2};
    Object.assign(h.timing, {model: 'fsrcnn-x2', scale: 2, input_size: '256x256', fps: 11.36, avg_time_ms: 88});
    h.nodes.Model.options = [{value: 'fsrcnn-x2'}];
    h.wizard('target').value = 'cpu';
    await h.wizard('check').onclick();
    assert.match(h.wizard('health').textContent, /8 ms/);
    assert.match(h.wizard('choice').textContent, /fsrcnn-x2 · 2×/);
    assert.doesNotMatch(h.diagnostic(), /group_add|\/dev\/kfd/);
    await h.wizard('measure').onclick();
    assert.equal(JSON.parse(h.wizard('json').value).model, 'fsrcnn-x2');
});
