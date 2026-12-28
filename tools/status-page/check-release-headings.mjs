
import { execFileSync } from 'node:child_process';
import { releaseDirectory, releaseHeading } from './card-verdicts.mjs';

const root = new URL('../../', import.meta.url);
const git = (...args) => execFileSync('git', args, { cwd: root, encoding: 'utf8' });
const base = git('rev-parse', '--verify', process.env.MAJIK_RATCHET_BASE || 'HEAD^1').trim();
const files = git('diff', '--name-only', '--diff-filter=A', '--find-renames', '-z', base, 'HEAD', '--',
  releaseDirectory).split('\0').filter(file => /\.(txt|tsv)$/.test(file));
const missing = files.filter(file => !releaseHeading(git('show', 'HEAD:' + file)));
for (const file of missing) console.error(file + ' needs a first line beginning "# " and one short sentence about what now works.');
if (missing.length) process.exitCode = 1;
