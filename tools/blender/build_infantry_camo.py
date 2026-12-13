# Generates the infantry atlas layer (Textures/UnitAtlas/Infantry.png, A = 0) for se_skin.export(atlas=(..., 'quad')).
# Run in live Blender: node tools/blender/live.mjs exec tools/blender/build_infantry_camo.py (2026-12-12, art).
# 2026-12-13 layout: left half (u 0-.5) woodland camouflage (the shader mirrors it and shifts it by half a layer per man,
# so both vertical halves are used); right half: fabric mottling and stains (v 0-.5) and plain white (v .5-1, the kit,
# skin and hard parts take their colour from the vertex colour alone).
import bpy, numpy as np, sys
sys.path.insert(0, r'D:/Projects/shattered_empires/tools/blender')
import se_atlas, importlib; importlib.reload(se_atlas)
N = 1024
rng = np.random.default_rng(5)
def up(g, n):
    # bilinear upsample of a periodic grid g to n x n
    m = g.shape[0]; x = np.arange(n) * m / n; i0 = np.floor(x).astype(int); f = x - i0; i1 = (i0 + 1) % m
    f = f * f * (3 - 2 * f)
    a = g[i0][:, i0] * (1 - f)[None, :] + g[i0][:, i1] * f[None, :]
    b = g[i1][:, i0] * (1 - f)[None, :] + g[i1][:, i1] * f[None, :]
    return a * (1 - f)[:, None] + b * f[:, None]
def fbm(cells, oct=4):
    t = np.zeros((N, N)); amp = 1; tot = 0
    for o in range(oct):
        t += up(rng.random((cells * 2 ** o, cells * 2 ** o)), N) * amp; tot += amp; amp *= .5
    return t / tot
# camouflage: four-colour woodland, blobs about .17 model units across at the export scale (.42 layer per unit)
n1, n2, n3 = fbm(14), fbm(17), fbm(22)
base = np.array([.50, .49, .37]); brown = np.array([.40, .32, .23]); green = np.array([.29, .34, .22]); black = np.array([.15, .15, .13])
c = np.broadcast_to(base, (N, N, 3)).copy()
c[n1 > .53] = brown; c[n2 > .55] = green; c[n3 > .62] = black
grain = (fbm(90, 2) - .5) * .07
fade = (fbm(6, 2) - .5) * .12   # sun-faded and dirtied areas
c = c * (1 + grain[..., None] + fade[..., None])
c = np.clip(c / .93, 0, 1)
# fabric: mean ~.95, soft mottling, a few darker stains, a faint weave
mot = fbm(24, 3); st = fbm(9, 3)
fab = .97 - (mot - .5) * .1 - np.clip(st - .6, 0, 1) * .5
yy, xx = np.mgrid[0:N, 0:N]
fab = fab - .02 * ((xx + yy) % 3 == 0)
fab = np.clip(fab, .6, 1)
out = np.ones((N, N, 3))
h = N // 2
out[:, :h] = c[:, :h]                          # rows = v, columns = u
out[:h, h:] = fab[:h, h:, None]
alpha = np.zeros((N, N, 1))
# scuffed paint for the team-coloured headgear (u .5-.75, v .66-1, A = 1): chips and rubbed edges, mean ~.92
scuff = .95 - (fbm(40, 3) - .5) * .12 - np.clip(fbm(28, 2) - .62, 0, 1) * 1.2
out[int(.66 * N):, h:int(.75 * N)] = np.clip(scuff, .55, 1)[int(.66 * N):, h:int(.75 * N), None]
alpha[int(.66 * N):, h:int(.75 * N)] = 1
# team-mask patches for the operational simple figure (se_skin.export 'simple'): A = 1 (headgear), A = .3 (uniform)
alpha[int(.6 * N):int(.64 * N), int(.9 * N):int(.94 * N)] = 1
alpha[int(.6 * N):int(.64 * N), int(.8 * N):int(.84 * N)] = .3
rgba = np.concatenate([out, alpha], axis=2).astype(np.float32)
img = bpy.data.images.get('inf_camo') or bpy.data.images.new('inf_camo', N, N, alpha=True)
img.colorspace_settings.name = 'Non-Color'
img.pixels.foreach_set(rgba.reshape(-1))
d = r'D:/Projects/shattered_empires/unity/Assets/ShatteredEmpires/Runtime/Resources/Textures/UnitAtlas'
img.filepath_raw = d + '/Infantry.png'; img.file_format = 'PNG'; img.save()
se_atlas.write_meta(d + '/Infantry.png'); se_atlas.register_layer(d, 'Infantry')
print('ok')
