# Shattered Empires - barbed wire field defence (blight-client, 2026-12-14). Original model.
#   headless:  powershell -File tools/blender/run-headless.ps1 tools/blender/build_wire.py <Models dir>
#   live:      SE_OUT = r'...'; SE_PREVIEW = True; exec(open(r'.../build_wire.py').read())
#
# The `wire` building (server actionDefinitions.js ACTION_BUILDINGS.wire: width .50, depth .34, passable): a triple
# concertina belt (two coils on the ground, a third riding on top) held by screw pickets with an apron strand, a few
# rags and tin cans caught in it. Staged like the other field defences (CityRenderer.StagedModels.cs, Bld_wire_s0..s3):
#   s0 intact, s1 sagging and cut in places, s2 trampled flat with snapped pickets, s3 a few torn tangles on the ground.
# Plus Bld_wire_s<N>_lo (simpler coils, cells beyond ModelLoDistance) and _lod2 (far). Map scale (drawn at 1), origin at
# the bottom centre, +X along the belt, +Y toward the enemy side, Z up. Steel keys stay on the vertex-colour path.
import bpy, sys, os, math, random, importlib
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, PLAIN, ARMOR, FABRIC, SOIL

if 'SE_OUT' in globals(): OUT = SE_OUT
elif '--' in sys.argv: OUT = sys.argv[sys.argv.index('--') + 1]
else: OUT = os.path.join(os.getcwd(), 'out')
os.makedirs(OUT, exist_ok=True)
PREVIEW = bool(globals().get('SE_PREVIEW'))

PAL.update({
    'wire': ((.40, .37, .33), ARMOR), 'wire2': ((.47, .33, .24), ARMOR),       # weathered steel, rusty steel
    'picket': ((.27, .26, .23), ARMOR), 'rag': ((.46, .43, .34), FABRIC), 'tin': ((.55, .52, .44), ARMOR),
    'scuff': ((.30, .25, .19), SOIL),
})

W, D = .50, .34
built = []


def save(a, name):
    v, f = a.export(os.path.join(OUT, name + '.bytes'), ao_radius=.03, ao_rays=10)
    print('[se] %-18s %5d verts %5d tris' % (name, v, f))
    built.append(a)


def coil(a, x0, x1, y, z, r, turns, rnd, sag=0., cut=(), droop=0., steps_per=6, thick=.0017):
    """A concertina coil along x: a helix whose loops lean (the coils overlap like a sprung concertina) and sag between
    pickets. `cut` lists (x0, x1) gaps where the coil is snapped; `droop` flattens it toward the ground (trampled)."""
    if steps_per <= 2: thick = .0032
    L = x1 - x0
    steps = turns * steps_per
    for strandk in ((0., 1.), (math.pi, .86)) if steps_per > 2 else ((0., 1.),):
        coil_pass(a, x0, L, y, z, r * strandk[1], turns, steps, strandk[0], rnd, sag, cut, droop, thick)


def coil_pass(a, x0, L, y, z, r, turns, steps, phase, rnd, sag, cut, droop, thick):
    prev = None
    for i in range(steps + 1):
        t = i / steps
        x = x0 + L * t
        if any(c0 <= x <= c1 for (c0, c1) in cut): prev = None; continue
        th = t * turns * math.tau + phase
        rr = r * (1 + (rnd.random() - .5) * .18)
        s = sag * math.sin(t * math.pi * 3) ** 2                    # sags between the pickets
        zz = z + rr + math.sin(th) * rr * (1 - droop) - s - droop * rr * .6
        p = (x + math.cos(th) * rr * .35, y + math.cos(th) * rr, max(.002, zz))
        if prev: a.beam(prev, p, thick, 'wire' if (i // 7) % 3 else 'wire2', segs=3)
        prev = p


def picket(a, x, y, h, lean=0., snapped=False):
    """A screw picket: a steel stake with two eyes."""
    top = (x + lean * h, y, h * (.45 if snapped else 1))
    a.beam((x, y, -.008), top, .0026, 'picket', segs=4)
    if not snapped:
        for f in (.45, .9):
            a.box((x + lean * h * f, y, h * f), (.007, .004, .004), 'picket', bevel=0)
    else:
        a.beam(top, (top[0] + .03, y + .012, .004), .0024, 'picket', segs=4)   # the broken top lying beside it


def strand(a, p0, p1, sag=.004):
    mid = ((p0[0] + p1[0]) / 2, (p0[1] + p1[1]) / 2, (p0[2] + p1[2]) / 2 - sag)
    a.beam(p0, mid, .0011, 'wire', segs=3); a.beam(mid, p1, .0011, 'wire', segs=3)


def rag(a, x, y, z, rnd):
    a.box((x, y, z), (.012 + rnd.random() * .008, .003, .014), 'rag', bevel=0)


def tin(a, x, y, z):
    a.cyl((x, y, z), 'z', .004, .004, .009, 'tin', segs=6, bevel=0)


def ground(a, rnd, stage):
    # scuffed earth under the belt (trodden flatter as it is broken)
    a.box((0, 0, .0005), (W * .9, D * .48, .002), 'scuff', bevel=0)
    for k in range(4 + stage * 2):
        a.box(((rnd.random() - .5) * W * .9, (rnd.random() - .5) * D * .5, .0012), (.03 + rnd.random() * .04, .02 + rnd.random() * .02, .002), 'scuff', bevel=0)


def wire(stage, lo=False, far=False):
    rnd = random.Random(31 + stage)
    a = Asset('Bld_wire_s%d' % stage)
    ground(a, rnd, stage)
    x0, x1 = -W / 2 + .02, W / 2 - .02
    per = 2 if far else 3 if lo else 6
    r = .021
    if stage == 0:
        coil(a, x0, x1, -.055, 0, r, 22, rnd, steps_per=per)
        coil(a, x0, x1, .055, 0, r, 22, rnd, steps_per=per)
        coil(a, x0 + .02, x1 - .02, 0, .036, r * .9, 14, rnd, steps_per=per)
    elif stage == 1:
        coil(a, x0, x1, -.055, 0, r, 22, rnd, sag=.006, cut=((-.04, .02),), steps_per=per)
        coil(a, x0, x1, .055, 0, r, 22, rnd, sag=.008, steps_per=per)
        coil(a, x0 + .02, x1 - .02, 0, .03, r * .9, 14, rnd, sag=.012, cut=((.05, .12),), steps_per=per)
    elif stage == 2:
        coil(a, x0, x1, -.05, 0, r, 15, rnd, droop=.6, cut=((-.12, -.02), (.1, .16)), steps_per=per)
        coil(a, x0, x1 - .1, .06, 0, r, 12, rnd, droop=.45, sag=.01, steps_per=per)
    else:
        for k in range(3):
            cx = -.17 + k * .17 + (rnd.random() - .5) * .04
            coil(a, cx - .06, cx + .06, (rnd.random() - .5) * .12, 0, r * .8, 4, rnd, droop=.8, steps_per=per)
    # screw pickets on both rows, an apron strand along the tops
    n = 5
    for row in (-1, 1):
        tops = []
        for k in range(n):
            x = x0 + (x1 - x0) * k / (n - 1)
            y = row * .075
            snapped = stage >= 2 and (k + row) % 2 == 0 or stage == 3
            if stage == 3 and k % 2: continue
            lean = (rnd.random() - .5) * (.05 if stage == 0 else .3)
            picket(a, x, y, .07, lean, snapped)
            if not snapped: tops.append((x + lean * .07, y, .066))
        if not lo:
            for p0, p1 in zip(tops, tops[1:]): strand(a, p0, p1)
    # an apron: diagonal strands from the enemy-side picket tops down to short stakes in front
    if stage <= 1 and not lo:
        for k in range(n):
            x = x0 + (x1 - x0) * k / (n - 1)
            a.beam((x, .15, -.004), (x, .15, .012), .002, 'picket', segs=4)
            strand(a, (x, .075, .066), (x, .15, .01), sag=.002)
    # rags and tins caught in the wire (what the swarm left on it)
    if not lo:
        for k in range(3 + stage):
            x = (rnd.random() - .5) * W * .8
            if rnd.random() < .6: rag(a, x, (rnd.random() - .5) * .12, .02 + rnd.random() * .03 * (1 - stage / 3), rnd)
            else: tin(a, x, (rnd.random() - .5) * .12, .03 + rnd.random() * .02)
    return a


def build_all():
    for s in range(4):
        save(wire(s), 'Bld_wire_s%d' % s)
        save(wire(s, lo=True), 'Bld_wire_s%d_lo' % s)


build_all()
# far level: two segments a turn and thicker steel (stays a readable grey tangle a few pixels tall)
for s in range(4):
    se_meshkit_far = wire(s, lo=True, far=True)
    save(se_meshkit_far, "Bld_wire_s%d_lod2" % s)
print('[se] wrote %d wire models to %s' % (len(built), OUT))

if PREVIEW:
    col = bpy.data.collections.get('Wire') or bpy.data.collections.new('Wire')
    if col.name not in bpy.context.scene.collection.children: bpy.context.scene.collection.children.link(col)
    for ob in list(col.objects): bpy.data.objects.remove(ob)
    for i, a in enumerate(built[::2]):
        ob = a.preview_object(col)
        ob.location = (i * .7, 0, 0)
