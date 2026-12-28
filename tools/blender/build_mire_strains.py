# The Mire's strains (fb/mire, 2026-12-28; server/sim/mireStrains.js): the Brute (the breaker) and the Spitter (the
# artillery), built and baked like the Mire creature (build_mire.py: its blobs, tubes, voxel remesh, wet surface,
# decimation, ember vertex colours and VAT export are reused from that script), each with its own silhouette and clips.
#   "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_mire_strains.py -- <models dir> [--preview <png>]
#
# Design (game space: x right, y up, z forward; feet on y = 0, facing +z), modelled about a metre tall like the Mire
# creature and scaled by the client (MireStrains.cs: the Brute x2.9, about 2.9 m at the hump; the Spitter x1.7):
#   Brute    a knuckle-walking hulk: a huge hump of tar over the shoulders, forearms as thick as its body ending in
#            clubbed fists, a small head sunk low between them with two ember slits, short hind legs, broad cracked
#            plates along the back. Reads at any zoom by its mass and the hump.
#   Spitter  lean and long-legged, a long neck raised like a heron's with a narrow head, and a swollen, glowing sac of
#            burning tar on its back (the ammunition: it swells before a shot). Reads by its height and the sac's glow.
# Clips (16 frames each), the same six slots as the Mire creature (MireCreature.shader _MireClips):
#   0 run, 1 wade, 2 attack (the Brute rears and slams both fists down; the Spitter draws its neck back while the sac
#   swells, then whips forward), 3 rise, 4 slump (its death), 5 roar (an idle: the Brute's chest heaves and its head
#   lifts, the Spitter sways its neck).
# Output (Resources/Models): MireBrute0/1.bytes, MireBruteVat0/1.bytes, MireSpitter0/1.bytes, MireSpitterVat0/1.bytes
# (SEM1 and MVT1 as build_mire.py writes them).
import bpy, bmesh, sys, os, math
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = open(os.path.join(HERE, 'build_mire.py'), encoding='utf-8').read()
CUT = SRC.index('bpy.ops.wm.read_factory_settings(use_empty=True)\nP = parts()')
NS = {'__name__': 'mire_kit', '__file__': os.path.join(HERE, 'build_mire.py')}
exec(compile(SRC[:CUT], 'build_mire.py', 'exec'), NS)   # the kit: Blob, Tube, field, build_lod0, decimate, colours, exports

Blob, Tube = NS['Blob'], NS['Tube']
BODY, LEG, HEAD, SPINE, DRIP, EYE = range(6)
FRAMES = NS['FRAMES']
OUT, PREVIEW = NS['OUT'], NS['PREVIEW']
CLIPS = [('run', 13., 1), ('wade', 10., 1), ('attack', 14., 0), ('rise', 14., 0), ('slump', 11., 0), ('roar', 9., 1)]
NS['CLIPS'] = CLIPS
rot_x, rot_z, smooth = NS['rot_x'], NS['rot_z'], NS['smooth']
LEG_PHASE = {0: 0., 3: 0., 1: math.pi, 2: math.pi}


# ------------------------------------------------------------------ the Brute
def brute_back(z): return 1.02 - .7 * (z - .05) ** 2


def brute_parts():
    P = [
        Blob((0, .74, .16), (.36, .30, .30)),        # chest and shoulders
        Blob((0, .90, -.02), (.33, .24, .30)),       # the hump
        Blob((0, .58, -.32), (.24, .21, .22)),       # haunch
        Blob((0, .50, .02), (.24, .16, .32)),        # belly
        Tube([(0, .70, .38, .13), (0, .62, .52, .11), (0, .55, .61, .07)], HEAD, w=(0., .6, 1.)),   # the head, sunk low
        Tube([(0, .50, .50, .08), (0, .45, .62, .05)], HEAD, w=(.4, 1.)),                          # the jaw
    ]
    for s in (-1, 1):
        P.append(Blob((s * .058, .625, .565), (.03, .011, .04), EYE, glow=1.))
    for leg, s in ((0, -1), (1, 1)):                                                                # the great forearms
        P.append(Tube([(s * .33, .82, .22, .14), (s * .50, .50, .34, .115), (s * .46, .16, .44, .10), (s * .44, .05, .48, .11)], LEG, leg, w=(0., .45, .9, 1.)))
        P.append(Blob((s * .44, .07, .50), (.12, .08, .11), LEG, leg))                             # the clubbed fist
        for c in (-1, 0, 1):
            P.append(Tube([(s * .44 + c * .06, .05, .56, .035), (s * .44 + c * .075, .01, .64, .01)], LEG, leg, w=(1., 1.)))
    for leg, s in ((2, -1), (3, 1)):                                                                # short hind legs
        P.append(Tube([(s * .18, .58, -.34, .11), (s * .28, .34, -.22, .085), (s * .26, .11, -.42, .06), (s * .26, .025, -.36, .055)], LEG, leg, w=(0., .5, .9, 1.)))
    for i in range(6):                                                                              # broad cracked plates
        t = i / 5.
        z = .30 - t * .70
        y = brute_back(z)
        L = .10 + .08 * math.sin(math.pi * (.2 + .6 * t))
        for s in (-1, 1) if i % 2 else (0,):
            P.append(Tube([(s * .12, y - .05, z, .075), (s * .15, y + L, z - L * .55, .012)], SPINE, w=(0., 1.), phase=t))
    for k, (x, z) in enumerate(((-.14, .10), (.15, -.06), (0, .26))):
        P.append(Tube([(x, .38, z, .04), (x * 1.05, .2, z + .01, .024), (x * 1.1, .02, z + .02, .016)], DRIP, w=(0., .6, 1.), phase=k / 3.))
    return P


def brute_pose(p, info, clip, f):
    region, leg, w, glow, phase = info
    p = Vector(p)
    name, loop = CLIPS[clip][0], CLIPS[clip][2] == 1
    u = f / FRAMES if loop else f / (FRAMES - 1)
    a = 2 * math.pi * u
    centre = Vector((0, .6, 0))
    fore = leg in (0, 1)
    if name in ('run', 'wade') and region == LEG and leg >= 0:
        # a knuckle gallop: both fists reach together, the hind legs push in turn
        ph = a + (0 if fore else math.pi) + (.35 if leg in (1, 3) else 0)
        amp = .3 if name == 'run' else .18
        p.z += w * amp * math.sin(ph); p.y += w * (.2 if fore else .12) * max(0., math.cos(ph))
    if name == 'run':
        p.y += .05 * max(0., math.sin(a + .6))
        p = rot_x(p, .08 * math.sin(a), Vector((0, .2, -.3)))
    elif name == 'wade':
        p = rot_z(p, .06 * math.sin(a), centre)
        p = rot_x(p, -.08 + .05 * math.sin(a), centre)
    elif name == 'attack':
        # 0 - .5 rear up, fists raised; .5 - .66 slam down; then settle
        up = smooth(u / .5) if u < .5 else 1 - smooth((u - .5) / .16) if u < .66 else 0.
        down = 0. if u < .5 else smooth((u - .5) / .16) * (1 - smooth((u - .7) / .3)) if u < 1 else 0.
        if region == LEG and fore:
            p.y += w * (.55 * up - .02 * down); p.z += w * (.05 * up + .26 * down)
        p = rot_x(p, -.55 * up + .18 * down, Vector((0, .05, -.38)))
    elif name == 'roar':
        if region == HEAD: p.y += w * .07 * (.6 + .4 * math.sin(a)); p.z -= w * .03
        if region == LEG and fore: p.x += (1 if p.x > 0 else -1) * w * .08 * (.5 + .5 * math.sin(a))
        s = 1 + .035 * math.sin(a)
        p = Vector((p.x * s, centre.y + (p.y - centre.y) * s, p.z))
        p = rot_x(p, -.12 - .05 * math.sin(a), Vector((0, .05, -.38)))
    elif name in ('rise', 'slump'):
        p = melt(p, info, name, u, a)
    if region == SPINE: p.x += w * .015 * math.sin(2 * a + phase * 6.3)
    if region == DRIP: p.z -= w * .05 * (.6 + .4 * math.sin(a + phase * 6.3))
    return p


# ------------------------------------------------------------------ the Spitter
SAC = Vector((0, .80, -.10))


def spitter_parts():
    P = [
        Blob((0, .55, .20), (.17, .17, .19)),        # chest
        Blob((0, .52, -.06), (.16, .15, .32)),       # the lean body
        Blob((0, .58, -.36), (.16, .18, .17)),       # haunch
        Tube([(0, .62, .30, .10), (0, .82, .42, .075), (0, .97, .49, .06)], HEAD, w=(0., .55, 1.)),     # the neck
        Tube([(0, .99, .49, .075), (0, .96, .65, .055), (0, .91, .77, .03)], HEAD, w=(.8, 1., 1.)),     # the head
        Tube([(0, .93, .58, .04), (0, .89, .72, .02)], HEAD, w=(1., 1.)),                               # the jaw
        Blob(tuple(SAC), (.20, .19, .25), EYE, glow=.75),                                                # the sac of burning tar
    ]
    for s in (-1, 1):
        P.append(Blob((s * .042, .985, .625), (.022, .009, .03), EYE, glow=1.))
        P.append(Tube([(s * .10, .74, .05, .03), (s * .15, .86, -.08, .02), (s * .10, .93, -.22, .012)], SPINE, w=(0., .6, 1.), glow=.4))   # veins over the sac
    for leg, s in ((0, -1), (1, 1)):
        P.append(Tube([(s * .14, .52, .24, .06), (s * .26, .30, .34, .04), (s * .24, .07, .43, .028), (s * .24, .015, .47, .022)], LEG, leg, w=(0., .45, .9, 1.)))
    for leg, s in ((2, -1), (3, 1)):
        P.append(Tube([(s * .14, .56, -.36, .07), (s * .27, .40, -.20, .05), (s * .25, .13, -.47, .032), (s * .25, .02, -.40, .026)], LEG, leg, w=(0., .5, .9, 1.)))
    for k, (x, z) in enumerate(((-.08, -.18), (.09, -.02), (0, -.30))):
        P.append(Tube([(x, .62, z, .03), (x * 1.05, .3, z + .01, .018), (x * 1.1, .02, z + .02, .012)], DRIP, w=(0., .6, 1.), phase=k / 3.))
    return P


def is_sac(p, region): return region == EYE and (p - SAC).length < .3


def spitter_pose(p, info, clip, f):
    region, leg, w, glow, phase = info
    p = Vector(p)
    name, loop = CLIPS[clip][0], CLIPS[clip][2] == 1
    u = f / FRAMES if loop else f / (FRAMES - 1)
    a = 2 * math.pi * u
    centre = Vector((0, .55, 0))
    sac = is_sac(p, region)
    if name in ('run', 'wade') and region == LEG and leg >= 0:
        ph = a + LEG_PHASE[leg]
        p.z += w * (.22 if name == 'run' else .12) * math.sin(ph); p.y += w * (.12 if name == 'run' else .22) * max(0., math.cos(ph))
    if name == 'run':
        p.y += .03 * math.sin(2 * a)
        if region == HEAD: p.z += w * .03 * math.sin(2 * a + .8)
    elif name == 'wade':
        p = rot_z(p, .06 * math.sin(a), centre)
    elif name == 'attack':
        # 0 - .6 the neck draws back and the sac swells; .6 - .74 it whips forward; then settles
        draw = smooth(u / .6) if u < .6 else 1 - smooth((u - .6) / .14) if u < .74 else 0.
        whip = 0. if u < .6 else smooth((u - .6) / .14) * (1 - smooth((u - .74) / .26))
        if region == HEAD:
            p.z += w * (-.2 * draw + .26 * whip); p.y += w * (.07 * draw - .1 * whip)
        if sac:
            k = 1 + .32 * draw - .22 * whip
            p = SAC + (p - SAC) * k
    elif name == 'roar':
        if region == HEAD: p.x += w * .06 * math.sin(a); p.y += w * .025 * math.sin(2 * a)
        if sac: p = SAC + (p - SAC) * (1 + .05 * math.sin(2 * a))
    elif name in ('rise', 'slump'):
        p = melt(p, info, name, u, a)
    if region == DRIP: p.z -= w * .05 * (.6 + .4 * math.sin(a + phase * 6.3))
    return p


def melt(p, info, name, u, a):
    region, leg, w, glow, phase = info
    e = smooth(u) if name == 'rise' else 1 - smooth(u)   # 1 standing, 0 a puddle
    p = Vector((p.x * (1 + .6 * (1 - e)), p.y * (.05 + .95 * e) - .03 * (1 - e), p.z * (1 + .2 * (1 - e))))
    if name == 'slump': p = rot_z(p, .35 * (1 - e) * (1 if phase > .5 else -1), Vector((0, 0, 0)))
    if region == LEG: p.y += w * .06 * (1 - e) * max(0., math.sin(a * 2 + (leg or 0)))
    return p


# ------------------------------------------------------------------ build and bake
def build(name, parts, pose, lod1):
    NS['pose'] = pose
    P = parts()
    bm0 = NS['build_lod0'](P)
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
made = [build('MireBrute', brute_parts, brute_pose, 380), build('MireSpitter', spitter_parts, spitter_pose, 320)]

if PREVIEW:
    scene = bpy.context.scene
    for ob in list(scene.objects): bpy.data.objects.remove(ob)
    mat = bpy.data.materials.new('tar'); mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    bsdf.inputs['Base Color'].default_value = (.03, .022, .02, 1); bsdf.inputs['Roughness'].default_value = .15
    poses = (brute_pose, spitter_pose)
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
            sc = 2.9 if row == 0 else 1.7
            ob.scale = (sc, sc, sc)
            ob.location = (k * 4.2 - 8.4, -row * 6.5, 0); ob.data.materials.append(mat)
            for poly in ob.data.polygons: poly.use_smooth = True
    bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 0, 0))
    bpy.ops.mesh.primitive_cylinder_add(radius=.12, depth=1.75, location=(-11, 0, .875))
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(30)); sun.data.energy = 3.5
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); scene.collection.objects.link(cam)
    cam.location = (-9, 17, 9); scene.camera = cam
    aim = bpy.data.objects.new('aim', None); scene.collection.objects.link(aim); aim.location = (0, -3.2, .8)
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
