using System.Collections.Generic;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Battlefields
{
    /// <summary>
    /// fb/fxweak (2026-12-25): the battlefield's ground marks read on paving and at tactical zoom.
    /// - Crater marks have their own texture (a dark, broken bowl, a pale rim of pulverised ground or concrete, thrown rays
    ///   and grit), so one decal carries the whole crater, with a charred core over it. On paving (where the terrain's crater
    ///   relief does not show, the street mesh lies over it) they are pale-rimmed broken-concrete holes; on grass dark earth.
    /// - Rubble dust is a mottled, gritty patch, warm so it parts from grey paving, not a flat pale splash.
    /// - The marks (and the wreck scorch) draw just after the draped ground overlays (Geometry-5) and before units and
    ///   buildings (Geometry), pulled a little further toward the eye and lifted to the highest ground under them: a city
    ///   plaza drapes a few millimetres over the terrain and a crater's bowl sinks below it, so a mark drawn after the
    ///   overlays at its centre height lost the depth test there (the dust patch under a heap vanished on a plaza). Units and
    ///   buildings drawn after them test against the true ground depth, so nothing is painted over their feet.
    /// - A fought-over area (several wrecks, heaps and craters close together) is reported in <see cref="SmokeFields"/>:
    ///   the effects raise a lasting, high smoke column over it at operational zoom (EffectsRenderer.FieldSmoke).
    /// Off: <c>-perf-off fxweak</c> (the battlefx decals as they were).
    /// </summary>
    public sealed unsafe partial class WarzoneRenderer
    {
        const int DustQueue = (int)RenderQueue.Geometry - 4, CraterQueue = (int)RenderQueue.Geometry - 3, ScorchQueue = (int)RenderQueue.Geometry - 2;
        Material craterDecalMaterial, dustDecalMaterial;
        Texture2D craterDecalTexture, dustDecalTexture;
        bool marksReady;

        /// <summary>Fought-over areas (xyz centre on the ground, w weight: about 1 a burning hull, .35 a cold one), rebuilt with the cells.</summary>
        public readonly List<float4> SmokeFields = new List<float4>();
        readonly Dictionary<long, float3> fieldAcc = new Dictionary<long, float3>();
        const float FieldCell = 3f, FieldMin = 1.1f;

        void LoadMarks(Mesh[] meshes)
        {
            meshes[(int)Part.CraterDecal] = MeshKit.Disc;
            meshes[(int)Part.DustDecal] = MeshKit.Disc;
        }

        static Material MarkMaterial(Shader decal, string name, Texture2D tex, int queue)
        {
            var m = new Material(decal) { name = name, enableInstancing = true, renderQueue = queue };
            m.SetTexture("_MainTex", tex);
            m.SetFloat("_ViewBias", .03f);
            m.SetFloat("_ViewBiasOrtho", .0012f);
            return m;
        }

        void SetupMarks(Shader decal, Mesh quad)
        {
            if (decal == null || quad == null || PerfFlags.OffFxWeak) return;
            scorchMaterial.renderQueue = ScorchQueue;
            scorchMaterial.SetFloat("_ViewBias", .03f);
            scorchMaterial.SetFloat("_ViewBiasOrtho", .0012f);
            dustDecalTexture = DustTexture();
            dustDecalMaterial = MarkMaterial(decal, "SE rubble dust decal", dustDecalTexture, DustQueue);
            // fb/craters: the craters join the shared crater field (one merged mask, shaded into the ground once per pixel)
            craterField = CraterField.Acquire();
            if (craterField == null)
            {
                craterDecalTexture = CraterTexture();
                craterDecalMaterial = MarkMaterial(decal, "SE crater decal", craterDecalTexture, CraterQueue);
            }
            foreach (var (part, mat) in new[] { (Part.CraterDecal, craterField != null ? craterField.Ground : craterDecalMaterial), (Part.DustDecal, dustDecalMaterial) })
            {
                batches[(int)part].Dispose();
                batches[(int)part] = new InstanceBatch(craterField != null && part == Part.CraterDecal ? craterField.Quad : quad, mat, 256) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            }
            craterField?.AddSource(batches[(int)Part.CraterDecal]);
            marksReady = true;
        }

        CraterField craterField;

        /// <summary>fb/craters: brings the crater field's mask up to date before the batches draw.</summary>
        void RenderCraterField(WrapImages images)
        {
            if (craterField != null) craterField.Render(images, (x, z) => world.View.GroundHeight(x, -z));
        }

        void DisposeMarks()
        {
            if (craterField != null) { craterField.RemoveSource(batches[(int)Part.CraterDecal]); CraterField.Release(craterField); craterField = null; }
            if (craterDecalMaterial != null) Object.Destroy(craterDecalMaterial);
            if (dustDecalMaterial != null) Object.Destroy(dustDecalMaterial);
            if (craterDecalTexture != null) Object.Destroy(craterDecalTexture);
            if (dustDecalTexture != null) Object.Destroy(dustDecalTexture);
            if (brickMaterial != null) Object.Destroy(brickMaterial);
        }

        /// <summary>The height a flat mark of radius r at (x, z) is laid at: the highest drawn ground under its middle and rim.</summary>
        float MarkY(float x, float z, float r)
        {
            float y = Surface(x, z), g = Ground(x, z);
            float d = r * .6f;
            y = math.max(y, math.max(math.max(Surface(x + d, z), Surface(x - d, z)), math.max(Surface(x, z + d), Surface(x, z - d))));
            // a plaza or street drapes a few millimetres over the shared ground (RoadCurve.Height): lie on top of it
            return math.max(y, g + .007f) + .004f;
        }

        void PutMark(Part part, float3 mapPos, float mapYaw, float3 size, float4 color)
            => scratch[(int)part].Add(InstanceData.TRS(MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), size, color));

        /// <summary>A crater: the textured hole (rim, rays, grit) in the ground's tone, a charred core in it.</summary>
        void CraterMarks2(int tile)
        {
            if (craterField != null) { CraterMarks3(tile); return; }
            int k = math.min(6, (int)world.ImpactCounts[tile]);
            float cx = world.Grid.CenterX(tile), cz = world.Grid.CenterZ(tile);
            bool paved = world.IsUrban(tile);
            for (int i = 0; i < k; i++)
            {
                int at = tile * 24 + i * 4;
                float x = cx + world.Impacts[at], z = cz + world.Impacts[at + 1], r = math.max(.05f, world.Impacts[at + 2]);
                float fresh = math.saturate(world.Impacts[at + 3] / math.max(1e-4f, r * SE.Core.World.TerrainView.ImpactDepthPerRadius));
                float seed = math.frac(math.sin(tile * 12.9898f + i * 78.233f) * 43758.547f);
                float y = MarkY(x, z, r);
                float fade = .6f + .4f * fresh;
                // paving: a pale rim of pulverised concrete round a dark, broken hole; grass and soil: dark turned earth
                var tone = paved ? new float3(.7f, .66f, .6f) : new float3(.5f, .42f, .32f);
                float size = r * (paved ? 2.5f : 2.4f);
                PutMark(Part.CraterDecal, new float3(x, y, z), seed * 6.283f, new float3(size, 1f, size * (.88f + seed * .2f)), new float4(tone, (paved ? .95f : .88f) * fade));
                // the charred core: blast soot in the bottom of the hole
                PutScorch(new float3(x, y + .001f, z), seed * 4.1f + 1f, new float3(r * .72f, 1f, r * .64f), new float4(.14f, .12f, .1f, (paved ? .4f : .3f) * fade));
            }
        }

        /// <summary>
        /// fb/craters: a crater as a crater-field quad (CraterField): no colour of its own, only where it is, how big, its seed
        /// and how fresh (the server's healing). The field merges it with its neighbours and shades the ground once.
        /// </summary>
        void CraterMarks3(int tile)
        {
            int k = math.min(6, (int)world.ImpactCounts[tile]);
            float cx = world.Grid.CenterX(tile), cz = world.Grid.CenterZ(tile);
            for (int i = 0; i < k; i++)
            {
                int at = tile * 24 + i * 4;
                float x = cx + world.Impacts[at], z = cz + world.Impacts[at + 1], r = math.max(.05f, world.Impacts[at + 2]);
                float fresh = math.saturate(world.Impacts[at + 3] / math.max(1e-4f, r * SE.Core.World.TerrainView.ImpactDepthPerRadius));
                float seed = math.frac(math.sin(tile * 12.9898f + i * 78.233f) * 43758.547f);
                // the quad spans the churn, so it lies on the highest ground under it (plazas drape over the terrain)
                float y = math.max(MarkY(x, z, r), MarkY(x, z, r * 2.4f));
                float side = 2f * CraterField.Extent * r;
                PutMark(Part.CraterDecal, new float3(x, y, z), seed * 6.283f, new float3(side, 1f, side), new float4(seed, fresh, 0f, 1f));
            }
        }

        /// <summary>A heap's dust apron: the gritty warm patch (stage 0 fresh .. 2 weathered).</summary>
        void HeapDust(float x, float z, float yaw, float width, int kind, int stage)
        {
            float y = MarkY(x, z, width * .4f);
            // warm masonry dust and grit, darker than paving and paler than grass: it reads on both
            var dust = kind == 1 ? new float3(.66f, .5f, .4f) : kind == 5 ? new float3(.5f, .42f, .33f) : kind == 4 ? new float3(.44f, .39f, .33f) : new float3(.7f, .63f, .52f);
            float alpha = stage == 0 ? .92f : stage == 1 ? .82f : .66f;
            PutMark(Part.DustDecal, new float3(x, y, z), yaw, new float3(width, 1f, width * .9f), new float4(dust, alpha));
            // a darker ring of grit and small debris round the fresh heap's foot
            if (stage < 2) PutScorch(new float3(x, y - .001f, z), yaw + 1.7f, new float3(width * .72f, 1f, width * .66f), new float4(.3f, .27f, .23f, stage == 0 ? .5f : .36f));
        }

        // ------------------------------------------------------------------ field smoke

        /// <summary>How much fighting a cell's leftovers show: hulls (burning most), fresh heaps and craters.</summary>
        float FieldWeight(int tile, List<int> wreckList, List<int> heapList)
        {
            if (PerfFlags.OffFieldSmoke) return 0f;
            float w = 0f;
            if (wreckList != null)
                foreach (int i in wreckList) { var r = wrecks[i]; w += r.Burning ? 1f : r.Smoulder ? .75f : .35f; }
            if (heapList != null)
                foreach (int i in heapList) { var h = rubbleRecs[i]; if (h.Kind == 4) w += .15f; else w += DustStage(h) < 2 ? .45f : .12f; }
            if (tile < world.ImpactCounts.Length) w += world.ImpactCounts[tile] * .06f;
            return w;
        }

        /// <summary>Joins the cells' weights into fought-over areas (a few-hex grid), kept when they hold enough.</summary>
        void GatherFields()
        {
            SmokeFields.Clear();
            if (PerfFlags.OffFieldSmoke) return;
            fieldAcc.Clear();
            var g = world.Grid;
            foreach (var kv in cells)
            {
                float w = kv.Value.FieldWeight;
                if (w <= 0f) continue;
                float x = g.CenterX(kv.Key), z = g.CenterZ(kv.Key);
                long key = ((long)Mathf.FloorToInt(x / FieldCell) << 32) ^ (uint)Mathf.FloorToInt(z / FieldCell);
                fieldAcc.TryGetValue(key, out var a);
                fieldAcc[key] = a + new float3(x * w, z * w, w);
            }
            foreach (var a in fieldAcc.Values)
            {
                if (a.z < FieldMin) continue;
                float x = a.x / a.z, z = a.y / a.z;
                SmokeFields.Add(new float4(x, Ground(x, z), z, a.z));
            }
        }

        // ------------------------------------------------------------------ textures

        static float Noise2(float x, float y)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float a = Hash(ix, iy), b = Hash(ix + 1, iy), c = Hash(ix, iy + 1), d = Hash(ix + 1, iy + 1);
            return math.lerp(math.lerp(a, b, fx), math.lerp(c, d, fx), fy);
        }

        /// <summary>
        /// A shell hole seen from above, grey so the instance tints it: a dark bowl with broken, lumpy sides, a pale ragged
        /// rim of thrown ground, rays of ejecta and scattered grit fading out to the edge. rgb is shade, a coverage.
        /// </summary>
        internal static Texture2D CraterTexture()
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "SE crater decal", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + .5f) / n * 2 - 1, v = (y + .5f) / n * 2 - 1;
                    float r = math.sqrt(u * u + v * v), ang = math.atan2(v, u);
                    float wob = .025f * math.sin(ang * 3 + 1.1f) + .012f * math.sin(ang * 7 + 2.3f) + (Noise2(u * 5 + 9, v * 5 + 3) - .5f) * .07f;   // irregular, roughly round (no star lobes)
                    float bowl = .34f + wob, rim = .5f + wob * 1.2f;
                    float grain = Noise2(x * .35f, y * .35f), fine = Hash(x, y);
                    float shade, a;
                    if (r < bowl)
                    {
                        // the hole: darkest at the bottom, lumpy broken sides catching light toward the rim
                        float t = r / bowl;
                        shade = math.lerp(.36f, .58f, t * t) * (.84f + grain * .32f);
                        a = 1f;
                    }
                    else if (r < rim)
                    {
                        // the lip: thrown ground and pulverised surface, pale and broken
                        float t = (r - bowl) / (rim - bowl);
                        shade = math.lerp(.7f, .86f, math.sin(t * 3.1416f)) * (.86f + grain * .2f);
                        a = .9f;
                    }
                    else
                    {
                        // ejecta: rays thrown out from the hole and grit scattered between them, thinning to the edge
                        float t = math.saturate((r - rim) / (1f - rim));
                        float rays = math.pow(math.max(0f, math.sin(ang * 7 + 0.6f) * .5f + math.sin(ang * 11 + 2.1f) * .5f), 3f);
                        float speck = fine > .965f ? 1f : 0f;
                        float cover = math.max(rays * (1 - t) * .7f, speck * (1 - t) * .6f);
                        cover = math.max(cover, math.saturate(1 - t * 2.4f) * .6f * (.6f + grain * .6f));
                        shade = (speck > 0 ? .5f : .66f) * (.84f + grain * .3f);
                        a = cover * math.saturate((1f - r) * 6f);
                    }
                    byte s = (byte)(255 * math.saturate(shade));
                    px[y * n + x] = new Color32(s, s, s, (byte)(255 * math.saturate(a)));
                }
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }

        /// <summary>A dust-and-grit apron: a mottled patch with a broken edge and dark specks of debris (rgb shade, a coverage).</summary>
        internal static Texture2D DustTexture()
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "SE rubble dust", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + .5f) / n * 2 - 1, v = (y + .5f) / n * 2 - 1;
                    float r = math.sqrt(u * u + v * v);
                    float big = Noise2(u * 3 + 5, v * 3 + 1), mid = Noise2(u * 8 + 2, v * 8 + 7), grain = Noise2(x * .5f, y * .5f);
                    float edge = .72f + (big - .5f) * .38f + (mid - .5f) * .14f;
                    float a = math.saturate((edge - r) / .18f);
                    a *= .7f + .3f * mid;
                    float shade = (.78f + big * .2f) * (.86f + grain * .2f);
                    float fine = Hash(x + 311, y + 17);
                    if (fine > .97f && r < edge) { shade *= .6f; a = math.max(a, .75f * math.saturate((edge - r) / .1f)); }   // grit and small debris
                    byte s = (byte)(255 * math.saturate(shade));
                    px[y * n + x] = new Color32(s, s, s, (byte)(255 * math.saturate(a)));
                }
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }
    }
}
