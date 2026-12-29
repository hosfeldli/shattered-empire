using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.CameraControl;
using SE.Runtime.Effects;
using SE.Runtime.Input;
using SE.Runtime.Military;
using SE.Runtime.UI;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The battle camera in the match (fb/cinecam, 2026-12-28; Camera/BattleCam.cs). F9 (rebindable: "battlecam") or the
    /// camera button top right (players and spectators; also in the observer popover) hands the view to the director, which
    /// films the most interesting fighting this viewer can see; any key, click, scroll or a real mouse move gives the
    /// command view back at once, where the camera was filming. Every frame the client's own combat events add heat to the
    /// director's field (cheap: a switch and a few float operations per event), so the camera knows where the fighting is
    /// the moment it is switched on. The census (Survey) walks the unit slots near the subject twice a second; the obstacles
    /// near the subject are gathered once a second. The interface is hidden behind a thin letterbox with small captions
    /// ("Ashfall assaults Signal Point"; Settings › Camera can turn them off).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        readonly BattleCam battleCam = new BattleCam();
        int battleCamInputFrame = -1;
        float battleCamStartedAt = -100f, battleCamMouse;
        int battleCamCaption = -1;
        int[] cineTypeCat = new int[0];   // per unit type index: 0 infantry, 1 vehicle, 2 aircraft, 3 the Blight, -1 not looked up
        int[] cineWeaponFlag = new int[0];
        object cineWeaponDefs;
        readonly int[] cineOwnerCount = new int[32];

        /// <summary>The battle camera or the recap drives the view this frame (the command camera's own update is skipped).</summary>
        bool BattleCamDriving => battleCam.Active;
        /// <summary>The click or key that left the battle camera is not also an order.</summary>
        bool BattleCamTakesPointer => battleCam.Active || battleCamInputFrame == Time.frameCount;

        void InitBattleCam()
        {
            battleCam.Survey = CineSurvey;
            battleCam.Obstacles = CineObstacles;
            battleCam.Describe = DescribeBattle;
            Hud.BattleCamToggle = PerfFlags.OffBattleCam ? null : (System.Action)ToggleBattleCam;
            Hud.BattleCamOn = () => battleCam.Active && !battleCam.Scripted;
            Hud.RecapPlay = PerfFlags.OffBattleCam ? null : (System.Action<JObject, JObject, System.Action>)StartRecap;
        }

        void ToggleBattleCam()
        {
            if (recapActive) { EndRecap(); return; }
            if (battleCam.Active) { StopBattleCam(); return; }
            if (phase != Phase.Playing || !session.Ready || (hud?.MenuVisible ?? false)) return;
            if (BodyCamViewing) bodyCam.Exit(session.Units, units);
            battleCam.Bind(session.World);
            battleCam.Begin(rts, session.World, time, false);
            battleCamStartedAt = time; battleCamMouse = 0f; battleCamCaption = -1;
        }

        void StopBattleCam()
        {
            if (!battleCam.Active) return;
            battleCam.End();
            UnitRenderer.HideOverlays = false;
            hud?.SetCinematic(false, false);
        }

        void ResetBattleCam()
        {
            if (recapActive) EndRecap(false);
            StopBattleCam();
        }

        /// <summary>Present, before the shared event pass: this frame's events heat the director's field (always, while playing).</summary>
        void NoteBattleEvents()
        {
            if (!session.Ready || !session.ActionRts || session.MatchOver || PerfFlags.OffBattleCam) return;
            var world = session.World;
            battleCam.Bind(world);
            var g = world.Grid;
            var store = session.Units;
            float now = time;
            if (!ReferenceEquals(cineWeaponDefs, session.Defs)) CineWeapons();
            foreach (var e in session.Events)
            {
                switch (e.Kind)
                {
                    case "fire":
                    {
                        if (!CinePoint(e, true, g, out float x, out float z)) break;
                        int owner = store.TryGet(e.Shooter, out var sh) ? sh.Owner : -1;
                        float w = .12f, dx = 0f, dz = 0f;
                        if (CinePoint(e, false, g, out float tx, out float tz)) { dx = g.DxWrap(x, tx); dz = tz - z; }
                        if (owner >= 0 && CineCategory(sh.TypeIndex) == 1) w = .3f;
                        battleCam.Note(x, z, w, owner, 0, now, dx, dz);
                        break;
                    }
                    case "hit":
                        if (CinePoint(e, false, g, out float hx, out float hz)) battleCam.Note(hx, hz, .06f, -1, 0, now);
                        break;
                    case "impact":
                    {
                        if (!CinePoint(e, false, g, out float x, out float z)) break;
                        int f = e.Weapon >= 0 && e.Weapon < cineWeaponFlag.Length ? cineWeaponFlag[e.Weapon] : 0;
                        battleCam.Note(x, z, e.Radius > 0f ? 1f + e.Radius * 1.5f : .35f, -1, f, now);
                        break;
                    }
                    case "kill":
                    {
                        if (!CinePoint(e, false, g, out float x, out float z)) break;
                        string t = e.UnitType ?? "";
                        if (t.StartsWith("blight")) battleCam.Note(x, z, .3f, e.Owner, BattleCam.FlagMire, now);
                        else
                        {
                            bool vehicle = t.Contains("tank") || t.Contains("car") || t.Contains("artillery") || t.Contains("buggy") || t == "technical" || t == "mech_infantry" || t == "exo_infantry";
                            battleCam.Note(x, z, vehicle ? 5f : 2.5f, e.Owner, BattleCam.FlagKill, now);
                        }
                        break;
                    }
                    case "bhit":
                    {
                        if (!CinePoint(e, false, g, out float x, out float z)) break;
                        bool known = session.Structures.Buildings.TryGetValue(e.Target, out var b);
                        if (e.Outcome == "destroyed")
                        {
                            bool wall = known && IsWallPiece(b.Type);
                            battleCam.Note(x, z, wall ? 10f : 6f, known ? b.Owner : -1, wall ? BattleCam.FlagBreach | BattleCam.FlagBase : BattleCam.FlagBase, now);
                        }
                        else battleCam.Note(x, z, .5f, known ? b.Owner : -1, BattleCam.FlagBase, now);
                        break;
                    }
                    case "capture":
                        if (CinePoint(e, false, g, out float cx, out float cz) || CinePoint(e, true, g, out cx, out cz)) battleCam.Note(cx, cz, 30f, e.Owner, BattleCam.FlagCapture, now);
                        break;
                    case "launch":
                    {
                        bool warhead = e.Weapon >= 0 && e.Weapon < cineWeaponFlag.Length && (cineWeaponFlag[e.Weapon] & BattleCam.FlagStrategic) != 0;
                        if (CinePoint(e, true, g, out float x, out float z)) battleCam.Note(x, z, warhead ? 15f : .8f, -1, warhead ? BattleCam.FlagStrategic : 0, now);
                        break;
                    }
                    case "mimpact":
                        if (CinePoint(e, false, g, out float mx, out float mz)) battleCam.Note(mx, mz, 80f, -1, BattleCam.FlagStrategic, now);
                        break;
                    case "strafe":
                        if (CinePoint(e, false, g, out float sx, out float sz)) battleCam.Note(sx, sz, 6f, -1, BattleCam.FlagAir, now);
                        break;
                    case "flak":
                        if (CinePoint(e, false, g, out float fx2, out float fz2)) battleCam.Note(fx2, fz2, .4f, -1, BattleCam.FlagAir, now);
                        break;
                }
            }
        }

        /// <summary>An event's map point (origin or destination: the exact point, else its hex's centre).</summary>
        static bool CinePoint(CombatEvent e, bool origin, SE.Core.World.HexGrid g, out float x, out float z)
        {
            if (origin ? e.HasOrigin : e.HasDestination) { var p = origin ? e.Origin : e.Destination; x = p.X; z = p.Z; return true; }
            int t = origin ? e.From : e.To;
            if (t >= 0 && t < g.N) { x = g.CenterX(t); z = g.CenterZ(t); return true; }
            x = z = 0f; return false;
        }

        void CineWeapons()
        {
            cineWeaponDefs = session.Defs;
            var keys = session.Defs?["WEAPON_KEYS"] as JArray;
            cineWeaponFlag = new int[keys?.Count ?? 0];
            for (int i = 0; i < cineWeaponFlag.Length; i++)
            {
                string k = ProtocolDecoder.Str(keys[i], "");
                cineWeaponFlag[i] = k == "warhead" ? BattleCam.FlagStrategic
                    : k == "bombs" || k == "drone_strike" || k == "gau8" ? BattleCam.FlagAir
                    : k == "howitzer" || k == "himars" || k == "rockets" || k == "missile" || k == "mortar" ? BattleCam.FlagArtillery : 0;
            }
        }

        int CineCategory(int typeIndex)
        {
            if (typeIndex < 0) return 0;
            if (typeIndex >= cineTypeCat.Length)
            {
                int old = cineTypeCat.Length;
                System.Array.Resize(ref cineTypeCat, Mathf.Max(typeIndex + 1, session.Units.Types.Count));
                for (int i = old; i < cineTypeCat.Length; i++) cineTypeCat[i] = -1;
            }
            int c = cineTypeCat[typeIndex];
            if (c >= 0) return c;
            string n = session.Units.Types.Name(typeIndex);
            c = n.StartsWith("blight") ? 3
                : n == "fighter" || n == "jet_fighter" || n == "bomber" || n == "helicopter" || n.Contains("drone") && n != "repair_drone_team" ? 2
                : n.Contains("tank") || n.Contains("car") || n.Contains("buggy") || n.Contains("artillery") || n == "technical" || n == "mech_infantry" || n == "exo_infantry" || n == "missile_battery" || n == "air_defense" || n.Contains("truck") ? 1 : 0;
            cineTypeCat[typeIndex] = c;
            return c;
        }

        /// <summary>The census round a subject: units by kind, the two sides with most there, their centre and spread, buildings.</summary>
        BattleCam.Subject CineSurvey(float x, float z, float r)
        {
            var s = new BattleCam.Subject { Valid = true, OwnerA = -1, OwnerB = -1 };
            if (!session.Ready) return s;
            var g = session.World.Grid;
            var st = session.Units;
            float r2 = r * r, sx = 0f, sz = 0f, ss = 0f;
            System.Array.Clear(cineOwnerCount, 0, cineOwnerCount.Length);
            for (int i = 0; i < st.SlotCount; i++)
            {
                ref var rec = ref st.Records[i];
                if (!rec.InUse || rec.Hp <= 0) continue;
                float px, pz;
                if (rec.Motion.Present) { px = rec.Motion.X; pz = rec.Motion.Z; }
                else if (rec.Tile >= 0 && rec.Tile < g.N) { px = g.CenterX(rec.Tile); pz = g.CenterZ(rec.Tile); }
                else continue;
                float dx = g.DxWrap(x, px), dz = pz - z, d2 = dx * dx + dz * dz;
                if (d2 > r2) continue;
                s.Units++;
                switch (CineCategory(rec.TypeIndex)) { case 1: s.Vehicles++; break; case 2: s.Air++; break; case 3: s.Horde++; break; default: s.Infantry++; break; }
                sx += dx; sz += dz; ss += d2;
                if (rec.Owner >= 0 && rec.Owner < cineOwnerCount.Length) cineOwnerCount[rec.Owner]++;
            }
            if (s.Units > 0)
            {
                float mx = sx / s.Units, mz = sz / s.Units;
                s.X = g.BaseX(x + mx); s.Z = z + mz;
                s.Spread = Mathf.Sqrt(Mathf.Max(0f, ss / s.Units - mx * mx - mz * mz));
            }
            else { s.X = x; s.Z = z; }
            for (int o = 0; o < cineOwnerCount.Length; o++)
            {
                int n = cineOwnerCount[o];
                if (n <= 0) continue;
                if (n > s.CountA) { s.OwnerB = s.OwnerA; s.CountB = s.CountA; s.OwnerA = o; s.CountA = n; }
                else if (n > s.CountB) { s.OwnerB = o; s.CountB = n; }
            }
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (!b.HasPosition) continue;
                float dx = g.DxWrap(x, b.X), dz = b.Z - z;
                if (dx * dx + dz * dz <= r2) s.Buildings++;
            }
            return s;
        }

        /// <summary>The buildings near the subject, as (x, z, radius, height) for the battle camera's line of sight.</summary>
        void CineObstacles(float x, float z, float r, List<Vector4> into)
        {
            if (!session.Ready) return;
            var g = session.World.Grid;
            float r2 = r * r;
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (!b.HasPosition || into.Count >= 64) continue;
                float dx = g.DxWrap(x, b.X), dz = b.Z - z;
                if (dx * dx + dz * dz > r2) continue;
                float rad = EffectsRenderer.BuildingRadius(b.Type, .3f);
                into.Add(new Vector4(g.NearX(b.X, x), b.Z, rad, Mathf.Clamp(rad * 1.3f, .18f, 1f)));
            }
        }

        string CineName(int id)
        {
            if (id < 0) return "";
            foreach (var c in session.Welcome?.Civs ?? System.Array.Empty<CivInfo>()) if (c.Id == id) return c.Name;
            return "";
        }

        /// <summary>A live shot's caption: who is fighting whom where ("Ashfall assaults Signal Point").</summary>
        string DescribeBattle(BattleCam.Hot hot, BattleCam.Subject sub)
        {
            float x = hot.Valid ? hot.X : sub.X, z = hot.Valid ? hot.Z : sub.Z;
            var g = session.World.Grid;
            string site = null; int siteOwner = -1; float best = 49f;
            foreach (var o in session.Objectives.Values)
            {
                if (string.IsNullOrEmpty(o.Name)) continue;
                float dx = g.DxWrap(x, o.X), dz = o.Z - z, d2 = dx * dx + dz * dz;
                if (d2 < best) { best = d2; site = o.Name; siteOwner = o.Owner; }
            }
            bool near = best < 12f;
            string where = site == null ? "in the field" : (near ? "at " : "near ") + site;
            int f = hot.Valid ? hot.Flags : 0;
            string a = CineName(sub.OwnerA), b = sub.CountB >= 2 ? CineName(sub.OwnerB) : "";
            if ((f & BattleCam.FlagStrategic) != 0) return "Strategic strike " + where;
            if (sub.Horde > 0 && sub.Horde * 2 >= sub.Units) return SE.Runtime.UI.ModeNames.Enemy + " surges " + where;
            if ((f & BattleCam.FlagCapture) != 0 && near && siteOwner >= 0 && CineName(siteOwner).Length > 0) return CineName(siteOwner) + " takes " + site;
            if (a.Length > 0 && b.Length > 0)
            {
                string attacker = near && siteOwner == sub.OwnerA ? b : near && siteOwner == sub.OwnerB ? a : null;
                if (attacker != null && (f & BattleCam.FlagBreach) != 0) return attacker + " breaches the walls of " + site;
                if (attacker != null) return attacker + " assaults " + site;
                if ((f & BattleCam.FlagArtillery) != 0) return "Shells fall as " + a + " and " + b + " clash " + where;
                return a + " and " + b + " clash " + where;
            }
            if ((f & BattleCam.FlagAir) != 0) return "Air strike " + where;
            if ((f & BattleCam.FlagArtillery) != 0) return "Artillery " + where;
            if (a.Length > 0 && sub.Units >= 4) return a + " on the move " + where;
            return site != null && near ? "Fighting at " + site : "";
        }

        /// <summary>
        /// Present, in place of the command camera's update while the battle camera or the recap drives the view, and every
        /// frame for the toggle: the key, leaving on any input, the shot and the interface (letterbox, captions, cut fades).
        /// </summary>
        void StepBattleCam(float dt)
        {
            if (PerfFlags.OffBattleCam) return;
            bool playing = phase == Phase.Playing && !(hud?.MenuVisible ?? false);
            if (recapActive) { StepRecap(dt, playing); return; }
            if (!battleCam.Active)
            {
                if (playing && session.Ready && InputFacade.Action("battlecam") && !BodyCamViewing) { ToggleBattleCam(); battleCamInputFrame = Time.frameCount; }
                return;
            }
            if (!playing || BodyCamViewing || session.MatchOver) { StopBattleCam(); return; }
            if (time - battleCamStartedAt > .35f && CineUserInput())
            {
                battleCamInputFrame = Time.frameCount;
                if (InputFacade.Pressed(KeyCode.Escape)) commander.EscapeFrame = Time.frameCount;   // Escape leaves the camera, not into the menu
                StopBattleCam();
                return;
            }
            battleCam.Step(dt, time);
            UnitRenderer.HideOverlays = true;
            hud?.SetCinematic(true, false);
            if (battleCam.CaptionSerial != battleCamCaption)
            {
                battleCamCaption = battleCam.CaptionSerial;
                if (GameSettings.BattleCamCaptions) hud?.CineCaption(battleCam.Caption, battleCam.SubCaption, 5.5f);
            }
            hud?.CineFade(battleCam.Fade);
        }

        /// <summary>Any key, button, scroll or a deliberate mouse move (more than ~40 px within a moment) this frame.</summary>
        bool CineUserInput()
        {
            if (cineShotsCapturing) return false;   // -cine-shots capture (GameBootstrap.CineShots.cs)
            if (InputFacade.AnyKeyDown || InputFacade.LeftDown || InputFacade.RightDown || InputFacade.MiddleDown || Mathf.Abs(InputFacade.Scroll) > .01f) return true;
            if (!Application.isFocused || reviewCapturing) { battleCamMouse = 0f; return false; }
            battleCamMouse = battleCamMouse * Mathf.Exp(-Time.unscaledDeltaTime / .25f) + InputFacade.MouseDelta.magnitude;
            return time - battleCamStartedAt > .8f && battleCamMouse > 40f;
        }
    }
}
