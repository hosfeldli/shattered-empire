using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Core.Units;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The match recap's real footage (fb/cinecam, 2026-12-28; the user: "The end of match summary should have the actual
    /// combat and troop movements"). The server recorded the units and combat events round each big moment of the match
    /// (server/sim/matchReplay.js) and gave each recap beat with footage a window (rw) and a start time (rt). When the recap
    /// starts this asks for those windows ('replay' command, after the match, players and spectators alike); a beat whose
    /// window has arrived plays it: a replay unit store (the live store's types) is drawn in place of the live units
    /// (ClientSession.SetReplayUnits), fed the recorded frames in time as full unit sets through the ordinary
    /// UnitStore.Apply, and the recorded combat events go into the frame's event list, so the ordinary renderers and effects
    /// draw the real units moving, firing and dying. A beat without footage (or whose window has not arrived) is filmed
    /// over the final map. The live units come back when the footage ends.
    /// Cost: only while the recap plays (a few hundred unit records five times a second).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        sealed class RecapReel
        {
            public float X, Z;
            public int F;
            public float[] T;
            public string[] Units;
            public JArray[] Events;
            public readonly Dictionary<int, string> Types = new Dictionary<int, string>();
        }

        readonly Dictionary<int, RecapReel> recapReels = new Dictionary<int, RecapReel>();
        readonly List<(int w, int attempt, float at)> recapAsks = new List<(int, int, float)>();
        int recapAskSerial;
        RecapReel reelOn;
        UnitStore reelStore;
        int reelFrame;
        float reelClock;

        /// <summary>Asks for every footage window the recap's beats name (StartRecap).</summary>
        void RecapFetch(JObject recap)
        {
            recapReels.Clear(); recapAsks.Clear();
            recapAskSerial++;
            var want = new HashSet<int>();
            if (recap?["chapters"] is JArray chapters)
                foreach (var ch in chapters)
                    if (ch?["beats"] is JArray beats)
                        foreach (var b in beats) { int w = ProtocolDecoder.Int(b?["rw"], -1); if (w >= 0) want.Add(w); }
            foreach (int w in want) RecapAsk(w, 0);
        }

        void RecapAsk(int w, int attempt)
        {
            if (net == null) return;
            int serial = recapAskSerial;
            var cmd = new JObject { ["c"] = "replay", ["w"] = w };
            Action<ServerMessage> reply = r =>
            {
                if (serial != recapAskSerial) return;
                if (r.Error != null)
                {
                    // the manager may not have the footage yet in the second after the match ends: ask again
                    if ((r.ErrorCode == "replay_pending" || r.ErrorCode == "replay_not_over" || r.ErrorCode == null) && attempt < 4) recapAsks.Add((w, attempt + 1, Time.realtimeSinceStartup + 1.5f));
                    else Debug.Log($"RECAP footage {w}: {r.Error}");
                    return;
                }
                if (r.Raw?["replay"] is JObject j) { var reel = ParseReel(j); if (reel != null) recapReels[w] = reel; }
            };
            if (session.Spectator) net.ObserverCommand(cmd, reply); else net.Command(cmd, reply);
        }

        /// <summary>Per frame while the recap plays: retries due.</summary>
        void RecapAsksStep()
        {
            for (int i = recapAsks.Count - 1; i >= 0; i--)
            {
                if (Time.realtimeSinceStartup < recapAsks[i].at) continue;
                var (w, attempt, _) = recapAsks[i];
                recapAsks.RemoveAt(i);
                RecapAsk(w, attempt);
            }
        }

        static RecapReel ParseReel(JObject j)
        {
            if (!(j["frames"] is JArray frames) || frames.Count == 0) return null;
            var reel = new RecapReel { X = ProtocolDecoder.Float(j["x"]), Z = ProtocolDecoder.Float(j["z"]), F = ProtocolDecoder.Int(j["F"], 14) };
            if (j["types"] is JObject types) foreach (var p in types) if (int.TryParse(p.Key, out int gid)) reel.Types[gid] = ProtocolDecoder.Str(p.Value, "");
            int n = frames.Count;
            reel.T = new float[n]; reel.Units = new string[n]; reel.Events = new JArray[n];
            for (int i = 0; i < n; i++)
            {
                var f = frames[i] as JArray;
                reel.T[i] = ProtocolDecoder.Float(f?[0]);
                reel.Units[i] = ProtocolDecoder.Str(f?[1], "");
                reel.Events[i] = f?[2] as JArray;
            }
            return reel;
        }

        /// <summary>A beat's footage, when its window has arrived: true when the beat plays it (x, z: where it was filmed).</summary>
        bool ReelBegin(JObject beat, out float x, out float z)
        {
            x = z = 0f;
            int w = ProtocolDecoder.Int(beat?["rw"], -1);
            if (w < 0 || !recapReels.TryGetValue(w, out var reel)) { ReelEnd(); return false; }
            float rt = ProtocolDecoder.Float(beat["rt"], reel.T[0]);
            if (reelStore == null) reelStore = new UnitStore(session.LiveUnits.Types);
            reelStore.Reset(session.World.Grid);
            session.SetReplayUnits(reelStore);
            reelOn = reel;
            // two frames before the start, so the store has a bracket to draw from at once
            reelFrame = 0;
            while (reelFrame < reel.T.Length - 1 && reel.T[reelFrame + 1] < rt - .45f) reelFrame++;
            reelClock = Mathf.Max(rt, reel.T[reelFrame]);
            while (reelFrame < reel.T.Length && reel.T[reelFrame] <= reelClock) ReelApply(reelFrame++, false);
            x = reel.X; z = reel.Z;
            Debug.Log($"RECAP footage {w}: from {rt:0.0} s ({reel.T.Length} frames, {reel.T[0]:0.0}-{reel.T[reel.T.Length - 1]:0.0} s)");
            return true;
        }

        /// <summary>Per frame while a beat's footage plays: the recorded frames due, with their combat events.</summary>
        void ReelStep(float dt)
        {
            if (reelOn == null) return;
            reelClock += dt;
            while (reelFrame < reelOn.T.Length && reelOn.T[reelFrame] <= reelClock) ReelApply(reelFrame++, true);
        }

        void ReelApply(int i, bool events)
        {
            var reel = reelOn;
            string b64 = reel.Units[i];
            byte[] bytes;
            try { bytes = string.IsNullOrEmpty(b64) ? Array.Empty<byte>() : Convert.FromBase64String(b64); }
            catch (FormatException) { return; }
            int F = Mathf.Max(14, reel.F), n = bytes.Length / (4 * F);
            var a = new int[n * F];
            Buffer.BlockCopy(bytes, 0, a, 0, n * F * 4);
            var units = new UnitWire[n];
            for (int k = 0; k < n; k++)
            {
                int o = k * F;
                int vel = a[o + 9], kitmen = a[o + 11];
                reel.Types.TryGetValue(a[o + 2], out var type);
                units[k] = new UnitWire
                {
                    Id = a[o], Owner = a[o + 1], Type = type ?? "", Tile = a[o + 3], Next = -1, Prog = 0f, Hp = a[o + 4], Supply = 100, Flags = a[o + 5],
                    Target = a[o + 13], Morale = 100, Veteran = 0, Formation = 0, Stance = -1,
                    AirState = a[o + 12], AirMission = -1, AirMissionTile = -1, AirRadius = 0, Fuel = -1,
                    Motion = new WorldMotion
                    {
                        Present = true, X = a[o + 6] / 1000f, Z = a[o + 7] / 1000f, Yaw = a[o + 8] / 1000f,
                        Vx = (short)(vel & 0xffff) / 100f, Vz = (vel >> 16) / 100f, Altitude = a[o + 10] / 1000f,
                        Equipment = kitmen & 0xffff, Men = kitmen >> 16,
                    },
                };
            }
            reelStore.Apply(new SnapshotMessage { Time = reel.T[i], Delta = false, Units = units });
            if (!events || reel.Events[i] == null) return;
            foreach (var e in reel.Events[i]) if (e is JObject eo) session.Events.Add(ProtocolDecoder.Event(eo));
        }

        /// <summary>Back to the live units (between beats, on the cards and at the end of the recap).</summary>
        void ReelEnd()
        {
            if (reelOn == null && !session.Replaying) return;
            reelOn = null;
            session.SetReplayUnits(null);
        }
    }
}
