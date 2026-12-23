# Shattered Empires — merged low LODs for vehicles and aircraft (art round 2, 2026-12-12).
#
# Contract (docs/art/VISUAL_DIRECTION.md §9, CATALOG.md): <Name>_lod1 and <Name>_lod2 are ONE mesh per vehicle in the
# default pose (turret forward, gun at its drawn elevation, wheels and tracks baked in), in the space of the hull
# model <Name>, so the far draw is one instance with the hull's own transform -- INCLUDING the tracked hulls'
# proportion scale (UnitRenderer draws tracked hulls .64 wide x 1.12 long). Parts the renderer draws at other
# scales (turrets .8 or .86 wide, unscaled barrels, wheels and track links) are pre-divided by that scale here.
# Tanks get matching TankTrim_lodN / AutoTrim_lodN (hull + turret team trim merged) so a far tank keeps its
# team colour; draw them with the same transform as the hull LOD.
# Excluded on purpose: the helicopter's main and tail rotors (they spin; draw the Rotor or a disc apart).
#
# The builders are re-run with se_meshkit.DETAIL = level (no chamfers, fewer segments), their parts are captured
# instead of written, merged through the renderer's pivots, then parts too small for the distance are dropped
# and the rest collapse-decimated to the budget.
import math, bmesh
import se_meshkit as K
from se_meshkit import Asset
from mathutils import Matrix, Vector
import build_tanks, build_support

def S(x, y, z): return Matrix.Diagonal((x, y, z, 1))
def T(x, y, z): return Matrix.Translation((x, y, z))
def RX(a): return Matrix.Rotation(a, 4, 'X')
PROP = (.64, 1.12, 1.)                     # tracked hulls: Unity (.64, 1, 1.12) -> Blender (x, y fwd, z up)
INV = S(1 / PROP[0], 1 / PROP[1], 1)

# (min_long, min_thin, triangle budget) per class and level (VISUAL_DIRECTION §9)
BUDGET = {
    'tracked':  {1: (.05, .012, 1800), 2: (.16, .03, 380)},
    'wheeled':  {1: (.05, .012, 1400), 2: (.15, .04, 320)},
    'air':      {1: (.06, .014, 1300), 2: (.14, .035, 320)},
    'small':    {1: (.06, .014, 700), 2: (.14, .035, 240)},
    'trim':     {1: (.04, .01, 400), 2: (.10, .03, 120)},
}

G = None   # build_military.py's module globals (its builders read their `save` from there)

def _capture(call, level):
    """Run call(save) with a capturing save; returns {name: Asset} of what it built."""
    got = {}
    K.DETAIL[0] = level
    try:
        call(lambda a, **kw: got.__setitem__(a.name, a))
    finally:
        K.DETAIL[0] = 0
    return got

def mil(fn, *args, level, **kw):
    """A build_military.py builder (they use that module's global save)."""
    def call(cap):
        old = G['save']; G['save'] = cap
        try: G[fn](*args, **kw)
        finally: G['save'] = old
    return list(_capture(call, level).values())[0]

def fn(f, level, name=None):
    """A builder taking save first (build_tanks, build_support)."""
    got = _capture(lambda cap: f(cap) if name is None else f(cap, name), level)
    return list(got.values())[0]

# ---------------------------------------------------------------- running gear in LOD space
def _stadium(r, n):
    pts = []
    for k in range(n + 1):
        a = -math.pi / 2 + math.pi * k / n; pts.append((.37 + math.cos(a) * r, .13 + math.sin(a) * r))
    for k in range(n + 1):
        a = math.pi / 2 + math.pi * k / n; pts.append((-.37 + math.cos(a) * r, .13 + math.sin(a) * r))
    return pts

def tracks(a, level):
    """The renderer's track loop (links at x +-.434, .143 wide, .018 thick, arcs r .109 about y +-.37, z .13; all in
    hull units). Level 1: an open band (road wheels show through); level 2: a solid block."""
    n = 5 if level == 1 else 3
    for s in (-1, 1):
        x0, x1 = s * .434 - .0715, s * .434 + .0715
        if level >= 2:
            a.prism(_stadium(.118, n), 'x', x0, x1, 'rubber', bevel=0)
            continue
        out, inn = _stadium(.118, n), _stadium(.10, n)
        bm = a.bm
        O0 = [bm.verts.new((x0, y, z)) for y, z in out]; O1 = [bm.verts.new((x1, y, z)) for y, z in out]
        I0 = [bm.verts.new((x0, y, z)) for y, z in inn]; I1 = [bm.verts.new((x1, y, z)) for y, z in inn]
        faces = []
        m = len(out)
        for i in range(m):
            j = (i + 1) % m
            faces.append(bm.faces.new((O0[i], O0[j], O1[j], O1[i])))
            faces.append(bm.faces.new((I0[i], I1[i], I1[j], I0[j])))
            faces.append(bm.faces.new((O0[i], I0[i], I0[j], O0[j])))
            faces.append(bm.faces.new((O1[i], O1[j], I1[j], I1[i])))
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        a._finish(faces, 'rubber', 0)

def wheel_part(r, w, level, steel=True):
    """One wheel about the origin, rolling about X, in true size."""
    a = Asset('wheel')
    segs = 8 if level == 1 else 6
    a.cyl((-w / 2, 0, 0), 'x', r, r, w, 'rubber', segs=segs, bevel=0)
    if steel and level == 1:
        for s in (-1, 1):
            a.cyl((s * w / 2, 0, 0), (s, 0, 0), r * .6, r * .55, .006, 'steel', segs=6, bevel=0, caps=True)
    return a

def road_wheels(a, level):
    if level >= 2: return
    w = wheel_part(.084, .05, level, steel=False)
    for s in (-1, 1):
        for i in range(5):
            y = -.38 + (.36 + .38) * i / 4
            a.merge(w, T(s * .432, y, .106) @ INV)

def wheels(a, track, axles, level, z=.104, scale=1., ys=None):
    w = wheel_part(.106 * scale, .078 * scale, level)
    ys = ys or [-.38 + (.36 + .38) * i / (axles - 1) for i in range(axles)]
    for s in (-1, 1):
        for y in ys:
            a.merge(w, T(s * track, y, z))

def finish(save, a, cls, level, **kw):
    min_long, min_thin, budget = BUDGET[cls][level]
    a.drop_small(min_long, min_thin)
    pre = a.tri_count()
    a.decimate(max(budget, int(pre * .8)))   # gentle only: heavier collapses tear hard-surface parts
    print('[lod] %-18s %5d tris after dropping small parts -> %d' % (a.name, pre, a.tri_count()))
    if a.tri_count() == 0:   # every part too small for this level (the autonomous tank's marker-light trim at lod2): write
        print('[lod] %-18s empty, not written (the level above draws here)' % a.name)   # nothing; the runtime uses lod1
        return
    save(a, ao_rays=8 if level == 1 else 5, **kw)

# ---------------------------------------------------------------- vehicles
def tracked(save, name, level, hull, turret, tsx, barrel=None, barrel_y=0., elev=0., ring_y=0., trim=None, trims=None):
    a = Asset('%s_lod%d' % (name, level))
    a.merge(hull)
    a.merge(turret, INV @ T(0, ring_y, 0) @ S(tsx, 1, 1))
    if barrel is not None:
        a.merge(barrel, INV @ T(0, ring_y + .17, barrel_y) @ RX(elev))
    tracks(a, level)
    road_wheels(a, level)
    finish(save, a, 'tracked', level, ground_ao=.085)
    if trims:
        t = Asset('%s_lod%d' % (trim, level))
        t.merge(trims[0]); t.merge(trims[1], INV @ S(tsx, 1, 1))
        finish(save, t, 'trim', level)
    split_turret(save, name, level, hull, turret, tsx, barrel, barrel_y, elev, ring_y, trim, trims)

# Split-turret LODs (motion pass 3, 2026-12-12; UnitRenderer.MergedLods.cs): the merged LOD bakes the turret forward, so a
# far tank could not turn its gun toward its target. <Name>Base_lodN is the hull, tracks and road wheels in the hull's
# proportioned space (drawn exactly like <Name>_lodN); <Name>Top_lodN is the turret and gun in TRUE proportions about
# the hull origin's vertical axis (drawn with the hull's uniform scale and the turret's swivel, as the detailed
# turret). Trims split the same way.
TOP_BUDGET = {1: (.04, .01, 700), 2: (.10, .02, 220)}   # keeps the gun barrel at level 2

def split_turret(save, name, level, hull, turret, tsx, barrel, barrel_y, elev, ring_y, trim, trims):
    b = Asset('%sBase_lod%d' % (name, level))
    b.merge(hull)
    tracks(b, level)
    road_wheels(b, level)
    finish(save, b, 'tracked', level, ground_ao=.085)
    top = Asset('%sTop_lod%d' % (name, level))
    top.merge(turret, T(0, ring_y, 0) @ S(tsx, 1, 1))
    if barrel is not None:
        top.merge(barrel, T(0, ring_y + .17, barrel_y) @ RX(elev))
    min_long, min_thin, budget = TOP_BUDGET[level]
    top.drop_small(min_long, min_thin)
    pre = top.tri_count()
    top.decimate(max(budget, int(pre * .8)))
    print('[lod] %-18s %5d tris after dropping small parts -> %d' % (top.name, pre, top.tri_count()))
    save(top, ao_rays=8 if level == 1 else 5)
    if trims:
        tb = Asset('%sBase_lod%d' % (trim, level)); tb.merge(trims[0]); finish(save, tb, 'trim', level)
        tt = Asset('%sTop_lod%d' % (trim, level)); tt.merge(trims[1], S(tsx, 1, 1)); finish(save, tt, 'trim', level)

def build_all(save, military_globals):
    global G
    G = military_globals
    for L in (1, 2):
        # main battle tank and its team trim
        tracked(save, 'Tank', L, fn(build_tanks.tank_hull, L), fn(build_tanks.tank_turret, L), .8, fn(build_tanks.tank_barrel, L), .420, .02,
                trim='TankTrim', trims=(fn(build_tanks.tank_trim, L), fn(build_tanks.turret_trim, L)))
        # autonomous tank (the renderer's extra 1.12 is uniform, so it does not enter here)
        tracked(save, 'Autonomous', L, fn(build_tanks.auto_hull, L), fn(build_tanks.auto_turret, L), .8, fn(build_tanks.auto_barrel, L), .362, .02,
                trim='AutoTrim', trims=(fn(build_tanks.auto_trim, L), fn(build_tanks.remote_trim, L)))
        # self-propelled howitzer (the tube drawn raised .25 rad)
        tracked(save, 'Howitzer', L, mil('tank_hull', 'Howitzer', artillery=True, level=L), mil('turret', 'HowitzerTurret', 2, level=L), .8,
                mil('barrel', 'HowitzerBarrel', artillery=True, level=L), .455, .25)
        # IFV: turret ring at hull z +.02, turret .86 wide, gun built in
        tracked(save, 'Ifv', L, fn(build_support.ifv_hull, L), fn(build_support.ifv_turret, L), .86, ring_y=.02)

        # wheeled: the renderer's axle layouts (UnitRenderer.AddVehicle)
        def wheeled(name, body, track, axles, extra=None, **wk):
            a = Asset('%s_lod%d' % (name, L))
            a.merge(body)
            wheels(a, track, axles, L, **wk)
            if extra: extra(a)
            finish(save, a, 'wheeled', L, ground_ao=.09)
        wheeled('Carrier', mil('carrier', 'Carrier', level=L), .30, 4)
        mount = mil('armored_car_mount', 'ArmoredCarMount', level=L)
        wheeled('ArmoredCar', mil('armored_car', 'ArmoredCar', level=L), .27, 2, ys=[-.31, .31], z=.12, scale=1.15,
                extra=lambda a: a.merge(mount, T(0, -.06, .447)))
        wheeled('CargoTruck', mil('cargo_truck', 'CargoTruck', 'cargo', level=L), .277, 3)
        pod = mil('himars_pod', 'RocketPod', level=L)   # R30/R39: the HIMARS-style launcher
        wheeled('RocketTruck', mil('himars_truck', 'RocketTruck', level=L), G['HIMARS_TRACK'], 3, ys=list(G['HIMARS_AXLES']), extra=lambda a: a.merge(pod, T(*G['HIMARS_HINGE'])))
        # AirDefense: its merged LODs come from build_atlas_vehicles.py (aamodel 2026-12-20, the 8x8 SPAAG; atlas-owned)
        wheeled('Scout', fn(build_support.scout, L), .239, 2)
        for name, f, cls in (('FieldGun', build_support.field_gun, 'small'), ('CivilianCar', build_support.civilian_car, 'small'),
                             ('Mortar', build_support.mortar, 'small'), ('ReconDrone', build_support.recon_drone, 'small'),
                             ('StrikeDrone', build_support.strike_drone, 'small')):
            a = Asset('%s_lod%d' % (name, L)); a.merge(fn(f, L)); finish(save, a, cls, L)

        # aircraft (the Bomber builds its own LODs in build_military.bomber)
        for name, builder in (('Warthog', 'warthog'), ('Helicopter', 'helicopter')):
            a = Asset('%s_lod%d' % (name, L)); a.merge(mil(builder, name, level=L)); finish(save, a, 'air', L)


# ---------------------------------------------------------------- static parts (bases, defences): same mesh, lower levels
STATIC_LEVELS = {1: (.40, .035, .007), 2: (.15, .09, .018)}   # level: (share of LOD0 triangles, min_long, min_thin)

# artaudit 2026-12-23: a sandbag wall is many small bags (se_meshkit Asset.sandbag islands); dropped as small parts the
# far levels of a barricade lost their walls. Bag islands are kept where the bags carry the silhouette (about a quarter of
# the surface or more, e.g. the barricade); elsewhere they go with the other small parts, as before.
BAG_KEYS = ('sandbag', 'sandbag2', 'sandbag3', 'sandbag_mud')

def simplify_static(a, min_long, min_thin, target, floor):
    """Drop small parts, but never most of the surface: a sandbag wall or a barricade is MADE of small parts, so when
    a pass would remove over 40 % of the area, retry with half the thresholds (then a quarter, then none). Then a
    collapse toward `target` that never goes below `floor` of what is left. Returns the triangles before the collapse."""
    area0 = sum(f.calc_area() for f in a.bm.faces) or 1.
    bags = sum(f.calc_area() for f in a.bm.faces if a.keys[f[a.mat]].split('~')[0] in BAG_KEYS)
    keep_keys = BAG_KEYS if bags >= .23 * area0 else ()
    print('[lod] %s bag share %.2f%s' % (a.name, bags / area0, ' (kept)' if keep_keys else ''))
    keep = a.bm.copy()
    for k in (1., .5, .25, 0.):
        a.drop_small(min_long * k, min_thin * k, keep_keys)
        if sum(f.calc_area() for f in a.bm.faces) >= .6 * area0 or k == 0.: break
        a.bm.free(); a.bm = keep.copy()
        a.mat = a.bm.faces.layers.int.get('pal'); a.bone_layer = a.bm.faces.layers.int.get('bone')
    keep.free()
    pre = a.tri_count()
    if pre: a.decimate(max(min(target, pre), int(pre * floor)))
    return pre

def export_lods(run, levels=STATIC_LEVELS, floor=.55):
    """Re-run a script's builders with se_meshkit.DETAIL = level while every Asset.export writes `<name>_lod<level>`
    instead (same origin, footprint and mounts: nothing is moved, only small parts dropped and the rest simplified).
    The target is a share of the LOD0 file's triangles; the collapse never goes below `floor` of what is left after
    dropping parts (heavier collapses tear the parts), so a level can land above its share. The caller restores any
    layout records the builders append."""
    import os, struct
    cls = K.Asset
    orig = cls.export
    for level, (share, min_long, min_thin) in levels.items():
        def ex(self, path, _level=level, _share=share, _ml=min_long, _mt=min_thin, **kw):
            base = os.path.splitext(path)[0]
            tris0 = None
            if os.path.exists(path):
                with open(path, 'rb') as fh:
                    head = fh.read(12)
                if head[:4] in (b'SEM1', b'SEM2'): tris0 = struct.unpack_from('<II', head, 4)[1] // 3
            pre = simplify_static(self, _ml, _mt, int((tris0 or 1e9) * _share), floor)
            if pre == 0:
                if os.path.exists(base + '_lod%d.bytes' % _level): os.remove(base + '_lod%d.bytes' % _level)
                return 0, 0
            kw['ao_rays'] = 8 if _level == 1 else 5
            out = base + '_lod%d.bytes' % _level
            v, t = orig(self, out, **kw)
            print('[lod] %-28s %5d -> %5d tris (LOD0 %s)' % (os.path.basename(out), pre, t, tris0))
            return v, t
        cls.export = ex
        K.DETAIL[0] = level
        try:
            run()
        finally:
            cls.export = orig
            K.DETAIL[0] = 0
