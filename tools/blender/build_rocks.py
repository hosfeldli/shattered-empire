# Rocks for the terrain (foliage lane, 2026-12-22): boulders, stratified outcrops and scree, replacing the single code-built
# boulder (VegetationMeshes.Boulder: one lumpy octahedron, which read as a grey blob).
#
#   RockBoulder / RockBoulderLo    a rounded, weathered erratic: a subdivided icosahedron swollen by layered noise, cut by a
#                                  few fracture planes (flat cleaved faces with crisp edges that catch the low sun)
#   RockOutcrop / RockOutcropLo    bedrock breaking the surface: three stacked, overlapping slabs, each flattened and stepped
#                                  into ledges (strata), the top one tilted; banded light and dark along the beds
#   RockScree / RockScreeLo        a spill of seven angular stones, small and sharp, for the foot of an outcrop or a slope
#
# Normals: smooth across a face's neighbours within 38 degrees, split at the fracture edges (no blob shading, no toy
# facets). Vertex colour: pale weathered tops, dark crevices and undersides (baked occlusion), bands on the outcrop beds.
# Every rock is drawn with SE/Foliage _Rock (RenderResources.Rock): the terrain's own rock photo, triplanar in world space,
# so a boulder matches the cliffs beside it. Mesh frame: Unity space, y up, about 1 across; the ground line is y = 0 and
# each rock reaches .18 of its height below it, so it sits IN the ground on a slope instead of on it.
# Format SEM1 (ModelLibrary.Decode). Triangles are written so they face outward after the decoder's winding flip.
#
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_rocks.py -- <models dir>
import sys, os, math, random, struct

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = os.path.abspath(args[0]) if args else os.path.join(os.getcwd(), 'out')
ROCK = 4   # SurfaceKind.Rock (InstancedLit fallback); SE/Foliage _Rock ignores it


def norm(v):
    l = math.sqrt(sum(x * x for x in v)) or 1
    return tuple(x / l for x in v)
def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def add(a, b): return tuple(x + y for x, y in zip(a, b))
def mul(a, s): return tuple(x * s for x in a)
def dot(a, b): return sum(x * y for x, y in zip(a, b))
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def icosphere(level):
    t = (1 + 5 ** .5) / 2
    v = [norm(p) for p in [(-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t), (0, -1, -t), (0, 1, -t),
                           (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1)]]
    f = [(0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
         (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1)]
    for _ in range(level):
        cache, nf = {}, []
        def mid(a, b):
            k = (min(a, b), max(a, b))
            if k not in cache: v.append(norm(mul(add(v[a], v[b]), .5))); cache[k] = len(v) - 1
            return cache[k]
        for a, b, c in f:
            ab, bc, ca = mid(a, b), mid(b, c), mid(c, a)
            nf += [(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]
        f = nf
    return v, f


class Noise:
    def __init__(self, seed, octaves=4):
        r = random.Random(seed)
        self.w = [(norm((r.gauss(0, 1), r.gauss(0, 1), r.gauss(0, 1))), r.uniform(0, 6.28), 1.7 * 2.1 ** k, .55 ** k)
                  for k in range(octaves) for _ in range(3)]
    def __call__(self, d):
        return sum(math.sin(dot(d, w) * f + ph) * a for w, ph, f, a in self.w) / 3


class Rock:
    def __init__(self, name): self.name, self.tris = name, []   # (p0, p1, p2, c0, c1, c2) with outward winding

    def add_solid(self, verts, faces, cols):
        cen = mul(tuple(sum(p[k] for p in verts) for k in range(3)), 1 / len(verts))
        for a, b, c in faces:
            pa, pb, pc = verts[a], verts[b], verts[c]
            n = cross(sub(pb, pa), sub(pc, pa))
            fc = mul(add(add(pa, pb), pc), 1 / 3)
            if dot(n, sub(fc, cen)) < 0: b, c = c, b; pb, pc = pc, pb
            if dot(n, n) < 1e-14: continue
            self.tris.append((pa, pb, pc, cols[a], cols[b], cols[c]))

    def write(self):
        # per-corner normals: the face normals of the vertex's faces within 38 degrees of this face (crisp fracture edges)
        fn = [norm(cross(sub(t[1], t[0]), sub(t[2], t[0]))) for t in self.tris]
        by = {}
        key = lambda p: (round(p[0], 5), round(p[1], 5), round(p[2], 5))
        for k, t in enumerate(self.tris):
            for p in t[:3]: by.setdefault(key(p), []).append(k)
        lim = math.cos(math.radians(38))
        pos, nrm, col, idx = [], [], [], []
        for k, t in enumerate(self.tris):
            corner = []
            for j in range(3):
                s = (0., 0., 0.)
                for o in by[key(t[j])]:
                    if dot(fn[o], fn[k]) >= lim: s = add(s, fn[o])
                pos.append(t[j]); nrm.append(norm(s)); col.append(t[3 + j]); corner.append(len(pos) - 1)
            # outward winding here; the decoder swaps the 2nd and 3rd index, so write them swapped
            idx += [corner[0], corner[2], corner[1]]
        os.makedirs(OUT, exist_ok=True)
        with open(os.path.join(OUT, self.name + '.bytes'), 'wb') as fh:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(pos), len(idx)))
            for p in pos: fh.write(struct.pack('<3f', *p))
            for n in nrm: fh.write(struct.pack('<3f', *n))
            for c in col: fh.write(struct.pack('<4B', c[0], c[1], c[2], 255))
            for _ in pos: fh.write(struct.pack('<f', float(ROCK)))
            for _ in pos: fh.write(struct.pack('<2f', 0., 0.))
            fh.write(struct.pack('<%dI' % len(idx), *idx))
        print('[se] %-16s %5d verts %4d tris' % (self.name, len(pos), len(idx) // 3))


def stone(level, seed, size, centre=(0, 0, 0), squash=.62, lump=.20, cuts=4, terraces=0, tilt=(0, 0), sink=.18, bands=False):
    """One rock: unit icosphere -> noise swell -> squash -> fracture planes -> ledges -> buried base; returns verts, faces, colours."""
    r = random.Random(seed)
    nz = Noise(seed)
    v, f = icosphere(level)
    planes = []
    for k in range(cuts):
        a, el = r.uniform(0, math.tau), r.uniform(-.15, 1.0)
        n = (math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el))
        planes.append((n, r.uniform(.30, .42)))
    out, shade = [], []
    for d in v:
        q = mul(d, .5 * (1 + nz(d) * lump))
        q = (q[0], q[1] * squash, q[2])
        for n, c in planes:
            over = dot(q, n) - c * (squash if abs(n[1]) > .7 else 1)
            if over > 0: q = sub(q, mul(n, over))
        if terraces:
            step = squash / terraces
            y = q[1] + .5 * squash
            q = (q[0] * (1 - .05 * math.sin(y / step * math.pi * 2)), (math.floor(y / step) + .5 + .5 * math.tanh(4 * (y / step - math.floor(y / step) - .5))) * step - .5 * squash, q[2])
        out.append(q)
    ys = [q[1] for q in out]; y0, y1 = min(ys), max(ys); h = y1 - y0
    ca, sa, cb, sb = math.cos(tilt[0]), math.sin(tilt[0]), math.cos(tilt[1]), math.sin(tilt[1])
    verts, cols = [], []
    for q, d in zip(out, v):
        y = q[1] - y0 - h * sink                     # the ground line at y = 0, sink * h buried
        x, z = q[0], q[2]
        y, z = y * ca - z * sa, y * sa + z * ca      # tilt (bedding dip)
        x, y = x * cb - y * sb, x * sb + y * cb
        verts.append(add(mul((x, y, z), size), centre))
        rr = math.sqrt(q[0] ** 2 + (q[1] / squash) ** 2 + q[2] ** 2)
        crevice = max(0, min(1, (.5 - rr) * 6 + .5))  # pressed-in points (cuts, ledges' backs) darker
        up = (q[1] - y0) / max(h, 1e-6)
        k = .62 + .30 * up - .16 * crevice + (nz(mul(d, 3.1)) * .06)
        if bands: k *= .90 + .14 * math.sin((q[1] - y0) / max(h, 1e-6) * 9.4 + nz(d) * 1.5)
        cols.append(tuple(int(255 * max(0, min(1, ch * k))) for ch in (.95, .93, .89)))
    return verts, f, cols


def boulder(name, level, seed=3):
    m = Rock(name)
    m.add_solid(*stone(level, seed, 1.0, squash=.66, lump=.24, cuts=4))
    return m


def bed(m, centre, radius, y0, h, sides, seed, dip=(0., 0.), last=False, stretch=1.0, turn=0.):
    """One stratum: an irregular polygon prism with a weathered, rounded top edge, its sides jagged by vertical joints."""
    r = random.Random(seed)
    nz = Noise(seed, 3)
    rad = [radius * (1 + .45 * nz((math.cos(k / sides * math.tau), 0, math.sin(k / sides * math.tau))) + r.uniform(-.06, .06)) for k in range(sides)]
    rings = [(0., 1.0, .90), (.78, .98, .96), (1.0, .86, 1.04)]   # (height fraction, radius fraction, shade)
    verts, cols, faces = [], [], []
    def tiltp(x, y, z): return (x, y + x * dip[0] + z * dip[1], z)
    for hf, rf, sh in rings:
        for k in range(sides):
            a = k / sides * math.tau
            lx, lz = math.cos(a) * rad[k] * rf * stretch, math.sin(a) * rad[k] * rf / stretch
            x, z = centre[0] + lx * math.cos(turn) - lz * math.sin(turn), centre[2] + lx * math.sin(turn) + lz * math.cos(turn)
            verts.append(tiltp(x, y0 + h * hf * (1 + .12 * r.uniform(-1, 1) * (hf > .9)), z))
            k2 = sh * (.86 + .14 * r.random())
            cols.append(tuple(int(255 * max(0, min(1, ch * k2))) for ch in (.95, .93, .89)))
    top = len(verts); verts.append(tiltp(centre[0], y0 + h * (1.04 if last else 1.0), centre[2])); cols.append((246, 240, 230))
    for ring in range(2):
        for k in range(sides):
            a0, a1 = ring * sides + k, ring * sides + (k + 1) % sides
            b0, b1 = a0 + sides, a1 + sides
            faces += [(a0, b0, a1), (a1, b0, b1)]
    for k in range(sides): faces.append((2 * sides + k, top, 2 * sides + (k + 1) % sides))
    m.add_solid(verts, faces, cols)


def outcrop(name, level, seed=21):
    """Bedrock breaking the surface: two stacks of strata, each bed smaller and offset, the beds dipping together."""
    m = Rock(name)
    r = random.Random(seed)
    sides = 11 if level >= 2 else 7
    dip = (.22, .08)
    for st, (cx, cz, base, beds) in enumerate(((0, 0, .50, 4 if level >= 2 else 3), (.34, -.22, .30, 3 if level >= 2 else 2))):
        y = -.16
        for k in range(beds):
            h = r.uniform(.12, .19)
            rad = base * (1 - .17 * k) * r.uniform(.92, 1.05)
            off = (cx + r.uniform(-.05, .05) * k, 0, cz + r.uniform(-.05, .05) * k)
            bed(m, off, rad, y, h, sides, seed + st * 31 + k * 7, dip, last=(k == beds - 1), stretch=1.45 - .1 * st, turn=.5 + st * .9 + k * .12)
            y += h * .94
    return m


def scree(name, level, seed=40):
    m = Rock(name)
    r = random.Random(seed)
    for k in range(7):
        a, d = r.uniform(0, math.tau), r.uniform(0, .42) ** .8
        c = (math.cos(a) * d, 0, math.sin(a) * d)
        sz = r.uniform(.14, .30) * (1.25 - d)
        m.add_solid(*stone(level, seed + k * 13, sz, centre=c, squash=r.uniform(.5, .8), lump=.12, cuts=5, sink=.3))
    return m


boulder('RockBoulder', 2).write(); boulder('RockBoulderLo', 1).write()
outcrop('RockOutcrop', 2).write(); outcrop('RockOutcropLo', 1).write()
scree('RockScree', 1).write(); scree('RockScreeLo', 0).write()

# preview: a lit render of every rock beside its Lo (with --preview <png>)
if '--preview' in args:
    import bpy
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    names = ['RockBoulder', 'RockBoulderLo', 'RockOutcrop', 'RockOutcropLo', 'RockScree', 'RockScreeLo']
    for k, nm in enumerate(names):
        data = open(os.path.join(OUT, nm + '.bytes'), 'rb').read()
        nv, ni = struct.unpack_from('<II', data, 4); o = 12
        P = [struct.unpack_from('<3f', data, o + i * 12) for i in range(nv)]; o += nv * 12
        N = [struct.unpack_from('<3f', data, o + i * 12) for i in range(nv)]; o += nv * 12
        C = [struct.unpack_from('<4B', data, o + i * 4) for i in range(nv)]; o += nv * 4 + nv * 4 + nv * 8
        I = struct.unpack_from('<%dI' % ni, data, o)
        me = bpy.data.meshes.new(nm)
        me.from_pydata([(p[0], p[2], p[1]) for p in P], [], [(I[i], I[i + 1], I[i + 2]) for i in range(0, ni, 3)])
        ca = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
        for i, c in enumerate(C): ca.data[i].color_srgb = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
        mat = bpy.data.materials.new(nm); mat.use_nodes = True
        bsdf = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
        at = mat.node_tree.nodes.new('ShaderNodeAttribute'); at.attribute_name = 'Col'
        mat.node_tree.links.new(at.outputs['Color'], bsdf.inputs['Base Color'])
        me.materials.append(mat)
        ob = bpy.data.objects.new(nm, me); ob.location = ((k // 2) * 1.6 - 1.6, (k % 2) * 1.5, 0)
        scene.collection.objects.link(ob)
    pl = bpy.data.meshes.new('ground'); pl.from_pydata([(-5, -5, 0), (5, -5, 0), (5, 5, 0), (-5, 5, 0)], [], [(0, 1, 2, 3)])
    scene.collection.objects.link(bpy.data.objects.new('ground', pl))
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 4; sun.rotation_euler = (.9, .3, .6)
    scene.collection.objects.link(sun)
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); cam.location = (0, -5.2, 4.2); cam.rotation_euler = (math.radians(50), 0, 0)
    scene.collection.objects.link(cam); scene.camera = cam
    try: scene.render.engine = 'CYCLES'
    except TypeError: pass
    scene.cycles.samples = 32; scene.render.resolution_x, scene.render.resolution_y = 1200, 700
    w = bpy.data.worlds.new('w'); scene.world = w; w.color = (.35, .38, .45)
    scene.render.filepath = os.path.abspath(args[args.index('--preview') + 1])
    bpy.ops.render.render(write_still=True)
