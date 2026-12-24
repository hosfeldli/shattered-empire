using System;
using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The title screen's backdrop (fb/titlescreen 2026-12-24): an offline, staged front-line compound at dusk behind the
    /// main menu. A walled command base (reinforced concrete walls, a gate on the road, one breach in rubble) with two of
    /// its buildings shelled (one burning), burnt-out wrecks and churned, scorched ground outside, a patrol of tanks and
    /// infantry circling inside the wall, two smoke columns and now and then a distant shell on the horizon. The camera
    /// orbits slowly, eases in and out and keeps the compound to the right of the menu column. Nothing here touches a
    /// match: the staging lives in the menu's own throwaway world and the next match's welcome replaces it.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        float menuSnapshotAt, menuStarted, menuShellAt;
        Vector2 menuHeadquarters;
        float menuGateBearing;
        readonly List<float3> menuSmoke = new List<float3>(4);
        const float MenuWallRadius = 3.05f, MenuPatrolRadius = 2.68f, MenuGateHalf = .21f;
        const int MenuWallPieces = 10, MenuBreach = 5;

        /// <summary>The bearing of the breach in the wall (the middle of the missing piece).</summary>
        float MenuBreachBearing => menuGateBearing + MenuGateHalf + (math.PI * 2f - MenuGateHalf * 2f) / MenuWallPieces * (MenuBreach + .5f);

        void LevelMenuTerrain(int center)
        {
            var w = session.World; var g = w.Grid;
            float cx = g.CenterX(center), cz = g.CenterZ(center);
            byte datum = (byte)Mathf.Clamp(w.Geo[center * 6], 134, 151);
            var delta = new GeoMessage();
            for (int cy = 0; cy < w.ChunksH; cy++) for (int chunkX = 0; chunkX < w.ChunksW; chunkX++)
            {
                var mask = new byte[32]; var data = new List<byte>();
                for (int i = 0; i < 256; i++)
                {
                    int q = chunkX * 16 + i % 16, r = cy * 16 + i / 16;
                    if (q >= g.W || r >= g.H) continue;
                    int tile = r * g.W + q; float distance = Vector2.Distance(new Vector2(g.CenterX(tile),g.CenterZ(tile)),new Vector2(cx,cz));
                    if (distance > 5.6f || w.IsSea(tile) || w.IsRiver(tile) || w.IsLake(tile)) continue;
                    float blend = Mathf.SmoothStep(0,1,Mathf.Clamp01((5.6f-distance)/1.9f));
                    mask[i >> 3] |= (byte)(1 << (i & 7));
                    for (int b = 0; b < 6; b++) data.Add(b == 0 ? (byte)Mathf.RoundToInt(Mathf.Lerp(w.Geo[tile*6],datum,blend))
                        : b == 1 && distance < 3.7f ? (byte)3 : w.Geo[tile*6+b]);
                }
                if (data.Count > 0) delta.Chunks.Add(new GeoChunk { Cx=chunkX,Cy=cy,Mask=mask,Data=data.ToArray() });
            }
            session.ApplyGeo(delta);
        }

        void StageMenuWorld()
        {
            var w = session.World; var g = w.Grid;
            bool Dry(float x, float z)
            {
                int t = g.TileAt(x, z);
                return t >= 0 && w.Biome[t] >= 2 && w.Biome[t] < 8 && !w.IsLake(t) && !w.IsRiver(t);
            }
            // the compound needs dry ground out past its wall (radius 3.05); the ring of buildings alone (radius 2) is the
            // fallback when the world has no such place
            int Pick(float reach)
            {
                int found = -1; float best = float.MaxValue;
                for (int t = 0; t < g.N; t++)
                {
                    float x = g.CenterX(t), z = g.CenterZ(t);
                    if (!Dry(x, z)) continue;
                    bool fit = true;
                    for (int i = 0; i < 12 && fit; i++)
                    {
                        float a = .44f + i * math.PI / 6;
                        for (int k = 0; k < 2 && fit; k++)
                        {
                            float r = k == 0 ? 2.0f : reach;
                            float px = x + math.sin(a) * r, pz = z + math.cos(a) * r * .95f;
                            fit = Dry(px - .5f, pz) && Dry(px + .5f, pz) && Dry(px, pz - .5f) && Dry(px, pz + .5f);
                        }
                    }
                    if (!fit) continue;
                    float score = Mathf.Abs(t % g.W - g.W * .5f) + Mathf.Abs(t / g.W - g.H * .5f) + w.Height[t] * 7;
                    if (score < best) { best = score; found = t; }
                }
                return found;
            }
            int center = Pick(3.6f);
            if (center < 0) center = Pick(2.0f);
            if (center < 0) center = g.N / 2;
            menuHeadquarters = new Vector2(g.CenterX(center), g.CenterZ(center));
            LevelMenuTerrain(center);
            var parcels = new BaseParcel[9];
            parcels[0] = new BaseParcel { Tile = center, Id = 0, Tier = 1, X = menuHeadquarters.x, Z = menuHeadquarters.y, Yaw = .44f, Width = 1.12f, Depth = 1.12f };
            var buildings = new List<BuildingRecord>();
            BuildingRecord Record(string type, BaseParcel p, int id) => new BuildingRecord
            { Id = id, City = 1, Slot = p.Id, Type = type, Tile = p.Tile, Owner = 0, Hp = 100, Done = true, Active = true,
                Progress = 100, Tier = 2, Era = 1, Level = 1, HasPosition = true, HasYaw = true, X = p.X, Z = p.Z,
                Yaw = SE.Runtime.Cities.CityRenderer.ExitsOutward(type) ? p.Yaw + Mathf.PI : p.Yaw };   // 0.9.0: troop producers face outwards
            buildings.Add(Record("town", parcels[0], 1000));
            string[] types = { "depot", "motor_works", "barracks", null, "power_plant", "airfield", "heavy_weapons", null };
            for (int i = 0; i < 8; i++)
            {
                float angle = .44f + i * math.PI / 4, radius = 1.92f + math.sin(i * 2.1f) * .09f;
                float x = menuHeadquarters.x + math.sin(angle) * radius * 1.05f, z = menuHeadquarters.y + math.cos(angle) * radius * .96f;
                var p = new BaseParcel { Id = 17 + i, Tier = i % 2 == 0 ? 1 : i == 1 || i == 5 ? 2 : 3, Tile = g.TileAt(x, z), X = x, Z = z,
                    Yaw = Mathf.Atan2(menuHeadquarters.x - x, menuHeadquarters.y - z), Width = .96f, Depth = .90f };
                parcels[i + 1] = p;
                if (types[i] != null)
                {
                    var b = Record(types[i], p, 1001 + i);
                    // the front has reached this base: the heavy weapons works is shelled and burning, the power plant scarred
                    if (types[i] == "heavy_weapons") { b.Hp = 30; b.Fire = true; }
                    else if (types[i] == "power_plant") b.Hp = 55;
                    buildings.Add(b);
                }
                w.Owner[p.Tile] = 0; w.Urban[p.Tile >> 3] |= (byte)(1 << (p.Tile & 7));
            }
            int road = center;
            for (int i = 0; i < 7; i++)
            {
                int next = g.Nb[road * 6]; if (next < 0 || !Dry(g.CenterX(next), g.CenterZ(next))) break;
                w.Road[road] |= 2; w.Road[next] |= 2 << 12; road = next;
            }
            // the road leaves through the gate: its first step from the headquarters gives the gate's bearing
            int first = g.Nb[center * 6];
            menuGateBearing = first >= 0 ? Mathf.Atan2(g.CenterX(first) - menuHeadquarters.x, g.CenterZ(first) - menuHeadquarters.y) : 0f;

            // the city wall: reinforced concrete (level 2) round the ring, a gate on the road and a breach in rubble opposite
            float span = (math.PI * 2f - MenuGateHalf * 2f) / MenuWallPieces, half = span * .5f;
            BuildingRecord WallRecord(string type, int id, float a, float h, int hp)
            {
                float x = menuHeadquarters.x + math.sin(a) * MenuWallRadius, z = menuHeadquarters.y + math.cos(a) * MenuWallRadius;
                return new BuildingRecord
                {
                    Id = id, City = 1, Type = type, Tile = g.TileAt(x, z), Owner = 0, Hp = hp, Done = true, Active = true, Progress = 100,
                    Tier = 2, Era = 1, Level = 2, HasPosition = true, HasYaw = true, X = x, Z = z, Yaw = a,
                    IsWall = true, WallSite = 1, WallAngle = a, WallHalf = h, WallRadius = MenuWallRadius, WallCx = menuHeadquarters.x, WallCz = menuHeadquarters.y,
                };
            }
            buildings.Add(WallRecord("city_gate", 1100, menuGateBearing, MenuGateHalf, 100));
            var rubble = new List<float>(2);
            for (int i = 0; i < MenuWallPieces; i++)
            {
                float a = menuGateBearing + MenuGateHalf + half + i * span;
                if (i == MenuBreach) { rubble.Add(a); rubble.Add(half); continue; }
                int hp = i == MenuBreach - 1 || i == MenuBreach + 1 ? 34 : i == 2 ? 66 : 100;   // the pieces either side of the breach are cracked
                buildings.Add(WallRecord("city_wall", 1101 + i, a, half * .985f, hp));
            }

            var site = new ObjectiveSite { Id = 1, Tile = center, X = menuHeadquarters.x, Z = menuHeadquarters.y, IsBase = true, Owner = 0,
                Headquarters = 1000, Tier = 2, VisualTier = 2, Capacity = 6, RingVersion = 1, Operational = true, Maturity = 35, Name = "Reclamation Command", Kind = "military", Parcels = parcels, Slots = Array.Empty<int>(),
                Wall = 2, WallR = MenuWallRadius, WallRubble = rubble.ToArray() };
            session.Objectives.Clear(); session.Objectives[1] = site;
            city.ActionRts = true; city.SetShowcaseRoads(null); city.SetObjectives(session.Objectives.Values);
            session.Structures.ApplyBuildings(buildings.ToArray(), w, session.DirtyCells);
            w.ApplyUrban(w.Urban); w.MarkRoadsChanged(); session.Age = 1;
            // Offline set dressing: clustered woodland beyond the operating compound.
            // Nothing changes the authoritative match world or its navigation.
            for (int t = 0; t < g.N; t++)
            {
                float x = g.CenterX(t) - menuHeadquarters.x, z = g.CenterZ(t) - menuHeadquarters.y;
                if (x * x + z * z < 16 || !Dry(g.CenterX(t), g.CenterZ(t)) || w.IsUrban(t) || w.Road[t] != 0) continue;
                bool grove = (x + 4.5f) * (x + 4.5f) / 8 + (z - 3.8f) * (z - 3.8f) / 6 < 1 ||
                    (x - 4.8f) * (x - 4.8f) / 10 + (z - 4.9f) * (z - 4.9f) / 7 < 1;
                if (grove && t % 7 != 0) w.Biome[t] = 4;
            }
            StageMenuBattlefield(Dry);
            terrain.SetMapStyle(0, 1f);   // R13: the menu district is always temperate summer (not the last match biome)
            terrain.MarkAllDirty();
            rts.Yaw = -32;
            menuStarted = time; menuSnapshotAt = 0; menuShellAt = time + 6f;
            AnimateMenuCamera(0f);
            atmosphere.MenuMood();
            // fb/titlescreen: a lower, redder sun through more haze and drifting cloud, so the scene reads as dusk on a front
            atmosphere.SunElevation = 15f; atmosphere.SunTintAmount = .78f; atmosphere.Haze = .58f; atmosphere.Cloud = .34f; atmosphere.Dim = .9f;
        }

        /// <summary>
        /// The fighting that reached the compound: burnt-out wrecks (some still burning) and churned, scorched ground in the
        /// approach to the breach and on the road, shell craters, and the two smoke columns the backdrop keeps alive. The
        /// warzone renderer and the effects read it exactly like a match's battlefield (wreck fires come from BurningWrecks).
        /// </summary>
        void StageMenuBattlefield(Func<float, float, bool> dry)
        {
            var g = session.World.Grid;
            fx.ClearPersistent();   // the last match's craters and wreck smoke stay behind with it
            var wrecks = new List<WreckRecord>();
            var scorch = new List<TileValue>();
            var stage = new List<TileValue>();
            var seen = new HashSet<int>();
            float breach = MenuBreachBearing;
            Vector2 At(float bearing, float radius) => new Vector2(menuHeadquarters.x + math.sin(bearing) * radius, menuHeadquarters.y + math.cos(bearing) * radius);
            void Wreck(string type, float bearing, float radius, float yaw, bool burning)
            {
                var p = At(bearing, radius);
                int t = g.TileAt(p.x, p.y);
                if (t < 0 || !dry(p.x, p.y)) return;
                wrecks.Add(new WreckRecord { Tile = t, Owner = 1, Type = type, Burning = burning, HasPosition = true, X = p.x, Z = p.y, Yaw = yaw });
            }
            void Ground(float bearing, float radius, float value, bool burnt)
            {
                var p = At(bearing, radius);
                int t = g.TileAt(p.x, p.y);
                if (t < 0 || !dry(p.x, p.y) || !seen.Add(t)) return;
                stage.Add(new TileValue { Tile = t, Value = value });
                if (burnt) scorch.Add(new TileValue { Tile = t, Value = .8f });
            }
            // the assault on the breach: armour knocked out in front of it, the ground churned
            Wreck("tank", breach - .16f, 4.0f, breach + 2.6f, true);
            Wreck("armored_car", breach + .22f, 4.6f, breach + 3.4f, false);
            Wreck("tank", breach + .05f, 5.6f, breach + 2.9f, false);
            Wreck("technical", breach - .42f, 5.1f, breach + 1.7f, true);
            // and on the road out of the gate
            Wreck("armored_car", menuGateBearing + .28f, 4.4f, menuGateBearing + .4f, false);
            Wreck("tank", menuGateBearing - .35f, 5.3f, menuGateBearing + 3.0f, true);
            for (int i = 0; i < 14; i++) Ground(breach + (i % 7 - 3) * .17f, 3.6f + (i / 7) * 1.1f + (i % 3) * .25f, i % 4 == 0 ? 3 : 2, i % 3 == 0);
            for (int i = 0; i < 6; i++) Ground(menuGateBearing + (i - 2.5f) * .2f, 4.2f + (i % 2) * .9f, 2, i % 2 == 0);
            session.Battlefield = new BattlefieldState { Wrecks = wrecks.ToArray(), Scorch = scorch.ToArray(), Intensity = stage.ToArray() };
            session.BattlefieldRevision++;
            // shell craters scattered in the approaches (effects marks; the next match clears them)
            var rng = new System.Random(17);
            for (int i = 0; i < 18; i++)
            {
                var p = At((i < 10 ? breach : menuGateBearing) + (float)(rng.NextDouble() - .5) * 1.1f, 3.5f + (float)rng.NextDouble() * 3.2f);
                if (!dry(p.x, p.y)) continue;
                fx.Crater(new float3(p.x, session.World.GroundHeight(p.x, p.y), p.y), .07f + (float)rng.NextDouble() * .07f);
            }
            // two columns of smoke: a fire outside the breach and one beyond the trees, rising against the dusk sky
            menuSmoke.Clear();
            for (int k = 0; k < 2; k++)
            {
                var p = k == 0 ? At(breach + .3f, 6.4f) : At(menuGateBearing + 1.9f, 8.5f);
                if (dry(p.x, p.y)) menuSmoke.Add(new float3(p.x, session.World.GroundHeight(p.x, p.y) + .05f, p.y));
            }
        }

        /// <summary>
        /// The title camera: a slow orbit (about a turn in ten minutes) that eases in and out and tilts a little, with the
        /// focus pushed to the camera's left so the compound stands right of the menu column whatever the bearing.
        /// </summary>
        void AnimateMenuCamera(float dt)
        {
            float t = time - menuStarted;
            rts.Yaw += dt * .6f;
            rts.Distance = rts.TargetDistance = 11.4f + Mathf.Sin(t * .045f) * 1.2f;
            rts.PitchOverride = 30.5f + Mathf.Sin(t * .031f + 1.3f) * 2.5f;
            var turn = Quaternion.Euler(0, rts.Yaw, 0);
            var right = MapSpace.ToMap(turn * Vector3.right); right.y = 0; right.Normalize();
            var forward = MapSpace.ToMap(turn * Vector3.forward); forward.y = 0; forward.Normalize();
            rts.Focus = new Vector3(menuHeadquarters.x, rts.Focus.y, menuHeadquarters.y) - right * (rts.Distance * .19f) + forward * .55f;
            rts.Apply();
        }

        bool menuRingsHidden;

        /// <summary>Out of the menu: the Settings' unit rings again (the backdrop's patrols carry none).</summary>
        void MenuRingsBack()
        {
            if (!menuRingsHidden) return;
            menuRingsHidden = false;
            SE.Runtime.UI.Hud.ApplyUnitRings();
            SE.Runtime.Military.UnitRenderer.CaptureHideRings = false;
        }

        void AnimateMenuWorld(float dt)
        {
            // the backdrop is a picture, not your army: no team rings under its patrols
            SE.Runtime.Military.UnitRenderer.FriendlyRings = false;
            SE.Runtime.Military.UnitRenderer.CaptureHideRings = true;   // nor the mid-zoom team pools
            menuRingsHidden = true;
            AnimateMenuCamera(dt);
            // the light moves: the sun creeps along the horizon (the shadows turn slowly) and cloud thickens and thins
            float mood = time - menuStarted;
            atmosphere.SunAzimuth = -46f + 9f * Mathf.Sin(mood * .021f);
            atmosphere.Cloud = .30f + .12f * Mathf.Sin(mood * .05f + 1.3f);
            // the smoke columns, and now and then a shell landing far out on the plain (a flash and a plume on the horizon)
            if (menuSmoke.Count > 0 && UnityEngine.Random.value < Mathf.Min(1f, dt * 7f))
                foreach (var p in menuSmoke) fx.Smoke(p, atmosphere.WindMap, false, 1.1f);
            if (time >= menuShellAt)
            {
                menuShellAt = time + 7f + UnityEngine.Random.value * 9f;
                float b = menuGateBearing + 2.2f + UnityEngine.Random.value * 2.4f, r = 9f + UnityEngine.Random.value * 4f;
                float x = menuHeadquarters.x + math.sin(b) * r, z = menuHeadquarters.y + math.cos(b) * r;
                int tile = session.World.Grid.TileAt(x, z);
                if (tile >= 0 && !session.World.IsSea(tile) && !GameSettings.ReducedMotion) fx.Explosion(new float3(x, session.World.GroundHeight(x, z), z), 1.1f);
            }
            if (time < menuSnapshotAt) return; menuSnapshotAt = time + .18f;
            // the patrol: two tanks and two rifle squads circling inside the wall (a loop with no reset, so nothing pops), and
            // two squads holding the breach
            var actors = new UnitWire[8]; var g = session.World.Grid;
            float clock = time - menuStarted;
            const float Speed = .11f;   // map units a second
            float baseAngle = clock * Speed / MenuPatrolRadius;
            for (int i = 0; i < 4; i++)
            {
                float a = baseAngle - i * .23f;
                float x = menuHeadquarters.x + math.sin(a) * MenuPatrolRadius, z = menuHeadquarters.y + math.cos(a) * MenuPatrolRadius;
                float heading = a + math.PI * .5f;   // the tangent in the direction of travel (increasing bearing)
                actors[i] = new UnitWire { Id = 50 + i, Type = i < 2 ? "tank" : "rifle_squad", Owner = 0, Tile = g.TileAt(x, z), Next = -1, Hp = 100, Supply = 100, AirState = -1,
                    Motion = new WorldMotion { Present = true, X = x, Z = z, Yaw = heading, Vx = math.sin(heading) * Speed, Vz = math.cos(heading) * Speed, Men = -1 } };
            }
            float breach = MenuBreachBearing;
            for (int i = 0; i < 2; i++)
            {
                float a = breach + (i - .5f) * .28f, r = MenuWallRadius - .45f;
                float x = menuHeadquarters.x + math.sin(a) * r, z = menuHeadquarters.y + math.cos(a) * r;
                actors[4 + i] = new UnitWire { Id = 60 + i, Type = "rifle_squad", Owner = 0, Tile = g.TileAt(x, z), Next = -1, Hp = 100, Supply = 100, AirState = -1,
                    Motion = new WorldMotion { Present = true, X = x, Z = z, Yaw = a, Men = -1 } };
            }
            // two helicopters on a wide, slow orbit over the compound and the plain, one behind the other
            for (int i = 0; i < 2; i++)
            {
                const float HeliRadius = 6.2f, HeliSpeed = .42f;
                float a = -clock * HeliSpeed / HeliRadius + i * .55f;
                float x = menuHeadquarters.x + math.sin(a) * HeliRadius, z = menuHeadquarters.y + math.cos(a) * HeliRadius * .8f;
                float heading = a - math.PI * .5f;   // decreasing bearing
                actors[6 + i] = new UnitWire { Id = 70 + i, Type = "helicopter", Owner = 0, Tile = g.TileAt(x, z), Next = -1, Hp = 100, Supply = 100, AirState = 2, Fuel = -1,
                    Motion = new WorldMotion { Present = true, X = x, Z = z, Yaw = heading, Vx = math.sin(heading) * HeliSpeed, Vz = math.cos(heading) * HeliSpeed, Altitude = 1.5f, Men = -1 } };
            }
            session.Units.Apply(new SnapshotMessage { Time = clock + 1, Units = actors });
        }
    }
}
