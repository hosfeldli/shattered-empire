# The Mire creature (2026-12-18, R7 R8 R21 R56; mockup docs/feedback/2026-12-18/blight-mockups/mire/1_creature.jpg):
# the Blight's one enemy, a hunched thing of living tar on four limbs. Built here, in Blender, and baked with its
# animation as vertex animation textures (VAT).
#   "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_mire.py -- <models dir> [--preview <png>]
#
# Design (game space: x right, y up, z forward; metres; feet on y = 0, facing +z): about 1 m at the shoulder and 1.4 m
# long (a soldier is 1.75 m). A hunched body (chest, arched back, haunch, sagging belly), a low wedge of a head with two
# ember eye slits, long clawed forelimbs with three claws each, shorter digitigrade hind limbs, seven spines along the
# back with ember cracks between them, and four belly drips that reach the ground. Parts are fused by a voxel remesh,
# relaxed, given a wet lumpy surface, then decimated:
#   LOD0 ~1,900 triangles, LOD1 ~300 triangles (the impostor beyond them is drawn by the shader: SE/MireCreature).
# Glossy black; vertex colour alpha = 1 - glow (eyes and the ember cracks glow; MireCreature.shader).
#
# Output (Resources/Models):
#   Mire0.bytes, Mire1.bytes        SEM1 (ModelLibrary): the rest pose; uv0 = (region, weight) (informational)
#   MireVat0.bytes, MireVat1.bytes  'MVT1' u32 vertices, u32 frames, u32 clips, then per clip (u32 first frame, u32 frames,
#                                   f32 fps, u32 loop), then per frame two rows of vertices x half4: object-space positions,
#                                   then normals. MireBodies.cs loads it into an RGBAHalf texture (width = vertices,
#                                   height = 2 x frames) that the shader reads by SV_VertexID.
# Clips (16 frames each): run, wade (half submerged: high paddling strides), climb (nose up, forelimbs hauling),
# rise (out of the slick: from a flat puddle to standing), slump (melting back into it), thrown (limbs flailing; the
# shader spins the body).
import bpy, bmesh, sys, os, math, struct, random
from mathutils import Vector, Matrix, noise
from mathutils.bvhtree import BVHTree

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = args[0] if args and not args[0].startswith('--') else os.path.join(os.getcwd(), 'out')
PREVIEW = args[args.index('--preview') + 1] if '--preview' in args else None
os.makedirs(OUT, exist_ok=True)

BODY, LEG, HEAD, SPINE, DRIP, EYE = range(6)
FRAMES = 16
CLIPS = [('run', 16., 1), ('wade', 12., 1), ('climb', 14., 1), ('rise', 16., 0), ('slump', 13., 0), ('thrown', 20., 1)]


def B(p):
    """Game space (x, y up, z forward) -> Blender (x, y forward, z up)."""
    return Vector((p[0], p[2], p[1]))


def G(v):
    """Blender -> game space."""
    return Vector((v.x, v.z, v.y))


class Blob:
    def __init__(self, c, r, region=BODY, leg=-1, glow=0., phase=0.):
        self.c, self.r, self.region, self.leg, self.glow, self.phase = Vector(c), Vector(r), region, leg, glow, phase

    def sd(self, p):
        q = Vector(((p.x - self.c.x) / self.r.x, (p.y - self.c.y) / self.r.y, (p.z - self.c.z) / self.r.z))
        k0 = q.length
        k1 = Vector((q.x / self.r.x, q.y / self.r.y, q.z / self.r.z)).length
        if k1 < 1e-9: return -min(self.r), 0.
        return k0 * (k0 - 1) / k1, 0.

    def weight(self, t): return 0.

    def build(self, bm, segs=28, rings=16):
        res = bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=1)
        for v in res['verts']:
            g = Vector((self.c.x + v.co.x * self.r.x, self.c.y + v.co.z * self.r.y, self.c.z + v.co.y * self.r.z))
            v.co = B(g)


class Tube:
    """Points (x, y, z, radius) in game space, root first; weights per point (root 0 .. tip 1)."""

    def __init__(self, pts, region=BODY, leg=-1, w=(0., 1.), glow=0., phase=0.):
        self.pts = [(Vector(p[:3]), p[3]) for p in pts]
        self.region, self.leg, self.w, self.glow, self.phase = region, leg, w, glow, phase
        self.segs = []
        n = len(self.pts) - 1
        for i in range(n):
            (a, ra), (b, rb) = self.pts[i], self.pts[i + 1]
            d = b - a
            self.segs.append((a, d, max(d.length_squared, 1e-12), ra, rb, i / n, (i + 1) / n))

    def weight(self, t):
        w = self.w
        if len(w) == 1: return w[0]
        f = t * (len(w) - 1)
        i = min(int(f), len(w) - 2)
        return w[i] + (w[i + 1] - w[i]) * (f - i)

    def sd(self, p):
        best, bt = 1e9, 0.
        for a, d, l2, ra, rb, t0, t1 in self.segs:
            pa = p - a
            h = max(0., min(1., pa.dot(d) / l2))
            dist = (pa - d * h).length - (ra + (rb - ra) * h)
            if dist < best: best, bt = dist, t0 + (t1 - t0) * h
        return best, bt

    def build(self, bm, segs=14, joints=True):
        for a, d, l2, ra, rb, t0, t1 in self.segs:
            ab, db = B(a), B(d)
            length = math.sqrt(l2)
            rot = Vector((0, 0, 1)).rotation_difference(db.normalized()).to_matrix().to_4x4()
            m = Matrix.Translation(ab + db * .5) @ rot
            bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs, radius1=max(ra, .003), radius2=max(rb, .002), depth=length, matrix=m)
        if joints:
            for (p, r) in self.pts[:-1]:
                res = bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=max(r, .003))
                for v in res['verts']: v.co += B(p)


# ------------------------------------------------------------------ the design
ROOTS = {0: Vector((-.20, .72, .30)), 1: Vector((.20, .72, .30)), 2: Vector((-.18, .63, -.36)), 3: Vector((.18, .63, -.36))}
LEG_PHASE = {0: 0., 3: 0., 1: math.pi, 2: math.pi}   # diagonal pairs (a trot)


def back_y(z):
    """Height of the arched back's top at z (spines stand on it)."""
    return .99 - .55 * (z - .02) ** 2


def parts():
    P = [
        Blob((0, .74, .24), (.27, .26, .33)),        # chest
        Blob((0, .80, -.04), (.25, .24, .30)),       # the arch
        Blob((0, .64, -.34), (.22, .23, .27)),       # haunch
        Blob((0, .55, .04), (.19, .15, .40)),        # sagging belly
        Blob((0, .70, .40), (.17, .15, .18)),        # neck
        Tube([(0, .69, .44, .14), (0, .61, .63, .11), (0, .53, .82, .065)], HEAD, w=(0., .6, 1.)),   # the wedge head
        Tube([(0, .52, .58, .07), (0, .47, .78, .04)], HEAD, w=(.4, 1.)),                          # the jaw
    ]
    for s in (-1, 1):
        P.append(Blob((s * .072, .625, .67), (.032, .012, .055), EYE, glow=1.))                      # ember eye slits
    for leg, s in ((0, -1), (1, 1)):                                                                # clawed forelimbs
        P.append(Tube([(s * .20, .72, .30, .09), (s * .37, .45, .42, .062), (s * .34, .11, .60, .042), (s * .34, .035, .67, .034)], LEG, leg, w=(0., .45, .9, 1.)))
        for c in (-1, 0, 1):
            P.append(Tube([(s * .34, .04, .65, .024), (s * .34 + c * .055, .004, .81, .005)], LEG, leg, w=(1., 1.)))
    for leg, s in ((2, -1), (3, 1)):                                                                # hind limbs
        P.append(Tube([(s * .18, .63, -.36, .10), (s * .31, .37, -.22, .068), (s * .29, .13, -.50, .044), (s * .29, .025, -.41, .038)], LEG, leg, w=(0., .5, .9, 1.)))
        for c in (-1, 1):
            P.append(Tube([(s * .29, .03, -.43, .022), (s * .29 + c * .04, .004, -.30, .005)], LEG, leg, w=(1., 1.)))
    for i in range(7):                                                                              # spines
        t = i / 6.
        z = .42 - t * .92
        y = back_y(z)
        L = .16 + .14 * math.sin(math.pi * (.15 + .7 * t))
        tilt = math.radians(32 + 10 * t)
        P.append(Tube([(0, y - .04, z, .048), (0, y + L * math.cos(tilt), z - L * math.sin(tilt), .004)], SPINE, w=(0., 1.), phase=t))
    for k, (x, z) in enumerate(((-.10, .16), (.12, -.04), (-.05, -.22), (.08, .32))):                # belly drips to the ground
        P.append(Tube([(x, .44, z, .034), (x * 1.05, .22, z + .01, .019), (x * 1.1, .02, z + .025, .014)], DRIP, w=(0., .6, 1.), phase=k / 4.))
    return P


def field(P, p, k=.012):
    """Soft nearest-part blend at a game-space point: region, leg, weight, glow, phase, nearest distance."""
    ds = [q.sd(p) for q in P]
    dmin = min(d for d, _ in ds)
    regw = [0.] * 6; tot = glow = 0.; legw = {}
    wsum = {}
    best = None
    for q, (d, t) in zip(P, ds):
        e = d - dmin
        if e > 6 * k: continue
        s = math.exp(-e / k)
        tot += s
        glow += s * q.glow
        regw[q.region] += s
        wsum[q.region] = wsum.get(q.region, 0.) + s * q.weight(t)
        if q.leg >= 0: legw[q.leg] = legw.get(q.leg, 0.) + s
        if best is None or d < best[0]: best = (d, q, t)
    region = max(range(6), key=lambda i: regw[i])
    weight = 0. if region in (BODY, EYE) else wsum.get(region, 0.) / max(regw[region], 1e-9)
    leg = max(legw, key=legw.get) if region == LEG and legw else -1
    return region, leg, weight, glow / tot, best[1].phase


# ------------------------------------------------------------------ mesh building (as build_horde.py)
def mesh_object(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def evaluated_bmesh(ob):
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    bm = bmesh.new(); bm.from_mesh(me)
    bpy.data.meshes.remove(me)
    return bm


def decimate(bm, target, name):
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    for _ in range(4):
        if len(bm.faces) <= target * 1.06: break
        ob = mesh_object(name, bm)
        mod = ob.modifiers.new('decimate', 'DECIMATE')
        mod.ratio = target / len(bm.faces)
        mod.use_collapse_triangulate = True
        bm.free()
        bm = evaluated_bmesh(ob)
        bpy.data.objects.remove(ob)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
    return bm


def sculpt(bm):
    """A wet, lumpy tar surface: broad swells and fine drips along the normal (the eyes and claws stay sharp)."""
    bm.normal_update()
    moves = []
    for v in bm.verts:
        g = G(v.co)
        if g.y < .06: moves.append(None); continue
        lump = noise.fractal(g * 7., 1., 2., 3, noise_basis='PERLIN_ORIGINAL')
        drip = max(0., noise.noise(Vector((g.x * 14, g.y * 3, g.z * 14)), noise_basis='PERLIN_ORIGINAL')) ** 2
        moves.append(v.normal * (lump * .012 + drip * .01))
    for v, m in zip(bm.verts, moves):
        if m is not None: v.co += m


def build_lod0(P):
    src = bmesh.new()
    for q in P: q.build(src)
    ob = mesh_object('mire_src', src)
    src.free()
    mod = ob.modifiers.new('remesh', 'REMESH')
    mod.mode = 'VOXEL'; mod.voxel_size = .016; mod.adaptivity = 0.
    bm = evaluated_bmesh(ob)
    bpy.data.objects.remove(ob)
    bmesh.ops.smooth_vert(bm, verts=bm.verts[:], factor=.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    dense = len(bm.faces)
    sculpt(bm)
    bmesh.ops.smooth_vert(bm, verts=bm.verts[:], factor=.2, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bm = decimate(bm, 1900, 'mire0')
    print('[se] mire remesh %d faces -> %d tris' % (dense, len(bm.faces)))
    return bm


# ------------------------------------------------------------------ the animation
def rot_x(p, a, pivot):
    d = p - pivot
    c, s = math.cos(a), math.sin(a)
    return pivot + Vector((d.x, d.y * c - d.z * s, d.y * s + d.z * c))


def rot_z(p, a, pivot):
    d = p - pivot
    c, s = math.cos(a), math.sin(a)
    return pivot + Vector((d.x * c - d.y * s, d.x * s + d.y * c, d.z))


def smooth(t): t = max(0., min(1., t)); return t * t * (3 - 2 * t)


def pose(p, info, clip, f):
    """Position of a rest-pose vertex p (game space) at frame f (0..15) of a clip."""
    region, leg, w, glow, phase = info
    p = Vector(p)
    loop = CLIPS[clip][2] == 1
    u = f / FRAMES if loop else f / (FRAMES - 1)
    a = 2 * math.pi * u
    name = CLIPS[clip][0]
    centre = Vector((0, .62, 0))
    if name in ('run', 'wade', 'climb', 'thrown') and region == LEG and leg >= 0:
        ph = a + LEG_PHASE[leg]
        fore = leg < 2
        if name == 'run':
            p.z += w * .24 * math.sin(ph); p.y += w * .13 * max(0., math.cos(ph))
        elif name == 'wade':
            p.z += w * .14 * math.sin(ph); p.y += w * .26 * max(0., math.cos(ph)); p.x += (1 if p.x > 0 else -1) * w * .05
        elif name == 'climb':
            if fore: p.z += w * .16 * math.sin(ph); p.y += w * .3 * max(0., math.sin(ph))
            else: p.z -= w * .14 * math.sin(ph); p.y += w * .08 * max(0., math.cos(ph))
        else:   # thrown: splayed and flailing
            side = 1 if p.x > 0 else -1
            p.x += side * w * (.22 + .08 * math.sin(2 * a + leg))
            p.y += w * (.18 + .1 * math.sin(3 * a + leg * 1.7))
            p.z += w * .16 * math.sin(2 * a + leg * 2.1)
    if region == SPINE:
        p.x += w * .025 * math.sin(2 * a + phase * 6.3); p.z -= w * .03 * (1 if name == 'run' else .5)
    if region == DRIP:
        p.z -= w * (.1 if name == 'run' else .05) * (.6 + .4 * math.sin(a + phase * 6.3))
        p.x += w * .03 * math.sin(2 * a + phase * 4)
    if region == HEAD:
        p.y += w * (.035 * math.sin(2 * a + 1) + (.07 if name == 'wade' else 0))
    if name == 'run':
        p.y += .035 * math.sin(2 * a)
        p = rot_x(p, .05 * math.sin(2 * a), centre)
    elif name == 'wade':
        p = rot_z(p, .08 * math.sin(a), centre)
        p = rot_x(p, -.1 + .04 * math.sin(2 * a), centre)
    elif name == 'climb':
        p = rot_x(p, -.95, Vector((0, .05, -.45)))
        p.y += .03 * math.sin(2 * a)
    elif name == 'thrown':
        p = rot_x(p, .35 * math.sin(a), centre)
    elif name in ('rise', 'slump'):
        e = smooth(u) if name == 'rise' else 1 - smooth(u)   # 1 standing, 0 a puddle
        ys = .05 + .95 * e
        spread = 1 + .7 * (1 - e)
        p = Vector((p.x * spread, p.y * ys - .03 * (1 - e), p.z * (1 + .25 * (1 - e))))
        if name == 'slump': p = rot_z(p, .45 * (1 - e) * (1 if phase > .5 else -1), Vector((0, 0, 0)))
        if region == LEG:   # limbs claw at the surface as it rises / sinks
            p.y += w * .08 * (1 - e) * max(0., math.sin(a * 2 + (leg or 0)))
    return p


# ------------------------------------------------------------------ bake and export
def vertex_info(bm, P):
    return [field(P, G(v.co)) for v in bm.verts]


def colours(bm, info):
    bm.normal_update()
    bvh = BVHTree.FromBMesh(bm)
    rnd = random.Random(7)
    dirs = []
    rays = 10
    for k in range(rays):
        u1, u2 = (k + rnd.random()) / rays, rnd.random()
        rr, phi = math.sqrt(u1), 2 * math.pi * u2
        dirs.append(Vector((rr * math.cos(phi), rr * math.sin(phi), math.sqrt(max(0., 1 - u1)))))
    out = []
    for v, (region, leg, w, glow, phase) in zip(bm.verts, info):
        n = v.normal if v.normal.length > 0 else Vector((0, 0, 1))
        basis = Vector((0, 0, 1)).rotation_difference(n)
        hit = 0.
        for d in dirs:
            loc, _, _, dist = bvh.ray_cast(v.co + n * .003, basis @ d, .2)
            if loc is not None and dist > .005: hit += 1 - dist / .2
        ao = hit / rays
        g = G(v.co)
        # ember cracks: thin seams over the back and flanks (and between the spines), none on the legs' lower half
        seam = (1. - abs(noise.noise(g * 11., noise_basis='PERLIN_ORIGINAL'))) ** 18
        back = max(0., min(1., (g.y - .55) / .25))
        crack = seam * back * (1. if region in (BODY, SPINE) else .3)
        spine_base = .8 if region == SPINE and w < .25 else 0.
        gl = max(glow, min(1., crack * 1.6), spine_base)
        tar = .04 + .02 * noise.noise(g * 5., noise_basis='PERLIN_ORIGINAL')
        shade = 1. - min(.8, ao * .7)
        rgb = (tar * shade, tar * .92 * shade, tar * 1.05 * shade)
        c8 = tuple(max(0, min(255, int(round(c * 255)))) for c in rgb)
        out.append(c8 + (max(0, min(255, int(round(255 * (1. - gl))))),))
    return out


def export_sem1(bm, info, cols, path):
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table(); bm.verts.index_update(); bm.normal_update()
    index = [v.index for f in bm.faces for v in f.verts]
    with open(path, 'wb') as fh:
        fh.write(b'SEM1'); fh.write(struct.pack('<II', len(bm.verts), len(index)))
        for v in bm.verts: g = G(v.co); fh.write(struct.pack('<3f', g.x, g.y, g.z))
        for v in bm.verts: n = G(v.normal); fh.write(struct.pack('<3f', n.x, n.y, n.z))
        for c in cols: fh.write(struct.pack('<4B', *c))
        for _ in bm.verts: fh.write(struct.pack('<f', 0.))
        for (region, leg, w, glow, phase) in info: fh.write(struct.pack('<2f', float(region), w))
        fh.write(struct.pack('<%dI' % len(index), *index))
    return len(bm.verts), len(index) // 3


def export_vat(bm, info, path):
    bm.verts.ensure_lookup_table()
    rest = [G(v.co) for v in bm.verts]
    work = bm.copy()
    work.verts.ensure_lookup_table()
    rows = []
    for ci in range(len(CLIPS)):
        for f in range(FRAMES):
            pos = [pose(p, inf, ci, f) for p, inf in zip(rest, info)]
            for v, p in zip(work.verts, pos): v.co = B(p)
            work.normal_update()
            nrm = [G(v.normal) for v in work.verts]
            rows.append((pos, nrm))
    work.free()
    with open(path, 'wb') as fh:
        fh.write(b'MVT1'); fh.write(struct.pack('<III', len(rest), len(rows), len(CLIPS)))
        for ci, (name, fps, loop) in enumerate(CLIPS): fh.write(struct.pack('<IIfI', ci * FRAMES, FRAMES, fps, loop))
        for pos, nrm in rows:
            fh.write(b''.join(struct.pack('<4e', p.x, p.y, p.z, 1.) for p in pos))
            fh.write(b''.join(struct.pack('<4e', n.x, n.y, n.z, 0.) for n in nrm))
    return len(rest), len(rows)


bpy.ops.wm.read_factory_settings(use_empty=True)
P = parts()
bm0 = build_lod0(P)
bm1 = decimate(bm0.copy(), 300, 'mire1')
for lod, bm in enumerate((bm0, bm1)):
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table(); bm.verts.index_update()
    info = vertex_info(bm, P)
    cols = colours(bm, info)
    v, t = export_sem1(bm, info, cols, os.path.join(OUT, 'Mire%d.bytes' % lod))
    nv, nf = export_vat(bm, info, os.path.join(OUT, 'MireVat%d.bytes' % lod))
    print('[se] Mire%d %d verts %d tris, VAT %d x %d frames' % (lod, v, t, nv, nf))

if PREVIEW:
    # a headless preview: the rest pose and a few frames side by side, Eevee, a grey ground, a soldier-height post
    scene = bpy.context.scene
    for ob in list(scene.objects): bpy.data.objects.remove(ob)
    bm0.verts.ensure_lookup_table()
    info = vertex_info(bm0, P)
    rest = [G(v.co) for v in bm0.verts]
    shots = [(None, 0), (0, 4), (1, 4), (2, 6), (4, 8), (5, 3)]
    mat = bpy.data.materials.new('tar'); mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    bsdf.inputs['Base Color'].default_value = (.02, .018, .02, 1); bsdf.inputs['Roughness'].default_value = .12
    for k, (clip, f) in enumerate(shots):
        b = bm0.copy(); b.verts.ensure_lookup_table()
        if clip is not None:
            for v, p, inf in zip(b.verts, rest, info): v.co = B(pose(p, inf, clip, f))
        ob = mesh_object('shot%d' % k, b); b.free()
        ob.location = (k * 1.4 - 3.5, 0, 0); ob.data.materials.append(mat)
        for poly in ob.data.polygons: poly.use_smooth = True
    bpy.ops.mesh.primitive_plane_add(size=30, location=(0, 0, 0))
    bpy.ops.mesh.primitive_cylinder_add(radius=.12, depth=1.75, location=(-5, .8, .875))
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(30)); sun.data.energy = 3.5
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); scene.collection.objects.link(cam)
    cam.location = (2.5, 8.5, 2.4); cam.rotation_euler = (math.radians(76), 0, math.radians(165)); scene.camera = cam
    world = bpy.data.worlds.new('w'); scene.world = world; world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == 'BACKGROUND'); bg.inputs[0].default_value = (.35, .38, .42, 1)
    for eng in ('BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE', 'CYCLES'):
        try: scene.render.engine = eng; break
        except TypeError: continue
    scene.render.resolution_x, scene.render.resolution_y = 1280, 560
    scene.render.filepath = PREVIEW
    bpy.ops.render.render(write_still=True)
    print('[se] preview', PREVIEW)
