// Where the game lets each sheet stand. A row is 0.36 degrees. Like the text on a sheet, the page names a place by the middle of the sheet.
const TROUBLE = {Collide: '碰撞', ConnWithErrorBuilding: '连带出错', PowerTooClose: '供电设备太近', TowerTooClose: '物流塔太近', TooFar: '太远', TooClose: '太近', TooSkew: '太斜', OutOfVerticalConstructionHeight: '叠得太高'};
const lat = (r, s) => { const v = (r + (s.high - 1) / 2) * .36; return Math.abs(v) < .01 ? '赤道' : `${v < 0 ? '南纬' : '北纬'} ${Math.abs(v).toFixed(1)}°` };
const turn = t => t ? '转 180°' : '正放';
const name = s => /[\w.]$/.test(s) ? s + ' ' : s;

function reason(b, s, zone) {
  return `中心放在${lat(b.row, s)}${zone ? `（${turn(b.turned)}）` : ' '}会报 ` + (b.sum.map(([k, n]) => `${num(n)} 件${TROUBLE[k] || k}`).join('、') || '跨了纬度带')
    + b.pairs.map(([x, y, n, deep], i) => `${i ? '；' : '。'}${x === y ? `相邻的${name(x)}` : `${name(x)}和${name(y)}`}有 ${n} 处相撞，最深 ${num(deep, 1)} 毫米`).join('');
}

function standing(o) {
  if (!o.stand) return '';
  const many = o.stand.sheets.length > 1;
  return '<h3>能放的位置 <small>每格是一行，绿色能放，黄色只有一个朝向能放。蓝线是图纸说明里建议的位置，白框是模拟用的</small></h3>' + o.stand.sheets.map((s, i) => {
    const up = new Set(s.good), down = s.turned && new Set(s.turned), at = o.stand.at.find(a => a.file === s.file), centre = new Set(s.centre);
    const used = at && (o.zone && at.row < 0 ? -at.row - s.high + 1 : at.row);  // drawn on the northern half, the south is its mirror
    const cells = s.rows.map(r => {
      const n = up.has(r) + (down ? down.has(r) : up.has(r)), word = n === 2 ? '能放' : n ? `只有${turn(!up.has(r))}能放` : '不能放';
      return `<i class="${n === 2 ? 'y' : n ? 'h' : ''}${centre.has(r) ? ' mid' : ''}${r === used ? ' at' : ''}" title="中心在${lat(r, s)}（第 ${r} 行）：${word}"></i>`;
    }).join('');
    const none = !s.good.length && !s.turned?.length;
    const state = !s.rows.length ? '比这段纬度还高，放不下' : none ? '哪一行都放不下' : s.refused.length ? '建议的位置放不下' : '建议的位置能放';
    const list = [];
    if (s.over.length) list.push(`插件说能放、游戏不让放的有 ${s.over.length} 处：` + s.over.slice(0, 4).map(x => `${lat(x.row, s)}（${turn(x.turned)}）`).join('、') + (s.over.length > 4 ? ' 等' : ''));
    if (s.refused.length || s.bad) list.push((s.refused.length ? '' : '最接近能放的一行：') + reason(s.refused[0] || s.bad, s, o.zone));
    const wrong = !s.rows.length || none || s.refused.length;
    return `<div class="stand"><div class="t"><span>${many ? `第 ${i + 1} 张：` : ''}<b class="${wrong ? 'bad' : 'ok'}">${state}</b></span><span class="grow"></span><span class="faint">${down ? '正放 ' : ''}${s.good.length} / ${s.rows.length} 行${down ? `，转 180° ${s.turned.length} 行` : ''}</span></div>
      <div class="cells">${cells}</div>${list.map(x => `<div class="faint">${esc(x)}</div>`).join('')}</div>`;
  }).join('');
}
