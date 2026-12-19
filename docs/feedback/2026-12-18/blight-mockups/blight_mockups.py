"""Blight creature mockups: three low-poly candidates, each rendered as a hero close-up and a horde piling on a wall.
Run: blender -b --factory-startup -P blight_mockups.py -- <outdir>
"""
import bpy, bmesh, math, random, sys, os
from mathutils import Vector, Euler

OUT = sys.argv[sys.argv.index("--") + 1]
os.makedirs(OUT, exist_ok=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def mat(name, color, rough=.7, emit=None, strength=0.0, metal=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit:
        for key in ("Emission Color", "Emission"):
            if key in b.inputs:
                b.inputs[key].default_value = (*emit, 1)
                break
        b.inputs["Emission Strength"].default_value = strength
    return m


def skin_body(name, verts, edges, radii, subsurf=1):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, edges, [])
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    sk = ob.modifiers.new("skin", "SKIN")
    sk.use_smooth_shade = True
    for i, r in enumerate(radii):
        ob.data.skin_vertices[0].data[i].radius = (r, r)
    ob.data.skin_vertices[0].data[0].use_root = True
    ss = ob.modifiers.new("ss", "SUBSURF")
    ss.levels = subsurf
    ss.render_levels = subsurf
    return ob


def blob(name, loc, r, sub=1, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=sub, radius=r, location=loc)
    ob = bpy.context.active_object
    ob.name = name
    ob.scale = scale
    return ob


def join(objs, name):
    for o in objs:
        o.select_set(False)
    bpy.context.view_layer.objects.active = objs[0]
    for o in objs:
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        for md in list(o.modifiers):
            bpy.ops.object.modifier_apply(modifier=md.name)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    ob = bpy.context.active_object
    ob.name = name
    return ob


def decimate_to(ob, tris):
    ob.data.calc_loop_triangles()
    have = len(ob.data.loop_triangles)
    if have > tris:
        d = ob.modifiers.new("dec", "DECIMATE")
        d.ratio = tris / have
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.modifier_apply(modifier="dec")
    ob.data.calc_loop_triangles()
    bpy.ops.object.shade_smooth() if hasattr(bpy.ops.object, "shade_smooth") else None
    return len(ob.data.loop_triangles)


def assign(ob, m):
    ob.data.materials.clear()
    ob.data.materials.append(m)


def multi(parts):
    """parts: list of (object, material); joins keeping per-part materials."""
    mats = []
    for o, m in parts:
        o.data.materials.clear()
        o.data.materials.append(m)
    return join([p[0] for p in parts], "creature")


# ---------------------------------------------------------------- creatures (1 unit = 1 m)

def thrall(M):
    # hunched humanoid, long arms knuckling the ground, fungal crust and glowing pustules on the back
    v = [(0, 0, .85), (0, .22, 1.08), (0, .46, 1.2), (0, .84, 1.0),              # pelvis, hunched spine, shoulders, head
         (.15, .12, .55), (.17, -.12, .3), (.15, .02, .04),                       # leg L (digitigrade)
         (-.15, .12, .55), (-.17, -.12, .3), (-.15, .02, .04),                    # leg R
         (.28, .5, 1.12), (.42, .7, .75), (.4, .9, .35), (.36, 1.02, .04),        # arm L (long, knuckling)
         (-.28, .5, 1.12), (-.42, .66, .72), (-.4, .82, .34), (-.38, .9, .04)]    # arm R
    e = [(0, 1), (1, 2), (2, 3), (0, 4), (4, 5), (5, 6), (0, 7), (7, 8), (8, 9),
         (2, 10), (10, 11), (11, 12), (12, 13), (2, 14), (14, 15), (15, 16), (16, 17)]
    r = [.2, .26, .27, .13, .11, .07, .05, .11, .07, .05, .12, .085, .065, .07, .12, .085, .065, .07]
    body = skin_body("thrall_body", v, e, r)
    jaw = blob("jaw", (0, .95, .92), .08, 2, (1.1, 1.3, .6))
    parts = [(body, M["flesh"]), (jaw, M["bone"])]
    for sx in (.06, -.06):
        parts.append((blob("eye", (sx, .96, 1.05), .022, 1), M["glow"]))
    rnd = random.Random(3)
    for i in range(16):   # fungal crust over the back and shoulders
        t = rnd.random()
        p = Vector((rnd.uniform(-.2, .2), .0 + t * .5, .95 + t * .3 + .12))
        parts.append((blob(f"crust{i}", p, rnd.uniform(.05, .09), 1, (1, 1, rnd.uniform(.6, 1.2))), M["crust"]))
    for i in range(8):   # glowing pustules in the crust
        t = rnd.random()
        p = Vector((rnd.uniform(-.17, .17), .05 + t * .45, .95 + t * .3 + .19))
        parts.append((blob(f"pus{i}", p, rnd.uniform(.03, .045), 1), M["glow"]))
    return parts


def skitter(M):
    # dog-sized six-legged crawler with a bulbous glowing blight sac
    parts = []
    thorax = blob("thorax", (0, .1, .38), .2, 2, (1, 1.4, .7))
    head = blob("head", (0, .42, .34), .12, 2, (1.1, 1, .8))
    sac = blob("sac", (0, -.3, .46), .26, 2, (1, 1.2, .95))
    parts += [(thorax, M["chitin"]), (head, M["chitin"]), (sac, M["glow_sac"])]
    for s in (1, -1):
        for k, (y, spread) in enumerate(((.25, .5), (.08, .58), (-.1, .5))):
            v = [(s * .12, y, .38), (s * .35, y + .05 * (1 - k), .58), (s * spread, y + .1 * (1 - k), .02)]
            leg = skin_body(f"leg{s}{k}", v, [(0, 1), (1, 2)], [.045, .035, .015])
            parts.append((leg, M["chitin"]))
        mand = skin_body(f"mand{s}", [(s * .05, .5, .3), (s * .1, .64, .22), (s * .03, .7, .16)], [(0, 1), (1, 2)], [.025, .02, .008])
        parts.append((mand, M["bone"]))
    return parts


def husk(M):
    # faceless grey body dragging itself on its arms, root tendrils trailing behind
    v = [(0, 0, .28), (0, .3, .36), (0, .55, .42), (0, .72, .45),                 # hips, chest, neck, head (prone)
         (.2, .5, .4), (.34, .78, .2), (.3, 1.02, .04),                           # arm L reaching forward
         (-.2, .5, .4), (-.38, .72, .22), (-.42, .9, .04),                        # arm R
         (.1, -.3, .16), (.15, -.65, .06), (-.1, -.3, .16), (-.12, -.62, .05)]    # dragging legs
    e = [(0, 1), (1, 2), (2, 3), (2, 4), (4, 5), (5, 6), (2, 7), (7, 8), (8, 9), (0, 10), (10, 11), (0, 12), (12, 13)]
    r = [.19, .23, .1, .06, .09, .065, .05, .09, .065, .05, .1, .06, .1, .06]
    body = skin_body("husk_body", v, e, r)
    head = blob("head", (0, .78, .5), .13, 2, (1, 1.15, 1.05))
    parts = [(body, M["husk"]), (head, M["husk"])]
    rnd = random.Random(7)
    for i in range(7):   # root tendrils
        base = Vector((rnd.uniform(-.12, .12), rnd.uniform(-.1, .35), .3))
        pts = [base]
        for j in range(3):
            pts.append(pts[-1] + Vector((rnd.uniform(-.18, .18), -rnd.uniform(.18, .3), -.09)))
        pts[-1].z = 0.01
        t = skin_body(f"root{i}", [tuple(p) for p in pts], [(0, 1), (1, 2), (2, 3)], [.05, .035, .02, .01])
        parts.append((t, M["root"]))
    for i in range(4):
        p = Vector((rnd.uniform(-.1, .1), rnd.uniform(.05, .5), .45))
        parts.append((blob(f"node{i}", p, .03, 1), M["glow"]))
    return parts


DESIGNS = [
    ("A_thrall", "Thrall", thrall, 300),
    ("B_skitter", "Skitter", skitter, 160),
    ("C_husk", "Husk", husk, 260),
]


def materials():
    return {
        "flesh": mat("flesh", (.20, .12, .11), .65),
        "crust": mat("crust", (.04, .03, .03), .9),
        "glow": mat("glow", (.8, .15, .03), .4, (1.0, .16, .02), 2.2),
        "chitin": mat("chitin", (.06, .05, .05), .35),
        "glow_sac": mat("sac", (.45, .08, .03), .25, (1.0, .18, .03), .9),
        "bone": mat("bone", (.55, .5, .42), .5),
        "husk": mat("husk", (.30, .31, .27), .85),
        "root": mat("root", (.10, .07, .06), .9),
        "ground": mat("ground", (.16, .13, .10), .95),
        "concrete": mat("concrete", (.42, .41, .39), .9),
        "sandbag": mat("sandbag", (.45, .38, .25), .95),
        "olive": mat("olive", (.22, .25, .14), .8),
        "wire": mat("wire", (.15, .15, .15), .5, metal=.8),
    }


def scene_setup():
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
    sc.view_settings.view_transform = "AgX" if "AgX" in [i.identifier for i in bpy.types.ColorManagedViewSettings.bl_rna.properties["view_transform"].enum_items] else "Filmic"
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs["Color"].default_value = (.30, .33, .38, 1)
    bg.inputs["Strength"].default_value = .6
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 3.2
    sun.angle = math.radians(4)
    so = bpy.data.objects.new("sun", sun)
    so.rotation_euler = Euler((math.radians(50), math.radians(10), math.radians(-35)))
    sc.collection.objects.link(so)


def camera(loc, target, lens=50):
    cam = bpy.data.cameras.new("cam")
    cam.lens = lens
    co = bpy.data.objects.new("cam", cam)
    bpy.context.scene.collection.objects.link(co)
    co.location = loc
    d = Vector(target) - Vector(loc)
    co.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = co
    return co


def render(path, w, h):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def ground(M, size=60):
    bpy.ops.mesh.primitive_plane_add(size=size)
    g = bpy.context.active_object
    m = M["ground"]
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    nz = nt.nodes.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = 1.2
    nz.inputs["Detail"].default_value = 8
    cr = nt.nodes.new("ShaderNodeValToRGB")
    cr.color_ramp.elements[0].color = (.10, .085, .06, 1)
    cr.color_ramp.elements[1].color = (.24, .22, .14, 1)
    nt.links.new(nz.outputs["Fac"], cr.inputs["Fac"])
    nt.links.new(cr.outputs["Color"], b.inputs["Base Color"])
    assign(g, m)


def soldier(M, loc, rot=0):
    """1.8 m scale reference: a crude rifleman."""
    bpy.ops.mesh.primitive_cylinder_add(radius=.18, depth=1.2, location=(loc[0], loc[1], .95))
    b = bpy.context.active_object
    assign(b, M["olive"])
    bpy.ops.mesh.primitive_uv_sphere_add(radius=.13, location=(loc[0], loc[1], 1.68))
    hd = bpy.context.active_object
    assign(hd, M["olive"])
    bpy.ops.mesh.primitive_cylinder_add(radius=.08, depth=.7, location=(loc[0] + .12, loc[1], .3))
    assign(bpy.context.active_object, M["olive"])
    bpy.ops.mesh.primitive_cylinder_add(radius=.08, depth=.7, location=(loc[0] - .12, loc[1], .3))
    assign(bpy.context.active_object, M["olive"])
    bpy.ops.mesh.primitive_cylinder_add(radius=.025, depth=1.0, location=(loc[0] + .2, loc[1] - .35, 1.25), rotation=(math.radians(80), 0, 0))
    assign(bpy.context.active_object, M["wire"])


# ---------------------------------------------------------------- shots

def hero_shot(key, label, build, budget):
    reset()
    scene_setup()
    M = materials()
    ground(M, 20)
    cr = multi(build(M))
    cr.data.calc_loop_triangles()
    lod0 = len(cr.data.loop_triangles)
    cr.rotation_euler = (0, 0, math.radians(-25))
    soldier(M, (-1.3, -.6))
    camera((3.3, 1.1, 1.55), (-.2, .25, .5), 40)
    tris = (lod0, budget)
    render(os.path.join(OUT, f"{key}_hero.png"), 1400, 1000)
    return tris


def horde_shot(key, label, build, budget, count=900):
    reset()
    scene_setup()
    M = materials()
    ground(M, 120)
    proto = multi(build(M))
    decimate_to(proto, budget)
    proto.location = (0, 0, -50)
    # the defended line: a concrete wall with sandbags, wire and hedgehogs in front, soldiers behind
    bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 1.3))
    wall = bpy.context.active_object
    wall.scale = (24, .6, 2.2)
    assign(wall, M["concrete"])
    for i in range(-11, 12):
        bpy.ops.mesh.primitive_cube_add(size=1, location=(i * 1.0, -1.2, .3))
        s = bpy.context.active_object
        s.scale = (.9, .45, .55)
        assign(s, M["sandbag"])
    for i in range(-10, 11, 3):   # hedgehogs at true scale (~1.2 m)
        for a in (0, 60, 120):
            bpy.ops.mesh.primitive_cube_add(size=1, location=(i, 4.5, .55), rotation=(math.radians(a), math.radians(45), 0))
            hh = bpy.context.active_object
            hh.scale = (.08, .08, 1.5)
            assign(hh, M["wire"])
    for i in range(-10, 11, 2):
        soldier(M, (i + .5, -2.4))
    # the horde: density falls with distance from the wall; near the wall bodies stack into a climbing ramp
    rnd = random.Random(11)
    placed = 0
    while placed < count:
        x = rnd.uniform(-12, 12)
        y = .7 + rnd.expovariate(1 / 5.5)
        if y > 26:
            continue
        pile = max(0.0, 2.5 * (1 - (y - .7) / 4.5)) * (0.65 + .35 * math.cos(x * .45))   # the ramp up the wall
        z = pile * rnd.uniform(.75, 1.0)
        o = bpy.data.objects.new("c", proto.data)
        bpy.context.collection.objects.link(o)
        o.location = (x, y, z)
        climbing = pile > .6
        o.rotation_euler = (math.radians(rnd.uniform(-60, -25) if climbing else rnd.uniform(-8, 8)),
                            math.radians(rnd.uniform(-20, 20)), math.radians(180 + rnd.uniform(-35, 35)))
        s = rnd.uniform(.9, 1.1)
        o.scale = (s, s, s)
        placed += 1
    for i in range(14):   # a few already over the top, dropping onto the sandbags
        o = bpy.data.objects.new("c", proto.data)
        bpy.context.collection.objects.link(o)
        o.location = (rnd.uniform(-6, 8), rnd.uniform(-.9, .2), rnd.uniform(1.6, 2.5))
        o.rotation_euler = (math.radians(rnd.uniform(25, 70)), math.radians(rnd.uniform(-30, 30)), math.radians(180 + rnd.uniform(-30, 30)))
    camera((14, -12, 17), (0, 6, 0), 32)
    render(os.path.join(OUT, f"{key}_horde.png"), 1600, 900)


report = []
for key, label, build, budget in DESIGNS:
    tris = hero_shot(key, label, build, budget)
    horde_shot(key, label, build, budget)
    report.append(f"{label}: LOD0 {tris[0]} / far {tris[1]} triangles")
print("REPORT", "; ".join(report))
