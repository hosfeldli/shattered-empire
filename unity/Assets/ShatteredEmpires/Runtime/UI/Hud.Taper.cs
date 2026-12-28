using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Diminishing returns on resource buildings (baseui 2026-12-28b; server sim/economyTaper.js; the user: "Have
    /// additional resource buildings' effectiveness and production taper down as you build more"). Per player and kind,
    /// the i-th processor (or generator) yields decay^i of a full one, never under the floor; all of a kind run at the
    /// average share. The constants come with the definitions (BUILDINGS.depot.taper). Read by the facility wedges'
    /// detail (Hud.Base.FacilityItems), the base wheel's income line, the base card and the resource tooltip.
    /// </summary>
    public sealed partial class Hud
    {
        static float TaperAt(JToken def, int i)
        {
            var t = def?["taper"];
            if (t == null || i <= 0) return 1f;
            return Mathf.Max(ProtocolDecoder.Float(t["floor"], .4f), Mathf.Pow(ProtocolDecoder.Float(t["decay"], .85f), i));
        }

        static float TaperAverage(JToken def, int n)
        {
            if (n <= 1) return 1f;
            float s = 0f;
            for (int i = 0; i < n; i++) s += TaperAt(def, i);
            return s / n;
        }

        /// <summary>A building's own output factor: +40 % per level for processors and generators (server productionStep).</summary>
        static float LevelOutput(JToken def, int level) =>
            ProtocolDecoder.Str(def?["levels"]?["effect"]) == "output" ? 1f + .4f * (Mathf.Max(1, level) - 1) : 1f;

        /// <summary>This player's operational buildings of a kind: how many, and their summed level output.</summary>
        (int count, float output) OwnOperational(string type)
        {
            var def = Defs?["BUILDINGS"]?[type];
            int n = 0; float output = 0f;
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (b.Owner != session.CivId || !b.Done || b.Type != type) continue;
                n++; output += LevelOutput(def, b.Level);
            }
            return (n, output);
        }

        /// <summary>The share every one of this player's buildings of a kind runs at now (1 for untapered kinds).</summary>
        float TaperShare(string type)
        {
            var def = Defs?["BUILDINGS"]?[type];
            if (def?["taper"] == null) return 1f;
            return TaperAverage(def, OwnOperational(type).count);
        }

        /// <summary>
        /// "Your 3rd: +123 Materials/min (72 % yield)" for a tapered kind, or null.
        /// The next one's yield is what it adds to the total (the others drop to the new average).
        /// </summary>
        string TaperLine(string type)
        {
            var def = Defs?["BUILDINGS"]?[type];
            if (def?["taper"] == null) return null;
            bool energy = def["energy"] != null && def["materials"] == null;
            float rate = ProtocolDecoder.Float(def[energy ? "energy" : "materials"]);
            var (n, output) = OwnOperational(type);
            float now = rate * output * TaperAverage(def, n), after = rate * (output + 1f) * TaperAverage(def, n + 1);
            string good = energy ? "Energy" : "Materials";
            return $"Your {Ordinal(n + 1)}: +{Mathf.Max(0f, after - now) * 60f:0} {good}/min ({TaperAt(def, n) * 100f:0} % yield)";
        }

        static string Ordinal(int n)
        {
            int t = n % 100;
            string s = t >= 11 && t <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
            return n + s;
        }
    }
}
