(function () {
  'use strict';
  const base = 'https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues';
  function select(rows) {
    if (!Array.isArray(rows)) throw new Error('Invalid issue list');
    return rows.filter(r => r && !r.pull_request && r.state === 'open' &&
      Number.isSafeInteger(r.number) && r.number > 0 && typeof r.title === 'string')
      .slice(0, 10).map(r => ({ title: r.title.slice(0, 160), href: base + '/' + r.number, number: r.number }));
  }
  if (typeof module !== 'undefined') { module.exports = { select }; return; }
  const host = document.getElementById('known-issues');
  if (!host) return;
  const heading = document.createElement('h2'), note = document.createElement('p');
  const list = document.createElement('ul'), all = document.createElement('a');
  const button = document.createElement('button');
  heading.textContent = 'Open reports';
  note.setAttribute('role', 'status');
  all.href = base;
  all.textContent = 'All issues on GitHub ↗';
  button.textContent = 'Refresh reports';
  button.type = 'button';
  host.classList.add('tool-section');
  const controls = document.createElement('div');
  controls.className = 'tool-row';
  controls.append(button, all);
  host.replaceChildren(heading, note, list, controls);
  async function load() {
    button.disabled = true;
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 9000);
    note.textContent = 'Checking public GitHub issues…';
    try {
      const response = await fetch('https://api.github.com/repos/Kuschel-code/JellyfinUpscalerPlugin/issues?state=open&per_page=50&sort=updated',
        { credentials: 'omit', cache: 'no-cache', signal: controller.signal, referrerPolicy: 'no-referrer' });
      if (!response.ok) throw new Error();
      const reports = select(await response.json());
      list.replaceChildren();
      reports.forEach(report => {
        const a = document.createElement('a'), li = document.createElement('li');
        a.href = report.href;
        a.textContent = '#' + report.number + ' · ' + report.title;
        li.appendChild(a);
        list.appendChild(li);
      });
      note.textContent = reports.length ? 'Recent user reports. Some may still need confirmation.' : 'No open reports in the latest results.';
    } catch {
      note.textContent = 'Could not refresh reports. Check GitHub for current details.';
    } finally { clearTimeout(timer); button.disabled = false; }
  }
  button.addEventListener('click', load);
  load();
})();
