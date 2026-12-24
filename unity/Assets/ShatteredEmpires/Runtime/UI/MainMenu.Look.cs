using System;
using Newtonsoft.Json.Linq;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// mapbiome (2026-12-23; docs/feedback/2026-12-18/progress/mapbiome.md): the map's look, for any map (catalog,
    /// authored, Blight, sketch and generated), in New Skirmish, Watch AI and the lobby (the host's choice; the room
    /// carries it to everyone). The server's <c>look</c> (sketchMaps.js parseLook / applyLook) changes only defs.MAP_STYLE:
    /// ground palette, tree species and colours, snow, grading and the day-night presets. The terrain, water, sites,
    /// lanes, movement and economy are the map's own. "Map default" sends nothing.
    /// </summary>
    public sealed partial class MainMenuView
    {
        static readonly (string id, string label)[] LookBiomeOptions =
        {
            ("default", "Map default"), ("temperate", "Temperate"), ("autumn", "Autumn"), ("boreal", "Boreal tundra"), ("wetland", "Wetland"), ("highland", "Highland"),
        };
        static readonly (string id, string label)[] LookSeasonOptions =
        {
            ("default", "Map default"), ("summer", "Summer"), ("autumn", "Autumn"), ("winter", "Winter"), ("spring", "Spring"),
        };
        static readonly (string id, string help)[] LookSeasonHelp =
        {
            ("default", "The biome's own season: winter for boreal tundra, summer elsewhere."),
            ("summer", "Full green leaves."),
            ("autumn", "Most woods turn red and gold."),
            ("winter", "Frosted conifers, bare birches and lying snow."),
            ("spring", "Fresh light green and blossom."),
        };

        /// <summary>
        /// Builds the Map look rows into <paramref name="parent"/>; <paramref name="set"/> gets null when both are the map's
        /// default. Returns a refresh action that re-reads <paramref name="get"/> (a lobby update).
        /// </summary>
        Action LookOptions(VisualElement parent, Func<JObject> get, Action<JObject> set)
        {
            var box = Box("se-menu-gen", parent);
            Line("Map look", "se-menu-label se-menu-gen-title", box);
            Line("Changes how the map looks, never its ground, water or bases.", "se-menu-help-line", box);
            string Str(string key) => get()?[key]?.Type == JTokenType.String ? (string)get()[key] : "default";
            void Change(string key, string v)
            {
                var o = get() != null ? (JObject)get().DeepClone() : new JObject();
                if (v == "default") o.Remove(key); else o[key] = v;
                set(o.Count > 0 ? o : null);
            }
            string HelpOf((string id, string help)[] table, string id) { foreach (var (k, h) in table) if (k == id) return h; return ""; }

            Line("Biome", "se-menu-label", box);
            Label biomeHelp = null;
            var biome = UiKit.Segmented(Options(LookBiomeOptions), Str("biome"), v => { Change("biome", v); biomeHelp.text = v == "default" ? "The map's own biome." : HelpOf(BiomeHelp, v); }, box, 74);
            biome.AddToClassList("se-menu-wrap-seg");
            biomeHelp = Line(Str("biome") == "default" ? "The map's own biome." : HelpOf(BiomeHelp, Str("biome")), "se-menu-help-line", box);

            Line("Season", "se-menu-label", box);
            Label seasonHelp = null;
            var season = UiKit.Segmented(Options(LookSeasonOptions), Str("season"), v => { Change("season", v); seasonHelp.text = HelpOf(LookSeasonHelp, v); }, box, 74);
            season.AddToClassList("se-menu-wrap-seg");
            seasonHelp = Line(HelpOf(LookSeasonHelp, Str("season")), "se-menu-help-line", box);

            return () =>
            {
                biome.Value = Str("biome"); biomeHelp.text = biome.Value == "default" ? "The map's own biome." : HelpOf(BiomeHelp, biome.Value);
                season.Value = Str("season"); seasonHelp.text = HelpOf(LookSeasonHelp, season.Value);
            };
        }

        /// <summary>"Look: Autumn · Winter" for a lobby summary line; empty when the map keeps its own look.</summary>
        static string LookSummary(JObject look)
        {
            if (look == null || look.Count == 0) return "";
            string b = null, s = null;
            foreach (var (id, label) in LookBiomeOptions) if (id != "default" && (string)look["biome"] == id) b = label;
            foreach (var (id, label) in LookSeasonOptions) if (id != "default" && (string)look["season"] == id) s = label;
            return "Look: " + (b != null && s != null ? b + " · " + s : b ?? s ?? "");
        }
    }
}
