# Review renders of exported SEM1 models at true relative scale, assembled the way UnitRenderer draws them
# (VISUAL_DIRECTION.md §11): one row of items per view, three views -> <out>_persp.png (game pitch 48 deg),
# <out>_top.png (straight down), <out>_side.png (left side).
#   blender -b --factory-startup --python tools/blender/preview_views.py -- <models-dir> <out-prefix> <item> [<item> ...]
# An item is one or more parts joined by '+'. A part: Name[@x,y,z][*sx,sy,sz][^pitch_rad]  (Blender axes: x right,
# y forward, z up; actual drawn units), e.g. the IFV as drawn:
#   "Ifv*.64,1.12,1+IfvTurret@0,.02,0*.86,1,1"
# Options: --cols N (items per row, default 6), --res W (default 2400).
import bpy, sys, os, struct, math
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index('--') + 1:]
cols, res = 6, 2400
if '--cols' in args: i = args.index('--cols'); cols = int(args[i + 1]); del args[i:i + 2]
if '--res' in args: i = args.index('--res'); res = int(args[i + 1]); del args[i:i + 2]
atlas = None   # --atlas <png>: render with EEVEE, foliage faces (surface 12) alpha-clipped by the atlas at .35
if '--atlas' in args: i = args.index('--atlas'); atlas = args[i + 1]; del args[i:i + 2]
src, prefix, items = args[0], args[1], args[2:]

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
meshes = {}

def _materials():
    plain = bpy.data.materials.new('plain'); plain.use_nodes = True
    nt = plain.node_tree; bsdf = nt.nodes['Principled BSDF']
    vc = nt.nodes.new('ShaderNodeVertexColor'); vc.layer_name = 'Col'
    nt.links.new(vc.outputs['Color'], bsdf.inputs['Base Color'])
    leaf = bpy.data.materials.new('leaf'); leaf.use_nodes = True
    nt = leaf.node_tree; bsdf = nt.nodes['Principled BSDF']
    vc = nt.nodes.new('ShaderNodeVertexColor'); vc.layer_name = 'Col'
    tex = nt.nodes.new('ShaderNodeTexImage'); tex.image = bpy.data.images.load(atlas)
    mul = nt.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'; mul.inputs['Factor'].default_value = 1
    nt.links.new(vc.outputs['Color'], mul.inputs[6]); nt.links.new(tex.outputs['Color'], mul.inputs[7])
    nt.links.new(mul.outputs[2], bsdf.inputs['Base Color'])
    gt = nt.nodes.new('ShaderNodeMath'); gt.operation = 'GREATER_THAN'; gt.inputs[1].default_value = .35
    nt.links.new(tex.outputs['Alpha'], gt.inputs[0]); nt.links.new(gt.outputs[0], bsdf.inputs['Alpha'])
    return plain, leaf
MATS = _materials() if atlas else None

def mesh(name):
    if name in meshes: return meshes[name]
    data = open(os.path.join(src, name + '.bytes'), 'rb').read()
    v, n = struct.unpack_from('<II', data, 4)
    sem2 = data[:4] == b'SEM2'                        # SEM2 (se_atlas.py): a 48-byte header and a float2 atlas UV per vertex
    o = 48 if sem2 else 12
    pos = [struct.unpack_from('<3f', data, o + i * 12) for i in range(v)]; o += v * 12
    o += v * 12
    col = [struct.unpack_from('<4B', data, o + i * 4) for i in range(v)]; o += v * 4
    surf = [struct.unpack_from('<f', data, o + i * 4)[0] for i in range(v)]; o += v * 4
    uvs = [struct.unpack_from('<2f', data, o + i * 8) for i in range(v)]; o += v * 8
    if sem2: o += v * 8
    idx = struct.unpack_from('<%dI' % n, data, o)
    me = bpy.data.meshes.new(name)
    me.from_pydata([(p[0], p[2], p[1]) for p in pos], [], [(idx[i], idx[i + 1], idx[i + 2]) for i in range(0, n, 3)])
    attr = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for i, c in enumerate(col): attr.data[i].color = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
    if MATS:
        me.materials.append(MATS[0]); me.materials.append(MATS[1])
        uv = me.uv_layers.new(name='UV')
        for poly in me.polygons:
            poly.material_index = 1 if round(surf[me.loops[poly.loop_start].vertex_index]) == 12 else 0
            for li in poly.loop_indices:
                uv.data[li].uv = uvs[me.loops[li].vertex_index]
    me.update()
    meshes[name] = me
    return me

def parse_part(p):
    name = p
    at, sc, pitch = (0, 0, 0), (1, 1, 1), 0.
    import re
    m = re.match(r'^([A-Za-z0-9_]+)(.*)$', p)
    name, rest = m.group(1), m.group(2)
    for tag, val in re.findall(r'([@*^])([-0-9.,e]+)', rest):
        if tag == '@': at = tuple(float(x) for x in val.split(','))
        elif tag == '*': sc = tuple(float(x) for x in val.split(','))
        else: pitch = float(val)
    return name, at, sc, pitch

def place(item, origin, yaw, label):
    objs = []
    for p in item.split('+'):
        name, at, sc, pitch = parse_part(p)
        ob = bpy.data.objects.new(label + name, mesh(name))
        scene.collection.objects.link(ob)
        local = Matrix.Translation(at) @ Matrix.Rotation(pitch, 4, 'X') @ Matrix.Diagonal((sc[0], sc[1], sc[2], 1))
        ob.matrix_world = Matrix.Translation(origin) @ Matrix.Rotation(yaw, 4, 'Z') @ local
        objs.append(ob)
    return objs

# ground plane per view so the contact shadows read
def render(view):
    for ob in list(scene.objects): bpy.data.objects.remove(ob)
    gap = 1.5
    rows = (len(items) + cols - 1) // cols
    for i, item in enumerate(items):
        x = (i % cols) * gap; y = -(i // cols) * gap
        yaw = {'persp': math.radians(-145), 'top': 0, 'side': math.radians(-90)}[view]
        place(item, (x, y, 0), yaw, view)
    cam_data = bpy.data.cameras.new('cam'); cam_data.type = 'ORTHO'
    cam = bpy.data.objects.new('cam', cam_data); scene.collection.objects.link(cam)
    cx, cy = (cols - 1) * gap / 2, -(rows - 1) * gap / 2
    w, h = cols * gap, rows * gap
    if view == 'top':
        cam.location = (cx, cy, 20); cam.rotation_euler = (0, 0, 0); aspect = h / w
    elif view == 'persp':
        pitch = math.radians(48)
        cam.location = (cx, cy - 20 * math.cos(pitch), .3 + 20 * math.sin(pitch)); cam.rotation_euler = (math.pi / 2 - pitch, 0, 0)
        aspect = h * math.sin(pitch) / w + .12
    else:
        cam.location = (cx, cy - 20 * math.cos(math.radians(8)), .3 + 20 * math.sin(math.radians(8))); cam.rotation_euler = (math.radians(82), 0, 0)
        aspect = h * .9 / w + .2
    cam_data.ortho_scale = w
    scene.camera = cam
    scene.render.engine = 'BLENDER_WORKBENCH'
    sh = scene.display.shading
    sh.light = 'STUDIO'; sh.color_type = 'VERTEX'; sh.show_cavity = True; sh.show_shadows = True
    sh.background_type = 'VIEWPORT'; sh.background_color = (.42, .44, .40)
    if MATS:   # textured foliage needs a real renderer: EEVEE with a sun and a grey world
        scene.render.engine = 'BLENDER_EEVEE'
        if not scene.world: scene.world = bpy.data.worlds.new('w')
        scene.world.use_nodes = True
        scene.world.node_tree.nodes['Background'].inputs['Color'].default_value = (.42, .44, .40, 1)
        scene.world.node_tree.nodes['Background'].inputs['Strength'].default_value = .9
        sun = bpy.data.lights.new('sun', 'SUN'); sun.energy = 3.5
        so = bpy.data.objects.new('sun', sun); scene.collection.objects.link(so)
        so.rotation_euler = (math.radians(40), math.radians(15), math.radians(-30))
    scene.render.resolution_x = res; scene.render.resolution_y = max(200, int(res * aspect))
    scene.render.filepath = '%s_%s.png' % (prefix, view)
    bpy.ops.render.render(write_still=True)
    print('[se] preview', scene.render.filepath)

for v in ('persp', 'top', 'side'): render(v)
