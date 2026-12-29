# Shattered Empires — the SAM launcher kit, fb/defpass3 (2026-12-28; user: "the AA should look more like a SAM site").
# Shared by the field AA battery head (build_defenses.py Def_aa_head1..3, also on the headquarters' roof) and the perimeter
# turret's anti-air head (build_turrets.py Def_pt_aa1..3): a trainable launcher with the missiles in plain sight on their
# rails, white bodies with dark radomes and a red band, so a SAM reads as a SAM from the command camera (no gun barrels).
# Frame as the heads: pivot at the origin, +Y forward, Z up, map units. Parts go on an se_meshkit Asset; the palette keys
# 'missile', 'mnose', 'mband' and the launcher's own key must exist in PAL before the Asset is created.
import math
import se_buildkit

ELEV = math.radians(32)     # the launcher's rest elevation (the client's AA muzzle point follows it)
TRUNNION_Z = .11             # the trunnion height above the pivot
REAR, LENGTH, RADIUS = -.085, .205, .0115   # where each missile's tail sits along the rail, its length and radius


def along(p, d, t): return tuple(p[i] + d[i] * t for i in range(3))


def missile(a, base, e, L=LENGTH, r=RADIUS, body='missile'):
    """One missile from its tail at base, pitched up by e about x: body, red band, dark radome, mid wings, tail fins."""
    d = (0., math.cos(e), math.sin(e))
    a.cyl(along(base, d, -.006), d, r * .72, r * .8, .008, 'gun', segs=8, bevel=0)                       # nozzle
    a.cyl(base, d, r, r, L * .8, body, segs=10, bevel=0)                                                 # body
    a.cyl(along(base, d, L * .58), d, r * 1.05, r * 1.05, L * .055, 'mband', segs=10, bevel=0)           # the red band
    a.cyl(along(base, d, L * .8), d, r, r * .14, L * .2, 'mnose', segs=10, bevel=0)                       # radome
    for k in range(4):                                                                                   # fins (X) and wings
        ang = math.pi / 4 + k * math.pi / 2
        rad = (math.sin(ang), -math.cos(ang) * math.sin(e), math.cos(ang) * math.cos(e))
        for (t, span, chord, key) in ((L * .06, r * 1.5, L * .12, 'gun'), (L * .45, r * .9, L * .14, body)):
            c = tuple(along(base, d, t)[i] + rad[i] * (r + span * .5) for i in range(3))
            se_buildkit.rbox(a, c, (.0022, chord, span), (e, ang, 0), key, order='YXZ')
    return along(base, d, L)


def launcher(a, n_side, key='lgrey', key2='lgrey2', team=None, rows_gap=None, cheek=.062, base=True):
    """The trainable launcher: a turntable and drum, a yoke with trunnions, the launcher beam at ELEV, n_side missiles
    stacked on rails each side of the beam, the cable trunk. team (an Asset or None): the team-painted panel on the beam's
    back and the band round the drum go there. Returns the missile tips (forward, up)."""
    e = ELEV; d = (0., math.cos(e), math.sin(e)); nrm = (0., -math.sin(e), math.cos(e))
    if base:
        a.cyl((0, 0, 0), 'z', .104, .1, .016, 'gun', segs=18, bevel=0)                     # race / turntable
        a.cyl((0, 0, .016), 'z', .088, .082, .026, key, segs=16, bevel=.002)                # the drum
    a.box((0, -.02, .05), (.07, .085, .02), key2, bevel=.003)                               # the pedestal
    for s in (-1, 1):                                                                       # the yoke cheeks
        a.prism([(-.05, .04), (.04, .04), (.03, .128), (-.025, .128)], 'x', s * cheek - .008, s * cheek + .008, key, bevel=.003)
        a.cyl((s * cheek - .011, 0, TRUNNION_Z), 'x', .013, .013, .022, 'gun', segs=10, bevel=0)   # trunnion
    piv = (0., 0., TRUNNION_Z)
    beam_c = along(piv, d, .02)
    se_buildkit.rbox(a, beam_c, (.026, .24, .022), (e, 0, 0), key2)                           # the launcher beam
    se_buildkit.rbox(a, along(along(piv, d, -.075), nrm, -.02), (.03, .05, .03), (e, 0, 0), key)   # the electronics box under the tail
    gap = rows_gap or (2 * RADIUS + .006)
    tips = []
    for s in (-1, 1):
        for j in range(n_side):
            off = (j - (n_side - 1) / 2) * gap
            x = s * (.013 + RADIUS + .006)
            tail = (x, piv[1] + d[1] * REAR + nrm[1] * off, piv[2] + d[2] * REAR + nrm[2] * off)
            rail_c = (s * (.013 + .003), along(tail, d, LENGTH * .4)[1], along(tail, d, LENGTH * .4)[2])
            se_buildkit.rbox(a, rail_c, (.006, LENGTH * .7, .006), (e, 0, 0), 'gun')         # the rail shoe
            tips.append(missile(a, tail, e))
    if team is not None:
        se_buildkit.rbox(team, along(along(piv, d, .0), nrm, .0125), (.022, .2, .003), (e, 0, 0), 'team')   # the beam's back
        if base: team.cyl((0, 0, .03), 'z', .0895, .0895, .007, 'team', segs=16, bevel=0)               # a band round the drum
    return tips


def dish(a, c, aim, r=.05, key='lgrey', mast_from=None):
    """A tracking radar dish at c facing aim (a vector), on a mast from mast_from: the dish, its rim, the feed horn."""
    if mast_from: a.beam(mast_from, c, .005, 'gun', segs=6)
    l = math.sqrt(sum(v * v for v in aim)); aim = tuple(v / l for v in aim)
    a.cyl(c, aim, r * .25, r, r * .35, key, segs=14, bevel=0)
    a.cyl(along(c, aim, r * .35), aim, r * 1.02, r * 1.02, .004, 'gun', segs=14, bevel=0)
    a.beam(along(c, aim, r * .1), along(c, aim, r * .9), .0025, 'gun', segs=4)
    a.box(along(c, aim, r * .92), (.01, .01, .01), 'gun', bevel=0)
