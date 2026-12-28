// Allies build defences in each other's territory (fb/allybuild, 2026-12-28; the user: "friendly members should be able to
// build in eachother's territory defenses", then "Don't let friends build in your base, it should count towards your
// cover"). Rules (docs/feedback/2026-12-28b/progress/allybuild.md):
//  - Who: a human player, on the ground a teammate holds (game.allied: the same team; a coalition partner is not a
//    teammate). An AI never builds in an ally's territory: it keeps to its own ground and neutral ground as before (and
//    R54, the allied AIs never targeting sites a human teammate holds, is untouched).
//  - What: the build-wheel defences and the neutral infrastructure (the structures already allowed on neutral ground) and
//    trench lines. Never production buildings, pads, roads, nor anything of a base: its defence slots, its city wall and
//    its projects stay the owner's alone.
//  - Where: outside the ally's bases. Inside a base (the city ring out to its wall line and a band beyond), on its defence
//    slots and on the roads it is building nothing goes up (actionBases.allyClear, code 'ally').
//  - Ownership: the builder owns and pays for what it builds (its own resources, its own base engineers walk out to build
//    it) and controls it (demolish, repair). An ally's territory counts as inside the builder's ring of influence (no x3
//    surcharge on its hexes). Defences claim only unclaimed hexes and keep only those joined to the builder's own sites,
//    so they never take the ally's land (actionGame.claimStructures).
//  - Cover: a teammate's AA Battery beside your base gives it its anti-aircraft umbrella (actionUnitUpgrades.coversBase),
//    your troops in a teammate's trench get its cover (fieldworks.trenchCover), and an AI counts its teammates' defences
//    round its bases as its own when it decides what to build there (actionAIWorks.fieldNear).

/** Whether `civ` may build defences on ground that civ `owner` holds: a human builder, a teammate's land. */
export function allyBuilder(game, civ, owner) {
  return !!civ?.human && owner >= 0 && owner !== civ.id && game.allied(owner, civ.id);
}
