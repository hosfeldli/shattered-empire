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
    'brk_red': ((.62, .38, .29), BRICK), 'brk_dark': ((.47, .31, .25), BRICK), 'brk_yel': ((.74, .62, .46), BRICK),
    'plaster': ((.82, .76, .64), CONCRETE), 'plaster2': ((.72, .70, .62), CONCRETE), 'plaster_in': ((.66, .61, .53), CONCRETE),
    'stone': ((.70, .67, .60), CONCRETE), 'stone_d': ((.55, .53, .49), CONCRETE),
    'tile': ((.44, .25, .2), ROOFTILE), 'tile_d': ((.35, .19, .15), ROOFTILE), 'slate': ((.33, .34, .37), ROOFTILE), 'slate_d': ((.25, .26, .29), ROOFTILE),
    'timber': ((.44, .32, .21), PLAIN), 'timber_c': ((.22, .18, .14), PLAIN), 'char': ((.15, .13, .12), PLAIN),
    'frame_w': ((.84, .82, .76), PLAIN), 'frame_g': ((.30, .42, .34), PLAIN), 'frame_b': ((.28, .34, .44), PLAIN),
    'dark': ((.08, .08, .08), PLAIN), 'glass_d': ((.14, .17, .19), GLASS),
    'conc': ((.66, .65, .61), CONCRETE), 'conc_d': ((.50, .50, .47), CONCRETE), 'rebar': ((.40, .30, .24), PLAIN),
    'rub_brick': ((.48, .38, .32), ROCK), 'rub_yel': ((.60, .52, .41), ROCK), 'rub_a': ((.56, .53, .48), ROCK), 'rub_b': ((.50, .45, .39), ROCK), 'dust': ((.47, .42, .36), SOIL),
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

    def export(self, path, ao_radius=.12, ao_rays=24, ao_strength=.70, split_angle=40):
        bm = self.bm
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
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
            for g in v.link_faces:
                if g.normal.dot(f.normal) >= cos_split: n += g.normal * max(g.calc_area(), 1e-9)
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
                        s = max(s, max(0., 1 - abs(zt(p) - p.z) / .07) * .35)
                # low-frequency drift (stains, patched masonry) and fine per-vertex jitter
                dn = _noise(p, 5.5, self.seed) - .5
                jn = _noise(p, 31, self.seed + 9) - .5
                k = shade * (1 - g - s) * (1 + dn * (.16 if not organic else .10) + jn * .06)
                warm = 1 + dn * .05
                c = (col[0] * k * warm, col[1] * k, col[2] * k / warm)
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


def _bm_to_object(bm, name):
    me = bpy.data.meshes.new(name); bm.to_mesh(me)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def wall(a, x0, y0, x1, y1, thick, profile, openings, key, inner_key='plaster_in', seed=1, cap=None):
    """A masonry wall from (x0, y0) to (x1, y1) (the outside is on the right of the run), its top following
    profile(t) for t in [0, 1] along the run (a polyline of (t, z) points), with rectangular openings
    [(t0, z0, t1, z1), ...] cut through it. Faces facing the inside take inner_key (plaster)."""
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
    vmap = {v: a.bm.verts.new(v.co) for v in rb.verts}
    out = []
    for f in rb.faces:
        try: g = a.bm.faces.new([vmap[v] for v in f.verts])
        except ValueError: continue
        d = f.normal.x * nx + f.normal.y * ny
        a._tag([g], inner_key if (d < -.7 and inner_key) else key)
        out.append(g)
    rb.free()
    for co in cutters: bpy.data.objects.remove(co)
    bpy.data.objects.remove(ob)
    return (ux, uy, nx, ny, L)


def broken_profile(L, base, drops, seed, course=.022, brick=.06, rough=.03):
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
    """Frame, sill, lintel and (sometimes) a hanging shutter in an opening cut by wall()."""
    if LOD[0] >= 1: return
    def P(s, o, z): return (x0 + ux * s + nx * o, y0 + uy * s + ny * o, z)
    s0, s1 = t0 * L, t1 * L; w = s1 - s0; sm = (s0 + s1) * .5
    ang = math.atan2(uy, ux)
    fr = .012
    def ob(c, size, key, extra=0.):
        rbox(a, c, size, (0, 0, ang + extra), key)
    # frame set slightly back in the reveal
    for s in (s0 + fr * .5, s1 - fr * .5):
        ob(P(s, thick * .15, (z0 + z1) * .5), (fr, fr * 1.6, z1 - z0), frame)
    ob(P(sm, thick * .15, z1 - fr * .5), (w, fr * 1.6, fr), frame)
    ob(P(sm, thick * .15, z0 + fr * .5), (w, fr * 1.6, fr), frame)
    ob(P(sm, thick * .15, (z0 + z1) * .5), (fr * .6, fr * 1.2, z1 - z0), frame)   # mullion
    if rnd is not None and rnd.random() < glass:   # a pane or two survives
        ob(P(sm - w * .25, thick * .1, (z0 + z1) * .5), (w * .45, .004, z1 - z0 - fr * 2), 'glass_d')
    # stone sill (protruding) and lintel
    if sill: ob(P(sm, thick * .55, z0 - .006), (w + .03, thick * .55, .012), sill)
    if lintel: ob(P(sm, thick * .52, z1 + .009), (w + .026, thick * .2, .018), lintel)
    if shutter and rnd is not None:
        side = rnd.choice((-1, 1))
        hang = rnd.random()
        s = s0 if side < 0 else s1
        tilt = (.25 + hang * .9) * side
        c = P(s - side * w * .24, thick * .5 + .03 * hang, (z0 + z1) * .5 - hang * .02)
        rbox(a, c, (w * .5, .006, (z1 - z0) * .96), (0, .15 * hang, ang + tilt), shutter)


def heap(a, x, y, rx, ry, h, keys, n, rnd, chunk=(.015, .04), beams=0, beam_key='timber_c', mound_key='dust'):
    """A rubble mound: a lumpy heightfield disc (rubble slopes, a flattish crest, lumps) in dust/brick tones, covered
    in chunks sitting on its surface (bricks, tile and plaster plates, slabs) and a few half-buried beams."""
    seed = int(abs(x) * 977 + abs(y) * 311 + rx * 53) + 3
    def hf(px, py):
        d = min(1., math.hypot((px - x) / rx, (py - y) / ry))
        base = max(0., 1 - d ** 2.2) ** .75
        lump = .62 + .76 * _noise((px * 7, py * 7, 0), 1, seed) * (.6 + .4 * _noise((px * 19, py * 19, 0), 1, seed + 1))
        return h * base * lump
    segs, rings = (16, 6) if LOD[0] == 0 else ((10, 3) if LOD[0] == 1 else (8, 2))
    n = n if LOD[0] == 0 else (n // 4 if LOD[0] == 1 else 0)
    beams = beams if LOD[0] < 2 else 0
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
        rbox(a, (px, py, hf(px, py) + size[2] * .15), size, ((rnd.random() - .5) * lie, (rnd.random() - .5) * lie, rnd.random() * 6.28), key)
    for k in range(beams):
        ang = rnd.random() * math.tau; d = rnd.random() * .55
        px, py = x + math.cos(ang) * rx * d, y + math.sin(ang) * ry * d
        L = (rx + ry) * (.3 + rnd.random() * .35)
        yaw = rnd.random() * math.tau; pitch = .08 + rnd.random() * .3
        dx, dy, dz = math.cos(yaw) * math.cos(pitch), math.sin(yaw) * math.cos(pitch), math.sin(pitch)
        z0 = hf(px, py) - .01
        rbox(a, (px + dx * L * .25, py + dy * L * .25, z0 + dz * L * .25), (L, .016, .016), (0, -pitch, yaw), beam_key)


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


def gabled_roof_remnant(a, x0, x1, y0, y1, zeave, ridge, cover, rnd, tile='tile', rafters=7, keep=1.0, oh=.03):
    """A pitched roof along x (eaves at y0/y1): rafters on both slopes from x0 to x0 + (x1 - x0) * keep, tiled over
    `cover` of that run (a ragged edge), ridge beam, the rest bare or gone."""
    xk = x0 + (x1 - x0) * keep
    ym = (y0 + y1) * .5
    half = (y1 - y0) * .5 + oh
    slope = math.atan2(ridge - zeave, half - oh)
    Ls = math.hypot(half, ridge - zeave + oh * math.tan(slope))
    # ridge beam
    rbox(a, ((x0 + xk) * .5, ym, ridge + .004), (xk - x0, .018, .02), (0, 0, 0), 'timber_c')
    if LOD[0] >= 1: rafters = max(3, rafters // 2)
    for i in range(rafters if LOD[0] < 2 else 0):
        x = x0 + .02 + (xk - x0 - .04) * i / max(1, rafters - 1)
        for side in (-1, 1):
            if rnd.random() < .12: continue
            cy = ym + side * half * .5; cz = (ridge + zeave - oh * math.tan(slope)) * .5
            rbox(a, (x, cy, cz), (.014, Ls, .02), (-side * slope, 0, 0), 'timber_c')
    # tiles: courses laid down each slope (each course a little steeper than the roof, so its lower edge stands
    # proud of the one below: shingle lines), ragged far edge near xc, a few holes showing the battens
    xc = x0 + (xk - x0) * cover
    for side in (-1, 1):
        n = 9 if LOD[0] == 0 else (4 if LOD[0] == 1 else 2)
        for j in range(n):
            t0, t1 = j / n, (j + 1) / n
            xa = x0 - oh
            xb = xc + (rnd.random() - .5) * .14 * (xk - x0) - j * .004 * (xk - x0)
            s0, s1 = t0 * Ls, t1 * Ls
            cy = ym + side * (s0 + s1) * .5 * math.cos(slope)
            cz = ridge + .022 - (s0 + s1) * .5 * math.sin(slope)
            if xb - xa < .02: continue
            key = tile if rnd.random() < .85 else tile + '_d' if tile + '_d' in PAL else tile
            hole = rnd.random() < .3 and LOD[0] == 0
            if hole:   # a gap in the course: two pieces with battens showing between
                xm = xa + (xb - xa) * (.3 + rnd.random() * .4); g = .03 + rnd.random() * .05
                for (p0, p1) in ((xa, xm - g * .5), (xm + g * .5, xb)):
                    if p1 - p0 > .015:
                        rbox(a, ((p0 + p1) * .5, cy, cz), (p1 - p0, (s1 - s0) * 1.08, .012), (-side * (slope + .07), 0, 0), key)
                rbox(a, (xm, cy, cz - .006), (g + .02, .006, .006), (-side * slope, 0, 0), 'timber')
            else:
                rbox(a, ((xa + xb) * .5, cy, cz), (xb - xa, (s1 - s0) * 1.08, .012), (-side * (slope + .07), 0, 0), key)
    # ridge capping over the tiled part
    nr = max(1, int((xc - x0) / .05)) if LOD[0] == 0 else 0
    for i in range(nr):
        x = x0 - oh + (xc - x0 + oh) * (i + .5) / nr
        if x > xc - .03 and rnd.random() < .5: continue
        a.cyl((x - .022, ym, ridge + .03), 'x', .016, .016, .046, tile, segs=6, bevel=0)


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
    'plaster' (rendered walls with brick showing where it fell off, green shutters, slate), 'corner' (a corner shop:
    yellow brick, a shopfront arch, more collapse)."""
    rnd = random.Random(seed)
    H = .66
    a = TownAsset(name, H, seed)
    W = D = .96
    x0, x1, y0, y1 = -W / 2, W / 2, -D / 2, D / 2
    th = .05
    eave, apex = .44, .62
    storey = eave / 2
    wall_key = {'brick': 'brk_red', 'plaster': 'plaster', 'corner': 'brk_yel', 'timber': 'plaster', 'dark': 'brk_dark'}[style]
    trim = 'stone' if style not in ('plaster', 'timber') else 'plaster2'
    shut = {'brick': 'frame_b', 'plaster': 'frame_g', 'corner': None, 'timber': 'frame_b', 'dark': 'frame_g'}[style]
    # env-art round 2: the timber-framed and dark-brick styles break in other places, so a street of them never repeats
    alt = {'timber': ([(.62, .16, .2)], [(.3, .1, .05)], [(.45, .5, .3)], [(.72, .42, .3)]),
           'dark': ([(.22, .2, .3), (.7, .08, .05)], [(.6, .45, .38)], [(.3, .3, .2)], [(.25, .08, .04)])}.get(style)
    # foundation plinth and ground floor slab (rubble-dusted)
    a.box((0, 0, .012), (W + .03, D + .03, .024), 'stone_d', bevel=.004)
    a.box((0, 0, .026), (W - .06, D - .06, .006), 'dust', bevel=0)
    gable = lambda t: eave + (apex - eave) * (1 - abs(t - .5) * 2)
    flat = lambda t: eave
    walls = []
    # front (+Y), run right to left so the outside (+Y) is on the left of the run
    if alt:
        fprof = broken_profile(W, flat, alt[0], seed + 1)
    elif style == 'corner':
        fprof = broken_profile(W, flat, [(.78, .3, .3), (.3, .12, .1)], seed + 1)
    else:
        fprof = broken_profile(W, flat, [(.85, .22, .26), (.45, .1, .06)], seed + 1)
    walls.append(('front', (x1, y1, x0, y1), fprof))
    # left gable (-X), run from +Y to -Y: outside -X on the left
    lprof = broken_profile(D, gable, alt[1] if alt else [(.15, .12, .05)] if style != 'corner' else [(.2, .3, .25)], seed + 2)
    walls.append(('left', (x0, y1, x0, y0), lprof))
    # back (-Y), run left to right
    bprof = broken_profile(W, flat, alt[2] if alt else [(.7, .45, .3), (.15, .1, .08)], seed + 3)
    walls.append(('back', (x0, y0, x1, y0), bprof))
    # right gable (+X), mostly down
    rprof = broken_profile(D, gable, alt[3] if alt else [(.5, .7, .42)] if style != 'plaster' else [(.65, .5, .36)], seed + 4)
    walls.append(('right', (x1, y0, x1, y1), rprof))

    for side, (ax, ay, bx, by), prof in walls:
        L = math.hypot(bx - ax, by - ay)
        ops = []
        if side in ('front', 'back'):
            bays = 3
            for i in range(bays):
                tc = (i + .5) / bays
                hw = .085 / L
                # ground floor: door in the middle bay of the front; shopfront arch on the corner style
                if side == 'front' and style == 'corner' and i == 0:
                    ops.append((tc - .13 / L * 1.6, .03, tc + .13 / L * 1.6, .17, 'shop'))
                elif side == 'front' and i == 1 and style != 'corner':
                    ops.append((tc - .055 / L, .03, tc + .055 / L, .19, 'door'))
                else:
                    ops.append((tc - hw, .07, tc + hw, .18, 'win'))
                ops.append((tc - hw, storey + .05, tc + hw, storey + .17, 'win'))
        else:
            ops.append((.3 - .06 / L, storey + .06, .3 + .06 / L, storey + .16, 'win'))
            ops.append((.7 - .06 / L, .07, .7 + .06 / L, .17, 'win'))
            if side == 'left' and style != 'corner':
                ops.append((.5 - .04 / L, eave + .03, .5 + .04 / L, eave + .1, 'win'))   # attic window in the gable
        cuts = [(t0, z0, t1, z1) for (t0, z0, t1, z1, k) in ops]
        key = wall_key
        ux, uy, nx, ny, L = wall(a, ax, ay, bx, by, th, prof, cuts, key, seed=seed)
        a.breaks.append((min(ax, bx), max(ax, bx), min(ay, by), max(ay, by), (lambda pp, prof=prof, ax=ax, ay=ay, ux=ux, uy=uy, L=L: profile_z(prof, max(0., min(1., ((pp.x - ax) * ux + (pp.y - ay) * uy) / L))))))
        # frames where the opening still stands under the break line
        for (t0, z0, t1, z1, k) in ops:
            top = min(profile_z(prof, t0), profile_z(prof, t1), profile_z(prof, (t0 + t1) * .5))
            if top < z1 + .02: continue
            if k == 'win':
                window(a, ux, uy, nx, ny, ax, ay, t0, t1, z0, z1, L, th, frame='frame_w' if style != 'plaster' else 'timber', sill=trim, shutter=shut, rnd=rnd, lintel=trim)
            elif k == 'door':
                window(a, ux, uy, nx, ny, ax, ay, t0, t1, z0, z1, L, th, frame='timber', sill=None, rnd=None, lintel=trim)
                # a door leaf hanging open
                ang = math.atan2(uy, ux)
                sm = (t0 + t1) * .5 * L
                rbox(a, (ax + ux * (t0 * L + .02) + nx * .03, ay + uy * (t0 * L + .02) + ny * .03, (z0 + z1) * .5), ((t1 - t0) * L * .9, .008, z1 - z0 - .01), (0, 0, ang + 1.1), 'frame_g' if style == 'plaster' else 'timber')
            elif k == 'shop':
                ang = math.atan2(uy, ux)
                sm = (t0 + t1) * .5 * L
                P = lambda s, o, z: (ax + ux * s + nx * o, ay + uy * s + ny * o, z)
                rbox(a, P(sm, th * .55, z1 + .012), ((t1 - t0) * L + .03, th * .4, .03), (0, 0, ang), 'stone')   # fascia
                rbox(a, P(sm, th * .55, z1 + .036), ((t1 - t0) * L + .05, th * .9, .012), (0, 0, ang), 'stone_d')
                for s in (t0 * L + .01, t1 * L - .01):
                    rbox(a, P(s, th * .3, (z0 + z1) * .5), (.02, th * 1.2, z1 - z0), (0, 0, ang), 'timber')
                # a fallen awning frame
                rbox(a, P(sm, th + .07, .07), ((t1 - t0) * L * .9, .12, .008), (.9, 0, ang), 'metal_r')
        # timber framing on the upper storey (env-art round 2): sill and head rails, studs between the openings and
        # a brace at each end, a few mm proud of the render
        if style == 'timber' and LOD[0] < 2:
            ang = math.atan2(uy, ux)
            off = th * .5 + .004
            P = lambda s, z: (ax + ux * s + nx * off, ay + uy * s + ny * off, z)
            n = 10
            for i in range(n):
                t0, t1 = i / n, (i + 1) / n
                zt = profile_z(prof, (t0 + t1) * .5)
                if zt > storey + .02:
                    rbox(a, P((t0 + t1) * .5 * L, storey + .008), ((t1 - t0) * L + .002, .014, .02), (0, 0, ang), 'timber_c')
                if side in ('front', 'back') and zt > eave - .01:
                    rbox(a, P((t0 + t1) * .5 * L, eave - .012), ((t1 - t0) * L + .002, .014, .02), (0, 0, ang), 'timber_c')
            s = .025
            while s < L - .01:
                t = s / L
                zt = profile_z(prof, t)
                if side in ('front', 'back'): zt = min(zt, eave - .02)
                blocked = any(t0 - .012 <= t <= t1 + .012 and z1 > storey for (t0, z0, t1, z1, kk) in ops)
                if zt > storey + .05 and not blocked:
                    hgt = zt - storey - .012
                    rbox(a, P(s, storey + .014 + hgt * .5), (.016, .014, hgt), (0, 0, ang), 'timber_c')
                s += .1
            for t, d in ((.07, 1), (.93, -1)):
                zt = min(profile_z(prof, t), profile_z(prof, min(1., max(0., t + d * .1))))
                if zt > storey + .15:
                    hgt = min(zt, eave) - storey - .03
                    rbox(a, P(t * L + d * .04, storey + .016 + hgt * .5), (.013, .014, math.hypot(hgt, .08)), (0, d * math.atan2(.08, hgt), ang), 'timber_c')
        # stone string course between the storeys (only where the wall still stands)
        if style not in ("plaster", "timber") and LOD[0] == 0:
            ang = math.atan2(uy, ux)
            n = 8
            for i in range(n):
                t0, t1 = i / n, (i + 1) / n
                if profile_z(prof, (t0 + t1) * .5) < storey + .03: continue
                sm = (t0 + t1) * .5 * L
                rbox(a, (ax + ux * sm + nx * th * .55, ay + uy * sm + ny * th * .55, storey + .01), ((t1 - t0) * L + .002, .016, .016), (0, 0, ang), trim)
        # plaster style: patches where the render fell off and shows brick
        if style == 'plaster' and LOD[0] == 0:
            ang = math.atan2(uy, ux)
            for i in range(4):
                tc = rnd.random() * .8 + .1; zc = .06 + rnd.random() * .3
                if profile_z(prof, tc) < zc + .06: continue
                w = .06 + rnd.random() * .08
                rbox(a, (ax + ux * tc * L + nx * (th * .5 + .001), ay + uy * tc * L + ny * (th * .5 + .001), zc), (w, .002, w * .7), (0, 0, ang), 'brk_red')
        # corner quoins on the brick styles
    if style not in ('plaster', 'timber'):
        for (cx, cy) in ((x0, y1), (x1, y1)):
            zt = profile_z(fprof, 0 if cx > 0 else 1)
            quoins(a, cx + (.006 if cx > 0 else -.006), cy + .006, .03, min(zt, eave) - .01, 0, rnd, trim)
    # chimney on the left gable, rising from the wall
    if style != 'corner':
        cz = apex + .05
        a.box((x0 + .02, .12, (cz + .2) * .5), (.08, .12, cz - .2), wall_key, bevel=.003)
        a.box((x0 + .02, .12, cz + .008), (.095, .135, .016), trim, bevel=.002)
        for k in (-1, 1): a.cyl((x0 + .02, .12 + k * .03, cz + .016), 'z', .012, .01, .035, 'tile_d', segs=8, bevel=0)
    # first floor: joists from front to back over the surviving left part, snapped where the right part fell
    joists(a, x0 + th, x1 - th, y0 + th * .5, y1 - th * .5, storey - .01, 11, rnd, broken=((.05, .5),))
    # floorboards on the surviving joists (left part)
    if style != 'corner' and LOD[0] < 2:   # floorboards on the surviving joists: planks with gaps, ragged ends, dusty
        for k in range(9):
            if rnd.random() < .2: continue
            L = (D - th * 2) * (.45 + rnd.random() * .55)
            a.box((x0 + .05 + k * .042, y1 - th - L * .5, storey + .002), (.036, L, .006), 'timber' if k % 3 else 'timber_c', bevel=0)
    # roof remnant at the left gable
    if style != 'corner':
        cover, keep = {'timber': (.5, .74), 'dark': (.66, .93)}.get(style, (.32, .62))
        gabled_roof_remnant(a, x0 + th * .5, x1 - th * .5, y0, y1, eave, apex, cover=cover, rnd=rnd,
                            tile='tile' if style in ('brick', 'timber') else 'slate', rafters=8, keep=keep)
    # rubble: the collapsed right half inside, a spill out through the broken front and right walls
    mound = {'brick': 'rub_brick', 'plaster': 'dust', 'corner': 'rub_yel', 'timber': 'dust', 'dark': 'rub_brick'}[style]
    roofk = 'slate' if style in ('plaster', 'dark') else 'tile'
    heap(a, .2, -.05, .28, .34, .16, [wall_key, roofk, wall_key, 'plaster', 'timber_c', wall_key, roofk + '_d'], 46, rnd, beams=4, mound_key=mound)
    heap(a, .48, .2, .14, .2, .07, [wall_key, 'rub_b', roofk + '_d', wall_key], 16, rnd, beams=1, mound_key=mound)
    heap(a, .32, .52, .2, .09, .05, [wall_key, 'plaster', wall_key], 12, rnd, mound_key=mound)
    heap(a, -.25, -.2, .14, .14, .05, ['plaster', 'timber_c', wall_key], 10, rnd, mound_key=mound)
    # a fallen floor slab leaning against the back
    rbox(a, (.1, -.32, .1), (.34, .26, .012), (.7, .2, .1), 'timber')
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
            rbox(a, (-.2 + k * .07, .3 + k * .02, .03), (.06, .055, .05), (.2 * k, 0, .3 + k * .4), 'brk_dark')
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
            for k in range(5 if LOD[0] == 0 else 0):
                ang = rnd.random() * math.tau
                ex, ey = cx + math.cos(ang) * w * .5, cy + math.sin(ang) * d * .5
                L = .05 + rnd.random() * .08
                a.beam((ex, ey, z), (ex + math.cos(ang) * L, ey + math.sin(ang) * L, z + (rnd.random() - .3) * .06), .0035, 'rebar', segs=4)
        # a column stub with a capital
        a.box((-.34, -.3, .15), (.06, .06, .3), 'conc', bevel=.003)
        a.box((.34, .28, .1), (.06, .06, .2), 'conc_d', bevel=.003)
    return a


def concrete_frame(name, seed):
    """A gutted multi-storey block (the metropolis): rendered concrete facades punched with window rows, storey bands,
    shopfront openings on the ground floor, blast holes, the +X+Y corner collapsed down to the second floor with slabs
    hanging into it and rebar at the breaks, dark burnt-out interiors behind the windows, a rubble cone below."""
    rnd = random.Random(seed)
    H = 2.4
    a = TownAsset(name, H, seed)
    PAL.setdefault('interior_d', ((.27, .26, .24), CONCRETE)); a.keys = list(PAL.keys())
    floors = 8; storey = (H - .1) / floors
    W = D = .96; x0, x1, y0, y1 = -W / 2, W / 2, -D / 2, D / 2
    th = .04
    a.box((0, 0, .02), (W + .05, D + .05, .04), 'conc_d', bevel=0)
    top = lambda t: H - .02
    walls = [
        ('front', (x1, y1, x0, y1), [(.1, .5, H * .74), (.75, .12, .22)]),
        ('right', (x1, y0, x1, y1), [(.92, .5, H * .72), (.25, .1, .3)]),
        ('back', (x0, y0, x1, y0), [(.62, .2, .55), (.95, .1, .4)]),
        ('left', (x0, y1, x0, y0), [(.3, .16, .36)]),
    ]
    profiles = {}
    for side, (ax, ay, bx, by), drops in walls:
        L = math.hypot(bx - ax, by - ay)
        prof = broken_profile(L, top, drops, seed + len(side), course=.04, brick=.08, rough=.06)
        profiles[side] = (prof, ax, ay, bx, by)
        ops = []
        bays = 4
        for f in range(floors):
            z = .04 + f * storey
            for b in range(bays):
                tc = (b + .5) / bays
                if f == 0:
                    if b in (1, 2) or side in ('front', 'back'): ops.append((tc - .085 / L, z + .02, tc + .085 / L, z + storey - .07))
                    continue
                ops.append((tc - .068 / L, z + .085, tc + .068 / L, z + storey - .055))
        # blast holes (shell hits): a couple of windows torn together into ragged openings
        if side == 'left': ops.append((.55, .04 + 3 * storey + .03, .8, .04 + 4 * storey + .02))
        if side == 'back': ops.append((.2, .04 + 5 * storey + .05, .42, .04 + 6 * storey + .1))
        # keep openings clear of each other (a blast hole replaces the windows it covers)
        clean = []
        for o in ops:
            if any(o is not p and p[0] <= o[0] <= p[2] and p[1] <= o[1] <= p[3] and (p[2] - p[0]) > .15 for p in ops): continue
            clean.append(o)
        ux, uy, nx, ny, L = wall(a, ax, ay, bx, by, th, prof, clean, 'plaster' if side in ('front', 'left') else 'conc', inner_key='interior_d', seed=seed)
        a.breaks.append((min(ax, bx), max(ax, bx), min(ay, by), max(ay, by), (lambda pp, prof=prof, ax=ax, ay=ay, ux=ux, uy=uy, L=L: profile_z(prof, max(0., min(1., ((pp.x - ax) * ux + (pp.y - ay) * uy) / L))))))
        ang = math.atan2(uy, ux)
        # storey bands proud of the facade where the wall still stands, and a parapet coping
        if LOD[0] < 2:
            n = 8
            for f in range(1, floors + 1):
                z = .04 + f * storey - .004
                for i in range(n):
                    t0, t1 = i / n, (i + 1) / n
                    if profile_z(prof, (t0 + t1) * .5) < z + .01: continue
                    sm = (t0 + t1) * .5 * L
                    rbox(a, (ax + ux * sm + nx * th * .6, ay + uy * sm + ny * th * .6, z), ((t1 - t0) * L + .002, .02, .022 if f < floors else .03), (0, 0, ang), 'conc_d' if f < floors else 'stone')
        # rebar sticking out of the broken tops
        if LOD[0] == 0:
            for k in range(26):
                t = rnd.random()
                zt = profile_z(prof, t)
                if zt > H - .1: continue
                px, py = ax + ux * t * L, ay + uy * t * L
                lean = (rnd.random() - .5) * .5
                a.beam((px, py, zt - .01), (px + ux * lean * .05 + nx * (rnd.random() - .3) * .04, py + uy * lean * .05 + ny * (rnd.random() - .3) * .04, zt + .03 + rnd.random() * .05), .0035, 'rebar', segs=4)
    # floor slabs: whole floors at the bottom; from floor 2 up an L that avoids the collapsed corner, with slabs hanging
    for f in range(1, floors):
        z = .04 + f * storey - .012
        if f < 2:
            a.box((0, 0, z), (W - th * 1.5, D - th * 1.5, .024), 'conc_d', bevel=0)
            continue
        cut = .1 if f < 6 else (-.05 if f < 7 else -.2)
        a.box(((x0 + cut) * .5, 0, z), (cut - x0 - th * .75, D - th * 1.5, .024), 'conc_d', bevel=0)
        a.box(((cut + x1) * .5, (y0 + cut) * .5, z), (x1 - cut - th * .75, cut - y0 - th * .75, .024), 'conc_d', bevel=0)
        if f <= 6 and rnd.random() < .8:   # a slab torn at the collapse edge, hanging down into it
            t = .8 + rnd.random() * .5
            rbox(a, ((cut + x1) * .5 + .04, cut + math.cos(t) * .14, z - math.sin(t) * .14), ((x1 - cut) * .8, .28, .022), (-t, 0, (rnd.random() - .5) * .2), 'conc_d')
    # stair core and two columns visible through the windows
    a.box((-.26, -.24, H * .46), (.2, .18, H * .92), 'conc', bevel=0)
    for (cx, cy) in ((-.1, .12), (.14, -.14)):
        a.box((cx, cy, H * .35), (.05, .05, H * .7 if cx > 0 else H * .9), 'conc_d', bevel=0)
    # the rubble cone under the collapsed corner, spilling out of the building
    heap(a, .3, .3, .44, .44, .6, ['conc', 'plaster', 'conc_d', 'rub_a', 'rub_b', 'conc'], 90, rnd, chunk=(.03, .07), beams=0, mound_key='rub_b')
    heap(a, .5, .1, .18, .3, .16, ['conc', 'rub_a', 'plaster2'], 18, rnd, mound_key='rub_b')
    heap(a, -.1, .5, .3, .14, .1, ['conc', 'plaster2', 'rub_b'], 14, rnd, mound_key='rub_b')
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
            for i in range(n):   # pilasters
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
                if LOD[0] == 0 and rnd.random() < .6:   # steel window grid, mostly blown in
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
    a = TownAsset(name, H, seed)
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
    a = TownAsset(name, H, seed)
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
    ('TownYard_A', lambda: town_yard('TownYard_A', 41)),
    ('RuinHall_A', lambda: ruin_warehouse('RuinHall_A', 53)),
    ('StreetLamp_A', lambda: street_lamp('StreetLamp_A', 61)),
    # env-art round 2: more variety
    ('RuinHouse_D', lambda: ruin_house('RuinHouse_D', 71, 'timber')),
    ('RuinHouse_E', lambda: ruin_house('RuinHouse_E', 83, 'dark')),
    ('RubbleMound_C', lambda: rubble_mound('RubbleMound_C', 13, 'timber')),
]
# also exported reflected across x as <name>_M (every LOD); the renderer picks a variant and its mirror per instance
MIRRORED = {'RuinHouse_A', 'RuinHouse_B', 'RuinHouse_C', 'RuinHouse_D', 'RuinHouse_E', 'RubbleMound_A', 'RubbleMound_C', 'RuinHall_A'}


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
