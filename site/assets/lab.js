(function () {
  'use strict';
  function rank(models, key, ascending) {
    return models.slice().sort((a, b) => (ascending ? 1 : -1) *
      (key === 'name' ? a.name.localeCompare(b.name, 'en') : a[key] - b[key]));
  }
  if (typeof module !== 'undefined') { module.exports = { rank }; return; }
  const byId = id => document.getElementById(id);
  const status = byId('lab-status');
  const split = byId('lab-split');
  function slide() {
    split.parentElement.style.setProperty('--split', split.value + '%');
    split.setAttribute('aria-valuetext', split.value + '% left image');
  }
  function showError() {
    status.hidden = false;
    status.textContent = 'Could not load this comparison. Reload the page or check the benchmark files.';
  }
  function gallery(data) {
    const choices = [
      { name: 'Input · enlarged', image: data.original },
      { name: 'Reference · original artwork', image: data.reference },
      ...data.models
    ];
    if (!choices.every(item => /^assets\/lab\/[\w.-]+\.png$/.test(item.image))) throw new Error();
    ['before', 'after'].forEach((side, index) => {
      const select = byId(side + '-model');
      const img = byId(side + '-image');
      img.addEventListener('error', showError);
      choices.forEach(item => select.add(new Option(item.name, item.image)));
      select.selectedIndex = index ? 2 : 0;
      function change() {
        img.src = select.value;
        img.alt = select.selectedOptions[0].text;
        byId('open-' + side).href = select.value;
      }
      select.addEventListener('change', change);
      change();
    });
    split.addEventListener('input', slide);
    slide();
    byId('gallery').hidden = false;
  }
  function ranking(data) {
    byId('lab-device').textContent = [data.date, data.device, data.samples + ' timed runs per model'].join(' · ');
    byId('lab-method').textContent = data.method;
    const table = byId('lab-table');
    const buttons = table.querySelectorAll('button[data-sort]');
    let key = 'ms', ascending = true;
    function draw() {
      buttons.forEach(button => {
        if (button.dataset.sort === key) button.parentElement.setAttribute('aria-sort', ascending ? 'ascending' : 'descending');
        else button.parentElement.removeAttribute('aria-sort');
      });
      const body = table.tBodies[0];
      body.replaceChildren();
      for (const model of rank(data.models, key, ascending)) {
        const row = body.insertRow();
        const cell = row.insertCell();
        const name = document.createElement('a');
        name.textContent = model.name + ' · ' + model.scale + '×';
        if (/^https:\/\//.test(model.source)) name.href = model.source;
        const license = document.createElement('small');
        license.textContent = model.license;
        cell.append(name, license);
        row.insertCell().textContent = model.ms.toFixed(2);
        row.insertCell().textContent = model.psnr.toFixed(2);
        row.insertCell().textContent = model.ssim.toFixed(4);
        row.insertCell().textContent = model.vramMB == null ? 'Unmeasured' : model.vramMB + ' MB';
      }
    }
    buttons.forEach(button => button.addEventListener('click', () => {
      const next = button.dataset.sort;
      ascending = next === key ? !ascending : ['ms', 'name'].includes(next);
      key = next;
      draw();
    }));
    draw();
    byId('ranking').hidden = false;
  }
  fetch('bench.json', { cache: 'no-cache' }).then(response => {
    if (!response.ok) throw new Error();
    return response.json();
  }).then(data => {
    if (!data.models.length) throw new Error();
    gallery(data);
    ranking(data);
    status.hidden = true;
    const target = byId(location.hash.slice(1));
    if (target) target.scrollIntoView();
  }).catch(showError);
})();
