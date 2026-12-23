# Shattered Empires — town ruin kit (environment art, 2026-12-12).
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_town.py -- <models dir> [names...]
#   live:      exec in a running Blender (SE_OUT / SE_PREVIEW globals): builds preview objects side by side.
#
# Replaces the code-built ruin parts the city renderer instances in every town (CityRenderer Part.Shell / Part.Collapse /
# Part.Broken, which were WorldMeshes.Shell / CollapsedBlock / RuinedFrame): bombed-out brick and plaster houses with
# window openings, stone trim, gables, roof remnants with exposed rafters, floor joists and rubble; rubble mounds of
# brick, tile, plaster and timber; a gutted concrete-frame block. Variants are picked per instance by the renderer.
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
    'rub_brick': ((.50, .35, .29), ROCK), 'rub_yel': ((.58, .51, .41), ROCK), 'rub_a': ((.56, .53, .48), ROCK), 'rub_b': ((.50, .45, .39), ROCK), 'dust': ((.47, .42, .36), SOIL),
    'metal_r': ((.50, .34, .25), SHEET), 'sheet_g': ((.50, .55, .52), SHEET),
})

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = globals().get('SE_OUT') or (args[0] if args else None)
ONLY = set(globals().get('SE_ONLY') or args[1:])
PREVIEW = globals().get('SE_PREVIEW', OUT is None)
NATURAL = {}
YARD_SHRUBS = False   # 2026-12-19: the yard's bushes are instanced leaf-card shrubs now (CityRenderer Part.Shrub)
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
    brick-course stepping (kept below as stepped_profile) read as crenellations at game distance. A tear is a ragged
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


def stepped_profile(L, base, drops, seed, course=.022, brick=.06, rough=.03):
    """A stepped masonry break line: base(t) the intact top (wall or gable), drops a list of (t centre, half width,
    depth) bites; the result is quantized into brick courses so breaks step like real broken brickwork."""
    r = random.Random(seed)
    n = max(8, int(L / brick))
    pts = []
    for i in range(n + 1):
        t = i / n
        z = base(t)
        dmg = 0.
        for (tc, hw, dep) in drops:
            u = abs(t - tc) / hw
            if u < 1: dmg += dep * (1 - u * u) ** .7
        if dmg > .004:
            # broken brickwork: a correlated ragged line (no crenellations), a loose course here and there
            dmg += (_noise((t * L * 5, seed * .37, 0), 1, seed) - .3) * rough * 2.4 + (r.random() < .12) * course
        elif r.random() < .08:
            dmg = course   # an intact top with the odd missing coping brick
        z -= max(0., dmg)
        z = max(.03, math.floor(z / course + .5) * course)
        z = min(z, base(t))
        pts.append((t, z))
    # steps: duplicate points so each brick column has a flat top and a vertical riser
    out = []
    for i, (t, z) in enumerate(pts):
        if i == 0: out.append((t, z)); continue
        out.append((t, pts[i - 1][1])); out.append((t, z))
    # merge duplicates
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


def window(a, ux, uy, nx, ny, x0, y0, t0, t1, z0, z1, L, thick, frame='frame_w', sill='stone', shutter=None, rnd=None, lintel='stone', glass=.25):
    """Sill and lintel of an opening cut by wall(). Ruins overhaul (2026-12-22): the thin frames, mullions, glass panes
    and hanging shutters are gone (at game distance they were noise, "very detailed"); the opening reads by its dark
    reveal, a stone sill and a lintel, sized to the wall. A soot plume above every second opening (fire gutted the rooms)."""
    if LOD[0] >= 2: return
    def P(s, o, z): return (x0 + ux * s + nx * o, y0 + uy * s + ny * o, z)
    s0, s1 = t0 * L, t1 * L; w = s1 - s0; sm = (s0 + s1) * .5
    ang = math.atan2(uy, ux)
    def ob(c, size, key, extra=0.):
        rbox(a, c, size, (0, 0, ang + extra), key)
    if sill: ob(P(sm, thick * .55, z0 - .01), (w + .04, thick * .6, .02), sill)
    if lintel: ob(P(sm, thick * .52, z1 + .014), (w + .036, thick * .3, .028), lintel)
    if rnd is not None and rnd.random() < .55:
        a.scorch.append((P(sm, thick * .5, z1 + (z1 - z0) * .45), (z1 - z0) * 1.15, .42))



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


def joists(a, x0, x1, y0, y1, z, n, rnd, key='timber_c', broken=(), size=.016):
    """Floor joists spanning y between y0..y1 at x positions; broken: x ranges where a joist is snapped and hangs."""
    if LOD[0] >= 2: return
    if LOD[0] == 1: n = max(3, n // 3)
    for i in range(n):
        x = x0 + (x1 - x0) * (i + .5) / n
        snap = any(b0 <= x <= b1 for (b0, b1) in broken)
        if not snap:
            rbox(a, (x, (y0 + y1) * .5, z), (size, y1 - y0, size * 1.4), (0, 0, 0), key)
        elif rnd.random() < .7:
            L = (y1 - y0) * (.25 + rnd.random() * .3)
            drop = .5 + rnd.random() * .5
            rbox(a, (x, y0 + math.cos(drop) * L * .5, z - math.sin(drop) * L * .5), (size, L, size * 1.4), (-drop, 0, 0), key)


def gabled_roof_remnant(a, x0, x1, y0, y1, zeave, ridge, cover, rnd, tile='tile', rafters=7, keep=1.0, oh=.03, rk='timber_c'):
    """A pitched roof along x (eaves at y0/y1): rafters on both slopes from x0 to x0 + (x1 - x0) * keep, tiled over
    `cover` of that run (a ragged edge), ridge beam, the rest bare or gone."""
    xk = x0 + (x1 - x0) * keep
    ym = (y0 + y1) * .5
    half = (y1 - y0) * .5 + oh
    slope = math.atan2(ridge - zeave, half - oh)
    Ls = math.hypot(half, ridge - zeave + oh * math.tan(slope))
    # ridge beam
    rbox(a, ((x0 + xk) * .5, ym, ridge + .004), (xk - x0, .026, .03), (0, 0, 0), rk)
    if LOD[0] >= 1: rafters = max(3, rafters // 2)
    for i in range(rafters if LOD[0] < 2 else 0):
        x = x0 + .02 + (xk - x0 - .04) * i / max(1, rafters - 1)
        for side in (-1, 1):
            if rnd.random() < .12: continue
            cy = ym + side * half * .5; cz = (ridge + zeave - oh * math.tan(slope)) * .5
            rbox(a, (x, cy, cz), (.034, Ls, .04), (-side * slope, 0, 0), rk)   # pass 3: heavy rafters, not matchsticks
    # tiles: courses laid down each slope (each course a little steeper than the roof, so its lower edge stands
    # proud of the one below: shingle lines), ragged far edge near xc, a few holes showing the battens
    xc = x0 + (xk - x0) * cover
    for side in (-1, 1):
        n = 6 if LOD[0] == 0 else (3 if LOD[0] == 1 else 2)   # ruins overhaul: fewer, deeper courses
        for j in range(n):
            t0, t1 = j / n, (j + 1) / n
            xa = x0 - oh
            xb = xc + (rnd.random() - .5) * .14 * (xk - x0) - j * .004 * (xk - x0)
            s0, s1 = t0 * Ls, t1 * Ls
            cy = ym + side * (s0 + s1) * .5 * math.cos(slope)
            cz = ridge + .022 - (s0 + s1) * .5 * math.sin(slope)
            if xb - xa < .02: continue
            key = tile if rnd.random() < .85 else tile + '_d' if tile + '_d' in PAL else tile
            hole = False   # pass 3 (calm): the roof's damage is one big hole past `cover`, not a speckle of gaps
            if hole:   # a gap in the course: two pieces with battens showing between
                xm = xa + (xb - xa) * (.3 + rnd.random() * .4); g = .03 + rnd.random() * .05
                for (p0, p1) in ((xa, xm - g * .5), (xm + g * .5, xb)):
                    if p1 - p0 > .015:
                        rbox(a, ((p0 + p1) * .5, cy, cz), (p1 - p0, (s1 - s0) * 1.08, .018), (-side * (slope + .07), 0, 0), key)
                rbox(a, (xm, cy, cz - .006), (g + .02, .006, .006), (-side * slope, 0, 0), 'timber')
            else:
                rbox(a, ((xa + xb) * .5, cy, cz), (xb - xa, (s1 - s0) * 1.08, .018), (-side * (slope + .07), 0, 0), key)
    # ridge capping over the tiled part
    nr = 0   # ruins overhaul: no ridge capping (sub-pixel at game distance)
    for i in range(nr):
        x = x0 - oh + (xc - x0 + oh) * (i + .5) / nr
        if x > xc - .03 and rnd.random() < .5: continue
        a.cyl((x - .022, ym, ridge + .03), 'x', .016, .016, .046, tile, segs=6, bevel=0)


def sag_slab(a, cx, cy, sx, sy, z, thick, key, sag=.04, toward=(1, 1), belly=.25, tilt=0.):
    """Ruins pass 2 (2026-12-22, coordinator: "floors should sag"): a floor slab as a grid, its top and underside bowed
    down toward one corner (toward: the signs of the corner that lost its support) and a little in the middle, so a
    surviving floor droops into the collapse instead of staying a ruler-flat box."""
    N = {0: 4, 1: 2}.get(LOD[0], 1)
    bm = a.bm
    def zoff(u, v):
        fu = max(0., (u * toward[0] + 1) * .5) ** 2.2 if toward[0] else 1.
        fv = max(0., (v * toward[1] + 1) * .5) ** 2.2 if toward[1] else 1.
        return -sag * (fu * fv + belly * (1 - u * u) * (1 - v * v)) + tilt * u
    top, bot = [], []
    for i in range(N + 1):
        rt, rb_ = [], []
        for j in range(N + 1):
            u, v = i / N * 2 - 1, j / N * 2 - 1
            x, y = cx + u * sx * .5, cy + v * sy * .5
            dz = zoff(u, v)
            rt.append(bm.verts.new((x, y, z + thick * .5 + dz))); rb_.append(bm.verts.new((x, y, z - thick * .5 + dz)))
        top.append(rt); bot.append(rb_)
    faces = []
    for i in range(N):
        for j in range(N):
            faces.append(bm.faces.new((top[i][j], top[i + 1][j], top[i + 1][j + 1], top[i][j + 1])))
            faces.append(bm.faces.new((bot[i][j], bot[i][j + 1], bot[i + 1][j + 1], bot[i + 1][j])))
    for k in range(N):
        for (A, B) in (((top[k][0], top[k + 1][0]), (bot[k][0], bot[k + 1][0])), ((top[k + 1][N], top[k][N]), (bot[k + 1][N], bot[k][N])),
                       ((top[0][k + 1], top[0][k]), (bot[0][k + 1], bot[0][k])), ((top[N][k], top[N][k + 1]), (bot[N][k], bot[N][k + 1]))):
            faces.append(bm.faces.new((A[0], A[1], B[1], B[0])))
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    a._tag(faces, key)
    return faces


def fallen_rafters(a, x0, x1, ytop, ztop, ybot, zbot, n, rnd, key='char'):
    """Rafters snapped at the eave, their other end down in the rubble at a steep angle (a roof fallen in)."""
    if LOD[0] >= 2: n = 0
    elif LOD[0] == 1: n = max(1, n // 2)
    for i in range(n):
        x = x0 + (x1 - x0) * (i + .5) / n + (rnd.random() - .5) * .05
        xb = x + (rnd.random() - .5) * .12
        a.beam((x, ytop, ztop), (xb, ybot + (rnd.random() - .5) * .08, zbot + rnd.random() * .04), .021, key, segs=4)


def scatter_tiles(a, x, y, rx, ry, n, rnd, key='tile'):
    """Loose roof tiles and slates thrown onto the ground around a ruin (small dark plates, a few strong flecks).
    Ruins pass 3: retired (confetti at tactical zoom); kept as a no-op for the kit's call sites."""
    return
    for k in range(n):
        ang = rnd.random() * math.tau; d = .55 + rnd.random() * .45
        rbox(a, (x + math.cos(ang) * rx * d, y + math.sin(ang) * ry * d, .006), (.05 + rnd.random() * .04, .035 + rnd.random() * .03, .01),
             ((rnd.random() - .5) * .3, (rnd.random() - .5) * .3, rnd.random() * 6.28), key if rnd.random() < .7 else key + '_d' if key + '_d' in PAL else key)


def quoins(a, x, y, z0, z1, ang, rnd, key='stone', size=.035):
    """Alternating stone corner blocks up a building corner (x, y)."""
    if LOD[0] >= 1: return
    z = z0; k = 0
    while z + size * .6 < z1:
        long_ = size * (1.6 if k % 2 == 0 else 1.0)
        rbox(a, (x, y, z + size * .45), (long_ if k % 2 == 0 else size, size if k % 2 == 0 else long_, size * .9), (0, 0, ang), key)
        z += size; k += 1


# ------------------------------------------------------------------ the ruin kit
def ruin_house(name, seed, style):
    """A two-storey town house bombed out: style 'brick' (red brick, stone trim, tiled roof, gable chimney),
    'plaster' (rendered walls with brick showing where it fell off, slate), 'corner' (a corner shop: yellow brick, a
    shopfront, more collapse), 'timber' (timber-framed upper storey), 'dark' (dark brick, slate).
    Ruins overhaul (2026-12-22, user: "very detailed but very blocky ... scaled better to the game"): authored at a true
    10 m frontage (the renderer draws it about .4 units across): 3 m storeys, 2.2 m doors and 1.5 m windows, so doors
    and windows read at soldier scale (a 1.75 m soldier is .07 units). Organic break lines, faceted rubble, a
    collapsed first floor hanging into the rubble, soot plumes over the windows; frames, shutters, quoins and
    floorboards are gone (noise at game distance)."""
    rnd = random.Random(seed)
    H = .92
    a = TownAsset(name, H, seed)
    W = D = .96
    x0, x1, y0, y1 = -W / 2, W / 2, -D / 2, D / 2
    th = .06
    eave, apex = .6, .88
    storey = eave / 2
    wall_key = {'brick': 'brk_red', 'plaster': 'plaster', 'corner': 'brk_yel', 'timber': 'plaster', 'dark': 'brk_dark'}[style]
    trim = 'stone' if style not in ('plaster', 'timber') else 'plaster2'
    alt = {'timber': ([(.62, .2, .3)], [(.3, .14, .08)], [(.45, .5, .4)], [(.72, .42, .42)]),
           'dark': ([(.22, .24, .42), (.7, .1, .08)], [(.6, .45, .5)], [(.3, .3, .28)], [(.25, .1, .06)])}.get(style)
    # a thin ground slab under a dust apron (no stone plinth: the ruin sits in its own debris, not on a box)
    a.box((0, 0, .008), (W - .02, D - .02, .016), 'stone_d', bevel=0)
    # the dust apron (pass 2 tried .8 past the plot: on paving it read as a pale puddle; the spill heaps carry it now)
    heap(a, 0, 0, .62, .6, .035, [], 0, rnd, mound_key='dust')
    gable = lambda t: eave + (apex - eave) * (1 - abs(t - .5) * 2)
    flat = lambda t: eave
    walls = []
    # ruins pass 3 (2026-12-23, user: "fresh battle damage, like Company of Heroes ... many still standing with holed
    # roofs"): a mix of states across the five styles instead of five equally gutted shells. brick: standing, a shell
    # hole in the roof and a bite out of one gable; plaster: standing, half the roof in; timber: the old partial
    # collapse; corner: the corner shop torn open; dark: reduced to two walls and the chimney stack.
    drops = {
        'brick': ([(.82, .1, .12)], [(.8, .1, .06)], [(.3, .1, .08)], [(.62, .2, .2)]),
        'plaster': ([(.78, .2, .22)], [(.2, .12, .07)], [(.65, .3, .3)], [(.6, .34, .3)]),
        'corner': ([(.78, .34, .44), (.3, .14, .14)], [(.2, .32, .36)], [(.7, .45, .42), (.15, .12, .1)], [(.5, .7, .58)]),
    }.get(style) or (alt[0], alt[1], alt[2], alt[3])
    if style == 'dark':   # two walls left: the gable with its stack and a stub of the back; front and right are down
        drops = ([(.5, .75, .5)], [(.15, .1, .06), (.78, .18, .2)], [(.75, .4, .36)], [(.5, .8, .52)])
    fprof = broken_profile(W, flat, drops[0], seed + 1)
    walls.append(('front', (x1, y1, x0, y1), fprof))
    lone = style == 'dark'   # the chimney stands alone where the gable fell
    lprof = broken_profile(D, gable, drops[1], seed + 2)
    walls.append(('left', (x0, y1, x0, y0), lprof))
    bprof = broken_profile(W, flat, drops[2], seed + 3)
    walls.append(('back', (x0, y0, x1, y0), bprof))
    rprof = broken_profile(D, gable, drops[3], seed + 4)
    walls.append(('right', (x1, y0, x1, y1), rprof))
    intact = style in ('brick', 'plaster')

    for side, (ax, ay, bx, by), prof in walls:
        L = math.hypot(bx - ax, by - ay)
        ops = []
        if side in ('front', 'back'):
            for i in range(3):
                tc = (i + .5) / 3
                hw = .075 / L
                if side == 'front' and style == 'corner' and i == 0:
                    ops.append((tc - .15 / L, .03, tc + .15 / L, .23, 'shop'))
                elif side == 'front' and i == 1 and style != 'corner':
                    ops.append((tc - .06 / L, .03, tc + .06 / L, .24, 'door'))
                else:
                    ops.append((tc - hw, .09, tc + hw, .24, 'win'))
                ops.append((tc - hw, storey + .07, tc + hw, storey + .22, 'win'))
        else:
            ops.append((.3 - .065 / L, storey + .07, .3 + .065 / L, storey + .21, 'win'))
            ops.append((.7 - .065 / L, .09, .7 + .065 / L, .23, 'win'))
            if side == 'left' and style != 'corner':
                ops.append((.5 - .045 / L, eave + .05, .5 + .045 / L, eave + .15, 'win'))   # attic window in the gable
        cuts = [(t0, z0, t1, z1) for (t0, z0, t1, z1, k) in ops]
        lean = 0. if intact else {'right': .07, 'front': .025}.get(side, 0.)   # ruins pass 2: the walls by the collapse tip outward
        ux, uy, nx, ny, L = wall(a, ax, ay, bx, by, th, prof, cuts, wall_key, seed=seed, lean=lean)
        a.breaks.append((min(ax, bx), max(ax, bx), min(ay, by), max(ay, by), (lambda pp, prof=prof, ax=ax, ay=ay, ux=ux, uy=uy, L=L: profile_z(prof, max(0., min(1., ((pp.x - ax) * ux + (pp.y - ay) * uy) / L))))))
        ang = math.atan2(uy, ux)
        for (t0, z0, t1, z1, k) in ops:
            top = min(profile_z(prof, t0), profile_z(prof, t1), profile_z(prof, (t0 + t1) * .5))
            if top < z1 + .03: continue
            if k == 'win':
                window(a, ux, uy, nx, ny, ax, ay, t0, t1, z0, z1, L, th, sill=trim, rnd=rnd, lintel=trim)
            elif k == 'door':
                window(a, ux, uy, nx, ny, ax, ay, t0, t1, z0, z1, L, th, sill=None, rnd=rnd, lintel=trim)
                if LOD[0] < 2:   # the door leaf hanging open
                    rbox(a, (ax + ux * (t0 * L + .03) + nx * .05, ay + uy * (t0 * L + .03) + ny * .05, (z0 + z1) * .5), ((t1 - t0) * L * .9, .014, z1 - z0 - .015), (0, 0, ang + 1.1), 'frame_g' if style == 'plaster' else 'timber')
            elif k == 'shop':
                P = lambda s, o, z: (ax + ux * s + nx * o, ay + uy * s + ny * o, z)
                sm = (t0 + t1) * .5 * L
                rbox(a, P(sm, th * .55, z1 + .02), ((t1 - t0) * L + .04, th * .5, .045), (0, 0, ang), 'stone')   # fascia
                if LOD[0] < 2:
                    rbox(a, P(sm, th + .09, .08), ((t1 - t0) * L * .9, .16, .014), (.9, 0, ang), 'metal_r')   # fallen awning
                a.scorch.append((P(sm, th * .5, z1 + .08), .2, .5))
        # timber framing on the upper storey: rails and studs a little proud of the render
        if style == 'timber' and LOD[0] < 2:
            off = th * .5 + .006
            P = lambda s, z: (ax + ux * s + nx * off, ay + uy * s + ny * off, z)
            n = 7
            for i in range(n):
                t0, t1 = i / n, (i + 1) / n
                zt = profile_z(prof, (t0 + t1) * .5)
                if zt > storey + .03:
                    rbox(a, P((t0 + t1) * .5 * L, storey + .012), ((t1 - t0) * L + .002, .02, .03), (0, 0, ang), 'timber_c')
                if side in ('front', 'back') and zt > eave - .015:
                    rbox(a, P((t0 + t1) * .5 * L, eave - .016), ((t1 - t0) * L + .002, .02, .03), (0, 0, ang), 'timber_c')
            s = .03
            while s < L - .01:
                t = s / L
                zt = profile_z(prof, t)
                if side in ('front', 'back'): zt = min(zt, eave - .03)
                blocked = any(t0 - .02 <= t <= t1 + .02 and z1 > storey for (t0, z0, t1, z1, kk) in ops)
                if zt > storey + .07 and not blocked:
                    hgt = zt - storey - .02
                    rbox(a, P(s, storey + .02 + hgt * .5), (.024, .02, hgt), (0, 0, ang), 'timber_c')
                s += .15
        # a stone string course between the storeys where the wall still stands
        if style not in ('plaster', 'timber') and LOD[0] < 2:
            n = 6
            for i in range(n):
                t0, t1 = i / n, (i + 1) / n
                if profile_z(prof, (t0 + t1) * .5) < storey + .05: continue
                sm = (t0 + t1) * .5 * L
                rbox(a, (ax + ux * sm + nx * th * .55, ay + uy * sm + ny * th * .55, storey + .012), ((t1 - t0) * L + .002, .024, .024), (0, 0, ang), trim)
        # plaster: big patches where the render fell off and shows brick (pass 3: one calm patch, not three)
        if style == 'plaster' and LOD[0] < 2:
            for i in range(1):
                tc = rnd.random() * .7 + .15; zc = .1 + rnd.random() * .35
                if profile_z(prof, tc) < zc + .1: continue
                w = .1 + rnd.random() * .1
                rbox(a, (ax + ux * tc * L + nx * (th * .5 + .001), ay + uy * tc * L + ny * (th * .5 + .001), zc), (w, .003, w * .6), (0, 0, ang), 'brk_red')
    # chimney on the left gable
    if style != 'corner':
        cz = apex + .07
        z0c = .02 if lone else .3   # ruins pass 2: a full-height stack standing on its own where the gable fell
        a.box((x0 + .03, .12, (cz + z0c) * .5), (.11 if lone else .1, .16 if lone else .15, cz - z0c), 'brk_dark' if lone else wall_key, bevel=.004)
        a.box((x0 + .03, .12, cz + .012), (.13, .18, .024), trim, bevel=.003)
    # the first floor: a few heavy joists over the surviving left part; the right part's floor has collapsed and hangs
    # down into the rubble as a tilted slab
    roofk = 'slate' if style in ('plaster', 'dark') else 'tile'
    rk = 'char' if style in ('timber', 'dark', 'corner') else 'timber_c'
    mound = {'brick': 'rub_brick', 'plaster': 'dust', 'corner': 'rub_yel', 'timber': 'dust', 'dark': 'rub_brick'}[style]
    if intact:
        # ruins pass 3: the house still stands. Its floor holds (no hanging slab, no joist comb); the roof is whole but
        # for a shell hole near the right gable (bare heavy rafters showing), or half fallen in on the plaster house
        cover, keep = (.74, .96) if style == 'brick' else (.5, .66)
        gabled_roof_remnant(a, x0 + th * .5, x1 - th * .5, y0, y1, eave, apex, cover=cover, rnd=rnd,
                            tile=roofk, rafters=4, keep=keep, rk=rk)
        sag_slab(a, 0, 0, W - th * 2, D - th * 2, storey - .002, .02, 'char', sag=.03 if style == 'brick' else .08, toward=(1, 0), belly=.3)
        xk = x0 + th * .5 + (W - th) * keep
        if style == 'plaster':   # the fallen half: two heavy charred rafters down into the rubble, one tiled slab slid in
            fallen_rafters(a, xk + .04, x1 - .08, y1 - .03, eave - .02, .05, .12, 2, rnd, 'char')
            rbox(a, ((xk + x1) * .5, .1, eave * .55), (x1 - xk - .02, .42, .022), (.7, -.2, .1), roofk)
        # one rubble mass: the hole's debris inside, and a calm slope spilling out where the gable was hit
        # (review of p5: piles merged into the building, burying the wall bases and pouring out of the breach)
        heap(a, .22, 0, .3, .4, .16 if style == 'plaster' else .1, [wall_key, roofk], 10, rnd, beams=1 if style == 'plaster' else 0, beam_key='char', mound_key=mound)
        heap(a, .42, .44, .26, .16, .09, [wall_key], 6, rnd, mound_key=mound)   # straddles the front wall under the hit
        a.scorch.append(((.3, .1, eave), .3, .35))
        return a
    joists(a, x0 + th, x1 - th, y0 + th * .5, y1 - th * .5, storey - .015, 4, rnd, broken=((.0, .5),), size=.034)
    if style not in ('corner', 'dark'):   # the floor that held, sagging toward the collapse (ruins pass 2)
        sag_slab(a, x0 + .22, 0, .4, D - th * 2, storey - .002, .02, 'char', sag=.07, toward=(1, 0), belly=.3)
    rbox(a, (.16, .02, storey * .55), (.42, .58, .026), (.0, .62, .15), 'char')        # the floor that fell
    if style == 'timber':
        cover, keep = .42, .6
        gabled_roof_remnant(a, x0 + th * .5, x1 - th * .5, y0, y1, eave, apex, cover=cover, rnd=rnd, tile=roofk, rafters=4, keep=keep, rk=rk)
        xk = x0 + th * .5 + (W - th) * keep
        # ruins pass 3: past the kept roof two or three heavy charred rafters lie down into the house (was seven thin ones)
        fallen_rafters(a, xk + .02, x1 - .06, y1 - .03, eave - .02, .05, .1, 2, rnd, rk)
        rbox(a, ((xk + x1) * .5, .1, eave * .5), (x1 - xk - .02, .42, .022), (.75, -.2, .1), roofk)
    else:
        fallen_rafters(a, x0 + .15, x1 - .15, y1 - .03, eave - .05, 0, .1, 2, rnd, rk)
    # rubble MASSES (pass 3, user: "heavy rubble masses, not confetti"): one big sloped pile filling the collapse and
    # spilling out through the broken front into the street, one smaller slope at the foot of the right wall; big
    # chunks embedded in the slopes, no loose tiles thrown about
    heavy = style in ('corner', 'dark')
    # (review of p5: the piles start inside the footprint, bury the wall bases and pour out through the breaches;
    # highest where the right gable and the front fell)
    heap(a, .2, .05, .44 if heavy else .38, .46 if heavy else .4, .28 if heavy else .22, [wall_key, roofk, wall_key, 'char'], 16, rnd, beams=1, beam_key='char', mound_key=mound)
    heap(a, .3, .5, .42, .2, .14, [wall_key, wall_key, roofk], 8, rnd, mound_key=mound)   # out through the broken front
    heap(a, .52, .2, .14, .38, .13, [wall_key], 4, rnd, mound_key=mound)   # over the foot of the right gable
    heap(a, -.2, -.36, .3, .12, .06, [wall_key], 2, rnd, mound_key=mound)   # a low drift burying the back wall's base
    a.scorch.append(((.2, -.05, 0), .45, .32))
    return a


def rubble_mound(name, seed, flavour):
    """A collapsed building as a mound: brick, tile, plaster and timber (flavour 'brick') or concrete slabs with
    rebar (flavour 'concrete'), with a stub of wall and a fallen roof section."""
    rnd = random.Random(seed)
    H = .42
    a = TownAsset(name, H, seed)
    if flavour == 'brick':
        keys = ['brk_red', 'brk_red', 'tile', 'plaster', 'rub_a', 'brk_dark', 'timber_c', 'tile_d']
        heap(a, -.05, 0, .46, .4, .26, keys, 120, rnd, chunk=(.018, .05), beams=7, mound_key='rub_brick')
        heap(a, .3, .25, .2, .16, .12, keys, 26, rnd, beams=2, mound_key='rub_brick')
        heap(a, -.32, -.28, .16, .14, .08, keys, 16, rnd, mound_key='rub_brick')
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
        heap(a, 0, -.04, .44, .4, .2, keys, 100, rnd, chunk=(.018, .05), beams=10, beam_key='char', mound_key='dust')
        heap(a, -.3, .28, .16, .14, .08, keys, 18, rnd, beams=2, beam_key='char', mound_key='dust')
        a.box((-.4, -.36, .19), (.035, .035, .38), 'char', bevel=.003)
        a.box((.38, -.34, .13), (.035, .035, .26), 'char', bevel=.003)
        rbox(a, (0, -.355, .23), (.82, .03, .03), (0, .18, 0), 'char')
        a.box((.3, .3, .19), (.09, .09, .38), 'brk_red', bevel=.003)
        a.box((.3, .3, .385), (.105, .105, .015), 'stone', bevel=.002)
    else:
        keys = ['conc', 'conc_d', 'rub_a', 'rub_b', 'conc', 'plaster2']
        heap(a, 0, 0, .46, .42, .22, keys, 70, rnd, chunk=(.025, .06), beams=0, mound_key='rub_b')
        # floor slabs pancaked and tilted, with rebar sticking out
        for i in range(4):
            z = .05 + i * .045
            w, d = .5 - i * .07, .42 - i * .05
            tilt = (rnd.random() - .5) * .35; roll = (rnd.random() - .5) * .25
            cx, cy = (rnd.random() - .5) * .14, (rnd.random() - .5) * .14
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


def concrete_frame(name, seed, floors=4, wing=False):
    """A gutted mid-rise block (the metropolis). Ruins overhaul (2026-12-22, user: "the mini skyscrapers look
    ridiculous"): this was an eight-storey frame 2.4 times taller than wide (a 21 m pencil tower on an 8 m plot). It is
    now a wide, low block at a true 16 m frontage (the renderer draws it about .6 units across): `floors` storeys of
    3.2 m (H = .84 for four, .64 for three), rendered concrete facades with three window bays a side, a shopfront ground
    floor, storey bands and a parapet; one corner collapsed down to the first floor in an organic tear, slabs hanging
    into it, a rubble slope spilling out of the building, soot plumes over the burnt-out windows. wing: the three-storey
    variant also lost its back half (a lower L, more rubble)."""
    rnd = random.Random(seed)
    storey = .2
    H = .04 + floors * storey + .04
    a = TownAsset(name, H, seed)
    PAL.setdefault('interior_d', ((.27, .26, .24), CONCRETE)); PAL.setdefault('slab_burnt', ((.37, .35, .32), CONCRETE)); a.keys = list(PAL.keys())
    W = D = .96; x0, x1, y0, y1 = -W / 2, W / 2, -D / 2, D / 2
    th = .05
    a.box((0, 0, .01), (W - .02, D - .02, .02), 'conc_d', bevel=0)
    heap(a, 0, 0, .62, .62, .03, [], 0, rnd, mound_key='rub_b')
    top = lambda t: H - .02
    deep = H - .04 - storey   # the collapsed corner comes down to the first floor
    walls = [
        ('front', (x1, y1, x0, y1), [(.08, .42, deep), (.7, .12, .1)]),
        ('right', (x1, y0, x1, y1), [(.94, .46, deep * .96), (.3, .1, .12)]),
        ('back', (x0, y0, x1, y0), [(.65, .22, storey * 1.3)] + ([(.9, .5, deep * .8)] if wing else [(.95, .1, .1)])),
        ('left', (x0, y1, x0, y0), [(.35, .16, storey * .9)] + ([(.95, .3, storey * 1.6)] if wing else [])),
    ]
    for side, (ax, ay, bx, by), drops in walls:
        L = math.hypot(bx - ax, by - ay)
        # ruins pass 2 (coordinator: "irregular bites, not straight cuts"): shallow bites all along the parapet line
        br = random.Random(seed * 7 + len(side))
        drops = list(drops) + [(br.random(), .05 + br.random() * .07, .035 + br.random() * .07) for _ in range(5)]
        prof = organic_profile(L, top, drops, seed + len(side), rough=.06, step=.025, teeth=.3)
        ops = []
        for f in range(floors):
            z = .04 + f * storey
            for b in range(3):
                tc = (b + .5) / 3
                if f == 0:
                    if side in ('front', 'back') or b == 1: ops.append((tc - .11 / L, z + .02, tc + .11 / L, z + storey - .05))
                    continue
                ops.append((tc - .085 / L, z + .06, tc + .085 / L, z + storey - .04))
        lean = {'right': .05, 'front': .02}.get(side, 0.)   # the facades either side of the collapse tip outward
        ux, uy, nx, ny, L = wall(a, ax, ay, bx, by, th, prof, ops, 'plaster' if side in ('front', 'left') else 'conc', inner_key='interior_d', seed=seed, lean=lean)
        # a darker shopfront band along the ground floor (fascia), so the block has a base, not a box on the grass
        if LOD[0] < 2:
            for i in range(4):
                t0, t1 = i / 4, (i + 1) / 4
                if profile_z(prof, (t0 + t1) * .5) < storey: continue
                sm = (t0 + t1) * .5 * L
                rbox(a, (ax + ux * sm + nx * th * .62, ay + uy * sm + ny * th * .62, .04 + storey - .03), ((t1 - t0) * L + .002, .02, .035), (0, 0, math.atan2(uy, ux)), 'stone_d')
        a.breaks.append((min(ax, bx), max(ax, bx), min(ay, by), max(ay, by), (lambda pp, prof=prof, ax=ax, ay=ay, ux=ux, uy=uy, L=L: profile_z(prof, max(0., min(1., ((pp.x - ax) * ux + (pp.y - ay) * uy) / L))))))
        ang = math.atan2(uy, ux)
        P = lambda s, o, z: (ax + ux * s + nx * o, ay + uy * s + ny * o, z)
        # storey bands and the parapet coping where the wall still stands
        if LOD[0] < 2:
            n = 6
            for f in range(1, floors + 1):
                z = .04 + f * storey - .006
                for i in range(n):
                    t0, t1 = i / n, (i + 1) / n
                    if profile_z(prof, (t0 + t1) * .5) < z + .015: continue
                    rbox(a, P((t0 + t1) * .5 * L, th * .6, z), ((t1 - t0) * L + .002, .026, .028 if f < floors else .04), (0, 0, ang), 'conc_d' if f < floors else 'stone')
        # soot above the burnt-out windows that still stand
        for (t0, z0, t1, z1) in ops:
            if profile_z(prof, (t0 + t1) * .5) > z1 + .04 and rnd.random() < .35:
                a.scorch.append((P((t0 + t1) * .5 * L, th * .5, z1 + (z1 - z0) * .5), (z1 - z0) * 1.2, .45))
        # a few heavy rebar ends out of the broken tops
        if LOD[0] == 0:
            for k in range(7):
                t = rnd.random(); zt = profile_z(prof, t)
                if zt > H - .1: continue
                px, py = ax + ux * t * L, ay + uy * t * L
                a.beam((px, py, zt - .01), (px + nx * (rnd.random() - .3) * .05, py + ny * (rnd.random() - .3) * .05, zt + .05 + rnd.random() * .05), .006, 'rebar', segs=4)
    # floor slabs: whole at the first floor; above it an L that avoids the collapsed +X+Y corner, slabs hanging into it
    for f in range(1, floors + 1):   # the roof slab too (f == floors): the block is not an open box
        z = .04 + f * storey - .014
        if f < 2:
            sag_slab(a, 0, 0, W - th * 1.5, D - th * 1.5, z, .028, 'conc_d', sag=.03, toward=(1, 1), belly=.2)
            continue
        cut = .02 if f < floors - 1 else (-.12 if f < floors else -.2)
        # ruins pass 2: the slabs droop toward the lost corner (they hung from it)
        if f == floors:
            # ruins pass 2: the roof is mostly gone (from the RTS camera a whole roof slab read as a grey lid): one
            # sagging piece over the back corner, the burnt-out floors below seen through the rest
            sag_slab(a, (x0 + cut) * .5 - .04, y0 * .5 - .02, cut - x0 - th * .75 - .08, -y0 - th * .75 - .04, z, .028, 'conc_d', sag=.06, toward=(1, 1), belly=.2)
            a.scorch.append((((x0 + cut) * .5, y0 * .5, z + .02), .3, .45))
            continue
        # the burnt-out upper floors: darker slabs (soot, ash) with fallen debris lying on them
        sag_slab(a, (x0 + cut) * .5, 0 if not wing else -.12, cut - x0 - th * .75, (D - th * 1.5) if not wing else D * .7, z, .028, 'slab_burnt', sag=.05, toward=(1, 1), belly=.15)
        sag_slab(a, (cut + x1) * .5, (y0 + cut) * .5, x1 - cut - th * .75, cut - y0 - th * .75, z, .028, 'slab_burnt', sag=.07, toward=(1, 1), belly=.1)
        for k in range(4 if LOD[0] == 0 else 0):
            px, py = x0 + .1 + rnd.random() * (cut - x0 - .15), y0 + .1 + rnd.random() * (W - .2)
            rock(a, (px, py, z + .02), (.05 + rnd.random() * .05, .04 + rnd.random() * .04, .03), (0, 0, rnd.random() * 6.28), 'rub_b' if k % 2 else 'conc_d', seed=seed * 31 + f * 7 + k)
        if rnd.random() < .85:   # a slab torn at the collapse edge, hanging down into it
            t = .7 + rnd.random() * .5
            rbox(a, ((cut + x1) * .5 + .04, cut + math.cos(t) * .16, z - math.sin(t) * .16), ((x1 - cut) * .8, .32, .028), (-t, 0, (rnd.random() - .5) * .2), 'conc_d')
    # the stair core seen through the windows
    a.box((-.26, -.24, (H - .04) * .5), (.2, .18, H - .04), 'conc_d', bevel=0)
    # the rubble slope under the collapsed corner, spilling out of the building, and scorched ground
    heap(a, .28, .28, .42, .42, H * .3, ['rub_a', 'plaster', 'conc_d', 'rub_a', 'rub_b', 'conc'], 56, rnd, chunk=(.022, .048), beams=0, mound_key='rub_b')
    heap(a, .55, .05, .16, .34, .1, ['conc', 'rub_a', 'plaster2'], 12, rnd, mound_key='rub_b')
    # ruins pass 2: the collapse spills a rubble cone out across the pavement and into the street
    heap(a, .3, .7, .36, .24, .13, ['conc', 'plaster2', 'rub_b', 'conc_d', 'rub_a'], 16, rnd, chunk=(.025, .05), mound_key='rub_b')
    heap(a, .72, .32, .22, .34, .1, ['conc', 'rub_a', 'conc_d'], 10, rnd, mound_key='rub_b')
    scatter_tiles(a, .1, .1, .82, .82, 10, rnd, 'conc_d')
    if wing: heap(a, .1, -.35, .4, .2, H * .2, ['conc', 'conc_d', 'rub_b', 'plaster'], 24, rnd, chunk=(.03, .06), mound_key='rub_b')
    a.scorch.append(((.3, .3, .0), .55, .3))
    return a


def ruin_warehouse(name, seed):
    """An industrial hall bombed out (industrial, military and coastal lots): long brick walls with tall arched
    windows and pilasters, gable ends, steel roof trusses on the surviving half with a few corrugated sheets still on
    them, a loading door, a gantry beam, rubble and fallen sheets inside."""
    rnd = random.Random(seed)
    H = .5
    a = TownAsset(name, H, seed)
    W, D = .98, .96
    x0, x1, y0, y1 = -W / 2, W / 2, -D / 2, D / 2
    th = .045
    eave, apex = .3, .44
    a.box((0, 0, .012), (W + .03, D + .03, .024), 'conc_d', bevel=0)
    a.box((0, 0, .026), (W - .06, D - .06, .005), 'dust', bevel=0)
    flat = lambda t: eave
    gable = lambda t: eave + (apex - eave) * (1 - abs(t - .5) * 2)
    walls = [
        ('front', (x1, y1, x0, y1), broken_profile(W, flat, [(.2, .2, .2), (.62, .08, .06)], seed + 1)),
        ('left', (x0, y1, x0, y0), broken_profile(D, gable, [(.8, .14, .08)], seed + 2)),
        ('back', (x0, y0, x1, y0), broken_profile(W, flat, [(.82, .25, .22)], seed + 3)),
        ('right', (x1, y0, x1, y1), broken_profile(D, gable, [(.45, .6, .3)], seed + 4)),
    ]
    for side, (ax, ay, bx, by), prof in walls:
        L = math.hypot(bx - ax, by - ay)
        ops = []
        if side in ('front', 'back'):
            for i in range(5):
                tc = (i + .5) / 5
                if side == 'front' and i == 2: ops.append((tc - .1 / L, .03, tc + .1 / L, .22)); continue   # loading door
                ops.append((tc - .055 / L, .08, tc + .055 / L, .25))
        else:
            for i in range(3):
                tc = (i + .5) / 3
                ops.append((tc - .05 / L, .09, tc + .05 / L, .24))
            ops.append((.5 - .03 / L, .3, .5 + .03 / L, .37))   # gable window
        ux, uy, nx, ny, L = wall(a, ax, ay, bx, by, th, prof, ops, 'brk_dark' if side in ('left', 'right') else 'brk_red', seed=seed)
        a.breaks.append((min(ax, bx), max(ax, bx), min(ay, by), max(ay, by), (lambda pp, prof=prof, ax=ax, ay=ay, ux=ux, uy=uy, L=L: profile_z(prof, max(0., min(1., ((pp.x - ax) * ux + (pp.y - ay) * uy) / L))))))
        ang = math.atan2(uy, ux)
        if LOD[0] < 2:
            n = 6 if side in ('front', 'back') else 4
            for i in (0, n - 1):   # corner pilasters only (ruins overhaul: a pilaster every bay read as crenellations)
                t = i / (n - 1)
                zt = profile_z(prof, min(.999, max(.001, t)))
                if zt < .06: continue
                rbox(a, (ax + ux * t * L + nx * th * .6, ay + uy * t * L + ny * th * .6, zt * .5), (.035, .018, zt), (0, 0, ang), 'brk_red')
            for (t0, z0, t1, z1) in ops:
                top = min(profile_z(prof, t0), profile_z(prof, t1))
                if top < z1 + .02: continue
                sm = (t0 + t1) * .5 * L
                rbox(a, (ax + ux * sm + nx * th * .55, ay + uy * sm + ny * th * .55, z1 + .01), ((t1 - t0) * L + .02, .014, .02), (0, 0, ang), 'brk_yel')
                if z0 > .05: rbox(a, (ax + ux * sm + nx * th * .55, ay + uy * sm + ny * th * .55, z0 - .006), ((t1 - t0) * L + .02, .02, .012), (0, 0, ang), 'stone')
                if False:   # ruins overhaul: the thin steel window grid is gone (noise at game distance)
                    for k in range(3):
                        z = z0 + (z1 - z0) * (k + 1) / 4
                        rbox(a, (ax + ux * sm + nx * th * .1, ay + uy * sm + ny * th * .1, z), ((t1 - t0) * L, .004, .004), (0, 0, ang), 'dark')
                    rbox(a, (ax + ux * sm + nx * th * .1, ay + uy * sm + ny * th * .1, (z0 + z1) * .5), (.004, .004, z1 - z0), (0, 0, ang), 'dark')
    # roof trusses (spanning y) over the left half, corrugated sheets on the first three bays
    s = math.atan2(apex - eave, D / 2); Lr = math.hypot(D / 2, apex - eave)
    nt = 6 if LOD[0] < 2 else 3
    for i in range(nt):
        x = x0 + .06 + i * .085 * (6 / nt)
        for side in (-1, 1):
            rbox(a, (x, side * D / 4, (eave + apex) * .5), (.012, Lr, .016), (-side * s, 0, 0), 'dark')
        rbox(a, (x, 0, eave + .004), (.01, D - .02, .01), (0, 0, 0), 'dark')   # tie beam
        if LOD[0] == 0:
            for k in (-.25, 0, .25):
                hh = (apex - eave) * (1 - abs(k) * 2)
                rbox(a, (x, k * D, eave + hh * .5), (.006, .006, hh), (0, 0, 0), 'dark')
    for i, cover in ((0, .95), (1, .6), (2, .35)):
        if LOD[0] == 2 and i > 0: continue
        x = x0 + .06 + i * .085 + .042
        for side in (-1, 1):
            Ls = Lr * cover
            # from the ridge down the slope for Ls
            cy = side * Ls * .5 * math.cos(s); cz = apex + .012 - Ls * .5 * math.sin(s)
            rbox(a, (x, cy, cz), (.088, Ls, .006), (-side * s, 0, 0), 'sheet_g' if i % 2 else 'metal_r')
    rbox(a, (.25, 0, .26), (.03, D - .1, .03), (0, 0, 0), 'metal_r')   # gantry beam
    heap(a, .25, .05, .3, .36, .12, ['brk_red', 'brk_dark', 'rub_a', 'metal_r', 'brk_red'], 40, rnd, beams=2, beam_key='dark', mound_key='rub_brick')
    heap(a, -.05, -.4, .2, .1, .05, ['brk_red', 'rub_b'], 10, rnd, mound_key='rub_brick')
    for k in range(4 if LOD[0] < 2 else 0):
        rbox(a, (-.2 + rnd.random() * .3, -.2 + rnd.random() * .4, .03), (.09, .2, .005), ((rnd.random() - .5) * .5, (rnd.random() - .5) * .4, rnd.random() * 3), 'metal_r' if k % 2 else 'sheet_g')
    return a


def town_yard(name, seed):
    """The dressing of a town lot (the parcel round a ruined house): a low stone garden wall on the back and one side
    (broken in places), a picket fence on the front with a gate gap and fallen sections, a flagstone path, vegetable
    beds gone to seed, shrubs, and clutter (barrels, crates, a handcart, a log pile, scattered bricks). The house
    stands back-left (x -.37..13, y -.46..02 as CityRenderer.HistoricalBlock places it), so the dressing keeps to
    the edges and the front-left garden."""
    rnd = random.Random(seed)
    H = .12
    a = TownAsset(name, H, seed); a.weather = False
    PAL.setdefault('soil_bed', ((.30, .25, .19), SOIL)); PAL.setdefault('veg', ((.36, .44, .24), PLAIN))
    PAL.setdefault('shrub', ((.25, .34, .18), PLAIN)); PAL.setdefault('shrub2', ((.33, .38, .21), PLAIN))
    PAL.setdefault('flag', ((.58, .56, .51), CONCRETE)); PAL.setdefault('fence', ((.62, .57, .48), PLAIN))
    a.keys = list(PAL.keys())
    e = .48
    # garden wall: back (-y) and left (-x), dry stone with a coping, gaps where it fell (a heap of stones in the gap)
    def stone_wall(x0, y0, x1, y1, gaps):
        L = math.hypot(x1 - x0, y1 - y0); ux, uy = (x1 - x0) / L, (y1 - y0) / L
        ang = math.atan2(uy, ux)
        n = int(L / .08)
        for i in range(n):
            t = (i + .5) / n
            if any(abs(t - g) < .07 for g in gaps):
                if LOD[0] == 0:
                    for k in range(3):
                        rbox(a, (x0 + ux * t * L + (rnd.random() - .5) * .05, y0 + uy * t * L + (rnd.random() - .5) * .06, .008),
                             (.022, .018, .014), (rnd.random(), rnd.random(), rnd.random() * 6), 'stone_d')
                continue
            hgt = .042 + (rnd.random() - .5) * .008
            rbox(a, (x0 + ux * t * L, y0 + uy * t * L, hgt * .5), (L / n + .002, .026, hgt), (0, 0, ang), 'stone_d' if i % 3 else 'stone')
            if LOD[0] < 2: rbox(a, (x0 + ux * t * L, y0 + uy * t * L, hgt + .004), (L / n + .003, .032, .008), (0, 0, ang), 'stone')
    stone_wall(-e, -e, e, -e, [.78])
    stone_wall(-e, -e, -e, e, [.55])
    # front picket fence (+y), a gate gap at x -.2, a fallen section to the right
    if LOD[0] < 2:
        posts = 12
        for i in range(posts + 1):
            x = -e + 2 * e * i / posts
            if abs(x + .2) < .05: continue
            fallen = .12 < x < .32
            if fallen:
                continue
            rbox(a, (x, e, .03), (.008, .008, .06), (0, 0, 0), 'fence')
        for (xa, xb) in ((-e, -.25), (-.15, .12), (.32, e)):
            for z in (.022, .046):
                rbox(a, ((xa + xb) * .5, e - .005, z), (xb - xa, .004, .006), (0, 0, 0), 'fence')
            if LOD[0] == 0:
                np_ = int((xb - xa) / .022)
                for k in range(np_):
                    x = xa + (k + .5) * (xb - xa) / np_
                    if rnd.random() < .12: continue
                    rbox(a, (x, e - .009, .028), (.007, .003, .05 + rnd.random() * .006), (0, 0, 0), 'fence')
        # the fallen section lying in the grass, tilted
        rbox(a, (.22, e - .04, .004), (.2, .055, .004), (.1, 0, .06), 'fence')
    # flagstone path from the gate to the house door
    for k in range(6):
        y = e - .04 - k * .07
        rbox(a, (-.2 + (rnd.random() - .5) * .02, y, .002), (.06 + rnd.random() * .015, .05, .006), (0, 0, rnd.random() * .5), 'flag')
    # vegetable beds (front-left) with rows gone to seed
    for (bx, by) in ((-.38, .3), (-.38, .12)):
        rbox(a, (bx, by, .002), (.15, .13, .008), (0, 0, 0), 'soil_bed')
        if LOD[0] < 2:
            for r in range(4):
                for c in range(5 if LOD[0] == 0 else 2):
                    a.ellipsoid((bx - .055 + c * .028, by - .045 + r * .03, .01), (.012, .01, .012 + rnd.random() * .01), 'veg', segs=5, rings=3)
    # shrubs: decision 2026-12-19 (user: "fix the bush, it looks bad") the smooth ellipsoid lumps are gone; CityRenderer
    # (HistoricalBlock, Part.Shrub) instances the leaf-card shrub of build_shrubs.py at these spots. The random draws stay,
    # so the clutter below keeps its places.
    for (sx, sy, r) in ((.4, .36, .05), (.43, -.38, .06), (-.42, -.05, .045)):
        for k in range(4 if LOD[0] == 0 else 1):
            ox, oy = (rnd.random() - .5) * r, (rnd.random() - .5) * r
            rr = r * (.55 + rnd.random() * .3) if k else r * .8
            if YARD_SHRUBS: a.ellipsoid((sx + ox * (k > 0), sy + oy * (k > 0), rr * .75 + (k > 0) * r * .25), (rr, rr * .9, rr * .8), 'shrub' if (k + int(sx * 10)) % 3 else 'shrub2', segs=7 if LOD[0] == 0 else 5, rings=4 if LOD[0] == 0 else 3)
    # clutter: barrels, crates, a handcart, a log pile, bricks
    if LOD[0] < 2:
        for (x, y) in ((.38, -.2), (.42, -.14)):
            a.cyl((x, y, 0), 'z', .022, .022, .055, 'metal_r', segs=10 if LOD[0] == 0 else 6, bevel=0)
        for (x, y, s) in ((.3, -.36, .045), (.36, -.33, .035)):
            rbox(a, (x, y, s * .5), (s, s, s), (0, 0, rnd.random()), 'timber')
        # handcart tipped on its side
        rbox(a, (-.05, .33, .03), (.11, .07, .03), (0, .9, .4), 'timber')
        a.cyl((-.02, .28, .04), (0, 1, 0), .025, .025, .008, 'timber_c', segs=10, bevel=0)
        rbox(a, (-.11, .38, .012), (.12, .006, .006), (0, 0, .4), 'timber_c')
        # log pile against the side wall
        for k in range(5):
            a.cyl((-.43 + (k % 3) * .022 + (k // 3) * .011, -.34, .012 + (k // 3) * .02), 'y', .011, .011, .1, 'timber', segs=6, bevel=0)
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


KIT = [
    ('RuinHouse_A', lambda: ruin_house('RuinHouse_A', 11, 'brick')),
    ('RuinHouse_B', lambda: ruin_house('RuinHouse_B', 23, 'plaster')),
    ('RuinHouse_C', lambda: ruin_house('RuinHouse_C', 37, 'corner')),
    ('RubbleMound_A', lambda: rubble_mound('RubbleMound_A', 5, 'brick')),
    ('RubbleMound_B', lambda: rubble_mound('RubbleMound_B', 9, 'concrete')),
    ('RuinFrame_A', lambda: concrete_frame('RuinFrame_A', 3)),
    ('RuinFrame_B', lambda: concrete_frame('RuinFrame_B', 19, floors=3, wing=True)),   # ruins overhaul: the low, wide variant
    ('TownYard_A', lambda: town_yard('TownYard_A', 41)),
    ('RuinHall_A', lambda: ruin_warehouse('RuinHall_A', 53)),
    ('StreetLamp_A', lambda: street_lamp('StreetLamp_A', 61)),
    # env-art round 2: more variety
    ('RuinHouse_D', lambda: ruin_house('RuinHouse_D', 71, 'timber')),
    ('RuinHouse_E', lambda: ruin_house('RuinHouse_E', 83, 'dark')),
    ('RubbleMound_C', lambda: rubble_mound('RubbleMound_C', 13, 'timber')),
]
# also exported reflected across x as <name>_M (every LOD); the renderer picks a variant and its mirror per instance
MIRRORED = {'RuinHouse_A', 'RuinHouse_B', 'RuinHouse_C', 'RuinHouse_D', 'RuinHouse_E', 'RubbleMound_A', 'RubbleMound_C', 'RuinHall_A', 'RuinFrame_A', 'RuinFrame_B'}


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
