// Privacy boundary, file reading and speech input for the homepage console.
(function () {
  'use strict';
  const limit = 96 * 1024;
  const fileLimit = 20 * 1024 * 1024;
  const repo = 'https://github.com/Kuschel-code/JellyfinUpscalerPlugin';
  const privateKey = /^(?:(?:x[-_ ]?)?(?:emby[-_ ]?|jellyfin[-_ ]?)?(?:auth(?:orization)?|api[-_ ]?(?:token|key)|(?:access|refresh|session|bearer|auth)?[-_ ]?token|secret|password|passwd|cookie|set-cookie|user(?:name|id)?|email|address|host(?:name)?|server(?:name|url)?|device(?:name|id)?|path|filename|media[-_ ]?path))$/i;
  const field = new RegExp('(^|[\\s?&,;{"\\x27])(' + privateKey.source.slice(1, -1) +
    ')(["\\x27]?\\s*[:=]\\s*)(?:"(?:\\\\.|[^"\\\\])*"|\\x27[^\\x27]*\\x27|(?:bearer\\s+|basic\\s+)?[^\\s,;&}]+)', 'gi');
  function scrub(value) {
    return value
      .replace(/(\b(?:cookie|set-cookie|authorization|x-emby-authorization)\s*:)[^\n]*/gi, '$1 [private]')
      .replace(field, '$1$2$3[private]')
      .replace(/\b(bearer|basic)\s+[\w.+/=-]+/gi, '$1 [private]')
      .replace(/\b(?:github_pat_|gh[pousr]_|sk-)[\w-]{8,}|\beyJ[\w-]+\.[\w-]+\.[\w-]+|\b[a-f\d]{32,}\b/gi, '[secret]')
      .replace(/\b(?:https?|smb|rtsp|ftp):\/\/[^\s"'<>]+/gi, url => {
        // "localhost" names nobody, and it is the cause of many failed connections.
        const local = url.match(/^https?:\/\/(?:localhost|127\.0\.0\.1)(?::\d{1,5})?(?=[\/?#),;]|\.?$)/i);
        if (local) return local[0];
        const issue = url.match(/^https:\/\/github\.com\/Kuschel-code\/JellyfinUpscalerPlugin\/issues\/(\d+)\b/i);
        return issue ? repo + '/issues/' + issue[1] : '[address]';
      })
      .replace(/[\w.%+-]+@[\w.-]+\.[a-z]{2,}/gi, '[email]')
      .replace(/(?:\b[a-z]:[\\/]|\\\\[^\\\s]+\\|\/(?:home|Users|mnt|media|volume\d*|config|data|srv|var|storage|tmp|root|share|movies|tv)\/)[^"'<>|\n]*?(?=["'<>|\n]|$|:? (?:no space left|permission denied|invalid data|no such file|read-only file|is denied|input\/output error|moov atom))/gi, '[path]')
      .replace(/\b(?:\d{1,3}\.){3}\d{1,3}\b/g, (ip, offset, text) =>
        /(?:version|plugin|build|upscaler)["' :=]*$/i.test(text.slice(Math.max(0, offset - 30), offset)) && /^1\./.test(ip) || ip === '127.0.0.1' ? ip : '[ip]')
      .replace(/(?:[\da-f]{1,4}:){1,7}:[\da-f:]*|::[\da-f:]+|(?:[\da-f]{1,4}:){7}[\da-f]{1,4}/gi, '[ip]')
      .replace(/\b(?:[\w-]+\.)+(?:local|lan|internal|home|localdomain)\b/gi, '[host]');
  }
  function redact(value) {
    const input = String(value || '').slice(0, limit);
    if (/^\s*[\[{]/.test(input)) {
      try {
        return JSON.stringify(JSON.parse(input, (key, val) => {
          if (privateKey.test(key)) return '[private]';
          if (/version|^abi$/i.test(key) && /^v?\d+(\.\d+){2,3}(-alpha\.\d+)?$/.test(val)) return val;
          return typeof val === 'string' ? scrub(val) : val;
        }), null, 2).slice(0, limit);
      } catch { /* Treat partial JSON as plain log text. */ }
    }
    return scrub(input);
  }
  function language(text, fallback) {
    if (/\b(wie|welche[rs]?|wieso|mein[e]?|warum|fehler|hilfe|geht|funktioniert|nicht|aktuelle|versionen|bitte)\b|[äöüß]/i.test(text)) return 'de';
    if (/\b(what|which|how|why|please|does|where|with|cannot|should)\b/i.test(text)) return 'en';
    if (/\b(pourquoi|comment|erreur|avec|modèle)\b/i.test(text)) return 'fr';
    if (/\b(puedo|funciona|cómo|problema|ayuda)\b/i.test(text)) return 'es';
    return String(fallback || 'en').split('-')[0].replace(/[^a-z]/gi, '').slice(0, 3) || 'en';
  }
  function diagnostic(text) {
    return /[\r\n]|^\s*[\[{]|\b(?:traceback|exception|stacktrace|error:|warn:|fatal:|stdout|stderr)\b|\[(?:private|ip|path|email|secret|address|host|err|inf|wrn|error|debug|warn)\]/i.test(text) || text.length > 1500;
  }
  // A server log can have many megabytes, and nearly all of it is routine. Keeps the lines that can
  // explain a fault with their neighbours, one example of every repeated message and the end.
  const bad = /\[(?:wrn|err|ftl|warn|warning|error|fatal|critical)\]|\|\s*(?:warning|error|critical)\s*\||\berrors?\b|exception|\bfail(?:ed|ure)?\b|denied|refused|mismatch|traceback|\bfatal\b|no space left|not (?:available|usable|reachable|supported)|out of memory|killed/i;
  const ours = /upscal|onnx|openvino|rocm|cuda|ncnn|\/dev\/dri|entrypoint|providers?:/i;
  function condense(text, max = limit) {
    if (text.length <= max) return text;
    const lines = text.split(/\r?\n/), keep = new Map(), seen = new Map();
    const pick = (i, weight) => { if (lines[i] !== undefined && (keep.get(i) || 0) < weight) keep.set(i, weight); };
    lines.forEach((line, i) => {
      const own = ours.test(line), fault = bad.test(line);
      if (!own && !fault) return;
      const kind = line.replace(/\d+/g, '#').slice(0, 200), count = (seen.get(kind) || 0) + 1;
      seen.set(kind, count);
      if (count > 1) return;
      pick(i, own && fault ? 4 : fault ? 3 : 2);
      if (fault) for (const near of [-1, 1, 2]) pick(i + near, 1);
    });
    for (let i = Math.max(0, lines.length - 15); i < lines.length; i++) pick(i, 2);
    // The most telling lines first until the space is used up, then back into their order.
    const chosen = [];
    let size = 0;
    for (const [i] of [...keep].sort((a, b) => b[1] - a[1] || a[0] - b[0])) {
      const cost = Math.min(lines[i].length, 600) + 1;
      if (size + cost > max) continue;
      size += cost;
      chosen.push(i);
    }
    return chosen.sort((a, b) => a - b).map(i => lines[i].slice(0, 600)).join('\n');
  }
  async function read(file) {
    if (!file || !/\.(?:txt|log|json)$/i.test(file.name) || !file.size || file.size > (/\.json$/i.test(file.name) ? limit : fileLimit))
      throw new Error('Choose one .txt or .log file up to 20 MB, or a .json file up to 96 KiB.');
    const text = new TextDecoder('utf-8', { fatal: true }).decode(await file.arrayBuffer());
    if (text.includes('\0')) throw new Error('Use plain UTF-8 text.');
    return redact(condense(text));
  }
  // The question for the AI. The excerpt comes last, so that a cut never removes the instructions.
  function logPrompt(text, note, lang) {
    const head = 'Analyze this log of the Jellyfin AI Upscaler. Answer in ' + ({ de: 'German', fr: 'French', es: 'Spanish' }[lang] || 'English') + ' with exactly these four parts, each with a bold heading in that language:\n' +
      'Problem: one sentence.\nCause: why it happens. Quote the log line that proves it.\nSteps: numbered, each with the exact command or setting. Every step must fix or narrow down this error. No general advice such as "check the logs".\nCheck: how the user sees that it works.\n' +
      'Look for the first error, later ones are often only consequences. If the log does not prove the cause, say so and name the one command whose output is missing. Do not invent settings, commands or versions.\n';
    const known = note ? 'The website already told the user: ' + note.replace(/\s+/g, ' ').slice(0, 300) + '\n' : '';
    return head + known + '\nLOG:\n' + condense(text, 3900 - head.length - known.length);
  }
  function draft(text) {
    return 'Problem\n' + redact(text).slice(0, 3500) +
      '\n\nSteps to reproduce\n1. \n\nExpected result\n\nActual result\n\nPlugin and Jellyfin versions\n\nDocker tag, GPU and driver\n';
  }
  // Public facts every AI question carries.
  function facts(stable, alpha) {
    return 'CURRENT FACTS (live, authoritative - always prefer these over anything below):\n' +
      '- Stable plugin release: ' + (stable ? 'v' + stable.version : 'unknown') + ' (Jellyfin 12, plugin 1.8.3.31 for Jellyfin 10.11).' + (alpha ? ' Newer test version: v' + alpha.version + '.' : '') + '\n' +
      '- Never infer missing versions. Refer to GitHub Releases for updates.\n' +
      '- Docker images: kuscheltier/jellyfin-ai-upscaler, tags docker7 (NVIDIA CUDA, same as latest), docker7-amd (ROCm), docker7-intel (OpenVINO), docker7-vulkan (ncnn), docker7-cpu, docker7-apple (CPU), docker7-converter. Pins look like v1.8.3.44-intel. Port 5000. The plugin updates in the Jellyfin catalog, the image with docker compose pull.\n' +
      '- GPU: FSRCNN, ESPCN, LapSRN and EDSR models always run on the CPU. ONNX models use CUDA, ROCm or OpenVINO. In the Vulkan image only ncnn-* models use the GPU. HD/UHD Graphics 5xx-6xx need the 1.8.3.43 Intel image or newer. Load a model, then check /status (using_gpu, gpu_unavailable_reason) and /doctor.\n' +
      '- Linux GPU access: pass /dev/dri (Intel, AMD, Vulkan), also /dev/kfd for AMD, --gpus all for NVIDIA. Since image 1.8.3.44 the container finds the group of the GPU by itself: never suggest group_add or user: for current images.\n' +
      '- Without Docker: Windows (DirectX 12 card or processor), Apple Silicon (Core ML), Linux (processor only). Guide: docker-ai-service/NATIVE.md.\n' +
      '- Library films: ffmpeg streams every frame through the AI into film_upscaled.mkv next to the original, no temporary pictures. HDR10 only, with libx265. Speed on 4 old CPU cores: 0.4 to 3.6 frames per second at 640x360, so a film takes many hours without a graphics card.\n' +
      '- Settings page tabs: Dashboard, Settings, Models, Filters, Jobs, Pre-upscaled Videos, API Tokens, System. The setup check and the speed test are on System.\n\n';
  }

  // --- speech input ---
  function spoken(results, lang) {
    const gap = /^(zh|ja|th)/i.test(lang) ? '' : ' ';
    return Array.from(results, r => r[0].transcript.trim()).filter(Boolean).join(gap);
  }
  const micErrors = {
    'not-allowed': 'The microphone is blocked. Allow it for this site in your browser, then try again.',
    'service-not-allowed': 'This browser does not allow speech input here. Type your question instead.',
    'audio-capture': 'No microphone found. Connect one, then try again.',
    'no-speech': 'Nothing heard. Click the microphone and try again.',
    network: 'The browser could not reach its speech service. Type your question instead.',
    'language-not-supported': 'Your browser has no speech input for this language.'
  };
  // Writes what it hears behind the text that is already in the field. The handlers ignore a
  // session that was cancelled: browsers still deliver results after a stop.
  function dictation(Speech, ui) {
    let session = null;
    function start() {
      const run = new Speech(), before = ui.read().trimEnd();
      let error = '', heard = '';
      run.lang = ui.lang();
      run.interimResults = true;
      run.continuous = ui.continuous;
      run.onresult = e => {
        if (session !== run) return;
        heard = spoken(e.results, run.lang);
        ui.write(before + (before && heard ? ' ' : '') + heard);
      };
      run.onerror = e => { error = e.error; };
      run.onend = () => {
        if (session !== run) return;
        session = null;
        ui.state(false);
        ui.done(heard, heard || error === 'aborted' ? '' : micErrors[error || 'no-speech'] || micErrors.network);
      };
      session = run;
      try { run.start(); ui.state(true); }
      catch { session = null; ui.done('', micErrors['service-not-allowed']); }
    }
    return {
      active: () => !!session,
      start,
      stop() { if (session) session.stop(); },          // the last words still arrive
      cancel() {
        const run = session;
        if (!run) return;
        session = null;
        ui.state(false);
        run.abort();
      }
    };
  }
  const api = { redact, diagnostic, language, condense, read, draft, facts, logPrompt, spoken, dictation };
  if (typeof module !== 'undefined') { module.exports = api; return; }

  function button(label, click) {
    const el = document.createElement('button');
    el.type = 'button';
    el.textContent = label;
    el.addEventListener('click', click);
    return el;
  }
  function review(text, mode) {
    const dialog = document.createElement('dialog');
    dialog.className = 'chat-review notranslate';
    dialog.setAttribute('translate', 'no');
    const heading = document.createElement('h2');
    heading.textContent = mode === 'draft' ? 'Review your issue draft' : mode === 'search' ? 'Search GitHub Issues?' : 'Ask external AI?';
    dialog.setAttribute('aria-label', heading.textContent);
    const note = document.createElement('p');
    note.textContent = mode === 'draft' ?
      'Edit and copy this draft. GitHub issues are public. Opening GitHub sends no draft text.' :
      'Check for names, credentials and private details the filter missed. ' + (mode === 'search' ?
        'Only this search text goes to GitHub.' :
        'Only this excerpt and relevant public project information go to the project’s Cloudflare Worker and its AI provider. Approval applies once.');
    const preview = document.createElement('textarea');
    preview.setAttribute('aria-label', 'Review redacted text');
    preview.spellcheck = false;
    preview.autocomplete = 'off';
    preview.maxLength = mode === 'search' ? 160 : 4000;
    preview.value = (mode === 'draft' ? draft(text) : redact(text)).slice(0, preview.maxLength);
    const actions = document.createElement('div');
    actions.className = 'chat-actions';
    dialog.append(heading, note, preview, actions);
    document.body.append(dialog);
    return new Promise(resolve => {
      let approved = '';
      actions.append(button(mode === 'draft' ? 'Close' : 'Keep local', () => dialog.close()));
      if (mode === 'draft') {
        actions.append(button('Copy draft', async e => {
          preview.value = redact(preview.value);
          try { await navigator.clipboard.writeText(preview.value); e.target.textContent = 'Copied'; }
          catch { preview.select(); e.target.textContent = 'Copy selected text'; }
        }));
        const link = document.createElement('a');
        link.href = repo + '/issues/new';
        link.target = '_blank';
        link.rel = 'noopener noreferrer';
        link.textContent = 'Open GitHub ↗';
        actions.append(link);
      } else {
        actions.append(button(mode === 'search' ? 'Search on GitHub' : 'Send once to AI', () => {
          approved = redact(preview.value).trim().slice(0, preview.maxLength);
          dialog.close();
        }));
      }
      dialog.addEventListener('close', () => { dialog.remove(); resolve(approved); }, { once: true });
      dialog.showModal();
    });
  }
  function microphone(input, say, lang, filter) {
    const Speech = window.isSecureContext && (window.SpeechRecognition || window.webkitSpeechRecognition);
    const mic = button('', () => {});
    mic.className = 'chat-mic';
    mic.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5 11a7 7 0 0 0 14 0M12 18v3"/></svg>';
    function show(on) {
      mic.classList.toggle('is-on', on);
      mic.title = on ? 'Stop dictation' : 'Speak your question';
      mic.setAttribute('aria-label', mic.title);
      mic.setAttribute('aria-pressed', String(on));
    }
    function write(value) {
      input.value = value.slice(0, limit);
      input.dispatchEvent(new Event('input'));
      input.scrollTop = input.scrollHeight;
      input.scrollLeft = input.scrollWidth;
    }
    show(false);
    input.after(mic);
    if (!Speech) {
      mic.addEventListener('click', () => say('This browser has no speech input. Use Chrome, Edge or Safari, or the microphone key of your keyboard.'));
      return { cancel() {} };
    }
    const voice = dictation(Speech, {
      lang, write,
      read: () => input.value,
      // Android repeats earlier words in continuous mode. There it stops after each sentence.
      continuous: !/Android/i.test(navigator.userAgent),
      state(on) { show(on); if (on) say('Listening. Click the microphone again to stop.'); },
      done(heard, problem) {
        if (heard) write(filter(input.value));
        say(problem || (heard ? 'Check the text, then send it.' : ''));
        input.focus();
      }
    });
    function agreed() { try { return localStorage.getItem('chat-mic') === 'ok'; } catch { return false; } }
    function ask() {
      const dialog = document.createElement('dialog');
      dialog.className = 'chat-review notranslate';
      const heading = document.createElement('h2'), note = document.createElement('p'), actions = document.createElement('div');
      heading.textContent = 'Speak your question?';
      dialog.setAttribute('aria-label', heading.textContent);
      note.textContent = 'Your browser turns speech into text. Most browsers send the audio to their own speech service, for example Google or Apple. This site receives only the text, and nothing is sent until you press Send. Do not say passwords or private names.';
      actions.className = 'chat-actions';
      actions.append(button('Cancel', () => dialog.close()), button('Start microphone', () => {
        try { localStorage.setItem('chat-mic', 'ok'); } catch { /* Ask again next time. */ }
        dialog.close();
        voice.start();             // inside the click: Safari needs the user gesture
      }));
      dialog.append(heading, note, actions);
      dialog.addEventListener('close', () => dialog.remove(), { once: true });
      document.body.append(dialog);
      dialog.showModal();
    }
    mic.addEventListener('click', () => {
      if (voice.active()) voice.stop();
      else if (agreed()) voice.start();
      else ask();
    });
    // Typing takes over. Otherwise the next words would overwrite the correction.
    input.addEventListener('input', e => { if (e.isTrusted) voice.cancel(); });
    input.addEventListener('keydown', e => { if (e.key === 'Escape') voice.stop(); });
    return voice;
  }
  function attach(root, input, before, lang) {
    root.classList.add('notranslate');
    root.setAttribute('translate', 'no');
    input.maxLength = limit;
    input.spellcheck = false;
    input.autocomplete = 'off';
    const bar = document.createElement('div');
    bar.className = 'chat-actions';
    const status = document.createElement('small');
    status.setAttribute('role', 'status');
    const files = document.createElement('input');
    files.type = 'file';
    files.hidden = true;
    files.accept = '.log,.txt,.json';
    files.setAttribute('aria-label', 'Load a local diagnostic file');
    let last = '', fromFile = false;
    function fill(value, isFile) {
      input.value = value;
      fromFile = isFile;
      input.dispatchEvent(new Event('input'));
      input.focus();
      status.textContent = 'Filtered locally. Review private details before sending.';
    }
    async function load(list) {
      try {
        const file = list.length === 1 ? list[0] : null;
        fill(await read(file), true);
      } catch { status.textContent = 'Use one UTF-8 .log or .txt file up to 20 MB, or a .json file up to 96 KiB.'; }
      files.value = '';
    }
    files.addEventListener('change', () => load(files.files));
    root.addEventListener('dragover', e => e.preventDefault());
    root.addEventListener('drop', e => { e.preventDefault(); load(e.dataTransfer.files); });
    input.addEventListener('paste', e => {
      e.preventDefault();
      const full = e.clipboardData.getData('text/plain');
      if (full.length > fileLimit) { status.textContent = 'Paste a shorter excerpt (up to 20 MB).'; return; }
      const pasted = condense(full, limit - input.value.length);
      const start = input.selectionStart, end = input.selectionEnd;
      fill(redact(input.value.slice(0, start) + pasted + input.value.slice(end)), fromFile || diagnostic(pasted));
    });
    const choose = button('Add log', () => files.click());
    choose.title = 'Choose or drop one local .txt or .log file up to 20 MB, or a .json file up to 96 KiB';
    bar.append(files, choose, button('Issue draft', () => review(input.value || last, 'draft')));
    const voice = microphone(input, text => { status.textContent = text; }, lang || (() => navigator.language || 'en-US'), redact);
    const advisor = document.createElement('a');
    advisor.href = 'advisor.html';
    advisor.textContent = 'Setup advisor';
    bar.append(advisor, status);
    before.before(bar);
    return value => {
      voice.cancel();
      const text = redact(value).trim();
      const local = fromFile || diagnostic(value) || diagnostic(text);
      fromFile = false;
      last = text;
      status.textContent = local ? 'Checked locally. External AI requires your approval.' : '';
      return { text, local };
    };
  }
  window.ChatTools = { ...api, attach, review };
})();
