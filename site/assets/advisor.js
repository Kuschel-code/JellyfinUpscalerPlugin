(function () {
  'use strict';
  function suggest({ os, install, service = 'docker', gpu, vram, content, resolution }) {
    const height = Number(resolution);
    const memory = Number(vram);
    const anime = content === 'anime';
    const native = service === 'native';
    const network = native ? (install === 'docker' ?
      'A Jellyfin in a container cannot reach a service that runs without Docker on the same machine. Use the Docker image in that case.' :
      'Enter http://127.0.0.1:5000 and the token the installer created.') :
      install === 'docker' ? 'Put the service into the same Docker network as Jellyfin.' :
      'Jellyfin and the service talk over a port on this machine.';
    let backend = gpu;
    const notes = [];
    if (native) {
      backend = os === 'mac' ? 'CoreML' : os === 'windows' && gpu !== 'cpu' ? 'DirectML' : 'cpu';
      if (backend === 'CoreML') notes.push('The installer chooses Core ML if Python is the arm64 version.');
      else if (backend === 'DirectML') notes.push('Start the Windows installer with -Backend directml. It works with every DirectX 12 card and a current driver.');
      else if (os === 'windows') notes.push('With a DirectX 12 graphics card choose it above, then DirectML is used.');
      else notes.push('Without Docker the service calculates on the processor on Linux. For a graphics card choose Docker.');
    } else if (os === 'mac') {
      backend = 'apple';
      notes.push('Docker on a Mac cannot use the graphics chip. Without Docker it can.');
    } else if (os === 'windows' && gpu !== 'cpu') {
      if (gpu === 'nvidia') notes.push('Docker Desktop passes NVIDIA cards on. Without Docker it works as well.');
      else {
        backend = 'cpu';
        notes.push('Docker on Windows cannot use this card with this command. Run the service without Docker, then it can.');
      }
    }
    const cpu = backend === 'cpu' || backend === 'apple';
    const vulkan = backend === 'vulkan';
    if (backend === 'amd') notes.push('If ROCm does not start with your card, use the Vulkan image.');
    if (backend === 'intel') notes.push('Graphics before Iris Xe are about as fast as the processor next to them.');
    if (vulkan) notes.push('Only the models that start with ncnn- use the graphics card in this image.');
    const constrained = cpu || memory < 6 || height >= 1080;
    const small = vulkan && constrained;
    const scale = vulkan && !small ? 4 : 2;
    const quality = small ? 'ncnn-animevideo-x2' : vulkan ? (anime ? 'ncnn-realesrgan-anime-x4' : 'ncnn-realesrgan-x4') :
      (anime ? 'apisr-anime-x2' : 'realesrgan-x2-plus');
    const lighter = cpu ? 'fsrcnn-x2' : 'nomosuni-compact-x2';
    const primary = vulkan || !constrained ? quality : lighter;
    const alternative = vulkan ? 'fsrcnn-x2' : (primary === quality ? lighter : quality);
    const tag = native ? null : 'docker7' + (backend === 'nvidia' ? '' : '-' + backend);
    const skip = height >= 2160 || (vulkan && height * scale > 2160);
    if (constrained) notes.push('Let the server upscale films in advance. During playback use Lanczos or Anime4K, which run on the device that plays.');
    if (skip) notes.push('This film is large enough. Keep the original.');
    return {
      settings: { backend, dockerTag: tag, model: primary, scale, outputHeight: height * scale, concurrentJobs: 1,
        mode: skip ? 'original' : 'test-clip', network },
      reasoning: notes,
      comparison: { backend: vulkan ? 'cpu' : backend, model: alternative, scale: vulkan ? 2 : scale,
        dockerTag: vulkan ? 'docker7-cpu' : tag,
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
    const query = new URLSearchParams({ backend: advice.settings.backend,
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
      model.textContent = (config.dockerTag || 'Without Docker · ' + config.backend) + '  /  ' + config.model + '  ·  ' + config.scale + '×';
      section.append(heading, model);
      for (const text of lines) {
        const p = document.createElement('p');
        p.textContent = text;
        section.append(p);
      }
      results.append(section);
    }
    entry(advice.settings.mode === 'original' ? 'Keep original playback' : 'First test', advice.settings,
      [advice.settings.network, 'The result is ' + advice.settings.outputHeight + 'p.', ...advice.reasoning]);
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
