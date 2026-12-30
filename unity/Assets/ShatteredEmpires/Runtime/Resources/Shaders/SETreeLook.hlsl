// fb/treelook (2026-12-29, user: "I'm just tired of fire and trees looking so poor"): the tree look of SE/Foliage, kept in its
// own include so the foliage passes change in a few lines only. Included by Foliage.shader after the instance buffer.
//   - LOD crossfade: a GPU-culled tree in a band around a LOD distance is in both LOD lists (SECull.compute Append); each
//     copy keeps the pixels of a fixed screen noise on its side of the band progress, so the two dither to one tree and the
//     switch is a short dissolve instead of a pop. The noise is static (no per-frame reseed): the dissolve does not crawl.
//   - impostors (surface 16): past the Lo band a tree is one camera-facing quad showing the tree baked from 64 directions
//     over the upper hemisphere (hemi-octahedral, 8 x 8 frames: albedo + coverage, object-space normal, crown occlusion and
//     a leaf mask; TreeImpostors.cs bakes them at load from the F2 models with the SEImpostorBake pass). The three frames
//     around the view direction are blended, each sampled where the view ray meets that frame's plane, so turning the camera
//     morphs the tree instead of flipping it; the quad is lit per pixel with the baked normals like the crown.
//   - shape: per tree a slow warp of the crown (no two trees of a species share a silhouette), bare trees (instance alpha
//     -1: winter broadleaves, dead trees) drop their leaf cards.
//   - blasts and pushers: trees bend away from a detonation's shock front and spring back; vehicles push the trees they
//     drive through aside (TreeInteraction.cs fills the arrays; see docs/feedback/2026-12-29/progress/treelook.md).
//   - canopy cutout: around the selected units the crowns between them and the camera dissolve (dithered).
#ifndef SE_TREELOOK_INCLUDED
#define SE_TREELOOK_INCLUDED

float4 _SE_TreeFx;            // x blast impulses, y pushers, z canopy cutouts (counts); w 1 = crown warp on
float4 _SE_TreeImpulse[8];    // xyz blast centre (Unity world, base image), w age (s)
float4 _SE_TreeImpulseK[8];   // x strength (lean at the centre), y radius
float4 _SE_TreePush[16];      // x, z pusher (Unity world, base image), y strength (lean in its path), w reach ahead
float4 _SE_TreePushDir[16];   // xy heading (Unity xz, unit), z path half-width (the hull's), w reach behind
float4 _SE_TreeCut[8];        // xyz selected unit (Unity world), w its radius
float4 _SE_TreeCutEye;        // groundfix (canopy cut): xyz the camera the cuts were made for (the shadow pass has the light's), w unused
float4 _SE_TreeCrown;         // groundfix: the broadleaf model's crown, object space: x bottom, y top, z radius (TreeInteraction)
float4 _SE_ImpParams;         // per draw (InstanceBatch.Extra): x impostor set, y bare set, z 1 = blend three frames
float4 _SE_ImpShape[12];      // per set: xyz bounds centre (object space), w radius
TEXTURE2D_ARRAY(_SE_ImpAlbedo); SAMPLER(sampler_SE_ImpAlbedo);
TEXTURE2D_ARRAY(_SE_ImpNormal);

#define SE_IMP_N 8.0

// ---------------------------------------------------------------- crossfade
// The fade of entry id: 0 none, t in (0, 1] the outgoing LOD (keeps noise >= t), -1 - t the incoming one (keeps noise < t)
float SE_InstanceFade(uint id)
{
    if (_SE_VisibleParams.x < .5) return 0;
    uint e = _SE_Visible[(uint)_SE_VisibleParams.y + id];
    float t = ((e >> 24) & 127u) / 127.0;
    return (e & 0x80000000u) != 0 ? -1.0 - t : t;
}
bool SE_FadeIncoming(uint id) { return _SE_VisibleParams.x > .5 && (_SE_Visible[(uint)_SE_VisibleParams.y + id] & 0x80000000u) != 0; }
// interleaved gradient noise (Jimenez 2014), not reseeded per frame
float SE_StaticIGN(float2 pixel) { return frac(52.9829189 * frac(dot(floor(pixel), float2(.06711056, .00583715)))); }
void SE_FadeClip(float fade, float2 pixel)
{
    if (fade == 0) return;
    float nz = SE_StaticIGN(pixel);
    clip(fade > 0 ? nz - fade : (-1.0 - fade) - nz - 1e-4);
}

// ---------------------------------------------------------------- shape
// Per-tree crown warp and bare trees. positionOS is the model vertex; returns it moved (or collapsed for a bare tree's leaves).
float3 SE_TreeShape(SEInstance inst, float3 positionOS, bool leaf, bool tree)
{
    if (!tree) return positionOS;
    if (leaf && inst.color.a < -.5) return float3(0, 0, 0);   // bare: the leaf cards collapse to a point (no triangles)
    if (_SE_TreeFx.w < .5) return positionOS;                  // -perf-off treeshape
    float ph = inst.row0.w * 1.37 + inst.row2.w * 2.11;
    float3 w = float3(sin(positionOS.y * 5.1 + ph), sin(positionOS.x * 4.3 + positionOS.z * 3.7 + ph * 1.7), sin(positionOS.y * 4.4 + ph * 2.3 + 1.3));
    // only the crown moves (nothing at the trunk's axis and its foot), so limbs stay on their trunk
    float k = saturate(length(positionOS.xz) * 3.0) * saturate(positionOS.y * 2.5);
    return positionOS + float3(w.x, w.y * .45, w.z) * .045 * k;
}

// ---------------------------------------------------------------- blasts and pushers
// The lean (world xz per unit of the wind's bend weight) of the tree rooted at rootWS.
float2 SE_TreeFxLean(float3 rootWS, out float drop)
{
    drop = 0;
    float2 lean = 0;
    if (_SE_TreeFx.x + _SE_TreeFx.y < .5) return lean;
    float2 rb = rootWS.xz - float2(_SE_ImageOffset.x, 0);
    int ni = (int)_SE_TreeFx.x;
    [loop] for (int k = 0; k < ni; k++)
    {
        float2 dv = rb - _SE_TreeImpulse[k].xz;
        float r = length(dv), R = _SE_TreeImpulseK[k].y;
        if (r >= R) continue;
        float age = _SE_TreeImpulse[k].w - r / 30.0;   // the shock front runs outward
        if (age <= 0) continue;
        float f = 1.0 - r / R;
        float a = _SE_TreeImpulseK[k].x * f * f * exp(-age * 2.4) * (age < .07 ? age / .07 : cos((age - .07) * 10.0));
        lean += dv / max(r, .01) * a;
    }
    int np = (int)_SE_TreeFx.y;
    [loop] for (int j = 0; j < np; j++)
    {
        // a box along the heading: trees in the hull's path (|side| < half-width) are shoved forward and aside hard; those
        // just beside it only brush the hull (a quarter of the lean, gone a half-width out); nothing ahead of the reach
        float2 dv = rb - _SE_TreePush[j].xz;
        float2 fwd = _SE_TreePushDir[j].xy, sideV = float2(-fwd.y, fwd.x);
        float along = dot(dv, fwd), side = dot(dv, sideV), hw = _SE_TreePushDir[j].z;
        if (along > _SE_TreePush[j].w || along < -_SE_TreePushDir[j].w || abs(side) > hw * 1.6) continue;
        float inPath = 1.0 - smoothstep(hw * .75, hw * 1.05, abs(side));
        float brush = (1.0 - smoothstep(hw, hw * 1.6, abs(side))) * .25;
        float reachK = saturate((_SE_TreePush[j].w - along) / max(_SE_TreePush[j].w * .5, .01));
        float2 away = normalize(sideV * (side >= 0 ? 1.0 : -1.0) * .6 + fwd * inPath);
        lean += away * max(inPath, brush) * reachK * _SE_TreePush[j].y;
    }
    drop = dot(lean, lean);
    return lean;
}

// ---------------------------------------------------------------- canopy cutout
// groundfix (2026-12-29, review of the treelook captures: a whole stand left of a selected tank vanished, its shadows left on
// the ground): per tree, not per pixel. A crown is thinned only when it really stands between a selected unit and the camera:
// the ray from the unit to the eye passes through the core of the crown (within about .55-.9 of its radius, plus the unit's) of the trunk's axis, at a height inside
// the crown (closest approach of the ray and the axis), in front of the unit. Its leaves then dither down to about half
// (the trunk, the limbs and some foliage stay, so the tree still reads and its shadow, thinned the same way in the shadow
// pass, still fits it). rootWS: the tree's root (Unity world); scaleY: its instance height scale; leaf: a leaf card.
float SE_CanopyCutAmount(float3 rootWS, float scaleY)
{
    int n = (int)_SE_TreeFx.z;
    if (n == 0) return 0;
    float3 r = rootWS - float3(_SE_ImageOffset.x, 0, 0);
    float s0 = _SE_TreeCrown.x * scaleY, s1 = max(_SE_TreeCrown.y * scaleY, s0 + .05), cr = max(_SE_TreeCrown.z * scaleY * .85, .06);
    float cut = 0;
    [loop] for (int k = 0; k < n; k++)
    {
        float3 u = _SE_TreeCut[k].xyz;
        float R = _SE_TreeCut[k].w;
        float3 d = normalize(_SE_TreeCutEye.xyz - u);
        float3 w0 = u - r;
        float b = d.y, den = max(1.0 - b * b, 1e-4);
        float h = clamp((w0.y - b * dot(d, w0)) / den, s0, s1);   // the height on the axis nearest the ray, inside the crown
        float t = max(0, dot(r + float3(0, h, 0) - u, d));
        float dist = length(u + d * t - r - float3(0, h, 0));
        if (t < R + cr * .5) continue;                             // beside or behind the unit: it hides nothing
        cut = max(cut, 1.0 - smoothstep(cr * .55 + R * .3, cr * .9 + R, dist));   // the ray through the crown's core, not its rim
    }
    return cut;
}
void SE_CanopyCut(float3 rootWS, float scaleY, bool leaf, float2 pixel)
{
    if (!leaf || _SE_TreeFx.z < .5) return;
    float cut = SE_CanopyCutAmount(rootWS, scaleY);
    if (cut <= 0) return;
    clip((1.0 - cut * .5) - SE_StaticIGN(pixel) - .0005);
}

// ---------------------------------------------------------------- impostors
float2 SE_HemiOctEnc(float3 d) { d /= abs(d.x) + abs(d.y) + abs(d.z); return float2(d.x + d.z, d.x - d.z); }
float3 SE_HemiOctDec(float2 e) { float2 p = float2(e.x + e.y, e.x - e.y) * .5; return normalize(float3(p.x, 1.0 - abs(p.x) - abs(p.y), p.y)); }
float2 SE_OctEnc(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    return n.y >= 0 ? n.xz : (1.0 - abs(n.zx)) * float2(n.x >= 0 ? 1 : -1, n.z >= 0 ? 1 : -1);
}
float3 SE_OctDec(float2 e)
{
    float3 n = float3(e.x, 1.0 - abs(e.x) - abs(e.y), e.y);
    float t = saturate(-n.y);
    n.x += n.x >= 0 ? -t : t;
    n.z += n.z >= 0 ? -t : t;
    return normalize(n);
}
// the frame basis (the same in TreeImpostors.cs): right, up of a frame looking back along -dir
void SE_ImpBasis(float3 dir, out float3 r, out float3 u)
{
    float3 up0 = abs(dir.y) > .999 ? float3(0, 0, 1) : float3(0, 1, 0);
    r = normalize(cross(up0, dir));
    u = cross(dir, r);
}
// where the ray through local (object space, from the bounds centre) along v meets frame cell's plane, in atlas uv
float2 SE_ImpFrameUV(float2 cell, float3 local, float3 v, float R)
{
    float3 dir = SE_HemiOctDec(cell / (SE_IMP_N - 1.0) * 2.0 - 1.0);
    float3 r, u;
    SE_ImpBasis(dir, r, u);
    float3 q = local - v * (dot(local, dir) / max(dot(v, dir), .05));
    return (cell + .5 + float2(dot(q, r), dot(q, u)) / (2.0 * R)) / SE_IMP_N;
}

struct SEImp
{
    float3 positionOS;   // the quad corner (object space)
    float3 viewOS;       // toward the camera (object space)
    float2 uvA;
    float4 uvBC;
    float4 w;            // xyz frame weights, w array slice
    float3 rx, rz;       // object x and z axes in world (the baked normals' frame)
};

SEImp SE_ImpostorSetup(uint id, float2 corner)
{
    SEImp o;
    SEInstance inst = _Instances[SE_InstanceIndex(id)];
    float set = inst.color.a < -.5 ? _SE_ImpParams.y : _SE_ImpParams.x;
    float4 shape = _SE_ImpShape[(uint)set];
    float3 c0 = float3(inst.row0.x, inst.row1.x, inst.row2.x);
    float3 c1 = float3(inst.row0.y, inst.row1.y, inst.row2.y);
    float3 c2 = float3(inst.row0.z, inst.row1.z, inst.row2.z);
    float3 cw = float3(dot(inst.row0.xyz, shape.xyz) + inst.row0.w + _SE_ImageOffset.x,
        dot(inst.row1.xyz, shape.xyz) + inst.row1.w, dot(inst.row2.xyz, shape.xyz) + inst.row2.w);
    float3 toCam = _WorldSpaceCameraPos - cw;
    float3 v = normalize(float3(dot(c0, toCam) / dot(c0, c0), dot(c1, toCam) / dot(c1, c1), dot(c2, toCam) / dot(c2, c2)));
    v.y = max(v.y, .03);
    v = normalize(v);
    float3 bx, by;
    SE_ImpBasis(v, bx, by);
    float3 local = (bx * corner.x + by * corner.y) * shape.w;
    o.positionOS = shape.xyz + local;
    o.viewOS = v;
    // the three frames around v (barycentric on the frame grid)
    float2 g = (SE_HemiOctEnc(v) * .5 + .5) * (SE_IMP_N - 1.0);
    float2 base = min(floor(g), SE_IMP_N - 2.0);
    float2 f = g - base;
    float2 fa, fb, fc;
    float3 w;
    if (f.x + f.y > 1.0) { fa = base + 1.0; fb = base + float2(1, 0); fc = base + float2(0, 1); w = float3(f.x + f.y - 1.0, 1.0 - f.y, 1.0 - f.x); }
    else { fa = base; fb = base + float2(1, 0); fc = base + float2(0, 1); w = float3(1.0 - f.x - f.y, f.x, f.y); }
    if (_SE_ImpParams.z < .5)
    {
        // far: the nearest frame only (one sample per texture)
        fa = w.y > w.x && w.y >= w.z ? fb : w.z > w.x && w.z > w.y ? fc : fa;
        w = float3(1, 0, 0);
    }
    o.uvA = SE_ImpFrameUV(fa, local, v, shape.w);
    o.uvBC = float4(SE_ImpFrameUV(fb, local, v, shape.w), SE_ImpFrameUV(fc, local, v, shape.w));
    o.w = float4(w, set);
    o.rx = normalize(c0);
    o.rz = normalize(c2);
    return o;
}

// The blended frames: premultiplied albedo + coverage, and the normal / occlusion / leaf data (un-premultiplied)
half4 SE_ImpostorSample(float2 uvA, float4 uvBC, float4 w, out half4 data)
{
    half4 c = SAMPLE_TEXTURE2D_ARRAY(_SE_ImpAlbedo, sampler_SE_ImpAlbedo, uvA, w.w) * (half)w.x;
    half4 d = SAMPLE_TEXTURE2D_ARRAY(_SE_ImpNormal, sampler_SE_ImpAlbedo, uvA, w.w) * (half)w.x;
    UNITY_BRANCH if (w.y + w.z > .001)
    {
        c += SAMPLE_TEXTURE2D_ARRAY(_SE_ImpAlbedo, sampler_SE_ImpAlbedo, uvBC.xy, w.w) * (half)w.y;
        c += SAMPLE_TEXTURE2D_ARRAY(_SE_ImpAlbedo, sampler_SE_ImpAlbedo, uvBC.zw, w.w) * (half)w.z;
        d += SAMPLE_TEXTURE2D_ARRAY(_SE_ImpNormal, sampler_SE_ImpAlbedo, uvBC.xy, w.w) * (half)w.y;
        d += SAMPLE_TEXTURE2D_ARRAY(_SE_ImpNormal, sampler_SE_ImpAlbedo, uvBC.zw, w.w) * (half)w.z;
    }
    data = d / max(d.a, .02h);
    return c;
}

// sharpened coverage of the blended alpha (as the leaf cards: a one-pixel ramp at the cutoff for alpha-to-coverage)
half SE_ImpostorCoverage(half a)
{
    half aw = max((half)fwidth(a), .001h);
    return (a - .40h) / aw + .5h;
}

#endif
