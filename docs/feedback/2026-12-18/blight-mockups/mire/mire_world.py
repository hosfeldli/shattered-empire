"""Mire Blight in the game world: distinct tar creatures over a fused tar underlay, at game scale (metres).
Run: blender -b --factory-startup -P mire_world.py -- <outdir> [scene ...]
Scenes: creature, forest, trench, split, base.
"""
import bpy, math, random, sys, os, time
from mathutils import Vector, Euler

ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT = ARGS[0]
ONLY = set(ARGS[1:])
os.makedirs(OUT, exist_ok=True)


# ------------------------------------------------------------------ materials

def principled(m):
    return next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")


def set_emit_color(b, c):
    for key in ("Emission Color", "Emission"):
        if key in b.inputs:
            b.inputs[key].default_value = (*c, 1)
            return


def m_flat(name, color, rough=.9, metal=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = principled(m)
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    return m


def m_glow(name, color, strength):
    m = m_flat(name, color, .5)
    b = principled(m)
    set_emit_color(b, color)
    b.inputs["Emission Strength"].default_value = strength
    return m


def m_tar(name, scale, cut, strength, rough=.1, coords="Object"):
    """Glossy black tar with ember cracks (noise-masked emission)."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = principled(m)
    b.inputs["Base Color"].default_value = (.018, .014, .016, 1)
    b.inputs["Roughness"].default_value = rough
    set_emit_color(b, (1.0, .2, .025))
    tc = nt.nodes.new("ShaderNodeTexCoord")
    nz = nt.nodes.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = scale
    nz.inputs["Detail"].default_value = 7
    nz.inputs["Roughness"].default_value = .6
    nt.links.new(tc.outputs[coords], nz.inputs["Vector"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    e0, e1 = ramp.color_ramp.elements
    e0.position, e0.color = cut, (0, 0, 0, 1)
    e1.position, e1.color = cut + .035, (strength, strength, strength, 1)
    nt.links.new(nz.outputs["Fac"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], b.inputs["Emission Strength"])
    return m


def m_ground(name, a, b_, scale=.06):
    m = m_flat(name, a, .95)
    nt = m.node_tree
    b = principled(m)
    tc = nt.nodes.new("ShaderNodeTexCoord")
    nz = nt.nodes.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = scale
    nz.inputs["Detail"].default_value = 9
    nt.links.new(tc.outputs["Object"], nz.inputs["Vector"])
    cr = nt.nodes.new("ShaderNodeValToRGB")
    cr.color_ramp.elements[0].color = (*a, 1)
    cr.color_ramp.elements[1].color = (*b_, 1)
    nt.links.new(nz.outputs["Fac"], cr.inputs["Fac"])
    nt.links.new(cr.outputs["Color"], b.inputs["Base Color"])
    return m


M = {}


def materials():
    M.clear()
    M.update({
        "creature": m_tar("creature", 2.6, .63, 4.0, .12),
        "under": m_tar("under", .22, .66, 2.2, .06),
        "eye": m_glow("eye", (1.0, .28, .04), 6),
        "grass": m_ground("grass", (.16, .17, .09), (.25, .23, .13)),
        "mud": m_ground("mud", (.09, .07, .05), (.17, .13, .09), .2),
        "concrete": m_flat("concrete", (.38, .37, .35)),
        "sandbag": m_flat("sandbag", (.42, .36, .24)),
        "olive": m_flat("olive", (.20, .23, .13), .8),
        "steel": m_flat("steel", (.12, .12, .12), .45, .8),
        "trunk": m_flat("trunk", (.12, .08, .05)),
        "pine": m_flat("pine", (.05, .11, .06)),
        "board": m_flat("board", (.24, .17, .10)),
        "fire": m_glow("fire", (1.0, .22, .02), 2.4),
        "ember": m_glow("emberg", (1.0, .16, .02), 5),
        "smoke": m_flat("smoke", (.07, .07, .07), 1),
        "scorch": m_flat("scorch", (.03, .028, .025), 1),
        "team": m_flat("team", (.10, .55, .65), .6),
        "roof": m_flat("roof", (.22, .22, .24), .8),
    })


# ------------------------------------------------------------------ helpers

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
    bg.inputs["Color"].default_value = (.26, .29, .34, 1)
    bg.inputs["Strength"].default_value = .5
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 2.6
    sun.color = (1.0, .93, .84)
    sun.angle = math.radians(3)
    so = bpy.data.objects.new("sun", sun)
    so.rotation_euler = Euler((math.radians(58), math.radians(8), math.radians(-40)))
    sc.collection.objects.link(so)
    materials()


def link(ob):
    bpy.context.collection.objects.link(ob)
    return ob


def give(ob, m):
    ob.data.materials.clear()
    ob.data.materials.append(m)
    return ob


def cube(loc, size, m, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.scale = size
    return give(o, m)


def cyl(loc, r, h, m, rot=(0, 0, 0), verts=12):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=h, location=loc, rotation=rot)
    return give(bpy.context.active_object, m)


def cone(loc, r, h, m):
    bpy.ops.mesh.primitive_cone_add(vertices=10, radius1=r, depth=h, location=loc)
    return give(bpy.context.active_object, m)


def sphere(loc, r, m, scale=(1, 1, 1), sub=2):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=sub, radius=r, location=loc)
    o = bpy.context.active_object
    o.scale = scale
    return give(o, m)


def skin(name, verts, edges, radii, m, subsurf=1):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, edges, [])
    ob = link(bpy.data.objects.new(name, me))
    sk = ob.modifiers.new("skin", "SKIN")
    sk.use_smooth_shade = True
    for i, r in enumerate(radii):
        ob.data.skin_vertices[0].data[i].radius = (r, r)
    ob.data.skin_vertices[0].data[0].use_root = True
    if subsurf:
        ss = ob.modifiers.new("ss", "SUBSURF")
        ss.levels = ss.render_levels = subsurf
    return give(ob, m)


def join(objs, name):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        bpy.context.view_layer.objects.active = o
        for md in list(o.modifiers):
            bpy.ops.object.modifier_apply(modifier=md.name)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    ob = bpy.context.active_object
    ob.name = name
    return ob


def camera(loc, target, lens=35):
    cam = bpy.data.cameras.new("cam")
    cam.lens = lens
    cam.clip_end = 2000
    co = link(bpy.data.objects.new("cam", cam))
    co.location = loc
    co.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = co


def render(name, w=1600, h=1000):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.render.filepath = os.path.join(OUT, name + ".png")
    t = time.time()
    bpy.ops.render.render(write_still=True)
    print("RENDERED", name, round(time.time() - t, 1), "s")


# ------------------------------------------------------------------ terrain

def ground(size, res, height, m):
    """A displaced grid; height(x, y) -> z."""
    n = int(size / res)
    bpy.ops.mesh.primitive_grid_add(x_subdivisions=n, y_subdivisions=n, size=size)
    g = bpy.context.active_object
    for v in g.data.vertices:
        v.co.z = height(v.co.x, v.co.y)
    bpy.ops.object.shade_smooth()
    return give(g, m)


def wobble(x, y, amp=.3):
    """Low-frequency noise so a mass has lobes and fingers instead of straight edges."""
    n = (math.sin(x * .19 + y * .07 + 1.3) + math.cos(y * .23 - x * .11 + .4) + math.sin((x + y) * .41) * .5) / 2.5
    return 1 - amp + amp * (n + 1) / 2 * 2


def front(y, edge, x, soft=3.0, finger=5.0):
    """1 behind a ragged front line at y = edge (the mass advancing toward -y), 0 ahead of it."""
    e = edge + finger * math.sin(x * .17 + 2) * math.cos(x * .07)
    return 1 / (1 + math.exp(-(y - e) / soft))


def seg_dist(p, a, b):
    ab = b - a
    t = max(0, min(1, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length, t


def polyline_dist(p, pts):
    best = 1e9
    for a, b in zip(pts, pts[1:]):
        d, _ = seg_dist(p, a, b)
        best = min(best, d)
    return best


# ------------------------------------------------------------------ props (metres; soldier 1.75 m)

def soldier(loc, yaw=0, crouch=False, m=None):
    m = m or M["olive"]
    x, y, z = loc
    h = .75 if crouch else 1.0
    parts = [cyl((x, y, z + .45 * h), .11, .9 * h, m), cyl((x, y, z + 1.15 * h), .2, .62 * h, m),
             sphere((x, y, z + 1.55 * h), .13, m), sphere((x, y, z + 1.62 * h), .15, M["olive"], (1, 1, .55)),
             cyl((x + .15 * math.cos(yaw), y + .15 * math.sin(yaw), z + 1.25 * h), .03, 1.0, M["steel"],
                 (math.radians(90), 0, yaw - math.pi / 2), 6)]
    return parts


def tree(x, y, z=0, s=1.0, rnd=None):
    s *= rnd.uniform(.8, 1.2) if rnd else 1
    cyl((x, y, z + 1.6 * s), .25 * s, 3.2 * s, M["trunk"], verts=6)
    for k, (r, h, zz) in enumerate(((3.0, 5.5, 4.8), (2.3, 4.5, 7.4), (1.5, 3.6, 9.8))):
        cone((x, y, z + zz * s), r * s, h * s, M["pine"])


def sandbag_run(a, b, z=0, rows=2, m=None):
    a, b = Vector((a[0], a[1], 0)), Vector((b[0], b[1], 0))
    d = b - a
    n = max(1, int(d.length / .55))
    yaw = math.atan2(d.y, d.x)
    for r in range(rows):
        for i in range(n):
            p = a + d * ((i + .5 * (r % 2)) / n)
            cube((p.x, p.y, z + .16 + r * .28), (.55, .32, .26), m or M["sandbag"], (0, 0, yaw))


def wire_line(pts, z=0, hedgehog_every=9.0):
    """Barbed wire run along the ground with steel hedgehogs (true scale ~1.2 m)."""
    dist = 0
    for a, b in zip(pts, pts[1:]):
        a, b = Vector((a[0], a[1], 0)), Vector((b[0], b[1], 0))
        d = b - a
        L = d.length
        yaw = math.atan2(d.y, d.x)
        n = int(L / 3)
        for i in range(n + 1):
            p = a + d * (i / max(n, 1))
            cyl((p.x, p.y, z + .6), .06, 1.2, M["board"], verts=5)
        coils = int(L / .9)
        for i in range(coils):
            p = a + d * ((i + .5) / coils)
            bpy.ops.mesh.primitive_torus_add(major_radius=.5, minor_radius=.04, location=(p.x, p.y, z + .45),
                                             rotation=(0, math.radians(90), yaw))
            give(bpy.context.active_object, M["steel"])
        s = 0
        while s < L:
            if (dist + s) % hedgehog_every < 1e-3 or s == 0:
                p = a + d * (s / L) + Vector((-d.y, d.x, 0)).normalized() * 1.4
                for ang in (0, 60, 120):
                    cube((p.x, p.y, .6), (.1, .1, 1.7), M["steel"], (math.radians(ang), math.radians(52), yaw + math.radians(ang)))
            s += hedgehog_every
        dist += L


def bunker(x, y, yaw=0):
    cube((x, y, 1.0), (6, 4.5, 2.0), M["concrete"], (0, 0, yaw))
    cube((x, y, 2.15), (6.4, 4.9, .3), M["concrete"], (0, 0, yaw))
    cube((x + 2.27 * math.sin(-yaw) * 0, y + 2.27, 1.3), (3.2, .1, .28), M["smoke"], (0, 0, yaw))   # firing slit
    sandbag_run((x - 3.5, y + 3.0), (x + 3.5, y + 3.0), 0, 2)


def tank(x, y, z=0, yaw=0):
    cube((x, y, z + .8), (3.4, 6.6, 1.1), M["olive"], (0, 0, yaw))
    cube((x, y - .3, z + 1.65), (2.4, 3.0, .7), M["olive"], (0, 0, yaw))
    cyl((x, y + 2.6, z + 1.7), .09, 4.2, M["steel"], (math.radians(90), 0, yaw))
    for s in (1, -1):
        cube((x + s * 1.55, y, z + .5), (.55, 6.8, .9), M["steel"], (0, 0, yaw))


def crater(x, y, r):
    bpy.ops.mesh.primitive_torus_add(major_radius=r, minor_radius=r * .22, location=(x, y, 0), rotation=(0, 0, 0))
    o = bpy.context.active_object
    o.scale = (1, 1, .45)
    give(o, M["mud"])
    cyl((x, y, .02), r * 1.6, .03, M["scorch"], verts=24)
    cyl((x, y, .04), r * .85, .02, M["smoke"], verts=20)


def flames(pts, height=2.2, rnd=None):
    for a, b in zip(pts, pts[1:]):
        a, b = Vector((a[0], a[1], 0)), Vector((b[0], b[1], 0))
        n = int((b - a).length / .7)
        for i in range(n):
            p = a + (b - a) * (i / n) + Vector((rnd.uniform(-.6, .6), rnd.uniform(-.6, .6), 0))
            h = height * rnd.uniform(.5, 1.2)
            cone((p.x, p.y, h / 2), rnd.uniform(.3, .55), h, M["fire"])
            cone((p.x, p.y, h * .3), rnd.uniform(.5, .8), h * .6, M["ember"])
        cyl(((a.x + b.x) / 2, (a.y + b.y) / 2, .03), 1, .02, M["scorch"], verts=6)


# ------------------------------------------------------------------ the Mire

def mire_creature():
    """One distinct Mire creature (~1.4 m long, 0.9 m at the shoulder): a hunched tar body on four limbs,
    clawed forelimbs, ember eye-slits and cracks, and drips that tie it to the underlay."""
    v = [(0, -.38, .55), (0, -.05, .72), (0, .3, .84), (0, .52, .76), (0, .72, .6),      # pelvis .. head
         (.26, .36, .74), (.44, .55, .42), (.4, .8, .05), (.37, .95, .02),                # fore L + claw
         (-.26, .36, .74), (-.42, .5, .44), (-.4, .74, .05), (-.36, .9, .02),             # fore R + claw
         (.2, -.36, .5), (.3, -.2, .26), (.24, -.48, .02),                                 # hind L
         (-.2, -.36, .5), (-.3, -.22, .26), (-.24, -.5, .02)]                              # hind R
    e = [(0, 1), (1, 2), (2, 3), (3, 4), (2, 5), (5, 6), (6, 7), (7, 8), (2, 9), (9, 10), (10, 11), (11, 12),
         (0, 13), (13, 14), (14, 15), (0, 16), (16, 17), (17, 18)]
    r = [.22, .27, .29, .15, .17, .11, .08, .06, .015, .11, .08, .06, .015, .11, .08, .05, .11, .08, .05]
    parts = [skin("body", v, e, r, M["creature"])]
    jaw = skin("jaw", [(0, .7, .52), (0, .86, .42)], [(0, 1)], [.1, .04], M["creature"])
    parts.append(jaw)
    rnd = random.Random(4)
    for i in range(7):   # spines / tar nodules along the back
        t = i / 6
        p = (rnd.uniform(-.08, .08), -.35 + t * .75, .8 + math.sin(t * math.pi) * .18)
        parts.append(skin(f"spine{i}", [p, (p[0] * 1.5, p[1] - .12, p[2] + .22)], [(0, 1)], [.06, .01], M["creature"]))
    for i in range(3):   # drips from the belly to the ground
        p = (rnd.uniform(-.12, .12), -.2 + i * .22, .5)
        parts.append(skin(f"drip{i}", [p, (p[0], p[1], .25), (p[0] * 1.3, p[1] + .05, .0)], [(0, 1), (1, 2)], [.05, .025, .06], M["creature"]))
    for sx in (1, -1):   # ember eye-slits
        parts.append(sphere((sx * .065, .79, .64), .028, M["eye"], (1.7, 1, .6), 1))
    for i in range(5):   # glowing cracks between the back plates
        t = (i + .5) / 5
        parts.append(sphere((rnd.uniform(-.1, .1), -.3 + t * .65, .9 + math.sin(t * math.pi) * .14), .022, M["ember"], (1, 2.4, .4), 1))
    body = join(parts, "mire")
    return body, []


class Mire:
    """Instances the creature and lays down the underlay as one metaball field."""

    def __init__(self, res=.45):
        self.proto, self.eyes = mire_creature()
        self.proto.location = (0, 0, -100)
        mb = bpy.data.metaballs.new("underlay")
        mb.resolution = mb.render_resolution = res
        mb.threshold = .5
        self.under = link(bpy.data.objects.new("underlay", mb))
        mb.materials.append(M["under"])
        self.mb = mb
        self.count = 0
        self.blobs = 0

    def blob(self, x, y, z, r, flat=.45):
        e = self.mb.elements.new(type="ELLIPSOID")
        e.co = (x, y, z)
        e.radius = r
        e.size_x = e.size_y = 1.0
        e.size_z = flat
        self.blobs += 1

    def body(self, x, y, z, yaw, pitch=0.0, roll=0.0, s=1.0):
        o = link(bpy.data.objects.new("m", self.proto.data))
        o.location = (x, y, z)
        o.rotation_euler = (pitch, roll, yaw)
        o.scale = (s, s, s)
        for e_ in self.eyes:   # eyes follow each instance
            eo = link(bpy.data.objects.new("e", e_.data))
            eo.parent = o
            eo.location = e_.location - self.proto.location if False else e_.matrix_local.translation
            eo.scale = e_.scale
        self.count += 1
        return o

    def field(self, density, height, x0, x1, y0, y1, step, rnd, heading=-math.pi / 2,
              bodies_per_cell=1.0, submerge=True, pitch_fn=None):
        """density(x, y) in [0, 1]; height(x, y) = ground z. Lays the slick where density is high and creatures
        everywhere it is positive: standing free where it is thin, wading half-submerged where it is thick."""
        y = y0
        while y < y1:
            x = x0
            while x < x1:
                jx, jy = x + rnd.uniform(-step * .45, step * .45), y + rnd.uniform(-step * .45, step * .45)
                d = density(jx, jy)
                gz = height(jx, jy)
                if d > .45:
                    thick = (d - .45) / .55
                    self.blob(jx, jy, gz + .1 + thick * .35, step * (.85 + thick * .55), .32 + thick * .25)
                if d > .05 and rnd.random() < d * bodies_per_cell:
                    thick = max(0, (d - .45) / .55)
                    sink = rnd.uniform(.25, .65) * thick if submerge else 0
                    p = pitch_fn(jx, jy) if pitch_fn else 0
                    self.body(jx, jy, gz + thick * .45 - sink, heading + rnd.uniform(-.6, .6),
                              p + rnd.uniform(-.15, .2), rnd.uniform(-.12, .12), rnd.uniform(.85, 1.15))
                x += step
            y += step


# ------------------------------------------------------------------ scenes

def scene_creature():
    reset()
    ground(30, .25, lambda x, y: .06 * math.sin(x * .7) * math.cos(y * .5), M["mud"])
    mire = Mire(res=.1)
    mire.body(.4, -.6, 0, math.pi + .55)                       # a free walker, heading for the soldier
    rnd = random.Random(2)
    for i in range(40):                                          # the underlay puddle it walked out of
        a_, rr = rnd.uniform(0, 6.28), 1.5 * math.sqrt(rnd.random())
        mire.blob(-1.4 + math.cos(a_) * rr * 1.3, 1.6 + math.sin(a_) * rr, .02, .55, .3)
    mire.body(-1.6, 1.8, -.45, math.pi + .3, math.radians(-14))  # one rising out of it, still half tar
    mire.body(-.4, 2.6, -.62, math.pi - .4, math.radians(-25), s=.9)
    for i in range(9):                                           # the trail that still ties the walker to it
        mire.blob(.1 - i * .17, -.1 + i * .2, .0, .3 - i * .01, .2)
    soldier((-3.4, -2.4, 0), math.radians(40))
    camera((4.8, .6, 2.3), (-.7, .3, .45), 34)
    render("1_creature")


def scene_forest():
    reset()
    H = lambda x, y: .8 * math.sin(x * .03) + .6 * math.cos(y * .04)
    ground(170, 1.0, H, M["grass"])
    rnd = random.Random(21)
    trees = []
    for i in range(170):
        x, y = rnd.uniform(-70, 70), rnd.uniform(-5, 80)
        if abs(x + 10 - y * .25) < 5:   # an old track through the wood
            continue
        trees.append((x, y))
        tree(x, y, H(x, y), 1.0, rnd)
    for p in [(-25, -38), (-12, -40), (4, -39), (18, -41)]:   # a rifle line waiting at the treeline
        for k in range(4):
            soldier((p[0] + k * 1.6, p[1], H(p[0], p[1])), math.radians(90), crouch=True)

    def dens(x, y):
        # a broad flow out of the wood toward the rifle line; it parts round every trunk and joins again behind
        core = math.exp(-((x - (y - 10) * .22) / 26) ** 2)
        front = 1 / (1 + math.exp(-(y + 8) / 3.5))
        lobe = math.exp(-((x + 30) / 8) ** 2) * math.exp(-((y + 12) / 8) ** 2) * .9   # a lobe running ahead
        d = max(core * front, lobe)
        for tx, ty in trees:
            dd = (x - tx) ** 2 + (y - ty) ** 2
            if dd < 6:
                d *= dd / 6
        return d * (1 if y < 70 else 0)
    mire = Mire(res=.7)
    mire.field(dens, H, -60, 50, -25, 70, 1.6, rnd, bodies_per_cell=.75)
    print("forest bodies", mire.count, "blobs", mire.blobs)
    camera((48, -82, 62), (-6, 4, 0), 30)
    render("2_forest")


def scene_trench():
    reset()
    trench = [Vector((-60, -2, 0)), Vector((-38, 2, 0)), Vector((-22, -3, 0)), Vector((-6, 2, 0)), Vector((10, -2, 0)),
              Vector((26, 3, 0)), Vector((44, -1, 0)), Vector((62, 2, 0))]

    def H(x, y):
        d = polyline_dist(Vector((x, y, 0)), trench)
        if d < 1.1:
            return -1.5
        if d < 1.6:
            return -1.5 + (d - 1.1) / .5 * 1.5
        if d < 3.2:
            return .55 * math.sin((d - 1.6) / 1.6 * math.pi)
        return 0.0
    ground(150, .4, H, M["mud"])
    for a, b in zip(trench, trench[1:]):   # sandbag parapet on the enemy side
        n = Vector((-(b - a).y, (b - a).x, 0)).normalized() * 1.9
        sandbag_run(a + n, b + n, .35, 1, M["board"])
        # duckboards
        cube(((a.x + b.x) / 2, (a.y + b.y) / 2, -1.45), ((b - a).length, 1.6, .06), M["board"], (0, 0, math.atan2((b - a).y, (b - a).x)))
    wire = [(-60, 14), (-30, 16), (0, 13), (30, 16), (60, 14)]
    wire_line(wire)
    bunker(30, -9)
    rnd = random.Random(5)
    # squads in the trench (the left section holds; the centre is flooding)
    for x in list(range(-56, -16, 3)) + list(range(22, 58, 3)):
        p = Vector((x, 0, 0))
        best = min(((seg_dist(p, a, b)[0], a + (b - a) * seg_dist(p, a, b)[1]) for a, b in zip(trench, trench[1:])), key=lambda q: q[0])[1]
        for q in soldier((best.x, best.y + .4, -1.5 + .1), math.radians(90)):
            pass
        if rnd.random() < .5:   # muzzle flash
            sphere((best.x + .3, best.y + 1.6, -.05), .14, M["fire"], sub=1)

    def dens(x, y):
        # the mass pressed up against the wire everywhere, breaching in the centre and in front of the bunker
        d = 0.0
        if y > 13:
            d = min(1, .45 + (y - 13) / 10) * front(-y, -44, x, 3, 8) * wobble(x, y)
            d *= 1 if abs(x) < 52 else max(0, 1 - (abs(x) - 52) / 6)
        breach = math.exp(-((x + 2) / 11) ** 2)
        if 1.0 < y <= 13:
            d = max(d, breach * 1.0)
        if -4 < y <= 1.0:   # pouring into the trench and filling it
            d = max(d, math.exp(-((x + 4) / 13) ** 2) * 1.0)
        if -12 < y <= -4:   # a lip that has crossed the trench
            d = max(d, math.exp(-((x + 4) / 7) ** 2) * (1 - (-4 - y) / 8) * .85)
        bk = math.exp(-((x - 30) / 5) ** 2) * math.exp(-((y + 4) / 5) ** 2)   # climbing the bunker's face
        return max(d, bk * .9)

    def Hm(x, y):   # where the slick piles: up and over the wire, and flooding the trench to its brim
        base = H(x, y)
        wired = min(abs(y - 14.5), 4)
        pile = max(0, 1.6 * (1 - wired / 4)) * (1 - math.exp(-((x + 2) / 11) ** 2) * .6)
        if base < 0 and abs(x + 4) < 16:
            base = -.25   # the trench is full of tar here
        bk = 2.2 * math.exp(-((x - 30) / 4.5) ** 2) * math.exp(-((y + 6) / 3) ** 2)
        return base + pile + bk

    def pitch(x, y):
        if 12 < y < 17:
            return math.radians(-35)   # climbing over the wire
        if abs(x - 30) < 5 and -8 < y < -2:
            return math.radians(-55)   # scaling the bunker
        return 0
    mire = Mire(res=.6)
    mire.field(dens, Hm, -60, 60, -12, 52, 1.35, rnd, bodies_per_cell=.85, pitch_fn=pitch)
    print("trench bodies", mire.count, "blobs", mire.blobs)
    camera((26, -40, 30), (-2, 6, -1), 30)
    render("3_trench")


def scene_split():
    reset()
    H = lambda x, y: .5 * math.sin(x * .05 + y * .02)
    ground(170, 1.0, H, M["grass"])
    rnd = random.Random(8)
    craters = [(-6, 34, 3.2), (5, 38, 2.8), (14, 31, 3.0), (-15, 40, 2.6)]
    for c in craters:
        crater(*c)
    fire = [(-11, 12), (-3, 14), (5, 12), (12, 13.5)]   # ground fire laid by the flame squad across the path
    flames(fire, 2.6, rnd)
    for x in range(-12, 14, 3):
        soldier((x, 2, H(x, 2)), math.radians(90), crouch=True)
    for x in range(-34, 36, 4):
        soldier((x, -10, H(x, -10)), math.radians(90), crouch=True)

    def dens(x, y):
        # the mass behind, holed by the shells; it parts round the fire and runs on as two lobes
        d = front(y, 18, x, 2.5, 4) * math.exp(-(x / 32) ** 2) * wobble(x, y) * (1 if y < 62 else 0)
        for cx, cy, r in craters:
            dd = math.hypot(x - cx, y - cy)
            if dd < r * 2.3:
                d *= max(0, (dd - r) / (r * 1.3)) ** 2
        for sx in (-1, 1):   # the two lobes round the fire's ends, coming on toward the rifle line
            lx = sx * 21 - sx * max(0, 12 - y) * .35
            d = max(d, math.exp(-((x - lx) / 6.5) ** 2) * front(y, -2, x, 2, 2) * (1 if y < 24 else 0) * .95)
        fd = polyline_dist(Vector((x, y, 0)), [Vector((p[0], p[1], 0)) for p in fire])
        if fd < 6.5:
            d *= max(0, (fd - 3) / 3.5)
        return d
    mire = Mire(res=.7)
    mire.field(dens, H, -50, 50, -6, 60, 1.5, rnd, bodies_per_cell=.7)
    for cx, cy, r in craters:   # thrown clear by the blasts: separate bodies, some still in the air
        for i in range(12):
            a_ = rnd.uniform(0, 2 * math.pi)
            dd = r * rnd.uniform(1.0, 2.6)
            air = rnd.random() < .35
            x, y = cx + math.cos(a_) * dd, cy + math.sin(a_) * dd
            mire.body(x, y, rnd.uniform(1.5, 4.5) if air else 0, rnd.uniform(0, 6.28),
                      rnd.uniform(-1.4, 1.4) if air else 0, rnd.uniform(-1, 1) if air else 0)
            if not air and rnd.random() < .6:
                mire.blob(x, y, 0, .7, .25)   # splash
    print("split bodies", mire.count, "blobs", mire.blobs)
    camera((40, -40, 44), (0, 18, 0), 30)
    render("4_split")


def scene_base():
    reset()
    ground(170, 1.0, lambda x, y: 0, M["grass"])
    rnd = random.Random(13)
    cyl((0, -10, .03), 34, .06, M["mud"], verts=48)   # ring base hardstanding
    cyl((0, -10, .5), 7, 6, M["concrete"], verts=8)        # headquarters
    cube((0, -10, 3.7), (9, 9, .5), M["roof"], (0, 0, math.radians(22.5)))
    cube((0, -10, 4.4), (3, 3, 1.2), M["team"])
    # the facility being engulfed: a vehicle works (18 x 14 x 8 m)
    cube((14, 12, 4.0), (18, 14, 8), M["concrete"], (0, 0, math.radians(-25)))
    cube((14, 12, 8.2), (18.6, 14.6, .5), M["roof"], (0, 0, math.radians(-25)))
    cube((9.5, 8.5, 2.6), (5.2, .2, 5), M["steel"], (0, 0, math.radians(-25)))   # bay door
    tank(-8, 14, 0, math.radians(20))
    tank(-14, 4, 0, math.radians(-10))
    for x in range(-12, 10, 3):
        for q in soldier((x, -1, 0), math.radians(90)):
            pass
    sandbag_run((-24, 22), (-2, 30), 0, 2)
    cyl((-28, 18, 3), .6, 6, M["concrete"], verts=8)   # perimeter turret
    cube((-28, 18, 6.4), (1.8, 1.8, 1), M["steel"])

    def dens(x, y):
        d = front(y, 24, x, 3, 6) * wobble(x, y) * (1 if y < 70 else 0)
        d = max(d, math.exp(-((x - 16) / 14) ** 2) * math.exp(-((y - 12) / 11) ** 2))      # round the works
        d = max(d, math.exp(-((x + 8) / 7) ** 2) * math.exp(-((y - 14) / 7) ** 2))         # swallowing the tank
        d = max(d, math.exp(-((x + 30) / 6) ** 2) * front(y, 8, x, 2, 3) * .9)              # a tongue round the turret
        d = max(d, math.exp(-((x + 14) / 5) ** 2) * math.exp(-((y - 7) / 6) ** 2) * .7)
        return d

    def Hm(x, y):   # heaped against the works' far wall and up over its roof edge; humped over the tank
        p = Vector((x - 14, y - 12, 0))
        c, s = math.cos(math.radians(25)), math.sin(math.radians(25))
        lx, ly = p.x * c - p.y * s, p.x * s + p.y * c
        h = 0
        if abs(lx) < 9.5 and abs(ly) < 7.5:
            h = 8.3 * min(1, max(0, (ly + 7.5) / 15) * 1.6)   # over the roof from the far side
        elif abs(lx) < 13 and 7 < ly < 16:
            h = 7.5 * max(0, 1 - (ly - 7.5) / 8.5)            # the ramp up the wall
        h = max(h, 2.6 * math.exp(-((x + 8) / 4.5) ** 2) * math.exp(-((y - 14) / 5.5) ** 2))
        return h

    def pitch(x, y):
        p = Vector((x - 14, y - 12, 0))
        c, s = math.cos(math.radians(25)), math.sin(math.radians(25))
        ly = p.x * s + p.y * c
        return math.radians(-50) if 6 < ly < 14 and abs(p.x * c - p.y * s) < 12 else 0
    mire = Mire(res=.7)
    mire.field(dens, Hm, -45, 45, 0, 62, 1.5, rnd, bodies_per_cell=.75, pitch_fn=pitch)
    print("base bodies", mire.count, "blobs", mire.blobs)
    camera((-62, -8, 42), (8, 14, 2), 30)
    render("5_base")


SCENES = {"creature": scene_creature, "forest": scene_forest, "trench": scene_trench, "split": scene_split, "base": scene_base}
for name, fn in SCENES.items():
    if ONLY and name not in ONLY:
        continue
    fn()
