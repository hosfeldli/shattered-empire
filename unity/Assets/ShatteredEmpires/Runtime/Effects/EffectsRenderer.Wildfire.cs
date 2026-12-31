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
        const int FireFlameBudget = 130, FireSmokeBudget = 5, FireLightCount = 14, SmoulderBudget = 8, MaxFireGlow = 160;
        float3[] firePos = new float3[64];
        float[] fireLevel = new float[64];
        int fireCount, fireRevision = int.MinValue, fireSmokeCursor, fireFlameCursor, smoulderCursor;
        float fireClock;
        // lighting pass (2026-12-22): the burning hexes nearest the view each carry a flickering heat light among the
        // flames (EffectsRenderer.Lights.cs candidates: they light the trunks, the canopies round them and the ground),
        // chosen every tick by distance so the lights stay put instead of hopping round the fire with the flame cursor
        readonly float4[] fireLightAt = new float4[FireLightCount];   // xyz map position, w blaze 0..1
        readonly float[] fireLightD2 = new float[FireLightCount];
        int fireLightCount;
        // and the ground under each burning hex near the view glows (SE/GroundGlow, additive, flickering in the shader)
        InstanceBatch fireGlow;
        Material fireGlowMaterial;
        Texture2D fireGlowTexture;
        bool fireGlowTried;
        List<int> smoulderTiles;
        float[] smoulderLevel;
        HexGrid smoulderGrid;
        static readonly float3 SmokeFoot = new float3(.085f, .075f, .068f), SmokeTop = new float3(.40f, .39f, .38f);
        // fixall (2026-12-26, "wildfire reads as separate per-tree flames"): the fire front. A burning hex beside forest that
        // has not burnt yet is on the front: its outer edges carry a line of low ground fire, its trees a taller crown fire and
        // its ground the brighter glow, while the hexes behind the front burn lower. Each cluster of burning hexes also sends
        // up one tall smoke column (a plume) that reads from the operational and strategic zooms. Worked out when the burning
        // set changes; no allocation after the arrays grow.
        int[] fireTile = new int[64];
        byte[] fireEdges = new byte[64];
        byte[] fireFuel = new byte[64];   // fb/firelook: which of those edges face standing trees (the front runs on; the rest die down)
        float2[] fireOut = new float2[64];
        readonly Dictionary<int, int> fireIndex = new Dictionary<int, int>(256);
        HexGrid fireGrid;
        const int MaxPlumes = 8;
        const float PlumeCell = 6f;
        readonly float4[] plumeAt = new float4[MaxPlumes];   // x, z the cluster's blaze-weighted centre; y its radius; w its weight (hexes x blaze)
        readonly float4[] plumeSum = new float4[MaxPlumes];
        int plumeCount;

        /// <summary>Burning hexes for the frame (battlefield 'fb'); cheap when the revision has not moved.</summary>
        public void SetWildfire(TileValue[] burning, int revision, HexGrid grid)
        {
            if (revision == fireRevision) return;
            fireRevision = revision;
            fireCount = 0;
            if (burning == null || grid == null || burning.Length == 0) { ObserveFireField(grid); return; }   // fb/firelook checkpoint 2b: the arrival field (FireFront.cs)
            if (firePos.Length < burning.Length)
            {
                int n = firePos.Length;
                while (n < burning.Length) n *= 2;
                firePos = new float3[n]; fireLevel = new float[n];
                fireTile = new int[n]; fireEdges = new byte[n]; fireOut = new float2[n]; fireFuel = new byte[n];
            }
            foreach (var b in burning)
            {
                if (b.Tile < 0 || b.Tile >= grid.N) continue;
                firePos[fireCount] = new float3(grid.CenterX(b.Tile), 0, grid.CenterZ(b.Tile));
                fireLevel[fireCount] = math.saturate(b.Value / 3f);
                fireTile[fireCount] = b.Tile;
                fireCount++;
            }
            FireFront(grid);
            ObserveFireField(grid);   // fb/firelook checkpoint 2b
        }

        /// <summary>Which edges of each burning hex face forest still to burn (the front), and the smoke plumes' clusters.</summary>
        void FireFront(HexGrid grid)
        {
            fireGrid = grid;
            fireIndex.Clear();
            for (int i = 0; i < fireCount; i++) fireIndex[fireTile[i]] = i;
            for (int i = 0; i < fireCount; i++)
            {
                int t = fireTile[i], edges = 0, fuel = 0;
                float ox = 0f, oz = 0f;
                for (int d = 0; d < 6; d++)
                {
                    int n = grid.Neighbor(t, d);
                    if (n < 0 || fireIndex.ContainsKey(n)) continue;
                    // ground that burnt a moment ago is behind the fire, not ahead of it
                    if (smoulderLevel != null && n < smoulderLevel.Length && smoulderLevel[n] > 0f) continue;
                    if (HexAsh != null && HexAsh(n) >= .3f) continue;   // fb/firelook: nor is ground that burnt out (its smoulder over)
                    edges |= 1 << d;
                    // fb/firelook: does the fire have trees to take there?
                    if (TreesNear == null || TreesNear(grid.CenterX(n), grid.CenterZ(n), .9f, treeBuf) > 0) fuel |= 1 << d;
                    ox += grid.DxWrap(grid.CenterX(t), grid.CenterX(n)); oz += grid.CenterZ(n) - grid.CenterZ(t);
                }
                fireEdges[i] = (byte)edges; fireFuel[i] = (byte)fuel;
                float l = math.sqrt(ox * ox + oz * oz);
                fireOut[i] = l > 1e-3f ? new float2(ox / l, oz / l) : float2.zero;
            }
            // the plumes: burning hexes gathered round anchors PlumeCell apart (a far one joins the nearest when all are taken)
            plumeCount = 0;
            for (int i = 0; i < fireCount; i++)
            {
                float w = .3f + fireLevel[i];
                var p = firePos[i];
                int best = -1; float bestD = float.MaxValue;
                for (int j = 0; j < plumeCount; j++)
                {
                    float dx = grid.DxWrap(plumeAt[j].x, p.x), dz = p.z - plumeAt[j].z, d2 = dx * dx + dz * dz;
                    if (d2 < bestD) { bestD = d2; best = j; }
                }
                if ((best < 0 || bestD > PlumeCell * PlumeCell) && plumeCount < MaxPlumes)
                {
                    best = plumeCount++;
                    plumeAt[best] = new float4(p.x, 0, p.z, 0); plumeSum[best] = float4.zero;
                }
                float ax = plumeAt[best].x + grid.DxWrap(plumeAt[best].x, p.x);   // the hex's image nearest the anchor
                plumeSum[best] += new float4(ax * w, p.z * w, w, 1f);
            }
            for (int j = 0; j < plumeCount; j++)
            {
                var s = plumeSum[j];
                plumeAt[j] = new float4(s.x / s.z, math.min(2.2f, .55f * math.sqrt(s.w)), s.y / s.z, s.z);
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
            if ((fireCount == 0 && !smoulder) || PerfFlags.OffWildfire) { fireLightCount = 0; return; }
            if (fireClock < FireTick) return;
            fireClock = 0;
            LateCrowns();   // fb/treepass: the trees left standing in a hex that has just burnt out (EffectsRenderer.TreeFires.cs)
            if (smoulder) Smoulder();
            if (fireCount == 0) { fireLightCount = 0; return; }
            ChooseFireLights();
            float reach = math.max(6f, ViewDistance * 1.25f), far = FireFar;
            // smoke: round-robin over every burning hex, a few columns' worth per tick (half as many far out)
            int smoke = math.min(fireCount, (int)(FireSmokeBudget * (1f - .5f * far)));
            for (int k = 0; k < smoke; k++)
            {
                int i = fireSmokeCursor++ % fireCount;
                FireSmoke(firePos[i], fireLevel[i], far);
            }
            // flames, embers, shimmer and light: the hexes near the view, round-robin under the budget
            int budget = (int)(ForestFlameBudget * math.max(.35f, Intensity)), checkedN = 0;   // fb/flames: EffectsRenderer.Flames.cs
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
                bool front = fireEdges[i] != 0, near = d < ViewDistance * .6f;
                // fb/firelook: far out a hex is one big flame card and a few big wind-blown embers (EffectsRenderer.FireFar.cs)
                // fb/firelook: persistent flame bodies at every zoom, not particle flames (EffectsRenderer.FireBodies.cs)
                if (BodiesOn) { budget -= ForestBodies(i, p, front ? fireLevel[i] : fireLevel[i] * .55f, front, near); continue; }
                if (FarFireOn) { budget -= FarFire(i, p, fireLevel[i], front); continue; }
                // behind the front the stand burns lower (the mass of the fire is its leading edge)
                budget -= ForestFlames(p, front ? fireLevel[i] : fireLevel[i] * .55f, near, front);
                if (front && FlameLook) budget -= FrontFire(i, p, near);
            }
            FirePlumes();
        }

        /// <summary>The front's ground fire: low, wide flame along a burning hex's outer edges, leaning out over the forest it
        /// is about to take. Returns the particles spent.</summary>
        int FrontFire(int i, float3 p, bool close)
        {
            int edges = fireEdges[i], spent = 0, t = fireTile[i];
            float level = fireLevel[i];
            int n = level > .6f ? 3 : 2;
            for (int k = 0; k < n; k++)
            {
                // a random outer edge (the hex is about 1 across its flats: the edge's middle is .87 from its centre)
                int d = (int)(R() * 6f) % 6;
                for (int s = 0; s < 6 && (edges & (1 << d)) == 0; s++) d = (d + 1) % 6;
                int nb = fireGrid.Neighbor(t, d);
                if (nb < 0) continue;
                float ex = fireGrid.DxWrap(fireGrid.CenterX(t), fireGrid.CenterX(nb)), ez = fireGrid.CenterZ(nb) - fireGrid.CenterZ(t);
                float el = math.max(1e-3f, math.sqrt(ex * ex + ez * ez));
                ex /= el; ez /= el;
                float along = (R() - .5f) * 1.05f, inset = .72f + R() * .2f;
                var at = new float3(p.x + ex * inset - ez * along, 0, p.z + ez * inset + ex * along);
                at.y = GroundOr(at);
                float sz = (.13f + R() * .1f) * (.6f + .4f * level);
                var lean = new float3(ex * .05f + Wind.x * .05f, .1f + R() * .08f, ez * .05f + Wind.z * .05f);
                spent += FlameVolume(at, sz, level, lean, .45f + R() * .35f, close);
            }
            return spent;
        }

        /// <summary>One tall smoke column per cluster of burning hexes, rising and leaning downwind: dark at its foot, grey and
        /// wide where it spreads. It carries the fire out to the strategic zoom, where the per-hex columns thin out; close up
        /// (where the camera is inside it) it gives way to them.</summary>
        void FirePlumes()
        {
            float show = math.saturate((ViewDistance - 6f) / 8f);
            if (show <= 0f || plumeCount == 0) return;
            float wide = math.saturate((ViewDistance - 20f) / 60f);
            for (int j = 0; j < plumeCount; j++)
            {
                var c = plumeAt[j];
                if (c.w < 1.2f) continue;   // a hex or two smouldering: the per-hex wisps are enough
                float strength = math.saturate(c.w / 10f);
                if (R() > (.16f + .3f * strength) * show) continue;
                float a = R() * 6.283f, r = c.y * math.sqrt(R());
                var at = new float3(c.x + math.cos(a) * r, 0, c.z + math.sin(a) * r);
                at.y = GroundOr(at) + .5f + R() * .3f;
                float g = R() * .05f, k = 1f + wide * .5f;
                // a narrow, fast-rising column that spreads only high up (a broad dark mass over the fire cost fill and hid the map)
                var v = Wind * (.2f + R() * .08f) + new float3((R() - .5f) * .04f, .65f + .25f * strength + R() * .12f, (R() - .5f) * .04f);
                FireSmoke6(at, v, (.16f + .12f * strength) * k, (.5f + .5f * strength) * k, 6f + R() * 2.5f, SmokeFoot + g, SmokeTop + g,
                    (.16f + .1f * strength) * (.75f + .25f * wide), .15f, .06f, .3f * strength, at.y - .5f);   // fb/firelook: six-way lit
            }
        }

        /// <summary>The <see cref="FireLightCount"/> burning hexes nearest the view focus (within its reach), kept sorted
        /// by distance: O(fires x lights) per tick, no allocation.</summary>
        void ChooseFireLights()
        {
            fireLightCount = 0;
            if (LightBudget == 0 || ViewDistance > 70f) return;   // far out a fire's light is a few pixels: the glow carries it
            float reach = ViewDistance * 1.1f + 3f, reach2 = reach * reach;
            for (int i = 0; i < fireCount; i++)
            {
                if (fireLevel[i] < .3f) continue;
                var p = firePos[i];
                float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d2 = dx * dx + dz * dz;
                if (d2 > reach2 || (fireLightCount == FireLightCount && d2 >= fireLightD2[FireLightCount - 1])) continue;
                int at = math.min(fireLightCount, FireLightCount - 1);
                while (at > 0 && fireLightD2[at - 1] > d2) { if (at < FireLightCount) { fireLightD2[at] = fireLightD2[at - 1]; fireLightAt[at] = fireLightAt[at - 1]; } at--; }
                fireLightD2[at] = d2;
                fireLightAt[at] = new float4(p.x, GroundOr(p), p.z, fireLevel[i]);
                if (fireLightCount < FireLightCount) fireLightCount++;
            }
            PlaceFireLightsOnFront();   // fb/firelook checkpoint 2b (FireFront.cs)
        }

        /// <summary>This frame's fire lights as candidates (EffectsRenderer.Lights.cs FlushLights): up among the flames so
        /// the trunks and the canopy round the hex catch them, flickering on two incommensurate beats per light.</summary>
        void SubmitFireLights()
        {
            if (PerfFlags.OffWildfire) return;
            float t = fxClock;
            for (int i = 0; i < fireLightCount; i++)
            {
                var a = fireLightAt[i];
                float flicker = .82f + .1f * math.sin(t * 11.3f + i * 2.17f) + .08f * math.sin(t * 23.9f + i * 5.3f);
                LightCandidate(a.xyz + new float3(0, .5f, 0), FireColor, (.55f + a.w * .8f) * flicker, 1.8f + a.w * 1f);
            }
        }

        /// <summary>The glowing bed under each burning hex near the view: one additive instanced quad per hex (soft, patchy,
        /// brightest at its heart), strength by the blaze. Fades out with zoom: far out the terrain's ember cracks carry it.</summary>
        void DrawFireGlow(WrapImages images)
        {
            // fb/flames: the batch also carries the heat glow under building, wreck, ground and jet fires (EffectsRenderer.Flames FlameSpot)
            ExpireFlameSpots();
            bool wild = fireCount > 0 && !PerfFlags.OffWildfire, spots = spotCount > 0 && FlameLook;
            if ((!wild && !spots) || PerfFlags.OffFireGlow || ViewDistance > 90f) return;
            if (!fireGlowTried)
            {
                fireGlowTried = true;
                var shader = Resources.Load<Shader>("Shaders/GroundGlow");
                if (shader != null && craterQuad != null)
                {
                    fireGlowTexture = GlowTexture();
                    fireGlowMaterial = new Material(shader) { name = "SE fire glow", enableInstancing = true };
                    fireGlowMaterial.SetTexture("_MainTex", fireGlowTexture);
                    fireGlow = FadingMarks.NewBatch(craterQuad, fireGlowMaterial, MaxFireGlow, false);
                    fireGlow.Buffering = 3;
                }
            }
            if (fireGlow == null) return;
            fireGlow.Clear();
            float reach = ViewDistance * 1.3f + 3f, reach2 = reach * reach;
            float zoomFade = 1f - math.saturate((ViewDistance - 55f) / 35f);
            for (int i = 0; wild && i < fireCount && fireGlow.Count < MaxFireGlow; i++)
            {
                var p = firePos[i];
                float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
                if (viewPeriod > 0f) { float k = viewPeriod * math.round(dx / viewPeriod); dx -= k; p.x -= k; }
                if (dx * dx + dz * dz > reach2) continue;
                float level = fireLevel[i];
                // fixall: the front glows brightest, shifted out toward the forest it is taking; behind it the bed dims to embers
                bool front = fireEdges[i] != 0;
                if (front) { p.x += fireOut[i].x * .2f; p.z += fireOut[i].y * .2f; }
                float size = (1.25f + level * .45f) * (front ? 1.12f : 1f);
                // the flat quad sits on the highest ground under it: at the centre height, faceted terrain rising inside the
                // quad hid the glow there, and many overlapping glows clipped along the same facet lines into long straight edges
                // fixall: laid on the slope (GlowOnGround), not level at the highest point (a level quad on a hillside floated
                // over its downhill side and met the ground in a straight edge)
                // a per-hex seed in the yaw: the shader's flicker and the texture's patches differ from hex to hex
                float yaw = math.frac(math.sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f) * 6.2832f;
                // fb/firelook (user: "there shouldn't be that orange/yellow texture on the ground"): with the fire light map
                // lighting the ground round a fire, the bed is only the small, deep-red ember heart right under the flames
                bool bedOnly = FireMapOn && !PerfFlags.OffBurnFront;
                if (bedOnly) continue;   // fb/firelook: the fire light map lights the ground; the additive bed read as a broad orange wash
                fireGlow.Add(GlowOnGround(p, yaw, size, .035f, bedOnly ? new float4(1f, .24f, .04f, (.12f + level * .22f) * zoomFade * (front ? 1f : .6f))
                                                                     : new float4(1f, .36f, .09f, (.25f + level * .5f) * zoomFade * (front ? 1.15f : .75f))));
            }
            if (spots) AddFlameSpotGlow(reach2);
            fireGlow.Upload();
            fireGlow.DrawImages(images);
        }

        /// <summary>The glow's ember patches: two octaves of value noise (embers and dark ash), a little brighter at the heart; the
        /// round falloff is SE/GroundGlow's own.</summary>
        static Texture2D GlowTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.R8, true, true) { name = "SE fire glow", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new byte[S * S];
            float Hash(int x, int y) => math.frac(math.sin(x * 127.1f + y * 311.7f) * 43758.5453f);
            float Noise(float x, float y)
            {
                int ix = (int)math.floor(x), iy = (int)math.floor(y);
                float fx = x - ix, fy = y - iy;
                fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
                return math.lerp(math.lerp(Hash(ix, iy), Hash(ix + 1, iy), fx), math.lerp(Hash(ix, iy + 1), Hash(ix + 1, iy + 1), fx), fy);
            }
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f;
                    float r = math.sqrt(u * u + v * v);
                    float fall = math.saturate(1f - r);
                    fall = fall * fall * (3f - 2f * fall);
                    float n = Noise(x * .09f, y * .09f) * .65f + Noise(x * .23f + 17f, y * .23f + 5f) * .35f;
                    float patch = math.saturate((n - .25f) * 1.6f);
                    px[y * S + x] = (byte)(255f * math.saturate((.35f + .65f * patch) * (.75f + .25f * fall)));   // the round falloff itself is in the shader
                }
            t.SetPixelData(px, 0);
            t.Apply(true, true);
            return t;
        }

        /// <summary>One hex of burning forest for one tick: returns how many particles it spent.</summary>
        readonly float4[] treeBuf = new float4[16];

        int ForestFlamesLegacy(float3 p, float level, bool close)
        {
            int spent = 0;
            // flame2 pass 2 (burning trees read as confetti: small tongues floating in front of black trees): a burning tree
            // burns as one. Its crown carries big flames licking up out of the canopy and above it, its trunk burns at the
            // foot, and the ground between the trees burns low, so a burning stand reads as a wall of fire. The trees come
            // from the terrain's built instances (TerrainRenderer.TreeCrowns); a hex without them keeps the old tongues.
            int trees = TreesNear != null ? TreesNear(p.x, p.z, .8f, treeBuf) : 0;
            if (trees > 0)
            {
                int lit = math.min(trees, 1 + (int)(level * 2f * math.max(.5f, Intensity)));   // units and effects 2026-12-23 ("not so much fire"): fewer trees aflame at once, so a stand smoulders in patches
                for (int k = 0; k < lit; k++)
                {
                    var t = treeBuf[(int)(R() * trees) % trees];
                    float h = math.clamp(t.z, .15f, 1.6f), cr = math.clamp(t.w, .04f, .5f);
                    float gy = GroundAt != null ? GroundAt(t.x, t.y) : p.y;
                    var lean = new float3(Wind.x * (.05f + R() * .06f), .14f + R() * .14f, Wind.z * (.05f + R() * .06f));
                    float body = .55f + .45f * level;
                    // the crown fire: one to two big tongues in the canopy, their tops licking up past it
                    int crown = level > .85f ? 2 : 1;
                    for (int c = 0; c < crown; c++)
                    {
                        float a = R() * 6.283f, rr = cr * .55f * math.sqrt(R());
                        var at = new float3(t.x + math.cos(a) * rr, gy + h * (.18f + R() * .26f), t.y + math.sin(a) * rr);
                        float s = h * (.15f + R() * .12f) * body;   // low tongues in the canopy, not flames licking high above it
                        EmitFlipbook(at, lean, s, s * (.2f + R() * .25f), .6f + R() * .5f, FlameHot, FlameDeep, .9f, .45f, .6f, .05f);
                        spent++;
                    }
                    // the white-hot heart of the crown fire, smaller and lower
                    if (close && R() < .6f)
                    {
                        var at = new float3(t.x + (R() - .5f) * cr * .4f, gy + h * (.2f + R() * .15f), t.y + (R() - .5f) * cr * .4f);
                        float s = h * (.1f + R() * .06f) * body;
                        EmitFlipbook(at, lean * .7f, s, s * .15f, .3f + R() * .2f, FlameCore, FlameHot, .95f, .9f, .6f, .03f);
                        spent++;
                    }
                    // the foot of the tree: the trunk and the litter round it burning
                    if (R() < .7f)
                    {
                        float a = R() * 6.283f, rr = cr * (.2f + R() * .5f);
                        var at = new float3(t.x + math.cos(a) * rr, gy, t.y + math.sin(a) * rr);
                        float s = h * (.11f + R() * .09f) * body;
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
                float s = (.06f + R() * R() * .14f) * (.55f + .45f * level);   // 2026-12-23: smaller, lower ground fire   // visfix follow-up: no tall single tongues close up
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
                    float sc = (.05f + R() * .08f) * level;
                    EmitFlipbook(at + new float3(0, .14f + R() * .18f, 0), lean * .8f, sc, sc * .6f, .25f + R() * .3f,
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
                    FireSmoke6(at, Wind * .14f + new float3(0, .2f + R() * .1f, 0), .13f + R() * .08f, .45f + R() * .35f, 2.4f + R() * 1.4f,
                        SmokeFoot, new float3(.30f, .29f, .28f), .42f * (1f - .6f * FireFar), .4f, .1f, .8f * level, GroundOr(at));   // fb/firelook: six-way lit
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
                FireSmoke6(w, Wind * .12f + new float3(0, .18f, 0), .08f, .18f, 2f + R(), new float3(.26f, .25f, .24f), SmokeTop, .12f, .5f, .05f, .2f, p.y);   // fb/firelook
                return;
            }
            if (R() > (.4f + .6f * level) * math.lerp(1f, .35f, far)) return;
            var at = p + new float3((R() - .5f) * .45f, .4f + R() * .15f, (R() - .5f) * .45f);
            float alpha = (.30f + .12f * level) * math.lerp(1f, .3f, far);
            var foot = math.lerp(SmokeFoot, new float3(.30f, .29f, .28f), far);
            // fb/firelook: six-way lit, its foot glowing over the fire; born narrower (the low column stays thin near the ground)
            FireSmoke6(at, Wind * (.16f + R() * .08f) + new float3(0, .5f + R() * .2f * level, 0), (.16f + .10f * level) * (PerfFlags.OffFireSmoke6 ? 1f : .7f), (.45f + level * .45f) * math.lerp(1f, .8f, far),
                (3.2f + R() * 2f) * math.lerp(1f, .7f, far), foot + g, SmokeTop + g, alpha, .3f, .12f, .3f * level * (1f - far), p.y);   // fb/firelook: less underglow (it browned the whole haze)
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
                if (BodiesOn) SmoulderBody(t, p, s);   // fb/firelook (FireBodies.cs)
                var at = p + new float3((R() - .5f) * 1.3f, 0, (R() - .5f) * 1.3f);
                at.y = GroundOr(at);
                if (R() < .35f * s)
                {
                    float g = R() * .05f;
                    FireSmoke6(at + new float3(0, .03f, 0), Wind * .07f + new float3(0, .1f + R() * .06f, 0), .05f + R() * .03f, .22f + R() * .15f, 2.5f + R() * 1.5f,
                        new float3(.24f + g, .23f + g, .22f + g), new float3(.46f, .45f, .43f), .14f * s, .6f, .04f, .12f * s, at.y);   // fb/firelook
                }
                if (R() < .12f * s)   // a rare tiny glint, mostly hidden in the ash
                    Emit(at + new float3(0, .005f, 0), new float3(0, .008f, 0), .007f + R() * .007f, 0, .4f + R() * .5f,
                        new float3(1f, .5f, .13f), new float3(.5f, .09f, .02f), .8f * s, true, 1.4f, 2f, 0);
            }
        }

        void ClearWildfire()
        {
            fireCount = 0; fireRevision = int.MinValue; fireLightCount = 0; spotCount = 0;
            ResetFireField();   // fb/firelook checkpoint 2b
            fireGlow?.Clear();
        }

        void DisposeWildfire()
        {
            fireGlow?.Dispose();
            if (fireGlowMaterial != null) Object.Destroy(fireGlowMaterial);
            if (fireGlowTexture != null) Object.Destroy(fireGlowTexture);
        }
    }
}
