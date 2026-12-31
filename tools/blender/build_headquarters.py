# Shattered Empires — the headquarters at Tier I, II and III (Bld_town, Bld_town_t2, Bld_town_t3).
# Run by build_buildings.py in its own namespace (Rec, PAL, the helpers and the yard kit are its).
#
# 2026-12-30, second version (user: "the HQ could be MUCH higher quality, it isn't even as high quality as the rest of the
# buildings"). The first forward base was a small grey box in a black yard, its pieces 1.4 times the size of everybody
# else's. This one is a complex that fills the yard, drawn at the size it is written (no scale) and in the storey grammar
# of the other facilities (a storey is .12), with the barracks' materials: brick, pale concrete, ribbed green roofs.
#   core    a concrete command block with piers, floor bands and framed windows: two storeys at Tier I, three under a
#           glazed command cab at II, five with a terrace under the cab at III. The gun pit is on the highest roof.
#   west    staff quarters in brick under a green gable (chimneys, roof lights, from Tier II a second storey and dormers)
#   east    the signals wing: buttressed concrete, a flat roof with dishes, from Tier II a panelled radar dome
#   rear    a brick plant room with a lean-to roof, the lattice mast, the fuel tanks
#   front   a columned porch on a paved court with the base's star, a Nissen hut, a stores dump (from II a magazine)
#   ring    HESCO walls (from III concrete T-walls), four gates, guard towers flanking the front (from II also the rear) gate
# No parked vehicles (user). Every tier grows upwards (user).
# Written sizes: yard wall at .679 from the centre, apron .854; the outline for soldiers is .70, the server's octagon .63
# (server/sim/actionFootprints.json: measured, the widest tank keeps a lane round the yard up to .66).
# CityRenderer.BurnOpenings.cs yardWalls holds the core's and the wings' boxes for the fire: keep them the same.

# The shared parts (kit_*) and the hq_* palette are in build_base_kit.py.

def headquarters(tier):
    t = 'town' if tier == 1 else 'town_t%d' % tier
    a = Rec('Bld_' + t, t, seed=9300 + tier); a.keep_detail_bevels = True; a.cut_glass = True
    G = HQ_G
    # ---------------------------------------------------------------- the ground: apron, paved yard, court, drive
    a.prism(polygon(0, 0, .854, 8, math.pi / 8), 'z', -.112, .026, 'apron', bevel=.008, role='ground')
    a.prism(polygon(0, 0, .764, 8, math.pi / 8), 'z', .024, G, 'hq_yard', bevel=0, role='ground')
    a.box((0, .44, G + .0006), (.26, .44, .0022), 'apron', bevel=0, role='ground')                         # the court
    for sx in (-1, 1): a.box((sx * .127, .44, G + .0014), (.006, .43, .0022), 'stripe', bevel=0, role='ground')
    kit_star(a, 0, .405, .085, G + .0018)
    for (x, y, w, d, ang) in ((.30, .09, .09, .06, .4), (-.24, .16, .07, .05, -.9), (-.12, -.56, .08, .05, .2)):
        a.obox(x, y, G + .0004, G + .0012, w, d, ang, 'coal', bevel=0, role='ground')                     # oil and tyre stains
    # ---------------------------------------------------------------- the ring: walls, gates, guard towers
    wall_h = {1: .092, 2: .128, 3: .170}[tier]
    for k in range(8):
        gate = k % 2 == 0
        n = 7
        for j in range(n):
            u = (j - (n - 1) / 2) * .0803
            if gate and abs(u) < .14: continue
            x, y, ang = oct_at(k, .679, u)
            if tier == 3:                                                      # concrete T-walls on their feet
                a.obox(x, y, .026, .046, .076, .070, ang, 'hq_trim', bevel=.003)
                a.obox(x, y, .040, .026 + wall_h, .076, .026, ang, 'hq_wall', bevel=.003)
                a.obox(x, y, .026 + wall_h * .52, .026 + wall_h * .56, .077, .029, ang, 'hq_trim', bevel=0, role='detail')
            else:                                                              # earth-filled HESCO baskets, bags or a half row on them
                a.obox(x, y, .024, .116, .078, .066, ang, 'gabion', bevel=.006)
                a.obox(x, y, .114, .1185, .060, .048, ang, 'earth', bevel=0, role='detail')
                if tier == 2: a.obox(x, y, .114, .162, .070, .046, ang, 'gabion', bevel=.005)
                elif not gate:
                    for v in (-.02, .02):
                        bx, by, _ = oct_at(k, .679, u + v)
                        a.sandbag((bx, by, .127), ang + math.pi / 2, .042, .030, .020, 'sandbag', bend=0, seed=k * 17 + j * 3 + int(v * 100))
        if tier >= 2 and not gate:                                             # three wires on leaning posts
            for f, u in enumerate((-.27, -.135, 0, .135, .27)):
                p, q = oct_at(k, .682, u), oct_at(k, .712, u)
                a.beam((p[0], p[1], wall_h), (q[0], q[1], wall_h + .076), .0024, 'steel', segs=4)
            for f in (.35, .65, .95):
                p, q = oct_at(k, .682 + .030 * f, -.275), oct_at(k, .682 + .030 * f, .275)
                a.beam((p[0], p[1], wall_h + .076 * f), (q[0], q[1], wall_h + .076 * f), .0013, 'dark', segs=3)
        if gate:
            for s in (-1, 1):                                                  # gate posts with a cap and a lamp
                x, y, ang = oct_at(k, .679, s * .128)
                a.obox(x, y, .024, wall_h + .062, .034, .070, ang, 'hq_wall', bevel=.003)
                a.obox(x, y, wall_h + .058, wall_h + .070, .046, .082, ang, 'hq_trim', bevel=.002)
                a.obox(x, y, wall_h + .070, wall_h + .084, .016, .016, ang, 'lamp', bevel=0, role='detail')
                a.obox(x, y, .040, .066, .036, .072, ang, 'hazard', bevel=0, role='detail')
            for j in range(6):                                                 # the lift barrier, red and white
                p, q = oct_at(k, .679, -.11 + j * .0367), oct_at(k, .679, -.11 + (j + 1) * .0367)
                a.beam((p[0], p[1], .098), (q[0], q[1], .098), .0052, 'mband' if j % 2 else 'white', segs=6)
            x, y, ang = oct_at(k, .679, -.095)
            a.obox(x, y, .026, .108, .018, .022, ang, 'hq_frame', bevel=.002)
    tower_h = {1: .235, 2: .290, 3: .350}[tier]
    towers = [(math.pi / 8, 1), (-math.pi / 8, 1)] + ([(math.pi * 7 / 8, 1), (-math.pi * 7 / 8, 1)] if tier > 1 else [])
    towers = [(math.sin(q) * .655, math.cos(q) * .655, q) for q, _ in towers]
    for (x, y, q) in towers: kit_guard_tower(a, x, y, q, tower_h, tier == 3)
    # the guard room inside the front gate
    a.box((.175, .505, G + .045), (.074, .084, .090), 'hq_wall', bevel=.003)
    kit_window(a, .138, .505, G + .056, -math.pi / 2, .050, .036, cross=False); kit_window(a, .175, .547, G + .056, 0., .044, .036, cross=False)
    kit_hip(a, .175, .505, .104, G + .090, .030, d=.114)
    # ---------------------------------------------------------------- the core
    x0, x1, y0, y1 = -.22, .22, -.30, .14
    cy = (y0 + y1) / 2
    low_floors = 2 if tier == 1 else 3
    z0 = G + .018
    a.box((0, cy, G + .008), (.476, .476, .022), 'conc_d', bevel=.004)                                      # the plinth
    low = z0 + ST * low_floors
    wing_floors = 1 if tier == 1 else 2
    skip = {(0, 0, 1), (0, 0, 2), (0, 0, 3)}                                                               # the porch
    for f in range(wing_floors): skip |= {(2, f, i) for i in range(5)} | {(3, f, i) for i in range(5)}       # the wings stand here
    skip |= {(1, 0, i) for i in range(5)}                                                                  # the plant room
    kit_block(a, x0, x1, y0, y1, z0, low_floors, (5, 5), wall='brick', skip=skip, ww=.040, wh=.050)
    for sx in (-1, 1):                                                                                     # the free ends of the side walls
        for f in range(wing_floors):
            kit_window(a, sx * .22, y1 - .046, z0 + ST * f + .066, sx * math.pi / 2, .040, .050)
    deck = kit_flat_roof(a, x0, x1, y0, y1, low)
    top = deck
    if tier == 3:                                                             # two storeys more, set back behind a terrace
        u0, u1, v0, v1 = -.158, .158, cy - .158, cy + .158
        kit_block(a, u0, u1, v0, v1, deck - .004, 2, (4, 4), ww=.044, wh=.056)
        top = deck - .004 + ST * 2
        a.box((0, cy, top + .003), (.332, .332, .012), 'hq_trim', bevel=.002)
    if tier >= 2:                                                             # the glazed command cab on its gallery
        w = .268
        z = top + (.009 if tier == 3 else 0)
        a.box((0, cy, z + .008), (.392 if tier == 2 else .372, .392 if tier == 2 else .372, .016), 'hq_trim', bevel=.003)
        g2 = (.392 if tier == 2 else .372) - .014
        kit_rail(a, kit_square(0, cy, g2), z + .016, .034, .063)
        a.box((0, cy, z + .030), (w, w, .032), 'hq_wall', bevel=.002)
        zg, hg, lean = z + .044, .100, 1.15
        a.prism(kit_square(0, cy, w - .006), 'z', zg, zg + hg, 'hq_glass', bevel=0, role='shell', inset=(lean, lean))
        for q in range(4):
            aa = q * math.pi / 2; s, c = math.sin(aa), math.cos(aa)
            for j in range(-2, 3):
                r0 = (w - .006) / 2; r1 = r0 * lean
                b0 = (c * r0 * j / 2 + s * r0, cy - s * r0 * j / 2 + c * r0, zg); b1 = (c * r1 * j / 2 + s * r1, cy - s * r1 * j / 2 + c * r1, zg + hg)
                a.beam(b0, b1, .0052 if abs(j) == 2 else .0034, 'hq_frame', segs=4)
            r2 = (w - .006) / 2 * (1 + (lean - 1) * .34)
            a.beam((c * -r2 + s * r2, cy + s * r2 + c * r2, zg + hg * .34), (c * r2 + s * r2, cy - s * r2 + c * r2, zg + hg * .34), .0026, 'hq_frame', segs=4)
        zr = zg + hg
        a.box((0, cy, zr + .010), (.334, .334, .022), 'hq_trim', bevel=.005)
        a.box((0, cy, zr + .022), (.310, .310, .006), 'roofl', bevel=0)
        for (x, y, ww, dd) in ((0, .160, .334, .012), (0, -.160, .334, .012), (.160, 0, .012, .308), (-.160, 0, .012, .308)):
            a.box((x, cy + y, zr + .028), (ww, dd, .016), 'hq_trim', bevel=.002)
        top = zr + .025
        for s in (-1, 1):                                                      # the team colour round the cab's eave
            a.mark(0, cy + s * .169, zr + .010, .28, .013, .005)
            a.mark(s * .169, cy, zr + .010, .005, .013, .28)
    # the gun pit on the highest roof: a drum inside a ring of bags; nothing near it reaches the barrel
    a.cyl((0, cy, top - .002), 'z', .098, .092, .040, 'hq_trim', segs=20, bevel=.003)
    ring_bags(a, 0, cy, top + .004, .118, 2, n=15)
    a.mount(0, cy, top + .038)
    # roof kit: the core's own deck at Tier I, the terrace above it
    r = .186 if tier < 3 else .188
    if tier == 1:
        a.box((-.158, cy - .150, deck + .032), (.070, .086, .064), 'hq_wall', bevel=.003)                    # the stair head
        a.box((-.158, cy - .150, deck + .067), (.082, .098, .008), 'hq_trim', bevel=.001)
        a.box((-.122, cy - .150, deck + .028), (.004, .040, .054), 'door', bevel=0, role='detail')
        kit_ac(a, .150, cy - .165, deck); kit_ac(a, .150, cy + .165, deck, .06, .05)
        for (x, y, h) in ((-.185, .120, .15), (-.160, .155, .11)): a.cyl((x, cy + y, deck), 'z', .0032, .0016, h, 'dark', segs=5, bevel=0)
    elif tier == 3:
        for (x, y) in ((-.189, .120), (.189, -.110)): kit_ac(a, x, cy + y, deck, .030, .060)
        kit_ac(a, -.09, cy - .189, deck, .08, .032); kit_ac(a, .07, cy + .189, deck, .08, .030)
        for (x, y, h) in ((.190, .188, .20), (-.190, -.188, .16), (.190, -.190, .13)): a.cyl((x, cy + y, deck), 'z', .0034, .0016, h, 'dark', segs=5, bevel=0)
    if tier == 2:
        for (x, y, h) in ((.198, .198, .19), (-.198, -.198, .15)): a.cyl((x, cy + y, deck), 'z', .0034, .0016, h, 'dark', segs=5, bevel=0)
    # ---------------------------------------------------------------- the porch: steps, four columns, a canopy, steel doors
    yf = y1
    for j in range(3): a.box((0, yf + .085 - j * .010, G + .004 + j * .006), (.250 - j * .012, .170 - j * .020, .008), 'hq_trim', bevel=.001)
    for sx in (-1, 1):
        a.box((sx * .024, yf + .004, z0 + .046), (.044, .010, .088), 'door', bevel=.001, role='detail')
        a.box((sx * .008, yf + .011, z0 + .044), (.004, .006, .016), 'steel', bevel=0, role='detail')
        kit_window(a, sx * .088, yf, z0 + .058, 0., .034, .060)
        for x in (.058, .112): a.cyl((sx * x, yf + .128, z0), 'z', .0088, .0080, .112, 'hq_wall', segs=10, bevel=0)
    a.box((0, yf + .005, z0 + .097), (.106, .012, .010), 'hq_trim', bevel=0, role='detail')
    a.box((0, yf + .072, z0 + .120), (.270, .150, .018), 'hq_trim', bevel=.004)
    a.box((0, yf + .072, z0 + .131), (.246, .126, .006), 'roofl', bevel=0)
    a.box((0, yf + .070, z0 + .109), (.030, .030, .004), 'lamp', bevel=0, role='detail')
    a.mark(0, yf + .150, z0 + .120, .20, .013, .005)
    for sx in (-1, 1): a.mark(sx * .132, yf + .013, z0 + .180 if tier == 1 else z0 + .240, .030, .092 if tier == 1 else .150, .004)   # the two banners
    for sx in (-1, 1): bag_line(a, sx * .150, yf + .06, sx * .150, yf + .17, rows=3, bag=.045, z0=G)
    # ---------------------------------------------------------------- west: staff quarters in brick under a green gable
    wx0, wx1, wy0, wy1 = -.60, -.225, -.235, .055
    wcy = (wy0 + wy1) / 2; wd = wy1 - wy0
    eave = z0 + ST * wing_floors + .006
    ridge = eave + .098
    a.box(((wx0 + wx1) / 2, wcy, G + .010), (wx1 - wx0 + .026, wd + .026, .026), 'concrete2', bevel=.003)
    for f in range(wing_floors):
        z = z0 + ST * f
        a.box(((wx0 + wx1) / 2, wcy, z + ST / 2 + .003), (wx1 - wx0, wd, ST + .006), 'brick', bevel=.003)
        a.box(((wx0 + wx1) / 2, wcy, z + .004), (wx1 - wx0 - .02, wd - .02, .010), 'conc_d', bevel=0)
        if f: a.box(((wx0 + wx1) / 2, wcy, z), (wx1 - wx0 + .012, wd + .012, .012), 'concrete2', bevel=.001)
        for i in range(4):
            x = wx0 + (i + .5) * (wx1 - wx0) / 4
            if not (f == 0 and i == 1): kit_window(a, x, wy1, z + .066, 0., .046, .054)
            kit_window(a, x, wy0, z + .066, math.pi, .046, .054)
        for v in (-.075, .075): kit_window(a, wx0, wcy + v, z + .066, -math.pi / 2, .046, .054)
    for (x, y) in ((wx0, wy0), (wx0, wy1)): a.box((x, y, (z0 + eave) / 2), (.026, .026, eave - z0), 'concrete2', bevel=.002)   # quoins
    xd = wx0 + 1.5 * (wx1 - wx0) / 4                                           # its own door, a hood and a step
    a.box((xd, wy1 + .003, z0 + .044), (.044, .008, .086), 'door', bevel=0, role='detail')
    a.box((xd, wy1 + .022, z0 + .098), (.074, .046, .007), 'sidingd', bevel=0, role='detail')
    a.box((xd, wy1 + .020, G + .006), (.070, .040, .014), 'concrete2', bevel=.001)
    slope = (ridge - eave) / (wd / 2 + .018)
    gable_x(a, wx0, wx1 - .014, wcy, wd, eave, ridge, 'roof_bar', oh=.018)
    a.prism([(wy0 + .012, eave), (wy1 - .012, eave), (wcy, ridge - .012)], 'x', wx0 - .0215, wx0 - .010, 'brick', bevel=0)       # the gable end
    kit_window(a, wx0 - .0215, wcy, eave + .038, -math.pi / 2, .030, .030, cross=False)
    a.box(((wx0 + wx1) / 2 - .008, wcy, ridge + .003), (wx1 - wx0 + .024, .018, .011), 'sidingd', bevel=0)
    for sy in (-1, 1):                                                        # gutters and downpipes
        a.box(((wx0 + wx1) / 2 - .008, wcy + sy * (wd / 2 + .019), eave - .001), (wx1 - wx0 + .02, .008, .008), 'sidingd', bevel=0)
        a.beam((wx0 + .016, wcy + sy * (wd / 2 + .010), z0), (wx0 + .016, wcy + sy * (wd / 2 + .010), eave), .0030, 'sidingd', segs=4)
    on_roof = lambda v: ridge - abs(v) * slope                                # the roof's height v off the ridge
    for x in (wx0 + .060, wx1 - .085):                                        # chimneys on the back slope
        a.box((x, wcy - .062, on_roof(.062) + .034), (.036, .032, .104), 'brick', bevel=.002)
        a.box((x, wcy - .062, on_roof(.062) + .090), (.046, .042, .010), 'concrete2', bevel=.001)
        for u in (-.008, .008): a.cyl((x + u, wcy - .062, on_roof(.062) + .094), 'z', .006, .005, .014, 'rust', segs=6, bevel=0, role='detail')
    if tier >= 2:                                                             # dormers on the front slope
        for i in (0, 1, 2):
            x = wx0 + .075 + i * .108; v = .088
            a.box((x, wcy + v, on_roof(v) + .012), (.056, .066, .052), 'brick', bevel=0)
            kit_window(a, x, wcy + v + .033, on_roof(v) + .012, 0., .034, .030, cross=False)
            a.prism([(x - .038, on_roof(v) + .037), (x + .038, on_roof(v) + .037), (x, on_roof(v) + .066)], 'y', wcy + v - .058, wcy + v + .044, 'roof_bar', bevel=0)
    else:
        for i in range(3):                                                    # roof lights
            x = wx0 + .080 + i * .104; v = .078
            a.rbox((x, wcy + v, on_roof(v) + .003), (.040, .050, .008), (-math.atan(slope), 0, 0), 'hq_frame', role='detail')
            a.rbox((x, wcy + v, on_roof(v) + .006), (.032, .042, .006), (-math.atan(slope), 0, 0), 'window')
    # ---------------------------------------------------------------- east: the signals wing, buttressed concrete
    ex0, ex1, ey0, ey1 = .225, .60, -.235, .055
    ecx, ecy, ew, ed = (ex0 + ex1) / 2, (ey0 + ey1) / 2, ex1 - ex0, ey1 - ey0
    eh = {1: .135, 2: .215, 3: .245}[tier]
    a.box((ecx, ecy, G + .010), (ew + .026, ed + .026, .026), 'conc_d', bevel=.003)
    a.box((ecx, ecy, z0 + eh / 2), (ew, ed, eh), 'conc_hq', bevel=.004)
    a.box((ecx, ecy, z0 + eh * .55), (ew + .008, ed + .008, .010), 'hq_trim', bevel=0)
    for i in range(5):                                                        # battered buttresses, a slit window between them
        x = ex0 + .030 + i * (ew - .045) / 4
        for sy, yy in ((1, ey1), (-1, ey0)):
            a.prism([(yy, z0 - .012), (yy + sy * .036, z0 - .012), (yy + sy * .010, z0 + eh * .86), (yy, z0 + eh * .90)], 'x', x - .009, x + .009, 'hq_trim', bevel=0)
            if i < 4 and not (sy == 1 and i == 2): kit_window(a, x + (ew - .045) / 8, yy, z0 + eh * .76, 0. if sy > 0 else math.pi, .056, .020, cross=False)
    for v in (-.09, 0., .09):
        a.prism([(ex1, z0 - .012), (ex1 + .030, z0 - .012), (ex1 + .010, z0 + eh * .86), (ex1, z0 + eh * .90)], 'y', ecy + v - .009, ecy + v + .009, 'hq_trim', bevel=0)
    xd = ex0 + .030 + 2.5 * (ew - .045) / 4
    a.box((xd, ey1 + .004, z0 + .044), (.052, .010, .088), 'door', bevel=0, role='detail')
    a.box((xd, ey1 + .006, z0 + .093), (.066, .016, .008), 'hazard', bevel=0, role='detail')
    ed_ = kit_flat_roof(a, ex0 + .004, ex1, ey0, ey1, z0 + eh, .024)
    if tier == 1:
        kit_dish(a, .49, -.10, ed_, .070, .8, .75); kit_ac(a, .33, -.17, ed_); kit_ac(a, .33, .0, ed_, .06, .05)
        dome = None
    else:
        rr = {2: .096, 3: .112}[tier]
        dome = (.480, -.100, ed_, rr)
        kit_radome(a, *dome)
        kit_dish(a, .290, -.180, ed_, .044, 2.6, .7); kit_ac(a, .290, .0, ed_, .06, .05)
        a.box((.330, -.09, ed_ + .007), (.012, .16, .010), 'sidingd', bevel=0, role='detail')               # a cable tray
        if tier == 3: kit_dish(a, .565, .022, ed_, .034, .6, .6)
    # ---------------------------------------------------------------- rear: the plant room, the mast, the fuel tanks
    a.box((0, -.392, G + .010), (.330, .186, .026), 'concrete2', bevel=.003)
    a.prism([(-.478, z0), (-.306, z0), (-.306, z0 + .150), (-.478, z0 + .096)], 'x', -.155, .155, 'brick', bevel=.003)
    a.prism([(-.492, z0 + .092), (-.306, z0 + .151), (-.306, z0 + .163), (-.492, z0 + .104)], 'x', -.170, .170, 'roof_bar', bevel=0)
    roof_at = lambda y: z0 + .163 + (y + .306) * .317
    for x in (-.095, .0): a.rbox((x, -.395, roof_at(-.395) + .002), (.050, .070, .008), (.307, 0, 0), 'glassb', role='detail')
    a.cyl((.100, -.370, roof_at(-.370) - .02), 'z', .017, .015, .130, 'sidingd', segs=10, bevel=0)           # the generator's flue
    a.cyl((.100, -.370, roof_at(-.370) + .108), 'z', .022, .022, .008, 'hq_frame', segs=10, bevel=0, role='detail')
    n0 = len(a.parts)
    for x in (-.090, .060):                                                   # two louvred doors on the back
        a.box((x, -.480, .050), (.076, .008, .076), 'sidingd', bevel=0)
        for j in range(5): a.box((x, -.485, .022 + j * .014), (.066, .004, .004), 'siding', bevel=0)
    kit_lift(a, n0, z0)
    mx, my, mast_h = -.400, -.400, {1: .62, 2: .90, 3: 1.18}[tier]
    a.box((mx, my, G + .012), (.125, .125, .026), 'conc_d', bevel=.003)
    n0 = len(a.parts)
    lattice_mast(a, mx, my, G + .02, mast_h, .088)
    for q, (f, rr) in enumerate(((.46, .026), (.62, .022), (.76, .018))[:tier + 0]):                         # relay drums on it
        zz = G + mast_h * f; s, c = math.sin(q * 2.2 + .5), math.cos(q * 2.2 + .5)
        a.cyl((mx + s * .02, my + c * .02, zz), (s, c, 0), rr, rr, .020, 'radome', segs=12, bevel=0)
    a.box((mx, my, G + .02 + mast_h), (.044, .044, .007), 'steel', bevel=0)                                   # the head plate the aerial stands on
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('mast',)
    for (gx, gy) in ((-.560, -.265), (-.250, -.560), (-.500, -.500)): a.beam((mx, my, G + mast_h * .80), (gx, gy, G), .0013, 'cable', segs=3, role='mast')
    a.beacon(mx, my, G + .02 + mast_h + .13, .02, .9)
    a.box((-.265, -.420, G + .034), (.070, .100, .068), 'siding', bevel=.003)                                # the mast's equipment cabin
    a.box((-.265, -.420, G + .071), (.080, .110, .007), 'sidingd', bevel=0)
    n0 = len(a.parts)
    for j, y in enumerate((-.365, -.440)):                                    # fuel tanks on saddles in a bund
        a.cyl((.300, y, .046), 'x', .030, .030, .180, 'olive', segs=14, bevel=.004)
        for x in (.335, .445): a.box((x, y, .012), (.014, .056, .026), 'concrete2', bevel=0)
        a.cyl((.390, y, .074), 'z', .007, .007, .010, 'steel', segs=6, bevel=0, role='detail')
    for (x, y, w, d) in ((.390, -.322, .230, .010), (.390, -.483, .230, .010), (.505, -.402, .010, .170), (.275, -.402, .010, .170)): a.box((x, y, .012), (w, d, .026), 'concrete2', bevel=0)
    a.beam((.300, -.402, .026), (.170, -.402, .026), .0046, 'steel', segs=5)
    # ---------------------------------------------------------------- front: the hut, the stores, the court's furniture
    nissen(a, 'y', .110, .360, -.405, .190, .118, 'roof_bar', door=1, windows_n=3)
    drums(a, -.275, .115, 4); crates(a, -.285, .200, 2)
    pallet_stack(a, -.270, .330, 3, tarp=True); pallet_stack(a, -.270, .400, 2)
    if tier == 1:
        camo_net(a, .400, .215, .230, .190, .130)
        pallet_stack(a, .345, .200, 3, tarp=True); pallet_stack(a, .420, .235, 2); crates(a, .450, .180, 2); drums(a, .350, .270, 4)
    else:                                                                     # the magazine: an earth-banked concrete vault
        a.prism([(.300, .120), (.520, .120), (.520, .330), (.300, .330)], 'z', -.004, .084, 'sod', bevel=0, inset=(.76, .74))
        a.box((.410, .225, .058), (.150, .150, .100), 'concrete', bevel=.004)
        a.box((.410, .225, .110), (.168, .168, .010), 'concrete2', bevel=.002)
        for u in (-.03, .03): a.cyl((.410 + u, .200, .112), 'z', .008, .008, .022, 'sidingd', segs=8, bevel=0)
        a.box((.410, .306, .040), (.110, .060, .088), 'concrete', bevel=.003)
        a.box((.410, .338, .036), (.060, .006, .068), 'door', bevel=0, role='detail')
        a.box((.410, .340, .074), (.070, .008, .007), 'hazard', bevel=0, role='detail')
        pallet_stack(a, .315, .385, 3, tarp=True); crates(a, .370, .420, 2); drums(a, .275, .310, 4)
    kit_lift(a, n0)
    for sx in (-1, 1):
        bag_line(a, sx * .150, .580, sx * .150, .500, rows=3, bag=.045, z0=G) if sx < 0 else None
        for j in range(3): a.cyl((sx * .136, .330 + j * .070, G), 'z', .0052, .0046, .030, 'hazard', segs=8, bevel=0, role='detail')   # bollards
        floodlight(a, sx * .748, -.309, .42, role='steady')
        a.flag(sx * .190, .430 if sx < 0 else .400, .46)
    for k in (1, 7):
        x, y, ang = oct_at(k, .745)
        a.obox(x, y, .026, .060, .060, .040, ang, 'hq_trim', bevel=.004)
    for q in (0., math.pi / 4):                                               # the yard's octagon as four crossed bars (two crossed squares are a star)
        a.wall(0, 0, .58, 1.40, q); a.wall(0, 0, 1.40, .58, q)

    # ================================================================ damage
    from se_buildkit import Blast
    def ring_at(k, z, r, rz, along=0.):
        x, y, _ = oct_at(k, .679, along)
        return Blast((x, y, z), r, rz)
    s1 = [Blast((.20, y1 - .02, low), .115, .13), Blast((-.44, wcy + .10, eave + .03), .085, .08), ring_at(3, .10, .11, .13, -.08),
          Blast((.56, ey0 + .03, z0 + eh), .085, .09), Blast((-.405, .25, .13), .07, .06)]
    s2 = [Blast((.17, y1 - .06, low - .02), .20, .24 + .02 * tier, collapse=True), Blast((-.52, wcy, eave + .02), .185, .17, collapse=True),
          ring_at(3, .10, .17, .22, -.04), ring_at(0, .10, .09, .14, .20), ring_at(6, .10, .10, .14, -.18),
          Blast((.55, ey0 + .05, z0 + eh), .13, .13), Blast((-.405, .22, .11), .12, .11), Blast((.05, -.44, z0 + .12), .10, .09)]
    if tier >= 2:
        s1.append(Blast((-.15, cy + .15, top - .02), .085, .085))
        s2 += [Blast((.13, cy + .10, top - .04), .20, .20), Blast((dome[0] - .03, dome[1] + .05, dome[2] + dome[3] * 1.3), dome[3] * .78, dome[3] * .85)]
    if tier == 3:
        s2.append(Blast((.17, cy + .14, deck + .14), .17, .22))
    a.blast_override = {1: s1, 2: s2}


    def fallen_mast(b):
        """The mast toppled along the back of the yard and over the rear wall, its legs torn off at the foot."""
        A, L, key = b.a, min(mast_h * .9, .80), 'steel~1' if b.stage < 3 else 'steel~2'
        dx, dy = .62, -.785
        rise = wall_h * (1.25 if b.stage < 3 else .8)
        def P(f, side, up): return (mx + dx * L * f - dy * side, my + dy * L * f + dx * side, G + .025 + rise * min(1., f * 1.9) + up)
        w = lambda f: .038 * (1 - .6 * f)
        n = 5 if b.lod else 10
        for k in range(n):
            f, h2 = .05 + .93 * k / n, .05 + .93 * (k + 1) / n
            for s in (-1, 1):
                for up in (0, 1): b.new_pid(); A.beam(P(f, s * w(f), up * .06 * (1 - .6 * f)), P(h2, s * w(h2), up * .06 * (1 - .6 * h2)), .0036, key, segs=4)
                b.new_pid(); A.beam(P(f, s * w(f), 0), P(h2, s * w(h2), .055 * (1 - .6 * h2)), .002, key, segs=3)
            b.new_pid(); A.beam(P(f, -w(f), .05 * (1 - .5 * f)), P(h2, w(h2), .05 * (1 - .5 * f)), .002, key, segs=3)
        for (sx, sy, z1) in ((-1, -1, .14), (1, 1, .10), (1, -1, .08)):
            b.new_pid(); A.beam((mx + sx * .042, my + sy * .042, G), (mx + sx * .036 + .016, my + sy * .036 - .014, z1), .0036, key, segs=4)

    def tower_wreck(b, x, y, ang):
        """A fallen guard tower: legs (or a broken shaft), its tin roof on the ground beside them."""
        s, c = math.sin(ang), math.cos(ang)
        b.slab(x - s * .09, y - c * .09, G + .03, .150, .140, .010, .30, ang + .5, 'roof_bar~1')
        b.slab(x - s * .05 + c * .07, y - c * .05 - s * .07, G + .018, .10, .07, .010, -.22, ang + 1.4, ('hq_trim~1' if tier == 3 else 'timber~1'))
        if tier == 3:
            b.new_pid(); b.heap(x - s * .02, y - c * .02, .085, .075, .055, ['hq_wall~1', 'rubble', 'hq_trim'], 9)
        for j in range(4):
            aa = ang + j * 1.45
            b.new_pid(); b.a.beam((x, y, G + .012 + j * .008), (x - s * .05 + math.sin(aa) * .15, y - c * .05 + math.cos(aa) * .15, G + .006), .0052, 'timber~1' if tier < 3 else 'steel~1', segs=4)

    def hurt(b, stage):
        if stage == 1: return
        kit_drop(a, b, 'mast')
        x, y, q = towers[1]
        kit_clear(b, x, y, .10, wall_h + .02 if tier < 3 else tower_h * .45)
        tower_wreck(b, x, y, q); fallen_mast(b)
        if dome:                                                              # the dome is a broken bowl
            kit_clear(b, dome[0], dome[1], dome[3] * 1.3, dome[2] + dome[3] * 1.35)
    a.damage_extra = hurt

    def ruin(b):
        """s3: what the generic pass (jagged stubs, mounds) cannot know: the corner of the core that still stands, the
        storeys that came down as slabs, the west gable, the fallen towers and mast."""
        A = b.a
        kit_drop(a, b, 'mast'); kit_drop(a, b, 'seam')
        H = {1: .17, 2: .27, 3: .37}[tier]                                    # how high the surviving corner stands
        b.new_pid(); b.heap(.03, cy, .25, .25, .075 + .035 * tier, ['hq_wall~1', 'hq_wall~2', 'rubble', 'hq_trim', 'hq_wall~1'], 26 + 8 * tier)
        b.new_pid(); b.heap(.13, y1 + .06, .16, .11, .055, ['hq_wall~1', 'rubble', 'rubble2'], 12)            # the front spill
        def wall(pts, axis, p, key, th=.018):
            b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        wall([(x0, G), (x0 + .32, G), (x0 + .30, .09), (x0 + .25, H * .42), (x0 + .205, H * .50), (x0 + .185, H * .74), (x0 + .12, H * .80), (x0 + .09, H), (x0, H * .95)], 'y', y0, 'hq_wall~1')
        wall([(y0, G), (y0 + .27, G), (y0 + .25, .10), (y0 + .19, H * .46), (y0 + .155, H * .52), (y0 + .125, H * .78), (y0 + .06, H * .86), (y0, H * .95)], 'x', x0, 'hq_wall~1')
        for f in range(1 + tier):                                             # floor bands and burnt-out windows in it
            z = z0 + ST * f
            if f and z < H * .8:
                b.new_pid(); A.box((x0 + .07, y0 + .008, z), (.16 * (1 - z / H * .5), .026, .012), 'hq_trim~1', bevel=0)
                b.new_pid(); A.box((x0 + .008, y0 + .06, z), (.026, .14 * (1 - z / H * .5), .012), 'hq_trim~1', bevel=0)
            for i in range(3):
                reach = (.90, .62, .42)[i]
                if z + .10 > H * reach + .02: continue
                b.new_pid(); A.box((x0 + .044 + i * .088, y0 + .009, z + .066), (.046, .024, .056), 'interior', bevel=0)
                if i < 2: b.new_pid(); A.box((x0 + .009, y0 + .044 + i * .088, z + .066), (.024, .046, .056), 'interior', bevel=0)
        wall([(wy0 + .02, G), (wy1 - .05, G), (wy1 - .06, eave * .55), (wcy + .02, eave * .72), (wcy - .01, eave * 1.05), (wcy - .07, eave * .80), (wy0 + .02, eave * .74)], 'x', wx0, 'brick~1')   # the west gable
        for k, (x, y, z, w, d, tilt, yaw) in enumerate(((-.12, cy - .04, .13, .24, .18, .42, .25), (.11, cy + .04, .11, .22, .17, -.34, -.5),
                                                        (.18, cy - .11, .08, .16, .13, .5, 1.1), (-.03, cy + .16, .075, .19, .13, .62, .1), (.02, cy - .02, .19, .20, .15, .22, .9))[:2 + tier]):
            b.slab(x, y, z + .012 * tier, w, d, .014, tilt, yaw, ('hq_deck~1', 'conc_d~1', 'hq_trim~2', 'hq_wall~2', 'roofl~1')[k])
        for (x, y, w, d, tilt, yaw) in ((-.46, wcy + .05, .20, .14, .32, .1), (-.34, wcy - .06, .17, .13, -.30, .3), (.0, -.41, .22, .13, .26, -.1), (-.40, .24, .16, .13, .35, 1.3)):
            b.slab(x, y, .085, w, d, .008, tilt, yaw, 'roof_bar~1')            # the tin roofs on the mounds
        if not b.lod:
            for k in range(8):
                ang = k * .82 + .3
                b.column(math.sin(ang) * .19, cy + math.cos(ang) * .17, .06, .17 + (k % 3) * .045 + .03 * tier, .6 if k % 2 else 0, ang)
        for (x, y, q) in towers: tower_wreck(b, x, y, q)
        fallen_mast(b)
    a.ruin_extra = ruin
    return finish(a)
