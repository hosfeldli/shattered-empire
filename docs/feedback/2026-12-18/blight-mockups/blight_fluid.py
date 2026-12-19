"""Fluid Blight mockups: individuals that fuse into one horde mass and split again (metaballs).
Run: blender -b --factory-startup -P blight_fluid.py -- <outdir>
Writes <key>_s<stage>.png for stages 0 scattered, 1 converging, 2 one mass on the wall, 3 splitting.
"""
import bpy, math, random, sys, os
from mathutils import Vector, Euler

OUT = sys.argv[sys.argv.index("--") + 1]
os.makedirs(OUT, exist_ok=True)
N = 240


def mat_basic(name, color, rough=.9):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    return m


def mat_veined(name, base, rough, glow, strength, scale, cut):
    """Base colour with glowing veins/spots from a noise mask (one material for the whole mass)."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*base, 1)
    b.inputs["Roughness"].default_value = rough
    for key in ("Emission Color", "Emission"):
        if key in b.inputs:
            b.inputs[key].default_value = (*glow, 1)
            break
    tc = nt.nodes.new("ShaderNodeTexCoord")
    nz = nt.nodes.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = scale
    nz.inputs["Detail"].default_value = 6
    nt.links.new(tc.outputs["Object"], nz.inputs["Vector"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = cut
    ramp.color_ramp.elements[0].color = (0, 0, 0, 1)
    ramp.color_ramp.elements[1].position = cut + .04
    ramp.color_ramp.elements[1].color = (strength, strength, strength, 1)
    nt.links.new(nz.outputs["Fac"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], b.inputs["Emission Strength"])
    return m


DESIGNS = {
    # key: (label, element type, element radius, stretch, material factory, lobes per body)
    "D_mire": ("Mire", "BALL", .55, 1.0,
               lambda: mat_veined("mire", (.03, .025, .03), .12, (1, .22, .03), 3.0, 2.2, .62), 1),
    "E_tendril": ("Tendril", "CAPSULE", .3, 1.0,
                  lambda: mat_veined("tendril", (.22, .07, .07), .45, (1, .35, .08), 2.5, 4.0, .66), 1),
    "F_bloom": ("Bloom", "BALL", .36, 1.0,
                lambda: mat_veined("bloom", (.35, .30, .20), .85, (1, .3, .05), 3.5, 3.5, .7), 3),
}


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            sc.render.engine = eng
            break
        except TypeError:
            pass
    try:
        sc.eevee.taa_render_samples = 32
    except Exception:
        pass
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs["Color"].default_value = (.28, .31, .36, 1)
    bg.inputs["Strength"].default_value = .55
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 3.0
    sun.angle = math.radians(4)
    so = bpy.data.objects.new("sun", sun)
    so.rotation_euler = Euler((math.radians(50), math.radians(10), math.radians(-35)))
    sc.collection.objects.link(so)


def add(ob, m):
    ob.data.materials.clear()
    ob.data.materials.append(m)


def setting():
    g = mat_basic("ground", (.17, .15, .10), .95)
    bpy.ops.mesh.primitive_plane_add(size=140)
    add(bpy.context.active_object, g)
    conc = mat_basic("concrete", (.42, .41, .39))
    bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 1.1))
    w = bpy.context.active_object
    w.scale = (26, .6, 2.2)
    add(w, conc)
    sb = mat_basic("sandbag", (.45, .38, .25))
    ol = mat_basic("olive", (.22, .25, .14), .8)
    for i in range(-12, 13):
        bpy.ops.mesh.primitive_cube_add(size=1, location=(i, -1.2, .3))
        s = bpy.context.active_object
        s.scale = (.9, .45, .55)
        add(s, sb)
    for i in range(-11, 12, 2):
        bpy.ops.mesh.primitive_cylinder_add(radius=.18, depth=1.7, location=(i + .5, -2.4, .85))
        add(bpy.context.active_object, ol)


def stage_positions(stage, rnd_seed=5):
    """Body centres for each stage. Same body index = same creature across stages."""
    rnd = random.Random(rnd_seed)
    scatter = [Vector((rnd.uniform(-14, 14), rnd.uniform(8, 24), 0)) for _ in range(N)]
    pts = []
    for i, p in enumerate(scatter):
        r = random.Random(i * 7919)
        if stage == 0:      # scattered individuals
            q = p.copy()
        elif stage == 1:    # three streams flowing together, fusing along their length
            sx = (-9, 0, 9)[i % 3]
            t = r.random()
            q = Vector((sx * (1 - t) * .9 + r.gauss(0, .45), 3.5 + t * 14 + r.gauss(0, .3), 0))
        elif stage == 2:    # one mass heaped against the wall, climbing it
            u, v, w = r.random(), r.random(), r.random()
            x = (u - .5) * 11 * (1 - .35 * w)
            y = .9 + v * v * 5.5
            hmax = max(0, 3.0 * (1 - (y - .9) / 5.5)) * (1 - (2 * abs(x) / 11) ** 2)
            q = Vector((x, y, w * hmax))
        else:               # split: two lobes flowing round the wall ends, one spilling over the top
            lobe = i % 3
            if lobe == 0:
                q = Vector((-10 + r.gauss(0, 1.3), 3.5 + r.gauss(0, 1.6), 0))
            elif lobe == 1:
                q = Vector((10 + r.gauss(0, 1.3), 3.5 + r.gauss(0, 1.6), 0))
            else:           # a tongue pouring over the crest and down the defenders' side
                t = r.random()
                q = Vector((r.gauss(0, 1.6) * (1 - .5 * t), 1.2 - t * 3.6, 0))
                q.z = 2.4 * math.cos(min(1, t * 1.6) * math.pi / 2) + (.15 if t > .6 else .25)
        pts.append(q)
    return pts


def build_horde(key, stage):
    label, etype, rad, _, matf, lobes = DESIGNS[key]
    mb = bpy.data.metaballs.new("horde")
    mb.resolution = .16
    mb.render_resolution = .16
    mb.threshold = .45
    ob = bpy.data.objects.new("horde", mb)
    bpy.context.collection.objects.link(ob)
    m = matf()
    mb.materials.append(m)
    for i, p in enumerate(stage_positions(stage)):
        r = random.Random(i * 104729)
        heading = r.uniform(-.5, .5) + (0 if stage < 3 else r.uniform(-1, 1))
        for k in range(lobes):
            e = mb.elements.new(type=etype)
            off = Vector((0, 0, 0))
            if lobes > 1:   # bloom: a cluster of three bulbs per body
                a = k * 2.1 + i
                off = Vector((math.cos(a) * .32, math.sin(a) * .32, .1 * k))
            e.co = p + off + Vector((0, 0, rad * .8))
            fuse = (1.0, 1.2, 1.75, 1.15)[stage] * (1.35 if stage == 3 and i % 3 == 2 else 1)   # bodies relax into the mass
            e.radius = fuse * rad * r.uniform(.85, 1.15) * (1 if lobes == 1 else (1.2 if k == 0 else .8))
            if etype == "CAPSULE":   # tendril: a long body pointing the way it moves
                e.size_x = .55
                e.rotation = Euler((0, 0, math.pi / 2 + heading)).to_quaternion()
    return ob


def camera():
    cam = bpy.data.cameras.new("cam")
    cam.lens = 30
    co = bpy.data.objects.new("cam", cam)
    bpy.context.scene.collection.objects.link(co)
    co.location = (14, -13, 15)
    d = Vector((0, 6, .5)) - co.location
    co.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = co


for key in DESIGNS:
    for stage in range(4):
        reset()
        setting()
        build_horde(key, stage)
        camera()
        sc = bpy.context.scene
        sc.render.resolution_x, sc.render.resolution_y = 960, 620
        sc.render.filepath = os.path.join(OUT, f"{key}_s{stage}.png")
        bpy.ops.render.render(write_still=True)
        print("DONE", key, stage)
