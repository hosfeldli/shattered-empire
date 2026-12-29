#ifndef SE_GRASS_INCLUDED
#define SE_GRASS_INCLUDED
// fb/grassgpu (2026-12-29): one grass blade of the GPU blade field (Rendering/GrassField.cs), written each frame by
// GrassField.compute (Generate) and drawn by SE/GrassBlade. 32 bytes. No URP includes: the compute shader includes it too.
//   root      world position of the blade's root (Unity space, the base world image)
//   shape     half2: facing angle (radians), height (world units, after every fade)
//   tip       half2: the tip's offset from the root in x and z (lean, wind, trample)
//   form      half2: width at the root (world units), curl (how far the mid control point follows the lean, 0..1)
//   color     rgba8: sRGB albedo at mid blade; a: bit 0-3 kind (0 grass, 1 flower, 2 reed), bits 4-7 root occlusion (0..15)
//   misc      rgba8: ground normal x and z (snorm as unorm), translucency 0..1, level-of-detail lambda / 8
struct SEBlade
{
    float3 root;
    uint shape;
    uint tip;
    uint form;
    uint color;
    uint misc;
};

uint SE_PackHalf2(float a, float b) { return f32tof16(a) | (f32tof16(b) << 16); }
float2 SE_UnpackHalf2(uint v) { return float2(f16tof32(v & 0xFFFFu), f16tof32(v >> 16)); }
uint SE_PackUnorm4(float4 v)
{
    uint4 b = (uint4)round(saturate(v) * 255.0);
    return b.x | (b.y << 8) | (b.z << 16) | (b.w << 24);
}
float4 SE_UnpackUnorm4(uint v) { return float4(v & 255u, (v >> 8) & 255u, (v >> 16) & 255u, v >> 24) / 255.0; }

// hashes: PCG (Jarzynski and Olano 2020), stable per integer lattice point
uint SE_Pcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}
uint SE_Hash3u(uint a, uint b, uint c) { return SE_Pcg(a ^ SE_Pcg(b ^ SE_Pcg(c))); }
float SE_U01(uint h) { return (float)(h & 0xFFFFFFu) * (1.0 / 16777216.0); }
#endif
