const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

// The web page the AI service serves itself.
const service = path.join(__dirname, '../docker-ai-service');
const html = fs.readFileSync(path.join(service, 'static/index.html'), 'utf8');
const script = html.match(/<script>([\s\S]*)<\/script>/)[1];
const routes = new Set([...fs.readFileSync(path.join(service, 'app/main.py'), 'utf8')
    .matchAll(/^@app\.(?:get|post|put|delete)\("([^"]+)"/gm)].map(m => m[1]));

test('the page only asks for routes the service has', () => {
    const asked = new Set([...script.matchAll(/(?:fetchJson|fetch|EventSource)\(\s*['"`](\/[^'"`?]*)/g)].map(m => m[1]));
    assert.ok(asked.size > 5);
    for (const extra of ['/openapi.json']) asked.delete(extra);
    assert.deepEqual([...asked].filter(route => !routes.has(route)), []);
});

test('every element the script fills exists on the page', () => {
    const ids = new Set([...html.matchAll(/\bid="([^"$]+)"/g)].map(m => m[1]));
    const used = [...script.matchAll(/\$\(['"]#([\w-]+)['"]\)/g)].map(m => m[1]);
    assert.ok(used.length > 40);
    assert.deepEqual([...new Set(used)].filter(id => !ids.has(id)), []);
});

function open({fetch, token = ''}) {
    const elements = new Map();
    const element = (id = '') => ({
        id, value: '', textContent: '', innerHTML: '', className: '', checked: true, style: {}, dataset: {}, children: [],
        handlers: {}, classList: {toggle() {}, add() {}, remove() {}},
        addEventListener(name, run) { (this.handlers[name] ??= []).push(run); },
        appendChild(child) { this.children.push(child); }, removeChild() {}, setAttribute() {}, remove() {},
        querySelector: () => element(), closest: () => null, get childElementCount() { return this.children.length; },
    });
    const byId = id => elements.get(id) ?? elements.set(id, element(id)).get(id);
    const tabs = ['overview', 'models', 'hardware', 'api', 'console'].map(view => Object.assign(element(), {dataset: {view}}));
    const document = {
        querySelector: selector => selector.startsWith('#banner-') ? null : byId(selector.replace(/^#/, '')),
        querySelectorAll: selector => selector === '.tab' ? tabs : [],
        getElementById: byId, createElement: () => element(),
    };
    const stored = new Map(token ? [['ai_api_token', token]] : []);
    const localStorage = {getItem: key => stored.get(key) ?? null, setItem: (key, value) => stored.set(key, value), removeItem: key => stored.delete(key)};
    vm.runInNewContext(script, {document, fetch, localStorage, location: {origin: 'http://service:5000'}, navigator: {}, setInterval() {},
        setTimeout() {}, clearTimeout() {}, TextDecoder, AbortController, URL, Blob, console});
    return {byId, stored, show: view => tabs.find(tab => tab.dataset.view === view).handlers.click[0]()};
}

const settle = () => new Promise(resolve => setImmediate(resolve));
const stream = (...parts) => new ReadableStream({start(controller) {
    for (const part of parts) controller.enqueue(new TextEncoder().encode(part));
}});

test('the log view sends the saved token and shows each line once', async () => {
    const calls = [];
    const page = open({token: 'secret', fetch: async (url, options = {}) => {
        calls.push([url, options.headers?.['X-Api-Token']]);
        // A line can arrive in two pieces.
        if (url === '/logs/stream') return {ok: true, status: 200, body: stream('data: {"ts":1,"level":"INFO","msg":"first"}\n\ndata: {"ts":2,"le', 'vel":"INFO","msg":"second"}\n\n: heartbeat\n\n')};
        return {ok: false, status: 503, json: async () => ({}), text: async () => ''};
    }});
    page.show('console');
    for (let i = 0; i < 5; i++) await settle();
    assert.deepEqual(calls.find(([url]) => url === '/logs/stream'), ['/logs/stream', 'secret']);
    assert.equal(page.byId('console-log').children.length, 2);
    assert.equal(page.byId('console-state').textContent, 'live');
});

test('without a valid token the log view asks for one, and a new token reconnects', async () => {
    let accepted = false;
    const page = open({fetch: async (url, options = {}) => {
        if (url !== '/logs/stream') return {ok: false, status: 503, json: async () => ({}), text: async () => ''};
        accepted = options.headers?.['X-Api-Token'] === 'right';
        return accepted ? {ok: true, status: 200, body: stream()} : {ok: false, status: 403, json: async () => ({})};
    }});
    page.show('console');
    for (let i = 0; i < 3; i++) await settle();
    assert.match(page.byId('console-state').textContent, /token/i);
    const field = page.byId('api-token');
    field.value = 'right';
    field.handlers.change[0]({target: field});
    for (let i = 0; i < 3; i++) await settle();
    assert.equal(accepted, true);
    assert.equal(page.stored.get('ai_api_token'), 'right');
    assert.equal(page.byId('console-state').textContent, 'live');
});
