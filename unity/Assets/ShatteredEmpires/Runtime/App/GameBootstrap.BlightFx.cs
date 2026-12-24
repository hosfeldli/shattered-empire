using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Horde;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The Mire hurt (blightfx lane, 2026-12-22; Round 3 "Blight look" part A, the user: the Blight fights are not fun or
    /// visually exciting): the swarm visibly reacts to damage and fire, all client-side from the events and the field it
    /// already gets.
    ///   'throw' (a shell or bomb in the mass)  a crater that blows a clean hole, bodies thrown outward, husks and tar
    ///                                          stains, and the slick closing again over a few seconds (MireWounds);
    ///   'fire' at a knot (a Mire block)        machine guns and autocannons carve a lane through a dense front with
    ///                                          bodies stacked on its banks; every hit flashes (its colour by weapon)
    ///                                          and throws a wet puff; some of the hit fall as husks at the lane's edge;
    ///   a pile's height dropping sharply       (shot down, or the wall it climbed broken; a breach beaten) it slumps and
    ///                                          spills outward (MireWounds.ScanField);
    ///   burning hexes, fire lines, blazes      flames and a column of oily smoke that thickens with the kill rate,
    ///                                          charred husks, the slick scorched black and steaming after;
    ///   the Worm, Spore Spires                 the ground cracks and heaves before it surfaces, a core pulses while it is
    ///                                          up; a spire swells and glows at the tip before each glob, slumps when shot.
    /// PerfFlags.OffBlightFx (-perf-off blightfx) turns all of it off for a before shot. No per-frame allocation.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        MireWounds mireWounds;
        int mireWoundRev = -1;
        bool mireWoundsLive;
        float mireFireAt, mireHuskAcc;
        float lastCrackAt = -100f;
        float3 lastCrackAt3;
        float surfaceFxAt;
        readonly float4[] scorchBuf = new float4[32];
        System.Action<float, float, float> mireCollapseFx;
        System.Action<float3, float, float> wormSurfaceFx;
        System.Action<float3, float> wormCoreFx, spireTipFx;

        bool BlightFx => !SE.Runtime.PerfFlags.OffBlightFx;
        float BlightFxScale => Mathf.Clamp(rts.Distance / 16f, 1f, 2.6f);

        /// <summary>Per frame from PresentMire, before the slick and the bodies: the wounds into the heap, the callbacks set.</summary>
        void PresentBlightFx(MireField f, WorldModel world)
        {
            bool on = BlightFx;
            mireBodies.Fx = on;
            if (mireSpires != null) { mireSpires.Fx = on; mireSpires.TipFx = on ? spireTipFx ??= (p, s) => fx.SpireTip(p, s, BlightFxScale) : null; }
            if (!on)
            {
                mireBodies.Heap.Wounds = default;
                if (mireWoundsLive) { MireWounds.ClearGlobals(); mireWounds?.Clear(); mireWoundsLive = false; }
                return;
            }
            mireWounds ??= new MireWounds();
            mireWoundsLive = true;
            if (mireWoundRev != f.Revision)
            {
                mireWoundRev = f.Revision;
                mireCollapseFx ??= (x, z, amp) =>
                {
                    var w = session.World;
                    var p = new float3(x, w.GroundHeight(x, z) + (mireBodies != null ? mireBodies.HeapTop(x, z, time) : 0f), z);
                    if (Near(p, Mathf.Max(60f, rts.Distance * 3f))) { fx.MireCollapse(p, 1.05f, amp, BlightFxScale); audioDirector?.Play("blight_wet", p, .8f, 6f, 2, rts.Distance); }
                    mireBodies?.NoteThrow(w, x, z, .9f, Mathf.RoundToInt(50f * amp), time);
                };
                mireWounds.ScanField(f, time, mireCollapseFx);
            }
            mireWounds.Build(time, rts.Focus.x, rts.Focus.z, f.Period, f.Wrap);
            mireBodies.Heap.Wounds = mireWounds.Set;
            MirePrey(world);
            MireFireFx(f, world);
        }

        bool[] blightType = System.Array.Empty<bool>();

        /// <summary>The players' units near the view, at their drawn points, for the bodies to go for (MireBodies.Prey).</summary>
        void MirePrey(WorldModel world)
        {
            var store = session.Units;
            int nTypes = store.Types.Count;
            if (blightType.Length < nTypes)
            {
                blightType = new bool[nTypes + 8];
                for (int i = 0; i < nTypes; i++) blightType[i] = store.Types.Name(i).StartsWith("blight");
            }
            float camX = SE.Runtime.Rendering.ViewLod.EyeOr(rts.Cam).x;
            float reach = Mathf.Max(12f, rts.Distance * 1.6f), reach2 = reach * reach;
            int n = 0;
            var prey = mireBodies.Prey;
            foreach (var kv in store.SlotOf)
            {
                if (n >= prey.Length) break;
                if (!store.TryGet(kv.Key, out var u) || !u.Motion.Present || u.Motion.Altitude > .5f) continue;
                if (u.TypeIndex < 0 || u.TypeIndex >= blightType.Length || blightType[u.TypeIndex]) continue;
                float dx = world.Grid.DxWrap(rts.Focus.x, u.Motion.X), dz = u.Motion.Z - rts.Focus.z;
                if (dx * dx + dz * dz > reach2) continue;
                if (!units.TryGetPosition(store, kv.Key, out var xz)) continue;
                prey[n++] = new float2(world.Grid.NearX(xz.x, camX), xz.y);
            }
            mireBodies.PreyCount = n;
        }

        /// <summary>The Worm's and the spires' blightfx hooks (null when the effects are off), set before their Update.</summary>
        void BlightFxWorms()
        {
            if (mireWorms == null) return;
            bool on = BlightFx;
            mireWorms.Wounds = on ? mireWounds : null;
            mireWorms.CoreFx = on ? wormCoreFx ??= (p, pulse) => { if (Near(p, Mathf.Max(60f, rts.Distance * 3f))) fx.WormCore(p, pulse, BlightFxScale); } : null;
            mireWorms.SurfaceFx = on ? wormSurfaceFx ??= (p, r, s) =>
            {
                if (!Near(p, Mathf.Max(60f, rts.Distance * 3f))) return;
                // the cracks, once an eruption (a new spot, or a while since the last)
                if (time - lastCrackAt > 3f || math.distancesq(p.xz, lastCrackAt3.xz) > .25f)
                {
                    lastCrackAt = time; lastCrackAt3 = p;
                    fx.WormCracks(p, r);
                    audioDirector?.Play("blight_tremor", p, .9f, 12f, 3, rts.Distance);
                }
                if (time < surfaceFxAt) return;
                surfaceFxAt = time + .05f;
                fx.WormSurfacing(p, r, s, BlightFxScale);
            } : null;
        }

        /// <summary>Burning hexes near the view: flames and smoke by the kill rate, charred husks; scorch on the slick and its steam.</summary>
        void MireFireFx(MireField f, WorldModel world)
        {
            if (time < mireFireAt) return;
            float step = .15f;
            mireFireAt = time + step;
            float blend = f.Blend(time);
            // fb/mirescale (2026-12-24): the flames and oily smoke over the burning mass at their true size (they grew with the
            // zoom, up to 2.6x, and the smoke spread a black pall far wider than the fire); hits and globs keep BlightFxScale
            float reach = Mathf.Max(14f, rts.Distance * 1.5f), scale = 1f;
            int done = 0;
            for (int i = 0; i < f.ActiveCount && done < 40; i++)
            {
                int t = f.Active[i];
                bool burning = f.Burning(t), front = !burning && f.Scorched(t);
                if (!burning && !front) continue;
                float x = HexMath.CenterX(t, f.W), z = HexMath.CenterZ(t, f.W);
                float dx = world.Grid.DxWrap(rts.Focus.x, x), dz = z - rts.Focus.z;
                if (dx * dx + dz * dz > reach * reach) continue;
                float mass = f.Mass(t, blend);
                if (mass < 1f) continue;
                done++;
                // mire.js: a burning hex kills .45 of its mass a second (+ 4); the front pressed against one ~.35 of what presses in
                float rate = burning ? mass * .45f + 4f : mass * .12f;
                var p = new float3(x, world.GroundHeight(x, z), z);
                if (burning)
                {
                    fx.MireFireColumn(p, .75f, rate, scale);
                    mireWounds.AddScorch(x, z, .95f, time);
                    // the dead: a charred husk for every dozen or so burnt
                    mireHuskAcc += rate * step / 12f;
                }
                else
                {
                    // the fire line: flames along the front ranks pressed against the fire
                    if (UnityEngine.Random.value < .5f) fx.MireFireColumn(p + new float3(0, mireBodies.HeapTop(x, z, time), 0), .45f, rate, scale * .8f);
                    mireHuskAcc += rate * step / 20f;
                }
                while (mireHuskAcc >= 1f)
                {
                    mireHuskAcc -= 1f;
                    float a = UnityEngine.Random.value * 6.2832f, r = Mathf.Sqrt(UnityEngine.Random.value) * .8f;
                    float hx = x + Mathf.Cos(a) * r, hz = z + Mathf.Sin(a) * r;
                    mireBodies.AddHusk(world, hx, hz, true, time);
                    if (UnityEngine.Random.value < .3f) fx.MireTarStain(new float3(hx, 0, hz), .05f + UnityEngine.Random.value * .04f, true);
                }
            }
            mireHuskAcc = Mathf.Min(mireHuskAcc, 3f);
            // scorched slick steams as it cools
            int n = mireWounds.Scorches(scorchBuf, time);
            for (int i = 0; i < n; i++)
            {
                var s = scorchBuf[i];
                if (s.w < 1.5f || UnityEngine.Random.value > .45f) continue;   // still burning: the fire's own smoke
                float dx = world.Grid.DxWrap(rts.Focus.x, s.x), dz = s.y - rts.Focus.z;
                if (dx * dx + dz * dz > reach * reach) continue;
                float strength = Mathf.Clamp01(1f - s.w / MireWounds.ScorchLife);
                fx.MireSteam(new float3(s.x, world.GroundHeight(s.x, s.y) + mireBodies.HeapTop(s.x, s.y, time), s.y), s.z, strength);
            }
        }

        /// <summary>A 'fire' event: a shot at one of the Mire's knots carves, flashes and kills (false: not a knot, nothing done).</summary>
        bool BlightFxFire(CombatEvent e, WorldModel world)
        {
            if (!hordeState.IsMire) return false;
            var store = session.Units;
            if (!store.TryGet(e.Target, out var tu) || store.Types.Name(tu.TypeIndex) != "blight_mire") return false;
            // the alignment overlay (GameBootstrap.MireTruth.cs): where the round is drawn to land on the mass
            var from = EventPoint(e, true, 0);
            bool onMass = MireImpact(e, from, out var land);
            if (onMass) NoteMireShot(land.x, land.z); else if (e.HasDestination) NoteMireShot(e.Destination.X, e.Destination.Z);
            if (!BlightFx || mireWounds == null || mireBodies == null) return true;
            string wk = e.Weapon >= 0 ? ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "") : "";
            float weight; int colour;
            switch (wk)
            {
                case "mg": weight = 1f; colour = MireWounds.FlashMg; break;
                case "mg_light": weight = .85f; colour = MireWounds.FlashMg; break;
                case "coax": weight = .75f; colour = MireWounds.FlashMg; break;
                case "autocannon": weight = .9f; colour = MireWounds.FlashCannon; break;
                case "smg_team": weight = .5f; colour = MireWounds.FlashMg; break;
                case "flamer": weight = 0f; colour = MireWounds.FlashFlame; break;
                case "pistol": weight = .1f; colour = MireWounds.FlashRifle; break;
                default: weight = e.BurstRound > 0 ? 1f : .3f; colour = e.BurstRound > 0 ? MireWounds.FlashMg : MireWounds.FlashRifle; break;
            }
            var to = EventPoint(e, false, 0);
            float dx = world.Grid.DxWrap(from.x, to.x), dz = to.z - from.z, len = Mathf.Max(.05f, Mathf.Sqrt(dx * dx + dz * dz));
            dx /= len; dz /= len;
            if (weight > .2f) mireWounds.AddLaneHit(e.Shooter, from.x, from.z, to.x, to.z, weight, time);
            // where the round lands: on the front of the mass facing the gun (MireImpact, the same point the tracer ends at)
            float hx = onMass ? land.x : to.x - dx * .6f, hz = onMass ? land.z : to.z - dz * .6f;
            mireWounds.AddFlash(hx, hz, colour == MireWounds.FlashCannon ? .3f : .22f, colour, time);
            mireBodies.NoteHit(world, hx, hz, time);
            if (wk == "flamer") { mireWounds.AddScorch(to.x, to.z, .5f, time); mireBodies.AddHusk(world, hx, hz, true, time); return true; }
            var at = new float3(hx, world.GroundHeight(hx, hz) + mireBodies.HeapTop(hx, hz, time), hz);
            if (!Near(at, Mathf.Max(60f, rts.Distance * 3f))) return true;
            float scale = BlightFxScale;
            int puffs = colour == MireWounds.FlashMg ? 3 : colour == MireWounds.FlashCannon ? 2 : 1;
            for (int k = 0; k < puffs; k++)
            {
                float jx = (UnityEngine.Random.value - .5f) * .3f, jz = (UnityEngine.Random.value - .5f) * .3f;
                var pp = new float3(hx + jx, 0, hz + jz);
                pp.y = world.GroundHeight(pp.x, pp.z) + mireBodies.HeapTop(pp.x, pp.z, time);
                fx.MireHitPuff(pp, colour == MireWounds.FlashCannon ? 1 : colour == MireWounds.FlashRifle ? 3 : 0, scale);
            }
            // the dead: dropped at the edge of the lane (stacking on its banks), now and then a stain
            if (UnityEngine.Random.value < .35f + .3f * weight)
            {
                float side = UnityEngine.Random.value < .5f ? -1f : 1f, off = .22f + UnityEngine.Random.value * .12f;
                mireBodies.AddHusk(world, hx - dz * side * off, hz + dx * side * off, false, time);
            }
            if (UnityEngine.Random.value < .12f) fx.MireTarStain(new float3(hx, 0, hz), .06f + UnityEngine.Random.value * .05f);
            return true;
        }

        /// <summary>A 'throw' event (a shell or bomb blew a hole in the mass): the crater, the dead and the spray (killed: creatures killed).</summary>
        void BlightFxThrow(WorldModel world, float3 p, float radius, int killed)
        {
            if (!BlightFx || mireWounds == null || mireBodies == null) return;
            mireWounds.AddCrater(p.x, p.z, radius, time);
            mireWounds.AddFlash(p.x, p.z, Mathf.Max(.3f, radius), MireWounds.FlashCannon, time);
            mireBodies.NoteHit(world, p.x, p.z, time);
            int husks = Mathf.Clamp(killed / 6, 2, 16);
            for (int k = 0; k < husks; k++)
            {
                float a = UnityEngine.Random.value * 6.2832f, r = Mathf.Max(.3f, radius) * (.9f + .7f * UnityEngine.Random.value);
                mireBodies.AddHusk(world, p.x + Mathf.Cos(a) * r, p.z + Mathf.Sin(a) * r, false, time);
            }
            var at = new float3(p.x, world.GroundHeight(p.x, p.z) + mireBodies.HeapTop(p.x, p.z, time) * .3f, p.z);
            if (Near(at, Mathf.Max(60f, rts.Distance * 3f))) fx.MireCraterBlast(at, Mathf.Max(.3f, radius), BlightFxScale);
        }

        /// <summary>Burning ground ('blaze', a flamer's cone, napalm): the slick there is scorched black (and steams once it is out).</summary>
        void BlightFxBlaze(float x, float z, float r)
        {
            if (!BlightFx || mireWounds == null) return;
            mireWounds.AddScorch(x, z, Mathf.Max(.3f, r * 1.2f), time);
        }

        /// <summary>A breach pile beaten (the 'mmove' stage 2): it slumps and spills outward instead of shrinking in place.</summary>
        void BlightFxPileBeaten(WorldModel world, float x, float z)
        {
            if (!BlightFx || mireWounds == null) return;
            mireWounds.AddCollapse(x, z, 1.25f, 1.25f, time);
            var p = new float3(x, world.GroundHeight(x, z) + (mireBodies != null ? mireBodies.HeapTop(x, z, time) : 0f), z);
            fx.MireCollapse(p, 1.25f, 1.25f, BlightFxScale);
            mireBodies?.NoteThrow(world, x, z, 1.1f, 80, time);
        }
    }
}
