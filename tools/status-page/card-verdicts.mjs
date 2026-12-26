import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';
import { archiveBaseline, dayBefore, newestPlayable } from './latest-work.mjs';

/** Call the same judge in the page build and the local Commander measurement. */
export function cardVerdicts(run, { bin, revision, out, archive }) {
  const script = fileURLToPath(new URL('card-verdicts.ps1', import.meta.url));
  const result = run('pwsh', ['-NoProfile', '-File', script, '-Bin', bin, '-Revision', revision, '-Out', out,
    ...archive ? ['-BaselineArchive', archive] : []]);
  if (result.status !== 0) throw new Error('The public card verdicts could not be read.');
  const { pool, playable, before } = JSON.parse(fs.readFileSync(out, 'utf8'));
  return { pool: new Set(pool), playable: new Set(playable), before: new Set(before) };
}

export function pageCardWork({ git, run, bin, revision, time, total, warn }) {
  const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'majik-card-work-'));
  try {
    let baseline;
    let archive = path.join(scratch, 'previous.tar');
    try {
      baseline = dayBefore(git, revision, time);
      archiveBaseline(git, revision, baseline, archive);
    } catch (error) {
      archive = undefined;
      warn(error.message);
    }
    const options = { bin, revision, out: path.join(scratch, 'verdicts.json') };
    let verdicts;
    try {
      verdicts = cardVerdicts(run, { ...options, archive });
    } catch (error) {
      if (!archive) throw error;
      warn(error.message);
      archive = undefined;
      verdicts = cardVerdicts(run, options);
    }
    if (verdicts.playable.size !== total) throw new Error('The playable names disagree with the catalog total.');
    let newest;
    if (archive) {
      try {
        newest = newestPlayable(git, revision, baseline, verdicts.playable, verdicts.before);
      } catch (error) {
        warn(error.message);
      }
    }
    // Cards that stopped being playable: the count of playable cards rose by the newest less these.
    const reopened = newest && [...verdicts.before].filter(name => !verdicts.playable.has(name)).length;
    return { ...verdicts, newest, reopened };
  } finally {
    fs.rmSync(scratch, { recursive: true, force: true });
  }
}
