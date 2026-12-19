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
    /// Air orders (workstream D). With aircraft selected, the patrol key (P by default, which otherwise pauses)
    /// arms patrol planning: each left click drops a waypoint; Shift-click keeps adding, a plain click places the
    /// last one and sends the route. Enter or the patrol key again sends what is placed; right-click sends it too
    /// (or cancels with no waypoints); Esc cancels. The server ({c:'patrol', units, points}) flies a looping
    /// circuit through the waypoints (one waypoint: a station orbit), refuels on its own and resumes, and pulls
    /// waypoints beyond fuel range back toward the nearest base; the clamped route is shown for a moment.
    ///
    /// R14 (2026-12-18, user: "when you select flying troops they should be able to be sent back to base when the base is
    /// clicked on, have their movements be either strike, attack, or patrol, with patrol set an area where they will engage
    /// enemies"): the selection strip (Hud.Air.cs) offers Strike (click a point: one pass, then home), Attack (click an
    /// enemy: engage it until it dies or the passes run out, rearming between) and Patrol. In patrol planning a drag
    /// draws the patrol circle (centre at the press, radius to the release) and a plain click a default circle; the
    /// aircraft hold the area and engage what enters it ({c:'airMission', mission:'patrol', point, radius}).
    /// Shift-clicks still lay out a waypoint route. A right-click on an own airfield or headquarters sends the selected
    /// aircraft to land there ({c:'airMission', mission:'return', base}; Commander.Action.cs ActionContextOrder).
    /// </summary>
    public sealed partial class Commander
    {
        const int MaxPatrolWaypoints = 8;
        readonly List<Vector3> patrolPoints = new List<Vector3>();
        readonly List<Vector3> patrolShown = new List<Vector3>();
        readonly List<int> airScratch = new List<int>();
        float patrolShownUntil;
        bool patrolArmed;
        // R14 area patrol: the circle being dragged (centre, screen point of the press) and the one just sent
        const float DefaultPatrolRadius = 3f, MinPatrolRadius = 1.5f, MaxPatrolRadius = 8f;
        bool circleDrag;
        Vector3 circleCentre, circleShownCentre;
        Vector2 circleScreen;
        float circleShownRadius;

        /// <summary>The air order being placed: "strike", "attack", "patrol", or null (the HUD lights its button).</summary>
        public string AirOrderArmed => patrolArmed ? "patrol"
            : Current == Mode.Target && ProtocolDecoder.Str(TargetCommand?["c"]) == "airMission" ? ProtocolDecoder.Str(TargetCommand["mission"]) : null;

        /// <summary>R14 Strike: click a point; each aircraft makes one pass on it (the bomber a rolling bomb run), then flies home.</summary>
        public void ArmAirStrike() { CancelPatrol(); Begin(Mode.Target, "", new JObject { ["c"] = "airMission", ["mission"] = "strike", ["units"] = "@units" }); }

        /// <summary>R14 Attack: click an enemy; the aircraft engage it until it dies, landing to rearm when their passes run out.</summary>
        public void ArmAirAttack() { CancelPatrol(); Begin(Mode.Target, "", new JObject { ["c"] = "airMission", ["mission"] = "attack", ["units"] = "@units" }); }

        /// <summary>R14 Patrol: drag a circle (or click for a default one; Shift-click for a waypoint route).</summary>
        public void ArmAirPatrol()
        {
            if (SelectedAircraft().Count == 0) { Say("Select aircraft to patrol.", false, Time.unscaledTime); return; }
            if (Current != Mode.Select) Cancel();
            patrolArmed = true; circleDrag = false;
            patrolPoints.Clear();
        }

        /// <summary>R14: every selected own aircraft flies home to land, to base <paramref name="baseId"/> when it can take them (0: the nearest).</summary>
        public void AirReturn(int baseId)
        {
            var air = new JArray();
            var defs = session.Defs?["UNITS"];
            foreach (int id in units.Selected)
                if (session.Units.TryGet(id, out var u) && u.Owner == session.CivId && ProtocolDecoder.Bool(defs?[session.Units.Types.Name(u.TypeIndex)]?["air"])) air.Add(id);
            if (air.Count == 0 || session.Net == null) return;
            var cmd = new JObject { ["c"] = "airMission", ["mission"] = "return", ["units"] = air };
            if (baseId > 0) cmd["base"] = baseId;
            session.Net.Command(cmd, r => Say(r.Error ?? (baseId > 0 ? "Returning to that base" : "Returning to base"), r.Error == null, Time.unscaledTime));
        }

        /// <summary>
        /// R14: a right-click on an own airfield or headquarters with aircraft selected sends them there to land. The ground
        /// units of a mixed selection are left in <paramref name="cmd"/> (units) for the ordinary order; true when none are left.
        /// </summary>
        bool AirHomeOrder(BuildingRecord home, JObject cmd, Vector3 point, float time)
        {
            if (home.Owner != session.CivId || !(home.Type == "airfield" || home.Type == "town" || home.Type == "advanced_lab")) return false;
            var defs = session.Defs?["UNITS"];
            var rest = new JArray();
            int air = 0;
            foreach (int id in units.Selected)
            {
                if (!session.Units.TryGet(id, out var u)) continue;
                if (u.Owner == session.CivId && ProtocolDecoder.Bool(defs?[session.Units.Types.Name(u.TypeIndex)]?["air"])) air++;
                else rest.Add(id);
            }
            if (air == 0) return false;
            AirReturn(home.Id);
            NoteIssued("move", point);
            if (rest.Count == 0) return true;
            cmd["units"] = rest;
            return false;
        }

        /// <summary>True while waypoints are being placed (the mode hint and cursor follow it).</summary>
        public bool PatrolPlanning => patrolArmed;

        /// <summary>Waypoints placed so far while planning a patrol (the tool chip shows n/8).</summary>
        public int PatrolWaypointCount => patrolPoints.Count;

        /// <summary>
        /// The patrol key shares P with pause: while own aircraft are selected (or a patrol is being planned)
        /// the key belongs to the patrol and the interface must not pause.
        /// </summary>
        public bool PatrolKeyClaimed => session.ActionRts && !session.Spectator && Current == Mode.Select
            && InputFacade.KeyFor("air_patrol") == InputFacade.KeyFor("pause") && (patrolArmed || SelectedAircraft().Count > 0);

        /// <summary>Own selected aircraft that can patrol (one-way drones cannot).</summary>
        List<int> SelectedAircraft()
        {
            airScratch.Clear();
            var defs = session.Defs?["UNITS"];
            foreach (int id in units.Selected)
            {
                if (!session.Units.TryGet(id, out var u) || u.Owner != session.CivId) continue;
                string type = session.Units.Types.Name(u.TypeIndex);
                if (type != "oneway_drone" && ProtocolDecoder.Bool(defs?[type]?["air"])) airScratch.Add(id);
            }
            return airScratch;
        }

        /// <summary>Select-mode input while aircraft are selected. Returns true when it used this frame's input.</summary>
        bool AirPatrolInput(float time, bool overUi)
        {
            if (!session.ActionRts || session.Spectator) { patrolArmed = false; return false; }
            bool key = InputFacade.Action("air_patrol");
            if (!patrolArmed)
            {
                if (!key || SelectedAircraft().Count == 0) return false;
                patrolArmed = true;
                patrolPoints.Clear();
                return true;
            }
            if (SelectedAircraft().Count == 0) { CancelPatrol(); return false; }
            if (InputFacade.Pressed(KeyCode.Escape)) { EscapeFrame = Time.frameCount; CancelPatrol(); return true; }
            if (key || InputFacade.Pressed(KeyCode.Return) || (!overUi && InputFacade.RightDown))
            {
                if (patrolPoints.Count > 0) SendPatrol(); else CancelPatrol();
                return true;
            }
            if (!overUi && InputFacade.LeftDown && cam.TryGround(InputFacade.MousePosition, out var p))
            {
                circleDrag = true; circleCentre = p; circleScreen = InputFacade.MousePosition;
                return true;
            }
            if (circleDrag && !InputFacade.LeftHeld)
            {
                // released: a drag is an area patrol of that radius; a click a waypoint (Shift, or a route under way) or a default circle
                circleDrag = false;
                bool dragged = (InputFacade.MousePosition - circleScreen).magnitude > 14f;
                if (dragged && cam.TryGround(InputFacade.MousePosition, out var edge))
                {
                    float dx = session.World.Grid.DxWrap(circleCentre.x, edge.x), dz = edge.z - circleCentre.z;
                    SendAreaPatrol(circleCentre, Mathf.Clamp(Mathf.Sqrt(dx * dx + dz * dz), MinPatrolRadius, MaxPatrolRadius));
                }
                else if (InputFacade.Shift || patrolPoints.Count > 0)
                {
                    patrolPoints.Add(circleCentre);
                    if (!InputFacade.Shift || patrolPoints.Count >= MaxPatrolWaypoints) SendPatrol();
                }
                else SendAreaPatrol(circleCentre, DefaultPatrolRadius);
            }
            return true;
        }

        void CancelPatrol() { patrolArmed = false; circleDrag = false; patrolPoints.Clear(); }

        /// <summary>R14: hold the circle and engage what enters it ({c:'airMission', mission:'patrol', point, radius}).</summary>
        void SendAreaPatrol(Vector3 centre, float radius)
        {
            var ids = SelectedAircraft();
            var cmd = new JObject { ["c"] = "airMission", ["mission"] = "patrol", ["units"] = new JArray(ids.ToArray()), ["point"] = Point(centre), ["radius"] = radius };
            patrolShown.Clear();
            circleShownCentre = centre; circleShownRadius = radius;
            patrolShownUntil = Time.unscaledTime + 2.5f;
            CancelPatrol();
            if (session.Net == null) return;
            session.Net.Command(cmd, r =>
            {
                float now = Time.unscaledTime;
                if (r.Error != null) { circleShownRadius = 0; Say(r.Error, false, now); return; }
                var info = r.Raw?["patrol"] as JObject;
                if (info?["route"] is JArray route && route.Count > 0 && route[0] is JArray a && a.Count >= 2)
                    circleShownCentre = new Vector3(ProtocolDecoder.Float(a[0]), 0, ProtocolDecoder.Float(a[1]));
                string note = ProtocolDecoder.Str(info?["note"], "");
                Feedback = note.Length > 0 ? note : "Patrolling the area: engaging anything that enters it";
                FeedbackGood = note.Length == 0;
                FeedbackUntil = now + (note.Length > 0 ? 3f : 1.5f);
            });
        }

        void SendPatrol()
        {
            var ids = SelectedAircraft();
            var points = new JArray();
            foreach (var p in patrolPoints) points.Add(Point(p));
            var cmd = new JObject { ["c"] = "patrol", ["units"] = new JArray(ids.ToArray()), ["points"] = points };
            int count = patrolPoints.Count;
            patrolShown.Clear(); patrolShown.AddRange(patrolPoints); circleShownRadius = 0;
            patrolShownUntil = Time.unscaledTime + 2.5f;
            CancelPatrol();
            if (session.Net == null) return;
            session.Net.Command(cmd, r =>
            {
                float now = Time.unscaledTime;
                if (r.Error != null) { patrolShown.Clear(); Say(r.Error, false, now); return; }
                var info = r.Raw?["patrol"] as JObject;
                if (info?["route"] is JArray route)
                {
                    patrolShown.Clear();
                    foreach (var q in route)
                        if (q is JArray a && a.Count >= 2) patrolShown.Add(new Vector3(ProtocolDecoder.Float(a[0]), 0, ProtocolDecoder.Float(a[1])));
                    patrolShownUntil = now + 2.5f;
                }
                string note = ProtocolDecoder.Str(info?["note"], "");
                // a clamp is a warning, not a refusal: amber text, the order stands
                Feedback = note.Length > 0 ? note : count == 1 ? "Patrolling the area" : $"Patrol set · {count} waypoints";
                FeedbackGood = note.Length == 0;
                FeedbackUntil = now + (note.Length > 0 ? 3f : 1.5f);
            });
        }

        string PatrolHint()
        {
            string key = InputFacade.KeyFor("air_patrol").ToString();
            return $"Patrol · drag a circle to patrol an area (click: default size) · or Shift-click waypoints for a route ({patrolPoints.Count}/{MaxPatrolWaypoints}) · {key}, Enter or right-click sends · Esc cancels";
        }

        /// <summary>Waypoint rings and a dotted loop: the route being placed, then the accepted (clamped) route briefly.</summary>
        void DrawPatrolOverlay(float time)
        {
            var w = session.World;
            if (!w.Ready) return;
            DrawPatrolCircle(time);
            List<Vector3> pts;
            bool live = patrolArmed;
            if (live) pts = patrolPoints;
            else if (patrolShown.Count > 0 && Time.unscaledTime < patrolShownUntil) pts = patrolShown;
            else return;
            float fade = live ? 1f : Mathf.Clamp01(patrolShownUntil - Time.unscaledTime);
            var col = new float4(.45f, .82f, 1f, .9f * fade);
            var dot = new float4(.45f, .82f, 1f, .6f * fade);
            void Mark(float x, float z, float size, float4 c) =>
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(x, w.GroundHeight(x, z) + .03f, z)), 0, new float3(size), c));
            var list = new List<Vector3>(pts);
            int placed = list.Count;
            if (live && cam.TryGround(InputFacade.MousePosition, out var cursor)) list.Add(cursor);
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                Mark(a.x, a.z, i < placed ? .6f : .45f + .05f * Mathf.Sin(time * 6f), col);
                if (list.Count < 2 || (live && i == list.Count - 1 && list.Count == 2)) continue;
                var b = list[(i + 1) % list.Count];   // the circuit closes back on the first waypoint
                float dx = w.Grid.DxWrap(a.x, b.x), dz = b.z - a.z, len = Mathf.Sqrt(dx * dx + dz * dz);
                int dots = Mathf.Min(24, Mathf.FloorToInt(len / .5f));
                for (int k = 1; k < dots; k++) { float t = k / (float)dots; Mark(a.x + dx * t, a.z + dz * t, .14f, dot); }
            }
        }

        /// <summary>R14: the area patrol circle being dragged (live radius), then the one just sent, as a dotted ring with a centre mark.</summary>
        void DrawPatrolCircle(float time)
        {
            var w = session.World;
            Vector3 c; float radius, fade;
            if (patrolArmed && circleDrag)
            {
                c = circleCentre; fade = 1f;
                radius = MinPatrolRadius;
                if (cam.TryGround(InputFacade.MousePosition, out var edge) && (InputFacade.MousePosition - circleScreen).magnitude > 14f)
                {
                    float ex = w.Grid.DxWrap(c.x, edge.x), ez = edge.z - c.z;
                    radius = Mathf.Clamp(Mathf.Sqrt(ex * ex + ez * ez), MinPatrolRadius, MaxPatrolRadius);
                }
            }
            else if (!patrolArmed && circleShownRadius > 0 && Time.unscaledTime < patrolShownUntil)
            { c = circleShownCentre; radius = circleShownRadius; fade = Mathf.Clamp01(patrolShownUntil - Time.unscaledTime); }
            else return;
            var col = new float4(.45f, .82f, 1f, .9f * fade);
            var dot = new float4(.45f, .82f, 1f, .65f * fade);
            rings.Add(InstanceData.TRS(MapSpace.W(new float3(c.x, w.GroundHeight(c.x, c.z) + .03f, c.z)), 0, new float3(.5f), col));
            int n = Mathf.Clamp(Mathf.RoundToInt(radius * 2f * Mathf.PI / .45f), 16, 120);
            float spin = time * .15f;
            for (int k = 0; k < n; k++)
            {
                float a = spin + k * Mathf.PI * 2f / n, x = c.x + Mathf.Sin(a) * radius, z = c.z + Mathf.Cos(a) * radius;
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(x, w.GroundHeight(x, z) + .03f, z)), 0, new float3(.16f), dot));
            }
        }
    }
}
