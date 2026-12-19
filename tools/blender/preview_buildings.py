# Contact sheet of building destruction stages (what Unity loads): one row per building, columns s0..s3 (+ LOD).
#   "<blender.exe>" -b --factory-startup --python tools/blender/preview_buildings.py -- <models-dir> <out.png> <lod:0|1> name...
# Options (feedback 2026-12-18, art lane): --stages 0,2 (columns to draw, default 0,1,2,3), --ref (a tank at WorldScale.Vehicle
# and two soldiers at 1.75 m in front of every row, for the scale read), --pitch 50 (camera elevation, degrees), --yaw 200,
# --res 340 (pixels per column), --step 1.35 (spacing; .6 for small props). A name without a stage model (a prop such as Fw_bags) is drawn as is in the first column.
# Reads SEM1 and SEM2 (the atlas models are drawn with their vertex colour only).
import bpy, sys, os, struct, math

args = sys.argv[sys.argv.index('--') + 1:]
def opt(name, default):
    if name in args:
        i = args.index(name); v = args[i + 1]; del args[i:i + 2]; return v
    return default
stages = [int(s) for s in opt('--stages', '0,1,2,3').split(',')]
pitch_deg = float(opt('--pitch', '50')); yaw_deg = float(opt('--yaw', '200')); res = int(opt('--res', '340'))
ref = '--ref' in args
if ref: args.remove('--ref')
src, out_png, lod, names = args[0], args[1], args[2] == '1', args[3:]
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene

def load(name, scale=1.0):
    p = os.path.join(src, name + '.bytes')
    if not name or not os.path.exists(p): return None
    data = open(p, 'rb').read()
    tag = data[:4]
    v, n = struct.unpack_from('<II', data, 4)
    o = 12 + (36 if tag == b'SEM2' else 0)
    pos = [struct.unpack_from('<3f', data, o + i * 12) for i in range(v)]; o += v * 12
    o += v * 12                                                   # normals
    col = [struct.unpack_from('<4B', data, o + i * 4) for i in range(v)]; o += v * 4
    o += v * 4 + v * 8                                            # surface, uv0
    if tag == b'SEM2': o += v * 8                                 # atlas uv
    idx = struct.unpack_from('<%dI' % n, data, o)
    me = bpy.data.meshes.new(name)
    me.from_pydata([(p[0] * scale, p[2] * scale, p[1] * scale) for p in pos], [], [(idx[i], idx[i + 2], idx[i + 1]) for i in range(0, n, 3)])
    attr = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for i, c in enumerate(col): attr.data[i].color = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
    me.update()
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob

cols = ['_s%d' % s for s in stages] + (['_s0_lo', '_s0_lod2'] if lod else [])
# one column only: the names side by side in one row instead (a wide line-up sheet)
if len(cols) == 1: cells = [(name, cols[0], c, 0) for c, name in enumerate(names)]
else: cells = [(name, suf, c, r) for r, name in enumerate(names) for c, suf in enumerate(cols)]
ncols = max(c for _, _, c, _ in cells) + 1; nrows = max(r for _, _, _, r in cells) + 1
step = float(opt('--step', '1.35'))
yaw = math.radians(yaw_deg)
for (name, suf, c, r) in cells:
    ob = load(name + suf) or (load(name) if suf == cols[0] else None)
    if ob is None: continue
    ob.location = (c * step, -r * step, 0)
    ob.rotation_euler = (0, 0, yaw)
    if ref and (suf == cols[0] and (len(cols) == 1 or c == 0)):   # scale references in front (towards the camera)
        for (mn, sc, dx) in (('Tank', .235, -.16), ('Soldier0', .0718, .10), ('Soldier0', .0718, .14)):
            rob = load(mn, sc)
            if rob: rob.location = (c * step + dx * step / 1.35, -r * step - step * .4, 0)
bpy.ops.mesh.primitive_plane_add(size=1, location=((ncols - 1) * step / 2, -(nrows - 1) * step / 2, -.002))
pl = bpy.context.active_object; pl.scale = (ncols * step + 1, nrows * step + 1, 1)
mat = bpy.data.materials.new('g'); mat.diffuse_color = (.42, .40, .34, 1); pl.data.materials.append(mat)
cam_data = bpy.data.cameras.new('cam'); cam_data.type = 'ORTHO'
cols, names = [None] * ncols, [None] * nrows
w, h = ncols * step, nrows * step
pitch = math.radians(pitch_deg)
vis_w, vis_h = w + .3, h * math.sin(pitch) + step * .67
cam_data.ortho_scale = max(vis_w, vis_h)
cam = bpy.data.objects.new('cam', cam_data); scene.collection.objects.link(cam)
cx, cy = (len(cols) - 1) * step / 2, -(len(names) - 1) * step / 2 - .25
cam.location = (cx, cy - 20 * math.cos(pitch), 20 * math.sin(pitch))
cam.rotation_euler = (math.pi / 2 - pitch, 0, 0)
scene.camera = cam
scene.render.engine = 'BLENDER_WORKBENCH'
sh = scene.display.shading
sh.light = 'STUDIO'; sh.color_type = 'VERTEX'; sh.show_cavity = True; sh.show_shadows = True
scene.display.shadow_shift = .1
scene.render.resolution_x = res * len(cols)
scene.render.resolution_y = int(scene.render.resolution_x * vis_h / vis_w)
scene.render.filepath = out_png
bpy.ops.render.render(write_still=True)
print('[se] preview', out_png)
