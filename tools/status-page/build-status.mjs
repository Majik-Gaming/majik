// #5812 — builds the ability status page (one self-contained HTML file) from the card catalog tables.
//
//   node tools/status-page/build-status.mjs <out.html> [catalogDir]
//
// The commit shown is GITHUB_SHA, or HEAD of this checkout. It stops, naming the file, when a column or figure it reads
// is missing or a row has a status it does not know: a page with wrong numbers is worse than a page that is not updated.
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const fail = message => { console.error(`build-status: ${message}`); process.exit(1); };
const [out, dir = path.join(here, '..', '..', 'Majik.Core', 'CardData', 'Catalog')] = process.argv.slice(2);
if (!out) fail('usage: node build-status.mjs <out.html> [catalogDir]');

/** The rows of a catalog table as objects, after checking that it has every column read from it. */
function table(file, columns) {
  const [header, ...rows] = fs.readFileSync(path.join(dir, file), 'utf8').split(/\r?\n/).filter(Boolean).map(l => l.split('\t'));
  const missing = columns.filter(c => !header?.includes(c));
  if (missing.length) fail(`${file}: missing column(s): ${missing.join(', ')}`);
  return rows.map(r => Object.fromEntries(header.map((k, i) => [k, r[i] ?? ''])));
}

const summary = Object.fromEntries(table('summary.tsv', ['metric', 'done', 'total']).map(r => [r.metric, [+r.done, +r.total]]));
const headlines = ['cards playable', 'lines', 'rows', 'rows on 2 or more cards'];
const absent = headlines.filter(m => !summary[m]);
if (absent.length) fail(`summary.tsv: missing metric(s): ${absent.join(', ')}`);
const rows = table('rows.tsv', ['row', 'family', 'kind', 'cards', 'examples', 'status', 'owner']);
const families = table('families.tsv', ['family', 'kind', 'rows', 'rows done', 'cards', 'status', 'owner']);

// The row statuses of the catalog writer (Majik.Core.Api.Tests/Catalog/AbilityCatalog.cs) and the stage each one shows as.
const stages = new Map([
  ['family proved', 'proved'],
  ['proved (own test)', 'proved'],
  ['implemented', 'implemented'],
  ['per-card games', 'partial'],
  ['reader exists', 'partial'],
  ['not started', 'none'],
]);
const stage = status => stages.get(status) ?? fail(`rows.tsv: unknown status "${status}": add it to the stages in build-status.mjs`);

const kinds = {};
for (const r of rows) {
  const k = kinds[r.kind] ??= { rows: { proved: 0, implemented: 0, partial: 0, none: 0 }, cards: { proved: 0, implemented: 0, partial: 0, none: 0 } };
  const s = stage(r.status);
  k.rows[s]++;
  k.cards[s] += +r.cards || 0;
}
const shared = rows.filter(r => +r.cards >= 2)
  .sort((a, b) => b.cards - a.cards)
  .map(r => [r.row, r.kind, +r.cards, stage(r.status), r.status, r.family.startsWith('candidate') ? '' : r.family, r.owner,
    r.examples.split(' | ').slice(0, 3).join(', ')]);
const famData = families.filter(f => f.family !== 'candidate' && f.family !== 'unique')
  .map(f => [f.family, f.kind, +f.rows, +f['rows done'], +f.cards, f.status, f.owner]);
const commit = process.env.GITHUB_SHA || execFileSync('git', ['-C', here, 'rev-parse', 'HEAD'], { encoding: 'utf8' }).trim();
const data = { summary, kinds, shared, famData, commit, built: new Date().toISOString().slice(0, 16).replace('T', ' ') };

const html = `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Majik ability status</title>
<style>
:root{color-scheme:light;--surface-1:#fff;--surface-2:#f6f6f6;--track:#e6e6e6;--line:#dcdcdc;--text-primary:#191919;--text-secondary:#666;
--s-proved:#1757ac;--s-impl:#338ced;--s-part:#84b9f3;--s-part-text:#0e3d7e;--s-proved-text:#fff}
@media (prefers-color-scheme:dark){:root{color-scheme:dark;--surface-1:#191919;--surface-2:#222;--track:#333;--line:#3a3a3a;--text-primary:#efefef;--text-secondary:#9c9c9c;
--s-proved:#84b9f3;--s-impl:#338ced;--s-part:#1757ac;--s-part-text:#fff;--s-proved-text:#0e3d7e}}
*{box-sizing:border-box}body{margin:0;background:var(--surface-1)}
.viz-root{font:14px/1.45 system-ui,Segoe UI,sans-serif;color:var(--text-primary);padding:24px 28px;max-width:1200px;margin:auto}
a{color:var(--s-impl)}
h1{font-size:22px;margin:0 0 2px}h2{font-size:16px;margin:32px 0 4px}.sub{color:var(--text-secondary);font-size:13px;margin:0 0 12px}
.tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:12px;margin-top:16px}
.tile{background:var(--surface-2);border-radius:8px;padding:14px 16px}.tile .v{font-size:28px;font-weight:600}.tile .l{color:var(--text-secondary);font-size:13px}
.legend{display:flex;gap:16px;flex-wrap:wrap;font-size:13px;color:var(--text-secondary);margin:8px 0}.sw{display:inline-block;width:12px;height:12px;border-radius:3px;vertical-align:-1px;margin-right:6px}
.bar{display:flex;height:14px;background:var(--track);border-radius:4px;overflow:hidden;gap:2px;min-width:120px}.bar>div{height:100%}
.krow{display:grid;grid-template-columns:110px 1fr 230px;gap:12px;align-items:center;padding:6px 0;border-bottom:1px solid var(--line)}
.krow .n{font-variant-numeric:tabular-nums;color:var(--text-secondary);font-size:13px;text-align:right}
table{border-collapse:collapse;width:100%;font-size:13px}th,td{text-align:left;padding:5px 8px;border-bottom:1px solid var(--line);vertical-align:top}
th{color:var(--text-secondary);font-weight:500;cursor:pointer;user-select:none;position:sticky;top:0;background:var(--surface-1)}td.num{text-align:right;font-variant-numeric:tabular-nums}
.pill{display:inline-block;padding:0 7px;border-radius:9px;font-size:12px;white-space:nowrap}
.p-proved{background:var(--s-proved);color:var(--s-proved-text)}.p-implemented{background:var(--s-impl);color:#fff}.p-partial{background:var(--s-part);color:var(--s-part-text)}.p-none{background:var(--track);color:var(--text-secondary)}
.controls{display:flex;gap:10px;flex-wrap:wrap;margin:8px 0}input,select,button{font:inherit;background:var(--surface-2);color:var(--text-primary);border:1px solid var(--line);border-radius:6px;padding:5px 8px}
input{min-width:280px}.scroll{max-height:620px;overflow:auto;border:1px solid var(--line);border-radius:8px}
.toggle button[aria-pressed=true]{background:var(--s-impl);color:#fff;border-color:transparent}
#tip{position:fixed;pointer-events:none;background:var(--text-primary);color:var(--surface-1);font-size:12px;padding:6px 8px;border-radius:6px;display:none;z-index:9}
.muted{color:var(--text-secondary)}footer{color:var(--text-secondary);font-size:12px;margin-top:32px}
</style></head><body><div class="viz-root">
<h1>Majik ability status</h1>
<p class="sub">From the engine's card catalog (<code>Majik.Core/CardData/Catalog</code>) at main <a id="commit"></a>, built <span id="built"></span>. An ability "row" is one distinct printed ability text; a card is playable only when every one of its lines is proved.</p>
<div class="tiles" id="tiles"></div>

<h2>By ability kind</h2>
<p class="sub">Each bar is every ability row of that kind, split by stage.</p>
<div class="controls toggle"><span class="muted" style="align-self:center">Count by</span><button data-m="rows" aria-pressed="true">ability rows</button><button data-m="cards" aria-pressed="false">cards using them</button></div>
<div class="legend" id="legend"></div>
<div id="kinds"></div>

<h2>Shared abilities (on 2 or more cards)</h2>
<p class="sub">Sorted by how many cards use the ability: the order the work pays off in. Click a column to sort.</p>
<div class="controls"><input id="q" placeholder="Search ability text, family or card…"><select id="fk"><option value="">All kinds</option></select><select id="fs"><option value="">All stages</option><option value="proved">Proved</option><option value="implemented">Implemented, not proved</option><option value="partial">Partly built</option><option value="none">Not started</option></select><span class="muted" id="cnt" style="align-self:center"></span></div>
<div class="scroll"><table id="t"><thead><tr><th data-c="0">Ability</th><th data-c="1">Kind</th><th data-c="2">Cards</th><th data-c="3">Stage</th><th data-c="5">Family</th><th data-c="6">Item</th><th data-c="7">Examples</th></tr></thead><tbody></tbody></table></div>

<h2>Line families</h2>
<p class="sub">Families prove one shape once for every card that uses it. "Rows done" counts rows proved through the family.</p>
<div class="scroll"><table id="ft"><thead><tr><th data-c="0">Family</th><th data-c="1">Kind</th><th data-c="2">Rows</th><th data-c="3">Rows done</th><th data-c="4">Cards</th><th data-c="5">Status</th><th data-c="6">Owner</th></tr></thead><tbody></tbody></table></div>
<footer>Majik is unofficial Fan Content permitted under the <a href="https://company.wizards.com/en/legal/fancontentpolicy">Wizards Fan Content Policy</a>. Not approved or endorsed by Wizards. Portions of the materials used are property of Wizards of the Coast. © Wizards of the Coast LLC.</footer>
<div id="tip"></div>
</div>
<script>
const D=${JSON.stringify(data).replace(/</g, '\\u003c')};
const $=s=>document.querySelector(s),fmt=n=>n.toLocaleString('en-US'),pct=(a,b)=>(100*a/b).toFixed(1)+'%';
const esc=s=>String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const repo='https://github.com/Majik-Gaming/majik';
$('#commit').textContent=D.commit.slice(0,9);$('#commit').href=repo+'/commit/'+encodeURIComponent(D.commit);$('#built').textContent=D.built+' UTC';
const S=D.summary,tiles=[['cards playable','Cards playable (every line proved)'],['lines','Card lines proved'],['rows','Ability rows proved'],['rows on 2 or more cards','Shared ability rows proved']];
$('#tiles').innerHTML=tiles.map(([k,l])=>{const[d,t]=S[k];return '<div class="tile"><div class="v">'+pct(d,t)+'</div><div class="l">'+l+'<br>'+fmt(d)+' of '+fmt(t)+'</div><div class="bar" style="margin-top:8px"><div style="width:'+(100*d/t)+'%;background:var(--s-proved)"></div></div></div>'}).join('');
const ST=[['proved','Proved','--s-proved'],['implemented','Implemented, not proved','--s-impl'],['partial','Partly built','--s-part'],['none','Not started','--track']];
const SN=Object.fromEntries(ST.map(s=>[s[0],s[1]]));
$('#legend').innerHTML=ST.map(s=>'<span><span class="sw" style="background:var('+s[2]+')"></span>'+s[1]+'</span>').join('');
const tip=$('#tip');document.addEventListener('mousemove',e=>{const t=e.target.closest('[data-tip]');if(!t){tip.style.display='none';return}tip.innerHTML=t.dataset.tip;tip.style.display='block';tip.style.left=Math.min(e.clientX+12,innerWidth-260)+'px';tip.style.top=(e.clientY+14)+'px'});
let mode='rows';
const sum=o=>Object.values(o).reduce((a,b)=>a+b,0);
function kinds(){const ks=Object.entries(D.kinds).sort((a,b)=>sum(b[1][mode])-sum(a[1][mode]));const max=Math.max(...ks.map(k=>sum(k[1][mode])));
$('#kinds').innerHTML=ks.map(([k,v])=>{const c=v[mode],t=sum(c),done=c.proved,n=esc(k);
// data-tip holds markup: it is escaped once more as an attribute, so the kind stays text in the tooltip.
const attr=lines=>' data-tip="'+esc('<b>'+n+'</b><br>'+lines)+'"';
const segs=ST.filter(s=>s[0]!=='none').map(s=>c[s[0]]?'<div style="width:'+(100*c[s[0]]/t)+'%;background:var('+s[2]+')"'+attr(s[1]+': '+fmt(c[s[0]])+' of '+fmt(t)+' ('+pct(c[s[0]],t)+')')+'></div>':'').join('');
return '<div class="krow"><b>'+n+'</b><div class="bar" style="width:'+(100*t/max)+'%"'+attr(ST.map(s=>s[1]+': '+fmt(c[s[0]])).join('<br>'))+'>'+segs+'</div><div class="n">'+fmt(done)+' proved of '+fmt(t)+' '+(mode==='rows'?'rows':'card uses')+' · '+pct(done,t)+'</div></div>'}).join('')}
document.querySelectorAll('.toggle button').forEach(b=>b.onclick=()=>{mode=b.dataset.m;document.querySelectorAll('.toggle button').forEach(x=>x.setAttribute('aria-pressed',x===b));kinds()});kinds();
[...new Set(D.shared.map(r=>r[1]))].sort().forEach(k=>$('#fk').insertAdjacentHTML('beforeend','<option>'+esc(k)+'</option>'));
const item=o=>/^#\\d+$/.test(o)?'<a href="'+repo+'/issues/'+o.slice(1)+'" target="_blank" rel="noopener">'+o+'</a>':esc(o);
let sc=2,sd=-1,fsc=4,fsd=-1;
function shared(){const q=$('#q').value.toLowerCase(),k=$('#fk').value,s=$('#fs').value;
let r=D.shared.filter(x=>(!k||x[1]===k)&&(!s||x[3]===s)&&(!q||(x[0]+' '+x[5]+' '+x[7]).toLowerCase().includes(q)));
r.sort((a,b)=>(a[sc]>b[sc]?1:a[sc]<b[sc]?-1:0)*sd);$('#cnt').textContent=fmt(r.length)+' abilities, '+fmt(r.filter(x=>x[3]==='proved').length)+' proved';
$('#t tbody').innerHTML=r.slice(0,600).map(x=>'<tr><td>'+esc(x[0])+'</td><td>'+esc(x[1])+'</td><td class="num">'+fmt(x[2])+'</td><td><span class="pill p-'+x[3]+'" title="'+esc(x[4])+'">'+SN[x[3]]+'</span></td><td>'+esc(x[5])+'</td><td>'+item(x[6])+'</td><td class="muted">'+esc(x[7])+'</td></tr>').join('')+(r.length>600?'<tr><td colspan=7 class="muted">… '+fmt(r.length-600)+' more: narrow the search</td></tr>':'')}
['#q','#fk','#fs'].forEach(s=>$(s).oninput=shared);
document.querySelectorAll('#t th').forEach(th=>th.onclick=()=>{const c=+th.dataset.c;sd=c===sc?-sd:(c===2?-1:1);sc=c;shared()});shared();
function famt(){const r=[...D.famData].sort((a,b)=>(a[fsc]>b[fsc]?1:a[fsc]<b[fsc]?-1:0)*fsd);
$('#ft tbody').innerHTML=r.map(f=>'<tr><td>'+esc(f[0])+'</td><td>'+esc(f[1])+'</td><td class="num">'+fmt(f[2])+'</td><td class="num">'+fmt(f[3])+'</td><td class="num">'+fmt(f[4])+'</td><td>'+esc(f[5])+'</td><td>'+item(f[6])+'</td></tr>').join('')}
document.querySelectorAll('#ft th').forEach(th=>th.onclick=()=>{const c=+th.dataset.c;fsd=c===fsc?-fsd:([2,3,4].includes(c)?-1:1);fsc=c;famt()});famt();
</script></body></html>`;

fs.mkdirSync(path.dirname(path.resolve(out)), { recursive: true });
fs.writeFileSync(out, html);
console.log(`wrote ${path.basename(out)}: ${Math.round(Buffer.byteLength(html) / 1024)} KB, ${rows.length} rows, ${shared.length} shared, ${famData.length} families, commit ${commit.slice(0, 9)}`);
