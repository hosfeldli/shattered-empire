// The AI against the Mire's moves (miremoves, 2026-12-22; mireMoves.js, docs/blight/DESIGN.md §11). Kept minimal and
// apart from the AI's Blight defence (actionAI.blightStep, the blightally lane's): it only answers the tells, once per
// move, with the counter each move names:
//   breach  every ready gun (bombard) in range shells the mound, again while it is still piling;
//   lunge   ready guns in range shell the bulge; the target itself steps back toward the defence;
//   volley  ready guns in range shell the coiling pile;
//   flank   up to six mobile armed units (vehicles, not the guns) nearest the threatened side go to the line there.
// Called from actionAI.plan (every ~2-3 s per AI civ) in Blight matches.

import { ACTION_UNITS } from './actionDefinitions.js';
import { distance, wrapX } from './actionNavigation.js';
import { moveGroup } from './actionAIOps.js';
import { aiHandsOff } from './actionAITactics.js';
import { liveMoves } from './mireMoves.js';

const FLANK_RESERVE = 6;

export function mireMoveReact(game, civ, owned) {
  const h = game.horde;
  const moves = liveMoves(h);
  if (!moves.length) return;
  const p = civ.aiPlan;
  if (!p) return;
  p.mvSeen ??= {};
  // forget moves that ended
  for (const k of Object.keys(p.mvSeen)) if (!moves.some((e) => String(e.id) === k)) delete p.mvSeen[k];
  for (const e of moves) {
    const seen = p.mvSeen[e.id] || 0;
    if (e.k === 'flank') {
      // on lane maps the ally's own defence (actionAIBlight, reading h.moves) moves its reserve to the threatened lane
      if (seen || h.lanes?.length) continue;
      p.mvSeen[e.id] = 1;
      // just inside the perimeter on the weak side (the reserve meets the surge at the line, it does not run out into it)
      const rin = Math.max(2, e.rp - 1);
      const pt = { x: wrapX(e.cx + e.wx * rin), z: e.cz + e.wz * rin };
      const mobile = owned.filter((u) => {
        const d = ACTION_UNITS[u.type];
        return !d.air && !u.inside && d.weapon && d.cat !== 'artillery' && d.move !== 'infantry' && !d.defensiveOnly && !aiHandsOff(game, u) && distance(u, pt) > 3;
      }).sort((a, b) => distance(a, pt) - distance(b, pt) || a.id - b.id).slice(0, FLANK_RESERVE);
      if (mobile.length) moveGroup(game, mobile, pt, { mode: 'assault', urgent: true });
      continue;
    }
    // the shell answers: the mound, the bulge, the coiling pile (a breach is shelled again every pass while it piles)
    if (seen && e.k !== 'breach') continue;
    p.mvSeen[e.id] = seen + 1;
    const aim = { x: e.sx, z: e.sz };
    const guns = owned.filter((u) => {
      const d = ACTION_UNITS[u.type];
      if (d.ability !== 'bombard' || (u.abilityReady || 0) > game.time || u.inside) return false;
      const r = distance(u, aim);
      return r <= d.range * 1.3 && r >= (d.minRange || 0);
    });
    for (const g of guns.slice(0, e.k === 'breach' ? 4 : 2)) game.command(civ.id, { c: 'ability', ability: 'bombard', units: [g.id], point: aim });
    if (e.k === 'lunge' && !seen) {
      const u = game.units.get(e.tid);
      if (u && u.owner === civ.id && u.hp > 0 && !aiHandsOff(game, u)) {
        // step back, away from the bulge
        const dx = (e.x - e.sx), dz = (e.z - e.sz), l = Math.hypot(dx, dz) || 1;
        moveGroup(game, [u], { x: u.x + dx / l * 2.5, z: u.z + dz / l * 2.5 }, { mode: 'move', urgent: true });
      }
    }
  }
}
