// Allies build defences in each other's territory (fb/allybuild, 2026-12-28; the user: "friendly members should be able to
// build in eachother's territory defenses"). Rules (docs/feedback/2026-12-28b/progress/allybuild.md):
//  - Who: a human player, on the ground or at the base of a teammate (game.allied: the same team; a coalition partner is
//    not a teammate). An AI never builds in an ally's territory or on an ally's defence slots: it keeps to its own ground
//    and neutral ground as before, so it can never take a slot or a spot its human teammate means to use (and R54, the
//    allied AIs never targeting sites a human teammate holds, is untouched).
//  - What: the build-wheel defences and the neutral infrastructure (the structures already allowed on neutral ground),
//    trench lines, a turret on an empty defence slot of the ally's base, and the ally's city wall (laying it, or mending
//    its breaches). Never production buildings, pads, roads, tier or wall-level projects: those stay the owner's.
//  - Ownership: the builder owns and pays for what it builds (its own resources, its own base engineers walk out to build
//    field structures; a slot turret builds itself as before), and controls it (turret path, demolish, repair). The one
//    exception is the city wall: the ring is one structure bound to the headquarters (its gates open to the owner's side,
//    it falls with the headquarters), so its pieces belong to the base's owner; the ally only pays for them.
//  - Limits: the builder's own rules (era/tier, funds, placement, hostile troops) apply. An ally's territory counts as
//    inside the builder's ring of influence (no x3 surcharge on its hexes). Defences claim only unclaimed hexes and keep
//    only those joined to the builder's own sites, so they never take the ally's land (actionGame.claimStructures).
//  - Never in the ally's way: on an ally's ground a structure keeps clear of the ally's building pads and hub (as
//    everywhere), its roads and the roads it is building, its wall line and its empty defence slots (code 'ally').

/** Whether `civ` may build defences on ground (or at a base) that civ `owner` holds: a human builder, a teammate's land. */
export function allyBuilder(game, civ, owner) {
  return !!civ?.human && owner >= 0 && owner !== civ.id && game.allied(owner, civ.id);
}
