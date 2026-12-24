'use strict';
// Runs the script of configurationpage.html as Jellyfin does, against a very small DOM.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const html = fs.readFileSync(path.join(__dirname, '../Configuration/configurationpage.html'), 'utf8').replace(/\r\n/g, '\n');
const source = html.match(/<script type="text\/javascript">([\s\S]*)<\/script>/)[1];

class El {
  constructor(id = '') {
    Object.assign(this, { id, listeners: {}, found: {}, children: [], attrs: {}, style: {}, options: [], files: [], dataset: {},
      textContent: '', innerHTML: '', value: '', className: '', isConnected: true });
    this.classList = { add() {}, remove() {}, toggle() {}, contains: () => false };
  }
  addEventListener(type, f) { (this.listeners[type] ??= []).push(f); }
  removeEventListener(type, f) { this.listeners[type] = (this.listeners[type] || []).filter((x) => x !== f); }
  emit(type, target = this) {
    const event = { type, target, currentTarget: this, preventDefault() {}, stopPropagation() {} };
    for (const f of [...(this.listeners[type] || [])]) f(event);
  }
  querySelector(sel) { return (this.found[sel] ??= new El(sel.replace(/^#/, ''))); }
  querySelectorAll() { return []; }
  getAttribute(name) { return this.attrs[name] ?? null; }
  setAttribute(name, value) { this.attrs[name] = value; }
  removeAttribute(name) { delete this.attrs[name]; }
  dispatchEvent(event) { this.emit(event.type); }
  appendChild(child) { this.children.push(child); return child; }
  append(...children) { this.children.push(...children); }
  add(option) { this.options.push(option); }
  replaceChildren(...options) { this.options = options; }
  get selectedOptions() { return this.options.filter((o) => o.value === String(this.value)); }
  closest() { return null; }
  remove() {}
}

/** A button from a list the script rendered; closest() matches [data-x] and [data-x="y"]. */
function button(attrs) {
  const el = new El();
  el.attrs = attrs;
  el.closest = (sel) => ([...sel.matchAll(/\[([\w-]+)(?:="([^"]*)")?\]/g)]
    .every(([, name, value]) => name in attrs && (value === undefined || attrs[name] === value)) ? el : null);
  return el;
}

/** One Jellyfin browser tab. answers: { 'Upscaler/jobs': data | () => Promise } */
function browser(answers = {}, fetchAnswer) {
  const pages = [], timers = [], intervals = new Set(), requests = [], fetches = [];
  const saved = [];
  let nextId = 1;
  const document = new El('document');
  document.body = new El('body');
  document.head = new El('head');
  document.createElement = (tag) => (tag === 'canvas' ? Object.assign(new El(), {
    getContext: () => ({ fillRect() {}, set fillStyle(v) {} }), toBlob: (f) => f({ size: 1234 }) }) : new El());
  document.getElementById = () => null;
  document.querySelector = (sel) => (sel === '#UpscalerConfigurationPage' ? pages[0] ?? null : null);
  document.querySelectorAll = (sel) => (sel === '#UpscalerConfigurationPage' ? pages : []);
  const answer = (key) => {
    const a = answers[Object.keys(answers).find((k) => key.startsWith(k))];
    return Promise.resolve(typeof a === 'function' ? a(key) : a ?? {});
  };
  const ApiClient = {
    getUrl: (u, query) => u + (query ? '?' + new URLSearchParams(query) : ''),
    accessToken: () => 'key',
    ajax: (r) => { requests.push(r.type + ' ' + r.url); return answer(r.url); },
    getJSON: (u) => { requests.push('GET ' + u); return answer(u); },
    getPluginConfiguration: () => { requests.push('CONFIG'); return Promise.resolve(structuredClone(answers.CONFIG ?? {})); },
    updatePluginConfiguration: (id, config) => { requests.push('SAVE'); saved.push(config); return Promise.resolve({}); },
  };
  const world = {
    Option: function (text, value) { return Object.assign(new El(), { textContent: text, value: String(value) }); }, AbortController, Event,
    document, ApiClient, console, Promise, URL, Blob, FormData, performance, navigator: {}, confirm: () => true,
    createImageBitmap: () => Promise.resolve({ width: 128, height: 128 }),
    Dashboard: { alert() {}, showLoadingMsg() {}, hideLoadingMsg() {}, processPluginConfigurationUpdateResult() {} },
    setTimeout: (f, ms) => { timers.push({ f, ms, id: nextId }); return nextId++; },
    clearTimeout: (id) => { const i = timers.findIndex((t) => t.id === id); if (i >= 0) timers.splice(i, 1); },
    setInterval: () => { intervals.add(nextId); return nextId++; },
    clearInterval: (id) => intervals.delete(id),
    fetch: (url, options) => { fetches.push({ url, options }); return Promise.resolve(fetchAnswer ? fetchAnswer(url) : { ok: true }); },
  };
  world.window = world;
  vm.createContext(world);
  return {
    pages, requests, intervals, fetches, document, saved,
    /** Open the settings: Jellyfin adds a page element, runs the script and announces the view. */
    open() {
      const page = new El('UpscalerConfigurationPage');
      pages.push(page);
      vm.runInContext(source, world);
      this.announce('viewshow', page);
      return page;
    },
    announce(type, page) { page.emit(type); document.emit(type, page); },
    click(page, target) { page.emit('click', target); document.emit('click', target); },
    runTimers() { for (const t of timers.splice(0).sort((a, b2) => a.ms - b2.ms)) t.f(); },
    async settle() { for (let i = 0; i < 20; i++) await new Promise((r) => setImmediate(r)); },
    count: (start) => requests.filter((r) => r.startsWith(start)).length,
  };
}

module.exports = { browser, button, html };
