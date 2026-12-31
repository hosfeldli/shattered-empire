# Shattered Empires — the heavy weapons works (Bld_heavy_weapons): a gun foundry and assembly hall.
# Run by build_buildings.py in its own namespace after the kit; replaces heavy_weapons() there. docs/art/BASE_KIT.md.
#
#   nave     the tall assembly hall in brick between concrete piers, its gable to the front, an oxide red roof with a long
#            glazed monitor; clerestory windows over both aisles
#   aisles   west a lean-to machine shop with tall steel windows, east a two storey office under a flat roof, a stair tower
#   foundry  a lower brick wing with a louvred ridge and the one fat brick chimney of the base (smoke)
#   crane    the hall's own overhead crane: its runway comes out through the gable over the yard, a gun barrel on the hook
#   yard     a track out of the door, barrels on cradles, breech blocks and billets, the foundry's coke bays at the back
# The door (FacilityDoors.cs, FACILITY_DOORS) is at (.12, .05), .30 x .23; the crane's load hangs above what drives out.

PAL.update({'hw_brick': ((.595, .430, .360), BRICK)})   # the red brick, a little greyer, so the oxide roof stays the accent
finalize_palette()

def hw_broken_shaft(b, cx, cy, z0, r0, r1, h, slant, az, key):
    """A round shaft broken off: its rim falls by `slant` toward heading az, ragged, with the wall's thickness and a dark throat."""
    from se_buildkit import _hash
    A = b.a; n = 9 if b.lod else 15
    b.new_pid(); bm = A.bm
    def ring(f, zf): return [bm.verts.new((cx + math.sin(k * math.tau / n) * f(k), cy + math.cos(k * math.tau / n) * f(k), zf(k))) for k in range(n)]
    top = lambda k: h - slant * (.5 + .5 * math.cos(k * math.tau / n - az)) + (.020 if k % 5 < 2 else -.004) * (.4 + _hash(k, 3, 1, 7))
    lo, hi = ring(lambda k: r0, lambda k: z0), ring(lambda k: r1, top)
    ri, rd = ring(lambda k: r1 * .72, lambda k: top(k) - .003), ring(lambda k: r1 * .70, lambda k: h - slant - .035)
    outer = [bm.faces.new((lo[k], hi[k], hi[(k + 1) % n], lo[(k + 1) % n])) for k in range(n)]
    rim = [bm.faces.new((hi[k], ri[k], ri[(k + 1) % n], hi[(k + 1) % n])) for k in range(n)]
    inner = [bm.faces.new((ri[k], rd[k], rd[(k + 1) % n], ri[(k + 1) % n])) for k in range(n)] + [bm.faces.new(list(reversed(rd)))]
    for f in outer + rim + inner: f.normal_update()
    A._tag(outer, key + '~1'); A._tag(rim, key + '~2'); A._tag(inner, 'interior')

def hw_settle(b, areas):
    """Nothing hangs in the air: in each area (x0, x1, y0, y1, z, ragged) the bare frame goes where it stands higher than z, and
    with ragged also every other face above about z (the roof that lost its walls, the top of a gable)."""
    from se_buildkit import vnoise
    A = b.a; dead = []
    for f in A.bm.faces:
        q = f.calc_center_median()
        for (x0, x1, y0, y1, z, ragged) in areas:
            if not (x0 < q.x < x1 and y0 < q.y < y1): continue
            if A.key_of(f).split('~')[0] == 'frame':
                if max(v.co.z for v in f.verts) > z: dead.append(f)
            elif ragged and q.z > z + (vnoise(q, 26, 5) - .5) * .05: dead.append(f)
            break
    if dead: bmesh.ops.delete(A.bm, geom=dead, context='FACES')

def works_yard(a, cx=0., cy=-.08, w=1.04, d=.90):
    """The lot: a slab, a pale kerb and paving inside it. Returns the paving's height."""
    a.prism(rounded_outline(cx, cy, w, d, .09), 'z', -.13, .008, 'concrete2', bevel=.008, role='ground')
    a.prism(rounded_outline(cx, cy, w - .022, d - .022, .080), 'z', .006, .015, 'hq_trim', bevel=0, role='ground')
    a.prism(rounded_outline(cx, cy, w - .050, d - .050, .068), 'z', .010, .0165, 'hq_yard', bevel=0, role='ground')
    return .0165

def works_window(a, x, y, z, ang, w, h, nx=3, ny=3, key='window', sill=True):
    """A steel shop window: many small panes in a dark frame, on a wall that faces ang; z its middle."""
    s, c = math.sin(ang), math.cos(ang)
    def bar(u, out, z0, z1, ww, dd, k, role='detail'):
        a.obox(x + c * u + s * out, y - s * u + c * out, z0, z1, ww, dd, ang, k, bevel=0, role=role)
    bar(0, .001, z - h / 2 - .006, z + h / 2 + .006, w + .012, .008, 'hq_frame')
    bar(0, .003, z - h / 2, z + h / 2, w, .007, key, 'glass')
    for i in range(1, nx): bar((i / nx - .5) * w, .004, z - h / 2, z + h / 2, .0030, .007, 'hq_frame')
    for j in range(1, ny): bar(0, .004, z + (j / ny - .5) * h - .0015, z + (j / ny - .5) * h + .0015, w, .007, 'hq_frame')
    if sill: bar(0, .006, z - h / 2 - .014, z - h / 2 - .005, w + .022, .016, 'hq_trim')

def works_slope(a, axis, s0, s1, eave, ridge, t, key):
    """One roof slope as a sheet: eave and ridge are (across, z) of its underside, it runs along axis from s0 to s1."""
    a.prism([eave, ridge, (ridge[0], ridge[1] + t), (eave[0], eave[1] + t)], axis, s0, s1, key, bevel=0)

def works_emblem_y(a, cx, cy, z, size, tilt):
    """emblem() for a slope that falls along x (the roof's ridge runs front to back)."""
    t = a.t; ct, st = math.cos(tilt), math.sin(tilt)
    def P(u, v, h): return (cx + u * ct + h * st, cy - v, z - u * st + h * ct)
    rim = size + .026
    a.rbox(P(0, 0, .0035), (rim, rim, .007), (0, tilt, 0), 'emb_rim', role='emblem')
    a.rbox(P(0, 0, .0085), (rim - .014, rim - .014, .004), (0, tilt, 0), 'emb_rim', role='emblem')
    a.rbox(P(0, 0, .0095), (size, size, .006), (0, tilt, 0), 'acc_' + t, role='emblem')
    for (ox, oy, ang, w, h) in SIGNS[t]:
        a.rbox(P(-ox * size, oy * size, .0135), (w * size, h * size, .003), (0, tilt, -ang), 'emb_ink', role='emblem', order='ZXY')
    a.protect.append((cx, cy, z, rim * .5 + .01))

def gun_barrel(a, x, y, z, L, key='gun', d=1, r=.012):
    """A gun tube along x: breech ring and block, stepped tube, muzzle brake. d = the muzzle's direction."""
    b = x - d * L / 2
    a.box((b + d * .014, y, z), (.030, r * 2.7, r * 2.7), key, bevel=0)
    a.cyl((b + d * .028, y, z), (d, 0, 0), r * 1.18, r * 1.05, L * .34, key, segs=8, bevel=0)
    a.cyl((b + d * (.028 + L * .34), y, z), (d, 0, 0), r * .80, r * .62, L * .52, key, segs=8, bevel=0)
    a.cyl((b + d * (.028 + L * .86), y, z), (d, 0, 0), r * .98, r * .98, .022, 'dark', segs=8, bevel=0, role='detail')

def heavy_weapons():
    t = 'heavy_weapons'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = works_yard(a)
    # ---------------------------------------------------------------- the yard: the works' track, the crane bay's worn strip
    a.box((.12, .205, G + .0006), (.33, .30, .0022), 'apron', bevel=0, role='ground')
    for x in (.055, .185): a.box((x, .205, G + .0022), (.006, .305, .0022), 'steel', bevel=0, role='ground')
    for k in range(9): a.box((.12, .070 + k * .034, G + .0016), (.165, .009, .0012), 'conc_d', bevel=0, role='ground')
    # ---------------------------------------------------------------- the nave
    x0, x1, y0, y1 = -.08, .32, -.41, .05
    xm, ym = (x0 + x1) / 2, (y0 + y1) / 2
    EV, RG = .372, .448
    sl = (RG - EV) / (x1 - xm)
    a.box((.12, -.18, G + .010), (.69, .48, .030), 'conc_d', bevel=.003)                                      # the plinth of the whole hall
    a.prism([(x0, G), (x1, G), (x1, EV), (xm, RG), (x0, EV)], 'y', y0, y1, 'hw_brick', bevel=.003)
    for s in (-1, 1):
        xe = xm + s * (x1 - xm + .016)
        works_slope(a, 'y', y0 - .014, y1 + .014, (xe, EV - .016 * sl + .001), (xm, RG + .001), .010, 'roof_hvy')
        a.box((xe, ym, EV - .008), (.010, y1 - y0 + .026, .010), 'sidingd', bevel=0, role='detail')                          # gutters
        for yy in (y0 - .014, y1 + .014): works_slope(a, 'y', yy - .004, yy + .004, (xe, EV - .016 * sl - .006), (xm, RG - .006), .020, 'hq_trim')
    on_nave = lambda x: RG + .011 - abs(x - xm) * sl
    # the monitor: the long raised roof light on the ridge
    mw, my0, my1 = .062, -.385, .000
    zb, zt = on_nave(xm + mw) - .006, on_nave(xm + mw) + .042
    a.box((xm, (my0 + my1) / 2, (zb + zt) / 2), (mw * 2 - .012, my1 - my0, zt - zb), 'glassb', bevel=0, role='shell')
    for s in (-1, 1):
        for z, h in ((zb + .008, .012), (zt - .003, .008)): a.box((xm + s * (mw - .004), (my0 + my1) / 2, z), (.008, my1 - my0 + .004, h), 'hq_frame', bevel=0)
        for k in range(12): a.box((xm + s * (mw - .004), my0 + .004 + k * (my1 - my0 - .008) / 11, (zb + zt) / 2), (.007, .004, zt - zb), 'hq_frame', bevel=0, role='detail')
        works_slope(a, 'y', my0 - .012, my1 + .012, (xm + s * (mw + .012), zt), (xm, zt + .026), .008, 'roof_hvy')
    for yy in (my0, my1): a.prism([(xm - mw, zb), (xm + mw, zb), (xm + mw, zt), (xm, zt + .026), (xm - mw, zt)], 'y', yy - .005, yy + .005, 'sidingd', bevel=0)
    a.box((xm, (my0 + my1) / 2, zt + .035), (.016, my1 - my0 + .026, .008), 'sidingd', bevel=0)
    for yy in (-.30, -.10): a.cyl((xm, yy, zt + .036), 'z', .015, .013, .020, 'siding', segs=10, bevel=0); a.cyl((xm, yy, zt + .056), 'z', .021, .010, .009, 'sidingd', segs=10, bevel=0)
    # the front gable: two giant piers carry the crane's runway, between them the door, the crane's slot and a gable window
    rx = (-.066, .306)
    for x in rx:
        a.box((x, y1 + .006, (G + EV + .02) / 2), (.044, .032, EV + .02 - G), 'hq_trim', bevel=.003)
        a.box((x, y1 + .008, G + .025), (.054, .042, .050), 'conc_d', bevel=.003)
        a.box((x, y1 + .008, EV + .022), (.054, .042, .010), 'hq_wall', bevel=.002)
    a.box((xm, y1 + .004, .276), (.330, .016, .020), 'hq_trim', bevel=.002)                                   # the lintel
    a.box((xm, y1 + .002, .316), (.326, .008, .062), 'hq_frame', bevel=0, role='shell')                           # the crane's slot, a curtain of strips
    for k in range(9): a.box((xm - .144 + k * .036, y1 + .005, .326), (.033, .004, .040), 'siding', bevel=0, role='detail')
    a.box((xm, y1 + .006, .352), (.330, .018, .012), 'hq_trim', bevel=.002)
    works_window(a, xm, y1, .392, 0., .130, .048, 5, 2)
    roller_door(a, .12, y1, .30, .23)
    for s in (-1, 1):                                                                                         # bollards and lamps at the door
        a.cyl((.12 + s * .176, y1 + .056, G), 'z', .0065, .006, .036, 'hazard', segs=8, bevel=0)
        a.beam((.12 + s * .10, y1 + .008, .300), (.12 + s * .10, y1 + .034, .306), .002, 'steel', segs=3); a.cyl((.12 + s * .10, y1 + .034, .292), 'z', .011, .005, .013, 'hq_frame', segs=8, bevel=0, role='detail')
    # the rear gable: piers, three tall windows, a gate, a vent
    for x in (x0 + .006, xm - .072, xm + .072, x1 - .006): a.box((x, y0 - .005, (G + .355) / 2), (.030, .024, .355 - G), 'hq_trim', bevel=.002)
    a.box((xm, y0 - .003, .235), (x1 - x0, .012, .014), 'hq_trim', bevel=0)
    a.box((xm, y0 - .005, .352), (x1 - x0 + .010, .020, .012), 'hq_trim', bevel=0)
    for x in (xm - .134, xm + .134): works_window(a, x, y0, .145, math.pi, .066, .120, 3, 4)
    for x in (xm - .134, xm, xm + .134): works_window(a, x, y0, .296, math.pi, .070, .074, 3, 3)
    a.box((xm, y0 - .005, G + .072), (.092, .010, .130), 'door', bevel=0, role='detail')
    for u in (-.024, .024): a.box((xm + u, y0 - .011, G + .072), (.040, .004, .118), 'sidingd', bevel=0, role='detail')
    a.box((xm, y0 - .012, G + .143), (.108, .020, .010), 'hazard', bevel=0, role='detail')
    a.cyl((xm, y0 + .002, .398), (0, -1, 0), .022, .022, .012, 'hq_trim', segs=12, bevel=0); a.cyl((xm, y0 - .008, .398), (0, -1, 0), .016, .016, .004, 'slit', segs=12, bevel=0, role='detail')
    # clerestories over both aisles
    for s, x in ((-1, x0), (1, x1)):
        ang = s * math.pi / 2
        for k in range(6): a.box((x + s * .003, y0 + .023 + k * (y1 - y0 - .046) / 5, .312), (.014, .022, .118), 'hq_trim', bevel=0)
        for k in range(5): works_window(a, x, y0 + .023 + (k + .5) * (y1 - y0 - .046) / 5, .334, ang, .054, .046, 2, 2, sill=False)
        a.box((x + s * .004, ym, EV - .008), (.016, y1 - y0, .012), 'hq_trim', bevel=0, role='detail')
    # ---------------------------------------------------------------- west aisle: the machine shop, a lean-to
    ax0, ao, ai = -.215, .176, .246
    a.prism([(ax0, G), (x0 + .01, G), (x0 + .01, ai), (ax0, ao)], 'y', y0, y1 - .012, 'hw_brick', bevel=.002)
    works_slope(a, 'y', y0 - .010, y1, (ax0 - .014, ao - .006), (x0 + .002, ai + .001), .009, 'roof_hvy')
    a.box((ax0 - .012, ym - .006, ao - .008), (.009, y1 - y0 + .008, .009), 'sidingd', bevel=0, role='detail')
    for k in range(3):                                                                                        # roof lights
        yy = -.34 + k * .145
        a.rbox((-.150, yy, .2125 + .009), (.074, .056, .010), (0, -math.atan((ai - ao) / .145), 0), 'hq_frame', role='detail')
        a.rbox((-.150, yy, .2125 + .012), (.064, .046, .010), (0, -math.atan((ai - ao) / .145), 0), 'glassb')
    for yy, ang in ((y1 - .012, 0.), (y0, math.pi)):
        so = math.cos(ang)
        works_window(a, -.146, yy, .118, ang, .076, .104, 4, 4)
        for x in (ax0 + .008,): a.box((x, yy + so * .003, (G + ao) / 2), (.028, .018, ao - G), 'hq_trim', bevel=.002)
    for k in range(5):
        yy = y0 + .010 + (k + .5) * (y1 - y0 - .030) / 5
        works_window(a, ax0, yy, .112, -math.pi / 2, .052, .084, 2, 3)
        if k: a.box((ax0 - .004, yy - (y1 - y0 - .030) / 10, (G + ao - .012) / 2), (.016, .018, ao - .012 - G), 'hq_trim', bevel=0)
    # ---------------------------------------------------------------- east aisle: the office, two storeys and a flat roof
    ox0, ox1 = x1 - .006, .455
    z0 = G + .018
    skip = {(3, None, None)} | {(3, f, i) for f in (0, 1) for i in range(6)} | {(2, 0, i) for i in (0, 1, 2)} | {(2, 1, i) for i in (1, 2)} | {(0, 0, 0)}
    skip |= {(2, 0, 5 - i) for i in (3, 4)} | {(2, 1, 5 - i) for i in (3,)}
    kit_block(a, ox0, ox1, y0, y1 - .006, z0, 2, (2, 6), wall='hw_brick', skip=skip, ww=.042, wh=.054)
    deck = kit_flat_roof(a, ox0 + .004, ox1, y0, y1 - .006, z0 + 2 * ST, .024)
    kit_ac(a, .392, -.350, deck, .080, .056); kit_ac(a, .400, -.060, deck, .060, .050)
    a.box((.388, -.205, deck + .012), (.030, .160, .020), 'siding', bevel=0); a.cyl((.388, -.128, deck), 'z', .013, .013, .050, 'siding', segs=8, bevel=0); a.cyl((.388, -.128, deck + .05), 'z', .018, .010, .009, 'sidingd', segs=8, bevel=0, role='detail')
    # its door: a step, a canopy on brackets
    dx = ox0 + (ox1 - ox0) / 4; yf = y1 - .006
    a.box((dx, yf + .004, z0 + .043), (.042, .009, .086), 'door', bevel=0, role='detail'); a.box((dx, yf + .010, z0 + .042), (.003, .004, .070), 'steel', bevel=0, role='detail')
    a.box((dx + .016, yf + .024, G + .008), (.092, .052, .018), 'hq_trim', bevel=.002)
    a.box((dx + .012, yf + .026, z0 + .100), (.082, .056, .008), 'hq_trim', bevel=0); a.box((dx + .012, yf + .026, z0 + .105), (.070, .044, .004), 'roofl', bevel=0, role='detail')
    # the stair tower and the switch room on the flank (their outline is a wall record of its own)
    sx0, sx1 = ox1 - .004, .519
    a.box(((sx0 + sx1) / 2, -.200, (G + .345) / 2), (sx1 - sx0, .112, .345 - G), 'hw_brick', bevel=.003)
    a.box(((sx0 + sx1) / 2, -.200, .350), (sx1 - sx0 + .016, .128, .012), 'hq_trim', bevel=.002); a.box(((sx0 + sx1) / 2, -.200, .358), (sx1 - sx0 - .004, .108, .006), 'roofl', bevel=0)
    works_window(a, sx1, -.200, .225, math.pi / 2, .036, .190, 2, 7)
    for yy in (-.252, -.148): a.box((sx1 - .010, yy, (G + .345) / 2), (.026, .014, .345 - G), 'hq_trim', bevel=0)
    a.box((sx1 + .003, -.200, G + .050), (.008, .044, .084), 'door', bevel=0, role='detail'); a.box((sx1 + .012, -.200, G + .100), (.030, .064, .007), 'hq_trim', bevel=0, role='detail')
    a.prism([(sx0, G), (sx1, G), (sx1, .104), (sx0, .134)], 'y', -.378, -.256, 'hw_brick', bevel=.002)
    works_slope(a, 'y', -.386, -.256, (sx1 + .010, .101), (sx0, .136), .007, 'roof_hvy')
    for yy in (-.345, -.290):
        a.box((sx1 + .002, yy, .058), (.006, .042, .070), 'sidingd', bevel=0, role='detail')
        for j in range(4): a.box((sx1 + .006, yy, .034 + j * .015), (.004, .036, .004), 'siding', bevel=0, role='detail')
    # ---------------------------------------------------------------- the foundry and its chimney
    fx0, fx1, fy0, fy1 = -.498, -.285, -.388, -.012
    fxm, fym = (fx0 + fx1) / 2, (fy0 + fy1) / 2
    fe, fr = .172, .238
    fs = (fr - fe) / (fx1 - fxm)
    a.box((fxm, fym, G + .010), (fx1 - fx0 + .012, fy1 - fy0 + .012, .030), 'conc_d', bevel=.003)
    a.prism([(fx0, G), (fx1, G), (fx1, fe), (fxm, fr), (fx0, fe)], 'y', fy0, fy1, 'hw_brick', bevel=.003)
    for s in (-1, 1):
        xe = fxm + s * (fx1 - fxm + .012)
        works_slope(a, 'y', fy0 - .012, fy1 + .012, (xe, fe - .012 * fs + .001), (fxm, fr + .001), .009, 'roof_hvy')
        a.box((xe, fym, fe - .007), (.008, fy1 - fy0 + .022, .008), 'sidingd', bevel=0, role='detail')
        for yy in (fy0 - .012, fy1 + .012): works_slope(a, 'y', yy - .0035, yy + .0035, (xe, fe - .012 * fs - .005), (fxm, fr - .005), .017, 'hq_trim')
        for k in range(5):                                                                                    # buttresses, louvred openings between them
            yy = fy0 + .012 + k * (fy1 - fy0 - .024) / 4
            a.prism([(fxm + s * (fx1 - fxm), G), (fxm + s * (fx1 - fxm + .018), G), (fxm + s * (fx1 - fxm + .006), fe - .016), (fxm + s * (fx1 - fxm), fe - .012)], 'y', yy - .011, yy + .011, 'hq_trim', bevel=0)
            if k < 4:
                yw = yy + (fy1 - fy0 - .024) / 8
                if k % 2 == 0: works_window(a, fxm + s * (fx1 - fxm), yw, .102, s * math.pi / 2, .054, .070, 3, 3)
                else:
                    a.box((fxm + s * (fx1 - fxm + .002), yw, .102), (.008, .060, .078), 'hq_frame', bevel=0, role='detail')
                    for j in range(4): a.rbox((fxm + s * (fx1 - fxm + .006), yw, .074 + j * .018), (.014, .054, .004), (0, s * .5, 0), 'siding', role='detail')
    a.box((fxm, -.115, fr + .020), (.052, .180, .044), 'sidingd', bevel=0)                                    # the louvred ridge vent
    for s in (-1, 1):
        for j in range(3): a.box((fxm + s * .028, -.115, fr + .012 + j * .010), (.006, .172, .004), 'siding', bevel=0, role='detail')
        works_slope(a, 'y', -.213, -.017, (fxm + s * .040, fr + .040), (fxm, fr + .056), .006, 'roof_hvy')
    # its front: the casting bay's doors under a hood, a round vent in the gable
    a.box((fxm, fy1 + .003, G + .062), (.108, .010, .114), 'hazard', bevel=0, role='detail')
    for u in (-.026, .026):
        a.box((fxm + u, fy1 + .008, G + .060), (.048, .006, .104), 'door', bevel=0, role='detail')
        a.box((fxm + u, fy1 + .012, G + .060), (.044, .003, .006), 'steel', bevel=0, role='detail')
    a.box((fxm, fy1 + .010, G + .124), (.124, .024, .012), 'hq_trim', bevel=0)
    for x in (fx0 + .010, fx1 - .010): a.box((x, fy1 + .002, (G + fe) / 2), (.030, .020, fe - G), 'hq_trim', bevel=.002)
    a.cyl((fxm, fy1 - .002, .186), (0, 1, 0), .020, .020, .012, 'hq_trim', segs=12, bevel=0); a.cyl((fxm, fy1 + .008, .186), (0, 1, 0), .014, .014, .004, 'slit', segs=12, bevel=0, role='detail')
    for x in (fxm - .062, fxm + .062): works_window(a, x, fy0, .104, math.pi, .050, .076, 3, 3)
    cx, cy = fxm, -.300                                                                                       # the chimney
    a.box((cx, cy, .150), (.106, .106, .300 - G), 'hw_brick', bevel=.003)
    for z, w in ((.262, .118), (.298, .122)): a.box((cx, cy, z), (w, w, .012), 'hq_trim', bevel=0)
    for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)): a.box((cx + u * .049, cy + v * .049, .275), (.018, .018, .060), 'hq_trim', bevel=0)
    a.cyl((cx, cy, .300), 'z', .044, .040, .030, 'hq_trim', segs=16, bevel=0)
    a.cyl((cx, cy, .326), 'z', .0385, .0290, .370, 'hw_brick', segs=16, bevel=0, role='stack')
    for f in (.22, .48, .74): a.cyl((cx, cy, .326 + .370 * f), 'z', .0395 - .0095 * f, .0393 - .0095 * f, .007, 'hq_frame', segs=16, bevel=0, role='stack')
    a.cyl((cx, cy, .676), 'z', .0325, .0350, .012, 'hq_trim', segs=16, bevel=0, role='stack'); a.cyl((cx, cy, .688), 'z', .0350, .0320, .014, 'hq_trim', segs=16, bevel=0, role='stack')
    a.cyl((cx, cy, .702), 'z', .0240, .0240, .0015, 'coal', segs=12, bevel=0, role='stack')
    for j in range(13): a.parts.append(('beam', ((cx - .008, cy + .040 - j * .00072, .335 + j * .026), (cx + .008, cy + .040 - j * .00072, .335 + j * .026), .0014, 'steel'), {'segs': 3}, 'stack'))
    a.smoke(cx, cy, .715, False, .26)
    for (yy, zz, r) in ((-.300, .150, .015), (-.090, .138, .009)):                                            # the blast main and a gas pipe over the alley
        a.beam((fx1 - .01, yy, zz), (ax0 + .01, yy, zz), r, 'sidingd', segs=8)
        for x in (fx1 + .004, ax0 - .006): a.cyl((x - .003, yy, zz), 'x', r * 1.35, r * 1.35, .006, 'hq_frame', segs=8, bevel=0, role='detail')
    # ---------------------------------------------------------------- the crane: runway on columns, bridge, trolley, a barrel on the hook
    ye = .345
    for x in rx:
        for z, w, h in ((.2655, .022, .005), (.2745, .007, .014), (.2835, .022, .005)): a.box((x, (y1 + ye) / 2 - .01, z), (w, ye - y1 + .05, h), 'sidingd', bevel=0)
        a.box((x, (y1 + ye) / 2 - .01, .2885), (.006, ye - y1 + .05, .005), 'steel', bevel=0)
        for y in (.200, .334):
            a.box((x, y, G + .014), (.036, .036, .028), 'hq_trim', bevel=0)
            a.box((x, y, G + .040), (.0185, .0185, .024), 'hazard', bevel=0, role='detail')
            a.beam((x, y, G + .02), (x, y, .264), .0092, 'steel', segs=6, role='pole')
            for u in ((-1, 1) if y < .3 else (-1,)): a.beam((x, y, .215), (x, y + u * .045, .263), .0036, 'steel', segs=4)
        a.box((x, ye + .004, .292), (.014, .010, .018), 'hazard', bevel=0, role='detail')                      # the end stop
    a.box((xm, .334, .2655), (rx[1] - rx[0], .012, .012), 'sidingd', bevel=0)
    yc = .235; n1 = len(a.parts)
    for s in (-1, 1):
        a.box((xm, yc + s * .024, .307), (rx[1] - rx[0] + .044, .016, .030), 'crane', bevel=.002)
        for k in range(7): a.box((rx[0] + .03 + k * .052, yc + s * .033, .307), (.004, .004, .028), 'crane', bevel=0, role='detail')
        a.box((rx[0] if s < 0 else rx[1], yc, .300), (.026, .112, .022), 'crane', bevel=.002)
    kit_rail(a, [(rx[0] - .012, yc + .034), (rx[1] + .012, yc + .034)], .322, .026, .062, closed=False)
    a.box((.150, yc, .332), (.062, .066, .018), 'hq_frame', bevel=.002); a.cyl((.128, yc, .349), 'x', .012, .012, .044, 'steel', segs=8, bevel=0); a.box((.178, yc, .350), (.016, .026, .018), 'crane', bevel=0, role='detail')
    a.box((.266, yc - .012, .262), (.036, .042, .048), 'crane', bevel=.002)                                   # the driver's cab
    a.box((.266, yc + .010, .266), (.030, .003, .026), 'window', bevel=0); a.box((.247, yc - .012, .266), (.003, .034, .026), 'window', bevel=0)
    a.beam((.150, yc, .325), (.150, yc, .268), .0022, 'steel', segs=4); a.box((.150, yc, .268), (.120, .010, .008), 'crane', bevel=0)
    for u in (-.052, .052): a.beam((.150 + u, yc, .266), (.150 + u, yc, .243), .0018, 'dark', segs=4)
    for i in range(n1, len(a.parts)):
        if a.parts[i][3] is None: a.parts[i] = a.parts[i][:3] + ('bridge',)
    n0 = len(a.parts); gun_barrel(a, .140, yc, .230, .250, 'gun', -1, .0125)
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('crane',)
    # ---------------------------------------------------------------- the yard's stores: parts of guns, never guns on wheels
    rxa, rxb, ry = -.455, -.165, .215
    for x in (rxa + .035, (rxa + rxb) / 2, rxb - .035):                                                       # the barrel rack: three cradles, two tiers
        a.box((x, ry, G + .008), (.016, .150, .016), 'timber', bevel=0)
        for y in (ry - .070, ry + .070): a.beam((x, y, G), (x, y, .106), .0040, 'steel', segs=4)
        a.box((x, ry, .073), (.008, .146, .007), 'steel', bevel=0)
    for k in range(4): gun_barrel(a, (rxa + rxb) / 2, ry - .048 + k * .032, G + .032, .270, ('gun', 'rust', 'gun', 'olive')[k], 1 if k % 2 else -1, .0125)
    for k in range(3): gun_barrel(a, (rxa + rxb) / 2 - .006, ry - .038 + k * .036, .093, .250, ('gun', 'gun', 'rust')[k], -1 if k % 2 else 1, .0115)
    for k, (x, y) in enumerate(((.385, .200), (.385, .275), (.455, .238))):                                    # breech blocks on pallets
        a.box((x, y, G + .005), (.058, .058, .010), 'timber', bevel=0)
        a.box((x, y, G + .031), (.038, .040, .042), ('gun', 'rust', 'gun')[k], bevel=.004)
        a.cyl((x, y + .018, G + .033), 'y', .016, .015, .014, 'gun', segs=10, bevel=0); a.cyl((x, y + .032, G + .033), 'y', .009, .009, .001, 'slit', segs=8, bevel=0, role='detail')
    for j in range(2):                                                                                        # steel billets
        for k in range(4 - j): a.box((.430 + k * .017 + j * .0085, .120, G + .011 + j * .016), (.0145, .100, .0145), 'rust' if (k + j) % 3 else 'gun', bevel=0)
    crates(a, .395, .333, 2)
    pallet_stack(a, -.200, .055, 2, tarp=True)
    drums(a, -.478, .040, 4)
    for (x, y) in ((.492, .330), (-.488, .110)): floodlight(a, x, y, .36, role='pole')
    # the rear: coke bays, a scrap skip, the works' pipes
    for x in (-.500, -.395, -.290): a.box((x, -.460, .040), (.010, .096, .055), 'hq_trim', bevel=0)
    a.box((-.395, -.413, .046), (.216, .010, .066), 'hq_trim', bevel=0)
    for (x, k, h) in ((-.447, 'coal', .040), (-.343, 'rubble2', .030)): a.prism(polygon(x, -.458, .048, 8, .3), 'z', G - .004, G + h, k, bevel=0, inset=(.30, .22))
    a.prism([(-.170, -.500), (-.060, -.500), (-.060, -.445), (-.170, -.445)], 'z', G, .062, 'rust', bevel=.002, inset=(1.10, 1.20)); a.box((-.115, -.4725, .063), (.106, .050, .006), 'coal', bevel=0)
    for zz, rr, kk in ((.210, .0075, 'sidingd'), (.226, .0045, 'rust')): a.parts.append(('beam', ((x0 - .02, y0 - .024, zz), (x1 + .03, y0 - .024, zz), rr, kk), {'segs': 5}, 'detail'))
    for x in (x0 - .02, x1 + .03): a.beam((x, y0 - .024, G), (x, y0 - .024, .214), .0075, 'sidingd', segs=6)
    for k in range(2):                                                                                        # transformers behind the office
        a.box((.345 + k * .085, -.468, .048), (.060, .046, .062), 'sidingd', bevel=.002); a.box((.345 + k * .085, -.468, G + .003), (.074, .060, .010), 'hq_trim', bevel=0)
        for j in range(5): a.box((.323 + k * .085 + j * .011, -.494, .046), (.003, .008, .050), 'siding', bevel=0, role='detail')
        for u in (-.016, 0, .016): a.cyl((.345 + k * .085 + u, -.468, .079), 'z', .0035, .0025, .014, 'hq_wall', segs=5, bevel=0, role='detail')
    # ---------------------------------------------------------------- records
    a.wall(.12, -.18, .69, .48); a.wall(-.39, -.2, .22, .38); a.wall(.4875, -.26, .065, .24)
    a.mark(.12, .070, .25, .3, .03, .006)
    a.accent(.12, .073, .268, .32, .016, .010, .45)
    a.accent(xm, yc + .034, .300, .3, .012, .004, .35)
    a.flag(-.44, .36, .42)
    works_emblem_y(a, xm + mw + .014 + .074, -.150, on_nave(xm + mw + .088), .115, math.atan(sl))
    # ================================================================ damage
    from se_buildkit import Blast
    a.blast_override = {
        1: [Blast((-.005, -.300, .425), .120, .085), Blast((.455, .020, .275), .080, .085), Blast((-.300, -.035, .185), .070, .065)],
        2: [Blast((.030, -.330, .400), .210, .230, collapse=True), Blast((.440, -.010, .270), .135, .160), Blast((-.390, -.110, .200), .170, .150, collapse=True),
            Blast((cx, cy, .600), .090, .130), Blast((.300, .030, .400), .085, .080), Blast((-.160, -.060, .220), .080, .080)]}

    def fallen_stack(b, lie):
        """The chimney broke above its base: a jagged stump, its drums on what is left of the foundry's roof."""
        A = b.a; kit_drop(a, b, 'stack')
        h = .475 if b.stage < 3 else .395
        if b.stage == 3: b.new_pid(); A.box((cx, cy, .160), (.106, .106, .325), 'hw_brick~1', bevel=0); b.new_pid(); A.box((cx, cy, .310), (.118, .118, .014), 'hq_trim~1', bevel=0)
        hw_broken_shaft(b, cx, cy, .318, .0385, .0350, h, .055 if b.stage < 3 else .030, .5, 'hw_brick')
        for (x, y, z, r, L, az, el) in lie:
            d = (math.sin(az) * math.cos(el), math.cos(az) * math.cos(el), math.sin(el))
            b.new_pid(); A.cyl((x, y, z), d, r, r * .92, L, 'hw_brick~1', segs=8 if b.lod else 12, bevel=0)
            for e in (-.001, L - .001): b.new_pid(); A.cyl(tuple(c + v * e for c, v in zip((x, y, z), d)), d, r * .74, r * .70, .002, 'interior', segs=8, bevel=0)

    def hurt(b, stage):
        if stage == 1:
            hw_settle(b, ((x0 - .02, x1 + .02, y0 - .02, -.12, EV - .010, False), (fx0 - .02, fx1 + .02, fy0, fy1 + .03, fe - .006, False)))
            return
        kit_drop(a, b, 'crane')
        hw_settle(b, ((x0 - .030, x1 + .030, y0 - .030, -.268, EV - .014, True), (x0 - .030, x1 + .030, -.268, y1 + .03, EV - .010, False),
                      (ax0 - .02, x0, y0 - .02, y1 + .02, ao - .004, False), (fx0 - .02, fx1 + .02, fy0 - .02, fy1 + .03, fe - .006, False)))
        for (p, q) in (((x0 + .012, -.375, EV - .010), (.070, -.355, .070)), ((x0 + .012, -.290, EV - .012), (.110, -.250, .110)), ((x1 - .012, -.350, EV - .012), (.180, -.330, .090)),
                       ((.120, my0 + .175, zt + .010), (.150, -.330, .080))):                                 # rafters that lean from the wall heads into the hall
            b.new_pid(); b.a.beam(p, q, .0065, 'frame', segs=4)
        fallen_stack(b, ((-.425, -.205, .125, .034, .120, .15, -.10), (-.350, -.060, .075, .031, .090, .9, -.12), (-.455, .010, .045, .030, .070, 1.9, .0)))
        b.new_pid(); b.heap(-.385, .010, .085, .050, .040, ['hw_brick~1', 'rubble', 'hw_brick'], 9)
    a.damage_extra = hurt

    def ruin(b):
        """s3: the front gable's west half still stands on its pier, with the runway's stub; the monitor and the roof lie in the hall."""
        A = b.a
        for role in ('crane', 'bridge'): kit_drop(a, b, role)
        def wall(pts, axis, p, key, th=.020):
            b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        wall([(x0, G), (-.040, G), (-.040, .262), (.020, .262), (.050, .300), (.035, .335), (.060, .372), (.030, .392), (-.010, .386), (-.030, .392), (x0, .372)], 'y', y1 - .020, 'hw_brick~1')
        b.new_pid(); A.box((rx[0], y1 + .006, (G + .395) / 2), (.044, .032, .395 - G), 'hq_trim~1', bevel=0)
        b.new_pid(); A.box((-.012, y1 - .008, .270), (.080, .030, .020), 'hq_trim~1', bevel=0)
        wall([(y1, G), (y1 - .24, G), (y1 - .22, .10), (y1 - .17, .15), (y1 - .14, .24), (y1 - .09, .27), (y1 - .06, .33), (y1, .372)], 'x', x0, 'hw_brick~1')
        wall([(x1 + .01, G), (ox1, G), (ox1, .235), (ox1 - .045, .205), (ox1 - .060, .150), (x1 + .03, .135)], 'y', y0, 'hw_brick~1')
        wall([(y0, G), (y0 + .16, G), (y0 + .13, .09), (y0 + .07, .130), (y0 + .05, .205), (y0, .235)], 'x', ox1 - .020, 'hw_brick~1')
        for (x, y, z) in ((ox1 - .040, y0 + .010, .084), (ox1 - .040, y0 + .010, .186)):
            b.new_pid(); A.box((x, y, z), (.042, .026, .050), 'interior', bevel=0)
        b.new_pid(); b.heap(.130, -.190, .210, .215, .130, ['hw_brick~1', 'hw_brick~2', 'rubble', 'hq_trim', 'hw_brick'], 34)
        b.new_pid(); b.heap(.130, .095, .150, .075, .050, ['hw_brick~1', 'rubble', 'rubble2'], 12)
        b.new_pid(); b.heap(-.390, -.190, .105, .170, .085, ['hw_brick~1', 'rubble', 'hw_brick~2'], 16)
        for (x, y, z, w, d, tilt, yaw, k) in ((.040, -.260, .150, .200, .170, .46, .30, 'roof_hvy~1'), (.215, -.180, .145, .190, .200, -.38, -.35, 'roof_hvy~1'), (.110, -.060, .115, .200, .110, .52, .10, 'roof_hvy~2'),
                                              (.255, -.340, .110, .150, .120, .40, 1.2, 'roof_hvy~1'), (-.150, -.180, .095, .110, .230, .12, .10, 'roof_hvy~1'), (.390, -.180, .100, .110, .150, -.30, .3, 'roofl~1'),
                                              (-.430, -.110, .095, .110, .160, .34, -.2, 'roof_hvy~1'), (-.340, -.200, .100, .100, .150, -.36, .2, 'roof_hvy~2')): b.slab(x, y, z, w, d, .009, tilt, yaw, k)
        for (p, q, r, k) in (((.000, -.340, .100), (.250, -.080, .205), .010, 'frame'), ((.300, -.300, .080), (.080, -.140, .240), .008, 'frame'), ((.200, -.350, .070), (.170, -.330, .290), .008, 'frame'),
                             ((-.020, -.130, .060), (-.010, -.150, .280), .008, 'frame')): b.new_pid(); A.beam(p, q, r, k, segs=4)
        fallen_stack(b, ((-.425, -.215, .100, .034, .130, .15, -.12), (-.345, -.050, .055, .031, .100, .9, -.10), (-.455, .015, .040, .030, .075, 1.9, .0)))
        for (x, y, z, L, tilt, yaw, k) in ((.150, .215, .052, .380, .16, .42, 'crane~1'), (.190, .262, .034, .360, .05, .22, 'crane~1'), (-.060, .190, .030, .300, .04, 1.35, 'sidingd~1')):   # the crane, down in the yard
            b.new_pid(); A.beam((x - math.cos(yaw) * L / 2, y - math.sin(yaw) * L / 2, z - tilt * L / 2 + .008), (x + math.cos(yaw) * L / 2, y + math.sin(yaw) * L / 2, z + tilt * L / 2 + .008), .013, k, segs=4)
    a.ruin_extra = ruin
    return finish(a)
