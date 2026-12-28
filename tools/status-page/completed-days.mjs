
/** Group the same instants into seven calendar dates, including days with no changes. */
export function groupDays(entries, now, timeZone) {
  const key = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' });
  const label = new Intl.DateTimeFormat('en-GB', { timeZone: 'UTC', weekday: 'long', month: 'long', day: 'numeric' });
  const midnight = Date.parse(key.format(now) + 'T00:00:00Z');
  const days = Array.from({ length: 7 }, (_, index) => {
    const date = new Date(midnight - index * 86_400_000);
    return { date: date.toISOString().slice(0, 10), label: label.format(date), changes: [], other: [], net: 0 };
  });
  const buckets = new Map(days.map(day => [day.date, day]));
  for (const entry of entries) {
    const bucket = buckets.get(key.format(entry.time));
    if (!bucket) continue;
    const added = entry.gained ?? entry.gains.length;
    const removed = entry.reopened ?? entry.losses.length;
    bucket.net += added - removed;
    (added || removed ? bucket.changes : bucket.other).push(entry);
  }
  for (const day of days) {
    const counted = day.changes;
    if (counted[0]?.afterTotal !== undefined &&
      counted[0].afterTotal - counted.at(-1).beforeTotal !== day.net)
      throw new Error('The day and playable totals disagree for ' + day.date + '.');
    day.changes.sort((a, b) => b.time - a.time);
    day.other.sort((a, b) => b.time - a.time);
  }
  return days;
}

export function dayTotals(day) {
  const number = count => count.toLocaleString('en-US');
  const units = (count, noun) => number(count) + ' ' + noun + (Math.abs(count) === 1 ? '' : 's');
  return units(day.net, 'card') + ' from ' + units(day.changes.length, 'change') + ', ' + units(day.other.length, 'other change');
}
