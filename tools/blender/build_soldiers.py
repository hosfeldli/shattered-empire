# Shattered Empires — rigged, animated infantry, baked for GPU instancing.
#
#   live (Blender MCP):  exec(open(r"<repo>/tools/blender/build_soldiers.py").read(), {"__name__": "__main__", "SE_OUT": r"<models dir>"})
#   headless:            "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_soldiers.py -- <models dir>
#
# Seven role variants share one skeleton. Arms are solved with IK onto the weapon's grips and legs with IK
# onto animated foot targets, so hands stay on the weapon and feet plant. 2026-12-12: the full clip set of
# docs/art/ANIMATION.md (idles, gaits, stance fire and reloads, transitions, prone and crawl, cower, flinch, throw,
# work, eight deaths), baked at 30 fps into one timeline in the SEA2 format with an upper-body bone mask.
# 2026-12-12 (stylised-realism pass): the figure is modelled as real parts in se_soldier.py (a continuous clothed body
# shell smooth-skinned by bone heat, fitted plate carrier, webbing, pack, boots, fists, a proper weapon), painted by a
# Cycles bake of palette x ambient occlusion x grime into vertex colour and exported by se_skin.py (two bones per vertex).
# The skeleton follows real proportions (shoulders at 0.82 of the height, a short neck, arms long enough to reach the
# handguard) and the aim poses put the cheek on the stock.
# For each role the script writes, into the models directory:
#   Soldier<r>.bytes      SEM1 rest mesh; uv0.x = first deform bone, uv0.y = second bone + 1 + its weight (0 = rigid)
#   Soldier<r>_lod1/_lod2, SoldierTeam<r>(_lod1/_lod2)  decimated levels of detail on the same bones
#   SoldierAnim<r>.bytes  SEA2: per frame, per deform bone, the 3x4 skinning matrix in Unity space
#   extra args: --roles 0,5 (only these)  --sheet <png> (key-frame contact sheet of the first role built)
# The game's instanced shader reads the matrix for each soldier's frame, so thousands animate in one draw.
import bpy, sys, os, math, struct, importlib

HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_skin, se_soldier; importlib.reload(se_skin); importlib.reload(se_soldier)
from mathutils import Vector, Matrix

if 'SE_OUT' in globals(): OUT = SE_OUT
elif '--' in sys.argv: OUT = sys.argv[sys.argv.index('--') + 1]
else: OUT = os.path.join(os.getcwd(), 'out')
os.makedirs(OUT, exist_ok=True)

ROLES = ['Rifleman', 'Engineer', 'Militia', 'SpecialForces', 'Exo', 'AntiArmor', 'MortarCrew', 'FlameTrooper', 'FlameRifleman']
# flame2 (2026-12-20): role 8 is the rifle squad's flame trooper between flamer volleys: rifle in hand, the wand on his pack
WEAPON = {0: 'rifle', 1: 'pistol', 2: 'ak', 3: 'carbine', 4: 'rifle', 5: 'launcher', 6: 'carbine', 7: 'flamer', 8: 'rifle'}
DEFORM = ['hips', 'chest', 'head', 'upperarm.L', 'forearm.L', 'upperarm.R', 'forearm.R',
          'thigh.L', 'shin.L', 'foot.L', 'thigh.R', 'shin.R', 'foot.R', 'weapon']
SIDES = (('L', -1), ('R', 1))       # facing +Y with Z up, the soldier's right is +X
# Clips are listed and laid out by animate() (docs/art/ANIMATION.md §3); each is followed by one spare frame.
FPS = 30.0

# Rest joints (game units: the soldier stands ~0.96 tall to the crown, helmet ~0.975).
SHOULDER = lambda s: (s * .13, -.008, .748)
ELBOW = lambda s: (s * .16, .01, .565)
WRIST = lambda s: (s * .17, .04, .415)
HIP = lambda s: (s * .072, 0, .462)
KNEE = lambda s: (s * .077, .022, .258)
ANKLE = lambda s: (s * .078, 0, .058)
TOE = lambda s: (s * .078, .115, .02)
WEAPON_AT = (.056, .15, .752)          # aim pose: stock in the shoulder pocket, sight line just under the eye

def grips(kind):
    """Right and left hand targets relative to the weapon bone head."""
    if kind == 'pistol': return (0, -.01, -.03), (-.012, .0, -.035)
    if kind == 'launcher': return (.052, .02, -.07), (.04, .17, -.06)
    return (0, -.05, -.04), (-.004, .09, -.012)

# ---------------------------------------------------------------- rig
def make_rig(collection, name, kind, offset):
    arm_data = bpy.data.armatures.new(name)
    arm = bpy.data.objects.new(name, arm_data)
    collection.objects.link(arm)
    arm.location = offset
    arm['se_weapon'] = kind   # fb/deaths: how high the dropped weapon lies (drop_weapons)
    bpy.context.view_layer.objects.active = arm
    for ob in bpy.context.selected_objects: ob.select_set(False)
    arm.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT')
    eb = arm_data.edit_bones
    def bone(n, head, tail, parent=None, deform=True):
        b = eb.new(n); b.head = head; b.tail = tail; b.roll = 0
        if parent: b.parent = eb[parent]
        b.use_deform = deform
        return b
    bone('root', (0, 0, 0), (0, .12, 0), deform=False)
    bone('hips', (0, 0, .465), (0, 0, .58), 'root')
    bone('chest', (0, 0, .58), (0, 0, .785), 'hips')
    bone('head', (0, 0, .785), (0, 0, .97), 'chest')
    w = Vector(WEAPON_AT)
    bone('weapon', tuple(w), tuple(w + Vector((0, .2, 0))), 'chest')
    gr, gl = grips(kind)
    bone('grip.R', tuple(w + Vector(gr)), tuple(w + Vector(gr) + Vector((0, .03, 0))), 'weapon', False)
    bone('grip.L', tuple(w + Vector(gl)), tuple(w + Vector(gl) + Vector((0, .03, 0))), 'weapon', False)
    for n, s in SIDES:
        bone('upperarm.' + n, SHOULDER(s), ELBOW(s), 'chest')
        bone('forearm.' + n, ELBOW(s), WRIST(s), 'upperarm.' + n).use_connect = True
        bone('elbow_pole.' + n, (s * .5, -.3, .5), (s * .5, -.18, .5), 'chest', False)
        bone('thigh.' + n, HIP(s), KNEE(s), 'hips')
        bone('shin.' + n, KNEE(s), ANKLE(s), 'thigh.' + n).use_connect = True
        bone('foot.' + n, ANKLE(s), TOE(s), 'shin.' + n).use_connect = True
        bone('foot_ik.' + n, ANKLE(s), (ANKLE(s)[0], ANKLE(s)[1] + .115, ANKLE(s)[2]), 'root', False)
        bone('knee_pole.' + n, (s * .08, .7, .27), (s * .08, .82, .27), 'root', False)
    bpy.ops.object.mode_set(mode='POSE')
    pb = arm.pose.bones
    for p in pb: p.rotation_mode = 'XYZ'
    for n, s in SIDES:
        ik = pb['forearm.' + n].constraints.new('IK')
        ik.target = arm; ik.subtarget = ('grip.R' if s > 0 else 'grip.L'); ik.chain_count = 2
        ik.pole_target = arm; ik.pole_subtarget = 'elbow_pole.' + n; ik.pole_angle = math.radians(-90)
        ik = pb['shin.' + n].constraints.new('IK')
        ik.target = arm; ik.subtarget = 'foot_ik.' + n; ik.chain_count = 2
        # +90 bends the knee toward the pole in front (-90 bent knees slightly backward in the gaits and
        # fully backward when kneeling; verified by solving the rig headless)
        ik.pole_target = arm; ik.pole_subtarget = 'knee_pole.' + n; ik.pole_angle = math.radians(90)
        cr = pb['foot.' + n].constraints.new('COPY_ROTATION')
        cr.target = arm; cr.subtarget = 'foot_ik.' + n
    bpy.ops.object.mode_set(mode='OBJECT')
    return arm

# ---------------------------------------------------------------- animation (2026-12-12: full clip set, docs/art/ANIMATION.md)
# A pose is a dict bone -> (location, rotation_euler) over the animated bones. Clips are built from shared stance poses
# (stand, aim, kneel, prone), so every fire, reload and transition clip starts and ends exactly on its stance and the
# runtime can crossfade between them. grip.L / grip.R (the IK hand targets, children of the weapon) are animated too:
# moving one takes that hand off the weapon (reloads, throws, deaths).
Z3 = (0., 0., 0.)
LOW = ((-.055, -.03, -.13), (-.62, 0, .42))        # low ready across the body
PORT = ((-.06, -.02, -.07), (-.25, .2, .62))       # running: muzzle up, across the chest
AIM = (Z3, Z3)
SLUNG = ((-.09, -.07, -.22), (-1.1, .1, .3))       # weapon hanging low (throwing, cowering hands free)
KNEEL_L, KNEEL_R, TOE_DOWN = (0, .14, 0), (0, -.22, .05), (-1.15, 0, 0)
# fb/infantryanim (2026-12-29, user: the kneel 'looks so horrible'): a real one-knee kneel, solved on this rig (hip joint .462,
# thigh .205, shin .201, ankle-to-toe .121). The hips sit low and a little back, the weight on the rear leg; the rear knee is ON
# the ground (joint ~.025, the kneecap touching), its shin runs back and up to the heel, the boot stood on its toes at ~70 deg;
# the front shin stands upright over a flat front foot, its thigh rising a little to the knee. (The old kneel's rear knee
# floated ~.05 above the ground and its front foot sat behind the front knee.) The deaths keep KNEEL_L / KNEEL_R.
KNEEL_HIPS, KNEEL_FL, KNEEL_FR, KNEEL_TOE = (0, -.235, .06), (0, .14, 0), (0, -.2, .066), (-.9, 0, 0)
ANIMATED = ('root', 'hips', 'chest', 'head', 'weapon', 'foot_ik.L', 'foot_ik.R', 'grip.L', 'grip.R')
PRONE_TILT = -1.45                                   # root pitch lying face down (rest is upright)

def P(root=(Z3, Z3), hips=(Z3, Z3), chest=Z3, head=Z3, weapon=LOW, fl=(Z3, Z3), fr=(Z3, Z3), gl=Z3, gr=Z3):
    return {'root': (tuple(root[0]), tuple(root[1])), 'hips': (tuple(hips[0]), tuple(hips[1])), 'chest': (Z3, tuple(chest)),
            'head': (Z3, tuple(head)), 'weapon': (tuple(weapon[0]), tuple(weapon[1])), 'foot_ik.L': (tuple(fl[0]), tuple(fl[1])),
            'foot_ik.R': (tuple(fr[0]), tuple(fr[1])), 'grip.L': (tuple(gl), Z3), 'grip.R': (tuple(gr), Z3)}

def lerp3(a, b, t): return tuple(x + (y - x) * t for x, y in zip(a, b))
def mix(a, b, t): return {k: (lerp3(a[k][0], b[k][0], t), lerp3(a[k][1], b[k][1], t)) for k in ANIMATED}
ALIAS = {'fl': 'foot_ik.L', 'fr': 'foot_ik.R', 'gl': 'grip.L', 'gr': 'grip.R'}
def _args(k, v):
    k = ALIAS.get(k, k)
    return k, ((tuple(v), Z3) if k.startswith('grip') else (tuple(v[0]), tuple(v[1])))
def add(p, **d):
    """Offsets on a pose: bone=(dloc, drot) (fl/fr feet likewise); gl/gr = a hand target offset (location only)."""
    q = dict(p)
    for k, v in d.items():
        k, (dl, dr) = _args(k, v)
        q[k] = (tuple(x + y for x, y in zip(q[k][0], dl)), tuple(x + y for x, y in zip(q[k][1], dr)))
    return q
def put(p, **d):
    """Replaces bones of a pose absolutely (same argument forms as add)."""
    q = dict(p)
    for k, v in d.items():
        k, val = _args(k, v)
        q[k] = val
    return q
def ease(t): return t * t * (3 - 2 * t)
def sin(t): return math.sin(t * math.tau)

STAND = P(chest=(-.03, 0, 0), fl=((-.012, .015, 0), Z3), fr=((.012, -.02, 0), Z3))
# cheek on the stock: the head pitched down over the sight (2026-12-12; it stood upright above a chest-high rifle)
AIMP = P(hips=((0, -.025, 0), Z3), chest=(-.05, 0, 0), head=(.38, -.06, 0), weapon=AIM, fl=((-.03, .1, 0), Z3), fr=((.02, -.09, 0), Z3))
KNEELP = P(hips=(KNEEL_HIPS, Z3), chest=(-.11, 0, 0), head=(.4, -.04, 0), weapon=AIM, fl=(KNEEL_FL, Z3), fr=(KNEEL_FR, KNEEL_TOE))
# face down, centred on the figure's place, chest propped on the elbows and the rifle levelled (weapon pitch cancels the body's)
PRONEP = P(root=((0, -.45, .09), (PRONE_TILT, 0, 0)), chest=(.5, 0, 0), head=(.42, 0, 0), weapon=((0, .02, -.02), (.93, 0, 0)),
           fl=((-.045, 0, 0), (.35, 0, -.2)), fr=((.06, 0, .03), (.35, 0, .25)))
# lying dead: face down (fwd) or on the back (back); the body and limbs slack, weapon fallen
DEAD_FWD = P(root=((0, -.2, .085), (PRONE_TILT - .05, 0, .1)), chest=(.08, .1, .05), head=(-.1, .8, 0),
             weapon=((.05, .08, -.1), (1.3, .2, .9)), fl=((-.06, 0, .02), (.3, 0, 0)), fr=((.08, 0, .1), (.3, 0, .3)), gl=(-.06, -.05, .05))
LEG = .398   # hip to ankle with the knee just short of straight (rig units): the gaits' hip vault keeps feet in reach
DEAD_BACK = P(root=((0, .3, .085), (1.5, 0, .15)), chest=(-.15, 0, 0), head=(-.25, .3, 0), weapon=((-.05, -.05, -.12), (-.7, 0, .5)),
              fl=((0, .04, 0), Z3), fr=((0, -.05, 0), Z3))

def animate(arm):
    pb = arm.pose.bones
    clips = []
    cursor = [0]

    def key(f, p):
        for n in ANIMATED:
            b = pb[n]
            b.location = p[n][0]; b.keyframe_insert('location', frame=f)
            b.rotation_euler = p[n][1]; b.keyframe_insert('rotation_euler', frame=f)

    def clip(name, frames, loop, build):
        """build(key_at) keys local frames 0..frames (frame `frames` is the spare: the loop-closing or held key)."""
        start = cursor[0]
        build(lambda f, p: key(start + f, p))
        clips.append((name, start, frames, loop))
        cursor[0] = start + frames + 1

    def keyed(frames, fn, step=3):
        def build(k):
            fs = sorted(set(list(range(0, frames, step)) + [frames]))
            for f in fs: k(f, fn(f / frames))
        return build

    def sequence(points):
        """[(frame, pose), ...] keyed as given (the runtime samples the Bezier in between)."""
        def build(k):
            for f, p in points: k(f, p)
        return build

    # --- idles: calm, look around, check the weapon (all small and slow; the renderer staggers them per man)
    def idle(t):
        return add(STAND, chest=(Z3, (sin(t) * .014, 0, 0)), head=(Z3, (.02 + sin(t) * .012, sin(t) * .07, 0)),
                   weapon=((0, 0, sin(t) * .004), Z3))
    clip('idle', 60, True, keyed(60, idle, 6))
    def idle_look(t):
        yaw = .5 * math.sin(t * math.tau) * (1 - .25 * math.cos(2 * t * math.tau))
        shift = math.sin(t * math.tau + .6)
        return add(STAND, hips=((shift * .008, 0, 0), (0, yaw * .15, shift * .02)), chest=(Z3, (sin(t * 2) * .01, yaw * .3, 0)),
                   head=(Z3, (.04 + .03 * math.cos(t * math.tau * 2), yaw * .9, 0)), fl=((0, 0, 0), Z3), fr=((0, 0, 0), Z3))
    clip('idle_look', 120, True, keyed(120, idle_look, 6))
    INSPECT = ((-.03, .02, -.02), (-.15, .35, .9))
    clip('idle_check', 120, True, sequence([
        (0, idle(0)), (18, put(add(STAND, head=(Z3, (-.35, -.1, 0)), chest=(Z3, (-.06, 0, 0))), weapon=INSPECT)),
        (40, put(add(STAND, head=(Z3, (-.4, -.15, 0)), chest=(Z3, (-.07, 0, 0)), gl=(.02, -.05, -.02)), weapon=(INSPECT[0], (INSPECT[1][0] + .1, .5, .7)))),
        (62, put(add(STAND, head=(Z3, (-.32, -.05, 0)), chest=(Z3, (-.06, 0, 0))), weapon=INSPECT)),
        (84, add(STAND, head=(Z3, (.02, .25, 0)))), (104, add(STAND, head=(Z3, (.03, -.08, 0)))), (120, idle(0))]))

    # --- gaits: feet travel back while planted and swing forward with lift; hips bob, chest counter-rotates
    def gait(frames, stride, lift, planted, lean, bob, weapon, twist, crouch=0., cycles=1, look_back=0., step=None):
        def build(k):
            st = step or (2 if frames / cycles <= 20 else 3)
            for f in sorted(set(list(range(0, frames, st)) + [frames])):
                t = f / frames
                c = (t * cycles) % 1
                feet = []
                for side_phase in (0, .5):
                    u = (c + side_phase) % 1
                    if u < planted: y = stride * (1 - 2 * u / planted); z = 0
                    else:
                        w = (u - planted) / (1 - planted); sm = w * w * (3 - 2 * w)
                        y = stride * (-1 + 2 * sm); z = math.sin(w * math.pi) * lift
                    feet.append((0, y, z))
                glance = look_back * max(0, math.sin(t * math.tau)) ** 2
                # 2026-12-13 (skating fix): the leg is straight at rest (hip .462, ankle .058, chain .404), so a planted foot
                # well ahead of or behind the hip is out of reach unless the hips come down; they vault over the stance leg
                # by what it needs (highest at mid-stance), so the IK reaches the target and the planted foot stays put
                low = crouch + (.03 if lean < -.15 else 0)
                drop = 0.
                for (fx, fy, fz) in feet:
                    if fz < 1e-4: drop = max(drop, LEG - math.sqrt(max(LEG * LEG - fy * fy, 0)) - low)
                k(f, P(hips=((0, -max(bob * abs(math.sin(c * math.tau)), drop) - low, 0), (0, math.sin(c * math.tau) * twist, 0)),
                       chest=(lean, -math.sin(c * math.tau) * twist * 1.3 + glance * .5, 0),
                       head=(-lean * .6, math.sin(c * math.tau) * twist * .6 + glance * 1.1, 0),
                       weapon=weapon, fl=(feet[0], Z3), fr=(feet[1], Z3)))
        return build
    # 2026-12-13 (skating fix): every gait is keyed on each frame, so a planted foot moves back at one constant speed, and
    # the runtime locks each clip to the ground by its own travel per cycle, 2 * stride / planted (SoldierRig.Travel)
    clip('walk', 30, True, gait(30, .17, .065, .56, -.06, .016, LOW, .07, step=1))
    # advancing with the weapon up: bent knees, a smooth gliding upper body, short careful steps
    clip('walk_aim', 30, True, gait(30, .15, .05, .6, -.12, .008, ((0, -.01, -.01), Z3), .03, crouch=.035, step=1))
    # running: a short ground contact (22 % of the cycle per foot) and a flight phase; the planted foot sweeps +-.15 under
    # the hip (it swept +-.29 before, out of the leg's reach, and skated)
    clip('run', 20, True, gait(20, .15, .11, .22, -.27, .03, PORT, .12, step=1))
    clip('dash', 18, True, gait(18, .27, .09, .4, -.5, .025, ((-.06, -.04, -.12), (-.5, .15, .5)), .09, crouch=.07, step=1))
    clip('retreat', 40, True, gait(40, .15, .11, .22, -.2, .03, ((-.07, -.04, -.16), (-.75, .1, .55)), .11, cycles=2, look_back=1., step=1))

    # --- stances, shots and reloads
    def stance_loop(base, frames, sway=1.):
        def fn(t):
            return add(base, weapon=((sin(t) * .006 * sway, 0, math.sin(t * 2 * math.tau) * .004 * sway), (sin(t) * .01 * sway, 0, math.cos(t * math.tau) * .012 * sway)),
                       chest=(Z3, (sin(t) * .008, 0, 0)))
        return keyed(frames, fn, 5)
    def fire(base, scale=1.):
        # 1.5x real recoil so the shot reads at 30 px: kick into the shoulder, muzzle climb, recovery onto the stance
        ks = [(0, 0), (-.045, .1), (-.03, .075), (-.016, .04), (-.007, .016), (-.002, .005), (0, 0), (0, 0), (0, 0)]
        return sequence([(f, add(base, weapon=((0, kick * scale, -kick * .2 * scale), (climb * scale, 0, 0)), chest=(Z3, (climb * .45 * scale, 0, 0)),
                                 head=(Z3, (climb * .2 * scale, 0, 0)))) for f, (kick, climb) in enumerate(ks)])
    def reload(base, frames, lowered):
        """Weapon canted and lowered, left hand to the magazine, to the pouch, back, a rack, then back on the stance."""
        wl, wr = lowered
        down = lambda **d: add(base, weapon=(wl, wr), head=(Z3, (-.25, 0, 0)), **d)
        f = frames
        return sequence([(0, base), (int(f * .12), down()), (int(f * .25), down(gl=(.01, -.085, -.03))),
                         (int(f * .38), down(gl=(-.06, -.17, -.12))), (int(f * .52), down(gl=(-.07, -.2, -.14))),
                         (int(f * .66), down(gl=(.01, -.085, -.03))), (int(f * .74), down()),
                         (int(f * .82), down(gr=(.0, -.03, .03))), (f, base)])
    STAND_LOWER = ((-.03, -.05, -.09), (-.35, 0, .55))
    clip('aim', 40, True, stance_loop(AIMP, 40))
    clip('fire', 8, False, fire(AIMP))
    clip('reload', 66, False, reload(AIMP, 66, STAND_LOWER))
    # fb/infantryanim: the kneel breathes and shifts its weight a little (the feet stay planted: their targets are on the root)
    def kneel_loop(t):
        p = add(KNEELP, weapon=((sin(t) * .005, 0, math.sin(t * 2 * math.tau) * .0035), (sin(t) * .008, 0, math.cos(t * math.tau) * .01)),
                chest=(Z3, (math.sin(t * 2 * math.tau) * .008, sin(t) * .01, 0)))
        return add(p, hips=((sin(t) * .003, -.003 * (1 - math.cos(t * 2 * math.tau)), 0), (0, 0, sin(t) * .01)))
    clip('kneel', 40, True, keyed(40, kneel_loop, 5))
    clip('kneel_fire', 8, False, fire(KNEELP))
    clip('kneel_reload', 66, False, reload(KNEELP, 66, STAND_LOWER))
    clip('prone', 60, True, stance_loop(PRONEP, 60, .5))
    clip('prone_fire', 8, False, fire(PRONEP, .8))
    clip('prone_reload', 75, False, reload(PRONEP, 75, ((-.04, -.05, -.02), (-.12, 0, .7))))

    # --- transitions (start and end exactly on the stances)
    def transition(a, b, frames, extra=None):
        def fn(t):
            p = mix(a, b, ease(t))
            return extra(p, t) if extra else p
        return keyed(frames, fn, 2)
    # fb/infantryanim (2026-12-29, user: 'there is no transition animation between stances'): stepped transitions, not a
    # straight mix (whose feet slid). Down: the front foot steps forward, the weight goes onto it, the rear foot reaches back
    # onto its toes, the knee lands with a little give and the shoulders settle; the rifle stays up, dipping as the knee lands.
    # Up: lean in, drive up off the front leg, the rear foot pivots on its toes and steps through, the front foot draws back.
    def stand_feet(p, fl, fr, rr=Z3, rl=Z3): return put(p, fl=(fl, rl), fr=(fr, rr))
    clip('to_kneel', 20, False, sequence([(0, AIMP),
        (4, stand_feet(add(AIMP, hips=((0, -.03, .012), Z3), chest=(Z3, (-.03, 0, 0))), (-.015, .125, .03), (.014, -.11, .008), (-.2, 0, 0))),
        (7, stand_feet(add(AIMP, hips=((0, -.08, .03), Z3), chest=(Z3, (-.05, 0, 0))), KNEEL_FL, (.008, -.16, .04), (-.55, 0, 0))),
        (11, add(KNEELP, hips=((0, .07, -.012), Z3), chest=(Z3, (.03, 0, 0)), weapon=(Z3, (-.03, 0, 0)))),
        (14, add(KNEELP, hips=((0, -.006, .002), Z3), chest=(Z3, (-.045, 0, 0)), weapon=((0, 0, -.006), (-.05, 0, 0)))),
        (17, add(KNEELP, hips=((0, .004, 0), Z3), chest=(Z3, (.012, 0, 0)))), (20, KNEELP)]))
    clip('from_kneel', 18, False, sequence([(0, KNEELP),
        (3, add(KNEELP, hips=((0, .01, -.012), Z3), chest=(Z3, (-.1, 0, 0)), weapon=(Z3, (-.03, 0, 0)))),
        (7, put(add(KNEELP, hips=((0, .1, -.035), Z3), chest=(Z3, (-.06, 0, 0))), fr=((0, -.19, .055), (-.75, 0, 0)))),
        (10, stand_feet(add(AIMP, hips=((0, -.05, .015), Z3), chest=(Z3, (-.04, 0, 0))), KNEEL_FL, (.012, -.14, .035), (-.3, 0, 0))),
        (13, stand_feet(add(AIMP, hips=((0, -.012, .004), Z3)), (-.015, .12, .025), (.02, -.09, 0))),
        (15, add(AIMP, hips=((0, .004, 0), Z3))), (18, AIMP)]))
    HANDS_DOWN = add(KNEELP, chest=(Z3, (-.55, 0, 0)), head=(Z3, (.35, 0, 0)), weapon=((0, .05, -.1), (-.3, 0, 0)))
    clip('to_prone', 20, False, sequence([(0, AIMP), (4, mix(AIMP, KNEELP, .6)), (8, HANDS_DOWN),
                                          (13, mix(HANDS_DOWN, PRONEP, .6)), (17, add(PRONEP, root=((0, 0, .015), Z3))), (20, PRONEP)]))
    # fb/infantryanim: on the ground (it hovered ~.1 above it: no point of the body touched down)
    PUSH_UP = P(root=((0, -.3, .095), (-1.0, 0, 0)), hips=((0, -.05, 0), Z3), chest=(.6, 0, 0), head=(.3, 0, 0), weapon=((0, .03, -.05), (.4, 0, 0)),
                fl=((-.04, .05, 0), (.4, 0, 0)), fr=((.06, -.02, .12), (.2, 0, 0)))
    clip('from_prone', 24, False, sequence([(0, PRONEP), (6, PUSH_UP), (12, mix(PUSH_UP, KNEELP, .7)), (17, KNEELP), (24, AIMP)]))
    # hit the dirt: a step and lunge forward, the body airborne for an instant, landing on the elbows in the prone pose
    LUNGE = add(AIMP, root=((0, .08, 0), (-.35, 0, 0)), hips=((0, -.08, 0), Z3), chest=(Z3, (-.25, 0, 0)), fl=((0, .12, 0), Z3), fr=((0, -.1, .05), Z3))
    FLIGHT = P(root=((0, -.15, .2), (-1.15, 0, 0)), chest=(.25, 0, 0), head=(.35, 0, 0), weapon=((0, .03, 0), (.7, 0, 0)),
               fl=((-.04, 0, .05), (.3, 0, 0)), fr=((.05, 0, .1), (.3, 0, 0)))
    clip('dive', 30, False, sequence([(0, AIMP), (5, LUNGE), (11, FLIGHT), (16, add(PRONEP, root=((0, 0, -.01), (.04, 0, 0)), chest=(Z3, (-.12, 0, 0)))),
                                      (20, add(PRONEP, root=((0, 0, .012), Z3))), (24, add(PRONEP, chest=(Z3, (-.05, 0, 0)))), (30, PRONEP)]))
    CRAWL = add(PRONEP, chest=(Z3, (-.28, 0, 0)), head=(Z3, (.05, 0, 0)), weapon=((-.05, -.04, -.04), (.2, .2, .9)))
    def crawl(t):
        s = math.sin(t * math.tau); c = math.cos(t * math.tau)
        # in the root's (lying) frame +z runs toward the head: each knee is drawn up in turn, the body rolls with it
        return add(CRAWL, root=((0, .01 * c, 0), (0, s * .06, 0)), hips=(Z3, (0, s * .12, s * .05)),
                   fl=((-.05 - .04 * max(0, s), 0, .14 * max(0, s)), Z3), fr=((.06 + .04 * max(0, -s), 0, .14 * max(0, -s)), Z3),
                   weapon=((0, .03 * s, 0), Z3))
    clip('crawl', 40, True, keyed(40, crawl, 4))

    # --- reactions
    COWER = P(hips=((0, -.26, 0), Z3), chest=(-.7, 0, .05), head=(-.35, 0, 0), weapon=((-.05, -.08, -.14), (-.9, .2, .7)),
              fl=((-.05, .12, 0), Z3), fr=((.05, -.12, .03), TOE_DOWN))
    def cower(t):
        jolt = math.exp(-((t - .45) * 14) ** 2)
        tremble = math.sin(t * math.tau * 9) * .01
        return add(COWER, chest=(Z3, (tremble - jolt * .12, 0, 0)), head=(Z3, (-jolt * .25, sin(t) * .1, 0)), hips=((0, -jolt * .02, 0), Z3))
    clip('cower', 45, True, keyed(45, cower, 3))
    # hit and survives: an upper-body layer (the legs keep their clip) - snap back, recover
    clip('flinch', 12, False, sequence([(0, AIMP), (2, add(AIMP, chest=(Z3, (.3, .15, -.08)), head=(Z3, (.35, .25, 0)), weapon=((0, -.03, .04), (.35, 0, 0)))),
                                        (5, add(AIMP, chest=(Z3, (.12, .06, -.03)), head=(Z3, (.12, .1, 0)), weapon=(Z3, (.12, 0, 0)))), (12, AIMP)]))
    THROW_SET = put(add(STAND, hips=((0, -.06, 0), Z3), fl=((0, .12, 0), Z3), fr=((0, -.12, 0), Z3)), weapon=SLUNG)
    clip('throw', 30, False, sequence([(0, AIMP), (6, THROW_SET), (12, add(THROW_SET, chest=(Z3, (.2, -.5, 0)), gr=(.12, -.28, .38), gl=(-.1, .25, .25))),
                                       (16, add(THROW_SET, chest=(Z3, (-.3, .35, 0)), gr=(.02, .35, .35), gl=(-.05, -.05, .1))),
                                       (22, add(THROW_SET, chest=(Z3, (-.12, .1, 0)))), (30, AIMP)]))
    WORK = add(KNEELP, chest=(Z3, (-.45, 0, 0)), head=(Z3, (.3, 0, 0)), weapon=((-.03, -.02, -.2), (.6, 0, .2)))
    def work(t):
        h = abs(math.sin(t * math.tau * 2))
        return add(WORK, gr=(0, -.02, .1 * h), chest=(Z3, (-.05 * h, .04 * sin(t), 0)), head=(Z3, (.05 * h, 0, 0)))
    clip('work', 48, True, keyed(48, work, 3))
    # hop: gather, spring, tuck, land deep and recover (a short drop into a trench; the game moves the body down)
    def hop(k):
        for i, (rise, sag, tuck, lean) in enumerate([(0, -.04, 0, -.08), (.012, -.07, 0, -.16), (.05, -.02, .03, -.12),
                                                     (.06, -.01, .05, -.1), (.02, -.05, .02, -.14), (0, -.11, 0, -.22),
                                                     (0, -.08, 0, -.16), (0, -.04, 0, -.1), (0, -.03, 0, -.08)]):
            k(i * 2, P(root=((0, 0, rise), Z3), hips=((0, sag, 0), Z3), chest=(lean, 0, 0), head=(-lean * .5, 0, 0), weapon=PORT,
                       fl=((0, .05, tuck), Z3), fr=((0, -.04, tuck * .8), Z3)))
    clip('hop', 16, False, hop)
    def deploy(t):
        w = math.sin(t * math.tau)
        return P(hips=(KNEEL_HIPS, Z3), chest=(-.5 + w * .05, 0, 0), head=(.32 + w * .04, .05, 0),
                 weapon=((-.03, -.04 + w * .01, -.12 + w * .025), (.9 + w * .12, 0, .22)), fl=(KNEEL_FL, Z3), fr=(KNEEL_FR, KNEEL_TOE))
    clip('deploy', 48, True, keyed(48, deploy, 6))

    # --- deaths (each ends lying still and holds; the renderer keeps the last frame)
    clip('die', 40, False, sequence([(0, AIMP), (4, add(AIMP, root=(Z3, (.08, 0, 0)), hips=((0, -.03, 0), Z3), chest=(Z3, (.18, 0, 0)), head=(Z3, (.25, .1, 0)))),
                                     (10, P(root=((0, -.02, 0), (.25, 0, .03)), hips=((0, -.11, 0), Z3), chest=(.1, 0, 0), head=(.14, .1, 0), weapon=((-.04, -.04, -.1), (-.6, 0, .4)))),
                                     (20, add(DEAD_BACK, root=((0, 0, .03), (-.15, 0, 0)))), (26, add(DEAD_BACK, root=((0, 0, .01), (.04, 0, 0)))), (32, DEAD_BACK), (40, DEAD_BACK)]))
    BUCKLE = P(hips=((0, -.24, 0), Z3), chest=(-.5, .2, .1), head=(-.4, .2, 0), weapon=((-.05, -.05, -.18), (-1.0, .1, .5)), fl=((0, .1, 0), Z3), fr=((0, -.08, .05), TOE_DOWN))
    clip('die_fwd', 40, False, sequence([(0, AIMP), (3, add(AIMP, chest=(Z3, (-.15, 0, 0)), head=(Z3, (-.2, 0, 0)))), (10, BUCKLE),
                                         (18, mix(BUCKLE, DEAD_FWD, .55)), (24, add(DEAD_FWD, root=((0, 0, .02), Z3))), (30, DEAD_FWD), (40, DEAD_FWD)]))
    SIDE = P(root=((.2, -.05, .1), (0, 1.45, .9)), chest=(-.2, .1, -.1), head=(-.1, .3, .3), weapon=((.05, .05, -.1), (-.5, .6, 1.2)),
             fl=((-.03, .1, .05), (0, 0, 0)), fr=((.03, -.06, 0), Z3))
    clip('die_spin', 40, False, sequence([(0, AIMP), (3, add(AIMP, chest=(Z3, (.1, .35, .05)), head=(Z3, (.2, .5, 0)))),
                                          (9, P(root=(Z3, (0, .3, .5)), hips=((0, -.08, 0), Z3), chest=(.05, .4, 0), head=(.2, .5, 0), weapon=((0, -.05, -.1), (-.6, .3, .8)), fl=((0, .04, 0), Z3))),
                                          (18, add(SIDE, root=((0, 0, .06), (0, -.25, 0)))), (24, add(SIDE, root=((0, 0, .015), Z3))), (30, SIDE), (40, SIDE)]))
    # thrown by an explosion: lifted off the feet on a ballistic arc and tumbled backward, limbs loose, a bounce on landing
    def blast(t):
        land = 24 / 45
        if t < land:
            u = t / land
            z = .38 * 4 * u * (1 - u) + .085 * u
            tilt = 1.75 * ease(min(1, u * 1.1))
            loose = math.sin(u * math.pi)
            return P(root=((0, -.45 * u, z), (tilt, 0, .25 * u)), hips=((0, -.05 * loose, 0), Z3), chest=(-.4 * loose, .2 * loose, 0),
                     head=(-.5 * loose, .3 * loose, 0), weapon=((.06 * loose, .15 * loose, .2 * loose), (-1.6 * u, .9 * u, 1.4 * u)),
                     fl=((-.04, .1 * loose, .16 * loose), Z3), fr=((.05, -.05 * loose, .08 * loose), Z3),
                     gl=(-.1 * loose, -.1 * loose, .2 * loose), gr=(.1 * loose, -.05 * loose, .15 * loose))
        u = (t - land) / (1 - land)
        bounce = .05 * math.exp(-u * 5) * abs(math.sin(u * math.pi * 3))
        return add(DEAD_BACK, root=((0, -.45 - .1 * ease(u) - .3, bounce), (.25 * math.exp(-u * 4), 0, .25)),
                   chest=(Z3, (-.15 * math.exp(-u * 4), 0, 0)))
    clip('die_blast', 45, False, keyed(45, blast, 1))
    KSLUMP = P(root=((.12, 0, .07), (0, 1.35, .3)), hips=((0, -.15, 0), Z3), chest=(-.35, .1, .1), head=(-.3, .2, .4),
               weapon=((.05, .04, -.12), (-.6, .5, 1.1)), fl=(KNEEL_L, Z3), fr=(KNEEL_R, TOE_DOWN))
    clip('die_kneel', 36, False, sequence([(0, KNEELP), (3, add(KNEELP, chest=(Z3, (.2, .1, 0)), head=(Z3, (.25, 0, 0)))),
                                           (12, P(hips=((0, -.245, .05), Z3), chest=(-.6, .1, .15), head=(-.45, .1, .2), weapon=((-.04, -.04, -.18), (-.9, .1, .5)), fl=(KNEEL_FL, Z3), fr=(KNEEL_FR, KNEEL_TOE))),
                                           (22, add(KSLUMP, root=((0, 0, .02), Z3))), (28, KSLUMP), (36, KSLUMP)]))
    PDEAD = add(PRONEP, chest=(Z3, (-.45, .1, 0)), head=(Z3, (-.6, .7, 0)), weapon=((.02, .04, -.03), (-.6, .3, .6)), gl=(-.03, -.04, -.04))
    clip('die_prone', 30, False, sequence([(0, PRONEP), (2, add(PRONEP, root=((0, 0, .025), Z3), chest=(Z3, (.15, 0, 0)), head=(Z3, (.2, 0, 0)))),
                                           (9, mix(PRONEP, PDEAD, .7)), (16, PDEAD), (30, PDEAD)]))
    # burning: staggers with the arms up and flailing, drops to the knees, falls forward
    FLAIL = lambda s: P(hips=((0, -.05, 0), (0, s * .3, 0)), chest=(.1, s * .5, s * .15), head=(.3, -s * .4, 0),
                        weapon=((0, -.05, .18), (1.1, s * .4, 0)), fl=((0, .08 * s, 0), Z3), fr=((0, -.08 * s, .04), Z3),
                        gl=(-.1, -.1 + s * .05, .25), gr=(.1, -.1 - s * .05, .2))
    clip('die_burn', 60, False, sequence([(0, AIMP), (6, FLAIL(1)), (13, FLAIL(-1)), (20, FLAIL(.8)), (27, FLAIL(-.9)),
                                          (35, add(BUCKLE, chest=(Z3, (.2, .3, 0)), gl=(-.05, -.05, .15))), (45, mix(BUCKLE, DEAD_FWD, .6)),
                                          (52, DEAD_FWD), (60, DEAD_FWD)]))

    # --- fb/deaths (2026-12-24, user: "improve the infantry dying animations"): more falls, appended after the 2026-12-12 set so
    # every earlier clip keeps its frames. The renderer picks one from where the round or the blast came from and turns the man
    # so he goes down away from it (UnitRenderer.Casualties.cs DeathClip).
    # knocked back: the round snaps the chest back, he staggers two steps backward and goes down flat on his back
    clip('die_back', 48, False, sequence([
        (0, AIMP),
        (3, add(AIMP, root=((0, -.03, 0), (.1, 0, 0)), chest=(Z3, (.3, 0, .05)), head=(Z3, (.35, .1, 0)))),
        (8, P(root=((0, -.14, 0), (.16, 0, .04)), hips=((0, -.04, 0), Z3), chest=(.28, 0, .06), head=(.3, .1, 0),
              weapon=((-.03, .02, .04), (.5, 0, .3)), fl=((0, .14, 0), Z3), fr=((0, .02, .07), Z3), gl=(-.04, -.03, .06))),
        (13, P(root=((0, -.28, -.02), (.3, 0, .07)), hips=((0, -.07, 0), Z3), chest=(.3, -.05, .08), head=(.32, .05, 0),
               weapon=((-.04, .02, .02), (.3, 0, .4)), fl=((0, .18, .07), Z3), fr=((0, -.02, 0), Z3), gl=(-.06, -.04, .08))),
        (18, P(root=((0, -.34, -.05), (.5, 0, .1)), hips=((0, -.14, 0), Z3), chest=(.25, -.05, .1), head=(.4, 0, 0),
               weapon=((-.05, -.02, -.04), (-.2, 0, .4)), fl=((0, .1, 0), Z3), fr=((0, .05, .02), Z3), gl=(-.08, -.05, .1))),
        (25, P(root=((0, -.2, .05), (1.1, 0, .14)), hips=((0, -.08, 0), Z3), chest=(-.05, 0, .05), head=(.1, .2, 0),
               weapon=((-.05, -.05, -.1), (-.6, 0, .5)), fl=((0, .1, .05), Z3), fr=((0, .02, .1), Z3))),
        (31, add(DEAD_BACK, root=((0, -.4, .035), (-.12, 0, 0)))),
        (36, add(DEAD_BACK, root=((0, -.4, .005), (.03, 0, 0)))),
        (42, add(DEAD_BACK, root=((0, -.4, 0), Z3))), (48, add(DEAD_BACK, root=((0, -.4, 0), Z3)))]))
    # the knees buckle: down onto both knees, a sway, then he pitches forward onto his face with the feet still behind
    KNEES = P(hips=((0, -.25, 0), Z3), chest=(-.3, 0, 0), head=(-.35, 0, 0), weapon=((-.05, -.05, -.16), (-.9, .1, .4)),
              fl=((0, -.28, .03), TOE_DOWN), fr=((0, -.3, .03), TOE_DOWN))
    clip('die_knees', 52, False, sequence([
        (0, AIMP),
        (3, add(AIMP, chest=(Z3, (-.12, 0, 0)), head=(Z3, (-.15, 0, 0)))),
        (9, mix(BUCKLE, KNEES, .5)),
        (15, add(KNEES, root=((0, 0, -.01), Z3))),
        (22, add(KNEES, chest=(Z3, (-.15, .15, .1)), head=(Z3, (-.25, .25, 0)))),
        (30, P(root=((0, -.1, .04), (-.8, 0, .1)), hips=((0, -.2, 0), Z3), chest=(-.3, .1, .1), head=(-.2, .3, 0),
               weapon=((-.05, -.05, -.18), (-1.0, .1, .5)), fl=((0, -.28, .03), TOE_DOWN), fr=((0, -.3, .03), TOE_DOWN))),
        (37, add(DEAD_FWD, root=((0, -.08, .03), Z3))),
        (42, add(DEAD_FWD, root=((0, -.08, 0), Z3))), (52, add(DEAD_FWD, root=((0, -.08, 0), Z3)))]))
    # crumpling where he stands: the legs go, he folds down and rolls onto his side, knees drawn up
    CURL = dict(fl=((0, .12, .02), Z3), fr=((0, .1, .04), Z3))
    clip('die_crumple', 44, False, sequence([
        (0, AIMP),
        (3, add(AIMP, chest=(Z3, (-.1, .2, 0)), head=(Z3, (-.1, .25, 0)))),
        (9, P(root=(Z3, (0, .08, .05)), hips=((0, -.3, 0), Z3), chest=(-.45, .2, .25), head=(-.4, .3, .3),
              weapon=((-.05, -.05, -.2), (-1.1, .1, .4)), fl=((-.02, .08, 0), Z3), fr=((.03, -.05, 0), Z3))),
        (16, P(root=((.08, -.04, .03), (0, .55, .45)), hips=((0, -.3, 0), Z3), chest=(-.5, .15, .2), head=(-.35, .3, .3),
               weapon=((-.05, -.05, -.2), (-1.1, .3, .7)), fl=((-.02, .1, .02), Z3), fr=((.03, .02, .02), Z3))),
        (24, add(SIDE, root=((-.12, -.12, .03), (0, 0, -.45)), **CURL)),
        (30, add(SIDE, root=((-.12, -.12, 0), (0, 0, -.45)), **CURL)),
        (44, add(SIDE, root=((-.12, -.12, 0), (0, 0, -.45)), **CURL))]))
    # a blast from the side: thrown sideways (s = 1 to his right, -1 to his left), rolling over in the air, face down on landing
    def tumble(s):
        land = 22 / 46
        def fn(t):
            if t < land:
                u = t / land
                z = .32 * 4 * u * (1 - u) + .085 * u
                loose = math.sin(u * math.pi)
                return P(root=((s * .6 * u, -.1 * u, z), (PRONE_TILT * ease(u), s * 1.6 * loose, s * .5 * u)),
                         hips=((0, -.05 * loose, 0), Z3), chest=(-.3 * loose, s * .3 * loose, 0), head=(-.4 * loose, s * .4 * loose, 0),
                         weapon=((.05 * loose, .1 * loose, .15 * loose), (-1.2 * u, .8 * u, 1.2 * u)),
                         fl=((-.04, .1 * loose, .14 * loose), Z3), fr=((.05, -.06 * loose, .1 * loose), Z3),
                         gl=(-.1 * loose, -.1 * loose, .2 * loose), gr=(.1 * loose, -.05 * loose, .15 * loose))
            u = (t - land) / (1 - land)
            bounce = .045 * math.exp(-u * 5) * abs(math.sin(u * math.pi * 3))
            rock = s * .2 * math.sin(u * math.pi) * math.exp(-u * 3)
            return add(DEAD_FWD, root=((s * .6 + s * .08 * ease(u), .1, bounce), (.05, rock, s * .5 - .1)))
        return fn
    clip('die_tumble', 46, False, keyed(46, tumble(1), 1))
    clip('die_tumble_l', 46, False, keyed(46, tumble(-1), 1))
    # a blast from behind: thrown forward off his feet, arms out, and down on his face
    def thrown(t):
        land = 20 / 44
        if t < land:
            u = t / land
            z = .3 * 4 * u * (1 - u) + .085 * u
            loose = math.sin(u * math.pi)
            return P(root=((0, .65 * u, z), (PRONE_TILT * ease(min(1, u * 1.15)), .3 * loose, .2 * u)),
                     hips=((0, -.05 * loose, 0), Z3), chest=(.3 * loose, .2 * loose, 0), head=(.45 * loose, .2 * loose, 0),
                     weapon=((.05 * loose, .2 * loose, .1 * loose), (1.0 * u, .5 * u, .8 * u)),
                     fl=((-.04, -.1 * loose, .18 * loose), Z3), fr=((.05, -.15 * loose, .12 * loose), Z3),
                     gl=(-.12 * loose, .1 * loose, .2 * loose), gr=(.12 * loose, .05 * loose, .2 * loose))
        u = (t - land) / (1 - land)
        bounce = .04 * math.exp(-u * 5) * abs(math.sin(u * math.pi * 3))
        return add(DEAD_FWD, root=((0, .85 + .06 * ease(u), bounce), (.05 * math.exp(-u * 4), 0, .1)))
    clip('die_thrown', 44, False, keyed(44, thrown, 1))
    # trailer pass 3 (user: "the victors cheering"): a cheer after a capture. The rifle punched up overhead in both hands, the
    # head thrown back, a bounce on the toes; two pumps a cycle, each man on his own phase (UnitRenderer: idle men at a site
    # their side has just taken)
    UP = ((-.03, -.07, .3), (.55, 0, .12))   # the rifle held up over the head, muzzle high
    def cheer(t):
        pump = .5 - .5 * math.cos(t * 2 * math.tau)           # 0 low .. 1 at the top of each punch
        hop = max(0., math.sin(t * 2 * math.tau - .6)) ** 2     # up on the toes as the rifle goes up
        w = .55 + .45 * pump
        return P(root=((0, 0, .012 * hop), Z3), hips=((0, -.012 * (1 - hop), 0), (0, .05 * sin(t), 0)),
                 chest=(-.1 - .06 * pump, .06 * sin(t), 0), head=(-.32 - .12 * pump, .1 * sin(t), 0),
                 weapon=((UP[0][0], UP[0][1] * w, UP[0][2] * w - .05), (UP[1][0] * w, .08 * sin(t), UP[1][2])),
                 fl=((-.012, .02, .01 * hop), Z3), fr=((.012, -.02, .01 * hop), Z3))
    clip('cheer', 48, True, keyed(48, cheer, 2))

    # fb/infantryanim (2026-12-29): appended after the cheer, so every earlier clip keeps its frames.
    # kneel <-> prone without standing up (to_prone starts and from_prone ends standing: a pop up from a kneel)
    clip('kneel_to_prone', 22, False, sequence([(0, KNEELP), (5, add(KNEELP, chest=(Z3, (-.25, 0, 0)), head=(Z3, (.12, 0, 0)), weapon=((0, .02, -.04), (-.12, 0, 0)))),
        (9, HANDS_DOWN), (14, mix(HANDS_DOWN, PRONEP, .6)), (18, add(PRONEP, root=((0, 0, .014), Z3))), (22, PRONEP)]))
    clip('prone_to_kneel', 22, False, sequence([(0, PRONEP), (6, PUSH_UP), (12, mix(PUSH_UP, KNEELP, .7)),
        (17, add(KNEELP, hips=((0, -.012, .004), Z3), chest=(Z3, (-.04, 0, 0)))), (22, KNEELP)]))
    # hit and survives (user: 'the damage flinch looks so horrible'): upper-body layers built on the stance each is played over,
    # so the torso never jumps to another stance's height (the old flinch stood up from a kneel or from prone). A short jolt
    # away from the hit, the head and rifle knocked off line, recovery with a small overshoot; the runtime picks one per
    # man, delays and weights it by the damage. a / b: aiming, twisted to the right / left; low: at ease or walking (low ready).
    def jolt(base, back, twist, roll, head, muzzle, k=1.):
        return sequence([(0, base),
            (2, add(base, chest=(Z3, (back * k, twist * k, roll * k)), head=(Z3, (head * k, twist * 1.2 * k, 0)), weapon=((0, -.012 * k, .012 * k), (muzzle * k, twist * .5 * k, -roll * k)))),
            (5, add(base, chest=(Z3, (back * .45 * k, twist * .5 * k, roll * .4 * k)), head=(Z3, (head * .4 * k, twist * .6 * k, 0)), weapon=(Z3, (muzzle * .4 * k, twist * .2 * k, 0)))),
            (9, add(base, chest=(Z3, (-back * .12 * k, -twist * .1 * k, 0)), head=(Z3, (-head * .1 * k, 0, 0)))), (15, base)])
    clip('flinch_a', 15, False, jolt(AIMP, .17, .13, -.05, .2, .2))
    clip('flinch_b', 15, False, jolt(AIMP, .14, -.15, .06, .16, .16))
    clip('flinch_low', 15, False, jolt(STAND, .16, .11, -.05, .22, .12))
    clip('flinch_kneel', 15, False, jolt(KNEELP, .13, .1, -.04, .16, .16))
    clip('flinch_prone', 15, False, sequence([(0, PRONEP),
        (2, add(PRONEP, chest=(Z3, (-.12, .07, 0)), head=(Z3, (-.2, .12, 0)), weapon=((0, 0, -.006), (-.14, .04, 0)))),
        (5, add(PRONEP, chest=(Z3, (-.05, .03, 0)), head=(Z3, (-.08, .05, 0)), weapon=(Z3, (-.05, 0, 0)))),
        (9, add(PRONEP, chest=(Z3, (.015, 0, 0)))), (15, PRONEP)]))

    for fc in action_fcurves(arm):
        for kp in fc.keyframe_points:
            kp.interpolation = 'BEZIER'; kp.handle_left_type = kp.handle_right_type = 'AUTO_CLAMPED'
        fc.update()
    drop_weapons(arm, clips)
    return clips, cursor[0]

# fb/deaths (2026-12-24, user: "weapons dropped"): in every death the weapon leaves his hands and lands on the ground beside
# the body. Per clip: (release frame, frames in the air, distance out from the hips, barrel turn from the body's line, arc).
DROPS = {'die': (8, 10, .3, .6, .06), 'die_fwd': (9, 10, .28, -.5, .05), 'die_spin': (8, 11, .32, .9, .06), 'die_blast': (2, 18, .5, 1.3, .22),
         'die_kneel': (10, 9, .26, .4, .04), 'die_prone': (5, 7, .2, .3, .015), 'die_burn': (5, 12, .3, -.8, .08), 'die_back': (4, 12, .34, .7, .1),
         'die_knees': (12, 9, .27, -.4, .04), 'die_crumple': (8, 9, .25, .5, .04), 'die_tumble': (2, 16, .45, 1.1, .2),
         'die_tumble_l': (2, 16, .45, -1.1, .2), 'die_thrown': (2, 16, .5, -1.2, .2)}
LIE = {'pistol': .012, 'launcher': .045, 'flamer': .03}   # the weapon bone's height lying on its side (rig units)

def drop_weapons(arm, clips):
    """Rekeys the weapon bone every frame from the release on: a short arc from the hands to the ground beside the body, a
    small bounce, then still. The hand targets (children of the weapon) are rekeyed to where the authored clip had them, so
    the arms fall as before and the empty hands lie where the weapon was."""
    scene = bpy.context.scene
    pb = arm.pose.bones
    W, GL, GR, H, HD = pb['weapon'], pb['grip.L'], pb['grip.R'], pb['hips'], pb['head']
    lie = LIE.get(arm.get('se_weapon', 'rifle'), .022)
    for name, start, count, loop in clips:
        if name not in DROPS: continue
        release, flight, dist, turn, arc = DROPS[name]
        frames = list(range(start + release, start + count + 1))
        rec = {}
        for f in frames:
            scene.frame_set(f)
            rec[f] = (W.matrix.copy(), GL.matrix.copy(), GR.matrix.copy())
        scene.frame_set(start + count)
        hips, head = H.matrix.translation.copy(), HD.matrix.translation.copy()
        axis = Vector((head.x - hips.x, head.y - hips.y, 0))
        axis = axis.normalized() if axis.length > 1e-4 else Vector((0, 1, 0))
        perp = Vector((axis.y, -axis.x, 0))
        side = 1 if (rec[start + count][0].translation - hips).dot(perp) >= 0 else -1
        target = Vector((hips.x, hips.y, 0)) + perp * side * dist + axis * .08
        target.z = lie
        yaw = math.atan2(axis.y, axis.x) + turn
        by = Vector((math.cos(yaw), math.sin(yaw), 0))     # the barrel along the ground
        bx = Vector((0, 0, 1 if side > 0 else -1))         # lying on its side
        bz = bx.cross(by)
        landed = Matrix((bx, by, bz)).transposed().to_4x4(); landed.translation = target
        m0 = rec[frames[0]][0]
        q0, q1, p0 = m0.to_quaternion(), landed.to_quaternion(), m0.translation.copy()
        last = {}
        for f in frames:
            n = f - frames[0]
            t = min(1.0, n / float(flight))
            pos = p0.lerp(target, t)
            pos.z += arc * 4 * t * (1 - t)
            k = (n - flight) / 6.0
            if 0 <= k < 1: pos.z += .012 * math.sin(k * math.pi) * (1 - k)   # one small bounce
            m = q0.slerp(q1, ease(t)).to_matrix().to_4x4(); m.translation = pos
            scene.frame_set(f)
            for b, want in ((W, m), (GL, rec[f][1]), (GR, rec[f][2])):
                prev = last.get(b.name, b.rotation_euler.copy())
                b.matrix = want
                bpy.context.view_layer.update()
                e = b.rotation_euler.copy(); e.make_compatible(prev); b.rotation_euler = e
                last[b.name] = e.copy()
                b.keyframe_insert('location', frame=f); b.keyframe_insert('rotation_euler', frame=f)

def action_fcurves(arm):
    """The armature action's F-curves (legacy actions, or Blender 4.4+ layered actions)."""
    act = arm.animation_data.action if arm.animation_data else None
    if act is None: return []
    if hasattr(act, 'layers') and len(act.layers):
        out = []
        for layer in act.layers:
            for strip in layer.strips:
                for bag in getattr(strip, 'channelbags', []): out.extend(bag.fcurves)
        if out: return out
    return list(getattr(act, 'fcurves', []))

# ---------------------------------------------------------------- bake (SEA2, docs/art/ANIMATION.md §2)
C = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))   # Blender (x,y,z) <-> Unity (x,z,y)
UPPER = ('chest', 'head', 'upperarm.L', 'forearm.L', 'upperarm.R', 'forearm.R', 'weapon')
FLAG_LOOP, FLAG_HOLD = 1, 2

def bake(arm, path, clips, frames):
    scene = bpy.context.scene
    rest_inv = {n: arm.data.bones[n].matrix_local.inverted() for n in DEFORM}
    upper = sum(1 << i for i, n in enumerate(DEFORM) if n in UPPER)
    with open(path, 'wb') as fh:
        fh.write(b'SEA2'); fh.write(struct.pack('<IIII', len(DEFORM), frames, len(clips), upper))
        for name, start, count, loop in clips:
            assert len(name) <= 15, name
            fh.write(name.encode('ascii').ljust(16, b'\0'))
            fh.write(struct.pack('<IIfI', start, count, FPS, FLAG_LOOP if loop else FLAG_HOLD))
        for f in range(frames):
            scene.frame_set(f)
            for n in DEFORM:
                m = C @ (arm.pose.bones[n].matrix @ rest_inv[n]) @ C
                for r in range(3): fh.write(struct.pack('<4f', m[r][0], m[r][1], m[r][2], m[r][3]))
    return frames

def preview_sheet(arm, body, gear, clips, png, columns=8):
    """Contact sheet of every clip's key frames for one role (authoring review only)."""
    scene = bpy.context.scene
    picks = []
    for name, start, count, loop in clips:
        for q in ((0, .5) if loop else (0, .35, 1)):
            picks.append((name, start + int(round(q * count))))
    for ob in scene.objects:
        if ob.type in ('MESH', 'ARMATURE'): ob.hide_render = True
    cam_d = bpy.data.cameras.new('sheet'); cam_d.type = 'ORTHO'; cam_d.ortho_scale = 1.5
    cam = bpy.data.objects.new('sheet', cam_d); scene.collection.objects.link(cam); scene.camera = cam
    scene.render.engine = 'BLENDER_WORKBENCH'
    sh = scene.display.shading; sh.light = 'STUDIO'; sh.color_type = 'VERTEX'; sh.show_shadows = False
    scene.render.resolution_x = scene.render.resolution_y = 256
    tiles = []
    for ob in (arm, body, gear): ob.hide_render = False
    ground = bpy.data.meshes.new('g'); ground.from_pydata([(-2, -2, 0), (2, -2, 0), (2, 2, 0), (-2, 2, 0)], [], [(0, 1, 2, 3)])
    g = bpy.data.objects.new('ground', ground); scene.collection.objects.link(g)
    o = arm.location.copy(); g.location = o
    cam.location = o + Vector((1.6, 2.2, 1.3)); cam.rotation_euler = (math.radians(68), 0, math.radians(144))
    d = os.path.dirname(png)
    for i, (name, f) in enumerate(picks):
        scene.frame_set(f)
        p = os.path.join(d, '_t%03d.png' % i); scene.render.filepath = p
        bpy.ops.render.render(write_still=True); tiles.append((name, p))
    rows = (len(tiles) + columns - 1) // columns
    sheet = bpy.data.images.new('sheet', 256 * columns, 256 * rows)
    px = [0.] * (256 * columns * 256 * rows * 4)
    for i, (name, p) in enumerate(tiles):
        im = bpy.data.images.load(p); src = list(im.pixels)
        cx, cy = (i % columns) * 256, (rows - 1 - i // columns) * 256
        for y in range(256):
            row = src[y * 256 * 4:(y + 1) * 256 * 4]
            at = ((cy + y) * 256 * columns + cx) * 4
            px[at:at + 256 * 4] = row
        bpy.data.images.remove(im); os.remove(p)
    sheet.pixels = px; sheet.filepath_raw = png; sheet.file_format = 'PNG'; sheet.save()
    print('[se] sheet', png, ' '.join('%d:%s' % (i, n) for i, (n, _) in enumerate(tiles)))

# ---------------------------------------------------------------- model, bind, paint, export (2026-12-12)
def bind(arm, body, rigid):
    """Body shell: bone-heat weights over the deform bones (not the weapon), limited to two per vertex. Rigid parts:
    one vertex group for their ob['bone']. Every part gets an Armature modifier (first) for previews."""
    for o in bpy.context.view_layer.objects: o.select_set(False)
    for b in arm.data.bones: b.use_deform = b.name in DEFORM and b.name != 'weapon'
    body.select_set(True); arm.select_set(True); bpy.context.view_layer.objects.active = arm
    bpy.ops.object.parent_set(type='ARMATURE_AUTO')
    for b in arm.data.bones: b.use_deform = b.name in DEFORM
    se_skin.limit_weights(body, DEFORM)
    for o in bpy.context.view_layer.objects: o.select_set(False)
    bpy.context.view_layer.objects.active = body; body.select_set(True)
    bpy.ops.object.vertex_group_normalize_all(group_select_mode='ALL', lock_active=False)
    for ob in rigid:
        g = ob.vertex_groups.new(name=ob['bone'])
        g.add(list(range(len(ob.data.vertices))), 1.0, 'REPLACE')
        mod = ob.modifiers.new('Rig', 'ARMATURE'); mod.object = arm
        ob.modifiers.move(len(ob.modifiers) - 1, 0)

# The operational-zoom simple figure (2026-12-13): the rifleman's (and the exo's) LOD2 posed in a short walking stride and
# frozen into one unskinned SEM2 mesh, `SoldierSimple<r>`, drawn by UnitRenderer.AddSimpleFigure (Model.Soldier / Model.Exo
# through MeshKit) with the team colour as the instance colour: the headgear takes it fully, the uniform a light cast.
SIMPLE_ROLES = (0, 4)
SIMPLE_RATIO = .03   # ~180 triangles: thousands are drawn at the operational zoom
CAMO_MEAN = (.46, .45, .33)
CAMO_KEYS = ('uniform', 'uniform2', 'cover', 'cover2')   # palette keys that take the camouflage (2026-12-13: + the helmet cover)
SIMPLE_TEAM_RATIO = .3   # the team band and crown patch are a few dozen triangles: keep them through the simple figure's decimation

def export_simple(role, arm, b, t, clips):
    scene = bpy.context.scene
    start = next(c[1] for c in clips if c[0] == 'walk')
    objs = []
    for ob, ratio in ((b, SIMPLE_RATIO), (t, SIMPLE_TEAM_RATIO)):
        d = se_skin.lod(ob, ratio, ob.name + '_simple', DEFORM)
        mod = d.modifiers.new('Rig', 'ARMATURE'); mod.object = arm
        objs.append(d)
    scene.frame_set(start + 4)
    dg = bpy.context.evaluated_depsgraph_get()
    posed = []
    for d in objs:
        me = bpy.data.meshes.new_from_object(d.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
        p = bpy.data.objects.new(d.name + '_p', me); scene.collection.objects.link(p); posed.append(p)
    for p in posed:   # the uniform takes the camouflage's mean colour (the figure is a few pixels tall)
        me = p.data; col = me.color_attributes.get('Col')
        uni = set(v for f in me.polygons if me.materials[f.material_index].get('se_key', '') in CAMO_KEYS for v in f.vertices)
        for v in uni:
            c = col.data[v].color; col.data[v].color = (c[0] * CAMO_MEAN[0], c[1] * CAMO_MEAN[1], c[2] * CAMO_MEAN[2], c[3])
    se_skin._select_only(posed, posed[0])
    bpy.ops.object.join()
    out = bpy.context.view_layer.objects.active
    n = se_skin.export(out, os.path.join(OUT, 'SoldierSimple%d.bytes' % role), DEFORM, atlas=('Infantry', CAMO_KEYS, 0, 'simple'))
    print('[se] SoldierSimple%d: %d tris' % (role, n[1]))
    for o in objs + [out]: bpy.data.objects.remove(o, do_unlink=True)
    scene.frame_set(0)

LOD_SUFFIX = ('', '_lod1', '_lod2')
LOD_RATIO = (1.0, .34, .12)
TEAM_LOD_RATIO = (1.0, .6, .35)   # 2026-12-13: the team overlay is a thin band and a patch now; a deep collapse tears them

def build_role(role, coll, keep=False):
    arm = make_rig(coll, 'Rig_' + ROLES[role], WEAPON[role], (0, 0, 0))
    clips, frames = animate(arm)
    bpy.context.scene.frame_set(0)
    parts, team = se_soldier.build(role, WEAPON[role], WEAPON_AT, ELBOW, WRIST, coll)
    body = next(o for o in parts if o.name.startswith('Body'))
    bind(arm, body, [o for o in parts + team if o is not body])
    b = se_skin.prepare(parts, 'SoldierBody_' + ROLES[role], coll)
    t = se_skin.prepare(team, 'SoldierTeam_' + ROLES[role], coll)
    for o in parts + team: o.hide_render = True
    se_skin.bake_colours(b, ao_distance=.05, grime=(.16, .4))
    se_skin.bake_colours(t, ao_distance=.03, grime=(0, 0))
    tris = []
    for level in (0, 1, 2):
        pair = []
        for ob, base in ((b, 'Soldier%d' % role), (t, 'SoldierTeam%d' % role)):
            src = ob if level == 0 else se_skin.lod(ob, (LOD_RATIO if ob is b else TEAM_LOD_RATIO)[level], ob.name + LOD_SUFFIX[level], DEFORM)
            if level == 0: se_skin.limit_weights(ob, DEFORM)
            # 2026-12-12 (atlas round): the uniform samples the camouflage layer 'Infantry' (box-projected, see se_skin.export);
            # 2026-12-13: the whole body samples it ('quad' layout), so the kit keeps its own colours
            atl = ('Infantry', CAMO_KEYS, .42, 'quad')   # the team overlay too: scuffed paint under the team colour
            pair.append(se_skin.export(src, os.path.join(OUT, base + LOD_SUFFIX[level] + '.bytes'), DEFORM, atlas=atl)[1])
            if level: bpy.data.objects.remove(src, do_unlink=True)
        tris.append(tuple(pair))
    bake(arm, os.path.join(OUT, 'SoldierAnim%d.bytes' % role), clips, frames)
    for ob in (b, t):
        mod = ob.modifiers.new('Rig', 'ARMATURE'); mod.object = arm
    if role in SIMPLE_ROLES: export_simple(role, arm, b, t, clips)
    if not keep:
        for o in parts + team: bpy.data.objects.remove(o, do_unlink=True)
    return arm, b, t, clips, frames, tris

def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    only = [int(x) for x in argv[argv.index('--roles') + 1].split(',')] if '--roles' in argv else list(range(len(ROLES)))
    sheet_png = argv[argv.index('--sheet') + 1] if '--sheet' in argv else None
    scene = bpy.context.scene
    scene.render.fps = int(FPS)
    coll = bpy.data.collections.get('SE Soldiers') or bpy.data.collections.new('SE Soldiers')
    if coll.name not in scene.collection.children: scene.collection.children.link(coll)
    for ob in list(coll.objects): bpy.data.objects.remove(ob, do_unlink=True)
    clips = []
    # fb/deaths (2026-12-24): --anim-only rebakes SoldierAnim<r>.bytes alone (the rig and clips), leaving every mesh as committed
    if '--anim-only' in argv:
        for role in only:
            arm = make_rig(coll, 'Rig_' + ROLES[role], WEAPON[role], (0, 0, 0))
            clips, frames = animate(arm)
            bake(arm, os.path.join(OUT, 'SoldierAnim%d.bytes' % role), clips, frames)
            print('[se] %-14s animation only, %d frames, %d clips' % (ROLES[role], frames, len(clips)))
            bpy.data.objects.remove(arm, do_unlink=True)
        for name, start, count, loop in clips:
            print('[se] clip %-13s %4d %3d %s' % (name, start, count, 'loop' if loop else 'once'))
        return
    for i, role in enumerate(only):
        last = i == len(only) - 1
        arm, b, t, clips, frames, tris = build_role(role, coll, keep=last)
        print('[se] %-14s tris (body+team) %s, %d frames, %d clips' % (ROLES[role], ' / '.join('%d+%d' % x for x in tris), frames, len(clips)))
        if sheet_png and role == only[0]:
            preview_sheet(arm, b, t, clips, sheet_png)
        if not last:
            for o in (arm, b, t): bpy.data.objects.remove(o, do_unlink=True)
    for name, start, count, loop in clips:
        print('[se] clip %-13s %4d %3d %s' % (name, start, count, 'loop' if loop else 'once'))
    print('[se] wrote %d soldiers to %s' % (len(only), OUT))

if not globals().get('SE_NO_MAIN'):
    main()
