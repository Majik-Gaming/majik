
function localizeCompleted() {
  const root = document.getElementById('completed-days');
  if (!root) return;
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const template = document.getElementById('earlier-changes');
  const entries = [...root.querySelectorAll('[data-change]'), ...template.content.querySelectorAll('[data-change]')]
    .map(node => ({ node, time: Number(node.dataset.change), gained: Number(node.dataset.gained),
      reopened: Number(node.dataset.reopened) }))
    .sort((a, b) => b.time - a.time);
  const days = groupDays(entries, Number(root.dataset.asOf), zone);
  // The head of the page and the graph count by the same days as the list.
  const week = document.getElementById('week-total');
  if (week) week.textContent = listedTotal(days).toLocaleString('en-US');
  const graph = document.getElementById('chart-added');
  if (graph && D.progress?.cards?.wholeDays) {
    const bars = D.progress.cards.bars = dailyBars(days);
    for (const [i, row] of [...graph.parentElement.querySelectorAll('tbody tr')].entries()) {
      const bar = bars[bars.length - 1 - i];
      row.cells[0].textContent = bar.label;
      row.cells[1].textContent = bar.added.toLocaleString('en-US');
    }
    graph.parentElement.querySelector('thead th').textContent = 'Day';
    document.getElementById('chart-added-summary').textContent =
      'Net cards added each day, in your local time. The last bar is today so far.';
  }
  for (const [i, details] of [...root.children].entries()) {
    const day = days[i];
    const summary = details.firstElementChild;
    summary.children[0].textContent = day.label;
    summary.children[1].textContent = dayTotals(day);
    details.children[1].replaceChildren(...day.changes.map(entry => entry.node));
    details.children[2].lastElementChild.replaceChildren(...day.other.map(entry => entry.node));
    details.children[2].hidden = day.other.length === 0;
  }
  const formatter = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });
  const dated = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', timeZoneName: 'short' });
  for (const time of document.querySelectorAll('time[data-local-time]'))
    time.textContent = (time.dataset.localTime === 'date' ? dated : formatter).format(new Date(time.dateTime));
  document.getElementById('completed-zone').textContent = 'Local time · ' + zone.replaceAll('_', ' ');
}

localizeCompleted();
