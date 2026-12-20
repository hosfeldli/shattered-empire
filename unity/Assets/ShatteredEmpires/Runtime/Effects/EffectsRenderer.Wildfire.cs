using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Forest fires (feedback 2026-12-18 R1 / R6; server/sim/wildfire.js). The server sends the burning hexes ('fb', blaze
    /// 1..3); the ground under them turns to char and ash with embers glowing in its cracks (Terrain.shader, GroundField
    /// _SE_FireTex) and this draws the fire itself from the shared GPU particle rings:
    ///   near the view   layered flame tongues licking up through the canopy (a flipbook body that deepens to dark red at its
    ///                   tips, a white-hot core at its root, smaller licks beside it), crown fire in a strong blaze, a few
    ///                   glowing coals at the roots, sparks and embers lifted on the hot air and blown downwind, thick dark
    ///                   smoke boiling off the burning crowns, a heat shimmer (Distortion) over the strongest hexes and up to
    ///                   <see cref="FireLightCount"/> small pooled point lights flickering on the brightest fires (High /
    ///                   Ultra effects only);
    ///   everywhere      a dark smoke column leaning downwind from every burning hex, dark and thick at its foot, greying and
    ///                   thinning as it rises and drifts; round-robin so a big fire never floods the smoke ring, and thinner
    ///                   and sparser as the camera pulls out, so a large fire never hides the map at strategic zoom;
    ///   after the fire  smouldering ground (GroundField.SmoulderTiles, for a couple of minutes after a hex burns out): faint
    ///                   grey wisps and ember glints near the view.
    /// 2026-12-19 (visfix): the low flame-bed glow puffs are gone (with the terrain's crack glow they laid a flat orange wash
    /// over the burning ground); the coals that replace them are a few pixels each.
    /// Bounded per emission tick (<see cref="FireTick"/>): at most <see cref="FireFlameBudget"/> flame,
    /// <see cref="FireSmokeBudget"/> smoke and <see cref="SmoulderBudget"/> smoulder emissions however large the fire. No
    /// allocation after the burning list grows.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const float FireTick = .08f;
        const int FireFlameBudget = 130, FireSmokeBudget = 5, FireLightCount = 4, SmoulderBudget = 8;
        float3[] firePos = new float3[64];
        float[] fireLevel = new float[64];
        int fireCount, fireRevision = int.MinValue, fireSmokeCursor, fireFlameCursor, smoulderCursor;
        float fireClock;
        readonly Light[] fireLights = new Light[FireLightCount];
        GameObject fireLightRoot;
        List<int> smoulderTiles;
        float[] smoulderLevel;
        HexGrid smoulderGrid;
        static readonly float3 SmokeFoot = new float3(.085f, .075f, .068f), SmokeTop = new float3(.40f, .39f, .38f);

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

        /// <summary>Smouldering ground (GroundField): the hexes and their glow 0..1 by tile; held by reference, read each tick.</summary>
        public void SetSmoulder(List<int> tiles, float[] level, HexGrid grid) { smoulderTiles = tiles; smoulderLevel = level; smoulderGrid = grid; }

        /// <summary>0 at battle and operational zoom, 1 far out: smoke thins and grows sparse as the camera pulls back.</summary>
        float FireFar => math.saturate((ViewDistance - 22f) / 70f);

        void UpdateWildfire(float dt)
        {
            fireClock += dt;
            bool smoulder = smoulderTiles != null && smoulderTiles.Count > 0;
            if ((fireCount == 0 && !smoulder) || PerfFlags.OffWildfire) { if (fireLightRoot != null) for (int i = 0; i < FireLightCount; i++) fireLights[i].enabled = false; return; }
            if (fireClock < FireTick) { FlickerFireLights(); return; }
            fireClock = 0;
            if (smoulder) Smoulder();
            if (fireCount == 0) { if (fireLightRoot != null) for (int i = 0; i < FireLightCount; i++) fireLights[i].enabled = false; return; }
            float reach = math.max(6f, ViewDistance * 1.25f), far = FireFar;
            // smoke: round-robin over every burning hex, a few columns' worth per tick (half as many far out)
            int smoke = math.min(fireCount, (int)(FireSmokeBudget * (1f - .5f * far)));
            for (int k = 0; k < smoke; k++)
            {
                int i = fireSmokeCursor++ % fireCount;
                FireSmoke(firePos[i], fireLevel[i], far);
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
        readonly float4[] treeBuf = new float4[16];

        int ForestFlames(float3 p, float level, bool close)
        {
            int spent = 0;
            // flame2 pass 2 (burning trees read as confetti: small tongues floating in front of black trees): a burning tree
            // burns as one. Its crown carries big flames licking up out of the canopy and above it, its trunk burns at the
            // foot, and the ground between the trees burns low, so a burning stand reads as a wall of fire. The trees come
            // from the terrain's built instances (TerrainRenderer.TreeCrowns); a hex without them keeps the old tongues.
            int trees = TreesNear != null ? TreesNear(p.x, p.z, .8f, treeBuf) : 0;
            if (trees > 0)
            {
                int lit = math.min(trees, 1 + (int)(level * 3.5f * math.max(.5f, Intensity)));
                for (int k = 0; k < lit; k++)
                {
                    var t = treeBuf[(int)(R() * trees) % trees];
                    float h = math.clamp(t.z, .15f, 1.6f), cr = math.clamp(t.w, .04f, .5f);
                    float gy = GroundAt != null ? GroundAt(t.x, t.y) : p.y;
                    var lean = new float3(Wind.x * (.05f + R() * .06f), .14f + R() * .14f, Wind.z * (.05f + R() * .06f));
                    float body = .55f + .45f * level;
                    // the crown fire: one to two big tongues in the canopy, their tops licking up past it
                    int crown = level > .5f ? 2 : 1;
                    for (int c = 0; c < crown; c++)
                    {
                        float a = R() * 6.283f, rr = cr * .55f * math.sqrt(R());
                        var at = new float3(t.x + math.cos(a) * rr, gy + h * (.32f + R() * .36f), t.y + math.sin(a) * rr);
                        float s = h * (.26f + R() * .2f) * body;
                        EmitFlipbook(at, lean, s, s * (.2f + R() * .25f), .6f + R() * .5f, FlameHot, FlameDeep, .9f, .45f, .6f, .05f);
                        spent++;
                    }
                    // the white-hot heart of the crown fire, smaller and lower
                    if (close || R() < .5f)
                    {
                        var at = new float3(t.x + (R() - .5f) * cr * .4f, gy + h * (.3f + R() * .2f), t.y + (R() - .5f) * cr * .4f);
                        float s = h * (.14f + R() * .08f) * body;
                        EmitFlipbook(at, lean * .7f, s, s * .15f, .3f + R() * .2f, FlameCore, FlameHot, .95f, .9f, .6f, .03f);
                        spent++;
                    }
                    // the foot of the tree: the trunk and the litter round it burning
                    if (R() < .7f)
                    {
                        float a = R() * 6.283f, rr = cr * (.2f + R() * .5f);
                        var at = new float3(t.x + math.cos(a) * rr, gy, t.y + math.sin(a) * rr);
                        float s = h * (.14f + R() * .12f) * body;
                        EmitFlipbook(at, lean * .8f, s, s * .3f, .45f + R() * .4f, FlameHot, FlameDeep, .85f, .5f, .5f, .06f);
                        spent++;
                    }
                }
            }
            int tongues = trees > 0 ? (R() < level ? 1 : 0) : 1 + (int)(level * 2.5f * Intensity);
            for (int k = 0; k < tongues; k++)
            {
                float a = R() * 6.283f, r = .78f * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, 0, p.z + math.sin(a) * r);
                at.y = GroundAt != null ? GroundAt(at.x, at.z) : p.y;
                // sizes vary widely, tongues lean with the wind; the body runs from orange to a deep red at its tips (the
                // flipbook's heat ramp) and a smaller white-hot core burns at its root
                float s = (.08f + R() * R() * .22f) * (.55f + .45f * level);   // visfix follow-up: no tall single tongues close up
                var lean = new float3(Wind.x * (.05f + R() * .06f), .16f + R() * .16f, Wind.z * (.05f + R() * .06f));
                EmitFlipbook(at + new float3(0, s * .2f, 0), lean, s, s * (.15f + R() * .3f), .35f + R() * .45f,
                    FlameHot, FlameDeep, .85f, .4f, .6f, .05f);
                EmitFlipbook(at + new float3(0, s * .08f, 0), lean * .6f, s * .45f, s * .12f, .18f + R() * .14f,
                    FlameCore, FlameHot, .9f, .9f, .6f, .03f);
                spent += 2;
                if (R() < .5f)
                {
                    float s2 = s * (.4f + R() * .35f);
                    EmitFlipbook(at + new float3((R() - .5f) * s, s2 * .2f, (R() - .5f) * s), lean * 1.3f, s2, s2 * .4f, .22f + R() * .25f,
                        FlameHot, FlameDeep, .8f, .45f, .5f, .08f);
                    spent++;
                }
                if (level > .45f && R() < level * .7f)
                {
                    // a crown fire: flames among the branches, above the trunks
                    float sc = (.07f + R() * .12f) * level;
                    EmitFlipbook(at + new float3(0, .22f + R() * .3f, 0), lean * .8f, sc, sc * .6f, .25f + R() * .3f,
                        FlameCore, FlameDeep, .8f, .5f, .5f, .05f);
                    spent++;
                }
                // a glowing coal or two at the root: a few pixels, not a glow disc (the old bed puffs washed the ground orange)
                if (close && R() < .45f)
                {
                    Emit(at + new float3((R() - .5f) * .1f, .006f, (R() - .5f) * .1f), new float3(0, .01f, 0), .010f + R() * .010f, 0, .5f + R() * .6f,
                        new float3(1f, .55f, .16f), new float3(.55f, .1f, .02f), .75f, true, 1.2f, 2f, 0);
                    spent++;
                }
            }
            if (close)
            {
                // sparks and embers lifted on the hot air and blown downwind
                int sparks = R() < level ? 2 : 1;
                for (int k = 0; k < sparks; k++)
                {
                    if (R() > .75f * level) continue;
                    var v = new float3(Wind.x * .35f + (R() - .5f) * .3f, .5f + R() * .7f, Wind.z * .35f + (R() - .5f) * .3f);
                    Emit(p + new float3((R() - .5f) * 1.2f, .2f + R() * .35f, (R() - .5f) * 1.2f), v, .005f + R() * .003f, 0, 1.2f + R() * 1.6f,
                        new float3(1f, .72f, .28f), new float3(.9f, .25f, .05f), 1f, true, 2.5f, .5f, .15f, Streak, default, true);
                    spent++;
                }
                // thick, dark smoke boiling straight off the burning crowns (the tall columns are FireSmoke)
                if (level > .6f && R() < .15f * level)
                {
                    var at = p + new float3((R() - .5f) * 1f, .3f + R() * .25f, (R() - .5f) * 1f);
                    Emit(at, Wind * .14f + new float3(0, .2f + R() * .1f, 0), .13f + R() * .08f, .45f + R() * .35f, 2.4f + R() * 1.4f,
                        SmokeFoot, new float3(.30f, .29f, .28f), .42f * (1f - .6f * FireFar), false, 0, .4f, .1f);
                    spent++;
                }
                // heat shimmer over the strongest hexes
                if (level > .65f && R() < .12f) Distortion(p + new float3(0, .4f, 0), .7f, .6f, .35f * level);
            }
            return spent;
        }

        // a smoke column leaning downwind: dark and thick at its foot, greying and thinning as it rises and drifts. Far out it
        // is fainter (far 0..1): the column still marks the fire without a blanket over half the map
        void FireSmoke(float3 p, float level, float far)
        {
            // far out (verification 2026-12-19: a wide fire's columns merged into one black disc at strategic zoom) only one
            // hex in four or so sends a column, paler, fainter and shorter-lived: a grey plume over the fire, not a blanket
            // user 2026-12-19 (the smoke covered too much of the view): a column only where the front is blazing; a hex
            // burning down sends at most a faint, thin wisp; the columns are narrow, short-lived and capped per tick
            p.y = GroundOr(p);
            float g = R() * .05f;
            if (level < .45f)
            {
                if (far > .5f || R() > .25f) return;
                var w = p + new float3((R() - .5f) * .8f, .15f, (R() - .5f) * .8f);
                Emit(w, Wind * .12f + new float3(0, .18f, 0), .08f, .18f, 2f + R(), new float3(.26f, .25f, .24f), SmokeTop, .12f, false, 0, .5f, .05f);
                return;
            }
            if (R() > (.4f + .6f * level) * math.lerp(1f, .35f, far)) return;
            var at = p + new float3((R() - .5f) * .45f, .4f + R() * .15f, (R() - .5f) * .45f);
            float alpha = (.30f + .12f * level) * math.lerp(1f, .3f, far);
            var foot = math.lerp(SmokeFoot, new float3(.30f, .29f, .28f), far);
            Emit(at, Wind * (.16f + R() * .08f) + new float3(0, .5f + R() * .2f * level, 0), .16f + .10f * level, (.45f + level * .45f) * math.lerp(1f, .8f, far),
                (3.2f + R() * 2f) * math.lerp(1f, .7f, far), foot + g, SmokeTop + g, alpha, false, 0, .3f, .12f);
        }

        // ground that burnt out a moment ago: faint wisps and ember glints, near the view only
        void Smoulder()
        {
            if (ViewDistance > 30f || smoulderGrid == null) return;
            int n = smoulderTiles.Count, spend = math.min(n, SmoulderBudget);
            float reach = math.max(5f, ViewDistance * 1.1f);
            for (int k = 0; k < spend; k++)
            {
                int t = smoulderTiles[smoulderCursor++ % n];
                if (t < 0 || t >= smoulderGrid.N || smoulderLevel == null || t >= smoulderLevel.Length) continue;
                float s = smoulderLevel[t];
                if (s <= 0f) continue;
                var p = new float3(smoulderGrid.CenterX(t), 0, smoulderGrid.CenterZ(t));
                float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                if (dx * dx + dz * dz > reach * reach) continue;
                var at = p + new float3((R() - .5f) * 1.3f, 0, (R() - .5f) * 1.3f);
                at.y = GroundOr(at);
                if (R() < .35f * s)
                {
                    float g = R() * .05f;
                    Emit(at + new float3(0, .03f, 0), Wind * .07f + new float3(0, .1f + R() * .06f, 0), .05f + R() * .03f, .22f + R() * .15f, 2.5f + R() * 1.5f,
                        new float3(.24f + g, .23f + g, .22f + g), new float3(.46f, .45f, .43f), .14f * s, false, 0, .6f, .04f);
                }
                if (R() < .12f * s)   // a rare tiny glint, mostly hidden in the ash
                    Emit(at + new float3(0, .005f, 0), new float3(0, .008f, 0), .007f + R() * .007f, 0, .4f + R() * .5f,
                        new float3(1f, .5f, .13f), new float3(.5f, .09f, .02f), .8f * s, true, 1.4f, 2f, 0);
            }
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
                    light.color = new Color(1f, .5f, .18f); light.enabled = false; fireLights[i] = light;
                }
            }
            var l = fireLights[slot];
            // up among the flames: it lights the tongues' surroundings and the trunks, and only faintly the ground
            l.transform.position = MapSpace.W(p + new float3(0, .5f, 0));
            l.range = 1.1f + level * .7f;   // a local heat light: it lights the trunks, not a red disc on the ground
            l.intensity = .28f + level * .37f;
            l.enabled = true;
        }

        void FlickerFireLights()
        {
            if (fireLightRoot == null) return;
            for (int i = 0; i < FireLightCount; i++)
                if (fireLights[i].enabled) fireLights[i].intensity = math.clamp(fireLights[i].intensity * (.9f + R() * .2f), .2f, .75f);
        }

        void ClearWildfire()
        {
            fireCount = 0; fireRevision = int.MinValue;
            if (fireLightRoot != null) for (int i = 0; i < FireLightCount; i++) fireLights[i].enabled = false;
        }

        void DisposeWildfire() { if (fireLightRoot != null) Object.Destroy(fireLightRoot); }
    }
}
