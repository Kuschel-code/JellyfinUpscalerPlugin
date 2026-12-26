(function () {
  'use strict';
  const options = {
    cpu: 'Works on every machine. Large films take many hours.',
    nvidia: 'The host needs the NVIDIA driver and the NVIDIA Container Toolkit.',
    intel: 'For graphics from the 5th generation (Broadwell) to Arc, on Linux. The container finds the group of the card by itself.',
    amd: 'For cards that ROCm supports, on Linux. RX 6600 and 6700 also need -e HSA_OVERRIDE_GFX_VERSION=10.3.0, RX 7600 needs 11.0.0.',
    vulkan: 'Only the models that start with ncnn- use the graphics card in this image. Load ncnn-animevideo-x2 first.',
    apple: 'Docker cannot use the graphics chip of a Mac. The service runs faster without Docker.',
    converter: 'Turns .pth models into ONNX on the processor. Convert only files from sources you trust, then switch back to your usual image.'
  };
  const name = 'jellyfin-ai-upscaler';
  function configure({ backend, connection, network, port }) {
    if (!Object.hasOwn(options, backend)) throw new Error('Select a graphics card.');
    if (!['local', 'shared', 'lan'].includes(connection)) throw new Error('Select where Jellyfin runs.');
    const args = ['docker run -d', '--name ' + name, '--restart unless-stopped'];
    if (backend === 'nvidia') args.push('--gpus all');
    if (backend === 'amd') args.push('--device=/dev/kfd');
    if (['amd', 'vulkan', 'intel'].includes(backend)) args.push('--device=/dev/dri');
    if (connection === 'shared') {
      if (!/^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,62}$/.test(network) || /^(host|none|bridge|default)$/i.test(network))
        throw new Error('Enter the name of the Docker network Jellyfin is in. Use letters, digits, dots, underscores or hyphens.');
      args.push('--network ' + network);
    } else {
      if (!/^[1-9]\d{3,4}$/.test(port) || Number(port) < 1024 || Number(port) > 65535)
        throw new Error('Use a port from 1024 to 65535.');
      args.push('-p ' + (connection === 'local' ? '127.0.0.1:' : '') + port + ':5000');
    }
    args.push('--env-file upscaler.env', '-v ai-models:/app/models', '-v ai-config:/app/config',
      'kuscheltier/jellyfin-ai-upscaler:docker7' + (backend === 'nvidia' ? '' : '-' + backend));
    return { command: args.join(' \\\n  '), help: options[backend],
      url: 'http://' + (connection === 'shared' ? name + ':5000' :
        (connection === 'local' ? '127.0.0.1' : '<address of this machine>') + ':' + port) };
  }
  if (typeof module !== 'undefined') { module.exports = { configure }; return; }
  const byId = id => document.getElementById(id);
  const copy = byId('copy-docker');
  const output = byId('docker-command');
  function render() {
    const connection = byId('connection').value;
    byId('port').parentElement.hidden = connection === 'shared';
    byId('network').parentElement.hidden = connection !== 'shared';
    byId('copy-result').textContent = '';
    try {
      const result = configure({ backend: byId('backend').value, connection,
        port: byId('port').value, network: byId('network').value });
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
  for (const id of ['backend', 'connection']) {
    if ([...byId(id).options].some(o => o.value === query.get(id))) byId(id).value = query.get(id);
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
