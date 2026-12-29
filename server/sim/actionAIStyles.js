// Recognisable AI personalities (aimatch, 2026-12-22, fun and visuals plan round 4). Each Adaptive AI draws a match
// style (actionAIAdaptive.STYLES: combined arms, raider, turtler). The style already set the opening, push size,
// breathers, works budget and composition tilt; in AI-only sims the three still played much alike (raids only rode
// along inside the push beat's task forces, and a turtler's works differed only by budget). This module adds what makes
// each one read differently to a player:
//
//  - Raider: a raid party between assaults (raidParty). Every STYLE_PLAY.raider.every s while its own assault is not
//    under way, a few fast units (technicals, armoured cars, carriers) with a capture squad or two go for the enemy's outposts and supply
//    relays, or the economy of a lightly held base (actionAIOps.runRaid picks the target and pulls back from a
//    stronger force), then come home. Fewer works (STYLES.raider.fort).
//  - Turtler: more armed works per base and an earlier start (STYLES.turtler.fort / worksStart in actionAIWorks), and a
//    counter-attack at any level once an attack on its bases has been beaten off (STYLES.turtler.counter in actionAI).
//  - Combined arms: the balanced baseline (artillery preparation, then a combined push on several axes).
//
// The player is told on first contact which way an AI's commander leans (styleNotice): one short notice per human side
// per AI, through the existing player notices (no new client UI).
//
// Deterministic; plain data in p.party and p.styleTold (saved with the plan); one pass over the party per plan.
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { STYLES } from './actionAIAdaptive.js';

export const STYLE_PLAY = {
  raider: { from: 420, every: 130, span: 150, min: 14, size: [3, 6], capture: 2, retreat: .65 },
};
const FAST = ['technical', 'armored_car', 'mech_infantry'];
const atk = (u) => ACTION_UNITS[u.type].atk * Math.max(.25, u.hp / u.maxHp);

/**
 * The raider's raid party between pushes. busy: unit ids other jobs hold; runRaid / moveGroup: actionAIOps; returns
 * true when a party is out. Counts launches in p.adapt.raids and targets in p.adapt.raidTargets.
 */
export function raidParty(game, civ, p, owned, enemy, home, busy, runRaid, moveGroup) {
  const a = p.adapt, st = STYLES[a?.style];
  const cfg = STYLE_PLAY[a?.style];
  if (!a || !cfg || game.horde) { p.party = null; return false; }
  const byId = new Map(owned.map((u) => [u.id, u]));
  if (p.party) {
    const party = p.party, units = party.ids.map((id) => byId.get(id)).filter(Boolean);
    party.ids = units.map((u) => u.id);
    const strength = units.reduce((n, u) => n + atk(u), 0);
    if (units.length < 2 || game.time >= party.until || strength < party.start * cfg.retreat || p.state === 'Defending') {
      if (units.length) moveGroup(game, units, home, { mode: 'move', urgent: true });
      p.party = null; p.partyAt = game.time + cfg.every;
      return false;
    }
    const before = party.f.raid?.site;
    runRaid(game, civ, p, { forces: [] }, party.f, units, home, { id: -1, x: home.x, z: home.z }, enemy);
    if (party.f.raid && party.f.raid.site !== before) a.raidTargets = (a.raidTargets || 0) + 1;
    return true;
  }
  // not while its own assault is under way (the operation's task forces have raiders of their own) or home is attacked
  if (st?.raid !== 1 || game.time < cfg.from || game.time < (p.partyAt ?? -1e9) || ['Attacking', 'Final Assault', 'Defending'].includes(p.state) ||
    owned.length < cfg.min) return false;
  const free = owned.filter((u) => !busy.has(u.id) && !ACTION_UNITS[u.type].air && !u.inside && u.hp > u.maxHp * .7 && distance(u, home) < 40);
  const fast = free.filter((u) => FAST.includes(u.type)).sort((x, y) => distance(x, home) - distance(y, home) || x.id - y.id);
  if (!fast.length) { p.partyAt = game.time + 20; return false; }
  const squads = free.filter((u) => u.type === 'rifle_squad').sort((x, y) => distance(x, home) - distance(y, home) || x.id - y.id).slice(0, cfg.capture);
  const group = [...fast.slice(0, cfg.size[1] - cfg.capture), ...squads];
  if (group.length < cfg.size[0]) { p.partyAt = game.time + 20; return false; }
  p.party = { ids: group.map((u) => u.id), until: game.time + cfg.span, start: group.reduce((n, u) => n + atk(u), 0), f: { role: 'raid', ids: [], failures: 0, progressAt: game.time, best: 1e6, issued: 0 } };
  a.raids = (a.raids || 0) + 1;
  return true;
}
/** Unit ids the raid party holds (kept out of operations, probes and expansions). */
export const partyIds = (p) => (p.party ? p.party.ids : []);

// what each style is told as on first contact
export const STYLE_TELL = {
  combined: 'favours combined-arms pushes behind an artillery barrage',
  raider: 'favours raids: guard your outposts and supply relays',
  turtler: 'favours a fortified defence and sharp counter-attacks',
};
/** On first contact with a human side, tell it which way this AI's commander leans (once per side). */
export function styleNotice(game, civ, p, enemy) {
  const style = p.adapt?.style;
  if (!style || !STYLE_TELL[style] || game.horde?.mode === 'survival') return;
  const told = p.styleTold ??= {};
  for (const u of enemy) {
    const o = u.owner, foe = game.civs[o];
    if (told[o] || !foe?.human || foe.horde) continue;
    told[o] = game.time || 1e-3; // a time of 0 must still read as told
    /* quiet alerts (2026-12-29, user: "remove the alerts and information on what the AI is doing and what's being attacked"): no message */
  }
}
