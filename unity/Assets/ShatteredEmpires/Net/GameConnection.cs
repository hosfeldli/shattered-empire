using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;

namespace SE.Net
{
    /// <summary>
    /// A session with the authoritative server: versioned handshake (protocol 2 with capabilities
    /// 'geo' and 'udelta'), request ids and replies, ping, and automatic reconnect that rejoins the
    /// same seat with the session token. Every game decision happens on the server.
    /// Call <see cref="Update"/> once per frame on the main thread.
    /// </summary>
    public sealed class GameConnection : IDisposable
    {
        public const int Protocol = 2;
        /// <summary>econ-delta-v1 (Pass 4): sites, buildings and battlefield as versioned keyed deltas (ClientSession applies them).</summary>
        /// <summary>snap-compact-v1 (Scale Phase 2): motion-only unit deltas 'um', route trims 'wpt', camera interest (<see cref="SendView"/>).</summary>
        /// <summary>snap-bin-v1 (client phase 3, docs/performance/PROTOCOL.md §2): snapshots as one binary frame (JSON part + varint unit section).</summary>
        public static readonly string[] WantCaps = { "geo", "udelta", "action-rts", "ring-cities-v1", "econ-delta-v1", "snap-compact-v1", "snap-bin-v1" };
        /// <summary>The same without snap-bin-v1 (-perf-legacy snapbin, set by the runtime before connecting).</summary>
        static readonly string[] WantCapsNoBinary = { "geo", "udelta", "action-rts", "ring-cities-v1", "econ-delta-v1", "snap-compact-v1" };
        public const string CompactCap = "snap-compact-v1", BinaryCap = "snap-bin-v1";
        /// <summary>Leave snap-bin-v1 out of the hello (A/B runs: -perf-legacy snapbin).</summary>
        public static bool LegacyNoBinary;
        /// <summary>The server agreed to binary snapshot frames on this connection.</summary>
        public bool BinarySnapshots => Array.IndexOf(Capabilities, BinaryCap) >= 0;
        double resyncSentAt = -10.0;
        public const string ClientName = "unity-native/0.1";

        public enum Status { Idle, Connecting, Open, Ready, Closed, Retrying }

        readonly WebSocketLink link = new WebSocketLink();
        public readonly CommandTracker Commands = new CommandTracker();
        readonly List<string> queued = new List<string>();
        Func<double> clock;

        public string Url { get; private set; } = "ws://127.0.0.1:8137/ws";
        public Status State { get; private set; } = Status.Idle;
        public int ProtocolVersion { get; private set; } = 1;
        public string[] Capabilities { get; private set; } = Array.Empty<string>();
        public string ServerVersion { get; private set; } = "";
        public double RttMs { get; private set; }
        public int Connections { get; private set; }
        /// <summary>The server accepts client diagnostics (hello.telemetry; docs/TELEMETRY.md).</summary>
        public bool ServerTelemetry { get; private set; }
        /// <summary>Version details sent in the hello (set by the runtime: ClientTelemetry.Identify).</summary>
        public static string ClientBuild = "", ClientVersion = "", ClientPlatform = "";
        public string LastError => link.LastError;
        public WebSocketLink Link => link;

        /// <summary>The seat to rejoin after a drop: { match, token }.</summary>
        public string SessionMatch, SessionToken;

        public event Action<ServerMessage> Message;
        public event Action<Status> StatusChanged;
        public event Action Ready;

        bool closedByUser;
        int retry;
        double retryAt, pingAt;

        public GameConnection(Func<double> nowSeconds) { clock = nowSeconds; }

        public void Connect(string url)
        {
            Url = url;
            closedByUser = false;
            Open();
        }

        public void Close()
        {
            closedByUser = true;
            link.Dispose();
            SetState(Status.Closed);
        }

        void Open()
        {
            link.Connect(new Uri(Url));
            SetState(Status.Connecting);
        }

        void SetState(Status s)
        {
            if (s == State) return;
            State = s;
            StatusChanged?.Invoke(s);
        }

        public void Update(double budgetMs)
        {
            double now = clock();
            var ls = link.State;
            if (ls == WebSocketLink.LinkState.Open)
            {
                if (State == Status.Connecting)
                {
                    SetState(Status.Open);
                    retry = 0;
                    SendRaw(new JObject { ["t"] = "hello", ["proto"] = Protocol, ["caps"] = new JArray(LegacyNoBinary ? WantCapsNoBinary : WantCaps), ["client"] = ClientName,
                        ["build"] = ClientBuild, ["version"] = ClientVersion, ["platform"] = ClientPlatform }, true);
                }
                link.Drain(OnMessage, budgetMs);
                // snap-bin-v1 (PROTOCOL.md §2.7): the receive loop dropped a frame or skipped records for units it does not
                // hold; ask once (at most every 2 s) for the keyed fields whole (the unit section heals by its FULL refresh)
                if (link.TakeResyncRequest() && State == Status.Ready && now - resyncSentAt > 2.0)
                {
                    resyncSentAt = now;
                    Command(new JObject { ["c"] = "resync" });
                }
                if (State == Status.Ready && now - pingAt > 2.0)
                {
                    pingAt = now;
                    SendRaw(new JObject { ["t"] = "ping", ["at"] = now * 1000.0 }, true);
                }
                Commands.Expire(now);
            }
            else if (ls == WebSocketLink.LinkState.Closed || ls == WebSocketLink.LinkState.Idle)
            {
                // deliver anything already received before the socket closed
                link.Drain(OnMessage, budgetMs);
                if (State == Status.Retrying)
                {
                    if (now >= retryAt) Open();
                }
                else if (State != Status.Closed && State != Status.Idle)
                {
                    SetState(Status.Closed);
                    if (!closedByUser) ScheduleRetry(now);
                }
            }
        }

        void ScheduleRetry(double now)
        {
            double wait = Math.Min(8.0, 0.5 * Math.Pow(2.0, retry));
            retry++;
            retryAt = now + wait;
            SetState(Status.Retrying);
        }

        void OnMessage(ServerMessage m)
        {
            double now = clock();
            if (State == Status.Open)
            {
                if (m.T == "hello")
                {
                    if (ProtocolDecoder.Bool(m.Raw["ok"]))
                    {
                        ProtocolVersion = ProtocolDecoder.Int(m.Raw["proto"], 1);
                        Capabilities = (m.Raw["caps"] as JArray)?.ToObject<string[]>() ?? Array.Empty<string>();
                        ServerVersion = ProtocolDecoder.Str(m.Raw["version"], "");
                        ServerTelemetry = ProtocolDecoder.Bool(m.Raw["telemetry"]);
                        BecomeReady();
                    }
                    else
                    {
                        closedByUser = true;
                        link.Dispose();
                        SetState(Status.Closed);
                        Message?.Invoke(new ServerMessage { T = "error", Error = "Server refused the protocol: " + (m.Error ?? "?") });
                    }
                    return;
                }
                if (m.T == "error" && m.Rid < 0)
                {
                    // a server older than the handshake: protocol 1 without capabilities
                    ProtocolVersion = 1;
                    Capabilities = Array.Empty<string>();
                    BecomeReady();
                    return;
                }
            }
            if (m.T == "pong")
            {
                RttMs = now * 1000.0 - ProtocolDecoder.Float(m.Raw?["at"]);
                return;
            }
            if (m.T == "joined")
            {
                SessionMatch = ProtocolDecoder.Str(m.Raw["match"]);
                SessionToken = ProtocolDecoder.Str(m.Raw["token"]);
            }
            if (m.Rid >= 0 && Commands.Resolve(m, now) && m.T == "ack") return;
            Message?.Invoke(m);
        }

        void BecomeReady()
        {
            Connections++;
            SetState(Status.Ready);
            Ready?.Invoke();
            if (!string.IsNullOrEmpty(SessionMatch) && !string.IsNullOrEmpty(SessionToken))
                SendRaw(new JObject { ["t"] = "rejoin", ["match"] = SessionMatch, ["token"] = SessionToken }, true);
            foreach (var q in queued) link.Send(q, true);
            queued.Clear();
        }

        /// <summary>Send a lobby or control message (queued until the handshake completes).</summary>
        public void Send(JObject o)
        {
            var json = o.ToString(Formatting.None);
            if (State == Status.Ready) link.Send(json, true);
            else queued.Add(json);
        }

        /// <summary>Send an intent; the callback receives the server's reply, or an error after 6 s.</summary>
        public int Command(JObject command, Action<ServerMessage> callback = null)
        {
            int rid = Commands.Register(command, callback, clock());
            Send(new JObject { ["t"] = "cmd", ["rid"] = rid, ["cmd"] = command });
            return rid;
        }

        /// <summary>A spectator's command (follow a nation, fog of war, match speed): its own envelope on the server.</summary>
        public int ObserverCommand(JObject command, Action<ServerMessage> callback = null)
        {
            int rid = Commands.Register(command, callback, clock());
            Send(new JObject { ["t"] = "obsCmd", ["rid"] = rid, ["cmd"] = command });
            return rid;
        }

        /// <summary>Scale Phase 2: the player's camera rect on the ground (world units, server map coordinates) for snapshot
        /// interest (server/delta.js). Fire and forget: no request id, no reply, never queued; only when the server
        /// negotiated snap-compact-v1. Players only: a spectator's commands go through <see cref="ObserverCommand"/>.</summary>
        public void SendView(float x, float z, float halfWidth, float halfHeight)
        {
            if (State != Status.Ready || Array.IndexOf(Capabilities, CompactCap) < 0) return;
            var cmd = new JObject { ["c"] = "view", ["x"] = Math.Round(x, 1), ["z"] = Math.Round(z, 1), ["hw"] = Math.Round(halfWidth, 1), ["hh"] = Math.Round(halfHeight, 1) };
            link.Send(new JObject { ["t"] = "cmd", ["cmd"] = cmd }.ToString(Formatting.None), false);
        }

        void SendRaw(JObject o, bool high) => link.Send(o.ToString(Formatting.None), high);

        public void ForgetSession() { SessionMatch = null; SessionToken = null; queued.Clear(); Commands.Clear(); }

        public void Dispose() => link.Dispose();
    }
}
