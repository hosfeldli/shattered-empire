"""The Worm (2026-12-19 follow-up to the Mire, PLAN Workstream K): on a boss wave part of the Mire fuses into one
huge tar worm that arcs through the air, splashes back into the slick where it lands, churns under the ground as a
mound and erupts out of it as a worm again, burrowing toward the base. Game scale (metres; soldier 1.75 m, tank 6.6 m).
Reuses the Mire mockups' world (../mire/mire_world.py: materials, props, the creature and the metaball slick).

Run: blender -b --factory-startup -P worm_world.py -- <outdir> [gather arc impact mound erupt]
"""
import bpy, math, random, sys, os, time
from mathutils import Vector, Euler

HERE = os.path.dirname(os.path.abspath(__file__))
ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT = ARGS[0]
ONLY = set(ARGS[1:])
os.makedirs(OUT, exist_ok=True)
# mire_world reads the same argv: with only our scene names after the out dir it renders none of its own
sys.path.insert(0, os.path.join(HERE, "..", "mire"))
import mire_world as mw  # noqa: E402

# ------------------------------------------------------------------ worm materials


def worm_materials():
    M = mw.M
    # the hide: the Mire's tar, a little coarser, with sparse cracks (the creature's material at worm scale)
    M["hide"] = mw.m_tar("hide", .55, .68, 3.0, .1)
    # its own glow: molten bands between the segments and dorsal vents (much brighter, regular, unlike the cracks)
    M["band"] = mw.m_glow("band", (1.0, .30, .04), 9)
    M["vent"] = mw.m_glow("vent", (1.0, .45, .08), 14)
    M["maw"] = mw.m_glow("maw", (1.0, .12, .02), 18)
    M["tooth"] = mw.m_flat("tooth", (.07, .06, .055), .35)
    M["rubble"] = mw.m_flat("rubble", (.20, .15, .10), .95)
    M["crack"] = mw.m_glow("crack", (1.0, .22, .03), 7)


# ------------------------------------------------------------------ the worm


def catmull(pts, t):
    """A point on a Catmull-Rom spline through pts at t in [0, 1]."""
    n = len(pts) - 1
    f = min(n - 1e-6, max(0.0, t * n))
    i = int(f)
    u = f - i
    p0, p1, p2, p3 = pts[max(0, i - 1)], pts[i], pts[i + 1], pts[min(n, i + 2)]
    return .5 * ((2 * p1) + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u * u * u)


def worm(pts, radius=1.9, segs=26, maw_open=.7, visible=lambda p: True, rnd=None):
    """A segmented tar worm along the spline pts (head first): ridged segments, molten bands between them, a row of
    dorsal vents, a ringed maw of teeth with a molten throat. Segments for which visible(p) is False (under the ground)
    are skipped."""
    pts = [Vector(p) for p in pts]
    M = mw.M
    rnd = rnd or random.Random(1)
    up = Vector((0, 0, 1))
    for k in range(segs):
        t = k / segs
        p = catmull(pts, t)
        tan = (catmull(pts, min(1, t + .01)) - catmull(pts, max(0, t - .01))).normalized()
        # head end thick, tapering to the tail; the first segments flare into the maw
        r = radius * (1.0 if t < .55 else 1.0 - (t - .55) / .45 * .62) * (1.08 if k < 2 else 1)
        if not visible(p):
            continue
        q = tan.to_track_quat("Z", "Y")
        seg = 2.2 * radius / 1.9
        bpy.ops.mesh.primitive_uv_sphere_add(segments=20, ring_count=10, radius=1, location=p)
        o = bpy.context.active_object
        o.rotation_mode = "QUATERNION"
        o.rotation_quaternion = q
        o.scale = (r, r * .94, seg * .62)
        bpy.ops.object.shade_smooth()
        mw.give(o, M["hide"])
        # the ridge: a raised collar at the back of each segment, molten in its seam
        bpy.ops.mesh.primitive_torus_add(major_radius=r * .93, minor_radius=r * .16, location=p - tan * seg * .5)
        ri = bpy.context.active_object
        ri.rotation_mode = "QUATERNION"
        ri.rotation_quaternion = q
        bpy.ops.object.shade_smooth()
        mw.give(ri, M["hide"])
        bpy.ops.mesh.primitive_torus_add(major_radius=r * .97, minor_radius=r * .055, location=p - tan * seg * .36)
        b = bpy.context.active_object
        b.rotation_mode = "QUATERNION"
        b.rotation_quaternion = q
        mw.give(b, M["band"])
        # dorsal vents: two glowing slits on the back of every other segment
        side = tan.cross(up)
        if side.length < .1:
            side = Vector((1, 0, 0))
        side.normalize()
        back = side.cross(tan).normalized()
        if back.z < 0:
            back = -back
        if k % 2 == 0 and k > 1:
            for s in (-1, 1):
                v = mw.sphere(p + back * r * .9 + side * s * r * .32, .2 * r / 1.9, M["vent"], (1, 1, 1), 1)
                v.rotation_mode = "QUATERNION"
                v.rotation_quaternion = q
                v.scale = (.55 * r / 1.9, .25 * r / 1.9, 1.6 * r / 1.9)
            # spines along the ridge line
            s0 = p + back * r * .95 - tan * seg * .2
            mw.cone(s0 + back * .5, .32 * r / 1.9, 1.2 * r / 1.9, M["tooth"]).rotation_euler = back.to_track_quat("Z", "Y").to_euler()
    # the maw: a ring of inward-hooked teeth round a molten throat, opening along the head's direction
    head = catmull(pts, 0)
    tan = (catmull(pts, .01) - head).normalized()
    fwd = -tan
    if visible(head):
        mouth = head + fwd * radius * .55
        q = fwd.to_track_quat("Z", "Y")
        bpy.ops.mesh.primitive_torus_add(major_radius=radius * (.75 + .35 * maw_open), minor_radius=radius * .22, location=mouth)
        lip = bpy.context.active_object
        lip.rotation_mode = "QUATERNION"
        lip.rotation_quaternion = q
        bpy.ops.object.shade_smooth()
        mw.give(lip, M["hide"])
        bpy.ops.mesh.primitive_circle_add(vertices=24, radius=radius * (.62 + .3 * maw_open), fill_type="NGON", location=mouth - fwd * .25)
        th = bpy.context.active_object
        th.rotation_mode = "QUATERNION"
        th.rotation_quaternion = q
        mw.give(th, M["maw"])
        side = fwd.cross(Vector((0, 0, 1)))
        if side.length < .1:
            side = Vector((1, 0, 0))
        side.normalize()
        other = fwd.cross(side).normalized()
        for i in range(14):
            a = i / 14 * 2 * math.pi
            rr = radius * (.8 + .35 * maw_open)
            base = mouth + (side * math.cos(a) + other * math.sin(a)) * rr
            tip = mouth + fwd * radius * .5 * (1 + maw_open) + (side * math.cos(a) + other * math.sin(a)) * rr * .45
            d = tip - base
            c = mw.cone(base + d * .5, .2 * radius / 1.9, d.length, M["tooth"])
            c.rotation_euler = d.to_track_quat("Z", "Y").to_euler()


def drips(pts, n, rnd, length=1.0, lo=0.15, hi=.9):
    """Tar strands hanging from / falling off the body (ellipsoids under the spline)."""
    pts = [Vector(p) for p in pts]
    for i in range(n):
        t = rnd.uniform(lo, hi)
        p = catmull(pts, t)
        drop = rnd.uniform(1.5, 9) * length
        mw.sphere(p - Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), 1.6 + drop)), rnd.uniform(.25, .55), mw.M["creature"], (1, 1, rnd.uniform(1.8, 3.2)), 2)


def splash_crown(c, r, rnd, n=26, height=7.0):
    """A crown of tar thrown up where the worm strikes: columns leaning outward with droplets above them."""
    c = Vector(c)
    for i in range(n):
        a = i / n * 2 * math.pi + rnd.uniform(-.1, .1)
        d = Vector((math.cos(a), math.sin(a), 0))
        h = height * rnd.uniform(.5, 1.1)
        base = c + d * r * rnd.uniform(.85, 1.1)
        col = base + d * h * .25 + Vector((0, 0, h * .5))
        o = mw.sphere(col, 1, mw.M["creature"], (.45, .45, h * .55), 1)
        o.rotation_euler = (d * .9 + Vector((0, 0, 1))).to_track_quat("Z", "Y").to_euler()
        for k in range(rnd.randint(1, 3)):
            mw.sphere(base + d * (h * .4 + k * 1.3) + Vector((0, 0, h + k * 1.6 + rnd.uniform(0, 1.5))), rnd.uniform(.2, .5), mw.M["creature"], (1, 1, 1.4), 1)


def rubble(c, r0, r1, n, rnd, air=.3, size=(.4, 1.6)):
    c = Vector(c)
    for i in range(n):
        a = rnd.uniform(0, 2 * math.pi)
        d = rnd.uniform(r0, r1)
        z = rnd.uniform(1, 9) if rnd.random() < air else rnd.uniform(-.1, .3)
        s = rnd.uniform(*size)
        mw.cube((c.x + math.cos(a) * d, c.y + math.sin(a) * d, c.z + z), (s, s * rnd.uniform(.5, 1.2), s * .6), mw.M["rubble"],
                (rnd.uniform(0, 3), rnd.uniform(0, 3), rnd.uniform(0, 3)))


def jpeg(name, w=1600, h=1000):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = w, h
    s = sc.render.image_settings
    s.file_format = "JPEG"
    s.quality = 80
    sc.render.filepath = os.path.join(OUT, name + ".jpg")
    t = time.time()
    bpy.ops.render.render(write_still=True)
    print("RENDERED", name, round(time.time() - t, 1), "s")


def setup():
    mw.reset()
    worm_materials()


def base_props(rnd, ox=0, oy=0):
    """A forward base: HQ, bunker, two tanks, a rifle line behind sandbags (for scale)."""
    M = mw.M
    mw.cyl((ox, oy - 14, .03), 30, .06, M["mud"], verts=48)
    mw.cyl((ox + 2, oy - 22, .5), 7, 6, M["concrete"], verts=8)
    mw.cube((ox + 2, oy - 22, 3.7), (9, 9, .5), M["roof"], (0, 0, math.radians(22.5)))
    mw.cube((ox + 2, oy - 22, 4.4), (3, 3, 1.2), M["team"])
    mw.bunker(ox - 16, oy - 6)
    mw.tank(ox + 14, oy - 4, 0, math.radians(-30))
    mw.tank(ox - 2, oy - 2, 0, math.radians(10))
    mw.sandbag_run((ox - 26, oy + 3), (ox + 26, oy + 3), 0, 2)
    for x in range(-22, 24, 3):
        mw.soldier((ox + x, oy + 1.6, 0), math.radians(90), crouch=True)


# ------------------------------------------------------------------ scenes


def scene_gather():
    """(a) The mass gathers: streams of creatures and slick converge on a heaving heap that fuses and rears up."""
    setup()
    rnd = random.Random(31)
    H = lambda x, y: .4 * math.sin(x * .04) * math.cos(y * .05)
    mw.ground(180, 1.0, H, mw.M["grass"])
    cx, cy = 0, 10

    def dens(x, y):
        r = math.hypot(x - cx, y - cy)
        a = math.atan2(y - cy, x - cx)
        core = math.exp(-(r / 13) ** 2)
        arms = 0
        for k in range(4):   # four streams spiralling in
            aa = a - (k * math.pi / 2 + .5) - r * .035
            arms = max(arms, math.exp(-((math.sin(aa) * r) / 4.5) ** 2) * (1 if math.cos(aa) > 0 else 0) * (1 if r < 60 else 0))
        return min(1, core * 1.2 + arms * .85) * mw.wobble(x, y, .2)

    def Hm(x, y):
        r = math.hypot(x - cx, y - cy)
        return H(x, y) + 5.5 * math.exp(-(r / 7) ** 2)   # the heap where the mass is fusing

    def pitch(x, y):
        r = math.hypot(x - cx, y - cy)
        return math.radians(-40) if 4 < r < 11 else 0
    mire = mw.Mire(res=.75)
    mire.field(dens, Hm, -60, 60, -45, 70, 1.6, rnd, heading=-math.pi / 2, bodies_per_cell=.6, pitch_fn=pitch)
    # creatures on the streams turn toward the centre: re-aim them (they were laid heading -y)
    for o in bpy.data.objects:
        if o.name.startswith("m") and o.data == mire.proto.data and o.location.z > -50:
            o.rotation_euler.z = math.atan2(cy - o.location.y, cx - o.location.x) - math.pi / 2 + rnd.uniform(-.4, .4)
    # the worm rearing out of the heap, still half tar: coils up and over
    pts = [(9, 2, 19), (5, 7, 22), (0, 10, 18), (-1, 10, 11), (0, 9.5, 5), (.5, 10, -2)]
    worm(pts, 2.8, 22, .9, lambda p: p.z > 2.5, rnd)
    drips(pts, 30, rnd, .8, .1, .7)
    # sheets of tar still dragging up its flanks (the fusing)
    for i in range(40):
        a = rnd.uniform(0, 2 * math.pi)
        z = rnd.uniform(3, 9)
        mire.blob(cx + math.cos(a) * (2.6 - z * .08), cy + math.sin(a) * (2.6 - z * .08), z, 1.6, 1.4)
    for x in range(-14, 16, 4):
        mw.soldier((x, -38, H(x, -38)), math.radians(90), crouch=True)
    mw.tank(20, -36, 0, math.radians(-15))
    mw.camera((52, -62, 38), (0, 6, 6), 30)
    jpeg("a_gather")


def scene_arc():
    """(b) Arcing above a base: the worm in flight, head coming down, tar falling off it; tanks and soldiers for scale."""
    setup()
    rnd = random.Random(7)
    mw.ground(220, 1.0, lambda x, y: 0, mw.M["grass"])
    base_props(rnd)
    # it left a slick behind where it launched
    mire = mw.Mire(res=.8)

    def dens(x, y):
        return mw.front(y, 46, x, 3, 6) * mw.wobble(x, y) * (1 if y < 95 else 0) * math.exp(-((x + 10) / 40) ** 2)
    mire.field(dens, lambda x, y: 0, -60, 40, 30, 95, 1.7, rnd, bodies_per_cell=.55)
    # the arc: launched from the slick behind (y ~ 55), apex ~ 28 m, coming down just short of the sandbags
    pts = [(6, 12, 9), (2, 24, 22), (-4, 38, 28), (-9, 52, 22), (-12, 60, 9), (-13, 63, -3)]
    worm(pts, 3.0, 30, .95, lambda p: p.z > -.5, rnd)
    drips(pts, 45, rnd, 1.2, .15, .85)
    # where it leaves the slick: a torn collar of tar
    for i in range(30):
        a = rnd.uniform(0, 2 * math.pi)
        mire.blob(-13 + math.cos(a) * rnd.uniform(1, 4), 63 + math.sin(a) * rnd.uniform(1, 4), rnd.uniform(0, 3), 1.6, .8)
    # its shadow on the ground ahead: the impact telegraph
    mw.cyl((3, 4, .05), 6, .02, mw.M["scorch"], verts=32)
    mw.camera((-70, -55, 32), (-2, 26, 12), 28)
    jpeg("b_arc")


def scene_impact():
    """(c) The impact: the head drives into the ground, a crown of tar splashes out and the body melts into a pool."""
    setup()
    rnd = random.Random(12)
    mw.ground(180, .8, lambda x, y: 0, mw.M["grass"])
    mw.tank(22, -10, 0, math.radians(30))
    for x in range(-18, 10, 3):
        mw.soldier((x, -26, 0), math.radians(90), crouch=True)
    mw.sandbag_run((-22, -24), (12, -24), 0, 2)
    mw.cyl((0, 0, .04), 15, .02, mw.M["scorch"], verts=40)
    # the pool it becomes: thick at the centre, fingers running out
    mire = mw.Mire(res=.6)

    def dens(x, y):
        r = math.hypot(x, y)
        a = math.atan2(y, x)
        fingers = 1 + .35 * math.sin(a * 7 + 1) + .2 * math.sin(a * 13)
        return min(1, 1.25 * math.exp(-(r / (11 * fingers)) ** 2))
    mire.field(dens, lambda x, y: 1.2 * math.exp(-(math.hypot(x, y) / 5) ** 2), -26, 26, -22, 26, 1.3, rnd, bodies_per_cell=.5)
    splash_crown((0, 0, 0), 6.5, rnd, 30, 8)
    # the rest of the body still coming down into it, half melted: the segments slump into a mound
    pts = [(0, 1, -2), (0, 3, 4), (1, 8, 10), (3, 16, 14), (5, 24, 13)]
    worm(pts, 3.0, 18, .3, lambda p: p.z > 1.0, rnd)
    drips(pts, 30, rnd, .6, .2, 1.0)
    for i in range(50):   # the melting: blobs sliding off the body into the pool
        t = rnd.uniform(0, .5)
        p = catmull([Vector(q) for q in pts], t)
        mire.blob(p.x + rnd.uniform(-2, 2), p.y + rnd.uniform(-2, 2), max(.5, p.z * rnd.uniform(.3, 1)), 1.8, 1.0)
    # creatures flung by the blow
    for i in range(26):
        a = rnd.uniform(0, 2 * math.pi)
        d = rnd.uniform(8, 20)
        mire.body(math.cos(a) * d, math.sin(a) * d, rnd.uniform(1, 7), rnd.uniform(0, 6.28), rnd.uniform(-1.5, 1.5), rnd.uniform(-1, 1))
    rubble((0, 0, 0), 4, 14, 40, rnd, .35, (.3, 1.0))
    mw.camera((-46, -52, 30), (0, 2, 3), 30)
    jpeg("c_impact")


def scene_mound():
    """(d) Submerged: a churning mound that ploughs under the ground toward the lines, cracking it, tar welling up."""
    setup()
    rnd = random.Random(23)
    path = [Vector((-6, 70, 0)), Vector((-2, 48, 0)), Vector((6, 30, 0)), Vector((4, 14, 0))]
    head = path[-1]

    def furrow(x, y):
        p = Vector((x, y, 0))
        d = mw.polyline_dist(p, path)
        dh = (p - head).length
        hump = 5.5 * math.exp(-(dh / 7.5) ** 2)                       # the head: the ground domes up over it
        ridge = 2.2 * math.exp(-(d / 3.6) ** 2) * (1 if p.y > head.y - 2 else 0)   # the furrow behind
        churn = .6 * math.sin(x * 1.3 + y * .9) * math.cos(y * 1.7) * math.exp(-(dh / 7) ** 2)
        return hump + ridge + churn
    mw.ground(160, .5, furrow, mw.M["mud"])
    # grass beyond the furrow (a flat disk below the mud, so the furrow reads as torn ground)
    mw.cyl((0, 0, -.05), 80, .02, mw.M["grass"], verts=48)
    # glowing cracks radiating from the dome and along the furrow; tar welling up through them
    mire = mw.Mire(res=.55)
    for i in range(16):
        a = i / 16 * 2 * math.pi + rnd.uniform(-.2, .2)
        L = rnd.uniform(4, 9)
        for k in range(int(L / .7)):
            r = 1 + k * .7
            x, y = head.x + math.cos(a + k * .05) * r, head.y + math.sin(a + k * .05) * r
            mw.cube((x, y, furrow(x, y) + .02), (.75, .14, .1), mw.M["crack"], (0, 0, a))
    for t in [i / 40 for i in range(40)]:
        n = len(path) - 1
        f = t * n
        i0 = min(n - 1, int(f))
        p = path[i0].lerp(path[i0 + 1], f - i0)
        side = rnd.uniform(-1.6, 1.6)
        mw.cube((p.x + side, p.y, furrow(p.x + side, p.y) + .02), (.18, 1.1, .1), mw.M["crack"], (0, 0, rnd.uniform(-.4, .4)))
        if rnd.random() < .6:
            mire.blob(p.x + side * .5, p.y, furrow(p.x, p.y) + .1, 1.2, .35)
    for i in range(60):   # the churning tar breaking through the dome
        a = rnd.uniform(0, 2 * math.pi)
        r = rnd.uniform(0, 3.5)
        x, y = head.x + math.cos(a) * r, head.y + math.sin(a) * r
        mire.blob(x, y, furrow(x, y) + rnd.uniform(-.2, .6), rnd.uniform(1.3, 2.2), .55)
    rubble((head.x, head.y, 2.5), 2, 7, 30, rnd, .15, (.25, .8))
    # behind: the pool where it went down; ahead: the trench line it is heading for
    def dens(x, y):
        return min(1, 1.2 * math.exp(-((x + 6) / 12) ** 2 - ((y - 78) / 10) ** 2))
    mire.field(dens, lambda x, y: 0, -26, 16, 64, 92, 1.4, rnd, bodies_per_cell=.5)
    mw.sandbag_run((-24, -4), (26, -6), 0, 2)
    for x in range(-20, 24, 3):
        mw.soldier((x, -7.5, 0), math.radians(90), crouch=True)
    mw.tank(-14, -14, 0, math.radians(5))
    mw.bunker(16, -16)
    mw.camera((30, -16, 20), (3, 26, 1), 32)
    jpeg("d_mound")


def scene_erupt():
    """(e) The eruption: the ground bursts and the worm rears out of it, maw open, among the defences."""
    setup()
    rnd = random.Random(41)
    mw.ground(180, .8, lambda x, y: 0, mw.M["grass"])
    base_props(rnd, 0, -16)
    c = Vector((2, 6, 0))
    # the torn ground: a raised crater lip of earth and rubble round the hole, scorch beyond
    bpy.ops.mesh.primitive_torus_add(major_radius=5.5, minor_radius=1.8, location=c)
    lip = bpy.context.active_object
    lip.scale = (1, 1, .7)
    mw.give(lip, mw.M["mud"])
    mw.cyl((c.x, c.y, .03), 13, .02, mw.M["scorch"], verts=40)
    rubble(c, 4, 18, 70, rnd, .45, (.3, 1.4))
    # radiating cracks
    for i in range(14):
        a = i / 14 * 2 * math.pi + rnd.uniform(-.15, .15)
        for k in range(10):
            r = 6 + k * .8
            mw.cube((c.x + math.cos(a) * r, c.y + math.sin(a) * r, .05), (.85, .15, .08), mw.M["crack"], (0, 0, a))
    # the worm bursting up, leaning toward the base, maw open
    pts = [(-1, -6, 20), (0, -1, 23), (1.5, 4, 17), (2, 6, 9), (2, 6, 1), (2, 6, -6)]
    worm(pts, 3.0, 22, 1.0, lambda p: p.z > .2, rnd)
    drips(pts, 40, rnd, .8, .2, .8)
    # tar sheets sliding off its flanks and pooling round the hole; creatures shaken loose
    mire = mw.Mire(res=.6)
    for i in range(60):
        z = rnd.uniform(0, 10)
        a = rnd.uniform(0, 2 * math.pi)
        rr = 2.6 + (1 - z / 10) * 1.5
        mire.blob(c.x + math.cos(a) * rr, c.y + math.sin(a) * rr, z, rnd.uniform(1.1, 1.8), 1.3)
    for i in range(30):
        a = rnd.uniform(0, 2 * math.pi)
        mire.blob(c.x + math.cos(a) * rnd.uniform(2, 6), c.y + math.sin(a) * rnd.uniform(2, 6), .3, 1.6, .4)
    for i in range(18):
        a = rnd.uniform(0, 2 * math.pi)
        d = rnd.uniform(5, 15)
        mire.body(c.x + math.cos(a) * d, c.y + math.sin(a) * d, rnd.uniform(0, 6), rnd.uniform(0, 6.28), rnd.uniform(-1.2, 1.2), rnd.uniform(-1, 1))
    mw.camera((-34, -52, 22), (1, 3, 11), 32)
    jpeg("e_erupt")


SCENES = {"gather": scene_gather, "arc": scene_arc, "impact": scene_impact, "mound": scene_mound, "erupt": scene_erupt}
for name, fn in SCENES.items():
    if ONLY and name not in ONLY:
        continue
    fn()
