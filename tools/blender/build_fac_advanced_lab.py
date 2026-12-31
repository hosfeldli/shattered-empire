# Shattered Empires — the systems lab (Bld_advanced_lab). Run by build_buildings.py in its own namespace after the base kit.
#
# 2026-12-30, base kit round (docs/art/BASE_KIT.md): a research campus instead of two grey boxes and four blobs.
#   institute   three storeys of pale concrete with long recessed glass bands behind white fins, a glazed top floor set
#               back under a thin overhanging white roof, a solid stair tower at the back corner
#   test hall   in front of it, lower: dark metal cladding between concrete piers, the roller door, solar rows on the roof
#   lab block   two storeys across the passage, joined by a glazed bridge; the big dish on its roof, the fume stacks behind
#   forecourt   the drive out of the test hall, lawns with hedges, an entrance canopy, a cryogenic tank
# The dish is what makes it the lab; the headquarters has the dome.
# Client: CityRenderer.FacilityDoors.cs LabDoors (the roller door), CityRenderer.Activity.cs (two fans on the lab block).

PAL.update({
    # clearly whiter than the headquarters (coordinator, 2026-12-30): cool white panels, the cleanest tiles of the atlas
    'lab_wall': ((.83, .85, .85), CONCRETE), 'lab_fin': ((.86, .875, .87), PLAIN), 'lab_deck': ((.84, .86, .86), SHEET),
    'lab_clad': ((.47, .53, .56), SHEET), 'lab_solar': ((.10, .15, .22), GLASS),
    'lab_pave': ((.60, .60, .56), CONCRETE), 'lab_lawn': ((.34, .39, .25), SOIL),
})
finalize_palette()
se_buildkit.BASE_KEYS.update({'lab_wall': (2, .36), 'lab_deck': (2, .44)})      # panel joints, no water streaks

if not hasattr(se_meshkit.Asset, 'lathe_axis'):
    # lathe about any axis: the dish looks where it is pointed
    se_meshkit.Asset.lathe_axis = se_meshkit.Asset.lathe
    def _lathe(self, profile, axis, *args, **kw):
        if isinstance(axis, str): return self.lathe_axis(profile, axis, *args, **kw)
        from mathutils import Vector
        at = Vector(kw.pop('center', (0, 0, 0)))
        old = set(self.bm.verts)
        r = self.lathe_axis(profile, 'z', *args, **kw)
        m = Vector((0, 0, 1)).rotation_difference(Vector(axis).normalized()).to_matrix()
        for v in self.bm.verts:
            if v not in old: v.co = m @ v.co + at
        return r
    se_meshkit.Asset.lathe = _lathe

if not hasattr(se_buildkit, '_replay_near'):
    # kw near=True: a part only the full model draws (glazing bars, rails, seams): the lower levels of detail skip it
    se_buildkit._replay_near = se_buildkit._replay
    def _replay_skip(a, kind, args, kw, lod, flat=False):
        if kw.get('near'):
            if lod: return
            kw = {k: v for k, v in kw.items() if k != 'near'}
        se_buildkit._replay_near(a, kind, args, kw, lod, flat)
    se_buildkit._replay = _replay_skip

def near_only(a, n0, n1=None):
    """Mark the parts recorded since n0 as drawn by the full model only."""
    for i in range(n0, n1 or len(a.parts)):
        kind, args, kw, role = a.parts[i]
        a.parts[i] = (kind, args, dict(kw, near=True), role)

def lab_block(a, x0, x1, y0, y1, z0, floors, step=.090, foot=None, skip=()):
    """Storeys of pale concrete with one long glass band a floor, set back .010 behind the wall, and white fins in front.
    foot = {side: z}: where the fins and the glazing bars of a side start (a lower wing stands against it)."""
    foot = foot or {}
    cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
    top = z0 + ST * floors
    for f in range(floors):
        z = z0 + ST * f
        lo = z if f == 0 else z - .022
        a.box((cx, cy, (lo + z + .038) / 2), (w, d, z + .038 - lo), 'lab_wall', bevel=.0025)

    a.box((cx, cy, top - .011), (w, d, .022), 'lab_wall', bevel=.0025)
    for k, (ang, L, mx, my) in enumerate(kit_sides(x0, x1, y0, y1)):
        if k in skip: continue
        s, c = math.sin(ang), math.cos(ang)
        n = max(3, int(round(L / step)))
        zf = foot.get(k, z0 + .012)
        for i in range(1, n):
            u = i * L / n - L / 2
            a.obox(mx + c * u, my - s * u, zf, top + .002, .011, .024, ang, 'lab_fin', bevel=0)
        for f in range(floors):
            z = z0 + ST * f
            if z + .06 < zf: continue
            for i in range(n):                                                # a pane and a sill to a bay
                u = (i + .5) * L / n - L / 2
                a.obox(mx + c * u - s * .012, my - s * u - c * .012, z + .037, z + .101, L / n - (.012 if i in (0, n - 1) else 0), .006, ang, 'hq_glass', bevel=0, role='glass')
                a.obox(mx + c * u - s * .003, my - s * u - c * .003, z + .036, z + .042, L / n, .016, ang, 'lab_fin', bevel=0, role='detail')
                a.obox(mx + c * u - s * .008, my - s * u - c * .008, z + .038, z + .100, .0040, .004, ang, 'hq_frame', bevel=0, role='detail')
                near_only(a, len(a.parts) - 1)
    for (x, y) in ((x0, y0), (x1, y0), (x1, y1), (x0, y1)):
        a.box((x, y, (z0 + top) / 2), (.028, .028, top - z0), 'lab_wall', bevel=.002)

def lab_rail(a, pts, z, h=.026, step=.10, closed=True):
    """A railing in short lengths, so a blast takes a piece of it and not all."""
    n0 = len(a.parts)
    for i in range(len(pts) if closed else len(pts) - 1):
        p, q = pts[i], pts[(i + 1) % len(pts)]
        m = max(1, int(round(math.hypot(q[0] - p[0], q[1] - p[1]) / step)))
        at = lambda t: (p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t)
        for j in range(m):
            (x, y), (u, v) = at(j / m), at((j + 1) / m)
            for f in (.55, 1.): a.beam((x, y, z + h * f), (u, v, z + h * f), .0018, 'steel', segs=4, role='detail')
            a.beam((x, y, z), (x, y, z + h), .0018, 'steel', segs=4, role='detail')
    near_only(a, n0)

def lab_roof(a, x0, x1, y0, y1, z, rise=.026):
    """A white membrane roof inside a thin parapet; returns the deck's height."""
    cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
    a.box((cx, cy, z + .004), (w + .016, d + .016, .010), 'lab_fin', bevel=.002)
    a.box((cx, cy, z + .011), (w - .024, d - .024, .006), 'lab_deck', bevel=0)
    for (x, y, ww, dd) in ((cx, y1 - .006, w, .012), (cx, y0 + .006, w, .012), (x1 - .006, cy, .012, d - .024), (x0 + .006, cy, .012, d - .024)):
        a.box((x, y, z + .008 + rise / 2), (ww, dd, rise), 'lab_wall', bevel=0)
        a.box((x, y, z + .010 + rise), (ww + .008, dd + .008, .006), 'lab_fin', bevel=0)
    return z + .014

LAB_BOWL = ([(0, .02), (.20, .03), (.48, .13), (.76, .32), (.985, .56), (1.02, .565), (1.02, .60)],
            [(.985, .60), (.74, .35), (.46, .165), (.18, .07), (0, .055)])                                  # outside and inside, (radius, depth)

def lab_dish(a, x, y, z, r, az, el):
    """The big antenna: a cast pedestal, a turning head with a yoke, a deep ribbed bowl, the feed on four struts."""
    a.cyl((x, y, z), 'z', r * .50, r * .46, .020, 'hq_trim', segs=16, bevel=.002)
    a.cyl((x, y, z + .018), 'z', r * .34, r * .26, r * .46, 'lab_wall', segs=16, bevel=0)
    zt = z + .018 + r * .46
    a.cyl((x, y, zt), 'z', r * .34, r * .34, .014, 'hq_frame', segs=16, bevel=0)
    s, c = math.sin(az), math.cos(az)
    v = (s * math.cos(el), c * math.cos(el), math.sin(el))
    side = (c, -s, 0.)
    up = (v[1] * side[2] - v[2] * side[1], v[2] * side[0] - v[0] * side[2], v[0] * side[1] - v[1] * side[0])
    hub = (x, y, zt + .014 + r * .30)
    for q in (-1, 1): a.obox(x + side[0] * q * r * .24, y + side[1] * q * r * .24, zt + .008, hub[2] + r * .10, r * .10, r * .26, az, 'lab_clad', bevel=.002)
    P = lambda t, u, w: tuple(hub[i] + v[i] * t + side[i] * u + up[i] * w for i in range(3))
    a.beam(P(-r * .09, -r * .30, 0), P(-r * .09, r * .30, 0), r * .075, 'hq_frame', segs=8)
    a.cyl(P(-r * .36, 0, 0), v, r * .17, r * .20, r * .37, 'lab_clad', segs=10, bevel=0)                    # the receiver box behind the bowl
    outer, inner = LAB_BOWL
    a.lathe([(p * r, q * r) for p, q in outer + inner], v, 'radome', segs=26, center=hub)

    n = 12; n0 = len(a.parts)
    for k in range(n):                                                        # ribs under the bowl
        t = k * math.tau / n
        for (p0, q0), (p1, q1) in zip(outer[1:-3], outer[2:-2]):
            a.beam(P(q0 * r - .002, p0 * r * math.cos(t), p0 * r * math.sin(t)), P(q1 * r - .002, p1 * r * math.cos(t), p1 * r * math.sin(t)), .0024, 'hq_rib', segs=3, role='detail')
        for (p0, q0), (p1, q1) in zip(inner[:-2], inner[1:-1]):               # the seams of its panels inside
            a.beam(P(q0 * r + .001, p0 * r * math.cos(t), p0 * r * math.sin(t)), P(q1 * r + .001, p1 * r * math.cos(t), p1 * r * math.sin(t)), .0013, 'siding', segs=3, role='detail')
    for (p0, q0) in inner[1:3]:
        for k in range(20):
            t0, t1 = k * math.tau / 20, (k + 1) * math.tau / 20
            a.beam(P(q0 * r + .001, p0 * r * math.cos(t0), p0 * r * math.sin(t0)), P(q0 * r + .001, p0 * r * math.cos(t1), p0 * r * math.sin(t1)), .0013, 'siding', segs=3, role='detail')
    near_only(a, n0)
    f = P(r * 1.06, 0, 0)
    for k in range(4):
        t = k * math.tau / 4 + math.pi / 4
        a.beam(P(.46 * r, r * .86 * math.cos(t), r * .86 * math.sin(t)), f, .0021, 'hq_frame', segs=4, role='steady')
    a.cyl(P(r * 1.00, 0, 0), v, r * .10, r * .13, r * .10, 'lab_fin', segs=10, bevel=0, role='steady')

def lab():
    """The systems lab: a research institute with glass bands and fins, its test hall, a lab block with a big dish."""
    t = 'advanced_lab'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = .010
    plinth(a, 0, -.08, 1.04, .9)
    # ---------------------------------------------------------------- the ground: paving, the drive, lawns
    a.box((.005, -.08, G + .001), (.980, .840, .004), 'lab_pave', bevel=0, role='ground')
    a.box((.22, .185, G + .0035), (.250, .350, .003), 'apron', bevel=0, role='ground')                      # the drive, worn darker
    for sx in (-1, 1): a.box((.22 + sx * .128, .185, G + .0042), (.006, .350, .003), 'stripe', bevel=0, role='ground')
    for j in range(5): a.box((.22, .055 + j * .066, G + .0046), (.007, .032, .003), 'stripe', bevel=0, role='ground')
    def bed(x0, x1, y0, y1, hedge):
        cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
        a.box((cx, cy, G + .007), (w, d, .014), 'hq_trim', bevel=.002, role='detail')
        a.box((cx, cy, G + .011), (w - .014, d - .014, .010), 'lab_lawn', bevel=0, role='detail')
        for (hx, hy, hw, hd) in hedge: a.box((hx, hy, G + .026), (hw, hd, .024), 'grass', bevel=.004, role='detail')
    bed(-.455, -.285, .135, .335, [(-.37, .318, .150, .018), (-.440, .225, .016, .150)])
    bed(-.185, .055, .135, .335, [(-.065, .318, .220, .018), (.040, .225, .016, .150)])
    bed(.385, .485, .045, .335, [(.470, .190, .016, .270)])
    a.box((-.235, .230, G + .0035), (.084, .260, .003), 'apron', bevel=0, role='ground')                    # the path to the entrance
    # ---------------------------------------------------------------- the institute
    x0, x1, y0, y1 = .018, .422, -.452, -.172
    z0 = .030
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    a.box((.22, -.228, .018), (.424, .462, .026), 'conc_d', bevel=.003)                                    # one plinth under it and the hall
    hall = .198
    lab_block(a, x0, x1, y0, y1, z0, 3, foot={0: hall + .045})
    deck = lab_roof(a, x0, x1, y0, y1, z0 + ST * 3)
    # the top floor: glass set back behind a terrace, a thin roof floating over it
    u0, u1, v0, v1 = x0 + .040, x1 - .076, y0 + .036, y1 - .042
    ucx, ucy, uw, ud = (u0 + u1) / 2, (v0 + v1) / 2, u1 - u0, v1 - v0
    a.box((ucx, ucy, deck + .012), (uw + .008, ud + .008, .026), 'lab_wall', bevel=0)
    a.box((ucx, ucy, deck + .058), (uw, ud, .069), 'hq_glass', bevel=0, role='shell')
    for k, (ang, L, mx, my) in enumerate(kit_sides(u0, u1, v0, v1)):
        s, c = math.sin(ang), math.cos(ang); n = int(round(L / .05))
        for i in range(n + 1):
            u = i * L / n - L / 2
            a.obox(mx + c * u, my - s * u, deck + .022, deck + .093, .0050, .007, ang, 'hq_frame', bevel=0, role='detail')
            near_only(a, len(a.parts) - 1)
    zr = deck + .092
    a.box((ucx, ucy, zr + .008), (uw + .062, ud + .060, .016), 'lab_fin', bevel=.003)
    a.box((ucx, ucy, zr + .0175), (uw + .036, ud + .034, .005), 'lab_deck', bevel=0)
    top = zr + .020
    for (px, py) in ((u0 - .022, v0 - .020), (u1 + .022, v0 - .020), (u0 - .022, v1 + .020), (u1 + .022, v1 + .020)):
        a.beam((px, py, deck), (px, py, zr + .004), .0034, 'lab_fin', segs=6)
    emblem(a, ucx + .045, ucy + .012, top, .135)
    kit_ac(a, u0 + .048, ucy + .044, top, .060, .048); kit_ac(a, u0 + .048, ucy - .044, top, .060, .048)
    a.box((u0 + .098, ucy, top + .010), (.020, .128, .016), 'siding', bevel=0, role='detail')               # their duct
    # the stair tower: solid, with one tall slot of glass
    sx0, sx1, sy0, sy1 = x1 - .072, x1 + .008, y0 - .008, y0 + .092
    st = z0 + ST * 3 + .150
    a.box(((sx0 + sx1) / 2, (sy0 + sy1) / 2, (z0 - .012 + st) / 2), (sx1 - sx0, sy1 - sy0, st - z0 + .012), 'lab_wall', bevel=.003)
    for (ang, X, Y) in ((math.pi / 2, sx1, (sy0 + sy1) / 2), (math.pi, (sx0 + sx1) / 2, sy0)):
        s, c = math.sin(ang), math.cos(ang)
        a.obox(X + s * .001, Y + c * .001, z0 + .100, st - .026, .030, .007, ang, 'hq_frame', bevel=0, role='detail')
        a.obox(X + s * .003, Y + c * .003, z0 + .104, st - .030, .022, .007, ang, 'hq_glass', bevel=0, role='glass')
        for j in range(1, 6): a.obox(X + s * .004, Y + c * .004, z0 + .104 + j * .055, z0 + .108 + j * .055, .024, .008, ang, 'hq_frame', bevel=0, role='detail')
    a.box((sx1 + .004, (sy0 + sy1) / 2, z0 + .038), (.008, .040, .084), 'door', bevel=0, role='detail')
    a.box((sx1 + .020, (sy0 + sy1) / 2, z0 + .087), (.046, .062, .007), 'lab_fin', bevel=0, role='detail')
    a.box(((sx0 + sx1) / 2, (sy0 + sy1) / 2, st + .004), (sx1 - sx0 + .014, sy1 - sy0 + .014, .010), 'lab_fin', bevel=.002)
    a.cyl(((sx0 + sx1) / 2 + .012, sy0 + .030, st + .008), 'z', .0032, .0016, .120, 'dark', segs=5, bevel=0, role='tall')
    lab_rail(a, [(x0 + .014, y1 - .014), (x1 - .014, y1 - .014), (x1 - .014, sy1 + .012)], deck + .018, .026, .10, closed=False)
    # ---------------------------------------------------------------- the test hall, the roller door in its front
    hx0, hx1, hy0, hy1 = x0, x1, y1, .005
    hcx, hcy, hw, hd = (hx0 + hx1) / 2, (hy0 + hy1) / 2, hx1 - hx0, hy1 - hy0
    a.box((hcx, hcy, (z0 + hall) / 2 - .006), (hw, hd, hall - z0 + .012), 'lab_clad', bevel=.002)
    for x in (hx0 + .010, .080, .360, hx1 - .010): a.box((x, hy1 + .002, hall / 2 + .010), (.022, .020, hall - .020), 'lab_wall', bevel=.002)   # piers
    for y in (hy0 + .060, hy0 + .118): a.box((hx1 + .002, y, hall / 2 + .010), (.018, .018, hall - .020), 'lab_wall', bevel=.002)
    a.box((.22, hy1 + .003, hall - .024), (.262, .010, .030), 'hq_frame', bevel=0, role='detail')           # the light over the door
    a.box((.22, hy1 + .005, hall - .024), (.250, .010, .021), 'hq_glass', bevel=0, role='glass')
    for i in range(7): a.box((.22 + (i - 3) * .036, hy1 + .007, hall - .024), (.004, .010, .024), 'hq_frame', bevel=0, role='detail')
    for (y) in (hy0 + .030, hy0 + .089): kit_window(a, hx1, y, .130, math.pi / 2, .036, .050)
    a.box((hx1 + .004, hy0 + .148, .058), (.008, .034, .080), 'door', bevel=0, role='detail')
    roller_door(a, .22, .005, .24, .12)
    a.box((.22, .010, .147), (.262, .014, .010), 'lab_wall', bevel=0)
    for sx in (-1, 1): kit_window(a, .22 + sx * .171, hy1, .100, 0., .026, .060, cross=False)
    hdeck = lab_roof(a, hx0, hx1, hy0, hy1, hall, .020)
    for j, y in enumerate((-.128, -.070, -.012 - .030)):                      # rows of solar panels
        if j == 2: y = -.030
        for i in range(5):
            x = hx0 + .064 + i * .072
            a.rbox((x, y, hdeck + .017), (.064, .042, .005), (.42, 0, 0), 'lab_solar', role='detail')
            a.rbox((x, y - .001, hdeck + .0145), (.068, .046, .004), (.42, 0, 0), 'hq_rib', role='detail', near=True)
        a.box((hx0 + .208, y - .014, hdeck + .010), (.340, .004, .020), 'steel', bevel=0, role='detail')
    # ---------------------------------------------------------------- the lab block, the dish and the stacks on it
    bx0, bx1, by0, by1 = -.458, -.142, -.458, .010
    bcx, bcy = (bx0 + bx1) / 2, (by0 + by1) / 2
    a.box((-.30, -.19, .018), (.336, .556, .026), 'conc_d', bevel=.003)
    lab_block(a, bx0, bx1, by0, by1, z0, 2, step=.092)
    bdeck = lab_roof(a, bx0, bx1, by0, by1, z0 + ST * 2)
    n0 = len(a.parts)
    lab_dish(a, bcx, -.130, bdeck, .128, -.62, .86)
    dish = (n0 + 2, len(a.parts))                                             # all but its pedestal: what falls
    a.box((bcx + .010, -.405, bdeck + .020), (.230, .060, .040), 'siding', bevel=.003)                      # the fume plenum and its stacks
    for i in range(5):
        x = bcx - .080 + i * .045
        a.lathe([(0, .036), (.0145, .036), (.0145, .044), (.0112, .048), (.0100, .152), (.0132, .152), (.0132, .162), (.0085, .162), (.0085, .154), (0, .154)],
                'z', 'siding', segs=10, center=(x, -.405, bdeck), role='tall')
    for x in (bcx - .048, bcx + .048): kit_ac(a, x, -.320, bdeck, .078, .066)                               # under the client's turning fans
    a.box((bcx, -.362, bdeck + .012), (.016, .050, .016), 'siding', bevel=0, role='detail')
    lab_rail(a, kit_square(bcx, bcy, bx1 - bx0 - .030, by1 - by0 - .030), bdeck + .018, .022, .11)
    # the entrance: a glazed porch, a white canopy on slim posts, steps
    ex = -.235
    a.box((ex, .042, .024), (.150, .092, .014), 'hq_trim', bevel=.002)
    a.box((ex, .018, .078), (.112, .030, .100), 'hq_glass', bevel=0, role='glass')
    for i in range(5): a.box((ex + (i - 2) * .027, .034, .078), (.0045, .005, .100), 'hq_frame', bevel=0, role='detail')
    a.box((ex, .034, .098), (.112, .005, .0045), 'hq_frame', bevel=0, role='detail')
    a.box((ex, .046, .134), (.164, .092, .012), 'lab_fin', bevel=.002)
    for sx in (-1, 1): a.beam((ex + sx * .070, .082, .028), (ex + sx * .070, .082, .130), .0036, 'lab_fin', segs=6)
    a.mark(ex, .093, .134, .13, .010, .004)
    # the cryogenic tank beside it, on legs in a kerb, piped to the wall
    tx, ty = -.405, .048
    a.box((tx, ty, .020), (.094, .070, .018), 'hq_trim', bevel=.002)
    a.lathe([(0, .044), (.018, .046), (.027, .056), (.027, .176), (.018, .187), (0, .190)], 'z', 'radome', segs=16, center=(tx, ty, 0))
    for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)): a.beam((tx + u * .018, ty + v * .018, .026), (tx + u * .018, ty + v * .018, .064), .0034, 'hq_frame', segs=4)
    for z in (.080, .150): a.cyl((tx, ty, z), 'z', .0282, .0282, .005, 'hq_rib', segs=16, bevel=0, role='detail')
    a.beam((tx + .012, ty, .044), (tx + .040, ty, .044), .0036, 'steel', segs=5); a.beam((tx + .040, ty, .044), (tx + .040, .008, .044), .0036, 'steel', segs=5)
    # ---------------------------------------------------------------- the glazed bridge
    gy0, gy1, gz = -.350, -.270, z0 + ST
    gcy = (gy0 + gy1) / 2; gx0, gx1 = bx1 - .004, x0 + .004; gcx = (gx0 + gx1) / 2; gl = gx1 - gx0
    a.box((gcx, gcy, gz + .004), (gl, .092, .016), 'lab_fin', bevel=0)
    a.box((gcx, gcy, gz + .054), (gl, .076, .086), 'hq_glass', bevel=0, role='shell')
    a.box((gcx, gcy, gz + .102), (gl, .092, .014), 'lab_fin', bevel=0)
    for i in range(5):
        x = gx0 + (i + .5) * gl / 5
        for sy in (-1, 1): a.box((x, gcy + sy * .039, gz + .054), (.005, .006, .090), 'hq_frame', bevel=0, role='detail')
    for sy in (-1, 1): a.box((gcx, gcy + sy * .039, gz + .036), (gl, .005, .004), 'hq_frame', bevel=0, role='detail')
    # ---------------------------------------------------------------- small things and records
    for (x, y) in ((-.300, .330), (.075, .330), (.372, .330)):                # slim path lamps
        a.beam((x, y, G), (x, y, .105), .0030, 'hq_frame', segs=5, role='steady')
        a.box((x, y, .108), (.020, .020, .006), 'lab_fin', bevel=0, role='detail'); a.box((x, y, .104), (.012, .012, .004), 'lamp', bevel=0, role='detail')
    for sx in (-1, 1): a.cyl((.22 + sx * .142, .030, G), 'z', .0052, .0046, .030, 'hazard', segs=8, bevel=0, role='detail')
    floodlight(a, .478, -.490, .40, role='steady')
    a.box((.460, -.300, G + .030), (.050, .080, .060), 'siding', bevel=.003, role='detail')                 # transformer cabinet at the side
    a.wall(.22, -.23, .43, .47); a.wall(-.30, -.19, .34, .56)
    a.mark(.22, .016, .162, .22, .012, .005)
    a.flag(.42, .29, .42)

    # ================================================================ damage
    from se_buildkit import Blast
    itop = z0 + ST * 3
    a.blast_override = {
        1: [Blast((x1 - .03, y1 - .03, itop + .01), .105, .13), Blast((bx0 + .03, by0 + .05, bdeck - .01), .090, .10),
            Blast((hx0 + .04, hy1 - .02, hall), .070, .07), Blast((bx1 - .02, by1 - .06, bdeck - .02), .060, .07)],
        2: [Blast((x0 + .05, y0 + .06, itop - .04), .185, .26, collapse=True), Blast((x1 - .03, y1 - .03, itop), .125, .16),
            Blast((bx0 + .05, by0 + .09, bdeck - .03), .170, .20, collapse=True), Blast((hx0 + .05, hy1 - .03, hall), .105, .12),
            Blast((gcx, gcy, gz + .06), .085, .11), Blast((bx1 - .03, by1 - .06, bdeck - .02), .085, .11), Blast((-.36, .26, .02), .07, .05)]}

    def bowl(b, x, y, z, v, k=1.):
        """The dish off its pedestal: the scorched bowl and two bent struts."""
        b.new_pid(); r = .128 * k
        b.a.lathe([(p * r, q * r) for p, q in LAB_BOWL[0] + LAB_BOWL[1]], v, 'radome~1', segs=12 if b.lod else 24, center=(x, y, z))
        for (dx, dy, dz) in ((.05, .06, .05), (-.07, .04, .03)):
            b.new_pid(); b.a.beam((x + v[0] * r * .5, y + v[1] * r * .5, z + v[2] * r * .5), (x + dx + v[0] * r, y + dy + v[1] * r, z + dz + v[2] * r * .5), .0026, 'hq_frame', segs=4)

    def drop(b, lo, hi):
        dead = [f for f in b.a.bm.faces if lo <= f[b.a.pidl] < hi]
        if dead: bmesh.ops.delete(b.a.bm, geom=dead, context='FACES')

    def hurt(b, stage):

        if stage == 1: return
        drop(b, *dish)
        kit_clear(b, bx0 + .05, by0 + .09, .075, bdeck + .035)                # the stacks over the hole went with the roof
        bowl(b, bcx + .040, -.105, bdeck + .070, (.52, .62, .50))
        b.slab(x0 + .10, y0 + .11, z0 + ST * 2 + .02, .17, .15, .012, .55, .5, 'lab_deck~1')
        b.slab(-.062, gcy, .060, .115, .085, .012, .5, 1.57, 'lab_fin~1')      # the bridge lies in the passage
        b.new_pid(); b.heap(-.062, gcy, .060, .080, .045, ['lab_wall~1', 'rubble', 'hq_trim'], 8)
    a.damage_extra = hurt

    def ruin(b):
        """s3: the stair tower's corner still stands with two broken walls, the lab block's back corner, the roofs on the
        mounds, the dish face down on the forecourt."""
        A = b.a
        for p in a.info:                                                      # the panes of the glass bands
            if p is not None and p.key == 'hq_glass': drop(b, p.idx, p.idx + 1)
        dead = [f for f in A.bm.faces if (lambda q: abs(q.x) > .53 or not -.55 < q.y < .39)(f.calc_center_median())]
        if dead: bmesh.ops.delete(A.bm, geom=dead, context='FACES')            # a pole that fell off the lot
        def wall(pts, axis, p, key, th=.016): b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        def stubs(X0, X1, Y0, Y1, key, sides, lo=.030, hi=.095):              # knee-high broken walls round a hall
            for (axis, u0, u1, p) in [(('x', Y0, Y1, X0), ('x', Y0, Y1, X1 - .014), ('y', X0, X1, Y0), ('y', X0, X1, Y1 - .014))[q] for q in sides]:
                n = max(4, int((u1 - u0) / .045))
                wall([(u0, G), (u1, G)] + [(u1 - (u1 - u0) * i / n, G + lo + (hi - lo) * ((i * 5 + int(p * 97)) % 7) / 6) for i in range(n + 1)], axis, p, key, .014)
        for p in a.info:                                                      # the ground floor's solid sill courses: mounds between stubs instead
            if p is not None and p.key == 'lab_wall' and p.role == 'shell' and p.size.z < .045 and p.lo.z < .05: drop(b, p.idx, p.idx + 1)
            if p is not None and p.key == 'lab_fin' and p.role in ('shell', 'detail') and p.size.z < .008 and p.lo.z < .08: drop(b, p.idx, p.idx + 1)
        for p in a.info:                                                      # the hall's metal skin is gone: its concrete stands, the crushed shutter lies in front
            if p is not None and p.key == 'lab_clad' and p.size.x > .3: drop(b, p.idx, p.idx + 1)
        stubs(hx0, hx1, hy0, hy1, 'lab_wall~1', (0, 1), .05, .16); stubs(hx0, .094, hy0, hy1, 'lab_wall~1', (3,), .05, .13); stubs(.346, hx1, hy0, hy1, 'lab_wall~1', (3,), .06, .15)
        for (u, z, tilt) in ((-.050, .036, .22), (.052, .030, -.18)):         # two bent halves with their ribs, the frame's head across them
            b.slab(.225 + u * .3, .085 + u, z, .225, .100, .006, tilt, .12, 'sidingd~1')
            for j in range(3): b.slab(.225 + u * .3, .085 + u + (j - 1) * .030, z + .006 + (j - 1) * .030 * math.sin(tilt), .222, .005, .005, tilt, .12, 'siding~1')
        b.slab(.200, .125, .050, .270, .014, .014, .1, -.35, 'hazard~1')
        stubs(x0, x1, y0, y1, 'lab_wall~1', (0,)); stubs(bx0, bx1, by0, by1, 'lab_wall~1', (1, 3))
        b.new_pid(); b.heap(cx, cy, .215, .150, .145, ['lab_wall~1', 'lab_wall~2', 'rubble', 'lab_fin~1', 'hq_trim'], 30)
        b.new_pid(); b.heap(hcx - .06, .02, .16, .09, .055, ['lab_wall~1', 'rubble', 'hq_frame'], 12)
        b.new_pid(); b.heap(bcx, bcy, .165, .245, .110, ['lab_wall~1', 'rubble', 'lab_fin~1', 'lab_wall~2'], 24)
        H = .345
        wall([(x1, G), (x1 - .40, G), (x1 - .38, .05), (x1 - .31, .08), (x1 - .29, .125), (x1 - .225, .145), (x1 - .218, .255), (x1 - .156, .275), (x1 - .150, H), (x1, H + .03)], 'y', y0, 'lab_wall~1')
        wall([(y0, G), (y0 + .27, G), (y0 + .25, .06), (y0 + .21, .12), (y0 + .195, .145), (y0 + .192, .25), (y0 + .152, .275), (y0 + .147, H), (y0, H + .03)], 'x', x1 - .016, 'lab_wall~1')
        for f, (nx, ny) in enumerate(((3, 2), (2, 2), (1, 1))):               # the burnt-out glass bands in them
            z = z0 + ST * f + .069
            b.new_pid(); A.box((x1 - .080 - nx * .034, y0 + .008, z), (nx * .068, .022, .058), 'interior', bevel=0)
            b.new_pid(); A.box((x1 - .008, y0 + .100 + ny * .022, z), (.022, ny * .044, .058), 'interior', bevel=0)
            for i in range(nx): b.new_pid(); A.box((x1 - .080 - i * .068, y0 + .008, z), (.010, .028, .064), 'lab_fin~1', bevel=0)
        b.new_pid(); A.box((x1 - .032, y0 + .042, (G + H + .05) / 2), (.078, .098, H + .05), 'lab_wall~1', bevel=0)     # the stair tower
        b.new_pid(); A.box((x1 + .008, y0 + .042, .240), (.004, .024, .24), 'interior', bevel=0)
        wall([(bx0, G), (bx0 + .20, G), (bx0 + .18, .08), (bx0 + .12, .13), (bx0 + .09, .20), (bx0, .225)], 'y', by0, 'lab_wall~1')
        wall([(by0, G), (by0 + .30, G), (by0 + .27, .07), (by0 + .19, .11), (by0 + .15, .19), (by0 + .06, .21), (by0, .225)], 'x', bx0, 'lab_wall~1')
        b.new_pid(); A.box((bx0 + .008, by0 + .11, z0 + .069), (.022, .17, .056), 'interior', bevel=0)
        b.new_pid(); A.box((bx0 + .080, by0 + .008, z0 + .069), (.110, .022, .056), 'interior', bevel=0)
        for (x, y, z, w, d, tilt, yaw, key) in ((cx - .07, cy + .02, .150, .22, .17, .34, .3, 'lab_deck~1'), (cx + .04, cy - .02, .185, .15, .13, -.40, 1.2, 'lab_fin~1'),
                                                (hcx + .06, -.06, .115, .20, .13, .42, .1, 'lab_deck~1'), (hcx - .11, -.02, .085, .14, .11, -.35, .8, 'lab_deck~1'),
                                                (bcx + .02, bcy + .09, .110, .21, .15, -.30, .4, 'lab_deck~1'), (bcx + .03, bcy - .09, .120, .16, .14, .36, 1.1, 'lab_fin~1'),
                                                (-.062, gcy, .050, .12, .08, .4, 1.5, 'lab_fin~1')):
            b.slab(x, y, z, w, d, .012, tilt, yaw, key)
        if not b.lod:
            for k in range(7):
                ang = k * .9 + .4
                b.column(cx + math.cos(ang) * .14, cy + math.sin(ang) * .10, .05, .18 + (k % 3) * .05, .6 if k % 2 else 0, ang)
                if k < 4: b.column(bcx + math.cos(ang) * .10, bcy + math.sin(ang) * .16, .04, .14 + (k % 3) * .03, .6 if k % 2 else 0, ang)
        bowl(b, -.215, .165, .100, (.30, .25, -.92))
    a.ruin_extra = ruin
    return finish(a)
