const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const read = file => fs.readFileSync(path.join(__dirname, '..', file), 'utf8');
const DOCS = ['README.md', 'docker-ai-service/README.md'];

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
