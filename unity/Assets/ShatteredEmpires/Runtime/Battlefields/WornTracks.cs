using System;
using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Battlefields
{
    /// <summary>
    /// fb/forestdrive (2026-12-29, user: "large vehicles should push trees and slow as they drive through forests to make dirt
    /// roads as traffic goes"): the tracks traffic wears into the ground, from the server's worn hex edges (battlefield 'tk',
    /// server forestDrive.js: per hex six 2-bit edge levels, 1 a trail or a lane felled through a wood, 2 a track, 3 a dirt
    /// road). Each worn edge is a ribbon of ground decals from hex centre to hex centre (three segments, each lifted to the
    /// highest ground under it), plus a patch where two or more meet: a faint pair of ruts over flattened grass at level 1,
    /// deep ruts with a trodden crown at 2, a full-width dirt road with its own ruts at 3. Rebuilt only when the rows change
    /// (the 1 Hz battlefield block's keyed delta); two instanced batches, one draw each. Off: <c>-perf-off worntracks</c>.
    /// </summary>
    public sealed partial class WornTracks : IDisposable
    {
        const int Queue = (int)RenderQueue.Geometry - 4;   // with the battlefield marks: after the draped overlays, before units
        readonly WorldModel world;
        InstanceBatch trail, road;
        Material trailMat, roadMat, patchMat;
        InstanceBatch patch;
        Texture2D trailTex, roadTex, patchTex;
        Mesh quad;
        bool ready, failed;
        ulong lastHash = ulong.MaxValue;
        int lastEpoch = -1;
        readonly Dictionary<int, int> masks = new Dictionary<int, int>();
        /// <summary>Diagnostics: decals drawn (all three batches).</summary>
        public int Decals => (trail?.Count ?? 0) + (road?.Count ?? 0) + (patch?.Count ?? 0) + Lines;   // fb/groundfix: + ribbons

        public WornTracks(WorldModel w) { world = w; }

        bool Ensure()
        {
            if (ready) return true;
            if (failed) return false;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) { failed = true; return false; }
            quad = new Mesh { name = "SE worn track quad" };
            quad.SetVertices(new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) });
            quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
            quad.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            quad.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            trailTex = Strip(false); roadTex = Strip(true); patchTex = Patch();
            trailMat = Mat(shader, "SE worn trail", trailTex); roadMat = Mat(shader, "SE worn dirt road", roadTex); patchMat = Mat(shader, "SE worn junction", patchTex);
            var big = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            trail = new InstanceBatch(quad, trailMat, 256) { Bounds = big, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            road = new InstanceBatch(quad, roadMat, 256) { Bounds = big, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            patch = new InstanceBatch(quad, patchMat, 128) { Bounds = big, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            ready = true;
            return true;
        }

        static Material Mat(Shader s, string name, Texture2D tex)
        {
            var m = new Material(s) { name = name, enableInstancing = true, renderQueue = Queue };
            m.SetTexture("_MainTex", tex);
            m.SetFloat("_ViewBias", .03f);
            m.SetFloat("_ViewBiasOrtho", .0012f);
            return m;
        }

        static float H(int x, int y, int s) { uint h = (uint)(x * 73856093 ^ y * 19349663 ^ s * 83492791); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h & 0xffff) / 65535f; }

        /// <summary>A ribbon along v: two ruts (u .3 and .7) and the crown between them; road = the full width trodden to dirt.</summary>
        static Texture2D Strip(bool roadWidth)
        {
            const int W = 64, Hh = 128;
            var t = new Texture2D(W, Hh, TextureFormat.RGBA32, true) { name = roadWidth ? "SE dirt road" : "SE trail", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[W * Hh];
            for (int y = 0; y < Hh; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = (x + .5f) / W, v = (y + .5f) / Hh;
                    float wob = (math.sin(v * 9.4f + (roadWidth ? 1.3f : 0f)) * .5f + math.sin(v * 23.1f) * .25f) * .02f;   // the ruts wander a little
                    float rut = math.max(1f - math.saturate(math.abs(u - .3f - wob) / .085f), 1f - math.saturate(math.abs(u - .7f - wob) / .085f));
                    rut = math.smoothstep(0f, .8f, rut);
                    float grit = H(x, y, roadWidth ? 7 : 3), grit2 = H(x / 3, y / 3, 11);
                    float ends = math.smoothstep(0f, .14f, v) * math.smoothstep(0f, .14f, 1f - v);
                    float shade, a;
                    if (roadWidth)
                    {
                        float body = math.smoothstep(.02f, .16f, u) * math.smoothstep(.02f, .16f, 1f - u);
                        shade = .92f - .2f * rut + .08f * (grit2 - .5f) + .06f * (grit - .5f);   // the ruts a darker, packed brown
                        a = body * (.82f + .18f * rut) * (.9f + .1f * grit2);
                    }
                    else
                    {
                        float crown = math.smoothstep(.0f, .5f, 1f - math.abs(u - .5f) / .5f);   // trodden grass between and beside the ruts
                        shade = .95f - .25f * rut + .08f * (grit - .5f);
                        a = math.max(rut * (.85f + .15f * grit), crown * .22f * grit2);
                    }
                    a *= ends;
                    byte g = (byte)(255 * math.saturate(shade));
                    px[y * W + x] = new Color32(g, g, g, (byte)(255 * math.saturate(a)));
                }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        /// <summary>A soft, gritty patch of trodden dirt where tracks meet.</summary>
        static Texture2D Patch()
        {
            const int N = 64;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "SE track junction", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x + .5f) / N * 2 - 1, dy = (y + .5f) / N * 2 - 1, r = math.sqrt(dx * dx + dy * dy);
                    float edge = 1f - math.smoothstep(.55f + .15f * H(x / 4, y / 4, 5), 1f, r);
                    byte g = (byte)(255 * (.9f + .08f * (H(x, y, 9) - .5f)));
                    px[y * N + x] = new Color32(g, g, g, (byte)(255 * edge * (.85f + .15f * H(x / 2, y / 2, 2))));
                }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        /// <summary>Rebuild the decals when the worn-track rows change.</summary>
        public void Update(BattlefieldState bf)
        {
            if (PerfFlags.OffWornTracks || !world.Ready) { if (ready) { trail.Clear(); road.Clear(); patch.Clear(); } ribbon?.Clear(); return; }
            var rows = bf?.Tracks ?? Array.Empty<TileValue>();
            ulong h = 1469598103934665603UL ^ (ulong)world.Epoch;
            unchecked { foreach (var r in rows) { h ^= (uint)r.Tile * 2654435761u ^ (uint)r.Value; h *= 1099511628211UL; } }
            if (h == lastHash && lastEpoch == world.Epoch) return;
            lastHash = h; lastEpoch = world.Epoch;
            if (!Ensure()) return;
            trail.Clear(); road.Clear(); patch.Clear();
            masks.Clear();
            var grid = world.Grid;
            foreach (var r in rows) if (r.Tile >= 0 && r.Tile < grid.N) masks[r.Tile] = (int)r.Value;
            if (!PerfFlags.OffTrackLine) { BuildLines(); return; }   // fb/groundfix: continuous ribbons (WornTracks.Lines.cs)
            foreach (var kv in masks)
            {
                int t = kv.Key, mask = kv.Value, edges = 0, best = 0, d1 = -1, d2 = -1;
                var c = new float2(grid.CenterX(t), grid.CenterZ(t));
                for (int d = 0; d < 6; d++)
                {
                    int l = (mask >> (d * 2)) & 3;
                    if (l == 0) continue;
                    edges++; best = math.max(best, l);
                    if (d1 < 0) d1 = d; else d2 = d;
                }
                // each hex draws its own half of every worn edge (to the edge midpoint). A hex a track just passes through (two
                // edges, not side by side) draws one chord between the two midpoints: oblique traffic reads as a straight track,
                // not a zigzag through the hex centres (ChunkMeshJob.OnLane cuts the trees along the same line)
                if (edges == 2 && Chord(d1, d2))
                {
                    int l = math.min((mask >> (d1 * 2)) & 3, (mask >> (d2 * 2)) & 3);
                    Edge(Mid(t, c, d1), Mid(t, c, d2), math.max(l, 1), 2);
                    continue;
                }
                for (int d = 0; d < 6; d++)
                {
                    int l = (mask >> (d * 2)) & 3;
                    if (l != 0) Edge(c, Mid(t, c, d), l, 2);
                }
                if (edges >= 3 || best >= 2) Junction(c.x, c.y, best);
            }
        }

        /// <summary>Two worn edges of a hex make a through track (a chord) unless they are side by side (a sharp corner).</summary>
        public static bool Chord(int d1, int d2) { int k = math.abs(d1 - d2); return k != 1 && k != 5; }

        float2 Mid(int t, float2 c, int d)
        {
            var grid = world.Grid;
            int n = grid.Neighbor(t, d);
            if (n < 0) return c;
            return c + new float2(grid.DxWrap(c.x, grid.CenterX(n)), grid.CenterZ(n) - c.y) * .5f;
        }

        static float Width(int l) => l >= 3 ? .74f : l == 2 ? .5f : .36f;

        void Edge(float2 a, float2 b, int l, int Segs)
        {
            var step = (b - a) / Segs;
            float len = math.length(step);
            if (len < 1e-4f) return;
            float2 dir = step / len;
            float yaw = math.atan2(dir.x, dir.y), w = Width(l);
            // trail: faint ruts over flattened grass; track: deep, darker; dirt road: full width, warm packed earth
            float4 col = l >= 3 ? new float4(.62f, .52f, .38f, .95f) : l == 2 ? new float4(.50f, .41f, .30f, .85f) : new float4(.42f, .36f, .27f, .55f);
            var batch = l >= 3 ? road : trail;
            for (int s = 0; s < Segs; s++)
            {
                var mid = a + step * (s + .5f);
                var half = dir * (len * .5f);
                float y = math.max(Ground(mid), math.max(Ground(mid + half), Ground(mid - half)));
                batch.Add(InstanceData.TRS(MapSpace.W(new float3(mid.x, y + .004f, mid.y)), MapSpace.Yaw(yaw), new float3(w, 1, len * 1.22f), col));
            }
        }

        void Junction(float x, float z, int l)
        {
            float r = Width(l) * 1.15f;
            var c = new float2(x, z);
            float y = math.max(Ground(c), math.max(Ground(c + new float2(r * .4f, 0)), Ground(c - new float2(0, r * .4f))));
            float4 col = l >= 3 ? new float4(.62f, .52f, .38f, .9f) : new float4(.50f, .41f, .30f, l == 2 ? .6f : .35f);
            patch.Add(InstanceData.TRS(MapSpace.W(new float3(x, y + .003f, z)), MapSpace.Yaw(x * 1.7f + z * 2.3f), new float3(r, 1, r), col));
        }

        float Ground(float2 p) => world.View.GroundHeight(p.x, p.y);

        public void Draw(WrapImages images)
        {
            if (!ready || PerfFlags.OffWornTracks) return;
            if (patch.Count > 0) patch.DrawImages(images);
            if (ribbon != null && ribbon.Count > 0) ribbon.DrawImages(images);   // fb/groundfix
            if (trail.Count > 0) trail.DrawImages(images);
            if (road.Count > 0) road.DrawImages(images);
        }

        public void Dispose()
        {
            trail?.Dispose(); road?.Dispose(); patch?.Dispose();
            DisposeLines();   // fb/groundfix
            foreach (var o in new UnityEngine.Object[] { trailMat, roadMat, patchMat, trailTex, roadTex, patchTex, quad }) if (o != null) UnityEngine.Object.Destroy(o);
        }
    }
}
