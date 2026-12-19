// R22 (2026-12-19): barbed wire is drawn as a line, like a trench, instead of placed post by post. Command
// wireLine { points, reverse, preview } (Build -> Barbed wire, a drag tool sharing the trench stroke on the client):
// the stroke is cut into WIRE.span stretches whose ends meet, each stretch becomes one `wire` post (an ordinary
// ACTION_BUILDINGS.wire building, built by the engineers like any field defence), laid along the stroke with its
// hedgehog side to the stroke's left (the trench's fire side; F / reverse turns it round). Every post passes the build
// wheel's own placement rules (actionBases.siteRefusal); a post that fails is skipped and reported, the rest are built.
// The client draws consecutive posts as one continuous run (CityRenderer.WireRuns.cs).
import { ACTION_BUILDINGS, ACTION_RESOURCES } from './actionDefinitions.js';
import { addFacility, canPay, fieldCost, siteRefusal } from './actionBases.js';
import { distance, tileAt } from './actionNavigation.js';
import { WIRE, wireNear } from './wireField.js';

const MAX_POSTS = 48;
const r3 = (v) => Math.round(v * 1000) / 1000;
const REFUSED = {
  territory: "Wire goes on your own territory or neutral ground, never in another player's territory.",
  hidden: 'Scout the wire line so its ground is currently visible.',
  enemy: 'The wire line is contested by enemy troops.',
  wired: 'Wire already runs there.',
};

/** The stroke cut into chords of WIRE.span (consecutive chords share their ends); at most MAX_POSTS + 1 points. */
function chords(game, points) {
  const out = [{ x: points[0].x, z: points[0].z }];
  let anchor = out[0];
  for (let i = 1; i < points.length && out.length <= MAX_POSTS; i++) {
    const a = points[i - 1], b = points[i];
    const steps = Math.max(1, Math.ceil(distance(a, b) / .02));
    for (let n = 1; n <= steps && out.length <= MAX_POSTS; n++) {
      const p = game.lerpPoint(a, b, n / steps);
      const d = distance(anchor, p);
      if (d < WIRE.span) continue;
      // put the next end exactly one span from the last, toward the sample (within .02 of the stroke)
      const next = game.lerpPoint(anchor, p, WIRE.span / d);
      out.push(next); anchor = next;
    }
  }
  return out;
}

export function wireLine(game, civ, points, reverse, preview) {
  const def = ACTION_BUILDINGS.wire;
  if (!def) return { error: 'Barbed wire is not available.', code: 'invalid' };
  if (civ.age + 1 < def.tier) return { error: 'Barbed wire requires more advanced global technology.', code: 'tech' };
  for (let i = 1; i < points.length; i++) if (distance(points[i - 1], points[i]) > 38) return { error: 'Draw a shorter wire line on visible, buildable ground.' };
  const ends = chords(game, points);
  if (ends.length < 2) return { error: 'Draw a longer wire line.', code: 'no_line' };
  const pending = [...game.buildings.values()].filter((b) => b.type === 'base_site');
  const valid = [], skipped = [], why = {};
  const cost = {};
  for (let i = 1; i < ends.length; i++) {
    const a = ends[i - 1], b = ends[i];
    const mid = game.lerpPoint(a, b, .5);
    // the front (hedgehog side) is the stroke's left normal (-dz, dx), as a trench's fire side; yaw puts it on the
    // post's local +z, so the wire runs along its width axis (cos yaw, -sin yaw) = the stroke
    const yaw = Math.atan2(-(b.z - a.z), game.dx(a.x, b.x)) + (reverse ? Math.PI : 0);
    const facing = Math.atan2(Math.sin(yaw), Math.cos(yaw));
    const tile = tileAt(mid.x, mid.z);
    let code = tile < 0 ? 'blocked' : siteRefusal(game, civ, def, 'wire', mid, facing, pending)?.code || null;
    if (!code) for (const w of wireNear(game, tile) || []) if (w.hp > 0 && distance(w, mid) < WIRE.span * .55) { code = 'wired'; break; }
    if (!code && valid.some((v) => distance(v, mid) < WIRE.span * .55)) code = 'wired';   // a stroke doubling back on itself
    const at = { tile, x: r3(mid.x), z: r3(mid.z), facing: r3(facing) };
    if (code) { skipped.push({ ...at, why: code }); why[code] = (why[code] || 0) + 1; continue; }
    for (const [k, v] of Object.entries(fieldCost(game, civ, 'wire', tile).cost || {})) cost[k] = (cost[k] || 0) + v;
    valid.push(at);
  }
  const seconds = valid.length ? def.time : 0;
  if (!valid.length) {
    const code = Object.entries(why).sort((x, y) => y[1] - x[1])[0]?.[0];
    const refusal = { error: REFUSED[code] || 'Choose visible, clear ground outside base sites and off the roads.', code: code || 'blocked' };
    return preview ? { ...refusal, reply: { t: 'ack', ...refusal, trench: { positions: [], skipped, cost, seconds } } } : refusal;
  }
  if (preview) return { reply: { t: 'ack', trench: { positions: valid, skipped, cost, seconds, posts: valid.length } } };
  if (!canPay(civ, cost)) return { error: 'Insufficient materials or energy.', code: 'funds' };
  for (const key of ACTION_RESOURCES) civ.res[key] -= cost[key] || 0;
  for (const p of valid) addFacility(game, civ, null, 'wire', p.tile, { point: { x: p.x, z: p.z, yaw: p.facing } });
  return { posts: valid.length, skipped: skipped.length, reply: { t: 'ack', posts: valid.length, skipped: skipped.length } };
}
