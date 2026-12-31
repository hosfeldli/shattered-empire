using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Client phase 3 (client-perf): merged region batches. A composed cell (one terrain chunk) keeps one batch per part
    /// and per staged building model, and each non-empty one was its own draw at every wrap image, in the camera pass
    /// and in every shadow cascade: with 4,000 buildings over a 256-wide map that is well over a thousand draws a pass
    /// at strategic zoom. Cells are now grouped into regions of <see cref="RegionChunks"/> x RegionChunks chunks, and a
    /// region draws one merged batch per batch index, re-gathered (a memcpy per member) only when a member cell's batch
    /// changed (InstanceBatch.Version). Merged batches use GPU culling (InstanceBatch.GpuCull), which restores per-
    /// instance frustum culling inside the larger bounds. Composition, cell swapping and the street meshes are untouched
    /// (streets stay per cell). Legacy: -perf-legacy cityregions.
    /// </summary>
    public sealed partial class CityRenderer
    {
        /// <summary>Chunks per region side (1 = one region per cell, the old draw count).</summary>
        public int RegionChunks = 4;

        /// <summary>Bumped by every change of any cell batch (InstanceBatch.Sink) and by every cell swap.</summary>
        static readonly System.Runtime.CompilerServices.StrongBox<int> CitySink = new System.Runtime.CompilerServices.StrongBox<int>();

        sealed class Region
        {
            public readonly List<Cell> Cells = new List<Cell>(16);
            public InstanceBatch[] Merged = new InstanceBatch[0];
            /// <summary>Per batch index: the members' batch versions and counts last gathered, as a running hash.</summary>
            public long[] Signature = new long[0];
            public Bounds Bounds;
            public int Frame = -1;
            /// <summary>CitySink value and member count at the last re-hash (B2: unchanged regions skip the member scan).</summary>
            public int SeenSink = int.MinValue, SeenCells = -1;
        }

        readonly Dictionary<int, Region> regions = new Dictionary<int, Region>();
        readonly List<Region> liveRegions = new List<Region>();
        int regionFrame;

        /// <summary>Scale diagnostics: regions drawn / culled in the last Draw.</summary>
        public int RegionsDrawn, RegionsCulled;

        void DrawRegions(WrapImages images)
        {
            RegionsDrawn = RegionsCulled = 0;
            regionFrame++;
            liveRegions.Clear();
            int r = Mathf.Max(1, RegionChunks);
            int chunksW = Mathf.Max(1, world.ChunksW);
            int regionsW = (chunksW + r - 1) / r;
            foreach (var kv in cells)
            {
                var cell = kv.Value;
                if (!cell.Any) continue;
                int cx = kv.Key % chunksW, cz = kv.Key / chunksW;
                int key = cx / r + cz / r * regionsW;
                if (!regions.TryGetValue(key, out var region)) regions[key] = region = new Region();
                if (region.Frame != regionFrame)
                {
                    region.Frame = regionFrame;
                    region.Cells.Clear();
                    region.Bounds = cell.Bounds;
                    liveRegions.Add(region);
                }
                else region.Bounds.Encapsulate(cell.Bounds);
                region.Cells.Add(cell);
            }
            for (int k = 0; k < liveRegions.Count; k++)
            {
                var region = liveRegions[k];
                var cull = region.Bounds;
                cull.Expand(InstanceBatch.CullMargin * 2f + cull.size.y * .1f);
                if (images.For(cull, out _, out _, out _) == 0) { RegionsCulled++; continue; }
                RegionsDrawn++;
                DrawRegion(region, images);
                // streets are one mesh per cell: drawn per cell, behind the same per-cell test as before
                foreach (var cell in region.Cells)
                {
                    if (cell.StreetBatch == null) continue;
                    var cb = cell.Bounds;
                    cb.Expand(InstanceBatch.CullMargin * 2f + cb.size.y * .1f);
                    if (images.For(cb, out _, out _, out _) == 0) { CellsCulled++; continue; }
                    CellsDrawn++;
                    cell.StreetBatch.DrawImages(images);
                }
            }
            // regions with no live cell this frame (their cells were emptied or removed): free their merged buffers
            if (regionFrame % 120 == 0) PruneRegions();
        }

        readonly List<int> regionScratch = new List<int>();
        void PruneRegions()
        {
            regionScratch.Clear();
            foreach (var kv in regions) if (kv.Value.Frame != regionFrame) regionScratch.Add(kv.Key);
            foreach (int key in regionScratch)
            {
                foreach (var b in regions[key].Merged) b?.Dispose();
                regions.Remove(key);
            }
            regionScratch.Clear();
        }

        void DrawRegion(Region region, WrapImages images)
        {
            int length = 0;
            foreach (var cell in region.Cells) if (cell.Batches.Length > length) length = cell.Batches.Length;
            if (region.Merged.Length < length)
            {
                System.Array.Resize(ref region.Merged, length);
                System.Array.Resize(ref region.Signature, length);
            }
            int parts = (int)Part.Count;
            bool far = false;
            if (ViewLod.Valid && length > parts)
            {
                var b = region.Bounds;
                var eye = ViewLod.Eye;
                if (images.Wrap && images.Period > 0) b.center += new Vector3(images.Period * Mathf.Round((eye.x - b.center.x) / images.Period), 0, 0);
                far = b.SqrDistance(eye) > ModelLoDistance * ModelLoDistance;
            }
            // B2: nothing in any cell batch changed and the membership is the same: draw what was gathered
            if (region.SeenSink == CitySink.Value && region.SeenCells == region.Cells.Count && region.Merged.Length >= length)
            {
                for (int i = 0; i < length; i++)
                {
                    var merged = region.Merged[i];
                    if (merged == null || merged.Count == 0) continue;
                    DrawMerged(merged, i, parts, far, images);
                }
                return;
            }
            region.SeenSink = CitySink.Value;
            region.SeenCells = region.Cells.Count;
            for (int i = 0; i < length; i++)
            {
                // the members' batches at this index: a signature of what they hold now
                long sig = 17;
                InstanceBatch first = null;
                int total = 0;
                foreach (var cell in region.Cells)
                {
                    if (i >= cell.Batches.Length) { sig = sig * 31 + 1; continue; }
                    var src = cell.Batches[i];
                    if (src == null || src.Count == 0) { sig = sig * 31 + 2; continue; }
                    first ??= src;
                    total += src.Count;
                    sig = sig * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(src);
                    sig = sig * 31 + src.Version;
                    sig = sig * 31 + src.Count;
                }
                ref var merged = ref region.Merged[i];
                if (total == 0)
                {
                    if (merged != null && merged.Count > 0) merged.Clear();
                    region.Signature[i] = sig;
                    continue;
                }
                // B3: staged models are merged under their real (hi) mesh, so the GPU path can cull them and pick hi / lo per
                // instance (their cell batches hold a placeholder box and get the mesh at draw time)
                var mesh = i >= parts ? HiMesh(i - parts) ?? first.Mesh : first.Mesh;
                if (merged == null || merged.Mesh != mesh || merged.Material != first.Material)
                {
                    merged?.Dispose();
                    merged = new InstanceBatch(mesh, first.Material, total) { GpuCull = true };
                    ConfigureLods(merged, i, parts);
                    region.Signature[i] = sig ^ 1;   // force the first gather
                }
                merged.Shadows = first.Shadows;
                merged.ReceiveShadows = first.ReceiveShadows;
                if (region.Signature[i] != sig)
                {
                    region.Signature[i] = sig;
                    merged.Clear();
                    foreach (var cell in region.Cells)
                        if (i < cell.Batches.Length && cell.Batches[i] != null) merged.Append(cell.Batches[i]);
                }
                merged.Bounds = region.Bounds;
                DrawMerged(merged, i, parts, far, images);
            }
        }

        // ------------------------------------------------------------------ B3: building LODs on the merged batches
        /// <summary>Shared LOD start distances (eye distance): staged models' lo mesh; authored parts' LOD 1 and LOD 2. Set per frame from <see cref="ModelLoDistance"/>.</summary>
        static readonly float[] StagedLodDistances = { 24f, 60f }, StagedFarDistances = { 60f }, PartLodDistances = { 24f, 60f };
        static readonly Dictionary<Mesh, Mesh[]> partLods = new Dictionary<Mesh, Mesh[]>();

        /// <summary>The shared LOD start distances from <see cref="ModelLoDistance"/> (lo at it, lod2 at 2.5 times it).</summary>
        void SetLodDistances()
        {
            StagedLodDistances[0] = ModelLoDistance; StagedLodDistances[1] = StagedFarDistances[0] = ModelLoDistance * 2.5f;
            PartLodDistances[0] = ModelLoDistance; PartLodDistances[1] = ModelLoDistance * 2.5f;
        }

        /// <summary>
        /// GPU distance LODs for a merged batch: a staged model's lo mesh (Bld_*_lo, heavy stages only) then its _lod2 (every
        /// stage, art round 2), or an authored base / defence part's art LODs (ModelLibrary.GetLod: &lt;name&gt;_lod1 / _lod2).
        /// </summary>
        void ConfigureLods(InstanceBatch merged, int i, int parts)
        {
            SetLodDistances();
            if (i >= parts)
            {
                var lo = LoMesh(i - parts);
                var lod2 = Lod2Mesh(i - parts);
                if (lo == merged.Mesh) lo = null;
                if (lod2 == merged.Mesh || lod2 == lo) lod2 = null;
                if (lo != null && lod2 != null) { merged.Lods = new[] { lo, lod2 }; merged.LodDistances = StagedLodDistances; }
                else if (lo != null) { merged.Lods = new[] { lo }; merged.LodDistances = StagedLodDistances; }
                else if (lod2 != null) { merged.Lods = new[] { lod2 }; merged.LodDistances = StagedFarDistances; }   // light stage: hi until the far band
                return;
            }
            var lods = AuthoredLods(merged.Mesh);
            if (lods != null) { merged.Lods = lods; merged.LodDistances = PartLodDistances; }
        }

        /// <summary>The authored model's lower LODs (distinct from LOD 0), or null; cached per mesh (built once per mesh).</summary>
        static Mesh[] AuthoredLods(Mesh lod0)
        {
            if (lod0 == null) return null;
            if (partLods.TryGetValue(lod0, out var cached)) return cached;
            Mesh[] result = null;
            const string Suffix = " (Blender)";   // ModelLibrary names its meshes "<model> (Blender)"
            string name = lod0.name;
            if (name != null && name.EndsWith(Suffix))
            {
                name = name.Substring(0, name.Length - Suffix.Length);
                var l1 = ModelLibrary.GetLod(name, 1);
                var l2 = ModelLibrary.GetLod(name, 2);
                if (l1 != null && l1 != lod0) result = l2 != null && l2 != l1 && l2 != lod0 ? new[] { l1, l2 } : new[] { l1 };
            }
            partLods[lod0] = result;
            return result;
        }

        /// <summary>Draw a merged batch: on the GPU path every instance picks its own LOD; otherwise staged models swap hi / lo per region.</summary>
        void DrawMerged(InstanceBatch merged, int i, int parts, bool far, WrapImages images)
        {
            if (i < parts) { merged.DrawImages(images); return; }
            if (merged.GpuPath) { SetLodDistances(); merged.DrawImages(images); return; }   // per-instance hi / lo / lod2 on the GPU
            var hi = HiMesh(i - parts);
            // the city wall's modules: a few dozen a base, never enough for the GPU path, so the whole region steps down to _lod2
            if (far && i - parts >= WallSlots && ViewLod.Valid)
            {
                var b = merged.Bounds;
                var eye = ViewLod.Eye;
                if (images.Wrap && images.Period > 0) b.center += new Vector3(images.Period * Mathf.Round((eye.x - b.center.x) / images.Period), 0, 0);
                if (b.SqrDistance(eye) > ModelLoDistance * ModelLoDistance * 6.25f && Lod2Mesh(i - parts) != null) { merged.DrawImages(images, Lod2Mesh(i - parts)); return; }
            }
            merged.DrawImages(images, far ? (LoMesh(i - parts) ?? hi) : hi);
        }

        void DisposeRegions()
        {
            foreach (var region in regions.Values)
                foreach (var b in region.Merged) b?.Dispose();
            regions.Clear();
            liveRegions.Clear();
        }
    }
}
