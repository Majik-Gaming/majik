// What the tests of the status page share. Not a test file itself.
import fs from 'node:fs';
import path from 'node:path';

const holds = (args, words) => args.some((_, i) => words.every((word, j) => args[i + j] === word));

/**
 * A recorded call of `command` with `words` next to each other among its arguments, each a whole argument. A call
 * is never recognised by text anywhere in the command line: a random folder name ending in "gh" is not a call of gh.
 */
export const isCall = (call, command, ...words) => call.command === command && (!words.length || holds(call.args, words));

/** The Release build: dotnet itself, or through the slot wrapper on a Windows PC. */
export const isBuild = call => isCall(call, 'dotnet', 'build') || isCall(call, 'pwsh', '--', 'dotnet', 'build');

/**
 * Which of its two pwsh calls refresh-commander.mjs made: 'build' or 'measure'. Any other is noted in `unknown`,
 * which each test must find empty, and refused: a stand-in must not take one call for another.
 */
export function pwshCall(args, unknown) {
  const [profile, flag, script] = args;
  if (profile === '-NoProfile' && flag === '-File') {
    if (path.basename(script) === 'test-slot.ps1' && holds(args, ['--', 'dotnet', 'build'])) return 'build';
    if (path.basename(script) === 'commander-measure.ps1' && args.includes('-Out')) return 'measure';
  }
  unknown.push(args.join(' '));
  throw new Error('The stub does not know this pwsh call.');
}

/**
 * Published figures for the tests, never the checked-in ones: each refresh changes those, and a deck that finishes
 * has no refused card and a verified record. Here every deck outside the first four still has refused cards.
 */
export const figures = () => JSON.parse(fs.readFileSync(new URL('test-figures.json', import.meta.url), 'utf8'));
