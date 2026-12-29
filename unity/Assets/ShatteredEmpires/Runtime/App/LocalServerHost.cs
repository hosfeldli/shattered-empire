using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SE.Runtime.App
{
    /// <summary>
    /// Host your own server (Settings › Server; user request 2026-12-28: "have the ability to host your own server in
    /// settings"). Starts the game's own Node server (server/index.js, the same code as the public server) as a child
    /// process on this PC, so friends can join matches on it by entering its address in Multiplayer › Advanced › Server.
    /// Off by default and never started automatically: the player starts it from Settings each session.
    ///
    /// Where things are:
    ///   the server: &lt;game folder&gt;/ServerHost/server/index.js (copied there by SE.EditorTools.BuildScript), or the
    ///     repository's server/ in the editor;
    ///   the Node runtime: &lt;game folder&gt;/ServerHost/node/node.exe when the build bundles one, else node.exe on PATH or
    ///     in Program Files\nodejs (Node.js 20 or newer);
    ///   saved matches: &lt;persistentDataPath&gt;/HostedServer/snapshots (so a restarted server resumes them).
    ///
    /// Stopping: <see cref="Stop"/> (the Settings switch), quitting the game (Application.quitting) and, if the game dies
    /// without quitting, the server itself, which exits within about two seconds once SE_PARENT_PID is gone
    /// (server/index.js). Nothing here opens firewall or router ports; the Settings tab says what to forward.
    /// Process output is read on thread-pool threads; only the volatile fields below cross threads.
    /// </summary>
    public static class LocalServerHost
    {
        public const int DefaultPort = 8137;
        const string PortKey = "se.host.port", PublicKey = "se.host.public";

        static volatile Process proc;
        static volatile bool listening, exited;
        static volatile string lastError = "";
        static bool hooked;
        static string startError = "";
        static readonly object tailLock = new object();
        static readonly Queue<string> tail = new Queue<string>();

        /// <summary>The TCP port the server listens on (saved; 1024-65535).</summary>
        public static int Port
        {
            get { int p = PlayerPrefs.GetInt(PortKey, DefaultPort); return p >= 1024 && p <= 65535 ? p : DefaultPort; }
            set { PlayerPrefs.SetInt(PortKey, Mathf.Clamp(value, 1024, 65535)); PlayerPrefs.Save(); }
        }

        /// <summary>The address friends over the internet use (the host's public IP or a DNS name), typed by the host;
        /// empty: invites carry this PC's local network address.</summary>
        public static string PublicHost
        {
            get => PlayerPrefs.GetString(PublicKey, "");
            set { PlayerPrefs.SetString(PublicKey, (value ?? "").Trim()); PlayerPrefs.Save(); }
        }

        /// <summary>True while the server this game started is up and accepting connections.</summary>
        public static bool Running => proc != null && listening && !exited;
        /// <summary>True from Start until the server listens or exits.</summary>
        public static bool Starting => proc != null && !listening && !exited;

        /// <summary>The address this PC's own game uses to reach the server.</summary>
        public static string LoopbackUrl => "ws://127.0.0.1:" + Port + "/ws";

        /// <summary>A one-line state for the Settings tab.</summary>
        public static string Status
        {
            get
            {
                if (Running) return "Running on port " + Port + ".";
                if (Starting) return "Starting…";
                if (proc != null && exited) return "The server stopped" + (string.IsNullOrEmpty(lastError) ? "." : ": " + lastError);
                if (!string.IsNullOrEmpty(startError)) return startError;
                return "Off.";
            }
        }

        /// <summary>The server entry script, or null when this build has none.</summary>
        public static string ServerScript()
        {
            try
            {
                string game = Path.GetDirectoryName(Application.dataPath);   // <game>/ShatteredEmpires_Data -> <game>; unity/Assets -> unity
                string[] candidates = Application.isEditor
                    ? new[] { Path.Combine(game, "..", "server", "index.js") }
                    : new[] { Path.Combine(game, "ServerHost", "server", "index.js") };
                foreach (var c in candidates) { string f = Path.GetFullPath(c); if (File.Exists(f)) return f; }
            }
            catch { }
            return null;
        }

        /// <summary>The Node.js runtime: bundled with the game, else on PATH, else Program Files\nodejs; null if none.</summary>
        public static string NodeRuntime()
        {
            try
            {
                string game = Path.GetDirectoryName(Application.dataPath);
                string bundled = Path.Combine(game, "ServerHost", "node", "node.exe");
                if (File.Exists(bundled)) return bundled;
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    try { string f = Path.Combine(dir.Trim().Trim('"'), "node.exe"); if (File.Exists(f)) return f; } catch { }
                }
                string pf = Environment.GetEnvironmentVariable("ProgramFiles");
                if (!string.IsNullOrEmpty(pf)) { string f = Path.Combine(pf, "nodejs", "node.exe"); if (File.Exists(f)) return f; }
            }
            catch { }
            return null;
        }

        /// <summary>Starts the server (no-op while one runs). False, with <see cref="Status"/> saying why, when it cannot.</summary>
        public static bool Start()
        {
            if (proc != null && !exited) return true;
            startError = "";
            Cleanup();
            string script = ServerScript();
            if (script == null) { startError = "This copy of the game has no server files (ServerHost folder)."; return false; }
            string node = NodeRuntime();
            if (node == null) { startError = "Node.js was not found. Install Node.js 20 or newer (nodejs.org), then start the server again."; return false; }
            try
            {
                string data = Path.Combine(Application.persistentDataPath, "HostedServer");
                Directory.CreateDirectory(data);
                var psi = new ProcessStartInfo(node, "\"" + script + "\"")
                {
                    WorkingDirectory = data, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false,
                };
                psi.EnvironmentVariables["PORT"] = Port.ToString();
                psi.EnvironmentVariables["SNAPSHOT_DIR"] = Path.Combine(data, "snapshots");
                psi.EnvironmentVariables["APP_VERSION"] = "hosted-" + Application.version;
                psi.EnvironmentVariables["SE_PARENT_PID"] = CurrentPid().ToString();
                // the default admin PIN is public in the repo: a hosted server gets a fresh random one each start, so nobody can
                // administer someone else's hosted server with it
                psi.EnvironmentVariables["ADMIN_PIN"] = System.Guid.NewGuid().ToString("N");
                // a hosted server never talks to Google Cloud, whatever this PC's environment holds
                foreach (var k in new[] { "SNAPSHOT_BUCKET", "DOWNLOAD_BUCKET", "TELEMETRY_DATASET", "SERVE_CLIENT", "HOST" })
                    if (psi.EnvironmentVariables.ContainsKey(k)) psi.EnvironmentVariables.Remove(k);
                listening = false; exited = false; lastError = "";
                lock (tailLock) tail.Clear();
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                // events of a process stopped earlier never touch the state of the current one
                p.OutputDataReceived += (_, e) => { if (ReferenceEquals(proc, p)) OnLine(e.Data, false); };
                p.ErrorDataReceived += (_, e) => { if (ReferenceEquals(proc, p)) OnLine(e.Data, true); };
                p.Exited += (_, __) => { if (ReferenceEquals(proc, p)) exited = true; };
                proc = p;
                if (!p.Start()) { proc = null; startError = "The server could not be started."; p.Dispose(); return false; }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!hooked) { hooked = true; Application.quitting += Stop; }
                Debug.Log("[host] server started on port " + Port + (node.Contains("ServerHost") ? " (bundled Node)" : " (installed Node)"));
                return true;
            }
            catch (Exception e) { proc = null; startError = "The server could not be started: " + e.Message; Debug.LogWarning("[host] " + e); return false; }
        }

        /// <summary>Stops the server this game started (matches on it end for everyone).</summary>
        public static void Stop()
        {
            if (proc == null) return;
            try { if (!proc.HasExited) proc.Kill(); } catch (Exception e) { Debug.LogWarning("[host] stop: " + e.Message); }
            Debug.Log("[host] stopped");
            Cleanup();
        }

        static void Cleanup()
        {
            if (proc == null) return;
            try { proc.Dispose(); } catch { }
            proc = null; listening = false; exited = false;
        }

        static void OnLine(string line, bool error)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (!error && line.Contains("listening on :")) listening = true;
            lock (tailLock) { tail.Enqueue(line); while (tail.Count > 12) tail.Dequeue(); }
            if (error || line.Contains("\"ERROR\""))
            {
                // the reasons a player can act on, in plain words; anything else as its first line
                if (line.Contains("EADDRINUSE")) lastError = "port " + Port + " is already in use (another server, or pick another port)";
                else if (line.Contains("EACCES")) lastError = "port " + Port + " is not allowed on this PC (pick another port)";
                else if (lastError.Length == 0) lastError = line.Length > 160 ? line.Substring(0, 160) + "…" : line;
            }
        }

        /// <summary>The server's last output lines (for the log button).</summary>
        public static string Tail() { lock (tailLock) return string.Join("\n", tail.ToArray()); }

        static int CurrentPid() { try { using (var p = Process.GetCurrentProcess()) return p.Id; } catch { return 0; } }

        /// <summary>This PC's IPv4 addresses on its local networks (private ranges first; no loopback or link-local).</summary>
        public static List<string> LanAddresses()
        {
            // cached for 10 s: the Settings tab asks twice a second, and a host-name lookup can be slow
            if (lanCache != null && Time.realtimeSinceStartup - lanAt < 10f) return lanCache;
            var list = new List<string>();
            try
            {
                foreach (var a in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                {
                    if (a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a)) continue;
                    var b = a.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue;
                    string s = a.ToString();
                    if (!list.Contains(s)) list.Add(s);
                }
            }
            catch { }
            list.Sort((x, y) => Rank(x).CompareTo(Rank(y)));
            lanCache = list; lanAt = Time.realtimeSinceStartup;
            return list;
        }

        static List<string> lanCache;
        static float lanAt;

        static int Rank(string ip) => ip.StartsWith("192.168.") ? 0 : ip.StartsWith("10.") ? 1 : ip.StartsWith("172.") ? 2 : 3;

        /// <summary>The address to give friends: the typed public address, else the first local network address.</summary>
        public static string FriendUrl()
        {
            string host = PublicHost;
            if (string.IsNullOrEmpty(host)) { var lan = LanAddresses(); host = lan.Count > 0 ? lan[0] : "127.0.0.1"; }
            return "ws://" + host + ":" + Port + "/ws";
        }

        /// <summary>The server address to put in a Steam invite: a loopback address of this hosted server becomes the
        /// friends' address (a friend's game would otherwise look for the server on their own PC). Anything else as is.</summary>
        public static string AdvertisedUrl(string serverUrl)
        {
            if (!Running || !Uri.TryCreate(serverUrl ?? "", UriKind.Absolute, out var u) || !u.IsLoopback || u.Port != Port) return serverUrl;
            return FriendUrl();
        }
    }
}
