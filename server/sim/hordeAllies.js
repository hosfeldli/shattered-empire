// A FALLEN ALLY HANDS OVER (blightally, 2026-12-22; docs/blight/DESIGN.md §10).
//
// The user's 0.12.0 Survival run (match e61a5e, Last Bastion, Veteran): the AI ally was overrun at about minute 70 and its
// seat sat dead for two and a half hours; nothing it had built or banked reached the human. DESIGN.md's comeback rule says
// the fallen ally's supply share goes to the survivors. In the Blight modes (objective 'horde', not an Outbreak), when a
// player is eliminated with a teammate still standing (ActionGame.checkVictory calls hordeHandover just before the
// elimination deletes everything the fallen player owned):
//   - every surviving unit (not the free base engineers) passes to the teammate whose headquarters is nearest it,
//     orders and all (a squad holding a gate keeps holding it, now for the heir);
//   - its field works (bunkers, turrets, wire, sandbags, emplacements) pass the same way, so a held gate stays held;
//   - HANDOVER.stock of its stockpile is split between the heirs;
//   - HANDOVER.income of its income (a ~3-minute average, h.allyInc, sampled every 10 s) becomes a standing stipend on the
//     heirs' rates (h.bequest[civ].materials / energy, applied in actionBases' rates pass), split between them;
//   - the heirs' Blight army limit grows by HANDOVER.cap of a seat's limit, split between them (h.bequest[civ].cap,
//     actionProduction.armyCapacity), so the handed army is not stranded over the limit for the rest of the run;
//   - the supply drops already pay the fallen share to the survivors (horde.js endWave: h.squad / live players).
// The wave director (hordeDirector.js) counts only living seats, so the fallen seat's strength is never counted again: what
// passes to the heirs is counted as theirs, and the director's income average is cut to the survivors' share at once.
//
// Deterministic (ordered scans, no randomness); everything lives in the horde state (h.bequest, h.allyInc, h.handovers),
// saved with it.
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween } from './actionNavigation.js';
import { blightArmyLimit } from './hordeDefs.js';

export const HANDOVER = { stock: .6, income: .5, cap: .5, sample: 100, tau: 180 };

const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;

/** Whether a fallen player's estate passes to its teammates in this match (the Blight modes, not an Outbreak). */
export const handsOver = (game) => !!game.horde && game.scenario === 'horde' && game.horde.mode !== 'outbreak';

/** The standing stipend and extra army share a seat holds from fallen teammates ({materials, energy, cap}), or null. */
export const bequestOf = (game, civ) => game.horde?.bequest?.[civ.id] || null;

/** Every HANDOVER.sample ticks (hordeStep): each living seat's income average (materials + energy a second, own income only). */
export function alliesSample(game, h) {
  if (!handsOver(game) || game.tickN % HANDOVER.sample !== 5) return;
  const inc = h.allyInc ??= {};
  const k = 1 - Math.exp(-HANDOVER.sample / 10 / HANDOVER.tau);
  for (const c of game.civs) {
    if (c.horde || !c.alive) continue;
    const b = h.bequest?.[c.id];
    const m = Math.max(0, (c.rates?.materials || 0) - (b?.materials || 0)), e = Math.max(0, (c.rates?.energy || 0) - (b?.energy || 0));
    const was = inc[c.id];
    inc[c.id] = was ? [r3(was[0] + (m - was[0]) * k), r3(was[1] + (e - was[1]) * k)] : [r3(m), r3(e)];
  }
}

function homeOf(game, c) {
  let best = null;
  for (const s of game.sites) if (s.owner === c.id && s.slots && s.hq && (!best || s.tier > best.tier || s.tier === best.tier && s.id < best.id)) best = s;
  return best || game.sites[c.id] || null;
}

function nearestHeir(heirs, homes, x, z) {
  let best = 0, bd = Infinity;
  for (let i = 0; i < heirs.length; i++) {
    const p = homes[i];
    if (!p) continue;
    const d = Math.hypot(dxBetween(x, p.x), p.z - z);
    if (d < bd - 1e-9) { bd = d; best = i; }
  }
  return heirs[best];
}

/**
 * `civ` is about to be eliminated (ActionGame.checkVictory). In a Blight match with a living teammate, its units, field
 * works, a share of its stockpile and of its income pass to its teammates. Returns the handover record, or null.
 */
export function hordeHandover(game, civ) {
  const h = game.horde;
  if (!handsOver(game) || !h || civ.horde) return null;
  const heirs = game.civs.filter((c) => c !== civ && c.alive && !c.horde && c.team === civ.team).sort((a, b) => a.id - b.id);
  if (!heirs.length) return null;
  const homes = heirs.map((c) => homeOf(game, c));
  const got = new Map(heirs.map((c) => [c.id, { units: 0, works: 0 }]));
  // the units: each to the nearest heir, orders kept (base engineers are free and tied to their base: they go with it)
  let units = 0;
  for (const u of game.units.values()) {
    if (u.owner !== civ.id || !(u.hp > 0) || u.auto || ACTION_UNITS[u.type]?.auto) continue;
    const heir = nearestHeir(heirs, homes, u.x, u.z);
    u.owner = heir.id;
    u.groupJob = 0; u.supportTask = null; u.captureSite = undefined; u.captureWait = undefined;
    got.get(heir.id).units++; units++;
  }
  // the field works (a held gate stays held); the base itself falls as before (ruins to reclaim)
  let works = 0;
  for (const b of game.buildings.values()) {
    if (b.owner !== civ.id || !(b.hp > 0) || !ACTION_BUILDINGS[b.type]?.field) continue;
    const heir = nearestHeir(heirs, homes, b.x, b.z);
    b.owner = heir.id;
    got.get(heir.id).works++; works++;
  }
  if (works) game.territoryDirty = true;
  // the stockpile, the stipend and the army share, split evenly
  const n = heirs.length, S = HANDOVER;
  const mats = Math.floor(Math.max(0, civ.res.materials || 0) * S.stock / n), energy = Math.floor(Math.max(0, civ.res.energy || 0) * S.stock / n);
  const inc = h.allyInc?.[civ.id] || [0, 0];
  const own = h.bequest?.[civ.id];   // what the fallen seat itself had inherited passes on in full (shares of the same estate)
  const stipM = r3((inc[0] * S.income + (own?.materials || 0)) / n), stipE = r3((inc[1] * S.income + (own?.energy || 0)) / n);
  const cap = r3((S.cap + (own?.cap || 0)) / n);
  const be = h.bequest ??= {};
  for (const c of heirs) {
    c.res.materials += mats; c.res.energy += energy;
    const b = be[c.id] ??= { materials: 0, energy: 0, cap: 0 };
    b.materials = r3(b.materials + stipM); b.energy = r3(b.energy + stipE); b.cap = r3(b.cap + cap);
    if (c.rates) { c.rates.materials += stipM; c.rates.energy += stipE; }   // at once (the rates pass adds it from the next tick)
    const g = got.get(c.id);
    const limit = blightArmyLimit(c.age, h.diff, h.squad || 1);
    game.notify(c.id, `${civ.name} has fallen. ${g.units ? `${g.units} surviving unit${g.units === 1 ? '' : 's'}` : 'No units'}${g.works ? ` and ${g.works} field work${g.works === 1 ? '' : 's'}` : ''} pass to you, with ${mats} materials, ${energy} energy, +${Math.round(stipM * 60)} materials a minute and +${Math.round(limit * cap)} army limit.`,
      { kind: 'result', level: 'critical', title: 'Your ally has fallen' });
  }
  if (be[civ.id]) delete be[civ.id];
  // the director: the fallen seat's income leaves its average now (its strength already stops counting: strengthOf)
  // (the squad average is the sum of the seats' averages: the fallen seat's share leaves it, the stipend stays)
  if (h.dir && h.dir.inc > 0) h.dir.inc = r3(Math.max(0, h.dir.inc - (inc[0] + inc[1]) * (1 - S.income)));
  const rec = { civ: civ.id, to: heirs.map((c) => c.id), at: r2(game.time), wave: h.wave, units, works, materials: mats * n, energy: energy * n, stipend: r3((stipM + stipE) * n) };
  (h.handovers ??= []).push(rec);
  return rec;
}
