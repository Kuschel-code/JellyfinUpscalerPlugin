const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const source = fs.readFileSync(require.resolve('../Configuration/configurationpage.html'), 'utf8');
const estimate = vm.runInNewContext('(' + source.match(/function estimateVideo\([\s\S]*?\n        }/)[0] + ')');

test('forecast uses source duration, source frame rate, measured throughput and total bitrate', () => {
    const plan = estimate(3600, 24, 12, 8);
    assert.equal(plan.minutes, 120);
    assert.equal(plan.megabytes, 3600);
    assert.equal(estimate(3600, 24, 24, 4).megabytes, 1800);
});
test('forecast never substitutes defaults for missing measurements', () => {
    for (const invalid of [0, -1, NaN, Infinity, undefined]) {
        for (let i = 0; i < 4; i++) {
            const values = [3600, 24, 12, 8];
            values[i] = invalid;
            assert.equal(estimate(...values), null);
        }
    }
});
