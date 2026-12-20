// 2026-12-19 (airwing): the AI's fighter jets (jet_fighter, airSuperiority.js). Kept apart from the air wing's doctrine
// (actionAIAir.airWing hands each jet to fighterTask) so the wing's other roles stay as they were.
//
// Production: fighter jets are wanted against the enemy air seen recently (p.enemyAir): one, plus one per two enemy
// aircraft, up to six (actionAI pushes the type to the front of the airfield's list while short). Air defence vehicles
// still come too: the jets cannot be everywhere.
// Tasks, in order (one per jet per plan, re-checked every AIR_WING.recheck s):
//   hunt    an airborne enemy aircraft near the AI's bases, its front, its ground units under fire or its own aircraft (bombers, Warthogs and fighter
//           jets first, at most two jets on one), with an Attack order
//   escort  the AI's bombers and Warthogs on a strike: a patrol over their target (one jet each)
//   cover   otherwise an air-superiority patrol over the front (or over the base under attack)
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';

export const FIGHTERS = {
  per: .5,       // jets wanted per enemy aircraft seen
  max: 6,
  hunt: 14,      // an enemy aircraft within this of a base, the front or an own aircraft is hunted
  escort: 3.5,   // escort patrol radius over the strike
  cover: 6,      // cover patrol radius over the front
  under: 32,     // own ground units under fire that anchor the hunt (fighterContext)
  hit: 5,        // s since a ground unit was hit for it to count as under fire
};
const THREAT = { bomber: 1.8, jet_fighter: 1.6, fighter: 1.4, helicopter: 1.1, recon_drone: .7, oneway_drone: .5 };

/** How many fighter jets the AI wants (0 before Tier II or with no enemy air seen). */
export function fightersWanted(airSeen, highest) {
  if (highest < 2 || !(airSeen >= 1)) return 0;
  return Math.min(FIGHTERS.max, Math.ceil(airSeen * FIGHTERS.per) + 1);
}
/** Whether the AI should train a fighter jet now (actionAI's build list). */
export const wantFighter = (count, highest, airSeen) => count('jet_fighter') < fightersWanted(airSeen, highest);

/**
 * The context of one wing pass for its jets (built once per plan, only when the wing has jets): the airborne enemy
 * aircraft and the own strike aircraft the jets can escort.
 */
export function fighterContext(enemy, wing, tasks, owned = [], now = 0) {
  // AI follow-up pass (2026-12-19): own ground units under fire right now (up to FIGHTERS.under of them) anchor the hunt
  // too, so an expansion column or a picket strafed by a helicopter far from the bases and the front gets the jets
  const under = [];
  for (const u of owned) {
    if (under.length >= FIGHTERS.under) break;
    if (!ACTION_UNITS[u.type].air && now - (u.hitAt ?? -99) < FIGHTERS.hit) under.push(u);
  }
  return {
    under,
    air: enemy.filter((e) => ACTION_UNITS[e.type]?.air && !e.grounded && e.hp > 0),
    strikers: wing.filter((u) => (u.type === 'bomber' || u.type === 'fighter') && !u.grounded && (tasks[u.id]?.k === 'attack' || tasks[u.id]?.k === 'strike')),
    escorted: new Set(),
  };
}

/** One jet's task (actionAIAir.airWing). `assign(u, kind, opts, ref)` issues it; returns the task kind given, or null. */
export function fighterTask(game, u, ctx, { front, bases, wing, tasks, claimed, keep, t, assign }) {
  // hunt: the most threatening airborne enemy near what the AI holds
  let prey = null, score = Infinity;
  for (const e of ctx.air) {
    if ((claimed.get(e.id) || 0) >= 2 && !(t?.k === 'attack' && t.ref === e.id)) continue;
    let near = distance(e, front.point);
    for (const s of bases) near = Math.min(near, distance(e, s));
    for (const s of ctx.under) near = Math.min(near, distance(e, s));
    for (const w of wing) if (w.type !== 'jet_fighter' && !w.grounded) near = Math.min(near, distance(e, w));
    if (near > FIGHTERS.hunt) continue;
    const sc = (distance(u, e) * .5 + near) / (THREAT[e.type] || 1);
    if (sc < score || sc === score && e.id < prey.id) { score = sc; prey = e; }
  }
  if (prey) {
    if (keep && t.k === 'attack' && t.ref === prey.id) return 'attack';
    if (assign(u, 'attack', { target: prey }, prey.id)) return 'attack';
  }
  if (keep && t.k === 'attack') return 'attack';
  // escort: one jet over each strike the AI's bombers and Warthogs are flying
  const free = (s) => !ctx.escorted.has(s.id) && tasks[s.id]?.point;
  const ward = ctx.strikers.find((s) => s.id === t?.escort && free(s)) || ctx.strikers.find(free);
  if (ward) {
    ctx.escorted.add(ward.id);
    if (keep && t.escort === ward.id) return 'escort';
    const p = tasks[ward.id].point;
    if (assign(u, 'patrol', { point: { x: p.x, z: p.z }, radius: FIGHTERS.escort })) { tasks[u.id].escort = ward.id; return 'escort'; }
  }
  if (keep && !t.escort) return 'patrol';
  return assign(u, 'patrol', { point: front.point, radius: front.defend ? 5 : FIGHTERS.cover }) ? 'patrol' : null;
}
