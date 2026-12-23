using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Body cam drive guard (bodycam3, 2026-12-23, coordinator: "the buggy/WASD drive also shouldn't drive through
    /// buildings on the client side"). Ruin shells, decor houses and the historical modules round a base are composed here
    /// on the client only, so the server's navigation does not know them and a unit driven from its own view went straight
    /// through their walls with the lens inside. <see cref="ClearAhead"/> walks the drive line through the composed cells
    /// near it and returns how far the unit can go before a solid instance (each tested as its own oriented box: the
    /// mesh's bounds through the instance's transform, so a diagonal wall is not inflated to its axis-aligned box). Only
    /// what stands across the unit's body height counts: roofs and eaves above it and ground decals below it do not.
    /// Hidden instances (patched buildings, sunk out of sight) fail the height test by themselves.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>Distance (world units, at most <paramref name="reach"/>) the unit at <paramref name="from"/> (its ground
        /// point) can move along the flat direction <paramref name="dir"/> with a body of <paramref name="radius"/> and
        /// <paramref name="height"/> before it touches a composed city instance.</summary>
        public float ClearAhead(Vector3 from, Vector3 dir, float reach, float radius, float height)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-8f || reach <= 0f) return reach;
            dir.Normalize();
            float period = world.Grid.Period;
            bool wrap = world.Grid.Wrap;
            float best = reach;
            int parts = (int)Part.Count;
            foreach (var cell in cells.Values)
            {
                if (cell == null || !cell.Any || cell.Batches == null) continue;
                var b = cell.Bounds;
                // the probe in this cell's image of a wrapped world
                float cx = b.center.x - HexMath.DxWrap(from.x, b.center.x, period, wrap);
                var p0 = new float3(cx, from.y, from.z);
                var ex = b.extents;
                float reachPad = reach + radius + .5f;
                if (math.abs(b.center.x - cx) > ex.x + reachPad || math.abs(b.center.z - from.z) > ex.z + reachPad) continue;
                for (int i = 0; i < cell.Batches.Length; i++)
                {
                    var batch = cell.Batches[i];
                    if (batch == null || batch.Count == 0) continue;
                    var mesh = i >= parts ? HiMesh(i - parts) : batch.Mesh;
                    if (mesh == null) continue;
                    best = math.min(best, BatchClear(batch, mesh.bounds, p0, new float3(dir.x, 0f, dir.z), best, radius, height));
                    if (best <= 0f) return 0f;
                }
            }
            return best;
        }

        static float BatchClear(InstanceBatch batch, Bounds mb, float3 p0, float3 dir, float reach, float radius, float height)
        {
            var data = batch.Data;
            float3 mc = mb.center, me = mb.extents;
            float best = reach;
            float near = reach + radius + 2f;
            for (int k = 0; k < batch.Count; k++)
            {
                var d = data[k];
                var t = new float3(d.Row0.w, d.Row1.w, d.Row2.w);
                float3 off = t - p0;
                if (math.abs(off.x) > near || math.abs(off.z) > near) continue;   // cheap reject before the box test
                // the instance's columns (scaled axes) and their squared lengths
                var c0 = new float3(d.Row0.x, d.Row1.x, d.Row2.x);
                var c1 = new float3(d.Row0.y, d.Row1.y, d.Row2.y);
                var c2 = new float3(d.Row0.z, d.Row1.z, d.Row2.z);
                float l0 = math.lengthsq(c0), l1 = math.lengthsq(c1), l2 = math.lengthsq(c2);
                if (l0 < 1e-10f || l1 < 1e-10f || l2 < 1e-10f) continue;
                float s0 = math.sqrt(l0), s1 = math.sqrt(l1), s2 = math.sqrt(l2);
                // the world-space height the box spans (y column mostly vertical for city pieces)
                float half = me.y * s1;
                float midY = t.y + math.dot(c1 / s1, new float3(0, 1, 0)) * mc.y * s1;
                if (midY + half < p0.y + height * .25f || midY - half > p0.y + height) continue;
                // too thin to stop a vehicle (wires, posts and trims under a body width): passed through
                if (me.x * s0 * 2f < .004f && me.z * s2 * 2f < .004f) continue;
                // march the line: the first sample that comes within the unit's radius of the box, closer than where it
                // started, ends the clear stretch. A box the unit's centre already stands in (a yard slab) never stops it,
                // and one it was stopped against stops only the way into it, so it can always back out or turn away
                float step = math.max(.004f, radius * .5f);
                float m0 = BoxGap(p0 - t, c0, c2, l0, l2, s0, s2, mc, me);
                if (m0 < 0f) continue;
                for (float s = step; s <= best; s += step)
                {
                    float m = BoxGap(p0 + dir * s - t, c0, c2, l0, l2, s0, s2, mc, me);
                    if (m <= radius && m < m0 - 1e-5f)
                    {
                        best = math.max(0f, s - step);
                        break;
                    }
                }
            }
            return best;
        }

        /// <summary>How far (world units, roughly) a point is outside an instance box in the ground plane; below 0 inside.</summary>
        static float BoxGap(float3 q, float3 c0, float3 c2, float l0, float l2, float s0, float s2, float3 mc, float3 me)
        {
            q.y = 0f;
            float lx = math.abs(math.dot(q, c0) / l0 - mc.x) - me.x, lz = math.abs(math.dot(q, c2) / l2 - mc.z) - me.z;
            return math.max(lx * s0, lz * s2);
        }
    }
}
