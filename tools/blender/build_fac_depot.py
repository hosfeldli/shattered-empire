# Shattered Empires — the materials processor (Bld_depot). Run by build_buildings.py in its own namespace after the base kit.
#
# 2026-12-30, base kit round (docs/art/BASE_KIT.md): a working plant that can be read from front to back instead of a brown shed.
#   ore in      a grizzly hopper on the front corner, an open belt climbing to
#   the tower   crusher and screens: a concrete storey, three clad ones, an ochre roof; the high point
#   the gallery a covered conveyor over the hall's back eave to
#   the silos   three concrete silos under one head house
#   the hall    the ochre ribbed roof with a ridge ventilator, roof lights and dust cyclones; a truck-height dock with three
#               shutters under a canopy
#   the bays    ore, coal and limestone sorted between concrete push walls, pallets and billets
# No ammunition tower and no fuel farm: they belonged to no part of the process.

PAL.update({
    'dep_lime': ((.70, .67, .58), SOIL), 'dep_belt': ((.17, .17, .165), RUBBER if 'RUBBER' in globals() else PLAIN), 'dep_ingot': ((.56, .52, .44), ARMOR),
    'dep_roof': ((.64, .535, .36), SHEET), 'dep_silo': ((.80, .78, .72), CONCRETE),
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

def dep_window(a, *args, **kw):
    """kit_window; its glazing bars only in the full model."""
    n0 = len(a.parts); kit_window(a, *args, **kw)
    if len(a.parts) - n0 == 5: near_only(a, n0 + 2, n0 + 4)

def dep_rib_roof(a, x0, x1, cy, depth, eave, ridge, key, oh=.020, ribs=9):
    """A ribbed pitched roof (ridge along x) with a dark eave line, standing seams and a ridge cap. Returns the slope."""
    half = depth / 2 + oh; slope = (ridge - eave) / half; tilt = math.atan(slope); L = math.hypot(half, ridge - eave)
    a.prism([(cy - half, eave - .006), (cy + half, eave - .006), (cy + half, eave), (cy - half, eave)], 'x', x0 - oh, x1 + oh, 'sidingd', bevel=0)
    a.prism([(cy - half, eave), (cy + half, eave), (cy, ridge)], 'x', x0 - oh, x1 + oh, key, bevel=0)
    for i in range(ribs):
        x = x0 - oh + .004 + i * (x1 - x0 + 2 * oh - .008) / (ribs - 1)
        for s in (-1, 1): a.rbox((x, cy + s * half / 2, (eave + ridge) / 2 + .0015), (.005, L, .005), (-s * tilt, 0, 0), key, role='detail', near=True)
    a.box(((x0 + x1) / 2, cy, ridge + .001), (x1 - x0 + 2 * oh + .004, .022, .010), 'sidingd', bevel=0)
    for s in (-1, 1): a.box(((x0 + x1) / 2, cy + s * (half + .004), eave - .003), (x1 - x0 + 2 * oh, .008, .009), 'sidingd', bevel=0)
    return slope


def processor():
    """The materials processor: hopper, belt, crusher tower, gallery, silos, loading hall and dock, sorted bays."""
    t = 'depot'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = .010
    plinth(a, 0, -.08, 1.02, .9)
    # ---------------------------------------------------------------- the ground
    a.box((0, -.08, G + .001), (.970, .850, .004), 'concrete2', bevel=0, role='ground')
    a.box((.010, .235, G + .0035), (.530, .255, .003), 'hq_yard', bevel=0, role='ground')                   # the trucks' apron, a lane to a door
    for x in (-.250, -.078, .112, .270): a.box((x, .215, G + .0045), (.006, .190, .003), 'stripe', bevel=0, role='ground')
    # ---------------------------------------------------------------- the loading hall
    x0, x1, y0, y1 = -.270, .308, -.450, .012
    cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
    eave, ridge = .238, .352
    a.box((cx, cy, .032), (w + .014, d + .014, .052), 'concrete2', bevel=.003)                              # a concrete dado
    a.box((cx, cy, .058 + (eave - .058) / 2), (w, d, eave - .058), 'siding', bevel=0)
    a.prism([(y0 + .010, eave), (y1 - .010, eave), (cy, ridge - .014)], 'x', x0 + .002, x1 - .002, 'siding', bevel=0)
    slope = dep_rib_roof(a, x0, x1, cy, d, eave, ridge, 'dep_roof', ribs=11)
    half = d / 2 + .020; tilt = math.atan(slope)
    on_roof = lambda v: ridge - abs(v) * slope
    n = 6
    for i in range(n + 1):                                                    # concrete piers all round
        x = x0 + i * w / n
        for (y, s) in ((y0, -1), (y1, 1)):
            if s > 0 and 0 < i < n and i % 2: continue
            a.box((x, y + s * .003, (eave - .010) / 2 + .008), (.022, .020, eave - .022), 'hq_trim', bevel=0)
    for j in range(1, 4):
        y = y0 + j * d / 4
        for (x, s) in ((x0, -1), (x1, 1)): a.box((x + s * .003, y, (eave - .010) / 2 + .008), (.020, .022, eave - .022), 'hq_trim', bevel=0)
    a.box((cx, y0 - .002, .150), (w + .006, .010, .009), 'hq_trim', bevel=0)
    for i in range(n): dep_window(a, x0 + (i + .5) * w / n, y0, .190, math.pi, .062, .038)                  # high lights at the back and the sides
    for j in range(4):
        for (x, ang) in ((x0, -math.pi / 2), (x1, math.pi / 2)): dep_window(a, x, y0 + (j + .5) * d / 4, .182, ang, .062, .042)
    for (x) in (-.030, .175):                                                 # two doors in the back
        a.box((x, y0 - .010, .060), (.070, .008, .098), 'sidingd', bevel=0)
        for j in range(5): a.box((x, y0 - .015, .024 + j * .018), (.060, .004, .004), 'siding', bevel=0, role='detail')
        a.box((x, y0 - .013, .113), (.084, .014, .008), 'hazard', bevel=0, role='detail')
    # the ridge ventilator, roof lights, the emblem on the front slope
    a.box((.030, cy, ridge + .016), (.360, .044, .034), 'sidingd', bevel=0)
    for i in range(9): a.box((-.130 + i * .040, cy, ridge + .017), (.006, .052, .026), 'siding', bevel=0, role='detail')
    a.prism([(cy - .036, ridge + .032), (cy + .036, ridge + .032), (cy, ridge + .050)], 'x', -.158, .218, 'dep_roof', bevel=0)
    for x in (-.205, .030, .262):
        for s in (-1, 1):
            if s > 0 and x == .030: continue
            v = .150
            a.rbox((x, cy + s * v, on_roof(v) + .003), (.052, .092, .008), (-s * tilt, 0, 0), 'hq_frame', role='detail')
            a.rbox((x, cy + s * v, on_roof(v) + .006), (.042, .082, .007), (-s * tilt, 0, 0), 'glassb')
    emblem(a, .030, cy + .135, on_roof(.135), .150, -tilt)
    # ---------------------------------------------------------------- the dock: a platform at truck height, three shutters, the canopy
    dz = .050
    a.box((cx, .050, G + (dz - G) / 2), (w, .078, dz - G), 'concrete', bevel=.002)
    a.box((cx, .0885, dz - .003), (w, .004, .008), 'hazard', bevel=0, role='detail')
    for i, x in enumerate((-.165, .017, .200)):
        n0 = len(a.parts); roller_door(a, x, y1, .110, .100); kit_lift(a, n0, dz - .010)
        for s in (-1, 1): a.box((x + s * .040, .092, .030), (.014, .010, .026), 'rubber', bevel=0, role='detail')   # bumpers
        a.box((x, .058, dz + .002), (.080, .056, .003), 'steel', bevel=0, role='detail')                     # the leveller plate
        a.mark(x, .1125, .172, .110, .014, .004)
    a.prism([(y1, .206), (.108, .176), (.108, .184), (y1, .214)], 'x', x0 + .006, x1 - .006, 'dep_roof', bevel=0)
    a.box((cx, .108, .176), (w - .010, .006, .020), 'sidingd', bevel=0)
    for x in (x0 + .014, -.074, .109, x1 - .014):
        a.beam((x, .084, dz), (x, .084, .178), .0050, 'hq_frame', segs=6, role='steady')
        a.beam((x, .084, .140), (x, .030, .192), .0030, 'hq_frame', segs=4, role='detail')
    for j in range(3): a.box((x0 - .010 - j * .013, .050, G + (dz - G) * (3 - j) / 8), (.013, .050, (dz - G) * (3 - j) / 4), 'concrete2', bevel=0, role='detail')
    pallet_n = len(a.parts)
    pallet_stack(a, -.075, .046, 2); pallet_stack(a, .290, .040, 2, tarp=True); crates(a, .092, .040, 1)
    kit_lift(a, pallet_n, dz)
    # ---------------------------------------------------------------- the crusher tower
    tx0, tx1, ty0, ty1 = -.482, -.302, -.524, -.352
    tcx, tcy, tw, td = (tx0 + tx1) / 2, (ty0 + ty1) / 2, tx1 - tx0, ty1 - ty0
    base, teave = .150, .515
    a.box((tcx, tcy, base / 2 + .004), (tw, td, base), 'hq_wall', bevel=.003)
    for (ang, L, mx, my) in kit_sides(tx0, tx1, ty0, ty1):                    # battered buttresses on the base
        s, c = math.sin(ang), math.cos(ang)
        for u in (-L / 2 + .012, L / 2 - .012): a.obox(mx + c * u + s * .004, my - s * u + c * .004, .008, base - .004, .024, .016, ang, 'hq_trim', bevel=0)
    a.box((tcx, tcy, base + .006), (tw + .016, td + .016, .012), 'hq_trim', bevel=.002)
    a.box((tcx, tcy, base + (teave - base) / 2), (tw - .006, td - .006, teave - base), 'siding', bevel=0)
    for z in (base + .122, base + .243): a.box((tcx, tcy, z), (tw + .006, td + .006, .010), 'sidingd', bevel=0)
    for (x, y) in ((tx0, ty0), (tx1, ty0), (tx1, ty1), (tx0, ty1)): a.box((x, y, (base + teave) / 2), (.014, .014, teave - base), 'sidingd', bevel=0)
    a.box((tcx, tcy, teave - .030), (tw + .002, td + .002, .044), 'dep_roof', bevel=0)                      # an ochre band under the eave
    for k, (ang, L, mx, my) in enumerate(kit_sides(tx0 + .003, tx1 - .003, ty0 + .003, ty1 - .003)):
        s, c = math.sin(ang), math.cos(ang)
        for f in range(3):
            for u in (-.042, .042):
                if k == 0 and f == 1 or k == 2 and f == 2: continue           # the belt and the gallery go in here
                dep_window(a, mx + c * u, my - s * u, base + .066 + f * .1215 - (.012 if f == 2 else 0), ang, .046, .052)
    hw = td / 2 + .016
    a.prism([(tcy - hw, teave), (tcy + hw, teave), (tcy, teave + .062)], 'x', tx0 - .014, tx1 + .014, 'dep_roof', bevel=0)
    a.box((tcx, tcy, teave - .002), (tw + .030, 2 * hw + .004, .008), 'sidingd', bevel=0)
    a.box((tcx, tcy, teave + .066), (tw + .034, .020, .010), 'sidingd', bevel=0)
    a.box((tcx, tcy, teave + .076), (.080, .034, .026), 'sidingd', bevel=0)
    a.prism([(tcy - .026, teave + .088), (tcy + .026, teave + .088), (tcy, teave + .102)], 'x', tcx - .050, tcx + .050, 'dep_roof', bevel=0)
    a.box((tx0 - .003, tcy, .062), (.008, .074, .096), 'sidingd', bevel=0)                                  # the way in under the crusher
    a.box((tx0 - .005, tcy, .114), (.012, .088, .008), 'hazard', bevel=0, role='detail')
    # its ladder and landings on the front
    for f in range(2):
        z = base + .122 + f * .121
        a.box((tx1 + .016, ty1 - .050, z), (.034, .080, .005), 'steel', bevel=0, role='detail')
        kit_rail(a, [(tx1, ty1 - .012), (tx1 + .032, ty1 - .012), (tx1 + .032, ty1 - .088), (tx1, ty1 - .088)], z, .026, .06, closed=False)
    # ---------------------------------------------------------------- ore in: the hopper, the belt up to the tower
    bx = -.372
    a.box((bx, .070, .026), (.156, .100, .034), 'concrete', bevel=.003)
    a.prism([(bx - .050, .040), (bx + .050, .040), (bx + .050, .100), (bx - .050, .100)], 'z', .040, .092, 'rust', bevel=0, inset=(1.32, 1.42))
    a.box((bx, .070, .0935), (.124, .078, .004), 'ore', bevel=0, role='detail')
    for i in range(6): a.box((bx - .050 + i * .020, .070, .097), (.004, .088, .005), 'steel', bevel=0, role='detail')
    ya, za, yb, zb = .040, .050, ty1 + .004, .330
    def P(f): return (ya + (yb - ya) * f, za + (zb - za) * f)
    def band(k0, k1, off0, off1, x_a, x_b, key, role=None):
        (p, q), (r, s) = P(k0), P(k1)
        a.prism([(p, q + off0), (r, s + off0), (r, s + off1), (p, q + off1)], 'x', x_a, x_b, key, bevel=0, role=role)
    for s in (-1, 1): band(0, 1, -.014, .010, bx + s * .031 - .003, bx + s * .031 + .003, 'hazard')          # the girders
    band(0, 1, -.002, .004, bx - .027, bx + .027, 'dep_belt'); band(.02, 1, .003, .011, bx - .013, bx + .013, 'ore', 'detail')
    for i in range(1, 9):
        yy, zz = P(i / 9); a.beam((bx - .031, yy, zz - .010), (bx + .031, yy, zz - .010), .0034, 'steel', segs=4, role='detail')
    for f in (.36, .70):                                                      # trestles
        yy, zz = P(f)
        for s in (-1, 1): a.beam((bx + s * .050, yy, G), (bx + s * .030, yy, zz - .012), .0052, 'steel', segs=5, role='steady')
        a.beam((bx - .044, yy, G + (zz - G) * .30), (bx + .036, yy, G + (zz - G) * .74), .0028, 'steel', segs=4, role='steady')
        a.beam((bx + .044, yy, G + (zz - G) * .30), (bx - .036, yy, G + (zz - G) * .74), .0028, 'steel', segs=4, role='steady')
        a.box((bx, yy, G + .008), (.130, .026, .012), 'hq_trim', bevel=0, role='detail')
    a.box((bx, ty1 + .004, zb + .004), (.086, .012, .062), 'sidingd', bevel=0)                              # where it enters
    a.box((bx, ty1 + .008, zb + .004), (.070, .010, .046), 'interior', bevel=0, role='detail')
    # ---------------------------------------------------------------- the covered gallery to the silos
    sx = .400
    gy, gz0, gz1 = -.440, .448, .462
    def gal(dy0, dy1, z0_, z1_, key, role=None):
        a.prism([(tx1 - .004, gz0 + z0_), (sx - .048, gz1 + z0_), (sx - .048, gz1 + z1_), (tx1 - .004, gz0 + z1_)], 'y', gy + dy0, gy + dy1, key, bevel=0, role=role)
    gal(-.030, .030, -.032, .024, 'siding'); gal(-.034, .034, -.038, -.030, 'sidingd'); gal(-.037, .037, .024, .031, 'dep_roof')
    for i in range(7):
        x = tx1 + .050 + i * .092
        for s in (-1, 1): a.box((x, gy + s * .031, .4535 + i * .002), (.044, .004, .018), 'hq_glass', bevel=0, role='glass')
        a.box((x + .046, gy, .452 + i * .002), (.006, .066, .060), 'sidingd', bevel=0, role='detail')
    for x in (-.118, .128):                                                   # its trestles stand behind the hall's back wall
        for (yy, top) in ((-.474, .416), (-.412, .416)):
            foot = G if yy < y0 else on_roof(yy - cy) - .004
            a.beam((x, yy, foot), (x, gy + (-.024 if yy < y0 else .024), top), .0052, 'steel', segs=5, role='steady')
        a.beam((x, -.474, .300), (x, -.416, .400), .0028, 'steel', segs=4, role='steady')
        a.box((x, -.476, G + .008), (.040, .034, .012), 'hq_trim', bevel=0, role='detail')
    # ---------------------------------------------------------------- the silos and their head house
    R, H = .052, .398
    a.box((sx, -.310, .018), (.118, .450, .024), 'concrete2', bevel=.003)
    for k in range(3):
        y = -.468 + k * .158
        a.lathe([(0, .02), (R + .004, .02), (R + .004, .060), (R, .064), (R, H), (0, H)], 'z', 'dep_silo', segs=20, center=(sx, y, 0), role='shell')
        for z in (.150, .355): a.cyl((sx, y, z), 'z', R + .0022, R + .0022, .007, 'hq_trim', segs=20, bevel=0, role='detail')
        a.band(sx, y, R + .004, .245, .030, 14, 0., .35, accent=True)
        a.box((sx + R - .001, y, .046), (.014, .038, .056), 'sidingd', bevel=0, role='detail')               # the draw gate
        a.box((sx + R + .003, y, .078), (.016, .048, .007), 'hazard', bevel=0, role='detail')
    for q in range(12): a.beam((sx + .050, -.400, .060 + q * .029), (sx + .050, -.378, .060 + q * .029), .0015, 'steel', segs=3, role='detail')
    for yy in (-.400, -.378): a.beam((sx + .050, yy, .030), (sx + .050, yy, .412), .0020, 'steel', segs=3, role='steady')
    hy0, hy1, hz = -.524, -.096, H
    hcy = (hy0 + hy1) / 2
    a.box((sx, hcy, hz + .006), (.122, hy1 - hy0 + .012, .014), 'hq_trim', bevel=.002)
    a.box((sx, hcy, hz + .048), (.092, hy1 - hy0 - .012, .072), 'siding', bevel=0)
    a.prism([(sx - .058, hz + .084), (sx + .058, hz + .084), (sx, hz + .118)], 'y', hy0 - .006, hy1 + .006, 'dep_roof', bevel=0)
    a.box((sx, hcy, hz + .082), (.118, hy1 - hy0 + .014, .006), 'sidingd', bevel=0)
    a.box((sx, hcy, hz + .120), (.018, hy1 - hy0 + .014, .008), 'sidingd', bevel=0)
    for j in range(4):
        y = hy0 + .054 + j * .107
        for s in (-1, 1):
            if s < 0 and j == 0: continue
            dep_window(a, sx + s * .046, y, hz + .052, s * math.pi / 2, .044, .034)
    dep_window(a, sx, hy1 - .006, hz + .052, 0., .040, .034); dep_window(a, sx, hy0 + .006, hz + .052, math.pi, .040, .034)
    # ---------------------------------------------------------------- dust cyclones on the back slope, their duct to the tower
    for i, x in enumerate((-.215, -.160)):
        yy = cy - .100; zz = on_roof(.100)
        a.lathe([(0, .016), (.006, .016), (.021, .058), (.021, .104), (.012, .112), (.012, .126), (0, .126)], 'z', 'steel', segs=12, center=(x, yy, zz), role='tall')
        for q in range(3):
            t_ = q * math.tau / 3 + .5
            a.beam((x + math.cos(t_) * .020, yy + math.sin(t_) * .020, zz - .010), (x + math.cos(t_) * .019, yy + math.sin(t_) * .019, zz + .066), .0024, 'hq_frame', segs=4, role='detail')
    a.beam((-.160, cy - .100, on_roof(.100) + .090), (-.215, cy - .100, on_roof(.100) + .090), .0085, 'siding', segs=7)
    a.beam((-.215, cy - .100, on_roof(.100) + .090), (tx1 - .010, tcy + .040, on_roof(.100) + .090), .0085, 'siding', segs=7)
    # ---------------------------------------------------------------- the sorted bays
    a.box((.390, .200, G + .003), (.224, .256, .006), 'concrete2', bevel=0, role='ground')
    a.box((.390, .079, .062), (.224, .018, .108), 'concrete', bevel=.002)                                   # the push wall
    a.box((.390, .079, .118), (.228, .022, .006), 'hq_trim', bevel=0)
    for i in range(4):
        x = .285 + i * .070
        a.prism([(.086, G), (.316, G), (.316, .052), (.240, .078), (.086, .112)], 'x', x - .006, x + .006, 'concrete', bevel=0)
        a.box((x, .318, .034), (.016, .008, .048), 'hazard', bevel=0, role='detail')
    for i, (key, h, run) in enumerate((('ore', .088, .205), ('coal', .074, .180), ('dep_lime', .094, .215))):
        xa, xb = .291 + i * .070, .349 + i * .070; xm = (xa + xb) / 2
        a.prism([(.088, G), (.088 + run, G), (.088 + run * .80, h * .26), (.088 + run * .45, h * .70), (.118, h), (.088, h * .92)], 'x', xa, xb, key, bevel=0)
        for q in range(11):                                                   # lumps on it, more at its foot
            f = (.12, .24, .33, .45, .52, .63, .70, .80, .86, .95, 1.02)[q]; r = .010 + .004 * ((q * 7 + i) % 3)
            zz = max(G, h * (1.04 - f) if f > .15 else h)
            a.rbox((xm + ((q * 5 + i * 3) % 7 - 3) * .0062, .088 + run * f, zz), (r * 1.3, r, r * .9), (q * .7, q * 1.1 + i, q * .9), key, role='detail')
    # ---------------------------------------------------------------- the yard: billets, pallets, lamps
    for (x, y, nx) in ((-.420, .205, 3), (-.420, .300, 2)):                   # stacked billets on timbers
        for s in (-1, 1): a.box((x + s * .032, y, G + .005), (.010, .066, .008), 'timber', bevel=0, role='detail')
        for l in range(nx):
            for j in range(3 - (l % 2)):
                a.box((x, y + (j - (1 - (l % 2) * .5)) * .020, G + .018 + l * .016), (.100, .016, .014), 'dep_ingot', bevel=.002, role='detail')
    n0 = len(a.parts); pallet_stack(a, -.318, .195, 3, tarp=True); pallet_stack(a, -.318, .270, 2); crates(a, -.330, .335, 1); kit_lift(a, n0, G)
    floodlight(a, -.480, .345, .40, role='steady'); floodlight(a, .488, -.020, .40, role='steady')
    for x in (-.258, .278): a.cyl((x, .118, G), 'z', .0056, .0050, .034, 'hazard', segs=8, bevel=0, role='detail')
    a.wall(-.07, -.17, .78, .59); a.wall(.39, .2, .22, .26); a.wall(.4, -.31, .1, .44); a.wall(-.39, -.45, .2, .2)

    # ================================================================ damage
    from se_buildkit import Blast
    a.blast_override = {
        1: [Blast((x1 - .04, y1 - .02, eave + .02), .105, .10), Blast((tx1 - .02, ty0 + .03, teave - .01), .075, .11),
            Blast((sx + .02, hy1 - .02, hz + .06), .065, .075), Blast((-.10, cy - .13, on_roof(.13)), .065, .06)],
        2: [Blast((x1 - .11, cy + .06, eave + .04), .215, .24, collapse=True), Blast((tx1 - .03, ty0 + .04, teave), .125, .19, collapse=True),
            Blast((sx, hy1 - .02, hz + .02), .110, .17), Blast((.010, gy, .455), .085, .09), Blast((-.14, cy - .13, on_roof(.13)), .085, .09),
            Blast((.285, .30, .05), .05, .06)]}

    def drop(b, lo, hi):
        dead = [f for f in b.a.bm.faces if lo <= f[b.a.pidl] < hi]
        if dead: bmesh.ops.delete(b.a.bm, geom=dead, context='FACES')

    def fallen_gallery(b, x, y, z, L, tilt, yaw, k=1):
        """A length of the covered conveyor on its side: the clad tube and its ochre roof."""
        b.slab(x, y, z, .056, L, .052, tilt, yaw, 'siding~%d' % k)
        b.slab(x + .030 * math.cos(yaw), y + .030 * math.sin(yaw), z + .004, .006, L * .96, .066, tilt, yaw, 'dep_roof~%d' % k)

    def hurt(b, stage):
        if stage == 1: return
        fallen_gallery(b, .010, -.492, .046, .150, .14, 1.45)                  # the piece between the trestles lies behind the hall
        b.slab(.190, .150, .036, .150, .110, .008, .24, .5, 'dep_roof~1')      # roof sheets blown onto the apron
        b.slab(.060, .270, .020, .090, .070, .006, .10, 1.2, 'dep_roof~1')
        b.new_pid(); b.heap(sx - .005, hy1 + .030, .060, .050, .050, ['dep_silo~1', 'rubble', 'dep_silo~1'], 9)
    a.damage_extra = hurt

    def ruin(b):
        """s3: the tower's base with one clad corner, a silo that still stands beside a fallen one, the hall's end gable, the
        gallery across the mound, ochre sheets on everything."""
        A = b.a
        dead = [f for f in A.bm.faces if (lambda q: abs(q.x) > .52 or not -.56 < q.y < .39)(f.calc_center_median())]
        if dead: bmesh.ops.delete(A.bm, geom=dead, context='FACES')            # a pole that fell off the lot
        for p in a.info:                                                      # the hall's cut-down box: mounds between its walls instead
            if p is not None and p.role == 'shell' and p.key in ('siding', 'dep_silo') and p.size.z > .10 and p.lo.z < .1: drop(b, p.idx, p.idx + 1)
        def wall(pts, axis, p, key, th=.012): b.new_pid(); A.prism(pts, axis, p, p + th, key, bevel=0)
        def ragged(u0, u1, z, lo, hi, axis, p, key):
            n = max(4, int((u1 - u0) / .050))
            wall([(u0, z), (u1, z)] + [(u1 - (u1 - u0) * i / n, z + lo + (hi - lo) * ((i * 5 + int(abs(p) * 97)) % 7) / 6) for i in range(n + 1)], axis, p, key)
        ragged(y0, y1, .05, .03, .13, 'x', x1 - .012, 'siding~1'); ragged(x0, x1, .05, .02, .14, 'y', y0, 'siding~1'); ragged(x0, .10, .05, .02, .09, 'y', y1 - .012, 'siding~1')
        wall([(y0, .05), (y1 - .02, .05), (y1 - .03, .16), (y1 - .10, .20), (cy + .06, .30), (cy, .325), (cy - .05, .28), (cy - .09, .22), (y0 + .06, .19), (y0, .13)], 'x', x0, 'siding~1')   # the end gable
        b.new_pid(); b.heap(cx + .02, cy, .275, .220, .135, ['siding~1', 'dep_roof~1', 'rubble', 'hq_trim', 'sidingd~1'], 34)
        b.new_pid(); b.heap(tcx + .02, tcy + .01, .105, .080, .150, ['siding~1', 'concrete~1', 'rubble', 'dep_roof~1'], 18)
        T = .372                                                              # the tower's corner
        wall([(tx0, base), (tx1 - .03, base), (tx1 - .05, .20), (tx0 + .09, .23), (tx0 + .07, .31), (tx0 + .03, T), (tx0, T + .01)], 'y', ty0, 'siding~1')
        wall([(ty0, base), (ty1, base), (ty1 - .02, .22), (ty1 - .07, .25), (ty0 + .07, .33), (ty0 + .02, T), (ty0, T + .01)], 'x', tx0, 'siding~1')
        ragged(ty0, ty1, G, .06, .13, 'x', tx1 - .012, 'hq_wall~1'); ragged(tx0, tx1, G, .07, .14, 'y', ty1 - .012, 'hq_wall~1')
        b.new_pid(); A.box((tcx, ty0 + .008, base / 2), (tw, .016, base), 'hq_wall~1', bevel=0); b.new_pid(); A.box((tx0 + .008, tcy, base / 2), (.016, td, base), 'hq_wall~1', bevel=0)
        for z in (base + .122,): b.new_pid(); A.box((tx0 + .045, ty0 + .004, z), (.10, .022, .010), 'sidingd~1', bevel=0); b.new_pid(); A.box((tx0 + .004, ty0 + .045, z), (.022, .10, .010), 'sidingd~1', bevel=0)
        for (x, y, z, ww, dd) in ((tx0 + .045, ty0 + .004, base + .066, .040, .016), (tx0 + .004, ty0 + .045, base + .066, .016, .040), (tx0 + .004, ty0 + .125, base + .046, .016, .040)):
            b.new_pid(); A.box((x, y, z), (ww, dd, .046), 'interior', bevel=0)
        n = 8 if b.lod else 18                                                # the back silo stands, broken open; the middle one is a stump; one lies down
        for (y, h, lean) in ((-.468, .290, 0), (-.310, .110, 1)):
            for k in range(n):
                t0, t1 = k * math.tau / n, (k + 1) * math.tau / n
                top = h * (1 - .30 * max(0., math.cos(t0 - 1.2)) - .10 * ((k * 5) % 3) / 2)
                q = [(sx + math.cos(t) * r_, y + math.sin(t) * r_) for (t, r_) in ((t0, R - .009), (t0, R), (t1, R), (t1, R - .009))]
                b.new_pid(); A.prism(q, 'z', .02, top, 'dep_silo~1', bevel=0)
        b.new_pid(); A.cyl((sx - .010, -.262, .062), (.22, 1., -.04), R, R, .170, 'dep_silo~1', segs=n, bevel=0)
        b.new_pid(); A.cyl((sx + .0275, -.0925, .0552), (.22, 1., -.04), R * .86, R * .86, .001, 'interior', segs=n, bevel=0)
        b.new_pid(); b.heap(sx, -.330, .062, .120, .060, ['dep_silo~1', 'rubble', 'dep_silo~2'], 12)
        fallen_gallery(b, -.060, -.350, .165, .330, -.16, 1.30)
        fallen_gallery(b, .230, -.420, .110, .200, .30, 1.75)
        for (x, y, z, w_, d_, tilt_, yaw) in ((.16, -.12, .150, .22, .17, .34, .2), (-.10, -.10, .160, .20, .16, -.36, .5), (.05, -.27, .165, .19, .14, .25, 1.3),
                                              (.19, .08, .060, .18, .12, .30, -.2), (-.13, .09, .070, .17, .11, .42, .3), (tcx + .05, tcy + .05, .150, .14, .11, .55, .8), (sx - .02, .010, .050, .13, .10, .28, .6)):
            b.slab(x, y, z, w_, d_, .008, tilt_, yaw, 'dep_roof~1')
        if not b.lod:
            for k in range(9):
                ang = k * .72 + .2
                b.column(cx + math.cos(ang) * .22, cy + math.sin(ang) * .17, .05, .16 + (k % 3) * .05, .6 if k % 2 else 0, ang)
    a.ruin_extra = ruin
    return finish(a)
