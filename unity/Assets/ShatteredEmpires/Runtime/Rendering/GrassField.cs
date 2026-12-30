using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// fb/grassgpu (2026-12-29, user: "Would it be possible to make a shader for the grass so that we can have good looking,
    /// thick, and performant grass across the world at combat view?"). A GPU blade field in place of the instanced tuft cards:
    /// - the grass map: the terrain chunk meshes around the view rasterised from above (height, normal, palette, biome, wood)
    ///   with the roads, base yards, rivers and worn lanes in a mask (SE/GrassMap), redrawn when the view moves on or the
    ///   ground changes;
    /// - each frame a quadtree (a Burst job) cuts the visible ground into tiles of 16 x 16 candidates whose lattice step follows the
    ///   pixel footprint, and GrassField.compute turns every candidate into a blade (or nothing): placement and colour from
    ///   the same fields the terrain paints its grass with, so near blades, mid-distance clumps and the terrain's sward match;
    ///   blades thin out with distance by shrinking into the ground (each lattice point's persistence), then fade into the
    ///   terrain by the end of the combat zoom. Nothing is stored per blade; the same ground always grows the same grass;
    /// - one indirect draw per level of detail (4, 2 and 1 segment blades, SE/GrassBlade);
    /// - a trample buffer around the view: troops and vehicles (UnitRenderer.GrassTrample.cs) press the grass flat and it
    ///   springs back over several seconds; hulls in the woods push it aside (_SE_Pushers); the Blight's rot lies flat.
    /// Cost follows the screen area grass covers (blade spacing is set in pixels, Density scales it), and nothing runs past
    /// the combat zoom. Off: -perf-off grassgpu (the old cards), grasstrample (no trampling).
    /// </summary>
    public sealed class GrassField : IDisposable
    {
        public const int MapRes = 1024;
        const int TrampleRes = 1024;
        const float TrampleSize = 32f;
        const float BaseStep = .0032f;     // the finest lattice step (8 cm)
        const int TopLevel = 7;            // coarsest tile level (16 x 16 candidates 1.6 world units apart)
        const int MaxTiles = 65535;
        const int MaxStamps = 2048;
        const int MaxLanes = 8192;
        // a full list drops the blades of the tiles after it (a hard edge across the field), so the spacing opens up before
        // that: Budget blades at most over a view full of grass (Begin), and Squeeze when a count still comes near its cap
        static readonly int[] Caps = { 786432, 786432, 393216 };
        const float Budget = 600000f;
        float squeeze = 1f;
        /// <summary>Blade spacing in pixels this frame, after the budget and the squeeze (diagnostics).</summary>
        public float SpacingPx { get; private set; }
        static readonly int[] Segments = { 4, 2, 1 };

        [StructLayout(LayoutKind.Sequential)] public struct Tile { public int I, J, Level, Pad; }
        [StructLayout(LayoutKind.Sequential)] struct Lane { public Vector4 AB, Info; }
        [StructLayout(LayoutKind.Sequential)] struct Stamp { public Vector4 A, B; }

        static bool probed, supported;
        static ComputeShader cs;
        static Shader bladeShader, mapShader;

        /// <summary>The blade field can run here (compute, indirect draws, its shaders) and is not switched off.</summary>
        public static bool Supported
        {
            get
            {
                if (probed) return supported;
                probed = true;
                if (PerfFlags.OffGrassGpu || !SystemInfo.supportsComputeShaders || GraphicsBuffer.IndirectDrawIndexedArgs.size != 20) return supported = false;
                cs = Resources.Load<ComputeShader>("Shaders/GrassField");
                bladeShader = Resources.Load<Shader>("Shaders/GrassBlade");
                mapShader = Resources.Load<Shader>("Shaders/GrassMap");
                if (cs == null || bladeShader == null || mapShader == null || !bladeShader.isSupported || !mapShader.isSupported)
                { Debug.LogWarning("Shattered Empires: GPU grass shaders missing or unsupported; the old grass cards draw instead"); return supported = false; }
                foreach (var k in new[] { "Clear", "Generate", "Finalize", "TrampleDecay", "TrampleStamp", "HeightRange" })
                    if (!cs.HasKernel(k) || !cs.IsSupported(cs.FindKernel(k))) { Debug.LogWarning("Shattered Empires: GrassField kernel " + k + " unsupported"); return supported = false; }
                if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat)) return supported = false;
                return supported = true;
            }
        }

        // ---- settings (GameBootstrap.GrassField.cs)
        /// <summary>Blade density (graphics setting, .25-1.5): blades per screen area.</summary>
        public float Density = 1f;
        public int Season, Look;
        public bool Flowers = true;
        /// <summary>The grass ends between these logical (zoom) distances from the eye; the terrain's sward carries on.</summary>
        public float FadeStart = 15f, FadeEnd = 24f;
        /// <summary>Diagnostics: no blades this frame (the feedback shots' on/off frame-rate A/B).</summary>
        public bool Hidden;
        /// <summary>Blade spacing in pixels at density 1.</summary>
        public float PixelSpacing = 2.4f;
        public float BladeHeight = .020f, WidthPerSpacing = .80f, MinWidth = .0018f, Lean = .16f;
        public float Translucency = .55f, RootShade = .32f, FaceCamera = .25f, NormalBlend = .22f;
        public float SpringBack = 5f;   // seconds per e-fold of the trample's recovery
        /// <summary>Toward the sun (Unity space): the tussocks are lit on their sunward flank.</summary>
        public Vector3 SunDir = new Vector3(.3f, .8f, .3f);
        const float TussockCell = .07f;

        // ---- diagnostics
        public bool Active { get; private set; }
        public int TilesLast { get; private set; }
        public int[] Counts { get; } = new int[3];
        /// <summary>With <see cref="Diag"/>: candidates, off the map, faded, outside the view, no grass, too short, drawn (read back now and then).</summary>
        public bool Diag;
        /// <summary>-grass-debug: trampled blades drawn magenta.</summary>
        public bool DebugTrample;
        /// <summary>-grass-debug-snow: blades coloured by the snow weights (r biome snow, g its lie, b weather snow).</summary>
        public bool DebugSnow;
        public int StampsLast { get; private set; }
        /// <summary>Main-thread ms the tile quadtree took (smoothed).</summary>
        public float MsTiles { get; private set; }
        public int[] Stats { get; } = new int[7];
        public int[] TilesByLevel { get; } = new int[TopLevel + 1];
        public float MapSize => mapSize;
        public Vector4 Rect => new Vector4(mapMin.x, mapMin.y, mapMin.x + mapSize, mapMin.y + mapSize);
        public int MapRenders { get; private set; }

        Material bladeMat, mapMat;
        RenderTexture mapA, mapB, mapC, mapM, mapDepth;
        GraphicsBuffer blades, args, tiles, lanes, stamps, trampleA, trampleB, counts, heightRange;
        bool trampleFlip;
        Vector2 trampleMin; bool trampleValid;
        readonly Mesh[] meshes = new Mesh[3];
        readonly MaterialPropertyBlock[] blocks = { new MaterialPropertyBlock(), new MaterialPropertyBlock(), new MaterialPropertyBlock() };
        readonly CommandBuffer cmd = new CommandBuffer { name = "SE grass map" };
        readonly Plane[] planes = new Plane[6];
        readonly Vector4[] planeVectors = new Vector4[6];
        readonly Vector4[] lodArgs = new Vector4[3];
        readonly Lane[] laneList = new Lane[MaxLanes];
        readonly Stamp[] stampList = new Stamp[MaxStamps];
        readonly Vector4[] noPushers = new Vector4[16];
        int tileCount, laneCount, stampCount;
        int kClear, kGenerate, kFinalize, kDecay, kStamp, kRange;
        bool ready, failed;
        // the view
        Vector2 mapMin; float mapSize;
        Vector2 wantMin; float wantSize;
        float yLo, yHi;
        Vector3 camPos; float eyeOffset, lodK, step; int wrapCells;
        float period; bool wrap;
        int mapVersion = int.MinValue; float mapAge = 99f;
        int frame;
        // the ground's height range over the map square in 32 x 32 cells (reduced from the map on the GPU and read back once
        // a redraw; lo > hi: no ground there): the tiles' bounds, and no tiles over the sea
        const int HGrid = 32;
        NativeArray<float2> hRange;
        NativeArray<Tile> tileOut;
        NativeArray<int> tileStats;
        bool hValid;

        static readonly int MapAId = Shader.PropertyToID("_MapA"), MapBId = Shader.PropertyToID("_MapB"), MapCId = Shader.PropertyToID("_MapC"), MapMId = Shader.PropertyToID("_MapM");
        static readonly int ArgsId = Shader.PropertyToID("_Args"), BladesId = Shader.PropertyToID("_Blades"), TilesId = Shader.PropertyToID("_Tiles");
        static readonly int LodArgsId = Shader.PropertyToID("_LodArgs"), CapsId = Shader.PropertyToID("_Caps"), BasesId = Shader.PropertyToID("_Bases");
        static readonly int CamId = Shader.PropertyToID("_Cam"), PlanesId = Shader.PropertyToID("_Planes"), LodId = Shader.PropertyToID("_Lod"), FadeId = Shader.PropertyToID("_Fade");
        static readonly int LodSplitId = Shader.PropertyToID("_LodSplit"), MapId = Shader.PropertyToID("_Map"), ShapeId = Shader.PropertyToID("_Shape"), WindId = Shader.PropertyToID("_Wind");
        static readonly int ClockId = Shader.PropertyToID("_Clock"), LookId = Shader.PropertyToID("_Look"), MasksId = Shader.PropertyToID("_Masks"), PeriodId = Shader.PropertyToID("_Period");
        static readonly int BlightParamsId = Shader.PropertyToID("_BlightParams"), TrampleWinId = Shader.PropertyToID("_TrampleWin"), PushersId = Shader.PropertyToID("_Pushers"), PusherCountId = Shader.PropertyToID("_PusherCount");
        static readonly int HRangeId = Shader.PropertyToID("_HRange");
        static readonly int WxPrevId = Shader.PropertyToID("_SE_WxPrev"), WxNextId = Shader.PropertyToID("_SE_WxNext"), WxPrev2Id = Shader.PropertyToID("_SE_WxPrev2"), WxNext2Id = Shader.PropertyToID("_SE_WxNext2");
        static readonly int WxParamsId = Shader.PropertyToID("_SE_WxParams"), WxScaleId = Shader.PropertyToID("_SE_WxScale"), WxAdvectId = Shader.PropertyToID("_SE_WxAdvect");
        static readonly int CountsId = Shader.PropertyToID("_Counts"), DiagId = Shader.PropertyToID("_Diag"), SunId = Shader.PropertyToID("_Sun"), TussockId = Shader.PropertyToID("_Tussock");
        static readonly int ShiftId = Shader.PropertyToID("_Shift"), ClumpId = Shader.PropertyToID("_Clump"), MapResId = Shader.PropertyToID("_MapRes");
        static readonly int TrampleInId = Shader.PropertyToID("_TrampleIn"), TrampleOutId = Shader.PropertyToID("_TrampleOut"), StampsId = Shader.PropertyToID("_Stamps");
        static readonly int GroundNoiseId = Shader.PropertyToID("_GroundNoise"), GroundDetailId = Shader.PropertyToID("_GroundDetail");
        static readonly int FrontTexId = Shader.PropertyToID("_SE_FrontTex"), FrontRectId = Shader.PropertyToID("_SE_FrontRect"), FrontInfoId = Shader.PropertyToID("_SE_FrontInfo");   // fb/firelook
        static readonly int FireTexId = Shader.PropertyToID("_SE_FireTex"), GroundTexId = Shader.PropertyToID("_SE_GroundTex"), DamageTexId = Shader.PropertyToID("_SE_DamageTex");
        static readonly int BaseGroundTexId = Shader.PropertyToID("_SE_BaseGroundTex"), BlightTexId = Shader.PropertyToID("_SE_BlightTex"), ReliefTexId = Shader.PropertyToID("_SE_ReliefTex");
        static readonly int SEWindId = Shader.PropertyToID("_SE_Wind"), SEFogParamsId = Shader.PropertyToID("_SE_FogParams"), SEDamageOnId = Shader.PropertyToID("_SE_DamageOn");
        static readonly int SETerritoryParamsId = Shader.PropertyToID("_SE_TerritoryParams"), SEBlightParamsId = Shader.PropertyToID("_SE_BlightParams"), SEReliefParamsId = Shader.PropertyToID("_SE_ReliefParams");
        static readonly int MapRectId = Shader.PropertyToID("_SE_GrassMapRect"), MapDepthId = Shader.PropertyToID("_SE_GrassMapDepth"), MaskValueId = Shader.PropertyToID("_SE_GrassMaskValue"), LanesId = Shader.PropertyToID("_SE_GrassLanes");
        static readonly int SEBladesId = Shader.PropertyToID("_SE_Blades"), BladeListId = Shader.PropertyToID("_SE_BladeList"), BladeLookId = Shader.PropertyToID("_SE_BladeLook");
        static readonly int GrassGlobalId = Shader.PropertyToID("_SE_GrassField"), GrassRectId = Shader.PropertyToID("_SE_GrassRect"), GrassHeightId = Shader.PropertyToID("_SE_GrassHeight");

        bool Ensure()
        {
            if (ready) return true;
            if (failed || !Supported) return false;
            try
            {
                kClear = cs.FindKernel("Clear"); kGenerate = cs.FindKernel("Generate"); kFinalize = cs.FindKernel("Finalize");
                kDecay = cs.FindKernel("TrampleDecay"); kStamp = cs.FindKernel("TrampleStamp"); kRange = cs.FindKernel("HeightRange");
                bladeMat = new Material(bladeShader) { name = "SE grass blades", hideFlags = HideFlags.DontSave, enableInstancing = false };
                mapMat = new Material(mapShader) { name = "SE grass map", hideFlags = HideFlags.DontSave };
                mapA = MakeMap(RenderTextureFormat.ARGBFloat, "SE grass map height"); mapA.filterMode = FilterMode.Point;
                mapB = MakeMap(RenderTextureFormat.ARGB32, "SE grass map palette");
                mapC = MakeMap(RenderTextureFormat.ARGB32, "SE grass map biome");
                mapM = MakeMap(RenderTextureFormat.ARGB32, "SE grass map mask");
                mapDepth = new RenderTexture(MapRes, MapRes, 24, RenderTextureFormat.Depth) { name = "SE grass map depth" };
                mapDepth.Create();
                int total = Caps[0] + Caps[1] + Caps[2];
                blades = new GraphicsBuffer(GraphicsBuffer.Target.Structured, total, 32) { name = "SE grass blades" };
                args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 15, 4) { name = "SE grass args" };
                counts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 12, 4) { name = "SE grass counts" };
                counts.SetData(new uint[12]);
                tiles = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxTiles, Marshal.SizeOf<Tile>()) { name = "SE grass tiles" };
                lanes = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxLanes, Marshal.SizeOf<Lane>()) { name = "SE grass lanes" };
                stamps = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxStamps, Marshal.SizeOf<Stamp>()) { name = "SE grass stamps" };
                trampleA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, TrampleRes * TrampleRes, 4) { name = "SE grass trample A" };
                trampleB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, TrampleRes * TrampleRes, 4) { name = "SE grass trample B" };
                trampleA.SetData(new uint[TrampleRes * TrampleRes]); trampleB.SetData(new uint[TrampleRes * TrampleRes]);
                heightRange = new GraphicsBuffer(GraphicsBuffer.Target.Structured, HGrid * HGrid, 8) { name = "SE grass height range" };
                hRange = new NativeArray<float2>(HGrid * HGrid, Allocator.Persistent);
                tileOut = new NativeArray<Tile>(MaxTiles, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                tileStats = new NativeArray<int>(TopLevel + 2, Allocator.Persistent);
                for (int k = 0; k < 3; k++)
                {
                    meshes[k] = BladeMesh(Segments[k]);
                    lodArgs[k] = new Vector4(meshes[k].GetIndexCount(0), meshes[k].GetIndexStart(0), meshes[k].GetBaseVertex(0), 0);
                }
                ready = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Shattered Empires: GPU grass failed to start (" + e.Message + ")");
                failed = true; Release();
            }
            return ready;
        }

        static RenderTexture MakeMap(RenderTextureFormat f, string name)
        {
            var rt = new RenderTexture(MapRes, MapRes, 0, f, RenderTextureReadWrite.Linear)
            { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false };
            rt.Create();
            return rt;
        }

        /// <summary>The blade mesh: vertices (side, height along the blade); rows of two and a pointed tip.</summary>
        static Mesh BladeMesh(int segments)
        {
            float[] rows = segments == 4 ? new[] { 0f, .33f, .60f, .82f } : segments == 2 ? new[] { 0f, .5f } : new[] { 0f };
            var v = new List<Vector3>();
            foreach (float t in rows) { v.Add(new Vector3(-1, t, 0)); v.Add(new Vector3(1, t, 0)); }
            v.Add(new Vector3(0, 1, 0));
            var idx = new List<int>();
            for (int r = 0; r + 1 < rows.Length; r++)
            {
                int a = r * 2;
                idx.AddRange(new[] { a, a + 1, a + 3, a, a + 3, a + 2 });
            }
            int last = (rows.Length - 1) * 2, tip = v.Count - 1;
            idx.AddRange(new[] { last, last + 1, tip });
            var m = new Mesh { name = "SE grass blade " + segments };
            m.SetVertices(v);
            m.SetIndices(idx, MeshTopology.Triangles, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            m.UploadMeshData(true);
            return m;
        }

        /// <summary>
        /// Begin a frame: the square of ground the grass covers (the view's footprint out to <see cref="FadeEnd"/>), the
        /// lattice and level-of-detail scale. False: no grass this frame (zoomed out, or unsupported); the terrain is told.
        /// </summary>
        public bool Begin(Camera cam, float logicalEyeOffset, float zoomDistance, float groundY, float worldPeriod, bool worldWrap)
        {
            Active = false;
            if (Hidden || cam == null || zoomDistance > FadeEnd + 1f || !Ensure()) { Shader.SetGlobalVector(GrassGlobalId, Vector4.zero); return false; }
            camPos = cam.transform.position; eyeOffset = Mathf.Max(0f, logicalEyeOffset);
            period = worldPeriod; wrap = worldWrap && worldPeriod > 1f;
            float reach = FadeEnd + eyeOffset;   // the real distance at which the grass has gone
            Vector2 mn = new Vector2(float.MaxValue, float.MaxValue), mx = new Vector2(float.MinValue, float.MinValue);
            float planeY = groundY;   // the ground under the view's focus
            for (int k = 0; k < 5; k++)
            {
                var vp = k == 4 ? new Vector3(.5f, .5f, 0) : new Vector3(k & 1, k >> 1, 0);
                var ray = cam.ViewportPointToRay(vp);
                float t = ray.direction.y < -1e-3f ? (planeY - ray.origin.y) / ray.direction.y : reach;
                t = Mathf.Clamp(t, 0f, reach);
                var p = ray.origin + ray.direction * t;
                mn = Vector2.Min(mn, new Vector2(p.x, p.z)); mx = Vector2.Max(mx, new Vector2(p.x, p.z));
            }
            // and never further than the grass reaches
            var c2 = new Vector2(camPos.x, camPos.z);
            mn = Vector2.Max(mn, c2 - Vector2.one * reach); mx = Vector2.Min(mx, c2 + Vector2.one * reach);
            float need = Mathf.Max(mx.x - mn.x, mx.y - mn.y) * 1.15f + 1f;
            wantSize = Mathf.Clamp(Mathf.Ceil(need / 8f) * 8f, 8f, 64f);
            float snap = wantSize / 16f;
            var mid = (mn + mx) * .5f;
            wantMin = new Vector2(Mathf.Round(mid.x / snap) * snap, Mathf.Round(mid.y / snap) * snap) - Vector2.one * (wantSize * .5f);
            // the lattice: a whole number of top-level cells per world period, so the field repeats exactly across the wrap seam
            if (wrap)
            {
                int unit = 1 << TopLevel;
                wrapCells = Mathf.Max(unit, Mathf.RoundToInt(period / BaseStep / unit) * unit);
                step = period / wrapCells;
            }
            else { wrapCells = 0; step = BaseStep; }
            float fovTan = Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) * 2f;
            float spacingPx = PixelSpacing / Mathf.Sqrt(Mathf.Clamp(Density, .25f, 1.5f));
            // the ground lies at a slant to the view, so its blades stand closer than the spacing up the screen
            float slant = Mathf.Clamp(-cam.transform.forward.y, .35f, 1f);
            spacingPx = Mathf.Max(spacingPx, Mathf.Sqrt((float)cam.pixelWidth * cam.pixelHeight / (Budget * slant))) * squeeze;
            SpacingPx = spacingPx;
            lodK = fovTan / Mathf.Max(64f, cam.pixelHeight) * spacingPx / step;
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            for (int i = 0; i < 6; i++) planeVectors[i] = new Vector4(planes[i].normal.x, planes[i].normal.y, planes[i].normal.z, planes[i].distance);
            Active = true;
            return true;
        }

        /// <summary>Does the grass map need drawing again? (the square moved or resized, the ground changed, or every few seconds)</summary>
        public bool MapNeeded(int groundVersion, float dt)
        {
            mapAge += dt;
            bool moved = wantMin != mapMin || !Mathf.Approximately(wantSize, mapSize);
            return moved || groundVersion != mapVersion || mapAge > 30f;
        }

        // ---- drawing the grass map (TerrainRenderer.GrassField.cs, CityRenderer.GrassMask.cs, GameBootstrap.GrassField.cs)
        public float MapMinX => wantMin.x;
        public float MapMinZ => wantMin.y;
        public float MapMaxX => wantMin.x + wantSize;
        public float MapMaxZ => wantMin.y + wantSize;

        public void BeginMap(int groundVersion, float heightLo, float heightHi)
        {
            mapMin = wantMin; mapSize = wantSize; mapVersion = groundVersion; mapAge = 0f;
            yLo = heightLo; yHi = Mathf.Max(heightHi, heightLo + .5f);
            cmd.Clear();
            cmd.SetRenderTarget(new RenderTargetIdentifier[] { mapA, mapB, mapC }, mapDepth);
            cmd.ClearRenderTarget(true, true, Color.clear);
            cmd.SetGlobalVector(MapRectId, new Vector4(mapMin.x, mapMin.y, 1f / mapSize, SystemInfo.graphicsUVStartsAtTop ? -1f : 1f));
            laneCount = 0;
            MapRenders++;
            hValid = false;   // until the new map's height range is read back: the whole map's range
        }

        /// <summary>A terrain chunk mesh (chunk-local vertices, drawn at x offset <paramref name="offsetX"/>).</summary>
        public void MapTerrain(Mesh mesh, float offsetX)
        {
            if (mesh == null) return;
            cmd.SetGlobalVector(MapDepthId, new Vector4(yLo - 1f, 1f / (yHi - yLo + 2f), offsetX, 0));
            cmd.DrawMesh(mesh, Matrix4x4.identity, mapMat, 0, 0);
        }

        public void BeginMask()
        {
            cmd.SetRenderTarget(mapM);
            cmd.ClearRenderTarget(false, true, Color.clear);
        }

        /// <summary>A mesh whose footprint carries no grass (roads, yards, river ribbons): r = 1.</summary>
        public void MapMask(Mesh mesh, float offsetX)
        {
            if (mesh == null) return;
            cmd.SetGlobalVector(MapDepthId, new Vector4(yLo - 1f, 1f / (yHi - yLo + 2f), offsetX, 0));
            cmd.SetGlobalVector(MaskValueId, new Vector4(1, 0, 0, 0));
            for (int s = 0; s < mesh.subMeshCount; s++) cmd.DrawMesh(mesh, Matrix4x4.identity, mapMat, s, 1);
        }

        /// <summary>A worn lane (Unity xz ends): trodden away (no grass in its core) or only flattened.</summary>
        public void MapLane(Vector2 a, Vector2 b, float halfWidth, bool troddenAway, float flatten)
        {
            if (laneCount >= MaxLanes) return;
            laneList[laneCount++] = new Lane { AB = new Vector4(a.x, a.y, b.x, b.y), Info = new Vector4(halfWidth, troddenAway ? 1 : 0, flatten, 0) };
        }

        /// <summary>A piece of a worn track (Unity xz ends) of a drawn ribbon's full width: its ruts worn bare by <paramref name="bare"/>,
        /// from level 2 to 3 its whole width, the grass between and beside them flattened.</summary>
        public void MapTrack(Vector2 a, Vector2 b, float width, float bare, float flatten, float level)
        {
            if (laneCount >= MaxLanes) return;
            laneList[laneCount++] = new Lane { AB = new Vector4(a.x, a.y, b.x, b.y), Info = new Vector4(width * .5f, bare, flatten, Mathf.Max(1f, level)) };
        }

        public void EndMap()
        {
            if (laneCount > 0)
            {
                lanes.SetData(laneList, 0, 0, laneCount);
                mapMat.SetBuffer(LanesId, lanes);
                cmd.DrawProcedural(Matrix4x4.identity, mapMat, 2, MeshTopology.Triangles, 6, laneCount);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Clear();
            // the height range per cell, for the tiles' bounds (read back a frame or two later)
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                cs.SetTexture(kRange, MapAId, mapA);
                cs.SetBuffer(kRange, HRangeId, heightRange);
                cs.Dispatch(kRange, HGrid, HGrid, 1);
                int serial = MapRenders;
                AsyncGPUReadback.Request(heightRange, r =>
                {
                    if (r.hasError || !ready || serial != MapRenders || !hRange.IsCreated) return;
                    r.GetData<float2>().CopyTo(hRange);
                    hValid = true;
                });
            }
        }

        /// <summary>This frame's trample stamps (UnitRenderer.GrassTrample.cs): a = Unity xz centre, radius, strength; b = axis xz, half length, push.</summary>
        public void SetStamps(Vector4[] a, Vector4[] b, int count)
        {
            stampCount = Mathf.Min(count, MaxStamps);
            for (int i = 0; i < stampCount; i++) stampList[i] = new Stamp { A = a[i], B = b[i] };
        }

        /// <summary>Generate the blades for this frame (after <see cref="Begin"/> and any map drawing).</summary>
        public void Generate(float time, float gameDt, Vector4[] pushers, int pusherCount)
        {
            if (!Active || mapSize <= 0f) return;
            frame++;
            // ---- trample: scroll and spring back, then this frame's stamps
            bool trample = !PerfFlags.OffGrassTrample;
            StampsLast = stampCount;
            float texel = TrampleSize / TrampleRes;
            var centre = mapMin + Vector2.one * (mapSize * .5f);
            var tMin = new Vector2(Mathf.Floor((centre.x - TrampleSize * .5f) / texel) * texel, Mathf.Floor((centre.y - TrampleSize * .5f) / texel) * texel);
            var tIn = trampleFlip ? trampleB : trampleA;
            var tOut = trampleFlip ? trampleA : trampleB;
            if (trample)
            {
                int sx = trampleValid ? Mathf.RoundToInt((tMin.x - trampleMin.x) / texel) : TrampleRes * 4;
                int sz = trampleValid ? Mathf.RoundToInt((tMin.y - trampleMin.y) / texel) : TrampleRes * 4;
                trampleMin = tMin; trampleValid = true;
                cs.SetVector(TrampleWinId, new Vector4(tMin.x, tMin.y, texel, TrampleRes));
                cs.SetVector(ShiftId, new Vector4(sx, sz, Mathf.Exp(-Mathf.Max(0f, gameDt) / Mathf.Max(.1f, SpringBack)), 0));
                cs.SetBuffer(kDecay, TrampleInId, tIn);
                cs.SetBuffer(kDecay, TrampleOutId, tOut);
                cs.Dispatch(kDecay, TrampleRes / 8, TrampleRes / 8, 1);
                if (stampCount > 0)
                {
                    stamps.SetData(stampList, 0, 0, stampCount);
                    cs.SetBuffer(kStamp, StampsId, stamps);
                    cs.SetBuffer(kStamp, TrampleOutId, tOut);
                    cs.Dispatch(kStamp, stampCount, 1, 1);
                }
                trampleFlip = !trampleFlip;
            }
            stampCount = 0;

            // ---- tiles
            long tick = System.Diagnostics.Stopwatch.GetTimestamp();
            BuildTiles();
            MsTiles = Mathf.Lerp(MsTiles, (float)((System.Diagnostics.Stopwatch.GetTimestamp() - tick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency), .1f);
            TilesLast = tileCount;
            cs.SetVectorArray(LodArgsId, lodArgs);
            cs.SetVector(CapsId, new Vector4(Caps[0], Caps[1], Caps[2], 0));
            cs.SetVector(BasesId, new Vector4(0, Caps[0], Caps[0] + Caps[1], 0));
            cs.SetFloat(DiagId, DebugSnow ? 3f : DebugTrample ? 2f : Diag ? 1f : 0f);
            cs.SetBuffer(kClear, ArgsId, args);
            cs.SetBuffer(kClear, CountsId, counts);
            cs.Dispatch(kClear, 1, 1, 1);
            if (tileCount > 0)
            {
                tiles.SetData(tileOut, 0, 0, tileCount);
                cs.SetBuffer(kGenerate, ArgsId, args);
                cs.SetBuffer(kGenerate, BladesId, blades);
                cs.SetBuffer(kGenerate, TilesId, tiles);
                cs.SetBuffer(kGenerate, CountsId, counts);
                cs.SetTexture(kGenerate, MapAId, mapA); cs.SetTexture(kGenerate, MapBId, mapB);
                cs.SetTexture(kGenerate, MapCId, mapC); cs.SetTexture(kGenerate, MapMId, mapM);
                var terrain = RenderResources.Terrain;
                cs.SetTexture(kGenerate, GroundNoiseId, Tex(terrain != null ? terrain.GetTexture(GroundNoiseId) : null, Texture2D.grayTexture));
                cs.SetTexture(kGenerate, GroundDetailId, Tex(terrain != null ? terrain.GetTexture(GroundDetailId) : null, Texture2D.grayTexture));
                cs.SetTexture(kGenerate, FireTexId, Tex(Shader.GetGlobalTexture(FireTexId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, FrontTexId, Tex(Shader.GetGlobalTexture(FrontTexId), Texture2D.blackTexture)); cs.SetVector(FrontRectId, Shader.GetGlobalVector(FrontRectId)); cs.SetVector(FrontInfoId, Shader.GetGlobalVector(FrontInfoId));   // fb/firelook: no blades behind the fire front or in its flames (its arrival field)
                cs.SetTexture(kGenerate, GroundTexId, Tex(Shader.GetGlobalTexture(GroundTexId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, DamageTexId, Tex(Shader.GetGlobalTexture(DamageTexId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, BaseGroundTexId, Tex(Shader.GetGlobalTexture(BaseGroundTexId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, BlightTexId, Tex(Shader.GetGlobalTexture(BlightTexId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, ReliefTexId, Tex(Shader.GetGlobalTexture(ReliefTexId), Texture2D.blackTexture));
                // the weather's lying snow (WeatherField.cs); off (z 0) until a weather field is set
                var wxPrev2 = Shader.GetGlobalTexture(WxPrev2Id);
                cs.SetTexture(kGenerate, WxPrevId, Tex(Shader.GetGlobalTexture(WxPrevId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, WxNextId, Tex(Shader.GetGlobalTexture(WxNextId), Texture2D.blackTexture));
                cs.SetTexture(kGenerate, WxPrev2Id, Tex(wxPrev2, Texture2D.blackTexture));
                cs.SetTexture(kGenerate, WxNext2Id, Tex(Shader.GetGlobalTexture(WxNext2Id), Texture2D.blackTexture));
                cs.SetVector(WxParamsId, wxPrev2 != null ? Shader.GetGlobalVector(WxParamsId) : Vector4.zero);
                cs.SetVector(WxScaleId, Shader.GetGlobalVector(WxScaleId));
                cs.SetVector(WxAdvectId, Shader.GetGlobalVector(WxAdvectId));
                cs.SetBuffer(kGenerate, TrampleInId, trample ? (trampleFlip ? trampleB : trampleA) : tIn);
                cs.SetVector(CamId, new Vector4(camPos.x, camPos.y, camPos.z, eyeOffset));
                cs.SetVectorArray(PlanesId, planeVectors);
                cs.SetVector(LodId, new Vector4(lodK, step, wrapCells, TopLevel));
                cs.SetVector(FadeId, new Vector4(3.4f, 4.4f, FadeStart, FadeEnd));
                cs.SetVector(LodSplitId, new Vector4(1.0f, 2.3f, 0, 0));
                cs.SetVector(MapId, new Vector4(mapMin.x, mapMin.y, 1f / mapSize, mapSize));
                cs.SetVector(MapResId, new Vector4(MapRes, 0, 0, 0));
                cs.SetVector(ShapeId, new Vector4(BladeHeight, WidthPerSpacing, MinWidth, Lean));
                cs.SetVector(WindId, Shader.GetGlobalVector(SEWindId));
                cs.SetVector(ClockId, new Vector4(time, gameDt, 0, 0));
                cs.SetVector(LookId, new Vector4(Season, Look, terrain != null && terrain.HasProperty("_Foliage2Ground") ? terrain.GetFloat("_Foliage2Ground") : 0f, Flowers ? 1 : 0));
                var fog = Shader.GetGlobalVector(SEFogParamsId);
                var blight = Shader.GetGlobalVector(SEBlightParamsId);
                var relief = Shader.GetGlobalVector(SEReliefParamsId);
                cs.SetVector(MasksId, new Vector4(Shader.GetGlobalFloat(SEDamageOnId), Shader.GetGlobalVector(SETerritoryParamsId).x, blight.x, relief.x > .5f ? relief.w : 0f));
                cs.SetVector(PeriodId, new Vector4(fog.x, fog.y, 0, 0));
                cs.SetVector(BlightParamsId, blight);
                cs.SetVector(TrampleWinId, trample ? new Vector4(tMin.x, tMin.y, texel, TrampleRes) : Vector4.zero);
                cs.SetVectorArray(PushersId, pushers != null && pushers.Length >= 16 ? pushers : noPushers);
                cs.SetFloat(PusherCountId, pushers != null ? Mathf.Min(16, pusherCount) : 0);
                int cells = wrap ? Mathf.Max(1, Mathf.RoundToInt(period / .014f)) : 0;
                cs.SetVector(ClumpId, new Vector4(wrap ? period / cells : .014f, cells, 0, 0));
                int tCells = wrap ? Mathf.Max(1, Mathf.RoundToInt(period / TussockCell)) : 0;
                var sun = SunDir.sqrMagnitude > 1e-6f ? SunDir.normalized : Vector3.up;
                cs.SetVector(SunId, new Vector4(sun.x, sun.y, sun.z, wrap ? period / tCells : TussockCell));
                cs.SetVector(TussockId, new Vector4(tCells, 0, 0, 0));
                cs.Dispatch(kGenerate, tileCount, 1, 1);
            }
            cs.SetBuffer(kFinalize, ArgsId, args);
            cs.SetBuffer(kFinalize, CountsId, counts);
            cs.SetVector(CapsId, new Vector4(Caps[0], Caps[1], Caps[2], 0));
            cs.Dispatch(kFinalize, 1, 1, 1);
            if (frame % 30 == 0 && SystemInfo.supportsAsyncGPUReadback) AsyncGPUReadback.Request(counts, OnCounts);
            // the terrain's ground under the blades (Terrain.shader): the same fade, the same square
            Shader.SetGlobalVector(GrassGlobalId, new Vector4(1, lodK, FadeStart, FadeEnd));
            Shader.SetGlobalVector(GrassRectId, new Vector4(mapMin.x, mapMin.y, 1f / mapSize, 3.4f));
            Shader.SetGlobalTexture(GrassHeightId, mapA);   // the ground under the blades, for the ambient occlusion (GroundedAO.shader)
        }

        void OnCounts(AsyncGPUReadbackRequest r)
        {
            if (r.hasError || !ready) return;
            var d = r.GetData<uint>();
            if (d.Length < 3) return;
            float full = 0f;
            for (int k = 0; k < 3; k++) { Counts[k] = (int)d[k]; full = Mathf.Max(full, Counts[k] / (float)Caps[k]); }
            if (full > .95f) squeeze = Mathf.Min(2f, squeeze * Mathf.Max(1.08f, Mathf.Sqrt(full)));
            else if (full < .65f && squeeze > 1f) squeeze = Mathf.Max(1f, squeeze * .97f);
            if (Diag && d.Length >= 10) for (int k = 0; k < 7; k++) Stats[k] = (int)d[3 + k];
        }

        static Texture Tex(Texture t, Texture fallback) => t != null ? t : fallback;

        public void Draw(Camera cam)
        {
            if (!Active || mapSize <= 0f) return;
            var bounds = new Bounds(new Vector3(mapMin.x + mapSize * .5f, (yLo + yHi) * .5f, mapMin.y + mapSize * .5f), new Vector3(mapSize, yHi - yLo + 2f, mapSize));
            var look = new Vector4(Translucency, RootShade, FaceCamera, NormalBlend);
            for (int k = 0; k < 3; k++)
            {
                var mpb = blocks[k];
                mpb.SetBuffer(SEBladesId, blades);
                mpb.SetVector(BladeListId, new Vector4(k == 0 ? 0 : k == 1 ? Caps[0] : Caps[0] + Caps[1], Segments[k], 0, 0));
                mpb.SetVector(BladeLookId, look);
                var rp = new RenderParams(bladeMat)
                {
                    worldBounds = bounds, matProps = mpb, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true, camera = cam,
                };
                Graphics.RenderMeshIndirect(rp, meshes[k], args, 1, k);
            }
        }

        // ---- the quadtree: tiles of 16 x 16 candidates, each at the coarsest level its nearest point allows (a Burst job,
        // run here: about 10,000 tiles a frame close in)
        void BuildTiles()
        {
            int rootStep = 16 << TopLevel;
            var job = new TileJob
            {
                P0 = Pl(0), P1 = Pl(1), P2 = Pl(2), P3 = Pl(3), P4 = Pl(4), P5 = Pl(5),
                Range = hRange, Tiles = tileOut, Stats = tileStats,
                Cam = camPos, Step = step, MinX = mapMin.x, MinZ = mapMin.y, Size = mapSize, Lift = BladeHeight * 2f,
                EyeOffset = eyeOffset, FadeEnd = FadeEnd, LodK = lodK, LamMax = 4.4f, YLo = yLo, YHi = yHi,
                I0 = FloorDiv(Mathf.FloorToInt(mapMin.x / step), rootStep) * rootStep, J0 = FloorDiv(Mathf.FloorToInt(mapMin.y / step), rootStep) * rootStep,
                Top = TopLevel, Max = MaxTiles, HasRange = hValid ? 1 : 0,
            };
            job.Run();
            tileCount = tileStats[0];
            for (int l = 0; l <= TopLevel; l++) TilesByLevel[l] = tileStats[1 + l];
        }

        float4 Pl(int k) => new float4(planes[k].normal.x, planes[k].normal.y, planes[k].normal.z, planes[k].distance);

        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        [BurstCompile]
        unsafe struct TileJob : IJob
        {
            public float4 P0, P1, P2, P3, P4, P5;
            [ReadOnly] public NativeArray<float2> Range;   // HGrid x HGrid cells: lo, hi (lo > hi: no ground)
            [WriteOnly] public NativeArray<Tile> Tiles;
            public NativeArray<int> Stats;                 // [0] tiles, [1 + level] tiles at each level
            public float3 Cam;
            public float Step, MinX, MinZ, Size, Lift, EyeOffset, FadeEnd, LodK, LamMax, YLo, YHi;
            public int I0, J0, Top, Max, HasRange;

            public void Execute()
            {
                int count = 0;
                for (int l = 0; l <= Top; l++) Stats[1 + l] = 0;
                int rootStep = 16 << Top;
                int4* stack = stackalloc int4[64];
                float mx = MinX + Size, mz = MinZ + Size;
                for (int j = J0; j * Step < mz; j += rootStep)
                    for (int i = I0; i * Step < mx; i += rootStep)
                    {
                        int sp = 0;
                        stack[sp++] = new int4(i, j, Top, 0);
                        while (sp > 0 && count < Max)
                        {
                            int4 e = stack[--sp];
                            int level = e.z;
                            float size = 16 * Step * (1 << level);
                            float x0 = e.x * Step, z0 = e.y * Step, x1 = x0 + size, z1 = z0 + size;
                            if (x1 < MinX || z1 < MinZ || x0 > mx || z0 > mz) continue;
                            if (!Heights(x0, z0, x1, z1, out float lo, out float hi)) continue;
                            hi += Lift;
                            if (Out(P0, x0, z0, x1, z1, lo, hi) || Out(P1, x0, z0, x1, z1, lo, hi) || Out(P2, x0, z0, x1, z1, lo, hi)
                                || Out(P3, x0, z0, x1, z1, lo, hi) || Out(P4, x0, z0, x1, z1, lo, hi) || Out(P5, x0, z0, x1, z1, lo, hi)) continue;
                            float dx = math.max(0f, math.max(x0 - Cam.x, Cam.x - x1));
                            float dz = math.max(0f, math.max(z0 - Cam.z, Cam.z - z1));
                            float dy = math.max(0f, math.max(lo - Cam.y, Cam.y - hi));
                            float d = math.sqrt(dx * dx + dy * dy + dz * dz);
                            if (d - EyeOffset > FadeEnd) continue;
                            float lam = math.log2(math.max(d * LodK, 1e-6f));
                            if (lam > LamMax) continue;
                            int want = math.clamp((int)math.floor(lam), 0, Top);
                            if (level > want)
                            {
                                int half = 8 << level;
                                stack[sp++] = new int4(e.x + half, e.y + half, level - 1, 0);
                                stack[sp++] = new int4(e.x, e.y + half, level - 1, 0);
                                stack[sp++] = new int4(e.x + half, e.y, level - 1, 0);
                                stack[sp++] = new int4(e.x, e.y, level - 1, 0);
                                continue;
                            }
                            Tiles[count++] = new Tile { I = e.x, J = e.y, Level = level };
                            Stats[1 + level] = Stats[1 + level] + 1;
                        }
                    }
                Stats[0] = count;
            }

            static bool Out(float4 p, float x0, float z0, float x1, float z1, float lo, float hi)
                => p.x * (p.x >= 0 ? x1 : x0) + p.y * (p.y >= 0 ? hi : lo) + p.z * (p.z >= 0 ? z1 : z0) + p.w < 0f;

            /// <summary>The ground's height range under a box of the map square (with a margin); false: no ground under it.</summary>
            bool Heights(float x0, float z0, float x1, float z1, out float lo, out float hi)
            {
                if (HasRange == 0) { lo = YLo - .05f; hi = YHi; return true; }
                float inv = HGrid / Size;
                int i0 = math.clamp((int)math.floor((x0 - MinX) * inv), 0, HGrid - 1), i1 = math.clamp((int)math.floor((x1 - MinX) * inv), 0, HGrid - 1);
                int j0 = math.clamp((int)math.floor((z0 - MinZ) * inv), 0, HGrid - 1), j1 = math.clamp((int)math.floor((z1 - MinZ) * inv), 0, HGrid - 1);
                lo = float.MaxValue; hi = float.MinValue;
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        float2 r = Range[j * HGrid + i];
                        if (r.x > r.y) continue;
                        lo = math.min(lo, r.x); hi = math.max(hi, r.y);
                    }
                if (lo > hi) return false;
                lo -= .03f; hi += .03f;
                return true;
            }
        }

        public void Release()
        {
            if (mapA != null) { mapA.Release(); UnityEngine.Object.Destroy(mapA); mapA = null; }
            if (mapB != null) { mapB.Release(); UnityEngine.Object.Destroy(mapB); mapB = null; }
            if (mapC != null) { mapC.Release(); UnityEngine.Object.Destroy(mapC); mapC = null; }
            if (mapM != null) { mapM.Release(); UnityEngine.Object.Destroy(mapM); mapM = null; }
            if (mapDepth != null) { mapDepth.Release(); UnityEngine.Object.Destroy(mapDepth); mapDepth = null; }
            blades?.Release(); args?.Release(); counts?.Release(); tiles?.Release(); lanes?.Release(); stamps?.Release(); trampleA?.Release(); trampleB?.Release(); heightRange?.Release();
            blades = args = tiles = lanes = stamps = trampleA = trampleB = counts = heightRange = null;
            if (hRange.IsCreated) hRange.Dispose();
            if (tileOut.IsCreated) tileOut.Dispose();
            if (tileStats.IsCreated) tileStats.Dispose();
            hValid = false;
            for (int k = 0; k < 3; k++) if (meshes[k] != null) { UnityEngine.Object.Destroy(meshes[k]); meshes[k] = null; }
            if (bladeMat != null) UnityEngine.Object.Destroy(bladeMat);
            if (mapMat != null) UnityEngine.Object.Destroy(mapMat);
            bladeMat = mapMat = null;
            ready = false;
            Shader.SetGlobalVector(GrassGlobalId, Vector4.zero);
        }

        public void Dispose() { Release(); cmd.Release(); }
    }
}
