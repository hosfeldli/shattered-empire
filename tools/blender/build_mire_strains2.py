# The Mire's later strains (fb/mire2, 2026-12-28; server/sim/mireStrains.js): the Bulwark (the shield), the Delver (the
# burrower) and the Swarm (the fliers), built and baked with the same kit as build_mire_strains.py (build_mire.py's
# blobs, tubes, voxel remesh, wet surface, decimation, ember vertex colours and VAT export).
#   "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_mire_strains2.py -- <models dir> [--preview <png>]
#
# Design (game space: x right, y up, z forward; feet on y = 0, facing +z), about a metre long, scaled by the client
# (MireStrains.cs: the Bulwark x3.2, the Delver x2.2, the Swarm x1.5):
#   Bulwark  a low, broad mound walking under a shell of overlapping tar plates, a raised front plate like a shield
#            with a seam of embers along each plate's edge, stubby legs hidden beneath. Reads as a wide flat dome.
#   Delver   long and segmented like a centipede's head end, a wedge skull, two great digging claws held forward,
#            bristling spines along the segments. Reads by its length and the claws.
#   Swarm    three small winged things in a knot, each a teardrop body with two broad ragged wings and a glowing belly.
#            Drawn in the air; reads as flapping specks with a glow under them.
# Clips (16 frames each), the same six slots: 0 run, 1 wade, 2 attack, 3 rise, 4 slump, 5 roar.
# Output (Resources/Models): MireBulwark0/1, MireBulwarkVat0/1, MireDelver0/1, MireDelverVat0/1, MireSwarm0/1,
# MireSwarmVat0/1 (.bytes, SEM1 and MVT1).
import bpy, bmesh, sys, os, math
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = open(os.path.join(HERE, 'build_mire.py'), encoding='utf-8').read()
CUT = SRC.index('bpy.ops.wm.read_factory_settings(use_empty=True)\nP = parts()')
NS = {'__name__': 'mire_kit', '__file__': os.path.join(HERE, 'build_mire.py')}
exec(compile(SRC[:CUT], 'build_mire.py', 'exec'), NS)

Blob, Tube = NS['Blob'], NS['Tube']
BODY, LEG, HEAD, SPINE, DRIP, EYE = range(6)
FRAMES = NS['FRAMES']
OUT, PREVIEW = NS['OUT'], NS['PREVIEW']
CLIPS = [('run', 12., 1), ('wade', 10., 1), ('attack', 14., 0), ('rise', 14., 0), ('slump', 11., 0), ('roar', 9., 1)]
NS['CLIPS'] = CLIPS
rot_x, rot_z, smooth = NS['rot_x'], NS['rot_z'], NS['smooth']
LEG_PHASE = {0: 0., 3: 0., 1: math.pi, 2: math.pi, 4: 0., 5: math.pi}


def melt(p, info, name, u, a):
    region, leg, w, glow, phase = info
    e = smooth(u) if name == 'rise' else 1 - smooth(u)
    p = Vector((p.x * (1 + .5 * (1 - e)), p.y * (.05 + .95 * e) - .03 * (1 - e), p.z * (1 + .2 * (1 - e))))
    if name == 'slump': p = rot_z(p, .3 * (1 - e) * (1 if phase > .5 else -1), Vector((0, 0, 0)))
    return p


# ------------------------------------------------------------------ the Bulwark
def bulwark_parts():
    P = [
        Blob((0, .36, -.02), (.46, .26, .50)),       # the body under the shell
        Blob((0, .22, .30), (.30, .16, .22)),        # the low head end
    ]
    for s in (-1, 1):
        P.append(Blob((s * .10, .26, .50), (.032, .012, .03), EYE, glow=1.))
    # the shell: rings of overlapping plates over the back
    for ring, (rr, y, n) in enumerate(((.10, .66, 1), (.30, .58, 6), (.46, .42, 9))):
        for i in range(n):
            t = (i + .5) / n * 2 * math.pi if n > 1 else 0.
            x, z = rr * math.sin(t), rr * math.cos(t) - .04
            out = Vector((x, 0, z)).normalized() if rr > 0 else Vector((0, 0, 0))
            tip = Vector((x, y, z)) + out * .13 + Vector((0, -.06 * ring, 0))
            P.append(Tube([(x, y - .07, z, .15 - ring * .02), (tip.x, tip.y, tip.z, .05)], SPINE, w=(0., 1.), glow=.15 if ring == 2 else 0., phase=i / max(n, 1)))
    # the shield plate raised over the head
    P.append(Tube([(0, .44, .34, .12), (0, .52, .52, .10), (0, .40, .64, .05)], HEAD, w=(.3, .8, 1.), glow=.1))
    for s in (-1, 1):
        P.append(Tube([(s * .16, .46, .38, .09), (s * .26, .44, .56, .06), (s * .22, .32, .62, .03)], HEAD, w=(.3, .8, 1.)))
    for leg, (x, z) in enumerate(((-.36, .26), (.36, .26), (-.38, -.26), (.38, -.26))):
        s = -1 if x < 0 else 1
        P.append(Tube([(x * .8, .24, z, .09), (x + s * .10, .10, z + .04, .075), (x + s * .12, .02, z + .06, .07)], LEG, leg, w=(0., .7, 1.)))
    for k, (x, z) in enumerate(((-.30, .0), (.32, -.12), (0, -.44))):
        P.append(Tube([(x, .22, z, .04), (x, .02, z + .02, .02)], DRIP, w=(0., 1.), phase=k / 3.))
    return P


def bulwark_pose(p, info, clip, f):
    region, leg, w, glow, phase = info
    p = Vector(p)
    name, loop = CLIPS[clip][0], CLIPS[clip][2] == 1
    u = f / FRAMES if loop else f / (FRAMES - 1)
    a = 2 * math.pi * u
    centre = Vector((0, .35, 0))
    if name in ('run', 'wade') and region == LEG and leg >= 0:
        ph = a + LEG_PHASE[leg]
        p.z += w * (.10 if name == 'run' else .06) * math.sin(ph); p.y += w * .06 * max(0., math.cos(ph))
    if name == 'run':
        p = rot_z(p, .04 * math.sin(a), centre); p.y += .015 * math.sin(2 * a)
    elif name == 'wade':
        p = rot_x(p, .03 * math.sin(a), centre)
    elif name == 'attack':
        # it braces: the shell rises and the shield plate drives forward
        up = smooth(u / .55) if u < .55 else 1 - smooth((u - .55) / .2) if u < .75 else 0.
        hit = 0. if u < .55 else smooth((u - .55) / .12) * (1 - smooth((u - .7) / .3))
        if region == HEAD: p.z += w * (.05 * up + .16 * hit); p.y += w * (.08 * up - .06 * hit)
        if region == SPINE: p.y += w * .04 * up
        p = rot_x(p, -.12 * up + .06 * hit, Vector((0, 0, -.4)))
    elif name == 'roar':
        # the plates lift and settle like breathing
        if region == SPINE: p.y += w * .035 * (.5 + .5 * math.sin(a + phase * 6.3))
    elif name in ('rise', 'slump'):
        p = melt(p, info, name, u, a)
    if region == DRIP: p.z -= w * .03 * (.6 + .4 * math.sin(a + phase * 6.3))
    return p


# ------------------------------------------------------------------ the Delver
SEGS = 6


def delver_parts():
    P = []
    for i in range(SEGS):
        z = .30 - i * .17
        r = .17 - i * .014
        P.append(Blob((0, .26 + .02 * math.sin(i), z), (r * 1.15, r * .9, .11), BODY))
        for s in (-1, 1):   # little legs per segment
            P.append(Tube([(s * r * .9, .20, z, .035), (s * (r + .12), .06, z + .03, .025), (s * (r + .14), .01, z + .05, .018)], LEG, 4 + (i + (s > 0)) % 2, w=(0., .7, 1.), phase=i / SEGS))
        P.append(Tube([(0, .26 + r * .7, z, .05), (0, .26 + r * .7 + .13 - i * .01, z - .06, .01)], SPINE, w=(0., 1.), glow=.25, phase=i / SEGS))
    P.append(Tube([(0, .30, .38, .14), (0, .26, .56, .10), (0, .18, .70, .04)], HEAD, w=(.2, .7, 1.)))   # the wedge skull
    for s in (-1, 1):
        P.append(Blob((s * .07, .33, .56), (.025, .01, .03), EYE, glow=1.))
        # the digging claws, held forward like a mole's
        P.append(Tube([(s * .16, .26, .40, .07), (s * .30, .22, .56, .055), (s * .26, .10, .74, .04), (s * .18, .03, .84, .015)], LEG, 0 if s < 0 else 1, w=(0., .5, .9, 1.)))
        for c in (-1, 1):
            P.append(Tube([(s * .26 + c * .03, .10, .74, .02), (s * .22 + c * .04, .02, .88, .006)], LEG, 0 if s < 0 else 1, w=(1., 1.)))
    P.append(Tube([(0, .24, -.62, .06), (0, .16, -.78, .03), (0, .06, -.86, .012)], DRIP, w=(0., .6, 1.), phase=.3))   # the tail
    return P


def delver_pose(p, info, clip, f):
    region, leg, w, glow, phase = info
    p = Vector(p)
    name, loop = CLIPS[clip][0], CLIPS[clip][2] == 1
    u = f / FRAMES if loop else f / (FRAMES - 1)
    a = 2 * math.pi * u
    # the body snakes: a travelling wave down its length
    if name in ('run', 'wade', 'roar'):
        k = .07 if name == 'run' else .04
        p.x += k * math.sin(a - p.z * 5.) * (.3 + .7 * max(0., .4 - p.z))
    if name in ('run', 'wade') and region == LEG:
        if leg in (4, 5):
            ph = a + LEG_PHASE[leg] + phase * 4.
            p.z += w * .06 * math.sin(ph); p.y += w * .05 * max(0., math.cos(ph))
        elif leg in (0, 1):   # the claws scoop
            ph = a + (0 if leg == 0 else math.pi)
            p.z += w * .10 * math.sin(ph); p.y += w * .06 * max(0., -math.cos(ph))
    if name == 'attack':
        # rears the front half up, then drives both claws down
        up = smooth(u / .5) if u < .5 else 1 - smooth((u - .5) / .14) if u < .64 else 0.
        down = 0. if u < .5 else smooth((u - .5) / .14) * (1 - smooth((u - .7) / .3))
        if p.z > -.1:
            t = min(1., (p.z + .1) / .9)
            p = rot_x(p, (-.7 * up + .2 * down) * t, Vector((0, .1, -.1)))
        if region == LEG and leg in (0, 1): p.y += w * .15 * up; p.z += w * .12 * down
    elif name == 'roar':
        if region == SPINE: p.y += w * .03 * math.sin(a * 2 + phase * 6.3)
        if region == LEG and leg in (0, 1): p.x += (1 if p.x > 0 else -1) * w * .06 * (.5 + .5 * math.sin(a))
    elif name in ('rise', 'slump'):
        p = melt(p, info, name, u, a)
    return p


# ------------------------------------------------------------------ the Swarm
FLIERS = ((0., .55, .1, 0.), (-.30, .40, -.20, .35), (.28, .70, -.24, .7))


def swarm_parts():
    P = []
    for k, (x, y, z, ph) in enumerate(FLIERS):
        P.append(Tube([(x, y + .02, z + .16, .06), (x, y, z, .075), (x, y - .01, z - .18, .035), (x, y - .03, z - .30, .01)], BODY, w=(0., 0., 0., 0.), phase=ph))
        P.append(Blob((x, y - .045, z), (.05, .03, .08), EYE, glow=.9, phase=ph))               # the glowing belly
        P.append(Blob((x, y + .03, z + .2), (.04, .03, .04), HEAD, phase=ph))
        for s in (-1, 1):
            P.append(Blob((x + s * .022, y + .045, z + .225), (.012, .006, .012), EYE, glow=1., phase=ph))
            # a broad ragged wing: a fan of thin ribs (leg slot 0 = left, 1 = right, so the pose knows the side)
            for r, (dx, dz) in enumerate(((.30, .06), (.34, -.06), (.26, -.18))):
                P.append(Tube([(x + s * .04, y + .02, z + .03, .03), (x + s * dx * .55, y + .04, z + dz * .5, .022), (x + s * dx, y + .02, z + dz, .014)],
                              LEG, 0 if s < 0 else 1, w=(0., .6, 1.), phase=ph))
            P.append(Blob((x + s * .17, y + .03, z - .02), (.13, .022, .10), LEG, 0 if s < 0 else 1, phase=ph))   # the membrane
    return P


def swarm_pose(p, info, clip, f):
    region, leg, w, glow, phase = info
    p = Vector(p)
    name, loop = CLIPS[clip][0], CLIPS[clip][2] == 1
    u = f / FRAMES if loop else f / (FRAMES - 1)
    a = 2 * math.pi * u
    # which flier: nearest root
    fx, fy, fz, ph = min(FLIERS, key=lambda q: (p.x - q[0]) ** 2 + (p.z - q[2]) ** 2 + (p.y - q[1]) ** 2 * .3)
    root = Vector((fx, fy, fz))
    rate = 2 if name in ('run', 'attack') else 1
    flap = math.sin(rate * a + ph * 6.3)
    if name in ('run', 'wade', 'attack', 'roar'):
        if region == LEG:
            side = 1 if p.x > fx else -1
            d = abs(p.x - fx)
            p.y += side * 0 + d * .9 * flap
            p.x = fx + side * d * (1 - .15 * abs(flap))
        p.y += .03 * math.sin(rate * a + ph * 6.3 + 1.5)
        if name == 'attack':
            dive = math.sin(math.pi * min(1., u / .7))
            p.z += .12 * dive; p.y -= .10 * dive
    elif name in ('rise', 'slump'):
        e = smooth(u) if name == 'rise' else 1 - smooth(u)
        q = root + (p - root) * (.2 + .8 * e)
        q.y = q.y * (.1 + .9 * e)
        p = q
    return p


# ------------------------------------------------------------------ build and bake
def build(name, parts, pose, lod0, lod1):
    NS['pose'] = pose
    P = parts()
    bm0 = NS['build_lod0'](P)
    if len(bm0.faces) > lod0 * 1.06: bm0 = NS['decimate'](bm0, lod0, name.lower() + '0')
    bm1 = NS['decimate'](bm0.copy(), lod1, name.lower() + '1')
    for lod, bm in enumerate((bm0, bm1)):
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.verts.ensure_lookup_table(); bm.verts.index_update()
        info = NS['vertex_info'](bm, P)
        cols = NS['colours'](bm, info)
        v, t = NS['export_sem1'](bm, info, cols, os.path.join(OUT, '%s%d.bytes' % (name, lod)))
        nv, nf = NS['export_vat'](bm, info, os.path.join(OUT, '%sVat%d.bytes' % (name, lod)))
        print('[se] %s%d %d verts %d tris, VAT %d x %d frames' % (name, lod, v, t, nv, nf))
    return bm0, P


bpy.ops.wm.read_factory_settings(use_empty=True)
made = [build('MireBulwark', bulwark_parts, bulwark_pose, 1900, 380),
        build('MireDelver', delver_parts, delver_pose, 1700, 340),
        build('MireSwarm', swarm_parts, swarm_pose, 900, 220)]

if PREVIEW:
    scene = bpy.context.scene
    for ob in list(scene.objects): bpy.data.objects.remove(ob)
    mat = bpy.data.materials.new('tar'); mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    bsdf.inputs['Base Color'].default_value = (.03, .022, .02, 1); bsdf.inputs['Roughness'].default_value = .15
    poses = (bulwark_pose, delver_pose, swarm_pose)
    scales = (3.2, 2.2, 1.5)
    shots = [(None, 0), (0, 4), (2, 7), (2, 10), (5, 4)]
    for row, ((bm0, P), pose) in enumerate(zip(made, poses)):
        bm0.verts.ensure_lookup_table()
        info = NS['vertex_info'](bm0, P)
        rest = [NS['G'](v.co) for v in bm0.verts]
        for k, (clip, f) in enumerate(shots):
            b = bm0.copy(); b.verts.ensure_lookup_table()
            if clip is not None:
                for v, p, inf in zip(b.verts, rest, info): v.co = NS['B'](pose(p, inf, clip, f))
            ob = NS['mesh_object']('s%d_%d' % (row, k), b); b.free()
            sc = scales[row]
            ob.scale = (sc, sc, sc)
            ob.location = (k * 4.2 - 8.4, -row * 5.5, 0); ob.data.materials.append(mat)
            for poly in ob.data.polygons: poly.use_smooth = True
    bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 0, 0))
    bpy.ops.mesh.primitive_cylinder_add(radius=.12, depth=1.75, location=(-11, 0, .875))
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(30)); sun.data.energy = 3.5
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); scene.collection.objects.link(cam)
    cam.location = (-9, 15, 11); scene.camera = cam
    aim = bpy.data.objects.new('aim', None); scene.collection.objects.link(aim); aim.location = (0, -5.5, .8)
    tc = cam.constraints.new('TRACK_TO'); tc.target = aim; tc.track_axis = 'TRACK_NEGATIVE_Z'; tc.up_axis = 'UP_Y'
    world = bpy.data.worlds.new('w'); scene.world = world; world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == 'BACKGROUND'); bg.inputs[0].default_value = (.35, .38, .42, 1)
    for eng in ('BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE', 'CYCLES'):
        try: scene.render.engine = eng; break
        except TypeError: continue
    scene.render.resolution_x, scene.render.resolution_y = 1600, 900
    scene.render.filepath = PREVIEW
    bpy.ops.render.render(write_still=True)
    print('[se] preview', PREVIEW)
