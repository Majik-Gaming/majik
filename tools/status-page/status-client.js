const $ = selector => document.querySelector(selector);
const fmt = n => n.toLocaleString('en-US');
const esc = value => String(value).replace(/[&<>"]/g, c => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;',
})[c]);
const item = value => /^#\d+$/.test(value)
  ? `<a href="https://github.com/Majik-Gaming/majik/issues/${value.slice(1)}">${value}</a>`
  : esc(value || '—');
const number = n => `<td class="numeric">${fmt(n)}</td>`;
const empty = columns => `<tr><td colspan="${columns}">No matching entries.</td></tr>`;
const compareNames = (a, b) => a.localeCompare(b, 'en-US', { sensitivity: 'base' });
const query = input => $(input).value.toLowerCase().trim();
const contains = (needle, ...values) => values.some(value => value.toLowerCase().includes(needle));

function paginate(count, previous, next, pageSize, labels, render) {
  let page = 0;
  function show(reset = false) {
    if (reset) page = 0;
    const total = render(page * pageSize, pageSize);
    const start = page * pageSize;
    const end = Math.min(start + pageSize, total);
    const noun = total === 1 ? labels[0] : labels[1];
    const first = start + 1;
    const range = first === end ? fmt(first) : `${fmt(first)}–${fmt(end)}`;
    $(count).textContent = total ? `${range} of ${fmt(total)} ${noun}` : `0 ${noun}`;
    const back = $(previous);
    const forward = $(next);
    const focus = document.activeElement;
    back.disabled = page === 0;
    forward.disabled = end >= total;
    if (focus === back && back.disabled && !forward.disabled) forward.focus();
    if (focus === forward && forward.disabled && !back.disabled) back.focus();
  }
  $(previous).addEventListener('click', () => { page--; show(); });
  $(next).addEventListener('click', () => { page++; show(); });
  return show;
}

function enhanceDeckExplorer() {
  const emptyRow = $('#deck-empty');
  const buttons = document.querySelectorAll('[data-deck-filter]');
  const rows = Array.from(document.querySelectorAll('#decks [data-deck]'), row => ({
    row, name: row.querySelector('th').firstChild.textContent.trim(),
    finished: row.dataset.deck === 'finished',
  }));
  let filter = 'all';
  let matching = rows;
  const show = paginate('#deck-count', '#deck-prev', '#deck-next', 10, ['deck', 'decks'], (start, size) => {
    const visible = new Set(matching.slice(start, start + size));
    for (const entry of rows) entry.row.hidden = !visible.has(entry);
    emptyRow.hidden = matching.length > 0;
    return matching.length;
  });
  function applyFilter() {
    const needle = query('#deck-search');
    matching = rows.filter(entry => contains(needle, entry.name) &&
      (filter === 'all' || entry.finished === (filter === 'finished')));
    show(true);
  }
  $('#deck-search').addEventListener('input', applyFilter);
  for (const button of buttons) button.addEventListener('click', () => {
    filter = button.dataset.deckFilter;
    for (const choice of buttons) choice.setAttribute('aria-pressed', choice === button);
    applyFilter();
  });
  applyFilter();
  $('#deck-controls').hidden = false;
  $('#deck-pages').hidden = false;
}

function enhanceFinishedDecks() {
  const button = $('#finished-more');
  if (!button) return;
  const items = Array.from(document.querySelectorAll('#finished-list li'));
  const older = items.slice(8);
  let expanded = false;
  function show() {
    for (const item of older) item.hidden = !expanded;
    button.setAttribute('aria-expanded', expanded);
    button.textContent = expanded ? 'Show the latest 8' : `Show all ${items.length}`;
  }
  button.addEventListener('click', () => {
    expanded = !expanded;
    show();
  });
  show();
  button.hidden = false;
}

const modes = document.querySelectorAll('[data-mode]');
function showKinds(mode) {
  for (const button of modes) button.setAttribute('aria-pressed', button.dataset.mode === mode);
  $('#kind-unit').textContent = mode === 'rows' ? 'Rows' : 'Card–row pairs';
  const groups = Object.entries(D.kinds).map(([kind, counts]) => {
    const stages = Object.entries(counts[mode]);
    return { kind, stages, total: stages.reduce((sum, [, count]) => sum + count, 0) };
  }).sort((a, b) => b.total - a.total || compareNames(a.kind, b.kind));

  $('#kinds tbody').innerHTML = groups.map(({ kind, stages, total }) => {
    const share = count => total ? 100 * count / total : 0;
    const bar = stages.map(([stage, count]) => `<span class="${stage}" style="width:${share(count)}%"></span>`).join('');
    const proved = D.kinds[kind][mode].proved;
    return `<tr><th scope="row">${esc(kind)}</th><td><div class="bar" aria-hidden="true">${bar}</div></td>${number(total)}
      <td class="numeric">${fmt(proved)} <span class="percentage">(${share(proved).toFixed(1)}%)</span></td>
      ${stages.slice(1).map(([, count]) => number(count)).join('')}</tr>`;
  }).join('') || empty(7);
}

function catalogTable({ id, columns, initial, filters, matches, rowMarkup, count, previous, next, labels }) {
  const table = $(id);
  const heading = table.querySelector('thead');
  const body = table.querySelector('tbody');
  heading.innerHTML = '<tr>' + columns.map(([, label, numeric]) =>
    `<th scope="col"${numeric ? ' class="numeric"' : ''}><button type="button">${label}</button></th>`).join('') + '</tr>';
  const headers = [...heading.querySelectorAll('th')];
  let sortKey = initial;
  let direction = -1;
  let visible = [];
  const show = paginate(count, previous, next, 15, labels, (start, size) => {
    body.innerHTML = visible.slice(start, start + size).map(rowMarkup).join('') || empty(columns.length);
    return visible.length;
  });
  function refresh() {
    headers.forEach((th, index) => {
      if (columns[index][0] === sortKey) th.setAttribute('aria-sort', direction === 1 ? 'ascending' : 'descending');
      else th.removeAttribute('aria-sort');
    });
    const numeric = columns.find(([key]) => key === sortKey)[2];
    visible = matches().sort((a, b) => direction *
      (numeric ? a[sortKey] - b[sortKey] : compareNames(a[sortKey], b[sortKey])));
    show(true);
  }
  headers.forEach((th, index) => {
    const [field, , numeric] = columns[index];
    th.querySelector('button').addEventListener('click', () => {
      direction = sortKey === field ? -direction : numeric ? -1 : 1;
      sortKey = field;
      refresh();
    });
  });
  for (const filter of filters) $(filter).addEventListener('input', refresh);
  refresh();
}

enhanceDeckExplorer();
enhanceFinishedDecks();
for (const button of modes) button.addEventListener('click', () => showKinds(button.dataset.mode));
showKinds('rows');

for (const kind of [...new Set(D.shared.map(row => row.kind))].sort(compareNames)) $('#kind').add(new Option(kind, kind));
const evidenceLabel = { record: 'Record only', none: 'Untracked' };
catalogTable({
  id: '#shared', initial: 'cards', count: '#count', previous: '#prev', next: '#more', labels: ['ability row', 'ability rows'],
  columns: [
    ['text', 'Ability row'], ['kind', 'Kind'], ['cards', 'Cards', true], ['provedCards', 'Cards with proof', true],
    ['status', 'Row evidence'], ['family', 'Family'], ['owner', 'Issue'], ['examples', 'Examples'],
  ],
  filters: ['#query', '#kind', '#stage'],
  matches() {
    const needle = query('#query');
    const kind = $('#kind').value;
    const stage = $('#stage').value;
    return D.shared.filter(row => (!kind || row.kind === kind) && (!stage || row.stage === stage) &&
      contains(needle, row.text, row.family, row.examples));
  },
  rowMarkup(row) {
    return `<tr><th scope="row">${esc(row.text)}</th><td>${esc(row.kind)}</td>${number(row.cards)}${number(row.provedCards)}
      <td>${esc(evidenceLabel[row.stage] || row.status)}</td><td>${esc(row.family || '—')}</td><td>${item(row.owner)}</td>
      <td>${esc(row.examples)}</td></tr>`;
  },
});

catalogTable({
  id: '#families', initial: 'pairs', count: '#family-count', previous: '#family-prev', next: '#family-next', labels: ['family', 'families'],
  columns: [
    ['family', 'Family'], ['kind', 'Kind'], ['total', 'Rows', true], ['done', 'Proved', true],
    ['pairs', 'Card–row pairs', true], ['status', 'Evidence'], ['owner', 'Issue'], ['blocks', 'Blockers'],
  ],
  filters: ['#family-query'],
  matches() {
    const needle = query('#family-query');
    return D.families.filter(row => contains(needle, row.family, row.kind));
  },
  rowMarkup(row) {
    return `<tr><th scope="row">${esc(row.family)}</th><td>${esc(row.kind)}</td>
      ${number(row.total)}${number(row.done)}${number(row.pairs)}<td>${esc(row.status)}</td>
      <td>${item(row.owner)}</td><td>${esc(row.blocks || '—')}</td></tr>`;
  },
});

$('#next tbody').innerHTML = D.next.map(row => `<tr><th scope="row">
  ${esc(row.kind === 'definition' ? 'Add missing card definitions' : row.text)}</th><td>${esc(row.kind)}</td>
  <td class="numeric"><strong>${fmt(row.unlocks)}</strong></td><td>${item(row.owner)}</td></tr>`).join('') || empty(4);
