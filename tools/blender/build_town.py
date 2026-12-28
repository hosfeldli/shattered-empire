# Shattered Empires — rubble mounds and the street lamp (environment art, 2026-12-12; trimmed 2026-12-23).
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_town.py -- <models dir> [names...]
#   live:      exec in a running Blender (SE_OUT / SE_PREVIEW globals): builds preview objects side by side.
#
# Rubble mounds of brick, tile, plaster and timber or concrete slabs (CityRenderer Part.RubbleA / CollapseB / RubbleC), the
# heaps the destroyed-base look leaves where a building stood, and a cast-iron street lamp.
# allruins (2026-12-23, user: "Replace all ruins with the destroyed base visual and remove the old ruins"): the town ruin
# kit this file also built (ruined houses RuinHouse_A-E, the hall RuinHall_A, the mid-rise frames RuinFrame_A/B, the
# yard TownYard_A, and every _M mirror) is gone with its builders; every ruin draws as a destroyed base.
#
# Frame: Blender x right, +Y front, Z up. Every model fills the unit box the renderer scales (x, y in [-.5, .5],
# z in [0, 1]): it is AUTHORED at real proportions with height H (W = D = 1) and normalized by 1/H at export, so a
# recipe passing (w, w * H, d) draws it undistorted. NATURAL[name] lists H (the ratio the recipes should pass).
#
# Colour: palette x baked AO (se_meshkit) plus grime (darker toward the ground and in a soot band at break lines) and
# a low-frequency per-vertex hue/value drift, so large walls are not flat fills. Surface ids select the shader's
# brick / concrete / roof-tile / sheet maps.
import bpy, bmesh, sys, os, math, random, importlib, struct
from mathutils import Vector, Matrix, Euler
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, PLAIN, CONCRETE, BRICK, SHEET, ROOFTILE, ASPHALT, SOIL, ROCK, GLASS
from mathutils.bvhtree import BVHTree

PAL.update({
    # ruins pass 3 (2026-12-23, user: "flat toy tones, one saturated brick red, one plain beige"): a muted, weathered,
    # desaturated palette (Company of Heroes town ruins): smoky brick, grey-buff render, dark interiors
    'brk_red': ((.50, .37, .31), BRICK), 'brk_dark': ((.40, .31, .27), BRICK), 'brk_yel': ((.60, .54, .44), BRICK),
    'brk_core': ((.55, .48, .42), BRICK),   # broken wall cores and reveals: the wall's thickness reads lighter (dusty mortar)
    'plaster': ((.66, .63, .56), CONCRETE), 'plaster2': ((.58, .57, .52), CONCRETE), 'plaster_in': ((.42, .39, .35), CONCRETE),
    'stone': ((.60, .58, .53), CONCRETE), 'stone_d': ((.46, .45, .42), CONCRETE),
    'tile': ((.40, .29, .25), ROOFTILE), 'tile_d': ((.31, .23, .20), ROOFTILE), 'slate': ((.31, .32, .34), ROOFTILE), 'slate_d': ((.24, .25, .27), ROOFTILE),
    'timber': ((.38, .30, .22), PLAIN), 'timber_c': ((.20, .17, .14), PLAIN), 'char': ((.13, .12, .11), PLAIN),
    'frame_w': ((.58, .56, .51), PLAIN), 'frame_g': ((.27, .33, .29), PLAIN), 'frame_b': ((.26, .30, .35), PLAIN),
    'dark': ((.08, .08, .08), PLAIN), 'glass_d': ((.14, .17, .19), GLASS),
    'conc': ((.66, .65, .61), CONCRETE), 'conc_d': ((.50, .50, .47), CONCRETE), 'rebar': ((.40, .30, .24), PLAIN),
    'rub_brick': ((.50, .35, .29), ROCK), 'rub_jag': ((.52, .49, .44), CONCRETE), 'rub_jag_brick': ((.47, .37, .32), CONCRETE), 'rub_yel': ((.58, .51, .41), ROCK), 'rub_a': ((.56, .53, .48), ROCK), 'rub_b': ((.50, .45, .39), ROCK), 'dust': ((.47, .42, .36), SOIL),
    'metal_r': ((.50, .34, .25), SHEET), 'sheet_g': ((.50, .55, .52), SHEET),
})

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = globals().get('SE_OUT') or (args[0] if args else None)
ONLY = set(globals().get('SE_ONLY') or args[1:])
PREVIEW = globals().get('SE_PREVIEW', OUT is None)
NATURAL = {}
LOD = [0]   # 0 full; 1 (_lod1): no frames, trim or small chunks, fewer rafters; 2 (_lod2): walls, roof, mound


# ------------------------------------------------------------------ export with grime
class TownAsset(Asset):
    """An Asset authored at real proportions (height H), exported normalized to the unit box, with grime."""

    def __init__(self, name, H, seed=1):
        super().__init__(name)
        self.H = H; self.seed = seed
        self.breaks = []   # (x0, x1, y0, y1, ztop) soot bands: faces near a break line darken
        self.scorch = []   # ruins overhaul: (centre, radius, strength) fire scorch: plumes above openings, burnt ground
        self.weather = True   # ruins pass 2: split big faces so streaks, stains and dirt resolve (off for props)

    def export(self, path, ao_radius=.14, ao_rays=24, ao_strength=.80, split_angle=40):
        bm = self.bm
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        # ruins pass 2 (2026-12-22, coordinator: "flat, untextured grey boxes"): colour is per vertex, so a facade of a few
        # big triangles could not carry stains, streaks or a dirt band. Long edges are split (LOD0 every ~7 cm of the
        # authored metre, LOD1 ~18 cm, LOD2 not at all) so the weathering below resolves on large walls and slabs.
        split = {0: .11, 1: .24}.get(LOD[0]) if self.weather else None
        organic_keys = {k for k, (c, su) in PAL.items() if su in (ROCK, SOIL)}
        def big(f): return f.calc_area() > .0025 and self.keys[f[self.mat]] not in organic_keys
        for _ in range(3 if split else 0):
            long_ = [e for e in bm.edges if e.calc_length() > split and e.link_faces and all(big(f) for f in e.link_faces)]
            if not long_: break
            bmesh.ops.subdivide_edges(bm, edges=long_, cuts=1, use_grid_fill=False)
            bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
        bm.verts.ensure_lookup_table(); bm.faces.ensure_lookup_table(); bm.normal_update()
        bvh = BVHTree.FromBMesh(bm)
        rnd = random.Random(7); dirs = []
        for k in range(ao_rays):
            u1, u2 = (k + rnd.random()) / ao_rays, rnd.random()
            r, phi = math.sqrt(u1), 2 * math.pi * u2
            dirs.append(Vector((r * math.cos(phi), r * math.sin(phi), math.sqrt(max(0., 1 - u1)))))
        cos_split = math.cos(math.radians(split_angle))
        ao_min = .004; cache = {}
        verts, index, lookup = [], [], {}

        def corner_normal(v, f):
            n = Vector()
            # ruins pass 3 (coordinator: "hard-faceted blobs with visible triangles"): rubble mounds and chunks shade
            # smooth (every adjoining organic face averages), so a pile reads as a soft slope, not a faceted boulder
            soft = self.keys[f[self.mat]] in organic_keys
            for g in v.link_faces:
                if soft and self.keys[g[self.mat]] in organic_keys: n += g.normal * max(g.calc_area(), 1e-9)
                elif not soft and g.normal.dot(f.normal) >= cos_split: n += g.normal * max(g.calc_area(), 1e-9)
            return n.normalized() if n.length > 0 else f.normal

        def occl(p, n):
            key = (round(p.x, 4), round(p.y, 4), round(p.z, 4), round(n.x, 2), round(n.y, 2), round(n.z, 2))
            if key in cache: return cache[key]
            o0 = p + n * .002
            basis = Vector((0, 0, 1)).rotation_difference(n)
            hit = 0.
            for d in dirs:
                loc, _, _, dist = bvh.ray_cast(o0, basis @ d, ao_radius)
                if loc is not None and dist > ao_min: hit += 1 - (dist - ao_min) / (ao_radius - ao_min)
            o = hit / len(dirs)
            if n.z > .5: o = min(o, .35 + (1 - n.z) * .5)
            # ground contact: the lowest band of every wall darkens (dirt splash and shadow under rubble)
            o = max(o, max(0., 1 - p.z / .05) * .45 * (1 - max(0., n.z)))
            cache[key] = o
            return o

        for f in bm.faces:
            key = self.keys[f[self.mat]]
            col, surf = PAL[key]
            organic = surf in (ROCK, SOIL)
            for v in f.verts:
                n = corner_normal(v, f)
                p = v.co
                shade = 1 - occl(p, n) * ao_strength
                # grime: darker and browner toward the ground over the first ~.12
                g = max(0., 1 - p.z / .12) * .16
                # soot above break lines (fire-blackened tops of broken walls)
                s = 0.
                for (x0, x1, y0, y1, zt) in self.breaks:
                    if x0 - .02 <= p.x <= x1 + .02 and y0 - .02 <= p.y <= y1 + .02:
                        s = max(s, max(0., 1 - abs(zt(p) - p.z) / .1) * .5)   # pass 2: darker, wider (a broken skyline in value)
                for (sc, sr, sk) in self.scorch:
                    d = Vector(p) - Vector(sc)
                    d.z *= .6   # plumes are taller than wide
                    s = max(s, max(0., 1 - d.length / sr) ** 1.4 * sk)
                # low-frequency drift (stains, patched masonry) and fine per-vertex jitter
                dn = _noise(p, 5.5, self.seed) - .5
                jn = _noise(p, 31, self.seed + 9) - .5
                base = col
                wallish = not organic and abs(n.z) < .6
                if wallish and LOD[0] < 2:
                    # ruins pass 2: rain streaks (noise stretched down the wall: dark vertical runs under sills, ledges and
                    # broken tops) and blotchy damp stains, strongest on render and concrete
                    st = _noise((p.x * 26, p.y * 26, p.z * 2.2), 1, self.seed + 21)
                    s = max(s, max(0., st - .45) * (.8 if surf == CONCRETE else .45))
                    # exposed brick or bare core at broken edges: render that fell off near a break line shows brick,
                    # concrete shows its darker aggregate; patchy along the edge
                    if key in ('plaster', 'plaster2', 'conc'):
                        near = 0.
                        for (x0, x1, y0, y1, zt) in self.breaks:
                            if x0 - .02 <= p.x <= x1 + .02 and y0 - .02 <= p.y <= y1 + .02:
                                near = max(near, max(0., 1 - (zt(p) - p.z) / .11)) if zt(p) >= p.z - .01 else near
                        if near > 0 and _noise(p, 14, self.seed + 33) > .42:
                            exp = PAL['brk_red'][0] if key != 'conc' else (.43, .42, .39)
                            m = min(1., near * 1.3)
                            base = tuple(base[i] + (exp[i] - base[i]) * m for i in range(3))
                if not organic and n.z > .5 and LOD[0] < 2:
                    # ruins pass 2: upward faces (slabs, sills, roofs seen from the RTS camera) are blotched with soot,
                    # puddle stains and settled dust rather than one clean value
                    bl = _noise((p.x * 9, p.y * 9, p.z * 9), 1, self.seed + 41)
                    s = max(s, max(0., bl - .45) * .7)
                    du = max(0., _noise((p.x * 4, p.y * 4, 0), 1, self.seed + 43) - .5) * 1.2
                    base = tuple(base[i] + (PAL['dust'][0][i] - base[i]) * du for i in range(3))
                # the ground-contact band: splashed dirt and dust, browner and darker toward the foot of every wall
                dirt = max(0., 1 - p.z / .1) ** 1.3 * (.7 if not organic else .2)
                dust = PAL['dust'][0]
                base = tuple(base[i] + (dust[i] * .8 - base[i]) * dirt for i in range(3))
                k = shade * (1 - g - s) * (1 + dn * (.3 if not organic else .12) + jn * .06)
                warm = 1 + dn * .05
                c = (base[0] * k * warm, base[1] * k, base[2] * k / warm)
                c = tuple(max(0, min(255, int(round(ch * 255)))) for ch in c)
                vk = (v.index, round(n.x, 3), round(n.y, 3), round(n.z, 3), c, surf)
                i = lookup.get(vk)
                if i is None:
                    i = len(verts); lookup[vk] = i
                    verts.append((v.co.copy(), n.copy(), c, surf))
                index.append(i)
        self.baked = verts, index
        self.write(path)
        bm.free()
        return len(verts), len(index) // 3

    def write(self, path, mirror=False):
        """Write the baked mesh as SEM1. mirror: reflected across x (env-art round 2: mirrored variants, so a street
        never shows one house twice the same way round); positions and normals flip x and every triangle's winding
        reverses so the faces stay front-facing under back-face culling."""
        verts, index = self.baked
        H = self.H
        sx = -1. if mirror else 1.
        if mirror:
            index = [index[i + j] for i in range(0, len(index), 3) for j in (0, 2, 1)]
        with open(path, 'wb') as fh:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(verts), len(index)))
            for p, _, _, _ in verts: fh.write(struct.pack('<3f', p.x * sx, p.z / H, p.y))
            # normals of a z-scaled mesh: scale by the inverse transpose (z * H), renormalize
            for _, n, _, _ in verts:
                m = Vector((n.x * sx, n.y, n.z * H)).normalized()
                fh.write(struct.pack('<3f', m.x, m.z, m.y))
            for _, _, c, _ in verts: fh.write(struct.pack('<4B', c[0], c[1], c[2], 255))
            for _, _, _, s in verts: fh.write(struct.pack('<f', float(s)))
            for _ in verts: fh.write(struct.pack('<2f', 0., 0.))
            fh.write(struct.pack('<%dI' % len(index), *index))


def _h(ix, iy, iz, seed):
    n = (ix * 73856093) ^ (iy * 19349663) ^ (iz * 83492791) ^ (seed * 2654435761)
    n &= 0xffffffff
    n = ((n ^ (n >> 13)) * 1274126177) & 0xffffffff
    return ((n ^ (n >> 16)) & 0xffffff) / 16777216.


def _noise(p, scale, seed):
    x, y, z = p[0] * scale, p[1] * scale, p[2] * scale
    ix, iy, iz = math.floor(x), math.floor(y), math.floor(z)
    fx, fy, fz = x - ix, y - iy, z - iz
    fx, fy, fz = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy), fz * fz * (3 - 2 * fz)
    def L(a, b, t): return a + (b - a) * t
    c = [[[_h(ix + i, iy + j, iz + k, seed) for k in (0, 1)] for j in (0, 1)] for i in (0, 1)]
    return L(L(L(c[0][0][0], c[0][0][1], fz), L(c[0][1][0], c[0][1][1], fz), fy),
             L(L(c[1][0][0], c[1][0][1], fz), L(c[1][1][0], c[1][1][1], fz), fy), fx)


# ------------------------------------------------------------------ geometry helpers
def rbox(a, c, s, euler=(0, 0, 0), key='rub_a'):
    m = Matrix.Translation(Vector(c)) @ Euler(euler, 'XYZ').to_matrix().to_4x4() @ Matrix.Diagonal((s[0], s[1], s[2], 1))
    res = bmesh.ops.create_cube(a.bm, size=1, matrix=m)
    faces = list({f for v in res['verts'] for f in v.link_faces})
    a._tag(faces, key)
    return faces


def rock(a, c, s, euler=(0, 0, 0), key='rub_a', seed=0):
    """A faceted rubble chunk (ruins overhaul 2026-12-22, replacing the cube bricks): the convex hull of a jittered
    octahedron plus a few random points, so every chunk is an irregular broken block (10-16 triangles) and a heap
    reads as broken masonry rather than stacked boxes."""
    rnd = random.Random(seed or int(abs(c[0]) * 9173 + abs(c[1]) * 7121 + abs(c[2]) * 3307 + s[0] * 1e4))
    pts = [Vector((sx * (.7 + rnd.random() * .3), sy * (.7 + rnd.random() * .3), sz * (.7 + rnd.random() * .3)))
           for (sx, sy, sz) in ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1))]
    for _ in range(4 if LOD[0] == 0 else 2):
        u = rnd.random() * 2 - 1; th = rnd.random() * math.tau; r = math.sqrt(1 - u * u)
        pts.append(Vector((r * math.cos(th), r * math.sin(th), u)) * (.8 + rnd.random() * .2))
    tb = bmesh.new()
    vs = [tb.verts.new(p) for p in pts]
    bmesh.ops.convex_hull(tb, input=vs)
    loose = [v for v in tb.verts if not v.link_faces]
    if loose: bmesh.ops.delete(tb, geom=loose, context='VERTS')
    bmesh.ops.recalc_face_normals(tb, faces=tb.faces[:])
    m = Matrix.Translation(Vector(c)) @ Euler(euler, 'XYZ').to_matrix().to_4x4() @ Matrix.Diagonal((s[0] * .5, s[1] * .5, s[2] * .5, 1))
    vmap = {v: a.bm.verts.new(m @ v.co) for v in tb.verts}
    out = []
    for f in tb.faces:
        try: out.append(a.bm.faces.new([vmap[v] for v in f.verts]))
        except ValueError: pass
    tb.free()
    a._tag(out, key)
    return out


def _bm_to_object(bm, name):
    me = bpy.data.meshes.new(name); bm.to_mesh(me)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def wall(a, x0, y0, x1, y1, thick, profile, openings, key, inner_key='plaster_in', seed=1, cap=None, lean=0., core_key=None):
    """A masonry wall from (x0, y0) to (x1, y1) (the outside is on the right of the run), its top following
    profile(t) for t in [0, 1] along the run (a polyline of (t, z) points), with rectangular openings
    [(t0, z0, t1, z1), ...] cut through it. Faces facing the inside take inner_key (plaster). lean (ruins pass 2):
    the wall tips outward by lean per unit of height (a shaken wall leaning away from its fallen floors)."""
    L = math.hypot(x1 - x0, y1 - y0)
    ux, uy = (x1 - x0) / L, (y1 - y0) / L
    nx, ny = uy, -ux   # outward normal (right of the run)
    pts = [(0., 0.), (L, 0.)] + [(t * L, z) for (t, z) in reversed(profile)]
    tb = bmesh.new()
    vs0 = [tb.verts.new((x0 + ux * s + nx * thick * .5, y0 + uy * s + ny * thick * .5, z)) for (s, z) in pts]
    vs1 = [tb.verts.new((x0 + ux * s - nx * thick * .5, y0 + uy * s - ny * thick * .5, z)) for (s, z) in pts]
    tb.faces.new(vs0); tb.faces.new(list(reversed(vs1)))
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        tb.faces.new((vs0[j], vs0[i], vs1[i], vs1[j]))
    bmesh.ops.recalc_face_normals(tb, faces=tb.faces[:])
    ob = _bm_to_object(tb, 'wall_tmp'); tb.free()
    cutters = []
    if openings:   # one joined cutter object (non-overlapping boxes), one boolean
        cb = bmesh.new()
        for (t0, z0, t1, z1) in openings:
            sm = (t0 + t1) * .5 * L
            m = Matrix.Translation(Vector((x0 + ux * sm, y0 + uy * sm, (z0 + z1) * .5))) @ \
                Matrix.Rotation(math.atan2(uy, ux), 4, 'Z') @ Matrix.Diagonal(((t1 - t0) * L, thick * 3, z1 - z0, 1))
            bmesh.ops.create_cube(cb, size=1, matrix=m)
        co = _bm_to_object(cb, 'cut_tmp'); cb.free()
        cutters.append(co)
        mod = ob.modifiers.new('b', 'BOOLEAN'); mod.operation = 'DIFFERENCE'; mod.object = co; mod.solver = 'EXACT'
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    rb = bmesh.new(); rb.from_mesh(me); ev.to_mesh_clear()
    # merge into the asset, outside faces in key, inside faces in inner_key, cut reveals in the outer key
    vmap = {v: a.bm.verts.new(v.co + Vector((nx, ny, 0)) * (lean * max(0., v.co.z - .03))) for v in rb.verts}
    out = []
    for f in rb.faces:
        try: g = a.bm.faces.new([vmap[v] for v in f.verts])
        except ValueError: continue
        d = f.normal.x * nx + f.normal.y * ny
        # ruins pass 3 (user: "no wall thickness"): broken tops, wall ends and opening reveals show the masonry core in
        # a lighter, dustier tone, so the 50 cm thickness reads at every break
        core = core_key or ('conc_d' if key.startswith('conc') else 'brk_core' if key.startswith(('brk', 'plaster')) else None)
        # (tops and the risers of the broken steps only: lighter opening reveals on every window read as speckle)
        riser = abs(d) < .3 and abs(f.normal.z) < .3 and min(v.co.z for v in f.verts) > .1 and f.calc_area() < .004
        a._tag([g], inner_key if (d < -.7 and inner_key) else core if (core and (f.normal.z > .5 or riser)) else key)
        out.append(g)
    rb.free()
    for co in cutters: bpy.data.objects.remove(co)
    bpy.data.objects.remove(ob)
    return (ux, uy, nx, ny, L)


def broken_profile(L, base, drops, seed, course=.022, brick=.06, rough=.03):
    """Ruins overhaul (2026-12-22, user: "very detailed but very blocky"): the break line is organic now. The old
    brick-course stepping read as crenellations at game distance. A tear is a ragged
    slope at the wall's own scale, with a few broken shoulders (a short riser where a block held) instead of a
    staircase every 6 cm."""
    return masonry_profile(L, base, drops, seed, rough=max(rough, .03))


def masonry_profile(L, base, drops, seed, rough=.035, course=.0085):
    """Ruins pass 3 (2026-12-23, user: "clean, straight break lines"; coordinator: "jagged, with stepped brick courses,
    not straight cuts"): the tear of broken brickwork. The large shape is the organic tear (bites, two octaves of
    noise); along it the masonry breaks out in irregular blocks: columns of random width (one to four bricks), each
    top snapped to a brick course, now and then a loose course missing or a single block standing proud. Unlike the
    old regular staircase (crenellations), widths and risers vary, so it reads as jagged broken masonry."""
    # (coordinator review of p5: the course-snapped columns read as Minecraft staircases. Now the tear is a rough, mostly
    # diagonal line and only now and then a small, irregular step breaks out of it; the brick detail is in the texture)
    r = random.Random(seed * 7 + 3)
    raw = organic_profile(L, base, drops, seed, rough=rough, step=.02, teeth=0.)
    out = []
    t = 0.
    while t < 1 - 1e-6:
        t1 = min(1., t + (.03 + r.random() * .05) / L)
        za, zb_ = profile_z(raw, t), profile_z(raw, t1)
        broken = za < base(t) - .004 or zb_ < base(t1) - .004
        if broken and r.random() < .22 and abs(za - zb_) > .012:
            # a small block holding at the upper level for part of the run, then a short riser
            hi, lo = max(za, zb_), min(za, zb_)
            tm = t + (t1 - t) * (.35 + r.random() * .3)
            if za > zb_: out += [(t, za), (tm, za - r.random() * .004), (tm, lo + (hi - lo) * .3), (t1, zb_)]
            else: out += [(t, za), (tm, lo + (hi - lo) * .3), (tm, zb_ - r.random() * .004), (t1, zb_)]
        else:
            out += [(t, za), (t1, zb_)]
        t = t1
    clean = []
    for p in out:
        if clean and abs(clean[-1][0] - p[0]) < 1e-6 and abs(clean[-1][1] - p[1]) < 1e-6: continue
        clean.append(p)
    return clean


def organic_profile(L, base, drops, seed, rough=.035, step=.028, teeth=.22):
    r = random.Random(seed)
    n = max(10, int(L / step))
    pts = []
    for i in range(n + 1):
        t = i / n
        z = base(t)
        dmg = 0.
        for (tc, hw, dep) in drops:
            u = abs(t - tc) / hw
            if u < 1: dmg += dep * (1 - u * u) ** .55
        if dmg > .004:
            # two octaves of correlated noise: a ragged, irregular tear, deeper in the middle of a bite
            dmg += (_noise((t * L * 3.2, seed * .37, 0), 1, seed) - .4) * rough * 2.2
            dmg += (_noise((t * L * 11, seed * .11, 0), 1, seed + 5) - .5) * rough * 1.1
        z = min(base(t), max(.03, z - max(0., dmg)))
        pts.append((t, z))
    out = [pts[0]]
    for i in range(1, len(pts)):
        t, z = pts[i]; pz = out[-1][1]
        # a broken shoulder: where the line falls or rises steeply, now and then it does so as one riser
        if abs(z - pz) > .03 and r.random() < teeth:
            out.append((t, pz))
        out.append((t, z))
    clean = []
    for p in out:
        if clean and abs(clean[-1][0] - p[0]) < 1e-6 and abs(clean[-1][1] - p[1]) < 1e-6: continue
        clean.append(p)
    return clean


def profile_z(profile, t):
    """Height of a stepped profile at t (the lower of a riser)."""
    best = None
    for i in range(len(profile) - 1):
        (ta, za), (tb, zb) = profile[i], profile[i + 1]
        if ta - 1e-6 <= t <= tb + 1e-6:
            z = min(za, zb) if abs(tb - ta) < 1e-6 else za + (zb - za) * (t - ta) / max(tb - ta, 1e-9)
            best = z if best is None else min(best, z)
    return best if best is not None else profile[-1][1]


def heap(a, x, y, rx, ry, h, keys, n, rnd, chunk=(.015, .04), beams=0, beam_key='timber_c', mound_key='dust'):
    """A rubble mound: a lumpy heightfield disc (rubble slopes, a flattish crest, lumps) in dust/brick tones, covered
    in chunks sitting on its surface (bricks, tile and plaster plates, slabs) and a few half-buried beams."""
    seed = int(abs(x) * 977 + abs(y) * 311 + rx * 53) + 3
    def hf(px, py):
        d = min(1., math.hypot((px - x) / rx, (py - y) / ry))
        base = max(0., 1 - d ** 2.2) ** .75
        # pass 3: a lumpier, broken surface (slabs and blocks under the dust), so a mass is not a smooth pillow
        lump = .55 + .9 * _noise((px * 9, py * 9, 0), 1, seed) * (.55 + .45 * _noise((px * 23, py * 23, 0), 1, seed + 1))
        return h * base * lump
    # ruins overhaul (2026-12-22): a smoother mound (more rings: slopes, not facets) under half as many chunks, each
    # bigger and a faceted broken block (rock) rather than a cube: the heap reads as a rubble slope at game distance
    segs, rings = (20, 7) if LOD[0] == 0 else ((12, 4) if LOD[0] == 1 else (8, 2))
    # pass 3 (user: "too busy"): a third of the old chunk count across the kit (mounds, frames, halls), each bigger
    n = (max(1, int(n * .32)) if n else 0) if LOD[0] == 0 else (n // 8 if LOD[0] == 1 else 0)
    chunk = (chunk[0] * 2.2, chunk[1] * 2.1)   # pass 3: fewer, bigger blocks half sunk into the slope
    beams = min(2, (beams + 1) // 3) if LOD[0] < 2 else 0   # pass 3: at most two heavy beams per mass
    bm = a.bm
    grid = []
    for r in range(rings + 1):
        rr = r / rings
        ring = []
        for k in range(segs if r > 0 else 1):
            ang = k / segs * math.tau + (r % 2) * math.pi / segs
            wob = 1 + (_noise((math.cos(ang) * 2.3, math.sin(ang) * 2.3, 0), 1, seed + 2) - .5) * .45
            px, py = x + math.cos(ang) * rx * rr * wob, y + math.sin(ang) * ry * rr * wob
            pz = hf(px, py) if r < rings else 0.
            ring.append(bm.verts.new((px, py, pz)))
        grid.append(ring)
    faces = []
    for k in range(segs):
        faces.append(bm.faces.new((grid[0][0], grid[1][k], grid[1][(k + 1) % segs])))
    for r in range(1, rings):
        A, B = grid[r], grid[r + 1]
        for k in range(segs):
            kk = (k + 1) % segs
            faces.append(bm.faces.new((A[k], B[k], B[kk], A[kk])))
    for f in faces: f.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    a._tag(faces, mound_key)
    grow = 1 + rx * 1.2
    for k in range(n):
        ang = rnd.random() * math.tau; d = math.sqrt(rnd.random()) * .97
        px, py = x + math.cos(ang) * rx * d, y + math.sin(ang) * ry * d
        s = (chunk[0] + rnd.random() * (chunk[1] - chunk[0])) * grow
        key = keys[k % len(keys)]
        flat = key.startswith(('tile', 'slate', 'plaster', 'conc', 'timber'))
        size = (s * (1.0 + rnd.random() * 1.2), s * (.7 + rnd.random() * .6), s * (.22 if flat else .5))
        lie = .25 if flat else .9
        rot = ((rnd.random() - .5) * lie, (rnd.random() - .5) * lie, rnd.random() * 6.28)
        if flat: rbox(a, (px, py, hf(px, py) + size[2] * .15), size, rot, key)   # plates (tile, plaster, slab) stay plates
        else: rock(a, (px, py, hf(px, py) + size[2] * .1), size, rot, key, seed=k * 131 + seed)
    for k in range(beams):
        ang = rnd.random() * math.tau; d = rnd.random() * .55
        px, py = x + math.cos(ang) * rx * d, y + math.sin(ang) * ry * d
        L = (rx + ry) * (.3 + rnd.random() * .35)
        yaw = rnd.random() * math.tau; pitch = .08 + rnd.random() * .3
        dx, dy, dz = math.cos(yaw) * math.cos(pitch), math.sin(yaw) * math.cos(pitch), math.sin(pitch)
        z0 = hf(px, py) - .01
        rbox(a, (px + dx * L * .25, py + dy * L * .25, z0 + dz * L * .25), (L, .026, .024), (0, -pitch, yaw), beam_key)


BROKEN = [False]   # fb/polishfx: rubble_mound builds its heaps with broken_heap (the RubbleMound2_* models)


def broken_heap(a, x, y, rx, ry, h, keys, n, rnd, chunk=(.015, .04), beams=0, beam_key='timber_c', mound_key='dust', slab_keys=('conc', 'conc_d')):
    """fb/polishfx (2026-12-28, user: rubble "renders as smooth, sharp cones"): a heap of broken masonry and rebar. The old
    mound was a smooth heightfield with a peaked crest and, after the "too busy" passes, a third of its chunks: at game
    distance a sand cone. Here the core is low and broad (a flattish crest, never a point) and shaded as broken rock, and
    it is buried under big faceted blocks and tilted slabs, the biggest on the crest, with bent bars of rebar out of the
    slabs and a few beams. Each LOD keeps the first (largest) blocks, so even the far LOD has a broken silhouette."""
    seed = int(abs(x) * 977 + abs(y) * 311 + rx * 53) + 7
    def hf(px, py):
        d = min(1., math.hypot((px - x) / rx, (py - y) / ry))
        base = max(0., 1 - d ** 1.6) ** .5
        lump = .7 + .6 * _noise((px * 8, py * 8, 0), 1, seed)
        return h * .5 * base * lump   # a low core: the blocks on it make the height
    segs, rings = (16, 5) if LOD[0] == 0 else ((10, 3) if LOD[0] == 1 else (8, 3))
    jrnd = random.Random(seed * 13 + LOD[0])
    bm = a.bm
    grid = []
    for r in range(rings + 1):
        rr = r / rings
        ring = []
        for k in range(segs if r > 0 else 1):
            ang = k / segs * math.tau + (r % 2) * math.pi / segs
            wob = 1 + (_noise((math.cos(ang) * 2.3, math.sin(ang) * 2.3, 0), 1, seed + 2) - .5) * .5
            px, py = x + math.cos(ang) * rx * rr * wob, y + math.sin(ang) * ry * rr * wob
            # jagged: every inner vertex jittered up or down (blocks and slabs under the skin), shaded faceted, not smooth
            jag = (jrnd.random() - .4) * h * .32 if 0 < r < rings else 0.
            ring.append(bm.verts.new((px, py, max(0., hf(px, py) + jag) if r < rings else 0.)))
        grid.append(ring)
    faces = [bm.faces.new((grid[0][0], grid[1][k], grid[1][(k + 1) % segs])) for k in range(segs)]
    for r in range(1, rings):
        A, B = grid[r], grid[r + 1]
        for k in range(segs):
            kk = (k + 1) % segs
            faces.append(bm.faces.new((A[k], B[k], B[kk], A[kk])))
    for f in faces: f.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    a._tag(faces, 'rub_jag_brick' if mound_key == 'rub_brick' else 'rub_jag')   # a hard (concrete-mapped) surface: faceted shading
    # the cover: one fixed sequence (the same blocks at every LOD), biggest first, from the crest outward
    flat = [k for k in keys if k.startswith(('tile', 'plaster', 'slate', 'conc'))] or list(slab_keys)
    lumps = [k for k in keys if k not in flat] or list(keys)
    total = 46 if rx > .3 else 16
    count = {0: total, 1: max(6, total * 2 // 5), 2: max(5, total // 5)}[LOD[0]]
    crnd = random.Random(seed * 31 + 5)
    scale = rx + ry
    for k in range(total):
        t = k / max(1, total - 1)
        ang = crnd.random() * math.tau; d = min(.92, math.sqrt(crnd.random()) * (.25 + .75 * t))
        px, py = x + math.cos(ang) * rx * d, y + math.sin(ang) * ry * d
        s = (.11 + crnd.random() * .07) * scale * (1.25 - .7 * t)
        slab = crnd.random() < .38
        key = flat[k % len(flat)] if slab else lumps[k % len(lumps)]
        tilt = ((crnd.random() - .5) * (1.1 if slab else 1.6), (crnd.random() - .5) * (1.1 if slab else 1.6), crnd.random() * 6.28)
        bars = crnd.random() < .6
        bar_r = [crnd.random() for _ in range(6)]
        if k >= count: continue
        z = hf(px, py)
        if slab:
            size = (s * 1.5, s * 1.05, s * .2)
            rbox(a, (px, py, z + size[2] * .6 + s * .08), size, tilt, key)
            if bars and LOD[0] < 2:
                m = Euler(tilt, 'XYZ').to_matrix()
                for j in range(2 if LOD[0] == 0 else 1):
                    e = m @ Vector((size[0] * .5 * (1 if j == 0 else -1), (bar_r[j] - .5) * size[1] * .8, 0))
                    L = s * (.5 + bar_r[j + 2] * .7)
                    p0 = (px + e.x, py + e.y, z + e.z + size[2] * .6 + s * .08)
                    out = m @ Vector(((1 if j == 0 else -1) * L, (bar_r[j + 4] - .5) * L * .6, L * (.15 + bar_r[j + 2] * .5)))
                    a.beam(p0, (p0[0] + out.x, p0[1] + out.y, p0[2] + out.z), .0035, 'rebar', segs=4)
        else:
            rock(a, (px, py, z + s * .12), (s, s * (.7 + crnd.random() * .25), s * .7), tilt, key, seed=seed * 7 + k)
    for k in range(min(beams, 2) if LOD[0] < 2 else 0):
        ang = rnd.random() * math.tau; d = rnd.random() * .5
        px, py = x + math.cos(ang) * rx * d, y + math.sin(ang) * ry * d
        L = (rx + ry) * (.35 + rnd.random() * .3)
        yaw = rnd.random() * math.tau; pitch = .1 + rnd.random() * .3
        dx, dy, dz = math.cos(yaw) * math.cos(pitch), math.sin(yaw) * math.cos(pitch), math.sin(pitch)
        z0 = hf(px, py)
        rbox(a, (px + dx * L * .25, py + dy * L * .25, z0 + dz * L * .25), (L, .026, .024), (0, -pitch, yaw), beam_key)


def _heap(*args, **kw):
    return (broken_heap if BROKEN[0] else heap)(*args, **kw)


def _broken(make):
    BROKEN[0] = True
    try: return make()
    finally: BROKEN[0] = False


# ------------------------------------------------------------------ the ruin kit


def rubble_mound(name, seed, flavour):
    """A collapsed building as a mound: brick, tile, plaster and timber (flavour 'brick') or concrete slabs with
    rebar (flavour 'concrete'), with a stub of wall and a fallen roof section."""
    rnd = random.Random(seed)
    H = .42
    a = TownAsset(name, H, seed)
    if flavour == 'brick':
        keys = ['brk_red', 'brk_red', 'tile', 'plaster', 'rub_a', 'brk_dark', 'timber_c', 'tile_d']
        _heap(a, -.05, 0, .46, .4, .26, keys, 120, rnd, chunk=(.018, .05), beams=7, mound_key='rub_brick')
        _heap(a, .3, .25, .2, .16, .12, keys, 26, rnd, beams=2, mound_key='rub_brick')
        _heap(a, -.32, -.28, .16, .14, .08, keys, 16, rnd, mound_key='rub_brick')
        # a surviving wall stub with a window opening
        prof = broken_profile(.6, lambda t: .34, [(.75, .3, .2), (.2, .1, .05)], seed + 5)
        ux, uy, nx, ny, L = wall(a, -.46, .3, -.46, -.3, .05, prof, [(.4, .08, .6, .2)], 'brk_red', seed=seed)
        a.breaks.append((-.5, -.42, -.3, .3, lambda pp, prof=prof: profile_z(prof, max(0., min(1., (.3 - pp.y) / .6)))))
        # a roof section slid down the mound: tiles on rafters
        rbox(a, (.2, -.2, .16), (.24, .3, .014), (.42, 0, .5), 'tile')
        # a chimney stack lying on its side
        for k in range(3):   # a chimney stack broken into sections
            rock(a, (-.2 + k * .08, .3 + k * .02, .035), (.08, .07, .065), (.2 * k, 0, .3 + k * .4), 'brk_dark')
    elif flavour == 'timber':
        # env-art round 2: a burnt-out timber-framed house: plaster, tile and charred beams, two corner posts still
        # standing under a sagging head beam, and the brick chimney stack that outlived it
        keys = ['plaster', 'plaster2', 'char', 'timber_c', 'tile', 'rub_a', 'char', 'tile_d']
        _heap(a, 0, -.04, .44, .4, .2, keys, 100, rnd, chunk=(.018, .05), beams=10, beam_key='char', mound_key='dust')
        _heap(a, -.3, .28, .16, .14, .08, keys, 18, rnd, beams=2, beam_key='char', mound_key='dust')
        a.box((-.4, -.36, .19), (.035, .035, .38), 'char', bevel=.003)
        a.box((.38, -.34, .13), (.035, .035, .26), 'char', bevel=.003)
        rbox(a, (0, -.355, .23), (.82, .03, .03), (0, .18, 0), 'char')
        a.box((.3, .3, .19), (.09, .09, .38), 'brk_red', bevel=.003)
        a.box((.3, .3, .385), (.105, .105, .015), 'stone', bevel=.002)
    else:
        keys = ['conc', 'conc_d', 'rub_a', 'rub_b', 'conc', 'plaster2']
        _heap(a, 0, 0, .46, .42, .22, keys, 70, rnd, chunk=(.025, .06), beams=0, mound_key='rub_b')
        # floor slabs pancaked and tilted, with rebar sticking out
        for i in range(4):
            z = .05 + i * .045
            w, d = .5 - i * .07, .42 - i * .05
            tilt = (rnd.random() - .5) * .35; roll = (rnd.random() - .5) * .25
            cx, cy = (rnd.random() - .5) * .14, (rnd.random() - .5) * .14
            if BROKEN[0]:
                # polish: each floor slab snapped into tilted, gapped pieces (no single big flat slab), rebar
                # bristling from the broken edges
                yaw = rnd.random() * .6; cyw, syw = math.cos(yaw), math.sin(yaw)
                nx_, ny_ = (2, 2) if i < 2 else (2, 1)
                for px in range(nx_):
                    for py in range(ny_):
                        pw, pd = w / nx_ * (.72 + rnd.random() * .2), d / ny_ * (.72 + rnd.random() * .2)
                        ox, oy = (px + .5) / nx_ * w - w * .5, (py + .5) / ny_ * d - d * .5
                        ox *= 1.12; oy *= 1.12
                        qx, qy = cx + ox * cyw - oy * syw, cy + ox * syw + oy * cyw
                        dz = (rnd.random() - .3) * .04
                        rbox(a, (qx, qy, z + dz), (pw, pd, .024), (tilt + (rnd.random() - .5) * .5, roll + (rnd.random() - .5) * .45, yaw + (rnd.random() - .5) * .25), 'conc' if (i + px + py) % 2 == 0 else 'conc_d')
                        if LOD[0] < 2 and rnd.random() < .7:
                            ang = math.atan2(-oy, -ox) + (rnd.random() - .5) * .8
                            ex, ey = qx - ox * .35, qy - oy * .35
                            L = .04 + rnd.random() * .06
                            a.beam((ex, ey, z + dz), (ex + math.cos(ang) * L, ey + math.sin(ang) * L, z + dz + (rnd.random() - .2) * .06), .0035, 'rebar', segs=4)
                continue
            rbox(a, (cx, cy, z), (w, d, .024), (tilt, roll, rnd.random() * .6), 'conc' if i % 2 == 0 else 'conc_d')
            for k in range(2 if LOD[0] == 0 else 0):
                ang = rnd.random() * math.tau
                ex, ey = cx + math.cos(ang) * w * .5, cy + math.sin(ang) * d * .5
                L = .05 + rnd.random() * .08
                a.beam((ex, ey, z), (ex + math.cos(ang) * L, ey + math.sin(ang) * L, z + (rnd.random() - .3) * .06), .0035, 'rebar', segs=4)
        # a column stub with a capital
        a.box((-.34, -.3, .15), (.06, .06, .3), 'conc', bevel=.003)
        a.box((.34, .28, .1), (.06, .06, .2), 'conc_d', bevel=.003)
    return a


def street_lamp(name, seed):
    """A cast-iron street lamp (unit height; the renderer draws it about a storey high): a fluted post on a stepped
    plinth, a swan-neck arm with its lantern (glass long gone), a bracket ring, rust at the foot."""
    H = 1.0
    a = TownAsset(name, H, seed); a.weather = False
    PAL.setdefault('iron', ((.22, .24, .24), PLAIN)); a.keys = list(PAL.keys())
    seg = 10 if LOD[0] == 0 else 6
    a.cyl((0, 0, 0), 'z', .07, .06, .08, 'iron', segs=seg, bevel=0)
    a.cyl((0, 0, .08), 'z', .045, .04, .05, 'iron', segs=seg, bevel=0)
    a.cyl((0, 0, .13), 'z', .026, .018, .72, 'iron', segs=seg, bevel=0)
    a.cyl((0, 0, .5), 'z', .032, .032, .03, 'iron', segs=seg, bevel=0)   # bracket ring
    # swan neck: three beam segments curving out, the lantern hanging from its end
    pts = [(0, 0, .85), (0, .06, .93), (0, .14, .96), (0, .22, .93)]
    for p, q in zip(pts, pts[1:]): a.beam(p, q, .012, 'iron', segs=6 if LOD[0] == 0 else 4)
    a.cyl((0, .22, .82), 'z', .05, .03, .1, 'iron', segs=8 if LOD[0] == 0 else 5, bevel=0)
    if LOD[0] == 0:
        a.cyl((0, .22, .93), 'z', .018, .0, .04, 'iron', segs=6, bevel=0)
        a.cyl((0, .22, .85), 'z', .034, .034, .05, 'glass_d', segs=8, bevel=0)
    return a


# ------------------------------------------------------------------ rubble fields and loose pieces (fb/rubble, 2026-12-25)
# User: "improve the destruction visuals". The server's rubble heaps (battlefield.js RUBBLE: slow ground and cover, never a
# wall) are drawn by WarzoneRenderer.Rubble.cs from these: a LOW, wide apron (unit box, H about .16: a unit drives over it,
# so it must read as rough ground, not a mound), one per material, and loose pieces scattered round its edge, each tinted
# per instance. Materials: concrete slabs with rebar, brick and roof tile, steel (girders, pipe, corrugated sheet), the
# wall's precast panels; pieces: a slab with rebar, a corrugated roof sheet, a steel I-girder, a charred beam, a brick clump.
def i_girder(a, c, L, yaw, pitch, key='metal_r', k=.022):
    """A steel I-beam of length L: web and two flanges (three rotated boxes)."""
    m = Euler((0, -pitch, yaw), 'XYZ').to_matrix()
    rbox(a, c, (L, k * .25, k), (0, -pitch, yaw), key)
    for s in (-1, 1):
        o = m @ Vector((0, 0, s * k * .5))
        rbox(a, (c[0] + o.x, c[1] + o.y, c[2] + o.z), (L, k * .9, k * .18), (0, -pitch, yaw), key)


def corrugated(a, c, w, d, euler, key='sheet_g', ribs=6):
    """A roof sheet: a thin plate with raised ribs along it (so it reads as corrugated iron, not a tile)."""
    rbox(a, c, (w, d, .004), euler, key)
    if LOD[0] > 0: return
    m = Euler(euler, 'XYZ').to_matrix()
    for i in range(ribs):
        off = m @ Vector((0, (i / (ribs - 1) - .5) * d * .9, .004))
        rbox(a, (c[0] + off.x, c[1] + off.y, c[2] + off.z), (w, d * .05, .005), euler, key)


def rubble_field(name, seed, flavour):
    """A rubble apron: a low lumpy spread with broken pieces of one material lying on it (see the section note)."""
    rnd = random.Random(seed)
    H = .16
    a = TownAsset(name, H, seed)
    if flavour == 'concrete':
        keys = ['conc', 'conc_d', 'rub_a', 'rub_b', 'conc', 'plaster2']
        heap(a, 0, 0, .48, .44, .07, keys, 40, rnd, chunk=(.006, .014), mound_key='rub_b')
        heap(a, .18, -.12, .2, .17, .11, keys, 14, rnd, chunk=(.006, .014), mound_key='rub_b')
        for i in range(3):
            cx, cy = (rnd.random() - .5) * .5, (rnd.random() - .5) * .5
            w, d = .16 + rnd.random() * .1, .12 + rnd.random() * .08
            tilt = (rnd.random() - .5) * .5
            rbox(a, (cx, cy, .04 + i * .015), (w, d, .018), (tilt, (rnd.random() - .5) * .3, rnd.random() * 6.28), 'conc' if i % 2 else 'conc_d')
            for k in range(3 if LOD[0] == 0 else 0):
                ang = rnd.random() * math.tau; L = .04 + rnd.random() * .06
                ex, ey = cx + math.cos(ang) * w * .45, cy + math.sin(ang) * d * .45
                a.beam((ex, ey, .05), (ex + math.cos(ang) * L, ey + math.sin(ang) * L, .05 + (rnd.random() - .2) * .06), .003, 'rebar', segs=4)
        corrugated(a, (-.24, .22, .06), .16, .12, (.25, -.2, 1.1), 'sheet_g')
    elif flavour == 'brick':
        keys = ['brk_red', 'brk_red', 'tile', 'plaster', 'rub_a', 'brk_dark', 'timber_c', 'tile_d']
        heap(a, 0, 0, .48, .44, .08, keys, 50, rnd, chunk=(.005, .012), beams=6, beam_key='char', mound_key='rub_brick')
        heap(a, -.2, .15, .18, .16, .12, keys, 14, rnd, chunk=(.005, .012), beams=2, beam_key='char', mound_key='rub_brick')
        # a run of roof tiles on a broken rafter, slid off the roof
        rbox(a, (.16, -.2, .05), (.22, .16, .012), (.3, .1, .6), 'tile')
        rbox(a, (.18, -.16, .045), (.26, .02, .02), (0, .25, .62), 'char')
        rbox(a, (-.28, -.2, .025), (.05, .05, .05), (.3, .2, .4), 'brk_dark')   # a fallen chimney pot
    elif flavour == 'steel':
        keys = ['conc_d', 'rub_b', 'metal_r', 'conc', 'rub_a', 'sheet_g']
        heap(a, 0, 0, .48, .44, .06, keys, 34, rnd, chunk=(.006, .014), mound_key='rub_b')
        for i in range(3):
            i_girder(a, ((rnd.random() - .5) * .5, (rnd.random() - .5) * .5, .05), .3 + rnd.random() * .22, rnd.random() * 6.28, (rnd.random() - .5) * .3)
        for i in range(2):
            corrugated(a, ((rnd.random() - .5) * .5, (rnd.random() - .5) * .5, .05), .2, .14, ((rnd.random() - .5) * .6, (rnd.random() - .5) * .4, rnd.random() * 6.28),
                       'metal_r' if i else 'sheet_g')
        a.cyl((.02, .26, .03), 'x', .03, .03, .3, 'metal_r', segs=10 if LOD[0] == 0 else 6, bevel=0)   # a fallen duct or stack
    else:   # 'wall': the ring wall's precast panels and posts, broken and fallen outward
        keys = ['conc', 'conc_d', 'rub_a', 'conc', 'rub_b']
        heap(a, 0, 0, .5, .3, .07, keys, 34, rnd, chunk=(.006, .015), mound_key='rub_b')
        for i in range(3):
            x = -.3 + i * .3 + (rnd.random() - .5) * .08
            rbox(a, (x, (rnd.random() - .5) * .1, .05), (.24, .05, .16), (1.25 + (rnd.random() - .5) * .3, (rnd.random() - .5) * .3, (rnd.random() - .5) * .4), 'conc' if i % 2 else 'conc_d')
            for k in range(2 if LOD[0] == 0 else 0):
                a.beam((x + (k - .5) * .12, 0, .03), (x + (k - .5) * .14, .1 * (rnd.random() - .5), .1 + rnd.random() * .05), .003, 'rebar', segs=4)
    return a


def chunk(name, seed, kind):
    """One loose piece (unit box, normalized by H), drawn several times round a heap at varied size and tint."""
    rnd = random.Random(seed)
    if kind == 'slab':
        a = TownAsset(name, .3, seed)
        rock(a, (0, 0, .1), (.9, .7, .2), (0, 0, 0), 'conc', seed=seed)
        for k in range(4 if LOD[0] == 0 else 0):
            ang = k * 1.7 + rnd.random(); a.beam((math.cos(ang) * .35, math.sin(ang) * .28, .12), (math.cos(ang) * .48, math.sin(ang) * .38, .14 + rnd.random() * .06), .005, 'rebar', segs=4)
    elif kind == 'sheet':
        a = TownAsset(name, .12, seed)
        corrugated(a, (0, 0, .04), .95, .7, (.1, -.06, 0), 'sheet_g', ribs=8)
    elif kind == 'girder':
        a = TownAsset(name, .12, seed)
        i_girder(a, (0, 0, .05), .95, 0, 0, 'metal_r', k=.09)
    elif kind == 'beam':
        a = TownAsset(name, .12, seed)
        rbox(a, (0, 0, .05), (.95, .11, .09), (0, .04, 0), 'char')
        rbox(a, (.3, .02, .1), (.2, .12, .02), (0, 0, .3), 'timber_c')
    else:   # 'brick': a clump of bricks still mortared together, and a few loose
        a = TownAsset(name, .35, seed)
        rock(a, (0, 0, .14), (.7, .55, .28), (0, 0, .2), 'brk_red', seed=seed)
        for k in range(3):
            rock(a, ((rnd.random() - .5) * .7, (rnd.random() - .5) * .6, .05), (.22, .12, .1), (rnd.random(), rnd.random(), rnd.random() * 6), 'brk_dark', seed=seed + k)
    return a


KIT = [
    ('RubbleMound_A', lambda: rubble_mound('RubbleMound_A', 5, 'brick')),
    ('RubbleMound_B', lambda: rubble_mound('RubbleMound_B', 9, 'concrete')),
    ('StreetLamp_A', lambda: street_lamp('StreetLamp_A', 61)),
    ('RubbleMound_C', lambda: rubble_mound('RubbleMound_C', 13, 'timber')),
    # fb/polishfx: the same three ruins as broken masonry heaps (CityRenderer picks them; -perf-off rubble2 the old mounds)
    ('RubbleMound2_A', lambda: _broken(lambda: rubble_mound('RubbleMound2_A', 5, 'brick'))),
    ('RubbleMound2_B', lambda: _broken(lambda: rubble_mound('RubbleMound2_B', 9, 'concrete'))),
    ('RubbleMound2_C', lambda: _broken(lambda: rubble_mound('RubbleMound2_C', 13, 'timber'))),
    ('RubbleField_Concrete', lambda: rubble_field('RubbleField_Concrete', 71, 'concrete')),
    ('RubbleField_Brick', lambda: rubble_field('RubbleField_Brick', 73, 'brick')),
    ('RubbleField_Steel', lambda: rubble_field('RubbleField_Steel', 79, 'steel')),
    ('RubbleField_Wall', lambda: rubble_field('RubbleField_Wall', 83, 'wall')),
    ('Chunk_Slab', lambda: chunk('Chunk_Slab', 89, 'slab')),
    ('Chunk_Sheet', lambda: chunk('Chunk_Sheet', 97, 'sheet')),
    ('Chunk_Girder', lambda: chunk('Chunk_Girder', 101, 'girder')),
    ('Chunk_Beam', lambda: chunk('Chunk_Beam', 103, 'beam')),
    ('Chunk_Brick', lambda: chunk('Chunk_Brick', 107, 'brick')),
]
# allruins (2026-12-23): nothing is mirrored any more (the _M variants went with the ruined houses, halls and frames)
MIRRORED = set()


def build(only=None):
    built = []
    for name, maker in KIT:
        if only and name not in only: continue
        a = maker()
        NATURAL[name] = a.H
        built.append(a)
    return built


LOD_SHARE = {1: .38, 2: .12}

if __name__ == '__main__' or PREVIEW or globals().get('SE_OUT'):
    out = OUT or os.path.join(os.environ.get('TEMP', '.'), 'se_town_preview')
    os.makedirs(out, exist_ok=True)
    col = None
    if PREVIEW:
        col = bpy.data.collections.get('SE_Town') or bpy.data.collections.new('SE_Town')
        if col.name not in bpy.context.scene.collection.children: bpy.context.scene.collection.children.link(col)
        for ob in list(col.objects): bpy.data.objects.remove(ob)
    full = {}
    levels = globals().get('SE_LEVELS') or (0, 1, 2)
    for lvl in levels:
        LOD[0] = lvl
        assets = build(ONLY)
        for k, a in enumerate(assets):
            name = a.name + ('' if lvl == 0 else '_lod%d' % lvl)
            if lvl > 0 and a.name in full:
                a.decimate(int(full[a.name] * LOD_SHARE[lvl]))
            v, t = a.export(os.path.join(out, name + '.bytes'))
            if a.name in MIRRORED and not PREVIEW:
                a.write(os.path.join(out, a.name + '_M' + ('' if lvl == 0 else '_lod%d' % lvl) + '.bytes'), mirror=True)
            if lvl == 0: full[a.name] = t
            print('[town] %s  %d verts  %d tris  H=%.2f' % (name, v, t, a.H))
            if col is not None:
                ob = a.preview_object(col)
                ob.name = name
                ob.location = ((k % 3) * 1.4 + lvl * 4.5, -(k // 3) * 1.6, 0)
    LOD[0] = 0
