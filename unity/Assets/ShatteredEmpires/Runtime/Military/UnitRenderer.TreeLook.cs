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
    ///   - an own ground unit hidden by trees (or anything else) shows as a team-colour silhouette (SE/XRay: a
    ///     vehicle's coarse distance model, hull and turret; a squad man by man close in, one ellipsoid from further out).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        InstanceBatch xrayBoxes, xraySquads, xrayMen;
        // fb/xraymen: the own squads whose men are drawn one by one this frame (their places are known once the figure jobs are done)
        struct XraySquad { public int Slot; public float X, Z, Ground, SlopeX, SlopeZ, Scale; public float4 Color; }
        readonly System.Collections.Generic.List<XraySquad> xrayFoot = new System.Collections.Generic.List<XraySquad>();
        const int XrayMenMax = 2048;
        // ... and the own vehicles: their coarse distance models (UnitRenderer.MergedLods.cs) in the hull's pose this frame
        struct XrayHull { public Kind Kind; public int Slot; public float X, Z, Ground, Scale, Size; public float4 Color; }
        readonly System.Collections.Generic.List<XrayHull> xrayHulls = new System.Collections.Generic.List<XrayHull>();
        readonly InstanceBatch[] xrayLods = new InstanceBatch[VLodCount];
        Material xrayFlat;
        Material xrayMaterial;
        bool xrayTried;

        void BeginTreeLook()
        {
            xrayBoxes?.Clear();
            xraySquads?.Clear();
            xrayMen?.Clear();
            xrayFoot.Clear();
            xrayHulls.Clear();
            foreach (var b in xrayLods) b?.Clear();
        }

        bool EnsureXray()
        {
            if (xrayTried) return xrayMaterial != null;
            xrayTried = true;
            var shader = Resources.Load<Shader>("Shaders/SEXRay");
            if (shader == null || !shader.isSupported) return false;
            xrayMaterial = new Material(shader) { name = "SE unit x-ray", enableInstancing = true };
            // vehicles: one flat tint however many of its parts overlap on screen (stencil bit 8), the volume standing on its origin
            xrayFlat = new Material(xrayMaterial) { name = "SE vehicle x-ray" };
            xrayFlat.SetFloat("_Flat", 1f); xrayFlat.SetFloat("_Foot", 0f); xrayFlat.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
            xrayBoxes = new InstanceBatch(XrayBox(), xrayMaterial, 64) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off, ReceiveShadows = false, AutoBounds = true, Buffering = 3 };
            xraySquads = new InstanceBatch(XraySphere(), xrayMaterial, 64) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off, ReceiveShadows = false, AutoBounds = true, Buffering = 3 };
            xrayMen = new InstanceBatch(XrayMan(), xrayMaterial, 256) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off, ReceiveShadows = false, AutoBounds = true, Buffering = 3 };
            return true;
        }

        /// <summary>One ground unit at level > 0 (map space x, ground, z).</summary>
        void TreeLookUnit(Kind kind, int slot, float x, float ground, float z, float4 team, bool selected, bool own, float mapYaw, int level, float vehicleScale, in SE.Core.World.TerrainView view)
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
            // fb/xraymen (2026-12-30): one ellipsoid round the squad turned a tree standing among the men into a solid blue dome
            if (foot && level >= 2)
            {
                const float E = .12f;
                float g0 = view.GroundHeight(x, z), sx = 0f, sz = 0f;
                if (math.abs(g0 - ground) < .02f) { sx = (view.GroundHeight(x + E, z) - g0) / E; sz = (view.GroundHeight(x, z + E) - g0) / E; }   // not on a bridge or afloat
                xrayFoot.Add(new XraySquad { Slot = slot, X = x, Z = z, Ground = ground, SlopeX = math.clamp(sx, -1f, 1f), SlopeZ = math.clamp(sz, -1f, 1f),
                    Scale = WorldScale.Soldier * (kind == Kind.Exo ? 1.2f : 1f), Color = c });
            }
            else if (foot) xraySquads.Add(InstanceData.TRS(MapSpace.W(new float3(x, ground + d * .17f, z)), 0f, new float3(d * .72f, d * .36f, d * .72f), c));
            else xrayHulls.Add(new XrayHull { Kind = kind, Slot = slot, X = x, Z = z, Ground = ground, Size = d, Color = c,
                Scale = vehicleScale * (kind == Kind.Tank || kind == Kind.AutoTank ? TankVisualScale : 1f) });
        }

        void DrawTreeLook()
        {
            if (xrayBoxes == null) return;
            AddXrayHulls();
            AddXrayMen();
            foreach (var b in xrayLods) b?.Draw();
            xrayBoxes.Draw();
            xraySquads.Draw();
            xrayMen.Draw();
        }

        /// <summary>fb/xraymen: each own vehicle as its coarse distance model in the pose it is drawn in (the hull's tilt and heave,
        /// HullAttitude; the turret on its swivel), sized as MergedVehicle; a kind without one keeps the box.</summary>
        void AddXrayHulls()
        {
            foreach (var q in xrayHulls)
            {
                int s = q.Slot;
                VLod whole = q.Kind switch
                {
                    Kind.Tank => VLod.Tank, Kind.AutoTank => VLod.Autonomous, Kind.SpGun => VLod.Howitzer, Kind.Ifv => VLod.Ifv, Kind.Apc => VLod.Carrier,
                    Kind.ArmoredCar => VLod.ArmoredCar, Kind.Buggy => VLod.Scout, Kind.Technical => VLod.Technical, Kind.Truck => VLod.CargoTruck,
                    Kind.Launcher => VLod.RocketTruck, Kind.AirDefense => VLod.AirDefense, Kind.FieldGun => VLod.FieldGun, _ => VLod.Count
                };
                if (whole != VLod.Count) whole = GunnerDownLod(whole, s);   // fb/gunner
                if (whole == VLod.Count || merged[(int)whole] == null)
                {
                    float d = q.Size;
                    xrayBoxes.Add(InstanceData.TRS(MapSpace.W(new float3(q.X, q.Ground + d * .22f, q.Z)), MapSpace.Yaw(yaw[s]), new float3(d * .70f, d * .46f, d * 1.10f), q.Color));
                    continue;
                }
                bool posed = s < attitudeFrame.Length && attitudeFrame[s] >= frameNo - 4;   // a sliced hull is rebuilt every few frames
                var rot = posed ? attitudeRot[s] : quaternion.RotateY(MapSpace.Yaw(yaw[s]));
                var at = MapSpace.W(new float3(q.X, q.Ground + (posed ? attitudeHeave[s] : 0f), q.Z));
                float scale = q.Scale * (q.Kind == Kind.AutoTank ? 1.12f : q.Kind == Kind.AirDefense ? AirDefenseScale : q.Kind == Kind.Buggy || q.Kind == Kind.FieldGun ? .84f : 1f);
                bool tracked = q.Kind == Kind.Tank || q.Kind == Kind.AutoTank || q.Kind == Kind.SpGun || q.Kind == Kind.Ifv;
                var size = (tracked ? new float3(.64f, 1f, 1.12f) : new float3(1f)) * scale;
                if (SplitTurret(q.Kind, out var hull, out var top, out _, out _))
                {
                    XrayLod(hull).Add(InstanceData.TRS(at, rot, size, q.Color));
                    XrayLod(top).Add(InstanceData.TRS(at, math.mul(rot, quaternion.RotateY(yaw[s] - turret[s])), new float3(scale), q.Color));
                }
                else XrayLod(whole).Add(InstanceData.TRS(at, rot, size, q.Color));
            }
            xrayHulls.Clear();
        }

        InstanceBatch XrayLod(VLod m)
            => xrayLods[(int)m] ??= new InstanceBatch(mergedFar[(int)m] ?? merged[(int)m].Mesh, xrayFlat, 32)
                { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off, ReceiveShadows = false, AutoBounds = true, Buffering = 3 };

        /// <summary>fb/xraymen: each man of the close own squads where he is drawn (figPx/figPz, written by the figure jobs), upright,
        /// kneeling or lying as his stance is.</summary>
        void AddXrayMen()
        {
            int total = 0;
            foreach (var q in xrayFoot)
            {
                if (q.Slot >= figFrame.Length || figFrame[q.Slot] < frameNo - 4) continue;   // sliced squads are rebuilt every 2nd to 4th frame
                int men = math.min(figKnown[q.Slot], MaxFigures);
                for (int f = 0; f < men && total < XrayMenMax; f++)
                {
                    int i = q.Slot * MaxFigures + f;
                    float dx = figPx[i] - q.X, dz = figPz[i] - q.Z;
                    if (dx * dx + dz * dz > .5f) continue;
                    int stance = figStance[i];
                    float s = q.Scale, g = q.Ground + dx * q.SlopeX + dz * q.SlopeZ;
                    var turn = quaternion.RotateY(MapSpace.Yaw(figHead[i]));
                    if (stance == 2) xrayMen.Add(InstanceData.TRS(MapSpace.W(new float3(figPx[i], g + s * .10f, figPz[i])), math.mul(turn, quaternion.RotateX(math.PI * .5f)), new float3(s, s, s * .7f), q.Color));
                    else
                    {
                        float h = stance == 1 ? s * .70f : s;
                        xrayMen.Add(InstanceData.TRS(MapSpace.W(new float3(figPx[i], g + h * .5f, figPz[i])), turn, new float3(s, h, s * .8f), q.Color));
                    }
                    total++;
                }
            }
            xrayFoot.Clear();
        }

        void DisposeTreeLook()
        {
            xrayBoxes?.Dispose(); xraySquads?.Dispose(); xrayMen?.Dispose();
            foreach (var b in xrayLods) b?.Dispose();
            if (xrayFlat != null) Object.Destroy(xrayFlat);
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

        /// <summary>A man's outline turned on a lathe (legs, shoulders, neck, helmet), 1 high round the origin.</summary>
        static Mesh XrayMan()
        {
            var m = new Mesh { name = "SE x-ray man" };
            var v = new System.Collections.Generic.List<Vector3>();
            var n = new System.Collections.Generic.List<Vector3>();
            var t = new System.Collections.Generic.List<int>();
            const int seg = 8;
            float[] y = { 0f, .02f, .45f, .70f, .80f, .84f, .90f, .96f, 1f };
            float[] w = { 0f, .12f, .15f, .22f, .17f, .08f, .115f, .10f, 0f };
            for (int r = 0; r < y.Length; r++)
            {
                int a = Mathf.Max(0, r - 1), b = Mathf.Min(y.Length - 1, r + 1);
                var slope = new Vector2(y[b] - y[a], -(w[b] - w[a])).normalized;   // outward, up
                for (int s = 0; s <= seg; s++)
                {
                    float ph = 2f * Mathf.PI * s / seg, cs = Mathf.Cos(ph), sn = Mathf.Sin(ph);
                    v.Add(new Vector3(w[r] * cs, y[r] - .5f, w[r] * sn));
                    n.Add(new Vector3(slope.x * cs, slope.y, slope.x * sn));
                }
            }
            for (int r = 0; r < y.Length - 1; r++)
                for (int s = 0; s < seg; s++)
                {
                    int a = r * (seg + 1) + s, b = a + seg + 1;
                    if (r > 0) t.AddRange(new[] { a, b, a + 1 });
                    if (r < y.Length - 2) t.AddRange(new[] { a + 1, b, b + 1 });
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
