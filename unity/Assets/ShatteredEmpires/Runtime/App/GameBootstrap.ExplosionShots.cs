using System;
using System.Collections;
using SE.Runtime.Effects;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Explosions lane (2026-12-22): the blast an 'impact' event draws, by calibre (shared by the event stream and the
    /// explosions lab below), and the -fb-shots 'explosions' capture group: a lab that sets off every kind of blast in the
    /// game on open ground near the staging's field and frames each mid-explosion at close and tactical zoom (flash,
    /// fireball, debris, lingering smoke), then a heavy barrage at tactical and operational zoom with frame times logged.
    /// The lab calls the same effect entry points the event stream does, so a before build and an after build frame the
    /// same moments. Inert unless launched with -fb-shots and -fb-only explosions (or no -fb-only).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        /// <summary>
        /// The blast of an 'impact' event that is not an air burst or a grenade: a squad's rocket at man scale, a tank's HE
        /// round with its ring out to the blast radius, else a shell, bomb or missile sized by its blast radius.
        /// </summary>
        void PresentBlastImpact(string weapon, float3 p, float radius, int biome, bool rocket)
        {
            if (rocket) { fx.RocketHit(p, biome); audioDirector?.Play("explosion", p, .6f, 4f, 2, rts.Distance); return; }
            // a tank's high-explosive round (2026-11-20, server def.blast): a fireball and a ring out to its blast radius
            if (radius > 0 && weapon == "cannon")
            {
                fx.TankShellBlast(p, radius, radius > .5f);
                audioDirector?.Play("explosion_big", p, 1f, 6f, 3, rts.Distance);
                return;
            }
            // explosions lane: drawn by calibre (a mortar bomb, a howitzer shell, an aircraft bomb, a missile), heard by it too
            fx.Shell(p, weapon, radius, biome);
            float scale = Mathf.Max(0.6f, radius > 0 ? radius * 1.4f : 0.7f);
            if (!session.ActionRts) fx.Crater(p, .16f * scale + .06f);   // the client copy of the server's addCrater
            var calibre = EffectsRenderer.CalibreOf(weapon, radius);
            audioDirector?.Play(calibre.D >= .42f ? "explosion_big" : "explosion", p, Mathf.Min(1f, .7f + calibre.D * .6f), 5f + calibre.D * 4f, 3, rts.Distance);
        }

        IEnumerator ExplosionShots(Vector3 field, Action<Vector3, float, float, float> cam, Func<float, IEnumerator> wait, Func<string, IEnumerator> shot)
        {
            var w = session.World; var g = w.Grid;
            var spot = MireSpot(field + new Vector3(5f, 0, 5f));
            Debug.Log("FB-SHOTS explosions lab at " + spot);
            float3 At(Vector3 s) => new float3(s.x, w.GroundHeight(s.x, s.z), s.z);
            int BiomeAt(Vector3 s) { int t = g.TileAt(s.x, s.z); return t >= 0 && t < g.N ? w.Biome[t] : 2; }
            // each blast on fresh ground: a row of points across the lab
            int slot = 0;
            Vector3 Next() { int k = slot++; return spot + new Vector3((k % 5 - 2) * 3.2f, 0, (k / 5 % 3 - 1) * 3.2f); }

            // one blast framed close through its life, then a second framed at tactical zoom
            IEnumerator Sequence(string name, float close, Action<Vector3> blast, float linger = 4.5f, float tactical = 7f)
            {
                var at = Next();
                cam(at, close, 35f, -1f);
                yield return wait(1.6f);
                blast(at);
                float t0 = Time.realtimeSinceStartup;
                IEnumerator Until(float t) { while (Time.realtimeSinceStartup - t0 < t) yield return null; }
                yield return Until(.05f); yield return shot(name + "_a_flash");
                yield return Until(.32f); yield return shot(name + "_b_fireball");
                yield return Until(1.2f); yield return shot(name + "_c_debris");
                yield return Until(linger); yield return shot(name + "_d_smoke");
                at = Next();
                cam(at, tactical, 35f, -1f);
                yield return wait(1.4f);
                blast(at);
                t0 = Time.realtimeSinceStartup;
                yield return Until(.3f); yield return shot(name + "_t_fireball");
                yield return Until(2.4f); yield return shot(name + "_t_smoke");
            }

            void Shell(string weapon, float radius, Vector3 at) => PresentBlastImpact(weapon, At(at), radius, BiomeAt(at), false);
            yield return Sequence("mortar", 2.4f, a => Shell("mortar", .92f, a));
            yield return Sequence("howitzer", 2.8f, a => Shell("howitzer", .92f, a));
            yield return Sequence("bomb", 3.4f, a => Shell("bombs", .92f, a), 5f, 9f);
            yield return Sequence("missile", 3.2f, a => Shell("missile", .92f, a), 5f, 9f);
            yield return Sequence("himars", 3.2f, a => Shell("himars", 1.01f, a), 5f, 9f);
            yield return Sequence("tankhe", 2.2f, a => Shell("cannon", .46f, a));
            yield return Sequence("athit", 1.8f, a => { var p = At(a) + new float3(0, .035f, 0); fx.Penetration(p, p + new float3(-1f, .05f, .4f), true); Shell("atgun", 0f, a); });
            yield return Sequence("rocket", 1.8f, a => PresentBlastImpact("at_rocket", At(a), 0f, BiomeAt(a), true));
            yield return Sequence("vehicle", 2.6f, a => { var p = At(a); fx.VehicleDestroyed(p, 1.1f, .22f, 0); audioDirector?.Play("explosion_big", p, 1f, 6f, 3, rts.Distance); }, 9f, 8f);
            yield return Sequence("turretpop", 2.6f, a => { var p = At(a); fx.VehicleDestroyed(p, 2.3f, .22f, 4); audioDirector?.Play("explosion_big", p, 1f, 6f, 3, rts.Distance); }, 12f, 8f);
            yield return Sequence("collapse", 3.4f, a => { var p = At(a); fx.BuildingCollapse(p, .34f); audioDirector?.Collapse(p, .34f, rts.Distance); }, 6f, 9f);
            yield return Sequence("flak", 3.4f, a => { var p = At(a) + new float3(0, .9f, 0); fx.FlakVolley(p, new float[] { 0, 0, 0, .25f, .1f, -.1f, -.2f, -.05f, .2f, .05f, .2f, -.25f }, 1f, false); audioDirector?.Play("flak", p, .8f, 5f, 2, rts.Distance); });

            // water: the nearest open water to the lab
            Vector3? water = null; float nearest = float.MaxValue;
            for (int t = 0; t < g.N; t++)
            {
                if (!(w.IsSea(t) || w.IsLake(t))) continue;
                float dx = g.DxWrap(spot.x, g.CenterX(t)), dz = g.CenterZ(t) - spot.z, dd = dx * dx + dz * dz;
                if (dd < nearest) { nearest = dd; water = new Vector3(g.CenterX(t), 0, g.CenterZ(t)); }
            }
            if (water.HasValue && nearest < 60f * 60f)
            {
                var wat = water.Value;
                cam(wat, 3f, 35f, -1f); yield return wait(1.6f);
                float t0 = Time.realtimeSinceStartup;
                var wp = At(wat); wp.y = math.max(wp.y, w.GroundHeight(wat.x, wat.z));
                PresentBlastImpact("howitzer", wp, .92f, BiomeAt(wat), false);
                while (Time.realtimeSinceStartup - t0 < .35f) yield return null; yield return shot("water_b_splash");
                while (Time.realtimeSinceStartup - t0 < 1.4f) yield return null; yield return shot("water_c_spray");
            }

            // the strategic warhead, far out over the lab
            {
                var at = spot + new Vector3(0, 0, 14f);
                cam(at, 45f, 20f, -1f); yield return wait(2f);
                var p = At(at);
                fx.Strategic(p, 1f, 7.5f);
                fx.NukeAftermath(p, 7.5f, 1.2f);
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < .15f) yield return null; yield return shot("strategic_a_flash");
                while (Time.realtimeSinceStartup - t0 < 1.5f) yield return null; yield return shot("strategic_b_fireball");
                while (Time.realtimeSinceStartup - t0 < 6f) yield return null; yield return shot("strategic_c_stem");
                cam(at, 90f, 20f, -1f);
                while (Time.realtimeSinceStartup - t0 < 18f) yield return null; yield return shot("strategic_d_cloud");
            }

            // a heavy barrage: about 30 shells a second over a 10 x 10 area, framed and timed at tactical and operational zoom
            var centre = spot + new Vector3(0, 0, -10f);
            foreach (var (zoom, d) in new[] { ("tactical", 12f), ("operational", 34f) })
            {
                cam(centre, d, 35f, -1f);
                yield return wait(2.5f);
                // the quiet frame time at this view first
                float q0 = Time.realtimeSinceStartup; int qf = 0;
                while (Time.realtimeSinceStartup - q0 < 3f) { qf++; yield return null; }
                float quiet = (Time.realtimeSinceStartup - q0) / Mathf.Max(1, qf) * 1000f;
                float start = Time.realtimeSinceStartup, carry = 0f, worst = 0f, sum = 0f; int frames = 0, shells = 0;
                bool took = false;
                int skipped0 = fx.Skipped;
                while (Time.realtimeSinceStartup - start < 8f)
                {
                    carry += Time.unscaledDeltaTime * 30f;
                    while (carry >= 1f)
                    {
                        carry -= 1f; shells++;
                        var at = centre + new Vector3((UnityEngine.Random.value - .5f) * 10f, 0, (UnityEngine.Random.value - .5f) * 10f);
                        float r = UnityEngine.Random.value;
                        Shell(r < .45f ? "howitzer" : r < .8f ? "mortar" : r < .92f ? "himars" : "bombs", r < .92f ? .92f : .92f, at);
                    }
                    float ms = Time.unscaledDeltaTime * 1000f;
                    if (Time.realtimeSinceStartup - start > 1f) { sum += ms; frames++; worst = Mathf.Max(worst, ms); }
                    if (!took && Time.realtimeSinceStartup - start > 4f) { took = true; yield return shot("barrage_" + zoom); }
                    yield return null;
                }
                float avg = sum / Mathf.Max(1, frames);
                Debug.Log($"FB-SHOTS perf barrage_{zoom} quiet {quiet:0.0} ms, barrage avg {avg:0.0} ms ({1000f / Mathf.Max(.1f, avg):0.0} fps), worst {worst:0.0} ms, {shells} shells, particles live {fx.Live}, skipped {fx.Skipped - skipped0}");
                yield return wait(4f);
                yield return shot("barrage_" + zoom + "_after");
            }
        }
    }
}
