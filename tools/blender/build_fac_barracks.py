# Shattered Empires — the barracks (Bld_barracks): a brick barrack block, a Nissen mess hall, a water tower, a drill yard.
# Run by build_buildings.py in its own namespace after the kit; replaces barracks() there. docs/art/BASE_KIT.md.
#
#   block    two storeys of brick on a concrete base with quoins and a pale floor band, an olive green gable with pale verges,
#            three chimneys, dormers, the sign on the front slope; the middle bay stands forward under a gable of its own
#   mess     a corrugated Nissen hall across the end, brick end walls, glazed panels along its sides, the kitchen's flue
#   tower    a riveted water tank on braced steel legs with a gallery
#   yard     a drill square with its formation marks, the path from the door, an assault course, a sandbagged range
# The door (FacilityDoors.cs, FACILITY_DOORS) is at (-.17, -.02), .06 x .09, on the ground: no steps in front of it.

PAL.update({'bk_gravel': ((.60, .565, .49), CONCRETE), 'bk_timber': ((.47, .42, .35), PLAIN)})
finalize_palette()

def bk_yard(a, cx=0., cy=-.08, w=1.0, d=.90):
    """The lot: a slab, a pale kerb and paving inside it. Returns the paving's height."""
    a.prism(rounded_outline(cx, cy, w, d, .09), 'z', -.13, .008, 'concrete2', bevel=.008, role='ground')
    a.prism(rounded_outline(cx, cy, w - .022, d - .022, .080), 'z', .006, .015, 'hq_trim', bevel=0, role='ground')
    a.prism(rounded_outline(cx, cy, w - .050, d - .050, .068), 'z', .010, .0165, 'hq_yard', bevel=0, role='ground')
    return .0165

def bk_gable(a, axis, s0, s1, mid, half, eave, ridge, key='roof_bar', wall='brick', oh=.018, ends=(1, 1), t=.010):
    """A pitched roof of two sheets on brick gable ends: ridge along axis at mid, walls half away on either side, a pale verge,
    gutters. Returns the roof's outside height as a function of the distance from the ridge."""
    sl = (ridge - eave) / half
    e0, e1 = s0 - (oh if ends[0] else 0), s1 + (oh if ends[1] else 0)
    for s in (-1, 1):
        o = mid + s * (half + oh)
        a.prism([(o, eave - oh * sl), (mid, ridge), (mid, ridge + t), (o, eave - oh * sl + t)], axis, e0, e1, key, bevel=0)
        for (e, on) in ((e0, ends[0]), (e1, ends[1])):
            if on: a.prism([(o, eave - oh * sl - .006), (mid, ridge - .006), (mid, ridge + t + .003), (o, eave - oh * sl + t + .003)], axis, e - .0035, e + .0035, 'hq_trim', bevel=0)
        c = (e0 + e1) / 2, mid + s * (half + oh + .003), eave - oh * sl + .001
        a.box(c if axis == 'x' else (c[1], c[0], c[2]), (e1 - e0, .008, .008) if axis == 'x' else (.008, e1 - e0, .008), 'sidingd', bevel=0, role='detail')
    for (e, on, d) in ((s0, ends[0], 1), (s1, ends[1], -1)):
        if on: a.prism([(mid - half, eave - .002), (mid + half, eave - .002), (mid, ridge)], axis, min(e, e + d * .016), max(e, e + d * .016), wall, bevel=0)
    return lambda v: ridge + t - abs(v) * sl

def bk_nissen(a, c, y0, y1, w, h, G):
    """The mess hall: an arched hall along y on a concrete sill, brick end walls inside a pale rim, glazed panels in the curve."""
    a.box((c, (y0 + y1) / 2, G + .012), (w + .026, y1 - y0 + .020, .028), 'hq_trim', bevel=.003)
    zb = G + .022
    a.prism(arch_pts(c, w, h, n=14, z0=zb), 'y', y0 + .010, y1 - .010, 'roof_bar', bevel=0)
    n = 8
    for k in range(1, n): a.prism(arch_pts(c, w + .005, h + .0025, n=10, z0=zb), 'y', y0 + (y1 - y0) * k / n - .0022, y0 + (y1 - y0) * k / n + .0022, 'olive', bevel=0, role='detail')
    for (y, d) in ((y0, 1), (y1, -1)):
        a.prism(arch_pts(c, w + .012, h + .007, n=14, z0=zb), 'y', min(y, y + d * .014), max(y, y + d * .014), 'hq_trim', bevel=0)
        a.prism(arch_pts(c, w - .020, h - .012, n=14, z0=zb), 'y', min(y - d * .003, y + d * .010), max(y - d * .003, y + d * .010), 'brick', bevel=0)
    a.box((c, (y0 + y1) / 2, zb + h + .003), (.020, y1 - y0 - .03, .010), 'sidingd', bevel=0)                  # the ridge strip and its cowls
    for k in range(3):
        y = y0 + .10 + k * (y1 - y0 - .20) / 2
        a.cyl((c, y, zb + h), 'z', .016, .014, .022, 'sidingd', segs=10, bevel=0); a.cyl((c, y, zb + h + .022), 'z', .022, .008, .010, 'sidingd', segs=10, bevel=0, role='detail')
    th = .60; px, pz = math.cos(th) * w / 2, math.sin(th) * h                 # flat glazed panels let into the curve
    tl = math.atan2(math.cos(th) / (w / 2), math.sin(th) / h)
    for k in range(4):
        y = y0 + .075 + k * (y1 - y0 - .150) / 3
        for s in (-1, 1):
            Q = lambda o: (c + s * (px + math.sin(tl) * o), y, zb + pz + math.cos(tl) * o)
            a.rbox(Q(.000), (.058, .064, .012), (0, s * tl, 0), 'hq_frame', role='detail'); a.rbox(Q(.002), (.047, .053, .011), (0, s * tl, 0), 'window')
            a.rbox(Q(.0035), (.047, .0035, .010), (0, s * tl, 0), 'hq_frame', role='detail'); a.rbox(Q(.0035), (.0035, .053, .010), (0, s * tl, 0), 'hq_frame', role='detail')

def barracks():
    t = 'barracks'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = bk_yard(a)
    # ---------------------------------------------------------------- the barrack block
    x0, x1, y0, y1 = -.472, .122, -.408, -.046
    xm, ym = (x0 + x1) / 2, (y0 + y1) / 2
    xd, yd = -.17, -.020                                                      # the door, and the face of the middle bay
    z0 = G + .018
    a.box((xm, ym, G + .024), (x1 - x0 + .016, y1 - y0 + .016, .054), 'conc_d', bevel=.003)                    # the base
    a.box((xm, ym, G + .052), (x1 - x0 + .022, y1 - y0 + .022, .008), 'hq_trim', bevel=0)
    kit_block(a, x0, x1, y0, y1, z0, 2, (6, 3), wall='brick', piers=False, skip={(0, 0, None), (0, 1, None), (2, 0, 2), (2, 0, 1), (2, 0, 0), (1, 0, 2), (1, 1, 2)}, ww=.044, wh=.056)
    for (x, y) in ((x0, y0), (x1, y0), (x1, y1), (x0, y1)): a.box((x, y, z0 + ST), (.030, .030, 2 * ST), 'hq_trim', bevel=.002)
    for f in range(2):
        for x in (-.418, -.318, -.022, .074): kit_window(a, x, y1, z0 + ST * f + .066, 0., .046, .058)
    EV = z0 + 2 * ST + .004
    RG = EV + .118
    a.box((xm, ym, EV - .003), (x1 - x0 + .016, y1 - y0 + .016, .016), 'hq_trim', bevel=.002)                  # the cornice, the attic's boards
    a.box((xm, ym, EV + .006), (x1 - x0 - .03, y1 - y0 - .03, .006), 'timber', bevel=0)
    roof = bk_gable(a, 'x', x0, x1, ym, (y1 - y0) / 2, EV, RG)
    sl = (RG - EV) / ((y1 - y0) / 2)
    a.box((xm, ym, RG + .013), (x1 - x0 + .030, .020, .010), 'sidingd', bevel=0)
    for x in (x0 - .001, x1 + .001): kit_window(a, x, ym, EV + .050, math.copysign(math.pi / 2, x - xm), .036, .036)
    for x in (-.385, -.150, .050):                                            # chimneys through the back slope, with their pots
        v = -.060
        a.box((x, ym + v, roof(v) + .030), (.044, .036, .118), 'brick', bevel=.002)
        a.box((x, ym + v, roof(v) + .066), (.050, .042, .006), 'hq_trim', bevel=0, role='detail')
        a.box((x, ym + v, roof(v) + .092), (.056, .048, .011), 'hq_trim', bevel=.001)
        for u in (-.011, .011): a.cyl((x + u, ym + v, roof(v) + .096), 'z', .0075, .006, .018, 'rust', segs=6, bevel=0, role='detail')
    for x in (-.270, -.050):                                                  # ridge vents
        a.box((x, ym, RG + .026), (.050, .032, .024), 'siding', bevel=0); a.prism([(ym - .024, RG + .037), (ym + .024, RG + .037), (ym, RG + .052)], 'x', x - .031, x + .031, 'roof_bar', bevel=0)
    for x in (-.012, .076):                                                   # dormers on the front slope
        v = .118
        a.box((x, ym + v - .008, roof(v) + .012), (.052, .072, .054), 'brick', bevel=0)
        kit_window(a, x, ym + v + .028, roof(v) + .014, 0., .034, .032, cross=False)
        a.prism([(x - .036, roof(v) + .038), (x + .036, roof(v) + .038), (x, roof(v) + .066)], 'y', ym + v - .072, ym + v + .040, 'roof_bar', bevel=0)
        a.prism([(x - .036, roof(v) + .034), (x + .036, roof(v) + .034), (x, roof(v) + .062)], 'y', ym + v + .034, ym + v + .037, 'hq_trim', bevel=0, role='detail')
    for x in (-.300, -.215, -.030):                                           # roof lights on the back slope
        v = -.118
        a.rbox((x, ym + v, roof(v) + .001), (.046, .062, .008), (math.atan(sl), 0, 0), 'hq_frame', role='detail'); a.rbox((x, ym + v, roof(v) + .004), (.037, .053, .006), (math.atan(sl), 0, 0), 'window')
    for (x, y) in ((x0 + .020, y1), (x1 - .020, y1), (x0 + .020, y0), (x1 - .020, y0)):                       # downpipes
        s = 1 if y == y1 else -1
        a.parts.append(('beam', ((x, y + s * .006, G), (x, y + s * .006, EV - .006), .0038, 'sidingd'), {'segs': 5}, 'detail'))
    # ---------------------------------------------------------------- the middle bay and the door
    bw = .092
    a.box((xd, (y1 + yd) / 2 - .02, (G + EV) / 2), (2 * bw, yd - y1 + .04, EV - G), 'brick', bevel=.002)
    for s in (-1, 1): a.box((xd + s * (bw - .008), yd - .004, (G + EV) / 2), (.024, .018, EV - G), 'hq_trim', bevel=.002)
    a.box((xd, yd - .006, z0 + ST), (2 * bw + .006, .024, .013), 'hq_trim', bevel=0); a.box((xd, yd - .008, EV - .003), (2 * bw + .016, .030, .014), 'hq_trim', bevel=0)
    r2 = EV + .076
    back = ym + (RG + .010 - r2) / sl - .012                                  # where its ridge meets the main slope
    bk_gable(a, 'y', back, yd, xd, bw, EV, r2, ends=(0, 1), oh=.014)
    a.cyl((xd, yd - .004, EV + .032), (0, 1, 0), .017, .017, .010, 'hq_trim', segs=12, bevel=0); a.cyl((xd, yd + .004, EV + .032), (0, 1, 0), .012, .012, .004, 'slit', segs=12, bevel=0, role='detail')
    for u in (-.036, .036): kit_window(a, xd + u, yd, z0 + ST + .068, 0., .044, .062)
    a.box((xd, yd + .003, .049), (.060, .008, .092), 'door', bevel=0, role='detail')                           # the door the client opens
    for s in (-1, 1): a.box((xd + s * .038, yd + .004, .056), (.014, .014, .108), 'hq_trim', bevel=0)
    a.box((xd, yd + .004, .1105), (.092, .014, .012), 'hq_trim', bevel=0); a.box((xd, yd + .003, .1000), (.060, .006, .008), 'window', bevel=0)
    a.box((xd, yd + .038, G + .0008), (.150, .076, .0026), 'hq_trim', bevel=0, role='ground')                  # the porch: a slab, two posts, a flat roof
    for s in (-1, 1):
        a.cyl((xd + s * .062, yd + .062, G), 'z', .0085, .0075, .108, 'hq_wall', segs=10, bevel=0); a.box((xd + s * .062, yd + .062, G + .006), (.026, .026, .012), 'hq_trim', bevel=0)
    a.box((xd, yd + .036, .131), (.164, .084, .014), 'hq_trim', bevel=.003); a.box((xd, yd + .036, .1395), (.146, .066, .005), 'roofl', bevel=0)
    a.box((xd, yd + .040, .1225), (.024, .024, .004), 'lamp', bevel=0, role='detail')
    for s in (-1, 1): bag_line(a, xd + s * .098, yd + .020, xd + s * .098, yd + .105, rows=2, bag=.045, z0=G)
    # ---------------------------------------------------------------- the back: a door, a steel stair to the upper floor
    a.box((.072, y0 - .004, z0 + .043), (.046, .008, .086), 'door', bevel=0, role='detail'); a.box((.072, y0 - .004, z0 + .091), (.066, .014, .010), 'hq_trim', bevel=0, role='detail')
    a.box((.072, y0 - .018, z0 + .102), (.080, .046, .006), 'sidingd', bevel=0, role='detail'); a.box((.072, y0 - .024, G + .008), (.074, .036, .016), 'hq_trim', bevel=0)
    a.box((-.122, y0 - .004, z0 + ST + .043), (.044, .008, .086), 'door', bevel=0, role='detail'); a.box((-.122, y0 - .004, z0 + ST + .091), (.062, .014, .010), 'hq_trim', bevel=0, role='detail')
    n0 = len(a.parts)
    zl = z0 + ST - .002
    a.box((-.122, y0 - .032, zl), (.076, .050, .005), 'steel', bevel=0)
    for (x, y) in ((-.156, y0 - .054), (-.088, y0 - .054)): a.beam((x, y, G), (x, y, zl), .0030, 'steel', segs=4)
    for y in (y0 - .016, y0 - .050): a.beam((-.160, y, zl), (-.300, y, G + .004), .0034, 'steel', segs=4)
    for k in range(9): a.box((-.166 - k * .0148, y0 - .033, zl - .012 - k * .0128), (.013, .036, .003), 'steel', bevel=0)
    kit_rail(a, [(-.086, y0 - .010), (-.086, y0 - .055), (-.160, y0 - .055)], zl + .003, .034, .04, closed=False)
    a.beam((-.160, y0 - .055, zl + .036), (-.300, y0 - .055, G + .040), .0019, 'steel', segs=4); a.beam((-.300, y0 - .055, G), (-.300, y0 - .055, G + .040), .0019, 'steel', segs=4)
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('stair',)
    # ---------------------------------------------------------------- the mess hall and its kitchen
    nc, n0y, n1y, nw, nh = .300, -.236, .276, .318, .168
    bk_nissen(a, nc, n0y, n1y, nw, nh, G)
    zb = G + .022
    a.box((nc, n1y + .004, zb + .044), (.076, .008, .088), 'hq_frame', bevel=0, role='detail')
    for u in (-.0175, .0175): a.box((nc + u, n1y + .008, zb + .042), (.032, .006, .082), 'door', bevel=0, role='detail')
    a.prism([(n1y, zb + .108), (n1y + .036, zb + .092), (n1y + .036, zb + .098), (n1y, zb + .115)], 'x', nc - .052, nc + .052, 'roof_bar', bevel=0)
    a.box((nc, n1y + .022, G + .005), (.096, .040, .010), 'hq_trim', bevel=0)
    for u in (-.085, .085): kit_window(a, nc + u, n1y + .003, zb + .058, 0., .044, .046)
    a.cyl((nc, n1y - .002, zb + .136), (0, 1, 0), .012, .012, .008, 'hq_trim', segs=10, bevel=0)
    for u in (-.082, .0, .082): kit_window(a, nc + u, n0y - .003, zb + .062, math.pi, .044, .048)
    a.cyl((.40, -.17, zb + .080), 'z', .018, .018, .040, 'hq_frame', segs=10, bevel=0); a.cyl((.40, -.17, zb + .100), 'z', .0135, .0120, .145, 'siding', segs=10, bevel=0, role='flue')
    a.cyl((.40, -.17, zb + .245), 'z', .020, .008, .010, 'sidingd', segs=10, bevel=0, role='flue')
    # ---------------------------------------------------------------- the water tower
    tx, ty, tz = .415, -.425, .345
    for (sx, sy) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.box((tx + sx * .054, ty + sy * .054, G + .008), (.030, .030, .020), 'hq_trim', bevel=.002)
        a.beam((tx + sx * .054, ty + sy * .054, G), (tx + sx * .042, ty + sy * .042, tz), .0058, 'steel', segs=6, role='tower')
    for j in range(2):
        za, zc = G + .015 + j * .160, G + .015 + (j + 1) * .160
        ra, rc = .0535 - .012 * (za / tz), .0535 - .012 * (zc / tz)
        for (u0, v0, u1, v1) in ((-1, -1, 1, -1), (1, -1, 1, 1), (1, 1, -1, 1), (-1, 1, -1, -1)):
            a.beam((tx + u0 * ra, ty + v0 * ra, za), (tx + u1 * rc, ty + v1 * rc, zc), .0024, 'steel', segs=3, role='tower'); a.beam((tx + u1 * ra, ty + v1 * ra, za), (tx + u0 * rc, ty + v0 * rc, zc), .0024, 'steel', segs=3, role='tower')
            a.beam((tx + u0 * rc, ty + v0 * rc, zc), (tx + u1 * rc, ty + v1 * rc, zc), .0034, 'steel', segs=4, role='tower')
    n0 = len(a.parts)
    a.cyl((tx, ty, tz), 'z', .090, .090, .007, 'sidingd', segs=16, bevel=0)
    kit_rail(a, [(tx + math.cos(k * math.tau / 10) * .086, ty + math.sin(k * math.tau / 10) * .086) for k in range(10)], tz + .007, .026, .2)
    a.cyl((tx, ty, tz + .007), 'z', .068, .068, .104, 'olive', segs=18, bevel=0)
    for z in (.012, .044, .078, .106): a.cyl((tx, ty, tz + z), 'z', .0695, .0695, .005, 'sidingd', segs=18, bevel=0, role='detail')
    a.cyl((tx, ty, tz + .111), 'z', .078, .012, .046, 'roof_bar', segs=18, bevel=0); a.cyl((tx, ty, tz + .155), 'z', .011, .007, .014, 'sidingd', segs=8, bevel=0, role='detail')
    a.cyl((tx, ty, G), 'z', .0085, .0085, tz - G, 'sidingd', segs=8, bevel=0)
    for j in range(17): a.parts.append(('beam', ((tx - .052, ty + .046, G + .016 + j * .0195), (tx - .032, ty + .046, G + .016 + j * .0195), .0014, 'steel'), {'segs': 3}, 'detail'))
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('tower',)
    a.beam((tx - .012, ty, .060), (nc + .02, n0y - .004, .060), .0062, 'sidingd', segs=6); a.beam((tx, ty, .060), (tx - .012, ty, .060), .0062, 'sidingd', segs=6)
    # ---------------------------------------------------------------- the yard
    a.box((xd, .206, G + .0008), (.108, .300, .0024), 'apron', bevel=0, role='ground')                         # the path from the door
    for s in (-1, 1): a.box((xd + s * .057, .206, G + .0016), (.006, .300, .0050), 'hq_trim', bevel=0, role='ground')
    qx, qy = -.352, .180                                                      # the drill square: gravel in a kerb, formation marks
    a.box((qx, qy - .018, G + .0006), (.226, .214, .0040), 'hq_trim', bevel=0, role='ground'); a.box((qx, qy - .018, G + .0014), (.212, .200, .0044), 'bk_gravel', bevel=0, role='ground')
    for i in range(4):
        for j in range(4): a.box((qx - .072 + i * .048, qy - .092 + j * .038, G + .0040), (.010, .010, .0014), 'stripe', bevel=0, role='ground')
    a.box((qx, qy + .062, G + .0040), (.170, .0060, .0014), 'stripe', bevel=0, role='ground')
    cx0, cx1 = -.092, .118                                                    # the assault course on trodden earth between logs
    a.box(((cx0 + cx1) / 2, .182, G + .0006), (cx1 - cx0, .262, .0040), 'earth', bevel=0, role='ground')
    for x in (cx0, cx1): a.cyl((x, .052, G + .003), 'y', .0050, .0050, .260, 'bk_timber', segs=6, bevel=0)
    for y in (.052, .312): a.cyl((cx0, y, G + .003), 'x', .0050, .0050, cx1 - cx0, 'bk_timber', segs=6, bevel=0)
    wx = -.042                                                                # a climbing wall of planks on braced posts, a rope over it
    for u in (-.036, .036):
        a.box((wx + u, .100, G + .050), (.008, .009, .104), 'bk_timber', bevel=0); a.beam((wx + u, .097, G + .084), (wx + u, .062, G), .0032, 'bk_timber', segs=4)
    for j in range(5): a.box((wx, .1065, G + .012 + j * .0185), (.084, .005, .0165), 'bk_timber', bevel=0)
    a.beam((wx + .012, .112, G + .094), (wx + .012, .113, G + .004), .0020, 'sandbag', segs=4); a.beam((wx + .012, .112, G + .094), (wx + .012, .094, G + .090), .0020, 'sandbag', segs=4)
    for y in (.182, .246):                                                    # two hurdles
        for u in (-.034, .034): a.box((wx + u, y, G + .019), (.007, .007, .040), 'bk_timber', bevel=0)
        a.box((wx, y, G + .036), (.082, .006, .008), 'bk_timber', bevel=0); a.box((wx, y, G + .018), (.068, .005, .006), 'bk_timber', bevel=0)
    gx0, gx1, gy0, gy1 = .022, .098, .078, .288                               # the crawl: wire knee high on short posts
    for k in range(5):
        y = gy0 + k * (gy1 - gy0) / 4
        for x in (gx0, gx1): a.box((x, y, G + .015), (.007, .007, .032), 'bk_timber', bevel=0)
        a.beam((gx0, y, G + .029), (gx1, y, G + .029), .0013, 'steel', segs=3)
        if k < 4:
            y2 = y + (gy1 - gy0) / 4
            for (p, q) in ((gx0, gx1), (gx1, gx0)): a.beam((p, y, G + .029), (q, y2, G + .029), .0011, 'steel', segs=3)
    for f in (0., .5, 1.): a.beam((gx0 + (gx1 - gx0) * f, gy0, G + .029), (gx0 + (gx1 - gx0) * f, gy1, G + .029), .0011, 'steel', segs=3)
    dk_bag_run(a, [(.180, .352), (.420, .352)], rows=4, z0=G, seed=77, L=.032, W=.021, H=.0135)               # the range: a bank of bags, three targets before it
    for k in range(3):
        x = .222 + k * .078
        a.box((x, .327, G + .048), (.030, .004, .036), 'hq_wall', bevel=0); a.beam((x, .330, G), (x, .330, G + .040), .0026, 'timber', segs=4)
        a.box((x, .3245, G + .050), (.012, .002, .014), 'emb_rim', bevel=0, role='detail')
    a.box((-.420, .316, G + .008), (.050, .046, .018), 'hq_trim', bevel=.003)                                  # the flag's step
    n0 = len(a.parts)                                                         # the back lot: coke, crates under a net, bins
    camo_net(a, .215, -.395, .150, .130, .100)
    pallet_stack(a, .180, -.395, 2); crates(a, .222, -.390, 2)
    drums(a, .180, -.480, 4); drums(a, .150, -.325, 2)
    for k in range(3): a.box((-.440 + k * .046, -.470, .024), (.038, .036, .046), 'olive', bevel=.002); a.box((-.440 + k * .046, -.470, .049), (.042, .040, .005), 'sidingd', bevel=0, role='detail')
    kit_lift(a, n0, G)
    for (x, y) in ((-.478, .045), (.138, .345)): floodlight(a, x, y, .36, role='pole')
    # ---------------------------------------------------------------- records
    a.wall(-.17, -.2, .62, .44); a.wall(.3, .02, .36, .54); a.wall(.3, .37, .26, .04)
    a.mark(xd, yd + .080, .131, .130, .013, .005)
    a.flag(-.420, .316, .60)
    a.accent(-.420, .316, G + .017, .030, .018, .028, .4)
    a.smoke(.40, -.17, zb + .260, False, .22)
    emblem(a, -.366, ym + .112, roof(.112), .100, -math.atan(sl))
    # ================================================================ damage
    from se_buildkit import Blast, vnoise
    a.blast_override = {
        1: [Blast((-.420, ym - .100, roof(.100) - .010), .105, .080), Blast((.385, .165, .135), .085, .080), Blast((x1 - .020, y1 - .010, EV - .010), .085, .085)],
        2: [Blast((.085, -.215, .370), .210, .240, collapse=True), Blast((.330, -.090, .165), .165, .150, collapse=True), Blast((x0 + .010, y1 - .010, EV - .020), .100, .110),
            Blast((-.350, ym - .120, roof(.120)), .085, .070), Blast((.185, .200, .130), .070, .070)]}

    def settle(b, areas):
        """The bare frame goes where it stands higher than z; with ragged every other face above about z too."""
        A = b.a; dead = []
        for f in A.bm.faces:
            q = f.calc_center_median()
            for (ax0, ax1, ay0, ay1, z, ragged) in areas:
                if not (ax0 < q.x < ax1 and ay0 < q.y < ay1): continue
                if A.key_of(f).split('~')[0] == 'frame':
                    if max(v.co.z for v in f.verts) > z: dead.append(f)
                elif ragged and q.z > z + (vnoise(q, 26, 5) - .5) * .05: dead.append(f)
                break
        if dead: bmesh.ops.delete(A.bm, geom=dead, context='FACES')

    def fallen_tower(b):
        """The water tower buckled: the tank on its side by the footings, its roof off, the legs folded under it."""
        A = b.a; kit_drop(a, b, 'tower'); n = 10 if b.lod else 18
        d = (-.96, .28, -.02)
        P = lambda f, z=.076: (.372 + d[0] * f, -.437 + d[1] * f, z)
        b.new_pid(); A.cyl(P(0), d, .068, .068, .104, 'olive~1', segs=n, bevel=0)
        for f in (.010, .050, .092): b.new_pid(); A.cyl(P(f), d, .0695, .0695, .005, 'sidingd~1', segs=n, bevel=0)
        b.new_pid(); A.cyl(P(-.002), (.96, -.28, 0), .060, .060, .002, 'interior', segs=n, bevel=0)
        b.new_pid(); A.cyl((.445, -.330, .030), (.35, .25, .9), .078, .012, .046, 'roof_bar~1', segs=n, bevel=0)
        b.new_pid(); A.cyl((.392, -.443, .070), (.93, -.28, .22), .088, .088, .006, 'sidingd~2', segs=n, bevel=0)
        for (x, y, z, q) in ((.469, -.371, .012, (.402, -.395, .150)), (.469, -.479, .012, (.400, -.470, .135)), (.361, -.479, .012, (.330, -.505, .030)), (.440, -.500, .022, (.290, -.490, .020)), (.402, -.395, .150, (.465, -.300, .020))):
            b.new_pid(); A.beam((x, y, z), q, .0056, 'steel~1', segs=5)

    def hurt(b, stage):
        rest = ((x0 - .03, x1 + .03, y0 - .03, y1 + .05, EV - .004, False),)
        settle(b, rest if stage == 1 else ((-.058, x1 + .04, y0 - .04, y1 + .04, EV - .016, True),) + rest)
        if stage == 1: return
        kit_drop(a, b, 'flue'); fallen_tower(b)
        b.new_pid(); b.a.beam((.360, -.230, zb + .030), (.250, -.130, zb + .012), .0130, 'siding~1', segs=8)     # the kitchen's flue, on the hall's floor
        for (p, q) in (((.030, y1 - .010, EV - .014), (.010, -.200, .150)), ((-.050, y0 + .010, EV - .014), (.040, -.230, .120)), ((.100, y0 + .010, EV - .020), (.070, -.200, .100))):   # rafters down in the open end
            b.new_pid(); b.a.beam(p, q, .0060, 'timber~2', segs=4)
        b.slab(.010, -.260, .175, .150, .120, .009, .42, .3, 'roof_bar~1'); b.slab(.070, -.140, .140, .110, .130, .009, -.38, 1.2, 'roof_bar~2')
        b.new_pid(); b.heap(.060, -.225, .075, .110, .090, ['brick~1', 'rubble', 'brick', 'timber~2'], 16)
    a.damage_extra = hurt

    def ruin(b):
        """s3: the west gable and a chimney still stand, with the front wall of the middle bay to its first floor; the mess hall is bare hoops."""
        A = b.a; kit_drop(a, b, 'stair'); kit_drop(a, b, 'flue')
        def wall(pts, axis, p, key, th=.020):
            b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        def box(c, s, key): b.new_pid(); A.box(c, s, key, bevel=0)
        wall([(y0, G), (y1, G), (y1, .130), (y1 - .045, .165), (y1 - .070, .250), (y1 - .110, .268), (ym + .012, .345), (ym - .030, .362), (ym - .075, .312), (y0 + .060, .292), (y0 + .035, .245), (y0, .262)], 'x', x0, 'brick~1')
        wall([(x0, G), (x0 + .210, G), (x0 + .190, .085), (x0 + .125, .130), (x0 + .100, .215), (x0 + .040, .235), (x0, .262)], 'y', y0, 'brick~1')
        box((x0, y0, .145), (.030, .030, .265), 'hq_trim~1'); box((x0 + .008, ym - .040, z0 + ST), (.028, .270, .012), 'hq_trim~1'); box((x0 + .055, y0 + .008, z0 + ST), (.110, .028, .012), 'hq_trim~1')
        for (v, zz) in ((ym - .120, .101), (ym, .101), (ym + .120, .098), (ym - .120, .221), (ym, .221)): box((x0 + .009, v, zz), (.026, .044, .056), 'interior')
        for (u, zz) in ((x0 + .050, .101), (x0 + .050, .200), (x0 + .148, .070)): box((u, y0 + .009, zz), (.044, .026, .052), 'interior')
        wall([(xd - bw, G), (xd + bw, G), (xd + bw, .110), (xd + .055, .148), (xd + .010, .140), (xd - .030, .175), (xd - .055, .235), (xd - bw, .250)], 'y', yd - .020, 'brick~1')
        box((xd - bw + .008, yd - .004, .135), (.024, .018, .240), 'hq_trim~1'); box((xd, yd - .008, .052), (.060, .028, .096), 'interior'); box((xd, yd - .002, .108), (.092, .020, .012), 'hq_trim~1')
        cx, cy = -.150, ym - .060                                             # the chimney
        box((cx, cy, .185), (.050, .042, .340), 'brick~1'); box((cx + .006, cy + .002, .362), (.030, .026, .030), 'brick~2')
        b.new_pid(); b.heap(xm + .040, ym, .250, .165, .110, ['brick~1', 'brick~2', 'rubble', 'hq_trim~1', 'brick'], 36)
        b.new_pid(); b.heap(-.330, ym + .020, .120, .140, .095, ['brick~1', 'rubble', 'brick~2', 'brick'], 18)
        b.new_pid(); b.heap(.010, y1 + .025, .120, .060, .045, ['brick~1', 'rubble', 'rubble2'], 12)
        for (x, y, z, w, d, tilt, yaw, k) in ((-.330, -.180, .135, .200, .150, .42, .15, 'roof_bar~1'), (-.060, -.190, .140, .230, .160, .40, -.12, 'roof_bar~1'), (.050, -.300, .110, .190, .140, -.36, .20, 'roof_bar~2'),
                                              (-.260, -.320, .120, .180, .130, -.44, -.10, 'roof_bar~1'), (.250, .110, .075, .160, .180, .16, .30, 'roof_bar~1'), (.360, -.080, .070, .150, .190, -.18, -.25, 'roof_bar~2'),
                                              (.330, .220, .055, .140, .110, .22, 1.1, 'roof_bar~1')): b.slab(x, y, z, w, d, .008, tilt, yaw, k)
        for (p, q) in (((-.400, -.260, .090), (-.200, -.200, .235)), ((-.080, -.330, .070), (.030, -.180, .210)), ((-.250, -.100, .080), (-.280, -.300, .200)), ((.090, -.110, .050), (-.020, -.240, .180))):
            b.new_pid(); A.beam(p, q, .0060, 'timber~2', segs=4)
        for (y, k0, k1) in ((-.150, 0, 9), (-.020, 0, 6), (.120, 3, 10), (.225, 0, 10)):                      # the bare hoops of the mess hall
            pts = arch_pts(nc, nw - .010, nh, n=10, z0=zb)
            for k in range(k0, k1): b.new_pid(); A.beam((pts[k][0], y, pts[k][1]), (pts[k + 1][0], y, pts[k + 1][1]), .0042, 'steel~2', segs=4)
            if k0 == 3: b.new_pid(); A.beam((pts[3][0], y, pts[3][1]), (pts[3][0] - .030, y + .020, .030), .0042, 'steel~2', segs=4)
        b.new_pid(); A.beam((nc, .120, zb + nh - .004), (nc, .225, zb + nh - .004), .0040, 'steel~2', segs=4)
        fallen_tower(b)
    a.ruin_extra = ruin
    return finish(a)
