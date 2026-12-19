# The Spore Spire (2026-12-19, the Mire's anti-air; server mireSpires.js, client MireSpires.cs): a tall stalk of living
# tar rooted in the slick, lobbing burning globs at low aircraft. The same visual language as the Mire creature and the
# Worm: glossy black tar, warm ember bands in the grooves and veins running up the stalk, a glowing throat at the top.
#   "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_mire_spire.py -- <models dir>
#        [--preview <png>] [--glob <png>]
#
# Design (Blender space, z up; normalised: the spire stands 1.0 tall, base at z = 0; the client scales it uniformly):
# a flared root mass with six roots splaying into the ground, a ridged stalk that leans and twists slightly, three
# collars with molten grooves under them, and at the top a bulbous sac with a puckered, upturned mouth (the throat glows)
# ringed by hooked thorns. Parts fused by a voxel remesh, relaxed, given a wet lumpy surface, decimated:
#   MireSpire.bytes ~2,000 triangles, MireSpire_lod1.bytes ~400 triangles.
#
# Output: SEM1 (ModelLibrary), positions written in the shader's local frame for SE/MireWorm (x, y across, z up the
# stalk: the client passes "up" as the forward axis), vertex colour rgb tar x AO, a = 1 - glow (bands, veins, throat),
# g = 0 on the thorns (SE/MireWorm draws them dull bone-dark). uv0 = (height 0..1, 0) (informational).
# --preview renders the spire beside a soldier-height post; --glob renders a glob shot (the arc of tar rising from the
# mouth to a helicopter-height mark, with the splash) as the client lays it out.
import bpy, bmesh, sys, os, math, struct, random
from mathutils import Vector, Matrix, noise
from mathutils.bvhtree import BVHTree

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = args[0] if args and not args[0].startswith('--') else os.path.join(os.getcwd(), 'out')
PREVIEW = args[args.index('--preview') + 1] if '--preview' in args else None
GLOB = args[args.index('--glob') + 1] if '--glob' in args else None
os.makedirs(OUT, exist_ok=True)

COLLARS = (.30, .52, .70)     # heights of the collars (a molten groove under each)


def stalk_centre(z):
    """The stalk's axis at height z: a slight lean and twist."""
    return Vector((.035 * math.sin(z * 3.1), .025 * math.sin(z * 2.3 + 1.), z))


def stalk_radius(z):
    r = .062 - .026 * z                                  # tapers up
    r += .07 * max(0., 1 - z / .14) ** 2                 # the flared root mass
    for c in COLLARS:
        d = z - c
        if -.025 < d < .012: r += .018 * math.cos(d / .025 * math.pi * .5)   # a collar
        elif -.06 < d <= -.025: r -= .012                                      # its groove
    return r


def build_parts(bm):
    # the stalk: a lathe of rings along the axis
    rings, around = 64, 20
    prev = None
    first = None
    for i in range(rings + 1):
        z = .78 * i / rings
        c, r = stalk_centre(z), stalk_radius(z)
        ring = []
        for j in range(around):
            a = j / around * 2 * math.pi
            ring.append(bm.verts.new(c + Vector((math.cos(a) * r, math.sin(a) * r, 0))))
        if prev:
            for j in range(around):
                bm.faces.new((prev[j], prev[(j + 1) % around], ring[(j + 1) % around], ring[j]))
        prev = ring
        first = first or ring
    # caps: a closed volume (the voxel remesh needs one)
    for ring, z in ((first, -.02), (prev, .78)):
        hub = bm.verts.new(stalk_centre(max(0., z)) + Vector((0, 0, z if z < 0 else 0)))
        for j in range(around):
            bm.faces.new((ring[j], ring[(j + 1) % around], hub) if z > 0 else (ring[(j + 1) % around], ring[j], hub))
    # the sac at the top, and the mouth's lip turned up
    top = stalk_centre(.86)
    s = bmesh.ops.create_uvsphere(bm, u_segments=24, v_segments=16, radius=1)
    for v in s['verts']:
        v.co = top + Vector((v.co.x * .085, v.co.y * .08, v.co.z * .11))
    lip = bmesh.ops.create_cone(bm, cap_ends=True, segments=18, radius1=.05, radius2=.035, depth=.06, matrix=Matrix.Translation(top + Vector((0, 0, .11))))
    # roots splaying into the ground
    for k in range(6):
        a = k / 6 * 2 * math.pi + .3
        pts = [Vector((math.cos(a) * .06, math.sin(a) * .06, .07)), Vector((math.cos(a) * .15, math.sin(a) * .15, .025)), Vector((math.cos(a) * .24, math.sin(a) * .24, -.01))]
        rads = [.035, .022, .01]
        for p0, p1, r0, r1 in zip(pts, pts[1:], rads, rads[1:]):
            d = p1 - p0
            rot = Vector((0, 0, 1)).rotation_difference(d.normalized()).to_matrix().to_4x4()
            bmesh.ops.create_cone(bm, cap_ends=True, segments=10, radius1=r0, radius2=r1, depth=d.length, matrix=Matrix.Translation(p0 + d * .5) @ rot)
            sp = bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=6, radius=r1)
            for v in sp['verts']: v.co += p1


THORNS = []


def thorns(bm):
    """Hooked thorns round the mouth and a few up the stalk (vertex g = 0: bone-dark), added after the remesh."""
    rnd = random.Random(5)
    spots = [(.86 + .03 * math.sin(k), k / 9 * 2 * math.pi, .095, .07) for k in range(9)]
    spots += [(c + .02, rnd.random() * 6.28, stalk_radius(c + .02), .045) for c in COLLARS for _ in range(3)]
    for z, a, r, L in spots:
        c = stalk_centre(z)
        root = c + Vector((math.cos(a) * r * .9, math.sin(a) * r * .9, 0))
        out = Vector((math.cos(a), math.sin(a), .9)).normalized()
        tip = root + out * L + Vector((0, 0, L * .4))
        d = tip - root
        rot = Vector((0, 0, 1)).rotation_difference(d.normalized()).to_matrix().to_4x4()
        res = bmesh.ops.create_cone(bm, cap_ends=True, segments=6, radius1=.012, radius2=.0015, depth=d.length, matrix=Matrix.Translation(root + d * .5) @ rot)
        THORNS.extend(res['verts'])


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


def build(target):
    src = bmesh.new()
    build_parts(src)
    ob = mesh_object('spire_src', src)
    src.free()
    mod = ob.modifiers.new('remesh', 'REMESH')
    mod.mode = 'VOXEL'; mod.voxel_size = .008; mod.adaptivity = 0.
    bm = evaluated_bmesh(ob)
    bpy.data.objects.remove(ob)
    # nothing under the ground
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.co.z < -.004], context='VERTS')
    bmesh.ops.smooth_vert(bm, verts=bm.verts[:], factor=.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bm.normal_update()
    for v in bm.verts:
        if v.co.z < .01: continue
        lump = noise.fractal(v.co * 14., 1., 2., 3, noise_basis='PERLIN_ORIGINAL')
        drip = max(0., noise.noise(Vector((v.co.x * 30, v.co.y * 30, v.co.z * 6)), noise_basis='PERLIN_ORIGINAL')) ** 2
        v.co += v.normal * (lump * .006 + drip * .005)
    bmesh.ops.smooth_vert(bm, verts=bm.verts[:], factor=.2, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bm = decimate(bm, target, 'spire')
    THORNS.clear()
    n0 = len(bm.verts)
    thorns(bm)
    bm.verts.ensure_lookup_table()
    return bm, n0


def glow_of(p):
    """Ember: the grooves under the collars, veins climbing the stalk, the throat inside the mouth."""
    z = p.z
    g = 0.
    for c in COLLARS:
        d = z - c
        if -.05 < d < -.032: g = max(g, 1.)
    a = math.atan2(p.y, p.x)
    vein = max(0., 1. - abs(noise.noise(Vector((a * 1.6, z * 7., 3.1)), noise_basis='PERLIN_ORIGINAL')) * 24.) ** 2
    if .1 < z < .8: g = max(g, min(1., vein * 1.2))
    top = stalk_centre(.86)
    if z > top.z + .07 and (Vector((p.x, p.y, 0)) - Vector((top.x, top.y, 0))).length < .042: g = 1.   # the throat
    return g


def colours(bm, n0):
    bm.normal_update()
    bvh = BVHTree.FromBMesh(bm)
    rnd = random.Random(7)
    dirs = []
    for k in range(10):
        u1, u2 = (k + rnd.random()) / 10, rnd.random()
        rr, phi = math.sqrt(u1), 2 * math.pi * u2
        dirs.append(Vector((rr * math.cos(phi), rr * math.sin(phi), math.sqrt(max(0., 1 - u1)))))
    out = []
    for i, v in enumerate(bm.verts):
        n = v.normal if v.normal.length > 0 else Vector((0, 0, 1))
        basis = Vector((0, 0, 1)).rotation_difference(n)
        hit = 0.
        for d in dirs:
            loc, _, _, dist = bvh.ray_cast(v.co + n * .002, basis @ d, .12)
            if loc is not None and dist > .003: hit += 1 - dist / .12
        ao = hit / len(dirs)
        thorn = i >= n0
        gl = 0. if thorn else glow_of(v.co)
        tar = .04 + .02 * noise.noise(v.co * 9., noise_basis='PERLIN_ORIGINAL')
        shade = 1. - min(.8, ao * .7)
        rgb = (tar * shade, tar * .92 * shade, tar * 1.05 * shade)
        c8 = [max(0, min(255, int(round(c * 255)))) for c in rgb]
        if thorn: c8[1] = 0
        out.append(tuple(c8) + (max(0, min(255, int(round(255 * (1. - gl))))),))
    return out


def export_sem1(bm, cols, path):
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table(); bm.verts.index_update(); bm.normal_update()
    index = [v.index for f in bm.faces for v in f.verts]
    with open(path, 'wb') as fh:
        fh.write(b'SEM1'); fh.write(struct.pack('<II', len(bm.verts), len(index)))
        for v in bm.verts: fh.write(struct.pack('<3f', v.co.x, v.co.y, v.co.z))          # the shader's local frame: z up
        for v in bm.verts: fh.write(struct.pack('<3f', v.normal.x, v.normal.y, v.normal.z))
        for c in cols: fh.write(struct.pack('<4B', *c))
        for _ in bm.verts: fh.write(struct.pack('<f', 0.))
        for v in bm.verts: fh.write(struct.pack('<2f', v.co.z, 0.))
        fh.write(struct.pack('<%dI' % len(index), *index))
    return len(bm.verts), len(index) // 3


bpy.ops.wm.read_factory_settings(use_empty=True)
models = []
for lod, target in ((0, 3000), (1, 500)):
    bm, n0 = build(target)
    cols = colours(bm, n0)
    name = 'MireSpire' if lod == 0 else 'MireSpire_lod1'
    v, t = export_sem1(bm, cols, os.path.join(OUT, name + '.bytes'))
    print('[se] %s %d verts %d tris' % (name, v, t))
    models.append((bm, cols))


def scene_setup(cam_loc, cam_rot, res):
    scene = bpy.context.scene
    for ob in list(scene.objects): bpy.data.objects.remove(ob)
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(30)); sun.data.energy = 3.2
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); scene.collection.objects.link(cam)
    cam.location = cam_loc; cam.rotation_euler = cam_rot; scene.camera = cam
    world = bpy.data.worlds.new('w'); scene.world = world; world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == 'BACKGROUND'); bg.inputs[0].default_value = (.35, .38, .42, 1)
    for eng in ('BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE', 'CYCLES'):
        try: scene.render.engine = eng; break
        except TypeError: continue
    scene.render.resolution_x, scene.render.resolution_y = res
    try: scene.view_settings.view_transform = 'Standard'
    except TypeError: pass
    return scene


def tar_material():
    """Glossy black tar with the vertex alpha (1 - glow) driving an orange emission, as SE/MireWorm."""
    mat = bpy.data.materials.new('tar'); mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    attr = nt.nodes.new('ShaderNodeVertexColor'); attr.layer_name = 'Col'
    inv = nt.nodes.new('ShaderNodeMath'); inv.operation = 'SUBTRACT'; inv.inputs[0].default_value = 1.
    nt.links.new(attr.outputs['Alpha'], inv.inputs[1])
    bsdf.inputs['Base Color'].default_value = (.02, .018, .02, 1)
    bsdf.inputs['Roughness'].default_value = .12
    for key in ('Emission Color', 'Emission'):
        if key in bsdf.inputs: bsdf.inputs[key].default_value = (1., .34, .06, 1.); break
    mul = nt.nodes.new('ShaderNodeMath'); mul.operation = 'MULTIPLY'; mul.inputs[1].default_value = 3.
    nt.links.new(inv.outputs[0], mul.inputs[0])
    nt.links.new(mul.outputs[0], bsdf.inputs['Emission Strength'])
    return mat


def spire_object(name, bm, cols, loc, scale):
    b = bm.copy()
    ob = mesh_object(name, b); b.free()
    me = ob.data
    layer = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for i, c in enumerate(cols): layer.data[i].color = (c[0] / 255, c[1] / 255, c[2] / 255, c[3] / 255)
    for poly in me.polygons: poly.use_smooth = True
    ob.location = loc; ob.scale = (scale, scale, scale)
    return ob


def ground(size=40):
    bpy.ops.mesh.primitive_plane_add(size=size, location=(0, 0, 0))
    g = bpy.context.active_object
    m = bpy.data.materials.new('slick'); m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    b.inputs['Base Color'].default_value = (.05, .045, .04, 1); b.inputs['Roughness'].default_value = .25
    g.data.materials.append(m)


if PREVIEW:
    # the spire at game scale (22 m: 0.9 world units = 22.5 m; here metres) and LOD1 beside it, a 1.75 m post
    scene = scene_setup((34, -70, 12), (math.radians(90), 0, math.radians(27)), (1280, 720))
    mat = tar_material()
    for k, (bm, cols) in enumerate(models):
        ob = spire_object('spire%d' % k, bm, cols, (k * 14 - 7, 0, 0), 22.)
        ob.data.materials.append(mat)
    ground()
    bpy.ops.mesh.primitive_cylinder_add(radius=.3, depth=1.75, location=(-3, -3, .875))
    scene.render.filepath = PREVIEW
    bpy.ops.render.render(write_still=True)
    print('[se] preview', PREVIEW)

if GLOB:
    # a glob shot as MireSpires.cs / EffectsRenderer.MireGlob lay it out: the glob rising from the mouth on an arc to a
    # helicopter 25 m up and 80 m off (drawn as a chain of tar beads with ember cores, densest at the head), a splash there
    scene = scene_setup((2, -125, 26), (math.radians(84), 0, 0), (1280, 720))
    mat = tar_material()
    bm, cols = models[0]
    ob = spire_object('spire', bm, cols, (-40, 0, 0), 22.)
    ob.data.materials.append(mat)
    ground(200)
    mouth = Vector((-40 + stalk_centre(.86).x * 22, stalk_centre(.86).y * 22, 22 * .97))
    heli = Vector((40, 0, 25))
    # helicopter stand-in: a body and a rotor disc
    bpy.ops.mesh.primitive_uv_sphere_add(radius=2.2, location=heli); body = bpy.context.active_object; body.scale = (2.2, 1, 1)
    bpy.ops.mesh.primitive_cylinder_add(radius=7, depth=.15, location=heli + Vector((0, 0, 2.2)))
    grey = bpy.data.materials.new('grey'); grey.use_nodes = True
    next(n for n in grey.node_tree.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color'].default_value = (.25, .28, .22, 1)
    body.data.materials.append(grey); bpy.context.active_object.data.materials.append(grey)
    ember = bpy.data.materials.new('ember'); ember.use_nodes = True
    eb = next(n for n in ember.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    eb.inputs['Base Color'].default_value = (.02, .018, .02, 1); eb.inputs['Roughness'].default_value = .1
    for key in ('Emission Color', 'Emission'):
        if key in eb.inputs: eb.inputs[key].default_value = (1., .34, .06, 1.); break
    eb.inputs['Emission Strength'].default_value = 2.
    tarm = bpy.data.materials.new('glob'); tarm.use_nodes = True
    tb = next(n for n in tarm.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    tb.inputs['Base Color'].default_value = (.02, .018, .02, 1); tb.inputs['Roughness'].default_value = .08
    # the arc: a parabola with its apex above the higher end (the client's lob), beads thinning back from the head
    span = (heli - mouth)
    apex = max(mouth.z, heli.z) + span.length * .18
    head = .78
    for i in range(26):
        t = head - i * .03
        if t < 0: break
        p = mouth + span * t
        p.z = (1 - t) * (1 - t) * mouth.z + 2 * (1 - t) * t * apex + t * t * heli.z
        r = 1.6 * (1 - i / 30.) if i else 2.2
        bpy.ops.mesh.primitive_uv_sphere_add(radius=r, location=p, segments=16, ring_count=10)
        bpy.context.active_object.data.materials.append(tarm if i % 3 else ember)
    # the splash at the aircraft (a hit): tar flung outward, ember sparks
    rnd = random.Random(3)
    for k in range(14):
        d = Vector((rnd.random() - .5, rnd.random() - .5, rnd.random() * .8 - .2)).normalized()
        bpy.ops.mesh.primitive_uv_sphere_add(radius=.5 + rnd.random() * .5, location=heli + Vector((-4, 0, 0)) + d * (2 + rnd.random() * 3), segments=10, ring_count=6)
        bpy.context.active_object.data.materials.append(ember if k % 2 else tarm)
    scene.render.filepath = GLOB
    bpy.ops.render.render(write_still=True)
    print('[se] glob', GLOB)
