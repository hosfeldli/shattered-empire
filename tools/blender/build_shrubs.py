# Shrubs for the terrain and the towns (decision 2026-12-19, user: "fix the bush that's in-game, it looks bad").
#
# Replaces the code-built "Fern and woodland understory" (VegetationMeshes.Understory: six bare stalks from one point, a
# flat leaf spray at each tip, which read as a few sticks with leaves on the ends) and the smooth ellipsoid yard bushes.
# A shrub here is a low, irregular, multi-lobed mound of crossed leaf-cluster cards on the FoliageAtlas twig (or, for the
# dry scrub, the needle sprig), over a few short woody stems that show at the base. Card normals blend the lobe's and the
# whole mound's outward direction (as build_trees.py does for crowns), so the shrub lights as one leafy mass with a sunlit
# side, and cards deep in the mound carry baked occlusion. Low poly on purpose (thousands of instances, client perf pass
# 2026-12-19): about 110-130 triangles, a 20-30 triangle Lo, and a 6 triangle cross-card _lod2.
#
#   Shrub      temperate / autumn / wetland: a rounded broadleaf shrub (the instance colour gives hue, season and biome)
#   ShrubDry   rocky desert scrub: lower, open and twiggy, small needle-sprig tufts on many wiry stems
#   ShrubSnow  boreal winter: a dense mound with snow lying on its upper leaves. Its leaves carry their dark green in the vertex
#              colour and the snow is white, so it is drawn with a near-white instance colour (ChunkMeshJob.ShrubColor)
#
# Mesh frame: Unity space (y up), base at y = 0, about 1 unit across and .6 tall; the terrain scales it to .16-.30.
# Format SEM1 (ModelLibrary.Decode). Also writes a before/after preview with --preview <png>.
#
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_shrubs.py -- <models dir> [--preview <png> <textures dir>]
import sys, os, math, random, struct

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = args[0] if args else os.path.join(os.getcwd(), 'out')
PREVIEW = args[args.index('--preview') + 1] if '--preview' in args else None
TEXDIR = args[args.index('--preview') + 2] if '--preview' in args else None
PLAIN, FOLIAGE = 0, 12
TWIG = ((.005, .505), (.495, .995))      # FoliageAtlas regions (u0, v0), (u1, v1): broadleaf twig cluster, fir sprig
SPRIG = ((.505, .505), (.995, .995))
BARK = (.62, .47, .36)                   # r > 1.15 g: the foliage shader keeps it untinted (warm grey-brown)


def norm(v):
    l = math.sqrt(v[0] ** 2 + v[1] ** 2 + v[2] ** 2) or 1
    return (v[0] / l, v[1] / l, v[2] / l)
def add(a, b, s=1): return (a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s)
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def c8(col, k=1.): return tuple(int(255 * max(0, min(1, ch * k))) for ch in col)


class Mesh:
    def __init__(self, name): self.name, self.v, self.i = name, [], []

    def vert(self, p, n, c, s, uv):
        self.v.append((p, n, c, s, uv)); return len(self.v) - 1

    def stem(self, a, b, r0, r1, sides=3):
        d = norm(tuple(y - x for x, y in zip(a, b)))
        side = norm(cross(d, (0, 0, 1) if abs(d[2]) < .9 else (1, 0, 0))); up = cross(side, d)
        rings = []
        for p, r, k in ((a, r0, .78), (b, r1, 1.)):
            ring = []
            for j in range(sides):
                t = j / sides * math.tau
                n = add(tuple(x * math.cos(t) for x in side), tuple(x * math.sin(t) for x in up))
                ring.append(self.vert(add(p, n, r), n, c8(BARK, k), PLAIN, (0, 0)))
            rings.append(ring)
        for j in range(sides):
            p, q = rings[0][j], rings[0][(j + 1) % sides]; s, t = rings[1][j], rings[1][(j + 1) % sides]
            self.i += [p, s, q, q, s, t]

    def card(self, center, right, up, uv, normal_of, col):
        uv0, uv1 = uv
        corners = [add(add(center, right, -1), up, -1), add(add(center, right, 1), up, -1),
                   add(add(center, right, 1), up, 1), add(add(center, right, -1), up, 1)]
        uvs = [(uv0[0], uv0[1]), (uv1[0], uv0[1]), (uv1[0], uv1[1]), (uv0[0], uv1[1])]
        ids = [self.vert(p, normal_of(p), col(p), FOLIAGE, q) for p, q in zip(corners, uvs)]
        self.i += [ids[0], ids[1], ids[2], ids[0], ids[2], ids[3]]

    def cap(self, c, rx, ry, rz, sides, col):
        """Lying snow: a low faceted dome (a fan) over a lobe, plain surface, white vertex colour."""
        top = self.vert((c[0], c[1] + ry, c[2]), (0, 1, 0), c8(col), PLAIN, (0, 0))
        ring = []
        for j in range(sides):
            t = j / sides * math.tau + .3
            p = (c[0] + math.cos(t) * rx * (1 + .12 * math.sin(j * 2.3)), c[1] - ry * .15, c[2] + math.sin(t) * rz)
            ring.append(self.vert(p, norm((math.cos(t) * .5, 1, math.sin(t) * .5)), c8(col, .9), PLAIN, (0, 0)))
        for j in range(sides): self.i += [top, ring[(j + 1) % sides], ring[j]]

    def tris(self): return len(self.i) // 3

    def write(self):
        os.makedirs(OUT, exist_ok=True)
        with open(os.path.join(OUT, self.name + '.bytes'), 'wb') as fh:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(self.v), len(self.i)))
            for p, *_ in self.v: fh.write(struct.pack('<3f', *p))
            for _, n, *_ in self.v: fh.write(struct.pack('<3f', *n))
            for _, _, c, *_ in self.v: fh.write(struct.pack('<4B', c[0], c[1], c[2], 255))
            for _, _, _, s, _ in self.v: fh.write(struct.pack('<f', float(s)))
            for *_, uv in self.v: fh.write(struct.pack('<2f', *uv))
            fh.write(struct.pack('<%dI' % len(self.i), *self.i))
        print('[se]', self.name, len(self.v), 'verts', self.tris(), 'tris')


def shrub(name, lobes, per_lobe, stems, leaf, crossed=True, size=(.15, .2), seed=3, snow=None, twigs=0):
    """lobes: [(centre, radii)]; per_lobe: clusters per lobe; leaf: (rgb, atlas region); snow: cap colour or None."""
    r = random.Random(seed)
    m = Mesh(name)
    rx = max(max(abs(c[0]) + rad[0], abs(c[2]) + rad[2]) for c, rad in lobes)
    top = max(c[1] + rad[1] for c, rad in lobes); cy = top * .5
    for k in range(stems):                                 # the woody base: short stems fanning out from the root crown
        c, rad = lobes[k % len(lobes)]
        a = (r.uniform(-.04, .04), 0, r.uniform(-.04, .04))
        b = (c[0] * .75 + r.uniform(-.05, .05), c[1] * (.55 + r.uniform(0, .3)), c[2] * .75 + r.uniform(-.05, .05))
        m.stem(a, b, .022, .008)
        for j in range(twigs):                             # scrub: a wiry fork off each stem
            t = .45 + .25 * j; p = tuple(x + (y - x) * t for x, y in zip(a, b))
            m.stem(p, add(p, (r.uniform(-.18, .18), r.uniform(.08, .2), r.uniform(-.18, .18))), .009, .003)
    leaf_rgb, region = leaf

    def mound_out(p): return norm((p[0] / rx, (p[1] - cy) / max(.01, top - cy) + .35, p[2] / rx))
    for (c, rad) in lobes:
        def normal_of(p, c=c, rad=rad):
            lob = norm(((p[0] - c[0]) / rad[0], (p[1] - c[1]) / rad[1] + .25, (p[2] - c[2]) / rad[2]))
            return norm(add(lob, mound_out(p), 1.2))

        def shade(p, c=c, rad=rad):
            d_lobe = math.sqrt(sum(((p[j] - c[j]) / rad[j]) ** 2 for j in range(3)))
            d_all = math.sqrt((p[0] / rx) ** 2 + ((p[1] - cy) / top) ** 2 + (p[2] / rx) ** 2)
            k = .40 + .28 * min(1, d_lobe) + .22 * min(1, d_all) + .16 * max(-1, min(1, p[1] / top - .3))
            if snow is None: return c8(leaf_rgb, k)
            # snow lying on the upper, outer leaves: their vertex colour turns white (the instance colour is near white)
            f = max(0, min(1, (p[1] / top - .55) / .3)) * max(0, min(1, d_lobe * 1.3))
            return c8(tuple(a + (b - a) * f for a, b in zip(leaf_rgb, snow)), k + (1 - k) * f * .8)
        for _ in range(per_lobe):
            while True:
                d = (r.uniform(-1, 1), r.uniform(-.55, 1), r.uniform(-1, 1))
                l = math.sqrt(sum(x * x for x in d))
                if .3 < l <= 1: break
            s = l ** .35
            p = (c[0] + d[0] / l * s * rad[0] * .85, max(.04, c[1] + d[1] / l * s * rad[1] * .85), c[2] + d[2] / l * s * rad[2] * .85)
            out = norm(((p[0] - c[0]) * .7 + p[0] * .4, (p[1] - c[1]) * .6 + .18, (p[2] - c[2]) * .7 + p[2] * .4))
            side = norm(cross(out, (r.uniform(-.3, .3), 1, r.uniform(-.3, .3))))
            sz = r.uniform(*size) * (1.25 if not crossed else 1)
            up = tuple(x * sz for x in out); right = tuple(x * sz * .95 for x in side)
            cen = add(p, out, sz * .45)
            m.card(cen, right, up, region, normal_of, shade)
            if crossed:
                m.card(cen, tuple(x * sz * .9 for x in norm(cross(out, side))), up, region, normal_of, shade)
    return m


def far(name, width, height, region, col, top_col=None):
    """_lod2: two vertical cards crossed at 90 degrees plus a flat card on top (the RTS camera looks down): 6 triangles."""
    m = Mesh(name)
    shade = lambda p: c8(col, .62 + .38 * min(1, p[1] / height))
    nrm = lambda p: norm((p[0] * 1.5, .9, p[2] * 1.5))
    for a in (.4, .4 + math.pi / 2):
        m.card((0, height * .5, 0), (math.cos(a) * width / 2, 0, math.sin(a) * width / 2), (0, height * .5, 0), region, nrm, shade)
    m.card((0, height * .8, 0), (width * .42, 0, 0), (0, 0, width * .42), region, lambda p: (0, 1, 0), (lambda p: c8(top_col)) if top_col else shade)
    return m


GREEN = (.86, .90, .80)            # light, near neutral: the instance colour gives the hue (as the trees)
DARK = (.30, .40, .30)             # ShrubSnow: the leaves' own dark spruce-green under a near-white instance colour
DRY = (.80, .82, .70)
SNOW = (.97, .98, 1.0)
BUSH = [((0, .30, 0), (.27, .24, .26)), ((.24, .22, .10), (.20, .18, .19)), ((-.22, .24, .12), (.20, .19, .18)),
        ((.05, .21, -.25), (.21, .17, .18)), ((-.10, .40, -.04), (.17, .15, .17))]
SCRUB = [((0, .20, 0), (.24, .15, .24)), ((.27, .15, .12), (.17, .12, .16)), ((-.26, .14, -.08), (.18, .12, .17)),
         ((.06, .16, -.27), (.16, .11, .15))]
MOUND = [((0, .26, 0), (.30, .22, .28)), ((.25, .18, .12), (.19, .16, .19)), ((-.24, .19, .08), (.20, .16, .18)),
         ((.02, .17, -.26), (.20, .15, .18))]

meshes = [
    shrub('Shrub', BUSH, 5, 4, (GREEN, TWIG), seed=3),
    shrub('ShrubLo', BUSH, 3, 0, (GREEN, TWIG), crossed=False, size=(.19, .25), seed=3),
    far('Shrub_lod2', .95, .62, TWIG, GREEN),
    shrub('ShrubDry', SCRUB, 6, 5, (DRY, SPRIG), size=(.07, .10), seed=5, twigs=1),
    shrub('ShrubDryLo', SCRUB, 3, 0, (DRY, SPRIG), crossed=False, size=(.11, .14), seed=5),
    far('ShrubDry_lod2', .9, .42, SPRIG, DRY),
    shrub('ShrubSnow', MOUND, 6, 3, (DARK, TWIG), seed=7, snow=SNOW),
    shrub('ShrubSnowLo', MOUND, 3, 0, (DARK, TWIG), crossed=False, size=(.19, .25), seed=7, snow=SNOW),
    far('ShrubSnow_lod2', .95, .5, TWIG, DARK, top_col=SNOW),
]
for m in meshes: m.write()


# ------------------------------------------------------------------ preview (before / after)
def understory_old():
    """VegetationMeshes.Understory as it was (the user's "four branches coming from the ground with leaves at the ends"):
    six thin stalks from one point, each ending in three flat cards of the FoliageBranches texture. Scaled x4 to the shrub frame."""
    def H(i): return (math.sin(i * 127.13 + 19.7) * 43758.54) % 1.0
    def V(a, rr, y): return (math.sin(a) * rr, y, math.cos(a) * rr)
    m = Mesh('UnderstoryOld')
    for k in range(6):
        a = k * 2.39996; tip = V(a, .21, .08 + H(k) * .16)
        m.stem((0, 0, 0), tip, .006, .002)
        for j in range(3):
            aa = a + j * 2.39996; seed = k * 41
            p = add(tip, V(aa, .075 * .46, (H(seed + j * 3) - .5) * .075))
            right = V(aa, .075 * (1.15 + H(seed + j) * .45), .025 * (H(seed + j * 7) - .5))
            up = (-math.cos(aa) * .025, .025 + H(seed + j * 11) * .045, math.sin(aa) * .025)
            m.card(p, right, up, ((0, 0), (1, 1)), lambda q: (0, 1, 0), lambda q: c8((.9, .93, .85)))
    for v in range(len(m.v)):
        p, n, c, s, uv = m.v[v]; m.v[v] = (tuple(x * 2.2 for x in p), n, c, s, uv)
    return m


def blob_old():
    """The yard bush (build_town.py, before): four overlapping smooth ellipsoids."""
    m = Mesh('YardBushOld')
    rnd = random.Random(2); r = .3
    for k in range(4):
        ox, oz = (rnd.random() - .5) * r if k else 0, (rnd.random() - .5) * r if k else 0
        rr = r * (.55 + rnd.random() * .3) if k else r * .8
        c = (ox, rr * .75 + (k > 0) * r * .25, oz); rings, segs = 4, 7
        ids = []
        for i in range(rings + 1):
            ph = math.pi * i / rings
            row = []
            for j in range(segs):
                th = math.tau * j / segs
                n = (math.sin(ph) * math.cos(th), math.cos(ph), math.sin(ph) * math.sin(th))
                row.append(m.vert((c[0] + n[0] * rr, c[1] + n[1] * rr * .8, c[2] + n[2] * rr * .9), n, c8((.25, .34, .18), 1 / .34 * .34), PLAIN, (0, 0)))
            ids.append(row)
        for i in range(rings):
            for j in range(segs):
                a, b, cc, d = ids[i][j], ids[i][(j + 1) % segs], ids[i + 1][j], ids[i + 1][(j + 1) % segs]
                m.i += [a, cc, b, b, cc, d]
    return m


if PREVIEW:
    import bpy
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    try: sc.render.engine = 'BLENDER_EEVEE_NEXT'
    except TypeError:
        try: sc.render.engine = 'BLENDER_EEVEE'
        except TypeError: pass
    atlas = bpy.data.images.load(os.path.join(TEXDIR, 'FoliageAtlas.png'))
    branches = bpy.data.images.load(os.path.join(TEXDIR, 'FoliageBranches.png'))

    def material(name, img, tint):
        mat = bpy.data.materials.new(name); mat.use_nodes = True
        nt = mat.node_tree; bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
        vc = nt.nodes.new('ShaderNodeVertexColor'); vc.layer_name = 'Col'
        mix = nt.nodes.new('ShaderNodeMix'); mix.data_type = 'RGBA'; mix.blend_type = 'MULTIPLY'; mix.inputs[0].default_value = 1
        nt.links.new(vc.outputs['Color'], mix.inputs[6])
        if img is not None:
            tex = nt.nodes.new('ShaderNodeTexImage'); tex.image = img
            mul = nt.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'; mul.inputs[0].default_value = 1
            mul.inputs[7].default_value = (*tint, 1)
            # albedo *= .72 + leaf * 1.15 (InstancedLit), approximated by a lighten of the tint
            nt.links.new(tex.outputs['Color'], mul.inputs[6])
            nt.links.new(mul.outputs[2], mix.inputs[7])
            nt.links.new(tex.outputs['Alpha'], bsdf.inputs['Alpha'])
            try: mat.blend_method = 'CLIP'
            except Exception: pass
            try: mat.surface_render_method = 'DITHERED'
            except Exception: pass
        else: mix.inputs[7].default_value = (*tint, 1)
        nt.links.new(mix.outputs[2], bsdf.inputs['Base Color'])
        bsdf.inputs['Roughness'].default_value = .85
        mat.use_backface_culling = False
        return mat

    def place(m, x, scale, tint, img, bark_untinted=True):
        verts = [(p[0] * scale + x, -p[2] * scale, p[1] * scale) for p, *_ in m.v]
        faces = [tuple(m.i[k:k + 3]) for k in range(0, len(m.i), 3)]
        me = bpy.data.meshes.new(m.name); me.from_pydata(verts, [], faces); me.update()
        col = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
        for k, (p, n, c, s, uv) in enumerate(m.v):
            bark = s == PLAIN and c[0] > c[1] * 1.15
            f = (1 / tint[0], 1 / tint[1], 1 / tint[2]) if bark else (1, 1, 1)   # bark keeps its own colour
            col.data[k].color = (min(1, c[0] / 255 * f[0]), min(1, c[1] / 255 * f[1]), min(1, c[2] / 255 * f[2]), 1)
        uvl = me.uv_layers.new(name='UV')
        for poly in me.polygons:
            for li in poly.loop_indices: uvl.data[li].uv = m.v[me.loops[li].vertex_index][4]
        mats = {}
        for poly in me.polygons:
            leafy = m.v[poly.vertices[0]][3] == FOLIAGE
            key = 'leaf' if leafy else 'plain'
            if key not in mats:
                me.materials.append(material(m.name + key, img if leafy else None, tint)); mats[key] = len(me.materials) - 1
            poly.material_index = mats[key]
        ob = bpy.data.objects.new(m.name, me); sc.collection.objects.link(ob)
        return ob

    old = understory_old(); blob = blob_old()
    by = {mm.name: mm for mm in meshes}
    summer = (.36, .46, .28); dry = (.55, .52, .37); snowtint = (.93, .95, .98)
    row = [(old, -3.3, 1.0, (.50, .56, .33), branches), (blob, -2.0, 1.0, (1, 1, 1), None),
           (by['Shrub'], -.5, 1.0, summer, atlas), (by['Shrub'], .7, .85, (.62, .42, .16), atlas),
           (by['ShrubDry'], 1.9, 1.0, dry, atlas), (by['ShrubSnow'], 3.1, 1.0, snowtint, atlas),
           (by['ShrubLo'], -.5 + 0, .0, summer, atlas)]
    for m, x, s, tint, img in row[:-1]: place(m, x, s, tint, img)
    for k, (nm, tint) in enumerate((('ShrubLo', summer), ('Shrub_lod2', summer), ('ShrubDryLo', dry), ('ShrubSnowLo', snowtint))):
        place(by[nm], -.2 + k * 1.15, .6, tint, atlas).location.y = -1.6
    bpy.ops.mesh.primitive_plane_add(size=30, location=(0, 0, 0))
    gm = bpy.data.materials.new('ground'); gm.use_nodes = True
    next(n for n in gm.node_tree.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color'].default_value = (.32, .28, .2, 1)
    bpy.context.object.data.materials.append(gm)
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sc.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(35)); sun.data.energy = 4
    sc.world = bpy.data.worlds.new('w'); sc.world.use_nodes = True
    sc.world.node_tree.nodes['Background'].inputs[0].default_value = (.55, .62, .72, 1); sc.world.node_tree.nodes['Background'].inputs[1].default_value = .8
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
    cam.location = (0, -7.2, 4.4); cam.rotation_euler = (math.radians(58), 0, 0); cam.data.lens = 38
    sc.render.resolution_x, sc.render.resolution_y = 1800, 900
    sc.render.filepath = PREVIEW
    bpy.ops.render.render(write_still=True)
    print('[se] preview', PREVIEW)
