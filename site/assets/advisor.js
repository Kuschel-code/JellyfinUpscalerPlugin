(function () {
  'use strict';
  function suggest({ os, install, service = 'docker', channel = 'stable', gpu, vram, content, resolution }) {
    const height = Number(resolution);
    const memory = Number(vram);
    const anime = content === 'anime';
    const native = service === 'native';
    const network = native ? (install === 'docker' ?
      'Jellyfin in Docker cannot reach the native host service through its own loopback. Arrange a protected connection first, or run both on one private Docker network.' :
      'Use http://127.0.0.1:5000 and the private token created by the native installer on the same host.') :
      install === 'docker' ? 'Share a private Docker network with Jellyfin.' :
      'Use a loopback port on the same host as Jellyfin.';
    let backend = gpu;
    const notes = [];
    if (native) {
      backend = os === 'mac' ? 'CoreML' : os === 'windows' && gpu !== 'cpu' ? 'DirectML' : 'cpu';
      if (backend === 'CoreML') notes.push('Use the native macOS installer with arm64 Python for CoreML on Apple Silicon. Translated x64 Python selects CPU.');
      else if (backend === 'DirectML') notes.push('Choose the DirectML backend in the Windows x64 installer. Check for DirectX 12, compatible drivers and the Visual C++ x64 runtime.');
      else if (os === 'windows') notes.push('Windows native CPU selected. Choose a GPU above for DirectML on a supported DirectX 12 device.');
      else notes.push('The Linux native installer uses CPU. Choose Docker for the GPU variants in this guide.');
    } else if (os === 'mac') {
      backend = 'apple';
      notes.push('Apple Silicon Docker uses CPU. Core ML needs a separate native setup.');
    } else if (os === 'windows' && gpu !== 'cpu') {
      if (gpu === 'nvidia') notes.push('CUDA requires a working GPU container runtime under WSL2. If unavailable, start with the CPU image.');
      else {
        backend = 'cpu';
        notes.push('The Linux device commands in this guide need a Linux host. Start with Docker CPU on Windows.');
      }
    }
    const cpu = backend === 'cpu' || backend === 'apple';
    const vulkan = backend === 'vulkan';
    if (backend === 'amd') notes.push('Confirm a supported ROCm runtime and ROCMExecutionProvider after loading an ONNX model. Try Vulkan with an ncnn model if the runtime fails.');
    if (backend === 'intel') notes.push('Check the OpenVINO device after loading the model. Shared memory does not guarantee GPU inference.');
    if (vulkan) notes.push('The service downloads the model. Only ncnn models use the GPU in the Vulkan image. Check /status after loading.');
    const constrained = cpu || memory < 6 || height >= 1080;
    const small = vulkan && constrained;
    const scale = vulkan && !small ? 4 : 2;
    const quality = small ? 'ncnn-animevideo-x2' : vulkan ? (anime ? 'ncnn-realesrgan-anime-x4' : 'ncnn-realesrgan-x4') :
      (anime ? 'apisr-anime-x2' : 'realesrgan-x2-plus');
    const lighter = cpu ? 'fsrcnn-x2' : 'nomosuni-compact-x2';
    const primary = vulkan || !constrained ? quality : lighter;
    const alternative = vulkan ? 'fsrcnn-x2' : (primary === quality ? lighter : quality);
    const prefix = channel === 'alpha5' ? 'rc-v1.8.3.42' : 'docker7';
    const tag = native ? null : prefix + (backend === 'nvidia' ? '' : '-' + backend);
    const skip = height >= 2160 || (vulkan && height * scale > 2160);
    if (constrained) notes.push('Use a short batch job first. Larger frames and limited memory can make playback fall behind.');
    if (skip) notes.push('At this resolution, keep the original for playback. The model below is an optional offline test.');
    return {
      settings: { backend, dockerTag: tag, model: primary, scale, outputHeight: height * scale, concurrentJobs: 1,
        mode: skip ? 'original' : 'test-clip', network },
      reasoning: notes,
      comparison: { backend: vulkan ? 'cpu' : backend, model: alternative, scale: vulkan ? 2 : scale,
        dockerTag: vulkan ? prefix + '-cpu' : tag,
        tradeoff: vulkan ? 'A fallback on the CPU. Switch images for this test.' :
          primary === quality ? 'Try the compact model if processing time or memory use is too high.' :
          anime ? 'Try a model trained for animation. Compare line edges and motion on the same clip.' :
            'Try a heavier model for texture detail. Watch for ringing and longer processing times.' }
    };
  }
  if (typeof module !== 'undefined') { module.exports = { suggest }; return; }
  const options = document.getElementById('advisor-options');
  const results = document.getElementById('advisor-results');
  const save = document.getElementById('advisor-save');
  let snapshot;
  function show() {
    const inputs = {};
    options.querySelectorAll('select').forEach(el => { inputs[el.id.slice(8)] = el.value; });
    const advice = suggest(inputs);
    document.getElementById('advisor-docker').hidden = inputs.service === 'native';
    document.getElementById('channel-label').hidden = inputs.service === 'native';
    const query = new URLSearchParams({ backend: advice.settings.backend, channel: inputs.channel,
      connection: inputs.install === 'docker' ? 'shared' : 'local' });
    document.getElementById('advisor-docker').href = 'hardware.html?' + query + '#configurator';
    snapshot = { format: 'upscaler-setup-notes-v1', inputs, ...advice };
    results.replaceChildren();
    function entry(title, config, lines) {
      const section = document.createElement('section');
      section.className = 'advisor-result';
      const heading = document.createElement('h2');
      heading.textContent = title;
      const model = document.createElement('code');
      model.textContent = (config.dockerTag || 'Native · ' + config.backend) + '  /  ' + config.model + '  ·  ' + config.scale + '×';
      section.append(heading, model);
      for (const text of lines) {
        const p = document.createElement('p');
        p.textContent = text;
        section.append(p);
      }
      results.append(section);
    }
    entry(advice.settings.mode === 'original' ? 'Keep original playback' : 'First test', advice.settings,
      [advice.settings.network, 'Native model output is ' + advice.settings.outputHeight + 'p at this input height.', ...advice.reasoning]);
    entry('Compare with', advice.comparison, [advice.comparison.tradeoff]);
    save.disabled = false;
  }
  options.addEventListener('change', show);
  save.addEventListener('click', () => {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([JSON.stringify(snapshot, null, 2)], { type: 'application/json' }));
    link.download = 'upscaler-setup-notes.json';
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
  });
  show();
})();
