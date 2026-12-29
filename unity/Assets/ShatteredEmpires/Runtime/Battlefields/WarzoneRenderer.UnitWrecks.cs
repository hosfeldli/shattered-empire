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
    /// wreck look (<c>_SE_Wreck</c>: paint burnt off to soot and rust, ash on the upper faces, faded paint surviving low down).
    /// A catastrophic tank kill leaves the turretless hull with the turret thrown clear (the split-turret models). Aircraft and
    /// unknown types keep the typed wrecks. <c>-perf-off unitwrecks</c>: the typed wrecks as before. One batch per model, cached
    /// per tile with the rest of the battlefield (no per-frame cost).
    /// </summary>
    public sealed unsafe partial class WarzoneRenderer
    {
        static readonly string[] UnitWreckNames =
        {
            "Tank", "TankBase", "TankTop", "Autonomous", "AutonomousBase", "AutonomousTop", "Howitzer", "Ifv", "Carrier",
            "ArmoredCar", "CargoTruck", "RocketTruck", "AirDefense", "Scout", "Technical", "FieldGun",
        };
        const int UnitWreckCount = 16;
        readonly bool[] unitWreckReady = new bool[UnitWreckCount];
        /// <summary>Eye distance where a vehicle wreck drops to its lod2 (the units' merged lod2 distance).</summary>
        static readonly float[] UnitWreckLodDistances = { 48f };
        Material unitWreckMaterial;

        void LoadUnitWrecks(Mesh[] meshes)
        {
            for (int k = 0; k < UnitWreckCount; k++)
            {
                var m = PerfFlags.OffUnitWrecks ? null : ModelLibrary.Get(UnitWreckNames[k] + "_lod1");
                unitWreckReady[k] = m != null;
                meshes[(int)Part.UnitWreck + k] = m != null ? m : MeshKit.Box;
            }
        }

        void SetupUnitWrecks()
        {
            if (RenderResources.Instanced == null) { System.Array.Clear(unitWreckReady, 0, UnitWreckCount); return; }
            unitWreckMaterial = new Material(RenderResources.Instanced) { name = "SE vehicle wreck" };
            unitWreckMaterial.SetFloat("_SE_Wreck", 1f);
            for (int k = 0; k < UnitWreckCount; k++)
            {
                if (!unitWreckReady[k]) continue;
                int p = (int)Part.UnitWreck + k;
                var mesh = batches[p].Mesh;
                batches[p].Dispose();
                batches[p] = new InstanceBatch(mesh, unitWreckMaterial, 64) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), GpuCull = true };
                var far = ModelLibrary.Get(UnitWreckNames[k] + "_lod2");
                if (far != null) { batches[p].Lods = new[] { far }; batches[p].LodDistances = UnitWreckLodDistances; }
            }
        }

        void DisposeUnitWrecks() { if (unitWreckMaterial != null) Object.Destroy(unitWreckMaterial); }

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
            // how charred (the instance colour multiplies the shader's burnt palette): darkest while it still burns
            float c = (w.Burning ? .74f : w.Smoulder ? .82f : .94f) + (Hash(w.Tile * 7 + n, 3) - .5f) * .1f;
            var tint = new float3(c, c * .97f, c * .94f);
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
            float pitch = Mathf.Clamp(-Mathf.Atan2(front - back, halfLength * 2f), -.4f, .4f) + (Hash((int)(x * 97f), (int)(z * 89f)) - .5f) * .05f;
            float roll = Mathf.Clamp(Mathf.Atan2(right - left, halfWidth * 2f), -.4f, .4f) + (Hash((int)(z * 83f), (int)(x * 79f)) - .5f) * .07f;
            y = Mathf.Min(centre, (front + back + right + left + centre) * .2f);
            float sink = s * (tracked ? .015f : .035f);
            var rot = quaternion.EulerZXY(pitch, MapSpace.Yaw(yaw), roll);
            PutQ((Part)((int)Part.UnitWreck + (thrown ? m + 1 : m)), new float3(x, y - sink, z), rot, size, tint);
            if (thrown)
            {
                // the turret thrown clear, landed askew
                float ta = Hash(n, w.Tile + 23) * 6.283f, tr = s * (.9f + Hash(w.Tile + 3, n) * 1.6f);
                float tx = x + Mathf.Sin(ta) * tr, tz = z + Mathf.Cos(ta) * tr;
                var trot = quaternion.EulerZXY((Hash(w.Tile + 1, n + 35) - .5f) * .4f, MapSpace.Yaw(Hash(w.Tile, n + 29) * 6.283f), (Hash(n, w.Tile + 33) - .5f) * .6f);
                PutQ((Part)((int)Part.UnitWreck + m + 2), new float3(tx, Surface(tx, tz) - s * .02f, tz), trot, new float3(s), tint * .9f);
            }
            return true;
        }
    }
}
