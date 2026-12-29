using System.Collections.Generic;
using UnityEngine;

namespace SE.Runtime.Audio
{
    /// <summary>
    /// Selected recordings. Committed clips live in Audio/Recorded (provenance beside them); the owner's
    /// Asset Store sound libraries are converted into Workshop/Audio by tools/ingest-workshop-assets.cjs
    /// and, when present, enlarge every pool (more takes per weapon, distant variants, echo tails,
    /// material impacts, a full score). Every key still resolves with only the committed clips.
    /// </summary>
    static class RecordedAudio
    {
        public static readonly Dictionary<string, AudioClip[]> Shots = new Dictionary<string, AudioClip[]>();
        public static readonly Dictionary<string, AudioClip> Loops = new Dictionary<string, AudioClip>();
        /// <summary>Music playlists by mood: "calm", "combat", "menu", "dread".</summary>
        public static readonly Dictionary<string, AudioClip[]> Playlists = new Dictionary<string, AudioClip[]>();

        /// <summary>
        /// Seconds of lead-in before each take's transient (measured with ffmpeg: first 10 ms window within
        /// 12 dB of the take's peak). AudioDirector starts these takes early, or skips into them, so the
        /// blast is heard on the event rather than up to a second after it.
        /// </summary>
        static readonly Dictionary<string, float> Onsets = new Dictionary<string, float>
        {
            ["debris_01"] = .20f, ["thunder_01"] = 1.22f, ["thunder_10"] = .81f, ["thunder_11"] = .77f, ["thunder_12"] = 1.21f, ["thunder_13"] = .10f,
            ["ak_01"] = .08f, ["ak_05"] = .10f, ["explosion_01"] = .88f, ["explosion_02"] = .45f, ["explosion_03"] = .57f, ["explosion_04"] = .57f,
            ["explosion_05"] = .63f, ["explosion_06"] = .37f, ["explosion_07"] = .89f, ["explosion_08"] = .57f, ["explosion_09"] = .32f, ["explosion_10"] = .63f,
            ["flame_01"] = .66f, ["flame_03"] = .10f, ["quake_01"] = .70f, ["quake_02"] = .99f, ["rumble_01"] = .55f, ["rumble_02"] = .17f, ["rumble_03"] = .25f,
            ["shout_01"] = .07f, ["throw_01"] = .12f,
        };
        public static float Onset(AudioClip clip) => clip != null && Onsets.TryGetValue(clip.name, out var o) ? o : 0f;

        static AudioClip Clip(string name)
        {
            var c = Resources.Load<AudioClip>("Workshop/Audio/" + name);
            if (c == null && name.StartsWith("sc_", System.StringComparison.Ordinal)) c = Resources.Load<AudioClip>("Audio/Score/" + name);   // fb/music: the generated score
            return c != null ? c : Resources.Load<AudioClip>("Audio/Recorded/" + name);
        }

        public static void Load()
        {
            if (Shots.Count > 0) return;
            void Shot(string key, params string[] names)
            {
                var clips = new List<AudioClip>();
                foreach (string n in names) { var c = Clip(n); if (c != null) clips.Add(c); }
                if (clips.Count > 0) Shots[key] = clips.ToArray();
            }
            Shot("rifle", "rifle_01", "rifle_02", "rifle_03", "ak_01", "ak_02", "ak_03", "ak_04", "ak_05", "rifle_3p_01", "rifle_3p_02");
            Shot("rifle_far", "rifle_far_01", "rifle_far_02");
            Shot("pistol", "pistol_01", "pistol_02", "pistol_03", "pistol_04", "pistol_05", "pistol_06");
            Shot("mg", "mg_burst_01", "mg_burst_02", "autocannon_burst");
            Shot("mg_far", "rifle_far_01", "rifle_far_02", "shotgun_far_01");
            Shot("autocannon", "cannon_01", "autocannon_burst", "heavy_rifle_01", "heavy_rifle_02");
            Shot("autocannon_far", "heavy_far_01", "heavy_far_02");
            Shot("cannon", "cannon_02", "cannon_03", "cannon_01", "artillery_01", "artillery_02", "artillery_03");   // fb/music: + recorded guns
            Shot("cannon_far", "heavy_far_01", "heavy_far_02", "distant_blast");
            Shot("launch", "rocket_01", "rocket_02", "rocket_03", "rocket_04");   // fb/music: rocket and missile launches (freesound)
            if (!Shots.ContainsKey("launch")) Shot("launch", "blast_02");
            Shot("flare", "flare_01", "flare_02");
            Shot("far_boom", "far_boom_01", "far_boom_02", "far_boom_03", "far_boom_04", "far_boom_05");   // big events heard from afar, muffled
            Shot("jet_pass", "jet_pass_01", "jet_pass_02");
            Shot("explosion", "blast_04", "blast_02", "mechanical_blast", "explosion_01", "explosion_02", "explosion_03", "explosion_04",
                "explosion_05", "explosion_06", "explosion_07", "explosion_08", "explosion_09", "explosion_10");
            Shot("explosion_big", "blast_01", "blast_03", "explosion_04", "explosion_08");
            Shot("rumble", "rumble_01", "rumble_02", "rumble_03", "quake_01");
            if (!Shots.ContainsKey("rumble")) Shot("rumble", "distant_blast", "thunder_01");   // nuke pass 2026-12-13: a committed fallback (rumble takes are Workshop media)
            Shot("strategic", "blast_01");
            Shot("quake", "quake_01", "quake_02", "rumble_01");
            Shot("flak", "flak_01");
            // the Warthog's rotary cannon: a recording if one is added, otherwise synthesized (AudioSynth.GunRun)
            Shot("gun_run", "gun_run_01", "gun_run_02");
            if (!Shots.ContainsKey("gun_run")) Shots["gun_run"] = new[] { AudioSynth.GunRun(0), AudioSynth.GunRun(1) };
            // R29 (2026-12-18): an incoming shell's whistle: a recording if one is added, otherwise synthesized
            Shot("whistle", "whistle_01", "whistle_02", "whistle_03", "whistle_04");
            if (!Shots.ContainsKey("whistle")) Shots["whistle"] = new[] { AudioSynth.ShellWhistle(0), AudioSynth.ShellWhistle(1) };
            // 2026-12-23 (repair drone team): its torch and its lift-off: recordings if added, otherwise synthesized (AudioSynth.Drone.cs)
            Shot("weld", "weld_01", "weld_02", "cn_weld_01", "cn_weld_03");
            // fb/music: building-site recordings replace the synthesized hammer and welder (AudioSynth.Construction.cs fills the rest)
            Shot("cn_hammer", "cn_hammer_01", "cn_hammer_02", "cn_hammer_03", "cn_hammer_04", "cn_hammer_05");
            Shot("cn_weld", "cn_weld_01", "cn_weld_02", "cn_weld_03");
            // the Mire's creatures: recordings that HordeAudio.Register mixes with its synthesized calls
            Shot("blight_screech", "mire_screech_01", "mire_screech_02", "mire_screech_03");
            Shot("blight_growl", "mire_growl_01", "mire_growl_02", "mire_growl_03", "mire_growl_04");
            Shot("blight_spit", "mire_hiss_01", "mire_hiss_02");
            // stingers from the generated score
            foreach (var sting in new[] { "victory", "defeat", "wave", "breach", "captured" })
                Shot("sting_" + sting, sting == "victory" || sting == "defeat" ? "sc_" + sting : "sc_sting_" + sting);
            if (!Shots.ContainsKey("weld")) Shots["weld"] = new[] { AudioSynth.Weld(0), AudioSynth.Weld(1), AudioSynth.Weld(2) };
            Shot("drone_launch", "drone_launch_01");
            if (!Shots.ContainsKey("drone_launch")) Shots["drone_launch"] = new[] { AudioSynth.DroneLaunch(0), AudioSynth.DroneLaunch(1) };
            // fb/polishmove (jank 29): the men's cheer when their side takes a site: a recording if one is added, otherwise synthesized (AudioSynth.Cheer.cs)
            Shot("cheer", "cheer_01", "cheer_02");
            // fb/music: a recorded cheer (3 Men Cheering, CC0) alongside the synthesized squad cheers
            Shots["cheer"] = Shots.TryGetValue("cheer", out var cheers) ? new[] { cheers[0], cheers[cheers.Length - 1], AudioSynth.Cheer(0), AudioSynth.Cheer(1) } : new[] { AudioSynth.Cheer(0), AudioSynth.Cheer(1) };
            Shot("pickup", "pickup_01"); Shot("energy", "energy_01");
            Shot("siren", "siren_01"); Shot("distant_blast", "distant_blast");
            Shot("collapse", "debris_01", "debris_02", "rumble_02");
            Shot("metal", "metal_01", "impact_metal"); Shot("wood", "wood_01", "impact_wood"); Shot("glass", "glass_01", "impact_glass");
            Shot("thunder", "thunder_01", "thunder_10", "thunder_11", "thunder_12", "thunder_13");
            Shot("capture", "confirm_01");
            Shot("ricochet", "ricochet_01", "ricochet_02");
            Shot("shell", "shell_01", "shell_02", "shell_03");
            Shot("tail_valley", "tail_valley"); Shot("tail_street", "tail_street");
            Shot("impact_dirt", "impact_dirt", "impact_grass", "impact_sand"); Shot("impact_stone", "impact_stones", "impact_concrete");
            Shot("casualty", "casualty_01"); Shot("shout", "shout_01");
            Shot("flame", "flame_01", "flame_02", "flame_03");
            Shot("ui_click", "ui_click"); Shot("ui_confirm", "ui_confirm", "confirm_01"); Shot("ui_denied", "ui_denied");
            Shot("ui_notify", "ui_notify"); Shot("ui_hover", "ui_hover");
            // the Blight's swarm (blightaudio 2026-12-20; tools/blight-swarm-audio.mjs, CC0 sources in Audio/SOURCES.md)
            // body cam (trailer lane 2026-12-24, tools/bodycam-audio.mjs, synthesized): the wearer heard through his own microphone
            Shot("bc_step_soil", "bc_step_soil_0", "bc_step_soil_1", "bc_step_soil_2", "bc_step_soil_3");
            Shot("bc_step_snow", "bc_step_snow_0", "bc_step_snow_1", "bc_step_snow_2", "bc_step_snow_3");
            Shot("bc_step_hard", "bc_step_hard_0", "bc_step_hard_1", "bc_step_hard_2", "bc_step_hard_3");
            Shot("bc_radio", "bc_radio_0", "bc_radio_1", "bc_radio_2", "bc_radio_3");
            Shot("bc_static", "bc_static_0", "bc_static_1");
            Shot("bc_rifle_mech", "bc_rifle_mech_0", "bc_rifle_mech_1", "bc_rifle_mech_2");
            Shot("bc_cloth", "bc_cloth_0", "bc_cloth_1");
            Shot("bc_rifle_close", "rifle_01", "rifle_02");
            Shot("bc_rifle_close_heavy", "rifle_03", "rifle_01");
            Shot("blight_chitter", "blight_chitter_0", "blight_chitter_1", "blight_chitter_2", "blight_chitter_3");
            Shot("blight_crunch", "blight_crunch_0", "blight_crunch_1", "blight_crunch_2", "blight_crunch_3");
            Shot("blight_worm_leap", "blight_worm_leap_0", "blight_worm_leap_1");
            Shot("blight_worm_dive", "blight_worm_dive_0", "blight_worm_dive_1");
            Shot("blight_worm_erupt", "blight_worm_erupt_0", "blight_worm_erupt_1");
            foreach (var pair in new[] {
                ("tank", "engine_tank"), ("truck", "engine_truck"), ("jet", "engine_jet"), ("rotor", "engine_rotor"), ("rotor", "engine_rotor_02"),
                ("drone", "engine_rotor"), ("wind", "amb_wind"), ("rain", "amb_rain"), ("river", "amb_river"),
                ("nature", "amb_forest"), ("industry", "amb_industry"), ("music_calm", "music_calm"), ("music_combat", "music_combat"), ("music_intro", "music_intro"), ("music_menu", "music_menu"),
                ("city", "amb_city"), ("construction", "amb_construction"), ("river_close", "amb_river_close"), ("tracks", "tracks_detail"), ("tracks", "tracks_01"), ("battle", "amb_battle"), ("birds", "amb_birds"), ("music_menu_main", "sc_menu_theme"), ("fire", "amb_fire"),
                ("dread", "amb_dread"), ("wind_high", "amb_wind_high"), ("storm", "amb_wind_storm"), ("rain_heavy", "amb_rain_heavy"),
                ("fire_large", "amb_fire_large"), ("coast", "amb_coast"), ("stream", "amb_stream"),
                ("bc_breath_calm", "bc_breath_calm"), ("bc_breath_hard", "bc_breath_hard"), ("blight_swarm_far", "blight_swarm_far"), ("blight_swarm_near", "blight_swarm_near") })
            {
                var clip = Clip(pair.Item2);
                if (clip != null) Loops[pair.Item1] = clip;
            }
            void List(string mood, params string[] names)
            {
                var clips = new List<AudioClip>();
                foreach (string n in names) { var c = Clip(n); if (c != null) clips.Add(c); }
                if (clips.Count > 0) Playlists[mood] = clips.ToArray();
            }
            List("calm", "music_calm", "music_highlands", "music_wasteland_bass", "music_tension");
            List("combat", "music_combat", "music_battlefield", "music_battle_begins", "music_blood_steel", "music_incursion", "music_last_stand");
            List("menu", "music_at_the_gates", "music_menu", "music_wasteland_menu", "music_intro");   // fb/titlescreen: the trailer score joins the title rotation
            List("dread", "music_dread", "music_tension_high", "music_ominous");
            // fb/music: the generated adaptive score (Audio/Score, ACE-Step 1.5): each layer's keepers (sc_<key>, sc_<key>_b)
            foreach (var layer in new[] { "calm_plains", "calm_forest", "calm_highland", "calm_frost", "calm_ash", "calm_home", "tension",
                "battle_low", "battle_med", "battle_high", "mire_calm", "mire_tension", "mire_battle", "recap", "menu_theme" })
                List("sc_" + layer, "sc_" + layer, "sc_" + layer + "_b");
            if (Playlists.TryGetValue("sc_menu_theme", out var themes))
            {
                var menu = new List<AudioClip>(themes);
                if (Playlists.TryGetValue("menu", out var old)) menu.AddRange(old);
                Playlists["menu"] = menu.ToArray();
            }
        }
    }
}
