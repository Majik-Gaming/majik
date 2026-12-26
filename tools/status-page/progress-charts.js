// The progress graphs, drawn from D.progress (progress.mjs) at the width they are given. Inlined in the page.
function drawProgress(data) {
  const day = 86400000;
  const names = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  const num = n => (Math.round(n) || 0).toLocaleString('en-US');
  const short = t => `${new Date(t).getUTCDate()} ${names[new Date(t).getUTCMonth()]}`;
  const about = n => num(Math.round(n / 100) * 100);
  const node = (parent, tag, attributes, text) => {
    const element = document.createElementNS('http://www.w3.org/2000/svg', tag);
    for (const [key, value] of Object.entries(attributes)) element.setAttribute(key, value);
    if (text !== undefined) element.textContent = text;
    parent.append(element);
    return element;
  };
  const step = span => {
    const rough = span / 4 || 1;
    const power = 10 ** Math.floor(Math.log10(rough));
    return Math.max(1, [1, 2, 5, 10].find(f => f * power >= rough) * power);
  };
  const axisNumber = v => Math.abs(v) >= 10000 ? `${v / 1000}k` : num(v);
  const line = points => points.map(([x, y], i) => `${i ? 'L' : 'M'}${x.toFixed(1)} ${y.toFixed(1)}`).join('');

  /** Days at midnight UTC, or month starts for a long span, no closer together than `room` pixels. */
  function timeTicks(t0, t1, width, room) {
    const most = Math.max(1, Math.floor(width / room));
    const ticks = [];
    if (t1 - t0 > 75 * day) {
      const start = new Date(t0);
      for (let m = start.getUTCMonth() + 1; ; m++) {
        const t = Date.UTC(start.getUTCFullYear(), m, 1);
        if (t > t1) break;
        const month = new Date(t).getUTCMonth();
        ticks.push([t, month ? names[month] : `Jan ${new Date(t).getUTCFullYear()}`]);
      }
    } else {
      for (let t = Math.ceil(t0 / day) * day; t <= t1; t += day) ticks.push([t, short(t)]);
    }
    // Readings hours apart have no midnight between them: the day they are of still shows.
    if (!ticks.length) ticks.push([(t0 + t1) / 2, short(t0)]);
    const every = Math.ceil(ticks.length / most) || 1;
    return ticks.filter((_, i) => (ticks.length - 1 - i) % every === 0);
  }

  /** The frame every graph shares: the axes, and the values on hover or with the arrow keys. */
  function frame(box, { height, t0, t1, top, bottom = 0, stops, start = stops.length - 1 }) {
    box.textContent = '';
    const width = Math.max(box.clientWidth, 200);
    const margin = { left: 44, right: 14, top: 22, bottom: 24 };
    if (t1 <= t0) { t0 -= day / 2; t1 += day / 2; }
    const gap = step(top - bottom);
    top = Math.max(gap, Math.ceil(top / gap) * gap);
    bottom = Math.floor(bottom / gap) * gap;
    const x = t => margin.left + (t - t0) / (t1 - t0) * (width - margin.left - margin.right);
    const y = v => height - margin.bottom - (v - bottom) / (top - bottom) * (height - margin.top - margin.bottom);
    const svg = node(box, 'svg', { width, height, viewBox: `0 0 ${width} ${height}`, 'aria-hidden': 'true' });
    for (let v = bottom; v <= top; v += gap) {
      node(svg, 'line', { class: v ? 'grid' : 'axis', x1: margin.left, x2: width - margin.right, y1: y(v), y2: y(v) });
      node(svg, 'text', { x: margin.left - 7, y: y(v) + 4, 'text-anchor': 'end' }, axisNumber(v));
    }
    for (const [t, label] of timeTicks(t0, t1, width - margin.left - margin.right, 56)) {
      const at = x(t);
      node(svg, 'text', { x: at, y: height - 6, 'text-anchor': at > width - 30 ? 'end' : at < 60 ? 'start' : 'middle' }, label);
    }

    const tip = document.createElement('div');
    tip.className = 'chart-tip';
    tip.hidden = true;
    const spoken = document.createElement('div');
    spoken.className = 'sr-only';
    spoken.setAttribute('role', 'status');
    box.append(tip, spoken);
    const marker = node(svg, 'line', { class: 'marker', y1: margin.top, y2: height - margin.bottom, visibility: 'hidden' });
    let current = -1;
    const hide = () => { tip.hidden = true; marker.setAttribute('visibility', 'hidden'); };
    function show(index, say) {
      current = Math.max(0, Math.min(stops.length - 1, index));
      const [t, text] = stops[current];
      const at = x(t);
      marker.setAttribute('x1', at);
      marker.setAttribute('x2', at);
      marker.setAttribute('visibility', 'visible');
      tip.textContent = text;
      tip.hidden = false;
      tip.style.left = `${Math.max(0, Math.min(width - tip.offsetWidth, at + 8))}px`;
      if (say) spoken.textContent = text;
    }
    box.onpointermove = box.onpointerdown = event => {
      const px = event.clientX - box.getBoundingClientRect().left;
      let best = 0;
      stops.forEach(([t], i) => { if (Math.abs(x(t) - px) < Math.abs(x(stops[best][0]) - px)) best = i; });
      show(best);
    };
    box.onpointerleave = box.onblur = hide;
    box.onfocus = () => show(current < 0 ? start : current, true);
    box.onkeydown = event => {
      const to = { ArrowLeft: current - 1, ArrowRight: current + 1, Home: 0, End: stops.length - 1 }[event.key];
      if (event.key === 'Escape') hide();
      if (to === undefined) return;
      event.preventDefault();
      show(to, true);
    };
    return { svg, x, y, width, margin };
  }

  function dot(svg, x, y, hollow) {
    node(svg, 'circle', { class: hollow ? 'dot-hollow' : 'dot-series', cx: x, cy: y, r: 4 });
  }

  /** `steps` holds each value until the next reading, for counts that change a whole thing at a time. */
  function series(svg, x, y, readings, key, steps = false) {
    const points = readings.flatMap((r, i) => steps && i
      ? [[x(r.time), y(readings[i - 1][key])], [x(r.time), y(r[key])]]
      : [[x(r.time), y(r[key])]]);
    node(svg, 'path', { class: 'series', d: line(points) });
    dot(svg, x(readings.at(-1).time), y(readings.at(-1)[key]));
  }

  function playable(box, cards) {
    const { readings, estimate } = cards;
    const range = estimate.state === 'range' ? estimate : null;
    const last = readings.at(-1);
    const t0 = readings[0].time;
    const t1 = range ? range.to + (range.to - t0) * 0.02 : last.time;
    const stops = readings.map(r => [r.time, `${r.label}: ${num(r.playable)} of ${num(r.total)} playable`]);
    if (range) {
      const faster = t => last.playable + (t - last.time) / day * range.pace.week;
      const slower = t => t < range.turn.time
        ? last.playable + (t - last.time) / day * range.pace.fortnight
        : range.turn.playable + (t - range.turn.time) / day * range.pace.fortnight / 3;
      for (let i = 1; i <= 24; i++) {
        const t = last.time + (range.to - last.time) * i / 24;
        const [low, high] = [faster(t), slower(t)].map(v => Math.min(v, last.total)).sort((a, b) => a - b);
        const cards = low >= last.total ? `all ${num(last.total)}`
          : about(low) === about(high) ? `about ${about(low)}` : `about ${about(low)} to ${about(high)}`;
        stops.push([t, `${short(t)} ${new Date(t).getUTCFullYear()}, estimate: ${cards}`]);
      }
    }
    const top = Math.max(...readings.map(r => r.total));
    // The keys start on the newest reading, not on the far end of the estimate.
    const { svg, x, y, width, margin } = frame(box, { height: 280, t0, t1, top, stops, start: readings.length - 1 });
    if (range) {
      const start = [x(last.time), y(last.playable)];
      const week = [start, [x(range.week), y(last.total)]];
      const slowed = [start, [x(range.turn.time), y(range.turn.playable)], [x(range.slowed), y(last.total)]];
      node(svg, 'path', { class: 'guess-band', d: `${line([...week, ...slowed.toReversed()])}Z` });
      for (const path of [week, slowed]) node(svg, 'path', { class: 'guess', d: line(path) });
      for (const t of [range.from, range.to]) dot(svg, x(t), y(last.total), true);
    }
    node(svg, 'path', { class: 'pool', d: line(readings.concat(range ? [{ time: t1, total: last.total }] : [])
      .map(r => [x(r.time), y(r.total)])) });
    node(svg, 'text', { class: 'strong', x: margin.left + 4, y: y(last.total) - 7 }, `All cards: ${num(last.total)}`);
    series(svg, x, y, readings, 'playable');
    const near = x(last.time) > width - 130;
    node(svg, 'text', { class: 'strong', x: x(last.time) + (near ? -8 : 9), y: y(last.playable) - (near ? 9 : -14),
      'text-anchor': near ? 'end' : 'start' }, num(last.playable));
    if (range) {
      // Above the pool line, which no part of the estimate crosses; a row higher where it would meet the pool's label.
      node(svg, 'text', { class: 'strong', x: width - margin.right, y: Math.max(12, y(last.total) - (width < 480 ? 24 : 9)),
        'text-anchor': 'end' }, cards.range);
    }
  }

  function added(box, cards) {
    const { bars } = cards;
    const stops = bars.map(b => [(b.from + b.to) / 2, `${b.label}: ${num(b.added)} added, about ${num(b.perDay)} a day`]);
    const { svg, x, y } = frame(box, { height: 200, t0: bars[0].from, t1: bars.at(-1).to, stops,
      top: Math.max(0, ...bars.map(b => b.perDay)), bottom: Math.min(0, ...bars.map(b => b.perDay)) });
    for (const bar of bars) {
      const left = x(bar.from) + 1;
      const wide = Math.max(1, x(bar.to) - left - 1);
      const zero = y(0);
      const end = y(bar.perDay);
      const round = Math.min(4, Math.abs(zero - end), wide / 2) * Math.sign(zero - end);
      const corner = Math.abs(round);
      node(svg, 'path', { class: 'column', d: `M${left} ${zero}V${end + round}Q${left} ${end} ${left + corner} ${end}` +
        `H${left + wide - corner}Q${left + wide} ${end} ${left + wide} ${end + round}V${zero}Z` });
    }
    const latest = bars.at(-1);
    node(svg, 'text', { class: 'strong', x: x(latest.to), y: y(Math.max(0, latest.perDay)) - 6, 'text-anchor': 'end' },
      num(latest.perDay));
  }

  function decks(box, readings, key, unit, top, steps, height = 190) {
    const stops = readings.map(r => [r.time, `${r.label}: ${num(r[key])} ${r[key] === 1 ? unit.replace(/^(card|deck)s/, '$1') : unit}`]);
    const { svg, x, y } = frame(box, { height, t0: readings[0].time, t1: readings.at(-1).time, stops, top });
    series(svg, x, y, readings, key, steps);
    node(svg, 'text', { class: 'strong', x: x(readings.at(-1).time), y: y(readings.at(-1)[key]) - 9, 'text-anchor': 'end' },
      num(readings.at(-1)[key]));
  }

  const drawings = [];
  const add = (id, label, draw) => {
    const box = document.getElementById(id);
    if (!box) return;
    box.hidden = false;
    box.tabIndex = 0;
    box.setAttribute('role', 'group');
    box.setAttribute('aria-label', `${label}. Use the arrow keys to read each value.`);
    box.setAttribute('aria-describedby', `${id}-summary`);
    drawings.push({ box, draw, width: 0 });
  };
  const { cards, decks: readings, currentDeck } = data;
  if (currentDeck?.length) add('chart-current-deck', 'Graph of cards left in this deck', box =>
    decks(box, currentDeck, 'left', 'cards left', Math.max(...currentDeck.map(r => r.left)), true, 170));
  if (cards) add('chart-playable', 'Graph of playable cards', box => playable(box, cards));
  if (cards?.bars.length) add('chart-added', 'Graph of cards added per day', box => added(box, cards));
  if (readings) {
    add('chart-missing', 'Graph of cards still missing', box =>
      decks(box, readings, 'missing', 'cards missing', Math.max(...readings.map(r => r.missing))));
    add('chart-finished', 'Graph of decks finished', box =>
      decks(box, readings, 'finished', 'decks finished', Math.max(...readings.map(r => r.decks)), true));
  }
  const redraw = () => {
    for (const drawing of drawings) {
      if (drawing.box.clientWidth === drawing.width) continue;
      drawing.width = drawing.box.clientWidth;
      drawing.draw(drawing.box);
    }
  };
  redraw();
  window.addEventListener('resize', redraw);
}

if (D.progress) drawProgress(D.progress);
