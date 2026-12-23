// Ruin perks (fb/ruinperks, 2026-12-22; plan "Ruins worth fighting over": "the six ruin types differ only a little. Give
// each one clear perk ... expansion choices feel interchangeable"). Each city ruin kind grants its holder one distinct
// perk while the ruin is held with an operational headquarters (an established base, not just a captured hub):
//
//   town        Tax base: +40 Materials/min per town held (stacks); its headquarters still goes up 20% faster.
//   industrial  Vehicle plant: the Vehicle Works and Heavy Weapons Facility of that base build 15% faster (was 12%, works only).
//   metro       Metro tunnels: your infantry move 20% faster on your own territory (does not stack); its headquarters
//               keeps +15% health.
//   military    Armoury: the first time you establish it, two rifle squads muster at the headquarters for free; its
//               barracks train 12% faster.
//   coastal     Port supply: +20 to your army limit per coastal city held (at most two count); its airfield builds 12% faster.
//   research    Laboratories: your unit upgrades, perimeter paths and centre turret research 35% faster everywhere (does
//               not stack).
//
// Every starting base is an industrial ruin (actionMap), so the industrial perk is everyone's at home and a second
// industrial city a second fast factory. The farmstead (map-builder maps) keeps its restocking cache.
//
// Cheap: perkCount scans game.sites (a few dozen) once per civ per tick and caches the counts (a WeakMap keyed by the
// game: no new game or civ fields). The text the players read is RUIN_TYPES[].bonus / .perk (actionDefinitions), shown
// on the ruin's card and in the capture and headquarters notices.
import { ACTION_UNITS, RUIN_TYPES } from './actionDefinitions.js';

export const RUIN_PERKS = {
  town: { materials: 40 / 60, hqTime: .8 },
  industrial: { factories: ['motor_works', 'heavy_weapons'], production: .85 },
  metro: { infantryPace: 1.2, hqHp: 1.15 },   // 1.25 in the first sims: metro holders won 74% (others 41-59%)
  military: { garrison: ['rifle_squad', 'rifle_squad'], factories: ['barracks'], production: .88 },
  coastal: { supply: 20, maxCount: 2, factories: ['airfield'], production: .88 },
  research: { research: .65 },
};
const RUIN_BY_KEY = Object.fromEntries(RUIN_TYPES.map((r) => [r.key, r]));

const cache = new WeakMap();
/** How many ruins of `kind` civ `civId` holds with an operational headquarters (cached per tick). */
export function perkCount(game, civId, kind) {
  let c = cache.get(game);
  if (!c || c.tick !== game.tickN || c.n !== game.sites.length) {
    c = { tick: game.tickN, n: game.sites.length, by: new Map() };
    for (const s of game.sites) {
      if (!s.slots || s.owner < 0 || !RUIN_PERKS[s.kind] || !(s.hq && game.buildings.get(s.hq)?.done)) continue;
      const k = s.owner * 16 + KIND_INDEX[s.kind];
      c.by.set(k, (c.by.get(k) || 0) + 1);
    }
    cache.set(game, c);
  }
  return c.by.get(civId * 16 + KIND_INDEX[kind]) || 0;
}
const KIND_INDEX = Object.fromEntries(Object.keys(RUIN_PERKS).map((k, i) => [k, i]));

/** Production time factor of a factory at its site (industrial / military / coastal ruins); 1 elsewhere. */
export function factoryFactor(site, type) {
  const p = site && RUIN_PERKS[site.kind];
  return p?.factories?.includes(type) ? p.production : 1;
}

/** Materials per second from the towns a civ holds. */
export const townIncome = (game, civId) => perkCount(game, civId, 'town') * RUIN_PERKS.town.materials;

/** Extra army limit from the coastal cities a civ holds. */
export const portSupply = (game, civ) => civ ? Math.min(RUIN_PERKS.coastal.maxCount, perkCount(game, civ.id, 'coastal')) * RUIN_PERKS.coastal.supply : 0;

/** Research time factor (unit upgrades, perimeter paths, centre turret) for a civ holding a research complex. */
export const researchFactor = (game, civId) => perkCount(game, civId, 'research') ? RUIN_PERKS.research.research : 1;

/** Ground pace factor of unit u: infantry on its own territory while its side holds the metropolis. */
export function transitPace(game, u, def) {
  if (def.move !== 'infantry' || game.world.owner[u.tile] !== u.owner || !perkCount(game, u.owner, 'metro')) return 1;
  return RUIN_PERKS.metro.infantryPace;
}

/** The perk line players read for a ruin kind ('' for none). */
export const perkText = (kind) => RUIN_BY_KEY[kind]?.perk || '';

/**
 * A headquarters became operational at `site`: the military ruin's free garrison (once per side per site:
 * site.armoury holds the bitmask of sides already given it) and the perk notice.
 */
export function onEstablished(game, civ, site) {
  const p = RUIN_PERKS[site.kind];
  if (!p) return;
  let extra = '';
  if (p.garrison && !((site.armoury || 0) & (1 << civ.id))) {
    site.armoury = (site.armoury || 0) | (1 << civ.id);
    let n = 0;
    for (const [i, type] of p.garrison.entries()) if (ACTION_UNITS[type] && game.spawn(civ, type, site, 1.2 + i * .12)) n++;
    if (n) extra = ` ${n} rifle squads muster from the armoury.`;
  }
  const text = perkText(site.kind);
  if (text) game.notify(civ.id, `${RUIN_BY_KEY[site.kind].name} perk active: ${text}.${extra}`, { kind: 'capture', site: site.id, tile: site.tile, level: 'minor' });
}

/**
 * The AI's value of a ruin's perk for its expansion choice, in hexes of distance it is worth travelling for
 * (actionAI.chooseExpansion subtracts it). Perks that do not stack are worth little once one is held.
 */
export function perkValue(game, civ, kind) {
  switch (kind) {
    case 'town': return 2.5;
    case 'industrial': return 1.5;
    case 'military': return 2.5;
    case 'coastal': return perkCount(game, civ.id, 'coastal') < RUIN_PERKS.coastal.maxCount ? 2.5 : .5;
    case 'research': return perkCount(game, civ.id, 'research') ? .5 : 3;
    case 'metro': return perkCount(game, civ.id, 'metro') ? .5 : 2;   // the centre is contested enough already
    default: return 0;
  }
}
