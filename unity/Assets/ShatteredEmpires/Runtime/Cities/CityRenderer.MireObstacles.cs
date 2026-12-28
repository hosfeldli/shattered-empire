using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// One solid thing standing on the ground, as the Mire sees it (MireObstacles): an oriented rectangle in map
    /// coordinates (centre, unit half-width axis U, half sizes along U and its perpendicular) and its height above the
    /// ground (world units).
    /// </summary>
    public struct MireObstacle
    {
        public float2 C, U;
        public float Hw, Hd, Height;
    }

    /// <summary>
    /// 2026-12-20 (mirepile; the user: "make the mire pile around trees and buildings and walls"): the drawn city as
    /// obstacles for the Mire's heap. Every composed cell's instances (and the patch overlay) are read back from their
    /// batches, so whatever was drawn counts: buildings and staged base models, walls, fences, sandbags, barricades, ruins,
    /// rubble and street trees. Roofs and anything lifted off the ground, glass, asphalt and decals, wires, lamps, vehicles,
    /// ships, cranes and bridges are left out; a street tree counts as its trunk.
    /// </summary>
    public sealed partial class CityRenderer
    {
        /// <summary>Changes whenever a drawn cell or the patch overlay may have changed (re-collect then).</summary>
        public int ObstacleSignature
        {
            get
            {
                int s = CitySink.Value * 31 + cells.Count;
                if (overlay != null) foreach (var b in overlay.Batches) if (b != null) s = s * 17 + b.Count;
                return s;
            }
        }

        static bool MireSkip(int part)
        {
            if (part >= (int)Part.Count) return false;   // a staged building model: solid
            var p = (Part)part;
            if (p >= Part.BrStoneBay && p <= Part.BrSteelCap) return true;   // bridges: the Mire runs under and over them
            return p is Part.Roof or Part.MetalRoof or Part.Glass or Part.Asphalt or Part.Wire or Part.Car or Part.Truck or Part.Lamp
                or Part.Ship or Part.Crane or Part.Dish or Part.CarWreck or Part.StrategicHatch or Part.Crew or Part.Net;
        }

        /// <summary>
        /// The obstacles within <paramref name="half"/> world units (a square) of map point (cx, cz), base image, into dst
        /// (cleared first), at most <paramref name="max"/>.
        /// </summary>
        public void CollectObstacles(float cx, float cz, float half, List<MireObstacle> dst, int max)
        {
            dst.Clear();
            if (!world.Ready) return;
            var g = world.Grid;
            foreach (var cell in cells.Values) Collect(cell, cx, cz, half, dst, max, g);
            if (overlay != null && overlay.Any) Collect(overlay, cx, cz, half, dst, max, g);
        }

        void Collect(Cell cell, float cx, float cz, float half, List<MireObstacle> dst, int max, HexGrid g)
        {
            if (cell == null || cell.Batches == null) return;
            // the cell's bounds (Unity space) against the window
            if (cell.Bounds.size.x > 0f)
            {
                var b = cell.Bounds;
                if (Mathf.Abs(g.DxWrap(cx, b.center.x)) - b.extents.x > half || Mathf.Abs(-b.center.z - cz) - b.extents.z > half) return;
            }
            for (int bi = 0; bi < cell.Batches.Length; bi++)
            {
                var batch = cell.Batches[bi];
                if (batch == null || batch.Count == 0 || batch.Mesh == null || MireSkip(bi)) continue;
                bool tree = bi == (int)Part.Tree || bi == (int)Part.Shrub, staged = bi >= (int)Part.Count;
                // a staged model's batch holds a placeholder box; the real mesh is passed at draw time
                var mesh = staged ? HiMesh(bi - (int)Part.Count) ?? batch.Mesh : batch.Mesh;
                var mb = mesh.bounds;
                float3 mc = mb.center, me = mb.extents;
                var data = batch.Data;
                for (int i = 0; i < batch.Count; i++)
                {
                    if (dst.Count >= max) return;
                    var d = data[i];
                    float3 c0 = new float3(d.Row0.x, d.Row1.x, d.Row2.x), c1 = new float3(d.Row0.y, d.Row1.y, d.Row2.y), c2 = new float3(d.Row0.z, d.Row1.z, d.Row2.z);
                    float3 p = new float3(d.Row0.w, d.Row1.w, d.Row2.w) + c0 * mc.x + c1 * mc.y + c2 * mc.z;
                    float mx = p.x, mz = -p.z;
                    float dx = g.DxWrap(cx, mx);
                    if (math.abs(dx) > half + .5f || math.abs(mz - cz) > half + .5f) continue;
                    // standing on the ground (not a roof, a sign or a hidden patch instance) and not flat
                    float yr = math.abs(c0.y) * me.x + math.abs(c1.y) * me.y + math.abs(c2.y) * me.z;
                    float gy = Ground(mx, mz);
                    float bottom = p.y - yr - gy, top = p.y + yr - gy;
                    if (bottom > .06f || top < .03f) continue; // grounded, taller than ~0.75 m (pads and kerbs are buried)
                    // a staged model wider than ~6 m that stands upright: its footprint cells, not its bounding box (a
                    // camp's tents and a fort's walls, not the square of open ground round them)
                    if (staged && math.abs(c1.y) >= .7f * math.length(c1) && math.max(me.x * math.length(c0), me.z * math.length(c2)) > .12f
                        && SE.Runtime.Rendering.ModelLibrary.TryFootprint(mesh, out var tops))
                    {
                        Cells(d, c0, c1, c2, mb, tops, p.y - c1.y * mc.y, gy, dst, max);
                        continue;
                    }
                    float2 a0 = new float2(c0.x, -c0.z) * me.x, a2 = new float2(c2.x, -c2.z) * me.z;
                    float l0 = math.length(a0), l2 = math.length(a2);
                    float2 u;
                    if (math.abs(c1.y) < .7f * math.length(c1))
                    {
                        // toppled or tilted: its map-plane bounding box
                        u = new float2(1f, 0f);
                        l0 = math.abs(c0.x) * me.x + math.abs(c1.x) * me.y + math.abs(c2.x) * me.z;
                        l2 = math.abs(c0.z) * me.x + math.abs(c1.z) * me.y + math.abs(c2.z) * me.z;
                    }
                    else u = l0 > 1e-6f ? a0 / l0 : new float2(1f, 0f);
                    if (tree) { l0 = l2 = math.max(.008f, math.min(l0, l2) * .15f); }   // the trunk, not the crown
                    if (math.max(l0, l2) < .012f) continue;   // posts, bollards: under ~30 cm
                    // a wide, low bound (a staged camp or a ring of sandbags as one model) is mostly open ground: as a box it
                    // would dig a square pit round the tents, so it is left to the smaller solid parts drawn with it
                    if (!tree && math.min(l0, l2) > .3f && top < .25f) continue;
                    dst.Add(new MireObstacle { C = new float2(mx, mz), U = u, Hw = l0, Hd = l2, Height = top });
                }
            }
        }

        /// <summary>
        /// A staged model's footprint (ModelLibrary.TryFootprint) as obstacles: each row's runs of cells reaching 0.75 m
        /// above the ground, one oriented rectangle per run. y0 = the world y of the model's local y = 0.
        /// </summary>
        void Cells(in InstanceData d, float3 c0, float3 c1, float3 c2, Bounds mb, float[] tops, float y0, float gy, List<MireObstacle> dst, int max)
        {
            const int G = SE.Runtime.Rendering.ModelLibrary.FootprintGrid;
            float3 o = new float3(d.Row0.w, d.Row1.w, d.Row2.w);
            float cx = mb.size.x / G, cz = mb.size.z / G;
            float2 ax = new float2(c0.x, -c0.z), az = new float2(c2.x, -c2.z);
            float lx = math.length(ax), lz = math.length(az);
            if (lx < 1e-6f || lz < 1e-6f) return;
            float2 u = ax / lx;
            for (int z = 0; z < G; z++)
            {
                int x = 0;
                while (x < G)
                {
                    float min = .03f - (y0 - gy);   // the local y the ground + 0.75 m sits at, in world units over c1.y
                    if (tops[z * G + x] * c1.y < min) { x++; continue; }
                    int x1 = x; float t = tops[z * G + x];
                    while (x1 + 1 < G && tops[z * G + x1 + 1] * c1.y >= min) { x1++; t = math.max(t, tops[z * G + x1]); }
                    if (dst.Count >= max) return;
                    float lxc = mb.min.x + (x + x1 + 1) * .5f * cx, lzc = mb.min.z + (z + .5f) * cz;
                    float3 w = o + c0 * lxc + c2 * lzc;
                    dst.Add(new MireObstacle
                    {
                        C = new float2(w.x, -w.z), U = u,
                        Hw = (x1 - x + 1) * .5f * cx * lx, Hd = .5f * cz * lz,
                        Height = y0 + c1.y * t - gy,
                    });
                    x = x1 + 1;
                }
            }
        }
    }
}
