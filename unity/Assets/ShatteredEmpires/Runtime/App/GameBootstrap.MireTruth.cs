using SE.Core.World;
using SE.Runtime.Horde;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Mire alignment proof (blightfx 2026-12-22; the user: "the position of the horde doesn't match where it's actually
    /// located"). For the captures (-fb-shots), a copy of a shot with the server's truth painted over the render:
    ///   yellow dots   every hex of the newest field message holding creatures (dot size by mass), at the heap's top;
    ///   red crosses   the knots (the blight_mire units the players' guns target) at their newest server position;
    ///   cyan rings    where shots at the Mire landed in the last 0.6 s.
    /// And a log line (FB-SHOTS truth) with the numbers: the drawn field's mass centroid against the newest message's,
    /// the knots that sit inside the drawn mass, the shots that landed on it.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        readonly float3[] mireShotRing = new float3[96];   // (x, z, time) of shots at knots (BlightFxFire)
        int mireShotHead;

        /// <summary>
        /// Where a shot at a Mire knot is drawn to land (true: <paramref name="hit"/> set, map space): the server aims it at the
        /// knot, the centre of mass of a 2x2 block of hexes, on the ground under the heap, so every round at a block met one
        /// point inside the slick. It lands instead where the line of fire from <paramref name="from"/> first meets the drawn
        /// mass of that block (its front facing the gun), spread across it by the event's sequence (the same point for the
        /// tracer and the hit effects), on the heap's top.
        /// </summary>
        bool MireImpact(in SE.Core.Protocol.CombatEvent e, float3 from, out float3 hit)
        {
            hit = default;
            if (!hordeState.IsMire || e.Target <= 0 || !e.HasDestination || SE.Runtime.PerfFlags.OffMireAlign) return false;
            var store = session.Units;
            if (!store.TryGet(e.Target, out var tu) || store.Types.Name(tu.TypeIndex) != "blight_mire") return false;
            var f = hordeState.Mire; var world = session.World;
            if (f == null || f.Q == null || world == null) return false;
            float tx = e.Destination.X, tz = e.Destination.Z;
            float dx = world.Grid.DxWrap(tx, from.x), dz = from.z - tz, len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < .05f) return false;
            dx /= len; dz /= len;
            uint hsh = (uint)e.Seq * 2654435761u ^ (uint)e.Shooter * 40503u;
            float across = (((hsh >> 8) & 1023) / 1023f - .5f) * 1.4f, deeper = ((hsh >> 18) & 1023) / 1023f * .35f;
            float bx = tx - dz * across, bz = tz + dx * across;   // a point across the block, then back along the line to its front
            float blend = f.Blend(time), along = 0f, step = .2f, max = Mathf.Min(2.6f, len - .2f);
            for (float s = 0f; s <= max; s += step)
            {
                int t = world.Grid.TileAt(bx + dx * s, bz + dz * s);
                if (t < 0 || f.Mass(t, blend) < 1f) break;
                along = s;
            }
            along = Mathf.Max(0f, along - deeper);
            float hx = bx + dx * along, hz = bz + dz * along;
            float top = mireBodies != null ? mireBodies.HeapTop(hx, hz, time) : 0f;
            hit = new float3(hx, world.GroundHeight(hx, hz) + top + .03f, hz);
            return true;
        }

        void NoteMireShot(float x, float z)
        {
            mireShotRing[mireShotHead] = new float3(x, z, time);
            mireShotHead = (mireShotHead + 1) % mireShotRing.Length;
        }

        /// <summary>Paints the truth markers over a rendered shot (pixels bottom row first, as ReadPixels) and logs the figures.</summary>
        void PaintMireTruth(Color32[] px, int w, int h, string name)
        {
            var f = hordeState.Mire;
            var world = session.World;
            if (f == null || f.Q == null || !f.HasMass || world == null) return;
            var cam = rts.Cam;
            float aspect = cam.aspect;
            cam.aspect = w / (float)h;
            float camX = SE.Runtime.Rendering.ViewLod.EyeOr(cam).x;
            float blend = f.Blend(time);
            float reach = Mathf.Max(20f, rts.Distance * 2.2f), reach2 = reach * reach;
            double nx = 0, nz = 0, nm = 0, dx = 0, dz = 0, dm = 0;
            for (int i = 0; i < f.ActiveCount; i++)
            {
                int t = f.Active[i];
                float x = HexMath.CenterX(t, f.W), z = HexMath.CenterZ(t, f.W);
                float ox = world.Grid.DxWrap(rts.Focus.x, x), oz = z - rts.Focus.z;
                if (ox * ox + oz * oz > reach2) continue;
                float newest = f.CreaturesOf(f.Q[t]), drawn = f.Mass(t, blend);
                nx += ox * newest; nz += oz * newest; nm += newest;
                dx += ox * drawn; dz += oz * drawn; dm += drawn;
                if (newest < 1f) continue;
                float top = mireBodies != null ? mireBodies.HeapTop(x, z, time) : 0f;
                var p = new Vector3(world.Grid.NearX(x, camX), world.GroundHeight(x, z) + top, -z);
                Mark(px, w, h, cam.WorldToScreenPoint(p), new Color32(255, 230, 40, 255), 0, Mathf.Clamp(Mathf.RoundToInt(1 + Mathf.Sqrt(newest) * .12f), 1, 4));
            }
            // the knots
            int knots = 0, inside = 0;
            var store = session.Units;
            foreach (var kv in store.SlotOf)
            {
                if (!store.TryGet(kv.Key, out var u) || !u.Motion.Present || store.Types.Name(u.TypeIndex) != "blight_mire") continue;
                float x = u.Motion.X, z = u.Motion.Z;
                float ox = world.Grid.DxWrap(rts.Focus.x, x), oz = z - rts.Focus.z;
                if (ox * ox + oz * oz > reach2) continue;
                knots++;
                int tile = world.Grid.TileAt(x, z);
                if (tile >= 0 && f.Mass(tile, blend) >= 1f) inside++;
                float top = mireBodies != null ? mireBodies.HeapTop(x, z, time) : 0f;
                var p = new Vector3(world.Grid.NearX(x, camX), world.GroundHeight(x, z) + top, -z);
                Mark(px, w, h, cam.WorldToScreenPoint(p), new Color32(255, 40, 40, 255), 1, 6);
            }
            // the shots that landed lately
            int shots = 0, onMass = 0;
            for (int i = 0; i < mireShotRing.Length; i++)
            {
                var s = mireShotRing[i];
                if (s.z <= 0f || time - s.z > .6f) continue;
                shots++;
                int tile = world.Grid.TileAt(s.x, s.y);
                if (tile >= 0 && f.Mass(tile, blend) >= 1f) onMass++;
                float top = mireBodies != null ? mireBodies.HeapTop(s.x, s.y, time) : 0f;
                var p = new Vector3(world.Grid.NearX(s.x, camX), world.GroundHeight(s.x, s.y) + top, -s.y);
                Mark(px, w, h, cam.WorldToScreenPoint(p), new Color32(40, 230, 255, 255), 2, 5);
            }
            cam.aspect = aspect;
            float cx = nm > 0 ? (float)(nx / nm) : 0, cz = nm > 0 ? (float)(nz / nm) : 0, ddx = dm > 0 ? (float)(dx / dm) : 0, ddz = dm > 0 ? (float)(dz / dm) : 0;
            Debug.Log($"FB-SHOTS truth {name}: newest mass {nm:0} drawn {dm:0}, centroid offset drawn-newest {Mathf.Sqrt((cx - ddx) * (cx - ddx) + (cz - ddz) * (cz - ddz)):0.000} u, field age {time - f.AppliedAt:0.00} s (interval {f.Interval:0.00}), knots {inside}/{knots} inside the mass, shots {onMass}/{shots} on it");
        }

        static void Mark(Color32[] px, int w, int h, Vector3 sp, Color32 c, int kind, int size)
        {
            if (sp.z <= 0f) return;
            int cx = Mathf.RoundToInt(sp.x), cy = Mathf.RoundToInt(sp.y);
            if (cx < -size || cy < -size || cx >= w + size || cy >= h + size) return;
            for (int y = -size; y <= size; y++)
                for (int x = -size; x <= size; x++)
                {
                    bool on = kind == 0 ? x * x + y * y <= size * size
                        : kind == 1 ? (x == y || x == -y || x == y + 1 || x == -y + 1)
                        : Mathf.Abs(Mathf.Sqrt(x * x + y * y) - size) < .8f;
                    if (!on) continue;
                    int px0 = cx + x, py0 = cy + y;
                    if (px0 < 0 || py0 < 0 || px0 >= w || py0 >= h) continue;
                    px[py0 * w + px0] = c;
                }
        }
    }
}
