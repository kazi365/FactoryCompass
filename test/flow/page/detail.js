// The chosen line in full.
function skeleton(o) {
  $('detail').dataset.of = o.id;
  $('detail').innerHTML = `<div class="title">${hex(o.item)}<b>${esc(o.title)}</b><span class="chip" id="state"></span><span class="grow"></span><span class="faint" id="versus"></span></div>
    <div class="quiet" id="why"></div><div class="tiles" id="tiles"></div><div id="stand"></div><h3>每分钟产量</h3><div id="curve"></div>
    <div id="live"><div class="part"><h3>工厂实况</h3><span class="grow"></span><button class="small" id="more"></button></div>
      <div class="map" id="map"><canvas id="canvas"></canvas></div><div class="keys" id="keys"></div>
      <div class="time" id="time"><button id="play" aria-label="回放">▶</button><input type="range" id="slide" min="0" aria-label="游戏时间"><span class="num quiet" id="at"></span></div>
      <div class="two"><div><h3 id="lackHead">各工序</h3><div class="rows" id="recipes"></div></div>
        <div id="stockPart"><h3>物流塔库存</h3><div class="keys" style="margin:-4px 0 6px"><span><i style="background:${SUPPLY}"></i>供应格</span><span><i style="background:${DEMAND}"></i>需求格</span></div><div class="rows" id="goods"></div></div></div></div>`;
  $('slide').oninput = e => { stopPlay(); at = +e.target.value; if (at >= frames(o.id).length - 1) at = -1; drawDetail() };
  $('play').onclick = () => play(o.id);
  $('more').onclick = () => { zoom = zoom === 1 ? 3 : 1; drawDetail() };
  $('map').onclick = e => {  // a click looks closer at that very place
    const c = $('canvas').getBoundingClientRect(), x = (e.clientX - c.left) / c.width, y = (e.clientY - c.top) / c.height, box = $('map');
    zoom = zoom === 1 ? 3 : 1; drawDetail();
    box.scrollTo($('canvas').offsetWidth * x - box.clientWidth / 2, $('canvas').offsetHeight * y - box.clientHeight / 2);
  };
  $('map').onmousemove = e => {
    const m = maps[o.id], l = frames(o.id), row = l[at < 0 ? l.length - 1 : at], i = m?.k ? boxUnder(e, m) : -1;
    if (i < 0) return hide();
    const b = m.boxes[i], c = row?.state[i];
    tip(e, `<b>${esc(m.recipes[b[4]]?.name || '没有配方')}</b>${b[5] > 1 ? `，叠 ${b[5]} 层` : ''}${c ? `<br>${KIND[kindOf(c)][0]}，开工约 ${ranOf(c)}%` : ''}`);
  };
  $('map').onmouseleave = hide;
}

function drawDetail() {
  const o = chosen(), box = $('detail');
  if (!o || box.hidden) return;
  if (box.dataset.of !== o.id) skeleton(o);
  const st = statusOf(o), r = o.result, p = o.plan, list = rows[o.id] || [], full = frames(o.id), m = maps[o.id], last = list[list.length - 1];
  $('state').className = 'chip ' + st; $('state').textContent = WORD[st];
  $('versus').textContent = versus(o);
  $('why').textContent = [r?.why || (r?.known ? '上一版就达不到目标，这次没有变差' : ''), o.late ? `后期科技，运输机每架 ${o.drone} 件` : '前期科技', '南北纬 ' + o.place].filter(Boolean).join(' · ');

  const steady = r && !r.why ? r.steady : null, tile = (n, v, more = '') => v == null ? '' : `<div class="tile"><span>${n}</span><b>${v}</b> <small>${more}</small></div>`;
  put($('tiles'), tile(steady == null ? '现在的产量' : '稳定产量', steady ?? last?.rate, `/ ${num(o.rate)}`).replace(/<b>([\d.]+)</, (_, v) => `<b class="${!r || st === 'run' ? '' : r.known ? 'known' : r.ok ? '' : 'bad'}">${num(v, 1)}<`)
    + (r && !r.why ? tile('首次达到目标', r.reach ? `第 ${r.reach} 分钟` : '没达到') : '')
    + (o.stand ? tile('能放的行', num(o.stand.good), '/ ' + num(o.stand.rows)).replace('<b>', `<b class="${o.stand.ok ? '' : 'bad'}">`) : '')
    + (p ? tile('图纸', num(p.sheets) + ' 张', many(p.parts) + ' 件') : '')
    + (m ? tile('机器', num(m.boxes.reduce((a, b) => a + b[5], 0)), '台') + (m.towerCount ? tile('物流塔', num(m.towerCount), '座') : '') : '')
    + (last?.mw ? tile('用电', last.mw >= 1000 ? num(last.mw / 1000, 2) : num(last.mw), last.mw >= 1000 ? 'GW' : 'MW') : ''));

  put($('stand'), standing(o));
  const wide = Math.max(320, $('curve').clientWidth || 900), c = chart(list, o.rate, wide, 210);
  const nowhere = o.stand && o.stand.at.length < o.stand.sheets.length;
  const wait = st === 'wait' ? '还没轮到这张单' : !p ? st === 'run' ? '正在排图…' : '没有图纸' : nowhere ? '没有能放的位置，没有跑' : job('place-' + o.id)?.status === 'run' ? '正在逐行试能不能放…' : '正在搭建工厂…';
  put($('curve'), list.length ? c.svg : `<p class="quiet">${wait}</p>`);
  $('curve').onmousemove = e => {
    if (!list.length) return;
    const t = (e.clientX - $('curve').getBoundingClientRect().left - c.pad.l) / (c.w - c.pad.l - c.pad.r) * c.end;
    const near = list.reduce((a, b) => Math.abs(b.t - t) < Math.abs(a.t - t) ? b : a), g = $('cross');
    g.setAttribute('visibility', 'visible'); g.setAttribute('transform', `translate(${c.x(near.t)} 0)`); g.lastElementChild.setAttribute('cy', c.y(near.rate));
    tip(e, `第 ${num(near.t / 60, 1)} 分钟<br><b>${num(near.rate, 1)}</b> 每分钟${near.fly ? `<br>空中运输机 ${num(near.fly)} 架` : ''}`);
  };
  $('curve').onmouseleave = () => { hide(); $('cross')?.setAttribute('visibility', 'hidden') };

  $('live').hidden = !full.length || !m;
  if (!full.length || !m) return;
  const i = at < 0 ? full.length - 1 : Math.min(at, full.length - 1), row = full[i];
  $('time').hidden = full.length < 2; $('slide').max = full.length - 1; $('slide').value = i; $('at').textContent = `第 ${num(row.t / 60, 1)} 分钟`;
  $('more').textContent = zoom === 1 ? '放大' : '缩小'; $('map').style.cursor = zoom === 1 ? 'zoom-in' : 'zoom-out';
  drawMap(m, row);

  const n = [0, 0, 0, 0];
  [...row.state].forEach((s, k) => n[kindOf(s)] += m.boxes[k][5]);
  put($('keys'), KIND.map(([w, color], k) => `<span><i style="background:${color}"></i>${w} ${num(n[k])}</span>`).join('')
    + (m.towerCount ? `<span><i style="border:2px solid #edf6ff;border-radius:50%"></i>物流塔 ${num(m.towerCount)}</span><span>空中运输机 ${num(row.fly)}</span>` : ''));

  const flex = (v, color) => v ? `<i style="flex:${v};background:${color}"></i>` : '';
  put($('recipes'), m.recipes.map((x, k) => [x, row.share[k]]).sort((a, b) => a[1][0] - b[1][0]).map(([x, s]) =>
    `<div class="row" title="开工 ${s[0]}%，缺料 ${s[1]}%，产物已满 ${s[2]}%"><span class="n">${esc(x.name)}<small>${num(x.n)} 台</small></span><span class="mix">${flex(s[0], KIND[0][1])}${flex(s[1], KIND[2][1])}${flex(s[2], KIND[3][1])}</span><span class="v">开工 ${s[0]}%</span></div>`).join(''));

  $('stockPart').hidden = !m.goods.length;
  const track = (have, most, color) => most ? `<span class="track"><i style="width:${have / most * 100}%;background:${color}"></i></span>` : '';
  put($('goods'), m.goods.map((x, k) => [x, row.stock[k]]).sort((a, b) => b[1][4] - a[1][4]).map(([x, s]) =>
    `<div class="row" title="供应 ${num(s[0])} / ${num(s[1])}，需求 ${num(s[2])} / ${num(s[3])}"><span class="n">${esc(x.name)}</span><span class="stock">${track(s[0], s[1], SUPPLY)}${track(s[2], s[3], DEMAND)}</span><span class="v ${s[4] ? 'known' : ''}">${s[4] ? `${s[4]} / ${s[5]} 格空` : s[5] ? '有货' : ''}</span></div>`).join(''));
}

function tip(e, html) {
  const t = $('tip');
  t.innerHTML = html; t.hidden = false;
  t.style.left = Math.min(innerWidth - t.offsetWidth - 8, e.clientX + 14) + 'px';
  t.style.top = (e.clientY + t.offsetHeight + 22 > innerHeight ? e.clientY - t.offsetHeight - 12 : e.clientY + 16) + 'px';
}
function hide() { $('tip').hidden = true }

start();
