using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Input;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Session
{
    /// <summary>
    /// The air wing (airctl lane, 2026-12-28; the user: "There needs to be a better way to select air troops and control
    /// them"). Aircraft were reachable only by clicking them in flight or by a control group, a mixed box of tanks and
    /// helicopters could not be pulled apart, and a selected aircraft showed nothing of the order it was flying.
    /// <list type="bullet">
    /// <item><b>Select the air wing</b> (<c>select_air</c>, J; or the air wing chip on the HUD, Hud.Air.cs): every aircraft
    /// you own, wherever it is. Shift adds them to the selection; pressing it again within 0.4 s brings the camera to them.</item>
    /// <item><b>Split a mixed selection</b>: with aircraft and ground units selected, the same key keeps only the aircraft
    /// and remembers the ground part; pressing it again swaps to the ground part and back (Shift+J keeps only the ground
    /// units). The selection panel offers the same as two buttons.</item>
    /// <item><b>Escort</b> (new order, server actionAir.airEscort): click one of your ground units (or an ally's) and the
    /// aircraft fly over it wherever it goes, attacking enemies that come near it. A right-click on a friendly ground unit
    /// with only aircraft selected gives the same order.</item>
    /// <item><b>Aircraft are easier to click</b>: the pick radius round a drawn aircraft is wider than a ground unit's.</item>
    /// <item><b>Order feedback at altitude</b> (<see cref="DrawAirOrders"/>): for every selected own aircraft a fine line
    /// from where it flies down to what it is doing (its patrol area, the unit it escorts, its target, its base), the order's
    /// area as a dotted ring on the ground, and a small ground mark with a drop line under the aircraft, so its place over
    /// the map reads at every zoom. Order colours: patrol sky blue, attack and strike red, escort green, return white. A
    /// bomber's planned run is drawn as gradient chevrons on the ground (fb/bombchevron, <see cref="BombRunMark"/>).</item>
    /// </list>
    /// Costs: the key and the chip scan the unit store once per use (the chip every quarter second); the overlay draws at
    /// most <see cref="MaxAirOrderLines"/> aircraft, a handful of instances each, into the commander's existing batches.
    /// </summary>
    public sealed partial class Commander
    {
        // the server's AIR_MISSIONS order (actionAir.js): index = the snapshot's mission code
        const int MissionPatrol = 0, MissionRoute = 1, MissionIntercept = 2, MissionScout = 3, MissionSupport = 4, MissionStrike = 5,
            MissionReturn = 6, MissionOrbit = 7, MissionGunRun = 8, MissionAttack = 9, MissionEscort = 10;
        const int MaxAirOrderLines = 64;
        /// <summary>A drawn aircraft is picked this much further out than a ground unit (squared-distance scale: 1/0.55, about 24 px).</summary>
        const float AirPickScale = .55f;

        readonly List<int> splitAir = new List<int>(), splitGround = new List<int>();
        readonly HashSet<long> airMarkDrawn = new HashSet<long>();
        float airWingKeyAt = -10f;

        static bool IsAircraft(in SE.Core.Units.UnitStore.Record u) => u.AirState >= 0;

        /// <summary>Own aircraft by readiness (the HUD's air wing chip). Up: flying; Back: returning or out of fuel; Servicing: refuelling or rearming on the ground; Ready: on the pad, full.</summary>
        public struct AirWingCounts { public int Total, Up, Back, Servicing, Ready, Selected; }

        public AirWingCounts AirWing()
        {
            var c = new AirWingCounts();
            if (session.Spectator) return c;
            var st = session.Units;
            for (int s = 0; s < st.SlotCount; s++)
            {
                ref var u = ref st.Records[s];
                if (!u.InUse || !IsAircraft(u) || !Selectable(u)) continue;
                c.Total++;
                switch (u.AirState)
                {
                    case 2: c.Up++; break;
                    case 3: case 4: c.Back++; break;
                    case 1: c.Servicing++; break;
                    default: c.Ready++; break;
                }
                if (units.Selected.Contains(u.Id)) c.Selected++;
            }
            return c;
        }

        /// <summary>Every own aircraft, map-wide (Shift adds them to the selection). Pressed again within 0.4 s: the camera goes to them.</summary>
        public int SelectAirWing(bool add)
        {
            float now = Time.unscaledTime;
            bool again = now - airWingKeyAt < .4f;
            airWingKeyAt = now;
            if (!add)
            {
                units.Selected.Clear(); SelectedBuildings.Clear(); SelectedCity = -1;
                SelectedObjective = SelectedPickup = SelectedRingSlot = 0; ClearRingPreview();
            }
            int n = 0;
            var st = session.Units;
            for (int s = 0; s < st.SlotCount; s++)
            {
                ref var u = ref st.Records[s];
                if (!u.InUse || !IsAircraft(u) || !Selectable(u)) continue;
                units.Selected.Add(u.Id); n++;
            }
            splitAir.Clear(); splitGround.Clear();
            SelectionChanged?.Invoke();
            if (n == 0) { Say("You have no aircraft", false, now); return 0; }
            if (again && SelectionCentre() is Vector3 c) cam.JumpTo(c);
            return n;
        }

        /// <summary>Whether the selection holds both own aircraft and own ground units (the panel then offers the split).</summary>
        public bool SelectionMixesAir(out int air, out int ground)
        {
            air = ground = 0;
            foreach (int id in units.Selected)
            {
                if (!session.Units.TryGet(id, out var u)) continue;
                if (IsAircraft(u)) air++; else ground++;
            }
            return air > 0 && ground > 0;
        }

        /// <summary>Keep only the aircraft (<paramref name="keepAir"/>) or only the ground units of the selection; the other part is remembered for the swap.</summary>
        public void SplitSelection(bool keepAir)
        {
            splitAir.Clear(); splitGround.Clear();
            foreach (int id in units.Selected)
            {
                if (!session.Units.TryGet(id, out var u)) continue;
                (IsAircraft(u) ? splitAir : splitGround).Add(id);
            }
            if (splitAir.Count == 0 || splitGround.Count == 0) { Say(keepAir ? "No aircraft in the selection" : "No ground units in the selection", false, Time.unscaledTime); return; }
            ApplySplit(keepAir);
        }

        void ApplySplit(bool air)
        {
            var keep = air ? splitAir : splitGround;
            units.Selected.Clear(); SelectedBuildings.Clear(); SelectedCity = -1;
            SelectedObjective = SelectedPickup = SelectedRingSlot = 0; ClearRingPreview();
            foreach (int id in keep) if (session.Units.SlotOf.ContainsKey(id)) units.Selected.Add(id);
            SelectionChanged?.Invoke();
            Say(air ? $"Aircraft only · {units.Selected.Count} · press {InputFacade.KeyFor("select_air")} again for the ground units" : $"Ground units only · {units.Selected.Count}", true, Time.unscaledTime);
        }

        bool SelectionIs(List<int> part)
        {
            int live = 0;
            foreach (int id in part) if (session.Units.SlotOf.ContainsKey(id)) { if (!units.Selected.Contains(id)) return false; live++; }
            return live > 0 && live == units.Selected.Count;
        }

        /// <summary>
        /// The air key (select mode, Commander.Groups.SelectionKeys): swap between the halves of the last split; split a mixed
        /// selection (Shift: keep the ground units); otherwise select the air wing (Shift adds).
        /// </summary>
        void AirWingKey()
        {
            if (!session.ActionRts || session.Spectator || !InputFacade.Action("select_air")) return;
            if (splitAir.Count > 0 && splitGround.Count > 0)
            {
                if (SelectionIs(splitAir)) { ApplySplit(false); return; }
                if (SelectionIs(splitGround)) { ApplySplit(true); return; }
            }
            if (SelectionMixesAir(out _, out _)) { SplitSelection(!InputFacade.Shift); return; }
            SelectAirWing(InputFacade.Shift);
        }

        /// <summary>Escort: click one of your ground units (or an ally's); the aircraft cover it wherever it goes.</summary>
        public void ArmAirEscort() { CancelPatrol(); Begin(Mode.Target, "", new JObject { ["c"] = "airMission", ["mission"] = "escort", ["units"] = "@units" }); }

        /// <summary>
        /// Air attack and escort clicks name the unit under the cursor (picked where it is drawn) so the server does not have
        /// to guess from the ground point: a hostile unit for an attack, a friendly ground unit for an escort.
        /// </summary>
        void AirTargetUnderCursor(JObject cmd)
        {
            if (ProtocolDecoder.Str(cmd["c"]) != "airMission") return;
            string mission = ProtocolDecoder.Str(cmd["mission"]);
            bool escort = mission == "escort";
            if (!escort && mission != "attack") return;
            int id = UnitUnderCursor(InputFacade.MousePosition, escort);
            if (id > 0) cmd["target"] = id;
        }

        /// <summary>The unit drawn nearest the cursor within 22 px: friendly ground units (escort) or hostile units (attack); 0 when none.</summary>
        int UnitUnderCursor(Vector2 mouse, bool friendlyGround, float radius = 22f)
        {
            int best = 0; float bestD = radius * radius;
            var st = session.Units;
            for (int s = 0; s < st.SlotCount; s++)
            {
                ref var u = ref st.Records[s];
                if (!u.InUse) continue;
                if (friendlyGround ? IsAircraft(u) || session.IsHostile(u.Owner) || u.Owner < 0 : !session.IsHostile(u.Owner)) continue;
                if (!ScreenOf(s, out var sp)) continue;
                float d = (sp - mouse).sqrMagnitude;
                if (d < bestD) { bestD = d; best = u.Id; }
            }
            return best;
        }

        /// <summary>
        /// A right-click with only own aircraft selected on a friendly ground unit (within 16 px of where it is drawn): the
        /// aircraft escort it. False (nothing sent) otherwise, and the ordinary order follows.
        /// </summary>
        bool AirEscortOrder(Vector2 mouse, Vector3 point, float time)
        {
            if (units.Selected.Count == 0 || SelectedAircraft().Count != units.Selected.Count) return false;
            int id = UnitUnderCursor(mouse, true, 16f);
            if (id <= 0) return false;
            var cmd = new JObject { ["c"] = "airMission", ["mission"] = "escort", ["units"] = new JArray(SelectedAircraft().ToArray()), ["target"] = id };
            NoteIssued("move", point);
            session.Net?.Command(cmd, r => Say(ReadableError(r) ?? "Escorting", r.Error == null, Time.unscaledTime));
            return true;
        }

        static readonly float4 AirPatrolColor = new float4(.45f, .82f, 1f, .8f), AirAttackColor = new float4(1f, .36f, .28f, .85f),
            AirEscortColor = new float4(.42f, .95f, .58f, .8f), AirReturnColor = new float4(.86f, .9f, .95f, .55f), AirShadowColor = new float4(.85f, .92f, 1f, .45f);

        static float4 AirOrderColor(int mission) => mission switch
        {
            MissionStrike or MissionGunRun or MissionAttack => AirAttackColor,
            MissionEscort => AirEscortColor,
            MissionReturn => AirReturnColor,
            _ => AirPatrolColor,
        };

        /// <summary>A straight line between two map points (with heights), any slope: one box instance.</summary>
        void AirLine(float3 a, float3 b, float4 color, float width)
        {
            float dx = session.World.Grid.DxWrap(a.x, b.x), dy = b.y - a.y, dz = b.z - a.z;
            float len = math.sqrt(dx * dx + dy * dy + dz * dz);
            if (len < .03f) return;
            var dir = new float3(dx, dy, -dz) / len;   // Unity space (map z is Unity -z)
            var up = math.abs(dir.y) > .95f ? new float3(0f, 0f, 1f) : new float3(0f, 1f, 0f);
            var mid = MapSpace.W(new float3(a.x + dx * .5f, a.y + dy * .5f, a.z + dz * .5f));
            routeLines.Add(InstanceData.TRS(mid, quaternion.LookRotationSafe(dir, up), new float3(width, width, len), color));
        }

        /// <summary>
        /// True for a selected own aircraft whose order DrawAirOrders draws (patrol, escort, attack, strike, return): its
        /// server route (a patrol's racetrack, a jet's orbit legs) is left out of the ground route lines, which read as a
        /// tangle of slabs under a wing on station.
        /// </summary>
        bool AirOrderShown(int id)
        {
            if (SE.Runtime.PerfFlags.OffAirCtl || !session.Units.TryGet(id, out var u) || !IsAircraft(u) || u.Owner != session.CivId) return false;
            return u.AirMission >= 0 && u.AirMission != MissionOrbit;
        }

        // aircombat (2026-12-28): a bomber's run, as the server plans it (actionFlight bomberRuns, the air array's slots 2 and 5:
        // heading code -(1 + mrad + 10000 bay open), aim code -(2 + x10 * 8192 + z10)). The stick's marks (BOMB_MARKS: 10
        // bombs .36 apart, each of radius .78) and the bomb's forward throw (releaseLead, about one map unit at the run's speed).
        const int StickBombs = 10; const float StickSpacing = .36f, StickRadius = .78f, StickLineUp = 7f, StickLead = 1f;

        // fb/bombchevron (2026-12-29; the user: "change the bombing run line to something more resembling the gradient chevrons
        // for the tide attack lanes", and no coloured washes on the ground): the run in the chevron language of the Black Tide's
        // gate lanes (HordeTelegraphs.Gates / Chevrons): soft-edged chevrons with no wash between them, pointing down the run, faint where
        // the bomber lines up and brightening toward the release point and the target, in the order's own colour.
        /// <summary>Width of the approach and egress lanes (map units); the stick's band is a blast wide (2 x <see cref="StickRadius"/>).</summary>
        const float RunLaneWidth = .8f;
        /// <summary>A chevron tile's length per unit of its width: every chevron has the same shape (the stick's wider band has longer ones).</summary>
        const float RunTileAspect = .75f;
        /// <summary>The brightest chevron's opacity per unit of the order colour's alpha (subtle: the user dislikes coloured washes).</summary>
        const float RunStrength = .75f;
        /// <summary>How far a tile sits above the ground under it (the decal shader also pulls it toward the eye).</summary>
        const float RunLift = .025f;
        const int RunMaxTiles = 24;
        /// <summary>The chevrons' colour at full night: the order colour lifted toward a pale salmon, as the lit decal darkens with the land.</summary>
        static readonly float3 RunNightRgb = new float3(1f, .7f, .6f);
        static readonly int RunUnitNightId = Shader.PropertyToID("_SE_UnitNight");   // Atmosphere: x is how much it is night
        // per-stretch scratch (no allocation per frame): heights at each tile edge (centre, left and right edge of the band),
        // and per tile the slope across it and how far the ground bulges over its chord
        readonly float[] runC = new float[RunMaxTiles + 1], runL = new float[RunMaxTiles + 1], runR = new float[RunMaxTiles + 1];
        readonly float[] runDy = new float[RunMaxTiles], runBulge = new float[RunMaxTiles];
        InstanceBatch bombLanes;
        Material bombLaneMat;
        Texture2D bombLaneTex;
        bool bombLaneTried;

        /// <summary>A bomb run's frame on the map: the aim point, the heading (unit vector) and where the glint is along it.</summary>
        struct RunFrame { public float X, Z, Fx, Fz, Glint; public float3 Rgb; }

        /// <summary>
        /// The run on the ground for an own bomber, as gradient chevrons pointing down the run (one instanced decal batch, the
        /// same SE/GroundDecal path as the Tide's lanes): a narrow lane from where it lines up (faint) to the release point
        /// (brighter), where the first bomb leaves the bay and the lane widens to a bomb's blast for the stick's footprint over
        /// the target (brightest at the release point), then a narrow egress fading out past it. A slow glint runs down the run
        /// every 2.4 s, lighting the chevrons in turn (up to 1.7 times as bright); the stick brightens while the bay is open. -perf-off bombchevron: the old
        /// dashed lines.
        /// </summary>
        void BombRunMark(int headingCode, int aimCode, float nearX, float4 color, float lineW, float time)
        {
            var g = session.World.Grid;
            int hv = -headingCode - 1, av = -aimCode - 2;
            if (hv < 0 || av < 0) return;
            if (SE.Runtime.PerfFlags.OffBombChevron || BombLanes() == null) { BombRunDashes(hv, av, nearX, color, lineW); return; }
            float h = (hv % 10000) / 1000f;
            bool open = hv >= 10000;   // on the run with the bay open: the stick is falling
            // at night the lit decal darkens with the land: lift the colour toward a pale salmon and a little stronger, so the run
            // reads as well as the order lines over it (which units' moonlit lift brightens)
            float night = Mathf.Clamp01(Shader.GetGlobalVector(RunUnitNightId).x);
            var f = new RunFrame { X = g.NearX(av / 8192 / 10f, nearX), Z = (av % 8192) / 10f, Fx = Mathf.Sin(h), Fz = Mathf.Cos(h), Rgb = math.lerp(color.xyz, RunNightRgb, .55f * night) };
            float first = -(StickBombs - 1) * .5f * StickSpacing, last = -first, release = first - StickLead;
            // stronger from far out, where the run is small on screen (the texture's mips keep the strokes bold too), and there the
            // faint ends (line-up, egress) come up so the whole run still reads as one line of chevrons beside a Tide lane
            float far = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(14f, 45f, cam.Distance));
            float a = color.w * RunStrength * (1f + .2f * night) * Mathf.Lerp(1f, 1.5f, far);
            // the glint: a soft wave down the whole run, from short of the line-up point to past the egress
            f.Glint = Mathf.Lerp(-StickLineUp - 1.5f, last + StickRadius + 4f, Mathf.Repeat(time / 2.4f, 1f));
            // the approach: from where it lines up to the release point, chevrons evenly spaced (the first tile starts where a whole
            // number of them ends exactly at the release point)
            float tileA = RunLaneWidth * RunTileAspect;
            int na = Mathf.Clamp(Mathf.RoundToInt((release + StickLineUp) / tileA), 1, RunMaxTiles);
            RunTiles(f, release - na * tileA, tileA, na, RunLaneWidth, a * Mathf.Lerp(.06f, .3f, far), a * Mathf.Lerp(.7f, .85f, far), 1.8f);
            // the stick: a blast wide, from the release point to the far edge of the last bomb's blast
            float stickLen = last + StickRadius - release, wS = 2f * StickRadius, hot = open ? 1.2f : 1f;
            int ns = Mathf.Clamp(Mathf.RoundToInt(stickLen / (wS * RunTileAspect)), 1, RunMaxTiles);
            RunTiles(f, release, stickLen / ns, ns, wS, a * hot, a * .82f * hot, 1f);
            // the egress: past the target, fading out
            RunTiles(f, last + StickRadius, tileA, 4, RunLaneWidth, a * Mathf.Lerp(.5f, .65f, far), a * Mathf.Lerp(.04f, .2f, far), 1.3f);
        }

        /// <summary>
        /// One stretch of a bomb run as chevron tiles: <paramref name="n"/> tiles of <paramref name="len"/> along the run from
        /// <paramref name="s0"/> (map units from the aim point), <paramref name="width"/> wide, their opacity eased from
        /// <paramref name="i0"/> to <paramref name="i1"/> (exponent <paramref name="ease"/>) and lifted where the glint is. Each
        /// tile is an affine quad: its ends lie on the run's centre line on the ground, its cross axis follows the slope across
        /// the run, and it is raised by as much as the ground bulges over it (a crest, a corner on a side slope); neighbours share
        /// that raise at their common edge, so the band lies on the ground in one piece (no steps, gaps or tiles cut by a hill).
        /// </summary>
        void RunTiles(in RunFrame f, float s0, float len, int n, float width, float i0, float i1, float ease)
        {
            var w = session.World;
            n = Mathf.Min(n, RunMaxTiles);
            float hw = width * .5f, cx = f.Fz, cz = -f.Fx;   // across the run (map x, z)
            for (int k = 0; k <= n; k++)
            {
                float s = s0 + k * len, px = f.X + f.Fx * s, pz = f.Z + f.Fz * s;
                runC[k] = w.GroundHeight(px, pz);
                runL[k] = w.GroundHeight(px - cx * hw, pz - cz * hw);
                runR[k] = w.GroundHeight(px + cx * hw, pz + cz * hw);
            }
            for (int k = 0; k < n; k++)
            {
                float s = s0 + (k + .5f) * len, dy = (runR[k] - runL[k] + runR[k + 1] - runL[k + 1]) * .5f;
                // how far the ground rises above the tile's plane: at its middle and at its four corners
                float bulge = w.GroundHeight(f.X + f.Fx * s, f.Z + f.Fz * s) - (runC[k] + runC[k + 1]) * .5f;
                bulge = math.max(bulge, math.max(runL[k] - runC[k] + dy * .5f, runR[k] - runC[k] - dy * .5f));
                bulge = math.max(bulge, math.max(runL[k + 1] - runC[k + 1] + dy * .5f, runR[k + 1] - runC[k + 1] - dy * .5f));
                runDy[k] = dy; runBulge[k] = math.max(0f, bulge);
            }
            for (int k = 0; k < n; k++)
            {
                float sa = s0 + k * len, sm = sa + len * .5f;
                float liftA = RunLift + math.max(runBulge[k], k > 0 ? runBulge[k - 1] : 0f);
                float liftB = RunLift + math.max(runBulge[k], k + 1 < n ? runBulge[k + 1] : 0f);
                float ya = runC[k] + liftA, yb = runC[k + 1] + liftB;
                float t = n > 1 ? k / (n - 1f) : 1f;
                float gq = (sm - f.Glint) / 1.1f, glint = math.exp(-gq * gq);
                float alpha = math.min(1f, math.lerp(i0, i1, math.pow(t, ease)) * (1f + .7f * glint));
                // Unity space (map z is Unity -z): local x across (u), local z down the run (v), the quad's centre between its ends
                float mx = f.X + f.Fx * sm, mz = f.Z + f.Fz * sm;
                bombLanes.Add(new InstanceData
                {
                    Row0 = new float4(cx * width, 0f, f.Fx * len, mx),
                    Row1 = new float4(runDy[k], 1f, yb - ya, (ya + yb) * .5f),
                    Row2 = new float4(-cz * width, 0f, -f.Fz * len, -mz),
                    Color = new float4(f.Rgb, alpha),
                });
            }
        }

        /// <summary>The bomb runs' decal batch (SE/GroundDecal, one chevron per tile), made on first use; null without the shader.</summary>
        InstanceBatch BombLanes()
        {
            if (bombLaneTried) return bombLanes;
            bombLaneTried = true;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) return null;
            bombLaneTex = RunLaneTexture();
            // drawn right after the ground's own marks (worn tracks, craters, scorch: Geometry-4..-2) and before units, shrubs and
            // trees (Geometry and AlphaTest), so they stand over the paint instead of being tinted where they are lower than the
            // decal's lift (the Tide lanes' queue, 2460, paints low shrubs and hulls)
            bombLaneMat = new Material(shader) { name = "SE bomb run chevrons", enableInstancing = true, renderQueue = (int)RenderQueue.Geometry - 1 };
            bombLaneMat.SetTexture("_MainTex", bombLaneTex);
            bombLanes = new InstanceBatch(SE.Runtime.Effects.FadingMarks.Quad("SE bomb run quad"), bombLaneMat, 48)
            { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };   // as the Tide lanes
            return bombLanes;
        }

        /// <summary>
        /// One chevron per tile, pointing along +v (down the run), in the Tide lane texture's language (HordeTelegraphs.Texture(2))
        /// with a gradient of its own: a crisp bright leading edge (the chevron's front, a rounded tip), fading softly to nothing
        /// behind it, the arms fading out toward their ends at the lane's sides, and nothing between the chevrons (no coloured
        /// wash on the ground). Distances are measured square to the edge in world proportions (a tile is 4/3 as wide as long),
        /// so the arms' edge is as crisp as the tip's. The chevron lies wholly inside the tile, so tiles join without a seam.
        /// White: the instance colour tints it. The mips keep the strokes' coverage (each level's alpha leans to the brightest of
        /// the four texels under it), so the chevrons stay bold from far out instead of fading into the grass.
        /// </summary>
        static Texture2D RunLaneTexture()
        {
            const int S = 256;
            // in tile lengths, square to the leading edge; Body is the opacity just behind the bright lip (blending is in linear
            // light, where .45 already looks about two thirds as strong as the lip, so the fade behind it is eased in by a square)
            const float Edge = .018f, Bright = .045f, Trail = .36f, Body = .45f;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            { name = "SE bomb run chevron", wrapModeU = TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S - .5f, v = (y + .5f) / S, au = Mathf.Abs(u);
                    // the leading edge: the tip forward at v .82 on the axis, the arms swept back to v .31 at the sides
                    float r = Mathf.Sqrt(u * u + .0016f), lead = .86f - 1.1f * r;
                    float slope = RunTileAspect * 1.1f * au / r;   // the edge's slope in world proportions (along per across)
                    float behind = (lead - v) / Mathf.Sqrt(1f + slope * slope);   // tile lengths behind the edge, square to it
                    float a;
                    if (behind < 0f) a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f + behind / Edge));   // ahead of the edge: crisp
                    else
                    {
                        float fade = Mathf.Clamp01(1f - behind / Trail);
                        a = Mathf.Lerp(1f, Body, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((behind - Bright * .35f) / Bright))) * fade * fade;   // the bright lip, then the soft fade behind it
                    }
                    a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((au - .26f) / .24f));   // the arms fade toward their ends
                    a *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(v / .05f));   // never cut by the tile's back edge
                    px[y * S + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(a)));
                }
            t.SetPixels32(px, 0);
            for (int level = 1, n = S / 2; n >= 1; level++, n /= 2)
            {
                var mip = new Color32[n * n];
                int row = 2 * n;   // the level above, one row
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        int q = 2 * y * row + 2 * x;
                        int a0 = px[q].a, a1 = px[q + 1].a, a2 = px[q + row].a, a3 = px[q + row + 1].a;
                        float mean = (a0 + a1 + a2 + a3) * .25f, max = Mathf.Max(Mathf.Max(a0, a1), Mathf.Max(a2, a3));
                        mip[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Lerp(mean, max, .6f)));
                    }
                t.SetPixels32(mip, level);
                px = mip;
            }
            t.Apply(false, true);
            return t;
        }

        /// <summary>DrawActionOverlay, after <see cref="DrawAirOrders"/>: the bomb runs' chevrons.</summary>
        void DrawBombLanes(WrapImages images) { if (bombLanes != null && bombLanes.Count > 0) bombLanes.DrawImages(images); }

        void DisposeBombLanes()
        {
            bombLanes?.Dispose(); bombLanes = null;
            if (bombLaneMat != null) UnityEngine.Object.Destroy(bombLaneMat);
            if (bombLaneTex != null) UnityEngine.Object.Destroy(bombLaneTex);
        }

        /// <summary>
        /// -perf-off bombchevron (the run before fb/bombchevron): a dashed approach from where it lines up, a release bar where
        /// the first bomb leaves the bay, the stick's footprint (a band as wide as a bomb's blast, a dot at each bomb) along the
        /// line over the target, and a short egress past it.
        /// </summary>
        void BombRunDashes(int hv, int av, float nearX, float4 color, float lineW)
        {
            var w = session.World; var g = w.Grid;
            float h = (hv % 10000) / 1000f;
            float ax = g.NearX(av / 8192 / 10f, nearX), az = (av % 8192) / 10f;
            float fx = Mathf.Sin(h), fz = Mathf.Cos(h);   // forward along the run (map x, z)
            float3 At(float s, float c) { float px = ax + fx * s + fz * c, pz = az + fz * s - fx * c; return new float3(px, w.GroundHeight(px, pz) + .05f, pz); }
            float first = -(StickBombs - 1) * .5f * StickSpacing, last = -first, release = first - StickLead;
            var dim = new float4(color.xyz, color.w * .55f);
            // the approach: dashes from the line-up point to the release bar
            for (float s = -StickLineUp; s < release - .05f; s += .5f)
                AirLine(At(s, 0), At(Mathf.Min(s + .3f, release), 0), dim, lineW);
            // the release bar across the line, and its arrowhead pointing down the run
            AirLine(At(release, -.42f), At(release, .42f), color, lineW * 1.6f);
            AirLine(At(release + .3f, 0), At(release + .05f, -.18f), color, lineW);
            AirLine(At(release + .3f, 0), At(release + .05f, .18f), color, lineW);
            AirLine(At(release, 0), At(first, 0), color, lineW);
            // the footprint: the band each side, its ends, a dot at every bomb
            for (int side = -1; side <= 1; side += 2)
                for (float s = first - StickRadius; s < last + StickRadius - .01f; s += .45f)
                    AirLine(At(s, side * StickRadius), At(Mathf.Min(s + .45f, last + StickRadius), side * StickRadius), dim, lineW * .8f);
            AirLine(At(first - StickRadius, -StickRadius), At(first - StickRadius, StickRadius), dim, lineW * .8f);
            AirLine(At(last + StickRadius, -StickRadius), At(last + StickRadius, StickRadius), dim, lineW * .8f);
            for (int k = 0; k < StickBombs; k++) rings.Add(InstanceData.TRS(MapSpace.W(At(first + k * StickSpacing, 0)), 0, new float3(.16f), color));
            // the egress past the target
            for (float s = last + .3f; s < last + 2.4f; s += .5f) AirLine(At(s, 0), At(s + .25f, 0), dim, lineW * .8f);
        }

        /// <summary>A dotted ring on the ground (an order's area).</summary>
        void AirAreaRing(float x, float z, float radius, float4 color, float time)
        {
            var w = session.World;
            int n = Mathf.Clamp(Mathf.RoundToInt(radius * 2f * Mathf.PI / .3f), 16, 96);
            float spin = time * .12f;
            for (int k = 0; k < n; k++)
            {
                float a = spin + k * Mathf.PI * 2f / n, px = x + Mathf.Sin(a) * radius, pz = z + Mathf.Cos(a) * radius;
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(px, w.GroundHeight(px, pz) + .03f, pz)), 0, new float3(.11f), color));
            }
        }

        /// <summary>
        /// Per frame (DrawActionOverlay): the selected own aircraft's orders at altitude, and a ground mark under each.
        /// Markers are shared: aircraft flying the same order on the same place draw one ring and one area.
        /// </summary>
        void DrawAirOrders(float time)
        {
            bombLanes?.Clear();   // fb/bombchevron: before any early return, so a run is never left drawn
            if (units.Selected.Count == 0 || session.Spectator || SE.Runtime.PerfFlags.OffAirCtl) return;
            var w = session.World; var g = w.Grid;
            airMarkDrawn.Clear();
            int drawn = 0;
            // line widths follow the zoom, so a line reads as a line close up and does not vanish far out
            float lineW = Mathf.Clamp(cam.Distance * .0016f, .004f, .02f);
            foreach (int id in units.Selected)
            {
                if (drawn >= MaxAirOrderLines) break;
                if (!session.Units.TryGet(id, out var u) || !IsAircraft(u) || u.Owner != session.CivId) continue;
                if (!units.TryGetDrawnPoint(session.Units, id, out var xz, out float alt)) continue;
                drawn++;
                float x = g.NearX(xz.x, cam.Focus.x), z = xz.y, ground = w.GroundHeight(x, z);
                var plane = new float3(x, ground + alt, z);
                if (alt > .12f)
                {
                    // the ground mark and drop line: where over the map it flies
                    rings.Add(InstanceData.TRS(MapSpace.W(new float3(x, ground + .03f, z)), 0, new float3(.32f), AirShadowColor));
                    AirLine(new float3(x, ground + .03f, z), new float3(x, plane.y - .08f, z), new float4(AirShadowColor.xyz, .3f), lineW * .5f);
                }
                int m = u.AirMission;
                if (m < 0 || m == MissionOrbit) continue;
                // where the order is: the escorted unit or the attack target as drawn, else the order's hex
                float tx, tz, ty; bool unitMark = false;
                if ((m == MissionEscort || m == MissionAttack) && u.AirUnit > 0 && units.TryGetDrawnPoint(session.Units, u.AirUnit, out var txz, out float talt))
                { tx = g.NearX(txz.x, x); tz = txz.y; ty = w.GroundHeight(tx, tz) + talt; unitMark = true; }
                else if (u.AirMissionTile >= 0 && u.AirMissionTile < g.N)
                { tx = g.NearX(g.CenterX(u.AirMissionTile), x); tz = g.CenterZ(u.AirMissionTile); ty = w.GroundHeight(tx, tz); }
                else continue;
                var color = AirOrderColor(m);
                AirLine(plane, new float3(tx, ty + .05f, tz), color, lineW);
                long key = (long)m << 40 | (uint)(unitMark ? u.AirUnit : u.AirMissionTile + (1 << 30));
                if (!airMarkDrawn.Add(key)) continue;
                if (u.AirArea < 0 && u.AirUnit < -1) BombRunMark(u.AirArea, u.AirUnit, x, color, lineW, time);   // aircombat: a bomber's run
                float area = u.AirArea / 10f;
                if (area > 0f) AirAreaRing(tx, tz, area, new float4(color.xyz, color.w * .8f), time);
                float pulse = .5f + .05f * Mathf.Sin(time * 5f);
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(tx, ty + .04f, tz)), 0, new float3(m == MissionReturn ? .8f : pulse), color));
                if (m == MissionStrike || m == MissionGunRun || m == MissionAttack)
                    for (int k = 0; k < 4; k++)
                    {   // the target's crosshair ticks
                        float a = k * Mathf.PI * .5f, sx = Mathf.Sin(a), sz = Mathf.Cos(a);
                        AirLine(new float3(tx + sx * .3f, ty + .05f, tz + sz * .3f), new float3(tx + sx * .55f, ty + .05f, tz + sz * .55f), color, .02f);
                    }
            }
        }
    }
}
