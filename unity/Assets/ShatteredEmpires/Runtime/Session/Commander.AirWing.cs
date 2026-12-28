using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Input;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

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
    /// the map reads at every zoom. Order colours: patrol sky blue, attack and strike red, escort green, return white.</item>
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

        /// <summary>
        /// The run line on the ground for an own bomber: a dashed approach from where it lines up, a release bar where the
        /// first bomb leaves the bay, the stick's footprint (a band as wide as a bomb's blast, a dot at each bomb) along the
        /// line over the target, and a short egress past it.
        /// </summary>
        void BombRunMark(int headingCode, int aimCode, float nearX, float4 color, float lineW)
        {
            var w = session.World; var g = w.Grid;
            int hv = -headingCode - 1, av = -aimCode - 2;
            if (hv < 0 || av < 0) return;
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
                if (u.AirArea < 0 && u.AirUnit < -1) BombRunMark(u.AirArea, u.AirUnit, x, color, lineW);   // aircombat: a bomber's run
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
