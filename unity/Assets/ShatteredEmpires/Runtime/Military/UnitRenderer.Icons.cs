using System;
using SE.Runtime.Effects;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Readable units at every zoom (fb/readable, 2026-12-23; fun and visuals plan, visual area 6).
    /// <list type="bullet">
    /// <item><b>Unit icons.</b> From <see cref="IconFadeStart"/> out the models are joined by clean NATO-style icons, which are
    /// fully opaque by <see cref="IconFadeFull"/> and alone past strategic zoom: a frame that says whose (friendly rectangle,
    /// hostile diamond, aircraft a circle or a diamond) in the owner's colour with a dark outline, and a symbol that says what
    /// (infantry X, armour oval, mechanised oval-X, recon slash, artillery dot, rockets, mortar, air defence dome, rotary wing
    /// bow-tie, aircraft, drone V, supply, engineers, special forces, autonomous armour). Units whose icons would overlap on
    /// screen collapse into one icon per owner and class with a count (the HUD prints it, <see cref="Badges"/>); an army of
    /// several classes standing together is laid out as a short row of its class icons. The icon fades in over the zoom
    /// range (no popping) and the selection or the hovered unit keeps a ring round its icon.</item>
    /// <item><b>Ground team ring.</b> At mid zoom (<see cref="PoolNear"/> on) a soft team-coloured pool on the ground
    /// round every ground unit, mine, allied or enemy, lit with the land (SE/GroundDecal), fading out as the icons arrive.</item>
    /// </list>
    /// Cost: one hash-table step per drawn unit, one instance per icon (clusters, so a few hundred at most at strategic zoom)
    /// and one ground-decal instance per drawn ground unit at mid zoom. GPU: one depth-blind quad per icon (SE/UnitIcon) and one
    /// decal quad per unit. Nothing allocates per frame. <c>-perf-off readable</c> restores the old badges and glyphs.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Camera distance at which the icons start to fade in over the models, and where they are fully opaque.
        /// fb/icons (2026-12-23, the user: "increase the level where they appear"): 30 and 46, was 17 and 32 (0.13.0, kept under
        /// <c>-perf-off iconsmooth</c>), so the models carry the whole mid zoom range; still opaque before the strategic level
        /// (<see cref="StrategicDistance"/> 52), where the models stop.</summary>
        public static float IconFadeStart = 30f, IconFadeFull = 46f;
        const float OldIconFadeStart = 17f, OldIconFadeFull = 32f;
        static bool IconsSmooth => !PerfFlags.OffIconSmooth;
        /// <summary>Icon height in pixels at 1080 lines (scaled with the screen height). Groups grow a little with their count.</summary>
        public static float IconPx = 21f;
        /// <summary>Camera distances between which the ground team ring shows (fading in from the first, out as icons arrive).</summary>
        public static float PoolNear = 6.5f, PoolFull = 11f;

        static bool IconsOn => !PerfFlags.OffReadable;
        const int IconCapacity = 4096, PoolCapacity = 8192;
        const int TableBits = 13, TableSize = 1 << TableBits;

        static Material iconMaterial;
        static Texture2D iconAtlas;
        static Mesh iconQuad;
        static readonly int IconScreenId = Shader.PropertyToID("_SE_IconScreen");
        InstanceBatch icons;
        bool iconsTried;
        /// <summary>This frame: icon opacity (0 = none), the clustering cell (world units), icon pixels, whether icons are built.</summary>
        float iconAlpha, iconCell, iconPx;
        bool iconsActive;

        // ---- this frame's clusters (one per owner, class, selection and screen cell; merged with their neighbours)
        int clusterCount;
        long[] cKey = new long[IconCapacity];
        float[] cX = new float[IconCapacity], cY = new float[IconCapacity], cZ = new float[IconCapacity];
        int[] cN = new int[IconCapacity], cParent = new int[IconCapacity], cOwner = new int[IconCapacity], cStack = new int[IconCapacity];
        byte[] cClass = new byte[IconCapacity], cFrame = new byte[IconCapacity], cFlags = new byte[IconCapacity];
        float3[] cFill = new float3[IconCapacity];
        int[] table = new int[TableSize], tableStamp = new int[TableSize];
        int stamp;
        // stacks: groups of clusters of one owner standing together, laid out as a row (keyed on a coarser cell)
        int[] sTable = new int[TableSize], sTableStamp = new int[TableSize];
        long[] sKey = new long[IconCapacity];
        float[] sX = new float[IconCapacity], sY = new float[IconCapacity], sZ = new float[IconCapacity];
        int[] sN = new int[IconCapacity], sUsed = new int[IconCapacity];
        int stackCount;

        // ---- the ground team ring
        InstanceBatch pools;
        Material poolMaterial;
        Texture2D poolTexture;
        bool poolsTried;
        float poolFade;

        // icon symbol cells (the atlas, BuildIconAtlas)
        const byte IcoInfantry = 0, IcoAntiArmor = 1, IcoArmour = 2, IcoMech = 3, IcoRecon = 4, IcoArtillery = 5, IcoRocket = 6, IcoMortar = 7,
            IcoAirDefense = 8, IcoRotary = 9, IcoFixedWing = 10, IcoDrone = 11, IcoSupport = 12, IcoEngineer = 13, IcoSpecial = 14, IcoAutonomous = 15;

        byte IconClass(int slot, Kind kind)
        {
            switch (kind)
            {
                case Kind.Infantry:
                    switch (torsoOf[slot])
                    {
                        case Detail.Engineer: return IcoEngineer;
                        case Detail.Special: return IcoSpecial;
                        case Detail.AntiArmor: return IcoAntiArmor;
                        default: return IcoInfantry;
                    }
                case Kind.Exo: return IcoInfantry;
                case Kind.Mortar: return IcoMortar;
                case Kind.Tank: return IcoArmour;
                case Kind.AutoTank: return IcoAutonomous;
                case Kind.Apc: case Kind.Ifv: return IcoMech;
                case Kind.ArmoredCar: case Kind.Buggy: case Kind.Technical: return IcoRecon;
                case Kind.FieldGun: case Kind.SpGun: return IcoArtillery;
                case Kind.Launcher: return IcoRocket;
                case Kind.AirDefense: return IcoAirDefense;
                case Kind.Heli: return IcoRotary;
                case Kind.Fighter: case Kind.Jet: case Kind.Bomber: return IcoFixedWing;
                case Kind.Drone: case Kind.Swarm: return IcoDrone;
                default: return IcoSupport;
            }
        }

        bool EnsureIcons()
        {
            if (iconsTried) return icons != null;
            iconsTried = true;
            var shader = Resources.Load<Shader>("Shaders/UnitIcon");
            if (shader == null) { Debug.LogWarning("UnitRenderer: Shaders/UnitIcon missing, no unit icons"); return false; }
            if (iconAtlas == null) iconAtlas = BuildIconAtlas();
            if (iconMaterial == null)
            {
                iconMaterial = new Material(shader) { name = "SE unit icons", hideFlags = HideFlags.DontSave };
                iconMaterial.SetTexture("_MainTex", iconAtlas);
            }
            if (iconQuad == null) iconQuad = FadingMarks.Quad("SE unit icon quad");
            icons = new InstanceBatch(iconQuad, iconMaterial, 256)
            { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };
            return true;
        }

        /// <summary>Before the unit loop: this frame's icon opacity, cell and size, and the ground-ring fade (focus: map space).</summary>
        void BeginIcons(float camDist, Camera cam, Vector3 focus)
        {
            icons?.Clear();
            pools?.Clear();
            clusterCount = 0; stackCount = 0;
            stamp++;
            if (stamp == int.MaxValue) { stamp = 1; Array.Clear(tableStamp, 0, TableSize); Array.Clear(sTableStamp, 0, TableSize); }
            iconsActive = false;
            float fadeStart = IconsSmooth ? IconFadeStart : OldIconFadeStart, fadeFull = IconsSmooth ? IconFadeFull : OldIconFadeFull;
            float wantAlpha = IconsOn ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fadeStart, fadeFull, camDist)) : 0f;
            // fb/icons: the zoom fade also eases over time (a full fade takes .2 s), so a mouse-wheel step's jump in zoom glides
            iconShown = Mathf.MoveTowards(iconShown, wantAlpha, Mathf.Min(.1f, Time.unscaledDeltaTime) * 5f);
            iconAlpha = IconsSmooth ? iconShown : wantAlpha;
            poolFade = IconsOn && !CaptureHideRings ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(PoolNear, PoolFull, camDist)) * (1f - iconAlpha) : 0f;
            if (iconAlpha <= .001f || cam == null || !EnsureIcons()) { ResetTracks(); return; }
            float scale = Mathf.Max(.5f, Screen.height / 1080f);
            iconPx = IconPx * scale;
            // world units per screen pixel at the view's focus (the telephoto camera: project two points a world unit apart)
            var centre = new Vector3(focus.x, focus.y, -focus.z);
            var a = cam.WorldToScreenPoint(centre);
            var b = cam.WorldToScreenPoint(centre + cam.transform.right);
            float pxPerUnit = a.z > 0f && b.z > 0f ? Mathf.Max(1e-3f, new Vector2(b.x - a.x, b.y - a.y).magnitude) : 1f;
            // units closer than about an icon's width merge, so icons never pile on one another
            iconCell = Mathf.Max(.05f, iconPx * 1.05f / pxPerUnit);
            iconMaterial.SetVector(IconScreenId, new Vector4(2f / Mathf.Max(1, Screen.width), 2f / Mathf.Max(1, Screen.height), 0, 0));
            iconsActive = true;
            if (IconsSmooth) BeginTracks(); else ResetTracks();
        }

        static int Slot(long key) => (int)((ulong)(key * unchecked((long)0x9E3779B97F4A7C15UL)) >> (64 - TableBits));

        static long ClusterKey(int cx, int cz, int owner, int cls, int sel)
            => ((long)(cx & 0xFFFFF) << 40) | ((long)(cz & 0xFFFFF) << 20) | ((long)(owner & 0xFF) << 12) | ((long)(cls & 0xFF) << 4) | (long)(sel & 15);

        int FindCluster(long key)
        {
            int h = Slot(key);
            for (int k = 0; k < TableSize; k++)
            {
                int i = (h + k) & (TableSize - 1);
                if (tableStamp[i] != stamp) return -1;
                int c = table[i];
                if (cKey[c] == key) return c;
            }
            return -1;
        }

        /// <summary>One drawn unit into this frame's icons (map position; air units at their drawn height).</summary>
        void IconUnit(int slot, Kind kind, float x, float y, float z, int owner, float4 team, bool hostile, bool selected, bool hovered, bool own)
        {
            if (!iconsActive) return;
            byte cls = IconClass(slot, kind);
            bool air = IsAir(kind);
            if (IconsSmooth) { TrackUnit(slot, cls, air, x, y, z, owner, team, hostile, selected, hovered, own); return; }   // fb/icons (UnitRenderer.IconTracks.cs)
            int cx = (int)math.floor(x / iconCell), cz = (int)math.floor(z / iconCell);
            long key = ClusterKey(cx, cz, owner, cls, selected ? 1 : 0);
            int h = Slot(key), c = -1, free = -1;
            for (int k = 0; k < TableSize; k++)
            {
                int i = (h + k) & (TableSize - 1);
                if (tableStamp[i] != stamp) { free = i; break; }
                if (cKey[table[i]] == key) { c = table[i]; break; }
            }
            if (c < 0)
            {
                if (free < 0 || clusterCount >= IconCapacity) return;
                c = clusterCount++;
                tableStamp[free] = stamp; table[free] = c;
                cKey[c] = key; cX[c] = cY[c] = cZ[c] = 0f; cN[c] = 0; cParent[c] = c; cOwner[c] = owner; cClass[c] = cls;
                cFrame[c] = (byte)(air ? (hostile ? 3 : 2) : hostile ? 1 : 0);
                cFlags[c] = (byte)((selected ? 1 : 0) | (own ? 4 : 0));
                cFill[c] = IconFill(team.xyz);
            }
            cX[c] += x; cY[c] += y; cZ[c] += z; cN[c]++;
            if (hovered) cFlags[c] |= 2;
        }

        /// <summary>The icon's team fill: the owner's colour, a touch deeper than worn, so the light symbol reads on it.</summary>
        float3 IconFill(float3 team)
        {
            if (HighContrast) return math.saturate(team * 1.2f + .04f);
            float l = math.dot(team, new float3(.3f, .55f, .15f));
            return math.saturate(math.lerp(new float3(l), team, 1.1f) * .9f + .02f);
        }

        int Root(int c) { while (cParent[c] != c) { cParent[c] = cParent[cParent[c]]; c = cParent[c]; } return c; }

        /// <summary>After the unit loop: merge neighbouring clusters, lay groups out as rows, write the icons and the count labels.</summary>
        void EndIcons()
        {
            if (iconsActive && IconsSmooth) { EndTracks(); return; }   // fb/icons (UnitRenderer.IconTracks.cs)
            if (!iconsActive || clusterCount == 0) return;
            // 1. a cluster merges with the same owner's, class's and selection's cluster in a neighbouring cell when their
            // centres are closer than a cell (so a group straddling a cell edge is still one icon)
            float join = iconCell * iconCell;
            for (int c = 0; c < clusterCount; c++)
            {
                long k = cKey[c];
                int cx = (int)((k >> 40) & 0xFFFFF), cz = (int)((k >> 20) & 0xFFFFF);
                long rest = k & 0xFFFFF;
                for (int n = 0; n < 4; n++)
                {
                    int dx = n == 0 ? 1 : n == 1 ? 0 : 1, dz = n == 0 ? 0 : n == 1 ? 1 : n == 2 ? 1 : -1;
                    long nk = ((long)((cx + dx) & 0xFFFFF) << 40) | ((long)((cz + dz) & 0xFFFFF) << 20) | rest;
                    int o = FindCluster(nk);
                    if (o < 0) continue;
                    int ra = Root(c), rb = Root(o);
                    if (ra == rb) continue;
                    float ax = cX[ra] / cN[ra], az = cZ[ra] / cN[ra], bx = cX[rb] / cN[rb], bz = cZ[rb] / cN[rb];
                    if ((ax - bx) * (ax - bx) + (az - bz) * (az - bz) > join) continue;
                    int keep = Math.Min(ra, rb), gone = Math.Max(ra, rb);
                    cParent[gone] = keep;
                    cX[keep] += cX[gone]; cY[keep] += cY[gone]; cZ[keep] += cZ[gone]; cN[keep] += cN[gone]; cFlags[keep] |= cFlags[gone];
                    cN[gone] = 0;
                }
            }
            // 2. stacks: one owner's groups standing within two cells of each other form one row (first seen in the middle)
            float stackCell = iconCell * 2.2f;
            for (int c = 0; c < clusterCount; c++)
            {
                cStack[c] = -1;
                if (cParent[c] != c || cN[c] == 0) continue;
                float mx = cX[c] / cN[c], mz = cZ[c] / cN[c];
                int sx = (int)math.floor(mx / stackCell), sz = (int)math.floor(mz / stackCell);
                long key = ((long)(sx & 0xFFFFF) << 40) | ((long)(sz & 0xFFFFF) << 20) | ((long)(cOwner[c] & 0xFF) << 12) | (long)((cFlags[c] & 1) != 0 ? 1 : 0);
                int h = Slot(key), s = -1, free = -1;
                for (int k = 0; k < TableSize; k++)
                {
                    int i = (h + k) & (TableSize - 1);
                    if (sTableStamp[i] != stamp) { free = i; break; }
                    if (sKey[sTable[i]] == key) { s = sTable[i]; break; }
                }
                if (s < 0)
                {
                    if (free < 0 || stackCount >= IconCapacity) continue;
                    s = stackCount++;
                    sTableStamp[free] = stamp; sTable[free] = s; sKey[s] = key;
                    sX[s] = sY[s] = sZ[s] = 0f; sN[s] = 0; sUsed[s] = 0;
                }
                cStack[c] = s;
                sX[s] += cX[c]; sY[s] += cY[c]; sZ[s] += cZ[c]; sN[s] += cN[c];
                sUsed[s]++;
            }
            // 3. the icons: a row centred on the group's centre of mass, members in first-seen order (stable frame to frame)
            for (int s = 0; s < stackCount; s++) sKey[s] = sUsed[s];   // reuse: members still to place
            for (int s = 0; s < stackCount; s++) sUsed[s] = 0;
            float alpha = iconAlpha;
            bool labels = alpha >= .5f;
            for (int c = 0; c < clusterCount; c++)
            {
                if (cParent[c] != c || cN[c] == 0 || icons.Count >= IconCapacity) continue;
                int n = cN[c];
                float size = iconPx * Mathf.Min(1.4f, 1f + .09f * Mathf.Log(n, 2f));
                float3 at;
                float2 offset = 0f;
                int s = cStack[c];
                if (s >= 0 && sKey[s] > 1)
                {
                    int members = (int)sKey[s], k = sUsed[s]++;
                    at = new float3(sX[s], sY[s], sZ[s]) / sN[s];
                    float step = iconPx * 1.32f;
                    offset = new float2((k - (members - 1) * .5f) * step, 0f);
                }
                else at = new float3(cX[c], cY[c], cZ[c]) / n;
                var w = MapSpace.W(at);
                icons.Add(new InstanceData
                {
                    Row0 = new float4(w, size),
                    Row1 = new float4(cClass[c], cFrame[c], alpha, cFlags[c]),
                    Row2 = new float4(offset, 0, 0),
                    Color = new float4(cFill[c], 0),
                });
                if (labels && n >= 2)
                    Badges.Add(new Badge { MapPos = at, Count = n, Category = cClass[c], Owner = cOwner[c], Px = size, Offset = offset });
            }
        }

        // ------------------------------------------------------------------ the ground team ring
        bool EnsurePools()
        {
            if (poolsTried) return pools != null;
            poolsTried = true;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) return false;
            poolTexture = PoolTexture();
            poolMaterial = new Material(shader) { name = "SE team ground rings", enableInstancing = true };
            poolMaterial.SetTexture("_MainTex", poolTexture);
            pools = new InstanceBatch(FadingMarks.Quad("SE team ring quad"), poolMaterial, 512)
            { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            return true;
        }

        /// <summary>A soft painted ring with a faint wash inside: a team-coloured pool on the ground, no hard line.</summary>
        static Texture2D PoolTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE team ground ring", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f;
                    float r = math.sqrt(u * u + v * v);
                    float band = math.exp(-math.pow((r - .8f) / .075f, 2f));
                    float wash = .2f * (1f - math.smoothstep(.2f, .85f, r));
                    float a = math.saturate(band + wash) * (1f - math.smoothstep(.93f, 1f, r));
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(255f * a));
                }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        /// <summary>The team ring on the ground round one ground unit (map space), at mid zoom.</summary>
        void TeamPool(Kind kind, int slot, float x, float ground, float z, float4 team, int relation, float camDist)
        {
            if (poolFade <= .01f || !EnsurePools() || pools.Count >= PoolCapacity) return;
            float d = slot < ringSize.Length && ringSize[slot] > 0 ? ringSize[slot] : .30f;
            // a vehicle's ring a little wider than its hull; a squad's round its men; never under a few pixels across
            float size = Mathf.Max(d * (IsFoot(kind) ? 1.2f : 1.45f), camDist * .016f);
            // yours strongest, then the enemy's, then an ally's (muted toward grey so your own read first)
            float3 c = TeamWear(team.xyz);
            float a = relation == 1 ? .62f : relation == 3 ? .52f : .4f;
            if (relation == 2) c = math.lerp(c, new float3(.62f, .64f, .6f), .3f);
            pools.Add(InstanceData.TRS(MapSpace.W(new float3(x, ground + .006f, z)), 0f, new float3(size, 1f, size), new float4(c, a * poolFade)));
        }

        /// <summary>Icons drawn this frame (fb/icons captures: the flicker count).</summary>
        public int IconCount => icons?.Count ?? 0;
        void UploadIcons() { icons?.Upload(); pools?.Upload(); rankBadges?.Upload(); }
        void DrawIcons() { pools?.Draw(); rankBadges?.Draw(); icons?.Draw(); }
        int IconInstances() => (icons?.Count ?? 0) + (pools?.Count ?? 0) + (rankBadges?.Count ?? 0);
        void DisposeIcons()
        {
            icons?.Dispose(); pools?.Dispose(); rankBadges?.Dispose();
            if (poolMaterial != null) UnityEngine.Object.Destroy(poolMaterial);
            if (poolTexture != null) UnityEngine.Object.Destroy(poolTexture);
        }

        // ------------------------------------------------------------------ the symbol atlas
        /// <summary>
        /// 4 x 4 cells of 64 px, each a symbol as a distance field (R: 0.5 on the stroke's edge, 8 px of spread), so the shader
        /// draws it crisp at any icon size with a dark edge. Built once from strokes, rings and dots in cell space (-1..1, y up).
        /// </summary>
        static Texture2D BuildIconAtlas()
        {
            const int C = 64, N = 4, S = C * N;
            var tex = new Texture2D(S, S, TextureFormat.R8, true, true) { name = "SE unit icon symbols", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 0 };
            var px = new byte[S * S];
            for (int cell = 0; cell < N * N; cell++)
            {
                int ox = (cell % N) * C, oy = (cell / N) * C;
                for (int y = 0; y < C; y++)
                    for (int x = 0; x < C; x++)
                    {
                        var p = new float2((x + .5f) / (C * .5f) - 1f, (y + .5f) / (C * .5f) - 1f);
                        float d = SymbolDistance(cell, p);   // cell units
                        float v = math.saturate(.5f - d * (C * .5f) / 16f);
                        px[(oy + y) * S + ox + x] = (byte)(v * 255f + .5f);
                    }
            }
            tex.SetPixelData(px, 0);
            tex.Apply(true, true);
            return tex;
        }

        const float Stroke = .085f;
        static float Seg(float2 p, float ax, float ay, float bx, float by, float hw = Stroke)
        {
            var a = new float2(ax, ay); var ba = new float2(bx, by) - a; var pa = p - a;
            float h = math.saturate(math.dot(pa, ba) / math.max(1e-6f, math.dot(ba, ba)));
            return math.length(pa - ba * h) - hw;
        }
        static float Circ(float2 p, float cx, float cy, float r, float hw = Stroke) => math.abs(math.length(p - new float2(cx, cy)) - r) - hw;
        static float Disc(float2 p, float cx, float cy, float r) => math.length(p - new float2(cx, cy)) - r;
        static float Ell(float2 p, float rx, float ry, float hw = Stroke)
        {
            // a fair ellipse distance (scaled radial), good for strokes
            float k = math.length(p / new float2(rx, ry));
            return math.abs(k - 1f) * math.min(rx, ry) - hw;
        }
        static float ArcUp(float2 p, float cx, float cy, float r, float hw = Stroke)
        {
            var q = p - new float2(cx, cy);
            if (q.y >= 0f) return math.abs(math.length(q) - r) - hw;
            return math.min(math.length(q - new float2(r, 0)), math.length(q + new float2(r, 0))) - hw;
        }
        static float Arrow(float2 p, float x, float y0, float y1)
            => math.min(Seg(p, x, y0, x, y1), math.min(Seg(p, x - .19f, y1 - .2f, x, y1 + .02f), Seg(p, x + .19f, y1 - .2f, x, y1 + .02f)));

        static float SymbolDistance(int cell, float2 p)
        {
            switch (cell)
            {
                case IcoInfantry: return math.min(Seg(p, -.8f, -.54f, .8f, .54f), Seg(p, -.8f, .54f, .8f, -.54f));
                case IcoAntiArmor: return math.min(Seg(p, -.72f, -.5f, 0f, .5f), Seg(p, 0f, .5f, .72f, -.5f));
                case IcoArmour: return Ell(p, .62f, .34f);
                case IcoMech: return math.min(Ell(p, .62f, .34f), math.min(Seg(p, -.42f, -.24f, .42f, .24f), Seg(p, -.42f, .24f, .42f, -.24f)));
                case IcoRecon: return Seg(p, -.8f, -.54f, .8f, .54f);
                case IcoArtillery: return Disc(p, 0f, 0f, .22f);
                case IcoRocket: return math.min(math.min(Arrow(p, -.26f, -.3f, .42f), Arrow(p, .26f, -.3f, .42f)), Seg(p, -.5f, -.45f, .5f, -.45f));
                case IcoMortar: return math.min(Circ(p, 0f, -.4f, .14f, Stroke * .85f), Arrow(p, 0f, -.25f, .45f));
                case IcoAirDefense: return math.min(ArcUp(p, 0f, -.42f, .6f), Disc(p, 0f, -.1f, .11f));
                case IcoRotary:
                    return math.min(math.min(Seg(p, -.68f, .36f, .68f, -.36f), Seg(p, -.68f, -.36f, .68f, .36f)),
                        math.min(Seg(p, -.68f, -.36f, -.68f, .36f), Seg(p, .68f, -.36f, .68f, .36f)));
                case IcoFixedWing:
                    return math.min(math.min(Seg(p, 0f, -.58f, 0f, .6f, Stroke * 1.15f), math.min(Seg(p, -.74f, -.06f, 0f, .26f), Seg(p, 0f, .26f, .74f, -.06f))),
                        math.min(Seg(p, -.28f, -.55f, 0f, -.42f), Seg(p, 0f, -.42f, .28f, -.55f)));
                case IcoDrone: return math.min(Seg(p, -.7f, .32f, 0f, -.22f), Seg(p, 0f, -.22f, .7f, .32f));
                case IcoSupport:
                    return math.min(Seg(p, -.72f, -.4f, .72f, -.4f),
                        math.min(math.min(Seg(p, -.3f, -.12f, .3f, -.12f), Seg(p, -.3f, .34f, .3f, .34f)), math.min(Seg(p, -.3f, -.12f, -.3f, .34f), Seg(p, .3f, -.12f, .3f, .34f))));
                case IcoEngineer:
                    return math.min(math.min(Seg(p, -.62f, .16f, .62f, .16f), Seg(p, -.62f, .16f, -.62f, -.28f)), math.min(Seg(p, 0f, .16f, 0f, -.28f), Seg(p, .62f, .16f, .62f, -.28f)));
                case IcoSpecial: return math.min(math.min(Seg(p, -.62f, -.42f, .62f, .42f), Seg(p, -.62f, .42f, .62f, -.42f)), Seg(p, -.62f, .62f, .62f, .62f));
                case IcoAutonomous: return math.min(Ell(p, .62f, .34f), Disc(p, 0f, 0f, .13f));
                default: return 1f;
            }
        }
    }
}
