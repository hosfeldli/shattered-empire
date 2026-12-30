using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/battlefx (2026-12-25, user: "do a pass to improve the visuals of all destruction and battles"): persistent smoke
    /// over what is still burning. Before this, only the moment of a kill raised a column (a vehicle or building emitter,
    /// 48 at most, gone after a minute or two); what the server kept burning (a burning wreck, a damaged building's
    /// breach, a freshly fallen ruin) only drew a small fire with a thin, short-lived puff, so a fought-over field read as
    /// clean at tactical zoom. Now each such source feeds a sun-lit smoke column of blast-sprite billows that climbs, leans
    /// downwind and thins: an oily black one over burning fuel, ash grey over a burning building, a thin grey thread over a
    /// burnt-out hull, a pale masonry-dust and smoke drift over fresh ruins. Fed from the bootstrap's fire loop (a call
    /// every .15 s per source in reach), each call emits at most one billow; columns are skipped where an event emitter
    /// already pours one, off the view, and thinned as the shared ring fills. -perf-off plumes: the old fires and puffs.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        public const int PlumeOil = 0, PlumeAsh = 1, PlumeThread = 2, PlumeRuin = 3;

        /// <summary>True when an event emitter (a kill's burning wreck or a collapse's smoke) already pours a column within r.</summary>
        bool EmitterNear(float3 p, float r)
        {
            float rr = r * r;
            for (int i = 0; i < emitterCount; i++)
            {
                ref var e = ref emitters[i];
                if (e.Kind == EmitterAcid || e.Kind == EmitterFire) continue;
                float dx = e.Point.x - p.x, dz = e.Point.z - p.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                if (dx * dx + dz * dz < rr) return true;
            }
            return false;
        }

        /// <summary>
        /// One tick of a persistent column at map point p (call about seven times a second per source). size: the source's
        /// size (a wreck ~.15-.2, a building's breach .3-.55, a ruin heap's radius); vigour 0..1 thins it as it dies.
        /// </summary>
        public void Plume(float3 p, float size, int kind, float vigour = 1f)
        {
            if (PerfFlags.OffPlumes || vigour <= 0f) return;
            BlastLod(p, out float zoomOut, out bool offView);
            if (offView) return;
            float load = AlphaLoad;
            if (load > .85f) return;
            // a billow every .35-.6 s per column (fewer zoomed far out, where each one is drawn larger)
            float rate = (kind == PlumeThread ? .26f : kind == PlumeRuin ? .3f : .42f) * (1f - zoomOut * .45f) * (load > .6f ? .5f : 1f);
            if (R() > rate) return;
            // fxweak: from tactical zoom out a column widens (a hull's thread most), so it still reads at operational zoom
            float plume = 1f + zoomOut * 1.6f + WideK * (kind == PlumeThread ? 1f : kind == PlumeAsh ? .35f : .55f);
            float floor = GroundOr(p);
            float wob = (R() - .5f) * .04f;
            switch (kind)
            {
                case PlumeOil:
                {
                    // burning fuel and ammunition: a dark, oily root that climbs, widens and greys as it thins downwind
                    float g = .07f + R() * .04f;
                    EmitBlast(p + new float3(wob, .05f, -wob), Wind * .14f + new float3(wob, .32f + R() * .1f, -wob), (.14f + size * .4f) * plume, (.34f + size * .6f) * plume,
                        7f + R() * 3f, new float3(g, g * .95f, g * .9f), new float3(.40f, .39f, .38f), (.6f * vigour + .12f), 0f, .28f, .07f,
                        26f + R() * 14f, false, .5f, floor - .05f);
                    break;
                }
                case PlumeAsh:
                {
                    // a burning building: ash grey-brown billows boiling out of the breach and leaning into a tall column
                    float g = .24f + R() * .08f;
                    EmitBlast(p + new float3((R() - .5f) * size * .35f, size * .15f, (R() - .5f) * size * .35f), Wind * .12f + new float3(wob, .24f + R() * .08f, -wob),
                        size * (.6f + R() * .3f) * plume, size * .75f * plume, 8f + R() * 3.5f, new float3(g, g * .96f, g * .9f), new float3(.58f, .56f, .53f),
                        .5f * vigour + .08f, 0f, .3f, .05f, 26f + R() * 14f, false, .5f, floor - .05f);
                    break;
                }
                case PlumeThread:
                {
                    // a burnt-out hull: a thin grey thread drifting off downwind
                    float g = .32f + R() * .08f;
                    EmitBlast(p + new float3(wob, .04f, -wob), Wind * .16f + new float3(wob, .18f + R() * .06f, -wob), .09f * plume, .18f * plume,
                        6f + R() * 2.5f, new float3(g, g * .97f, g * .93f), new float3(.6f, .59f, .57f), .4f * vigour + .06f, 0f, .3f, .04f,
                        28f + R() * 12f, false, .5f, floor - .04f);
                    break;
                }
                default:
                {
                    // a fresh ruin: smoke out of the wreckage and pale masonry dust hanging low over the heap
                    bool dust = R() < .4f;
                    float g = dust ? .52f + R() * .08f : .3f + R() * .07f;
                    var at = p + new float3((R() - .5f) * size * 1.1f, .04f, (R() - .5f) * size * 1.1f);
                    EmitBlast(at, Wind * (dust ? .18f : .11f) + new float3(wob, dust ? .05f : .2f + R() * .06f, -wob), size * (dust ? .9f : .55f) * plume, size * (dust ? .5f : .7f) * plume,
                        (dust ? 6f : 8f) + R() * 3f, new float3(g, g * .95f, g * .88f), new float3(.62f, .6f, .56f), (dust ? .34f : .42f) * vigour + .05f, 0f, dust ? .6f : .3f, dust ? .01f : .05f,
                        26f + R() * 14f, false, .5f, floor - .05f);
                    // now and then a lick of flame and a spark from the burning timbers in it
                    if (!dust && R() < .25f) Fire(at, math.min(.16f, size * .3f), false);
                    break;
                }
            }
        }

        /// <summary>
        /// A burning wreck the server keeps (persistent: the fire loop calls it while the hull burns): a bigger fire, fuel
        /// burning on the ground round it, and its oily column (unless the kill's own emitter is still pouring one).
        /// </summary>
        public void WreckBurn(float3 p, float seed, float yaw = float.NaN, string type = null)
        {
            if (PerfFlags.OffPlumes) { Fire(p, .15f); return; }
            // fb/firelook: the hull burns as one persistent smooth flame from its hatches and deck (FireBodies.cs)
            // fb/buildingfire: from its own deck and hatches by its heading and type (VehFx.cs); a guessed heading put the
            // flames beside the hull, hanging over the ground
            if (BodiesOn && !PerfFlags.OffVehFire2) HullFire(0x20000000 ^ ((int)(seed * 1e6f) << 2), new float3(p.x, GroundOr(p), p.z), yaw, type, .8f);
            else if (BodiesOn) { KeepFlame(0x20000000 ^ (int)(seed * 1e6f), BodyHull, p - new float3(0, .01f, 0), .05f, .15f, .6f); if (R() < .3f) Fire(p, .12f); }
            else Fire(p, .19f);
            // spilt fuel burning on the ground beside the hull: fb/buildingfire rework, one low lasting flamelet (its root in the
            // ground) against the hull's side by its rear, only where the heading is known (round a guessed one it stood off
            // in the air beside the wreck)
            if (BodiesOn && !PerfFlags.OffVehFire2)
            {
                if (!float.IsNaN(yaw) && seed > .35f)
                {
                    int wk = 0x20000000 ^ ((int)(seed * 1e6f) << 2);
                    bool tracked = type == null || type.Contains("tank") || type.Contains("ifv") || type.Contains("apc") || type.Contains("artillery") || type.Contains("spg");
                    float len = tracked ? .26f : .2f, wid = tracked ? .13f : .1f;
                    var f = new float3(math.sin(yaw), 0, math.cos(yaw));
                    var sd = new float3(f.z, 0, -f.x);
                    var g = new float3(p.x, 0, p.z) - f * (len * (.2f + .2f * seed)) + sd * ((seed > .67f ? 1f : -1f) * wid * .62f);
                    g.y = GroundOr(g) - .015f;
                    PutFlame(0x24000000 ^ wk, ElFlamelet, BodyGround, g, new float3(0, 1, 0), .06f, .05f + .025f * Surge(wk, 70), .5f + .2f * Surge(wk, 80));
                }
            }
            else if (R() < .45f)
            {
                float a = seed * 6.283f + (R() < .5f ? 0f : 2.4f), d = .1f + seed * .06f;
                var g = new float3(p.x + math.cos(a) * d, 0, p.z + math.sin(a) * d);
                g.y = GroundOr(g) + .01f;
                Fire(g, .07f + R() * .03f, false);
            }
            // fb/firelook: white-grey over a vehicle fire; the rework (the research report: a burning vehicle under a black column): oily black
            if (!EmitterNear(p, .25f)) { SmokeThin(out float wt, out float wc); Plume(p, .18f * math.lerp(1f, wt, .6f), BodiesOn && PerfFlags.OffVehFire2 ? PlumeAsh : PlumeOil, math.lerp(1f, wc, .6f)); }   // fb/buildingfire: a little thinner at combat zoom (the user: the rising smoke blocks a lot of the screen)
        }
    }
}
