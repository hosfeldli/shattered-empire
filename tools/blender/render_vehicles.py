# Review renders of the atlas vehicles (vehicles lane, 2026-12-22): builds and bakes each vehicle into a scratch atlas
# (nothing in the repo is written unless <models> / <atlas> point there), assembles it as the renderer draws it (hull,
# turret, gun, wheels, LOD track band) and renders EEVEE views with a 1.75 m figure beside it for scale:
#   <out>/<tag>_<name>_front.png / _side.png / _rear.png / _top.png
#   blender -b --factory-startup --python tools/blender/render_vehicles.py -- <out> <tag> <scratch> Tank Ifv Howitzer ...
# <scratch> receives the .bytes and atlas PNGs of this build (a temp folder). Names: Tank or any build_atlas_vehicles name.
import sys, os, math, importlib
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bpy
from mathutils import Vector, Matrix
import se_atlas, build_tank_atlas, build_atlas_vehicles

args = sys.argv[sys.argv.index('--') + 1:]
out, tag, scratch, names = args[0], args[1], args[2], args[3:]
res = (1200, 760)
os.makedirs(out, exist_ok=True)
models, atlas = os.path.join(scratch, 'Models'), os.path.join(scratch, 'UnitAtlas')
os.makedirs(models, exist_ok=True); os.makedirs(atlas, exist_ok=True)
# drawn scale of each vehicle in the game relative to its drawn model (UnitRenderer: TankVisualScale, AirDefenseScale)
VIS = {'Tank': 1.25, 'Autonomous': 1.25, 'AirDefense': 1.18}
VIS.update({k: float(v) for k, v in (a.split('=') for a in os.environ.get('SE_VIS', '').split(',') if '=' in a)})
MAN = 1.75 / 5.875   # a 1.75 m soldier in drawn units (WorldScale.Vehicle .235 x 25 m)


def figure(scene, h, x, y):
    """A plain grey 1.75 m figure (legs, torso, head) at (x, y), h tall."""
    me = bpy.data.meshes.new('Man')
    import bmesh
    bm = bmesh.new()
    def box(c, s):
        r = bmesh.ops.create_cube(bm, size=1)
        for v in r['verts']: v.co = Vector((c[0] + v.co.x * s[0], c[1] + v.co.y * s[1], c[2] + v.co.z * s[2]))
    box((x, y, h * .25), (h * .16, h * .1, h * .5))
    box((x, y, h * .66), (h * .26, h * .13, h * .34))
    box((x, y, h * .91), (h * .12, h * .12, h * .14))
    bm.to_mesh(me); bm.free()
    ob = bpy.data.objects.new('Man', me); scene.collection.objects.link(ob)
    m = bpy.data.materials.new('man'); m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'); b.inputs['Base Color'].default_value = (.12, .13, .10, 1)
    me.materials.append(m)
    return ob


def stage(scene, vis, size):
    w = bpy.data.worlds.new('w'); scene.world = w; w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == 'BACKGROUND'); bg.inputs['Color'].default_value = (.42, .50, .62, 1); bg.inputs['Strength'].default_value = .9
    sd = bpy.data.lights.new('sun', 'SUN'); sd.energy = 3.6; sd.angle = math.radians(3)
    so = bpy.data.objects.new('sun', sd); scene.collection.objects.link(so)
    so.rotation_euler = (math.radians(50), 0, math.radians(-35))
    gm = bpy.data.meshes.new('g'); gm.from_pydata([(-20, -20, 0), (20, -20, 0), (20, 20, 0), (-20, 20, 0)], [], [(0, 1, 2, 3)])
    g = bpy.data.objects.new('floor', gm); scene.collection.objects.link(g)
    gmat = bpy.data.materials.new('floor'); gmat.use_nodes = True
    b = next(n for n in gmat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'); b.inputs['Base Color'].default_value = (.16, .15, .10, 1); b.inputs['Roughness'].default_value = 1
    gm.materials.append(gmat)
    try: scene.render.engine = 'BLENDER_EEVEE_NEXT'
    except TypeError: scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.view_settings.view_transform = 'AgX' if 'AgX' in [i.identifier for i in bpy.types.ColorManagedViewSettings.bl_rna.properties['view_transform'].enum_items] else 'Filmic'
    cam = bpy.data.cameras.new('cam'); cam.lens = 70
    co = bpy.data.objects.new('cam', cam); scene.collection.objects.link(co); scene.camera = co
    return co


def shoot(scene, co, name, yaw, pitch, dist, target):
    y, p = math.radians(yaw), math.radians(pitch)
    d = Vector((math.sin(y) * math.cos(p), -math.cos(y) * math.cos(p), math.sin(p)))
    co.location = target + d * dist
    co.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
    scene.render.filepath = os.path.join(out, '%s_%s.png' % (tag, name))
    bpy.ops.render.render(write_still=True, scene=scene.name)


ns = build_atlas_vehicles.military()
for name in names:
    if name == 'Tank':
        objs, wheels, _ = build_tank_atlas.run(models, atlas)
        scene = bpy.data.scenes['TankAtlas']
        parts = list(objs.values()) + wheels
    else:
        build_atlas_vehicles.run(name, models, atlas, ns=ns)
        scene = bpy.data.scenes['Atlas_' + name]
        parts = [o for o in scene.objects if o.type == 'MESH' and not o.hide_get() and o.name != 'Ground']
    prev = bpy.data.materials.get('sa_preview')
    for o in scene.objects:
        if o.type != 'MESH': continue
        if o.name.endswith('_lod1') or o.name.endswith('_lod2') or o.name == 'Ground': o.hide_render = True; continue
        o.hide_set(False); o.hide_render = False
        if prev: o.data.materials.clear(); o.data.materials.append(prev)
    vis = VIS.get(name, 1.0)
    for o in scene.objects:
        if o.type == 'MESH' and not o.hide_render: o.matrix_world = Matrix.Scale(vis, 4) @ o.matrix_world
    # aircraft are modelled about their own centre: lift anything below the floor onto it, so wings and stores show
    zs = [(o.matrix_world @ Vector(c)).z for o in scene.objects if o.type == 'MESH' and not o.hide_render for c in o.bound_box]
    if zs and min(zs) < 0:
        for o in scene.objects:
            if o.type == 'MESH' and not o.hide_render: o.matrix_world = Matrix.Translation((0, 0, -min(zs) + .01)) @ o.matrix_world
    co = stage(scene, vis, 1)
    figure(scene, MAN, .48 * vis + .1, .1)
    bb = [o.matrix_world @ Vector(c) for o in scene.objects if o.type == 'MESH' and not o.hide_render and o.name not in ('floor', 'Man') for c in o.bound_box]
    lo = Vector((min(v.x for v in bb), min(v.y for v in bb), 0)); hi = Vector((max(v.x for v in bb), max(v.y for v in bb), max(v.z for v in bb)))
    c = (lo + hi) / 2; c.z = hi.z * .4
    span = max(hi.x - lo.x, hi.y - lo.y, hi.z * 1.4)
    for view, yaw, pitch, dist in (('front', 220, 18, 3.4), ('side', 270, 6, 3.3), ('rear', 35, 24, 3.4), ('top', 200, 48, 6.5)):
        shoot(scene, co, name + '_' + view, yaw, pitch, dist * span, c)
print('[render_vehicles] done', names)
