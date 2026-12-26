// One read-only GitHub snapshot for the homepage, Ask AI and project status.
(function () {
  'use strict';
  const repo = 'Kuschel-code/JellyfinUpscalerPlugin';
  const base = 'https://github.com/' + repo;
  function channels(entries) {
    const result = { stable: null, alpha: null };
    for (const entry of entries) {
      if (!entry || entry.draft !== false || !Number.isFinite(Date.parse(entry.published_at))) continue;
      const tag = entry.tag_name;
      if (typeof tag !== 'string' || !/^v\d+\.\d+\.\d+(?:\.\d+)?(?:-alpha\.\d+)?$/.test(tag)) continue;
      const alpha = tag.includes('-alpha.');
      if (entry.prerelease !== alpha) continue;
      const key = alpha ? 'alpha' : 'stable';
      const time = Date.parse(entry.published_at);
      if (!result[key] || time > result[key].time) {
        result[key] = { version: tag.slice(1), time, date: new Date(time).toISOString().slice(0, 10),
          href: base + '/releases/tag/' + tag };
      }
    }
    if (result.stable && result.alpha && result.alpha.time < result.stable.time) result.alpha = null;
    return result;
  }

  function versionQuestion(q) {
    return q.length <= 110 && (
      /\b(latest|newest|current|aktuellste?|neueste?|new)\s+(?:(?:plugin|stable|alpha)\s+)?(?:version|release|alpha|stable|prerelease)\b/i.test(q) ||
      /^(?:alpha|stable|releases?)[?!. ]*$|\b(?:alpha|stable|version)\b.*\b(out|latest|available|version|newest|current)\b|what'?s new|which version|welche version|neue version/i.test(q)
    );
  }
  function answer({ stable, alpha }) {
    function channel(name, value) {
      return '<p><strong>' + name + '</strong> ' + (value ?
        '<a href="' + value.href + '">v' + value.version + '</a> · ' + value.date :
        'could not be verified on GitHub.') + '</p>';
    }
    return channel('Stable', stable) + (alpha ? channel('Alpha · testing only', alpha) : '') +
      '<a href="' + base + '/releases">All releases and installation notes</a>';
  }
  if (typeof module !== 'undefined') { module.exports = { channels, versionQuestion, answer }; return; }
  window.upscalerReleaseInfo = { versionQuestion, answer };

  async function github(path) {
    const abort = new AbortController();
    const timer = setTimeout(() => abort.abort(), 8000);
    try {
      const response = await fetch('https://api.github.com/repos/' + repo + path,
        { signal: abort.signal, cache: 'no-cache', credentials: 'omit' });
      if (!response.ok) throw new Error('GitHub unavailable');
      return await response.json();
    } finally { clearTimeout(timer); }
  }
  async function releases() {
    const data = await github('/releases?per_page=100').then(channels).catch(() => channels([]));
    for (const key of ['stable', 'alpha']) {
      const link = document.getElementById(key + '-release');
      if (!link) continue;
      const value = data[key];
      const box = document.getElementById(key + '-box');
      if (box) box.hidden = !value;
      link.textContent = value ? 'v' + value.version : 'Check GitHub ↗';
      link.href = value ? value.href : base + '/releases' + (key === 'stable' ? '/latest' : '');
      const date = document.getElementById(key + '-date');
      if (date) date.textContent = value ? 'Published ' + value.date : 'Version unavailable';
    }
    return data;
  }
  async function workflow(name) {
    const link = document.getElementById(name + '-run');
    const date = document.getElementById(name + '-date');
    const path = '/actions/workflows/' + name + '.yml';
    try {
      const data = await github(path + (name === 'compatibility' ? '/runs?per_page=1' : '/runs?branch=main&per_page=1'));
      const run = data.workflow_runs[0];
      if (!run || !Number.isSafeInteger(run.id) || !Number.isFinite(Date.parse(run.updated_at))) throw new Error();
      const state = run.conclusion || run.status;
      link.textContent = state.replaceAll('_', ' ') + ' ↗';
      link.dataset.state = state;
      link.href = base + '/actions/runs/' + run.id;
      date.textContent = 'Updated ' + new Date(run.updated_at).toLocaleString('en-GB');
    } catch {
      link.href = base + path;
      link.dataset.state = 'unknown';
      link.textContent = 'Check GitHub ↗';
      date.textContent = 'Run unavailable';
    }
  }
  const refresh = document.getElementById('refresh-status');
  function update() {
    window.upscalerReleases = releases();
    if (!refresh) return;
    refresh.disabled = true;
    const note = document.getElementById('status-note');
    note.textContent = 'Checking GitHub…';
    Promise.all([window.upscalerReleases, workflow('build'), workflow('model-agent'), workflow('compatibility')]).finally(() => {
      refresh.disabled = false;
      note.textContent = 'Last check at ' + new Date().toLocaleTimeString('en-GB') +
        '. If a result is unavailable, open its GitHub link.';
    });
  }
  if (refresh) refresh.addEventListener('click', update);
  update();
})();
