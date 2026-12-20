// Debug trace (2026-12-19, AI follow-up pass): one AI-only match, logging every AI ground unit that has an order but
// has not moved .4 tiles in 15 s while out of combat (the behaviour probe's "stuck" test) for 30 s: its type, role,
// where it is relative to its own nearest building (inside its footprint? at a facility door?), its goal and path, what
// blocks it (movers within 1.2 tiles, whether it can stand where it is), and whether it ever got free.
// Usage: node tools/ai-stuck-trace.mjs map seed minutes [--sim=dir]
import { pathToFileURL } from 'node:url';
import { MAPS_BY_ID } from '../server/sim/mapCatalog.js';
const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [map = 'crossroads', seedArg = '1', minArg = '35'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const def = MAPS_BY_ID[map];
globalThis.SE_MAP_SIZE = def.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(SIM + 'actionGame.js');
const { ACTION_UNITS } = await import(SIM + 'actionDefinitions.js');
const n = def.players, seed = +seedArg;
const P = ['warlord', 'merchant', 'builder'];
const g = new ActionGame({ id: 'stuck', seed, map, slots: Array.from({ length: n }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + seed) % 3] })) });
const roleOf = (u) => {
  const p = g.civs[u.owner].aiPlan; if (!p) return 'none';
  if (p.scoutId === u.id) return 'scout';
  if ((p.wounded || []).includes(u.id)) return 'wounded';
  if (p.guard && p.guard.until > g.time && p.guard.ids.includes(u.id)) return 'guard';
  if ((p.pickets || []).some((k) => k.unit === u.id)) return 'picket';
  if (p.probe?.ids?.includes(u.id)) return 'probe';
  if ((p.troops || []).includes(u.id)) return 'troops:' + p.state;
  return 'free';
};
const D = (a, b) => Math.hypot(g.dx(a.x, b.x), a.z - b.z);
const per = new Map(); let episodes = 0, isoEp = 0;
const WATCH = flags.watch ? String(flags.watch).split(':').map(Number) : null;
// which ways the unit could step (canMove .15 in 16 directions from north clockwise; '#' blocked by ground or
// structures), its heading against its next waypoint, and whether the straight line there is open
function diag(u, d) {
  let ring = '';
  for (let k = 0; k < 16; k++) { const a = k * Math.PI / 8; ring += g.nav.canMove(u, u.x + Math.sin(a) * .15, u.z + Math.cos(a) * .15, d) ? '.' : '#'; }
  const wp = u.path?.[0] || u.goal; if (!wp) return "idle";
  return `ring ${ring} yaw ${Math.atan2(Math.sin(u.yaw), Math.cos(u.yaw)).toFixed(2)} want ${Math.atan2(wp.x - u.x, wp.z - u.z).toFixed(2)} wp (${wp.x.toFixed(1)},${wp.z.toFixed(1)}) @${D(u, wp).toFixed(2)} line ${g.nav.line(u, wp, d)} wpStand ${g.nav.canStand(wp.x, wp.z, d)} rev ${u.reverse}`;
}
for (let i = 1; i <= +minArg * 600 && !g.over; i++) {
  g.tick(); g.outbox.length = 0;
  // --watch=id:from:to logs that unit every tick between those game times (s)
  if (WATCH && g.time >= WATCH[1] && g.time <= WATCH[2]) {
    const u = g.units.get(WATCH[0]);
    if (u) console.log(`  t${g.time.toFixed(1)} (${u.x.toFixed(3)},${u.z.toFixed(3)}) yaw ${Math.atan2(Math.sin(u.yaw), Math.cos(u.yaw)).toFixed(3)} speed ${u.speed.toFixed(3)} blocked ${u.blocked} stall ${u.stall} side ${u.sideStep} avoid ${u.avoidSide}/${(u.avoidUntil - g.time).toFixed(1)} ghost ${(u.ghostUntil - g.time).toFixed(1)} path ${u.path.slice(0, 3).map((p) => `(${p.x.toFixed(2)},${p.z.toFixed(2)})`).join(' ')} goal (${u.goal?.x.toFixed(1)},${u.goal?.z.toFixed(1)}) posture ${u.posture} rev ${u.reverse} ${diag(u, ACTION_UNITS[u.type])}`);
  }
  if (i % 10) continue;
  for (const u of g.units.values()) {
    const c = g.civs[u.owner]; if (!c?.isAI || c.horde || u.auto) continue;
    const d = ACTION_UNITS[u.type]; if (!d || d.air) continue;
    let s = per.get(u.id); if (!s) per.set(u.id, s = { trail: [], still: 0, born: g.time });
    s.trail.push(u.x, u.z); if (s.trail.length > 32) s.trail.splice(0, 2);
    if (u.goal && s.trail.length >= 32 && g.time - (u.lastCombat ?? -99) > 5 && !u.setupUntil && !u.braced && !u.waitingCrossing) {
      const moved = Math.hypot(g.dx(u.x, s.trail[0]), u.z - s.trail[1]);
      if (moved < .4) {
        s.still++;
        if (s.still === 30) {
          episodes++;
          let nb = null, nd = Infinity;
          for (const b of g.buildings.values()) if (b.owner === u.owner) { const dd = D(u, b); if (dd < nd) { nd = dd; nb = b; } }
          const near = g.movers.query(u.x, u.z, 1.4, []).filter((v) => v !== u && v.hp > 0).map((v) => `${v.type}#${v.id}${v.owner === u.owner ? '' : '/o' + v.owner}${v.goal ? '' : '/idle'}@${D(u, v).toFixed(2)}`);
          const pathLen = u.path?.length ?? 0;
          console.log(`${Math.round(g.time)}s civ${u.owner} #${u.id} ${u.type} age ${Math.round(g.time - s.born)}s role ${roleOf(u)} mode ${u.mode} at (${u.x.toFixed(1)},${u.z.toFixed(1)}) ` +
            `goal (${u.goal.x.toFixed(1)},${u.goal.z.toFixed(1)}) dist ${D(u, u.goal).toFixed(1)} path ${pathLen} blocked ${u.blocked} canStand ${g.nav.canStand(u.x, u.z, d)} speed ${(u.speed ?? 0).toFixed(2)} ` +
            `nearest own ${nb?.type}#${nb?.id} r${nb?.radius?.toFixed(2)} @${nd.toFixed(2)}${nb?.done === false ? ' (unfinished)' : ''} | movers: ${near.join(' ') || '-'}` +
            ` | ladder stall ${u.stall} episodes ${u.stuckEpisodes} replans ${u.stuckReplans} blockedReplans ${u.blockedReplans} goalStall ${u.goalStall} | ` + diag(u, d));
          s.ep = { t: g.time };
        }
      } else { if (s.ep) { console.log(`   #${u.id} free after ${Math.round(g.time - s.ep.t + 30)}s`); s.ep = null; } s.still = 0; }
    } else { if (s.ep) { console.log(`   #${u.id} released (${u.goal ? 'combat/setup' : 'order cleared'}) after ${Math.round(g.time - s.ep.t + 30)}s`); s.ep = null; } s.still = 0; }
    // --iso: the probe's isolation test (armed ground unit over 8 from any friendly unit and 12 from its own buildings
    // for 60 s), logged with the unit's role and, for operation troops, where it is against the plan's target
    if (flags.iso && d.weapon && d.cat !== 'support' && u.type !== 'scout_buggy') {
      const friend = g.movers.query(u.x, u.z, 8, []).some((v) => v !== u && v.hp > 0 && !v.auto && g.allied(u.owner, v.owner) && D(u, v) <= 8);
      let nearB = false; for (const b of g.buildings.values()) if (b.owner === u.owner && D(u, b) <= 12) { nearB = true; break; }
      if (!friend && !nearB) {
        s.iso = (s.iso || 0) + 1;
        if (s.iso === 61) {
          isoEp++;
          const p = c.aiPlan, tgt = p?.target != null ? g.siteById.get(p.target) : null;
          const mates = (p?.troops || []).map((id) => g.units.get(id)).filter((v) => v && v !== u);
          const md = mates.length ? Math.min(...mates.map((v) => D(u, v))) : -1;
          const onWay = mates.filter((v) => v.goal && tgt && D(v.goal, tgt) < 4).length;
          console.log(`ISO ${Math.round(g.time)}s civ${u.owner} #${u.id} ${u.type} role ${roleOf(u)} mode ${u.mode} goal ${u.goal ? `(${u.goal.x.toFixed(0)},${u.goal.z.toFixed(0)})` : '-'} ` +
            `target ${tgt ? `${tgt.id}@${D(u, tgt).toFixed(1)} goal->target ${u.goal ? D(u.goal, tgt).toFixed(1) : '-'}` : '-'} troops ${mates.length + 1} nearest mate ${md.toFixed(1)} mates heading there ${onWay} ` +
            `holders ${mates.filter((v) => tgt && D(v, tgt) < tgt.radius).length} age ${Math.round(g.time - s.born)}s march ${p?.march ? (p.march.off ? "off" : `b${p.march.batches} sent${p.march.sent.length} t${Math.round(g.time - p.march.at)} muster@${D(u, { x: p.march.x, z: p.march.z }).toFixed(1)} reach ${g.nav.componentOf(u.tile, d)}/${g.nav.componentOf(tgt?.tile ?? 0, d)}`) : "-"}`);
        }
      } else s.iso = 0;
    }
  }
  if (i % 1000 === 0) for (const id of per.keys()) if (!g.units.has(id)) per.delete(id);
}
console.error(`${episodes} stuck episodes, ${isoEp} isolated`);
