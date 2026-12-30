using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Horde;
using Unity.Profiling;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Horde pack bench (blight-client, 2026-12-14): a synthetic crowd of packs drawn by the real HordeRenderer in any
    /// running match (the Showcase sandbox is fine), with no server help, to look at the pack bodies and to measure the
    /// cost of 20,000 of them (docs/balance/BLIGHT_HORDE.md target: 60 FPS at 1080p High on the reference PC).
    /// Dev only, driven by script eval:
    ///   HordeBench.Start(20000)            packs of ~30 Crawlers (plus Husks, Spitters, Maulers) milling around the view
    ///   HordeBench.Scene("pile")           scenes: march | pile | split | kill | specials | flame (see HordeBenchStart)
    ///   HordeBench.Measure(10) / Result()  frame time, GPU time, GC per frame, bodies and levels of detail
    ///   HordeBench.Status() / Stop()
    /// The Mire (R7 R8 R21 R56): a synthetic density field fed to the real MireField / MireSurface / MireBodies at the
    /// server's 2.5 Hz, for the 10k / 50k / 100k targets (the server side is tools/mire-bench.mjs):
    ///   HordeBench.Mire(100000, "flow")   scenes: flow (a mass rolling past the view) | pile (held against a line, piling)
    ///                                     | blast (shells throwing holes in it) | heap (2026-12-20: the densities a real wave
    ///                                     reaches, lumpy cores of 300-1,200 a hex with piles, thin fringes) | worm (the heap
    ///                                     plus a Worm cycling gather, arc, under, arc); then Measure / Result as above
    /// </summary>
    public static class HordeBench
    {
        public static string Start(int bodies = 20000, float spread = 0f) => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchStart(bodies, spread, "march");
        public static string Mire(int bodies = 10000, string scene = "flow") => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchStart(bodies, 0f, "mire-" + scene);
        public static string Scene(string name, int bodies = 0) => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchStart(bodies, 0f, name);
        public static string Stop() => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchStop();
        public static string Status() => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchStatus();
        public static string Measure(float seconds = 10f) => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchMeasure(seconds);
        public static string Result() => Showcase.Boot == null ? "no bootstrap" : Showcase.Boot.HordeBenchResult();
        /// <summary>Adaptive detail on or off (off for a fixed-detail measurement), and the bias it starts from.</summary>
        public static string Adaptive(bool on, float bias = 1f) { HordeRenderer.AdaptiveDetail = on; HordeRenderer.LodBias = bias; return $"adaptive {on}, bias {bias}"; }
    }

    public sealed partial class GameBootstrap
    {
        sealed class BenchPack
        {
            public int Id, N; public CreatureKind Kind;
            public float X, Z, Yaw, Speed, Orbit, Angle, Radius;
            public bool Engaged;
        }

        sealed class HordeBenchRun
        {
            public string Scene;
            public float Cx, Cz, StartedAt, NextEvent;
            public readonly List<BenchPack> Packs = new List<BenchPack>();
            public int NextId = 900000, Step;
            public float WallX, WallZ, WallNx, WallNz;
            public readonly List<(CreatureKind Kind, float X, float Z, float Yaw)> Specials = new List<(CreatureKind, float, float, float)>();
            public readonly List<SE.Core.Protocol.BuildingRecord> Staged = new List<SE.Core.Protocol.BuildingRecord>();
            // measurement
            public float MeasureUntil = -1f;
            public readonly List<float> Frames = new List<float>(4096), Gpu = new List<float>(4096), MainT = new List<float>(4096), RenderT = new List<float>(4096);   // tidemass: main and render thread ms
            public long Gc; public int GcFrames; public double Bodies, Drawn, Tris, BuildMs; public readonly double[] Lods = new double[4];
            public string Last = "not measured";
            // the Mire scenes: the synthetic field (sent every .4 s like the server's) and the shell holes in it
            public bool Mire; public int MireBodies; public float MireNext;
            public float[] Mass; public byte[] Dir, Pile;
            public readonly List<Vector3> Holes = new List<Vector3>();
        }

        HordeBenchRun hordeBench;
        ProfilerRecorder benchGc, benchTris;
        readonly FrameTiming[] benchTimings = new FrameTiming[1];

        internal string HordeBenchStart(int bodies, float spread, string scene)
        {
            if (session?.World == null || !session.World.Ready || rts?.Cam == null) return "no world (start a match first, e.g. Showcase.Start())";
            BenchClearStaged();
            hordeRenderer ??= new HordeRenderer();
            hordeRenderer.Clear();
            var run = new HordeBenchRun { Scene = scene, Cx = rts.Focus.x, Cz = rts.Focus.z, StartedAt = time };
            hordeBench = run;
            benchFeed ??= HordeBenchFeed;
            hordeRenderer.ExtraPacks = benchFeed;
            var world = session.World;
            if (scene.StartsWith("mire-"))
            {
                run.Mire = true; run.MireBodies = bodies > 0 ? bodies : 10000;
                hordeState.Mire.Ensure(world.Grid);
                hordeState.Mire.Clear();
                mireBodies?.Clear();
                int nt = world.Grid.N;
                run.Mass = new float[nt]; run.Dir = new byte[nt]; run.Pile = new byte[nt];
                hordeState.Worms.Clear(); mireWorms?.Clear();
                return $"horde bench '{scene}': the Mire, {run.MireBodies} creatures around ({run.Cx:0.0}, {run.Cz:0.0})";
            }
            switch (scene)
            {
                case "pile":
                {
                    // one big Crawler pack against a line in front of the view, more queueing behind
                    run.WallX = run.Cx; run.WallZ = run.Cz + .4f; run.WallNx = 0; run.WallNz = -1;
                    AddBenchPack(run, CreatureKind.Crawler, 40, run.Cx, run.Cz - .5f, 0f, 0f, 0f);
                    AddBenchPack(run, CreatureKind.Crawler, 30, run.Cx - .9f, run.Cz - 1.6f, 0f, 0f, 0f);
                    AddBenchPack(run, CreatureKind.Crawler, 12, run.Cx, run.Cz + 1.4f, 0f, 0f, 0f);   // the far side
                    break;
                }
                case "split":
                    AddBenchPack(run, CreatureKind.Crawler, 40, run.Cx - 1.5f, run.Cz, Mathf.PI * .5f, .35f, 0f);
                    AddBenchPack(run, CreatureKind.Husk, 24, run.Cx - 1.5f, run.Cz - 1.2f, Mathf.PI * .5f, .3f, 0f);
                    break;
                case "specials":
                {
                    // a Crawler pack with the four specials walking among and beside it (their halos and rims)
                    AddBenchPack(run, CreatureKind.Crawler, 30, run.Cx, run.Cz + .2f, 0f, .12f, 0f);
                    var kinds = new[] { CreatureKind.Leaper, CreatureKind.Bloater, CreatureKind.Screamer, CreatureKind.Colossus };
                    for (int i = 0; i < kinds.Length; i++) run.Specials.Add((kinds[i], run.Cx - .9f + i * .6f, run.Cz - .5f + (i % 2) * .3f, 0f));
                    break;
                }
                case "flame":
                {
                    // a Flame Squad position at the focus burning a Crawler pack that comes at it across a line of bunkers
                    // (a client-only staging: building records the server never sent, re-added each frame; artaudit 2026-12-23: was barbed wire,
                    // fb/turrets 2026-12-26: was sandbag barricades, retired)
                    AddBenchPack(run, CreatureKind.Crawler, 40, run.Cx, run.Cz + 1.6f, Mathf.PI, .05f, 0f);
                    AddBenchPack(run, CreatureKind.Husk, 20, run.Cx + .7f, run.Cz + 2.2f, Mathf.PI, .04f, 0f);
                    var g = world.Grid;
                    for (int i = 0; i < 3; i++)
                    {
                        float wx = run.Cx - .8f + i * .8f, wz = run.Cz + .75f;
                        int tile = HexMath.TileAt(wx, wz, g.W, g.H, g.Wrap);
                        run.Staged.Add(new SE.Core.Protocol.BuildingRecord
                        {
                            Id = 990001 + i, Owner = session.CivId, Tile = tile, Type = "bunker", Hp = i == 1 ? 55 : 100, Progress = i == 2 ? 45 : 100,
                            Done = i != 2, Level = 1, Era = -1, HasPosition = true, X = wx, Z = wz, HasYaw = true, Yaw = 0f,
                        });
                    }
                    break;
                }
                case "kill":
                    AddBenchPack(run, CreatureKind.Crawler, 40, run.Cx - .6f, run.Cz, 0f, 0f, 0f);
                    AddBenchPack(run, CreatureKind.Mauler, 10, run.Cx + .8f, run.Cz, 0f, 0f, 0f);
                    AddBenchPack(run, CreatureKind.Spitter, 20, run.Cx, run.Cz - .9f, 0f, 0f, 0f);
                    break;
                default:
                {
                    // 'march' / 'mix': packs circling the focus in rings, ~30 bodies each, mostly Crawlers
                    if (bodies <= 0) bodies = 20000;
                    int n = Mathf.Max(1, bodies / 30);
                    float area = n * 1.1f;                                     // ~1.1 square units per pack (a dense wave)
                    float outer = spread > 0 ? spread : Mathf.Sqrt(area / Mathf.PI);
                    var rnd = new System.Random(5);
                    int made = 0;
                    for (int i = 0; i < n; i++)
                    {
                        int left = bodies - made;
                        if (left <= 0) break;
                        int size = Mathf.Min(left, 20 + rnd.Next(21));
                        float k = (float)rnd.NextDouble();
                        var kind = k < .72f ? CreatureKind.Crawler : k < .86f ? CreatureKind.Husk : k < .95f ? CreatureKind.Spitter : CreatureKind.Mauler;
                        if (kind == CreatureKind.Mauler) size = Mathf.Min(size, 10);
                        if (kind == CreatureKind.Spitter) size = Mathf.Min(size, 20);
                        float rr = outer * Mathf.Sqrt((i + .5f) / n), ang = i * 2.39996f;
                        var p = AddBenchPack(run, kind, size, run.Cx + Mathf.Cos(ang) * rr, run.Cz + Mathf.Sin(ang) * rr, 0f, .25f + (float)rnd.NextDouble() * .2f, rr);
                        p.Angle = ang; p.Radius = rr; p.Orbit = (i % 2 == 0 ? 1 : -1);
                        made += size;
                    }
                    break;
                }
            }
            int total = 0; foreach (var p in run.Packs) total += p.N;
            return $"horde bench '{scene}': {run.Packs.Count} packs, {total} bodies around ({run.Cx:0.0}, {run.Cz:0.0})";
        }

        BenchPack AddBenchPack(HordeBenchRun run, CreatureKind kind, int n, float x, float z, float yaw, float speed, float radius)
        {
            var p = new BenchPack { Id = run.NextId++, Kind = kind, N = n, X = x, Z = z, Yaw = yaw, Speed = speed, Radius = radius };
            run.Packs.Add(p);
            return p;
        }

        internal string HordeBenchStop()
        {
            if (hordeBench == null) return "not running";
            BenchClearStaged();
            hordeBench = null;
            hordeState.Mire.Clear(); mireBodies?.Clear(); hordeState.Worms.Clear(); mireWorms?.Clear();
            if (hordeRenderer != null) { hordeRenderer.ExtraPacks = null; hordeRenderer.Clear(); }
            return "stopped";
        }

        /// <summary>Take the flame scene's staged bunker records back out of the structure store.</summary>
        void BenchClearStaged()
        {
            if (hordeBench == null || session?.World == null) return;
            foreach (var w in hordeBench.Staged)
                if (session.Structures.Buildings.Remove(w.Id)) session.DirtyCells.Add(session.World.ChunkOf(w.Tile));
        }

        internal string HordeBenchStatus()
        {
            if (hordeBench == null) return "not running";
            if (hordeBench.Mire)
                return $"scene {hordeBench.Scene}: field {hordeState.Mire.Total:0} creatures in {hordeState.Mire.ActiveCount} hexes, slick chunks {mireSurface?.Chunks ?? 0}, " +
                    $"bodies lod0 {mireBodies?.Drawn0 ?? 0}, lod1 {mireBodies?.Drawn1 ?? 0}, impostors {mireBodies?.DrawnImpostor ?? 0}, thrown {mireBodies?.Thrown ?? 0}, fps {1f / Mathf.Max(1e-4f, Time.smoothDeltaTime):0}";
            var r = hordeRenderer;
            return $"scene {hordeBench.Scene}: packs {r.Packs}, bodies {r.Bodies}, drawn {r.BodiesDrawn} (lod0 {r.BodyLods[0]}, lod1 {r.BodyLods[1]}, lod2 {r.BodyLods[2]}, far {r.BodyLods[3]}), " +
                $"corpses {r.CorpsesDrawn}, splats {r.SplatsDrawn}, climbers {r.ClimbersLive}, deaths {r.Deaths}, build {r.BuildMs:0.00} ms, bias {HordeRenderer.LodBias:0.00}, fps {1f / Mathf.Max(1e-4f, Time.smoothDeltaTime):0}";
        }

        internal string HordeBenchMeasure(float seconds)
        {
            if (hordeBench == null) return "not running";
            var b = hordeBench;
            b.Frames.Clear(); b.Gpu.Clear(); b.MainT.Clear(); b.RenderT.Clear(); b.Gc = 0; b.GcFrames = 0; b.Bodies = b.Drawn = b.Tris = b.BuildMs = 0; System.Array.Clear(b.Lods, 0, 4);
            b.MeasureUntil = Time.unscaledTime + seconds;
            if (!benchGc.Valid) benchGc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            if (!benchTris.Valid) benchTris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            b.Last = "measuring";
            return $"measuring {seconds} s";
        }

        internal string HordeBenchResult() => hordeBench == null ? "not running" : hordeBench.Last;

        /// <summary>Feeds the synthetic packs (HordeRenderer.ExtraPacks) and stages the scene's events.</summary>
        void HordeBenchFeed(HordeRenderer r, WorldModel world, float now)
        {
            var b = hordeBench;
            if (b == null) return;
            float dt = Time.deltaTime;
            float age = now - b.StartedAt;
            var rnd = UnityEngine.Random.value;
            switch (b.Scene)
            {
                case "pile":
                {
                    var front = b.Packs[0];
                    if (b.Step == 0 && age > .5f) { b.Step = 1; r.NotePile(front.Id, b.WallX, b.WallZ, front.X, front.Z, 14, .45f, now); front.Engaged = true; }
                    if (b.Step == 1 && age > 4f && now > b.NextEvent && front.N > 16)
                    {
                        // 2 climb batches a second, as the server sends them
                        b.NextEvent = now + .5f;
                        int k = 2;
                        r.NoteClimb(world, front.Id, b.Packs[2].Id, k, b.WallX, b.WallZ, b.WallX + (Random.value - .5f) * .4f, b.WallZ + .9f, 1.2f, now);
                        front.N -= k; b.Packs[2].N += k;
                    }
                    // the queue behind feeds the pile
                    var back = b.Packs[1];
                    if (front.N < 40 && back.N > 0 && now > b.NextEvent - .25f && age > 6f) { back.N--; front.N++; }
                    break;
                }
                case "split":
                {
                    var a = b.Packs[0];
                    if (b.Step == 0 && age > 3f)
                    {
                        b.Step = 1;
                        var c = AddBenchPack(b, a.Kind, 18, a.X + .3f, a.Z - .45f, a.Yaw + .5f, a.Speed, 0f);
                        r.NoteSplit(a.Id, c.Id, 18, now);
                        a.N -= 18; a.Yaw -= .35f;
                    }
                    if (b.Step == 1 && age > 8f)
                    {
                        b.Step = 2;
                        var c = b.Packs[2];
                        c.Yaw = a.Yaw;
                        c.X = a.X - .25f; c.Z = a.Z - .25f;
                    }
                    if (b.Step == 2 && age > 9.5f)
                    {
                        b.Step = 3;
                        var c = b.Packs[2];
                        r.NoteMerge(c.Id, a.Id, c.N, now);
                        a.N += c.N; b.Packs.RemoveAt(2);
                    }
                    break;
                }
                case "flame":
                {
                    // the staged bunkers (re-added if a building snapshot dropped it)
                    foreach (var w in b.Staged)
                        if (!session.Structures.Buildings.ContainsKey(w.Id)) { session.Structures.Buildings[w.Id] = w; session.DirtyCells.Add(world.ChunkOf(w.Tile)); }
                    // a volley every 1.1 s from the squad at the focus at the pack front: jet, burning ground, bodies lost
                    if (now > b.NextEvent && age > 1f && b.Packs.Count > 0)
                    {
                        b.NextEvent = now + 1.1f;
                        var p = b.Packs[0];
                        float tx = p.X + (Random.value - .5f) * .3f, tz = p.Z - .25f;
                        var from = new Unity.Mathematics.float3(b.Cx + (Random.value - .5f) * .25f, world.GroundHeight(b.Cx, b.Cz) + .06f, b.Cz);   // effects take map space
                        var to = new Unity.Mathematics.float3(tx, world.GroundHeight(tx, tz) + .03f, tz);
                        fx.FlamerJet(from, to, .42f, .9f);
                        NoteBlaze(tx, tz, .6f, 6f);
                        r.NoteHit(p.Id, tx, tz, now);
                        if (p.N > 8) p.N -= 2;
                        else { p.N = 40; p.Z = b.Cz + 1.6f; }
                    }
                    break;
                }
                case "kill":
                {
                    // bursts from the south: a few bodies at a time, then an area blast
                    if (now > b.NextEvent && age > 1f)
                    {
                        b.NextEvent = now + .45f;
                        foreach (var p in b.Packs)
                        {
                            if (p.N <= 1) continue;
                            r.NoteHit(p.Id, p.X + (Random.value - .5f) * .4f, p.Z - 2f, now);
                            p.N -= 1 + (Random.value < .4f ? 1 : 0);
                            p.Engaged = true;
                        }
                        if (b.Step++ % 9 == 8)
                        {
                            var p = b.Packs[0];
                            r.NoteBlast(world.Grid, p.X + .2f, p.Z, .45f, now);
                            p.N = Mathf.Max(1, p.N - 9);
                        }
                    }
                    break;
                }
                default:
                {
                    // churn: a few deaths and refills a second, so corpses and births run in the measurement too
                    if (now > b.NextEvent)
                    {
                        b.NextEvent = now + .1f;
                        var p = b.Packs[(int)(rnd * b.Packs.Count) % b.Packs.Count];
                        if (p.N > 6) { r.NoteHit(p.Id, p.X + Mathf.Sin(p.Yaw) * .5f, p.Z + Mathf.Cos(p.Yaw) * .5f, now); p.N -= 2; }
                        var q = b.Packs[(int)(Random.value * b.Packs.Count) % b.Packs.Count];
                        if (q.N < 38) q.N += 2;
                    }
                    break;
                }
            }
            foreach (var p in b.Packs)
            {
                if (p.Radius > 0f)
                {
                    // orbit the centre
                    p.Angle += p.Orbit * p.Speed * dt / Mathf.Max(1f, p.Radius);
                    p.X = b.Cx + Mathf.Cos(p.Angle) * p.Radius; p.Z = b.Cz + Mathf.Sin(p.Angle) * p.Radius;
                    p.Yaw = Mathf.Atan2(-Mathf.Sin(p.Angle) * p.Orbit, Mathf.Cos(p.Angle) * p.Orbit);
                }
                else if (p.Speed > 0f)
                {
                    p.X += Mathf.Sin(p.Yaw) * p.Speed * dt; p.Z += Mathf.Cos(p.Yaw) * p.Speed * dt;
                }
                r.ObservePack(world, p.Id, p.Kind, p.X, p.Z, p.Yaw, p.N, 1f, p.Engaged, 0, now);
            }
            for (int i = 0; i < b.Specials.Count; i++)
            {
                var sp = b.Specials[i];
                r.ExtraCreature(world, sp.Kind, sp.X, sp.Z + Mathf.Sin(now * .3f + i) * .15f, sp.Yaw + Mathf.Sin(now * .5f + i) * .4f, .12f, now, 990100 + i);
            }
        }

        /// <summary>Per frame while the bench runs (outside a horde match): the renderer update and the measurement window.</summary>
        System.Action<HordeRenderer, WorldModel, float> benchFeed;

        void HordeBenchFrame(float dt)
        {
            var b = hordeBench;
            if (b == null || session?.World == null || !session.World.Ready) return;
            if (benchFeed == null) benchFeed = HordeBenchFeed;
            if (hordeRenderer.ExtraPacks != benchFeed) hordeRenderer.ExtraPacks = benchFeed;
            float camX = SE.Runtime.Rendering.ViewLod.EyeOr(rts.Cam).x;
            float mireMs = 0f;
            if (b.Mire)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                MireBenchFeed(b, session.World);
                PresentMire(session.World, camX, dt);
                mireMs = (float)sw.Elapsed.TotalMilliseconds;
            }
            else
            {
                HordeRenderer.AdaptDetail(Time.unscaledDeltaTime * 1000f, 1000f / 60f, Time.unscaledDeltaTime);
                hordeRenderer.Update(session.Units, session.World, hordeState, rts.Cam, camX, rts.Distance, time, dt);
            }
            if (b.MeasureUntil < 0f) return;
            if (Time.unscaledTime <= b.MeasureUntil)
            {
                b.Frames.Add(Time.unscaledDeltaTime * 1000f);
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, benchTimings) > 0)
                {
                    if (benchTimings[0].gpuFrameTime > 0) b.Gpu.Add((float)benchTimings[0].gpuFrameTime);
                    if (benchTimings[0].cpuMainThreadFrameTime > 0) b.MainT.Add((float)benchTimings[0].cpuMainThreadFrameTime);
                    if (benchTimings[0].cpuRenderThreadFrameTime > 0) b.RenderT.Add((float)benchTimings[0].cpuRenderThreadFrameTime);
                }
                if (benchGc.Valid) { b.Gc += benchGc.LastValue; b.GcFrames++; }
                if (benchTris.Valid) b.Tris += benchTris.LastValue;
                if (b.Mire)
                {
                    b.Bodies += hordeState.Mire.Total; b.BuildMs += mireMs;
                    int d0 = mireBodies?.Drawn0 ?? 0, d1 = mireBodies?.Drawn1 ?? 0, d2 = mireBodies?.DrawnImpostor ?? 0;
                    b.Drawn += d0 + d1 + d2; b.Lods[0] += d0; b.Lods[1] += d1; b.Lods[2] += d2; b.Lods[3] += mireSurface?.Chunks ?? 0;
                    return;
                }
                var r = hordeRenderer;
                b.Bodies += r.Bodies; b.Drawn += r.BodiesDrawn; b.BuildMs += r.BuildMs;
                for (int i = 0; i < 4; i++) b.Lods[i] += r.BodyLods[i];
                return;
            }
            b.MeasureUntil = -1f;
            int n = Mathf.Max(1, b.Frames.Count);
            b.Frames.Sort();
            float sum = 0; foreach (var f in b.Frames) sum += f;
            float avg = sum / n, p50 = b.Frames[n / 2], p95 = b.Frames[Mathf.Min(n - 1, (int)(n * .95f))], p99 = b.Frames[Mathf.Min(n - 1, (int)(n * .99f))];
            float gpu = 0; foreach (var g in b.Gpu) gpu += g; gpu = b.Gpu.Count > 0 ? gpu / b.Gpu.Count : -1;
            float mainT = 0; foreach (var g in b.MainT) mainT += g; mainT = b.MainT.Count > 0 ? mainT / b.MainT.Count : -1;
            float rendT = 0; foreach (var g in b.RenderT) rendT += g; rendT = b.RenderT.Count > 0 ? rendT / b.RenderT.Count : -1;
            b.Last = $"{b.Frames.Count} frames: avg {avg:0.00} ms ({1000f / avg:0} FPS), p50 {p50:0.00}, p95 {p95:0.00}, p99 {p99:0.00}; gpu {gpu:0.00} ms, main {mainT:0.00} ms, render {rendT:0.00} ms; " +
                $"bodies {b.Bodies / n:0}, drawn {b.Drawn / n:0} (lod0 {b.Lods[0] / n:0}, lod1 {b.Lods[1] / n:0}, lod2 {b.Lods[2] / n:0}, far {b.Lods[3] / n:0}); " +
                $"horde CPU {b.BuildMs / n:0.00} ms; tris {b.Tris / n / 1e6:0.00} M; GC {(b.GcFrames > 0 ? b.Gc / b.GcFrames : -1)} B/frame; bias {HordeRenderer.LodBias:0.00}; screen {Screen.width}x{Screen.height}";
            if (b.Mire) b.Last = b.Last.Replace("lod2", "impostors").Replace("far", "slick chunks").Replace("horde CPU", "mire CPU");
            Debug.Log("HordeBench: " + b.Last);
        }

        /// <summary>
        /// The Mire scenes' synthetic field, injected every .4 s: a disc of fused mass (about 600 a hex at the core, thinning
        /// to loose bodies at the rim) sized to the requested count. flow: it rolls across the view and back; pile: it is held
        /// against a line just past the focus, piling up there; blast: it holds still while a shell lands in it every 1.5 s.
        /// </summary>
        void MireBenchFeed(HordeBenchRun b, WorldModel world)
        {
            var f = hordeState.Mire;
            f.Ensure(world.Grid);
            if (b.Scene == "mire-blast" && time >= b.NextEvent)
            {
                b.NextEvent = time + 1.5f;
                float a = Random.value * 6.2832f, r = Random.value * 3f;
                var hole = new Vector3(b.Cx + Mathf.Cos(a) * r, time, b.Cz + Mathf.Sin(a) * r);
                b.Holes.Add(hole);
                mireBodies?.NoteThrow(world, hole.x, hole.z, .5f, 120, time);
                var p = new Unity.Mathematics.float3(hole.x, world.GroundHeight(hole.x, hole.z), hole.z);
                fx.BlightBurst(p);
            }
            for (int i = b.Holes.Count - 1; i >= 0; i--) if (time - b.Holes[i].y > 4f) b.Holes.RemoveAt(i);
            if (b.Scene == "mire-worm") BenchWorm(b);
            if (time < b.MireNext) return;
            b.MireNext = time + .4f;
            var g = world.Grid;
            if (b.Scene == "mire-heap" || b.Scene == "mire-worm") { BenchHeap(b, world); return; }
            float age = time - b.StartedAt;
            const float Peak = 600f;
            // disc radius (world units) holding the count: area in hexes x ~Peak / 2 (a paraboloid), a hex is 2.6 square units
            float hexes = Mathf.Max(1f, b.MireBodies * 2f / Peak);
            float R = Mathf.Sqrt(hexes * 2.598f / Mathf.PI) + 1.5f;
            float cx = b.Cx, cz = b.Cz;
            bool flow = b.Scene == "mire-flow", pile = b.Scene == "mire-pile";
            if (flow) cx += Mathf.Sin(age * .05f) * (R + 6f);
            if (pile) cz -= R * .6f;
            float vx = flow ? Mathf.Cos(age * .05f) : 0f, vz = pile ? 1f : 0f;
            int dirFlow = DirOf(vx, vz);
            float sum = 0f;
            for (int t = 0; t < g.N; t++)
            {
                float x = HexMath.CenterX(t, g.W), z = HexMath.CenterZ(t, g.W);
                float dx = x - cx, dz = z - cz, d2 = (dx * dx + dz * dz) / (R * R);
                float m = d2 < 1f ? Peak * (1f - d2) + 4f : 0f;
                foreach (var h in b.Holes)
                {
                    float hx = x - h.x, hz = z - h.z, k = Mathf.Clamp01((hx * hx + hz * hz) / .8f), heal = Mathf.Clamp01((time - h.y) / 4f);
                    m *= Mathf.Lerp(k, 1f, heal);
                }
                byte dir = 6, pdm = 0;
                if (m > 0f)
                {
                    if (flow || pile) dir = (byte)dirFlow;
                    if (pile && z > b.Cz - 1f) { dir = 6; float near = Mathf.Clamp01(1f - (b.Cz - z + 1f) * .5f); pdm = (byte)Mathf.Clamp(near * 60f * (m / Peak), 0, 255); }
                }
                b.Mass[t] = m; b.Dir[t] = dir; b.Pile[t] = pdm;
                sum += m;
            }
            // scale to the requested count
            float k2 = sum > 0f ? b.MireBodies / sum : 0f;
            for (int t = 0; t < g.N; t++) b.Mass[t] *= k2;
            f.Inject(b.Mass, b.Dir, b.Pile, time);
        }

        /// <summary>
        /// The heap scene (2026-12-20, mirevol lane): the densities a real wave reaches (a server probe: most hexes 40-360,
        /// cores to ~700, more where it presses against something), as lumpy cores in a disc: a few hexes of 600-1,200 with
        /// the server's pile height (layers over the first), most 100-400, a thin fringe under the fuse threshold. It creeps
        /// toward +z (the flow direction), the cores drifting.
        /// </summary>
        void BenchHeap(HordeBenchRun b, WorldModel world)
        {
            var f = hordeState.Mire;
            var g = world.Grid;
            float age = time - b.StartedAt;
            float R = Mathf.Sqrt(b.MireBodies / 260f * 2.598f / Mathf.PI) + 1.2f;
            float cx = b.Cx, cz = b.Cz + Mathf.Sin(age * .04f) * .8f;
            int dirFlow = DirOf(0f, 1f);
            float sum = 0f;
            for (int t = 0; t < g.N; t++)
            {
                float x = HexMath.CenterX(t, g.W), z = HexMath.CenterZ(t, g.W);
                float dx = g.DxWrap(cx, x), dz = z - cz, d2 = (dx * dx + dz * dz) / (R * R);
                float m = 0f;
                if (d2 < 1.25f)
                {
                    // lumps: three drifting cores, over a base that falls to a ragged fringe
                    float lump = 0f;
                    for (int k = 0; k < 3; k++)
                    {
                        float a = k * 2.1f + age * .03f, rr = R * (.15f + .25f * k);
                        float lx = cx + Mathf.Cos(a) * rr, lz = cz + Mathf.Sin(a) * rr;
                        float ex = g.DxWrap(lx, x), ez = z - lz;
                        lump = Mathf.Max(lump, Mathf.Exp(-(ex * ex + ez * ez) / (.9f + .5f * k)));
                    }
                    float ragged = Mathf.PerlinNoise(x * .9f + 31f, z * .9f + age * .05f);
                    float baseM = Mathf.Clamp01(1.15f - d2) * (160f + 220f * ragged);
                    m = baseM + lump * 900f * Mathf.Clamp01(1.2f - d2);
                    if (d2 > .8f) m *= Mathf.Clamp01((1.25f - d2) / .45f) * .35f;   // the thin fringe
                    if (m < 1f) m = 0f;
                }
                b.Mass[t] = m; b.Dir[t] = m > 0f ? (byte)(m > 500f ? 6 : dirFlow) : (byte)6;
                sum += m;
            }
            float k2 = sum > 0f ? b.MireBodies / sum : 0f;
            for (int t = 0; t < g.N; t++)
            {
                float m = b.Mass[t] *= k2;
                // the server's pile height: the layers over the first (mire.js mireWire), decimetres
                b.Pile[t] = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0f, m / f.Cap - 1f) * 10f), 0, 255);
            }
            f.Inject(b.Mass, b.Dir, b.Pile, time);
        }

        /// <summary>
        /// The worm scene: one Worm cycling as the server drives it (mireWorm.js; HordeState.Worms records): gathering 7 s
        /// at the heap's west side, an arc of 4 s eastward (apex 1.8), under the ground 3.5 s as a mound, an arc back.
        /// </summary>
        void BenchWorm(HordeBenchRun b)
        {
            const float Gather = 7f, ArcT = 4f, Under = 3.5f;
            float cycle = Gather + ArcT + Under + ArcT;
            float e = (time - b.StartedAt) % cycle;
            float x0 = b.Cx - 2.2f, z0 = b.Cz + .3f, x1 = b.Cx + 2.4f, z1 = b.Cz + .9f, x2 = b.Cx + 4.6f, z2 = b.Cz - .6f;
            var w = new MireWorms.Info { Id = 77, Mass = 1f, Health = 1f, At = time, Apex = 1.8f };
            if (e < Gather) { w.Phase = 0; w.Elapsed = e; w.Duration = Gather; w.X0 = x0; w.Z0 = z0; w.X1 = x0; w.Z1 = z0; }
            else if ((e -= Gather) < ArcT) { w.Phase = 1; w.Elapsed = e; w.Duration = ArcT; w.X0 = x0; w.Z0 = z0; w.X1 = x1; w.Z1 = z1; }
            else if ((e -= ArcT) < Under) { w.Phase = 2; w.Elapsed = e; w.Duration = Under; w.X0 = x1; w.Z0 = z1; w.X1 = x2; w.Z1 = z2; }
            else { e -= Under; w.Phase = 1; w.Elapsed = e; w.Duration = ArcT; w.X0 = x2; w.Z0 = z2; w.X1 = x0; w.Z1 = z0; w.Apex = 1.5f; }
            hordeState.Worms.Clear();
            hordeState.Worms.Add(w);
        }

        /// <summary>The field's flow direction (0-5, server NB order) nearest a map-space vector; 6 for none.</summary>
        static int DirOf(float x, float z)
        {
            if (x * x + z * z < 1e-6f) return 6;
            float a = Mathf.Atan2(z, x) * Mathf.Rad2Deg;
            int k = Mathf.RoundToInt(-a / 60f);
            return ((k % 6) + 6) % 6;
        }
    }
}
