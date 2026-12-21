(function () {
  'use strict';
  const options = {
    cpu: 'CPU inference. Try a small 2× model such as FSRCNN on a short clip first.',
    nvidia: 'Install the NVIDIA Container Toolkit on the host. Verify CUDAExecutionProvider after loading an ONNX model.',
    intel: 'Use a Linux Intel graphics driver and an OpenVINO-compatible model. Confirm GPU use during inference.',
    amd: 'Use a supported Linux ROCm stack. Check /dev/kfd and your render node before starting. Confirm ROCMExecutionProvider and using_gpu after loading an ONNX model.',
    vulkan: 'Use a working Linux Vulkan driver and an ncnn model with its .param and .bin files. Verify model_type is ncnn and check GPU activity. This path does not require ROCm.',
    apple: 'The ARM64 Docker image runs on CPU. Apple GPU acceleration via Core ML requires a native setup.',
    converter: 'Opt-in model conversion. Only convert trusted checkpoints. Keep the converter isolated from untrusted clients.'
  };
  function configure({ backend, network, port, shared, node, channel = 'stable' }) {
    if (!Object.hasOwn(options, backend)) throw new Error('Select a backend.');
    if (!['stable', 'alpha5'].includes(channel)) throw new Error('Select an image channel.');
    const alpha = channel === 'alpha5';
    const suffix = alpha ? '-alpha5' : '';
    const name = 'jellyfin-ai-upscaler' + suffix;
    const tag = alpha ? 'rc-v1.8.3.42' : 'docker7';
    const args = ['docker run -d --name ' + name];
    if (shared) {
      if (!/^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,62}$/.test(network) || /^(host|none|bridge|default)$/i.test(network))
        throw new Error('Enter an existing user-defined Docker network name. Use letters, digits, dots, underscores or hyphens.');
      args.push('--network ' + network);
    } else {
      if (!/^[1-9]\d{3,4}$/.test(port) || Number(port) < 1024 || Number(port) > 65535)
        throw new Error('Use an unprivileged host port from 1024 to 65535.');
      args.push('-p 127.0.0.1:' + port + ':5000');
    }
    function device(path) {
      args.push('--device=' + path + ' --group-add "$(stat -c %g ' + path + ')"');
    }
    if (backend === 'nvidia') args.push('--gpus all');
    if (backend === 'amd') device('/dev/kfd');
    if (['amd', 'vulkan', 'intel'].includes(backend)) {
      if (!/^renderD\d{1,4}$/.test(node)) throw new Error('Enter a render node such as renderD128.');
      device('/dev/dri/' + node);
    }
    args.push('--env-file ./upscaler' + suffix + '.env -v ai-models' + suffix + ':/app/models');
    args.push('kuscheltier/jellyfin-ai-upscaler:' + tag + (backend === 'nvidia' ? '' : '-' + backend));
    return { command: args.join(' \\\n  '), help: options[backend],
      url: shared ? 'http://' + name + ':5000' : 'http://127.0.0.1:' + port };
  }
  if (typeof module !== 'undefined') { module.exports = { configure }; return; }
  const byId = id => document.getElementById(id);
  const copy = byId('copy-docker');
  const output = byId('docker-command');
  let previousChannel = 'stable';
  function render() {
    const channel = byId('image-channel').value;
    if (channel !== previousChannel) {
      const field = byId('port');
      if (field.value === (previousChannel === 'stable' ? '5000' : '5051')) {
        field.value = channel === 'stable' ? '5000' : '5051';
      }
      previousChannel = channel;
    }
    byId('env-file').textContent = channel === 'stable' ? 'upscaler.env' : 'upscaler-alpha5.env';
    const backend = byId('backend').value;
    const shared = byId('connection').value === 'shared';
    byId('port').parentElement.hidden = shared;
    byId('network').parentElement.hidden = !shared;
    byId('render-device').parentElement.hidden = !['amd', 'intel', 'vulkan'].includes(backend);
    byId('copy-result').textContent = '';
    try {
      const result = configure({ backend, shared, channel, port: byId('port').value,
        network: byId('network').value, node: byId('render-device').value });
      output.textContent = result.command;
      byId('backend-help').textContent = result.help;
      byId('service-url').textContent = result.url;
      copy.disabled = false;
    } catch (e) {
      byId('backend-help').textContent = e.message;
      output.textContent = '';
      byId('service-url').textContent = '—';
      copy.disabled = true;
    }
  }
  const query = new URLSearchParams(location.search);
  for (const id of ['backend', 'connection', 'image-channel']) {
    const value = query.get(id === 'image-channel' ? 'channel' : id);
    if ([...byId(id).options].some(o => o.value === value)) byId(id).value = value;
  }
  byId('configurator').addEventListener('input', render);
  copy.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(output.textContent);
      byId('copy-result').textContent = 'Command copied';
    } catch {
      const selection = window.getSelection();
      selection.selectAllChildren(output);
      byId('copy-result').textContent = 'Copy the selected command manually.';
    }
  });
  render();
})();
