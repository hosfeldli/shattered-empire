# Shattered Empires — motion vectors for the fire flipbook (fb/firelook, 2026-12-29).
#
#   headless: "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_flame_flow.py -- <FlameAtlas.png> <FlameFlow.png>
#
# Billboard.shader used to blend two neighbouring flipbook frames with a plain crossfade (lerp(s0, s1, fb)), which shows as a
# ghosted double tongue whenever the fire moves between frames. With motion vectors the shader instead slides frame k forward
# and frame k + 1 back along the flow by the blend fraction, so the tongue moves rather than fades (the technique of TFlow
# and Unreal's flipbook motion blend). The Mantaflow cache is not kept with the repo, so the flow is optical flow between
# the committed atlas's own frames: pyramidal Lucas-Kanade on heat + coverage (numpy only, Blender's bundled Python), the
# vectors spread from inside each tongue's silhouette to the empty air round it (where new flame appears) and smoothed.
#
# Output: an 8 x 8 atlas of 64 x 128 frames (512 x 1024), the same frame layout as FlameAtlas (frame k at column k % 8, row
# k / 8 from the bottom). r, g: the flow from frame k to frame k + 1 (frame 63 -> frame 0, the loop) in frame uv units,
# encoded 0.5 + d / (2 * RANGE); b: how much the vector is trusted (1 inside a tongue, falling off outside); a = 1.
# Generated data: no third-party content (CC0 as the project's other generated media).
import bpy, sys, os
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
SRC = argv[0] if argv else 'FlameAtlas.png'
OUT = argv[1] if len(argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(SRC)), 'FlameFlow.png')
COLS, FRAMES = 8, 64
RANGE = 0.16          # the largest vector stored, in frame uv (Billboard.shader SE_FLOW_RANGE must match)
OW, OH = 64, 128      # output frame size

img = bpy.data.images.load(os.path.abspath(SRC))
img.colorspace_settings.name = 'Non-Color'
W, H = img.size
px = np.array(img.pixels[:], dtype=np.float32).reshape(H, W, 4)   # bottom-up rows
FW, FH = W // COLS, H // (FRAMES // COLS)
print('[se] atlas', W, H, 'frame', FW, FH)

def frame(k):
    r, c = k // COLS, k % COLS
    f = px[r * FH:(r + 1) * FH, c * FW:(c + 1) * FW]
    return f[..., 0] * .5 + f[..., 3] * .7 + f[..., 1] * .15, f[..., 3]

def box(a, r):
    # a (2r+1)^2 box mean with edge clamping, by cumulative sums
    p = np.pad(a, r, mode='edge')
    c = np.cumsum(np.cumsum(p, 0), 1)
    c = np.pad(c, ((1, 0), (1, 0)))
    n = 2 * r + 1
    s = c[n:, n:] - c[:-n, n:] - c[n:, :-n] + c[:-n, :-n]
    return s / (n * n)

def blur(a, r, passes=2):
    for _ in range(passes): a = box(a, r)
    return a

def sample(a, x, y):
    # bilinear lookup of a at float pixel coordinates (clamped)
    h, w = a.shape
    x = np.clip(x, 0, w - 1.001); y = np.clip(y, 0, h - 1.001)
    x0 = np.floor(x).astype(int); y0 = np.floor(y).astype(int)
    fx = x - x0; fy = y - y0
    return (a[y0, x0] * (1 - fx) * (1 - fy) + a[y0, x0 + 1] * fx * (1 - fy) + a[y0 + 1, x0] * (1 - fx) * fy + a[y0 + 1, x0 + 1] * fx * fy)

def down(a):
    h, w = a.shape
    return a[:h // 2 * 2, :w // 2 * 2].reshape(h // 2, 2, w // 2, 2).mean(axis=(1, 3))

def up(a, h, w):
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    return sample(a, (xx + .5) / 2 - .5, (yy + .5) / 2 - .5)

def lk(i0, i1, levels=4, iters=5, win=4):
    # forward flow d(x) in pixels with i1(x + d) ~ i0(x), coarse to fine
    p0, p1 = [i0], [i1]
    for _ in range(levels - 1): p0.append(down(p0[-1])); p1.append(down(p1[-1]))
    h, w = p0[-1].shape
    u = np.zeros((h, w), np.float32); v = np.zeros((h, w), np.float32)
    for lv in range(levels - 1, -1, -1):
        a, b = p0[lv], p1[lv]
        h, w = a.shape
        if u.shape != a.shape: u = up(u, h, w) * 2; v = up(v, h, w) * 2
        yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
        for _ in range(iters):
            bw = sample(b, xx + u, yy + v)
            gx = (np.gradient(a, axis=1) + np.gradient(bw, axis=1)) * .5
            gy = (np.gradient(a, axis=0) + np.gradient(bw, axis=0)) * .5
            it = bw - a
            sxx = blur(gx * gx, win, 1) + 1e-4; syy = blur(gy * gy, win, 1) + 1e-4; sxy = blur(gx * gy, win, 1)
            sxt = blur(gx * it, win, 1); syt = blur(gy * it, win, 1)
            det = sxx * syy - sxy * sxy
            du = (-syy * sxt + sxy * syt) / det
            dv = (sxy * sxt - sxx * syt) / det
            # damp the steps where the structure tensor is weak (flat air, a single edge)
            conf = np.clip(det / (det + 2e-5), 0, 1)
            u += np.clip(du * conf, -2, 2); v += np.clip(dv * conf, -2, 2)
            u = blur(u, 1, 1); v = blur(v, 1, 1)
    return u, v

out = np.zeros((OH * (FRAMES // COLS), OW * COLS, 4), np.float32)
mags = []
for k in range(FRAMES):
    i0, c0 = frame(k)
    i1, c1 = frame((k + 1) % FRAMES)
    u, v = lk(i0, i1)
    # trusted inside the tongue (either frame's coverage); spread outward into the air round it by a normalised blur, so a lick
    # appearing just outside the silhouette is carried the same way as the flame beside it
    wgt = np.clip(np.maximum(c0, c1) * 2.5, 0, 1) ** 1.5
    big = 12
    su = blur(u * wgt, big) / np.maximum(blur(wgt, big), 1e-3)
    sv = blur(v * wgt, big) / np.maximum(blur(wgt, big), 1e-3)
    u = u * wgt + su * (1 - wgt); v = v * wgt + sv * (1 - wgt)
    u = blur(u, 2); v = blur(v, 2)
    conf = np.clip(blur(wgt, 4) * 1.6, 0, 1)
    # to frame uv (fraction of the frame's width and height); downsample to the output frame
    du = u / FW; dv = v / FH
    du = du.reshape(OH, FH // OH, OW, FW // OW).mean(axis=(1, 3)); dv = dv.reshape(OH, FH // OH, OW, FW // OW).mean(axis=(1, 3))
    cf = conf.reshape(OH, FH // OH, OW, FW // OW).mean(axis=(1, 3))
    mags.append(float(np.percentile(np.sqrt(du * du + dv * dv), 99)))
    r, c = k // COLS, k % COLS
    o = out[r * OH:(r + 1) * OH, c * OW:(c + 1) * OW]
    o[..., 0] = np.clip(.5 + du / (2 * RANGE), 0, 1)
    o[..., 1] = np.clip(.5 + dv / (2 * RANGE), 0, 1)
    o[..., 2] = cf
    o[..., 3] = 1
print('[se] flow 99th percentile per frame (frame uv): min %.4f median %.4f max %.4f (range %.3f)' % (min(mags), float(np.median(mags)), max(mags), RANGE))

res = bpy.data.images.new('FlameFlow', OW * COLS, OH * (FRAMES // COLS), alpha=True, float_buffer=False)
res.colorspace_settings.name = 'Non-Color'
res.pixels.foreach_set(out.ravel())
res.filepath_raw = os.path.abspath(OUT)
res.file_format = 'PNG'
res.save()
print('[se] wrote', OUT)
