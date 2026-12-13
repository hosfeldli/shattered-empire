using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Session;
using UnityEngine;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Team pings (UI pass 2026-12-12; server relay in worker.js, docs/performance/PROTOCOL.md §5): Alt+click on the minimap
    /// sends <c>{c:'ping', x, z}</c>; the server relays <c>{t:'ping', from, x, z, time}</c> to every connected member of the
    /// sender's team (the sender included) and a spectator following that team. Each arriving ping flashes a ring on the
    /// minimap in the pinging player's relation colour, plays the quiet notify cue (Settings › Alert sounds) and goes into
    /// the event log, where a click jumps there. Nothing is stored; the server limits pings to 4 per 2 s per player.
    /// </summary>
    public sealed partial class Hud
    {
        float pingSoundAt;

        /// <summary>From Build, once the minimap exists.</summary>
        void BuildTeamPings()
        {
            Map.PingAt = (x, z) =>
            {
                if (session.Spectator) { commander.Say("Spectators can't ping", false, now); return; }
                session.Net?.Command(new JObject { ["c"] = "ping", ["x"] = Mathf.Round(x * 100f) / 100f, ["z"] = Mathf.Round(z * 100f) / 100f },
                    r => { if (r?.Error != null) commander.Say(Commander.ReadableError(r), false, Time.unscaledTime); });
            };
            session.Other += OnTeamPing;
        }

        void OnTeamPing(ServerMessage m)
        {
            if (m == null || m.T != "ping" || m.Raw == null || m.Raw["from"] == null || Map == null) return;
            float x = ProtocolDecoder.Float(m.Raw["x"]), z = ProtocolDecoder.Float(m.Raw["z"]);
            int from = ProtocolDecoder.Int(m.Raw["from"], -1);
            Map.TeamPing(x, z, (Color32)(from == session.CivId ? UiKit.Token("accent") : UiKit.RelationColor(session, from)));
            if (from != session.CivId && App.GameSettings.AlertSounds && now >= pingSoundAt)
            {
                pingSoundAt = now + 1f;
                game?.Audio?.Ui("notify", .6f);
            }
            int tile = session.World.Ready ? session.World.Grid.TileAt(x, z) : -1;
            LogEvent(from == session.CivId ? "You pinged the map" : FactionName(from) + " pinged the map", "info", tile);
        }
    }
}
