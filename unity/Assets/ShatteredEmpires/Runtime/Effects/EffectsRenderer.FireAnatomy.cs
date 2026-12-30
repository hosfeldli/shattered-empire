using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/buildingfire rework (2026-12-29; the user: "the fire is way too fast and very cylindrical always"; the research report
    /// "Fire speed and shape fixes", its anatomy table): a building, vehicle, flamethrower landing or napalm fire is laid out as
    /// a set of flame elements, each with its own place, size, stage and seed, never one upright column per burning thing:
    ///   * a tongue (<see cref="ElTongue"/>): a narrow flame out of an opening (a hatch, an engine grille, a wheel arch);
    ///   * a sheet (<see cref="ElSheet"/>): a flame along a line, hugging it (a window head on a facade, a roof edge, a landing's
    ///     splash line, a pool's downwind edge); normal: the way it faces, width: its length along the line;
    ///   * a flamelet (<see cref="ElFlamelet"/>): one flame of a low field (a roof breach, burning rubble, a napalm pool);
    ///   * a front (<see cref="ElFront"/>): a low band of flame along a line on the ground (a landing's splash line, a pool's
    ///     downwind edge): firelook's KeepFront, its field anchored in the world; normal: the way it faces, width: its length.
    /// The placement code never knows what draws an element: everything goes through <see cref="PutFlame"/>. Today every element
    /// is a persistent FireBody: a tongue or flamelet firelook's KeepFlame, a sheet firelook's KeepSheet (a flame stuck to the
    /// wall, leaning out at the top; one to three segments along a longer line, their heights uneven), or with -perf-off
    /// firesheet one to three plain bodies along its line. If the A/B goes to baked elements, tongues and flamelets switch
    /// here, with nothing in the building, vehicle or ground code changing. Each element's tempo follows its own drawn
    /// width (the shader's puffing law), so the spread of widths below gives neighbouring elements their own rates.
    /// Distance budget (<see cref="FireLod"/>): near up to 5 sub-flames a fire, mid 3, far 1 plus its sheet.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        public const int ElTongue = 0, ElSheet = 1, ElFlamelet = 2, ElFront = 3;

        /// <summary>One flame element this tick (map units). key: stable per element (a sheet uses key..key+3); fuel: what burns
        /// (BodySeat a building: dark smoke, lights the light map; BodyHull a vehicle; BodyGround a pool or landing; BodySmoulder);
        /// root on the fuel line (sunk into the surface it comes out of, so no flat base shows); normal the side it faces
        /// (horizontal; a flamelet ignores it); width across, height to its tip at full heat, level its heat 0..1.</summary>
        void PutFlame(int key, int shape, int fuel, float3 mapRoot, float3 normal, float width, float height, float level)
        {
            if (level <= .01f || height <= .005f) return;
            if (shape == ElFront && SheetsOn)
            {
                KeepFront(key, mapRoot, new float3(normal.z, 0, -normal.x), width * .55f, height, level);
                return;
            }
            if (shape == ElFront) shape = ElSheet;   // (-perf-off firesheet: bodies along the line)
            if (shape == ElSheet && SheetsOn)
            {
                // segments about .3 long (a window is one), overlapping a little, each its own height and heat so the top is
                // ragged and neighbours puff at their own rates (a sheet's rate follows its width)
                var tg = math.normalizesafe(new float3(normal.z, 0, -normal.x), new float3(1, 0, 0));
                int ns = math.clamp((int)math.round(width / .3f), 1, 3);
                for (int j = 0; j < ns; j++)
                {
                    float hj = Hash01(key, 40 + j), along = ns == 1 ? 0f : ((j + .5f) / ns - .5f) * width;
                    float wj = width / ns * (ns == 1 ? 1f : 1.08f) * (.92f + .16f * Hash01(key, 60 + j));
                    KeepSheet(key + j, mapRoot + tg * along, normal, wj, height * (ns == 1 ? 1f : .8f + .4f * hj), level * (.85f + .15f * hj));
                }
                return;
            }
            if (shape == ElSheet)
            {
                // (-perf-off firesheet: one body across a window, two or three side by side along a longer line, hugging it, their
                // heights uneven so the top is ragged, never a row of equal columns. As wide as the line: the body's puff rate
                // follows its width (firelook's 1.5 / sqrt(D)), so a window flame keeps the window's ~1.2 Hz instead of the
                // ~2 Hz of a narrow strip)
                var t = math.normalizesafe(new float3(normal.z, 0, -normal.x), new float3(1, 0, 0));
                int n = math.clamp((int)math.round(width / math.max(height * .9f, .12f)), 1, 3);
                float r = math.clamp(width / (2f * n) * 1.1f, .02f, .1f);
                for (int j = 0; j < n; j++)
                {
                    float hj = Hash01(key, 40 + j), along = n == 1 ? 0f : ((j + .5f) / n - .5f) * width + (hj - .5f) * width * .12f / n;
                    var at = mapRoot + t * along + normal * (r * .25f);
                    KeepFlame(key + j, fuel, at, r * (.85f + .3f * Hash01(key, 50 + j)), height * (.72f + .5f * hj), level * (.85f + .15f * hj));
                }
                return;
            }
            KeepFlame(key, fuel, mapRoot, width * .5f, height, level);
        }

        /// <summary>How much detail a fire at p gets: 0 near (the camera close and the fire near the focus), 1 mid, 2 far.</summary>
        int FireLod(float3 p)
        {
            float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
            float e = ViewDistance + math.sqrt(dx * dx + dz * dz) * .6f;
            return e < 14f ? 0 : e < 34f ? 1 : 2;   // (the camera rests at 40 and closes to 1.6: near is a close look, far the default view)
        }

        /// <summary>Sub-flames a fire may use at its detail level (the research's budget: 5 near, 3 mid, 1 far).</summary>
        static int SubFlames(int lod) => lod == 0 ? 5 : lod == 1 ? 3 : 1;

        /// <summary>An uneven size factor 0.6..1.5 (two hashes summed: most near 1, a few small and a few tall, as flame heights
        /// scatter round their mean).</summary>
        static float Uneven(int seed, int k)
        {
            float g = Hash01(seed, k) + Hash01(seed, k + 517) - 1f;
            return math.clamp(math.exp(g * .9f), .6f, 1.5f);
        }
    }
}
