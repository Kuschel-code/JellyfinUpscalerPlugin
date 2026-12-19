// Shared privacy boundary for the inline console and the floating assistant.
(function () {
  'use strict';
  const limit = 96 * 1024;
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
        const issue = url.match(/^https:\/\/github\.com\/Kuschel-code\/JellyfinUpscalerPlugin\/issues\/(\d+)\b/i);
        return issue ? repo + '/issues/' + issue[1] : '[address]';
      })
      .replace(/[\w.%+-]+@[\w.-]+\.[a-z]{2,}/gi, '[email]')
      .replace(/(?:\b[a-z]:[\\/]|\\\\[^\\\s]+\\|\/(?:home|Users|mnt|media|volume\d*|config|data|srv|var|storage|tmp|root|share|movies|tv)\/)[^"'<>|\n]*/gi, '[path]')
      .replace(/\b(?:\d{1,3}\.){3}\d{1,3}\b/g, (ip, offset, text) =>
        /(?:version|plugin|build|upscaler)["' :=]*$/i.test(text.slice(Math.max(0, offset - 30), offset)) && /^1\./.test(ip) ? ip : '[ip]')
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
    return /[\r\n]|^\s*[\[{]|\b(?:traceback|exception|stacktrace|error:|warn:|fatal:|stdout|stderr)\b|\[(?:private|ip|path|email|secret|address|host|err|inf|wrn|error|debug|warn)\]/i.test(text) || text.length > 500;
  }
  async function read(file) {
    if (!file || !/\.(?:txt|log|json)$/i.test(file.name) || !file.size || file.size > limit)
      throw new Error('Choose one .txt, .log or .json file up to 96 KiB.');
    const text = new TextDecoder('utf-8', { fatal: true }).decode(await file.arrayBuffer());
    if (text.includes('\0')) throw new Error('Use plain UTF-8 text.');
    return redact(text);
  }
  function draft(text) {
    return 'Problem\n' + redact(text).slice(0, 3500) +
      '\n\nSteps to reproduce\n1. \n\nExpected result\n\nActual result\n\nPlugin and Jellyfin versions\n\nDocker tag, GPU and driver\n';
  }
  const api = { redact, diagnostic, language, read, draft };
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
  function attach(root, input, before) {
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
      } catch { status.textContent = 'Use one UTF-8 .log, .txt or .json file up to 96 KiB.'; }
      files.value = '';
    }
    files.addEventListener('change', () => load(files.files));
    root.addEventListener('dragover', e => e.preventDefault());
    root.addEventListener('drop', e => { e.preventDefault(); load(e.dataTransfer.files); });
    input.addEventListener('paste', e => {
      e.preventDefault();
      const pasted = e.clipboardData.getData('text/plain');
      if (pasted.length + input.value.length > limit) { status.textContent = 'Paste a shorter excerpt (up to 96 KiB).'; return; }
      const start = input.selectionStart, end = input.selectionEnd;
      fill(redact(input.value.slice(0, start) + pasted + input.value.slice(end)), fromFile || diagnostic(pasted));
    });
    const choose = button('Add log', () => files.click());
    choose.title = 'Choose or drop one local .txt, .log or .json file up to 96 KiB';
    bar.append(files, choose, button('Issue draft', () => review(input.value || last, 'draft')));
    const Speech = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (Speech) {
      const speak = button('Dictate', () => {
        if (!window.confirm('Your browser may send audio to its speech provider. Avoid private information. Start microphone dictation?')) return;
        try {
          const speech = new Speech();
          speech.lang = navigator.language;
          speech.onresult = e => fill(redact(e.results[0][0].transcript), false);
          speech.onerror = () => { status.textContent = 'Dictation unavailable. Type your question instead.'; };
          speech.onend = () => { speak.disabled = false; speak.textContent = 'Dictate'; };
          speech.start();
          speak.disabled = true;
          speak.textContent = 'Listening…';
        } catch { status.textContent = 'Dictation unavailable.'; }
      });
      bar.append(speak);
    }
    const advisor = document.createElement('a');
    advisor.href = 'advisor.html';
    advisor.textContent = 'Setup advisor';
    bar.append(advisor, status);
    before.before(bar);
    return value => {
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
