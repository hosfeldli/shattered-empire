// Static balance catalog (combat agent, 2026-12-12). Imports only the definition modules (no game ticks) and prints
// markdown tables: effective unit stats, structures, and a DPS / time-to-kill matrix that mirrors the formula in
// actionCombat.fire + damageActionTarget (open ground, mid range 60% of reach, green, full squad, no upgrades, frontal).
// Usage: node tools/balance-catalog.mjs [--facing=front|side|rear] > out.md
import { ACTION_UNITS as U, ACTION_BUILDINGS as B, SQUAD_MEN } from '../server/sim/actionDefinitions.js';
import { WEAPONS as W } from '../server/sim/weapons.js';
const facingArg = (process.argv.find((a) => a.startsWith('--facing=')) || '--facing=front').slice(9);
let armourFacing = null;
try { armourFacing = (await import('../server/sim/armour.js')).armourVs; } catch (e) { console.error('armour tables unavailable:', e.message); }
const SMALL = new Set(['carbine', 'rifle', 'smg_team', 'mg', 'mg_light', 'pistol', 'coax']);
const LOWAIR = { carbine: .04, rifle: .05, smg_team: .06, mg: .3, mg_light: .15 };   // actionCombat.SMALL_ARMS_VS_LOWAIR (counters pass 2026-12-20)
const FORT = { smallArms: .35, autocannon: .6, flak: .5, mortar: .65 };
const f1 = (v) => (v == null || !isFinite(v) ? '—' : Math.abs(v) >= 100 ? v.toFixed(0) : v.toFixed(1));
const value = (c) => (c.materials || 0) + 2 * (c.energy || 0);
function vs(wk, d) {
  const w = W[wk]; if (!w) return 0;
  if (d.air) { if (w.targets.includes('air')) return w.airMul || 1; if (w.targets.includes('lowair') && d.alt !== 'high') return w.airMul || 1; return d.alt !== 'high' ? LOWAIR[wk] || 0 : 0; }
  return w.targets.includes('ground') ? w.groundMul || 1 : 0;
}
function killCap(wk, blast, alive, heavy) {
  if (blast > 0) { const share = Math.min(1, (blast * .6 / .52) ** 2); const cap = Math.max(1, Math.min(alive, Math.ceil(alive * share - 1e-9)));
    return heavy ? Math.min(alive, Math.max(cap, Math.ceil(alive * .45))) : cap; }
  const w = W[wk]; if (w.mode === 'hitscan') return Math.max(1, w.burst || 1);
  return Math.max(1, Math.round((w.he || 0) * 5)) * (heavy ? 2 : 1);
}
// one shot of attacker a (def) at target t (def or building def) → { dmg, cd }
function shot(a, t, isBld, facing = facingArg) {
  const wk = a.weapon, w = W[wk]; if (!w) return null;
  let dmg = (a.atk ?? a.attack) * 1.65;
  if (isBld) dmg *= a.antiBuilding || .85; else if (a.vsInfantry && t.move === 'infantry') dmg *= a.vsInfantry;
  if (a.men > 1 && w.mode === 'hitscan') dmg *= .9;   // range falloff at 60% of reach
  let m = isBld ? (w.targets.includes('ground') ? w.groundMul || 1 : 0) : vs(wk, t);
  if (!m) return null;
  if (!isBld) {
    if (t.aaVulnerable && (w.targets.includes('air') || w.targets.includes('lowair'))) m *= t.aaVulnerable;
    if (t.move === 'tracked') m *= w.vsArmor ?? 1; else if (t.move === 'wheeled') m *= w.vsLight ?? w.vsArmor ?? 1;
    if (t.move === 'tracked' && SMALL.has(wk)) m *= .5; else if (t.move === 'infantry') m *= w.vsInf ?? 1;   // counters pass 2026-12-20
    if (armourFacing && !t.air && t.move !== 'infantry') m *= armourFacing(t, wk, facing, !!w.arc || !!a.air).mult;
  } else if (t.armor === 'fortified') m *= SMALL.has(wk) ? FORT.smallArms : FORT[wk] ?? 1;
  let d = Math.max(!isBld && (t.move === 'tracked' || t.air) && SMALL.has(wk) ? 0 : 1, Math.round(dmg * m - (isBld ? 0 : t.def || 0) * .2));
  const blast = a.blast || (w.blast ? w.blast * .92 : 0);
  if (!isBld && t.move === 'infantry' && t.men > 1) d = Math.min(d, killCap(wk, blast, t.men, !!a.vsInfantry) * t.hp / t.men);
  if (a.burst?.shots && isBld === false) { /* structure burst */ }
  const cd = a.burst ? (a.burst.gap * (a.burst.shots - 1) + a.burst.rest) / a.burst.shots : a.fireCooldown ?? w.cooldown;
  if (a.burst) d *= a.burst.share;
  return { dmg: d, cd };
}
function dps(a, t, isBld) {
  const s = shot(a, t, isBld); let v = s ? s.dmg / s.cd : 0;
  if (a.coax && !isBld && t.move === 'infantry') { const c = shot({ ...a, weapon: 'coax', atk: a.coax.atk, vsInfantry: 0, blast: 0, fireCooldown: a.coax.cooldown, men: 0 }, t, false); if (c) v += c.dmg / a.coax.cooldown; }
  if (a.atgm && (isBld ? t.armor === 'fortified' : !t.air && (t.move === 'tracked' || t.move === 'wheeled'))) {
    let m = isBld ? 1 : 1.3; if (armourFacing && !isBld) m *= armourFacing(t, 'missile', facingArg, false).mult;
    v += Math.max(1, Math.round(a.atgm.damage * m - (isBld ? 0 : t.def) * .2)) / a.atgm.cooldown;
  }
  return v;
}
const out = [];
out.push(`## Units (effective action-RTS values)\n`);
out.push('| key | name | tier | facility | cost m/e | value | time s | cap | hp | men | def | atk | weapon | cd s | range | min | speed | vision | ability | extras |');
out.push('|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|');
for (const [k, d] of Object.entries(U)) {
  const ex = [d.blast && `blast ${d.blast}`, d.coax && `coax ${d.coax.atk}/${d.coax.cooldown}s r${d.coax.range}`, d.atgm && `ATGM ${d.atgm.damage}/${d.atgm.cooldown}s r${d.atgm.range}`, d.vsInfantry && `vsInf ×${d.vsInfantry}`,
    d.setup && `setup ${d.setup}s`, d.antiBuilding !== 1 && `vsBld ×${(+d.antiBuilding).toFixed(2)}`, d.aaVulnerable && `AA-vuln ×${d.aaVulnerable}`, d.fuel && `fuel ${d.fuel}s`, d.clearsForest && 'clears forest', d.auto && 'auto (not trainable)'].filter(Boolean).join('; ');
  out.push(`| ${k} | ${d.name} | ${d.tier} | ${d.facility} | ${d.cost.materials}/${d.cost.energy || 0} | ${value(d.cost)} | ${d.time} | ${d.capacity} | ${d.hp} | ${d.men || 0} | ${d.def} | ${d.atk} | ${d.weapon || '—'} | ${f1(d.fireCooldown ?? W[d.weapon]?.cooldown)} | ${f1(d.range)} | ${d.minRange || ''} | ${f1(d.speed)} | ${f1(d.vision)} | ${d.ability || ''} | ${ex} |`);
}
out.push(`\n## Structures\n`);
out.push('| key | name | tier | cost m/e | time | hp | armour | atk | weapon | range | vision | garrison/fire | notes |');
out.push('|---|---|---|---|---|---|---|---|---|---|---|---|---|');
for (const [k, d] of Object.entries(B)) out.push(`| ${k} | ${d.name} | ${d.tier} | ${d.cost.materials}/${d.cost.energy || 0} | ${d.time} | ${d.hp} | ${d.armor || ''} | ${d.attack || ''} | ${d.attack ? d.weapon : ''} | ${d.range || ''} | ${d.vision || ''} | ${d.garrison ? d.garrison + '/' + d.firingSlots : ''} | ${[d.burst && `burst ${d.burst.shots}×${d.burst.share}`, d.cover && `cover ${d.cover}`, d.repair && `repair ${d.repair}/s`, d.trains && 'trains ' + d.trains.join(', ')].filter(Boolean).join('; ')} |`);
const targets = ['militia', 'rifle_squad', 'anti_armor', 'special_forces', 'mortar_team', 'scout_buggy', 'armored_car', 'mech_infantry', 'exo_infantry', 'tank', 'autonomous_tank', 'field_gun', 'sp_artillery', 'air_defense', 'helicopter', 'fighter', 'bomber'];
const bldTargets = ['bunker', 'depot'];
const attackers = Object.entries(U).filter(([, d]) => d.weapon && !d.auto).map(([k, d]) => [k, d]).concat(Object.entries(B).filter(([, d]) => d.attack).map(([k, d]) => [k, d]));
for (const mode of ['dps', 'ttk', 'eff']) {
  out.push(`\n## ${mode === 'dps' ? 'Sustained DPS' : mode === 'ttk' ? 'Time to kill one target (s)' : 'Cost efficiency: target value destroyed per second per 1000 attacker value'} — ${facingArg} facing\n`);
  out.push('| attacker \\ target | ' + targets.concat(bldTargets).join(' | ') + ' |');
  out.push('|---|' + targets.concat(bldTargets).map(() => '---').join('|') + '|');
  for (const [k, a] of attackers) {
    const row = targets.map((t) => [U[t], false]).concat(bldTargets.map((t) => [B[t], true])).map(([t, isB]) => {
      const v = dps(a, t, isB); if (!v) return '·';
      if (mode === 'dps') return f1(v);
      if (mode === 'ttk') return f1(t.hp / v);
      return a.cost && t.cost ? f1(v / t.hp * value(t.cost) / value(a.cost) * 1000) : '·';
    });
    out.push(`| ${k} | ${row.join(' | ')} |`);
  }
}
console.log(out.join('\n'));
