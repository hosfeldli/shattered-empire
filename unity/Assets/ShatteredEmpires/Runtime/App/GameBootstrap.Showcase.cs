using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using SE.Core.Protocol;
using SE.Net;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The visual showcase (2026-12-12, docs/agents/SHOWCASE.md): one editor-launchable combined-arms battle that every
    /// visual agent captures from the CLI. It is a real sandbox match on a local server (the server's 'showcase'
    /// scenario: 36 units a side of rifle squads, tanks, IFVs, mortars, anti-armour, self-propelled guns, armoured cars,
    /// helicopters and fighters, staged beside the map's town), so every tracer, blast, wreck and sound comes from the
    /// authoritative combat events exactly as in a match. Driven through <c>unity command script eval</c> in Play Mode:
    /// <code>
    /// SE.Runtime.App.Showcase.Start()                    // starts (or reuses) node server/index.js on :8091, opens the battle
    /// SE.Runtime.App.Showcase.Status()                   // "waiting for server" / "staging" / "battle: N units ..."
    /// SE.Runtime.App.Showcase.Camera("battle", 20)       // close (3) | battle (8) | operational (20) | strategic (60) | a number; yaw degrees
    /// SE.Runtime.App.Showcase.Weather("rain")            // server (live) | clear | overcast | rain | storm | fog | snow
    /// SE.Runtime.App.Showcase.Capture("battle_before")   // 6 frames 0.15 s apart -> D:/Projects/se_scratch/shots/showcase/battle_before_N.png
    /// SE.Runtime.App.Showcase.Ui(false)                  // hide the HUD for clean frames
    /// </code>
    /// The camera follows the line of contact (the midpoint of the two armies' nearest elements) until another preset is
    /// chosen or the player pans.
    /// </summary>
    public static class Showcase
    {
        public const int DefaultPort = 8091;
        public static string ShotRoot = "D:/Projects/se_scratch/shots";
        internal static GameBootstrap Boot => boot != null ? boot : boot = UnityEngine.Object.FindAnyObjectByType<GameBootstrap>();
        static GameBootstrap boot;
        static System.Diagnostics.Process server;

        /// <summary>Start the showcase battle (Play Mode). seed picks the sandbox continent; key a server scenario.</summary>
        public static string Start(int seed = 11, string key = "showcase", int port = DefaultPort)
        {
            if (!Application.isPlaying) return "enter Play Mode first (unity command editor.playmode start)";
            IntroPlayer.SkipNow("showcase");
            var b = Boot;
            if (b == null) return "no GameBootstrap in the scene";
            string started = EnsureServer(port);
            b.StartShowcase(seed, key, "ws://127.0.0.1:" + port + "/ws");
            return started + "; staging '" + key + "' (seed " + seed + "): poll Showcase.Status()";
        }

        public static string Status() => Boot == null ? "no bootstrap" : Boot.ShowcaseStatus();

        /// <summary>Nuke pass: launch your armed silo's missile at the enemy units' centroid (+dx, dz) ("nuke" scenario).</summary>
        public static string Nuke(float dx = 0f, float dz = 0f) => Boot == null ? "no bootstrap" : Boot.ShowcaseNuke(dx, dz);
        /// <summary>Nuke pass: hold the camera on "silo", "target" or "x,z" at a distance and yaw (no follow).</summary>
        public static string Look(string where = "target", float distance = 8f, float yaw = 0f) => Boot == null ? "no bootstrap" : Boot.ShowcaseLook(where, distance, yaw);

        // ---- polish-2 (2026-12-13): the dev 'polish' scenarios (server/sim/devPolishScenario.js) ----
        /// <summary>Stage a server scenario in the running sandbox match ("polish" = all five stations, or
        /// "polish_barrage" | "polish_pinned" | "polish_crest" | "polish_defences" | "polish_trench"). Re-staging clears the
        /// last polish staging and puts everything back on the same spots (A/B within one match).</summary>
        public static string Stage(string key = "polish") => Boot == null ? "no bootstrap" : Boot.ShowcaseStage(key);
        /// <summary>Jump the camera to a staged polish station: turn 0 looks toward the enemy, 90 / -90 side-on; pitch
        /// overrides the camera pitch (degrees; negative = the zoom's own).</summary>
        public static string Go(string station, float distance = 3f, float turn = 0f, float pitch = -1f) => Boot == null ? "no bootstrap" : Boot.ShowcaseGo(station, distance, turn, pitch);
        /// <summary>Order a polish station's own units to move (forward, right) map units relative to the enemy direction;
        /// "pinned" with no offsets uses the station's crawl point (back down the slope).</summary>
        public static string Move(string station, float forward = float.NaN, float right = 0f) => Boot == null ? "no bootstrap" : Boot.ShowcaseMove(station, forward, right);
        /// <summary>The last polish staging reply (stations: focus x,z, enemy direction dx,dz, unit ids A (yours) / B).</summary>
        public static string PolishInfo() => Boot == null ? "no bootstrap" : Boot.showcasePolish?.ToString(Newtonsoft.Json.Formatting.None) ?? "none staged";

        /// <summary>A camera preset: close (3), battle (8), operational (20), strategic (60), or a distance. Yaw in degrees.</summary>
        public static string Camera(string preset = "battle", float yaw = 0f, bool follow = true)
        {
            float d = preset switch { "close" => 3f, "battle" => 8f, "operational" => 20f, "strategic" => 60f, _ => float.TryParse(preset, out var v) ? v : 8f };
            return Boot == null ? "no bootstrap" : Boot.ShowcaseCamera(d, yaw, follow);
        }

        /// <summary>
        /// Follow one unit with the camera (motion agent, docs/art/MOTION.md): <paramref name="what"/> is a unit id, a
        /// server type ("tank", "repair_drone_team", "helicopter", "fighter", ...) or a renderer kind ("Tank", "Truck", "Heli",
        /// "Fighter", "Ifv", "ArmoredCar", "Infantry", ...). A moving unit is preferred; when it dies the camera picks the
        /// next one of the same kind. distance as in <see cref="Camera"/>; yaw in degrees (NaN keeps the current yaw).
        /// <see cref="FollowInfo"/> reads its speed, turn rate, body attitude, turret and flight state.
        /// </summary>
        public static string Follow(string what = "Tank", float distance = 3f, float yaw = float.NaN)
            => Boot == null ? "no bootstrap" : Boot.ShowcaseFollow(what, distance, yaw);

        /// <summary>
        /// Drive the followed unit (yours) through a manoeuvre: legs "forward,right;forward,right;..." in map units,
        /// relative to its pose now (the first replaces its orders, the rest are queued). "6,0;6,4" drives 6 ahead,
        /// then turns right and drives on.
        /// </summary>
        public static string Drive(string legs) => Boot == null ? "no bootstrap" : Boot.ShowcaseDrive(legs);

        /// <summary>Unit types in the match and how many of each (yours / theirs).</summary>
        public static string Census() => Boot == null ? "no bootstrap" : Boot.ShowcaseCensus();

        /// <summary>The followed unit's motion state (one line), or why there is none.</summary>
        public static string FollowInfo() => Boot == null ? "no bootstrap" : Boot.ShowcaseFollowInfo();

        /// <summary>
        /// Sample <see cref="FollowInfo"/> every <paramref name="gap"/> seconds for <paramref name="seconds"/> into
        /// ShotRoot/folder/name.txt (a manoeuvre's time series beside its frames). Poll <see cref="Capturing"/>.
        /// </summary>
        public static string Log(string name, float seconds = 6f, float gap = .1f, string folder = "motion")
        {
            var b = Boot;
            if (b == null) return "no bootstrap";
            var dir = Path.Combine(ShotRoot, folder);
            Directory.CreateDirectory(dir);
            Logging = true;
            b.StartCoroutine(LogBurst(Path.Combine(dir, name + ".txt"), seconds, Mathf.Max(.02f, gap)));
            return "logging to " + dir + "/" + name + ".txt";
        }

        public static bool Logging { get; private set; }

        static IEnumerator LogBurst(string file, float seconds, float gap)
        {
            var sb = new System.Text.StringBuilder();
            float t0 = Time.realtimeSinceStartup, next = t0;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                while (Time.realtimeSinceStartup < next) yield return null;
                sb.Append((Time.realtimeSinceStartup - t0).ToString("0.00")).Append(' ').AppendLine(Boot.ShowcaseFollowInfo());
                next += gap;
            }
            File.WriteAllText(file, sb.ToString());
            Logging = false;
        }

        /// <summary>Weather: server (the live field), clear, overcast, rain, storm, fog or snow over the whole map.</summary>
        public static string Weather(string mode = "server") => Boot == null ? "no bootstrap" : Boot.ShowcaseWeather(mode);

        public static string Ui(bool on) => Boot == null ? "no bootstrap" : Boot.ShowcaseUi(on);

        /// <summary>
        /// Capture `frames` frames `gap` seconds apart (real time) to ShotRoot/folder/name_N.png. The frames are grabbed into
        /// memory and written after the burst, so encoding never disturbs the spacing. Poll <see cref="Capturing"/>.
        /// </summary>
        public static string Capture(string name, int frames = 6, float gap = .15f, string folder = "showcase")
        {
            var b = Boot;
            if (b == null) return "no bootstrap";
            var dir = Path.Combine(ShotRoot, folder);
            Directory.CreateDirectory(dir);
            Capturing = true;
            b.StartCoroutine(CaptureBurst(dir, name, Mathf.Clamp(frames, 1, 60), Mathf.Max(0f, gap)));
            return "capturing " + frames + " frames to " + dir + "/" + name + "_N.png";
        }

        public static bool Capturing { get; private set; }
        public static string LastCapture { get; private set; } = "";

        static IEnumerator CaptureBurst(string dir, string name, int frames, float gap)
        {
            // HUD hidden (Ui(false)): 1920x1080 whatever the Game view's size, the gameplay camera rendered offscreen through
            // URP as the review player does (GameBootstrap.Review.cs); HUD shown: the Game view at its own size
            var grabbed = new List<Texture2D>(frames);
            float next = Time.realtimeSinceStartup;
            for (int k = 0; k < frames; k++)
            {
                while (Time.realtimeSinceStartup < next) yield return null;
                yield return new WaitForEndOfFrame();
                grabbed.Add(Boot.ShowcaseGrab());
                next += gap;
            }
            for (int k = 0; k < grabbed.Count; k++)
            {
                File.WriteAllBytes(Path.Combine(dir, name + "_" + k + ".png"), grabbed[k].EncodeToPNG());
                UnityEngine.Object.Destroy(grabbed[k]);
            }
            LastCapture = Path.Combine(dir, name + "_0.png");
            Capturing = false;
        }

        static string EnsureServer(int port)
        {
            if (PortOpen(port)) return "server already on :" + port;
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            var psi = new System.Diagnostics.ProcessStartInfo("node", "server/index.js")
            {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.EnvironmentVariables["PORT"] = port.ToString();
            psi.EnvironmentVariables["HOST"] = "127.0.0.1";
            try
            {
                server = System.Diagnostics.Process.Start(psi);
                server.OutputDataReceived += (_, e) => { };
                server.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.LogWarning("showcase server: " + e.Data); };
                server.BeginOutputReadLine(); server.BeginErrorReadLine();
                return "started node server/index.js on :" + port + " (pid " + server.Id + ")";
            }
            catch (Exception e) { return "could not start node: " + e.Message; }
        }

        /// <summary>Stop the local server this harness started (it otherwise keeps running for the next Play Mode session).</summary>
        public static string StopServer()
        {
            if (server == null || server.HasExited) return "no server started by the showcase";
            server.Kill(); server = null;
            return "stopped";
        }

        static bool PortOpen(int port)
        {
            try
            {
                using var c = new TcpClient();
                var r = c.BeginConnect("127.0.0.1", port, null, null);
                bool ok = r.AsyncWaitHandle.WaitOne(250) && c.Connected;
                return ok;
            }
            catch { return false; }
        }
    }

    public sealed partial class GameBootstrap
    {
        WeatherState showcaseWeather;
        int showcaseWeatherVersion = 1 << 20;
        bool showcaseFollow, showcaseHideUi;
        Vector3 showcaseFocus;

        internal void StartShowcase(int seed, string key, string url)
        {
            string savedServer = PlayerPrefs.GetString("se.server", LaunchOptions.PublicServer);
            opts.Default("seed", seed.ToString());   // a -seed on the command line wins
            serverUrl = url;
            StartMatch("sandbox", "");
            battleKey = key;   // StartMatch reads -battle; the showcase names its own scenario
            PlayerPrefs.SetString("se.server", savedServer); PlayerPrefs.Save();   // never leave the player's server pointed at the harness
            showcaseFollow = true; showcaseFollowAt = 0;
        }

        internal string ShowcaseStatus()
        {
            if (net == null) return "not started";
            if (net.State != GameConnection.Status.Ready) return "waiting for server (" + net.State + ")";
            if (arena < 0) return "staging (snapshots " + session.Snapshots + ")";
            int mine = 0, theirs = 0;
            foreach (var id in session.Units.SlotOf.Keys)
                if (session.Units.TryGet(id, out var u)) { if (u.Owner == session.CivId) mine++; else theirs++; }
            return "battle: " + mine + " vs " + theirs + " units visible, camera " + rts.Distance.ToString("0.0") + ", particles " + fx.Live + ", shots " + fx.ShotsPresented + " at t " + time.ToString("0") + (Showcase.Capturing ? ", capturing" : "");
        }

        internal string ShowcaseCamera(float distance, float yaw, bool follow)
        {
            rts.Yaw = yaw;
            rts.Distance = rts.TargetDistance = distance;
            showcaseFollow = follow;
            if (follow && ShowcaseContact(out var p))
            {
                rts.Focus = new Vector3(p.x, rts.Focus.y, p.z); showcaseFocus = p;
                // the contact point jumps as units die or close in: low-pass it (about 1.5 s) so the camera drifts like a
                // cameraman following the fight instead of twitching after every casualty
                rts.FollowTarget = () =>
                {
                    if (ShowcaseContact(out var q))
                    {
                        float k = 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, .1f) * .7f);
                        showcaseFocus += new Vector3(session.World.Grid.DxWrap(showcaseFocus.x, q.x) * k, 0, (q.z - showcaseFocus.z) * k);
                    }
                    return showcaseFocus;
                };
            }
            else rts.FollowTarget = null;
            rts.Apply();
            return "camera " + distance + " yaw " + yaw + (follow ? " following the contact line" : "");
        }

        // ---- nuke pass (2026-12-13): Showcase.Nuke() / Look() for strategic missile captures (scenario "nuke") ----
        internal Unity.Mathematics.float3 showcaseNukeSilo, showcaseNukeTarget;
        internal string ShowcaseNuke(float dx, float dz)
        {
            if (session == null || net == null) return "not started";
            int silo = 0; Unity.Mathematics.float3 sp = default;
            foreach (var b in session.Structures.Buildings.Values)
                if (b.Type == "missile_silo" && b.Owner == session.CivId && b.Done && b.Missiles > 0 && b.HasPosition) { silo = b.Id; sp = new Unity.Mathematics.float3(b.X, 0, b.Z); break; }
            if (silo == 0) return "no armed silo (stage the 'nuke' scenario)";
            float x = 0, z = 0; int n = 0;
            foreach (var id in session.Units.SlotOf.Keys)
                if (session.Units.TryGet(id, out var u) && u.Owner != session.CivId && session.Units.SlotOf.TryGetValue(id, out int slot))
                { session.Units.Position(slot, out float ux, out float uz); x += ux; z += uz; n++; }
            if (n == 0) return "no enemy units seen";
            x = x / n + dx; z = z / n + dz;
            showcaseNukeSilo = sp; showcaseNukeTarget = new Unity.Mathematics.float3(x, 0, z);
            net.Command(new Newtonsoft.Json.Linq.JObject { ["c"] = "missileLaunch", ["id"] = silo,
                ["point"] = new Newtonsoft.Json.Linq.JObject { ["x"] = session.World.Grid.BaseX(x), ["z"] = z } });
            return $"launched from silo #{silo} at ({sp.x:0.0}, {sp.z:0.0}) toward ({x:0.0}, {z:0.0}), {n} enemy units";
        }

        internal string ShowcaseLook(string where, float distance, float yaw)
        {
            Unity.Mathematics.float3 p = where == "silo" ? showcaseNukeSilo : showcaseNukeTarget;
            if (where != "silo" && where != "target")
            {
                var parts = where.Split(',');
                if (parts.Length < 2 || !float.TryParse(parts[0], out p.x) || !float.TryParse(parts[1], out p.z)) return "where: silo | target | x,z";
            }
            showcaseFollow = false; rts.FollowTarget = null;
            rts.Yaw = yaw; rts.Distance = rts.TargetDistance = distance;
            rts.Focus = new Vector3(p.x, rts.Focus.y, p.z);
            rts.Apply();
            return $"looking at {where} ({p.x:0.0}, {p.z:0.0}) from {distance}";
        }

        // ---- polish-2 (2026-12-13): Showcase.Stage / Go / Move for the dev 'polish' scenarios ----
        internal Newtonsoft.Json.Linq.JObject showcasePolish;
        internal string ShowcaseStage(string key)
        {
            if (session == null || net == null || net.State != GameConnection.Status.Ready) return "not connected (Showcase.Start first)";
            showcaseFollow = false;
            net.Command(new Newtonsoft.Json.Linq.JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r =>
            {
                var sc = r.Raw?["scenario"] as Newtonsoft.Json.Linq.JObject;
                if (sc == null) { Debug.LogWarning("showcase stage: " + (r.Error ?? r.Raw?.ToString())); return; }
                arena = ProtocolDecoder.Int(sc["arena"], arena);
                showcasePolish = sc["polish"] as Newtonsoft.Json.Linq.JObject ?? sc;   // other scenarios: the whole reply (roads: the bridge tiles)
            });
            return "staging '" + key + "': read Showcase.PolishInfo()";
        }

        Newtonsoft.Json.Linq.JObject PolishStation(string station) => showcasePolish?[station] as Newtonsoft.Json.Linq.JObject;

        internal string ShowcaseGo(string station, float distance, float turn, float pitch)
        {
            var s = PolishStation(station);
            if (s == null || s["x"] == null) return "station '" + station + "' not staged (Showcase.Stage(\"polish\"))";
            float x = (float)s["x"], z = (float)s["z"], dx = (float)s["dx"], dz = (float)s["dz"];
            // RtsCamera yaw 0 looks toward map -z (Unity +z): the yaw that looks along map (dx, dz) is atan2(dx, -dz)
            showcaseFollow = false; rts.FollowTarget = null;
            rts.Yaw = Mathf.Atan2(dx, -dz) * Mathf.Rad2Deg + turn;
            rts.PitchOverride = pitch;
            rts.Distance = rts.TargetDistance = distance;
            rts.Focus = new Vector3(x, rts.Focus.y, z);
            rts.Apply();
            return $"at {station} ({x:0.0}, {z:0.0}) yaw {rts.Yaw:0} distance {distance}" + (pitch >= 0 ? $" pitch {pitch}" : "");
        }

        internal string ShowcaseMove(string station, float forward, float right)
        {
            var s = PolishStation(station);
            if (s == null || !(s["A"] is Newtonsoft.Json.Linq.JArray ids) || ids.Count == 0) return "station '" + station + "' has no units of yours";
            float x = (float)s["x"], z = (float)s["z"], dx = (float)s["dx"], dz = (float)s["dz"];
            if (float.IsNaN(forward))
            {
                if (!(s["crawlTo"] is Newtonsoft.Json.Linq.JObject c)) return "give forward, right";
                x = (float)c["x"]; z = (float)c["z"];
            }
            else { x += dx * forward - dz * right; z += dz * forward + dx * right; }
            net.Command(new Newtonsoft.Json.Linq.JObject { ["c"] = "move", ["units"] = ids, ["point"] = new Newtonsoft.Json.Linq.JObject { ["x"] = session.World.Grid.BaseX(x), ["z"] = z } }, r => { });
            return $"moving {ids.Count} unit(s) of {station} to ({x:0.0}, {z:0.0})";
        }

        int showcaseFollowId = -1;
        string showcaseFollowKind;
        Vector2 showcaseFollowLast, showcaseFollowVel;
        float showcaseFollowAtTime = -1f;

        internal string ShowcaseFollow(string what, float distance, float yaw)
        {
            if (session == null || units == null) return "not started";
            if (!float.IsNaN(yaw)) rts.Yaw = yaw;
            rts.Distance = rts.TargetDistance = distance;
            showcaseFollow = false;
            int id = -1;
            if (int.TryParse(what, out int asId) && session.Units.SlotOf.ContainsKey(asId)) id = asId;
            else id = ShowcaseFollowPick(what, -1);
            if (id < 0) { rts.FollowTarget = null; return "no unit matching '" + what + "'"; }
            showcaseFollowId = id;
            showcaseFollowKind = units.KindName(session.Units, id);
            showcaseFollowAtTime = -1f;
            if (units.TryGetDrawnPoint(session.Units, id, out var p0, out _))
            {
                rts.Focus = new Vector3(p0.x, rts.Focus.y, p0.y);
                showcaseFollowLast = p0; showcaseFollowVel = Vector2.zero;
            }
            rts.FollowTarget = ShowcaseFollowPoint;
            rts.Apply();
            return "following " + showcaseFollowKind + " #" + id + " (" + (session.Units.TryGet(id, out var u) ? session.Units.Types.Name(u.TypeIndex) : "?") + ")";
        }

        /// <summary>A unit matching a server type or renderer kind name: moving first, then the one nearest the camera.</summary>
        int ShowcaseFollowPick(string what, int not)
        {
            int best = -1; float bestScore = float.MaxValue;
            var g = session.World.Grid;
            foreach (var id in session.Units.SlotOf.Keys)
            {
                if (id == not || !session.Units.TryGet(id, out var u)) continue;
                string type = session.Units.Types.Name(u.TypeIndex), kind = units.KindName(session.Units, id);
                if (!string.Equals(type, what, StringComparison.OrdinalIgnoreCase) && !string.Equals(kind, what, StringComparison.OrdinalIgnoreCase)) continue;
                if (!units.TryGetDrawnPoint(session.Units, id, out var p, out _)) continue;
                session.Units.Heading(session.Units.SlotOf[id], out float hx, out float hz);
                bool moving = hx != 0 || hz != 0;
                float dx = g.DxWrap(rts.Focus.x, p.x), dz = p.y - rts.Focus.z;
                float score = dx * dx + dz * dz + (moving ? 0f : 1e4f) + (u.Owner == session.CivId ? 0f : 3e3f);   // yours first (Drive can steer it)
                if (score < bestScore) { bestScore = score; best = id; }
            }
            return best;
        }

        /// <summary>The camera's follow point: the unit's drawn point led by its velocity, so the camera's own first-order
        /// glide (4/s, RtsCamera) holds the unit at the centre of the frame instead of trailing it by a quarter second.</summary>
        Vector3? ShowcaseFollowPoint()
        {
            if (session == null || units == null) return null;
            if (!units.TryGetDrawnPoint(session.Units, showcaseFollowId, out var p, out float alt))
            {
                int next = showcaseFollowKind != null ? ShowcaseFollowPick(showcaseFollowKind, showcaseFollowId) : -1;
                if (next < 0) return new Vector3(rts.Focus.x, 0, rts.Focus.z);
                showcaseFollowId = next; showcaseFollowAtTime = -1f;
                if (!units.TryGetDrawnPoint(session.Units, next, out p, out alt)) return null;
            }
            if (alt > 0f)
            {
                // an aircraft: aim at the ground point behind it on the camera's line of sight, so it sits mid-frame
                var fwd = Quaternion.Euler(0, rts.Yaw, 0) * Vector3.forward;
                p += new Vector2(fwd.x, -fwd.z) * (alt / Mathf.Tan(Mathf.Max(10f, rts.Pitch) * Mathf.Deg2Rad));
            }
            float now = Time.time, dt = now - showcaseFollowAtTime;
            if (showcaseFollowAtTime < 0f || dt > .5f) { showcaseFollowLast = p; showcaseFollowVel = Vector2.zero; }
            else if (dt > 1e-4f)
            {
                var v = new Vector2(session.World.Grid.DxWrap(showcaseFollowLast.x, p.x), p.y - showcaseFollowLast.y) / dt;
                if (v.sqrMagnitude < 100f) showcaseFollowVel = Vector2.Lerp(showcaseFollowVel, v, 1f - Mathf.Exp(-dt * 6f));
                showcaseFollowLast = p;
            }
            showcaseFollowAtTime = now;
            var lead = p + showcaseFollowVel * .25f;
            return new Vector3(lead.x, 0, lead.y);
        }

        internal string ShowcaseDrive(string legs)
        {
            if (session == null || net == null || showcaseFollowId < 0) return "follow one of your units first";
            if (!session.Units.TryGet(showcaseFollowId, out var u) || u.Owner != session.CivId) return "the followed unit is not yours";
            if (!session.Units.SlotOf.TryGetValue(showcaseFollowId, out int slot)) return "gone";
            session.Units.Position(slot, out float x0, out float z0);
            float h = session.Units.Facing(slot);
            float sn = Mathf.Sin(h), cs = Mathf.Cos(h);
            int sent = 0;
            foreach (var leg in legs.Split(';'))
            {
                var p = leg.Split(',');
                if (p.Length < 2 || !float.TryParse(p[0], out float fwd) || !float.TryParse(p[1], out float right)) continue;
                // map heading: forward (sin h, cos h); right of it (cos h, -sin h)
                float x = x0 + sn * fwd + cs * right, z = z0 + cs * fwd - sn * right;
                net.Command(new Newtonsoft.Json.Linq.JObject
                {
                    ["c"] = "move", ["units"] = new Newtonsoft.Json.Linq.JArray(showcaseFollowId),
                    ["point"] = new Newtonsoft.Json.Linq.JObject { ["x"] = session.World.Grid.BaseX(x), ["z"] = z }, ["queue"] = sent > 0,
                }, r => { });
                sent++;
            }
            return "sent " + sent + " legs to #" + showcaseFollowId;
        }

        internal string ShowcaseCensus()
        {
            if (session == null) return "not started";
            var count = new Dictionary<string, (int mine, int theirs)>();
            foreach (var id in session.Units.SlotOf.Keys)
            {
                if (!session.Units.TryGet(id, out var u)) continue;
                string t = session.Units.Types.Name(u.TypeIndex);
                count.TryGetValue(t, out var c);
                count[t] = u.Owner == session.CivId ? (c.mine + 1, c.theirs) : (c.mine, c.theirs + 1);
            }
            var sb = new System.Text.StringBuilder();
            foreach (var kv in count) sb.Append(kv.Key).Append(' ').Append(kv.Value.mine).Append('/').Append(kv.Value.theirs).Append("  ");
            return sb.ToString();
        }

        internal string ShowcaseFollowInfo()
        {
            if (session == null || units == null || showcaseFollowId < 0) return "not following";
            return units.MotionReadout(session.Units, showcaseFollowId) + " cam " + rts.Distance.ToString("0.0");
        }

        /// <summary>The line of contact: the midpoint of the closest pair of hostile units (sampled), else the arena.</summary>
        bool ShowcaseContact(out Vector3 p)
        {
            p = default;
            var a = new List<Vector2>(64); var e = new List<Vector2>(64);
            foreach (var id in session.Units.SlotOf.Keys)
            {
                if (!session.Units.TryGet(id, out var u) || !units.TryGetPosition(session.Units, id, out var up)) continue;
                if (u.AirState >= 0) continue;   // aircraft roam: frame the ground fight
                (u.Owner == session.CivId ? a : e).Add(new Vector2(up.x, up.y));
            }
            if (a.Count == 0 || e.Count == 0)
            {
                if (arena < 0) return false;
                p = new Vector3(session.World.Grid.CenterX(arena), 0, session.World.Grid.CenterZ(arena));
                return true;
            }
            // the centroid of the closest few cross pairs: steadier than a single pair
            var g = session.World.Grid;
            float bx = 0, bz = 0, wsum = 0;
            foreach (var pa in a)
            {
                float best = float.MaxValue; Vector2 bq = default;
                foreach (var pe in e)
                {
                    float dx = g.DxWrap(pa.x, pe.x), dz = pe.y - pa.y, d2 = dx * dx + dz * dz;
                    if (d2 < best) { best = d2; bq = new Vector2(pa.x + dx, pe.y); }
                }
                float w = 1f / (0.25f + best);
                bx += (pa.x + bq.x) * .5f * w; bz += (pa.y + bq.y) * .5f * w; wsum += w;
            }
            p = new Vector3(bx / wsum, 0, bz / wsum);
            return true;
        }

        /// <summary>One frame: with the HUD hidden, the game camera at 1920x1080 (offscreen); with the HUD shown, the Game view as it is.</summary>
        internal Texture2D ShowcaseGrab()
        {
            if (!showcaseHideUi) return ScreenCapture.CaptureScreenshotAsTexture();
            const int W = 1920, H = 1080;
            var target = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
            float aspect = rts.Cam.aspect;
            var before = RenderTexture.active;
            var pixels = new Texture2D(W, H, TextureFormat.RGB24, false);
            try
            {
                rts.Cam.aspect = (float)W / H;
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(rts.Cam, new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, W, H), 0, 0); pixels.Apply();
            }
            finally
            {
                rts.Cam.aspect = aspect;
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(target);
            }
            return pixels;
        }

        internal string ShowcaseUi(bool on)
        {
            showcaseHideUi = !on;
            if (uiDocument != null) uiDocument.rootVisualElement.style.display = on ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
            return on ? "ui shown" : "ui hidden";
        }

        internal string ShowcaseWeather(string mode)
        {
            if (mode == "server" || mode == "live") { showcaseWeather = null; session.WeatherRevision++; return "weather: live server field"; }
            var w = session.World;
            if (!w.Ready) return "world not ready";
            int cell = 8, cw = (w.Grid.W + cell - 1) / cell, ch = (w.Grid.H + cell - 1) / cell, n = cw * ch;
            byte cloud = 20, rain = 0, fogv = 0, wet = 0, storm = 0, cold = 40, cover = 0;
            switch (mode)
            {
                case "clear": break;
                case "overcast": cloud = 200; wet = 30; break;
                case "rain": cloud = 235; rain = 170; wet = 210; break;
                case "storm": cloud = 255; rain = 240; wet = 255; storm = 210; break;
                case "fog": cloud = 120; fogv = 210; wet = 80; break;
                case "snow": cloud = 230; rain = 150; cold = 230; cover = 200; break;
                case "snowclear": cloud = 15; cold = 230; cover = 210; break;   // fb/polishfx: lying snow under a bright, clear sky
                default: return "unknown weather '" + mode + "'";
            }
            byte[] Fill(byte v) { var f = new byte[n]; for (int i = 0; i < n; i++) f[i] = v; return f; }
            showcaseWeather = new WeatherState
            {
                Version = ++showcaseWeatherVersion, CellsW = cw, CellsH = ch, Cell = cell, WindAngle = .6f, WindSpeed = storm > 0 ? 14f : 5f,
                Cloud = Fill(cloud), Rain = Fill(rain), Fog = Fill(fogv), Wet = Fill(wet), Storm = Fill(storm), Snow = Fill(cold), SnowCover = Fill(cover),
            };
            session.Weather = showcaseWeather; session.WeatherRevision++;
            return "weather: " + mode;
        }

        /// <summary>Each frame (from Update): keep a forced showcase weather over the server's field.</summary>
        void StepShowcase()
        {
            if (showcaseWeather != null && session.Weather != showcaseWeather)
            {
                showcaseWeather.Version = ++showcaseWeatherVersion;
                session.Weather = showcaseWeather; session.WeatherRevision++;
            }
            if (showcaseFollow && arena >= 0 && rts.FollowTarget == null && rts.UserControl && net != null && battleKey == "showcase" && time > showcaseFollowAt)
            {
                showcaseFollowAt = time + 1e9f;   // once, when the battle is first staged
                ShowcaseCamera(8f, 0f, true);
            }
        }
        float showcaseFollowAt;
    }
}
