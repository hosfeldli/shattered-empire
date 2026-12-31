# Shattered Empires — the Strategic Missile Facility (Bld_missile_silo). Run by build_buildings.py in its own namespace; the
# shared parts are build_base_kit.py's, the rules docs/art/BASE_KIT.md.
#
# 2026-12-30 (user: every base building at the headquarters' level): the flat pad with a black disc became a hardened launch
# complex. A stepped octagonal launch block of cast concrete carries the shaft; its steel blast doors run on rail beams out to
# both sides, pulled by hydraulic rams; a red lattice service tower with umbilical arms stands behind it before a buttressed
# blast wall; louvred exhaust shafts fill the rear corners; the control bunker sits in front under a sod roof with an
# armoured lookout and a periscope; sod banks in concrete cribs close the flanks.
#
# The moving parts are the client's (CityRenderer.SiloDoors.cs): two leaves SILO_LEAF wide and deep on the deck SILO_Z2, sliding
# SILO_SLIDE outwards along x, with the rods of the four rams. Keep the numbers here and there the same.
# SILO_DOORS=1 in the environment draws them shut into the model, for previews only.

import random
from mathutils import Matrix, Vector, Euler

PAL.update({
    'silo_red': ((.50, .235, .175), PLAIN), 'silo_leaf': ((.36, .38, .37), ARMOR), 'silo_well': ((.035, .035, .04), PLAIN),
    'silo_white': ((.72, .70, .65), PLAIN), 'silo_sod': ((.37, .43, .25), SOIL),
})
finalize_palette()

SILO_C = (.1, -.17)                                       # the shaft's middle
SILO_Z1, SILO_Z2 = .085, .160                             # the decks of the lower and the upper tier
SILO_LEAF, SILO_SLIDE = (.17, .36, .022), .155            # a door leaf (across, deep, thick) and how far it runs

def silo_oct(ap, x=SILO_C[0], y=SILO_C[1]):
    """An octagon with flats that face the axes, ap from its middle to a flat."""
    return polygon(x, y, ap / math.cos(math.pi / 8), 8, math.pi / 8)

def silo_face(k, r, u=0.):
    """A point on face k (heading k * 45 degrees), r out from the shaft's middle and u along the face."""
    ang = k * math.pi / 4
    s, c = math.sin(ang), math.cos(ang)
    return SILO_C[0] + s * r + c * u, SILO_C[1] + c * r - s * u, ang

def silo_leaf(a, side, open=0.):
    """One door leaf as the client draws it (previews and the damaged stages' fallen leaf use the same numbers)."""
    (w, d, t), z = SILO_LEAF, SILO_Z2 + .010
    x = SILO_C[0] + side * (w / 2 + open * SILO_SLIDE)
    a.box((x, SILO_C[1], z + t / 2), (w - .002, d, t), 'silo_leaf', bevel=.002)
    for k in range(8): a.box((x - side * (w / 2 - .013), SILO_C[1] - d / 2 + (k + .5) * d / 8, z + t + .001), (.022, d / 8 - .001, .003), 'hazard' if k % 2 else 'dark', bevel=0)
    for k in (-1, 0, 1): a.box((x + side * .014, SILO_C[1] + k * .125, z + t + .003), (.118, .020, .010), 'silo_leaf', bevel=0)
    a.box((x + side * (w / 2 - .012), SILO_C[1], z + t + .002), (.014, d - .02, .007), 'silo_leaf', bevel=0)
    for k in (-1, 1):
        xb = x - side * .012; y = SILO_C[1] + k * .200
        a.box((xb, y - k * .010, z + .012), (.024, .024, .018), 'dark', bevel=0)
        a.beam((xb, y, z + .012), (SILO_C[0] + side * .235, y, z + .012), .0042, 'steel', segs=6)

def missile_silo():
    t = 'missile_silo'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    CX, CY = SILO_C; Z1, Z2 = SILO_Z1, SILO_Z2; G = .012
    # ---------------------------------------------------------------- the ground: a kerbed pad of cast slabs
    a.prism(rounded_outline(.05, -.14, 1.12, 1.02, .08), 'z', -.13, .008, 'concrete2', bevel=.008, role='ground')
    a.prism(rounded_outline(.05, -.14, 1.085, .985, .066), 'z', .007, G, 'hq_yard', bevel=0, role='ground')
    for x in (-.22, -.03, .16, .35): a.box((x, -.14, G + .0004), (.004, .96, .0014), 'conc_d', bevel=0, role='ground')
    for y in (-.36, .29): a.box((.05, y, G + .0004), (1.06, .004, .0014), 'conc_d', bevel=0, role='ground')
    for (x0, x1) in ((-.250, .010), (.190, .500)):                              # the keep-out line in front of the block
        a.box(((x0 + x1) / 2, .236, G + .001), (x1 - x0, .008, .002), 'hazard', bevel=0, role='ground')
    # ---------------------------------------------------------------- the launch block: two battered octagons
    a.prism(silo_oct(.380), 'z', 0, .022, 'hq_trim', bevel=.003)
    a.prism(silo_oct(.374), 'z', .020, Z1 - .008, 'conc_hq', bevel=0, inset=(.972, .972))
    a.prism(silo_oct(.374), 'z', Z1 - .011, Z1, 'hq_trim', bevel=.003)
    a.prism(silo_oct(.356), 'z', Z1 - .001, Z1 + .0015, 'conc_d', bevel=0, role='steady')
    a.prism(silo_oct(.302), 'z', Z1, Z2 - .010, 'hq_wall', bevel=0, inset=(.955, .955), role='upper')
    a.prism(silo_oct(.300), 'z', Z2 - .013, Z2, 'hq_trim', bevel=.003, role='upper')
    a.prism(silo_oct(.280), 'z', Z2 - .001, Z2 + .0015, 'hq_deck', bevel=0, role='upper')
    for k in range(8):
        for u in (-.118, 0., .118):                                             # piers on the lower tier, recessed panels between
            if (k, u) == (0, 0.) or (k in (1, 7) and u == 0.): continue
            x, y, ang = silo_face(k, .372, u)
            a.obox(x, y, .018, Z1 - .009, .030, .020, ang, 'hq_trim', bevel=0)
        for u in (-.108, .108) if k in (1, 7) else (-.108, 0., .108):
            x, y, ang = silo_face(k, .297, u)
            a.obox(x, y, Z1, Z2 - .011, .024, .016, ang, 'hq_trim', bevel=0, role='upper')
        if k in (2, 3, 5, 6, 4):                                                # louvres of the plant inside the block
            for u in (-.054, .054):
                x, y, ang = silo_face(k, .2965, u)
                a.obox(x, y, Z1 + .016, Z2 - .022, .070, .006, ang, 'slit', bevel=0, role='detail')
                for j in range(3):
                    x, y, ang = silo_face(k, .301, u)
                    a.obox(x, y, Z1 + .020 + j * .012, Z1 + .025 + j * .012, .070, .006, ang, 'sidingd', bevel=0, role='detail')
    # the crew door into the block, in its front face
    a.box((CX, CY + .377, .047), (.088, .020, .074), 'hq_trim', bevel=.002)
    a.box((CX, CY + .3875, .045), (.052, .004, .060), 'door', bevel=0, role='detail')
    for s in (-1, 1): a.box((CX + s * .031, CY + .3885, .045), (.009, .005, .062), 'hazard', bevel=0, role='detail')
    a.box((CX, CY + .3885, .079), (.071, .005, .008), 'hazard', bevel=0, role='detail')
    a.box((CX, CY + .392, .0885), (.10, .034, .007), 'hq_trim', bevel=.001)
    # stairs up both tiers on the two front corners, with rails
    for k in (1, 7):
        n = 7
        for (r0, z0, z1, run, w) in ((.374, G - .002, Z1, .082, .105), (.300, Z1, Z2, .066, .085)):
            for j in range(n):
                x, y, ang = silo_face(k, r0 + run * (1 - (j + .5) / n) - .003)
                a.obox(x, y, z0, z0 + (z1 - z0) * (j + 1) / n, w, run / n + .001, ang, 'hq_wall', bevel=0)
            for s in (-1, 1):
                x, y, ang = silo_face(k, r0 + run / 2 - .003, s * (w / 2 + .005))
                sn, cs = math.sin(ang), math.cos(ang)
                p0 = (x + sn * run / 2, y + cs * run / 2); p1 = (x - sn * run / 2, y - cs * run / 2)
                a.beam((p0[0], p0[1], z0 + .038), (p1[0], p1[1], z1 + .036), .0022, 'steel', segs=4)
                for (p, zz) in ((p0, z0), (p1, z1 - .004)): a.beam((p[0], p[1], zz), (p[0], p[1], zz + .040), .0022, 'steel', segs=4)
    # rails round the upper deck between the stairs and the doors
    for (k0, k1) in ((0, 0), (3, 3), (5, 5)):
        p, q = silo_face(k0, .290, -.112 if k0 != 0 else -.115), silo_face(k1, .290, .112 if k0 != 0 else .115)
        kit_rail(a, [p[:2], q[:2]], Z2, .034, .056, closed=False)
    for k in range(8):                                                          # the painted danger line round the upper deck
        for j in range(6):
            x, y, ang = silo_face(k, .268, -.0925 + j * .037)
            if k == 0 and abs(-.0925 + j * .037) < .07: continue
            a.obox(x, y, Z2 + .001, Z2 + .0026, .0365, .013, ang, 'hazard' if j % 2 else 'dark', bevel=0, role='detail')
    # ---------------------------------------------------------------- the shaft and what the doors run on
    a.prism(silo_oct(.158), 'z', Z2, Z2 + .0075, 'hq_frame', bevel=.002, role='upper')
    a.prism(silo_oct(.136), 'z', Z2 + .0070, Z2 + .0085, 'silo_well', bevel=0, role='upper')
    for k in (-1, 1):
        y = CY + k * .125
        for s in (-1, 1):
            a.box((CX + s * .262, y, Z2 - .012), (.200, .034, .026), 'hq_trim', bevel=.002)          # the rail beam, out over the lower tier
            a.box((CX + s * .334, y, (Z1 + Z2) / 2 - .012), (.036, .030, Z2 - Z1 - .020), 'hq_wall', bevel=0)
            a.box((CX + s * .258, y, Z2 + .005), (.206, .010, .008), 'steel', bevel=0)
            a.box((CX + s * .357, y, Z2 + .010), (.010, .030, .022), 'hazard', bevel=0)              # the buffer stop
    for s in (-1, 1):                                                                                 # the rams, and their pump sets
        for k in (-1, 1):
            y = CY + k * .200
            a.cyl((CX + s * .232, y, Z2 + .022), (s, 0, 0), .0105, .0105, .090, 'hq_frame', segs=10, bevel=0)
            for u in (.244, .310): a.box((CX + s * u, y, Z2 + .010 if u < .27 else Z2 - .004), (.012, .026, .020 if u < .27 else .048), 'hq_trim', bevel=0)
        a.box((CX + s * .334, CY, Z1 + .022), (.044, .110, .044), 'siding', bevel=.003)
        a.box((CX + s * .334, CY, Z1 + .046), (.050, .116, .006), 'sidingd', bevel=0)
        for u in (-.03, .03): a.beam((CX + s * .322, CY + u, Z1 + .03), (CX + s * .268, CY + u, Z2 - .02), .004, 'dark', segs=5)
    # ---------------------------------------------------------------- the exhaust shafts in the rear corners
    for s in (-1, 1):
        x, y, h = CX + s * .310, CY - .310, .235
        a.box((x, y, .014), (.140, .140, .028), 'hq_trim', bevel=.003)
        a.prism(kit_square(x, y, .128), 'z', .024, h, 'hq_wall', bevel=0, inset=(.90, .90))
        a.box((x, y, .125), (.126, .126, .010), 'hq_trim', bevel=0)
        for q in range(4):
            ang = q * math.pi / 2; sn, cs = math.sin(ang), math.cos(ang)
            a.obox(x + sn * .0575, y + cs * .0575, .150, h - .020, .078, .012, ang, 'slit', bevel=0)
            for j in range(4): a.obox(x + sn * .063, y + cs * .063, .155 + j * .016, .161 + j * .016, .080, .009, ang, 'sidingd', bevel=0, role='detail')
            for u in (-.046, .046): a.obox(x + cs * u + sn * .058, y - sn * u + cs * .058, .024, h, .020, .016, ang, 'hq_trim', bevel=0)
        a.box((x, y, h + .004), (.140, .140, .016), 'hq_trim', bevel=.003)
        a.box((x, y, h + .0125), (.104, .104, .003), 'silo_well', bevel=0)
        for j in range(5): a.box((x - .040 + j * .020, y, h + .016), (.005, .108, .006), 'steel', bevel=0, role='detail')
        a.box((x, y, h + .017), (.108, .006, .007), 'steel', bevel=0, role='detail')
        # a lagged duct from the block into the shaft
        d = (s * .7071, -.7071)
        a.beam((CX + s * .195, CY - .195, Z1 + .044), (x - d[0] * .03, y - d[1] * .03, Z1 + .044), .024, 'siding', segs=12)
        for f in (.228, .252): a.cyl((CX + s * f, CY - f, Z1 + .044), (d[0], d[1], 0), .0275, .0275, .007, 'sidingd', segs=12, bevel=0)
    # ---------------------------------------------------------------- the blast wall behind: buttressed panels, higher in the middle
    wx, wy = .1, -.62
    for i in range(6):
        x = wx - .375 + i * .150; h = .250 if i in (2, 3) else .190
        a.box((x, wy, h / 2), (.148, .042, h), 'conc_hq', bevel=.003)
        a.box((x, wy, h + .005), (.150, .056, .014), 'hq_trim', bevel=.002)
        a.box((x, wy + .0225, h * .52), (.092, .004, h * .60), 'hq_wall', bevel=0, role='detail')
        a.box((x, wy - .0225, h * .52), (.092, .004, h * .60), 'hq_wall', bevel=0, role='detail')
    for i in range(7):
        x = wx - .450 + i * .150 + (.013 if i == 0 else -.013 if i == 6 else 0); h = .262 if i in (2, 3, 4) else .202
        a.prism([(wy - .033, 0), (wy + .033, 0), (wy + .033, h * .55), (wy + .027, h), (wy - .027, h), (wy - .033, h * .55)], 'x', x - .013, x + .013, 'hq_trim', bevel=0)
    a.box((wx, wy, .012), (.896, .064, .024), 'hq_trim', bevel=.002)
    for s in (-1, 1):                                                                                 # lamps on the wall that light the pad
        a.beam((wx + s * .225, wy, .20), (wx + s * .225, wy, .300), .0040, 'steel', segs=5)
        for u in (-.017, .017):
            a.box((wx + s * .225 + u, wy + .010, .302), (.028, .022, .022), 'hq_frame', bevel=0)
            a.box((wx + s * .225 + u, wy + .0215, .302), (.023, .003, .017), 'lamp', bevel=0, role='detail')
    # ---------------------------------------------------------------- the service tower with its umbilical arms
    tx, ty, tw = CX, CY - .325, .100; T0 = Z2 + .010; lv, H = 5, .118
    a.box((tx, ty + .006, Z2 / 2), (.150, .124, Z2), 'hq_wall', bevel=.003)
    a.box((tx, ty + .004, Z2 + .004), (.160, .128, .014), 'hq_trim', bevel=.002)
    n0 = len(a.parts)
    top = T0 + lv * H
    r = tw / 2
    for (sx, sy) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        for j in range(lv): a.beam((tx + sx * r, ty + sy * r, T0 + j * H), (tx + sx * r, ty + sy * r, T0 + (j + 1) * H + (.03 if j == lv - 1 else 0)), .0058, 'silo_white' if j % 2 else 'silo_red', segs=5)
        a.box((tx + sx * r, ty + sy * r, T0 + .003), (.022, .022, .008), 'hq_frame', bevel=0)
    for j in range(lv):
        z = T0 + j * H; ck = 'silo_white' if j % 2 else 'silo_red'
        for (u0, v0, u1, v1) in ((-1, -1, 1, -1), (1, -1, 1, 1), (1, 1, -1, 1), (-1, 1, -1, -1)):
            P = lambda u, v, zz: (tx + u * r, ty + v * r, zz)
            m = (tx + (u0 + u1) / 2 * r, ty + (v0 + v1) / 2 * r, z + H - .006)
            a.beam(P(u0, v0, z + .006), m, .0030, ck, segs=4); a.beam(P(u1, v1, z + .006), m, .0030, ck, segs=4)   # chevron braces
            a.beam(P(u0, v0, z + H), P(u1, v1, z + H), .0042, ck, segs=4)
        if j < lv - 1:
            a.box((tx, ty + .006, z + H + .002), (tw + .036, tw + .048, .006), 'sidingd', bevel=0)      # the platforms
            w2, d2 = tw + .030, tw + .042
            kit_rail(a, [(tx - w2 / 2, ty + .006 - d2 / 2), (tx + w2 / 2, ty + .006 - d2 / 2), (tx + w2 / 2, ty + .006 + d2 / 2), (tx - w2 / 2, ty + .006 + d2 / 2)], z + H + .004, .030, .07)
    a.box((tx - .018, ty - .012, (T0 + top) / 2), (.040, .044, top - T0), 'siding', bevel=0)           # the lift shaft
    for (u, rr, key) in ((.018, .0065, 'white'), (.034, .005, 'hq_frame')):                             # fuel and cable risers
        a.beam((tx + u, ty + .030, T0), (tx + u, ty + .030, top - .02), rr, key, segs=6)
    # the head: a machine cabin under a tin roof, and a hoist beam over the deck
    a.box((tx, ty, top + .006), (tw + .036, tw + .036, .010), 'sidingd', bevel=0)
    a.box((tx, ty, top + .036), (tw - .004, tw - .004, .056), 'siding', bevel=.002)
    for (x, y, ang) in ((tx, ty + r - .002, 0.), (tx - r + .002, ty, -math.pi / 2), (tx + r - .002, ty, math.pi / 2)): kit_window(a, x, y, top + .040, ang, .052, .026, cross=False)
    a.prism(kit_square(tx, ty, tw + .018), 'z', top + .064, top + .070, 'sidingd', bevel=0)
    a.prism(kit_square(tx, ty, tw + .018), 'z', top + .070, top + .096, 'silo_red', bevel=0, inset=(.16, .16))
    a.beam((tx + .062, ty - .070, top + .030), (tx + .062, ty + .190, top + .030), .0062, 'crane', segs=4)
    a.beam((tx + .062, ty + .190, top + .030), (tx + .040, ty + .040, top + .066), .0028, 'steel', segs=4)
    a.box((tx + .062, ty + .168, top + .020), (.024, .020, .016), 'hq_frame', bevel=0)
    a.beam((tx + .062, ty + .168, top + .014), (tx + .062, ty + .168, top - .075), .0014, 'cable', segs=3)
    a.box((tx + .062, ty + .168, top - .080), (.012, .010, .016), 'hazard', bevel=0, role='detail')
    # two umbilical arms, swung clear of the shaft, their hoses hanging back to the risers
    for (z, az, L) in ((T0 + H * 2.10, -.62, .150), (T0 + H * 3.15, .62, .140)):
        sn, cs = math.sin(az), math.cos(az); s = 1 if az > 0 else -1
        bx, by = tx + s * (r + .006), ty + r + .004
        P = lambda f, zz, o=0.: (bx + sn * L * f + cs * o, by + cs * L * f - sn * o, z + zz)
        for o in (-.012, .012):
            a.beam(P(0, 0, o), P(1, 0, o), .0036, 'silo_red', segs=4); a.beam(P(0, .034, o), P(1, .012, o), .0030, 'silo_red', segs=4)
            for j in range(4): a.beam(P(j / 4, 0, o), P((j + .5) / 4, .034 - .022 * (j + .5) / 4, o), .0020, 'silo_red', segs=3); a.beam(P((j + .5) / 4, .034 - .022 * (j + .5) / 4, o), P((j + 1) / 4, 0, o), .0020, 'silo_red', segs=3)
        a.obox(P(1, 0)[0], P(1, 0)[1], z - .014, z + .024, .036, .020, az, 'hq_frame', bevel=0)
        a.obox(P(1.07, 0)[0], P(1.07, 0)[1], z - .008, z + .018, .022, .012, az, 'white', bevel=0)
        for o in (-.006, .008):
            pts = [P(.95, -.010, o), P(.62, -.050, o), P(.25, -.054, o), P(-.02, -.012, o)]
            for q in range(3): a.beam(pts[q], pts[q + 1], .0034, 'dark', segs=5)
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('tower',)
    a.cyl((tx, ty, top + .088), 'z', .0035, .0020, .060, 'dark', segs=5, bevel=0, role='tower')
    a.beacon(tx, ty, top + .150, .018, 1.4)
    # the riser pipes' way down into the block, and the ring main along the lower deck to the bunker
    ring = [silo_face(k, .335, u)[:2] for (k, u) in ((5, .118), (5, -.118), (6, .128), (6, -.128), (7, .128), (7, .080))]
    for (dz, rr, key) in ((.012, .0065, 'white'), (.024, .0050, 'hq_frame')):
        for i in range(2, 4): a.beam((ring[i][0], ring[i][1], Z1 + dz), (ring[i + 1][0], ring[i + 1][1], Z1 + dz), rr, key, segs=6) if i == 2 else None
    # ---------------------------------------------------------------- the flanks: sod banks in concrete cribs
    for (x, ins, y0, y1) in ((.56, -1, -.56, .22), (-.36, 1, -.56, -.02)):
        L = y1 - y0; cy = (y0 + y1) / 2
        a.prism([(x + ins * .034, 0), (x - ins * .040, 0), (x - ins * .030, .066), (x + ins * .000, .126), (x + ins * .030, .126)], 'y', y0 + .012, y1 - .012, 'silo_sod', bevel=0)
        a.box((x + ins * .032, cy, .060), (.016, L, .120), 'conc_hq', bevel=0)
        a.box((x + ins * .031, cy, .124), (.024, L, .012), 'hq_trim', bevel=.001)
        n = int(round(L / .13))
        for i in range(n + 1):
            y = y0 + .010 + (L - .020) * i / n
            a.prism([(x + ins * .040, 0), (x - ins * .040, 0), (x - ins * .034, .074), (x + ins * .002, .140), (x + ins * .040, .140)], 'y', y - .009, y + .009, 'hq_trim', bevel=0)
    # ---------------------------------------------------------------- the control bunker: a concrete vault under sod
    bx0, bx1, by0, by1 = -.505, -.275, .0, .340; bx, by = (bx0 + bx1) / 2, (by0 + by1) / 2; bh = .150
    a.prism([(bx0, by0), (bx1, by0), (bx1, by1 - .040), (bx0, by1 - .040)], 'z', 0, .118, 'silo_sod', bevel=0, inset=(.80, .86))     # the banked earth
    a.box((bx, by - .002, bh / 2), (.176, .300, bh), 'hq_wall', bevel=.003)
    a.box((bx, by - .004, bh + .006), (.206, .316, .016), 'hq_trim', bevel=.003)
    a.prism(kit_square(bx, by - .004, .180, .290), 'z', bh + .010, bh + .034, 'silo_sod', bevel=0, inset=(.86, .90))                  # the sod roof
    # its front: battered wing walls, a deep portal, gun slits
    for s in (-1, 1):
        a.prism([(by1 - .110, 0), (by1 - .002, 0), (by1 - .002, .058), (by1 - .040, .150), (by1 - .110, .150)], 'x', bx + s * .101 - .013, bx + s * .101 + .013, 'hq_trim', bevel=0)
        kit_window(a, bx + s * .064, by1 - .022, .098, 0., .036, .020, 'slit', cross=False)
    a.box((bx, by1 - .010, .066), (.086, .034, .132), 'hq_trim', bevel=.002)
    a.box((bx, by1 + .0075, .050), (.052, .004, .078), 'door', bevel=0, role='detail')
    for j in range(3): a.box((bx, by1 + .010, .028 + j * .022), (.046, .003, .005), 'hq_frame', bevel=0, role='detail')
    for s in (-1, 1): a.box((bx + s * .031, by1 + .008, .050), (.009, .006, .080), 'hazard', bevel=0, role='detail')
    a.box((bx, by1 + .008, .093), (.071, .006, .008), 'hazard', bevel=0, role='detail')
    a.box((bx, by1 + .008, .140), (.110, .050, .010), 'hq_trim', bevel=.001)
    a.mark(bx, by1 + .009, .115, .080, .022, .005)
    # the lookout on the roof: an armoured cab with slit glass that faces the pad, the periscope, vents, aerials
    lx, ly = bx + .018, by - .075
    a.box((lx, ly, bh + .036), (.124, .124, .046), 'hq_wall', bevel=.003)
    a.box((lx, ly, bh + .064), (.112, .112, .014), 'hq_glass', bevel=0, role='glass')
    for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1), (0, -1), (0, 1), (-1, 0), (1, 0)): a.box((lx + u * .053, ly + v * .053, bh + .064), (.014, .014, .016), 'hq_trim', bevel=0)
    a.box((lx, ly, bh + .077), (.142, .142, .014), 'hq_trim', bevel=.003)
    a.cyl((lx - .026, ly - .020, bh + .082), 'z', .0135, .0125, .018, 'hq_frame', segs=10, bevel=0)
    a.cyl((lx - .026, ly - .020, bh + .098), 'z', .0062, .0062, .062, 'steel', segs=8, bevel=0, role='detail')
    a.box((lx - .020, ly - .020, bh + .166), (.030, .016, .017), 'hq_frame', bevel=.002, role='detail')
    a.box((lx - .0045, ly - .020, bh + .167), (.003, .011, .010), 'lamp', bevel=0, role='detail')
    kit_dish(a, lx + .030, ly + .030, bh + .084, .040, 2.3, .8)
    for (x, y, h) in ((lx + .050, ly - .050, .125), (lx - .052, ly + .050, .095)): a.cyl((x, y, bh + .083), 'z', .0028, .0014, h, 'dark', segs=4, bevel=0)
    for (u, v) in ((-.050, .070), (.050, .070), (.050, .120)):                                            # mushroom vents through the sod
        a.cyl((bx + u, by + v, bh + .020), 'z', .0085, .0085, .034, 'sidingd', segs=8, bevel=0)
        a.cyl((bx + u, by + v, bh + .050), 'z', .0165, .0080, .012, 'siding', segs=8, bevel=0)
    # the armoured cable duct from the bunker onto the block
    a.box((-.250, .040, .050), (.070, .060, .078), 'hq_trim', bevel=.002)
    a.box((-.250, .040, .092), (.078, .068, .008), 'sidingd', bevel=0)
    # ---------------------------------------------------------------- the yard's furniture: lamps, beacons, stores
    for (x, y) in ((CX + .356, CY + .356), (CX - .350, CY + .356)):                                      # warning beacons on the front corners
        a.box((x, y, .020), (.030, .030, .040), 'hq_trim', bevel=.002)
        a.beam((x, y, .038), (x, y, .150), .0046, 'steel', segs=6, role='steady')
        a.box((x, y, .152), (.018, .018, .006), 'hq_frame', bevel=0, role='detail')
        a.beacon(x, y, .164, .018, 1.4)
    for s in (-1, 1): a.beacon(CX + s * .358, CY - .358, .262, .018, 1.4)
    for j in range(6):
        a.cyl((CX + (-.37, -.27, -.17, .17, .27, .37)[j], .262, G), 'z', .0058, .0050, .032, 'hazard', segs=8, bevel=0, role='detail')
    for s in (-1, 1):                                                           # bags either side of the crew door
        bag_line(a, CX + s * .085, .250, CX + s * .085, .325, rows=2, bag=.045, z0=G)
    n0 = len(a.parts)
    pallet_stack(a, -.455, -.070, 2, tarp=True); crates(a, -.475, -.150, 1); drums(a, -.455, -.230, 6)
    for y in (-.36, -.44):                                                      # cable reels behind the bank
        for u in (-.016, .016): a.cyl((-.455 + u - .003, y, .034), 'x', .034, .034, .006, 'timber', segs=12, bevel=0)
        a.cyl((-.471, y, .034), 'x', .022, .022, .032, 'cable', segs=10, bevel=0)
    pallet_stack(a, .470, .292, 2, tarp=True); pallet_stack(a, .395, .300, 1); drums(a, .320, .290, 4)
    kit_lift(a, n0, G)
    floodlight(a, .575, .285, .40, role='lamp'); floodlight(a, -.475, -.560, .40, role='lamp')
    a.flag(-.225, .300, .42)
    emblem(a, CX, CY + .240, Z2 + .0015, .086)
    if os.environ.get('SILO_DOORS'):
        for s in (-1, 1): silo_leaf(a, s, float(os.environ['SILO_DOORS']) - 1)
    a.wall(.1, -.17, .76, .76); a.wall(.56, -.17, .08, .78); a.wall(-.36, -.17, .08, .78); a.wall(.1, -.62, .9, .066)
    a.wall(-.39, .17, .23, .34)

    # ================================================================ damage
    from se_buildkit import Blast
    a.blast_override = {
        1: [Blast((-.215, -.500, .235), .085, .085), Blast((-.305, .300, .150), .075, .065), Blast((.350, .070, .140), .095, .080),
            Blast((.400, -.620, .195), .100, .080), Blast((.565, .100, .120), .080, .060)],
        2: [Blast((CX - .250, CY + .060, .130), .175, .150, collapse=True), Blast((-.215, -.490, .190), .130, .160), Blast((-.310, .280, .150), .130, .110),
            Blast((.380, -.620, .150), .170, .150), Blast((.350, .080, .140), .110, .100), Blast((.565, .080, .110), .110, .100), Blast((-.365, -.300, .110), .110, .090)]}

    def fallen_tower(b, L, z0, key):
        """The service tower on its side: from its footing along the back to the left, over the broken exhaust shaft."""
        A = b.a
        dx, dy = -.985, -.17
        def P(f, side, up): return (tx - .02 + dx * L * f - dy * side, ty + dy * L * f + dx * side, z0 * (1 - f) + .020 + up)
        w, n = .046, 4 if b.lod else 6
        for k in range(n):
            f, h2 = k / n, (k + 1) / n
            c1, c2 = key[k % 2], key[2]
            for s in (-1, 1):
                for up in (0, .088): b.new_pid(); A.beam(P(f, s * w, up), P(h2, s * w, up), .0055, c1, segs=4)
                b.new_pid(); A.beam(P(f, s * w, 0), P(h2, s * w, .088), .003, c1, segs=3)
            b.new_pid(); A.beam(P(f, -w, .088), P(h2, w, .088), .003, c1, segs=3)
            if k:                                                              # a platform, now upright, its edge bent
                x, y, z = P(f, 0, .040)
                q = math.atan2(dx, dy) + .06 * (-1) ** k; sn, cs = math.sin(q), math.cos(q)
                b.new_pid(); A.prism([(x + u * cs + v * sn, y - u * sn + v * cs) for (u, v) in ((-.065, -.003), (.065, -.003), (.065, .003), (-.065, .003))], "z", z - .058, z + .066, c2, bevel=0)
        x, y, z = P(1.10, .02, .030)
        b.slab(x, y, z, .120, .110, .010, .5, .5, key[0]); b.slab(x + .06, y + .05, .026, .100, .080, .012, -.25, 1.2, c2)

    def stump(b, key):
        A = b.a
        for (sx, sy, h) in ((-1, -1, .11), (1, -1, .16), (1, 1, .13), (-1, 1, .07)):
            b.new_pid(); A.beam((tx + sx * r, ty + sy * r, T0 - .01), (tx + sx * r - .018, ty + sy * r - .004, T0 + h), .0058, key[0], segs=4)
        b.new_pid(); A.beam((tx + r, ty - r, T0), (tx + r - .014, ty + r, T0 + .11), .003, key[0], segs=3)
        b.new_pid(); A.beam((tx - r, ty - r, T0 + .01), (tx + r - .014, ty - r, T0 + .13), .003, key[0], segs=3)

    def lost_leaf(b, x, y, z, tilt, yaw, key):
        """The blast door leaf that was blown off (the client draws one leaf from stage 2 on)."""
        (w, d, t) = SILO_LEAF
        m = Matrix.Translation(Vector((x, y, z))) @ Euler((tilt[0], tilt[1], yaw)).to_matrix().to_4x4()
        def part(c, s, k):
            b.new_pid()
            res = bmesh.ops.create_cube(b.a.bm, size=1, matrix=m @ Matrix.Translation(Vector(c)) @ Matrix.Diagonal((s[0], s[1], s[2], 1)))
            b.a._tag(list({f for v in res['verts'] for f in v.link_faces}), k)
        part((0, 0, 0), (w, d, t), key)
        for k in range(8): part((w / 2 - .013, -d / 2 + (k + .5) * d / 8, t / 2 + .001), (.022, d / 8 - .001, .003), 'hazard' if k % 2 else 'dark')
        for k in (-1, 0, 1): part((-.012, k * .125, t / 2 + .003), (.118, .020, .010), key)

    def hurt(b, stage):
        if stage == 1: return
        kit_drop(a, b, 'tower')
        key = ('silo_red~1', 'silo_white~1', 'sidingd~1')
        fallen_tower(b, .50, .175, key); stump(b, key)
        lost_leaf(b, CX - .285, CY + .115, .118, (.10, .42), -.30, 'silo_leaf~1')
        b.new_pid(); b.heap(CX - .30, CY + .10, .10, .12, .060, ['hq_wall~1', 'rubble', 'hq_trim', 'conc_hq~1'], 14)
    a.damage_extra = hurt

    def ruin(b):
        """s3: the shaft torn open between broken tiers, both leaves thrown off it, the tower across the back, the bunker's back wall."""
        A = b.a
        for q in ('tower', 'upper', 'lamp'): kit_drop(a, b, q)
        key = ('silo_red~2', 'silo_white~2', 'sidingd~2')
        rnd = random.Random(77)
        # the upper tier is burst open: jagged pieces of its walls round a crater where the shaft was
        for k in range(8):
            for (u0, u1) in ((-.120, -.045), (-.045, .035), (.035, .120)):
                h0, h1 = .012 + .060 * rnd.random(), .012 + .060 * rnd.random()
                if rnd.random() < .22: continue
                out, lean = .288 + .014 * rnd.random(), .016 * rnd.random()
                P = lambda u, r, z: Vector((*silo_face(k, r, u)[:2], z))
                b.new_pid(); vs = [A.bm.verts.new(p) for p in (P(u0, out - .030, Z1 - .01), P(u1, out - .030, Z1 - .01), P(u1, out, Z1 - .01), P(u0, out, Z1 - .01),
                                                               P(u0, out - .024 + lean, Z1 + h0), P(u1, out - .024 + lean, Z1 + h1), P(u1, out + lean, Z1 + h1 * .9), P(u0, out + lean, Z1 + h0 * .9))]
                fs = [A.bm.faces.new([vs[i] for i in q]) for q in ((0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (4, 5, 6, 7))]
                bmesh.ops.recalc_face_normals(A.bm, faces=fs); A._tag(fs, 'hq_wall~1' if rnd.random() < .6 else 'hq_wall~2')
        for k in range(11):                                                    # thrown-up concrete between them
            t = k * math.tau / 11 + .2
            b.new_pid(); b.heap(CX + math.sin(t) * .225, CY + math.cos(t) * .225, .080, .080, .045 + .030 * (k % 3) + Z1 * .55, ['hq_wall~1', 'hq_wall~2', 'rubble', 'hq_trim', 'conc_hq~1'], 6)
        b.new_pid(); A.prism(silo_oct(.180), 'z', Z1 - .004, Z1 + .004, 'soot', bevel=0)
        b.new_pid(); A.prism(silo_oct(.140), 'z', Z1 + .003, Z1 + .006, 'silo_well', bevel=0)
        for k in range(8):                                                     # what is left of the steel ring, bent
            if k in (1, 4, 6): continue
            x, y, ang = silo_face(k, .160)
            b.slab(x, y, Z1 + .016 + .012 * (k % 3), .115, .026, .010, .35 * (-1) ** k, -ang, 'hq_frame~1')
        for (x, y, dx, dy) in ((.575, .285, -.36, .02), (-.475, -.560, .02, .34)):                        # the lamp posts
            b.new_pid(); A.beam((x, y, .018), (x + dx, y + dy, .024), .008, 'steel~1', segs=6)
        lost_leaf(b, CX - .270, CY + .150, .150, (.15, .50), -.45, 'silo_leaf~1')
        lost_leaf(b, CX + .245, CY - .015, .150, (-.12, -.62), math.pi + .25, 'silo_leaf~1')
        for k, (x, y, z, w, d, tilt, yaw) in enumerate(((CX + .06, CY + .27, .105, .17, .12, .45, .2), (CX - .10, CY - .26, .110, .16, .13, -.40, .6), (CX + .23, CY - .24, .115, .15, .12, .50, 1.9),
                                                        (bx + .02, by + .04, .090, .16, .20, .28, .1), (bx - .02, by - .09, .085, .13, .12, -.35, .5))):
            b.slab(x, y, z, w, d, .014, tilt, yaw, ('hq_deck~1', 'hq_trim~1', 'conc_d~1', 'hq_trim~1', 'silo_sod~1')[k])
        def wall(pts, axis, p, key2, th=.018):
            b.new_pid(); A.prism(pts, axis, p, p + th, key2, bevel=0)
        wall([(bx - .088, 0), (bx + .088, 0), (bx + .088, .060), (bx + .050, .095), (bx + .020, .150), (bx - .050, .158), (bx - .088, .130)], 'y', by0 + .004, 'hq_wall~1')
        wall([(by0 + .01, 0), (by1 - .06, 0), (by1 - .07, .050), (by + .02, .080), (by - .06, .125), (by0 + .01, .138)], 'x', bx0 + .030, 'hq_wall~1')
        fallen_tower(b, .50, .130, key); stump(b, key)
        if not b.lod:
            for k in range(9):                                                 # reinforcing bars out of the broken tiers
                t = k * .72 + .1; q = .30 if k % 2 else .20
                b.column(CX + math.sin(t) * q, CY + math.cos(t) * q, .05, .150 + (k % 3) * .03, .6, t)
    a.ruin_extra = ruin
    return finish(a)
