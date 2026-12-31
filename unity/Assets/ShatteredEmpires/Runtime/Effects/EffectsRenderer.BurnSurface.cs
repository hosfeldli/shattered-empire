using System.Collections.Generic;
using System.Runtime.InteropServices;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/buildingfire (2026-12-29): what a fire leaves on a building, kept per building while it burns and after (the lead's
    /// comparison with real structure fires: char and darkening spreading out from where the fire started, black soot over each
    /// opening it has burned out of, windows glowing deep orange from inside, brightest on the upper floors):
    ///   * a record per burning building (<see cref="BurnRecord"/>, renewed by each fire tick): its origin window, how far the
    ///     fire has spread through the windows (share), how far the char reaches, how much soot has built up, its heat;
    ///   * every frame the 16 nearest the view go to InstancedLit as two vector arrays (_SE_BldBurnA/B, SEBuildingBurn.hlsl):
    ///     char spreading from the origin by an object-space noise threshold, the windows inside the spread glowing at the fire's
    ///     heat (their city light put out), soot-stained walls ahead of the char;
    ///   * soot streaks: one soft multiply-blended plume per burned-out opening (SE/SootStreak, one instanced draw of at most
    ///     <see cref="MaxSoot"/>), wider and longer as the soot builds up, standing on the wall over the window head;
    ///   * a collapse while it burns (BuildingCollapse) throws sparks, embers and burning debris, flares, and the ruin smoulders.
    /// A record outlasts its fire by four minutes, then goes. Nothing per frame allocates. -perf-off bldsurface: none of it.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        struct BldBurn
        {
            public int Id, Band, Origin;
            public float3 P;
            public float Ground, Radius, Yaw, Top, Start, Seen, Tick, Char, Soot, Heat, Share, MaxShare, Span, CollapsedAt;
            public bool Collapsed, Blind;   // Blind: staged from points on its walls, not windows (BuildingFire.cs BlindOpenings)
            public int[] Order;
            public List<Opening> Openings;
            // fb/buildingfire rework: the rooms. Each opening belongs to a compartment (the windows of one room: same face, same
            // floor, side by side); each compartment burns on its own clock from its distance to the origin (WindowAge)
            public int[] Comp;
            public float[] CompD;
            public float CollapseTop;
            public string Type;   // its type (the collapse's cover over its footprint, CityRenderer.Footprints)
            // the holes the fire has burned through the roof (map: xyz the roof point over its middle, w its radius; w 0: none),
            // set by the roof fire each tick (BuildingFire.cs) for the shader: a ragged dark hole, a glowing rim, the tiles lit
            public float4 Breach, Breach2;
        }

        /// <summary>fb/buildingfire rework (the research report: "not every compartment is at the same stage at once"): how far
        /// opening k has burned, from its room: under 0 not yet, 0-.4 smoke and glow behind the glass (growth), .4-2 flames out of
        /// it (flashover), past 2 burnt out (dark, embers). The fire reaches a room by its distance from the origin and a jitter
        /// of its own as the spread (Share) grows; the windows of one room a little apart.</summary>
        static float WindowAge(in BldBurn r, int k)
        {
            if (r.Comp == null || k >= r.Comp.Length) return -1f;
            int c = r.Comp[k];
            return (r.Share - .85f * r.CompD[c] - .15f * Hash01(r.Id, 700 + c)) / .3f + (Hash01(r.Id, 760 + k) - .5f) * .16f;
        }

        /// <summary>-1 unburnt, 0 growth (smoke, glow), 1 flaming, 2 burnt out.</summary>
        static int WindowStage(float age) => age < 0f ? -1 : age < .4f ? 0 : age < 2f ? 1 : 2;

        /// <summary>A flaming window's strength 0..1: it builds after flashover, burns, and dies back as the room burns out.</summary>
        static float WindowVigour(float age) => math.smoothstep(.4f, .8f, age) * (1f - math.smoothstep(1.5f, 2f, age));

        /// <summary>The rooms: openings on one face (by their outward normal), at one sill height and within a room's width
        /// of each other share a compartment; its distance from the origin is its nearest window's (over the span).</summary>
        static void Compartments(List<Opening> openings, float3 origin, float span, out int[] comp, out float[] compD)
        {
            int n = openings.Count;
            comp = new int[n]; compD = new float[n];
            var side = new int[n]; var bottom = new float[n]; var along = new float[n];
            int cc = 0;
            for (int k = 0; k < n; k++)
            {
                var o = openings[k];
                int sd = math.abs(o.Normal.x) >= math.abs(o.Normal.z) ? (o.Normal.x >= 0f ? 0 : 1) : (o.Normal.z >= 0f ? 2 : 3);
                float u = sd < 2 ? o.Center.z : o.Center.x, d = math.distance(o.Center, origin) / math.max(span, .02f);
                int c = 0;
                for (; c < cc; c++) if (side[c] == sd && math.abs(bottom[c] - o.Bottom) < .025f && math.abs(along[c] - u) < .11f) break;
                if (c == cc) { side[cc] = sd; bottom[cc] = o.Bottom; along[cc] = u; compD[cc] = d; cc++; }
                else compD[c] = math.min(compD[c], d);
                comp[k] = c;
            }
        }

        const int MaxBldBurns = 48, MaxBurnSpots = 16, MaxSoot = 384;
        readonly BldBurn[] bldBurns = new BldBurn[MaxBldBurns];
        int bldBurnCount;
        static readonly float[] ShareBase = { .1f, .25f, .5f, .8f }, ShareCap = { .3f, .55f, .85f, 1f }, CharCap = { .3f, .55f, .8f, 1f }, SootCap = { .35f, .6f, .85f, 1f };
        readonly Vector4[] burnA = new Vector4[MaxBurnSpots], burnB = new Vector4[MaxBurnSpots], burnC = new Vector4[MaxBurnSpots], burnD = new Vector4[MaxBurnSpots], burnE = new Vector4[MaxBurnSpots];
        readonly int[] burnPick = new int[MaxBurnSpots];
        static readonly int BldBurnAId = Shader.PropertyToID("_SE_BldBurnA"), BldBurnBId = Shader.PropertyToID("_SE_BldBurnB"), BldBurnCountId = Shader.PropertyToID("_SE_BldBurnCount"),
            BldBurnCId = Shader.PropertyToID("_SE_BldBurnC"), BldBurnDId = Shader.PropertyToID("_SE_BldBurnD"), BldBurnEId = Shader.PropertyToID("_SE_BldBurnE");

        [StructLayout(LayoutKind.Sequential)]
        struct SootGpu { public float4 A, B; }   // A: xyz the window head (Unity world), w half width; B: x, z the outward normal, y height, w amount
        readonly SootGpu[] sootGpu = new SootGpu[MaxSoot];
        GraphicsBuffer sootBuffer;
        Material sootMaterial;
        Mesh sootMesh;
        bool sootTried;
        readonly MaterialPropertyBlock sootBlock = new MaterialPropertyBlock();
        static readonly int SootId = Shader.PropertyToID("_SE_Soot");

        // fb/buildingfire rework: the rooms behind the burning windows (SE/BurnWindow, one instanced quad per opening on fire)
        const int MaxBurnWin = 512;
        [StructLayout(LayoutKind.Sequential)]
        struct BurnWinGpu { public float4 A, B, C; }   // A: xyz the glass centre (Unity world), w half width; B: x, z outward normal, y half height, w stage + its progress; C: x seed, y heat, z rate, w room depth
        readonly BurnWinGpu[] burnWinGpu = new BurnWinGpu[MaxBurnWin];
        GraphicsBuffer burnWinBuffer;
        Material burnWinMaterial;
        Mesh burnWinMesh;
        bool burnWinTried;
        readonly MaterialPropertyBlock burnWinBlock = new MaterialPropertyBlock();
        static readonly int BurnWinId = Shader.PropertyToID("_SE_BurnWin"), BldInteriorOffId = Shader.PropertyToID("_SE_BldInteriorOff");

        /// <summary>The building's burn record (made when it catches; reset if its damage drops two bands at once, a repaired
        /// building catching again).</summary>
        ref BldBurn BurnRecord(int id, float3 p, float ground, float radius, float yaw, int band, string type, List<Opening> openings, float top)
        {
            int i = 0;
            for (; i < bldBurnCount; i++) if (bldBurns[i].Id == id) break;
            band = math.clamp(band, 0, 3);
            if (i == bldBurnCount || bldBurns[i].Openings != openings || band < bldBurns[i].Band - 1 || bldBurns[i].Collapsed)
            {
                if (i == bldBurnCount)
                {
                    if (bldBurnCount < MaxBldBurns) bldBurnCount++;
                    else { i = 0; for (int k = 1; k < bldBurnCount; k++) if (bldBurns[k].Seen < bldBurns[i].Seen) i = k; }
                }
                int n = openings.Count;
                // the origin: an upper-floor window, fixed per building
                float hiTop = 0f;
                foreach (var o in openings) hiTop = math.max(hiTop, o.Top);
                int pick = 0, seen = 0;
                for (int k = 0; k < n; k++)
                    if (openings[k].Top >= hiTop * .6f && Hash01(id, 7 + seen++) < 1f / seen) pick = k;
                var order = bldBurns[i].Order != null && bldBurns[i].Order.Length == n ? bldBurns[i].Order : new int[n];
                var oc = openings[pick].Center;
                for (int k = 0; k < n; k++) order[k] = k;
                // nearest the origin first (a few dozen: insertion sort)
                for (int a = 1; a < n; a++)
                {
                    int v = order[a]; float dv = math.distancesq(openings[v].Center, oc);
                    int b = a - 1;
                    while (b >= 0 && math.distancesq(openings[order[b]].Center, oc) > dv) { order[b + 1] = order[b]; b--; }
                    order[b + 1] = v;
                }
                float span = 0f;
                foreach (var o in openings) span = math.max(span, math.distance(o.Center, oc));
                Compartments(openings, oc, span + .02f, out var comp, out var compD);
                bldBurns[i] = new BldBurn { Id = id, Origin = pick, Order = order, Openings = openings, Start = markClock, Tick = markClock, Span = span + .02f, Band = band, Comp = comp, CompD = compD, Blind = blindLists.Contains(openings) };
            }
            ref var r = ref bldBurns[i];
            float dt = math.clamp(markClock - r.Tick, 0f, 1f);
            r.Tick = markClock; r.Seen = markClock;
            r.Band = band;
            r.P = p; r.Ground = ground; r.Radius = radius; r.Yaw = yaw; r.Top = top; r.Type = type;
            float burnt = markClock - r.Start;
            r.Share = math.max(r.Share, math.min(ShareCap[band], ShareBase[band] + burnt * .012f));
            r.MaxShare = math.max(r.MaxShare, r.Share);
            r.Char = math.max(r.Char, CharCap[band] * .35f);   // (it never shrinks: the char stays when the fire dies back)
            r.Char = math.max(r.Char, math.min(CharCap[band], r.Char + dt * .05f));
            r.Soot = math.min(SootCap[band], r.Soot + dt * .04f);
            return ref r;
        }

        /// <summary>Building id's burn record as one line, for the capture logs (fb-shots collapse probe).</summary>
        public string BurnDebug(int id)
        {
            for (int i = 0; i < bldBurnCount; i++)
            {
                ref var r = ref bldBurns[i];
                if (r.Id != id) continue;
                int pick = -1;
                for (int k = 0; k < lastBurnSpots && k < MaxBurnSpots; k++) if (burnPick[k] == i) pick = k;
                float charReach = r.Char * (r.Span * .9f + r.Radius * .5f) + .02f, glowReach = r.Share * r.Span + .04f;
                return "record band " + r.Band + " char " + r.Char.ToString("0.00") + " share " + r.Share.ToString("0.00") + " span " + r.Span.ToString("0.00") + " radius " + r.Radius.ToString("0.00")
                    + " top " + r.Top.ToString("0.00") + " lim " + (math.max(charReach, glowReach) + .08f).ToString("0.00") + " seen " + (markClock - r.Seen).ToString("0.0") + " s ago, collapsed " + r.Collapsed
                    + ", blind " + r.Blind + ", openings " + (r.Openings?.Count ?? 0) + ", in shader " + pick + "/" + lastBurnSpots;
            }
            return "no record (" + bldBurnCount + " records)";
        }

        /// <summary>The fire records' heat, their smouldering ruins, and this frame's char, glow and soot for the shaders.</summary>
        void DrawBuildingBurn(Bounds bounds)
        {
            if (bldBurnCount == 0 || PerfFlags.OffBldSurface)
            {
                if (lastBurnSpots != 0) { Shader.SetGlobalFloat(BldBurnCountId, 0f); lastBurnSpots = 0; }
                return;
            }
            float dtf = math.min(Time.deltaTime, .1f);
            for (int i = 0; i < bldBurnCount; i++)
            {
                ref var r = ref bldBurns[i];
                bool fed = markClock - r.Seen < 1.2f && !r.Collapsed;
                float target = fed ? (r.Band <= 0 ? .6f : r.Band == 1 ? .75f : r.Band == 2 ? .9f : 1f) : 0f;
                r.Heat += (target - r.Heat) * math.saturate(dtf * (target > r.Heat ? .5f : .12f));
                if (!fed && markClock - r.Seen > 240f) { bldBurns[i] = bldBurns[--bldBurnCount]; i--; continue; }
                // a fallen building: the fire bursts out of the fall, then the rubble burns down to a smoulder (CollapseFire); as
                // before (-perf-off collapse2) it smoulders in its ruin a minute and a half
                if (r.Collapsed && BodiesOn)
                {
                    float age = markClock - r.CollapsedAt;
                    if (!PerfFlags.OffCollapse2) CollapseFire(r, age, dtf);
                    else if (age < 90f)
                    {
                        float k = 1f - age / 90f;
                        for (int s = 0; s < 3; s++)
                        {
                            float a = Hash01(r.Id, 500 + s) * 6.283f, d = r.Radius * (.15f + .45f * Hash01(r.Id, 510 + s));
                            KeepFlame((0x30000000 ^ (r.Id * 256)) + 244 + s, BodySmoulder, new float3(r.P.x + math.cos(a) * d, r.Ground + .01f, r.P.z + math.sin(a) * d),
                                .08f + .06f * Hash01(r.Id, 520 + s), .12f + .1f * k, math.saturate(.25f + .55f * k * (.6f + .4f * Surge(r.Id, 530 + s))));
                        }
                    }
                }
            }
            // the nearest to the view focus
            int n = 0;
            for (int i = 0; i < bldBurnCount; i++)
            {
                float dx = bldBurns[i].P.x - ViewFocus.x, dz = bldBurns[i].P.z - ViewFocus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d2 = dx * dx + dz * dz;
                if (d2 > (ViewDistance * 1.6f + 6f) * (ViewDistance * 1.6f + 6f)) continue;
                if (n < MaxBurnSpots) { burnPick[n++] = i; continue; }
                int far = 0; float farD = -1f;
                for (int k = 0; k < n; k++)
                {
                    float ex = bldBurns[burnPick[k]].P.x - ViewFocus.x, ez = bldBurns[burnPick[k]].P.z - ViewFocus.z;
                    if (viewPeriod > 0f) ex -= viewPeriod * math.round(ex / viewPeriod);
                    if (ex * ex + ez * ez > farD) { farD = ex * ex + ez * ez; far = k; }
                }
                if (d2 < farD) burnPick[far] = i;
            }
            int soot = 0, wins = 0;
            bool rooms = !PerfFlags.OffBldInterior && ViewDistance < 60f;
            for (int k = 0; k < n; k++)
            {
                ref var r = ref bldBurns[burnPick[k]];
                math.sincos(r.Yaw, out float sn, out float cs);
                float3 rp = r.P; float rg = r.Ground;
                float shift = 0f;
                var oo = r.Openings[r.Origin].Center;
                var ow = MapSpace.W(new float3(rp.x + oo.x * cs + oo.z * sn, rg + oo.y, rp.z - oo.x * sn + oo.z * cs));
                if (wrapNow && periodNow > 0f) shift = periodNow * math.round((camXNow - ow.x) / periodNow);
                ow.x += shift;
                float charReach = r.Char * (r.Span * .9f + r.Radius * .5f) + .02f;
                float glowReach = r.Share * r.Span + .04f;
                burnA[k] = new Vector4(ow.x, ow.y, ow.z, charReach);
                // (rework10: a building whose record was young, or reset by a repair, charred one flat black outside its burn's
                // reach, in the fire light map's branch) the whole footprint is the record's: outside the reach it keeps its paint;
                // a fallen one's record covers its rubble only (a new building raised on the plot is not charred by the old fire)
                burnB[k] = new Vector4(r.Heat, glowReach, r.Ground, r.Ground + (r.Collapsed ? .12f : math.max(r.Top, .1f)));
                var cw = MapSpace.W(new float3(rp.x, rg, rp.z));
                burnE[k] = new Vector4(cw.x + shift, cw.y, cw.z, r.Radius * 1.1f + .03f);
                // the roof holes (kept once burned through: a hole stays when the fire dies back), in Unity world
                burnC[k] = BreachGpu(r.Collapsed ? default : r.Breach, shift);
                burnD[k] = BreachGpu(r.Collapsed ? default : r.Breach2, shift);
                // the soot over each opening the fire has burned out of (the origin's darkest)
                int burnt = r.Soot < .02f || r.Blind || r.Collapsed ? 0 : math.min(r.Order.Length, (int)math.ceil(r.MaxShare * r.Order.Length));
                for (int j = 0; j < burnt && soot < MaxSoot; j++)
                {
                    var o = r.Openings[r.Order[j]];
                    float amount = r.Soot * (1f - .45f * j / math.max(1f, burnt)) * (.75f + .25f * Hash01(r.Id, 600 + j));
                    float h = math.clamp(math.max(r.Top - o.Top, (o.Top - o.Bottom) * 2.2f), .05f, .22f) * (.45f + .55f * r.Soot);   // up the wall to the eaves
                    var at = MapSpace.W(new float3(rp.x + o.Center.x * cs + o.Center.z * sn, rg + o.Top - .006f, rp.z - o.Center.x * sn + o.Center.z * cs));
                    at.x += shift;
                    float nx = o.Normal.x * cs + o.Normal.z * sn, nz = -o.Normal.x * sn + o.Normal.z * cs;   // map
                    sootGpu[soot++] = new SootGpu { A = new float4(at, o.HalfW * 1.4f + .005f), B = new float4(nx, h, -nz, amount) };
                }
                // the rooms behind the windows the fire has reached: smoke and glow, fire, or the dark of a burnt-out room
                if (!rooms || r.Collapsed || r.Comp == null || r.Blind) continue;
                for (int j = 0; j < r.Openings.Count && wins < MaxBurnWin; j++)
                {
                    float age = WindowAge(r, j);
                    int stage = WindowStage(age);
                    if (stage < 0) continue;
                    var o = r.Openings[j];
                    float prog = stage == 0 ? math.saturate(age / .4f) : stage == 1 ? WindowVigour(age) : math.saturate((age - 2f) / 2.5f);
                    var c = MapSpace.W(new float3(rp.x + o.Center.x * cs + o.Center.z * sn, rg + (o.Top + o.Bottom) * .5f, rp.z - o.Center.x * sn + o.Center.z * cs));
                    c.x += shift;
                    float nx = o.Normal.x * cs + o.Normal.z * sn, nz = -o.Normal.x * sn + o.Normal.z * cs;   // map
                    burnWinGpu[wins++] = new BurnWinGpu
                    {
                        A = new float4(c, o.HalfW),
                        B = new float4(nx, -nz, (o.Top - o.Bottom) * .5f, stage + math.min(prog, .99f)),
                        C = new float4(Hash01(r.Id, 1200 + j) * 97f, r.Heat, .88f + .24f * Hash01(r.Id, 1230 + j), math.clamp(o.HalfW * 2.4f, .05f, .12f)),
                    };
                }
            }
            Shader.SetGlobalVectorArray(BldBurnAId, burnA);
            Shader.SetGlobalVectorArray(BldBurnBId, burnB);
            Shader.SetGlobalVectorArray(BldBurnCId, burnC);
            Shader.SetGlobalVectorArray(BldBurnDId, burnD);
            Shader.SetGlobalVectorArray(BldBurnEId, burnE);
            Shader.SetGlobalFloat(BldBurnCountId, n);
            Shader.SetGlobalFloat(BldInteriorOffId, PerfFlags.OffBldInterior ? 1f : 0f);
            lastBurnSpots = n;
            if (wins > 0) DrawBurnWindows(bounds, wins);
            if (soot == 0) return;
            if (!sootTried)
            {
                sootTried = true;
                var sh = Resources.Load<Shader>("Shaders/SootStreak");
                if (sh != null && sh.isSupported)
                {
                    sootMaterial = new Material(sh) { name = "SE soot streaks" };
                    sootBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxSoot, Marshal.SizeOf<SootGpu>());
                    sootMesh = new Mesh { name = "SE soot quad" };
                    sootMesh.SetVertices(new[] { new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) });
                    sootMesh.SetUVs(0, new[] { new Vector2(-1, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(-1, 1) });
                    sootMesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
                    sootMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
                }
            }
            if (sootMaterial == null) return;
            sootBuffer.SetData(sootGpu, 0, 0, soot);
            sootBlock.SetBuffer(SootId, sootBuffer);
            Graphics.RenderMeshPrimitives(new RenderParams(sootMaterial) { worldBounds = bounds, matProps = sootBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, sootMesh, 0, soot);
        }
        int lastBurnSpots = -1;

        static Vector4 BreachGpu(float4 m, float shift)
        {
            if (m.w <= 0f) return Vector4.zero;
            var w = MapSpace.W(m.xyz);
            return new Vector4(w.x + shift, w.y, w.z, m.w);
        }

        /// <summary>A building coming down (BuildingCollapse): if it was burning, the fire bursts out of the fall: a shower of
        /// sparks and embers, burning debris thrown out, a flare; then the ruin smoulders (DrawBuildingBurn).</summary>
        void BurnCollapse(float3 g, float r)
        {
            if (PerfFlags.OffBldSeats) return;
            for (int i = 0; i < bldBurnCount; i++)
            {
                ref var b = ref bldBurns[i];
                if (b.Collapsed || markClock - b.Seen > 3f || collapseOnly >= 0 && b.Id != collapseOnly) continue;
                float dx = b.P.x - g.x, dz = b.P.z - g.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                if (dx * dx + dz * dz > (r * 1.6f + .1f) * (r * 1.6f + .1f)) continue;
                b.Collapsed = true; b.CollapsedAt = markClock; b.CollapseTop = b.Top;
                float top = math.max(b.Top, .15f);
                // a warm flare out of the fall, soft by day (rework13: by day it washed the whole yard pale yellow), fuller at night
                float gl = math.saturate(Shader.GetGlobalVector(BurnFrontLightId).w);
                FlashLight(g + new float3(0, top * .6f, 0), (1.2f + r) * (.45f + .75f * gl), .9f + r * 1.6f, .1f, .9f);
                int sparks = ViewDistance < 40f ? 46 : 18;
                for (int k = 0; k < sparks; k++)
                {
                    float a = R() * 6.283f, out_ = .1f + R() * .5f;
                    var at = g + new float3((R() - .5f) * r, top * (.3f + R() * .6f), (R() - .5f) * r);
                    var v = new float3(math.cos(a) * out_, .5f + R() * .9f, math.sin(a) * out_) + Wind * .2f;
                    Emit(at, v, .004f + R() * .004f, 0, 1.2f + R() * 1.8f, new float3(1f, .7f, .3f), new float3(.95f, .25f, .04f), 1f, true, 2.6f, .45f, .05f, Streak, default, true);
                }
                // burning debris: heavier pieces thrown out in arcs, falling back glowing
                for (int k = 0; k < (ViewDistance < 40f ? 14 : 6); k++)
                {
                    float a = R() * 6.283f, out_ = .25f + R() * .45f;
                    var at = g + new float3(0, top * (.4f + R() * .4f), 0);
                    Emit(at, new float3(math.cos(a) * out_, .35f + R() * .45f, math.sin(a) * out_), .01f + R() * .008f, 0, .9f + R() * .6f,
                        new float3(1f, .55f, .15f), new float3(.6f, .12f, .02f), 1f, true, 2f, .6f, -1.6f, Streak, default, true);
                }
                // (rework14c-16c: the model left between two frames, its hall and water tower in clear air: a ring round its centre
                // and a cap missed its outlying parts and covered only the upper part) the fall is hidden in one short, dense burst
                // over every part of it, from the ground up: billows round each of its footprint's boxes (the hall, a wing, the
                // tower) low and high and over its roof, at once (the model's chunk redraws a moment after the fall), thinning
                // within ~3 s; and dust rolling out low along the ground round its foot
                if (!PerfFlags.OffExplosionFx) CollapseCover(b, g, r, top);
                // a gout of flame and dark smoke out of the fall (the rework: CollapseFire builds it up and lets it die)
                if (BodiesOn && PerfFlags.OffCollapse2) KeepFlame((0x30000000 ^ (b.Id * 256)) + 220, BodySeat, new float3(g.x, b.Ground + .02f, g.z), math.clamp(r * .6f, .1f, .3f), top * 1.4f, 1f);
                Plume(new float3(g.x, b.Ground + top * .5f, g.z), .6f, PlumeOil, 1f);
                return;
            }
        }

        int collapseOnly = -1;

        /// <summary>The collapse's cover (BurnCollapse): dense smoke and dust over every box of the fallen building's footprint
        /// from the ground up, gone within a few seconds, and a low dust roll out along the ground.</summary>
        void CollapseCover(in BldBurn b, float3 g, float r, float top)
        {
            math.sincos(b.Yaw, out float sn, out float cs);
            float3 bp = b.P; float gy = b.Ground;
            float3 Map(float lx, float lz, float y) => new float3(bp.x + lx * cs + lz * sn, gy + y, bp.z - lx * sn + lz * cs);
            int made = 0;
            void Billow(float3 at, float3 outward, float s)
            {
                if (made++ > 320) return;
                float c = .2f + R() * .08f;   // a brown-grey of smoke and masonry dust
                EmitBlast(at, outward * (.04f + R() * .04f) + new float3(0, .015f + R() * .025f, 0) + Wind * .04f, s * (.9f + R() * .25f), s * .5f, 2.2f + R() * 1.4f,
                    new float3(c, c * .92f, c * .82f), new float3(.5f, .46f, .4f), .97f, 0f, 1.6f, .01f, 24f + R() * 14f, false, .5f, gy);
            }
            System.Collections.Generic.List<FootRect> rects = null;
            bool boxes = b.Type != null && CityRenderer.CollapseWalls(b.Type, out rects);
            int nb = boxes ? rects.Count : 1;
            FootRect Box(int q) => boxes ? rects[q] : new FootRect { X = 0, Z = 0, HalfW = r * .7f, HalfD = r * .7f, Yaw = 0, Top = top };
            // (rework17: a billow fades out over its lowest part and where it meets a wall close behind it, so a ring hugging the
            // walls left the hall's foot and the tower plain through the veil) the walls ringed a little way out, in rows up their
            // height, and their foot by small low billows that stay dense near the ground; spaced wider if a big footprint
            // would need more than ~300
            float est = 0f;
            for (int q = 0; q < nb; q++)
            {
                var fr = Box(q); float bt = math.max(fr.Top > .02f ? fr.Top : top, .1f), s0 = math.clamp(.12f + .4f * bt, .16f, .34f), sf = math.clamp(.08f + .12f * bt, .09f, .14f);
                float per = 4f * (fr.HalfW + fr.HalfD + s0 * 1.2f);
                est += per / (s0 * .8f) * (1f + math.floor(bt / (s0 * .7f))) * 1.7f + 2f * per / (sf * .9f) + 6f;
            }
            float spread = math.max(1f, math.sqrt(est / 300f));
            for (int q = 0; q < nb; q++)
            {
                var fr = Box(q);
                float bt = math.max(fr.Top > .02f ? fr.Top : top, .1f);
                math.sincos(fr.Yaw, out float rs, out float rc);
                float s = math.clamp(.12f + .4f * bt, .16f, .34f);   // a billow about the height of a low hall
                float sf = math.clamp(.08f + .12f * bt, .09f, .14f);   // the foot's
                for (int pass = 0; pass < 3; pass++)
                {
                    // 0 the walls' rows, 1 their foot, 2 an outer ring of rows a billow further out (a second layer)
                    bool foot = pass == 1;
                    float sz = foot ? sf : s, off = foot ? sf * .7f : pass == 2 ? s * 1.25f : s * .6f;
                    float pw = fr.HalfW + off, pd = fr.HalfD + off, per = 4f * (pw + pd);
                    int around = math.clamp((int)math.ceil(per / (sz * (foot ? .9f : pass == 2 ? 1.25f : .8f) * spread)), 4, foot ? 48 : 32);
                    int rows = foot ? 2 : 1 + (int)math.floor(bt / (s * .7f));
                    for (int k = 0; k < around; k++)
                    {
                        float t = (k + R() * .5f) / around * per, u, v; float3 nrm;
                        if (t < 2f * pw) { u = -pw + t; v = pd; nrm = new float3(0, 0, 1); }
                        else if ((t -= 2f * pw) < 2f * pd) { u = pw; v = pd - t; nrm = new float3(1, 0, 0); }
                        else if ((t -= 2f * pd) < 2f * pw) { u = pw - t; v = -pd; nrm = new float3(0, 0, -1); }
                        else { t -= 2f * pw; u = -pw; v = -pd + t; nrm = new float3(-1, 0, 0); }
                        float lx = fr.X + u * rc + v * rs, lz = fr.Z - u * rs + v * rc;
                        var on = new float3(nrm.x * rc + nrm.z * rs, 0, -nrm.x * rs + nrm.z * rc);
                        var outward = new float3(on.x * cs + on.z * sn, 0, -on.x * sn + on.z * cs);
                        for (int row = 0; row < rows; row++)
                            Billow(Map(lx, lz, foot ? sf * (.55f + .8f * row) : s * .5f + row * s * .7f), outward, sz);
                    }
                }
                // over its roof
                int cu = math.clamp((int)math.ceil(fr.HalfW * 2f / (s * 1.1f)), 1, 5), cv = math.clamp((int)math.ceil(fr.HalfD * 2f / (s * 1.1f)), 1, 5);
                for (int i = 0; i < cu; i++)
                    for (int j = 0; j < cv; j++)
                    {
                        float u = ((i + .5f) / cu - .5f) * 2f * fr.HalfW, v = ((j + .5f) / cv - .5f) * 2f * fr.HalfD;
                        Billow(Map(fr.X + u * rc + v * rs, fr.Z - u * rs + v * rc, bt + s * (.1f + .3f * R())), float3.zero, s * 1.1f);
                    }
            }
            // the dust rolling out low along the ground round its foot
            int roll = 16 + (int)(r * 12);
            for (int k = 0; k < roll; k++)
            {
                float a = (k + R() * .6f) / roll * 6.283f;
                var dir = new float3(math.cos(a), 0, math.sin(a));
                float sh = .4f + R() * .1f;
                EmitBlast(g + dir * (r * (.8f + .3f * R())) + new float3(0, .04f, 0), dir * (.3f + R() * .25f) * (.6f + r) + new float3(0, .01f, 0), .12f + R() * .06f, .3f * (.6f + r),
                    2.4f + R() * 1.6f, new float3(sh, sh * .94f, sh * .84f), new float3(.6f, .57f, .52f), .75f, 0f, 1.4f, 0f, 22f + R() * 14f, false, .5f, gy);
            }
        }

        /// <summary>fb/buildingfire (rework12: a building burned to the ground, the server's 'bkill' with no 'bhit', never came
        /// down: its lit rooms, soot and window flames hung in a grid over the empty plot for minutes). Once a fire tick (GameBootstrap),
        /// each burning record whose building has left the store comes down: if it burned in the last 3 s, a collapse (BuildingCollapse:
        /// the dust, the burst out of the fall, then the rubble fire), its own flames going with it; else the record just goes.</summary>
        public void SweepBurnRecords(System.Func<int, bool> stands)
        {
            for (int i = 0; i < bldBurnCount; i++)
            {
                ref var b = ref bldBurns[i];
                if (b.Collapsed || stands(b.Id)) continue;
                if (markClock - b.Seen <= 3f)
                {
                    DouseBuildingFlames(b.Id);
                    collapseOnly = b.Id;   // (BurnCollapse took the first burning record in reach: a burning neighbour could fall instead)
                    BuildingCollapse(new float3(b.P.x, b.Ground, b.P.z), b.Type != null && b.Type.StartsWith("town") ? BuildingRadius("town", b.Radius) : b.Radius);
                    collapseOnly = -1;
                    if (bldBurns[i].Collapsed) continue;
                }
                bldBurns[i] = bldBurns[--bldBurnCount]; i--;
            }
        }

        /// <summary>A building gone: its window, roof and edge flames (its tag + 0-219, BuildingFire.cs) and its breach flames
        /// (BreachFire) die with it in a couple of seconds, small, under the collapse's dust; unfed they faded over ~15 s, hanging
        /// in the air.</summary>
        void DouseBuildingFlames(int id)
        {
            int tag = 0x30000000 ^ (id * 256);
            for (int k = 0; k < 228; k++)
                Douse(k < 220 ? tag + k : 0x10000000 ^ (id * 8 + (k - 220)));
            void Douse(int key)
            {
                if (bodyIndex.TryGetValue(key, out int i)) { bodies[i].Heat = math.min(bodies[i].Heat, .04f); bodies[i].Seen = markClock - 10f; }
            }
        }

        /// <summary>fb/buildingfire rework (the research report's collapse row: a one-off build-up and dissipation, then a rubble
        /// fire decaying to smoulder): 0-.8 s a gout of 3-5 flames over the fall rises to .6-1.15x the building's height,
        /// dying back by 3.5 s into a dark burst of smoke; from 2.5 s the rubble burns as a low field of uneven flamelets over the
        /// footprint (6 near, 3 mid, 1 far), full at first and down to a third over a minute, out by 100 s; from 85 s two or
        /// three dull smouldering flames and grey threads until 150 s. Keys: the building's tag + 220 on.</summary>
        void CollapseFire(in BldBurn r, float age, float dt)
        {
            if (age > 210f) return;
            int tag = 0x30000000 ^ (r.Id * 256), lod = FireLod(r.P);
            float top = math.max(r.CollapseTop, .15f), tick = math.saturate(dt * 7f);
            var g = new float3(r.P.x, r.Ground, r.P.z);
            var up = new float3(0, 1, 0);
            math.sincos(r.Yaw, out float sn, out float cs);
            if (age < 3.5f)
            {
                int ng = lod == 0 ? 5 : lod == 1 ? 3 : 1;
                float rise = math.smoothstep(0f, .8f, age), fall = 1f - math.smoothstep(1.2f, 3.5f, age);
                for (int j = 0; j < ng; j++)
                {
                    float a = Hash01(r.Id, 1100 + j) * 6.283f, d = r.Radius * (j == 0 ? .1f : .3f + .4f * Hash01(r.Id, 1110 + j));
                    var at = g + new float3(math.cos(a) * d, -.03f, math.sin(a) * d);
                    float h = top * (j == 0 ? 1.15f : .6f + .4f * Hash01(r.Id, 1120 + j)) * (.4f + .6f * rise) + .03f;   // (1.2-1.9x stood as a row of columns)
                    PutFlame(tag + 220 + j, ElFlamelet, BodySeat, at, up, math.clamp(r.Radius * (j == 0 ? .9f : .5f), .1f, .36f), h, fall);
                }
                if (age > .6f && R() < tick * 2f) Plume(g + new float3(0, top * .6f, 0), .6f, PlumeOil, 1f);
            }
            if (age > 2.5f && age < 100f)
            {
                float k = age < 60f ? math.lerp(1f, .33f, math.saturate((age - 4f) / 56f)) : .33f * (1f - math.saturate((age - 60f) / 40f));
                k *= math.smoothstep(2.5f, 5f, age);
                int nf = lod == 0 ? 6 : lod == 1 ? 3 : 1;
                for (int j = 0; j < nf; j++)
                {
                    float fx = nf == 1 ? 0f : math.frac(j * .618034f + Hash01(r.Id, 1130)) * 2f - 1f;
                    float fz = nf == 1 ? 0f : ((j + .5f) / nf + (Hash01(r.Id, 1140 + j) - .5f) * .5f / nf) * 2f - 1f;
                    float lx = fx * r.Radius * .72f, lz = fz * r.Radius * .72f;
                    var at = new float3(g.x + lx * cs + lz * sn, 0, g.z - lx * sn + lz * cs);
                    at.y = GroundOr(at) - .02f;
                    float w = math.clamp(r.Radius * .5f / math.sqrt(nf), .05f, .14f) * (.75f + .5f * Hash01(r.Id, 1150 + j)) * (lod == 2 ? 1.5f : 1f);
                    float sg = Surge(r.Id, 1170 + j);
                    float h = (.11f + .15f * k) * Uneven(r.Id, 1160 + j) * (.8f + .35f * sg);
                    PutFlame(tag + 232 + j, ElFlamelet, BodySeat, at, up, w, h + .02f, k * (.8f + .2f * sg));
                }
                // (rework13: the column stopped with the flames at ~66 s and the heap lay clean for minutes) the smoke outlasts the
                // fire: dark and oily while it burns hard, then grey-brown billows off the heap, leaning downwind
                if (R() < tick)
                {
                    float a = R() * 6.283f, d = r.Radius * .45f * R();
                    Plume(g + new float3(math.cos(a) * d, .05f, math.sin(a) * d), .3f + .12f * k, k > .4f ? PlumeOil : PlumeAsh, math.max(k, .55f));
                }
            }
            if (age > 85f)
            {
                float k = math.saturate(1f - (age - 85f) / 65f), thin = math.saturate(1f - (age - 85f) / 125f);
                for (int s = 0; s < 3; s++)
                {
                    float a = Hash01(r.Id, 500 + s) * 6.283f, d = r.Radius * (.15f + .45f * Hash01(r.Id, 510 + s));
                    var at = new float3(g.x + math.cos(a) * d, 0, g.z + math.sin(a) * d);
                    at.y = GroundOr(at) + .005f;
                    if (age < 150f) KeepFlame(tag + 244 + s, BodySmoulder, at, .06f + .05f * Hash01(r.Id, 520 + s), .08f + .07f * k, math.saturate(.2f + .45f * k * (.6f + .4f * Surge(r.Id, 530 + s))));
                    // a grey thread off each smouldering spot, thinning out by 210 s
                    if (R() < tick * .5f) Plume(at, .22f, PlumeThread, .45f + .45f * thin);
                }
            }
        }

        /// <summary>The rooms behind the burning windows (SE/BurnWindow): one quad over each opening's glass, drawing the room
        /// behind it by its stage (smoke and glow, fire, a dark burnt-out room with embers), framed and hidden by whatever is
        /// in front of the glass (the window bars, a wall, a unit).</summary>
        void DrawBurnWindows(Bounds bounds, int wins)
        {
            if (!burnWinTried)
            {
                burnWinTried = true;
                var sh = Resources.Load<Shader>("Shaders/BurnWindow");
                if (sh != null && sh.isSupported)
                {
                    burnWinMaterial = new Material(sh) { name = "SE burning rooms" };
                    burnWinBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxBurnWin, Marshal.SizeOf<BurnWinGpu>());
                    burnWinMesh = new Mesh { name = "SE burning room quad" };
                    burnWinMesh.SetVertices(new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) });
                    burnWinMesh.SetUVs(0, new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) });
                    burnWinMesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
                    burnWinMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
                }
            }
            if (burnWinMaterial == null) return;
            burnWinBuffer.SetData(burnWinGpu, 0, 0, wins);
            burnWinBlock.SetBuffer(BurnWinId, burnWinBuffer);
            Graphics.RenderMeshPrimitives(new RenderParams(burnWinMaterial) { worldBounds = bounds, matProps = burnWinBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, burnWinMesh, 0, wins);
        }

        // ------------------------------------------------------------------ the burning facade's light (rework item 7)
        // The research report: "the faint night ground light is a FireLightMap intensity and falloff question: it should light
        // surfaces rather than tint them". The flame bodies' own splats are soft and broad (a tint over the block); a flaming
        // window or roof breach adds a tight, strong core just out from the wall, so the facade round it, the street under it
        // and the next building are lit and the light falls off within a few tenths of a unit. Stronger as the night darkens
        // (the flames' own emission stays as it is by day). -perf-off bldlight: off.
        const int MaxBldLights = 96;
        readonly float4[] bldLightAt = new float4[MaxBldLights];
        readonly float[] bldLightUntil = new float[MaxBldLights];
        readonly int[] bldLightKey = new int[MaxBldLights];
        readonly float[] bldLightBorn = new float[MaxBldLights];   // (anti-flash: a new light comes up over .5 s, never in a frame)
        int bldLightCount;

        /// <summary>A flaming opening's light (map, just out from the wall) for hold more seconds; key: its flame's key.</summary>
        void BuildingLight(int key, float3 p, float strength, float hold)
        {
            if (PerfFlags.OffBldLight || strength <= .02f) return;
            float until = fxClock + hold;
            int soonest = 0;
            for (int i = 0; i < bldLightCount; i++)
            {
                if (bldLightKey[i] == key) { bldLightAt[i] = new float4(p, strength); bldLightUntil[i] = until; return; }
                if (bldLightUntil[i] < bldLightUntil[soonest]) soonest = i;
            }
            int slot = bldLightCount < MaxBldLights ? bldLightCount++ : bldLightUntil[soonest] < until ? soonest : -1;
            if (slot < 0) return;
            bldLightKey[slot] = key; bldLightAt[slot] = new float4(p, strength); bldLightUntil[slot] = until; bldLightBorn[slot] = fxClock;
        }

        /// <summary>The flaming openings' lights into the fire light map (from FireLightMap's splat, after the bodies').</summary>
        void SplatBuildingBurns(float minX, float minZ, float texel)
        {
            if (PerfFlags.OffBldLight || bldLightCount == 0) return;
            float gloom = math.saturate(Shader.GetGlobalVector(BurnFrontLightId).w);
            float night = math.lerp(1f, 3.2f, gloom);   // (rework8 review: at night the walls and the street round a burning building still read nearly unlit)
            for (int i = 0; i < bldLightCount; i++)
            {
                float fade = math.saturate((bldLightUntil[i] - fxClock) / .4f);
                if (fade <= 0f || bldLightUntil[i] > fxClock + 30f)   // (out, or stale across a clock rebase)
                {
                    bldLightCount--;
                    bldLightAt[i] = bldLightAt[bldLightCount]; bldLightUntil[i] = bldLightUntil[bldLightCount]; bldLightKey[i] = bldLightKey[bldLightCount]; bldLightBorn[i] = bldLightBorn[bldLightCount];
                    i--;
                    continue;
                }
                var s = bldLightAt[i];
                fade *= math.saturate((fxClock - bldLightBorn[i]) / .5f);
                SplatCore(s.xyz, .2f * s.w * fade * night, (.5f + .22f * s.w) * (1f + .45f * gloom), minX, minZ, texel);   // (.13, then 1.6x at night, was too faint to see at night: the walls and the ground round it went black)
            }
        }

        /// <summary>As SplatFire with a tight core: intensity x (1 - (d/range)^4)^2 / (d^2 + .05^2 + .03).</summary>
        void SplatCore(float3 mapPos, float intensity, float range, float minX, float minZ, float texel)
        {
            float x = mapPos.x, dxw = x - ViewFocus.x;
            if (viewPeriod > 0f) x -= viewPeriod * math.round(dxw / viewPeriod);
            float wz = -mapPos.z;
            int x0 = (int)math.floor((x - range - minX) / texel), x1 = (int)math.floor((x + range - minX) / texel);
            int z0 = (int)math.floor((wz - range - minZ) / texel), z1 = (int)math.floor((wz + range - minZ) / texel);
            if (x1 < 0 || z1 < 0 || x0 >= FireMapRes || z0 >= FireMapRes) return;
            x0 = math.max(x0, 0); z0 = math.max(z0, 0); x1 = math.min(x1, FireMapRes - 1); z1 = math.min(z1, FireMapRes - 1);
            float inv = 1f / (range * range);
            for (int j = z0; j <= z1; j++)
            {
                float dz = minZ + (j + .5f) * texel - wz;
                int row = j * FireMapRes;
                for (int i = x0; i <= x1; i++)
                {
                    float dx = minX + (i + .5f) * texel - x;
                    float d2 = dx * dx + dz * dz;
                    float f = d2 * inv;
                    if (f >= 1f) continue;
                    float fall = 1f - f * f;
                    fireMapSum[row + i] += intensity * fall * fall * .5f / (d2 + .0325f);
                }
            }
        }

        void DisposeBuildingBurn()
        {
            burnWinBuffer?.Release(); burnWinBuffer = null;
            if (burnWinMaterial != null) Object.Destroy(burnWinMaterial);
            if (burnWinMesh != null) Object.Destroy(burnWinMesh);
            sootBuffer?.Release(); sootBuffer = null;
            if (sootMaterial != null) Object.Destroy(sootMaterial);
            if (sootMesh != null) Object.Destroy(sootMesh);
        }
    }
}
