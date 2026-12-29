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
    /// Spatial sound for the world. One-shots (weapons, blasts, collapses, thunder) play from a pooled
    /// set of 3D voices at their map positions, with distance attenuation, a low-pass that muffles far
    /// sounds, voice stealing and per-sound rate limits so a 1,000-unit battle stays legible. Engines
    /// follow the nearest vehicles and aircraft. Ambience follows what the camera is looking at: city
    /// life near developed districts, wind and birds over open country, running water near rivers, rain
    /// in the weather, a distant battle bed when fighting is near. Purely presentation.
    /// </summary>
    public sealed partial class AudioDirector : IDisposable
    {
        sealed class Voice { public AudioSource Src; public AudioLowPassFilter Lp; public float Until, Gain; public int Priority; public string Key; }
        sealed class Engine { public AudioSource Src, Tracks; public AudioLowPassFilter Lp; public int Unit = -1; public string Clip; }

        readonly GameObject root;
        readonly Transform listener;
        readonly Transform cameraTransform;
        readonly AudioListener previousListener;
        readonly List<Voice> voices = new List<Voice>();
        readonly List<Engine> engines = new List<Engine>();
        readonly Dictionary<string, AudioSource> beds = new Dictionary<string, AudioSource>();
        readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>();
        readonly Dictionary<string, int> burst = new Dictionary<string, int>();
        readonly List<(float d, int id, string clip)> enginePicks = new List<(float, int, string)>(64);
        readonly HashSet<int> engineKeep = new HashSet<int>();
        readonly AudioSource music;
        bool cinematicMusic, menuMusic, titleThemePlayed;
        float cinematicGain = 1, cinematicCityGain;
        float3 cinematicCityPoint;
        readonly System.Random rng = new System.Random(3);
        public float Master = 1f, Effects = 1f, Ambience = .65f, MusicVolume = .6f;
        float time, battleHeat, voiceGain = 1, environmentAt;
        /// <summary>How much fighting is around the view (EffectsRenderer.BattleIntensityNear; world pass 2026-12-12): drives
        /// the distant-battle rumble bed, which rises as the camera pulls back while single shots thin out.</summary>
        public float BattleNear;
        // a big blast close to the listener briefly ducks small arms and the ambience beds (sidechain), then releases
        float duck, zoomOutMix;
        float urbanEcho, casualtyAt, uiAt, dread;
        readonly Dictionary<string, AudioSource> scores = new Dictionary<string, AudioSource>();
        readonly Dictionary<string, AudioClip> lastTrack = new Dictionary<string, AudioClip>();
        AudioSource ui;

        AudioLowPassFilter closeMic;
        /// <summary>Body cam 2026-12-23 (GameBootstrap.BodyCam.cs): a unit's point of view is heard through its close
        /// microphone, the whole mix low-passed at <paramref name="cutoff"/> Hz (dipping hard after a close blast).</summary>
        public void CloseMic(bool on, float cutoff)
        {
            if (!on) { if (closeMic != null && closeMic.enabled) closeMic.enabled = false; return; }
            if (closeMic == null) { closeMic = listener.gameObject.AddComponent<AudioLowPassFilter>(); closeMic.lowpassResonanceQ = 1.1f; }
            closeMic.enabled = true;
            closeMic.cutoffFrequency = Mathf.Clamp(cutoff, 300f, 22000f);
        }

        public AudioDirector(Camera cam)
        {
            RecordedAudio.Load();
            // world round 3: the crack, staged collapse and fire-crackle cues, synthesized where no recording exists
            AudioSynth.FillWorldCues(RecordedAudio.Shots, RecordedAudio.Loops);
            AudioSynth.FillConstructionCues(RecordedAudio.Shots);   // fixall: building-site cues (AudioSynth.Construction.cs)
            root = new GameObject("SE Audio");
            cameraTransform = cam.transform;
            previousListener = cam.GetComponent<AudioListener>();
            if (previousListener != null) previousListener.enabled = false;
            var ear = new GameObject("Camera focus listener"); ear.transform.SetParent(root.transform);
            ear.AddComponent<AudioListener>(); listener = ear.transform;
            // fb/music: the space the view is in (open country, forest, mountains, a city) as a reverb around the listener;
            // far sounds send more to it (PlayVoice), the music and the stereo beds stay dry
            reverb = ear.AddComponent<AudioReverbZone>(); reverb.minDistance = 4000f; reverb.maxDistance = 4500f;
            reverb.reverbPreset = AudioReverbPreset.Plain; reverb.enabled = false;
            listener.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            for (int i = 0; i < 28; i++)
            {
                var go = new GameObject("voice" + i);
                go.transform.SetParent(root.transform);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Logarithmic; s.dopplerLevel = 0f; s.maxDistance = 180f;
                s.spread = 0; s.reverbZoneMix = .15f;
                var lp = go.AddComponent<AudioLowPassFilter>();
                voices.Add(new Voice { Src = s, Lp = lp });
            }
            for (int i = 0; i < 8; i++)
            {
                var go = new GameObject("engine" + i);
                go.transform.SetParent(root.transform);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false; s.loop = true; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Logarithmic; s.dopplerLevel = .08f; s.maxDistance = 90f; s.minDistance = .9f;
                var tracks = go.AddComponent<AudioSource>(); tracks.playOnAwake = false; tracks.loop = true;
                tracks.spatialBlend = 1; tracks.minDistance = .55f; tracks.maxDistance = 22; tracks.dopplerLevel = 0;
                tracks.rolloffMode = AudioRolloffMode.Logarithmic;
                s.reverbZoneMix = .25f; tracks.reverbZoneMix = .15f;   // fb/music
                if (RecordedAudio.Loops.TryGetValue("tracks", out var trackClip)) tracks.clip = trackClip;
                engines.Add(new Engine { Src = s, Tracks = tracks, Lp = go.AddComponent<AudioLowPassFilter>() });
            }
            foreach (var name in new[] { "wind", "rain", "river", "industry", "nature", "river_close", "construction", "city", "fire", "dread", "storm", "rain_heavy", "coast", "fire_large", "battle", "birds" })
                beds[name] = Bed(RecordedAudio.Loops.TryGetValue(name, out var clip) ? clip : name == "battle" ? AudioSynth.BattleLoop : null,
                    name == "river" || name == "river_close" || name == "industry" || name == "construction" || name == "city" || name == "fire" || name == "coast" || name == "fire_large");
            ui = root.AddComponent<AudioSource>(); ui.playOnAwake = false; ui.spatialBlend = 0f; ui.priority = 0;
            music = root.AddComponent<AudioSource>();
            music.playOnAwake = false; music.spatialBlend = 0f; music.loop = false;
            foreach (var mood in new[] { "calm", "combat", "menu", "dread" })
            {
                var src = root.AddComponent<AudioSource>();
                src.playOnAwake = false; src.spatialBlend = 0f; src.loop = false; src.volume = 0f; src.priority = 0;
                scores[mood] = src;
            }
            InitScore();   // fb/music: the adaptive score's decks and the stinger (AudioDirector.Music.cs)
            foreach (var src in root.GetComponents<AudioSource>()) src.reverbZoneMix = 0f;   // 2D: music, UI, stinger stay dry
            Load();
        }

        AudioSource Bed(AudioClip clip, bool spatial = false)
        {
            var go = new GameObject("Ambience " + (clip != null ? clip.name : "silent")); go.transform.SetParent(root.transform);
            var s = go.AddComponent<AudioSource>();
            s.clip = clip; s.loop = true; s.spatialBlend = spatial ? 1f : 0f; s.volume = 0f; s.playOnAwake = false;
            s.minDistance = 1.8f; s.maxDistance = 35f; s.dopplerLevel = 0; s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.reverbZoneMix = spatial ? .35f : 0f;   // fb/music: stereo beds stay dry
            if (clip != null) s.Play();
            return s;
        }

        public void Load()
        {
            Master = PlayerPrefs.GetFloat("se.vol.master", 1f); Effects = PlayerPrefs.GetFloat("se.vol.fx", 1f);
            Ambience = PlayerPrefs.GetFloat("se.vol.amb", .65f); MusicVolume = PlayerPrefs.GetFloat("se.vol.music", .6f);
        }

        public void Save()
        {
            PlayerPrefs.SetFloat("se.vol.master", Master); PlayerPrefs.SetFloat("se.vol.fx", Effects);
            PlayerPrefs.SetFloat("se.vol.amb", Ambience); PlayerPrefs.SetFloat("se.vol.music", MusicVolume);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Play a one-shot at a map position, with the layers that make gunfire read as real space:
        /// distant shots use far-field recordings (cracks lose their top, the report becomes a thump),
        /// guns and blasts throw an echo tail off the valley or the street canyon after the sound's
        /// travel time, close automatic fire drops spent casings, and big blasts carry a ground rumble.
        /// Priority decides voice stealing when all are busy; layers use priority 0 so they never steal.
        /// </summary>
        public void Play(string name, float3 mapPos, float volume = 1f, float minDistance = 2f, int priority = 1, float camDistance = 40f, float delay = 0)
        {
            if (name == "flare" && !RecordedAudio.Shots.ContainsKey("flare")) name = "launch";
            float d = Vector3.Distance(listener.position, MapSpace.W(mapPos));
            CombatHeard(name, d, camDistance);   // fb/music: the score's view-local intensity
            // fb/music: big events beyond the close reach are still heard, as a muffled far boom after the sound's travel time
            if (d > 110f + camDistance * .5f && (name == "explosion_big" || name == "cannon" || name == "collapse" || name == "strategic" || name == "explosion" && volume >= .6f))
            {
                if (d < 420f && RecordedAudio.Shots.ContainsKey("far_boom"))
                    PlayVoice("far_boom", mapPos, volume * (name == "explosion" ? .55f : name == "cannon" ? .7f : 1f), minDistance * 4f, 0, camDistance, delay + d * .0045f);
                if (name != "strategic") return;
            }
            bool gun = name == "rifle" || name == "mg" || name == "pistol" || name == "autocannon" || name == "cannon";
            string key = name;
            if (gun && d > 22f + camDistance * .12f)
            {
                string far = (name == "pistol" ? "rifle" : name) + "_far";
                if (RecordedAudio.Shots.ContainsKey(far)) key = far;
            }
            PlayVoice(key, mapPos, volume, minDistance, priority, camDistance, delay);
            float travel = delay + d * .0045f;
            if (gun || name == "explosion" || name == "explosion_big")
            {
                bool heavy = name == "cannon" || name == "autocannon" || name.StartsWith("explosion");
                if (heavy || rng.NextDouble() < .22)
                    PlayVoice(urbanEcho > .35f ? "tail_street" : "tail_valley", mapPos, volume * (heavy ? .42f : .26f), minDistance * 2.5f, 0, camDistance, travel + .10f + (float)rng.NextDouble() * .08f);
                if (d < 9f && (name == "rifle" || name == "mg" || name == "autocannon") && rng.NextDouble() < .2)
                    PlayVoice("shell", mapPos, .32f, 1f, 0, camDistance, delay + .22f + (float)rng.NextDouble() * .35f);
            }
            if (name == "explosion_big" || name == "strategic" || name == "collapse")
            {
                PlayVoice("rumble", mapPos, volume * .65f, minDistance * 3f, 0, camDistance, travel + .04f);
                if (d < 18f + camDistance * .15f) duck = Mathf.Max(duck, name == "strategic" ? 1f : .7f);
            }
        }

        /// <summary>
        /// A strategic detonation (nuke pass, 2026-12-13): the flash is instant, the sound is not. Its crack, a deep
        /// double rumble and a rolling thunder tail arrive after a stylised travel time from the view focus (about 35
        /// map units a second, at most 3.5 s), so a strike seen from afar goes silent before the ground shakes.
        /// Everything ducks for it. Returns the delay, so the camera can shake as the shock arrives.
        /// </summary>
        public float Nuke(float3 mapPos, float3 focus, float camDistance)
        {
            float dx = mapPos.x - focus.x, dz = mapPos.z - focus.z;
            float delay = Mathf.Min(3.5f, Mathf.Sqrt(dx * dx + dz * dz) / 35f);
            float near = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dz * dz) / 120f);
            PlayVoice("strategic", mapPos, 1f, 80f, 5, camDistance, delay);
            PlayVoice("rumble", mapPos, Mathf.Lerp(.7f, 1.1f, near), 120f, 4, camDistance, delay + .05f);
            PlayVoice("rumble", mapPos, Mathf.Lerp(.5f, .9f, near), 120f, 3, camDistance, delay + 1.7f);
            PlayVoice("thunder", mapPos, Mathf.Lerp(.6f, 1f, near), 80f, 3, camDistance, delay + 3.2f);
            PlayVoice("distant_blast", mapPos, .7f, 120f, 2, camDistance, delay + 6.5f);   // the cloud's long roll
            duck = Mathf.Max(duck, 1f);
            return delay;
        }

        /// <summary>
        /// fixall (2026-12-26): a building-site sound from the near sites (CityRenderer.Construction.cs ConstructionFx): kind 0
        /// a welder, 1 the excavator digging, 2 a structure finished, 3 hammering, 4 a crane hoisting. Quiet, close-up only,
        /// from the pooled voices at priority 0 (never stealing one), at most four site sounds at once.
        /// </summary>
        public void Construction(int kind, float3 mapPos, float camDistance)
        {
            // fb/buildfeel: 5 your own placement (a settling thud, always heard: it answers your click), 6 a turret waking on completion
            if (kind == 5) { PlayVoice("cn_place", mapPos, .55f, 3f, 2, camDistance, 0); return; }
            if (camDistance > 30f) return;
            int busy = 0;
            foreach (var x in voices) if (x.Key != null && x.Src.isPlaying && x.Key.StartsWith("cn_", StringComparison.Ordinal)) busy++;
            if (busy >= 4 && kind != 2) return;
            if (Vector3.Distance(listener.position, MapSpace.W(mapPos)) > 12f + camDistance * .5f) return;
            string name = kind == 0 ? "cn_weld" : kind == 1 ? "cn_dig" : kind == 2 ? "cn_done" : kind == 3 ? "cn_hammer" : kind == 6 ? "cn_alive" : "cn_crane";
            float volume = kind == 0 ? .2f : kind == 1 ? .3f : kind == 2 ? .42f : kind == 3 ? .26f : kind == 6 ? .34f : .22f;
            PlayVoice(name, mapPos, volume * (1f - Mathf.Clamp01((camDistance - 10f) / 20f) * .6f), 1.2f, 0, camDistance, 0);
        }

        /// <summary>The air-raid siren for an inbound strategic strike (nuke pass), played at the view focus.</summary>
        public void Siren(float3 focus, float camDistance, float volume = 1f) => PlayVoice("siren", focus, volume, 400f, 5, camDistance, 0);

        /// <summary>Strongest storm within earshot of the camera focus (0..1), set by the weather presentation.</summary>
        public float StormNear;

        /// <summary>
        /// Thunder from a lightning strike at a map position: a 3D voice there (so it pans and fades with direction
        /// and distance, far strikes muffled by the distance low-pass), starting after the sound's travel time.
        /// </summary>
        public void Thunder(float3 mapPos, float delay, float loudness, float camDistance)
        {
            float d = Vector3.Distance(listener.position, MapSpace.W(mapPos));
            float near = Mathf.Clamp01(1f - d / (120f + camDistance));
            PlayVoice("thunder", mapPos, Mathf.Lerp(.55f, 1.25f, near) * Mathf.Clamp01(loudness), 30f, 3, camDistance, delay);
        }

        /// <summary>Close bullet strikes: a ricochet off armour or a thud into earth or masonry.</summary>
        public void Strike(float3 mapPos, bool armour, bool masonry, float camDistance)
        {
            if (Vector3.Distance(listener.position, MapSpace.W(mapPos)) > 16f + camDistance * .1f) return;
            PlayVoice(armour ? "ricochet" : masonry ? "impact_stone" : "impact_dirt", mapPos, armour ? .38f : .3f, 1.2f, 0, camDistance);
        }

        /// <summary>
        /// Rounds cracking overhead around a pinned squad (world round 3; suppression 2-3): the supersonic snap of near
        /// misses, close in only, a few a second at most, more under heavier suppression. Never steals a voice.
        /// </summary>
        public void SuppressionCrack(float3 mapPos, int level, float camDistance)
        {
            if (camDistance > 40f || rng.NextDouble() > (level >= 3 ? .55 : .3)) return;
            if (Vector3.Distance(listener.position, MapSpace.W(mapPos)) > 14f + camDistance * .1f) return;
            var at = mapPos + new float3((float)rng.NextDouble() - .5f, .05f, (float)rng.NextDouble() - .5f) * .6f;
            PlayVoice("crack", at, .3f + level * .06f, 1.2f, 0, camDistance, (float)rng.NextDouble() * .12f);
        }

        /// <summary>
        /// A building coming down in stages (world round 3): the structure cracks and groans, the mass falls with the
        /// collapse rumble a moment later (longer for bigger buildings), then debris trickles and settles.
        /// </summary>
        public void Collapse(float3 mapPos, float radius, float camDistance)
        {
            float big = Mathf.Clamp01(radius / .8f);
            PlayVoice("collapse_crack", mapPos, .8f, 4f, 2, camDistance);
            Play("collapse", mapPos, 1f, 6f, 3, camDistance, .35f + big * .35f);
            PlayVoice("collapse_settle", mapPos, .55f + big * .2f, 3f, 1, camDistance, 1.6f + big * 1.2f);
        }

        /// <summary>Nearest fire drawn by the effects (burning wrecks, collapse fires) within the fire bed's reach of a
        /// focus, if any (set once by the game; world round 3), so the crackle follows effect fires as well as server ones.</summary>
        public Func<float3, float3?> NearestEffectFire;

        /// <summary>A soldier falls nearby. Rare and close-range only, so it lands instead of repeating.</summary>
        public void Casualty(float3 mapPos, float camDistance)
        {
            if (camDistance > 30f || time < casualtyAt || rng.NextDouble() > .3) return;
            if (Vector3.Distance(listener.position, MapSpace.W(mapPos)) > 14f) return;
            casualtyAt = time + 6f + (float)rng.NextDouble() * 6f;
            PlayVoice(rng.NextDouble() < .7 ? "casualty" : "shout", mapPos, .34f, 1.5f, 1, camDistance, .05f);
        }

        /// <summary>Interface feedback (2D): click, confirm, denied, notify, hover.</summary>
        public void Ui(string cue, float volume = 1f)
        {
            if (ui == null || !RecordedAudio.Shots.TryGetValue("ui_" + cue, out var clips)) return;
            if (Time.unscaledTime - uiAt < .035f) return;
            uiAt = Time.unscaledTime;
            ui.pitch = .98f + (float)rng.NextDouble() * .04f;
            ui.PlayOneShot(clips[rng.Next(clips.Length)], volume * .55f * Effects * Master);
        }

        void PlayVoice(string name, float3 mapPos, float volume = 1f, float minDistance = 2f, int priority = 1, float camDistance = 40f, float delay = 0)
        {
            if (!RecordedAudio.Shots.TryGetValue(name, out var clips)) return;
            var u = MapSpace.W(mapPos);
            float reach = name == "far_boom" ? 420 : name == "strategic" || name == "thunder" || name == "distant_blast" ? 500 : name.Contains("explosion") || name == "siren" ? 130 : 85;
            if (Vector3.Distance(listener.position, u) > reach) return;
            // rate limit: the same sound at most a few times per 0.1 s (big battles stay readable)
            int cap = name == "rifle" || name == "mg" ? 3 : 2;
            if (lastPlayed.TryGetValue(name, out float last) && time - last < 0.1f) { if (burst[name] >= cap) return; burst[name]++; }
            else { lastPlayed[name] = time; burst[name] = 1; }
            // fb/music: a voice cap per sound, so a huge battle cannot stack one recording into clipping
            if (priority < 3)
            {
                int same = 0, sameCap = name == "far_boom" ? 3 : name == "rifle" || name == "mg" || name == "rifle_far" || name == "mg_far" ? 7 : 5;
                foreach (var x in voices) if (x.Key == name && x.Src.isPlaying && ++same >= sameCap) return;
            }
            Voice v = null;
            foreach (var x in voices) if (x.Until <= time && !x.Src.isPlaying) { v = x; break; }
            if (v == null)
            {
                foreach (var x in voices) if (x.Priority < priority && (v == null || x.Until < v.Until)) v = x;
                if (v == null) return;
            }
            v.Src.Stop();
            v.Src.transform.position = new Vector3(u.x, u.y, u.z);
            v.Src.clip = clips[rng.Next(clips.Length)];
            // keep battles audible at operational zoom: the sound "reaches" further when zoomed out
            v.Src.minDistance = Mathf.Clamp(minDistance * .45f, .7f, 12f) * Mathf.Max(1f, camDistance / 65f);
            v.Src.maxDistance = reach;
            v.Gain = volume * (name.StartsWith("rifle") || name.StartsWith("mg") ? .42f : name.StartsWith("ui_") ? .3f : .60f);
            // zoomed out, single small-arms shots melt into the battle bed instead of chattering over it
            if (name.StartsWith("rifle") || name.StartsWith("mg") || name == "pistol") v.Gain *= 1f - zoomOutMix * .55f;
            v.Src.volume = v.Gain * Effects * Master * voiceGain;
            // The committed autocannon clip is a slowed cannon take; the recorded bursts play at their own pitch.
            v.Src.pitch = name == "strategic" ? .64f : v.Src.clip.name == "cannon_01" && name == "autocannon" ? 1.28f : name == "flak" ? 1.25f : .97f + (float)rng.NextDouble() * .06f;
            v.Src.priority = Mathf.Clamp(180 - priority * 24, 16, 220);
            float dist = Vector3.Distance(listener.position, v.Src.transform.position);
            float cutoff = Mathf.Lerp(18000f, 1100f, Mathf.Clamp01((dist - v.Src.minDistance) / 70f));
            // fb/music: in a street canyon the far sources lose more top (an occlusion stand-in); far booms are mostly body
            cutoff *= 1f - urbanEcho * .35f * Mathf.Clamp01((dist - 12f) / 30f);
            if (name == "far_boom") cutoff = Mathf.Lerp(1600f, 380f, Mathf.Clamp01((dist - 100f) / 320f));
            v.Lp.cutoffFrequency = cutoff;
            // and far sources are heard more through the space (reverb send) than direct
            v.Src.reverbZoneMix = name == "far_boom" ? 1.05f : Mathf.Lerp(.08f, 1.05f, Mathf.Clamp01((dist - 4f) / 70f));
            v.Priority = priority; v.Key = name;
            // Align the take's transient with the event: start early, or skip the lead-in when there is no time.
            float lead = RecordedAudio.Onset(v.Src.clip) / v.Src.pitch, start = delay - lead, skip = 0;
            if (start < 0) { skip = Mathf.Min(-start * v.Src.pitch, v.Src.clip.length * .5f); start = 0; }
            v.Until = time + start + (v.Src.clip.length - skip) / v.Src.pitch;
            v.Src.time = skip;
            if (start > 0) v.Src.PlayDelayed(start); else v.Src.Play();
            if (priority >= 2) battleHeat = Mathf.Min(1f, battleHeat + 0.08f);
        }

        public void PlayMusic(bool on)
        {
            cinematicMusic = on;
            if (on && RecordedAudio.Loops.TryGetValue("music_intro", out var score)) { music.clip = score; music.volume = MusicVolume * Master * .70f; music.Play(); }
            else music.Stop();
        }

        public float MusicTime => music.isPlaying ? music.time : 0f;
        public bool MusicPlaying => music.isPlaying && music.clip != null;
        /// <summary>Move the score's playhead (the intro re-locks in the score's silent bar before the title hit).</summary>
        public void SeekMusic(float seconds) { if (music.clip != null) music.time = Mathf.Clamp(seconds, 0, music.clip.length - .05f); }
        public void CinematicCity(float level, float3 position) { cinematicCityGain = Mathf.Clamp01(level); cinematicCityPoint = position; }
        public void CinematicDynamics(float intensity) { cinematicGain = Mathf.Clamp01(intensity); }
        public void StopCue(string key) { foreach (var voice in voices) if (voice.Key == key) { voice.Src.Stop(); voice.Until = 0; } }
        /// <summary>
        /// fb/intro (2026-12-25): while the boot intro plays, the title music waits (and no other score starts); releasing it
        /// starts the menu theme from silence, so it fades in after the trailer's sound instead of under it.
        /// </summary>
        public bool ScoreHeld
        {
            get => scoreHeld;
            set
            {
                if (scoreHeld == value) return;
                scoreHeld = value;
                if (!value && menuMusic) { menuMusic = false; MenuScore(true); }   // the theme the held menu asked for starts now
            }
        }
        bool scoreHeld;

        public void MenuScore(bool on)
        {
            if (on && scoreHeld) { menuMusic = true; return; }
            if (on && !menuMusic && scores.TryGetValue("menu", out var score))
            {
                score.Stop(); score.clip = null; score.volume = 0f;
                // fb/titlescreen: the first title screen of a session opens on the menu theme; later visits pick from the playlist
                // fb/music: the generated main theme when present
                if (!titleThemePlayed && (RecordedAudio.Loops.TryGetValue("music_menu_main", out var theme) || RecordedAudio.Loops.TryGetValue("music_menu", out theme)))
                { titleThemePlayed = true; lastTrack["menu"] = theme; score.clip = theme; score.time = 0; score.Play(); }
                else NextTrack("menu", score);
            }
            menuMusic = on;
        }

        /// <summary>Per frame: engines on the nearest vehicles and aircraft, and the ambience mix.</summary>
        public void Update(float dt, UnitStore units, Func<int, Vector2?> unitPos, WorldModel world, float3 focusMap, float camDistance, float urbanNear, float riverNear, float rain, float wind, StructureStore structures = null, IReadOnlyList<float3> burningWrecks = null)
        {
            time += dt;
            listener.SetPositionAndRotation((Vector3)MapSpace.W(focusMap) + new Vector3(0, Mathf.Clamp(camDistance * .065f, 1.2f, 6f), 0), cameraTransform.rotation);
            int active = 0; foreach (var v in voices) if (v.Src.isPlaying) active++;
            voiceGain = Mathf.Lerp(voiceGain, 1f / Mathf.Sqrt(1 + active * .13f), 1 - Mathf.Exp(-dt * 4));
            duck = Mathf.Max(0f, duck - dt * 2.2f);
            zoomOutMix = Mathf.Clamp01((camDistance - 35f) / 110f);
            foreach (var v in voices) if (v.Src.isPlaying) v.Src.volume = v.Gain * Effects * Master * voiceGain * (v.Priority >= 3 ? 1f : 1f - duck * .55f);
            battleHeat = Mathf.Max(0, battleHeat - dt * 0.15f);
            if (units != null && world.Ready) Engines(units, unitPos, world, focusMap, camDistance);
            float close = Mathf.Clamp01(1f - (camDistance - 8f) / 70f);
            float strategic = Mathf.Clamp01((camDistance - 60f) / 140f);
            float a = Ambience * Master * (1f - duck * .4f);
            // the distant battle: a low continuous roll of gunfire and blasts that follows the fighting in and around
            // the view, louder as the camera pulls back (where it replaces the single shots), always under the close detail
            float battle = Mathf.Clamp01(BattleNear * .55f) * Mathf.Lerp(.45f, 1f, zoomOutMix);
            Fade("battle", battle * .42f * Ambience * Master, dt * .6f);
            Fade("wind", (.08f + wind * .15f) * a, dt);
            Fade("nature", close * (1f - urbanNear) * (1f - rain) * .26f * a * (1 - battleHeat * .65f) * (1 - cinematicCityGain), dt);
            // fb/music: birdsong over woods and open country close in, hushed by fighting, rain and towns
            float birdLand = region == "forest" ? 1f : region == "plains" ? .7f : region == "highland" ? .35f : region == "home" ? .2f : 0f;
            Fade("birds", close * close * birdLand * (1f - urbanNear) * (1f - rain) * .55f * a * (1 - battleHeat * .85f) * (1 - Mathf.Clamp01(intensity * 3f)) * (1 - cinematicCityGain), dt * .5f);
            Fade("river", localRiver ? close * riverNear * .32f * a : 0, dt);
            float riverDetail = Mathf.Pow(Mathf.Clamp01((14 - camDistance) / 11), 1.4f);
            Fade("river_close", localRiver ? riverDetail * riverNear * .52f * a : 0, dt);
            Fade("rain", rain * (.10f + close * .24f) * a, dt);
            float score = cinematicMusic || menuMusic || scoreHeld ? 0 : MusicVolume * Master * .30f;
            // The battle score rises with the fighting and falls back to the calm score after it.
            // fb/music: the adaptive score (AudioDirector.Music.cs) when the generated layers are present, else the old pair
            bool adaptive = Adaptive && deck != null;
            Score("calm", adaptive ? 0 : score * (1 - battleHeat), dt * .25f);
            Score("combat", adaptive ? 0 : score * Mathf.SmoothStep(0, 1, battleHeat * 1.3f), dt * .3f);
            if (adaptive) UpdateScore(dt, units, unitPos, world, focusMap, camDistance, structures, score * ScoreLevel);
            UpdateReverb(urbanNear, camDistance, !menuMusic && !cinematicMusic && !scoreHeld && world.Ready);
            Score("menu", menuMusic && !cinematicMusic && !scoreHeld ? MusicVolume * Master * .58f : 0, dt * .4f);
            Score("dread", cinematicMusic ? MusicVolume * Master * .55f * dread : 0, dt * .5f);
            urbanEcho = urbanNear;
            // Weather and war beds: heavy rain and storm wind take over from the light beds; at operational
            // and strategic zoom an active front is heard as a low, continuous rumble.
            // StormNear: the strongest storm cell within earshot of the focus (WeatherPresenter): its wind howls before it arrives
            Fade("storm", Mathf.Max(Mathf.Clamp01((wind - .55f) * 2.2f + (rain - .6f) * 1.5f), Mathf.Clamp01((StormNear - .3f) * 1.6f)) * .30f * a, dt);
            Fade("rain_heavy", Mathf.Clamp01((rain - .45f) * 2f) * (.12f + close * .2f) * a, dt);
            Fade("dread", Mathf.Max(cinematicMusic ? dread * .55f : 0, battleHeat * strategic * .4f) * a, dt * .5f);
            Fade("coast", localCoast ? close * .30f * a : 0, dt);
            music.volume = MusicVolume * Master * .70f * cinematicGain;
            beds["city"].transform.position = MapSpace.W(cinematicCityPoint);
            Fade("city", cinematicMusic ? cinematicCityGain * .42f * a : 0, dt);
            // Local water and machinery remain anchored; only the broad weather bed is stereo.
            if (world.Ready && time >= environmentAt)
            {
                environmentAt = time + .35f;
                UpdateLocalAmbience(world, structures, focusMap, burningWrecks);
            }
            Fade("industry", localIndustry ? close * .34f * a : 0, dt);
            Fade("construction", localConstruction ? close * .34f * a : 0, dt);
            Fade("fire", localFire ? close * .33f * a : 0, dt);
            Fade("fire_large", localFire ? close * close * .26f * a : 0, dt);
            beds["fire_large"].transform.position = beds["fire"].transform.position;
        }

        static readonly string[] MatchBeds = { "battle", "fire", "fire_large", "industry", "construction", "storm", "rain_heavy" };

        /// <summary>
        /// Match teardown (blightaudio 2026-12-20): stops every one-shot voice and engine, drops the match-only beds (the
        /// distant battle, fires, industry, construction, storm, heavy rain) to silence at once and clears the battle heat
        /// and the ducking, so nothing from the last match carries over the menu or into the next one. The beds keep
        /// playing at zero volume (Update fades them back in from the new world).
        /// </summary>
        public void ResetMatch()
        {
            foreach (var v in voices) { v.Src.Stop(); v.Until = 0; v.Key = null; }
            foreach (var e in engines) { e.Unit = -1; e.Src.Stop(); e.Tracks.Stop(); }
            foreach (var name in MatchBeds) if (beds.TryGetValue(name, out var s)) s.volume = 0;
            battleHeat = 0; duck = 0; BattleNear = 0; StormNear = 0;
            localFire = localIndustry = localConstruction = false;
            lastPlayed.Clear(); burst.Clear();
            ResetScore();   // fb/music
        }

        /// <summary>The playing one-shot voices and engines, and the summed volume of the match-only beds (diagnostics, tests).</summary>
        public (int voices, int engines, float bedVolume) MatchAudioState()
        {
            int v = 0, e = 0; float b = 0;
            foreach (var x in voices) if (x.Src.isPlaying) v++;
            foreach (var x in engines) if (x.Src.isPlaying || x.Tracks.isPlaying) e++;
            foreach (var name in MatchBeds) if (beds.TryGetValue(name, out var s)) b += s.volume;
            return (v, e, b);
        }

        /// <summary>Cinematic dread layer (0-1): sub-bass rumble and an ominous score under the intro.</summary>
        public void Dread(float level) { dread = Mathf.Clamp01(level); }

        void Score(string mood, float target, float dt)
        {
            if (!scores.TryGetValue(mood, out var src)) return;
            src.volume = Mathf.MoveTowards(src.volume, target, dt * .6f);
            if (target > .001f && !src.isPlaying) NextTrack(mood, src);
            else if (target <= .001f && src.volume <= .001f && src.isPlaying) src.Pause();
        }

        /// <summary>Resume a paused track, otherwise start a different track from the mood's playlist.</summary>
        void NextTrack(string mood, AudioSource src)
        {
            if (src.clip != null && src.time > 0 && src.time < src.clip.length - .05f) { src.UnPause(); if (src.isPlaying) return; }
            if (!RecordedAudio.Playlists.TryGetValue(mood, out var list) || list.Length == 0) return;
            lastTrack.TryGetValue(mood, out var last);
            var clip = list[rng.Next(list.Length)];
            if (list.Length > 1 && clip == last) clip = list[(Array.IndexOf(list, clip) + 1) % list.Length];
            lastTrack[mood] = clip;
            src.clip = clip; src.time = 0; src.Play();
        }

        void Fade(string bed, float target, float dt)
        {
            if (!beds.TryGetValue(bed, out var s)) return;
            s.volume = Mathf.MoveTowards(s.volume, target, dt * 0.6f);
        }

        void Engines(UnitStore units, Func<int, Vector2?> unitPos, WorldModel world, float3 focusMap, float camDistance)
        {
            // the eight loudest nearby engines (aircraft count from further away)
            var picks = enginePicks; picks.Clear();
            float reach = Mathf.Max(20f, camDistance * 1.5f);
            // scale phase 2: only the nearest engines.Count are kept (a small insertion-sorted list) instead of listing
            // and sorting every engine in reach (thousands at strategic zoom in a big battle), and the engine clip is
            // cached per unit type (no lock and string switch per unit per frame)
            int keepMax = engines.Count;
            for (int s = 0; s < units.SlotCount; s++)
            {
                ref var u = ref units.Records[s];
                if (!u.InUse) continue;
                string clip = EngineClipOf(units, u.TypeIndex);
                if (clip == null) continue;
                var p = unitPos(u.Id);
                if (p == null) continue;
                float dx = world.Grid.DxWrap(focusMap.x, p.Value.x), dz = p.Value.y - focusMap.z;
                float d = Mathf.Sqrt(dx * dx + dz * dz) * (clip == "jet" || clip == "rotor" ? 0.6f : 1f);
                if (d > reach) continue;
                if (PerfFlags.LegacyUnitUi) { picks.Add((d, u.Id, clip)); continue; }
                if (picks.Count >= keepMax && (keepMax == 0 || d >= picks[picks.Count - 1].d)) continue;
                int at = picks.Count;
                while (at > 0 && picks[at - 1].d > d) at--;
                picks.Insert(at, (d, u.Id, clip));
                if (picks.Count > keepMax) picks.RemoveAt(picks.Count - 1);
            }
            if (PerfFlags.LegacyUnitUi) picks.Sort((x, y) => x.d.CompareTo(y.d));
            var keep = engineKeep; keep.Clear();
            for (int k = 0; k < Math.Min(engines.Count, picks.Count); k++) keep.Add(picks[k].id);
            foreach (var e in engines) if (e.Unit >= 0 && !keep.Contains(e.Unit)) { e.Unit = -1; e.Src.Stop(); e.Tracks.Stop(); }
            for (int k = 0; k < Math.Min(engines.Count, picks.Count); k++)
            {
                var (d, id, clip) = picks[k];
                Engine e = null;
                foreach (var en in engines) if (en.Unit == id) { e = en; break; }
                if (e == null) foreach (var en in engines) if (en.Unit < 0) { e = en; break; }
                if (e == null) continue;
                if (e.Unit != id || e.Clip != clip)
                {
                    e.Unit = id; e.Clip = clip;
                    if (!RecordedAudio.Loops.TryGetValue(clip, out var loop)) continue;
                    e.Src.clip = loop;
                    e.Src.time = (float)rng.NextDouble() * e.Src.clip.length * 0.9f;
                    e.Src.pitch = clip == "drone" ? 1.85f : .97f + (float)rng.NextDouble() * .06f;
                    e.Src.Play();
                    if (clip == "tank" && e.Tracks.clip != null) e.Tracks.Play(); else e.Tracks.Stop();
                    // fb/music: a jet newly close to the view roars past (a recorded flyby, at most one every 5 s)
                    if (clip == "jet" && d < 18f + camDistance * .3f && time - jetPassAt > 5f) { jetPassAt = time; var jp = unitPos(id).Value; float jx = world.Grid.NearX(jp.x, focusMap.x); PlayVoice("jet_pass", new float3(jx, world.GroundHeight(jx, jp.y) + 2f, jp.y), .75f, 8f, 1, camDistance); }
                }
                var p = unitPos(id).Value;
                float x = world.Grid.NearX(p.x, focusMap.x);
                float alt = clip == "jet" ? 2f : clip == "rotor" ? 0.8f : clip == "drone" ? 1.2f : 0f;
                var u = MapSpace.W(new float3(x, world.GroundHeight(x, p.y) + alt, p.y));
                e.Src.transform.position = new Vector3(u.x, u.y, u.z);
                e.Src.minDistance = (clip == "jet" ? 2.4f : .9f) * Mathf.Max(1f, camDistance / 70f);
                e.Src.volume = (clip == "jet" ? .22f : clip == "rotor" ? .24f : .15f) * Effects * Master * voiceGain;
                e.Lp.cutoffFrequency = Mathf.Lerp(9000, 900, Mathf.Clamp01(d / 65));
                if (units.TryGet(id, out var record))
                {
                    float movement = Mathf.Clamp01(Mathf.Sqrt(record.Motion.Vx * record.Motion.Vx + record.Motion.Vz * record.Motion.Vz) / .20f);
                    float targetPitch = clip == "drone" ? 1.85f : clip == "jet" || clip == "rotor" ? .94f + movement * .10f : .84f + movement * .26f;
                    e.Src.pitch = Mathf.Lerp(e.Src.pitch, targetPitch, .06f);
                    e.Tracks.volume = clip == "tank" ? movement * .23f * Effects * Master * (1 - Mathf.Clamp01(d / 22)) : 0;
                    e.Tracks.pitch = .78f + movement * .40f;
                    if (record.Motion.Present && record.Motion.Altitude < .08f && (clip == "jet" || clip == "rotor")) e.Src.volume *= .25f;
                }
            }
        }

        float jetPassAt = -10f;
        bool localIndustry, localRiver, localConstruction, localFire, localCoast;
        void UpdateLocalAmbience(WorldModel world, StructureStore structures, float3 focus, IReadOnlyList<float3> burningWrecks)
        {
            var g = world.Grid; int center = g.TileAt(focus.x, focus.z); float best = float.MaxValue;
            localRiver = false; localCoast = false;
            if (center >= 0) for (int d = -1; d < 6; d++)
            {
                int tile = d < 0 ? center : g.Nb[center * 6 + d];
                if (tile >= 0 && world.Known[tile] != 0 && world.IsSea(tile) && !localCoast)
                {
                    localCoast = true;
                    float sx = g.NearX(g.CenterX(tile), focus.x), sz = g.CenterZ(tile);
                    beds["coast"].transform.position = MapSpace.W(new float3(sx, world.GroundHeight(sx, sz), sz));
                }
                if (tile < 0 || world.Known[tile] == 0 || !world.IsRiver(tile)) continue;
                float x = g.NearX(g.CenterX(tile), focus.x), z = g.CenterZ(tile);
                float dist = math.distancesq(new float2(focus.x, focus.z), new float2(x, z));
                if (dist >= best) continue; best = dist; localRiver = true;
                beds["river"].transform.position = MapSpace.W(new float3(x, world.GroundHeight(x, z), z));
                beds["river_close"].transform.position = beds["river"].transform.position;
            }
            best = 36; localIndustry = false; localConstruction = false; localFire = false;
            float constructionDistance = 25, fireDistance = 36;
            if (burningWrecks != null) foreach (var fire in burningWrecks)
            {
                float d = math.distancesq(fire.xz, focus.xz); if (d > fireDistance) continue;
                fireDistance = d; localFire = true; beds["fire"].transform.position = MapSpace.W(fire);
            }
            if (NearestEffectFire?.Invoke(focus) is float3 effectFire)
            {
                float d = math.distancesq(effectFire.xz, focus.xz);
                if (d < fireDistance) { fireDistance = d; localFire = true; beds["fire"].transform.position = MapSpace.W(effectFire); }
            }
            if (structures == null) return;
            foreach (var b in structures.Buildings.Values)
            {
                if (b.Memory) continue;
                float x = g.NearX(b.HasPosition ? b.X : g.CenterX(b.Tile), focus.x), z = b.HasPosition ? b.Z : g.CenterZ(b.Tile);
                float dist = math.distancesq(new float2(focus.x, focus.z), new float2(x, z));
                if (!b.Done && b.Progress > 0 && dist < constructionDistance)
                { constructionDistance = dist; localConstruction = true; beds["construction"].transform.position = MapSpace.W(new float3(x, world.GroundHeight(x, z), z)); }
                if (b.Fire && dist < fireDistance)
                { fireDistance = dist; localFire = true; beds["fire"].transform.position = MapSpace.W(new float3(x, world.GroundHeight(x, z), z)); }
                if (!b.Done || !b.Active || b.Type != "power_plant" && b.Type != "motor_works" && b.Type != "steel_mill") continue;
                if (dist >= best) continue; best = dist; localIndustry = true;
                beds["industry"].transform.position = MapSpace.W(new float3(x, world.GroundHeight(x, z) + .10f, z));
            }
        }

        // engine clip per unit type index (null: no engine); filled on first use of each index
        string[] engineClipByType = new string[0];
        bool[] engineClipKnown = new bool[0];

        string EngineClipOf(UnitStore units, int typeIndex)
        {
            if (typeIndex < 0) return EngineClip(units.Types.Name(typeIndex));
            if (typeIndex >= engineClipKnown.Length)
            {
                int n = Math.Max(typeIndex + 1, engineClipKnown.Length * 2);
                Array.Resize(ref engineClipByType, n); Array.Resize(ref engineClipKnown, n);
            }
            if (!engineClipKnown[typeIndex]) { engineClipByType[typeIndex] = EngineClip(units.Types.Name(typeIndex)); engineClipKnown[typeIndex] = true; }
            return engineClipByType[typeIndex];
        }

        static string EngineClip(string type)
        {
            switch (type)
            {
                case "tank": case "autonomous_tank": case "mech_infantry": case "exo_infantry": case "sp_artillery": return "tank";
                case "armored_car": case "scout_buggy": case "technical": case "field_gun": case "missile_battery": case "air_defense": return "truck";
                case "fighter": case "bomber": case "jet_fighter": return "jet";
                case "helicopter": return "rotor";
                case "recon_drone": case "oneway_drone": case "repair_drone": return "drone";
                default: return null;
            }
        }

        public void Dispose() { if (previousListener != null) previousListener.enabled = true; if (root != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(root); else UnityEngine.Object.DestroyImmediate(root); } }   // fb/music: edit-mode tests too
    }
}
