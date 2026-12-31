# Shattered Empires — the energy generator (Bld_power_plant). Run by build_buildings.py in its own namespace after the base kit.
#
# 2026-12-30, base kit round (docs/art/BASE_KIT.md): a power station of the old kind.
#   turbine hall   brick between concrete piers, tall arched windows, gable ends that rise above the dark roof, a glazed ridge
#   boiler house   behind it, one step higher: louvres, a flat roof with the deaerator, vents and the roof sign
#   chimneys       two, on a flue house beside it, fed by ducts; bands, a gallery, ladders
#   coolers        three cells in a concrete frame with louvres, a fan stack on each (the client turns the fans)
#   switchyard     three transformers between blast walls, a portal, lines from the hall's wall, a fence
# Client: CityRenderer.Activity.cs PowerPlantFans (the coolers' fans).

from mathutils import Vector

PAL.update({
    'gen_roof': ((.43, .43, .42), SHEET), 'gen_porc': ((.46, .27, .19), PLAIN), 'gen_red': ((.58, .25, .19), CONCRETE), 'gen_tank': ((.55, .60, .60), SHEET), 'gen_soot': ((.17, .16, .15), CONCRETE),
})
finalize_palette()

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

def gen_window(a, *args, **kw):
    """kit_window; its glazing bars only in the full model."""
    n0 = len(a.parts); kit_window(a, *args, **kw)
    if len(a.parts) - n0 == 5: near_only(a, n0 + 2, n0 + 4)

def gen_arch(a, x, y, z0, ang, w, h, key='hq_glass'):
    """A tall round-headed window in a concrete surround, on a wall that faces ang (a multiple of 90 degrees)."""
    s, c = math.sin(ang), math.cos(ang)
    flat = abs(c) > .5                                                         # faces +-Y: drawn in (x, z), else in (y, z)
    u0, at, out = (x, y, c) if flat else (y, x, s)
    def pane(ww, z_a, hh, d0, d1, k, role=None):
        r = ww / 2
        pts = [(u0 - r, z_a), (u0 + r, z_a)] + [(u0 + r * math.cos(t), z_a + hh - r + r * math.sin(t)) for t in [math.pi * j / 6 for j in range(7)]]
        a.prism(pts, 'y' if flat else 'x', min(at + out * d0, at + out * d1), max(at + out * d0, at + out * d1), k, bevel=0, role=role)
    pane(w + .010, z0 - .004, h + .009, -.004, .005, 'hq_trim')
    pane(w, z0, h, .0, .0075, key, 'glass')
    n0 = len(a.parts)
    for u in (-w / 6, w / 6): a.obox(x + c * u + s * .007, y - s * u + c * .007, z0, z0 + h - w * .14, .0032, .005, ang, 'hq_frame', bevel=0, role='detail')
    for f in (.30, .56, .80): a.obox(x + s * .007, y + c * .007, z0 + h * f, z0 + h * f + .0036, w, .005, ang, 'hq_frame', bevel=0, role='detail')
    near_only(a, n0)
    a.obox(x + s * .006, y + c * .006, z0 - .012, z0 - .003, w + .026, .018, ang, 'hq_trim', bevel=0, role='detail')

def gen_insulator(a, p0, p1, r=.0070, n=4):
    """A string of brown porcelain sheds from p0 to p1."""
    a.beam(p0, p1, r * .45, 'gen_porc', segs=5, role='detail')
    for k in range(n):
        f = (k + .5) / n; q = tuple(p0[i] + (p1[i] - p0[i]) * f for i in range(3))
        d = tuple(p1[i] - p0[i] for i in range(3)); L = math.sqrt(sum(v * v for v in d))
        a.cyl(q, tuple(v / L for v in d), r, r * .8, .0034, 'gen_porc', segs=6, bevel=0, role='detail'); near_only(a, len(a.parts) - 1)

def gen_chimney(a, x, y, z, top, r0, r1):
    """A concrete chimney on a stepped octagonal foot: red bands at the head, a gallery, a ladder."""
    rad = lambda h: r0 + (r1 - r0) * (h - z) / (top - z)
    a.prism(polygon(x, y, r0 * 1.62, 8, math.pi / 8), 'z', z, z + .022, 'hq_trim', bevel=.002)
    a.prism(polygon(x, y, r0 * 1.36, 8, math.pi / 8), 'z', z + .020, z + .058, 'hq_wall', bevel=0, inset=(.90, .90))
    a.lathe([(0, z + .05), (rad(z + .05), z + .05), (rad(top), top - .008), (rad(top) + .0036, top - .008), (rad(top) + .0036, top), (rad(top) * .84, top), (rad(top) * .84, top - .036), (0, top - .036)],
            'z', 'hq_wall', segs=16, center=(x, y, 0), role='shell')
    a.lathe([(0, top - .034), (rad(top) * .90, top - .034), (rad(top) * .90, top + .005), (rad(top) * .74, top + .005), (rad(top) * .74, top - .030), (0, top - .030)],
            'z', 'gen_soot', segs=16, center=(x, y, 0), role='shell')                                        # the sooty inner pipe stands a little proud
    for (h0, h1) in ((top - .046, top - .014), (top - .112, top - .080)):
        a.lathe([(rad(h0) - .004, h0), (rad(h0) + .0014, h0), (rad(h1) + .0014, h1), (rad(h1) - .004, h1)], 'z', 'gen_red', segs=16, center=(x, y, 0), role='shell')
    a.cyl((x, y, top - .0135), 'z', rad(top) * .75, rad(top) * .75, .0030, 'slit', segs=16, bevel=0, role='shell')   # the dark mouth, over the band's closed end
    zg = top - .175; rg = rad(zg)
    a.cyl((x, y, zg), 'z', rg + .020, rg + .020, .005, 'steel', segs=12, bevel=0, role='gallery')
    n0 = len(a.parts)
    ring = [(x + math.cos(k * math.tau / 8) * (rg + .018), y + math.sin(k * math.tau / 8) * (rg + .018)) for k in range(8)]
    for k in range(8):
        p, q = ring[k], ring[(k + 1) % 8]
        a.beam((p[0], p[1], zg + .024), (q[0], q[1], zg + .024), .0017, 'steel', segs=3, role='gallery')
        a.beam((p[0], p[1], zg), (p[0], p[1], zg + .024), .0015, 'steel', segs=3, role='gallery')
    m = int((zg - z - .06) / .036)
    for j in range(m):
        h = z + .065 + j * .036; rr = rad(h) + .005
        a.beam((x + rr, y - .008, h), (x + rr, y + .008, h), .0013, 'steel', segs=3, role='gallery')
    near_only(a, n0)
    k = 4                                                                      # its stiles, in short lengths
    for j in range(k):
        h0, h1 = z + .055 + (zg - z - .055) * j / k, z + .055 + (zg - z - .055) * (j + 1) / k
        for u in (-.008, .008): a.beam((x + rad(h0) + .005, y + u, h0), (x + rad(h1) + .005, y + u, h1), .0017, 'steel', segs=3, role='gallery')

def generator():
    """The power station: turbine hall, boiler house, two chimneys, three coolers, a switchyard."""
    t = 'power_plant'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = .010
    plinth(a, 0, -.08, 1.0, .9)
    a.box((0, -.08, G + .001), (.950, .850, .004), 'hq_yard', bevel=0, role='ground')
    a.box((.045, .205, G + .0035), (.180, .320, .003), 'apron', bevel=0, role='ground')                     # the lane to the turbine door
    for sx in (-1, 1): a.box((.045 + sx * .092, .205, G + .0045), (.005, .320, .003), 'stripe', bevel=0, role='ground')
    # ---------------------------------------------------------------- the turbine hall
    x0, x1, y0, y1 = -.458, .082, -.210, .034
    cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
    eave, ridge = .272, .336
    a.box((-.188, -.220, .022), (.556, .528, .034), 'hq_trim', bevel=.003)                                  # one plinth under hall, boiler house and flues
    a.box((cx, cy, .038 + (eave - .038) / 2), (w, d, eave - .038), 'brickr', bevel=0)
    n = 5; bay = w / n
    for i in range(n + 1):
        x = min(max(x0 + i * bay, x0 + .010), x1 - .010)
        a.box((x, y1 + .004, .038 + (eave - .030) / 2), (.022, .022, eave - .030), 'hq_wall', bevel=0)
        a.box((x, y1 + .005, .046), (.032, .030, .022), 'hq_trim', bevel=0, role='detail')
    a.box((cx, y1 + .004, .240), (w, .012, .010), 'hq_trim', bevel=0)
    a.box((cx, y1 + .005, eave - .002), (w + .012, .020, .014), 'hq_trim', bevel=.002)                      # the cornice, a gutter on it
    a.box((cx, y1 + .010, eave + .008), (w + .006, .012, .008), 'sidingd', bevel=0)
    for i in range(n - 1): gen_arch(a, x0 + (i + .5) * bay, y1, .072, 0., .056, .150)
    xd = x0 + (n - .5) * bay
    for (x, s) in ((x0, -1), (x1, 1)):                                        # the gable ends rise above the roof, coping on their slopes
        ya, yb = y0, y1 + .008
        a.prism([(ya, .038), (yb, .038), (yb, eave + .024), (cy, ridge + .030), (ya, eave + .024)], 'x', x - .008, x + .008, 'brickr', bevel=0)
        for (p, q) in (((yb + .004, eave + .022), (cy, ridge + .028)), ((ya, eave + .022), (cy, ridge + .028))):
            a.prism([p, q, (q[0], q[1] + .010), (p[0], p[1] + .010)], 'x', x - .013, x + .013, 'hq_trim', bevel=0)
        for y in (ya + .012, cy, yb - .012): a.box((x + s * .008, y, .038 + (eave - .038) / 2), (.014, .022, eave - .038), 'hq_wall', bevel=0)
        a.box((x + s * .006, cy, eave - .002), (.016, d + .008, .012), 'hq_trim', bevel=0)
        for y in ((ya + cy) / 2 + .004, (yb + cy) / 2 - .004): gen_arch(a, x + s * .008, y, .072, s * math.pi / 2, .054, .150)
        a.cyl((x + s * .007, cy, ridge - .026), 'x' if s > 0 else (-1, 0, 0), .017, .017, .005, 'hq_trim', segs=14, bevel=0, role='detail')   # a round vent
        a.cyl((x + s * .009, cy, ridge - .026), 'x' if s > 0 else (-1, 0, 0), .012, .012, .005, 'grille', segs=12, bevel=0, role='detail')
    slope = (ridge - eave) / (d / 2 + .006); tilt = math.atan(slope); on_roof = lambda v: ridge - abs(v) * slope
    a.prism([(y0, eave), (y1 + .006, eave), (cy + .003, ridge)], 'x', x0 + .008, x1 - .008, 'gen_roof', bevel=0)
    L = math.hypot(d / 2, ridge - eave)
    for i in range(1, 9):
        x = x0 + i * w / 9
        for s in (-1, 1): a.rbox((x, cy + s * d / 4, on_roof(d / 4) + .002), (.005, L, .005), (-s * tilt, 0, 0), 'gen_roof', role='detail'); near_only(a, len(a.parts) - 1)
    mx0, mx1 = x0 + .060, x1 - .060                                           # the glazed ridge
    a.box(((mx0 + mx1) / 2, cy, ridge + .008), (mx1 - mx0, .066, .034), 'hq_glass', bevel=0, role='shell')
    for i in range(11):
        x = mx0 + i * (mx1 - mx0) / 10; a.box((x, cy, ridge + .008), (.006, .071, .034), 'sidingd', bevel=0, role='detail')
    a.prism([(cy - .042, ridge + .024), (cy + .042, ridge + .024), (cy, ridge + .042)], 'x', mx0 - .008, mx1 + .008, 'gen_roof', bevel=0)
    a.box(((mx0 + mx1) / 2, cy, ridge + .043), (mx1 - mx0 + .018, .012, .006), 'sidingd', bevel=0)
    n0 = len(a.parts); roller_door(a, xd, y1 + .006, .066, .150); kit_lift(a, n0, .004)                      # the machine door in the last bay
    a.box((xd, y1 + .034, .016), (.100, .050, .014), 'hq_trim', bevel=0, role='detail')
    a.mark(xd, y1 + .018, .222, .066, .013, .005)
    # ---------------------------------------------------------------- the boiler house
    bx0, bx1, by0, by1 = -.458, -.070, -.474, -.214
    bcx, bcy, bw, bd, bh = (bx0 + bx1) / 2, (by0 + by1) / 2, bx1 - bx0, by1 - by0, .440
    a.box((bcx, bcy, .038 + (bh - .038) / 2), (bw, bd, bh - .038), 'brickr', bevel=0)
    for z in (.168, .312): a.box((bcx, bcy, z), (bw + .012, bd + .012, .012), 'hq_trim', bevel=0)
    for k, (ang, Ls, mx, my) in enumerate(kit_sides(bx0, bx1, by0, by1)):
        s, c = math.sin(ang), math.cos(ang); m = 3 if k < 2 else 2; b_ = Ls / m
        lo = .330 if k == 0 else .038
        for i in range(m + 1):
            u = min(max(i * b_ - Ls / 2, -Ls / 2 + .010), Ls / 2 - .010)
            a.obox(mx + c * u + s * .004, my - s * u + c * .004, lo, bh, .024, .020, ang, 'hq_wall', bevel=0)
        for i in range(m):
            u = (i + .5) * b_ - Ls / 2; X, Y = mx + c * u, my - s * u
            a.obox(X + s * .002, Y + c * .002, .338, .418, b_ - .056, .006, ang, 'hq_frame', bevel=0, role='detail')          # louvres under the roof
            for j in range(3): a.obox(X + s * .006, Y + c * .006, .344 + j * .025, .358 + j * .025, b_ - .060, .008, ang, 'siding', bevel=0, role='detail')
            if k == 0: continue
            gen_window(a, X, Y, .240, ang, .062, .092)
            if k == 2 or k == 1 and i != 1: continue
            gen_window(a, X, Y, .104, ang, .062, .078)
    for x in (bcx - bw / 3, bcx + bw / 3):                                    # coal and ash doors in the back
        a.box((x, by0 - .003, .086), (.064, .008, .096), 'sidingd', bevel=0)
        for j in range(5): a.box((x, by0 - .008, .050 + j * .018), (.056, .004, .004), 'siding', bevel=0, role='detail')
        a.box((x, by0 - .006, .138), (.078, .014, .008), 'hazard', bevel=0, role='detail')
    deck = kit_flat_roof(a, bx0, bx1, by0, by1, bh, .028)
    emblem(a, bx0 + .108, bcy + .004, deck + .001, .140)
    a.cyl((bx0 + .215, by1 - .062, deck + .040), 'x', .030, .030, .150, 'gen_tank', segs=14, bevel=.003)      # the deaerator on its saddles
    for x in (bx0 + .245, bx0 + .335):
        a.box((x, by1 - .062, deck + .014), (.012, .050, .030), 'hq_trim', bevel=0, role='detail')
        a.cyl((x, by1 - .062, deck + .068), 'z', .006, .006, .030, 'steel', segs=6, bevel=0, role='detail')
    a.beam((bx0 + .290, by1 - .062, deck + .012), (bx0 + .290, by0 + .070, deck + .012), .0075, 'gen_tank', segs=6)
    for x in (bx0 + .235, bx0 + .300):                                        # roof ventilators
        a.lathe([(0, 0), (.022, 0), (.022, .034), (.030, .040), (.030, .058), (.014, .070), (0, .070)], 'z', 'gen_tank', segs=12, center=(x, by0 + .062, deck))
    a.box((bx1 - .040, by0 + .050, deck + .028), (.050, .060, .056), 'brickr', bevel=0)                       # the stair head
    a.box((bx1 - .040, by0 + .050, deck + .059), (.062, .072, .008), 'hq_trim', bevel=0)
    a.box((bx1 - .040, by0 + .082, deck + .026), (.026, .005, .046), 'door', bevel=0, role='detail')
    # ---------------------------------------------------------------- the flue house and the chimneys
    fx0, fx1 = -.066, .082
    fcx = (fx0 + fx1) / 2
    a.box((fcx, bcy, .038 + .071), (fx1 - fx0, bd, .142), 'brickr', bevel=0)
    for y in (by0 + .010, bcy, by1 - .010): a.box((fx1 + .003, y, .108), (.020, .022, .140), 'hq_wall', bevel=0)
    a.box((fx1 - .010, by0 - .003, .108), (.022, .020, .140), 'hq_wall', bevel=0)
    for y in (bcy - .062, bcy + .062):
        a.box((fx1 + .002, y, .104), (.006, .070, .070), 'hq_frame', bevel=0, role='detail')
        for j in range(4): a.box((fx1 + .006, y, .078 + j * .017), (.008, .066, .008), 'siding', bevel=0, role='detail')
    gen_window(a, fcx, by0, .110, math.pi, .060, .060)
    fd = kit_flat_roof(a, fx0, fx1, by0, by1, .180, .016)
    chimneys = ((.014, by0 + .068, .745), (.014, by1 - .064, .700))
    for (x, y, top) in chimneys:
        gen_chimney(a, x, y, fd - .002, top, .037, .025)
        a.box(((bx1 + x) / 2 - .004, y, .330), (x - bx1 - .014, .046, .050), 'gen_tank', bevel=0)              # the flue from the boilers
        for q in (.25, .75): a.box((bx1 + (x - bx1 - .030) * q, y, .330), (.006, .052, .056), 'sidingd', bevel=0, role='detail')
        a.smoke(x, y, top + .02, False, .42)
    # ---------------------------------------------------------------- the pipe rack to the coolers
    for y in (-.270, -.030):
        for x in (.108, .164): a.beam((x, y, G), (x, y, .172), .0050, 'hq_frame', segs=4, role='steady')
        a.beam((.092, y, .158), (.180, y, .158), .0045, 'hq_frame', segs=4, role='steady')
        for (dy, r) in ((-.020, .0130), (.014, .0105)):
            a.beam((x1 - .004, y + dy, .162 + r), (.208, y + dy, .162 + r), r, 'gen_tank', segs=8)
            a.cyl((.150, y + dy, .162 + r), 'x', r + .003, r + .003, .006, 'hq_frame', segs=8, bevel=0, role='detail')
    # ---------------------------------------------------------------- the coolers
    qx0, qx1, qy0, qy1, qh = .200, .420, -.436, .136, .196
    qcx, qcy, qw, qd = (qx0 + qx1) / 2, (qy0 + qy1) / 2, qx1 - qx0, qy1 - qy0
    a.box((qcx, qcy, .024), (qw + .016, qd + .016, .036), 'hq_trim', bevel=.003)                            # the basin
    a.box((qcx, qcy, .040 + (qh - .040) / 2), (qw - .024, qd - .024, qh - .040), 'conc_d', bevel=0)
    a.box((qcx, qcy, qh - .012), (qw, qd, .040), 'hq_wall', bevel=.002)                                     # the deck beam
    a.box((qcx, qcy, qh + .011), (qw + .012, qd + .012, .008), 'hq_trim', bevel=0)
    for k, (ang, Ls, mx, my) in enumerate(kit_sides(qx0, qx1, qy0, qy1)):
        s, c = math.sin(ang), math.cos(ang); m = 2 if k < 2 else 6; b_ = Ls / m
        for i in range(m + 1):
            u = min(max(i * b_ - Ls / 2, -Ls / 2 + .010), Ls / 2 - .010); big = i % 2 == 0
            a.obox(mx + c * u - s * .006, my - s * u - c * .006, .040, qh - .030, .024 if big else .014, .022, ang, 'hq_wall', bevel=0)
        for i in range(m):                                                     # slanted louvre blades between the posts
            u = (i + .5) * b_ - Ls / 2
            for j in range(3):
                a.rbox((mx + c * u - s * .005, my - s * u - c * .005, .066 + j * .040), (b_ - .018, .034, .0050), (-.75, 0, -ang), 'siding', role='detail', order='XYZ')
    top = qh + .015
    cells = [qy0 + (i + .5) * qd / 3 for i in range(3)]
    for i, y in enumerate(cells):
        a.lathe([(.080, 0), (.080, .010), (.070, .034), (.069, .052), (.075, .074), (.068, .074), (.063, .052), (.063, .012), (0, .012)], 'z', 'hq_wall', segs=16, center=(qcx, y, top), role='shell')
        a.cyl((qcx, y, top + .012), 'z', .0625, .0625, .003, 'hq_frame', segs=16, bevel=0, role='detail')
        a.cyl((qcx, y, top + .012), 'z', .012, .010, .030, 'gen_tank', segs=8, bevel=0, role='detail')         # the motor under the fan
        for q in range(4): a.beam((qcx, y, top + .040), (qcx + math.cos(q * math.pi / 2 + .4) * .058, y + math.sin(q * math.pi / 2 + .4) * .058, top + .040), .0050, 'steel', segs=3, role='detail')

        a.smoke(qcx, y, top + .095, True, .42)
        if i: a.box((qcx, y - qd / 6, top + .004), (qw - .010, .010, .010), 'hq_trim', bevel=0, role='detail')
    a.beam((qx0 + .018, qy0 + .030, top + .010), (qx0 + .018, qy1 - .030, top + .010), .0085, 'gen_tank', segs=7)   # the hot main along the deck
    for y in (-.290, -.256, -.050, -.016): a.beam((.206, y, .176), (qx0 + .018, y, top + .010), .0070, 'gen_tank', segs=6, role='detail')
    def rail(pts, z, h=.024, step=.095):
        n0 = len(a.parts)
        for i in range(len(pts) - 1):
            p, q = pts[i], pts[i + 1]; m = max(1, int(round(math.hypot(q[0] - p[0], q[1] - p[1]) / step)))
            for j in range(m):
                A_, B_ = [tuple(p[v] + (q[v] - p[v]) * f for v in (0, 1)) for f in (j / m, (j + 1) / m)]
                for f in (.55, 1.): a.beam((A_[0], A_[1], z + h * f), (B_[0], B_[1], z + h * f), .0017, 'steel', segs=3, role='detail')
                a.beam((A_[0], A_[1], z), (A_[0], A_[1], z + h), .0017, 'steel', segs=3, role='detail')
        near_only(a, n0)
    rail([(qx0 + .004, qy1), (qx1, qy1), (qx1, qy0), (qx0 + .004, qy0), (qx0 + .004, qy1)], top)
    for j in range(8): a.box((qx1 - .022, qy1 + .012 + j * .0105, .186 - j * .0235), (.040, .012, .004), 'steel', bevel=0, role='detail')   # a stair up the front end
    for s in (-1, 1): a.beam((qx1 - .022 + s * .020, qy1 + .008, .196), (qx1 - .022 + s * .020, qy1 + .092, G), .0030, 'hq_frame', segs=4, role='steady')
    # ---------------------------------------------------------------- the switchyard
    px0, px1, py0, py1 = -.474, -.066, .112, .356
    a.box(((px0 + px1) / 2, (py0 + py1) / 2, G + .003), (px1 - px0, py1 - py0, .004), 'concrete2', bevel=0, role='ground')
    phases = (-.355, -.260, -.165); ty = .285
    for i, x in enumerate(phases):
        a.box((x, ty, G + .008), (.078, .088, .014), 'hq_trim', bevel=0, role='detail')
        a.box((x, ty, .054), (.052, .056, .064), 'gen_tank', bevel=.003)
        a.box((x, ty, .088), (.058, .062, .006), 'sidingd', bevel=0, role='detail')
        for s in (-1, 1):                                                     # radiator fins front and back
            for j in range(4): a.box((x - .0195 + j * .013, ty + s * .036, .052), (.0055, .016, .050), 'siding', bevel=0, role='detail')
        a.cyl((x - .022, ty + .020, .106), 'x', .0095, .0095, .044, 'gen_tank', segs=9, bevel=0, role='detail')     # the conservator
        for u in (-.016, .0, .016): gen_insulator(a, (x + u, ty - .014, .091), (x + u, ty - .014, .122), .0060, 2)
    for x in (-.405, -.3075, -.2125, -.115): a.box((x, ty, .066), (.010, .100, .108), 'hq_wall', bevel=.002)  # blast walls between them
    for x in (-.440, -.080):                                                  # the portal: two lattice posts and a beam
        for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)): a.beam((x + u * .010, .345 + v * .010, G), (x + u * .005, .345 + v * .005, .236), .0026, 'steel', segs=4, role='steady')
        for j in range(4):
            z = .030 + j * .050; r = .010 - j * .0012
            for (u0, v0, u1, v1) in ((-1, -1, 1, -1), (1, 1, -1, 1), (1, -1, 1, 1), (-1, 1, -1, -1)):
                a.beam((x + u0 * r, .345 + v0 * r, z), (x + u1 * r, .345 + v1 * r, z + .046), .0015, 'steel', segs=3, role='detail'); near_only(a, len(a.parts) - 1)
        a.box((x, .345, G + .006), (.040, .032, .012), 'hq_trim', bevel=0, role='detail')
    for dz in (.0, .016): a.beam((-.440, .345, .222 + dz), (-.080, .345, .222 + dz), .0032, 'steel', segs=4, role='steady')
    for x in phases:                                                          # one line a phase: hall wall, portal, dropper
        gen_insulator(a, (x, y1 + .010, .252), (x, y1 + .034, .249), .0062, 3); gen_insulator(a, (x, .341, .222), (x, .319, .219), .0062, 3)
        a.beam((x, y1 + .034, .249), (x, .185, .226), .0016, 'cable', segs=3, role='line'); a.beam((x, .185, .226), (x, .319, .219), .0016, 'cable', segs=3, role='line')
        a.beam((x, ty - .014, .222), (x, ty - .014, .122), .0014, 'cable', segs=3, role='line')
    fence = [(-.090, py0), (px0, py0), (px0, py1 + .006), (px1, py1 + .006), (px1, py0 + .070)]                 # the fence, its gate open toward the lane
    for i in range(len(fence) - 1):
        p, q = fence[i], fence[i + 1]; m = int(round(math.hypot(q[0] - p[0], q[1] - p[1]) / .058))
        for j in range(m + 1):
            x, y = p[0] + (q[0] - p[0]) * j / m, p[1] + (q[1] - p[1]) * j / m
            a.beam((x, y, G), (x, y, .066), .0024, 'steel', segs=3, role='fence')
        for z in (.022, .036, .050, .064): a.beam((p[0], p[1], z), (q[0], q[1], z), .0011, 'steel', segs=3, role='fence'); near_only(a, len(a.parts) - (1 if z < .06 else 0))
    a.box((px1 + .002, .262, .046), (.004, .026, .020), 'hazard', bevel=0, role='detail'); a.box((-.260, py1 + .009, .046), (.026, .004, .020), 'hazard', bevel=0, role='detail')
    # ---------------------------------------------------------------- the front corner: the make-up basin, cable drums
    wx, wy = .290, .262
    a.cyl((wx, wy, G), 'z', .074, .074, .022, 'hq_trim', segs=20, bevel=.002)
    a.cyl((wx, wy, G + .020), 'z', .065, .065, .0035, 'hq_glass', segs=20, bevel=0, role='ground')
    a.cyl((wx, wy, G), 'z', .012, .010, .040, 'hq_wall', segs=8, bevel=0, role='detail')
    a.box((wx, wy, G + .036), (.158, .016, .005), 'steel', bevel=0, role='detail'); rail([(wx - .078, wy + .008), (wx + .078, wy + .008)], G + .038, .020, .08); rail([(wx - .078, wy - .008), (wx + .078, wy - .008)], G + .038, .020, .08)
    for (x, y, k) in ((.186, .318, 1.), (.186, .190, .8)):
        for s in (-1, 1): a.cyl((x + s * .016 - .003, y, G + .026 * k), 'x', .026 * k, .026 * k, .006, 'timber', segs=12, bevel=0)
        a.cyl((x - .014, y, G + .026 * k), 'x', .018 * k, .018 * k, .028, 'cable', segs=9, bevel=0)
    n0 = len(a.parts); pallet_stack(a, .428, .296, 2, tarp=True); kit_lift(a, n0, G)
    floodlight(a, .470, -.490, .40, role='steady'); floodlight(a, -.480, .080, .40, role='steady')
    for sx in (-1, 1): a.cyl((xd + sx * .046, y1 + .048, G), 'z', .0052, .0046, .032, 'hazard', segs=8, bevel=0, role='detail')
    a.wall(-.19, -.22, .56, .53); a.wall(.31, -.15, .24, .58); a.wall(-.26, .28, .3, .1)

    # ================================================================ damage
    from se_buildkit import Blast
    c2x, c2y = chimneys[1][:2]
    a.blast_override = {
        1: [Blast((x0 + .070, y1 - .020, eave + .01), .100, .10), Blast((bx1 - .025, by1 - .030, bh), .085, .09),
            Blast((c2x + .012, c2y + .010, .700), .042, .070), Blast((qx1 - .015, cells[2] + .030, qh + .05), .070, .075)],
        2: [Blast((x0 + .130, cy + .030, eave + .02), .190, .23, collapse=True), Blast((bx1 - .050, by0 + .055, bh - .02), .105, .17),
            Blast((qcx + .02, cells[0] - .020, qh + .02), .120, .13), Blast((phases[0], ty, .09), .070, .08)]}

    def drop(b, lo, hi):
        dead = [f for f in b.a.bm.faces if lo <= f[b.a.pidl] < hi]
        if dead: bmesh.ops.delete(b.a.bm, geom=dead, context='FACES')

    def flue(b, p, axis, r0, r1, L, bands=()):
        """A length of a fallen chimney: open at both ends, red bands where it had them."""
        d = Vector(axis).normalized(); n = 8 if b.lod else 14
        b.new_pid(); b.a.cyl(p, axis, r0, r1, L, 'hq_wall~1', segs=n, bevel=0)
        for (q, r) in ((Vector(p) - d * .0010, r0), (Vector(p) + d * L, r1)):
            b.new_pid(); b.a.cyl(tuple(q), axis, r * .74, r * .74, .0012, 'interior', segs=n, bevel=0)
        for (f0, f1) in bands:
            b.new_pid(); b.a.cyl(tuple(Vector(p) + d * L * f0), axis, r0 + (r1 - r0) * f0 + .0014, r0 + (r1 - r0) * f1 + .0014, L * (f1 - f0), 'gen_red~1', segs=n, bevel=0)

    def stump(b, x, y, z0, h, r0, seed):
        """What still stands of a chimney: a ring of ragged pieces."""
        n = 8 if b.lod else 16
        for k in range(n):
            t0, t1 = k * math.tau / n, (k + 1) * math.tau / n
            top_ = z0 + (h - z0) * (1 - .26 * max(0., math.cos(t0 - seed)) - .06 * ((k // 2 * 5 + int(seed * 3)) % 3))
            q = [(x + math.cos(t) * r_, y + math.sin(t) * r_) for (t, r_) in ((t0, r0 - .008), (t0, r0), (t1, r0), (t1, r0 - .008))]
            b.new_pid(); b.a.prism(q, 'z', z0, top_, 'hq_wall~1', bevel=0)

    def hurt(b, stage):
        if stage == 1:
            b.new_pid(); b.heap(.180, .070, .030, .026, .018, ['hq_wall~1', 'hq_trim'], 5)
            return
        kit_drop(a, b, 'line')                                                 # the lines came down with the first transformer
        kit_clear(b, c2x, c2y, .075, .300)                                     # the front chimney broke off above its foot
        stump(b, c2x, c2y, fd + .030, .385, .0365, 1.1)
        flue(b, (.140, .075, .050), (.10, 1., -.02), .031, .028, .200, ((.42, .56), (.72, .86)))
        flue(b, (.142, -.170, .052), (.05, 1., -.01), .034, .032, .130)
        for (x, y, r) in ((.118, .000, .05), (.150, .040, .04)): b.new_pid(); b.heap(x, y, r, r * .9, .030, ['hq_wall~1', 'rubble', 'hq_trim'], 8)
        b.slab(-.330, .078, .030, .110, .080, .007, .20, .5, 'gen_roof~1'); b.slab(-.200, .086, .022, .080, .050, .006, .12, 1.3, 'gen_roof~1')
        b.new_pid(); b.heap(-.345, .064, .080, .034, .042, ['brickr~1', 'rubble', 'hq_trim'], 12)
    a.damage_extra = hurt

    def ruin(b):
        """s3: a corner of the boiler house and a length of the turbine hall's arched front still stand in brick, one chimney is a
        stump, the other lies in pieces, a cooler's stack on the mound."""
        A = b.a
        off = {f[A.pidl] for f in A.bm.faces if any(abs(v.co.x) > .512 or not -.545 < v.co.y < .385 for v in f.verts)}
        dead = [f for f in A.bm.faces if f[A.pidl] in off]                     # poles that fell off the lot
        if dead: bmesh.ops.delete(A.bm, geom=dead, context='FACES')
        kit_drop(a, b, 'line'); kit_drop(a, b, 'fence')
        for p in a.info:                                                      # the cut-down boxes and piers: mounds between their walls instead
            if p is not None and p.role in ('shell', 'tall') and p.size.z > .06 and p.lo.z < .1 and p.key != 'concrete2': drop(b, p.idx, p.idx + 1)
        for (x, ax) in ((phases[0], (.4, .1, 1.)), (phases[1], (-.1, .5, 1.)), (phases[2], (.05, -.1, 1.))):       # the burnt transformers
            d = Vector(ax).normalized(); q = Vector((x, ty, .014))
            b.new_pid(); A.beam(tuple(q), tuple(q + d * .062), .036, 'gen_tank~2', segs=4)
            b.new_pid(); b.heap(x + .012, ty - .046, .036, .028, .020, ['rubble', 'gen_tank~2', 'hq_wall~1'], 6)
        for (x, h) in ((-.405, .060), (-.3075, .105), (-.2125, .085), (-.115, .040)): b.new_pid(); A.prism([(ty - .050, .012), (ty + .050, .012), (ty + .050, h), (ty + .010, h * .86), (ty - .016, h * .55), (ty - .050, h * .62)], 'x', x - .005, x + .005, 'hq_wall~1', bevel=0)
        if not b.lod:                                                         # the lines' portal lies across the yard, a few fence posts stand
            for dz in (0, .014): b.new_pid(); A.beam((-.430, .330, .018 + dz), (-.110, .215, .018 + dz), .0032, 'steel~1', segs=4)
            for (x, y, dx) in ((px0, .16, .010), (px0, .25, -.004), (px0, .33, .014), (-.36, py1 + .006, .006), (-.24, py1 + .006, -.012), (-.12, py1 + .006, .004), (px1, .26, .012)):
                b.new_pid(); A.beam((x, y, G), (x + dx, y - abs(dx), .058), .0024, 'steel~1', segs=3)
        def wall(pts, axis, p, key, th=.014): b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        def ragged(u0, u1, z, lo, hi, axis, p, key):
            n = max(4, int((u1 - u0) / .050))
            wall([(u0, z), (u1, z)] + [(u1 - (u1 - u0) * i / n, z + lo + (hi - lo) * ((i * 5 + int(abs(p) * 97)) % 7) / 6) for i in range(n + 1)], axis, p, key)
        z = .036
        ragged(y0, y1, z, .03, .14, 'x', x1 - .014, 'brickr~1'); ragged(y0, y1, z, .03, .12, 'x', x0, 'brickr~1')
        # the front wall: three of its arches, their heads broken in the last one
        xa = x1 - bay                                                          # it ends beside the machine door
        for i in range(3):
            xc = xa - (i + .5) * bay; r = .030; h_ = (.235, .215, .150)[i]
            for s in (-1, 1): wall([(xc + s * bay / 2, z), (xc + s * r, z), (xc + s * r, min(h_, .195)), (xc + s * bay / 2, h_ - (.03 if s < 0 and i else 0))], 'y', y1 - .014, 'brickr~1')
            wall([(xc - r, z), (xc + r, z), (xc + r, .070), (xc - r, .070)], 'y', y1 - .014, 'brickr~1')
            if i < 2:
                arch = [(xc + r * math.cos(t), .188 + r * math.sin(t)) for t in [math.pi * j / 6 for j in range(7)]]
                for (p_, q_) in zip(arch, arch[1:]): wall([p_, (p_[0], h_ + .012 * (i == 0)), (q_[0], h_ + .012 * (i == 0)), q_], 'y', y1 - .014, 'brickr~1')
            b.new_pid(); A.box((xc + bay / 2, y1 + .004, z + (h_ + .01) / 2 - .01), (.022, .022, h_ - .01), 'hq_wall~1', bevel=0)
        ragged(x0, xa - 3 * bay, z, .03, .09, 'y', y1 - .014, 'brickr~1')
        # the boiler house: its back corner
        T = .345
        wall([(bx0, z), (bx1, z), (bx1, .095), (bx1 - .09, .13), (bx1 - .15, .11), (bx0 + .19, .20), (bx0 + .15, .205), (bx0 + .12, .29), (bx0 + .05, T), (bx0, T + .015)], 'y', by0, 'brickr~1')
        wall([(by0, z), (by1, z), (by1, .10), (by1 - .05, .14), (by0 + .16, .165), (by0 + .11, .27), (by0 + .05, .31), (by0, T + .015)], 'x', bx0, 'brickr~1')
        for zz in (.168, .312): b.new_pid(); A.box((bx0 + (.090 if zz < .2 else .040), by0 + .002, zz), (.180 if zz < .2 else .080, .024, .012), 'hq_trim~1', bevel=0); b.new_pid(); A.box((bx0 + .002, by0 + (.075 if zz < .2 else .036), zz), (.024, .150 if zz < .2 else .072, .012), 'hq_trim~1', bevel=0)
        b.new_pid(); A.box((bx0 + .006, by0 + .006, z + .155), (.030, .030, .310), 'hq_wall~1', bevel=0)
        for (x, y, zz, ww, dd) in ((bx0 + .075, by0 + .005, .245, .054, .022), (bx0 + .005, by0 + .070, .235, .022, .050), (bx0 + .075, by0 + .005, .110, .054, .022)): b.new_pid(); A.box((x, y, zz), (ww, dd, .066), 'interior', bevel=0)
        ragged(bx0, bx1, z, .03, .10, 'y', by1 - .014, 'brickr~1'); ragged(by0, by1, z, .03, .10, 'x', fx1 - .014, 'brickr~1'); ragged(bx1, fx1, z, .04, .10, 'y', by0, 'brickr~1')
        b.new_pid(); b.heap(cx + .01, cy, .265, .125, .115, ['brickr~1', 'gen_roof~1', 'rubble', 'hq_trim', 'brickr~2'], 30)
        b.new_pid(); b.heap(bcx + .03, bcy, .190, .130, .150, ['brickr~1', 'hq_wall~1', 'rubble', 'gen_tank~1', 'brickr~2'], 26)
        b.new_pid(); b.heap(fcx, bcy, .075, .125, .085, ['brickr~1', 'hq_wall~1', 'rubble'], 12)
        stump(b, chimneys[0][0], chimneys[0][1], .030, .330, .036, .6)
        stump(b, c2x, c2y, .030, .150, .037, 2.4)
        flue(b, (.120, -.230, .110), (-1., .45, .10), .034, .030, .230)        # the front one across the hall's mound
        flue(b, (.130, .030, .046), (.12, 1., -.03), .029, .026, .180, ((.40, .56), (.72, .88)))
        # the coolers: a frame's stubs, a stack on the mound
        ragged(qy0, qy1, .040, .03, .12, 'x', qx1 - .014, 'hq_wall~1'); ragged(qy0, qy1, .040, .02, .09, 'x', qx0, 'hq_wall~1'); ragged(qx0, qx1, .040, .03, .11, 'y', qy0, 'hq_wall~1'); ragged(qx0, qx1, .040, .02, .08, 'y', qy1 - .014, 'hq_wall~1')
        b.new_pid(); b.heap(qcx, qcy, .100, .270, .080, ['hq_wall~1', 'conc_d', 'rubble', 'siding~1'], 24)
        for (x, y, zz, ax) in ((qcx + .010, cells[2] - .02, .085, (.25, .15, 1.)), (qcx - .015, cells[0] + .03, .080, (-.35, .2, 1.))):
            b.new_pid(); A.cyl((x, y, zz), ax, .078, .068, .050, 'hq_wall~1', segs=9 if b.lod else 16, bevel=0)
            d = Vector(ax).normalized(); q = Vector((x, y, zz)) + d * .050
            b.new_pid(); A.cyl(tuple(q), ax, .058, .058, .0014, 'interior', segs=9 if b.lod else 16, bevel=0)
            if not b.lod:
                for k in range(3):
                    u = d.orthogonal().normalized(); v = d.cross(u); t = k * math.tau / 3 + .5
                    b.new_pid(); A.beam(tuple(q + d * .003), tuple(q + d * .004 + (u * math.cos(t) + v * math.sin(t)) * .052), .0050, 'steel', segs=3)
        for (x, y, zz, w_, d_, tilt_, yaw) in ((-.06, -.08, .125, .20, .13, .30, .3), (-.30, -.12, .125, .19, .14, -.34, .5), (-.16, .000, .110, .15, .10, .42, 1.2), (-.26, .078, .036, .14, .09, .24, .2),
                                               (bcx + .06, bcy - .03, .180, .16, .12, .36, .9), (.050, .080, .034, .12, .08, .2, .7)):
            b.slab(x, y, zz, w_, d_, .008, tilt_, yaw, 'gen_roof~1')
        b.new_pid(); A.cyl((bcx + .02, bcy + .06, .165), (1., .3, -.12), .030, .030, .140, 'gen_tank~1', segs=8 if b.lod else 12, bevel=0)    # the deaerator came down with the roof
        if not b.lod:
            for k in range(8):
                ang = k * .8 + .2
                b.column(cx + math.cos(ang) * .20, cy + math.sin(ang) * .09, .05, .15 + (k % 3) * .04, .6 if k % 2 else 0, ang)
    a.ruin_extra = ruin
    return finish(a)
