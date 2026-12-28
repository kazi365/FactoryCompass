// One run: read from the test program every second, or taken from the data saved inside a report.
const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({'&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;'}[c]));
const num = (v, d = 0) => Number(v).toLocaleString('zh-CN', {maximumFractionDigits: d});
const many = v => v >= 1e4 ? num(v / 1e4, 1) + ' 万' : num(v);
const dur = s => (s = Math.round(s)) < 60 ? s + ' 秒' : Math.floor(s / 60) + ' 分' + (s % 60 ? ' ' + s % 60 + ' 秒' : '');
const put = (el, html) => { if (el.dataset.now !== html) { el.innerHTML = html; el.dataset.now = html } };

const MODE = {quick: '快速测试', medium: '中等测试', full: '完整测试', release: '发版测试'};
const WORD = {wait: '排队', run: '进行中', ok: '通过', bad: '没过', known: '已知问题', skip: '跳过', stopped: '已停止'};
const STAGES = ['准备', '编译', '检查', '出图', '落点', '模拟'];
const RING = 351.9;  // length of the circle
let state = null, rows = {}, maps = {}, asked = new Set(), seen = '', shown = null, busy = false;

const job = id => state.jobs.find(j => j.id === id);
const ended = j => j.status !== 'wait' && j.status !== 'run';

function statusOf(o) {
  const p = job('plan-' + o.id), c = job('place-' + o.id), s = job('sim-' + o.id);
  if (!s) return (c || p)?.status || 'wait';
  if (p && p.status !== 'ok') return p.status;
  if (c && c.status !== 'ok' && c.status !== 'wait') return c.status;  // no place to stand outweighs any output
  return s.status === 'ok' && o.result?.known ? 'known' : s.status;
}

function drawHead() {
  const s = state, n = {};
  for (const j of s.jobs) n[j.status] = (n[j.status] || 0) + 1;
  const bad = n.bad || 0, known = s.orders.filter(o => statusOf(o) === 'known').length, left = (n.wait || 0) + (n.run || 0), kept = s.jobs.filter(j => j.kept).length, slow = s.jobs.filter(j => j.slow).length;
  const end = !s.finished ? '' : s.stopped ? 'stopped' : bad ? 'bad' : 'ok';
  const share = s.stopped ? ((n.ok || 0) + bad) / s.jobs.length : s.progress;

  $('version').textContent = (s.version || '').split('，')[0]; $('version').hidden = !s.version;
  $('mode').textContent = MODE[s.mode]; $('mode').hidden = false;
  $('hero').dataset.end = end;
  $('arc').style.strokeDashoffset = RING * (1 - Math.max(.01, share));
  $('share').textContent = end === 'ok' ? '✓' : end === 'bad' ? '✕' : Math.floor(share * 100) + '%';
  $('head').textContent = !s.finished ? (bad ? `已有 ${bad} 项没过，还在测` : '正在测试') : s.stopped ? '已停止' : bad ? `${bad} 项没过` : known ? `没有新问题，已知问题还有 ${known} 个` : '全部通过';

  const rest = !s.finished && s.progress > .08 ? s.seconds * (1 - s.progress) / s.progress : 0;
  put($('facts'), [
    `通过 <b>${(n.ok || 0) - known}</b>`, bad && `没过 <b>${bad}</b>`, left && `剩余 <b>${left}</b>`, n.skip && `跳过 <b>${n.skip}</b>`,
    kept && `沿用 <b>${kept}</b>`, slow && `变慢 <b class="known">${slow}</b>`, `用时 <b>${dur(s.seconds)}</b>`, rest && `大约还要 <b>${rest > 90 ? Math.round(rest / 60) + ' 分钟' : Math.ceil(rest / 10) * 10 + ' 秒'}</b>`, `${when(s.started)} 开始`,
  ].filter(Boolean).map(x => `<span>${x}</span>`).join(''));

  put($('stages'), STAGES.map(g => {
    const l = s.jobs.filter(j => j.group === g), done = l.filter(ended).length;
    if (!l.length) return '';
    const st = l.some(j => j.status === 'bad') ? 'bad' : done === l.length ? 'ok' : l.some(j => j.status === 'run') ? 'run' : 'wait';
    return `<div class="stage ${st}"><div class="t"><span>${g}</span><span>${done} / ${l.length}</span></div><div class="track"><i style="width:${done / l.length * 100}%"></i></div></div>`;
  }).join(''));

  const now = s.finished ? [] : s.jobs.filter(j => j.status === 'run');
  $('now').hidden = !now.length;
  put($('now'), now.map(j => `<div><div class="t"><span>${esc(j.group)} · ${esc(j.title)}</span><span class="faint">${dur(j.seconds)}</span></div>
    <div class="track"><i style="width:${Math.min(95, j.seconds / (j.usual || 20) * 100)}%"></i></div></div>`).join(''));

  $('quick').disabled = $('medium').disabled = $('full').disabled = !s.finished;
  $('stop').hidden = !!s.finished;
  document.title = (!s.finished ? Math.round(s.progress * 100) + '% ' : bad ? '✕ ' : s.stopped ? '' : '✓ ') + 'FactoryCompass 测试台';
}

function when(t) {
  const d = new Date(t * 1000), day = d.toDateString() === new Date().toDateString() ? '今天' : d.getMonth() + 1 + ' 月 ' + d.getDate() + ' 日';
  return day + ' ' + d.toLocaleTimeString('zh-CN', {hour: '2-digit', minute: '2-digit', hour12: false});
}

function drawChecks() {
  const list = state.jobs.filter(j => j.group === '检查'), done = list.filter(ended).length, bad = list.filter(j => j.status === 'bad');
  $('checkPart').hidden = !list.length;
  $('checkNote').textContent = done < list.length ? `${done} / ${list.length}` : bad.length ? `${bad.length} 项没过` : `${list.length} 项都通过，点开看日志`;
  // the order stays the same while they run, so that nothing jumps about; what failed comes first
  put($('checks'), [...bad, ...list.filter(j => j.status !== 'bad')].map(j => `<button class="check ${j.status}" data-job="${esc(j.id)}" title="${esc(j.slow || j.id)}">
    <span class="dot ${j.status}"></span><span class="n">${esc(j.title)}</span><span class="s${j.slow ? ' known' : ''}">${j.kept ? '没变' : ended(j) ? num(j.seconds) + ' 秒' : ''}</span></button>`).join(''));
  put($('troubles'), state.jobs.filter(j => j.status === 'bad').map(j => `<div class="trouble"><div class="t"><span class="bad">✕</span>${esc(j.group)} · ${esc(j.title)}<span class="grow"></span>
    <button class="small" data-job="${esc(j.id)}">看日志</button></div><pre>${esc(j.note)}</pre></div>`).join(''));
}

async function drawRuns() {
  const list = await get('/runs');
  $('runPart').hidden = !list.length;
  put($('runs'), '<tr><th>时间</th><th>版本</th><th>内容</th><th>结果</th><th>用时</th><th></th></tr>' + list.map(r => {
    const st = r.stopped ? 'stopped' : r.bad ? 'bad' : r.known ? 'known' : 'ok';
    const word = st === 'bad' ? `${r.bad} 项没过` : st === 'known' ? `没有新问题，已知 ${r.known} 个` : WORD[st];
    return `<tr><td>${when(r.started)}</td><td>${esc(r.version)}</td><td class="quiet">${MODE[r.mode].slice(0, 2)}，${r.jobs} 项</td>
      <td class="${st === 'known' ? 'ok' : st}">${word}</td><td class="quiet">${dur(r.seconds)}</td><td>${r.report ? `<a href="/report?run=${esc(r.run)}" target="_blank">看报告</a>` : ''}</td></tr>`;
  }).join(''));
}

document.addEventListener('click', async e => {
  const b = e.target.closest('[data-job]');
  if (!b) return;
  const j = job(b.dataset.job);
  $('logName').textContent = j.group + ' · ' + j.title;
  $('logText').textContent = SAVED ? j.note || '没有更多内容' : '读取中…';
  $('log').showModal();
  if (!SAVED) $('logText').textContent = (await (await fetch('/log?job=' + encodeURIComponent(j.id))).text()).trim() || '没有输出';
});

const get = async p => { const r = await fetch(p); if (!r.ok) throw new Error(p); return r.json() };
async function post(path, body) {
  const r = await fetch(path, {method: 'POST', headers: {'X-Flow': '1'}, body: JSON.stringify(body || {})}), j = await r.json();
  if (!r.ok) alert(j.error);
  tick();
}

function draw() {
  $('empty').hidden = !!state; $('run').hidden = !state;
  if (state) { drawHead(); drawChecks(); drawOrders(); drawDetail() }
}

async function readOrder(o) {
  const j = job('sim-' + o.id);
  if (!j || j.status === 'wait' || j.status === 'skip' || asked.has(o.id)) return;
  const l = rows[o.id] || (rows[o.id] = []);
  l.push(...await get(`/live?order=${o.id}&from=${l.length}`));
  if (!maps[o.id]) maps[o.id] = await get('/map?order=' + o.id);
  if (ended(j)) asked.add(o.id);
}

async function tick() {
  if (busy) return;
  busy = true;
  try {
    const s = await get('/state');
    if (s && s.run !== seen) { seen = s.run; rows = {}; maps = {}; asked.clear(); forget() }
    state = s;
    if (s) await Promise.all(s.orders.map(readOrder));
    draw();
    const mark = s ? s.run + !!s.finished : '';
    if (mark !== shown) { shown = mark; await drawRuns() }
    $('off').hidden = true;
  } catch (e) {
    $('off').hidden = false; $('quick').disabled = $('medium').disabled = $('full').disabled = true;
  }
  busy = false;
}

function start() {
  if (SAVED) { state = SAVED.state; rows = SAVED.live; maps = SAVED.maps; $('controls').hidden = true; return draw() }
  $('quick').onclick = () => post('/run', {mode: 'quick', ref: $('ref').value});
  $('medium').onclick = () => post('/run', {mode: 'medium', ref: $('ref').value});
  $('full').onclick = () => post('/run', {mode: 'full', ref: $('ref').value});
  $('stop').onclick = () => post('/stop');
  tick();
  setInterval(() => { if (!document.hidden || !state) tick() }, 1000);
}
addEventListener('resize', () => state && drawDetail());
