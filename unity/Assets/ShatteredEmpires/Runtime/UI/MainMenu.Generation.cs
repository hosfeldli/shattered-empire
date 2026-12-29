using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Random-map generation options (UI pass 2026-12-12; maps contract 2 in docs/maps/PROGRESS.md, server sketchMaps.js
    /// parseGen): layout, biome, water and relief, under the world style and size in New Skirmish and the lobby.
    /// Only values that differ from the standard are sent (the server drops standard values too), so an untouched block
    /// sends nothing. A one-line help under each row says what the choice does.
    /// </summary>
    public sealed partial class MainMenuView
    {
        static readonly (string id, string label)[] LayoutOptions =
        {
            ("auto", "Any"), ("open", "Open"), ("lanes", "Lanes"), ("highlands", "Highlands"),
            ("rivers", "Rivers"), ("lakes", "Lakes"), ("islands", "Islands"), ("canyons", "Canyons"), ("blight", "Blight"),
        };
        static readonly (string id, string help)[] LayoutHelp =
        {
            ("auto", "The generator picks a layout that suits the style and the number of players (in Blight, the Blight layout)."),
            ("open", "Wide open ground with few obstacles: armour and long sight lines."),
            ("lanes", "Two or three main routes between the bases, with flanks between them."),
            ("highlands", "Raised plateaus and passes: hold the high ground."),
            ("rivers", "Rivers cut the map; bridges and fords are the crossings to fight over."),
            ("lakes", "Lakes split the middle into separate fronts."),
            ("islands", "Land masses joined by narrow isthmuses and bridges."),
            ("canyons", "Ridges and valleys that funnel armies into chokepoints."),
            // blightmaps (2026-12-29): the Blight world generator (server blightMaps.js); a Blight match on Any uses it too
            ("blight", "Blight: your bases share a walled heartland; the Tide comes down valleys to its gates, one more opening every few waves. Any picks it in Blight; other modes read it as Any."),
        };
        static readonly (string id, string label)[] BiomeOptions =
        {
            ("auto", "Random"), ("temperate", "Temperate"), ("autumn", "Autumn"), ("boreal", "Boreal tundra"), ("wetland", "Wetland"), ("highland", "Highland"),
        };
        static readonly (string id, string help)[] BiomeHelp =
        {
            ("auto", "Picked from the seed: temperate, autumn or boreal tundra."),
            ("temperate", "Green fields and mixed forest."),
            ("boreal", "Boreal tundra: dense spruce stands, snowfields on the heights and lying snow."),
            ("wetland", "Marsh and wet forest that slow vehicles."),
            ("highland", "Rugged uplands, more hills and rock."),
            ("autumn", "Temperate land, thickly wooded, with patches of autumn colour."),
        };
        static readonly (string id, string label)[] AmountOptions = { ("0", "None"), ("0.5", "Less"), ("1", "Standard"), ("1.5", "More"), ("2", "Most") };

        /// <summary>
        /// Builds the generation rows into <paramref name="parent"/>. <paramref name="get"/> returns the current options (or
        /// null); <paramref name="set"/> receives the new options (null when everything is standard). Returns a refresh action
        /// that re-reads <paramref name="get"/> and moves the highlights (for a lobby update).
        /// </summary>
        Action GenerationOptions(VisualElement parent, Func<JObject> get, Action<JObject> set, bool editable = true)
        {
            var box = Box("se-menu-gen", parent);
            Line("Generation", "se-menu-label se-menu-gen-title", box);
            string Str(string key, string def) => get()?[key]?.Type == JTokenType.String ? (string)get()[key] : def;
            string Num(string key) => get()?[key] != null ? ((float)get()[key]).ToString("0.##", CultureInfo.InvariantCulture) : "1";

            void Change(string key, JToken value, bool standard)
            {
                var o = get() != null ? (JObject)get().DeepClone() : new JObject();
                if (standard) o.Remove(key); else o[key] = value;
                set(o.Count > 0 ? o : null);
            }

            Label Help(string text) => Line(text, "se-menu-help-line", box);
            string HelpOf((string id, string help)[] table, string id) { foreach (var (k, h) in table) if (k == id) return h; return ""; }

            Line("Layout", "se-menu-label", box);
            Label layoutHelp = null;
            var layout = UiKit.Segmented(Options(LayoutOptions), Str("layout", "auto"), v => { Change("layout", v, v == "auto"); layoutHelp.text = HelpOf(LayoutHelp, v); }, box, 74);
            layout.AddToClassList("se-menu-wrap-seg");
            layoutHelp = Help(HelpOf(LayoutHelp, Str("layout", "auto")));

            Line("Biome", "se-menu-label", box);
            Label biomeHelp = null;
            var biome = UiKit.Segmented(Options(BiomeOptions), Str("biome", "auto"), v => { Change("biome", v, v == "auto"); biomeHelp.text = HelpOf(BiomeHelp, v); }, box, 74);
            biome.AddToClassList("se-menu-wrap-seg");
            biomeHelp = Help(HelpOf(BiomeHelp, Str("biome", "auto")));

            Segmented Amount(string key, string label, string help)
            {
                Line(label, "se-menu-label", box);
                var seg = UiKit.Segmented(Options(AmountOptions), Num(key),
                    v => Change(key, float.Parse(v, CultureInfo.InvariantCulture), v == "1"), box, 74);
                Help(help);
                return seg;
            }
            var water = Amount("water", "Rivers and lakes", "How much water: none gives a dry map; more means more crossings to hold.");
            var relief = Amount("relief", "Relief", "Roughness of the lowland: knolls and swells that block sight and give cover.");

            box.SetEnabled(editable);
            return () =>
            {
                layout.Value = Str("layout", "auto"); layoutHelp.text = HelpOf(LayoutHelp, layout.Value);
                biome.Value = Str("biome", "auto"); biomeHelp.text = HelpOf(BiomeHelp, biome.Value);
                water.Value = Num("water"); relief.Value = Num("relief");
            };
        }

        /// <summary>"Lanes · Boreal tundra · more water" for a lobby summary line; empty when everything is standard.</summary>
        static string GenerationSummary(JObject gen)
        {
            if (gen == null || gen.Count == 0) return "";
            var parts = new System.Collections.Generic.List<string>(5);
            foreach (var (id, label) in LayoutOptions) if (id != "auto" && (string)gen["layout"] == id) parts.Add(label);
            foreach (var (id, label) in BiomeOptions) if (id != "auto" && (string)gen["biome"] == id) parts.Add(label);
            void Amt(string key, string noun)
            {
                if (gen[key] == null) return;
                float v = (float)gen[key];
                parts.Add(v <= 0 ? "no " + noun : v < 1 ? "less " + noun : "more " + noun);
            }
            Amt("water", "water"); Amt("relief", "relief");
            return string.Join(" · ", parts);
        }
    }
}
