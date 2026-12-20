// Debug trace (2026-12-19, AI behaviour pass): one AI-only match, logging each AI unit's destination reversals
// (A -> B -> A within 90 s, B over 6 tiles from A) with the unit's role at each change, and the isolated units.
// Usage: node tools/ai-pingpong-trace.mjs map seed minutes [--teams=0,1]
import { MAPS_BY_ID } from '../server/sim/mapCatalog.js';
const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const [map = 'crossroads', seedArg = '1', minArg = '30'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const def = MAPS_BY_ID[map];
globalThis.SE_MAP_SIZE = def.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const teamOf = flags.teams ? String(flags.teams).split(',').map(Number) : null;
const n = teamOf ? teamOf.length : def.players, seed = +seedArg;
const P = ['warlord', 'merchant', 'builder'];
const g = new ActionGame({ id: 'trace', seed, map, slots: Array.from({ length: n }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + seed) % 3] })),
  ...(teamOf ? { teamOf, teamSize: Math.max(...teamOf.map((t) => teamOf.filter((x) => x === t).length)) } : {}) });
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
const per = new Map(), out = [];
const D = (a, b) => Math.hypot(g.dx(a.x, b.x), a.z - b.z);
for (let i = 1; i <= +minArg * 600 && !g.over; i++) {
  g.tick(); g.outbox.length = 0;
  if (i % 10) continue;
  for (const u of g.units.values()) {
    const c = g.civs[u.owner]; if (!c?.isAI || c.horde || u.auto || ACTION_UNITS[u.type].air) continue;
    const goal = u.tacticalResume?.goal || u.goal; if (!goal) continue;
    let s = per.get(u.id); if (!s) per.set(u.id, s = []);
    const last = s[s.length - 1];
    if (last && D(goal, last) <= 3) continue;
    const e = { x: goal.x, z: goal.z, t: g.time, role: roleOf(u), mode: u.mode, state: c.aiPlan.state, ux: u.x, uz: u.z, tac: !!u.tacticalResume, broken: u.brokenUntil > g.time };
    const prev = s[s.length - 2];
    if (prev && last && g.time - prev.t < 90 && D(goal, prev) < 3 && D(last, prev) > 6)
      out.push(`${Math.round(g.time)}s civ${u.owner} #${u.id} ${u.type} swing ${D(last, prev).toFixed(1)}: [${prev.role}/${prev.mode}${prev.tac ? '/tac' : ''}] -> [${last.role}/${last.mode}${last.tac ? '/tac' : ''}${last.broken ? '/broken' : ''}] -> [${e.role}/${e.mode}${e.tac ? '/tac' : ''}] dt ${Math.round(last.t - prev.t)}/${Math.round(g.time - last.t)} unit@(${u.x.toFixed(0)},${u.z.toFixed(0)}) A(${prev.x.toFixed(0)},${prev.z.toFixed(0)}) B(${last.x.toFixed(0)},${last.z.toFixed(0)})`);
    s.push(e); if (s.length > 3) s.shift();
  }
}
console.log(out.join('\n'));
console.error(`${out.length} reversals`);
