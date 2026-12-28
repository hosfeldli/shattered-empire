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
    /// fb/infra 2026-12-28: the Infrastructure tool (the dock's Infrastructure button, T), whose wheel replaced the Terrain wheel (the earthworks brush moved to its outer arc).
    /// The wheel (Hud.Base TerrainWheelItems) arms <see cref="Mode.Road"/> with Option "road:dirt|gravel|paved" or
    /// "bridge:foot|trestle|girder"; the server's <c>roadBuild</c> takes the quality and bridge type (server
    /// infrastructure.js), plans the way and answers each preview with the accepted links (their bridge type on a span),
    /// the skipped ones, the cost, the seconds, the steepest grade and where the ends snapped.
    /// <list type="bullet">
    /// <item><b>Roads:</b> click a start (it snaps onto a road within a hex), then the ghost follows the cursor along the route
    /// the server plans (easy grades, joining the network); click again to build. Or drag a free route. Shift keeps the tool
    /// and chains the next road from where this one ended.</item>
    /// <item><b>Bridges:</b> hover a river: the shortest crossing there is previewed bank to bank; click to build it. Or drag /
    /// click two banks.</item>
    /// <item><b>The ghost:</b> the road surface in its quality's width and colour following the ground, bridge spans with their
    /// deck, piers or floats and abutments in the type's look, red where a link is skipped; the snapped ends ringed.</item>
    /// <item><b>River classes:</b> while the tool is armed every river hex near the view is marked: red a deep river (vehicles
    /// need a bridge), green a shallow ford (every unit crosses).</item>
    /// </list>
    /// </summary>
    public sealed partial class Commander
    {
        /// <summary>The road quality and bridge type last chosen (a road's crossings use the bridge type, a bridge's approach the quality).</summary>
        public static string InfraQuality = "paved", InfraBridge = "girder";
        bool infraAnchorSet, infraMoved;
        Vector3 infraAnchor, infraDown;
        string infraSentKey = "";
        int infraBridges;
        float infraGrade;
        bool infraHasEnds;
        Vector3 infraEndA, infraEndB;
        readonly List<Vector3> infraPoints = new List<Vector3>(8);

        /// <summary>Arm the Infrastructure tool: "road:&lt;quality&gt;" or "bridge:&lt;type&gt;".</summary>
        public void BeginInfrastructure(string option)
        {
            if (option.StartsWith("road:")) InfraQuality = option.Substring(5);
            else if (option.StartsWith("bridge:")) InfraBridge = option.Substring(7);
            Begin(Mode.Road, option);
        }

        /// <summary>Captures (GameBootstrap.FeedbackShots 'infra'): the road's first click, set without the mouse.</summary>
        public void FbInfraAnchor(Vector3 p) { infraAnchorSet = true; infraAnchor = p; infraSentKey = ""; }

        public bool InfraBridgeMode => Current == Mode.Road && Option != null && Option.StartsWith("bridge:");

        void ResetInfra()
        {
            infraAnchorSet = infraMoved = false; infraSentKey = ""; infraBridges = 0; infraGrade = 0; infraHasEnds = false;
            infraPoints.Clear();
        }

        JToken InfraDefs => session.Defs?["RULESET"]?["infrastructure"];

        JToken InfraEntry(string list, string key)
        {
            if (InfraDefs?[list] is JArray arr) foreach (var e in arr) if (ProtocolDecoder.Str(e["key"]) == key) return e;
            return null;
        }

        /// <summary>Name of the armed road quality or bridge type.</summary>
        public string InfraTitle => InfraBridgeMode
            ? ProtocolDecoder.Str(InfraEntry("bridges", InfraBridge)?["name"], "Bridge")
            : ProtocolDecoder.Str(InfraEntry("qualities", InfraQuality)?["name"], "Road");

        public string InfraIcon => InfraBridgeMode ? "bridge_" + InfraBridge : "road_" + InfraQuality;

        /// <summary>List price per link (road) or span segment (bridge).</summary>
        public string InfraListPrice => InfraBridgeMode
            ? ProtocolDecoder.Int(InfraEntry("bridges", InfraBridge)?["cost"], 40) + " Materials / span segment"
            : ProtocolDecoder.Int(InfraEntry("qualities", InfraQuality)?["cost"], 15) + " Materials / link";

        void InfraFill(JObject cmd)
        {
            cmd["quality"] = InfraQuality;
            cmd["bridge"] = InfraBridge;
        }

        void DrawInfrastructure(float time, bool overUi)
        {
            switch (StrokeRightClickInput(dragging || infraAnchorSet))
            {
                case StrokeRightClick.DropStroke: ResetStroke(); dragging = false; return;
                case StrokeRightClick.EndTool: Cancel(); return;
            }
            bool bridge = InfraBridgeMode;
            Vector3 p = default;
            bool ground = !overUi && cam.TryGround(InputFacade.MousePosition, out p);
            if (ground && InputFacade.LeftDown)
            {
                dragging = true; infraMoved = false; infraDown = p;
                if (!infraAnchorSet) { worldStroke.Clear(); worldStroke.Add(p); }
            }
            if (dragging && ground)
            {
                if (!infraMoved && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(infraDown.x, infraDown.z)) > .55f) infraMoved = true;
                if (infraMoved && !infraAnchorSet) AppendPoint(worldStroke, p, 72, .22f);
            }
            bool up = dragging && InputFacade.LeftUp;
            bool enter = InputFacade.Pressed(KeyCode.Return);
            // the points the preview (or the order) carries
            infraPoints.Clear();
            bool crossing = false;
            if (dragging && infraMoved && !infraAnchorSet) infraPoints.AddRange(worldStroke);
            else if (infraAnchorSet && ground) { infraPoints.Add(infraAnchor); infraPoints.Add(p); }
            else if (bridge && ground) { infraPoints.Add(p); crossing = true; }
            bool commit = false;
            if (up)
            {
                dragging = false;
                if (infraMoved && !infraAnchorSet) commit = infraPoints.Count >= 2;
                else if (infraAnchorSet) commit = infraPoints.Count >= 2;
                else if (bridge) commit = crossing && infraPoints.Count == 1;
                else if (ground) { infraAnchorSet = true; infraAnchor = p; infraSentKey = ""; return; }   // the road's first click: its start
            }
            if (enter && infraPoints.Count >= (crossing ? 1 : 2)) commit = true;
            if (infraPoints.Count == 0) return;
            var last = infraPoints[infraPoints.Count - 1];
            string key = infraPoints.Count + ":" + Mathf.RoundToInt(infraPoints[0].x * 3) + "," + Mathf.RoundToInt(infraPoints[0].z * 3) + ":" + Mathf.RoundToInt(last.x * 3) + "," + Mathf.RoundToInt(last.z * 3) + (crossing ? "c" : "");
            if (!commit && (time < previewAt || key == infraSentKey)) return;
            previewAt = time + .3f; infraSentKey = key;
            int token = ++trenchToken;
            var cmd = new JObject { ["c"] = "roadBuild", ["points"] = PointArray(infraPoints), ["preview"] = !commit };
            if (crossing) cmd["crossing"] = true;
            InfraFill(cmd);
            bool wasBridge = bridge;
            session.Net?.Command(cmd, r =>
            {
                if (commit)
                {
                    int skipped = ProtocolDecoder.Int(r.Raw?["skipped"]), spans = ProtocolDecoder.Int(r.Raw?["bridges"]);
                    string done = (wasBridge ? "Bridge construction started" : "Road construction started") + (spans > 0 && !wasBridge ? $" · {spans} bridge span{(spans == 1 ? "" : "s")}" : "")
                        + (skipped > 0 ? $" · {skipped} {(skipped == 1 ? "segment" : "segments")} skipped" : "");
                    Say(ReadableError(r) ?? done, r.Error == null, Time.unscaledTime);
                }
                else if (token == trenchToken && Current == Mode.Road)
                {
                    var plan = r.Raw?["road"] as JObject;
                    SetStrokePreview(plan, true);
                    StrokePreviewReason = ReadableError(r);
                    StrokePreviewSkipped = (plan?["skipped"] as JArray)?.Count ?? 0;
                    infraBridges = ProtocolDecoder.Int(plan?["bridges"]);
                    infraGrade = ProtocolDecoder.Float(plan?["grade"]);
                    infraHasEnds = plan?["ends"] is JArray ends && ends.Count == 2;
                    if (infraHasEnds)
                    {
                        var ends2 = (JArray)plan["ends"];
                        infraEndA = new Vector3(ProtocolDecoder.Float(ends2[0]?["x"]), 0, ProtocolDecoder.Float(ends2[0]?["z"]));
                        infraEndB = new Vector3(ProtocolDecoder.Float(ends2[1]?["x"]), 0, ProtocolDecoder.Float(ends2[1]?["z"]));
                    }
                }
            });
            if (!commit) return;
            // after a sent order: Shift keeps the tool (a road chains on from where this one ended), otherwise it ends
            if (KeepToolAfterStroke)
            {
                var end = last;
                ResetStroke();
                if (!bridge) { infraAnchorSet = true; infraAnchor = end; }
            }
            else Cancel();
        }

        /// <summary>The tool chip's cost line: the previewed total, links, spans, grade and seconds, or the list price and how to use it.</summary>
        string InfraChipText()
        {
            var plan = actionTrenchPreview;
            bool bridge = InfraBridgeMode;
            string crossings = ProtocolDecoder.Str(InfraEntry("bridges", InfraBridge)?["name"], "girder bridge");
            if (plan == null)
            {
                if (bridge) return InfraListPrice + " · hover a river, click to span it · or drag bank to bank";
                return InfraListPrice + (infraAnchorSet ? " · click the end" : " · click the start") + " · rivers: " + crossings;
            }
            int cost = plan["cost"] is JObject c ? ProtocolDecoder.Int(c["materials"]) : 0;
            string text = $"{cost} Materials · {strokeAccepted} {(strokeAccepted == 1 ? "link" : "links")}";
            if (infraBridges > 0) text += $" · {infraBridges} span{(infraBridges == 1 ? "" : "s")} ({crossings})";
            if (StrokePreviewSkipped > 0) text += $" ({StrokePreviewSkipped} skipped)";
            if (infraGrade > 0.01f) text += $" · grade {Mathf.RoundToInt(infraGrade * 100)}%";
            float seconds = ProtocolDecoder.Float(plan["seconds"]);
            if (seconds > 0) text += $" · {seconds:0}s";
            return text + " · Shift keeps the tool";
        }

        static float RoadGhostWidth(string quality) => quality == "dirt" ? .115f : quality == "gravel" ? .185f : .235f;
        static float4 RoadGhostColor(string quality) => quality == "dirt" ? new float4(.56f, .42f, .27f, .78f)
            : quality == "gravel" ? new float4(.74f, .71f, .64f, .78f) : new float4(.24f, .25f, .27f, .82f);

        /// <summary>A slab (box) from map point a to b, its top at their heights, tilted along the way.</summary>
        void GhostSlab(float3 a, float3 b, float width, float thick, float4 color, float side = 0)
        {
            var g = session.World.Grid;
            float dx = g.DxWrap(a.x, b.x), dz = b.z - a.z;
            float flat = math.sqrt(dx * dx + dz * dz);
            if (flat < .004f) return;
            if (side != 0) { float sx = dz / flat * side, sz = -dx / flat * side; a.x += sx; a.z += sz; b = new float3(a.x + dx, b.y, a.z + dz); }
            else b = new float3(a.x + dx, b.y, b.z);
            var ua = MapSpace.W(a); var ub = MapSpace.W(b);
            var d = ub - ua; float len = math.length(d);
            var rot = quaternion.LookRotationSafe(d / len, new float3(0, 1, 0));
            var mid = (ua + ub) * .5f - math.mul(rot, new float3(0, thick, 0));
            routeLines.Add(InstanceData.TRS(mid, rot, new float3(width, thick, len * 1.02f), color));
        }

        /// <summary>A post from the ground (or the water) up to a height.</summary>
        void GhostPost(float x, float z, float bottom, float top, float size, float4 color)
        {
            if (top - bottom < .005f) return;
            routeLines.Add(InstanceData.TRS(MapSpace.W(new float3(x, bottom, z)), 0, new float3(size, top - bottom, size), color));
        }

        void DrawInfraGhost()
        {
            var w = session.World;
            var g = w.Grid;
            float Ground(float x, float z) => w.GroundHeight(x, z);
            bool River(float x, float z) { int t = g.TileAt(x, z); return t >= 0 && w.IsRiver(t) && !w.IsLake(t); }
            // the free stroke being dragged, a faint amber line under the ghost
            for (int k = 1; k < worldStroke.Count && dragging && infraMoved; k++)
            {
                var a = worldStroke[k - 1]; var b = worldStroke[k];
                GhostSlab(new float3(a.x, Ground(a.x, a.z) + .03f, a.z), new float3(b.x, Ground(b.x, b.z) + .03f, b.z), .02f, .01f, Amber);
            }
            string quality = InfraQuality;
            float width = RoadGhostWidth(quality);
            var surface = RoadGhostColor(quality);
            for (int i = 0; i < strokePartCount; i++)
            {
                ref var p = ref strokeParts[i];
                if (!p.Segment) continue;
                float bx = p.Ax + g.DxWrap(p.Ax, p.Bx);
                bool span = River(p.Ax, p.Az) || River(p.Bx, p.Bz);
                if (!p.Ok)
                {
                    // skipped: a red band on the ground
                    for (int k = 0; k < 4; k++)
                    {
                        float u0 = k / 4f, u1 = (k + 1) / 4f;
                        float x0 = math.lerp(p.Ax, bx, u0), z0 = math.lerp(p.Az, p.Bz, u0), x1 = math.lerp(p.Ax, bx, u1), z1 = math.lerp(p.Az, p.Bz, u1);
                        GhostSlab(new float3(x0, Ground(x0, z0) + .04f, z0), new float3(x1, Ground(x1, z1) + .04f, z1), width, .014f, Invalid);
                    }
                    continue;
                }
                if (!span || p.Bridge == 0) { RoadGhost(p.Ax, p.Az, bx, p.Bz, 6); continue; }
                // a bank-to-river link: the road runs on to the bank's edge, the bridge starts there (as the built crossing's
                // abutment does), so the ghost spans the water and not the whole hex
                bool ra = River(p.Ax, p.Az), rb = River(bx, p.Bz);
                float ax = p.Ax, az = p.Az, ex = bx, ez = p.Bz;
                if (ra != rb)
                {
                    float lx = ra ? ex : ax, lz = ra ? ez : az, wx = ra ? ax : ex, wz = ra ? az : ez;
                    float sx = math.lerp(lx, wx, .42f), sz = math.lerp(lz, wz, .42f);
                    RoadGhost(lx, lz, sx, sz, 3);
                    if (ra) { ex = sx; ez = sz; } else { ax = sx; az = sz; }
                }
                DrawBridgeGhost(ax, az, ex, ez, p.Bridge, Ground, River);
            }
            // the road surface following the ground, its quality's width and colour, green kerbs
            void RoadGhost(float fx, float fz, float tx, float tz, int steps)
            {
                for (int k = 0; k < steps; k++)
                {
                    float u0 = k / (float)steps, u1 = (k + 1) / (float)steps;
                    float x0 = math.lerp(fx, tx, u0), z0 = math.lerp(fz, tz, u0), x1 = math.lerp(fx, tx, u1), z1 = math.lerp(fz, tz, u1);
                    var a = new float3(x0, Ground(x0, z0) + .035f, z0); var b = new float3(x1, Ground(x1, z1) + .035f, z1);
                    GhostSlab(a, b, width, .012f, surface);
                    GhostSlab(a + new float3(0, .004f, 0), b + new float3(0, .004f, 0), .012f, .008f, Valid, width * .5f);
                    GhostSlab(a + new float3(0, .004f, 0), b + new float3(0, .004f, 0), .012f, .008f, Valid, -width * .5f);
                }
            }
            // the snapped ends
            if (infraHasEnds && strokePartCount > 0)
            {
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(infraEndA.x, Ground(infraEndA.x, infraEndA.z) + .04f, infraEndA.z)), 0, new float3(.34f, 1, .34f), Valid));
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(infraEndB.x, Ground(infraEndB.x, infraEndB.z) + .04f, infraEndB.z)), 0, new float3(.34f, 1, .34f), Valid));
            }
            if (infraAnchorSet)
                rings.Add(InstanceData.TRS(MapSpace.W(new float3(infraAnchor.x, Ground(infraAnchor.x, infraAnchor.z) + .045f, infraAnchor.z)), 0, new float3(.26f, 1, .26f), Amber));
            DrawRiverClasses();
        }

        /// <summary>One bridge link (bank to river hex, or river to river): the deck at the bank's level, piers or floats, the abutment.</summary>
        void DrawBridgeGhost(float ax, float az, float bx, float bz, int kind, System.Func<float, float, float> ground, System.Func<float, float, bool> river)
        {
            bool aRiver = river(ax, az), bRiver = river(bx, bz);
            float bank = math.max(aRiver ? -1e3f : ground(ax, az), bRiver ? -1e3f : ground(bx, bz));
            if (bank < -100f) bank = math.max(ground(ax, az), ground(bx, bz));
            float water = math.min(ground(ax, az), ground(bx, bz));
            float4 deckColor = kind == 1 ? new float4(.50f, .38f, .25f, .82f) : kind == 2 ? new float4(.46f, .34f, .22f, .84f) : new float4(.46f, .47f, .49f, .86f);
            float4 frame = kind == 1 ? new float4(.18f, .21f, .20f, .85f) : kind == 2 ? new float4(.36f, .26f, .16f, .85f) : new float4(.62f, .62f, .60f, .86f);
            float deckW = kind == 1 ? .09f : kind == 2 ? .2f : .27f;
            float deck = kind == 1 ? water + .03f : bank + (kind == 2 ? .05f : .075f);
            // the deck: level over the water, sloping up from the bank end for a pontoon
            float3 A = new float3(ax, aRiver ? deck : math.max(deck, ground(ax, az) + .02f), az), B = new float3(bx, bRiver ? deck : math.max(deck, ground(bx, bz) + .02f), bz);
            if (kind == 1) { if (!aRiver) A.y = ground(ax, az) + .025f; if (!bRiver) B.y = ground(bx, bz) + .025f; }
            GhostSlab(A, B, deckW, kind == 3 ? .03f : .016f, deckColor);
            if (kind == 3)
            {
                // girders under both deck edges
                GhostSlab(A - new float3(0, .03f, 0), B - new float3(0, .03f, 0), .02f, .04f, new float4(.30f, .31f, .33f, .86f), deckW * .42f);
                GhostSlab(A - new float3(0, .03f, 0), B - new float3(0, .03f, 0), .02f, .04f, new float4(.30f, .31f, .33f, .86f), -deckW * .42f);
            }
            else
            {
                // rails (a rope on a pontoon, a timber rail on a trestle)
                GhostSlab(A + new float3(0, .03f, 0), B + new float3(0, .03f, 0), .006f, .006f, frame, deckW * .5f);
                GhostSlab(A + new float3(0, .03f, 0), B + new float3(0, .03f, 0), .006f, .006f, frame, -deckW * .5f);
            }
            // piers, trestle legs or floats along the span
            for (int k = 1; k <= 2; k++)
            {
                float u = k / 2.5f;
                float x = math.lerp(ax, bx, u), z = math.lerp(az, bz, u), y = math.lerp(A.y, B.y, u);
                if (!river(x, z)) continue;
                float bed = ground(x, z) - .02f;
                if (kind == 1) routeLines.Add(InstanceData.TRS(MapSpace.W(new float3(x, water - .01f, z)), MapSpace.Yaw(math.atan2(bx - ax, bz - az)), new float3(deckW * 2.6f, .03f, .1f), frame));
                else if (kind == 2) { GhostPost(x - .05f, z, bed, y - .015f, .016f, frame); GhostPost(x + .05f, z, bed, y - .015f, .016f, frame); }
                else GhostPost(x, z, bed, y - .06f, .07f, new float4(.66f, .66f, .63f, .86f));
            }
            // the abutment on the bank end
            if (aRiver != bRiver)
            {
                float lx = aRiver ? bx : ax, lz = aRiver ? bz : az;
                float lx2 = math.lerp(lx, aRiver ? ax : bx, .22f), lz2 = math.lerp(lz, aRiver ? az : bz, .22f);
                GhostPost(lx2, lz2, ground(lx2, lz2) - .02f, (aRiver ? B.y : A.y) - .005f, kind == 1 ? .05f : deckW * 1.1f, kind == 3 ? new float4(.66f, .66f, .63f, .86f) : frame);
            }
        }

        /// <summary>Every river hex near the view marked by class while the tool is armed: red deep (vehicles need a bridge), green ford.</summary>
        void DrawRiverClasses()
        {
            var w = session.World;
            var g = w.Grid;
            if (!cam.TryGround(new Vector2(Screen.width * .5f, Screen.height * .5f), out var c)) return;
            int centre = g.TileAt(c.x, c.z);
            if (centre < 0) return;
            int cq = centre % g.W, cr = centre / g.W, R = 20;
            var deep = new float4(.95f, .28f, .22f, .62f);
            var ford = new float4(.36f, .92f, .62f, .55f);
            for (int r = math.max(0, cr - R); r <= math.min(g.H - 1, cr + R); r++)
                for (int q = cq - R; q <= cq + R; q++)
                {
                    int qq = q;
                    if (qq < 0 || qq >= g.W) { if (!g.Wrap) continue; qq = ((qq % g.W) + g.W) % g.W; }
                    int t = r * g.W + qq;
                    if (w.Known[t] == 0 || !w.IsRiver(t) || w.IsLake(t)) continue;
                    bool bridged = false;
                    for (int d = 0; d < 6 && !bridged; d++) bridged = w.RoadClass(t, d) != 0;
                    if (bridged) continue;
                    float x = g.CenterX(t), z = g.CenterZ(t);
                    // a ring per hex (rings, not discs: the water and a bridge ghost stay visible inside)
                    rings.Add(InstanceData.TRS(MapSpace.W(new float3(x, w.GroundHeight(x, z) + .05f, z)), 0, new float3(.42f, 1, .42f), w.IsDeepRiver(t) ? deep : ford));
                }
        }
    }
}
