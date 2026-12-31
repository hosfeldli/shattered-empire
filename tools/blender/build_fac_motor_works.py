# Shattered Empires — the vehicle works (Bld_motor_works): a sawtooth assembly hall with a brick office block.
# Run by build_buildings.py in its own namespace after the kit; replaces vehicle_works() there. docs/art/BASE_KIT.md.
#
#   hall     two bays wide under three sawteeth: blue grey slopes, a band of glazing in every tooth that looks to the front;
#            siding walls over a brick base between pale concrete piers, a parapet front with two numbered vehicle doors
#   offices  three storeys of brick in the kit's window grammar, a flat roof with the sign, a stair tower against the hall
#   annex    a low compressor house along the back, its tanks and a thin flue
#   yard     an inspection ramp with a pit, a pillar jib crane over the engine stands, tyre and track racks, painted lanes
# The doors (FacilityDoors.cs, FACILITY_DOORS) are at (.10, .09) and (-.30, .09), .30 x .23. The two roof stacks under the
# client's spinning cowls (CityRenderer.Activity.cs) are at x .0225 and .1175, y -.39, their heads at .398.

PAL.update({'mw_glass': ((.33, .41, .44), GLASS), 'mw_sign': ((.25, .34, .43), PLAIN)})
finalize_palette()

def mw_yard(a, cx=0., cy=-.08, w=1.04, d=.90):
    """The lot: a slab, a pale kerb and paving inside it. Returns the paving's height."""
    a.prism(rounded_outline(cx, cy, w, d, .09), 'z', -.13, .008, 'concrete2', bevel=.008, role='ground')
    a.prism(rounded_outline(cx, cy, w - .022, d - .022, .080), 'z', .006, .015, 'hq_trim', bevel=0, role='ground')
    a.prism(rounded_outline(cx, cy, w - .050, d - .050, .068), 'z', .010, .0165, 'hq_yard', bevel=0, role='ground')
    return .0165

def mw_window(a, x, y, z, ang, w, h, nx=3, ny=3, key='window', sill=True):
    """A steel shop window: many small panes in a dark frame, on a wall that faces ang; z its middle."""
    s, c = math.sin(ang), math.cos(ang)
    def bar(u, out, z0, z1, ww, dd, k, role='detail'):
        a.obox(x + c * u + s * out, y - s * u + c * out, z0, z1, ww, dd, ang, k, bevel=0, role=role)
    bar(0, .001, z - h / 2 - .006, z + h / 2 + .006, w + .012, .008, 'hq_frame')
    bar(0, .003, z - h / 2, z + h / 2, w, .007, key, 'glass')
    for i in range(1, nx): bar((i / nx - .5) * w, .004, z - h / 2, z + h / 2, .0030, .007, 'hq_frame')
    for j in range(1, ny): bar(0, .004, z + (j / ny - .5) * h - .0015, z + (j / ny - .5) * h + .0015, w, .007, 'hq_frame')
    if sill: bar(0, .006, z - h / 2 - .014, z - h / 2 - .005, w + .022, .016, 'hq_trim')

MW_SEG = {'1': 'bc', '2': 'abged', '3': 'abgcd'}
def mw_digit(a, x, y, z, h, ch, key='white'):
    """A stencilled number on a front wall. The export mirrors x, so it is laid out mirrored here."""
    w = h * .52; t = h * .17
    for s in MW_SEG[ch]:
        u, v, ww, hh = {'a': (0, .5, 1, 0), 'g': (0, 0, 1, 0), 'd': (0, -.5, 1, 0), 'b': (.5, .25, 0, 1), 'c': (.5, -.25, 0, 1), 'f': (-.5, .25, 0, 1), 'e': (-.5, -.25, 0, 1)}[s]
        a.box((x - u * w, y, z + v * h), (w + t if ww else t, .003, t if ww else h * .5 + t), key, bevel=0, role='detail')

def mw_tyre(a, x, y, z, d, r=.026, w=.018):
    a.cyl((x, y, z), d, r, r, w, 'rubber', segs=10, bevel=0)
    e = tuple(p + q * (w + .0004) for p, q in zip((x, y, z), d))
    a.cyl(e, d, r * .55, r * .55, .0008, 'siding', segs=8, bevel=0, role='detail')

def mw_engine(a, x, y, z, ang):
    """A tank's power pack on a stand: the block, two banks of cylinders, the fan drum, the gearbox."""
    s, c = math.sin(ang), math.cos(ang)
    P = lambda u, v: (x + c * u + s * v, y - s * u + c * v)
    for v in (-.030, .030): px, py = P(0, v); a.obox(px, py, z, z + .012, .058, .007, ang, 'timber', bevel=0)
    a.obox(x, y, z + .012, z + .040, .034, .082, ang, 'gun', bevel=.003)
    for u in (-.013, .013):
        px, py = P(u, .006); a.obox(px, py, z + .038, z + .054, .014, .056, ang, 'siding', bevel=0)
        for k in range(3): qx, qy = P(u * 1.9, -.012 + k * .018); a.obox(qx, qy, z + .034, z + .041, .012, .006, ang, 'rust', bevel=0, role='detail')
    px, py = P(0, .041); a.cyl((px, py, z + .030), (s, c, 0), .017, .017, .010, 'dark', segs=10, bevel=0)
    px, py = P(0, -.050); a.obox(px, py, z + .014, z + .036, .026, .022, ang, 'olive', bevel=0)

def vehicle_works():
    t = 'motor_works'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = mw_yard(a)
    # ---------------------------------------------------------------- the yard's paint: two lanes out of the doors, their numbers' colour
    for x in (.10, -.30):
        a.box((x, .225, G + .0006), (.290, .260, .0022), 'apron', bevel=0, role='ground')
        for s in (-1, 1): a.box((x + s * .148, .225, G + .0012), (.0055, .262, .0022), 'stripe', bevel=0, role='ground')
        for k in range(3): a.box((x, .165 + k * .060, G + .0010), (.0055, .030, .0022), 'stripe', bevel=0, role='ground')
        a.box((x, .098, G + .0014), (.300, .010, .0030), 'steel', bevel=0, role='ground')                     # the door's sill
    # ---------------------------------------------------------------- the hall
    x0, x1, y0, y1 = -.495, .300, -.415, .090
    xm, ym = (x0 + x1) / 2, (y0 + y1) / 2
    EV = .286
    a.box((-.10, -.20, G + .010), (.80, .60, .030), 'conc_d', bevel=.003)
    a.box((xm, ym, (G + EV) / 2), (x1 - x0, y1 - y0, EV - G), 'siding', bevel=.003)
    a.box((xm, ym, G + .048), (x1 - x0 + .006, y1 - y0 + .0, .070), 'brick', bevel=0)                         # the brick base under the siding
    a.box((xm, ym, G + .086), (x1 - x0 + .012, y1 - y0 + .0, .008), 'hq_trim', bevel=0)
    # the sawteeth: every tooth rises to the back, its glass looks to the front
    n, ty0, ty1, TH = 3, y0, y1 - .030, .084
    dp = (ty1 - ty0) / n
    for k in range(n):
        ya, yb = ty0 + k * dp, ty0 + (k + 1) * dp                                                             # back foot, front foot (glass)
        a.prism([(ya, EV - .004), (yb, EV - .004), (yb, EV + TH), (ya, EV + .012)], 'x', x0 + .002, x1 - .002, 'siding', bevel=0)
        sl = (TH - .012) / dp
        works = [(ya - .004, EV + .012 - .004 * sl), (yb + .014, EV + TH + .014 * sl), (yb + .014, EV + TH + .014 * sl + .009), (ya - .004, EV + .021 - .004 * sl)]
        a.prism(works, 'x', x0 - .014, x1 + .010, 'roof_veh', bevel=0)
        for (u0, u1) in ((x0 - .014, -.100), (-.100, x1 + .010)):                                             # the pale edge of the tooth, bay by bay
            a.box(((u0 + u1) / 2, yb + .015, EV + TH + .014 * sl + .003), (u1 - u0, .006, .016), 'hq_trim', bevel=0, role='detail')
            if k < n - 1: a.box(((u0 + u1) / 2, yb + .012, EV + .014), (u1 - u0 - .02, .022, .010), 'sidingd', bevel=0, role='detail')   # the valley gutter
        for xe in (x0 - .015, x1 + .011): a.prism([(p[0], p[1] - .004 if i < 2 else p[1] + .003) for i, p in enumerate(works)], 'x', xe - .004, xe + .004, 'hq_trim', bevel=0)
        for i in range(2):                                                                                    # the glazing, one long frame per bay
            gx0, gx1 = (x0 + .022, -.112) if i == 0 else (-.088, x1 - .022)
            zg0, zg1 = EV + .020, EV + TH - .007
            a.box(((gx0 + gx1) / 2, yb + .002, (zg0 + zg1) / 2), (gx1 - gx0 + .010, .008, zg1 - zg0 + .010), 'hq_frame', bevel=0, role='detail')
            a.box(((gx0 + gx1) / 2, yb + .004, (zg0 + zg1) / 2), (gx1 - gx0, .008, zg1 - zg0), 'mw_glass', bevel=0, role='glass')
            for j in range(1, 8): a.box((gx0 + (gx1 - gx0) * j / 8, yb + .006, (zg0 + zg1) / 2), (.0040, .007, zg1 - zg0), 'hq_frame', bevel=0, role='detail')
            a.box(((gx0 + gx1) / 2, yb + .006, zg0 + (zg1 - zg0) * .5), (gx1 - gx0, .007, .0035), 'hq_frame', bevel=0, role='detail')
        for x in (-.40, -.20, .0, .20) if k else (-.36, -.20):                                                 # extract cowls below the crest
            yv = yb - .045; zv = EV + .021 + (yv - ya) * sl
            a.cyl((x, yv, zv - .012), 'z', .0125, .0115, .030, 'siding', segs=8, bevel=0); a.cyl((x, yv, zv + .018), 'z', .018, .007, .009, 'sidingd', segs=8, bevel=0, role='detail')
    # the front: a parapet over two framed doors, piers, number panels, a band of lights over each door
    a.box((xm, y1 - .014, EV + .014), (x1 - x0, .028, .036), 'hq_wall', bevel=0)
    a.box((xm, y1 - .012, EV + .035), (x1 - x0 + .012, .040, .009), 'hq_trim', bevel=.002)
    for x in (x0 + .006, -.10, x1 - .012):
        a.box((x, y1 + .003, (G + EV + .030) / 2), (.040 if x != -.10 else .060, .024, EV + .030 - G), 'hq_trim', bevel=.003)
        a.box((x, y1 + .005, G + .022), (.050 if x != -.10 else .070, .034, .044), 'conc_d', bevel=.002)
    for (x, ch) in ((.10, '1'), (-.30, '2')):
        roller_door(a, x, y1, .30, .23)
        mw_window(a, x, y1, .277, 0., .270, .020, 9, 1, sill=False)
    for (x, ch) in ((.10, '1'), (-.30, '2')):
        a.box((x, y1 + .004, EV + .034), (.078, .026, .068), 'hq_wall', bevel=.002); a.box((x, y1 + .006, EV + .070), (.090, .032, .008), 'hq_trim', bevel=0)
        a.box((x, y1 + .017, EV + .034), (.056, .004, .052), 'mw_sign', bevel=0, role='detail'); mw_digit(a, x, y1 + .020, EV + .034, .034, ch)
    for x in (.10 - .172, .10 + .172, -.30 - .172, -.30 + .172):
        a.cyl((x, y1 + .040, G), 'z', .0065, .006, .036, 'hazard', segs=8, bevel=0)
    for x in (.02, .18, -.38, -.22):                                                                          # lamps over the doors
        a.beam((x, y1 + .012, EV + .020), (x, y1 + .036, EV + .026), .002, 'steel', segs=3); a.cyl((x, y1 + .036, EV + .012), 'z', .011, .005, .013, 'hq_frame', segs=8, bevel=0, role='detail')
    # the west side and the rear: piers, tall shop windows, downpipes under every valley
    for k in range(n + 1):
        yy = y0 + .012 + k * (y1 - y0 - .024) / n
        if 0 < k < n: a.box((x0 - .003, yy, (G + EV) / 2), (.018, .026, EV - G), 'hq_trim', bevel=0)
        if k == 0: a.box((x0 + .008, y0 + .008, (G + EV) / 2), (.034, .034, EV - G), 'hq_trim', bevel=.002)
        if k < n:
            yw = yy + (y1 - y0 - .024) / n / 2
            mw_window(a, x0, yw, .180, -math.pi / 2, .110, .110, 5, 4)
    for k in range(1, n): a.parts.append(('beam', ((x0 - .017, y0 + .012 + k * (y1 - y0 - .024) / n, G), (x0 - .017, y0 + .012 + k * (y1 - y0 - .024) / n, EV + .006), .0045, 'sidingd'), {'segs': 5}, 'detail'))
    a.box((xm, y0 - .002, EV + .004), (x1 - x0 + .010, .014, .014), 'hq_trim', bevel=0)
    nb = 6
    for k in range(nb + 1):
        x = x0 + .012 + k * (x1 - x0 - .024) / nb
        if 0 < k: a.box((x, y0 - .003, (G + EV) / 2), (.024, .018, EV - G), 'hq_trim', bevel=0)
        if k < nb: mw_window(a, x + (x1 - x0 - .024) / nb / 2, y0, .222, math.pi, .080, .056, 4, 2, sill=True)
    # roof stacks under the client's spinning cowls
    for x in (.0225, .1175):
        a.cyl((x, -.39, EV + .010), 'z', .022, .020, .388 - EV - .010, 'sidingd', segs=10, bevel=0, role='pole'); a.cyl((x, -.39, .330), 'z', .026, .026, .008, 'hq_frame', segs=10, bevel=0, role='detail')
    # ---------------------------------------------------------------- the annex along the back: compressors, a thin flue
    a.prism([(-.492, G), (y0, G), (y0, .150), (-.492, .118)], 'x', x0 + .010, .120, 'brick', bevel=.002)
    a.prism([(-.502, .115), (y0, .150), (y0, .159), (-.502, .124)], 'x', x0, .130, 'roof_veh', bevel=0)
    a.box(((x0 + .130) / 2, -.504, .115), (.130 - x0, .007, .008), 'sidingd', bevel=0, role='detail')
    for k in range(4):
        x = x0 + .085 + k * .150
        if k != 1: mw_window(a, x, -.492, .076, math.pi, .074, .052, 4, 2)
        else:
            for u in (-.022, .022): a.box((x + u, -.495, G + .042), (.040, .008, .080), 'sidingd', bevel=0, role='detail')
            a.box((x, -.498, G + .088), (.100, .014, .008), 'hq_trim', bevel=0, role='detail')
        for s in ((-1, 1) if k == 0 else (1,)): a.box((x + s * .075, -.493, (G + .110) / 2), (.020, .014, .110 - G), 'hq_trim', bevel=0)
    a.cyl((-.440, -.455, .120), 'z', .0165, .0145, .330, 'sidingd', segs=10, bevel=0, role='pole'); a.cyl((-.440, -.455, .450), 'z', .022, .022, .006, 'hq_frame', segs=10, bevel=0, role='pole'); a.cyl((-.440, -.455, .456), 'z', .010, .010, .012, 'hq_frame', segs=8, bevel=0, role='pole')
    a.cyl((-.440, -.455, .134), 'z', .024, .020, .014, 'hq_frame', segs=10, bevel=0, role='detail')
    n0 = len(a.parts)                                                                                         # two air receivers on a slab beside it
    a.box((.212, -.462, .006), (.150, .078, .014), 'hq_trim', bevel=0)
    for x in (.178, .246):
        a.cyl((x, -.462, .020), 'z', .026, .026, .086, 'siding', segs=12, bevel=0); a.cyl((x, -.462, .106), 'z', .026, .010, .014, 'siding', segs=12, bevel=0)
        a.cyl((x, -.462, .050), 'z', .0268, .0268, .006, 'hazard', segs=12, bevel=0, role='detail')
        for (u, v) in ((-1, -1), (1, 1)): a.beam((x + u * .018, -.462 + v * .018, .010), (x + u * .018, -.462 + v * .018, .026), .0035, 'steel', segs=4)
    a.beam((.178, -.462, .118), (.178, -.420, .118), .004, 'steel', segs=4); a.beam((.246, -.462, .118), (.246, -.420, .118), .004, 'steel', segs=4)
    kit_lift(a, n0, G)
    # ---------------------------------------------------------------- the offices: three storeys of brick, a flat roof with the sign
    ox0, ox1, oy0, oy1 = .312, .532, -.472, -.030
    z0 = G + .018
    a.box((.42, -.25, G + .010), (.236, .458, .030), 'conc_d', bevel=.003)
    skip = {(3, f, i) for f in (0, 1) for i in range(4)} | {(3, 2, 3)} | {(0, 0, 0)} | {(3, 2, 0)}
    kit_block(a, ox0, ox1, oy0, oy1, z0, 3, (2, 4), wall='brick', piers=False, skip=skip, ww=.050, wh=.058)
    for (x, y) in ((ox0, oy0), (ox1, oy0), (ox1, oy1), (ox0, oy1)): a.box((x, y, z0 + 1.5 * ST), (.030, .030, 3 * ST), 'hq_trim', bevel=.003)   # quoins
    deck = kit_flat_roof(a, ox0, ox1, oy0, oy1, z0 + 3 * ST, .026)
    a.box((.345, -.400, deck + .030), (.066, .100, .064), 'brick', bevel=.002); a.box((.345, -.400, deck + .065), (.078, .112, .009), 'hq_trim', bevel=.001)   # the stair head
    a.box((.380, -.400, deck + .028), (.005, .036, .052), 'door', bevel=0, role='detail')
    kit_ac(a, .462, -.405, deck, .080, .060); kit_ac(a, .400, -.068, deck, .056, .044)
    a.box((.490, -.300, deck + .010), (.016, .150, .014), 'siding', bevel=0, role='detail')
    for (x, y, h) in ((.512, -.455, .13), (.500, -.440, .09)): a.cyl((x, y, deck), 'z', .003, .0016, h, 'dark', segs=5, bevel=0)
    # the entrance: a canopy on two posts with the team's plate, steps, a double door
    dx = ox0 + (ox1 - ox0) / 4 + .010
    for u in (-.021, .021): a.box((dx + u, oy1 + .004, z0 + .043), (.039, .009, .086), 'door', bevel=0, role='detail')
    a.box((dx, oy1 + .003, z0 + .092), (.092, .008, .008), 'hq_trim', bevel=0, role='detail')
    for j in range(2): a.box((dx + .020, oy1 + .034 - j * .006, G + .005 + j * .007), (.150 - j * .012, .070 - j * .012, .010), 'hq_trim', bevel=.001)
    a.box((.42, oy1 + .034, z0 + .104), (.190, .070, .012), 'hq_trim', bevel=.002); a.box((.42, oy1 + .034, z0 + .111), (.176, .056, .004), 'roofl', bevel=0, role='detail')
    for x in (.336, .504): a.cyl((x, oy1 + .058, G), 'z', .0055, .0055, .112, 'hq_frame', segs=6, bevel=0)
    # ---------------------------------------------------------------- the yard: the inspection ramp, the jib crane, engines, tyres, tracks
    for s in (-1, 1):
        rx = .406 + s * .038
        a.prism([(.120, G), (.345, G), (.325, G + .030), (.170, G + .030)], 'x', rx - .013, rx + .013, 'hq_trim', bevel=0)
        for u in (-.012, .012): a.box((rx + u, .2475, G + .032), (.003, .150, .006), 'hazard', bevel=0, role='detail')
    a.box((.406, .2350, G + .0008), (.048, .200, .002), 'coal', bevel=0, role='ground')                       # the pit between the ramps
    for k in range(5): a.box((.406, .165 + k * .035, G + .004), (.052, .004, .004), 'steel', bevel=0, role='detail')
    px, py, ph = .285, .135, .300                                                                             # a pillar jib crane, clear of the first door
    a.box((px, py, G + .010), (.060, .060, .020), 'hq_trim', bevel=.003); a.box((px, py, G + .034), (.030, .030, .030), 'hazard', bevel=0, role='detail')
    a.cyl((px, py, G + .018), 'z', .0115, .0095, ph - G - .018, 'crane', segs=10, bevel=0, role='pole')
    ex, ey = .455, .085
    d = math.hypot(ex - px, ey - py); ux, uy = (ex - px) / d, (ey - py) / d
    P = lambda f, z: (px + ux * f, py + uy * f, z)
    n0 = len(a.parts)
    a.cyl((px, py, ph - .012), 'z', .017, .017, .030, 'crane', segs=10, bevel=0)
    a.obox(px + ux * .105, py + uy * .105, ph, ph + .016, .010, .240, math.atan2(ux, uy), 'crane', bevel=0)
    a.beam(P(0, ph + .050), P(.170, ph + .014), .0030, 'steel', segs=4); a.beam((px, py, ph), (px, py, ph + .054), .0055, 'crane', segs=6)
    a.obox(px + ux * .150, py + uy * .150, ph - .016, ph + .002, .022, .026, math.atan2(ux, uy), 'hq_frame', bevel=0)
    a.beam(P(.150, ph - .010), P(.150, .150), .0016, 'dark', segs=3); a.box(P(.150, .146), (.012, .012, .016), 'crane', bevel=0)
    for u in (-.026, .026): a.beam(P(.150, .142), (P(.150, 0)[0] + u, P(.150, 0)[1], .112), .0013, 'dark', segs=3)
    n1 = len(a.parts)
    cx, cy = P(.150, 0)[:2]
    a.box((cx, cy, .098), (.074, .040, .028), 'gun', bevel=.003); a.box((cx, cy, .117), (.052, .030, .012), 'siding', bevel=0); a.cyl((cx + .037, cy, .100), 'x', .016, .016, .009, 'dark', segs=10, bevel=0)
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('jib',)
    mw_engine(a, .318, .225, G, .08); crates(a, .298, .312, 1)
    for s in (0, 1):                                                                                          # the tyre rack: a steel frame, two tiers
        a.box((.503, .245, G + .010 + s * .062), (.030, .180, .004), 'steel', bevel=0)
        for k in range(6): mw_tyre(a, .494, .170 + k * .030, G + .038 + s * .062, (0, 1, 0), .026, .017)
    for y in (.158, .332):
        for x in (.489, .516): a.beam((x, y, G), (x, y, G + .118), .0030, 'steel', segs=4)
    for k in range(5): a.box((-.092 + (k % 2) * .004, .140 + k * .001, G + .006 + k * .011), (.100, .044, .009), 'gun' if k % 2 else 'dark', bevel=0)   # track links, stacked between the doors
    drums(a, -.478, .150, 4); pallet_stack(a, -.108, .225, 2, tarp=True); crates(a, -.122, .305, 2)
    for (x, y) in ((.282, .352), (-.490, .345)): floodlight(a, x, y, .36, role='pole')
    # ---------------------------------------------------------------- records
    for x in (-.30, .10): a.accent(x, y1 + .017, .262, .2, .012, .012, .4)
    a.wall(-.1, -.2, .8, .6); a.wall(.42, -.25, .24, .46)
    a.mark(.42, oy1 + .071, z0 + .104, .16, .012, .005)
    a.flag(-.48, .30, .42)
    emblem(a, .425, -.205, deck - .001, .140)
    # ================================================================ damage
    from se_buildkit import Blast, vnoise
    a.blast_override = {
        1: [Blast((-.420, .030, .365), .115, .090), Blast((.515, -.050, .395), .080, .085), Blast((-.300, -.480, .140), .070, .065)],
        2: [Blast((-.375, -.090, .365), .215, .220, collapse=True), Blast((.500, -.060, .370), .135, .180), Blast((-.260, -.480, .130), .125, .110),
            Blast((.200, -.330, .360), .085, .080)]}
    def settle(b, areas):
        """The bare frame goes where it stands higher than z or on nothing; with ragged every other face above about z too."""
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

    def fallen_jib(b, lie):
        """The jib crane lies in the yard beside its foot."""
        kit_drop(a, b, 'jib')
        for (p, q, r, k) in lie: b.new_pid(); b.a.beam(p, q, r, k, segs=5)
        b.new_pid(); b.a.box((.385, .105, G + .018), (.074, .040, .034), 'gun~1', bevel=0)

    def hurt(b, stage):
        rest = ((x0 - .03, x1 + .02, y0 - .03, y1 + .03, EV + .002, False), (x0, .14, -.51, y0 - .03, .112, False))
        settle(b, rest if stage == 1 else ((x0 - .04, -.225, -.262, y1 + .04, EV - .004, True),) + rest)
        if stage == 1: return
        fallen_jib(b, (((.300, .115, G + .014), (.480, .060, G + .012), .0075, 'crane~1'), ((.330, .105, G + .024), (.470, .075, G + .010), .0030, 'steel~1')))
        for (p, q) in (((x0 + .010, .020, EV - .010), (-.330, -.020, .060)), ((x0 + .010, -.160, EV - .010), (-.300, -.120, .070)), ((-.205, -.205, EV + .002), (-.330, -.090, .080))):
            b.new_pid(); b.a.beam(p, q, .0065, 'frame', segs=4)
        b.slab(-.360, -.070, .085, .200, .150, .009, .34, .4, 'roof_veh~1'); b.slab(-.290, -.170, .110, .150, .120, .009, -.42, -.3, 'roof_veh~2')
    a.damage_extra = hurt

    def ruin(b):
        """s3: the pier between the doors with a strip of the front, the offices' back corner two storeys high, the sawteeth down on the floor."""
        A = b.a
        def wall(pts, axis, p, key, th=.020):
            b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        def box(c, s, key): b.new_pid(); A.box(c, s, key, bevel=0)
        wall([(-.140, G), (.300, G), (.300, .120), (.262, .150), (.262, .262), (.190, .270), (.120, .262), (.060, .285), (-.030, .275), (-.060, .322), (-.140, .310)], 'y', y1 - .024, 'hq_wall~1')
        box((-.10, y1 + .003, .165), (.060, .024, .300), 'hq_trim~1'); box((x1 - .012, y1 + .003, .085), (.040, .024, .150), 'hq_trim~1')
        box((.10, y1 - .002, .130), (.300, .012, .225), 'interior'); box((.10, y1 + .006, .252), (.330, .014, .016), 'hazard~1')
        b.slab(.085, y1 + .020, .075, .290, .150, .006, 1.25, .05, 'sidingd~1')                                # the first door's shutter, torn off its rail
        H = .300
        wall([(ox1, G), (ox0 + .040, G), (ox0 + .060, .110), (ox0 + .100, .150), (ox0 + .110, .235), (ox0 + .160, .260), (ox1 - .030, H), (ox1, H - .020)], 'y', oy0, 'brick~1')
        wall([(oy0, G), (oy0 + .290, G), (oy0 + .270, .090), (oy0 + .200, .130), (oy0 + .180, .210), (oy0 + .100, .240), (oy0 + .070, H - .030), (oy0, H - .010)], 'x', ox1 - .020, 'brick~1')
        box((ox1, oy0, (G + H + .015) / 2), (.030, .030, H + .015 - G), 'hq_trim~1')
        for f in range(1, 3):
            z = z0 + ST * f
            box((ox1 - .060 + .012 * f, oy0 + .008, z), (.120 - .030 * f, .030, .013), 'hq_trim~1'); box((ox1 - .008, oy0 + .090 - .020 * f, z), (.030, .160 - .050 * f, .013), 'hq_trim~1')
        for (u, zz) in ((ox1 - .055, .101), (ox1 - .055, .221), (ox1 - .165, .101)): box((u, oy0 + .009, zz), (.050, .024, .058), 'interior')
        for (v, zz) in ((oy0 + .055, .101), (oy0 + .055, .221), (oy0 + .165, .101)): box((ox1 - .009, v, zz), (.024, .050, .058), 'interior')
        b.new_pid(); b.heap(-.110, -.160, .340, .220, .105, ['siding~1', 'hq_wall~1', 'rubble', 'brick~1', 'sidingd~1'], 38)
        b.new_pid(); b.heap(.405, -.215, .100, .185, .115, ['brick~1', 'rubble', 'brick', 'hq_trim~1'], 26)
        b.new_pid(); b.heap(-.330, .120, .130, .070, .045, ['hq_wall~1', 'rubble', 'rubble2'], 12)
        for (x, y, z, w, d, tilt, yaw, k) in ((-.340, -.060, .130, .250, .165, .40, .10, 'roof_veh~1'), (-.080, -.110, .140, .270, .160, .46, -.08, 'roof_veh~1'), (.170, -.150, .115, .210, .165, .34, .12, 'roof_veh~2'),
                                              (-.300, -.270, .135, .260, .160, -.36, -.12, 'roof_veh~1'), (.030, -.300, .125, .240, .150, .42, .20, 'roof_veh~1'), (-.130, -.450, .080, .260, .100, -.35, .05, 'roof_veh~2'),
                                              (.420, -.130, .140, .160, .150, .38, .40, 'roofl~1'), (.390, -.300, .125, .150, .140, -.42, -.30, 'hq_deck~1')): b.slab(x, y, z, w, d, .009, tilt, yaw, k)
        for (x, y, z, L, tilt, yaw) in ((-.200, .010, .120, .260, .25, .2), (.060, -.200, .150, .240, -.30, -.4), (-.400, -.200, .110, .200, .40, 1.2)):   # the glazing bars of the teeth
            for s in (-.012, .012): b.new_pid(); A.beam((x - math.cos(yaw) * L / 2, y - math.sin(yaw) * L / 2 + s, z - tilt * L / 2), (x + math.cos(yaw) * L / 2, y + math.sin(yaw) * L / 2 + s, z + tilt * L / 2), .0042, 'steel~2', segs=4)
        if not b.lod:
            for (x, y, z1, bend, ang) in ((-.470, -.050, .250, 0, 0), (-.470, -.220, .210, .5, .3), (-.300, -.390, .230, 0, 0), (-.100, -.390, .200, .5, 1.2), (.100, -.390, .240, 0, 0), (.270, -.250, .200, .4, 2.8)): b.column(x, y, .02, z1, bend, ang)
        fallen_jib(b, (((.300, .115, G + .014), (.480, .060, G + .012), .0075, 'crane~2'), ((.330, .105, G + .024), (.470, .075, G + .010), .0030, 'steel~2')))
        b.new_pid(); A.beam((-.440, -.470, .060), (-.200, -.505, .030), .0150, 'sidingd~2', segs=8)             # the compressor house's flue
    a.ruin_extra = ruin
    return finish(a)
