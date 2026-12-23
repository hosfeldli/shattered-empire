# Scale line-up of exported SEM1 ruin models (ruins overhaul, 2026-12-22): each model drawn at the size the city
# renderer gives it (game units: 1 = 25 m), on a ground plane beside a tank (.27 long) and rifle-squad soldiers
# (1.75 m = .07), from an RTS camera. Renders <out>_wide.png (tactical) and <out>_close.png.
#   "<blender.exe>" -b --factory-startup --python tools/blender/preview_ruins.py -- <models-dir> <out-prefix> Name:width[:H] ...
# H is the model's natural height ratio (build_town.py NATURAL); the renderer draws it width x width*H.
import bpy, sys, os, struct, math

args = sys.argv[sys.argv.index('--') + 1:]
src, out = args[0], args[1]
NAT = {'RuinHouse': .92, 'RuinFrame_A': .88, 'RuinFrame_B': .68, 'RubbleMound': .42, 'RuinHall': .5}
items = []
for a in args[2:]:
    p = a.split(':')
    name, w = p[0], float(p[1])
    h = float(p[2]) if len(p) > 2 else next((v for k, v in NAT.items() if name.startswith(k)), 1.0)
    items.append((name, w, h))

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


def load(name):
    data = open(os.path.join(src, name + '.bytes'), 'rb').read()
    v, n = struct.unpack_from('<II', data, 4)
    o = 12
    pos = [struct.unpack_from('<3f', data, o + i * 12) for i in range(v)]; o += v * 12
    o += v * 12
    col = [struct.unpack_from('<4B', data, o + i * 4) for i in range(v)]; o += v * 4
    o += v * 4 + v * 8
    idx = struct.unpack_from('<%dI' % n, data, o)
    me = bpy.data.meshes.new(name)
    me.from_pydata([(p[0], p[2], p[1]) for p in pos], [], [(idx[i], idx[i + 1], idx[i + 2]) for i in range(0, n, 3)])
    attr = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for i, c in enumerate(col): attr.data[i].color = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
    me.update()
    ob = bpy.data.objects.new(name, me); scene.collection.objects.link(ob)
    return ob


def box(name, c, s, col):
    bpy.ops.mesh.primitive_cube_add(size=1, location=c)
    ob = bpy.context.active_object; ob.name = name; ob.scale = s
    me = ob.data
    attr = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for d in attr.data: d.color = col + (1,)
    return ob


x = 0.
for name, w, h in items:
    ob = load(name)
    ob.scale = (w, w, w * h)
    ob.location = (x + w / 2, 0, 0)
    ob.rotation_euler = (0, 0, math.radians(200))
    x += w + .12
# the references: a tank and a squad of soldiers in front of the row
box('tank', (x * .5 - .3, -.55, .06), (.27, .13, .1), (.30, .34, .22))
box('turret', (x * .5 - .3, -.55, .14), (.1, .08, .05), (.30, .34, .22))
for k in range(5):
    box('soldier%d' % k, (x * .5 + .05 + k * .05, -.55 + (k % 2) * .04, .035), (.018, .014, .07), (.35, .38, .26))
box('ground', (x * .5, 0, -.01), (x + 2, 3, .02), (.38, .40, .30))

cam_data = bpy.data.cameras.new('cam'); cam_data.lens = 35
cam = bpy.data.objects.new('cam', cam_data); scene.collection.objects.link(cam)
scene.camera = cam
scene.render.engine = 'BLENDER_WORKBENCH'
sh = scene.display.shading
sh.light = 'STUDIO'; sh.color_type = 'VERTEX'; sh.show_cavity = True; sh.show_shadows = True
scene.render.resolution_x = 1800; scene.render.resolution_y = 900
for tag, dist, pitch in (('wide', max(2.6, x * .85), 50), ('close', max(1.4, x * .45), 38)):
    p = math.radians(pitch)
    cam.location = (x * .5, -dist * math.cos(p) - .2, dist * math.sin(p))
    cam.rotation_euler = (math.radians(90 - pitch), 0, 0)
    scene.render.filepath = out + '_' + tag + '.png'
    bpy.ops.render.render(write_still=True)
print('[se] preview', out)
