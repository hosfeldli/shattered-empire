using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Forest fires (feedback 2026-12-18 R1 / R6; server/sim/wildfire.js). The server sends the burning hexes ('fb', blaze
    /// 1..3); the ground under them glows with embers and turns to ash (Terrain.shader, GroundField _SE_FireTex) and this
    /// draws the fire itself from the shared GPU particle rings:
    ///   near the view   tall flame tongues licking up through the canopy, a low burning bed, ember sparks lifted on the
    ///                   wind, a heat shimmer (Distortion) over the strongest hexes and up to <see cref="FireLightCount"/>
    ///                   pooled point lights flickering on the brightest fires (High / Ultra effects only);
    ///   everywhere      a tall, dark smoke column leaning downwind from every burning hex, round-robin so a big fire
    ///                   never floods the smoke ring.
    /// Bounded per emission tick (<see cref="FireTick"/>): at most <see cref="FireFlameBudget"/> flame and
    /// <see cref="FireSmokeBudget"/> smoke emissions however large the fire. No allocation after the burning list grows.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const float FireTick = .08f;
        const int FireFlameBudget = 90, FireSmokeBudget = 14, FireLightCount = 4;
        float3[] firePos = new float3[64];
        float[] fireLevel = new float[64];
        int fireCount, fireRevision = int.MinValue, fireSmokeCursor, fireFlameCursor;
        float fireClock;
        readonly Light[] fireLights = new Light[FireLightCount];
        GameObject fireLightRoot;

        /// <summary>Burning hexes for the frame (battlefield 'fb'); cheap when the revision has not moved.</summary>
        public void SetWildfire(TileValue[] burning, int revision, HexGrid grid)
        {
            if (revision == fireRevision) return;
            fireRevision = revision;
            fireCount = 0;
            if (burning == null || grid == null || burning.Length == 0) return;
            if (firePos.Length < burning.Length)
            {
                int n = firePos.Length;
                while (n < burning.Length) n *= 2;
                firePos = new float3[n]; fireLevel = new float[n];
            }
            foreach (var b in burning)
            {
                if (b.Tile < 0 || b.Tile >= grid.N) continue;
                firePos[fireCount] = new float3(grid.CenterX(b.Tile), 0, grid.CenterZ(b.Tile));
                fireLevel[fireCount] = math.saturate(b.Value / 3f);
                fireCount++;
            }
        }

        void UpdateWildfire(float dt)
        {
            fireClock += dt;
            if (fireCount == 0 || PerfFlags.OffWildfire) { if (fireLightRoot != null) for (int i = 0; i < FireLightCount; i++) fireLights[i].enabled = false; return; }
            if (fireClock < FireTick) { FlickerFireLights(); return; }
            fireClock = 0;
            float reach = math.max(6f, ViewDistance * 1.25f);
            // smoke: round-robin over every burning hex, a few columns' worth per tick
            int smoke = math.min(fireCount, FireSmokeBudget);
            for (int k = 0; k < smoke; k++)
            {
                int i = fireSmokeCursor++ % fireCount;
                FireSmoke(firePos[i], fireLevel[i]);
            }
            // flames, embers, shimmer and light: the hexes near the view, round-robin under the budget
            int budget = (int)(FireFlameBudget * math.max(.35f, Intensity)), lights = 0, checkedN = 0;
            while (budget > 0 && checkedN < fireCount)
            {
                int i = fireFlameCursor++ % fireCount;
                checkedN++;
                var p = firePos[i];
                float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d = math.sqrt(dx * dx + dz * dz);
                if (d > reach) continue;
                p.y = GroundOr(p);
                budget -= ForestFlames(p, fireLevel[i], d < ViewDistance * .6f);
                if (lights < FireLightCount && fireLevel[i] > .6f && d < ViewDistance * .8f && Intensity >= .7f) PlaceFireLight(lights++, p, fireLevel[i]);
            }
            if (fireLightRoot != null) for (int i = lights; i < FireLightCount; i++) fireLights[i].enabled = false;
        }

        /// <summary>One hex of burning forest for one tick: returns how many particles it spent.</summary>
        int ForestFlames(float3 p, float level, bool close)
        {
            int spent = 0;
            int tongues = 1 + (int)(level * 2.5f * Intensity);
            for (int k = 0; k < tongues; k++)
            {
                float a = R() * 6.283f, r = .78f * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, 0, p.z + math.sin(a) * r);
                at.y = GroundAt != null ? GroundAt(at.x, at.z) : p.y;
                // 2026-12-19 (verification: flames read as rows of identical cones): sizes vary widely, tongues lean with
                // the wind, a smaller lick flickers beside most of them, and at a strong blaze the fire runs up into the crowns
                float s = (.08f + R() * R() * .30f) * (.55f + .45f * level);
                var lean = new float3(Wind.x * (.05f + R() * .06f), .16f + R() * .16f, Wind.z * (.05f + R() * .06f));
                EmitFlipbook(at + new float3(0, s * .2f, 0), lean, s, s * (.3f + R() * .5f), .35f + R() * .45f,
                    FlameCore, FlameHot, .85f, .4f, .6f, .05f);
                spent++;
                if (R() < .6f)
                {
                    float s2 = s * (.4f + R() * .35f);
                    EmitFlipbook(at + new float3((R() - .5f) * s, s2 * .2f, (R() - .5f) * s), lean * 1.3f, s2, s2 * .4f, .22f + R() * .25f,
                        FlameHot, FlameDeep, .8f, .45f, .5f, .08f);
                    spent++;
                }
                if (level > .45f && R() < level * .7f)
                {
                    // a crown fire: flames among the branches, above the trunks
                    float sc = (.07f + R() * .10f) * level;
                    EmitFlipbook(at + new float3(0, .22f + R() * .28f, 0), lean * .8f, sc, sc * .6f, .25f + R() * .3f,
                        FlameCore, FlameHot, .75f, .4f, .5f, .05f);
                    spent++;
                }
                Emit(at + new float3(0, .02f, 0), new float3(Wind.x * .02f, .03f, Wind.z * .02f), s * .9f, s * .3f, .35f + R() * .2f, FlameHot, FlameDeep, .45f, true, 1.4f, .8f, .01f);
                spent++;
            }
            if (close)
            {
                // embers lifted on the hot air and blown downwind
                if (R() < .7f * level)
                {
                    var v = new float3(Wind.x * .35f + (R() - .5f) * .3f, .5f + R() * .6f, Wind.z * .35f + (R() - .5f) * .3f);
                    Emit(p + new float3((R() - .5f) * 1.2f, .25f + R() * .3f, (R() - .5f) * 1.2f), v, .006f, 0, 1.2f + R() * 1.4f,
                        new float3(1f, .7f, .25f), new float3(.9f, .25f, .05f), 1f, true, 2.5f, .5f, .15f, Streak, default, true);
                    spent++;
                }
                // close by, a wisp of dark smoke straight off the burning crowns (the tall columns are FireSmoke)
                if (R() < .3f * level)
                {
                    var at = p + new float3((R() - .5f) * 1f, .35f + R() * .25f, (R() - .5f) * 1f);
                    Emit(at, Wind * .12f + new float3(0, .22f + R() * .1f, 0), .12f + R() * .08f, .5f + R() * .4f, 2.5f + R() * 1.5f,
                        new float3(.16f, .13f, .11f), new float3(.33f, .32f, .31f), .32f, false, 0, .4f, .1f);
                    spent++;
                }
                // heat shimmer over the strongest hexes
                if (level > .65f && R() < .12f) Distortion(p + new float3(0, .4f, 0), .7f, .6f, .35f * level);
            }
            return spent;
        }

        // a tall, dark column of smoke leaning downwind (shared look with the battle smoke, but heavier)
        void FireSmoke(float3 p, float level)
        {
            if (R() > .35f + .65f * level) return;
            p.y = GroundOr(p);
            float g = R() * .06f;
            var at = p + new float3((R() - .5f) * 1.1f, .45f + R() * .2f, (R() - .5f) * 1.1f);
            // R6: the column's foot is lit from below by the fire (a warm, dark brown), cooling to grey as it rises
            Emit(at, Wind * (.18f + R() * .1f) + new float3(0, .38f + R() * .2f * level, 0), .35f + .25f * level, 1.6f + level * 1.4f, 6f + R() * 4f,
                new float3(.30f + g, .17f + g, .09f + g), new float3(.40f + g, .39f + g, .37f + g), .30f + .18f * level, false, 0, .35f, .14f);
        }

        void PlaceFireLight(int slot, float3 p, float level)
        {
            if (fireLightRoot == null)
            {
                fireLightRoot = new GameObject("Pooled wildfire lights");
                for (int i = 0; i < FireLightCount; i++)
                {
                    var child = new GameObject("Wildfire light " + i); child.transform.SetParent(fireLightRoot.transform);
                    var light = child.AddComponent<Light>(); light.type = LightType.Point; light.shadows = LightShadows.None;
                    light.color = new Color(1f, .52f, .2f); light.enabled = false; fireLights[i] = light;
                }
            }
            var l = fireLights[slot];
            l.transform.position = MapSpace.W(p + new float3(0, .35f, 0));
            // 2026-12-19: softer and tighter (was range to 3.8 at intensity to 2.4: a flat orange wash over the burning ground)
            l.range = 1.5f + level * 1.0f;
            l.intensity = .45f + level * .65f;
            l.enabled = true;
        }

        void FlickerFireLights()
        {
            if (fireLightRoot == null) return;
            for (int i = 0; i < FireLightCount; i++)
                if (fireLights[i].enabled) fireLights[i].intensity = math.clamp(fireLights[i].intensity * (.9f + R() * .2f), .35f, 1.3f);
        }

        void ClearWildfire()
        {
            fireCount = 0; fireRevision = int.MinValue;
            if (fireLightRoot != null) for (int i = 0; i < FireLightCount; i++) fireLights[i].enabled = false;
        }

        void DisposeWildfire() { if (fireLightRoot != null) Object.Destroy(fireLightRoot); }
    }
}
