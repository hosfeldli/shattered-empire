# Shattered Empires: bridge kit (roads art, 2026-12-13).
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_bridges.py -- <models dir> [names...]
#   live:      exec in a running Blender (SE_OUT / SE_PREVIEW / SE_ONLY globals): builds preview objects side by side.
#
# Replaces the code-built bridge (a deck ribbon with flat side quads, a thin kerb strip and a box now and then) that
# CityRenderer.Streets drew over rivers. Three believable bridge types, picked by the renderer from the road class
# (CityRenderer.Bridges.cs):
#   Timber  (dirt roads)          log stringers on trestle bents, plank decking, post-and-rail fence, log-crib abutments
#   Stone   (paved roads, older)  segmental masonry arches with voussoirs and a string course, cutwater piers, parapets
#   Steel   (paved roads, newer)  plate girders under a concrete slab, cross-frames, hammerhead piers, steel railings
#   Truss   (railways)            a through Warren truss on the steel bridge's piers
# Each has a damaged look (_D: holed and chipped masonry, a buckled girder, broken planks, rails bent or gone) and a
# collapsed span lying in the river (<Style>Fallen) for the bays of a destroyed crossing.
#
# Frame: Blender x across the road, +Y along it, Z up. Sizes are map units at reference size; the renderer scales x by
# deck width / REF_W and y (along) by bay length / REF_L; heights are real (scale 1), except piers and abutments, which
# are authored one unit tall (z in [-1, 0], top at 0) and scaled to reach the river bed or the bank.
#   bays, rails:   x in [-REF_W/2, REF_W/2], y in [-REF_L/2, REF_L/2], deck top at z = 0
#   piers:         across x as bays (cutwaters reach past them), thickness along y fixed, z in [-1, 0]
#   abutments:     y in [0, ABUT_L] (+y toward the land), real heights: z in [-ABUT_H, 0] (sunk into the bank, not scaled)
#   fallen:        a heap of the span in the water, footprint as a bay, z from the waterline (0) up
import bpy, bmesh, sys, os, math, random, importlib
from mathutils import Vector, Matrix, Euler
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, PLAIN, CONCRETE, SHEET, ROCK, SOIL, WOOD

REF_W, REF_L, ABUT_L, ABUT_H = .275, .2, .09, .24
HW = REF_W * .5

PAL.update({
    'stone': ((.66, .62, .54), CONCRETE), 'stone2': ((.60, .57, .50), CONCRETE), 'stone3': ((.70, .66, .57), CONCRETE),
    'stone_d': ((.47, .45, .40), CONCRETE), 'coping': ((.72, .70, .64), CONCRETE), 'soffit': ((.42, .40, .36), CONCRETE),
    'conc': ((.62, .61, .57), CONCRETE), 'conc_d': ((.48, .47, .44), CONCRETE),
    'girder': ((.36, .40, .37), SHEET), 'girder_d': ((.28, .31, .29), SHEET), 'rust': ((.42, .28, .20), SHEET),
    'rail': ((.30, .33, .31), SHEET), 'iron': ((.22, .23, .22), SHEET),   # artaudit: master kinds (painted metal, wood)
    'timber': ((.44, .34, .24), WOOD), 'timber2': ((.38, .29, .20), WOOD), 'timber_d': ((.30, .23, .16), WOOD),
    'char': ((.12, .10, .09), PLAIN), 'rubble': ((.50, .47, .42), ROCK), 'fill': ((.42, .38, .32), SOIL),
})
STONES = ('stone', 'stone2', 'stone3')

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = globals().get('SE_OUT') or (args[0] if args else None)
ONLY = set(globals().get('SE_ONLY') or args[1:])
PREVIEW = globals().get('SE_PREVIEW', OUT is None)
LOD = [0]   # 0 full; 1 (_lod1): no blocks, stiffeners, braces or small debris; 2 (_lod2): the silhouette


def _h(*k):
    n = 2166136261
    for v in k:
        n = ((n ^ (int(v * 1000) & 0xffffffff)) * 16777619) & 0xffffffff
    n = ((n ^ (n >> 13)) * 1274126177) & 0xffffffff
    return ((n ^ (n >> 16)) & 0xffffff) / 16777216.


class BridgeAsset(Asset):
    """An Asset with masonry drift and waterline grime: a low-frequency tone drift so long walls are not flat fills,
    darker, greener staining low down (where the river wets the stone), soot where a bay is damaged."""

    def __init__(self, name, seed=1, waterline=None, soot=None):
        super().__init__(name)
        self.keys = list(PAL.keys())
        self.seed = seed; self.waterline = waterline; self.soot = soot or []

    def colour_fn(self, key, co, n, col):
        d = _h(round(co.x * 40), round(co.y * 40), round(co.z * 40), self.seed) - .5
        k = 1 + d * .10
        r, g, b = col[0] * k, col[1] * k, col[2] * k
        if self.waterline is not None:   # wet, mossy staining below the waterline mark
            w = max(0., min(1., (self.waterline - co.z) / .05))
            r, g, b = r * (1 - .35 * w), g * (1 - .25 * w), b * (1 - .38 * w)
        for (cx, cy, cz, rad) in self.soot:
            s = max(0., 1 - (Vector(co) - Vector((cx, cy, cz))).length / rad) * .75
            r, g, b = r * (1 - s), g * (1 - s), b * (1 - s)
        return (r, g, b)


def blk(a, c, s, key, rot=(0, 0, 0), bevel=.0012):
    """A box at centre c, size s, turned by rot (XYZ radians)."""
    before = set(a.bm.faces)
    m = Matrix.Translation(Vector(c)) @ Euler(rot, 'XYZ').to_matrix().to_4x4() @ Matrix.Diagonal((s[0], s[1], s[2], 1))
    bmesh.ops.create_cube(a.bm, size=1, matrix=m)
    faces = [f for f in a.bm.faces if f not in before]
    return a._finish(faces, key, bevel if LOD[0] == 0 else 0)


def rod(a, p0, p1, r, key, segs=6):
    return a.cyl(p0, Vector(p1) - Vector(p0), r, r, (Vector(p1) - Vector(p0)).length, key, segs, bevel=0)


# ------------------------------------------------------------------ stone arch
SPRING, CROWN, RING = -.098, -.036, .016


def arch_z(y, L=REF_L):
    """Intrados height of the segmental arch at y (bay from -L/2 to L/2)."""
    rise = CROWN - SPRING
    R = ((L * .5) ** 2 + rise ** 2) / (2 * rise)
    return CROWN - R + math.sqrt(max(0., R * R - y * y))


def stone_bay(name, dmg=False):
    a = BridgeAsset(name, 11 + dmg, waterline=-.075, soot=[(HW, .02, -.04, .07)] if dmg else [])
    L = REF_L; n = 14 if LOD[0] == 0 else 8
    ys = [-L / 2 + L * i / n for i in range(n + 1)]
    wall = .03
    for side in (-1, 1):
        x0, x1 = (HW - wall, HW) if side > 0 else (-HW, -HW + wall)
        pts = [(-L / 2, 0.), (L / 2, 0.)] + [(y, arch_z(y)) for y in reversed(ys)]
        a.prism(pts, 'x', x0, x1, 'stone', bevel=0)
    # the barrel (soffit) between the spandrel walls, facing down
    bm = a.bm; before = set(bm.faces)
    xi = HW - wall
    row = [(bm.verts.new((-xi, y, arch_z(y))), bm.verts.new((xi, y, arch_z(y)))) for y in ys]
    for i in range(n):
        bm.faces.new((row[i][0], row[i][1], row[i + 1][1], row[i + 1][0]))
    faces = [f for f in bm.faces if f not in before]
    for f in faces: f.normal_update()
    if faces and faces[0].normal.z > 0: bmesh.ops.reverse_faces(bm, faces=faces)
    a._tag(faces, 'soffit')
    # fill under the deck between the walls (seen through a breach and from low angles)
    blk(a, (0, 0, -.009), (REF_W - 2 * wall, L, .018), 'stone_d', bevel=0)
    # voussoirs round the arch on both faces, proud of the wall, and a keystone
    if LOD[0] < 2:
        k = 11 if LOD[0] == 0 else 7
        for side in (-1, 1):
            for i in range(k):
                if dmg and side > 0 and 3 <= i <= 5: continue   # blown out of the ring
                y0, y1 = -L / 2 + L * i / k, -L / 2 + L * (i + 1) / k
                ym = (y0 + y1) * .5; z = arch_z(ym)
                dz = (arch_z(ym + .001) - arch_z(ym - .001)) / .002
                ang = math.atan(dz)
                big = i == k // 2
                blk(a, (side * (HW + .0005), ym, z + RING * .5 * (1.25 if big else 1)), (.004, (y1 - y0) * .94, RING * (1.25 if big else 1)),
                    STONES[(i + (side > 0)) % 3] if not big else 'coping', rot=(ang, 0, 0))
    # string course at deck level, proud of both faces
    for side in (-1, 1):
        if dmg and side > 0:
            blk(a, (side * (HW + .002), -L * .3, -.005), (.005, L * .4, .007), 'coping')
            blk(a, (side * (HW + .002), L * .38, -.005), (.005, L * .24, .007), 'coping')
        else:
            blk(a, (side * (HW + .002), 0, -.005), (.005, L, .007), 'coping')
    if dmg:
        # a shell hole in one spandrel (a dark recess) and blocks knocked onto the ledge and into the water
        blk(a, (HW + .0006, .022, -.03), (.004, .05, .03), 'char', bevel=0)
        if LOD[0] < 2:
            rnd = random.Random(5)
            for i in range(7 if LOD[0] == 0 else 3):
                blk(a, (HW + .012 + rnd.random() * .02, -.02 + rnd.random() * .09, -.09 + rnd.random() * .01),
                    (.012, .016, .01), STONES[i % 3], rot=(rnd.random(), rnd.random(), rnd.random()))
    return a


def stone_rail(name, dmg=False):
    """Masonry parapets on both edges: coursed blocks under a coping."""
    a = BridgeAsset(name, 21 + dmg, soot=[(HW - .01, 0, .02, .05)] if dmg else [])
    L = REF_L; t = .02; H = .034
    rnd = random.Random(3 + dmg)
    gaps = [(-.03, .035)] if dmg else []
    gaps_l = [(.05, .08)] if dmg else []
    for side in (-1, 1):
        xc = side * (HW - t * .5)
        g = gaps if side > 0 else gaps_l
        def gone(y): return any(lo <= y <= hi for lo, hi in g)
        if LOD[0] == 0:
            rows, bl = 2, .042
            for r in range(rows):
                y = -L / 2 + (bl * .5 if r % 2 else 0)
                y = -L / 2
                off = (r % 2) * bl * .5
                cur = -L / 2 - off
                while cur < L / 2:
                    y0, y1 = max(-L / 2, cur), min(L / 2, cur + bl)
                    ym = (y0 + y1) * .5
                    if y1 - y0 > .004 and not (gone(ym) and r >= (0 if abs(ym - sum(g[0]) * .5) < .012 else 1)):
                        blk(a, (xc + (rnd.random() - .5) * .001, ym, (r + .5) * (H - .006) / rows), (t, (y1 - y0) - .0012, (H - .006) / rows - .0012),
                            STONES[int(rnd.random() * 3)], bevel=.0008)
                    cur += bl
            # coping along the top
            segs = [(-L / 2, L / 2)]
            for lo, hi in g: segs = [s for seg in segs for s in ((seg[0], min(seg[1], lo)), (max(seg[0], hi), seg[1])) if s[1] - s[0] > .002]
            for y0, y1 in segs:
                blk(a, (xc, (y0 + y1) * .5, H - .003), (t + .004, y1 - y0, .006), 'coping')
        else:
            segs = [(-L / 2, L / 2)]
            for lo, hi in g: segs = [s for seg in segs for s in ((seg[0], min(seg[1], lo)), (max(seg[0], hi), seg[1])) if s[1] - s[0] > .002]
            for y0, y1 in segs:
                blk(a, (xc, (y0 + y1) * .5, H * .5), (t, y1 - y0, H), 'stone', bevel=0)
                if LOD[0] == 1: blk(a, (xc, (y0 + y1) * .5, H - .003), (t + .004, y1 - y0, .006), 'coping', bevel=0)
        if dmg and LOD[0] < 2:
            for lo, hi in g:   # the parapet's stones tumbled onto the deck edge
                for i in range(4 if LOD[0] == 0 else 2):
                    blk(a, (side * (HW - .03 - rnd.random() * .02), (lo + hi) * .5 + (rnd.random() - .5) * .04, .004),
                        (.016, .012, .008), STONES[i % 3], rot=(0, 0, rnd.random() * 2))
    return a


def stone_pier(name):
    """A masonry pier with pointed cutwaters up- and downstream, one unit tall (z in [-1, 0])."""
    a = BridgeAsset(name, 31, waterline=-.55)
    t = .025; c = HW + .055
    plan = [(-HW - .004, -t), (HW + .004, -t), (c, 0), (HW + .004, t), (-HW - .004, t), (-c, 0)]
    a.prism(plan, 'z', -1.05, -.12, 'stone2', bevel=0)
    # the cutwaters' sloped caps (starlings) and a cap course under the arches
    plan2 = [(x * 1.0, y * 1.18) for (x, y) in plan]
    a.prism(plan2, 'z', -.62, -.56, 'coping', bevel=0)
    a.prism([(-HW + .01, -t * .98), (HW - .01, -t * .98), (HW - .01, t * .98), (-HW + .01, t * .98)], 'z', -.12, 0, 'stone', bevel=0)
    if LOD[0] == 0:
        for zc in (-.25, -.40, -.75, -.9):
            a.prism([(x * 1.004, y * 1.004) for (x, y) in plan], 'z', zc - .006, zc, 'stone_d', bevel=0)
    return a


def stone_abut(name):
    """A masonry abutment: a face wall under the bridge end and wing walls splayed back into the bank (+y)."""
    a = BridgeAsset(name, 41, waterline=-.12)
    w = .03
    a.prism([(-HW - .006, 0), (HW + .006, 0), (HW + .006, ABUT_L), (-HW - .006, ABUT_L)], 'z', -ABUT_H, -.022, 'stone2', bevel=0)
    for side in (-1, 1):
        x0 = side * (HW + .006)
        pts = [(x0, 0), (x0 + side * w, 0), (x0 + side * (w + .05), ABUT_L), (x0 + side * .05, ABUT_L)]
        if side < 0: pts = list(reversed(pts))
        a.prism(pts, 'z', -ABUT_H, -.012, 'stone', bevel=0)
        # coping along the wing top
        cp = [(x0 - side * .002, -.004), (x0 + side * (w + .004), -.004), (x0 + side * (w + .054), ABUT_L), (x0 + side * .048, ABUT_L)]
        if side < 0: cp = list(reversed(cp))
        a.prism(cp, 'z', -.02, -.006, 'coping', bevel=0)
    a.prism([(-HW - .01, -.006), (HW + .01, -.006), (HW + .01, .004), (-HW - .01, .004)], 'z', -.022, -.008, 'coping', bevel=0)
    return a


def stone_fallen(name):
    """A fallen arch: a heap of masonry in the river, a broken ring section leaning out of it."""
    a = BridgeAsset(name, 51, waterline=.0)
    rnd = random.Random(9)
    N = 40 if LOD[0] == 0 else 16 if LOD[0] == 1 else 7
    for i in range(N):
        u, v = rnd.random() - .5, rnd.random() - .5
        r = math.hypot(u * 1.4, v * 2)
        h = max(.0, .045 * (1 - r * 1.3))
        s = .018 + rnd.random() * .02
        blk(a, (u * REF_W * 1.1, v * REF_L, h * rnd.random()), (s, s * (.7 + rnd.random() * .6), s * .7), STONES[i % 3] if i % 5 else 'stone_d',
            rot=(rnd.random() * 1.5, rnd.random() * 1.5, rnd.random() * 3))
    # a section of the arch ring, still bonded, lying across the heap
    k = 5
    for i in range(k):
        ang = -.5 + i * .25
        blk(a, (-.02 + i * .018, .01, .03 + math.sin(i * .7) * .012), (.016, .09, .014), STONES[i % 3], rot=(0, ang * .6 + .3, .25))
    blk(a, (0, 0, -.01), (REF_W * .9, REF_L * .8, .02), 'rubble', bevel=0)
    return a


# ------------------------------------------------------------------ steel girder
GD = .052   # girder bottom below the deck top


def steel_bay(name, dmg=False):
    a = BridgeAsset(name, 61 + dmg, soot=[(.05, .03, -.03, .07)] if dmg else [])
    L = REF_L
    # concrete deck slab with a fascia
    blk(a, (0, 0, -.007), (REF_W - .004, L, .014), 'conc_d', bevel=0)
    blk(a, (-HW + .003, 0, -.012), (.008, L, .012), 'conc_d', bevel=0)
    blk(a, (HW - .003, 0, -.012), (.008, L, .012), 'conc_d', bevel=0)
    xs = (-.085, 0, .085)
    for gi, x in enumerate(xs):
        sag = dmg and gi == 2
        segs = [(-L / 2, L / 2, 0.)] if not sag else [(-L / 2, 0., -.12), (0., L / 2, .12)]
        for (y0, y1, rx) in segs:
            yc = (y0 + y1) * .5
            dz = -.012 if sag else 0.
            web_h = GD - .014 - .006
            blk(a, (x, yc, -.014 - web_h * .5 + dz), (.003, y1 - y0, web_h), 'girder', rot=(rx, 0, 0), bevel=0)
            blk(a, (x, yc, -.0155 + dz * .4), (.016, y1 - y0, .003), 'girder', rot=(rx, 0, 0), bevel=0)
            blk(a, (x, yc, -GD + .0015 + dz), (.018, y1 - y0, .003), 'girder_d', rot=(rx, 0, 0), bevel=0)
        if LOD[0] == 0:
            for k in range(9):   # web stiffeners
                y = -L / 2 + .01 + k * (L - .02) / 8
                for s in (-1, 1):
                    blk(a, (x + s * .004, y, -.014 - (GD - .014) * .5 + (-.012 if sag and abs(y) < .06 else 0)), (.005, .0016, GD - .02), 'girder', bevel=0)
    # cross-frames between the girders and end diaphragms
    if LOD[0] < 2:
        for y in ((-L / 2 + .006, L / 2 - .006) if LOD[0] else (-L / 2 + .006, -L / 6, L / 6, L / 2 - .006)):
            for x0, x1 in ((xs[0], xs[1]), (xs[1], xs[2])):
                if abs(y) > L * .45:
                    blk(a, ((x0 + x1) * .5, y, -.03), (x1 - x0, .003, .028), 'girder_d', bevel=0)
                else:
                    rod(a, (x0, y, -.017), (x1, y, -GD + .004), .0016, 'girder_d', 4)
                    rod(a, (x0, y, -GD + .004), (x1, y, -.017), .0016, 'girder_d', 4)
    # rust runs on the girders and a scorched, holed slab edge when damaged
    if LOD[0] == 0:
        rnd = random.Random(4 + dmg)
        for i in range(6):
            x = xs[i % 3] + .0017 * (1 if i % 2 else -1)
            blk(a, (x, -L / 2 + rnd.random() * L, -.03), (.0006, .004, .03), 'rust', bevel=0)
    if dmg:
        blk(a, (HW - .002, .03, -.009), (.006, .03, .012), 'char', bevel=0)
        blk(a, (.085, .0, -.06), (.03, .03, .02), 'rust', rot=(.4, .2, 0), bevel=0)
    return a


def steel_rail(name, dmg=False):
    """A steel railing on a low concrete kerb on each edge: posts and two rails."""
    a = BridgeAsset(name, 71 + dmg)
    L = REF_L
    rnd = random.Random(7 + dmg)
    for side in (-1, 1):
        xk = side * (HW - .008)
        blk(a, (xk, 0, .004), (.014, L, .008), 'conc', bevel=.001)
        bent = dmg and side > 0
        n = 8
        for k in range(n):
            y = -L / 2 + (k + .5) * L / n
            if bent and -.02 < y < .05:
                if k % 2 == 0: blk(a, (xk + side * .006, y, .009), (.003, .003, .03), 'rail', rot=(0, side * 1.1, 0), bevel=0)   # knocked flat
                continue
            if LOD[0] < 2 or k % 2 == 0:
                blk(a, (xk, y, .023), (.003, .003, .03), 'rail', bevel=0)
        for zr in ((.022, .036) if LOD[0] < 2 else (.036,)):
            if bent:
                blk(a, (xk, -L * .3, zr), (.003, L * .4, .003), 'rail', bevel=0)
                blk(a, (xk + side * .008, .07, zr - .012), (.003, L * .3, .003), 'rail', rot=(.35, 0, .3), bevel=0)
            else:
                blk(a, (xk, 0, zr), (.003, L, .003), 'rail', bevel=0)
    return a


def steel_pier(name):
    """Two round concrete columns on a footing, one unit tall (the cap beam is BridgeSteel_Cap, real size, on top)."""
    a = BridgeAsset(name, 81, waterline=-.6)
    for x in (-.07, .07):
        a.cyl((x, 0, -1.05), 'z', .02, .018, 1.05, 'conc_d' if LOD[0] else 'conc', segs=12 if LOD[0] == 0 else 6, bevel=0)
    blk(a, (0, 0, -1.0), (.22, .05, .08), 'conc_d', bevel=0)
    return a


def steel_cap(name):
    """The hammerhead cap beam under the girders, real size (top at 0): bearings, a tapered soffit."""
    a = BridgeAsset(name, 83)
    a.prism([(-HW + .01, -.016), (HW - .01, -.016), (HW - .01, .016), (-HW + .01, .016)], 'z', -.024, 0, 'conc', bevel=0)
    a.prism([(-.1, -.016), (.1, -.016), (.1, .016), (-.1, .016)], 'z', -.042, -.024, 'conc_d', bevel=0)
    if LOD[0] == 0:   # bearings under each girder
        for x in (-.085, 0, .085):
            blk(a, (x, 0, .002), (.02, .02, .004), 'iron', bevel=0)
    return a


def conc_abut(name):
    """A concrete abutment: a bearing seat under the bridge end, a back wall and wing walls into the bank."""
    a = BridgeAsset(name, 91, waterline=-.12)
    a.prism([(-HW - .008, 0), (HW + .008, 0), (HW + .008, ABUT_L), (-HW - .008, ABUT_L)], 'z', -ABUT_H, -.052, 'conc', bevel=0)
    a.prism([(-HW - .008, .012), (HW + .008, .012), (HW + .008, ABUT_L), (-HW - .008, ABUT_L)], 'z', -.052, -.012, 'conc_d', bevel=0)
    for side in (-1, 1):
        x0 = side * (HW + .008)
        pts = [(x0, 0), (x0 + side * .018, 0), (x0 + side * .03, ABUT_L), (x0 + side * .012, ABUT_L)]
        if side < 0: pts = list(reversed(pts))
        a.prism(pts, 'z', -ABUT_H, -.008, 'conc', bevel=0)
    if LOD[0] == 0:
        for k in range(3):   # drain stains down the face
            blk(a, (-.08 + k * .08, -.0006, -.11), (.012, .001, .12), 'conc_d', bevel=0)
    return a


def steel_fallen(name):
    """A dropped girder span: girders and broken slab angled down into the river, railings twisted."""
    a = BridgeAsset(name, 101, waterline=.0)
    rnd = random.Random(12)
    for gi, x in enumerate((-.085, 0, .085)):
        rx = .28 + gi * .05; rz = (gi - 1) * .12
        blk(a, (x, -.01, .006), (.004, REF_L * .95, .036), 'girder_d', rot=(rx, 0, rz), bevel=0)
        blk(a, (x, -.01, .024), (.018, REF_L * .95, .003), 'rust', rot=(rx, 0, rz), bevel=0)
    for i in range(4 if LOD[0] < 2 else 2):
        blk(a, (-.09 + i * .06, .02 + rnd.random() * .04, .03 + rnd.random() * .01), (.06, .07, .012), 'conc' if i % 2 else 'conc_d',
            rot=(.3 + rnd.random() * .3, rnd.random() * .4 - .2, rnd.random() * .6))
    if LOD[0] < 2:
        for i in range(3):
            blk(a, (.12, -.06 + i * .05, .03), (.003, .08, .003), 'rail', rot=(rnd.random(), .5, rnd.random()), bevel=0)
    blk(a, (0, 0, -.01), (REF_W * .8, REF_L * .7, .02), 'rubble', bevel=0)
    return a


# ------------------------------------------------------------------ timber
def timber_bay(name, dmg=False):
    a = BridgeAsset(name, 111 + dmg, soot=[(.05, .02, -.01, .06)] if dmg else [])
    L = REF_L
    rnd = random.Random(21 + dmg)
    # deck planks laid across, ends ragged past the stringers
    n = 16 if LOD[0] == 0 else 1
    for i in range(n):
        y0 = -L / 2 + L * i / n; y1 = -L / 2 + L * (i + 1) / n
        if dmg and i in (6, 7, 11) and LOD[0] == 0: continue   # planks broken through
        w = REF_W + (rnd.random() - .5) * .012 if n > 1 else REF_W
        blk(a, ((rnd.random() - .5) * .006, (y0 + y1) * .5, -.003), (w, (y1 - y0) * .92 if n > 1 else L, .006),
            ('timber', 'timber2', 'timber_d')[int(rnd.random() * 3)] if n > 1 else 'timber', bevel=0)
    # stringers (logs) along under the deck, cross-ties at the bay ends
    for x in (-.1, -.035, .035, .1):
        broken = dmg and x > .09
        if broken:
            rod(a, (x, -L / 2, -.013), (x, -.01, -.016), .0065, 'timber_d', 8 if LOD[0] == 0 else 5)
            rod(a, (x, .01, -.04), (x, L / 2, -.013), .0065, 'timber_d', 8 if LOD[0] == 0 else 5)
        else:
            rod(a, (x, -L / 2, -.013), (x, L / 2, -.013), .0065, 'timber2', 8 if LOD[0] == 0 else 5)
    for y in (-L / 2 + .006, L / 2 - .006):
        blk(a, (0, y, -.024), (REF_W * .92, .01, .01), 'timber_d', bevel=0)
    # kerb logs along each edge of the deck
    for side in (-1, 1):
        rod(a, (side * (HW - .006), -L / 2, .004), (side * (HW - .006), L / 2, .004), .005, 'timber_d', 6 if LOD[0] == 0 else 4)
    if dmg:
        blk(a, (.04, .015, -.006), (.06, .025, .002), 'char', bevel=0)
    return a


def timber_rail(name, dmg=False):
    """Post-and-rail fence on each edge with diagonal braces."""
    a = BridgeAsset(name, 121 + dmg)
    L = REF_L
    rnd = random.Random(31 + dmg)
    for side in (-1, 1):
        x = side * (HW - .006)
        broken = dmg and side > 0
        n = 5
        for k in range(n):
            y = -L / 2 + (k + .5) * L / n
            lean = (rnd.random() - .5) * (.5 if broken and k in (2, 3) else .06)
            if broken and k == 2: continue
            blk(a, (x, y, .02), (.006, .006, .036), 'timber2', rot=(lean, lean * .5, 0))
        for zr in (.034, .02):
            if broken:
                blk(a, (x, -L * .32, zr), (.005, L * .36, .005), 'timber')
                blk(a, (x + side * .01, .05, zr - .014), (.005, L * .3, .005), 'timber_d', rot=(.4, 0, .5))
            elif LOD[0] < 2 or zr > .03:
                blk(a, (x, 0, zr), (.005, L, .005), 'timber')
        if LOD[0] == 0 and not broken:
            for k in range(n - 1):
                y0 = -L / 2 + (k + .5) * L / n
                rod(a, (x, y0, .008), (x, y0 + L / n, .03), .0018, 'timber_d', 4)
    return a


def timber_pier(name):
    """A trestle bent: four battered posts under a cap beam, X-braced, one unit tall."""
    a = BridgeAsset(name, 131, waterline=-.55)
    blk(a, (0, 0, -.028), (REF_W * 1.02, .014, .022), 'timber_d', bevel=0)   # cap (a scaled band at the top)
    for x in (-.11, -.04, .04, .11):
        bat = x * .12
        rod(a, (x + bat, 0, -1.05), (x, 0, -.03), .0075, 'timber2', 8 if LOD[0] == 0 else 5)
    if LOD[0] < 2:
        for z0, z1 in ((-.75, -.25),):
            rod(a, (-.11, .002, z0), (.11, .002, z1), .0028, 'timber_d', 4)
            rod(a, (-.11, -.002, z1), (.11, -.002, z0), .0028, 'timber_d', 4)
        blk(a, (0, 0, -.55), (REF_W * .95, .006, .01), 'timber_d', bevel=0)
    return a


def timber_abut(name):
    """A log crib: horizontal logs stacked into a box against the bank, filled with stone."""
    a = BridgeAsset(name, 141, waterline=-.12)
    layers = 12 if LOD[0] == 0 else 6
    for i in range(layers):
        z = -ABUT_H + (i + .5) * (ABUT_H - .012) / layers
        if i % 2 == 0:
            for y in (.006, ABUT_L - .006):
                rod(a, (-HW - .01, y, z), (HW + .01, y, z), ABUT_H * .5 / layers, 'timber2' if i % 4 else 'timber_d', 6)
        else:
            for x in (-HW, HW):
                rod(a, (x, -.004, z), (x, ABUT_L + .004, z), ABUT_H * .5 / layers, 'timber' if i % 4 == 1 else 'timber2', 6)
    a.prism([(-HW + .01, .012), (HW - .01, .012), (HW - .01, ABUT_L - .01), (-HW + .01, ABUT_L - .01)], 'z', -ABUT_H, -.014, 'fill', bevel=0)
    return a


def timber_fallen(name):
    """A collapsed timber span: stringers and planks tumbled into the river, a trestle on its side."""
    a = BridgeAsset(name, 151, waterline=.0)
    rnd = random.Random(17)
    for i in range(4):
        x = -.1 + i * .065
        rod(a, (x - .02, -.09, .0), (x + .02 * (rnd.random() - .5) * 3, .09, .03 + rnd.random() * .02), .0065, 'timber_d', 6)
    for i in range(14 if LOD[0] == 0 else 6 if LOD[0] == 1 else 3):
        blk(a, ((rnd.random() - .5) * .26, (rnd.random() - .5) * .18, .03 + rnd.random() * .02), (.14 + rnd.random() * .1, .012, .005),
            ('timber', 'timber2', 'char')[i % 3], rot=(rnd.random() * .6, rnd.random() * .5, rnd.random() * 3))
    return a


# ------------------------------------------------------------------ railway truss
TH = .085


def truss_bay(name, dmg=False):
    """A through Warren truss: bottom chords at the deck edges, top chords above, diagonals, verticals, top bracing,
    cross girders under a ballast deck."""
    a = BridgeAsset(name, 161 + dmg, soot=[(HW, .0, .04, .06)] if dmg else [])
    L = REF_L; x = HW - .006
    blk(a, (0, 0, -.008), (REF_W - .01, L, .016), 'conc_d', bevel=0)
    for k in range(5 if LOD[0] < 2 else 2):
        y = -L / 2 + (k + .5) * L / (5 if LOD[0] < 2 else 2)
        blk(a, (0, y, -.024), (REF_W - .006, .008, .014), 'girder_d', bevel=0)
    for side in (-1, 1):
        xs = side * x
        blk(a, (xs, 0, .0), (.01, L, .012), 'girder', bevel=0)                      # bottom chord
        bent = dmg and side > 0
        if bent:
            blk(a, (xs, -L * .28, TH), (.012, L * .44, .01), 'girder', bevel=0)
            blk(a, (xs, L * .26, TH - .012), (.012, L * .46, .01), 'girder_d', rot=(-.14, 0, 0), bevel=0)
        else:
            blk(a, (xs, 0, TH), (.012, L, .01), 'girder', bevel=0)                   # top chord
        pts = [(-L / 2, 0.), (-L / 4, TH), (0., 0.), (L / 4, TH), (L / 2, 0.)]
        for i, (p, q) in enumerate(zip(pts, pts[1:])):
            if bent and i == 2: continue
            r = .0038 if LOD[0] < 2 else .005
            rod(a, (xs, p[0], p[1]), (xs, q[0], q[1]), r, 'girder', 4)
        if LOD[0] < 2:
            for y in (-L / 4, L / 4):
                rod(a, (xs, y, 0), (xs, y, TH), .0028, 'girder_d', 4)
            # rivet-plate gussets at the panel points
            if LOD[0] == 0:
                for (py, pz) in pts:
                    blk(a, (xs + side * .002, py, pz), (.002, .02, .016), 'girder_d', bevel=0)
    if LOD[0] < 2:   # top lateral bracing and struts
        for y in (-L / 4, L / 4):
            blk(a, (0, y, TH), (REF_W - .012, .006, .006), 'girder_d', bevel=0)
        if not dmg:
            rod(a, (-x, -L / 4, TH), (x, L / 4, TH), .0022, 'girder_d', 4)
        rod(a, (x, -L / 4, TH), (-x, L / 4, TH), .0022, 'girder_d', 4)
    return a


KIT = [
    ('BridgeStone_Bay', lambda: stone_bay('BridgeStone_Bay')), ('BridgeStone_Bay_D', lambda: stone_bay('BridgeStone_Bay_D', True)),
    ('BridgeStone_Rail', lambda: stone_rail('BridgeStone_Rail')), ('BridgeStone_Rail_D', lambda: stone_rail('BridgeStone_Rail_D', True)),
    ('BridgeStone_Pier', lambda: stone_pier('BridgeStone_Pier')), ('BridgeStone_Abut', lambda: stone_abut('BridgeStone_Abut')),
    ('BridgeStone_Fallen', lambda: stone_fallen('BridgeStone_Fallen')),
    ('BridgeSteel_Bay', lambda: steel_bay('BridgeSteel_Bay')), ('BridgeSteel_Bay_D', lambda: steel_bay('BridgeSteel_Bay_D', True)),
    ('BridgeSteel_Rail', lambda: steel_rail('BridgeSteel_Rail')), ('BridgeSteel_Rail_D', lambda: steel_rail('BridgeSteel_Rail_D', True)),
    ('BridgeSteel_Pier', lambda: steel_pier('BridgeSteel_Pier')), ('BridgeSteel_Cap', lambda: steel_cap('BridgeSteel_Cap')), ('BridgeConc_Abut', lambda: conc_abut('BridgeConc_Abut')),
    ('BridgeSteel_Fallen', lambda: steel_fallen('BridgeSteel_Fallen')),
    ('BridgeTimber_Bay', lambda: timber_bay('BridgeTimber_Bay')), ('BridgeTimber_Bay_D', lambda: timber_bay('BridgeTimber_Bay_D', True)),
    ('BridgeTimber_Rail', lambda: timber_rail('BridgeTimber_Rail')), ('BridgeTimber_Rail_D', lambda: timber_rail('BridgeTimber_Rail_D', True)),
    ('BridgeTimber_Pier', lambda: timber_pier('BridgeTimber_Pier')), ('BridgeTimber_Abut', lambda: timber_abut('BridgeTimber_Abut')),
    ('BridgeTimber_Fallen', lambda: timber_fallen('BridgeTimber_Fallen')),
    ('BridgeTruss_Bay', lambda: truss_bay('BridgeTruss_Bay')), ('BridgeTruss_Bay_D', lambda: truss_bay('BridgeTruss_Bay_D', True)),
]
LOD_SHARE = {1: .40, 2: .14}

if __name__ == '__main__' or PREVIEW or globals().get('SE_OUT'):
    out = OUT or os.path.join(os.environ.get('TEMP', '.'), 'se_bridge_preview')
    os.makedirs(out, exist_ok=True)
    col = None
    if PREVIEW:
        col = bpy.data.collections.get('SE_Bridges') or bpy.data.collections.new('SE_Bridges')
        if col.name not in bpy.context.scene.collection.children: bpy.context.scene.collection.children.link(col)
        for ob in list(col.objects): bpy.data.objects.remove(ob)
    full = {}
    levels = globals().get('SE_LEVELS') or (0, 1, 2)
    for lvl in levels:
        LOD[0] = lvl
        se_meshkit.DETAIL[0] = lvl
        for k, (name, maker) in enumerate(KIT):
            if ONLY and name not in ONLY: continue
            a = maker()
            fname = name + ('' if lvl == 0 else '_lod%d' % lvl)
            if lvl > 0 and name in full: a.decimate(int(full[name] * LOD_SHARE[lvl]))
            v, t = a.export(os.path.join(out, fname + '.bytes'), ao_radius=.035, ao_rays=20, ao_strength=.6)
            if lvl == 0: full[name] = t
            print('[bridge] %s  %d verts  %d tris' % (fname, v, t))
            if col is not None:
                ob = a.preview_object(col); ob.name = fname
                ob.location = ((k % 7) * .45 + lvl * 3.4, -(k // 7) * .5, 0)
    LOD[0] = 0; se_meshkit.DETAIL[0] = 0
