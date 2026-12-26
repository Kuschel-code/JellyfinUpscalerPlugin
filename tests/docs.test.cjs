const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const read = file => fs.readFileSync(path.join(__dirname, '..', file), 'utf8');
const exists = file => fs.existsSync(path.join(__dirname, '..', file));
const PAGES = fs.readdirSync(path.join(__dirname, '../site')).filter(f => f.endsWith('.html') && f !== 'changelog.html').map(f => 'site/' + f);
/** What the support chat of the website knows. */
const ASSISTANT = ['site/assets/support-kb.json', 'site/assets/log-rules.js', 'site/assets/chat-tools.js', 'site/assets/advisor.js', 'site/assets/configurator.js'];
const DOCS = ['README.md', 'docker-ai-service/README.md', 'site/deployment.html'];

/** The `docker run` commands and compose services in a document that start the AI service. */
function starts(text) {
    const commands = text.match(/docker run -d[\s\S]*?(?=\n```|<\/code>|\n\n)/g) || [];
    const services = text.match(/```yaml[\s\S]*?```|<pre><code>services:[\s\S]*?<\/code>/g) || [];
    return [...commands, ...services].filter(block => block.includes('kuscheltier/jellyfin-ai-upscaler'));
}

// A container that is gone after a reboot, forgets its API keys or refuses every request because
// it has no token looks like a broken plugin.
for (const file of DOCS) {
    test(`${file}: every start command is complete`, () => {
        const found = starts(read(file));
        assert.ok(found.length, 'no start command found');
        for (const block of found) {
            assert.match(block, /restart:? unless-stopped/, block);
            assert.match(block, /API_TOKEN|--env-file/, block);
            assert.match(block, /:\/app\/models/, block);
            assert.match(block, /:\/app\/config/, block);
            // the container finds the group of the GPU itself since 1.8.3.44
            assert.doesNotMatch(block, /group[-_]add/, block);
        }
    });
}

for (const file of ['docker-ai-service/docker-compose.yml', 'docker-ai-service/truenas/docker-compose.truenas.yml']) {
    test(`${file} keeps the token, the models and the container`, () => {
        const text = read(file);
        for (const needed of [/^\s*restart: unless-stopped/m, /^\s*API_TOKEN:/m, /^\s*- \S+:\/app\/models$/m, /^\s*- \S+:\/app\/config$/m]) {
            assert.match(text, needed);
        }
        // a limit of four CPUs keeps the container from starting on a machine with two
        assert.doesNotMatch(text, /^\s*(cpus|mem_limit|group_add|PUID)\b/m);
    });
}

const service = read('docker-ai-service/app/main.py');
const controller = read('Controllers/UpscalerController.cs');
/** "/models/{id}/load" and "/models/{model_name}/load" are the same address. */
const shape = route => route.split('?')[0].replace(/\{[^}]*\}/g, '{}').replace(/\/$/, '') || '/';

test('the API page lists every address that exists and none that does not', () => {
    const real = new Set([
        ...[...service.matchAll(/^@app\.(get|post|delete|put)\("([^"]+)"/gm)].map(m => `${m[1].toUpperCase()} ${shape(m[2])}`),
        ...[...controller.matchAll(/\[Http(Get|Post|Delete|Put)\("([^"]+)"\)\]/g)].map(m => `${m[1].toUpperCase()} ${shape('/Upscaler/' + m[2])}`),
    ]);
    const listed = new Set([...read('site/api.html').matchAll(/<td><code>(GET|POST|DELETE|PUT)<\/code><\/td>\s*<td><code>([^<]+)<\/code>/g)]
        .map(m => `${m[1]} ${shape(m[2])}`));
    assert.deepEqual([...listed].filter(r => !real.has(r)), [], 'listed but not there');
    assert.deepEqual([...real].filter(r => !listed.has(r)), [], 'there but not listed');
});

test('the pages only name models of the catalog', () => {
    const models = new Set([...service.matchAll(/^    "([a-z0-9][a-z0-9.-]+)": \{/gm)].map(m => m[1]));
    assert.ok(models.has('fsrcnn-x2') && models.size > 40);
    for (const file of ['README.md', 'docker-ai-service/README.md', 'docs/DOCKER-IMAGES.md', ...ASSISTANT, ...PAGES.filter(f => !/models-import|lab\.html/.test(f))]) {
        const named = [...read(file).matchAll(/(?<![\w./-])[a-z][a-z0-9]*(?:-[a-z0-9]+)*-x[1-8](?:plus|-plus|-256)?(?![\w.-])/g)].map(m => m[0]);
        const unknown = named.filter(m => !models.has(m) && m !== 'my-model-x4');
        assert.deepEqual([...new Set(unknown)], [], file);
    }
});

test('no page describes what was removed or never existed', () => {
    const gone = /Alpha 5|alpha5|rc-v1\.8|docker7-nvidia|pre-?processing cache|remote transcoding|frame interpolation|rife|multi-frame|EDVR|BasicVSR|AnimeSR|quality metrics|PSNR\/SSIM|grain management|night vision|thermal|wrapper.install|FFMpegCore|seven files|six files|--group-add|\bcache tab\b/i;
    for (const file of ['README.md', 'docker-ai-service/README.md', ...ASSISTANT, ...PAGES.filter(f => !/models-import|lab\.html/.test(f))]) {
        const found = read(file).split('\n').filter(line => gone.test(line)).map(line => line.trim().slice(0, 120));
        assert.deepEqual(found, [], file);
    }
});

test('links between the pages and into this repository lead somewhere', () => {
    const ids = file => new Set([...read(file).matchAll(/\sid="([^"]+)"/g)].map(m => m[1]));
    const heading = text => text.trim().toLowerCase().replace(/<[^>]+>|[^\w\s-]/g, '').replace(/ /g, '-');
    for (const file of [...PAGES, 'site/changelog.html', 'README.md', 'docker-ai-service/README.md', 'docker-ai-service/NATIVE.md', 'docs/DOCKER-IMAGES.md', 'docs/ASSISTANTS.md']) {
        const text = read(file);
        const links = [...text.matchAll(/(?:href|src)="([^"]+)"/g), ...text.matchAll(/\]\(([^)\s]+)\)/g)].map(m => m[1]);
        const anchors = new Set([...text.matchAll(/^#+ (.+)$/gm)].map(m => heading(m[1])));
        for (const link of links) {
            const web = link.match(/^https:\/\/kuschel-code\.github\.io\/JellyfinUpscalerPlugin\/([\w-]+\.html)?(?:\?[^#]*)?(?:#(.+))?$/);
            const repo = link.match(/^https:\/\/github\.com\/Kuschel-code\/JellyfinUpscalerPlugin\/(?:blob|tree)\/main\/([^#?]+)/);
            if (repo) { assert.ok(exists(repo[1]), `${file}: ${link}`); continue; }
            if (!web && /^(https?:|mailto:|data:|\/)/.test(link)) continue;
            const [target, anchor] = web ? [web[1] || 'index.html', web[2]] : link.split('?')[0].split('#').length > 1 ? [link.split('#')[0].split('?')[0], link.split('#')[1]] : [link.split('?')[0], undefined];
            if (!target) {
                if (anchor) assert.ok(file.endsWith('.md') ? anchors.has(anchor) : ids(file).has(anchor), `${file}: ${link}`);
                continue;
            }
            const there = web ? 'site/' + target : path.join(path.dirname(file), target);
            assert.ok(exists(there), `${file}: ${link}`);
            if (anchor && there.endsWith('.html')) assert.ok(ids(there).has(anchor) || /known-issues/.test(anchor), `${file}: ${link}`);
        }
    }
});
