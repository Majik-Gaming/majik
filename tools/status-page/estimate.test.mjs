// Tests of the status page's estimate:
//   tools/test-slot.sh --light -- node --test tools/status-page/estimate.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { DAY, estimate, pace } from './estimate.mjs';

const start = Date.parse('2027-01-01T12:00:00Z');
const reading = (day, playable, total = 10_000) => ({ time: start + day * DAY, playable, total });
/** A reading a day for `days` days, `perDay` more each. */
const steady = (days, perDay, from = 1000) => Array.from({ length: days + 1 }, (_, i) => reading(i, from + i * perDay));
const daysAfter = (readings, time) => (time - readings.at(-1).time) / DAY;

test('a steady pace gives one end, and a later one with the one-off cards at a third of it', () => {
  const readings = steady(14, 100);
  const result = estimate({ readings, openOneOff: 2000 });
  const remaining = 10_000 - 2400;
  assert.equal(result.state, 'range');
  assert.deepEqual(result.pace, { week: 100, fortnight: 100 });
  assert.equal(daysAfter(readings, result.week), remaining / 100);
  assert.equal(daysAfter(readings, result.turn.time), (remaining - 2000) / 100);
  assert.equal(result.turn.playable, 8000);
  assert.ok(Math.abs(daysAfter(readings, result.slowed) - ((remaining - 2000) / 100 + 2000 / (100 / 3))) < 1e-6);
  assert.deepEqual([result.from, result.to], [result.week, result.slowed]);
});

test('a slow week can end later than the slowed fortnight, and the range stays in order', () => {
  const readings = [reading(0, 0), reading(7, 5000), reading(14, 5070)];
  const result = estimate({ readings, openOneOff: 0 });
  assert.ok(result.week > result.slowed);
  assert.deepEqual([result.from, result.to], [result.slowed, result.week]);
});

test('no gain, or a loss, is no estimate', () => {
  for (const perDay of [0, -5])
    assert.deepEqual(estimate({ readings: steady(14, perDay, 5000), openOneOff: 10 }), { state: 'none', why: 'stalled' });
  // Growing over two weeks but not over the last one is no estimate either.
  const flat = [reading(0, 0), reading(7, 700), reading(14, 700)];
  assert.deepEqual(estimate({ readings: flat, openOneOff: 0 }), { state: 'none', why: 'stalled' });
});

test('readings that span under three days are too few', () => {
  for (const readings of [[], [reading(0, 1000)], [reading(0, 1000), reading(2.9, 2000)]])
    assert.deepEqual(estimate({ readings, openOneOff: 0 }), { state: 'none', why: 'short' });
  assert.equal(estimate({ readings: [reading(0, 1000), reading(3, 2000)], openOneOff: 0 }).state, 'range');
});

test('a gap and two readings in a day are measured by real time', () => {
  // Nothing on day 6, two readings on day 7; the newest reading at least 7 days old is the day 0 one.
  const readings = [reading(0, 0), reading(5, 500), reading(7, 650), reading(7.25, 800)];
  assert.equal(pace(readings, 7), 800 / 7.25);
  assert.equal(pace([reading(0, 0), reading(0.5, 90), reading(7.5, 750)], 7), (750 - 90) / 7);
});

test('the pool size is the last reading\'s', () => {
  const readings = [reading(0, 1000, 10_050), reading(7, 1700, 10_050), reading(14, 2400, 9_900)];
  const result = estimate({ readings, openOneOff: 0 });
  assert.equal(daysAfter(readings, result.week), 7500 / 100);
});

test('a finished pool says so, and more one-off cards than are left count as what is left', () => {
  assert.deepEqual(estimate({ readings: [reading(0, 10_000)], openOneOff: 0 }), { state: 'finished' });
  const result = estimate({ readings: steady(14, 100), openOneOff: 1_000_000 });
  assert.equal(result.openOneOff, 7600);
  assert.equal(result.turn.time, steady(14, 100).at(-1).time);
});

test('an end more than ten years away is no estimate', () => {
  assert.deepEqual(estimate({ readings: steady(14, 1), openOneOff: 0 }), { state: 'none', why: 'far' });
});
