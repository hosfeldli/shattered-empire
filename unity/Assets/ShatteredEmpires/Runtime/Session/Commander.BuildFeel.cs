using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Input;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Session
{
    /// <summary>
    /// fb/buildfeel (2026-12-28, user: "building them isn't very easy and it's unrewarding visually"): placing a build-wheel
    /// defence is quicker and clearer.
    /// <list type="bullet">
    /// <item><b>Auto-facing:</b> the ghost faces out from your nearest base (in steps of 15°) until you rotate it yourself, so a
    /// defence needs no rotating in the usual case.</item>
    /// <item><b>Line snap:</b> near one of your field defences the ghost lines up beside it, one spacing along its row (up to
    /// three), facing the same way, with a guide line from the neighbour; Alt places freely.</item>
    /// <item><b>Ctrl+drag to place a line</b> (fb/defpass2: only with Ctrl held at the press): press, drag and release to lay a row of the armed defence at its spacing (up to 12),
    /// facing out from your base (or the way you rotated it). Each spot is checked by the server as the line moves (green
    /// valid, red refused, amber waiting) and the cost of the row shows at the cursor; a plain click places one at once, on the press.</item>
    /// <item><b>Feedback:</b> every accepted placement stamps the spot (a warm ring closing onto the footprint, the ghost
    /// "settling", CityRenderer.StampPlacement), with a thud and a puff of dust.</item>
    /// </list>
    /// fb/defpass2 (user: placing on release is not okay): a plain click places on the press again; only a Ctrl press waits for
    /// the release (a Ctrl+click without a drag places one there). -perf-off buildfeel: as before.
    /// </summary>
    public sealed partial class Commander
    {
        bool fieldYawManual;
        // line snap (set each frame by UpdateFieldPreview)
        bool fieldGuide;
        Vector3 fieldGuideFrom, fieldGuideTo;
        // the press and the line drag
        bool fieldPress;
        Vector2 fieldPressScreen;
        Vector3 fieldPressGround;
        /// <summary>A line of defences is being dragged out (the HUD shows its count and cost; the overlay its spots).</summary>
        public bool FieldLineActive { get; private set; }
        readonly List<Vector3> fieldLine = new List<Vector3>(12);
        readonly List<int> fieldLineState = new List<int>(12);   // 0 waiting, 1 valid, 2 refused
        float fieldLineYaw, fieldLineAskAt;
        int fieldLineToken, fieldLineRefused;
        string fieldLineReason, fieldLineHint = "";
        const int MaxLine = 12;

        static bool BuildFeelOn => !PerfFlags.OffBuildFeel;

        float DefRadius(string type) => ProtocolDecoder.Float(session.Defs?["BUILDINGS"]?[type]?["radius"], .3f);

        /// <summary>The gap between two defences of these types placed side by side (their radii and a lane between).</summary>
        float FieldSpacing(string a, string b) => Mathf.Max(.5f, DefRadius(a) + DefRadius(b) + .16f);

        /// <summary>Your nearest base centre within 30 units of p (false when none).</summary>
        bool NearestOwnBase(Vector3 p, out Vector2 at)
        {
            at = default;
            var g = session.World.Grid;
            float best = 30f * 30f;
            bool found = false;
            foreach (var s in session.Objectives.Values)
            {
                if (!s.IsBase || s.Owner != session.CivId || s.Memory) continue;
                float dx = g.DxWrap(s.X, p.x), dz = p.z - s.Z, d = dx * dx + dz * dz;
                if (d >= best) continue;
                best = d; at = new Vector2(s.X, s.Z); found = true;
            }
            return found;
        }

        /// <summary>The heading that faces out from your nearest base at p, in 15° steps (the current yaw when there is none or p is at its centre).</summary>
        float AutoFieldYaw(Vector3 p)
        {
            if (!NearestOwnBase(p, out var at)) return FieldYaw;
            float dx = session.World.Grid.DxWrap(at.x, p.x), dz = p.z - at.y;
            if (dx * dx + dz * dz < .09f) return FieldYaw;
            const float Step = Mathf.PI / 12f;
            return Mathf.Round(Mathf.Atan2(dx, dz) / Step) * Step;
        }

        /// <summary>
        /// The line snap: the nearest of your positioned field defences within 1.7 of p. When p lies along its row (across its
        /// facing) the spot moves to one, two or three spacings along the row, exactly on it, and takes its facing.
        /// </summary>
        bool LineSnap(string type, ref Vector3 p, out float yaw)
        {
            yaw = FieldYaw;
            fieldGuide = false;
            if (InputFacade.Alt) return false;
            var g = session.World.Grid;
            BuildingRecord near = default;
            float best = 1.7f * 1.7f;
            bool found = false;
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (b.Owner != session.CivId || !b.HasPosition || b.Memory || b.IsWall || b.Type == "city_turret" || !RoadRuleApplies(b.Type)) continue;
                float dx = g.DxWrap(b.X, p.x), dz = p.z - b.Z, d = dx * dx + dz * dz;
                if (d >= best) continue;
                best = d; near = b; found = true;
            }
            if (!found) return false;
            float spacing = FieldSpacing(type, near.Type);
            float ny = near.HasYaw ? near.Yaw : 0f;
            var f = new Vector2(Mathf.Sin(ny), Mathf.Cos(ny)); var r = new Vector2(Mathf.Cos(ny), -Mathf.Sin(ny));
            var d2 = new Vector2(g.DxWrap(near.X, p.x), p.z - near.Z);
            float t = Vector2.Dot(d2, r), u = Vector2.Dot(d2, f);
            if (Mathf.Abs(u) > .42f || Mathf.Abs(t) < spacing * .45f) return false;
            int k = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(t) / spacing), 1, 3);
            var at = new Vector2(near.X, near.Z) + r * (Mathf.Sign(t) * k * spacing);
            p = new Vector3(g.NearX(at.x, p.x), p.y, at.y);
            yaw = ny;
            fieldGuide = true;
            fieldGuideFrom = new Vector3(near.X, 0, near.Z); fieldGuideTo = p;
            return true;
        }

        /// <summary>
        /// Per frame while a field defence is armed (from UpdateFieldPreview): the press, the drag and the release. True while a
        /// line is being dragged (the caller then shows its end as the ghost and asks nothing for the cursor).
        /// </summary>
        bool FieldLineTick(float time, bool overUi)
        {
            if (!BuildFeelOn) { fieldPress = false; FieldLineActive = false; return false; }
            if (!fieldPress) return false;
            var mouse = InputFacade.MousePosition;
            if (!FieldLineActive && (mouse - fieldPressScreen).sqrMagnitude > 18f * 18f) FieldLineActive = true;
            if (FieldLineActive && cam.TryGround(mouse, out var end)) BuildFieldLine(fieldPressGround, end);
            if (FieldLineActive) AskFieldLine(time);
            if (!InputFacade.LeftHeld || InputFacade.LeftUp)
            {
                bool line = FieldLineActive && fieldLine.Count >= 2;
                fieldPress = false; FieldLineActive = false;
                if (line) PlaceFieldLine(time); else FieldBuildClick(time);
                fieldLine.Clear(); fieldLineState.Clear();
                return false;
            }
            if (!FieldLineActive) return false;
            if (fieldLine.Count == 0) return true;   // the pointer is off the ground: keep the press, ask nothing
            // the ghost model stands at the line's far end
            var g = session.World.Grid;
            var last = fieldLine[fieldLine.Count - 1];
            FieldPreviewParcel = new BaseParcel { Tile = g.TileAt(last.x, last.z), X = last.x, Z = last.z, Yaw = fieldLineYaw, Width = .9f, Depth = .9f };
            FieldPreviewValid = fieldLineState[fieldLineState.Count - 1] != 2;
            FieldPreviewSnapped = false; FieldPreviewFresh = false;
            fieldGuide = false;
            return true;
        }

        /// <summary>A Ctrl press with a field defence armed (PointMode): a drag lays a line, a Ctrl+click places one on release.</summary>
        void FieldPressBegin()
        {
            if (FieldPreviewParcel == null) return;
            fieldPress = true; FieldLineActive = false;
            fieldPressScreen = InputFacade.MousePosition;
            fieldPressGround = FieldPreviewCursor;   // the snapped ask point, so a line can start beside an existing defence
        }

        void BuildFieldLine(Vector3 a, Vector3 b)
        {
            var g = session.World.Grid;
            string type = Option;
            float spacing = FieldSpacing(type, type);
            var dir = new Vector2(g.DxWrap(a.x, b.x), b.z - a.z);
            float length = dir.magnitude;
            int n = Mathf.Clamp(Mathf.FloorToInt(length / spacing + .5f) + 1, 1, MaxLine);
            if (length < 1e-3f) dir = new Vector2(1, 0); else dir /= length;
            // facing: across the line, out from your base (or toward the way the ghost was turned)
            var f = new Vector2(dir.y, -dir.x);
            Vector2 want;
            if (!fieldYawManual && NearestOwnBase(a, out var home)) want = new Vector2(g.DxWrap(home.x, a.x), a.z - home.y);
            else want = new Vector2(Mathf.Sin(FieldYaw), Mathf.Cos(FieldYaw));
            if (Vector2.Dot(f, want) < 0) f = -f;
            float yaw = Mathf.Atan2(f.x, f.y);
            bool changed = n != fieldLine.Count || Mathf.Abs(Mathf.DeltaAngle(yaw * Mathf.Rad2Deg, fieldLineYaw * Mathf.Rad2Deg)) > .5f;
            if (!changed && n > 1)
            {
                var lastWas = fieldLine[n - 1];
                float ex = g.DxWrap(lastWas.x, a.x + dir.x * spacing * (n - 1)), ez = a.z + dir.y * spacing * (n - 1) - lastWas.z;
                changed = ex * ex + ez * ez > .0025f;
            }
            if (!changed) return;
            fieldLine.Clear(); fieldLineState.Clear();
            for (int i = 0; i < n; i++)
            {
                float x = a.x + dir.x * spacing * i, z = a.z + dir.y * spacing * i;
                fieldLine.Add(new Vector3(g.NearX(x, a.x), 0, z)); fieldLineState.Add(0);
            }
            fieldLineYaw = yaw; fieldLineToken++; fieldLineAskAt = 0f;
            fieldLineHint = "";
        }

        /// <summary>Ask the server about every spot of the line (at most about three times a second, only after it changed).</summary>
        void AskFieldLine(float time)
        {
            if (fieldLine.Count == 0 || time < fieldLineAskAt || session.Net == null) return;
            bool waiting = false;
            foreach (int s in fieldLineState) waiting |= s == 0;
            if (!waiting) return;
            fieldLineAskAt = time + .3f;
            int token = fieldLineToken, serial = fieldToolSerial;
            string type = Option;
            for (int i = 0; i < fieldLine.Count; i++)
            {
                if (fieldLineState[i] != 0) continue;
                int at = i;
                session.Net.Command(new JObject { ["c"] = "fieldPreview", ["type"] = type, ["point"] = Point(fieldLine[i]), ["yaw"] = fieldLineYaw }, r =>
                {
                    if (token != fieldLineToken || serial != fieldToolSerial || at >= fieldLineState.Count) return;
                    bool ok = r.Error == null && ProtocolDecoder.Bool(r.Raw?["placement"]?["valid"]);
                    fieldLineState[at] = ok ? 1 : 2;
                    if (!ok && fieldLineReason == null) fieldLineReason = PlacementRefusal(r.ErrorCode, r.Error, type);
                    fieldLineHint = "";
                });
            }
        }

        /// <summary>The HUD line while a row is dragged: how many, the cost, what is refused.</summary>
        string FieldLineHint()
        {
            if (fieldLineHint.Length > 0) return fieldLineHint;
            int ok = 0, bad = 0;
            foreach (int s in fieldLineState) { if (s == 2) bad++; else ok++; }
            var def = session.Defs?["BUILDINGS"]?[Option];
            string name = ProtocolDecoder.Str(def?["name"], Option);
            int materials = ProtocolDecoder.Int(def?["cost"]?["materials"]) * ok, energy = ProtocolDecoder.Int(def?["cost"]?["energy"]) * ok;
            fieldLineHint = $"{ok} × {name} · {materials} Materials" + (energy > 0 ? $" · {energy} Energy" : "") + (bad > 0 ? $" · {bad} refused" : "")
                + " · release to build · right-click cancels";
            return fieldLineHint;
        }

        /// <summary>Send the line: one fieldBuild per spot not refused, then one summary of what went up.</summary>
        void PlaceFieldLine(float time)
        {
            if (TargetCommand == null || session.Net == null) return;
            var g = session.World.Grid;
            string type = Option;
            string name = ProtocolDecoder.Str(session.Defs?["BUILDINGS"]?[type]?["name"], type);
            float radius = DefRadius(type);
            int sent = 0, answered = 0, placed = 0;
            string refusal = null;
            var spots = new List<Vector3>();
            for (int i = 0; i < fieldLine.Count; i++) if (fieldLineState[i] != 2) spots.Add(fieldLine[i]);
            if (spots.Count == 0) { Say(fieldLineReason ?? "No spot on that line can be built on", false, time); fieldLineReason = null; return; }
            fieldLineReason = null;
            foreach (var p in spots)
            {
                var cmd = (JObject)TargetCommand.DeepClone();
                Bind(cmd, g.TileAt(p.x, p.z));
                cmd["point"] = Point(p);
                cmd["yaw"] = fieldLineYaw;
                sent++;
                session.Net.Command(cmd, r =>
                {
                    answered++;
                    if (r.Error == null)
                    {
                        placed++;
                        float x = ProtocolDecoder.Float(r.Raw?["placement"]?["x"], p.x), z = ProtocolDecoder.Float(r.Raw?["placement"]?["z"], p.z);
                        SE.Runtime.Cities.CityRenderer.StampPlacement(x, z, radius * 2f, placed == 1);
                    }
                    else refusal ??= PlacementRefusal(r.ErrorCode, r.Error, type);
                    if (answered < sent) return;
                    string text = placed == 0 ? refusal ?? "Nothing could be built there" : $"{placed} × {name} going up" + (placed < sent ? $" · {sent - placed} refused" + (refusal != null ? ": " + refusal : "") : "");
                    Say(text, placed > 0, Time.unscaledTime);
                });
            }
            if (!InputFacade.Shift) Cancel();
            else { fieldAnswered = false; fieldPreviewType = null; }
        }

        /// <summary>The line's spots and the snap guide, in the action overlay (Commander.Action.cs DrawActionOverlay).</summary>
        void DrawFieldFeel(System.Action<float, float, float, float4> ring, System.Action<float3, float3, float4, float> line, System.Func<float, float, float3> at, float time)
        {
            if (!BuildFeelOn || Current != Mode.Target) return;
            if (FieldLineActive)
            {
                float d = DefRadius(Option) * 2f;
                for (int i = 0; i < fieldLine.Count; i++)
                {
                    var p = fieldLine[i];
                    int s = fieldLineState[i];
                    var c = s == 1 ? Valid : s == 2 ? Invalid : new float4(Amber.xyz, Amber.w * (.6f + .4f * Mathf.Sin(time * 8f)));
                    ring(p.x, p.z, d, c);
                    ring(p.x, p.z, d + .06f, new float4(c.xyz, c.w * .5f));
                    // a short tick showing which way the row faces
                    var tip = new float3(p.x + Mathf.Sin(fieldLineYaw) * d * .75f, 0, p.z + Mathf.Cos(fieldLineYaw) * d * .75f);
                    line(at(p.x, p.z), at(tip.x, tip.z), c, .01f);
                    if (i > 0) line(at(fieldLine[i - 1].x, fieldLine[i - 1].z), at(p.x, p.z), new float4(Amber.xyz, .35f), .006f);
                }
            }
            else if (fieldGuide && FieldPreviewParcel != null)
                line(at(fieldGuideFrom.x, fieldGuideFrom.z), at(fieldGuideTo.x, fieldGuideTo.z), new float4(Valid.xyz, .55f), .008f);
        }
    }
}
