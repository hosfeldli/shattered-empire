using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Battlefields
{
    /// <summary>
    /// fb/terrainlook (2026-12-28, user: the main-menu wrecks stay only if they are as good as the game's other vehicles): a
    /// ground vehicle's wreck is the live vehicle's own model, burnt out, instead of the typed wreck models of 0.8.0. Those
    /// predate the realistic vehicle passes (2026-12-22/23: slim guns, paired road wheels, sagging tracks, the atlas camouflage)
    /// and had about a third of the detail; an armoured car or an IFV left an APC wreck, a technical the scout buggy's. Each
    /// wreck now draws the merged vehicle model the units use beyond close range (<c>&lt;name&gt;_lod1</c>: hull, turret, gun,
    /// wheels and track loop; <c>_lod2</c> far), at the size and proportions the living vehicle is drawn at, with InstancedLit's
    /// wreck look (<c>_SE_Wreck</c>). A catastrophic tank kill leaves the turretless hull with the turret thrown clear (the
    /// split-turret models). Aircraft and unknown types keep the typed wrecks. <c>-perf-off unitwrecks</c>: the typed wrecks as
    /// before. One batch per model, cached per tile with the rest of the battlefield (no per-frame cost).
    ///
    /// fb/wrecks (2026-12-28; review: a burnt tank read as a live one, only darker, and a technical's wreck kept its gunner): the
    /// models are copied once at load with the damage built in (<see cref="EditWreck"/>): crews, canvas, glass and aerials gone;
    /// the gun drooped; a tracked hull's track thrown off one side and its skirt torn away, the hull down on that side; a wheeled
    /// one missing its front wheel on one side, nose down onto the hub. The material (<c>_SE_Wreck</c> 2) is blackened metal with
    /// rust-orange patches and ash, no paint, panel or marking left and none of the units' lift or team rim, and a burning hull
    /// glows (the instance colour's alpha carries the heat). <c>-perf-off wreck2</c>: the first pass as it was.
    /// </summary>
    public sealed unsafe partial class WarzoneRenderer
    {
        static readonly string[] UnitWreckNames =
        {
            "Tank", "TankBase", "TankTop", "Autonomous", "AutonomousBase", "AutonomousTop", "Howitzer", "Ifv", "Carrier",
            "ArmoredCar", "CargoTruck", "RocketTruck", "AirDefense", "Scout", "Technical", "FieldGun",
        };
        const int UnitWreckCount = 16;

        /// <summary>The damage a wreck model is built with (<see cref="EditWreck"/>).</summary>
        [System.Flags]
        enum WreckDamage { None = 0, Tracked = 1, Wheeled = 2, Gun = 4 }
        static readonly WreckDamage[] UnitWreckDamage =
        {
            WreckDamage.Tracked | WreckDamage.Gun, WreckDamage.Tracked, WreckDamage.Gun,    // tank, its hull and thrown turret
            WreckDamage.Tracked | WreckDamage.Gun, WreckDamage.Tracked, WreckDamage.Gun,    // autonomous tank
            WreckDamage.Tracked | WreckDamage.Gun, WreckDamage.Tracked | WreckDamage.Gun,  // SP gun, IFV
            WreckDamage.Wheeled, WreckDamage.Wheeled | WreckDamage.Gun, WreckDamage.Wheeled, WreckDamage.Wheeled,  // carrier, armoured car, lorry, rocket truck
            WreckDamage.Wheeled, WreckDamage.Wheeled, WreckDamage.Wheeled, WreckDamage.Wheeled,                    // AA vehicle, buggy, technical, field gun
        };
        /// <summary>How far each model's gun droops, radians (the SP gun's tube comes down from its travel lay).</summary>
        static readonly float[] UnitWreckDroop = { .15f, 0f, .15f, .15f, 0f, .15f, .24f, .17f, 0f, .14f, 0f, 0f, 0f, 0f, 0f, 0f };

        readonly bool[] unitWreckReady = new bool[UnitWreckCount];
        /// <summary>Eye distance where a vehicle wreck drops to its lod2 (the units' merged lod2 distance).</summary>
        static readonly float[] UnitWreckLodDistances = { 48f };
        Material unitWreckMaterial;

        static Mesh UnitWreckMesh(int k, string lod)
        {
            string name = UnitWreckNames[k] + lod;
            if (PerfFlags.OffWreck2) return ModelLibrary.Get(name);
            var damage = UnitWreckDamage[k]; float droop = UnitWreckDroop[k];
            return ModelLibrary.GetEdited(name, "wreck", (p, nrm, surf, index) => EditWreck(p, nrm, surf, index, damage, droop));
        }

        void LoadUnitWrecks(Mesh[] meshes)
        {
            for (int k = 0; k < UnitWreckCount; k++)
            {
                var m = PerfFlags.OffUnitWrecks ? null : UnitWreckMesh(k, "_lod1");
                unitWreckReady[k] = m != null;
                meshes[(int)Part.UnitWreck + k] = m != null ? m : MeshKit.Box;
            }
        }

        void SetupUnitWrecks()
        {
            if (RenderResources.Instanced == null) { System.Array.Clear(unitWreckReady, 0, UnitWreckCount); return; }
            unitWreckMaterial = new Material(RenderResources.Instanced) { name = "SE vehicle wreck" };
            unitWreckMaterial.SetFloat("_SE_Wreck", PerfFlags.OffWreck2 ? 1f : 2f);
            for (int k = 0; k < UnitWreckCount; k++)
            {
                if (!unitWreckReady[k]) continue;
                int p = (int)Part.UnitWreck + k;
                var mesh = batches[p].Mesh;
                batches[p].Dispose();
                batches[p] = new InstanceBatch(mesh, unitWreckMaterial, 64) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), GpuCull = true };
                var far = UnitWreckMesh(k, "_lod2");
                if (far != null) { batches[p].Lods = new[] { far }; batches[p].LodDistances = UnitWreckLodDistances; }
            }
        }

        void DisposeUnitWrecks() { if (unitWreckMaterial != null) Object.Destroy(unitWreckMaterial); }

        // ------------------------------------------------------------------ the damage, built into the model once at load

        const int SurfaceRubber = 7, SurfaceFabric = 8, SurfaceGlass = 9, SurfaceSkin = 13;

        /// <summary>
        /// Builds a wreck from a live model (ModelLibrary.GetEdited: once per model and LOD, never per wreck). The model is split
        /// into its connected pieces (welded by position, as ModelLibrary.GetSplit does), which the vehicle builders make one per
        /// part (a road wheel, the track loop, a skirt, the gun tube), and the parts are found by shape:
        /// <list type="bullet">
        /// <item>fabric, skin and glass go: the crew riding on it (cloth, webbing, faces), canvas covers and tarps burnt away, the
        ///   glass shattered; thin upright pieces (aerial whips) too.</item>
        /// <item><see cref="WreckDamage.Tracked"/>: the long low piece down the left side (the track loop) lies flattened on the
        ///   ground beside the hull, the long raised one over it (the side skirt) is gone, so the bare road wheels show, and the
        ///   hull sits down on that side.</item>
        /// <item><see cref="WreckDamage.Wheeled"/>: the front-left wheel (a rubber piece at the ground) is gone and the nose drops
        ///   onto that corner.</item>
        /// <item><see cref="WreckDamage.Gun"/>: the longest slim piece on the centre line reaching the model's front (the gun tube) and whatever sits along
        ///   it ahead of its breech (muzzle brake, fume extractor) droop by <paramref name="droop"/> about the breech.</item>
        /// </list>
        /// Model space: y up, z forward, x across (the exporter's Unity space).
        /// </summary>
        static int[] EditWreck(Vector3[] p, Vector3[] nrm, Vector2[] surf, int[] index, WreckDamage damage, float droop)
        {
            int v = p.Length;
            // connected pieces
            var weld = new Dictionary<Vector3Int, int>(v);
            var root = new int[v];
            var parent = new List<int>(v);
            for (int i = 0; i < v; i++)
            {
                var q = Vector3Int.RoundToInt(p[i] * 2000f);
                if (!weld.TryGetValue(q, out int w)) { w = parent.Count; weld[q] = w; parent.Add(w); }
                root[i] = w;
            }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i + 2 < index.Length; i += 3)
            {
                int a = Find(root[index[i]]);
                parent[Find(root[index[i + 1]])] = a;
                parent[Find(root[index[i + 2]])] = a;
            }
            var used = new bool[v];
            for (int i = 0; i < index.Length; i++) used[index[i]] = true;
            var piece = new int[v];
            var idOf = new Dictionary<int, int>();
            for (int i = 0; i < v; i++)
            {
                if (!used[i]) { piece[i] = -1; continue; }
                int r = Find(root[i]);
                if (!idOf.TryGetValue(r, out int id)) { id = idOf.Count; idOf[r] = id; }
                piece[i] = id;
            }
            int count = idOf.Count;
            var lo = new Vector3[count]; var hi = new Vector3[count]; var verts = new int[count]; var rubber = new int[count];
            for (int k = 0; k < count; k++) { lo[k] = Vector3.one * float.MaxValue; hi[k] = Vector3.one * float.MinValue; }
            Vector3 mlo = Vector3.one * float.MaxValue, mhi = Vector3.one * float.MinValue;
            for (int i = 0; i < v; i++)
            {
                int k = piece[i]; if (k < 0) continue;
                lo[k] = Vector3.Min(lo[k], p[i]); hi[k] = Vector3.Max(hi[k], p[i]);
                mlo = Vector3.Min(mlo, p[i]); mhi = Vector3.Max(mhi, p[i]);
                verts[k]++;
                if (Mathf.RoundToInt(surf[i].x) == SurfaceRubber) rubber[k]++;
            }
            if (count == 0) return index;
            Vector3 size = mhi - mlo, mid = (mlo + mhi) * .5f;
            float W = Mathf.Max(size.x, 1e-4f), H = Mathf.Max(size.y, 1e-4f), L = Mathf.Max(size.z, 1e-4f);
            var drop = new bool[count];
            for (int k = 0; k < count; k++)
            {
                var d = hi[k] - lo[k];
                if (d.y > .08f * H && hi[k].y > mlo.y + .85f * H && d.x < .02f * W && d.z < .02f * L) drop[k] = true;   // aerial whips, posts on top
            }

            int track = -1;
            if ((damage & WreckDamage.Tracked) != 0)
            {
                float best = 0f;
                for (int k = 0; k < count; k++)
                {
                    var d = hi[k] - lo[k]; float cx = (lo[k].x + hi[k].x) * .5f;
                    if (d.x > .2f * W || d.z < .5f * L || cx > mlo.x + .25f * W) continue;
                    if (lo[k].y < mlo.y + .04f * H) { if (d.z > best) { best = d.z; track = k; } }
                    else if (lo[k].y > mlo.y + .25f * H && hi[k].y < mlo.y + .75f * H) drop[k] = true;   // the side skirt over it
                }
            }
            if ((damage & WreckDamage.Wheeled) != 0)
            {
                int wheel = -1; float front = float.MinValue;
                for (int k = 0; k < count; k++)
                {
                    float cx = (lo[k].x + hi[k].x) * .5f, cz = (lo[k].z + hi[k].z) * .5f;
                    if (rubber[k] * 3 < verts[k] || lo[k].y > mlo.y + .05f * H || hi[k].y - lo[k].y < .15f * H || cx > mid.x - .15f * W) continue;
                    if (cz > front) { front = cz; wheel = k; }
                }
                if (wheel >= 0) drop[wheel] = true;
            }

            // the gun tube and what rides on it, drooped about the breech
            var gun = new bool[count];
            int tube = -1;
            if ((damage & WreckDamage.Gun) != 0 && droop > 0f)
            {
                float best = .28f * L;
                for (int k = 0; k < count; k++)
                {
                    var d = hi[k] - lo[k];
                    // slim, on the centre line and reaching the model's front (a gun tube protrudes furthest)
                    if (drop[k] || d.x > .3f * d.z || d.y > .5f * H || Mathf.Abs((lo[k].x + hi[k].x) * .5f - mid.x) > .12f * W || hi[k].z < mhi.z - .05f * L) continue;
                    if (d.z > best) { best = d.z; tube = k; }
                }
            }
            Vector3 pivot = Vector3.zero;
            if (tube >= 0)
            {
                var tl = lo[tube]; var th = hi[tube]; float len = th.z - tl.z;
                for (int k = 0; k < count; k++)
                {
                    if (drop[k]) continue;
                    var c = (lo[k] + hi[k]) * .5f;
                    gun[k] = k == tube || c.x > tl.x - .02f * W && c.x < th.x + .02f * W && c.y > tl.y - .05f * H && c.y < th.y + .05f * H && lo[k].z > tl.z + .05f * len;
                }
                float sy = 0f; int ny = 0;
                for (int i = 0; i < v; i++) if (piece[i] == tube && p[i].z < tl.z + .1f * len) { sy += p[i].y; ny++; }
                pivot = new Vector3((tl.x + th.x) * .5f, ny > 0 ? sy / ny : (tl.y + th.y) * .5f, tl.z);
            }
            float cs = Mathf.Cos(droop), sn = Mathf.Sin(droop);

            bool tracked = (damage & WreckDamage.Tracked) != 0, wheeled = (damage & WreckDamage.Wheeled) != 0;
            for (int i = 0; i < v; i++)
            {
                int k = piece[i]; if (k < 0) continue;
                var q = p[i];
                if (gun[k])
                {
                    // nose down about the breech (a rotation about x)
                    float dy = q.y - pivot.y, dz = q.z - pivot.z;
                    q.y = pivot.y + dy * cs - dz * sn; q.z = pivot.z + dz * cs + dy * sn;
                    var n = nrm[i]; nrm[i] = new Vector3(n.x, n.y * cs - n.z * sn, n.z * cs + n.y * sn);
                }
                if (k == track)
                {
                    // the thrown track: flattened onto the ground beside the hull, slewed out at the rear
                    q.x = q.x - .13f * W - (q.z - mid.z) * .12f;
                    q.y = mlo.y + .004f * H + (q.y - mlo.y) * .12f;
                    q.z = q.z - .06f * L;
                }
                else if (tracked) q.y -= .07f * H * Mathf.Clamp01((mid.x - q.x) / (W * .5f));   // down on the bare wheels' side
                else if (wheeled) q.y -= H * (.08f * Mathf.Clamp01((q.z - mid.z) / (L * .5f)) + .06f * Mathf.Clamp01((mid.x - q.x) / (W * .5f)));   // onto the lost wheel's hub
                p[i] = q;
            }

            var kept = new List<int>(index.Length);
            for (int i = 0; i + 2 < index.Length; i += 3)
            {
                int a = index[i];
                int s = Mathf.RoundToInt(surf[a].x);
                if (s == SurfaceFabric || s == SurfaceGlass || s == SurfaceSkin || drop[piece[a]]) continue;
                kept.Add(a); kept.Add(index[i + 1]); kept.Add(index[i + 2]);
            }
            return kept.ToArray();
        }

        /// <summary>The model (index into <see cref="UnitWreckNames"/>) a dead ground unit leaves, its drawn scale (as UnitRenderer
        /// draws the living vehicle: WorldScale.Vehicle with the kind's factor) and whether it is a tracked hull (drawn 64 % wide and
        /// 12 % long, UnitRenderer's true proportions). -1: none (aircraft, infantry).</summary>
        static int UnitWreckModel(string type, out float scale, out bool tracked)
        {
            const float V = WorldScale.Vehicle;
            tracked = false; scale = V;
            switch (type)
            {
                case "tank": tracked = true; scale = V * 1.1f; return 0;                   // UnitRenderer.TankVisualScale
                case "autonomous_tank": tracked = true; scale = V * 1.1f * 1.12f; return 3;
                case "sp_artillery": tracked = true; return 6;
                case "exo_infantry": tracked = true; return 7;                             // the IFV (2026-11-18)
                case "mech_infantry": return 8;                                            // the carrier
                case "armored_car": return 9;
                case "colonist": return 10;
                case "missile_battery": return 11;
                case "air_defense": scale = V * 1.18f; return 12;                          // UnitRenderer.AirDefenseScale
                case "scout_buggy": scale = V * .84f; return 13;
                case "technical": return 14;
                case "field_gun": scale = V * .84f; return 15;
                default: return -1;
            }
        }

        /// <summary>Draws the wreck of a ground vehicle from its live model (false: none here, the typed wreck draws). y: the
        /// ground it settled on.</summary>
        bool UnitModelWreck(in WreckRecord w, int n, string type, float x, float z, float yaw, out float y)
        {
            y = 0f;
            int m = UnitWreckModel(type, out float s, out bool tracked);
            if (m < 0 || !unitWreckReady[m]) return false;
            bool wreck2 = !PerfFlags.OffWreck2;
            // how charred (the instance colour multiplies the shader's burnt palette): darkest while it still burns
            float c = wreck2 ? (w.Burning ? .86f : w.Smoulder ? .92f : 1f) + (Hash(w.Tile * 7 + n, 3) - .5f) * .14f
                : (w.Burning ? .74f : w.Smoulder ? .82f : .94f) + (Hash(w.Tile * 7 + n, 3) - .5f) * .1f;
            var tint = new float3(c, c * .97f, c * .94f);
            // fb/wrecks: the heat in the instance colour's alpha (the shader's glow): a burning hull, a smouldering one faintly
            float heat = !wreck2 ? 0f : w.Burning ? 1f : w.Smoulder ? .3f : 0f;
            var size = (tracked ? new float3(.64f, 1f, 1.12f) : new float3(1f)) * s;
            bool turreted = m == 0 || m == 3;
            bool thrown = turreted && unitWreckReady[m + 1] && unitWreckReady[m + 2]
                && (w.HasFlags && !PerfFlags.OffRubble ? w.Thrown : Hash(w.Tile * 5 + n, 21) < .25f);
            // the hull settles on the ground under its footprint, tyres burnt flat (a wheeled wreck sits lower)
            math.sincos(yaw, out float sn, out float cs);
            float halfLength = s * .42f * (tracked ? 1.12f : 1f), halfWidth = s * (tracked ? .2f : .26f);
            float front = Surface(x + sn * halfLength, z + cs * halfLength), back = Surface(x - sn * halfLength, z - cs * halfLength);
            float right = Surface(x + cs * halfWidth, z - sn * halfWidth), left = Surface(x - cs * halfWidth, z + sn * halfWidth);
            float centre = Surface(x, z);
            float jitter = wreck2 ? 1.6f : 1f;   // fb/wrecks: dead hulls lie less square than parked ones
            float pitch = Mathf.Clamp(-Mathf.Atan2(front - back, halfLength * 2f), -.4f, .4f) + (Hash((int)(x * 97f), (int)(z * 89f)) - .5f) * .05f * jitter;
            float roll = Mathf.Clamp(Mathf.Atan2(right - left, halfWidth * 2f), -.4f, .4f) + (Hash((int)(z * 83f), (int)(x * 79f)) - .5f) * .07f * jitter;
            y = Mathf.Min(centre, (front + back + right + left + centre) * .2f);
            float sink = s * (tracked ? (wreck2 ? .025f : .015f) : (wreck2 ? .045f : .035f));
            var rot = quaternion.EulerZXY(pitch, MapSpace.Yaw(yaw), roll);
            var hull = (Part)((int)Part.UnitWreck + (thrown ? m + 1 : m));
            scratch[(int)hull].Add(InstanceData.TRS(MapSpace.W(new float3(x, y - sink, z)), rot, size, new float4(tint, heat)));
            if (thrown)
            {
                // the turret thrown clear, landed askew
                float ta = Hash(n, w.Tile + 23) * 6.283f, tr = s * (.9f + Hash(w.Tile + 3, n) * 1.6f);
                float tx = x + Mathf.Sin(ta) * tr, tz = z + Mathf.Cos(ta) * tr;
                var trot = quaternion.EulerZXY((Hash(w.Tile + 1, n + 35) - .5f) * .4f, MapSpace.Yaw(Hash(w.Tile, n + 29) * 6.283f), (Hash(n, w.Tile + 33) - .5f) * .6f);
                scratch[(int)Part.UnitWreck + m + 2].Add(InstanceData.TRS(MapSpace.W(new float3(tx, Surface(tx, tz) - s * .02f, tz)), trot, new float3(s), new float4(tint * .9f, heat * .5f)));
            }
            return true;
        }
    }
}
