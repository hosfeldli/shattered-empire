using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/treelook (2026-12-29): units and the forest.
    ///   - heavy vehicles push the trees they drive through aside (TreeInteraction.Push, visual only: the slowdown and the dirt
    ///     tracks are the gameplay lane's, forestdrive);
    ///   - the crowns between a selected unit and the camera dissolve (TreeInteraction.Cut);
    ///   - an own ground unit hidden by trees (or anything else) shows as a team-colour silhouette (SE/XRay: a box round a
    ///     vehicle, an ellipsoid round a squad, two instanced draws a frame).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        InstanceBatch xrayBoxes, xraySquads;
        Material xrayMaterial;
        bool xrayTried;

        void BeginTreeLook()
        {
            xrayBoxes?.Clear();
            xraySquads?.Clear();
        }

        bool EnsureXray()
        {
            if (xrayTried) return xrayMaterial != null;
            xrayTried = true;
            var shader = Resources.Load<Shader>("Shaders/SEXRay");
            if (shader == null || !shader.isSupported) return false;
            xrayMaterial = new Material(shader) { name = "SE unit x-ray", enableInstancing = true };
            xrayBoxes = new InstanceBatch(XrayBox(), xrayMaterial, 64) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off, ReceiveShadows = false, AutoBounds = true, Buffering = 3 };
            xraySquads = new InstanceBatch(XraySphere(), xrayMaterial, 64) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off, ReceiveShadows = false, AutoBounds = true, Buffering = 3 };
            return true;
        }

        /// <summary>One ground unit at level > 0 (map space x, ground, z).</summary>
        void TreeLookUnit(Kind kind, int slot, float x, float ground, float z, float4 team, bool selected, bool own, float mapYaw)
        {
            float d = slot < ringSize.Length && ringSize[slot] > 0 ? ringSize[slot] : .30f;
            bool foot = IsFoot(kind);
            if (!foot)
            {
                bool heavy = kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.SpGun || kind == Kind.Launcher || kind == Kind.AirDefense;
                bool large = heavy || kind == Kind.Apc || kind == Kind.Ifv || kind == Kind.Truck;
                // merge treelook+forestdrive (2026-12-29): the hull push is drawn once, by forestdrive's _SE_Pushers (it matches the
                // server's felled lanes and bends grass too); this path stays only as the fallback with -perf-off treefell
                if (large && PerfFlags.OffTreeFell)
                {
                    // only the trees in the hull's own path are shoved (forestdrive fells those on the server); beside it they brush and spring back
                    float uy = MapSpace.Yaw(mapYaw);
                    TreeInteraction.Push(MapSpace.W(new float3(x, ground, z)), new Vector2(math.sin(uy), math.cos(uy)), d * .75f, d * .45f, d * .36f, heavy ? .45f : .30f);
                }
            }
            // groundfix: the unit's own body (centre and radius), so only the crowns actually over it on screen thin (SETreeLook.hlsl);
            // it was a .4-.5 cut down the whole ray, which cleared a stand round a selected squad
            if (selected) TreeInteraction.Cut(MapSpace.W(new float3(x, ground + math.min(d, .4f) * .2f, z)), math.clamp(d * .5f, .10f, .30f));
            if (!own || PerfFlags.OffXray || !EnsureXray()) return;
            var c = new float4(math.saturate(team.xyz * 1.15f + .08f), selected ? .62f : .46f);
            if (foot) xraySquads.Add(InstanceData.TRS(MapSpace.W(new float3(x, ground + d * .17f, z)), 0f, new float3(d * .72f, d * .36f, d * .72f), c));
            else xrayBoxes.Add(InstanceData.TRS(MapSpace.W(new float3(x, ground + d * .22f, z)), MapSpace.Yaw(mapYaw), new float3(d * .70f, d * .46f, d * 1.10f), c));
        }

        void DrawTreeLook()
        {
            if (xrayBoxes == null) return;
            xrayBoxes.Draw();
            xraySquads.Draw();
        }

        void DisposeTreeLook()
        {
            xrayBoxes?.Dispose(); xraySquads?.Dispose();
            if (xrayMaterial != null) Object.Destroy(xrayMaterial);
        }

        static Mesh XrayBox()
        {
            var m = new Mesh { name = "SE x-ray box" };
            var v = new System.Collections.Generic.List<Vector3>();
            var n = new System.Collections.Generic.List<Vector3>();
            var t = new System.Collections.Generic.List<int>();
            for (int f = 0; f < 6; f++)
            {
                var nf = f switch { 0 => Vector3.right, 1 => Vector3.left, 2 => Vector3.up, 3 => Vector3.down, 4 => Vector3.forward, _ => Vector3.back };
                var a = Vector3.Cross(nf, Mathf.Abs(nf.y) > .5f ? Vector3.right : Vector3.up);
                var b = Vector3.Cross(nf, a);
                int o = v.Count;
                v.Add((nf - a - b) * .5f); v.Add((nf + a - b) * .5f); v.Add((nf + a + b) * .5f); v.Add((nf - a + b) * .5f);
                for (int k = 0; k < 4; k++) n.Add(nf);
                t.AddRange(new[] { o, o + 1, o + 2, o, o + 2, o + 3 });
            }
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(FixWinding(v, n, t), 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh XraySphere()
        {
            var m = new Mesh { name = "SE x-ray ellipsoid" };
            var v = new System.Collections.Generic.List<Vector3>();
            var t = new System.Collections.Generic.List<int>();
            const int seg = 12, rings = 7;
            for (int r = 0; r <= rings; r++)
                for (int s = 0; s <= seg; s++)
                {
                    float th = Mathf.PI * r / rings, ph = 2f * Mathf.PI * s / seg;
                    v.Add(new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph)) * .5f);
                }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < seg; s++)
                {
                    int a = r * (seg + 1) + s, b = a + seg + 1;
                    t.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            var n = new System.Collections.Generic.List<Vector3>();
            foreach (var p in v) n.Add(p.normalized);
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(FixWinding(v, n, t), 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Unity's front faces wind clockwise seen from outside: flip any triangle whose winding points inward.</summary>
        static System.Collections.Generic.List<int> FixWinding(System.Collections.Generic.List<Vector3> v, System.Collections.Generic.List<Vector3> n, System.Collections.Generic.List<int> t)
        {
            for (int i = 0; i < t.Count; i += 3)
            {
                var a = v[t[i]]; var b = v[t[i + 1]]; var c = v[t[i + 2]];
                var face = Vector3.Cross(b - a, c - a);
                var outward = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
                // clockwise from outside (Unity, left-handed): the cross product points outward
                if (Vector3.Dot(face, outward) < 0f) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            }
            return t;
        }
    }
}
