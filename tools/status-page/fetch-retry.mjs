// Two fetches of one clone that run in the same second: one is refused, because the ref is locked or has moved
// under it. Only that is tried again, a few times with a short wait. Any other failure is returned at once.
// tools/pr-refresh.sh (fetch_retry) holds the same rule in shell, and the umbrella's tools/fetch-retry.mjs
// holds it for its own scripts: change them together, with their cases.

/** The waits between the tries, in milliseconds. */
export const waits = [1000, 2000, 3000];

const raced = /cannot lock ref '[^']+': (?:is at [0-9a-f]+ but expected|reference already exists|Unable to create '.*\.lock': File exists)/;
const sleep = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);

/** attempt() runs one fetch and returns { status, stderr }; the last result is returned. */
export function retryRaced(attempt, pause = sleep) {
  let result = attempt();
  for (const wait of waits) {
    if (result.status === 0 || !raced.test(result.stderr)) break;
    pause(wait);
    result = attempt();
  }
  return result;
}
