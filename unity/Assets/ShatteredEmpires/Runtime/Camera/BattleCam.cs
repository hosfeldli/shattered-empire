using System;
using System.Collections.Generic;
using SE.Core.World;
using UnityEngine;

namespace SE.Runtime.CameraControl
{
    /// <summary>
    /// The battle camera (fb/cinecam, 2026-12-28; user: "an in-game cinematic cam that follows battles across the map
    /// automatically"). Two parts:
    /// <list type="bullet">
    /// <item><b>The interest field</b>: a coarse grid over the map (<see cref="Cell"/> hexes a cell) that the client's own
    /// combat events (what this viewer is shown: the server filters them by fog) add heat to: shots, hits, kills, shells
    /// and bombs, building hits, walls breached, captures, strategic strikes, the Mire. Heat decays (<see cref="Tau"/>) and
    /// each cell keeps where in it the fighting is (a heat-weighted offset), which way the fire runs (an orientation, so
    /// fire both ways adds up) and what kinds of beat happened there. A scan twice a second finds the hottest 3 x 3 spot,
    /// discounted where the camera was lately (<see cref="LastShown"/>), so the camera tours the map.</item>
    /// <item><b>The director and the pose</b>: shots in the trailer's grammar (TrailerRig): a wide establishing shot when
    /// it moves to a new front, a low tracking shot side-on to the line of fire, an orbit round a siege or a capture, the
    /// command view (the match's own telephoto strategy camera) for a big front, a high wide shot for a strategic strike.
    /// A shot holds 6-13 s, then the camera cuts (a short fade) or glides to the next spot. The pose is smoothed (springs on
    /// the focus, distance, yaw and pitch), never drops under the terrain or into a building on the way to its subject
    /// (the pitch lifts until the line of sight is clear), and drives <see cref="RtsCamera"/> (so the view's LOD, telephoto
    /// and terrain floor are the match camera's own).</item>
    /// </list>
    /// The recap (GameBootstrap.Recap.cs) uses the same shots on fixed subjects with <see cref="Play"/>.
    /// Cost: a few hundred float operations per event batch, one scan over the active cells twice a second, a unit census
    /// near the subject twice a second (GameBootstrap.BattleCam.cs); nothing per unit drawn, no allocation per frame.
    /// </summary>
    public sealed class BattleCam
    {
        public enum Shot { Wide, Track, Orbit, Command, Strike }

        /// <summary>Beats noted with the heat (a cell's flags last <see cref="FlagLife"/> s).</summary>
        public const int FlagArtillery = 1, FlagAir = 2, FlagCapture = 4, FlagBase = 8, FlagBreach = 16, FlagMire = 32, FlagStrategic = 64, FlagKill = 128;

        public const float Cell = 4f, Tau = 14f, FlagLife = 25f;
        /// <summary>The heat a spot needs to be filmed (a few kills, or a couple of shells and a firefight).</summary>
        public const float Quiet = 4f;

        // ------------------------------------------------------------------ the interest field
        HexGrid grid;
        int cw, ch;
        float[] heat, at, ox, oz, ac, asn, cur, lastShown, flagAt;
        int[] mask, flags;
        bool[] listed;
        readonly List<int> active = new List<int>(256);

        /// <summary>A hot spot: its centre (map), score, the fire's orientation (radians, 0..pi) and how clear it is (0..1).</summary>
        public struct Hot
        {
            public bool Valid;
            public int Cell, Flags, Owners;
            public float Score, Heat, X, Z, Axis, AxisStrength;
        }

        public void Bind(WorldModel world)
        {
            var g = world?.Grid;
            if (g == null || ReferenceEquals(g, grid)) return;
            grid = g;
            cw = Mathf.Max(1, Mathf.CeilToInt(g.Period / Cell)); ch = Mathf.Max(1, Mathf.CeilToInt(g.Depth / Cell));
            int n = cw * ch;
            heat = new float[n]; at = new float[n]; ox = new float[n]; oz = new float[n]; ac = new float[n]; asn = new float[n];
            cur = new float[n]; lastShown = new float[n]; flagAt = new float[n]; mask = new int[n]; flags = new int[n]; listed = new bool[n];
            for (int i = 0; i < n; i++) { lastShown[i] = -1e4f; flagAt[i] = -1e4f; }
            active.Clear();
        }

        public bool Bound => grid != null;

        int CellOf(float x, float z)
        {
            x = grid.BaseX(x);
            int cx = Mathf.Clamp((int)(x / Cell), 0, cw - 1), cz = Mathf.Clamp((int)(z / Cell), 0, ch - 1);
            return cz * cw + cx;
        }

        float CentreX(int c) => (c % cw + .5f) * Cell;
        float CentreZ(int c) => (c / cw + .5f) * Cell;

        void Decay(int c, float now)
        {
            float dt = now - at[c];
            if (dt <= 0f) return;
            float k = Mathf.Exp(-dt / Tau);
            heat[c] *= k; ox[c] *= k; oz[c] *= k; ac[c] *= k; asn[c] *= k;
            at[c] = now;
        }

        /// <summary>Heat at a map point (an event), with its owner (-1 none), flags and, for a shot, the line of fire.</summary>
        public void Note(float x, float z, float w, int owner, int flag, float now, float fdx = 0f, float fdz = 0f)
        {
            if (grid == null || w <= 0f || float.IsNaN(x) || float.IsNaN(z)) return;
            if (z < 0f || z > grid.Depth || !grid.Wrap && (x < 0f || x > grid.Period)) return;
            int c = CellOf(x, z);
            Decay(c, now);
            heat[c] += w;
            ox[c] += grid.DxWrap(CentreX(c), x) * w;
            oz[c] += (z - CentreZ(c)) * w;
            float len2 = fdx * fdx + fdz * fdz;
            if (len2 > 1e-4f)
            {
                // the orientation doubled: fire from either side along one line adds up
                float a = Mathf.Atan2(fdz, fdx) * 2f;
                ac[c] += Mathf.Cos(a) * w; asn[c] += Mathf.Sin(a) * w;
            }
            if (owner >= 0 && owner < 31) mask[c] |= 1 << owner;
            if (flag != 0) { if (now - flagAt[c] > FlagLife) flags[c] = 0; flags[c] |= flag; flagAt[c] = now; }
            if (!listed[c]) { listed[c] = true; active.Add(c); }
        }

        /// <summary>Marks the cells round a point as just shown (the scan prefers spots not seen lately).</summary>
        public void LastShown(float x, float z, float now)
        {
            if (grid == null) return;
            int c = CellOf(x, z), cx = c % cw, cz = c / cw;
            for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
            {
                int n = Neighbour(cx + dx, cz + dz);
                if (n >= 0) lastShown[n] = now;
            }
        }

        int Neighbour(int cx, int cz)
        {
            if (cz < 0 || cz >= ch) return -1;
            if (cx < 0 || cx >= cw) { if (!grid.Wrap) return -1; cx = (cx % cw + cw) % cw; }
            return cz * cw + cx;
        }

        /// <summary>
        /// Decays the active cells and returns the best spot: the hottest 3 x 3 neighbourhood, discounted where the camera was
        /// within the last ~75 s (novelty), with <paramref name="exclude"/> (a map point, NaN: none) and the cells within
        /// <paramref name="excludeRadius"/> of it left out.
        /// </summary>
        public Hot Scan(float now, Vector2 exclude, float excludeRadius)
        {
            var best = new Hot();
            if (grid == null) return best;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                int c = active[i];
                Decay(c, now);
                if (heat[c] < .05f) { heat[c] = 0; ox[c] = oz[c] = ac[c] = asn[c] = 0; cur[c] = 0; mask[c] = 0; listed[c] = false; active[i] = active[active.Count - 1]; active.RemoveAt(active.Count - 1); continue; }
                cur[c] = heat[c];
            }
            float bestScore = 0f;
            for (int i = 0; i < active.Count; i++)
            {
                int c = active[i];
                var h = Around(c, now);
                if (!float.IsNaN(exclude.x) && Mathf.Abs(grid.DxWrap(exclude.x, h.X)) < excludeRadius && Mathf.Abs(exclude.y - h.Z) < excludeRadius) continue;
                float seen = 0f;
                int cx = c % cw, cz = c / cw;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) { int n = Neighbour(cx + dx, cz + dz); if (n >= 0) seen = Mathf.Max(seen, lastShown[n]); }
                float novelty = .3f + .7f * Mathf.Clamp01((now - seen) / 75f);
                // beats weigh in: a capture, a breach or a strategic strike is worth filming at once
                float beat = (h.Flags & FlagStrategic) != 0 ? 3f : (h.Flags & (FlagCapture | FlagBreach)) != 0 ? 1.6f : (h.Flags & (FlagArtillery | FlagAir)) != 0 ? 1.2f : 1f;
                float s = h.Heat * novelty * beat;
                if (s > bestScore) { bestScore = s; best = h; best.Score = s; }
            }
            return best;
        }

        /// <summary>The 3 x 3 neighbourhood of a cell: its heat, heat-weighted centre, fire orientation, flags and owners (uses the last scan's heat).</summary>
        Hot Around(int c, float now)
        {
            var h = new Hot { Valid = true, Cell = c };
            int cx = c % cw, cz = c / cw;
            float bx = CentreX(c), bz = CentreZ(c), sx = 0f, sz = 0f, sc = 0f, ss = 0f;
            for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
            {
                int n = Neighbour(cx + dx, cz + dz);
                if (n < 0 || !listed[n] || cur[n] <= 0f) continue;
                float w = cur[n];
                float px = bx + grid.DxWrap(bx, CentreX(n)) + ox[n] / Mathf.Max(1e-3f, heat[n]);
                float pz = CentreZ(n) + oz[n] / Mathf.Max(1e-3f, heat[n]);
                h.Heat += w; sx += px * w; sz += pz * w; sc += ac[n]; ss += asn[n];
                h.Owners |= mask[n];
                if (now - flagAt[n] <= FlagLife) h.Flags |= flags[n];
            }
            if (h.Heat > 0f) { h.X = grid.BaseX(sx / h.Heat); h.Z = sz / h.Heat; } else { h.X = bx; h.Z = bz; }
            float r = Mathf.Sqrt(sc * sc + ss * ss);
            h.Axis = Mathf.Atan2(ss, sc) * .5f;
            h.AxisStrength = h.Heat > 0f ? Mathf.Clamp01(r / h.Heat) : 0f;
            return h;
        }

        /// <summary>The spot round a map point as it stands at the last scan (follows a shot's subject as the fight moves).</summary>
        public Hot At(float x, float z, float now)
        {
            if (grid == null) return new Hot();
            int c = CellOf(x, z);
            // the hottest of the 3 x 3 cells round the point, so the subject drifts with the fighting
            int cx = c % cw, cz = c / cw, best = c; float bh = -1f;
            for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) { int n = Neighbour(cx + dx, cz + dz); if (n >= 0 && listed[n] && cur[n] > bh) { bh = cur[n]; best = n; } }
            return Around(best, now);
        }

        // ------------------------------------------------------------------ the director

        /// <summary>What the census found round a subject (GameBootstrap.BattleCam.cs Survey).</summary>
        public struct Subject
        {
            public int Units, Infantry, Vehicles, Air, Horde, Buildings;
            public float X, Z, Spread;
            public int OwnerA, OwnerB, CountA, CountB;
            public bool Valid;
        }

        public Func<float, float, float, Subject> Survey;
        /// <summary>Fills the obstacles near a point (x, z, radius, height above the ground) for the line-of-sight check.</summary>
        public Action<float, float, float, List<Vector4>> Obstacles;
        /// <summary>A live shot's caption from its subject and flags (null or empty: none).</summary>
        public Func<Hot, Subject, string> Describe;

        public bool Active { get; private set; }
        public bool Scripted { get; private set; }
        public Shot Current => shot;
        /// <summary>The caption to show and when it was set (the HUD fades it); a new caption bumps the serial.</summary>
        public string Caption = "", SubCaption = "";
        public int CaptionSerial;
        /// <summary>Black over the picture while a cut happens (0..1).</summary>
        public float Fade;
        /// <summary>Where the camera is filming (map).</summary>
        public Vector3 Subject0 => new Vector3(anchor.x, 0, anchor.y);

        RtsCamera rts;
        WorldModel world;
        Shot shot;
        float shotStart, shotDur, scanAt, peakHeat, yaw0, d0, p0, fov0 = 40f, orbitRate, dollyX, dollyZ, fadeT = -1f;
        Vector2 anchor, anchorRaw, anchorVel;
        bool followUpPending, firstShot;
        Shot followUpShot;
        int shotCount, sinceWide;
        // the smoothed pose
        Vector2 pf, pfVel; float pd, pdVel, py, pyVel, pp, ppVel, pitchLift, restFov = -1f;
        bool snap, glide;
        float glideUntil;
        Shot pendingShot; Vector2 pendingAt; float pendingDur, pendingYaw; bool havePending;
        readonly List<Vector4> obstacles = new List<Vector4>(64);
        float obstaclesAt = -1f;
        Hot liveHot;

        public void Begin(RtsCamera camera, WorldModel w, float now, bool scripted)
        {
            rts = camera; world = w;
            Active = true; Scripted = scripted;
            firstShot = true; shotCount = 0; sinceWide = 9;
            followUpPending = false; havePending = false;
            pf = new Vector2(camera.Focus.x, camera.Focus.z); pd = Mathf.Clamp(camera.Distance, 3f, 40f); py = camera.Yaw; pp = camera.Pitch;
            pfVel = Vector2.zero; pdVel = pyVel = ppVel = 0f; pitchLift = 0f;
            anchor = anchorRaw = pf; anchorVel = Vector2.zero;
            shotStart = now; shotDur = 0f; scanAt = 0f; Fade = 0f; fadeT = -1f;
            Caption = SubCaption = "";
            restFov = -1f;
        }

        /// <summary>Leaves the camera where it is filming, as the match camera (telephoto, the zoom's own pitch, the player's hand).</summary>
        public void End()
        {
            if (!Active) return;
            Active = false; Scripted = false; Fade = 0f;
            if (rts == null) return;
            rts.Telephoto = false; rts.PitchOverride = -1f; rts.Apply();   // the non-telephoto lens comes back first (RtsCamera.baseFov)
            if (restFov > 0f) rts.Cam.fieldOfView = restFov;
            rts.Telephoto = true;
            rts.Distance = rts.TargetDistance = Mathf.Clamp(Mathf.Max(rts.Distance * 1.5f, 10f), 10f, 48f);
            rts.FollowTarget = null;
            rts.UserControl = true;
            rts.Apply();
        }

        /// <summary>A scripted shot (the recap): film this map point with this shot for <paramref name="seconds"/>.</summary>
        public void Play(float x, float z, Shot type, float seconds, float now, bool cut, float yawHint = float.NaN)
        {
            if (!Active) return;
            if (cut && !firstShot) { havePending = true; pendingShot = type; pendingAt = new Vector2(x, z); pendingDur = seconds; pendingYaw = yawHint; fadeT = 0f; return; }
            StartShot(type, new Vector2(x, z), seconds, now, cut || firstShot, yawHint, default);
        }

        /// <summary>Per frame while active: the live director (not scripted), the shot's motion, the smoothed pose, the camera.</summary>
        public void Step(float dt, float now)
        {
            if (!Active || rts == null || world == null || !world.Ready) return;
            dt = Mathf.Clamp(dt, 0f, .1f);
            // a cut: fade to black, change the shot under it, fade back
            if (fadeT >= 0f)
            {
                fadeT += dt;
                const float half = .28f;
                if (fadeT < half) Fade = fadeT / half;
                else
                {
                    if (havePending) { havePending = false; StartShot(pendingShot, pendingAt, pendingDur, now, true, pendingYaw, liveHot); }
                    Fade = Mathf.Clamp01(1f - (fadeT - half) / half);
                    if (fadeT >= half * 2f) { fadeT = -1f; Fade = 0f; }
                }
            }
            if (!Scripted) Direct(now);
            Pose(dt, now);
        }

        void Direct(float now)
        {
            if (now >= scanAt)
            {
                scanAt = now + .5f;
                float elapsed = now - shotStart;
                // the subject follows the fighting round it
                var here = At(anchorRaw.x, anchorRaw.y, now);
                if (here.Valid && here.Heat > .5f)
                {
                    float dx = grid.DxWrap(anchorRaw.x, here.X), dz = here.Z - anchorRaw.y;
                    float k = Mathf.Min(1f, 2.5f / Mathf.Max(.01f, Mathf.Sqrt(dx * dx + dz * dz)));   // at most 2.5 hexes a scan
                    anchorRaw += new Vector2(dx, dz) * Mathf.Min(1f, k);
                    anchorRaw.x = grid.BaseX(anchorRaw.x);
                }
                if (Survey != null && shot != Shot.Command && shot != Shot.Strike)
                {
                    var sub = Survey(anchorRaw.x, anchorRaw.y, 3.5f);
                    if (sub.Valid && sub.Units > 0)
                    {
                        // lean the frame onto the troops (events fall where the shells land, the men stand behind them)
                        float dx = grid.DxWrap(anchorRaw.x, sub.X), dz = sub.Z - anchorRaw.y;
                        anchorRaw += new Vector2(dx, dz) * .35f;
                    }
                }
                LastShown(anchorRaw.x, anchorRaw.y, now);
                float heatHere = here.Valid ? here.Heat : 0f;
                peakHeat = Mathf.Max(peakHeat * .97f, heatHere);
                var hot = Scan(now, firstShot ? new Vector2(float.NaN, 0) : anchorRaw, 8f);
                liveHot = hot;
                bool due = elapsed >= shotDur;
                bool died = elapsed >= 6f && heatHere < Mathf.Max(.6f, peakHeat * .12f);
                bool better = elapsed >= 6f && hot.Valid && hot.Score > Mathf.Max(Quiet * 2f, heatHere * 3.5f);
                bool urgent = hot.Valid && (hot.Flags & FlagStrategic) != 0 && shot != Shot.Strike && elapsed >= 1.5f;
                if (firstShot || followUpPending && due || due || died || better || urgent)
                {
                    if (followUpPending && due && !urgent && heatHere > Quiet * .5f)
                    {
                        followUpPending = false;
                        StartShot(followUpShot, anchorRaw, ShotLength(followUpShot), now, false, float.NaN, here);
                        return;
                    }
                    followUpPending = false;
                    NextLive(hot, here, now);
                }
            }
        }

        float ShotLength(Shot s)
        {
            float v = (shotCount * .37f) % 1f;   // a little deterministic variety
            switch (s)
            {
                case Shot.Wide: return 6f + v * 1.5f;
                case Shot.Track: return 8f + v * 3f;
                case Shot.Orbit: return 10f + v * 3f;
                case Shot.Command: return 9f + v * 3f;
                default: return 8f;
            }
        }

        void NextLive(Hot hot, Hot here, float now)
        {
            Vector2 at;
            Shot type;
            if (!hot.Valid || hot.Score < Quiet)
            {
                // nothing worth filming elsewhere: keep a slow wide shot on what there is (or where the camera is)
                if (here.Valid && here.Heat > Quiet * .4f && !firstShot) { at = anchorRaw; type = shot == Shot.Track ? Shot.Orbit : Shot.Track; }
                else { at = firstShot ? anchorRaw : anchorRaw; type = Shot.Wide; }
                Cut(type, at, type == Shot.Wide ? 12f : ShotLength(type), now, hot, glideOk: true);
                return;
            }
            at = new Vector2(hot.X, hot.Z);
            var sub = Survey != null ? Survey(hot.X, hot.Z, 5f) : default;
            if (sub.Valid && sub.Units > 0) at = Vector2.Lerp(at, new Vector2(grid.BaseX(hot.X + grid.DxWrap(hot.X, sub.X)), sub.Z), .4f);
            float far = Mathf.Sqrt(Sq(grid.DxWrap(anchorRaw.x, at.x)) + Sq(at.y - anchorRaw.y));
            Shot close;
            if ((hot.Flags & FlagStrategic) != 0) close = Shot.Strike;
            else if (sub.Units >= 70 || sub.Spread > 5.5f) close = Shot.Command;
            else if (sub.Buildings >= 3 || (hot.Flags & (FlagCapture | FlagBreach | FlagBase)) != 0) close = Shot.Orbit;
            else if (sub.Air > 0 && sub.Air * 2 >= sub.Units) close = Shot.Wide;
            else close = (shotCount % 3 == 2) ? Shot.Orbit : Shot.Track;
            if (close != Shot.Strike && close != Shot.Command && (firstShot || far > 14f) && sinceWide >= 2)
            {
                // a new front: establish it wide, then go in close
                Cut(Shot.Wide, at, 5.5f, now, hot, glideOk: false);
                followUpPending = close != Shot.Wide; followUpShot = close;
                return;
            }
            Cut(close, at, ShotLength(close), now, hot, glideOk: far < 14f);
        }

        void Cut(Shot type, Vector2 at, float dur, float now, Hot hot, bool glideOk)
        {
            bool telephotoChange = (type == Shot.Command) != (shot == Shot.Command);
            bool cut = firstShot || !glideOk || telephotoChange;
            if (cut && !firstShot)
            {
                havePending = true; pendingShot = type; pendingAt = at; pendingDur = dur; pendingYaw = float.NaN; fadeT = 0f;
                liveHot = hot;
                return;
            }
            StartShot(type, at, dur, now, cut, float.NaN, hot);
        }

        static float Sq(float v) => v * v;

        void StartShot(Shot type, Vector2 at, float dur, float now, bool cut, float yawHint, Hot hot)
        {
            bool wasFirst = firstShot;
            firstShot = false;
            shot = type; shotStart = now; shotDur = dur; shotCount++;
            sinceWide = type == Shot.Wide ? 0 : sinceWide + 1;
            anchorRaw = new Vector2(grid != null ? grid.BaseX(at.x) : at.x, at.y);
            peakHeat = hot.Valid ? hot.Heat : 0f;
            // the side-on view: across the line of fire when it is clear, else keep turning the way the camera faces
            float yawNow = py;
            float yawAcross = float.NaN;
            if (hot.Valid && hot.AxisStrength > .25f)
            {
                // the fire runs along (cos a, sin a) in map x, z; look along the front, perpendicular to it
                float a = hot.Axis + Mathf.PI * .5f;
                float vx = Mathf.Cos(a), vz = Mathf.Sin(a);
                float y1 = Mathf.Atan2(vx, -vz) * Mathf.Rad2Deg, y2 = y1 + 180f;
                yawAcross = Mathf.Abs(Mathf.DeltaAngle(yawNow, y1)) <= Mathf.Abs(Mathf.DeltaAngle(yawNow, y2)) ? y1 : y2;
            }
            float baseYaw = !float.IsNaN(yawHint) ? yawHint : !float.IsNaN(yawAcross) ? yawAcross : yawNow + (cut ? 35f + (shotCount * 47) % 70 : 18f);
            float v = (shotCount * .618f) % 1f;
            switch (type)
            {
                case Shot.Wide: d0 = 15f + v * 5f; p0 = 38f + v * 6f; fov0 = 42f; orbitRate = (shotCount % 2 == 0 ? 1f : -1f) * 1.6f; break;
                case Shot.Track: d0 = 2.5f + v * 1.1f; p0 = 13f + v * 5f; fov0 = 42f; orbitRate = (shotCount % 2 == 0 ? 1f : -1f) * .6f; break;
                case Shot.Orbit: d0 = 4.6f + v * 2.2f; p0 = 27f + v * 8f; fov0 = 42f; orbitRate = (shotCount % 2 == 0 ? 1f : -1f) * 4.2f; break;
                case Shot.Command: d0 = 30f + v * 12f; p0 = RtsCamera.BasePitch; fov0 = 0f; orbitRate = (shotCount % 2 == 0 ? 1f : -1f) * .5f; break;
                default: d0 = 13f + v * 3f; p0 = 46f; fov0 = 46f; orbitRate = 1.2f; break;
            }
            yaw0 = type == Shot.Command ? yawNow + Mathf.DeltaAngle(yawNow, Mathf.Round(yawNow / 45f) * 45f) * .5f : baseYaw;
            // a dolly alongside the front: slowly along the line of fire
            if (hot.Valid && hot.AxisStrength > .25f) { dollyX = Mathf.Cos(hot.Axis); dollyZ = Mathf.Sin(hot.Axis); }
            else { float r = yaw0 * Mathf.Deg2Rad; dollyX = Mathf.Cos(r); dollyZ = Mathf.Sin(r); }
            if (cut || wasFirst)
            {
                snap = true;
                anchor = anchorRaw; anchorVel = Vector2.zero;
            }
            else { glide = true; glideUntil = now + 2.4f; }
            obstaclesAt = -1f;
            if (!Scripted && Describe != null)
            {
                var sub = Survey != null ? Survey(anchorRaw.x, anchorRaw.y, 5f) : default;
                string text = Describe(hot.Valid ? hot : At(anchorRaw.x, anchorRaw.y, now), sub);
                if (!string.IsNullOrEmpty(text) && text != Caption) { Caption = text; SubCaption = ""; CaptionSerial++; }
            }
        }

        /// <summary>The recap's captions (a beat's main line and the AI's intent under it).</summary>
        public void SetCaption(string main, string sub) { Caption = main ?? ""; SubCaption = sub ?? ""; CaptionSerial++; }

        void Pose(float dt, float now)
        {
            float t = shotDur > 0f ? Mathf.Clamp01((now - shotStart) / shotDur) : 0f;
            float e = t * t * (3f - 2f * t);
            float elapsed = now - shotStart;
            // the subject, low-passed (a camera operator, not a tracker)
            if (snap) anchor = anchorRaw;
            else
            {
                float ax = anchor.x + grid.DxWrap(anchor.x, anchorRaw.x);
                var target = new Vector2(ax, anchorRaw.y);
                anchor = Vector2.SmoothDamp(anchor, target, ref anchorVel, 1.4f, 3f, dt);
                anchor.x = grid.BaseX(anchor.x);
            }
            float dist = d0, pitch = p0, yaw = yaw0;
            Vector2 focus = anchor;
            switch (shot)
            {
                case Shot.Wide: dist = d0 * (1f - .14f * e); yaw = yaw0 + orbitRate * elapsed; break;
                case Shot.Track:
                {
                    float slide = (e - .5f) * Mathf.Min(1.6f, d0 * .5f);
                    focus += new Vector2(dollyX, dollyZ) * slide;
                    yaw = yaw0 + orbitRate * elapsed;
                    break;
                }
                case Shot.Orbit: yaw = yaw0 + orbitRate * elapsed; dist = d0 * (1f - .06f * e); break;
                case Shot.Command: dist = d0 * (1f + .07f * e); yaw = yaw0 + orbitRate * elapsed; break;
                default: dist = d0 * (1f + .05f * e); yaw = yaw0 + orbitRate * elapsed; break;
            }
            if (SE.Runtime.App.GameSettings.ReducedMotion) yaw = yaw0;
            // obstacles on the way to the subject (refreshed once a second)
            if (now >= obstaclesAt)
            {
                obstaclesAt = now + 1f;
                obstacles.Clear();
                Obstacles?.Invoke(focus.x, focus.y, Mathf.Min(dist + 2f, 12f), obstacles);
                // heights become tops above the sea (one ground sample per obstacle, not one per check)
                for (int i = 0; i < obstacles.Count; i++) { var ob = obstacles[i]; ob.w += world.GroundHeight(ob.x, ob.y); obstacles[i] = ob; }
            }
            // smoothing: a glide to a new subject eases over ~2 s, inside a shot the pose follows closely
            float smooth = glide && now < glideUntil ? 1.1f : .45f;
            if (glide && now >= glideUntil) glide = false;
            if (snap)
            {
                pf = focus; pd = dist; py = yaw; pp = pitch; pfVel = Vector2.zero; pdVel = pyVel = ppVel = 0f; snap = false;
                pitchLift = Lift(pf, pd, py, pp);
            }
            else
            {
                float fx = pf.x + grid.DxWrap(pf.x, focus.x);
                pf = Vector2.SmoothDamp(pf, new Vector2(fx, focus.y), ref pfVel, smooth, 40f, dt);
                pf.x = grid.BaseX(pf.x);
                pd = Mathf.SmoothDamp(pd, dist, ref pdVel, smooth * 1.3f, 80f, dt);
                py = Mathf.SmoothDampAngle(py, yaw, ref pyVel, smooth * 1.2f, 90f, dt);
                pp = Mathf.SmoothDamp(pp, pitch, ref ppVel, smooth * 1.2f, 60f, dt);
                float want = Lift(pf, pd, py, pp);
                // up at once when the view would be blocked; back down slowly
                pitchLift = want > pitchLift ? Mathf.Lerp(pitchLift, want, 1f - Mathf.Exp(-dt * 10f)) : Mathf.Lerp(pitchLift, want, 1f - Mathf.Exp(-dt * .8f));
            }
            bool command = shot == Shot.Command;
            rts.FollowTarget = null;
            rts.UserControl = false;
            rts.Telephoto = command;
            rts.PitchOverride = command ? -1f : Mathf.Clamp(pp + pitchLift, 4f, 80f);
            rts.Focus = new Vector3(pf.x, rts.Focus.y, pf.y);
            rts.Distance = rts.TargetDistance = pd;
            rts.Yaw = py;
            rts.Shake = 0f;
            rts.Apply();
            if (!command)
            {
                if (restFov < 0f) restFov = rts.Cam.fieldOfView;   // the non-telephoto lens RtsCamera just restored
                rts.Cam.fieldOfView = fov0;
            }
        }

        /// <summary>Degrees the pitch must rise so the line from the eye to the subject clears the ground and the buildings.</summary>
        float Lift(Vector2 focus, float dist, float yaw, float pitch)
        {
            if (shot == Shot.Command) return 0f;
            float lift = 0f;
            for (int k = 0; k < 10; k++)
            {
                if (Clear(focus, dist, yaw, pitch + lift)) return lift;
                lift += 4f;
                if (pitch + lift > 78f) break;
            }
            return lift;
        }

        bool Clear(Vector2 focus, float dist, float yawDeg, float pitchDeg)
        {
            float y = yawDeg * Mathf.Deg2Rad, p = pitchDeg * Mathf.Deg2Rad;
            float gy = world.GroundHeight(focus.x, focus.y);
            // the eye in map space (RtsCamera.Apply: look = Euler(pitch, yaw, 0), eye = focus - look * forward * distance)
            float ex = focus.x - dist * Mathf.Sin(y) * Mathf.Cos(p), ez = focus.y + dist * Mathf.Cos(y) * Mathf.Cos(p), ey = gy + dist * Mathf.Sin(p);
            for (int i = 0; i < 5; i++)
            {
                float s = i * .2f;
                float x = grid.BaseX(Mathf.Lerp(ex, focus.x, s)), z = Mathf.Lerp(ez, focus.y, s), h = Mathf.Lerp(ey, gy, s);
                float margin = Mathf.Lerp(.06f + dist * .025f, .015f, s);
                if (h < world.GroundHeight(x, z) + margin) return false;
                if (h < CameraFloor.TopAt(x, z) + margin) return false;
                for (int o = 0; o < obstacles.Count; o++)
                {
                    var ob = obstacles[o];
                    float dx = grid.DxWrap(ob.x, x), dz = z - ob.y;
                    if (dx * dx + dz * dz > Sq(ob.z + .05f)) continue;
                    if (h < ob.w + .05f) return false;
                }
            }
            return true;
        }
    }
}
