using System;
using System.Runtime.InteropServices;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// One particle as the GPU keeps it (particle core, world round 3, 2026-12-12): written once at birth and
    /// never again. The vertex shader evaluates its motion, growth, spin, colour and fade in closed form from its
    /// age, so a frame uploads only the particles born in it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    struct ParticleGpu
    {
        public float4 PosBirth;   // xyz start (Unity world), w birth time (particle clock)
        public float4 VelLife;    // xyz start velocity (Unity world), w lifetime
        public float4 Color0;     // rgb at birth, a opacity
        public float4 Color1;     // rgb at death, a kind
        public float4 Motion;     // size, grow, drag, rise (vertical acceleration)
        public float4 Spin;       // rotation, spin, seed, heat
        public float4 Stretch;    // xyz stretch vector (Unity world), w flags: 1 stretch with velocity, 2 bounce, 4 smoke (wind, eddies, fading buoyancy)
        public float4 Ground;     // x floor (Unity y) a bouncing chunk lands on; yzw spare
    }

    /// <summary>
    /// Combat and weather presentation from the server's event stream: muzzle flashes and tracers,
    /// explosions with fireballs, dust and rising smoke, flak air bursts, building fires with flames and
    /// embers, the strategic-strike and reactor sequences (flash, fireball, mushroom cloud, ground
    /// shockwaves), rain streaks and splashes, fading craters and wrecks. A fixed particle budget
    /// (two GPU rings, two draws per frame, only newborn particles uploaded, motion evaluated in the
    /// shader) keeps cost bounded however large the battle; when a ring is full the oldest particle
    /// gives way, never state. The API takes
    /// map coordinates (x east, z south); conversion to Unity space happens inside.
    /// </summary>
    public sealed partial class EffectsRenderer : IDisposable
    {
        public const int Puff = 0, Flame = 1, Ring = 2, Streak = 3, Ribbon = 4;   // Ribbon: flame2 fire ribbon (Billboard kind 4)
        /// <summary>Explosions lane (2026-12-22): a simulated blast sprite, fireball or smoke billow (Billboard kind 5, EffectsRenderer.Explosions).</summary>
        public const int BlastSprite = 5;

        static readonly int ParticlesId = Shader.PropertyToID("_Particles");
        static readonly int ImageOffsetId = Shader.PropertyToID("_SE_ImageOffset");
        static readonly int FxTimeId = Shader.PropertyToID("_SE_FxTime");
        static readonly int FxRingId = Shader.PropertyToID("_SE_FxRing");
        static readonly int FxWrapId = Shader.PropertyToID("_SE_FxWrap");
        static readonly int FxWindId = Shader.PropertyToID("_SE_FxWind");
        static readonly int FxLimitsId = Shader.PropertyToID("_SE_FxLimits");

        /// <summary>
        /// A ring of GPU particles (particle core, world round 3): a persistent StructuredBuffer and its CPU mirror.
        /// New particles are written at the head; the tail advances past particles whose time is up, and the draw
        /// covers the tail..head window in one instanced call (slots that died out of order degenerate in the
        /// vertex shader). When the ring is full the oldest particle gives way. Only the slots written since the
        /// last frame are uploaded (one range, or two when the head wrapped).
        /// </summary>
        sealed class ParticleRing : IDisposable
        {
            public readonly int Capacity;
            NativeArray<ParticleGpu> data;
            readonly float[] death;
            int head, tail, window, dirtyStart, dirtyCount;
            GraphicsBuffer buffer;
            readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            public int Window => window;
            public ParticleRing(int capacity)
            {
                Capacity = capacity;
                data = new NativeArray<ParticleGpu>(capacity, Allocator.Persistent);
                death = new float[capacity];
            }
            /// <summary>Writes a particle; false when an older particle had to give way for it.</summary>
            public bool Write(in ParticleGpu g, float dies)
            {
                bool evicted = false;
                if (window == Capacity) { tail = (tail + 1) % Capacity; window--; evicted = true; }
                int slot = head;
                data[slot] = g; death[slot] = dies;
                head = (head + 1) % Capacity; window++;
                if (dirtyCount == 0) dirtyStart = slot;
                dirtyCount = Mathf.Min(Capacity, dirtyCount + 1);
                return !evicted;
            }
            public void Retire(float now)
            {
                while (window > 0 && death[tail] <= now) { tail = (tail + 1) % Capacity; window--; }
            }
            /// <summary>Moves every birth time back by shift, keeping the clock small enough for exact float ages.</summary>
            public void Rebase(float shift)
            {
                for (int k = 0, i = tail; k < window; k++, i = (i + 1) % Capacity)
                {
                    var g = data[i]; g.PosBirth.w -= shift; data[i] = g; death[i] -= shift;
                }
                dirtyStart = tail; dirtyCount = window;
            }
            public void Clear() { head = tail = window = dirtyCount = 0; }
            public void Draw(Material material, float time, Bounds bounds, Mesh mesh = null)   // fb/firelook: mesh (the flame tongues' lathe)
            {
                if (buffer == null) buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Capacity, Marshal.SizeOf<ParticleGpu>());
                if (dirtyCount > 0)
                {
                    int first = Mathf.Min(dirtyCount, Capacity - dirtyStart);
                    buffer.SetData(data, dirtyStart, dirtyStart, first);
                    if (dirtyCount > first) buffer.SetData(data, 0, 0, dirtyCount - first);
                    dirtyCount = 0;
                }
                if (window == 0) return;
                block.SetBuffer(ParticlesId, buffer);
                block.SetVector(ImageOffsetId, Vector4.zero);
                block.SetVector(FxRingId, new Vector4(tail, Capacity, 0, 0));
                block.SetFloat(FxTimeId, time);
                Graphics.RenderMeshPrimitives(new RenderParams(material) { worldBounds = bounds, matProps = block, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, mesh != null ? mesh : MeshKit.Quad, 0, window);
            }
            public void Dispose() { buffer?.Release(); buffer = null; if (data.IsCreated) data.Dispose(); }
        }

        /// <summary>Smoke, dust and debris (alpha blended) and fire, sparks and tracers (additive): 12k + 4k, the old 16k budget.</summary>
        // fixall (2026-12-26, big fires recycled particles early): each blend has a short ring (flames, flashes, sparks: under
        // LongLife seconds) and a long ring (smoke, embers, dust). In one ring a 3 s smoke puff at the tail held up the slots of
        // every flame born after it, so a fire filled the ring with dead slots and evicted live smoke; split, each ring's window is
        // close to its live count (and fewer dead slots are drawn)
        readonly ParticleRing alphaRing = new ParticleRing(8192), alphaLong = new ParticleRing(12288), addRing = new ParticleRing(8192), addLong = new ParticleRing(6144);
        const float LongLife = 1.1f;
        public int Budget => alphaRing.Capacity + alphaLong.Capacity + addRing.Capacity + addLong.Capacity;
        /// <summary>How full the alpha (smoke and dust) rings are, 0..1: the fuller of the two.</summary>
        float AlphaLoad => math.max(alphaRing.Window / (float)alphaRing.Capacity, alphaLong.Window / (float)alphaLong.Capacity);
        /// <summary>The particle clock (seconds of real time) that the shader evaluates ages against.</summary>
        float fxClock;
        float camXNow, periodNow;
        bool wrapNow;
        // Client-only marks with lifetimes (destruction pass, 2026-11-18: these were ring buffers that never
        // faded, so a long match carried 4000 scorch decals, 2400 rubble boxes and 900 blood splashes for good).
        // Lifetimes are game seconds (paused while the game is): hold, then fade. See FadingMarks.
        readonly FadingMarks craters, wrecks;
        // R52 (feedback 2026-12-18): battlefield marks last RecoveryScale times longer (server battlefield.js RECOVERY_SCALE),
        // with budgets raised so the extra marks are not pushed out early (instanced decals: ~64 bytes each)
        public const float RecoveryScale = 8f;
        const int MaxCraters = 4000, MaxWrecks = 600;
        const float CraterHold = 60f * RecoveryScale, CraterFade = 120f * RecoveryScale, WreckHold = 180f * RecoveryScale, WreckFade = 60f * RecoveryScale;
        /// <summary>Game time (seconds, scaled by the simulation rate) that the mark lifetimes run on.</summary>
        float markClock;
        readonly System.Random rng = new System.Random(5);
        /// <summary>Particles in flight: the rings' live windows (an upper bound; slots that died out of order count until the tail passes them).</summary>
        public int Live => alphaRing.Window + alphaLong.Window + addRing.Window + addLong.Window;
        /// <summary>Particles that made an older one give way because a ring was full.</summary>
        public int Skipped { get; private set; }
        public float Intensity = 1f;
        /// <summary>Camera shake requested by nearby blasts (decays; the camera reads it).</summary>
        public float Shake;
        /// <summary>Where the camera looks (map coordinates) and its zoom; set each frame so blasts shake by proximity.</summary>
        public float3 ViewFocus;
        public float ViewDistance = 40f;
        float viewPeriod;

        /// <summary>
        /// Shake from a blast at a map point, by how close it is to the middle of the view (visual fidelity pass,
        /// 0.8.0): every blast on the map used to shake the camera at full strength, so a big battle anywhere kept
        /// the view trembling. Blasts beyond about one frame away do nothing; zoomed far out only big ones register.
        /// </summary>
        void ShakeAt(float3 p, float amount)
        {
            float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);   // nearest image on a wrapping map
            float reach = math.max(2.5f, ViewDistance * .55f);
            float k = math.saturate(1f - math.sqrt(dx * dx + dz * dz) / reach);
            k *= k * math.lerp(1f, .45f, math.saturate((ViewDistance - 20f) / 100f));
            if (k > 0f) Shake = math.max(Shake, amount * k);
        }
        /// <summary>A brief full-scene flash (strategic blasts, lightning); the atmosphere reads it.</summary>
        public float Flash;
        /// <summary>Raised for every blast (map point, relative strength): ambient life reacts to it.</summary>
        public event Action<float3, float> Blast;

        Material craterMaterial;
        Texture2D craterTexture;
        Mesh craterQuad;
        /// <summary>Instance colour for a ground mark: the decal reads w as opacity (and its splash fades at ~0.8 of the quad, so it is drawn a little larger); the opaque fallback ignores w.</summary>
        float4 MarkColor(float3 rgb, float opacity) => new float4(rgb, craterMaterial != null ? opacity : 0);
        float MarkScale => craterMaterial != null ? 1.25f : 1f;

        public EffectsRenderer()
        {
            // Final pass: scorches and craters were opaque 12-sided discs (the hard black octagons left by fallen
            // buildings and wrecks). They are now the same soft-edged SE/GroundDecal splash the wreck scorch uses.
            var decal = Resources.Load<Shader>("Shaders/GroundDecal");
            if (decal != null)
            {
                craterTexture = SE.Runtime.Battlefields.WarzoneRenderer.ScorchTexture();
                craterMaterial = new Material(decal) { name = "SE scorch decals", enableInstancing = true };
                craterMaterial.SetTexture("_MainTex", craterTexture);
                craterQuad = FadingMarks.Quad("SE crater quad");
                craters = new FadingMarks(FadingMarks.NewBatch(craterQuad, craterMaterial, MaxCraters, false), MaxCraters, CraterHold, CraterFade, sink: false);
            }
            // the opaque disc fallback has no alpha: it sinks away instead
            else craters = new FadingMarks(FadingMarks.NewBatch(MeshKit.Disc, RenderResources.Instanced, MaxCraters, false), MaxCraters, CraterHold, CraterFade, sink: true);
            wrecks = new FadingMarks(FadingMarks.NewBatch(MeshKit.Wreck, RenderResources.Instanced, MaxWrecks, true), MaxWrecks, WreckHold, WreckFade, sink: true);
            rubble = new FadingMarks(FadingMarks.NewBatch(MeshKit.Box, RenderResources.Instanced, MaxRubble, true), MaxRubble, RubbleHold, RubbleFade, sink: true);
            SetupCraterField();   // fb/craters
        }

        float R() => (float)rng.NextDouble();
        float3 RandDir() => math.normalizesafe(new float3(R() - 0.5f, R() - 0.5f, R() - 0.5f), new float3(0, 1, 0));

        void Emit(float3 mapPos, float3 mapVel, float size, float grow, float life, float3 c0, float3 c1, float alpha, bool additive,
            float heat = 0, float drag = 1.5f, float rise = 0, float kind = Puff, float3 mapStretch = default, bool stretchWithVelocity = false)
            => EmitCore(mapPos, mapVel, size, grow, life, c0, c1, alpha, additive, heat, drag, rise, kind, mapStretch, stretchWithVelocity, -1e9f, false);

        void EmitCore(float3 mapPos, float3 mapVel, float size, float grow, float life, float3 c0, float3 c1, float alpha, bool additive,
            float heat, float drag, float rise, float kind, float3 mapStretch, bool stretchWithVelocity, float floorY, bool bounce)
        {
            if (life <= 0f) return;
            // smoke: a lit, non-additive puff with buoyancy (or none); the shader gives it wind shear, eddies and fading lift
            bool smoke = (kind == Puff || kind == BlastSprite) && !additive && rise >= 0 && !bounce;   // blast sprites drift and shear like smoke
            float flags = (stretchWithVelocity ? 1 : 0) + (bounce ? 2 : 0) + (smoke ? 4 : 0) + (emitFlipbook && kind == Flame ? 8 : 0);   // 8: R6 flipbook flame
            float born = fxClock + emitDelay;   // a delayed particle stays invisible until its birth (the shader skips negative ages)
            var g = new ParticleGpu
            {
                PosBirth = new float4(MapSpace.W(mapPos), born),
                VelLife = new float4(MapSpace.W(mapVel), life),
                Color0 = new float4(c0, alpha),
                Color1 = new float4(c1, kind),
                Motion = new float4(size, grow, drag, rise),
                Spin = new float4(R() * 6.28f, (R() - 0.5f) * 1.2f, R() * 100f, heat),
                Stretch = new float4(MapSpace.W(mapStretch), flags),
                Ground = kind == BlastSprite ? BlastGround(floorY) : new float4(floorY, 0, 0, 0),   // the blast sprite's frame, ground and pivot (Explosions.cs)
            };
            // by when it dies, not its life: a particle born later in a sequence (emitDelay) holds its slot until then
            bool brief = emitDelay + life < LongLife;
            if (!(additive ? (brief ? addRing : addLong) : (brief ? alphaRing : alphaLong)).Write(g, born + life)) Skipped++;
        }

        /// <summary>Seconds after now that particles emitted next are born (0 = at once); set around a call, then reset.
        /// Lets one event lay out a sequence (a landing after a leap, dust along a charge) with no timers.</summary>
        float emitDelay;

        /// <summary>A chunk of debris on a ballistic arc (full gravity) that lands on the ground at floorY, bounces and rests.</summary>
        void EmitDebris(float3 mapPos, float3 mapVel, float size, float life, float3 color, float floorY, float gravity = -3.2f)
            => EmitCore(mapPos, mapVel, size, 0, life, color, color * .8f, 1f, false, 0, .12f, gravity, Puff, default, false, floorY + size * .4f, true);

        // ------------------------------------------------------------------ combat
        /// <summary>A blast of legacy scale (about 1.3 for a shell) on soil: drawn by calibre (EffectsRenderer.Explosions), or the
        /// old procedural blast with -perf-off explosions.</summary>
        public void Explosion(float3 p, float scale)
        {
            if (!PerfFlags.OffExplosionFx) { Detonate(p, CalibreOfScale(scale), 2); return; }
            LegacyExplosion(p, scale);
        }

        void LegacyExplosion(float3 p, float scale)
        {
            Blast?.Invoke(p, scale);
            AddHeat(p, .2f + scale * .3f);
            StampDamage(p, .22f * scale, .28f * math.min(scale, 1.5f), .18f * math.min(scale, 1.5f));   // battle-damage mask (Damage.cs)
            // world pass 2026-12-12: read at every zoom, cheap when far. Zoomed out, the flash and fireball grow so a
            // battle still reads as blasts at strategic zoom; a blast well outside the view keeps only its fireball,
            // a little smoke and its heat (big battles used to spend the pool on debris nobody could see).
            float zoomOut = math.saturate((ViewDistance - 30f) / 110f);
            float vx = p.x - ViewFocus.x, vz = p.z - ViewFocus.z;
            if (viewPeriod > 0f) vx -= viewPeriod * math.round(vx / viewPeriod);
            bool offView = vx * vx + vz * vz > ViewDistance * ViewDistance * 2f;
            Emit(p + new float3(0, 0.05f * scale, 0), float3.zero, .18f * scale * (1f + zoomOut * 1.6f), .72f * scale * (1f + zoomOut), .085f + zoomOut * .08f,
                new float3(1f, .77f, .38f), new float3(.86f, .26f, .05f), .92f, true, 1.2f + zoomOut);
            if (offView)
            {
                for (int k = 0; k < 2; k++)
                    Emit(p + new float3(0, .05f, 0), new float3(R() - .5f, R() * .5f + .3f, R() - .5f) * .45f * scale, .2f * scale, .4f * scale, 2.5f + R() * 1.5f,
                        new float3(.5f, .45f, .38f), new float3(.64f, .6f, .53f), .45f, false, 0, 1.2f, .12f);
                return;
            }
            FlashLight(p, scale);
            // battle feel (2026-12-12): weight. A white-hot pop at the instant of detonation (two frames), a fast dust
            // ring tearing outward along the ground, and a dark flash-scorch, before the fireball rolls up
            Emit(p + new float3(0, .04f * scale, 0), float3.zero, .12f * scale, 1.5f * scale, .05f, new float3(1f, .97f, .88f), new float3(1f, .75f, .4f), 1f, true, 3f);
            Emit(p + new float3(0, .015f, 0), float3.zero, .06f * scale, 2.6f * scale, .55f, new float3(.62f, .56f, .46f), new float3(.66f, .61f, .53f), .5f, false, 0, 0, 0, Ring);
            int n = Mathf.Max(2, (int)(7 * Intensity * (1f - zoomOut * .5f)));
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - 0.5f, R() * 0.8f + 0.2f, R() - 0.5f) * 0.9f * scale;
                Emit(p + new float3(0, 0.04f, 0), v, 0.13f * scale, 0.5f * scale, 0.35f + R() * 0.25f, new float3(1f, 0.6f, 0.2f), new float3(0.5f, 0.12f, 0.04f), 0.9f, true, 1.5f, 3f);
            }
            // smoke pass (2026-11-17): 7 puffs living 1.8-3.6 s (was n + 3 = 10 living 2.5-5 s), about half the smoke
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - 0.5f, R() * 0.5f + 0.3f, R() - 0.5f) * 0.45f * scale;
                float g = R() * 0.07f;   // final pass: dusty grey-brown, not dark (heavy barrages stacked it into a black sheet)
                Emit(p + new float3(0, 0.05f, 0), v, 0.15f * scale, 0.35f * scale, 1.8f + R() * 1.8f, new float3(0.47f + g, 0.42f + g, 0.35f + g), new float3(0.64f, 0.6f, 0.53f), 0.5f, false, 0, 1.2f, 0.12f);
            }
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - 0.5f, R() * 1.5f + 0.7f, R() - 0.5f) * 0.65f * scale;
                Emit(p, v, 0.035f * scale, 0.01f, 0.8f, new float3(0.22f, 0.18f, 0.14f), new float3(0.2f, 0.16f, 0.12f), 0.95f, false, 0, 0.4f, -2.4f);
            }
            for (int k = 0; k < n; k++)
            {
                var v = RandDir() * (1.2f + R()) * scale; v.y = math.abs(v.y) + 0.4f;
                Emit(p + new float3(0, 0.05f, 0), v, 0.008f, 0, 0.4f + R() * 0.3f, new float3(1f, 0.8f, 0.4f), new float3(1f, 0.35f, 0.1f), 1f, true, 2f, 0.8f, -1.8f, Streak, default, true);
            }
            // Thrown earth: dark clods that arc up and fall back, so blasts read as tearing up ground.
            float floor = GroundAt != null ? GroundAt(p.x, p.z) : p.y - .01f;
            for (int k = 0; k < n + 2; k++)
            {
                var v = new float3(R() - 0.5f, R() * 1.1f + 0.9f, R() - 0.5f) * 1.05f * scale;
                float g = .17f + R() * .09f;   // earth clods: dark soil, never black
                EmitDebris(p + new float3(0, 0.03f, 0), v, (0.012f + R() * .014f) * scale, 1.3f + R() * .9f, new float3(g, g * .85f, g * .7f), floor, -3.4f);
            }
            if (scale > .6f)
            {
                // A lingering smoke column that drifts with the wind, and a low dust skirt rolling outward.
                // smoke pass: 3 column puffs living 5-8.5 s at .36 alpha (was 4 living 7-12 s at .42)
                for (int k = 0; k < 3; k++)
                {
                    float g = .40f + R() * .07f;   // dusty grey-brown column (was .07-.13: near-black)
                    Emit(p + new float3((R() - .5f) * .08f * scale, .1f * scale + k * .07f * scale, (R() - .5f) * .08f * scale), new float3(0, .12f + R() * .08f, 0) * scale,
                        .22f * scale, .30f * scale, 5f + R() * 3.5f, new float3(g, g * .92f, g * .8f), new float3(.6f, .57f, .52f), .36f, false, 0, .35f, .05f);
                }
                for (int k = 0; k < 6; k++)   // smoke pass: 6 skirt puffs at .38 alpha (was 8 at .45)
                {
                    float a = k / 6f * 6.283f + R() * .4f;
                    Emit(p + new float3(0, .02f, 0), new float3(math.cos(a), .03f, math.sin(a)) * .55f * scale, .10f * scale, .32f * scale, 1.8f + R(),
                        new float3(.42f, .38f, .32f), new float3(.52f, .49f, .45f), .38f, false, 0, 1.6f, .01f);
                }
            }
            if (scale > .34f) GroundShock(p, scale * 1.65f, .65f + scale * .24f);   // battle feel: artillery and mortar blasts too (was > .48)
            if (scale > .8f) Distortion(p, 1.6f * scale, .55f, .55f);
            ShakeAt(p, 0.12f * scale);
        }

        public void AirBurst(float3 p)
        {
            // explosions lane: an air-defence shell bursting at altitude, as the flak volleys draw theirs (EffectsRenderer.Air)
            if (!PerfFlags.OffExplosionFx) { FlakBurst(p, 1f); return; }
            Emit(p, float3.zero, 0.2f, 0.7f, 0.12f, new float3(1f, 0.85f, 0.6f), new float3(1f, 0.6f, 0.3f), 1f, true, 2.2f);
            for (int k = 0; k < 5; k++)
                Emit(p, RandDir() * 1.4f, 0.006f, 0, 0.35f, new float3(1f, 0.85f, 0.5f), new float3(1f, 0.4f, 0.1f), 1f, true, 2f, 1f, -0.5f, Streak, default, true);
            for (int k = 0; k < 3; k++)
                Emit(p + RandDir() * 0.04f, RandDir() * 0.05f, 0.1f, 0.22f, 4f + R() * 2f, new float3(0.14f, 0.14f, 0.15f), new float3(0.3f, 0.3f, 0.32f), 0.7f, false, 0, 0.8f, 0.01f);
        }

        /// <summary>trailer pass 3 (user: "muzzle flashes and tracers visible at wide and middle zoom"): how much a gun's flash
        /// and its smoke grow with the camera's distance, so a firing line twinkles at the middle zoom and a tank's shot
        /// still blooms from the wide one (1 up close, where the flash is already a few pixels; ~3.4 at the wide zoom).
        /// The same particles, bigger: no extra cost with the army's size.</summary>
        internal float FlashScale => PerfFlags.OffBattleFx ? 1f : math.clamp(math.sqrt(ViewDistance / 4f), 1f, 3.4f);

        public void Muzzle(float3 p, bool heavy, float3 direction = default)
        {
            var forward = math.normalizesafe(direction,new float3(0,0,1));
            AddHeat(p, heavy ? .05f : .012f);
            float fs = FlashScale;
            Emit(p + forward * (heavy ? .025f : .008f) * fs,float3.zero,(heavy ? .022f : .008f) * fs,0,heavy ? .07f : .045f,
                new float3(1,.79f,.37f),new float3(.85f,.24f,.035f),.95f,true,1.0f,0,0,Streak,forward * (heavy ? .15f : .055f) * fs);
            // trailer pass 3: from the middle zoom out, a short warm glow round the flash (a gun's blast reads at a glance)
            if (fs > 1.6f) Emit(p + forward * .01f * fs, float3.zero, (heavy ? .024f : .009f) * fs, 0, heavy ? .09f : .05f,
                new float3(1f, .72f, .36f), new float3(.9f, .3f, .06f), heavy ? .55f : .4f, true, 1.3f);
            // visual fidelity pass (0.8.0): heavy guns also bloom a short white-hot fireball at the muzzle, so a
            // cannon shot reads as a blast rather than a spark (one pooled particle, 60 ms)
            if (heavy) Emit(p + forward * .03f, forward * .25f, .028f, .32f, .06f, new float3(1f, .88f, .6f), new float3(1f, .45f, .12f), .9f, true, 1.8f, 4f);
            // smoke pass: the heavy-gun puff lives 1.1 s at .24 alpha (was 1.6 s at .35)
            if (heavy) Emit(p, new float3(0, 0.1f, 0), 0.09f * math.min(fs, 2f), 0.4f * math.min(fs, 2f), 1.1f + (fs - 1f) * .8f, new float3(0.5f, 0.5f, 0.48f), new float3(0.62f, 0.62f, 0.6f), 0.24f, false, 0, 1f, 0.05f);
        }

        /// <summary>A tracer or shell streak flying from a to b.</summary>
        public void Tracer(float3 a, float3 b, bool heavy)
        {
            float3 d = b - a;
            float len = math.length(d);
            if (len < 0.05f) return;
            ShotsPresented++;
            float speed = heavy ? 11f : 16f;
            var dir = d / len;
            // battle feel (2026-12-12): thicker, longer streaks that keep ~2 px at mid zoom (EffectsRenderer.Combat.cs TracerWidth)
            Emit(a, dir * speed, TracerWidth(heavy), 0, len / speed, heavy ? new float3(1f, 0.75f, 0.4f) : new float3(1f, 0.9f, 0.55f), new float3(1f, 0.6f, 0.25f), 0.95f, true, 2.6f, 0, 0, Streak, dir * TracerLength(heavy));
        }

        /// <summary>Continuous fire on a burning building: flames, embers and a smoke column.</summary>
        public void Fire(float3 p, float size) => Fire(p, size, size < .2f);

        void FireLegacy(float3 p, float size, bool vehicle)
        {
            // a burning vehicle (the game's wreck fires are the small ones) now and then cooks off rounds or fuel
            if (vehicle && R() < .006f) SecondaryExplosion(p);
            // battle feel (2026-12-12): a fire is a glowing, churning mass with tongues licking out of it, not a row of
            // separate flame cards (they read as orange cones from the RTS camera): two hot, soft glow puffs low in the
            // fire and one or two flame tongues among them
            for (int k = 0; k < 2; k++)
            {
                var o = new float3(R() - 0.5f, 0, R() - 0.5f) * size * .8f;
                Emit(p + o + new float3(0, size * .12f, 0), new float3(Wind.x * .03f, .05f + R() * .05f, Wind.z * .03f), size * (.22f + R() * .14f),
                    size * .25f, .28f + R() * .22f, new float3(1f, .62f, .2f), new float3(.75f, .2f, .04f), .55f, true, 1.1f, .8f, .02f);
            }
            for (int k = 0; k < (R() < .5f ? 1 : 2); k++)
            {
                var o = new float3(R() - 0.5f, 0, R() - 0.5f) * size * .7f;
                Emit(p + o, new float3(Wind.x * .035f, .045f + R() * .055f, Wind.z * .035f), size * (.18f + R() * .16f),
                    -.018f, .3f + R() * .3f, new float3(1, .91f, .72f), new float3(.78f, .42f, .16f), .7f, true, .16f, .5f, .015f, Flame);
            }
            if (R() < 0.6f)
            {
                var ev = new float3(R() - 0.5f, 1f + R(), R() - 0.5f) * 0.3f;
                Emit(p + new float3(R() - 0.5f, 0.1f, R() - 0.5f) * size, ev, 0.004f, 0, 1.2f + R(), new float3(1f, 0.6f, 0.2f), new float3(0.8f, 0.2f, 0.05f), 1f, true, 2f, 0.3f, 0.2f, Streak, default, true);
            }
            float g = R() * 0.06f;
            Emit(p + new float3(0, size * .7f, 0), Wind * .07f + new float3((R() - .5f) * .05f, .20f, (R() - .5f) * .05f),
                size * .42f, size * .55f, 2.3f + R() * 1.0f, new float3(.27f + g, .255f + g, .24f + g), new float3(.5f, .49f, .47f), .19f, false, 0, .35f, .055f);   // smoke pass: 2.3-3.3 s at .19 (was 3.3-4.7 s at .26)   // final pass: lighter again, many fires still stacked into black   // Review V: overlapping columns read as a black sheet at .08 / .46
        }

        /// <summary>
        /// A strategic warhead (scale 1) or a reactor (scale 0.5): blinding flash, fireball, a mushroom
        /// cloud that climbs and spreads, and shockwave rings racing across the ground.
        /// blastRadius (world units, the impact event's r; 0 = unknown) sizes the fireball, cloud and ground ring
        /// to the server's blast (MISSILE_PROJECT.radius, 7.5 since 2026-11-19); the terrain shock keeps `scale`
        /// because it mirrors the server's forest knock-down (shockwave.js, scale 1 per warhead).
        /// </summary>
        public void Strategic(float3 p, float scale, float blastRadius = 0f)
        {
            float size = scale * (blastRadius > 0f ? blastRadius / CloudRadiusPerScale : 1f);
            Blast?.Invoke(p, scale * 6f);
            Flash = Mathf.Max(Flash, scale);
            ShakeAt(p, 1.2f * scale);   // nuke pass: by distance (the shock-front shake comes later, NukeAftermath)
            Emit(p + new float3(0, 0.5f * size, 0), float3.zero, 3f * size, 9f * size, 0.5f, new float3(1f, 0.97f, 0.9f), new float3(1f, 0.7f, 0.4f), 1f, true, 4f);
            if (!PerfFlags.OffExplosionFx) StrategicFireball(p, size);   // explosions lane: the simulated fireball under the mushroom
            for (int k = 0; k < (PerfFlags.OffExplosionFx ? 18 : 8); k++)
            {
                var v = new float3(R() - 0.5f, 0.6f + R() * 0.5f, R() - 0.5f) * 1.6f * size;
                Emit(p + new float3(0, 0.3f, 0), v, 0.9f * size, 1.4f * size, 1.6f + R(), new float3(1f, 0.7f, 0.3f), new float3(0.6f, 0.15f, 0.05f), 0.95f, true, 2.5f, 1.5f, 0.6f);
            }
            // The stem, cap, roll and base surge are simulated over most of a minute (EffectsRenderer.Mushroom).
            MushroomCloud(p, size);
            // effects pass (2026-11-18): the blast front follows the ground (EffectsRenderer.TerrainShock): it runs down
            // valleys, dies on mountain sides and weakens behind ridges, instead of a flat ring and a uniform dust spray.
            // A short flat ring stays for the first instant around ground zero.
            TerrainShock(p, scale);
            GroundShock(p, CloudRadiusPerScale * size, .9f);
        }

        /// <summary>The blast radius a cloud of scale 1 matches (its base surge settles about this far out).</summary>
        const float CloudRadiusPerScale = 4.6f;

        /// <summary>
        /// Working industry: a chimney's soot (dark, thin, drifting downwind) or a cooling tower's
        /// steam (white, billowing, short-lived). Called a few times a second per stack.
        /// </summary>
        /// <summary>fb/rubble: a low, pale dust drift off a fresh rubble heap (it hugs the ground and blows off downwind).</summary>
        public void RubbleDust(float3 p, float3 windMap, float size)
        {
            float g = R() * 0.06f;
            Emit(p + new float3(R() - 0.5f, 0, R() - 0.5f) * size * 0.8f, new float3(windMap.x * 0.35f, 0.06f + R() * 0.06f, windMap.z * 0.35f), size * 0.45f, size * 1.1f, 2.6f + R() * 1.4f,
                new float3(0.66f + g, 0.62f + g, 0.55f + g), new float3(0.72f, 0.69f, 0.63f), 0.22f, false, 0, 0.5f, 0.02f);
        }

        public void Smoke(float3 p, float3 windMap, bool steam, float size)
        {
            // smoke pass (2026-11-17): steam 2.2-3.3 s at .38 (was 3-4.5 s at .5); soot 3.5-4.9 s at .24 and a
            // slower spread (was 5-7 s at .32): about half the haze over working industry and smouldering ruins
            // fb/jank (2026-12-27, trailer: "power-plant chimney smoke column hides the HQ"): the industry plumes are thinner and
            // lean further downwind (a narrower start, less opacity, a stronger wind share), so a stack beside the headquarters
            // no longer stands a solid column in front of it from the battle camera
            float g = R() * 0.08f;
            if (steam)
                Emit(p + new float3(R() - 0.5f, 0, R() - 0.5f) * size * 0.3f, new float3(windMap.x * 0.4f, 0.36f + R() * 0.14f, windMap.z * 0.4f), size * 0.4f, size * 0.85f, 2f + R() * 1f,
                    new float3(0.92f, 0.92f, 0.9f), new float3(0.85f, 0.86f, 0.88f), 0.27f, false, 0, 0.6f, 0.05f);
            else
                Emit(p, new float3(windMap.x * 0.42f, 0.3f + R() * 0.1f, windMap.z * 0.42f), size * 0.22f, size * 0.5f, 3.2f + R() * 1.2f,
                    new float3(0.22f + g, 0.21f + g, 0.20f + g), new float3(0.46f, 0.45f, 0.44f), 0.19f, false, 0, 0.3f, 0.04f);
        }

        // ------------------------------------------------------------------ weather
        /// <summary>Rain around the camera: falling streaks and splashes on the ground.</summary>
        /// <remarks>splashesOnly (weather pass, 2026-12-12): with the regional weather the falling drops are drawn on the GPU
        /// (Precipitation); only the splash rings on the ground come from here, close in.</remarks>
        public void Rain(float3 focusMap, float intensity, float3 windMap, Func<float, float, float> ground, float radius, bool splashesOnly = false)
        {
            int drops = (int)(intensity * 40 * Intensity);
            if (splashesOnly)
            {
                for (int k = 0; k < drops / 3; k++)
                {
                    float sx = focusMap.x + (R() - 0.5f) * 2 * radius, sz = focusMap.z + (R() - 0.5f) * 2 * radius;
                    Emit(new float3(sx, ground(sx, sz) + 0.01f, sz), float3.zero, 0.01f, 0.12f, 0.25f, new float3(0.8f, 0.85f, 0.9f), new float3(0.8f, 0.85f, 0.9f), 0.3f, false, 0, 0, 0, Ring);
                }
                return;
            }
            for (int k = 0; k < drops; k++)
            {
                float gx = focusMap.x + (R() - 0.5f) * 2 * radius, gz = focusMap.z + (R() - 0.5f) * 2 * radius;
                float gy = ground(gx, gz);
                var vel = new float3(windMap.x * 1.5f, -9f, windMap.z * 1.5f);
                float h = 1.2f + R() * radius * 0.4f;
                Emit(new float3(gx - vel.x * h / 9f, gy + h, gz - vel.z * h / 9f), vel, 0.004f + radius * 0.0002f, 0, h / 9f, new float3(0.75f, 0.8f, 0.85f), new float3(0.75f, 0.8f, 0.85f), 0.35f, false, 0, 0, 0, Streak, vel * 0.03f);
                if (R() < 0.3f) Emit(new float3(gx, gy + 0.01f, gz), float3.zero, 0.01f, 0.12f, 0.25f, new float3(0.8f, 0.85f, 0.9f), new float3(0.8f, 0.85f, 0.9f), 0.3f, false, 0, 0, 0, Ring);
            }
        }

        // ------------------------------------------------------------------ persistent marks
        public void Crater(float3 p, float size)
        {
            // world round 3: the churned ground itself goes into the battle-damage mask, where overlapping craters merge;
            // the decal keeps only the fresh dark bowl, lighter than before (stacked decals made black sheets)
            StampDamage(p, size * 1.4f, .55f, .12f);
            if (FieldCrater(p, size)) return;   // fb/craters: into the shared crater field (EffectsRenderer.Craters.cs)
            var d = InstanceData.TRS(MapSpace.W(p) + new float3(0, 0.006f, 0), R() * 6.28f, new float3(size, 1, size * (0.8f + R() * 0.4f)) * MarkScale, MarkColor(new float3(0.27f, 0.22f, 0.16f), .5f));   // turned earth, not a black blob
            craters.Add(d, markClock);
        }

        public void Wreck(float3 p, float yaw, float scale)
        {
            var d = InstanceData.TRS(MapSpace.W(p), MapSpace.Yaw(yaw), new float3(scale), new float4(0.34f, 0.32f, 0.29f, 0));
            wrecks.Add(d, markClock);
            for (int k = 0; k < 2; k++) Emit(p, new float3(0, 0.15f, 0), 0.1f, 0.4f, 4.5f, new float3(0.2f, 0.19f, 0.18f), new float3(0.4f, 0.39f, 0.37f), 0.45f, false, 0, 0.4f, 0.06f);
            Scorch(p, scale * 1.3f);
            AddEmitter(p + new float3(0, .04f, 0), .15f, 30f + R() * 20f, EmitterWreck);
        }

        public void ClearPersistent()
        {
            craters.Clear(); ClearFieldCraters(); wrecks.Clear(); ClearDecals(); missileBodies?.Clear(); missileBodies?.MarkDirty(); BeginShells(); EndShells();
            ClearDestruction(); ClearFlagRaises(); ClearTracks(); ClearFoxholes(); ClearDamage();
            alphaRing.Clear(); alphaLong.Clear(); addRing.Clear(); addLong.Clear(); tongueRing.Clear(); bodyCount = 0; bodyIndex.Clear(); volCount = 0;
            flightCount = waveCount = waveVertexCount = 0; aaMissileCount = 0;
            mushroomCount = distortionCount = 0;
            ClearTerrainShocks();
            ClearWildfire(); ClearFallingTrees(); ClearBlightFx();
            hotCount = 0;
            Flash = Shake = 0;
            ClearLights();   // effect lights (EffectsRenderer.Lights.cs)
        }

        public void Update(float dt, float camX, float period, bool wrap, float simulationRate = 1f)
        {
            viewPeriod = wrap ? period : 0f;
            UpdateFlights(dt * simulationRate);
            UpdateFlagRaises(dt * simulationRate);   // trailer pass 3: a captured site's flag going up (EffectsRenderer.FlagRaise.cs)
            UpdateDestruction(dt * simulationRate);
            UpdateGroundWaves(dt * simulationRate);
            UpdateTerrainShocks(dt * simulationRate);
            UpdateWildfire(dt * simulationRate);
            UpdateFallingTrees(dt * simulationRate);   // R15: trees tipping in the shock front (EffectsRenderer.FallingTrees.cs)   // forest fires (EffectsRenderer.Wildfire.cs, feedback 2026-12-18 R1)
            UpdateBattle(dt * simulationRate);   // battle heat and haze (EffectsRenderer.Battle.cs)
            UpdateDamage(dt * simulationRate, wrap);   // battle-damage mask (EffectsRenderer.Damage.cs)
            markClock += Mathf.Max(0f, dt * simulationRate);
            TickFlameGround(Mathf.Max(0f, dt * simulationRate));   // fb/buildingfire: flamethrower landings and napalm pools (EffectsRenderer.FlameGround.cs)
            TickBodies(Mathf.Max(0f, dt * simulationRate));   // fb/firelook: the persistent flame bodies' heat (EffectsRenderer.FireBodies.cs)
            AdvanceBodies(Mathf.Max(0f, dt), simulationRate > 0f);   // fb/firelook: and their flames' motion, on the effects clock (the strips' stop while paused)
            craters.Refresh(markClock); RefreshFieldCraters(); wrecks.Refresh(markClock); rubble.Refresh(markClock); RefreshDecals(markClock); RefreshTracks(markClock); RefreshFoxholes(markClock); UpdateBlightFx();
            UpdateFlashes(dt);   // effect lights (EffectsRenderer.Lights.cs)
            Shake = Mathf.Max(0, Shake - dt * 1.6f);
            Flash = Mathf.Max(0, Flash - dt * 1.2f);
            // particle core (world round 3): nothing is simulated here any more. The clock advances, finished
            // particles leave the rings' windows, and the vertex shader works out where every live one is.
            fxClock += Mathf.Max(0f, dt);
            if (fxClock > 16384f) { alphaRing.Rebase(8192f); alphaLong.Rebase(8192f); addRing.Rebase(8192f); addLong.Rebase(8192f); tongueRing.Rebase(8192f); fxClock -= 8192f; }
            alphaRing.Retire(fxClock); alphaLong.Retire(fxClock); addRing.Retire(fxClock); addLong.Retire(fxClock); TickTongues();
            camXNow = camX; periodNow = period; wrapNow = wrap;
            UpdateMushrooms(dt * simulationRate, camX, period, wrap);
            UpdateDistortions(dt);
            UpdateNuke();   // the strategic shock-front shake (EffectsRenderer.Nuke.cs)
        }

        public void Draw(WrapImages images)
        {
            FlushDamage();   // stamps into the battle-damage mask, before the ground draws read it
            UpdateFireLightMap();   // fb/firelook: every fire near the view in one light texture (EffectsRenderer.FireLightMap.cs)
            FlushLights();   // this frame's effect lights to the shaders (EffectsRenderer.Lights.cs)
            DrawFireGlow(images);   // the glowing ground under burning forest (EffectsRenderer.Wildfire.cs)
            craters.Draw(images);
            DrawFieldCraters(images);   // fb/craters
            DrawDecals(images);
            DrawBlightFx(images);   // blightfx: the Mire's tar stains and the cracks over the Worm (EffectsRenderer.BlightFx.cs)
            DrawTracks(images);   // vehicle tracks (EffectsRenderer.Tracks.cs)
            DrawFoxholes(images);   // R51: dug-in squads' pits (EffectsRenderer.Foxholes.cs)
            wrecks.Draw(images);
            rubble.Draw(images);
            DrawGroundWaves(images);
            DrawTerrainShocks(images);
            DrawFallingTrees(images);
            DrawDistortions(images);
            DrawMushrooms(images);   // the mushroom cloud volumes (EffectsRenderer.Mushroom)
            missileBodies?.DrawImages(images);
            DrawFlagRaises(images);
            DrawShells(images);   // mortar bombs and howitzer shells in flight (EffectsRenderer.Shells.cs)
            var bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            // shared particle uniforms: the wrap reference, the wind in Unity space, and the limits by Effects tier
            // (x: the largest a smoke puff may grow on screen, as a fraction of the screen height, the overdraw cap;
            // y: 1 = lit smoke with self-shadowing, High and Ultra effects)
            Shader.SetGlobalVector(FxWrapId, new Vector4(camXNow, periodNow, wrapNow ? 1 : 0, 0));
            var w = MapSpace.W(Wind);
            Shader.SetGlobalVector(FxWindId, new Vector4(w.x, w.y, w.z, 0));
            float tier = math.saturate((Intensity - .25f) / 1f);
            Shader.SetGlobalVector(FxLimitsId, new Vector4(math.lerp(.16f, .5f, tier), Intensity >= .9f ? 1 : 0, 0, 0));
            SetFlameLook();   // fb/flames: Billboard.shader's layered flame shading, off with -perf-off flames
            alphaLong.Draw(RenderResources.AlphaBlend, fxClock, bounds);   // smoke first: the flame bodies over it
            alphaRing.Draw(RenderResources.AlphaBlend, fxClock, bounds);
            DrawTongues(bounds);   // fb/firelook: the 3D flame tongues (EffectsRenderer.FlameTongues.cs)
            DrawBodies(bounds);   // fb/firelook: the persistent flame bodies (EffectsRenderer.FireBodies.cs)
            DrawFireVolumes(bounds, Time.unscaledDeltaTime);   // fb/firelook: the big fires' raymarched volumes (EffectsRenderer.FireVolumes.cs)
            DrawBuildingBurn(bounds);   // fb/buildingfire: burning buildings' char, window glow and soot (EffectsRenderer.BurnSurface.cs)
            addLong.Draw(RenderResources.Additive, fxClock, bounds);
            addRing.Draw(RenderResources.Additive, fxClock, bounds);
        }

        public void Dispose()
        {
            alphaRing.Dispose(); alphaLong.Dispose(); addRing.Dispose(); addLong.Dispose(); DisposeTongues(); DisposeFireVolumes(); DisposeBodies();
            craters.Dispose(); DisposeFieldCraters(); if (craterMaterial != null) UnityEngine.Object.Destroy(craterMaterial); if (craterTexture != null) UnityEngine.Object.Destroy(craterTexture); if (craterQuad != null) UnityEngine.Object.Destroy(craterQuad); wrecks.Dispose(); rubble.Dispose(); DisposeDecals(); DisposeDistortions(); DisposeTracks(); DisposeFoxholes();
            missileBodies?.Dispose(); DisposeShells(); DisposeTerrainShocks(); DisposeMushrooms(); DisposeDamage(); DisposeWildfire(); DisposeFallingTrees(); DisposeBlightFx(); DisposeFlagRaises();
            if (waveMesh != null) UnityEngine.Object.Destroy(waveMesh);
            if (waveMaterial != null) UnityEngine.Object.Destroy(waveMaterial);
            DisposeBuildingBurn();   // fb/buildingfire

        }
    }
}
