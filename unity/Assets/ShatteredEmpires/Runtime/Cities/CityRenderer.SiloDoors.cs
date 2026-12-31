using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// The missile silo's blast doors (nuke VFX pass, 2026-12-13; they were modelled closed and never opened). The staged
    /// model (tools/blender/build_fac_missile_silo.py) has an open, dark shaft on its launch block; the two door
    /// leaves are drawn here, every frame and at every zoom: closed over the shaft, they slide apart along their rails
    /// on the rail beams in the first .7 s after a launch (the missile is still down in the shaft and clears the door
    /// line at ~.8 s, EffectsRenderer.FlightPosition), stand open while the smoke boils out, and roll shut 7-10 s after.
    /// The launch time comes from the bootstrap's launch event (<see cref="SiloLaunched"/>). Cost: a handful of box
    /// instances per silo (a match holds a few), two instance batches; the silo list is rescanned once a second.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        readonly Dictionary<int, float> siloLaunchAt = new Dictionary<int, float>();
        readonly List<int> siloIds = new List<int>();
        float siloScanAt = -1f;
        bool siloDoorsMoving;   // fb/farfps: a launch was animating last rebuild (one more rebuild once it is over)
        int siloDoorKey;        // fb/farfps: the silos' drawn state at the last rebuild
        InstanceBatch siloDoorSlabs, siloDoorDetail;

        // Base kit (2026-12-30): the launch block's numbers, the same as in build_fac_missile_silo.py (SILO_Z2, SILO_LEAF, SILO_SLIDE).
        // The shaft is centred at local (-.10, -.17) (recipe x mirrored); the leaves lie on their rails at SiloDoorY.
        const float SiloX = -.10f, SiloZ = -.17f, SiloDeck = .160f, SiloDoorY = SiloDeck + .010f;
        const float SiloLeafW = .17f, SiloLeafD = .36f, SiloLeafT = .022f, SiloSlide = .155f;

        /// <summary>A strategic missile left silo `id` now: open its doors, and close them once the launch has passed.</summary>
        public void SiloLaunched(int id) => siloLaunchAt[id] = Time.time;

        /// <summary>Seconds since silo `id` launched, or -1 (forgotten 12 s after a launch; the 'silolaunch' captures wait on it).</summary>
        public float SiloLaunchAge(int id) => siloLaunchAt.TryGetValue(id, out float at) ? Time.time - at : -1f;

        /// <summary>
        /// R18: the top of silo <paramref name="id"/>'s launch shaft (map space), at the door line: the shaft sits off the
        /// building centre (local -.10, -.17) on the building datum, not on the terrain sampled at the centre, so a missile
        /// launched from the centre came up through the concrete beside the shaft. False when the silo is not known.
        /// </summary>
        public bool TrySiloShaftTop(int id, out float3 top)
        {
            top = default;
            if (!structures.Buildings.TryGetValue(id, out var b) || b.Type != "missile_silo" || !b.HasPosition) return false;
            float facing = b.HasYaw ? b.Yaw : 0f, y = BuildingDatum(b.X, b.Z, facing);
            math.sincos(facing, out float sn, out float cs);
            top = new float3(b.X + SiloX * cs + SiloZ * sn, y + SiloDeck, b.Z - SiloX * sn + SiloZ * cs);
            return true;
        }

        /// <summary>The mouth of one of silo <paramref name="id"/>'s two exhaust shafts (map space), where an armed silo's steam comes out.</summary>
        public bool TrySiloExhaust(int id, int k, out float3 mouth)
        {
            mouth = default;
            if (!structures.Buildings.TryGetValue(id, out var b) || b.Type != "missile_silo" || !b.HasPosition) return false;
            float facing = b.HasYaw ? b.Yaw : 0f;
            math.sincos(facing, out float sn, out float cs);
            float lx = SiloX + ((k & 1) == 0 ? .31f : -.31f), lz = SiloZ - .31f;
            mouth = new float3(b.X + lx * cs + lz * sn, BuildingDatum(b.X, b.Z, facing) + .25f, b.Z - lx * sn + lz * cs);
            return true;
        }

        /// <summary>How far the doors stand open (0 shut, 1 open) this long after a launch (negative: no launch).</summary>
        public static float SiloDoorOpen(float since)
        {
            if (since < 0f) return 0f;
            if (since < 7f) return math.smoothstep(0f, .7f, since);
            return 1f - math.smoothstep(7f, 10f, since);
        }

        void AnimateSiloDoors()
        {
            if (siloDoorSlabs == null)
            {
                var bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
                siloDoorSlabs = new InstanceBatch(MeshKit.Box, RenderResources.Surface(SurfaceKind.Concrete), 16) { Bounds = bounds };
                siloDoorDetail = new InstanceBatch(MeshKit.Box, RenderResources.Instanced, 64) { Bounds = bounds };
            }
            float now = Time.time;
            bool rescan = now >= siloScanAt || now < siloScanAt - 2f;
            if (rescan)
            {
                siloScanAt = now + 1f;
                siloIds.Clear();
                foreach (var b in structures.Buildings.Values)
                    if (b.Type == "missile_silo" && b.HasPosition) siloIds.Add(b.Id);
            }
            // fb/farfps (2026-12-29): shut doors do not move, so the leaves are rebuilt only when a silo's drawn state changes
            // (built, damage stage, fog memory, place) or the once-a-second rescan (ground changes), and while a launch opens
            // or closes a pair; the batches keep their contents (and uploaded buffers) in between. Rebuilding every silo
            // every frame cost 0.6 ms a frame at every zoom in the 8,000-unit stress scene. -perf-legacy silodoors: as before.
            int key = siloIds.Count;
            foreach (int id in siloIds)
                unchecked
                {
                    key = key * 31 + id;
                    if (structures.Buildings.TryGetValue(id, out var sb))
                        key = key * 31 + (sb.Done ? 1 : 0) + (sb.Memory ? 2 : 0) + MeshStage(StructureStore.DamageBand(sb.Hp)) * 4 + sb.Tile * 16 + (sb.HasYaw ? (int)(sb.Yaw * 1000f) : 0);
                }
            bool moving = siloLaunchAt.Count > 0;
            if (!rescan && !moving && !siloDoorsMoving && key == siloDoorKey && !PerfFlags.LegacySiloDoors) return;
            siloDoorsMoving = moving; siloDoorKey = key;
            siloDoorSlabs.Clear(); siloDoorDetail.Clear();
            foreach (int id in siloIds)
            {
                if (!structures.Buildings.TryGetValue(id, out var b) || !b.Done || !b.HasPosition) continue;
                if (b.Tile < 0 || b.Tile >= world.Grid.N) continue;
                int stage = MeshStage(StructureStore.DamageBand(b.Hp));
                float open = siloLaunchAt.TryGetValue(id, out float at) ? SiloDoorOpen(now - at) : 0f;
                if (open <= 0f && at > 0f && now - at > 12f) siloLaunchAt.Remove(id);
                float x = b.X, z = b.Z, facing = b.HasYaw ? b.Yaw : 0f;
                float y = BuildingDatum(x, z, facing);
                math.sincos(facing, out float sn, out float cs);
                float3 Local(float lx, float lz, float lift) => new float3(x + lx * cs + lz * sn, y + lift, z - lx * sn + lz * cs);
                // weathered dark steel, darker as the silo is damaged and in remembered (fogged) view
                float tint = (stage == 0 ? 1f : stage == 1 ? .86f : .72f) * (b.Memory ? .6f : 1f);
                var slab = new float3(.36f, .38f, .37f) * tint;
                var hazard = new float3(.66f, .55f, .28f) * tint;
                var dark = new float3(.16f, .16f, .15f) * tint;
                var steel = new float3(.52f, .54f, .53f) * tint;
                float yaw = MapSpace.Yaw(facing);
                float top = SiloDoorY + SiloLeafT;
                void Detail(float lx, float lz, float lift, float3 size, float3 color)
                    => siloDoorDetail.Add(InstanceData.TRS(MapSpace.W(Local(lx, SiloZ + lz, lift)), yaw, size, new float4(color, 0)));
                for (int side = -1; side <= 1; side += 2)
                {
                    if (stage >= 2 && side > 0) continue;   // heavily damaged: one leaf blown off, the shaft gapes
                    float cx = SiloX + side * (SiloLeafW * .5f + open * SiloSlide);
                    siloDoorSlabs.Add(InstanceData.TRS(MapSpace.W(Local(cx, SiloZ, SiloDoorY)), yaw, new float3(SiloLeafW - .002f, SiloLeafT, SiloLeafD), new float4(slab, 0)));
                    // hazard blocks along the meeting edge, three stiffening ribs and the outer spine
                    for (int k = 0; k < 8; k++)
                        Detail(cx - side * (SiloLeafW * .5f - .013f), (k - 3.5f) * SiloLeafD / 8, top, new float3(.022f, .0025f, SiloLeafD / 8 - .001f), k % 2 == 0 ? dark : hazard);
                    for (int k = -1; k <= 1; k++)
                        Detail(cx + side * .014f, k * .125f, top, new float3(.118f, .008f, .020f), slab * .88f);
                    Detail(cx + side * (SiloLeafW * .5f - .012f), 0, top, new float3(.014f, .0055f, SiloLeafD - .02f), slab * .88f);
                    // the rams: a bracket on the leaf and the rod into its cylinder, which stands on the block (in the model)
                    float bracket = cx - side * .012f, rod = math.abs(SiloX + side * .235f - bracket);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Detail(bracket, k * .190f, SiloDoorY + .003f, new float3(.024f, .018f, .024f), dark);
                        if (rod > .01f) Detail(bracket + side * rod * .5f, k * .200f, SiloDoorY + .008f, new float3(rod, .008f, .008f), steel);
                    }
                }
            }
        }

        void DrawSiloDoors(WrapImages images) { siloDoorSlabs?.DrawImages(images); siloDoorDetail?.DrawImages(images); }
        void DisposeSiloDoors() { siloDoorSlabs?.Dispose(); siloDoorDetail?.Dispose(); }
    }
}
