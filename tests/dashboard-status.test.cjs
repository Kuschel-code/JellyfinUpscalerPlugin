const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const html = fs.readFileSync(require.resolve('../Configuration/configurationpage.html'), 'utf8');

function dashboard() {
    const nodes = {};
    const page = { querySelector: id => nodes[id] ??= { value: '' } };
    const pending = [];
    const context = vm.createContext({ esc: String, ApiClient: {
        getUrl: url => url,
        ajax: () => new Promise((resolve, reject) => pending.push({ resolve, reject }))
    }});
    for (const [start, end] of [['var _preupscaledPage', '// Delegated video enqueue'], ['function refreshSystem(page)', '// ===== MODELS']]) {
        vm.runInContext(html.slice(html.indexOf(start), html.indexOf(end, html.indexOf(start))), context);
    }
    return { nodes, page, pending, context };
}
const tick = () => new Promise(resolve => setImmediate(resolve));

test('System uses active GPU state even when the provider list alone is ambiguous', async () => {
    const { nodes, page, pending, context } = dashboard();
    for (const [hardware, expected] of [
        [{ usingGpu: true, availableProviders: ['ROCMExecutionProvider'] }, 'GPU active'],
        [{ UsingGpu: false, AvailableProviders: ['OpenVINOExecutionProvider'] }, 'CPU mode'],
        [{ serviceAvailable: false }, 'Service unavailable'],
        [{ availableProviders: ['CUDAExecutionProvider'] }, 'Unknown']
    ]) {
        context.refreshSystem(page);
        pending.shift().resolve({ hardware, system: { processorCount: 8, architecture: 'X64', isContainer: false } });
        await tick();
        assert.equal(nodes['#hw-gpu'].textContent, expected);
        assert.equal(nodes['#hw-cpu'].textContent, '8 Cores (X64)');
        assert.equal(nodes['#hw-container'].textContent, 'No');
        assert.equal(nodes['#hw-providers'].textContent, (hardware.availableProviders || hardware.AvailableProviders || ['-'])[0]);
    }
});

test('older searches and failures cannot replace the newest library page', async () => {
    const { nodes, page, pending, context } = dashboard();
    for (let n = 1; n <= 3; n++) context.refreshPreUpscaled(page, n);
    pending[2].resolve({ success: true, page: 1, totalPages: 1, filteredTotal: 1, pageSize: 25,
        unknownCount: 1, items: [{ name: 'Film', status: 'Unknown', resolution: 'Unknown' }] });
    await tick();
    pending[0].resolve({ success: true, items: [], page: 2, unknownCount: 0 });
    pending[1].reject(new Error('old error'));
    await tick();
    assert.equal(context._preupscaledPage, 1);
    assert.equal(nodes['#stat-preupscaled-unknown'].textContent, 1);
    assert.match(nodes['#preupscaled-tbody'].innerHTML, /Unknown resolution/);
    assert.doesNotMatch(nodes['#preupscaled-tbody'].innerHTML, /enqueue-video/);
});

test('sidebar reads the Jellyfin 12 benchmark payload and distinguishes service availability', async () => {
    const source = fs.readFileSync(require.resolve('../Configuration/sidebar-upscaler.js'), 'utf8');
    const nodes = {};
    const document = { getElementById: id => id === 'suggestedFilterRow' ? null : nodes[id] ??= { style: {} } };
    const responses = {
        'Upscaler/hardware-benchmark': { success: true, hardware: { CpuCores: 4, UsingGpu: true,
            AvailableProviders: ['ROCMExecutionProvider'] }, system: { Platform: 'Linux' },
            recommendations: { RecommendedModel: 'actual-model', Reason: 'test' } },
        'Upscaler/service-health': { success: true, available: false }
    };
    const ApiClient = { getUrl: url => url, getJSON: async url => responses[url] };
    const context = vm.createContext({ window: { ApiClient }, ApiClient, document, console });
    vm.runInContext(source.slice(source.indexOf('function gpuStatus('), source.indexOf('function startLiveMonitoring(')), context);
    context.loadSystemInfo();
    await tick();
    assert.equal(nodes.gpuInfo.textContent, 'GPU active');
    assert.equal(nodes.providersInfo.textContent, 'ROCMExecutionProvider');
    assert.equal(nodes.cpuInfo.textContent, '4 Cores');
    assert.equal(nodes.recommendedModel.textContent, 'actual-model');
    assert.equal(nodes.serviceInfo.textContent, 'Unavailable');
});
