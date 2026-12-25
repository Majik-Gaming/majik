// The status page's rough estimate of when every card is playable: a range, from two assumptions about the pace.
// Pure: readings in, times out.

export const DAY = 24 * 60 * 60 * 1000;
/** A pace over less than this is a few readings' noise. */
const shortestSpan = 3 * DAY;
/** Past this the arithmetic says nothing a reader should take as a date. */
const horizon = 10 * 365 * DAY;
/** How much slower the last part goes: the cards with an ability no other card has. */
export const slowdown = 3;

/**
 * Cards a day up to the last reading: measured from the newest reading at least `days` old (the oldest one when
 * the history is shorter), by real times, so gaps and two readings in a day count as what they are. Null when
 * the readings span too little.
 */
export function pace(readings, days) {
  const last = readings.at(-1);
  if (!last) return null;
  const from = readings.findLast(r => r.time <= last.time - days * DAY) ?? readings[0];
  const span = last.time - from.time;
  return span < shortestSpan ? null : (last.playable - from.playable) / (span / DAY);
}

/**
 * `readings` are {time (ms), playable, total}, oldest first; `openOneOff` is the number of cards not yet
 * playable that hold an ability no other card has. The total and the remainder are the last reading's.
 *
 * Returns {state: 'finished'}, {state: 'none', why: 'short' | 'stalled' | 'far'}, or {state: 'range'} with
 * `from` <= `to`: one is where the last 7 days' pace ends (`week`), the other where the last 14 days' pace ends
 * with the one-off cards at a third of it (`slowed`, which turns at `turn`).
 */
export function estimate({ readings, openOneOff }) {
  const last = readings.at(-1);
  if (!last) return { state: 'none', why: 'short' };
  const remaining = last.total - last.playable;
  if (remaining <= 0) return { state: 'finished' };
  const week = pace(readings, 7);
  const fortnight = pace(readings, 14);
  if (week === null || fortnight === null) return { state: 'none', why: 'short' };
  if (week <= 0 || fortnight <= 0) return { state: 'none', why: 'stalled' };
  const alone = Math.min(Math.max(openOneOff, 0), remaining);
  const turn = { time: last.time + (remaining - alone) / fortnight * DAY, playable: last.total - alone };
  const ends = {
    week: last.time + remaining / week * DAY,
    slowed: turn.time + alone / (fortnight / slowdown) * DAY,
  };
  const from = Math.min(ends.week, ends.slowed);
  const to = Math.max(ends.week, ends.slowed);
  if (!(to - last.time <= horizon)) return { state: 'none', why: 'far' };
  return { state: 'range', from, to, ...ends, turn, pace: { week, fortnight }, openOneOff: alone };
}
