using Unity.Mathematics;
using UnityEngine;
using SE.Runtime.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Indirect-fire rounds in flight (2026-11-19, user: "increase the shell size of mortars slightly so they are more
    /// visible, or mortar like projectiles"). Mortar bombs and howitzer shells were a .007 tracer glow like bullets; now
    /// each is a small dark body pointed along its arc (a finned teardrop bomb for the mortar, a banded ogive shell, a
    /// little larger, for the howitzer), drawn larger than true scale so it reads at gameplay zoom, with a faint short
    /// smoke wisp behind it. No glow: they are not missiles.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        InstanceBatch mortarBodies, shellBodies;
        static Mesh mortarBombMesh, artilleryShellMesh;
        /// <summary>Drawn length (world units) of a mortar bomb and of a howitzer shell; true size would be ~.024 / ~.035.</summary>
        const float MortarBombSize = .052f, ArtilleryShellSize = .064f, EmplacementShellSize = .078f;

        static Mesh MortarBomb() => mortarBombMesh ??= new MeshBuilder()
            // along +z, about 1 unit long: tail boom and fins, the fat teardrop body, a short fuze
            .Beam(new Vector3(0, 0, -.58f), new Vector3(0, 0, -.30f), .045f, .05f, 8, Color.white)
            .Box(new Vector3(0, -.13f, -.52f), new Vector3(.018f, .26f, .16f), Color.white)
            .Box(new Vector3(0, -.009f, -.52f), new Vector3(.26f, .018f, .16f), Color.white)
            .Beam(new Vector3(0, 0, -.32f), new Vector3(0, 0, .08f), .07f, .155f, 10, Color.white)
            .Beam(new Vector3(0, 0, .08f), new Vector3(0, 0, .36f), .155f, .05f, 10, Color.white)
            .Beam(new Vector3(0, 0, .36f), new Vector3(0, 0, .44f), .05f, .025f, 6, new Color(.8f, .72f, .45f))
            .Build("Mortar bomb");

        static Mesh ArtilleryShell() => artilleryShellMesh ??= new MeshBuilder()
            // along +z: a flat-based cylinder, the copper driving band, an ogive nose and its fuze
            .Beam(new Vector3(0, 0, -.5f), new Vector3(0, 0, .12f), .13f, .13f, 10, Color.white)
            .Beam(new Vector3(0, 0, -.40f), new Vector3(0, 0, -.33f), .142f, .142f, 10, new Color(.85f, .55f, .32f), false)
            .Beam(new Vector3(0, 0, .12f), new Vector3(0, 0, .44f), .13f, .035f, 10, Color.white)
            .Beam(new Vector3(0, 0, .44f), new Vector3(0, 0, .52f), .035f, .015f, 6, new Color(.8f, .72f, .45f))
            .Build("Artillery shell");

        /// <summary>fb/jank: how dark the hour is (0 day .. 1 night; GameBootstrap from Atmosphere.Gloom): shell trails glow brighter.</summary>
        public float Gloom;

        /// <summary>
        /// fb/jank (2026-12-27): the howitzer's launch angle (rad) for a range (map units): ~34 deg close in, rising to ~57 deg at
        /// long range. The SP gun's barrel lays to it (UnitRenderer.GunLay.cs) and the shell's arc is built from it.
        /// </summary>
        public static float HowitzerLay(float range) => math.clamp(.6f + range * .055f, .6f, 1f);

        /// <summary>Whether a bore axis can carry a shell toward the target: pointing up and within ~60 deg of it in heading.</summary>
        /// <param name="flat">fb/polishmove: a direct-fire round (the towed gun's): its bore may lie level or point a little down</param>
        static bool BoreUsable(float3 from, float3 to, float3 axis, out float tan, bool flat = false)
        {
            tan = 0f;
            float ah = math.length(axis.xz);
            var d = to.xz - from.xz;
            float dh = math.length(d);
            if (ah < .05f || axis.y < (flat ? -.3f : .05f) || dh < .05f || math.dot(axis.xz / ah, d / dh) < .5f) return false;
            tan = axis.y / ah;
            return true;
        }

        /// <summary>
        /// fb/jank: the howitzer shell's apex height (Flight.Arc) for the parabola that leaves at the gun's lay: along the bore
        /// when it is given (the SP gun as drawn), else at <see cref="HowitzerLay"/> for the range (the emplacement).
        /// </summary>
        static float HowitzerArc(float3 from, float3 to, float3 axis)
        {
            float dh = math.length(to.xz - from.xz), dy = to.y - from.y;
            if (!BoreUsable(from, to, axis, out float tan)) tan = math.tan(HowitzerLay(dh));
            return math.clamp((dh * tan - dy) * .25f, .1f, 5.5f);
        }

        /// <summary>
        /// fb/jank: a shell starts out exactly along its gun's bore. The parabola's start is bent onto the bore by a term that
        /// vanishes, with its slope, at the target (FlightPosition: + Bend t(1-t)^2), so a turret still swinging or a hull on a
        /// slope never shows the round leaving sideways out of the barrel; the shell still lands where the server says.
        /// </summary>
        static void LayAlongBore(ref Flight f, float3 axis, bool flat = false)
        {
            if (!BoreUsable(f.From, f.To, axis, out _, flat)) return;
            var v0 = f.To - f.From + Up * (4f * f.Arc);
            f.Bend = math.normalize(axis) * math.length(v0) - v0;
            f.Laid = true;
        }

        void BeginShells()
        {
            mortarBodies ??= new InstanceBatch(MortarBomb(), RenderResources.Instanced, 64) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f) };
            shellBodies ??= new InstanceBatch(ArtilleryShell(), RenderResources.Instanced, 64) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f) };
            mortarBodies.Clear(); shellBodies.Clear();
        }

        void EndShells() { mortarBodies?.MarkDirty(); shellBodies?.MarkDirty(); }

        void DrawShells(WrapImages images) { mortarBodies?.DrawImages(images); shellBodies?.DrawImages(images); }

        void DisposeShells() { mortarBodies?.Dispose(); shellBodies?.Dispose(); mortarBodies = shellBodies = null; }

        /// <summary>The Artillery Emplacement's heavy gun: a long muzzle flash, a ring of blast smoke and a drifting cloud.</summary>
        public void ArtilleryBlast(float3 p, float3 direction)
        {
            var forward = math.normalizesafe(new float3(direction.x, 0, direction.z), new float3(0, 0, 1));
            Emit(p + forward * .05f, float3.zero, .05f, 0, .09f, new float3(1, .85f, .45f), new float3(.95f, .35f, .06f), 1f, true, 1.4f, 0, 0, Streak, forward * .3f);
            Emit(p + forward * .03f, float3.zero, .07f, .1f, .08f, new float3(1, .8f, .45f), new float3(.9f, .4f, .1f), .8f, true, 1f);
            for (int k = 0; k < 6; k++)
            {
                float a = k * math.PI / 3f;
                var side = new float3(math.sin(a), 0, math.cos(a));
                Emit(p + side * .03f, side * .22f + forward * .12f + new float3(0, .05f, 0), .06f, .28f, 1.4f,
                    new float3(.55f, .54f, .5f), new float3(.66f, .65f, .62f), .26f, false, 0, 1.6f, .03f);
            }
            Emit(p + forward * .08f, Wind * .1f + new float3(0, .08f, 0), .12f, .5f, 2.2f, new float3(.5f, .5f, .48f), new float3(.64f, .64f, .62f), .28f, false, 0, 1f, .04f);
            FlashLight(p, .8f);
        }

        /// <summary>One frame of a shell's flight: the body along the arc, a puff of thin smoke every few lengths.</summary>
        void ShellTravel(ref Flight f, float3 p, float3 heading, float moved)
        {
            bool mortar = f.Shell == 1;
            // R29 (2026-12-18): drawn larger as the camera pulls out, with a faint fuze-tracer glow and a longer smoke line, so
            // the arc still reads at long zoom
            float far = math.saturate((ViewDistance - 25f) / 70f);
            float size = (mortar ? MortarBombSize : f.Shell == 3 ? EmplacementShellSize : ArtilleryShellSize) * (1f + far * 1.4f);
            if (far > .01f) Emit(p, float3.zero, size * .5f, 0, .04f, new float3(1f, .88f, .62f), new float3(1f, .62f, .3f), .45f * far, true, 1.4f);
            var rot = quaternion.LookRotationSafe(MapSpace.W(heading), new float3(0, 1, 0));
            var color = mortar ? new float4(.24f, .26f, .22f, 0) : new float4(.33f, .34f, .30f, 0);
            (mortar ? mortarBodies : shellBodies).Add(InstanceData.TRS(MapSpace.W(p), rot, new float3(size), color));
            if (!PerfFlags.OffShellTrail) ShellTrail(ref f, p, heading, moved, size, far, mortar);
            f.TrailDistance += moved;
            if (f.TrailDistance < size * 1.6f || f.Age < .05f) return;
            f.TrailDistance = 0;
            Emit(p - heading * size * .6f, Wind * .06f, size * .28f, size * .9f, (mortar ? .45f : .55f) * (1f + far * 1.6f),
                new float3(.70f, .70f, .68f), new float3(.62f, .63f, .63f), (mortar ? .16f : .2f) * (1f + far * .5f), false, 0, .6f, .01f);
        }

        /// <summary>
        /// fb/jank (2026-12-27, user: shells "need a slight trail on them ... so they can be more easily tracked"): a faint
        /// thread of smoke laid along the path the shell flew this frame (a stretched puff from where it was to where it is,
        /// so the line is unbroken at any frame rate), lingering under a second and drifting with the wind, and a short warm
        /// fuze/heat streak at the shell that is barely there by day and glows at dusk and night. Thicker and longer-lived as the
        /// camera pulls out so the arc still reads at the operational zoom. Budget: two pooled particles per shell per frame,
        /// the smoke skipped while the smoke ring is over 80% full. -perf-off shelltrail.
        /// </summary>
        void ShellTrail(ref Flight f, float3 p, float3 heading, float moved, float size, float far, bool mortar)
        {
            if (f.Age < .03f || moved <= 1e-5f) return;
            if (!PerfFlags.OffShellTrail2) { ShellTrail2(ref f, p, moved, size, mortar); return; }
            var seg = p - f.Last;
            float zoom = 1f + far * 1.8f;
            // the fuze glow: a short warm streak behind the shell (brighter in the dark)
            float glow = (.16f + .5f * Gloom) * (mortar ? .8f : 1f);
            Emit(p - seg * .5f, float3.zero, size * .16f * zoom, 0, .05f, new float3(1f, .78f, .45f), new float3(1f, .5f, .2f), glow, true, 1.6f, 0, 0, Streak, seg * 1.6f);
            if (AlphaLoad > .8f) return;
            // the smoke thread: pale and thin, lingering a little longer for the heavy shell
            float life = (mortar ? .55f : .8f) * (1f + far * .8f);
            var c0 = math.lerp(new float3(.80f, .80f, .78f), new float3(.62f, .62f, .64f), Gloom);
            Emit(p - seg * .5f, Wind * .05f + new float3(0, .01f, 0), size * .13f * zoom, size * .55f * zoom, life,
                c0, c0 * .92f, (mortar ? .16f : .2f) * (1f + far * .4f), false, 0, .8f, .004f, Streak, seg);
        }

        /// <summary>fb/polishfx (2026-12-28): the eye's map position and the world size of one screen pixel one unit from it
        /// (2 tan(fov / 2) / screen height), set per frame by GameBootstrap, so a trail can be drawn a steady few pixels wide.</summary>
        public float3 EyeMap;
        public float PixelAngle = 7.5e-4f;

        /// <summary>World units per screen pixel at a map point (its distance from the eye times <see cref="PixelAngle"/>).</summary>
        float PixelAt(float3 p)
        {
            float dx = p.x - EyeMap.x, dy = p.y - EyeMap.y, dz = p.z - EyeMap.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
            return math.sqrt(dx * dx + dy * dy + dz * dz) * PixelAngle;
        }

        /// <summary>
        /// fb/polishfx (2026-12-28, user: the "slight trail" should make shells easy to track): the trail was a fixed world width,
        /// so at the trailer's artillery distance it was a sub-pixel thread and right after launch, up close, a bright thick beam.
        /// Now its width follows the shell's distance from the eye (about two pixels, never wider than a fifth of the shell up
        /// close nor under a twentieth of it), a little denser and greyer further out so it holds against sky and grass, and it
        /// fades in over its first fifth of a second out of the muzzle. The warm fuze streak is gone up close (it only glows past a
        /// few metres, and in the dark). Same two pooled particles per shell per frame. -perf-off shelltrail2: the fixed width.
        /// </summary>
        void ShellTrail2(ref Flight f, float3 p, float moved, float size, bool mortar)
        {
            var seg = p - f.Last;
            float px = PixelAt(p);
            float width = math.clamp(px * 2.1f, size * .05f, size * .2f + px * 1.2f);
            float away = math.saturate((px / PixelAngle - 1.2f) / 10f);   // 0 within ~1 m of the eye .. 1 from ~11 m
            float born = math.saturate((f.Age - .03f) / .18f);
            // the fuze glow: none up close, a short warm streak from a few metres out, brighter at dusk and night
            float glow = (.12f + .45f * Gloom) * (mortar ? .8f : 1f) * math.saturate((away - .15f) * 2.5f) * born;
            if (glow > .01f) Emit(p - seg * .5f, float3.zero, width * .9f, 0, .05f, new float3(1f, .78f, .45f), new float3(1f, .5f, .2f), glow, true, 1.3f, 0, 0, Streak, seg);
            if (AlphaLoad > .8f) return;
            // the smoke thread: a pale grey line (greyer in the dark), lingering longer and a little denser further out
            float life = (mortar ? .6f : .9f) * (1f + away * .7f);
            var c0 = math.lerp(new float3(.74f, .74f, .72f), new float3(.6f, .6f, .62f), math.max(Gloom, away * .4f));
            float alpha = math.lerp(.12f, .3f, away) * (mortar ? .85f : 1f) * born;
            Emit(p - seg * .5f, Wind * .05f + new float3(0, .01f, 0), width, width * 2.2f, life, c0, c0 * .94f, alpha, false, 0, .8f, .004f, Streak, seg);
        }

        /// <summary>
        /// fb/jank (2026-12-27, user: artillery shells "don't feel powerful enough when launched"): a howitzer's firing. A long
        /// flash out along the bore (not level), a fireball and the muzzle brake's side jets, a smoke ring rolling out round the
        /// muzzle, a tall gas cloud, and on the ground a shock ring of dust with a heavier kick forward under the barrel, debris
        /// specks and a lasting low dust pall; a strong light and a camera shake by distance (ShakeAt). Every part is scaled up
        /// as the camera pulls out (FlashScale), so the launch still reads at the tactical zoom. -perf-off gunblast: the old ring.
        /// </summary>
        public void HowitzerLaunch(float3 muzzle, float3 bore, float3 target, float groundY, bool emplacement)
        {
            var aim = math.normalizesafe(bore, math.normalizesafe(target - muzzle, new float3(0, 0, 1)));
            var forward = math.normalizesafe(new float3(aim.x, 0, aim.z), new float3(0, 0, 1));
            var side = math.normalizesafe(math.cross(new float3(0, 1, 0), aim), new float3(1, 0, 0));
            var up = math.cross(aim, side);
            float s = math.min(FlashScale, 2.4f) * (emplacement ? 1.2f : 1f);
            var hot = new float3(1f, .88f, .52f); var cool = new float3(1f, .42f, .08f);
            // flash: a long streak along the bore, a fat core and a short cone of burning gas
            // fb/polishfx: the streak a little shorter and thinner (up close it read as a thick white beam leaving the gun)
            if (PerfFlags.OffArtyFlash) Emit(muzzle + aim * .07f * s, float3.zero, .055f * s, 0, .11f, hot, cool, 1f, true, 1.9f, 0, 0, Streak, aim * .5f * s);
            else Emit(muzzle + aim * .06f * s, float3.zero, .04f * s, 0, .09f, hot, cool, .95f, true, 1.6f, 0, 0, Streak, aim * .34f * s);
            Emit(muzzle + aim * .04f * s, float3.zero, .10f * s, .3f * s, .1f, hot, cool, .95f, true, 1.5f);
            for (int k = 0; k < 5; k++)
                Emit(muzzle + aim * .05f, aim * (1.3f + R()) * s + RandDir() * .25f, .026f * s, .05f, .13f, hot, cool, .9f, true, 1.6f, 3f);
            // the muzzle brake's side jets
            for (int j = -1; j <= 1; j += 2)
                Emit(muzzle + side * j * .02f, side * j * (.45f + R() * .15f) * s + aim * .1f, .05f * s, .32f * s, 1.1f + R() * .4f,
                    new float3(.64f, .63f, .60f), new float3(.74f, .73f, .71f), .34f, false, 0, 2.4f, .03f);
            // the smoke ring: puffs thrown out round the bore, then drifting forward and up
            for (int k = 0; k < 8; k++)
            {
                float a = k * math.PI * .25f + R() * .3f;
                var radial = side * math.cos(a) + up * math.sin(a);
                Emit(muzzle + aim * .06f * s + radial * .02f * s, radial * .32f * s + aim * .22f * s + new float3(0, .03f, 0), .04f * s, .22f * s, 1.5f + R() * .5f,
                    new float3(.70f, .69f, .66f), new float3(.78f, .77f, .75f), .3f, false, 0, 2.6f, .025f);
            }
            // the gas cloud that hangs ahead of the gun
            Emit(muzzle + aim * .14f * s, Wind * .1f + aim * .14f + new float3(0, .07f, 0), .11f * s, .6f * s, 2.6f, new float3(.60f, .59f, .56f), new float3(.71f, .70f, .68f), .32f, false, 0, 1.1f, .04f);
            // the ground: a shock ring of dust, a heavier kick forward under the barrel, debris specks and a low pall
            var ground = new float3(muzzle.x, groundY + .01f, muzzle.z);
            var dust = new float3(.55f, .49f, .40f);
            Emit(ground, float3.zero, .05f * s, .55f * s, .32f, dust * 1.2f, dust, .38f, false, 0, 0, 0, Ring);
            for (int k = 0; k < 10; k++)
            {
                float a = (k + R() * .5f) * math.PI * .2f;
                var dir = new float3(math.sin(a), 0, math.cos(a));
                float push = .2f + math.max(0f, math.dot(dir, forward)) * .32f;
                Emit(ground + dir * .03f, dir * push * s + new float3(0, .04f, 0), .03f * s, .16f * s, 1.1f + R() * .6f,
                    dust, new float3(.63f, .59f, .51f), .3f, false, 0, 2.2f, .012f);
            }
            for (int k = 0; k < 6; k++)
                EmitCore(ground + forward * .06f, (forward * (.4f + R() * .4f) + RandDir() * .3f + new float3(0, .5f, 0)) * s, .006f * s, 0, .6f,
                    new float3(.3f, .27f, .22f), new float3(.3f, .27f, .22f), .9f, false, 0, .4f, -.9f, Puff, default, false, groundY, false);
            Emit(ground + forward * .12f * s, Wind * .08f + forward * .05f, .14f * s, .45f * s, 3.2f, dust * 1.1f, new float3(.66f, .62f, .55f), .18f, false, 0, 1f, .008f);
            // fb/polishfx (2026-12-28): the launch light lit the whole close scene for a frame (intensity 4, reach 2.3, gone in
            // a few frames): now half the strength, under half the reach, raised a little above the muzzle (so the ground under
            // the gun is not burnt white) and fading smoothly over a third of a second. -perf-off artyflash: as before
            if (PerfFlags.OffArtyFlash) FlashLight(muzzle, emplacement ? 1.3f : 1.1f);
            else FlashLight(muzzle + aim * .04f, emplacement ? 2.1f : 1.8f, emplacement ? 1.2f : 1.0f, .2f, .34f, 8.5f, FlashColor);
            ShakeAt(muzzle, emplacement ? .07f : .055f);
        }

        /// <summary>
        /// R29 (2026-12-18): the firing of a mortar, field gun or self-propelled howitzer. A flash (straight up out of a mortar
        /// tube, forward from a gun), the muzzle gas, and a ring of dust thrown off the ground round the piece by the blast.
        /// </summary>
        public void GunDustRing(float3 muzzle, float3 direction, bool mortar, float groundY)
        {
            var forward = math.normalizesafe(new float3(direction.x, 0, direction.z), new float3(0, 0, 1));
            var up = new float3(0, 1, 0);
            var aim = mortar ? math.normalizesafe(up * 2.4f + forward) : forward;
            Emit(muzzle + aim * .02f, float3.zero, mortar ? .022f : .03f, 0, .06f, new float3(1, .9f, .55f), new float3(1f, .5f, .12f), .95f, true, 1.5f, 0, 0, Streak, aim * (mortar ? .12f : .18f));
            Emit(muzzle + aim * .03f, aim * .25f + Wind * .05f, mortar ? .03f : .04f, .14f, .9f, new float3(.62f, .61f, .58f), new float3(.72f, .71f, .69f), .3f, false, 0, 2.4f, .02f);
            var ground = new float3(muzzle.x, groundY + .008f, muzzle.z);
            int n = mortar ? 6 : 8;
            for (int k = 0; k < n; k++)
            {
                float a = (k + R() * .5f) * math.PI * 2f / n;
                var side = new float3(math.sin(a), 0, math.cos(a));
                float push = mortar ? .14f : .18f + math.max(0, math.dot(side, forward)) * .16f;   // a gun throws its dust forward
                Emit(ground + side * .02f, side * push + new float3(0, .03f, 0), mortar ? .02f : .028f, mortar ? .09f : .13f, .9f + R() * .4f,
                    new float3(.52f, .46f, .37f), new float3(.62f, .58f, .50f), mortar ? .2f : .24f, false, 0, 2.2f, .01f);
            }
        }
    }
}
