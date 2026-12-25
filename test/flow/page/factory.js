// The simulated lines: the list on the left and the chosen one with its curve, its map and its stock on the right.
const TINT = {6001: '#4f9bff', 6002: '#ff6a5c', 6003: '#ffd54d', 6004: '#b57bff', 6005: '#54d884', 6006: '#eef6ff'};
const KIND = [['在跑', '#2aa9d6'], ['时开时停', '#1d6a94'], ['缺料', '#f0a63a'], ['产物已满', '#7b8fa5']];
const SUPPLY = '#7b8fa5', DEMAND = '#2aa9d6';
let pick = '', auto = '', at = -1, zoom = 1, playing = 0;

function forget() { pick = auto = ''; at = -1; zoom = 1; stopPlay(); $('orders').innerHTML = ''; $('detail').dataset.of = '' }
const frames = id => (rows[id] || []).filter(r => r.state);
const hex = item => {
  const c = TINT[item] || '#8fb0cf';
  return `<svg class="hex" viewBox="0 0 22 22" aria-hidden="true"><path d="M11 1.500 19.200 6.200v9.600L11 20.500 2.800 15.800V6.200z" fill="${c}" fill-opacity=".2" stroke="${c}" stroke-width="1.500" stroke-linejoin="round"/><path d="M11 11 19.200 6.200M11 11v9.500M11 11 2.800 6.200" stroke="${c}" stroke-opacity=".6" fill="none"/></svg>`;
};

// where a moment and a rate lie on the drawing
function frame(list, goal, w, h, pad) {
  const end = Math.max(600, ...list.map(r => r.t)), top = Math.max(goal * 1.15, ...list.map(r => r.rate)) || 1;
  const x = t => pad.l + (w - pad.l - pad.r) * t / end, y = v => pad.t + (h - pad.t - pad.b) * (1 - v / top);
  const line = list.map(r => x(r.t).toFixed(1) + ',' + y(r.rate).toFixed(1)).join(' ');
  return {x, y, end, top, line: `${x(0)},${y(0)} ${line}`, area: `${x(0)},${y(0)} ${line} ${x(list.length ? list[list.length - 1].t : 0)},${y(0)}`};
}

function spark(list, goal) {
  const f = frame(list, goal, 84, 22, {l: 0, r: 0, t: 2, b: 1});
  return `<svg class="spark" viewBox="0 0 84 22" aria-hidden="true"><line x2="84" y1="${f.y(goal)}" y2="${f.y(goal)}" stroke="#738ba3" stroke-opacity=".6" stroke-dasharray="2 3"/>
    <polygon points="${f.area}" fill="#4cd4e8" fill-opacity=".14"/><polyline points="${f.line}" fill="none" stroke="#4cd4e8" stroke-width="1.500" stroke-linejoin="round"/></svg>`;
}

function chart(list, goal, w, h) {
  const pad = {l: 46, r: 74, t: 12, b: 26}, f = frame(list, goal, w, h, pad), text = 'fill="#738ba3" font-size="12"';
  const step = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000].find(n => f.top / n <= 5) || 2000, m = [5, 10, 15, 20, 30, 60].find(n => f.end / 60 / n <= 8) || 60;
  let s = '<defs><linearGradient id="fade" x2="0" y2="1"><stop stop-color="#4cd4e8" stop-opacity=".32"/><stop offset="1" stop-color="#4cd4e8" stop-opacity=".02"/></linearGradient></defs>';
  for (let v = 0; v <= f.top; v += step) s += `<line x1="${pad.l}" x2="${w - pad.r}" y1="${f.y(v)}" y2="${f.y(v)}" stroke="${v ? '#1a2d43' : '#2b4865'}"/><text x="${pad.l - 10}" y="${f.y(v) + 4}" text-anchor="end" ${text}>${num(v)}</text>`;
  for (let t = 0; t <= f.end / 60; t += m) s += `<text x="${f.x(t * 60)}" y="${h - 6}" text-anchor="middle" ${text}>${t ? t : '0 分'}</text>`;
  s += `<polygon points="${f.area}" fill="url(#fade)"/><line x1="${pad.l}" x2="${w - pad.r}" y1="${f.y(goal)}" y2="${f.y(goal)}" stroke="#a2b8ce" stroke-dasharray="4 4"/><text x="${w - pad.r + 8}" y="${f.y(goal) + 4}" fill="#a2b8ce" font-size="12">目标 ${num(goal)}</text>`;
  s += `<polyline points="${f.line}" fill="none" stroke="#4cd4e8" stroke-width="2" stroke-linejoin="round"/><g id="cross" visibility="hidden"><line y1="${pad.t}" y2="${h - pad.b}" stroke="#a2b8ce" stroke-opacity=".5"/><circle r="4.500" fill="#4cd4e8" stroke="#0e1b2b" stroke-width="2"/></g>`;
  return {...f, pad, w, svg: `<svg width="100%" height="${h}" viewBox="0 0 ${w} ${h}" role="img" aria-label="每分钟产量">${s}</svg>`};
}

// what to show while nobody has chosen: the one that runs, then what went wrong
function chosen() {
  const l = state.orders, of = id => l.find(o => o.id === id), with_ = st => l.filter(o => statusOf(o) === st);
  if (of(pick)) return of(pick);
  const busy = with_('run'), live = busy.filter(o => frames(o.id).length), running = live.length ? live : busy;
  if (!(of(auto) && (running.includes(of(auto)) || !running.length && !state.finished))) auto = (running[0] || with_('bad')[0] || with_('known')[0] || with_('ok')[0] || l[0])?.id || '';
  return of(auto);
}

function drawOrders() {
  const l = state.orders, of = st => l.filter(o => statusOf(o) === st).length, done = of('ok') + of('known') + of('bad'), now = chosen();
  const idle = l.every(o => ['wait', 'skip'].includes(statusOf(o)));
  $('orderPart').hidden = !l.length; $('detail').hidden = idle; $('orders').parentElement.classList.toggle('idle', idle);
  $('orderNote').textContent = done < l.length ? `${done} / ${l.length}` : (of('bad') ? `${of('bad')} 张没过，` : '') + '点一张看它怎么跑';
  for (const o of l) {
    let b = $('o-' + o.id);
    if (!b) {
      b = document.createElement('button'); b.id = 'o-' + o.id; $('orders').append(b);
      b.onclick = () => { pick = o.id; at = -1; zoom = 1; stopPlay(); $('detail').dataset.of = ''; draw() };
    }
    const st = statusOf(o), list = rows[o.id] || [], last = list[list.length - 1], rate = o.result && !o.result.why ? o.result.steady : last?.rate;
    const word = st !== 'run' ? WORD[st] : last ? `第 ${Math.round(last.t / 60)} 分钟` : job('plan-' + o.id)?.status === 'run' ? '排图中' : job('place-' + o.id)?.status === 'run' ? '找位置' : '搭建中';
    b.className = `order ${st}${o === now && !idle ? ' on' : ''}`; b.setAttribute('aria-pressed', o === now);
    put(b, `${hex(o.item)}<span class="n">${esc(o.title)}</span><span class="s ${st}">${word}</span>${rate == null ? '' : `<span class="r"><b>${num(rate, 1)}</b> / ${num(o.rate)}</span>${list.length > 1 ? spark(list, o.rate) : ''}`}`);
  }
}

// one letter per machine box: a–j lacks material, A–J has no room for its product, the later the letter the more it ran
const kindOf = c => { const full = c < 'a', n = c.charCodeAt(0) - (full ? 65 : 97); return n >= 9 ? 0 : n >= 3 ? 1 : full ? 3 : 2 };
const ranOf = c => ((c < 'a' ? c.charCodeAt(0) - 65 : c.charCodeAt(0) - 97) + 1) * 10;

function drawMap(m, row) {
  const c = $('canvas'), g = c.getContext('2d'), r = devicePixelRatio || 1;
  if (!m.w) {
    m.w = m.h = 10;  // with an edge of four cells, because a tower's place is its middle
    const grow = (x, y) => { m.w = Math.max(m.w, x + 8); m.h = Math.max(m.h, y + 8) };
    m.boxes.forEach(b => grow(b[0], b[1])); m.towers.forEach(t => grow(t[0], t[1]));
    for (let i = 0; i < m.belts.length; i += 2) grow(m.belts[i], m.belts[i + 1]);
  }
  const k = m.k = Math.min(($('map').clientWidth - 2) / m.w, 440 / m.h, 13) * zoom, X = x => (x + 4) * k, Y = y => (m.h - y - 4) * k;
  c.width = Math.ceil(m.w * k * r); c.height = Math.ceil(m.h * k * r); c.style.width = m.w * k + 'px'; c.style.height = m.h * k + 'px';
  g.scale(r, r);
  g.fillStyle = '#2b4865';
  const d = Math.max(.8, k * .45);
  for (let i = 0; i < m.belts.length; i += 2) g.fillRect(X(m.belts[i]) - d / 2, Y(m.belts[i + 1]) - d / 2, d, d);
  const gap = Math.min(1.5, k * .3), round = Math.min(3, k * .4);
  m.boxes.forEach((b, i) => {
    const w = Math.max(1, b[2] * k - gap), h = Math.max(1, b[3] * k - gap);
    g.fillStyle = row.state[i] ? KIND[kindOf(row.state[i])][1] : '#33475c';
    g.beginPath(); g.roundRect(X(b[0]) - w / 2, Y(b[1]) - h / 2, w, h, round); g.fill();
  });
  g.strokeStyle = '#edf6ff'; g.fillStyle = '#edf6ff33'; g.lineWidth = Math.max(1, k * .3);
  for (const t of m.towers) { g.beginPath(); g.arc(X(t[0]), Y(t[1]), Math.max(2, 3 * k), 0, 7); g.fill(); g.stroke() }
}

function boxUnder(e, m) {
  const q = $('canvas').getBoundingClientRect(), x = (e.clientX - q.left) / m.k - 4, y = m.h - (e.clientY - q.top) / m.k - 4;
  return m.boxes.findIndex(b => Math.abs(b[0] - x) <= b[2] / 2 && Math.abs(b[1] - y) <= b[3] / 2);
}

function stopPlay() { clearInterval(playing); playing = 0; if ($('play')) $('play').textContent = '▶' }
function play(id) {
  if (playing) return stopPlay();
  if (at < 0) at = 0;
  $('play').textContent = '❚❚';
  playing = setInterval(() => { if (++at >= frames(id).length - 1) { at = -1; stopPlay() } drawDetail() }, 140);
}

function versus(o) {
  if (!o.base || !o.plan) return '';
  const d = [['件数', 'parts'], ['占地', 'cells'], ['图纸', 'sheets']].map(([n, k]) => {
    const p = (o.plan[k] - o.base[k]) / o.base[k] * 100;
    return p ? `${n} ${p > 0 ? '+' : '−'}${Math.max(.1, Math.abs(p)).toFixed(1)}%` : '';
  }).filter(Boolean);
  const a = o.base.stand, b = o.stand;
  if (a && b && a.good !== b.good) d.push(`能放的行 ${a.good} → ${b.good}`);
  return d.length ? '比上一版 ' + d.join('，') : '图纸和上一版一样';
}
