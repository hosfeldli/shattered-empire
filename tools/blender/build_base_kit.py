# Shattered Empires — the shared parts of the base buildings (docs/art/BASE_KIT.md has the rules).
# Run by build_buildings.py in its own namespace before the building files (Rec, PAL and the yard helpers are its).
# 2026-12-30: taken out of the headquarters when the user asked for every base building and the wall at its level.
# Change a part here only if every building that uses it stays right; a part of one building belongs in its own file.

PAL.update({
    # paler than they look here: the game lights a shaded wall with little more than the sky, so mid greys turn near black there
    'hq_wall': ((.87, .84, .765), CONCRETE), 'hq_trim': ((.81, .785, .72), CONCRETE), 'hq_deck': ((.56, .56, .535), CONCRETE),
    'hq_yard': ((.68, .665, .615), CONCRETE), 'hq_frame': ((.30, .32, .31), PLAIN),
    'hq_glass': ((.12, .19, .22), GLASS), 'radome': ((.78, .78, .73), PLAIN), 'hq_rib': ((.58, .58, .54), PLAIN),
})
finalize_palette()

ST = .12            # a storey
HQ_G = .032         # the yard's surface

def kit_lift(a, n0, dz=HQ_G):
    """Raise every part recorded since n0: the shared yard kit stands on z = 0, the yard lies higher."""
    for i in range(n0, len(a.parts)):
        kind, args, kw, role = a.parts[i]
        A = list(args)
        up = lambda p: (p[0], p[1], p[2] + dz)
        if kind == 'beam': A[0], A[1] = up(A[0]), up(A[1])
        elif kind == 'prism':
            if A[1] == 'z': A[2] += dz; A[3] += dz
            else: A[0] = [(p[0], p[1] + dz) for p in A[0]]
        elif kind == 'lathe': kw = dict(kw, center=up(kw.get('center', (0, 0, 0))))
        else: A[0] = up(A[0])
        a.parts[i] = (kind, tuple(A), kw, role)

def kit_window(a, x, y, z, ang, w, h, key='window', cross=True):
    """A framed window on a wall that faces heading ang (0 = +Y): (x, y) on the wall's face, z its middle."""
    s, c = math.sin(ang), math.cos(ang)
    def bar(u, out, z0, z1, ww, dd, k, role='detail'):
        a.obox(x + c * u + s * out, y - s * u + c * out, z0, z1, ww, dd, ang, k, bevel=0, role=role)
    bar(0, .001, z - h / 2 - .006, z + h / 2 + .006, w + .013, .008, 'hq_frame')
    bar(0, .003, z - h / 2, z + h / 2, w, .007, key, 'glass')
    if cross:
        bar(0, .004, z - h / 2, z + h / 2, .0045, .008, 'hq_frame')
        bar(0, .004, z + h * .14, z + h * .14 + .0045, w, .008, 'hq_frame')
    bar(0, .006, z - h / 2 - .013, z - h / 2 - .005, w + .024, .016, 'hq_trim')

def kit_sides(x0, x1, y0, y1):
    """The four walls of a block: heading, length, middle and outward offset of each face."""
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    return ((0., x1 - x0, cx, y1), (math.pi, x1 - x0, cx, y0), (math.pi / 2, y1 - y0, x1, cy), (-math.pi / 2, y1 - y0, x0, cy))

def kit_block(a, x0, x1, y0, y1, z0, floors, bays, wall='hq_wall', trim='hq_trim', piers=True, ww=.046, wh=.056, skip=()):
    """A block of storeys: a box and a floor per storey, a band at every floor, piers between the bays, framed windows.
    bays = (front and back, sides); skip = {(side 0..3, floor, bay)} leaves a window out (doors, wings built against it)."""
    cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
    for f in range(floors):
        z = z0 + ST * f
        a.box((cx, cy, z + ST / 2), (w, d, ST), wall, bevel=.003)
        a.box((cx, cy, z + .006), (w - .02, d - .02, .010), 'conc_d', bevel=0)                    # the floor a breach opens onto
        if f: a.box((cx, cy, z), (w + .014, d + .014, .013), trim, bevel=.002)
        for k, (ang, L, mx, my) in enumerate(kit_sides(x0, x1, y0, y1)):
            n = bays[0] if k < 2 else bays[1]
            s, c = math.sin(ang), math.cos(ang)
            for i in range(n):
                if (k, f, i) in skip or (k, f, None) in skip: continue
                u = (i + .5) * L / n - L / 2
                kit_window(a, mx + c * u, my - s * u, z + .066, ang, ww, wh)
    if piers:
        top = z0 + ST * floors
        for k, (ang, L, mx, my) in enumerate(kit_sides(x0, x1, y0, y1)):
            n = bays[0] if k < 2 else bays[1]
            s, c = math.sin(ang), math.cos(ang)
            for i in range(1, n):
                u = i * L / n - L / 2
                a.obox(mx + c * u + s * .004, my - s * u + c * .004, z0, top, .018, .014, ang, trim, bevel=0)
        for (x, y) in ((x0, y0), (x1, y0), (x1, y1), (x0, y1)):
            a.box((x, y, (z0 + top) / 2), (.034, .034, top - z0), trim, bevel=.003)

def kit_flat_roof(a, x0, x1, y0, y1, z, rise=.03):
    """A flat roof: a dark felt deck inside a pale parapet with a coping. Returns the deck's height."""
    cx, cy, w, d = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
    a.box((cx, cy, z + .004), (w + .02, d + .02, .014), 'hq_trim', bevel=.002)                    # the cornice
    a.box((cx, cy, z + .012), (w - .03, d - .03, .006), 'roofl', bevel=0)
    for (x, y, ww, dd) in ((cx, y1 - .009, w, .018), (cx, y0 + .009, w, .018), (x1 - .009, cy, .018, d - .036), (x0 + .009, cy, .018, d - .036)):
        a.box((x, y, z + .010 + rise / 2), (ww, dd, rise), 'hq_wall', bevel=0)
        a.box((x, y, z + .012 + rise), (ww + .008, dd + .008, .007), 'hq_trim', bevel=.001)
    return z + .015

def kit_rail(a, pts, z, h=.034, step=.07, closed=True):
    """A steel railing along points."""
    n = len(pts)
    for i in range(n if closed else n - 1):
        p, q = pts[i], pts[(i + 1) % n]
        for f in (.55, 1.): a.beam((p[0], p[1], z + h * f), (q[0], q[1], z + h * f), .0019, 'steel', segs=4)
        m = max(1, int(math.hypot(q[0] - p[0], q[1] - p[1]) / step))
        for j in range(m):
            t = j / m
            x, y = p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t
            a.parts.append(('beam', ((x, y, z), (x, y, z + h), .0019, 'steel'), {'segs': 4}, 'detail'))

def kit_square(cx, cy, w, d=None):
    d = d or w
    return [(cx - w / 2, cy - d / 2), (cx + w / 2, cy - d / 2), (cx + w / 2, cy + d / 2), (cx - w / 2, cy + d / 2)]

def kit_hip(a, cx, cy, w, z, rise, key='roof_bar', d=None):
    """A hipped tin roof with a dark eave and a cap."""
    a.prism(kit_square(cx, cy, w, d), 'z', z, z + .007, 'sidingd', bevel=0)
    a.prism(kit_square(cx, cy, w, d), 'z', z + .007, z + rise, key, bevel=0, inset=(.12, .12))
    a.box((cx, cy, z + rise + .003), (w * .15, (d or w) * .15, .010), 'sidingd', bevel=0, role='detail')

def kit_dish(a, x, y, z, r, az, el=.7):
    """A satellite dish on a post: a shallow bowl that looks along heading az, tilted up by el, with its feed on struts."""
    v = (math.sin(az) * math.cos(el), math.cos(az) * math.cos(el), math.sin(el))
    side = (math.cos(az), -math.sin(az), 0.)
    up = (v[1] * side[2] - v[2] * side[1], v[2] * side[0] - v[0] * side[2], v[0] * side[1] - v[1] * side[0])
    c = (x, y, z + r * .95)
    a.cyl((x, y, z), 'z', .010, .008, r * .95, 'steel', segs=8, bevel=0)
    a.cyl(tuple(c[i] - v[i] * r * .10 for i in range(3)), v, r * .28, r, r * .26, 'radome', segs=16, bevel=0)
    rim = tuple(c[i] + v[i] * r * .16 for i in range(3))
    a.cyl(rim, v, r * .84, r * .80, .002, 'hq_rib', segs=16, bevel=0, role='detail')
    f = tuple(c[i] + v[i] * r * .95 for i in range(3))
    for k in range(3):
        t = k * math.tau / 3
        p = tuple(rim[i] + (side[i] * math.cos(t) + up[i] * math.sin(t)) * r * .82 for i in range(3))
        a.beam(p, f, .0016, 'steel', segs=3)
    a.cyl(tuple(f[i] - v[i] * .006 for i in range(3)), v, .006, .008, .014, 'hq_frame', segs=6, bevel=0, role='detail')

def kit_radome(a, x, y, z, r):
    """A radar dome of panels on a drum with a walkway: raised seams along eight meridians and four parallels."""
    a.cyl((x, y, z), 'z', r * .86, r * .82, r * .42, 'hq_wall', segs=20, bevel=.002)
    a.cyl((x, y, z + r * .38), 'z', r * 1.12, r * 1.12, .010, 'hq_trim', segs=20, bevel=0)
    kit_rail(a, [(x + math.cos(k * math.tau / 10) * r * 1.08, y + math.sin(k * math.tau / 10) * r * 1.08) for k in range(10)], z + r * .38 + .01, .026, .2)
    cz = z + r * .38 + r * .80
    a.ellipsoid((x, y, cz), (r, r, r), 'radome', segs=20, rings=12)
    R = r * 1.004
    P = lambda la, lo: (x + math.cos(la) * math.cos(lo) * R, y + math.cos(la) * math.sin(lo) * R, cz + math.sin(la) * R)
    for m in range(8):
        for j in range(6):
            la0, la1 = -.62 + j * .365, -.62 + (j + 1) * .365
            a.parts.append(('beam', (P(la0, m * math.pi / 4 + .2), P(min(la1, 1.57), m * math.pi / 4 + .2), .0022, 'hq_rib'), {'segs': 3}, 'seam'))
    for la in (-.35, .1, .55, 1.):
        for m in range(16):
            a.parts.append(('beam', (P(la, m * math.pi / 8), P(la, (m + 1) * math.pi / 8), .0022, 'hq_rib'), {'segs': 3}, 'seam'))

def kit_ac(a, x, y, z, w=.075, d=.055):
    """An air-conditioning unit: a ribbed box on feet with a round fan."""
    a.box((x, y, z + .026), (w, d, .040), 'siding', bevel=.003)
    a.box((x, y, z + .003), (w * .8, d * .8, .008), 'dark', bevel=0, role='detail')
    a.cyl((x, y, z + .046), 'z', d * .38, d * .38, .004, 'hq_frame', segs=12, bevel=0, role='detail')
    a.cyl((x, y, z + .050), 'z', d * .13, d * .13, .003, 'siding', segs=6, bevel=0, role='detail')

def kit_star(a, x, y, r, z):
    """The base's painted star in a ring, on the paving."""
    n = 28
    for k in range(n):
        t0, t1 = k / n * math.tau, (k + 1) / n * math.tau
        q = [(x + math.cos(t) * rr, y + math.sin(t) * rr) for (t, rr) in ((t0, r * .88), (t0, r), (t1, r), (t1, r * .88))]
        a.prism(q, 'z', z, z + .0012, 'stripe', bevel=0, role='ground')
    pts = []
    for k in range(10):
        t = math.pi / 2 + k * math.pi / 5; rr = r * (.74 if k % 2 == 0 else .30)
        pts.append((x + math.cos(t) * rr, y + math.sin(t) * rr))
    a.prism(pts, 'z', z, z + .0012, 'stripe', bevel=0, role='ground')

def kit_guard_tower(a, x, y, ang, h, stone):
    """A guard tower that looks along ang. Timber legs, a boarded and sandbagged platform under a hipped tin roof; from
    Tier III (stone) a concrete shaft with a glazed cabin and a searchlight."""
    s, c = math.sin(ang), math.cos(ang)
    if stone:
        a.prism(polygon(x, y, .066, 8, math.pi / 8), 'z', HQ_G, HQ_G + .03, 'hq_trim', bevel=.002)
        a.prism(polygon(x, y, .054, 8, math.pi / 8), 'z', HQ_G, h, 'hq_wall', bevel=0, inset=(.86, .86))
        for f in (.36, .68): a.prism(polygon(x, y, .054, 8, math.pi / 8), 'z', h * f, h * f + .008, 'hq_trim', bevel=0)
        for f in (.27, .60): a.obox(x + s * .047, y + c * .047, h * f, h * f + .034, .012, .012, ang, 'slit', bevel=0, role='detail')
        a.prism(polygon(x, y, .088, 8, math.pi / 8), 'z', h - .006, h + .010, 'hq_trim', bevel=.002)
        kit_rail(a, polygon(x, y, .083, 8, math.pi / 8), h + .010, .026, .2)
        a.prism(polygon(x, y, .056, 8, math.pi / 8), 'z', h + .010, h + .030, 'hq_wall', bevel=0)
        a.prism(polygon(x, y, .054, 8, math.pi / 8), 'z', h + .030, h + .068, 'hq_glass', bevel=0, role='shell', inset=(1.06, 1.06))
        for k in range(8):
            t = math.pi / 8 + k * math.pi / 4
            a.beam((x + math.cos(t) * .055, y + math.sin(t) * .055, h + .028), (x + math.cos(t) * .058, y + math.sin(t) * .058, h + .07), .003, 'hq_frame', segs=4)
        a.prism(polygon(x, y, .082, 8, math.pi / 8), 'z', h + .066, h + .074, 'sidingd', bevel=0)
        a.prism(polygon(x, y, .082, 8, math.pi / 8), 'z', h + .074, h + .108, 'roof_bar', bevel=0, inset=(.14, .14))
        a.beam((x, y, h + .10), (x, y, h + .15), .002, 'dark', segs=4)
        sx, sy, sz = x + s * .078, y + c * .078, h + .026
    else:
        for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            a.beam((x + u * .058, y + v * .058, HQ_G - .01), (x + u * .046, y + v * .046, h), .0058, 'timber', segs=5, role='steady')
            a.beam((x + u * .050, y + v * .050, h), (x + u * .050, y + v * .050, h + .082), .0036, 'timber', segs=4, role='steady')
        lv = max(1, int(round((h - .04) / .11)))
        for j in range(lv):                                                   # cross braces, storey by storey, on every side
            z0, z1 = HQ_G + .01 + (h - HQ_G - .02) * j / lv, HQ_G + .01 + (h - HQ_G - .02) * (j + 1) / lv
            for (u0, v0, u1, v1) in ((-1, -1, 1, -1), (1, -1, 1, 1), (1, 1, -1, 1), (-1, 1, -1, -1)):
                r0, r1 = .056 - .010 * j / lv, .056 - .010 * (j + 1) / lv
                a.beam((x + u0 * r0, y + v0 * r0, z0), (x + u1 * r1, y + v1 * r1, z1), .0026, 'timber', segs=4, role='steady')
        a.box((x, y, h + .004), (.132, .132, .010), 'timber', bevel=.002, role='steady')
        for (ox, oy, w, d) in ((0, .062, .124, .005), (0, -.062, .124, .005), (.062, 0, .005, .124), (-.062, 0, .005, .124)):
            a.box((x + ox, y + oy, h + .024), (w, d, .030), 'timber', bevel=0, role='steady')
        for q in range(4):                                                    # sandbags along the parapet
            aa = q * math.pi / 2
            for u in (-.036, .0, .036):
                a.sandbag((x + math.sin(aa) * .056 + math.cos(aa) * u, y + math.cos(aa) * .056 - math.sin(aa) * u, h + .044), aa + math.pi / 2, .038, .024, .018, 'sandbag', bend=0, seed=q * 7 + int(u * 100))
        kit_hip(a, x, y, .158, h + .080, .044)
        for j in range(int(h / .03)):                                         # the ladder on the yard side
            a.parts.append(('beam', ((x - s * .066 - c * .012, y - c * .066 + s * .012, .04 + j * .03), (x - s * .066 + c * .012, y - c * .066 - s * .012, .04 + j * .03), .0016, 'steel'), {'segs': 3}, 'detail'))
        sx, sy, sz = x + s * .070, y + c * .070, h + .058
    a.beam((x + s * .03, y + c * .03, sz), (x + s * .115, y + c * .115, sz - .004), .0042, 'gun', segs=6)
    a.cyl((sx + c * .034, sy - s * .034, sz - .006), (s, c, -.25), .012, .014, .018, 'hq_frame', segs=10, bevel=0, role='detail')
    a.cyl((sx + c * .034 + s * .018, sy - s * .034 + c * .018, sz - .011), (s, c, -.25), .012, .012, .002, 'lamp', segs=10, bevel=0, role='detail')

# ------------------------------------------------------------------ damage (for a.damage_extra / a.ruin_extra)
def kit_drop(a, b, role):
    """Delete every part recorded with this role from the damaged build b (a mast that fell, a dome's seams)."""
    g = {}
    for f in b.a.bm.faces: g.setdefault(f[b.a.pidl], []).append(f)
    dead = [f for p in a.info if p is not None and p.role == role for f in g.get(p.idx, [])]
    if dead: bmesh.ops.delete(b.a.bm, geom=dead, context='FACES')

def kit_clear(b, x, y, half, z):
    """Nothing of a part that lost its footing stays in the air: delete all faces above z within half of (x, y)."""
    dead = [f for f in b.a.bm.faces if (lambda q: q.z > z and abs(q.x - x) < half and abs(q.y - y) < half)(f.calc_center_median())]
    if dead: bmesh.ops.delete(b.a.bm, geom=dead, context='FACES')
