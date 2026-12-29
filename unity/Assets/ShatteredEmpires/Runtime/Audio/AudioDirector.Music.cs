using System;
using System.Collections.Generic;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Audio
{
    /// <summary>
    /// fb/music (2026-12-28, user: "music that matches the battle and the part of the map you're looking at"): the adaptive
    /// match score. The generated score (Audio/Score/sc_*, ACE-Step 1.5, tools/music/) is a set of seamless loops per
    /// layer: calm per region (plains, forest, highland, frost, ash, your own base), tension, battle low / medium / high, and
    /// a Mire set (calm, tension, battle) for the Blight. One layer plays at a time on two crossfading decks.
    /// <para>Intensity follows the fighting in and near the view, not the whole map: the effects' battle heat around the
    /// focus (BattleNear), the combat sounds the director plays weighted by how close to the view they are, losses near
    /// the view (yours count more) and hostile troops inside it. The layer climbs after the intensity has held above a
    /// threshold for a moment and only falls after it has stayed well below it for several seconds (hysteresis), so the
    /// score does not flicker between layers in a stop-start fight.</para>
    /// <para>Stingers (victory, defeat, wave, wall breach, site captured) play over the score and duck it. A recap or
    /// cinematic can take over the score through <see cref="RecapMusic"/> / <see cref="ScoreOverride"/>.</para>
    /// Without generated tracks (an older checkout), the old calm/combat playlists play as before.
    /// </summary>
    public sealed partial class AudioDirector
    {
        public enum ScoreLayer { Calm = 0, Tension = 1, BattleLow = 2, BattleMed = 3, BattleHigh = 4 }

        AudioSource[] deck;
        int deckOn;
        string deckKey;
        readonly float[] deckTarget = new float[2];
        readonly Dictionary<AudioClip, float> resumeAt = new Dictionary<AudioClip, float>();
        readonly Dictionary<AudioClip, float> leftAt = new Dictionary<AudioClip, float>();
        AudioSource stinger;
        AudioReverbZone reverb;
        float reverbAt;
        /// <summary>The generated layers' level against the old score factor (.30 of the music volume): they are mastered
        /// quieter (-19 LUFS calm .. -14.5 battle) than the old tracks, so they sit under the battle.</summary>
        public float ScoreLevel = 1.5f;
        float stingerDuck, stingerUntil, stingerGain = .6f;
        readonly Dictionary<string, float> stingerAt = new Dictionary<string, float>();

        // the intensity model (see the class summary)
        float combatNear, lossNear, threatNear, intensity, layerSince, aboveFor, belowFor;
        ScoreLayer layer = ScoreLayer.Calm;
        float contextAt, threatAt, regionHold;
        string region = "plains", regionCandidate = "plains";
        bool mireScore, steppingDown;
        bool scoreEnded;   // victory or defeat played: the score rests until the next match
        string overrideKey;
        float overrideGain = 1f;

        /// <summary>The fighting inside the view itself (the effects' heat within ~0.4 of the camera distance, set per frame by
        /// the game): tighter than <see cref="BattleNear"/>, which also hears a battle next door for the rumble bed.</summary>
        public float BattleView;
        /// <summary>Blight match running (set per frame by GameBootstrap.Horde): the Mire set replaces the war score where it is near.</summary>
        public bool MireMatch;
        /// <summary>How close the Blight's mass is to the view (0 far .. 1 on top of it).</summary>
        public float MireNear;
        /// <summary>Hostility test for an owner id (set by the game), used to count hostile troops in the view.</summary>
        public Func<int, bool> Hostile;
        /// <summary>The local player's civ id (set by the game): your buildings around the view make it "home".</summary>
        public int MyCiv = -1;

        /// <summary>Current adaptive layer, region, intensity (0..1) and track (diagnostics, captures, tests).</summary>
        public (ScoreLayer layer, string region, float intensity, string track) ScoreState => (layer, region, intensity, deckKey);

        /// <summary>The listener's object (dev captures attach a mix recorder to it).</summary>
        public GameObject ListenerObject => listener.gameObject;

        bool Adaptive => RecordedAudio.Playlists.ContainsKey("sc_calm_plains");

        void InitScore()
        {
            deck = new AudioSource[2];
            for (int i = 0; i < 2; i++)
            {
                var s = root.AddComponent<AudioSource>();
                s.playOnAwake = false; s.spatialBlend = 0f; s.loop = true; s.volume = 0f; s.priority = 0;
                deck[i] = s;
            }
            stinger = root.AddComponent<AudioSource>();
            stinger.playOnAwake = false; stinger.spatialBlend = 0f; stinger.priority = 0;
        }

        /// <summary>A combat sound near the view raises the intensity (called from Play for gunfire and blasts).</summary>
        void CombatHeard(string name, float d, float camDistance)
        {
            float w = name == "rifle" || name == "pistol" ? .05f : name == "mg" ? .08f : name == "autocannon" ? .12f
                : name == "cannon" || name == "launch" || name == "flak" ? .22f : name == "explosion" ? .35f : name == "explosion_big" ? .7f
                : name == "strategic" ? 3f : name.StartsWith("blight_", StringComparison.Ordinal) ? .06f : 0f;
            if (w <= 0f) return;
            float view = 6f + camDistance * .5f;
            float k = d <= view ? 1f : Mathf.Clamp01(1f - (d - view) / view);
            combatNear += w * k;
        }

        /// <summary>A soldier or vehicle lost at a map position (yours count more).</summary>
        public void Loss(float3 mapPos, bool mine, float camDistance)
        {
            float d = Vector3.Distance(listener.position, MapSpace.W(mapPos));
            float view = 6f + camDistance * .5f;
            float k = d <= view ? 1f : Mathf.Clamp01(1f - (d - view) / view);
            lossNear += (mine ? 1.4f : .7f) * k;
        }

        /// <summary>
        /// A big moment: "victory", "defeat", "wave" (a Blight wave starts), "breach" (a wall piece falls), "captured"
        /// (a site taken). Plays over the score and ducks it; each kind at most once in 25 s. Victory and defeat end the
        /// match score.
        /// </summary>
        public void Stinger(string kind)
        {
            if (stinger == null || !RecordedAudio.Shots.TryGetValue("sting_" + kind, out var clips) || clips.Length == 0) return;
            if (stingerAt.TryGetValue(kind, out float at) && time - at < 25f) return;
            stingerAt[kind] = time;
            var clip = clips[rng.Next(clips.Length)];
            stingerGain = kind == "victory" || kind == "defeat" ? .75f : .55f;
            stinger.Stop(); stinger.clip = clip; stinger.volume = MusicVolume * Master * stingerGain; stinger.Play();
            stingerUntil = time + clip.length;
            if (kind == "victory" || kind == "defeat") scoreEnded = true;
        }

        /// <summary>
        /// Hook for the battle camera's recap and other cinematics (cinecam): while on, the recap track (or the given
        /// playlist) replaces the adaptive score; <paramref name="intensity"/> 0..1 scales it. Off returns to the score.
        /// </summary>
        public void RecapMusic(bool on, float intensity = 1f) => ScoreOverride(on ? "sc_recap" : null, intensity);

        /// <summary>Play the named score playlist (for example "sc_recap", "sc_battle_high") instead of the adaptive choice;
        /// null hands the score back. Crossfades like any layer change.</summary>
        public void ScoreOverride(string playlist, float gain = 1f)
        {
            overrideKey = playlist != null && RecordedAudio.Playlists.ContainsKey(playlist) ? playlist : null;
            overrideGain = Mathf.Clamp01(gain);
            if (overrideKey != null) scoreEnded = false;
        }

        void ResetScore()
        {
            combatNear = lossNear = threatNear = intensity = BattleView = 0;
            layer = ScoreLayer.Calm; aboveFor = belowFor = 0; layerSince = time; steppingDown = false;
            scoreEnded = false; overrideKey = null; MireMatch = false; MireNear = 0; mireScore = false;
            if (stinger != null) stinger.Stop();
        }

        /// <summary>Per frame from Update: intensity, layer, region, then the deck crossfade.</summary>
        void UpdateScore(float dt, UnitStore units, Func<int, Vector2?> unitPos, WorldModel world, float3 focusMap, float camDistance, StructureStore structures, float gain)
        {
            // decaying evidence: sounds fade over ~6 s, losses over ~14 s
            combatNear *= Mathf.Exp(-dt / 6f);
            lossNear *= Mathf.Exp(-dt / 14f);
            if (world != null && world.Ready && time >= threatAt) { threatAt = time + .5f; threatNear = CountThreats(units, world, focusMap, camDistance); }
            if (world != null && world.Ready && time >= contextAt) { contextAt = time + 1f; UpdateRegion(world, structures, focusMap, camDistance); }
            float raw = Mathf.Clamp01(BattleView * .45f) * .5f + Mathf.Clamp01(combatNear / 6f) * .5f + Mathf.Clamp01(lossNear / 5f) * .35f
                + (MireMatch ? MireNear * .25f : 0f);
            raw = Mathf.Clamp01(raw);
            // the meter rises fast and falls slowly
            intensity = Mathf.MoveTowards(intensity, raw, dt * (raw > intensity ? .6f : .08f));
            float tensionFloor = Mathf.Clamp01(threatNear) * .14f + (MireMatch ? MireNear * .12f : 0f);
            float level = Mathf.Max(intensity, tensionFloor);
            // thresholds per layer up; going down needs the level well under the layer's threshold for a while
            float Up(ScoreLayer l) => l == ScoreLayer.Tension ? .10f : l == ScoreLayer.BattleLow ? .22f : l == ScoreLayer.BattleMed ? .45f : .72f;
            var next = layer;
            if (layer < ScoreLayer.BattleHigh && level > Up(layer + 1)) { aboveFor += dt; if (aboveFor > (level > Up(layer + 1) + .2f ? .4f : 1.5f)) { next = layer + 1; aboveFor = 0; } }
            else aboveFor = 0;
            // the first step down waits 12 s on the layer and 8 s well below it; once stepping down over a quiet view the
            // next steps follow every ~6 s, so leaving a big fight reaches calm in about 40 s instead of over a minute
            bool cascade = steppingDown && level < Up(ScoreLayer.Tension) * .5f;
            if (layer > ScoreLayer.Calm && level < Up(layer) * .55f && time - layerSince > (cascade ? 3f : 12f)) { belowFor += dt; if (belowFor > (cascade ? 3f : 8f)) { next = layer - 1; belowFor = 0; } }
            else belowFor = 0;
            if (next != layer) { steppingDown = next < layer; layer = next; layerSince = time; }
            // the Mire set where the Blight is near (with its own hysteresis)
            if (MireMatch && MireNear > .35f) mireScore = true; else if (!MireMatch || MireNear < .15f) mireScore = false;

            string key = overrideKey ?? PlaylistFor(layer);
            float target = scoreEnded && overrideKey == null ? 0f : gain * (overrideKey != null ? overrideGain : LayerGain(layer));
            bool up = layer >= ScoreLayer.BattleLow;
            if (key != deckKey && key != null) SwitchDeck(key);
            // stinger ducking
            stingerDuck = Mathf.MoveTowards(stingerDuck, time < stingerUntil ? 1f : 0f, dt * (time < stingerUntil ? 3f : .5f));
            target *= 1f - stingerDuck * .6f;
            deckTarget[deckOn] = target; deckTarget[1 - deckOn] = 0f;
            for (int i = 0; i < 2; i++)
            {
                var s = deck[i];
                // fade in over ~3 s toward battle, ~6 s toward calm; out a little faster than in
                float rate = (i == deckOn ? (up ? .33f : .17f) : .28f) * Mathf.Max(.02f, Mathf.Max(gain, s.volume));
                s.volume = Mathf.MoveTowards(s.volume, deckTarget[i], dt * rate);
                if (i == deckOn && s.clip != null && !s.isPlaying && deckTarget[i] > .001f) { if (s.time > 0f) s.UnPause(); if (!s.isPlaying) s.Play(); }
                // silent (menus, cinematics, the match over): pause the streaming deck rather than decode it at zero volume
                if (i == deckOn && s.isPlaying && deckTarget[i] <= .001f && s.volume <= .001f) s.Pause();
                if (i != deckOn && s.isPlaying && s.volume <= .001f) { resumeAt[s.clip] = s.time; leftAt[s.clip] = time; s.Stop(); }
            }
            if (stinger.isPlaying) stinger.volume = MusicVolume * Master * stingerGain;   // follows the volume sliders
        }

        /// <summary>The reverb of the space the view is over (twice a second): a city, a forest, mountains, a quarry of ash,
        /// open country; off away from a match. Close in only: zoomed far out the world is heard dry, as from above.</summary>
        void UpdateReverb(float urbanNear, float camDistance, bool inMatch)
        {
            if (reverb == null || time < reverbAt) return;
            reverbAt = time + .5f;
            bool on = inMatch && camDistance < 120f && !PerfFlags.OffAudioReverb;
            if (reverb.enabled != on) reverb.enabled = on;
            if (!on) return;
            var preset = urbanNear > .4f || region == "home" ? AudioReverbPreset.City : region == "forest" ? AudioReverbPreset.Forest
                : region == "highland" ? AudioReverbPreset.Mountains : region == "ash" ? AudioReverbPreset.Quarry : AudioReverbPreset.Plain;
            if (reverb.reverbPreset != preset) reverb.reverbPreset = preset;
        }

        string PlaylistFor(ScoreLayer l)
        {
            if (mireScore)
                return l == ScoreLayer.Calm ? "sc_mire_calm" : l == ScoreLayer.Tension || l == ScoreLayer.BattleLow ? "sc_mire_tension" : "sc_mire_battle";
            switch (l)
            {
                case ScoreLayer.Calm: return RecordedAudio.Playlists.ContainsKey("sc_calm_" + region) ? "sc_calm_" + region : "sc_calm_plains";
                case ScoreLayer.Tension: return "sc_tension";
                case ScoreLayer.BattleLow: return "sc_battle_low";
                case ScoreLayer.BattleMed: return "sc_battle_med";
                default: return "sc_battle_high";
            }
        }

        static float LayerGain(ScoreLayer l) => l == ScoreLayer.Calm ? .85f : l == ScoreLayer.Tension ? .9f : 1f;

        void SwitchDeck(string key)
        {
            if (!RecordedAudio.Playlists.TryGetValue(key, out var list) || list.Length == 0) return;
            deckKey = key;
            var current = deck[deckOn];
            // the same track already on the other deck (a quick change back): bring it back instead of starting over
            int other = 1 - deckOn;
            AudioClip clip = null;
            if (deck[other].clip != null && Array.IndexOf(list, deck[other].clip) >= 0 && deck[other].isPlaying) { deckOn = other; return; }
            lastTrack.TryGetValue(key, out var last);
            clip = list[rng.Next(list.Length)];
            if (list.Length > 1 && clip == last) clip = list[(Array.IndexOf(list, clip) + 1) % list.Length];
            lastTrack[key] = clip;
            var s = deck[other];
            if (s.isPlaying && s.clip != null) { resumeAt[s.clip] = s.time; leftAt[s.clip] = time; }
            s.Stop(); s.clip = clip; s.volume = 0f;
            // resume where it was left if that was recently (a layer revisited within two minutes), else from the top
            s.time = resumeAt.TryGetValue(clip, out float t) && leftAt.TryGetValue(clip, out float when) && time - when < 120f ? Mathf.Repeat(t + (time - when), clip.length - .05f) : 0f;
            s.Play();
            deckOn = other;
            if (current.isPlaying && current.clip != null) { resumeAt[current.clip] = current.time; leftAt[current.clip] = time; }
        }

        /// <summary>Hostile troops within the view (0..1, about 1 at 25 or more), from unit tiles (cheap, twice a second).</summary>
        float CountThreats(UnitStore units, WorldModel world, float3 focus, float camDistance)
        {
            if (units == null || Hostile == null) return 0f;
            var g = world.Grid; float r = 6f + camDistance * .8f, r2 = r * r; int n = 0;
            for (int s = 0; s < units.SlotCount; s++)
            {
                ref var u = ref units.Records[s];
                if (!u.InUse || u.Tile < 0 || u.Tile >= g.N) continue;
                float dx = g.DxWrap(focus.x, g.CenterX(u.Tile)), dz = g.CenterZ(u.Tile) - focus.z;
                if (dx * dx + dz * dz > r2 || !Hostile(u.Owner)) continue;
                if (++n >= 25) break;
            }
            return n / 25f;
        }

        /// <summary>The region the view is over (once a second): your own base, else the biome of the ground around it.
        /// A new region must hold for 5 s before the calm layer follows it.</summary>
        void UpdateRegion(WorldModel world, StructureStore structures, float3 focus, float camDistance)
        {
            string found = null;
            if (structures != null && MyCiv >= 0)
            {
                var g0 = world.Grid; float r = 8f + camDistance * .4f, r2 = r * r; int mine = 0;
                foreach (var b in structures.Buildings.Values)
                {
                    if (b.Memory || b.Owner != MyCiv) continue;
                    float x = b.HasPosition ? b.X : g0.CenterX(b.Tile), z = b.HasPosition ? b.Z : g0.CenterZ(b.Tile);
                    float dx = g0.DxWrap(focus.x, x), dz = z - focus.z;
                    if (dx * dx + dz * dz < r2 && ++mine >= 4) { found = "home"; break; }
                }
            }
            if (found == null)
            {
                var g = world.Grid; int center = g.TileAt(focus.x, focus.z);
                int plains = 0, forest = 0, high = 0, frost = 0, ash = 0;
                if (center >= 0)
                    for (int d = -1; d < 6; d++)
                    {
                        int t = d < 0 ? center : g.Nb[center * 6 + d];
                        if (t < 0 || t >= world.Biome.Length) continue;
                        switch (world.Biome[t])
                        {
                            case 2: case 3: plains++; break;
                            case 4: case 7: forest++; break;
                            case 8: case 9: case 10: high++; break;
                            case 6: frost++; break;
                            case 11: case 12: ash++; break;
                        }
                    }
                int best = plains; found = "plains";
                if (forest > best) { best = forest; found = "forest"; }
                if (high > best) { best = high; found = "highland"; }
                if (frost > best) { best = frost; found = "frost"; }
                if (ash > best) { found = "ash"; }
            }
            if (found != regionCandidate) { regionCandidate = found; regionHold = 0f; }
            else regionHold += 1f;
            if (regionHold >= 5f || region == null) region = regionCandidate;
        }
    }
}
