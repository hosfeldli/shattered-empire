using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace SE.Runtime.App
{
    /// <summary>
    /// Automatic crash reports (docs/TELEMETRY.md, table client_crashes; fb/crashreport 2026-12-28).
    ///
    /// While the game runs it keeps two small files in persistentDataPath/Diagnostics: a session marker
    /// (session-&lt;id&gt;.json: start time, build, system) and a rolling live file (live-&lt;id&gt;.json, rewritten every
    /// 10 s and within a second of an error: match state, settings, the last memory / FPS samples, the last errors,
    /// out-of-memory signs). A clean exit deletes both. The next launch, a few seconds after start-up and on a worker
    /// thread, turns what is left into reports: a new Unity crash folder (%TEMP%\&lt;company&gt;\&lt;product&gt;\Crashes\Crash_*,
    /// its error.log parsed for the exception, faulting module and top native frames) is a native_crash; a marker
    /// left behind with no crash folder (killed, hung, power loss) is an unclean_exit. Each report carries the last
    /// ~300 lines of that session's log, scrubbed, and is POSTed once to the game server's /api/telemetry
    /// (async, 10 s timeout); Diagnostics/crash-sent.json records what went so nothing is sent twice.
    ///
    /// Privacy: crash.dmp is never read or sent. User and machine names, the player name, emails, IP addresses and
    /// Steam ids are scrubbed from every string (the server scrubs again). Nothing is sent while Settings › Interface ›
    /// Share diagnostics is off (what was found is then recorded as skipped). Not in the editor or in automated
    /// runs (benchmarks, reviews, captures). Dev only: <c>-dev-force-crash SECONDS [-dev-crash-kind AccessViolation|
    /// FatalError|Abort|PureVirtualFunction|MonoAbort]</c> forces a native crash, in development builds or with the
    /// environment variable SE_DEV_TOOLS=1.
    /// </summary>
    public static class CrashReporter
    {
        const int Format = 1;
        const int MaxReportsPerLaunch = 3, MaxAttempts = 3, MaxSentKept = 200;
        const int LogTailLines = 300, LogLineChars = 300, LogTailChars = 32000, LogReadBytes = 256 * 1024, MaxReportBytes = 64 * 1024;
        const int MaxErrors = 12, MaxSamples = 12, MaxSigns = 8, MaxFrames = 16;
        const double SampleSeconds = 10, ErrorWriteDelay = 1;
        static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);

        static bool active;
        static string dir, markerPath, livePath, sentPath, logDir, serverUrl, company, product;
        static string sessionId;
        static DateTime startUtc;
        static readonly object gate = new object();
        static readonly List<JObject> errors = new List<JObject>();
        static readonly List<string> signs = new List<string>();
        static readonly List<JObject> samples = new List<JObject>();
        static volatile bool dirty;
        static int writing;
        static double nextSample = SampleSeconds, nextWrite, matchSince = -1;
        static int frames; static double frameSum, frameMax;
        static bool inMatch, spectator; static string matchId = "", matchMode = "";
        static double forceAt = -1; static string forceKind = "AccessViolation";
        static Regex userRx, machineRx, playerRx, personaRx;
        static JObject system;

        /// <summary>Report id of the last report this launch built (for tests and the progress log).</summary>
        public static string LastReportPath => dir != null ? Path.Combine(dir, "last-crash-report.json") : null;

        static double Now => Time.realtimeSinceStartupAsDouble;

        // ------------------------------------------------------------------ start-up (main thread)
        /// <summary>
        /// Called once from GameBootstrap.Start. <paramref name="automated"/>: a benchmark, review or capture run (nothing
        /// is marked, reported or sent).
        /// </summary>
        public static void Begin(LaunchOptions opts, string server, MonoBehaviour host, bool automated)
        {
            if (active || Application.isEditor || automated || opts.Has("no-crash-report")) return;
            try
            {
                dir = Path.Combine(Application.persistentDataPath, "Diagnostics");
                Directory.CreateDirectory(dir);
                sentPath = Path.Combine(dir, "crash-sent.json");
                logDir = string.IsNullOrEmpty(Application.consoleLogPath) ? Application.persistentDataPath : Path.GetDirectoryName(Application.consoleLogPath);
                company = Application.companyName; product = Application.productName;
                serverUrl = server;
                BuildScrubbers(PlayerPrefs.GetString("se.name", ""));
                sessionId = Guid.NewGuid().ToString("N");
                startUtc = DateTime.UtcNow;
                markerPath = Path.Combine(dir, "session-" + sessionId + ".json");
                livePath = Path.Combine(dir, "live-" + sessionId + ".json");
                system = SystemSnapshot();
                var marker = new JObject
                {
                    ["format"] = Format, ["session_id"] = sessionId, ["start_utc"] = Iso(startUtc), ["pid"] = CurrentPid(),
                    ["version"] = ClientTelemetry.Version, ["build"] = ClientTelemetry.Build, ["build_date"] = Updater.Current?.Date ?? "",
                    ["platform"] = ClientTelemetry.Platform, ["unity_version"] = Application.unityVersion, ["debug_build"] = Debug.isDebugBuild, ["system"] = system,
                };
                File.WriteAllText(markerPath, marker.ToString(Newtonsoft.Json.Formatting.None));
                active = true;
                Application.quitting += OnQuit;
                Application.logMessageReceivedThreaded += OnLog;
                Application.lowMemory += OnLowMemory;
                // the start of this session's Player.log (engine start-up, the GPU driver version) seeds the kept log tail
                string consoleLog = Application.consoleLogPath, markerFile = markerPath;
                ThreadPool.QueueUserWorkItem(_ => Seed(consoleLog, marker, markerFile));
                if (opts.Has("dev-force-crash") && (Debug.isDebugBuild || Environment.GetEnvironmentVariable("SE_DEV_TOOLS") == "1"))
                {
                    forceAt = Math.Max(0.5, opts.Float("dev-force-crash", 10f));
                    forceKind = opts.Get("dev-crash-kind", "AccessViolation");
                    Debug.Log("[crash] dev: a forced " + forceKind + " crash in " + forceAt + " s");
                }
                WriteLive();
                if (host != null) host.StartCoroutine(Report());
            }
            catch (Exception e) { active = false; Debug.Log("[crash] reporter off: " + e.Message); }
        }

        static readonly Regex DriverRx = new Regex(@"^\s*Driver:\s*(\S.*?)\s*$", RegexOptions.Multiline);

        static void Seed(string consoleLog, JObject marker, string markerFile)   // worker thread
        {
            try
            {
                string text = string.IsNullOrEmpty(consoleLog) ? null : ReadText(consoleLog, 64 * 1024);
                if (text == null) return;
                var lines = text.Replace("\r", "").Split('\n');
                var sb = new StringBuilder();
                for (int i = Math.Max(0, lines.Length - 150); i < lines.Length; i++) if (lines[i].Length > 0) { sb.Append(Truncate(lines[i], LogLineChars)); sb.Append('\n'); }
                sb.Append("---- (session log from here) ----\n");
                var dm = DriverRx.Match(text);
                lock (gate)
                {
                    seedText = sb.ToString(); ringVersion++;
                    if (dm.Success && marker["system"] is JObject sys)
                    {
                        sys["gpu_driver"] = (string)sys["gpu_driver"] + ", driver " + dm.Groups[1].Value;
                        if (active) WriteAtomic(markerFile, marker.ToString(Newtonsoft.Json.Formatting.None));
                    }
                }
            }
            catch { }
        }

        static int CurrentPid() { try { using (var p = System.Diagnostics.Process.GetCurrentProcess()) return p.Id; } catch { return 0; } }

        static JObject SystemSnapshot() => new JObject
        {
            ["gpu_model"] = SystemInfo.graphicsDeviceName, ["gpu_vendor"] = SystemInfo.graphicsDeviceVendor, ["gpu_driver"] = SystemInfo.graphicsDeviceVersion,
            ["gpu_vram_mb"] = SystemInfo.graphicsMemorySize, ["graphics_api"] = SystemInfo.graphicsDeviceType.ToString(),
            ["cpu_model"] = SystemInfo.processorType, ["cpu_cores"] = SystemInfo.processorCount, ["ram_mb"] = SystemInfo.systemMemorySize, ["os"] = SystemInfo.operatingSystem,
        };

        static string TailPath(string sid) => Path.Combine(dir, "tail-" + sid + ".txt");

        static void OnQuit()
        {
            try { if (File.Exists(TailPath(sessionId))) File.Delete(TailPath(sessionId)); } catch { }
            // a clean exit: nothing to report next time
            active = false;
            try { if (File.Exists(markerPath)) File.Delete(markerPath); } catch { }
            try { if (File.Exists(livePath)) File.Delete(livePath); } catch { }
            try { if (File.Exists(livePath + ".tmp")) File.Delete(livePath + ".tmp"); } catch { }
        }

        // ------------------------------------------------------------------ live state
        /// <summary>Once per frame (GameBootstrap.TelemetryFrame): match state, the 10 s samples, the rolling file.</summary>
        public static void Frame(double frameMs, bool liveMatch, string match, string mode, bool spectating)
        {
            if (!active) return;
            double now = Now;
            frames++; frameSum += frameMs; if (frameMs > frameMax) frameMax = frameMs;
            if (!string.IsNullOrEmpty(mode)) { if (mode != matchMode) dirty = true; matchMode = mode; }
            if (liveMatch != inMatch || liveMatch && (match ?? "") != matchId)
            {
                inMatch = liveMatch; matchId = liveMatch ? match ?? "" : matchId; spectator = spectating;
                matchSince = liveMatch ? now : -1;
                dirty = true;
            }
            if (now >= nextSample) { nextSample = now + SampleSeconds; Sample(now); WriteLive(); }
            else if (dirty && now >= nextWrite) WriteLive();
            if (forceAt > 0 && now >= forceAt) ForceCrash();
        }

        static void Sample(double now)
        {
            double? ws = ClientTelemetry.WorkingSetMb();
            var s = new JObject
            {
                ["t_s"] = R(now), ["fps"] = frames > 0 && frameSum > 0 ? R(frames / (frameSum / 1000.0)) : 0, ["frame_ms_max"] = R(frameMax),
                ["working_set_mb"] = ws.HasValue ? (JToken)R(ws.Value) : null,
                ["alloc_mb"] = R(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576.0),
                ["reserved_mb"] = R(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / 1048576.0),
                ["mono_mb"] = R(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576.0),
                ["gfx_mb"] = R(UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver() / 1048576.0),
                ["in_match"] = inMatch,
            };
            frames = 0; frameSum = frameMax = 0;
            lock (gate)
            {
                samples.Add(s); if (samples.Count > MaxSamples) samples.RemoveAt(0);
                int ram = SystemInfo.systemMemorySize;
                if (ws.HasValue && ram > 0 && ws.Value > ram * 0.9) AddSign("working set " + Math.Round(ws.Value) + " MB of " + ram + " MB RAM");
            }
        }

        static void AddSign(string s)   // under gate
        {
            if (signs.Count >= MaxSigns || signs.Contains(s)) return;
            signs.Add(s); dirty = true;
        }

        static readonly Regex OomRx = new Regex(@"out of memory|outofmemory|could not allocate|failed to allocate|allocation fail|E_OUTOFMEMORY|not enough (?:memory|storage)", RegexOptions.IgnoreCase);

        // the session's own log tail: Unity overwrites Player.log on the next launch without keeping it when the game did
        // not exit cleanly, so the last lines are kept here (raw; scrubbed when a report is built) and written with the live file
        static readonly string[] ring = new string[LogTailLines];
        static int ringNext, ringCount, ringVersion, ringWritten = -1;
        static string seedText = "";

        static void Remember(string message, string stack, LogType type)   // under gate
        {
            string t = (DateTime.UtcNow - startUtc).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
            string tag = type == LogType.Log ? " " : type == LogType.Warning ? " W " : type == LogType.Exception ? " X " : " E ";
            string m = message ?? "";
            int nl = m.IndexOf('\n'); if (nl >= 0) m = m.Substring(0, nl);
            string line = t + tag + m.TrimEnd('\r');
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) { string f = FirstLine(stack); if (f.Length > 0) line += "  @ " + f; }
            ring[ringNext] = Truncate(line, LogLineChars);
            ringNext = (ringNext + 1) % ring.Length; if (ringCount < ring.Length) ringCount++;
            ringVersion++;
        }

        static string RingText()   // under gate
        {
            var sb = new StringBuilder(seedText.Length + ringCount * 80);
            sb.Append(seedText);
            for (int i = 0; i < ringCount; i++) { sb.Append(ring[(ringNext - ringCount + i + ring.Length) % ring.Length]); sb.Append('\n'); }
            return sb.ToString();
        }

        static void OnLog(string message, string stack, LogType type)   // any thread
        {
            if (!active) return;
            try { lock (gate) Remember(message, stack, type); } catch { }
            if (type == LogType.Log || type == LogType.Warning && !OomRx.IsMatch(message ?? "")) return;
            try
            {
                string text = Scrub(Truncate(message, 300));
                lock (gate)
                {
                    if (OomRx.IsMatch(message ?? "")) AddSign("log: " + Truncate(text, 120));
                    if (type == LogType.Warning) return;
                    var last = errors.Count > 0 ? errors[errors.Count - 1] : null;
                    if (last != null && (string)last["message"] == text) { last["count"] = (int)last["count"] + 1; return; }
                    errors.Add(new JObject
                    {
                        ["t_s"] = R((DateTime.UtcNow - startUtc).TotalSeconds),
                        ["type"] = type == LogType.Exception ? "exception" : type == LogType.Assert ? "assert" : "error",
                        ["message"] = text, ["top_frame"] = Scrub(Truncate(FirstLine(stack), 200)), ["count"] = 1,
                    });
                    if (errors.Count > MaxErrors) errors.RemoveAt(0);
                }
                dirty = true;
            }
            catch { /* never throw from the log callback */ }
        }

        static void OnLowMemory() { lock (gate) AddSign("low-memory event"); }

        /// <summary>Serialise on the main thread, write on a worker (tmp file, then replace).</summary>
        static void WriteLive(bool sync = false)
        {
            if (!active) return;
            if (Interlocked.CompareExchange(ref writing, 1, 0) != 0) return;   // a write is running; dirty stays set
            dirty = false; nextWrite = Now + ErrorWriteDelay;
            string text, tail = null;
            try
            {
                var live = new JObject
                {
                    ["session_id"] = sessionId, ["updated_utc"] = Iso(DateTime.UtcNow), ["uptime_s"] = R(Now),
                    ["in_match"] = inMatch, ["match_id"] = matchId, ["match_mode"] = matchMode, ["spectator"] = spectator,
                    ["match_s"] = matchSince >= 0 ? R(Now - matchSince) : (JToken)null,
                    ["quality"] = QualitySettings.names.Length > 0 ? QualitySettings.names[QualitySettings.GetQualityLevel()] : "",
                    ["resolution"] = Screen.width + "x" + Screen.height, ["fullscreen"] = Screen.fullScreenMode.ToString(),
                    ["vsync"] = QualitySettings.vSyncCount, ["target_fps"] = Application.targetFrameRate, ["battle_detail"] = GameSettings.BattleDetail,
                };
                lock (gate)
                {
                    live["samples"] = new JArray(samples.ToArray());
                    live["recent_errors"] = new JArray(errors.ToArray());
                    live["oom_signs"] = new JArray(signs.ToArray());
                    text = live.ToString(Newtonsoft.Json.Formatting.None);
                    if (ringWritten != ringVersion) { ringWritten = ringVersion; tail = RingText(); }
                }
            }
            catch { Interlocked.Exchange(ref writing, 0); return; }
            string path = livePath, tailPath = TailPath(sessionId);
            if (sync) { WriteAtomic(path, text); if (tail != null) WriteAtomic(tailPath, tail); Interlocked.Exchange(ref writing, 0); return; }
            ThreadPool.QueueUserWorkItem(_ => { WriteAtomic(path, text); if (tail != null) WriteAtomic(tailPath, tail); Interlocked.Exchange(ref writing, 0); });
        }

        static void WriteAtomic(string path, string text)
        {
            try
            {
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text);
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch { /* diagnostics never get in the way */ }
        }

        static void ForceCrash()
        {
            forceAt = -1;
            Debug.LogError("[crash] dev: forcing a " + forceKind + " crash now (-dev-force-crash)");
            dirty = true; Interlocked.Exchange(ref writing, 0); WriteLive(true);
            var kind = Enum.TryParse<UnityEngine.Diagnostics.ForcedCrashCategory>(forceKind, true, out var k) ? k : UnityEngine.Diagnostics.ForcedCrashCategory.AccessViolation;
            UnityEngine.Diagnostics.Utils.ForceCrash(kind);
        }

        // ------------------------------------------------------------------ reporting (next launch)
        sealed class Pending
        {
            public string Id, CrashFolder, MarkerFile, LiveFile, LogFile;   // the files to delete once it is sent
            public JObject Crash;
            public string Version, Build, Platform;
        }

        static IEnumerator Report()
        {
            // after start-up has settled; everything heavy runs on a worker thread
            yield return new WaitForSecondsRealtime(4f);
            bool share = GameSettings.ShareDiagnostics;
            try { personaRx = NameRx(SE.Runtime.Social.SocialPlatform.Current?.PlayerName); } catch { }
            string install = share ? ClientTelemetry.InstallId : "";
            string current = ClientTelemetry.Version, currentBuild = ClientTelemetry.Build, platform = ClientTelemetry.Platform;
            var task = Task.Run(() => Collect(install, current, currentBuild, platform));
            double until = Now + 60;
            while (!task.IsCompleted && Now < until) yield return null;
            if (!task.IsCompleted || task.IsFaulted) { Debug.Log("[crash] collecting reports failed: " + (task.Exception?.GetBaseException().Message ?? "timed out")); yield break; }
            var found = task.Result;
            if (found.Count == 0) yield break;
            var sent = LoadSent();
            if (!share)
            {
                foreach (var p in found) { MarkSent(sent, p, "skipped (diagnostics off)"); Cleanup(p); }
                SaveSent(sent);
                Debug.Log("[crash] " + found.Count + " crash report(s) not sent: Share diagnostics is off");
                yield break;
            }
            string url = ApiUrl(serverUrl);
            int n = 0;
            foreach (var p in found)
            {
                if (n++ >= MaxReportsPerLaunch) break;
                var msg = new JObject { ["t"] = "telemetry", ["kind"] = "crash", ["install"] = install, ["build"] = p.Build, ["version"] = p.Version, ["platform"] = p.Platform, ["crash"] = p.Crash };
                byte[] body = Encoding.UTF8.GetBytes(msg.ToString(Newtonsoft.Json.Formatting.None));
                try { File.WriteAllText(LastReportPath, msg.ToString(Newtonsoft.Json.Formatting.Indented)); } catch { }
                if (url == null) { Debug.Log("[crash] no server to send to"); yield break; }
                var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST) { uploadHandler = new UploadHandlerRaw(body), downloadHandler = new DownloadHandlerBuffer(), timeout = 10 };
                req.SetRequestHeader("Content-Type", "application/json");
                yield return req.SendWebRequest();
                long code = req.responseCode;
                string answer = req.downloadHandler?.text ?? "";
                bool final = code >= 200 && code < 300 || code >= 400 && code < 500 && code != 408 && code != 429;
                Debug.Log("[crash] report " + p.Id + " (" + (string)p.Crash["kind"] + ", " + body.Length + " bytes) -> " + (code > 0 ? code.ToString() : req.error) + " " + Truncate(answer, 120));
                req.Dispose();
                if (final) { MarkSent(sent, p, code + " " + Truncate(answer, 60)); Cleanup(p); }
                else if (Attempt(sent, p) >= MaxAttempts) { MarkSent(sent, p, "gave up: " + code); Cleanup(p); }
                SaveSent(sent);
            }
        }

        static string ApiUrl(string server)
        {
            if (!Uri.TryCreate(server ?? "", UriKind.Absolute, out var ws) || ws.Scheme != "ws" && ws.Scheme != "wss") return null;
            var u = new UriBuilder(ws) { Scheme = ws.Scheme == "wss" ? "https" : "http", Path = "/api/telemetry", Query = "" };
            if (u.Port == (ws.Scheme == "wss" ? 443 : 80)) u.Port = -1;
            return u.Uri.AbsoluteUri;
        }

        /// <summary>Worker thread: earlier sessions' markers and new crash folders, built into reports.</summary>
        static List<Pending> Collect(string install, string currentVersion, string currentBuild, string platform)
        {
            var sent = LoadSent();
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in (JArray)sent["sent"]) done.Add((string)e["id"] ?? "");
            var result = new List<Pending>();

            // 1. sessions that never cleared their marker (not this one, not another instance still running)
            var sessions = new List<(JObject marker, JObject live, string markerFile, string liveFile, DateTime start, DateTime alive)>();
            foreach (var file in Directory.GetFiles(dir, "session-*.json"))
            {
                if (string.Equals(file, markerPath, StringComparison.OrdinalIgnoreCase)) continue;
                JObject marker = ReadJson(file);
                string sid = marker != null ? (string)marker["session_id"] : null;
                if (sid == null) { TryDelete(file); continue; }
                if (StillRunning(marker)) continue;
                string liveFile = Path.Combine(dir, "live-" + sid + ".json");
                JObject live = ReadJson(liveFile) ?? ReadJson(liveFile + ".tmp");
                DateTime start = Time0(marker["start_utc"]), alive = live != null ? Time0(live["updated_utc"]) : start;
                if (done.Contains(sid) || DateTime.UtcNow - start > MaxAge) { TryDelete(file); TryDelete(liveFile); TryDelete(liveFile + ".tmp"); TryDelete(Path.Combine(dir, "log-" + sid + ".txt")); TryDelete(TailPath(sid)); continue; }
                // the previous session's log is Player-prev.log only until the launch after this one: keep its tail now
                string logFile = Path.Combine(dir, "log-" + sid + ".txt");
                if (!File.Exists(logFile))
                {
                    string prev = Path.Combine(logDir, "Player-prev.log");
                    DateTime prevTime = File.Exists(prev) ? File.GetLastWriteTimeUtc(prev) : DateTime.MinValue;
                    if (prevTime >= start.AddSeconds(-5) && prevTime <= alive.AddMinutes(10)) { string tail = LogTail(prev); if (tail != null) try { File.WriteAllText(logFile, tail); } catch { } }
                }
                sessions.Add((marker, live, file, liveFile, start, alive));
            }

            // 2. Unity crash folders not yet reported (crash.dmp is never touched)
            var folders = new List<(string path, DateTime time)>();
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { roots.Add(Path.GetFullPath(Path.Combine(Path.GetTempPath(), company, product, "Crashes"))); } catch { }
            try { roots.Add(Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", company, product, "Crashes"))); } catch { }
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var d in Directory.GetDirectories(root, "Crash_*"))
                {
                    string name = Path.GetFileName(d);
                    DateTime t = Directory.GetCreationTimeUtc(d);
                    if (done.Contains(name) || DateTime.UtcNow - t > MaxAge) continue;
                    // the crash handler may still be writing: wait a little for error.log
                    for (int k = 0; k < 20 && !File.Exists(Path.Combine(d, "error.log")) && DateTime.UtcNow - t < TimeSpan.FromSeconds(30); k++) Thread.Sleep(1000);
                    folders.Add((d, t));
                }
            }
            folders.Sort((a, b) => b.time.CompareTo(a.time));

            // 3. pair each crash folder with the session it ended; the rest of the sessions are unclean exits
            var used = new HashSet<int>();
            foreach (var (path, time) in folders)
            {
                int best = -1;
                for (int i = 0; i < sessions.Count; i++)
                    if (!used.Contains(i) && time >= sessions[i].start.AddSeconds(-5) && time <= sessions[i].alive.AddMinutes(5)) { best = i; break; }
                var s = best >= 0 ? sessions[best] : default;
                if (best >= 0) used.Add(best);
                var p = Build(install, "native_crash", best >= 0 ? s.marker : null, best >= 0 ? s.live : null, path, time, currentVersion, currentBuild, platform);
                p.CrashFolder = Path.GetFileName(path);
                if (best >= 0) { p.MarkerFile = s.markerFile; p.LiveFile = s.liveFile; p.LogFile = Path.Combine(dir, "log-" + (string)s.marker["session_id"] + ".txt"); }
                result.Add(p);
            }
            for (int i = 0; i < sessions.Count; i++)
            {
                if (used.Contains(i)) continue;
                var s = sessions[i];
                var p = Build(install, "unclean_exit", s.marker, s.live, null, s.alive, currentVersion, currentBuild, platform);
                p.MarkerFile = s.markerFile; p.LiveFile = s.liveFile; p.LogFile = Path.Combine(dir, "log-" + (string)s.marker["session_id"] + ".txt");
                result.Add(p);
            }
            return result;
        }

        static bool StillRunning(JObject marker)
        {
            int pid = (int?)marker["pid"] ?? 0;
            if (pid <= 0 || pid == CurrentPid()) return false;
            try
            {
                using (var p = System.Diagnostics.Process.GetProcessById(pid))
                {
                    if (p.HasExited) return false;
                    // a reused pid belongs to a process that started at another time
                    return Math.Abs((p.StartTime.ToUniversalTime() - Time0(marker["start_utc"])).TotalSeconds) < 30;
                }
            }
            catch { return false; }
        }

        static Pending Build(string install, string kind, JObject marker, JObject live, string folder, DateTime crashTime, string currentVersion, string currentBuild, string platform)
        {
            var c = new JObject { ["kind"] = kind };
            string sid = marker != null ? (string)marker["session_id"] : null;
            string id = sid ?? Md5(install + "|" + Path.GetFileName(folder));
            c["report_id"] = id;
            var details = new JObject { ["format"] = Format };
            DateTime start = marker != null ? Time0(marker["start_utc"]) : DateTime.MinValue;
            DateTime alive = live != null ? Time0(live["updated_utc"]) : start;

            // error.log: exception, module, time, memory, native frames
            var frameList = new List<string>();
            if (folder != null)
            {
                details["crash_folder"] = Path.GetFileName(folder);
                string err = ReadText(Path.Combine(folder, "error.log"), 512 * 1024);   // older players; Unity 6 writes none
                if (err != null) ParseErrorLog(err, c, frameList, ref crashTime);
                // Unity 6: "Crash!!!", the module list (name, base, size) and the stack trace at the end of the folder's Player.log
                string plog = ReadText(Path.Combine(folder, "Player.log"), 2 * LogReadBytes, true);
                var modules = plog != null ? Modules(plog) : new List<Mod>();
                if (frameList.Count == 0 && plog != null) ParseFrames(plog, frameList, modules);
                // the exception record of crash.dmp, read here on this machine (the dump itself is never sent)
                if (ReadDumpException(Path.Combine(folder, "crash.dmp"), out uint code, out ulong address, out DateTime dumpTime))
                {
                    c["exception_code"] = "0x" + code.ToString("x8");
                    c["exception_type"] = ExceptionName(code);
                    // Unity's crash handler re-raises: an address in the system's RaiseException is the handler, not the fault
                    var mod = ModuleAt(modules, address);
                    bool handler = mod != null && (mod.Name.StartsWith("KERNELBASE", StringComparison.OrdinalIgnoreCase) || mod.Name.StartsWith("ntdll", StringComparison.OrdinalIgnoreCase)) && frameList.Count > 0;
                    if (mod != null && !handler) { c["fault_module"] = mod.Name; c["fault_offset"] = "+0x" + (address - mod.Start).ToString("x"); }
                    if (err == null && dumpTime > DateTime.MinValue) crashTime = dumpTime;
                }
                if (c["fault_module"] == null && frameList.Count > 0)
                {
                    // the first frame below the crash handler's
                    string first = frameList[0]; int cut = first.IndexOfAny(new[] { '!', '+' });
                    string name = cut > 0 ? first.Substring(0, cut) : first;
                    var mod = modules.Find(x => x.Name.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase));
                    c["fault_module"] = mod != null ? mod.Name : name;
                    if (cut > 0 && first[cut] == '+') c["fault_offset"] = first.Substring(cut);
                }
                details["error_log"] = err != null;
            }
            c["crash_time"] = Iso(crashTime);
            if (marker != null)
            {
                c["session_start"] = Iso(start);
                c["session_s"] = R((crashTime - start).TotalSeconds);
                c["last_alive_s"] = live != null ? R((crashTime - alive).TotalSeconds) : (JToken)null;
                c["build_date"] = marker["build_date"]; c["unity_version"] = marker["unity_version"]; c["debug_build"] = marker["debug_build"];
                if (marker["system"] is JObject sys) foreach (var kv in sys) c[kv.Key] = kv.Value;
            }
            if (live != null)
            {
                foreach (var k in new[] { "in_match", "match_mode", "spectator", "match_s", "quality", "resolution", "fullscreen", "vsync", "target_fps", "battle_detail", "samples", "recent_errors" })
                    if (live[k] != null && live[k].Type != JTokenType.Null) c[k] = live[k];
                string mid = (string)live["match_id"];
                if (!string.IsNullOrEmpty(mid)) c["match_id"] = mid;
                if (live["samples"] is JArray sa && sa.Count > 0 && sa[sa.Count - 1] is JObject ls)
                {
                    c["last_fps"] = ls["fps"]; c["last_working_set_mb"] = ls["working_set_mb"]; c["last_alloc_mb"] = ls["alloc_mb"]; c["last_mono_mb"] = ls["mono_mb"];
                }
            }
            if (frameList.Count > 0)
            {
                var fa = new JArray(); foreach (var f in frameList) fa.Add(Scrub(f));
                c["frames"] = fa; c["top_frame"] = fa[0];
            }
            c["stack_hash"] = Hash((string)c["exception_code"] + "|" + (string)c["fault_module"] + "|" + string.Join("|", frameList.GetRange(0, Math.Min(8, frameList.Count))) + "|" + (frameList.Count == 0 ? kind : ""));

            // the session's log: the copy in the crash folder, else the tail kept from Player-prev.log
            string tail = null, source = null;
            if (folder != null && File.Exists(Path.Combine(folder, "Player.log"))) { tail = LogTail(Path.Combine(folder, "Player.log"), true); source = "crash_folder"; }
            if (tail == null && sid != null) { string lf = Path.Combine(dir, "log-" + sid + ".txt"); if (File.Exists(lf)) { tail = ReadText(lf, LogTailChars * 2); source = "player_prev"; } }
            // else the session's own record of its last log lines (Unity keeps no Player-prev.log after an unclean exit)
            if (tail == null && sid != null && File.Exists(TailPath(sid))) { tail = LogTail(TailPath(sid)); source = "session_log"; }

            // out-of-memory and GPU signs
            var oom = new JArray();
            if (live?["oom_signs"] is JArray ls2) foreach (var s in ls2) oom.Add(s);
            int pct = (int?)c["memory_in_use_pct"] ?? 0;
            if (pct >= 95) oom.Add("error.log: " + pct + "% physical memory in use");
            var gpu = new JArray();
            if (tail != null)
                foreach (var line in tail.Split('\n'))
                {
                    if (OomRx.IsMatch(line) && oom.Count < MaxSigns) oom.Add("log: " + Truncate(line.Trim(), 120));
                    if (GpuRx.IsMatch(line) && gpu.Count < 4) gpu.Add(Truncate(line.Trim(), 160));
                }
            c["oom"] = oom.Count > 0;
            if (oom.Count > 0) c["oom_signs"] = oom;
            if (gpu.Count > 0) details["gpu_signs"] = gpu;
            if (tail != null) { c["log_source"] = source; c["log_tail"] = tail; }
            c["details"] = details.ToString(Newtonsoft.Json.Formatting.None);

            // the size cap: the log tail gives way first
            var p = new Pending
            {
                Id = id, Crash = c,
                Version = marker != null ? (string)marker["version"] ?? currentVersion : currentVersion,
                Build = marker != null ? (string)marker["build"] ?? currentBuild : currentBuild,
                Platform = marker != null ? (string)marker["platform"] ?? platform : platform,
            };
            for (int guard = 0; guard < 8 && Encoding.UTF8.GetByteCount(c.ToString(Newtonsoft.Json.Formatting.None)) > MaxReportBytes - 512; guard++)
            {
                string t = (string)c["log_tail"];
                if (string.IsNullOrEmpty(t)) { c.Remove("recent_errors"); c.Remove("samples"); continue; }
                c["log_tail"] = t.Substring(t.Length / 2);
            }
            return p;
        }

        static readonly Regex GpuRx = new Regex(@"device (?:removed|hung|reset|lost)|DXGI_ERROR|TDR|graphics device is lost", RegexOptions.IgnoreCase);
        static readonly Regex CausedRx = new Regex(@"caused an? (.+?) \((0x[0-9a-fA-F]+)\)");
        static readonly Regex ModuleRx = new Regex(@"in module ([^\s]+?)(?: at ([0-9a-fA-Fx:]+))?\.?\s*$", RegexOptions.Multiline);
        static readonly Regex WhenRx = new Regex(@"Error occurred at (\d{4}-\d{2}-\d{2}_\d{6})");
        static readonly Regex MemPctRx = new Regex(@"(\d+)% physical memory in use");
        static readonly Regex MemFreeRx = new Regex(@"(\d+) MB physical memory \[(\d+) MB free\]");
        static readonly Regex FrameRx = new Regex(@"^\s*(?:0x)?([0-9A-Fa-f]{8,16}) \(([^)]+)\) (.*)$", RegexOptions.Multiline);
        static readonly Regex ModuleLineRx = new Regex(@":([^\\/:\r\n]+?) \(([0-9A-Fa-f]{16})\), size: (\d+)");
        static readonly Regex HandlerRx = new Regex(@"^(?:RaiseException|RtlRaiseException|KiUserExceptionDispatcher|_?CxxThrowException|UnhandledExceptionFilter)\b");

        sealed class Mod { public string Name; public ulong Start, Size; }

        static List<Mod> Modules(string log)
        {
            var list = new List<Mod>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in ModuleLineRx.Matches(log))
            {
                if (!seen.Add(m.Groups[1].Value)) continue;
                if (ulong.TryParse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) && ulong.TryParse(m.Groups[3].Value, out var s))
                    list.Add(new Mod { Name = m.Groups[1].Value, Start = b, Size = s });
            }
            return list;
        }
        static Mod ModuleAt(List<Mod> modules, ulong address)
        {
            foreach (var m in modules) if (address >= m.Start && address < m.Start + m.Size) return m;
            return null;
        }

        /// <summary>MINIDUMP_EXCEPTION_STREAM of a minidump: the exception code and address, and the dump's time. Nothing else is read.</summary>
        static bool ReadDumpException(string path, out uint code, out ulong address, out DateTime time)
        {
            code = 0; address = 0; time = DateTime.MinValue;
            try
            {
                if (!File.Exists(path)) return false;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var br = new BinaryReader(fs))
                {
                    if (fs.Length < 32 || br.ReadUInt32() != 0x504D444D) return false;   // "MDMP"
                    br.ReadUInt32();
                    uint streams = br.ReadUInt32(), directory = br.ReadUInt32();
                    br.ReadUInt32();
                    uint stamp = br.ReadUInt32();
                    if (stamp > 0) time = DateTimeOffset.FromUnixTimeSeconds(stamp).UtcDateTime;
                    if (streams > 4096) return false;
                    for (uint i = 0; i < streams; i++)
                    {
                        fs.Position = directory + i * 12L;
                        uint type = br.ReadUInt32(), size = br.ReadUInt32(), rva = br.ReadUInt32();
                        if (type != 6 || size < 40 || rva + 40L > fs.Length) continue;   // ExceptionStream
                        fs.Position = rva + 8L;
                        code = br.ReadUInt32(); br.ReadUInt32(); br.ReadUInt64();
                        address = br.ReadUInt64();
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        static string ExceptionName(uint code)
        {
            switch (code)
            {
                case 0xC0000005: return "Access Violation";
                case 0xC00000FD: return "Stack Overflow";
                case 0xC0000409: return "Stack Buffer Overrun (fail fast)";
                case 0xC0000374: return "Heap Corruption";
                case 0xC0000017: return "No Memory";
                case 0xC000001D: return "Illegal Instruction";
                case 0xC0000094: return "Integer Divide by Zero";
                case 0xC0000420: return "Assertion Failure";
                case 0xC0000006: return "In-Page Error";
                case 0xE06D7363: return "C++ Exception";
                case 0x80000003: return "Breakpoint";
                case 0x40000015: return "Fatal App Exit (abort)";
                default: return "Exception";
            }
        }

        static void ParseErrorLog(string err, JObject c, List<string> frameList, ref DateTime crashTime)
        {
            var m = CausedRx.Match(err);
            if (m.Success) { c["exception_type"] = m.Groups[1].Value.Trim(); c["exception_code"] = m.Groups[2].Value.ToLowerInvariant(); }
            m = ModuleRx.Match(err);
            if (m.Success) { c["fault_module"] = m.Groups[1].Value; if (m.Groups[2].Success) c["fault_offset"] = m.Groups[2].Value; }
            m = WhenRx.Match(err);
            if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t)) crashTime = t.ToUniversalTime();
            m = MemPctRx.Match(err);
            if (m.Success) c["memory_in_use_pct"] = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            m = MemFreeRx.Match(err);
            if (m.Success) c["memory_free_mb"] = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            // the crashed thread's stack comes first after "Stack Trace of Crashed Thread"; else every frame in the file
            int at = err.IndexOf("Stack Trace of Crashed Thread", StringComparison.OrdinalIgnoreCase);
            ParseFrames(at >= 0 ? err.Substring(at) : err, frameList);
        }

        /// <summary>Native frames as module!symbol, or module+0xoffset where the player has no symbol (stable across runs of a build).</summary>
        static void ParseFrames(string text, List<string> frameList, List<Mod> modules = null)
        {
            int crash = text.IndexOf("OUTPUTTING STACK TRACE", StringComparison.OrdinalIgnoreCase);
            if (crash >= 0) text = text.Substring(crash);
            foreach (Match m in FrameRx.Matches(text))
            {
                string module = m.Groups[2].Value.Trim(), rest = m.Groups[3].Value.Trim();
                rest = Regex.Replace(rest, @"^\[[^\]]*\]\s*", "");          // [C:\build\...\file.cpp:123]
                rest = Regex.Replace(rest, @"\s*\+0x[0-9a-fA-F]+", "");     // offsets
                if (frameList.Count == 0 && HandlerRx.IsMatch(rest)) continue;   // the crash handler's own frames
                string frame;
                if (rest.Length == 0 || rest.StartsWith("(function-name not available", StringComparison.Ordinal) || rest == "?")
                {
                    ulong a = 0;
                    var mod = modules != null && ulong.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a) ? ModuleAt(modules, a) : null;
                    frame = mod != null ? module + "+0x" + (a - mod.Start).ToString("x") : module + "!?";
                }
                else frame = module + "!" + rest;
                frameList.Add(Truncate(frame, 200));
                if (frameList.Count >= MaxFrames) break;
            }
        }

        // ------------------------------------------------------------------ the sent record
        static JObject LoadSent()
        {
            var j = ReadJson(sentPath) ?? new JObject();
            if (!(j["sent"] is JArray)) j["sent"] = new JArray();
            if (!(j["attempts"] is JObject)) j["attempts"] = new JObject();
            return j;
        }
        static void MarkSent(JObject sent, Pending p, string status)
        {
            var list = (JArray)sent["sent"];
            list.Add(new JObject { ["id"] = p.Id, ["at"] = Iso(DateTime.UtcNow), ["status"] = status });
            if (p.CrashFolder != null) list.Add(new JObject { ["id"] = p.CrashFolder, ["at"] = Iso(DateTime.UtcNow), ["status"] = "report " + p.Id });
            while (list.Count > MaxSentKept) list.RemoveAt(0);
            ((JObject)sent["attempts"]).Remove(p.Id);
        }
        static int Attempt(JObject sent, Pending p)
        {
            var a = (JObject)sent["attempts"];
            int n = ((int?)a[p.Id] ?? 0) + 1;
            a[p.Id] = n;
            return n;
        }
        static void SaveSent(JObject sent) => WriteAtomic(sentPath, sent.ToString(Newtonsoft.Json.Formatting.Indented));
        static void Cleanup(Pending p)
        {
            TryDelete(p.MarkerFile); TryDelete(p.LiveFile); TryDelete(p.LiveFile != null ? p.LiveFile + ".tmp" : null); TryDelete(p.LogFile);
            if (p.LogFile != null) { string sid = Path.GetFileNameWithoutExtension(p.LogFile).Substring(4); TryDelete(TailPath(sid)); TryDelete(TailPath(sid) + ".tmp"); }
        }

        // ------------------------------------------------------------------ files
        static JObject ReadJson(string path)
        {
            try { return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null; } catch { return null; }
        }
        static void TryDelete(string path) { try { if (path != null && File.Exists(path)) File.Delete(path); } catch { } }

        /// <summary>The file's text (at most <paramref name="max"/> bytes: its start, or its end).</summary>
        static string ReadText(string path, int max, bool end = false)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    if (end && len > max) fs.Seek(len - max, SeekOrigin.Begin);
                    var buf = new byte[(int)Math.Min(len, max)];
                    int n = 0, r;
                    while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                    return Encoding.UTF8.GetString(buf, 0, n);
                }
            }
            catch { return null; }
        }

        /// <summary>The last ~300 lines of a log, each cut to 300 characters, scrubbed, at most 32 000 characters.</summary>
        static string LogTail(string path, bool cutAtCrash = false)
        {
            string text = ReadText(path, LogReadBytes, true);
            if (text == null) return null;
            if (cutAtCrash)
            {
                // the crash handler's module list and stack trace are summarised in frames; keep the lines before them
                int k = text.IndexOf("\nCrash!!!", StringComparison.Ordinal);
                if (k >= 0) text = text.Substring(0, k) + "\nCrash!!! (module list and stack trace omitted here: see frames)";
            }
            var lines = text.Replace("\r", "").Split('\n');
            int from = Math.Max(lines.Length > 1 && text.Length >= LogReadBytes ? 1 : 0, lines.Length - LogTailLines);
            var sb = new StringBuilder();
            for (int i = from; i < lines.Length; i++) { sb.Append(Truncate(lines[i], LogLineChars)); if (i < lines.Length - 1) sb.Append('\n'); }
            string tail = Scrub(sb.ToString());
            return tail.Length > LogTailChars ? tail.Substring(tail.Length - LogTailChars) : tail;
        }

        // ------------------------------------------------------------------ scrubbing
        static readonly Regex PathUserRx = new Regex(@"([A-Za-z]:[\\/]+(?:Users|Documents and Settings)[\\/]+)[^\\/\s""'<>]+", RegexOptions.IgnoreCase);
        static readonly Regex UnixUserRx = new Regex(@"(/(?:home|Users)/)[^/\s""'<>]+");
        static readonly Regex EmailRx = new Regex(@"[\w.+-]+@[\w-]+\.[\w.-]+");
        static readonly Regex Ip4Rx = new Regex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b");
        static readonly Regex Ip6Rx = new Regex(@"\b(?:[0-9a-fA-F]{1,4}:){4,7}[0-9a-fA-F]{1,4}\b");
        static readonly Regex SteamRx = new Regex(@"\b7656119\d{10}\b");

        static void BuildScrubbers(string playerName)
        {
            userRx = NameRx(Environment.UserName);
            machineRx = NameRx(Environment.MachineName);
            playerRx = playerName != "Commander" ? NameRx(playerName) : null;
        }

        // Steam lines name the player and their friends (SteamInvites.cs)
        static readonly Regex[] SteamNameRx =
        {
            new Regex(@"(signed in as "")[^""]*("")"), new Regex(@"(InviteUserToLobby ).*?( (d+))"),
            new Regex(@"(JoinRequested_t: .*? from ).*$", RegexOptions.Multiline), new Regex(@"(LobbyChatUpdate_t: ).*$", RegexOptions.Multiline),
            new Regex(@"(\bfriend ).*?( is in lobby)"),
        };
        static readonly string[] SteamNameTo = { "$1<player>$2", "$1<friend>$2", "$1<friend>", "$1<friend> (redacted)", "$1<friend>$2" };
        static Regex NameRx(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 3) return null;
            try { return new Regex(@"(?<![\w])" + Regex.Escape(name.Trim()) + @"(?![\w])", RegexOptions.IgnoreCase); } catch { return null; }
        }

        /// <summary>User and machine names, the player's name, emails, IP addresses and Steam ids never leave the machine.</summary>
        public static string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            s = PathUserRx.Replace(s, "$1<user>");
            s = UnixUserRx.Replace(s, "$1<user>");
            if (userRx != null) s = userRx.Replace(s, "<user>");
            if (machineRx != null) s = machineRx.Replace(s, "<machine>");
            if (playerRx != null) s = playerRx.Replace(s, "<player>");
            if (personaRx != null) s = personaRx.Replace(s, "<player>");
            for (int i = 0; i < SteamNameRx.Length; i++) s = SteamNameRx[i].Replace(s, SteamNameTo[i]);
            s = EmailRx.Replace(s, "<email>");
            s = Ip4Rx.Replace(s, m => m.Value == "127.0.0.1" || m.Value == "0.0.0.0" ? m.Value : "<ip>");
            s = Ip6Rx.Replace(s, "<ip>");
            s = SteamRx.Replace(s, "<steamid>");
            return s;
        }

        // ------------------------------------------------------------------ helpers
        static string Iso(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        static DateTime Time0(JToken t)
        {
            if (t == null) return DateTime.MinValue;
            if (t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
            return DateTime.TryParse((string)t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;
        }
        static double R(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Round(v, 2);
        static string FirstLine(string s) { if (string.IsNullOrEmpty(s)) return ""; int i = s.IndexOf('\n'); return (i < 0 ? s : s.Substring(0, i)).Trim(); }
        static string Truncate(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n);
        static string Md5(string s)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                var b = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(32);
                foreach (var x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }
        static string Hash(string s)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; }
                return h.ToString("x16");
            }
        }
    }
}
