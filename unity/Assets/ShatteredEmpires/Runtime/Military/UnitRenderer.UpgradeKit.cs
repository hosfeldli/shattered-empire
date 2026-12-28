using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Per-unit upgrade kit (2026-11-20, docs/gameplay-overhaul/BASE_MENU_REWORK.md §3 and §5). The server sends an
    /// equipment bitfield on each unit record (extra[7], <c>WorldMotion.Equipment</c>); bits 24-25 carry the upgrade tier
    /// (1..3): tier 1 shows the kit, tiers 2 and 3 add to it. Everything here is built from the shared box batch
    /// (Model.Plate, a base-pivoted unit box) and the existing vehicle meshes, so there are no new assets, and nothing
    /// allocates per frame. Props are slightly oversized and in contrasting colours at operational zoom so they still
    /// read when the vehicle is a dozen pixels long.
    /// <list type="bullet">
    /// <item>2 reactive armour (tank): side tiles (UnitRenderer.cs close up) + turret cheeks (t2) + glacis row (t3).</item>
    /// <item>128 body armour: plate carriers (UnitRenderer.cs); on engineers also a combat helmet over the hard hat.</item>
    /// <item>512 smoke dischargers (armored car), 1024 ghillie netting (infantry) / camo net (field gun).</item>
    /// <item>2048 spotter mast (scout buggy), rotating search radar (mobile air defense), sensor ball (recon drone).</item>
    /// <item>4096 exhaust stacks (infantry carrier), 8192 toolboxes and track links (IFV), maintenance pods
    /// (autonomous tank), crane and toolboxes (support truck).</item>
    /// <item>16384 ammunition crates (mortar), racks (SP artillery), a larger warhead (one-way drone).</item>
    /// <item>32768 flare dispensers (helicopter, bomber), 65536 extra pods (strike swarm) / launch tubes (missile
    /// battery), 262144 rocket pods under the Warthog's wings. (131072 was the engineers' utility car: retired 2026-12-19,
    /// never drawn; engineers always walk.)</item>
    /// <item>R49 (2026-12-18, docs/balance/UPGRADES.md): bits 2-3 the rifle squad's flame troopers (0..3, drawn as the
    /// flamer soldier, UnitRenderer.cs ManTorso), 524288 the Flamethrowers line, 1048576 optics (a sight box on tank and
    /// IFV turrets), 2097152 slat / spaced armour (bar cages, side plates), 4194304 guided missiles (an ATGM box on the
    /// IFV turret, SAM tubes on the air-defense vehicle, a recoilless rifle on the buggy, rails on the helicopter),
    /// 8388608 entrenching tools (a spade on the pack; also the engineers' Field Fortification line). Smoke (512) also on the tank, buggy and support truck.</item>
    /// </list>
    /// </summary>
    public sealed partial class UnitRenderer
    {
        public const int KitReactive = 2, KitArmour = 128, KitSmoke = 512, KitCamo = 1024, KitSensor = 2048, KitExhaust = 4096,
            KitTools = 8192, KitAmmo = 16384, KitFlares = 32768, KitPods = 65536, KitRocketPods = 262144;
        /// <summary>R49 (2026-12-18): new kit bits (server baseMenuDefs.js KIT) and the flame-trooper count's shift (bits 2-3).</summary>
        public const int KitFlame = 524288, KitOptics = 1048576, KitSlat = 2097152, KitAtgm = 4194304, KitDig = 8388608, KitFlameShift = 2;

        /// <summary>The equipment of the unit being drawn (set by KitBegin, read by the aircraft hook).</summary>
        int kitEquipment;

        static readonly float4 KitDark = new float4(.13f, .14f, .13f, 0), KitSteel = new float4(.50f, .52f, .52f, 0),
            KitLight = new float4(.66f, .68f, .66f, 0), KitOlive = new float4(.30f, .33f, .21f, 0), KitTan = new float4(.62f, .53f, .35f, 0),
            KitBrass = new float4(.80f, .62f, .28f, 0), KitYellow = new float4(.86f, .68f, .14f, 0), KitRedBox = new float4(.62f, .20f, .13f, 0),
            KitLens = new float4(.20f, .62f, .70f, .45f), KitFlare = new float4(.95f, .50f, .16f, .35f), KitCyan = new float4(.25f, .80f, .85f, .6f);
        static readonly float4 KitMissile = new float4(.80f, .81f, .79f, 0);   // 2026-12-19: the jet's light-grey missiles (build_military 'stores')
        // 2026-12-13 (art): duller burlap-and-foliage tones (the saturated greens read as stuck-on leaves)
        static readonly float4[] Leaf = { new float4(.24f, .27f, .16f, 0), new float4(.30f, .31f, .19f, 0), new float4(.33f, .29f, .20f, 0), new float4(.20f, .23f, .14f, 0) };
        // ghillie strips on a rigged / procedural soldier (model units, ~1.02 tall), in the order they are added by tier
        static readonly float3[] GhillieSpots =
        {
            // 2026-12-13 (art): on the shoulders, the pack, the nape and low on the helmet's back, never over the helmet top
            // (it hid the team colour) and outside the remodelled soldier's carrier and pack
            new float3(-.13f, .755f, -.04f), new float3(.13f, .755f, -.04f), new float3(0, .70f, -.215f), new float3(0, .79f, -.1f),
            new float3(-.075f, .60f, -.22f), new float3(.075f, .62f, -.22f), new float3(-.085f, .86f, -.06f), new float3(.085f, .855f, -.065f),
            new float3(-.165f, .62f, -.02f), new float3(.165f, .63f, -.02f),
        };

        static int KitTier(int equipment) { int t = (equipment >> 24) & 3; return t == 0 ? 1 : t; }

        /// <summary>A box centred at <paramref name="local"/> (scaled), turned by <paramref name="turn"/> about its centre.</summary>
        void KitPart(float3 at, quaternion rot, float s, float3 local, quaternion turn, float3 size, float4 color)
        {
            var q = math.mul(rot, turn);
            var centre = at + math.rotate(rot, local * s);
            batches[(int)Model.Plate].Add(InstanceData.TRS(centre - math.rotate(q, new float3(0, size.y * .5f * s, 0)), q, size * s, color));
        }

        /// <summary>An upright box centred at <paramref name="local"/>.</summary>
        void KitPart(float3 at, quaternion rot, float s, float3 local, float3 size, float4 color)
            => batches[(int)Model.Plate].Add(InstanceData.TRS(at + math.rotate(rot, (local - new float3(0, size.y * .5f, 0)) * s), rot, size * s, color));

        // ---------------------------------------------------------------- hooks from UnitRenderer.Update

        /// <summary>
        /// Called once per drawn unit (below strategic zoom) before it is drawn. Records its equipment for the aircraft
        /// hook. Always false: nothing replaces the unit's own model. (2026-12-19, the user's decision: the engineers'
        /// Utility Car is gone; engineers are never drawn in or as a car, whatever an old save's bits say.)
        /// </summary>
        bool KitBegin(int slot, Kind kind, float3 p, float sc, float4 body, float4 team, int equipment)
        {
            kitEquipment = equipment;
            return false;
        }

        /// <summary>After the operational-zoom switch: the kit on vehicles drawn there, and the mortar team's ammunition.</summary>
        void OperationalKit(Kind kind, int slot, float3 p, float sc, int equipment, int level)
        {
            if (equipment == 0 || IsAir(kind)) return;
            if (kind == Kind.Mortar)
            {
                if ((equipment & KitAmmo) != 0 && slot < deployState.Length && deployState[slot] > .3f) MortarCrates(slot, p, equipment, level);
                return;
            }
            if (IsFoot(kind)) return;
            float k = kind switch
            {
                Kind.AutoTank => 1.18f, Kind.Buggy => .75f, Kind.Truck => .9f, Kind.FieldGun => .85f, Kind.AirDefense => AirDefenseScale, _ => 1f,   // aamodel: the AA gun as drawn (1.18)
            };
            VehicleKit(kind, slot, MapSpace.W(p), quaternion.RotateY(MapSpace.Yaw(yaw[slot])), sc * k, equipment, false);
        }

        /// <summary>Ammunition crates stacked beside the set-up tube (world units; more and higher by tier).</summary>
        void MortarCrates(int slot, float3 p, int equipment, int level)
        {
            int tier = KitTier(equipment);
            var at = MapSpace.W(p);
            var rot = quaternion.RotateY(MapSpace.Yaw(yaw[slot]));
            float b = level == 2 ? 1f : 1.5f;
            var lid = new float4(.52f, .47f, .30f, 0);
            for (int i = 0; i < 2 + tier; i++)
            {
                // two on the ground side by side, then stacked
                float3 local = i < 3 ? new float3(.07f + (i == 2 ? .036f : 0f), 0, -.035f + (i == 1 ? .03f : 0f) + (i == 2 ? .015f : 0f))
                    : new float3(.07f, .019f * b * (i - 2), -.02f);
                local.y += .0095f * b;
                float t = i * .37f;
                KitPart(at, rot, 1f, local, quaternion.RotateY(t), new float3(.034f, .018f, .022f) * b, KitOlive);
                KitPart(at, rot, 1f, local + new float3(0, .0095f * b, 0), quaternion.RotateY(t), new float3(.035f, .003f, .023f) * b, lid);
            }
        }

        // ---------------------------------------------------------------- vehicles

        /// <summary>
        /// The kit on a ground vehicle. <paramref name="at"/>/<paramref name="rot"/>: the hull's Unity frame; offsets are in
        /// the drawn model's units (tracked hulls already at their .64 width and 1.12 length), times <paramref name="s"/>.
        /// </summary>
        void VehicleKit(Kind kind, int slot, float3 at, quaternion rot, float s, int equipment, bool close)
        {
            if (equipment == 0) return;
            int tier = KitTier(equipment);
            float b = close ? 1f : 1.3f;   // oversize at operational zoom
            float time = Time.time;
            switch (kind)
            {
                case Kind.Tank:
                    if ((equipment & KitReactive) != 0)
                    {
                        var tile = new float4(.30f, .32f, .25f, 0);
                        if (!close)   // close up UnitRenderer.AddVehicle draws the side tiles
                            for (int side = -1; side <= 1; side += 2) for (int t = 0; t < 3; t++)
                                KitPart(at, rot, s, new float3(side * .31f, .27f, -.28f + t * .26f), new float3(.06f, .12f * b, .22f), tile);
                        if (tier >= 2)
                        {
                            var swivel = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                            for (int side = -1; side <= 1; side += 2)
                                KitPart(at, swivel, s, new float3(side * .15f, .45f, .25f), quaternion.RotateY(side * .4f), new float3(.13f, .1f, .05f) * b, tile);
                        }
                        if (tier >= 3)
                            for (int t = -1; t <= 1; t++)
                                KitPart(at, rot, s, new float3(t * .13f, .33f, .6f), quaternion.RotateX(.9f), new float3(.12f, .03f, .11f) * b, tile);
                    }
                    if ((equipment & (KitSmoke | KitOptics)) != 0)
                    {
                        var swivel = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                        if ((equipment & KitSmoke) != 0)
                            for (int side = -1; side <= 1; side += 2) Dischargers(at, swivel, s, new float3(side * .2f, .47f, .12f), side, 0f, 3, b);
                        if ((equipment & KitOptics) != 0) TurretSight(at, swivel, s, new float3(.1f, .55f, -.02f), b);
                    }
                    break;
                case Kind.ArmoredCar:
                    if ((equipment & KitSmoke) != 0)
                    {
                        int tubes = tier >= 2 ? 4 : 3;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Dischargers(at, rot, s, new float3(side * .27f, .37f, .28f), side, 0f, tubes, b);
                            if (tier >= 3) Dischargers(at, rot, s, new float3(side * .26f, .37f, -.40f), side, math.PI, 3, b);
                        }
                    }
                    break;
                case Kind.FieldGun:
                    if ((equipment & KitCamo) != 0) CamoNet(at, rot, s, slot, tier, b);
                    break;
                case Kind.Buggy:
                    if ((equipment & KitSensor) != 0)
                    {
                        // telescopic spotter mast at the rear, taller by tier, its sensor head slowly panning
                        float seg = .13f + .05f * tier;
                        var mast = new float3(0, .40f, -.30f);
                        KitPart(at, rot, s, mast + new float3(0, seg * .5f, 0), new float3(.055f * b, seg, .055f * b), KitDark);
                        KitPart(at, rot, s, mast + new float3(0, seg * 1.5f, 0), new float3(.04f * b, seg, .04f * b), KitSteel);
                        KitPart(at, rot, s, mast + new float3(0, seg * 2.4f, 0), new float3(.028f * b, seg * .8f, .028f * b), KitSteel);
                        var head = mast + new float3(0, seg * 2.8f + .035f * b, 0);
                        var pan = quaternion.RotateY(Mathf.Sin(time * .5f + slot) * 1.2f);
                        KitPart(at, rot, s, head, pan, new float3(.14f, .08f, .10f) * b, KitLight);
                        KitPart(at, rot, s, head + math.rotate(pan, new float3(0, 0, .05f * b)), pan, new float3(.08f, .05f, .02f) * b, KitLens);
                    }
                    if ((equipment & KitAtgm) != 0)
                    {
                        // recoilless rifle on a pintle over the roll bar: a long olive tube with a dark breech
                        var aim = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                        KitPart(at, rot, s, new float3(0, .44f, .02f), new float3(.04f * b, .1f, .04f * b), KitDark);
                        KitPart(at, aim, s, new float3(0, .52f, .08f), quaternion.RotateX(1.5708f), new float3(.05f * b, .56f, .05f * b), KitOlive);
                        KitPart(at, aim, s, new float3(0, .52f, -.18f), quaternion.RotateX(1.5708f), new float3(.07f * b, .08f, .07f * b), KitDark);
                    }
                    if ((equipment & KitSmoke) != 0)
                        for (int side = -1; side <= 1; side += 2) Dischargers(at, rot, s, new float3(side * .22f, .34f, .3f), side, 0f, 2, b);
                    break;
                case Kind.Technical:
                {
                    // 2026-12-19: the technical (cab roof at .31, bed floor .15 with rails at .23 from z -.45 to -.08, doors at
                    // x +-.16). Grenade Launcher (bit 32, server KIT.grenades): an AGL on a roof pedestal, turning with the bed gun;
                    // a second barrel at level III. Improvised Armour (KitArmour): sandbags on the bed rails, then door plates and
                    // a gun shield, then a bar cage over the cab.
                    const int KitGrenadeLauncher = 32;
                    var aim = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                    if ((equipment & KitGrenadeLauncher) != 0)
                    {
                        KitPart(at, rot, s, new float3(0, .345f, .02f), new float3(.035f * b, .035f, .035f * b), KitDark);                // pedestal
                        var head = at + math.rotate(rot, new float3(0, .36f, .02f) * s);
                        KitPart(head, aim, s, new float3(0, .03f * b, -.01f), new float3(.07f, .05f, .09f) * b, KitOlive);              // receiver
                        KitPart(head, aim, s, new float3(.045f * b, .03f * b, -.01f), new float3(.03f, .04f, .06f) * b, KitDark);       // drum magazine
                        for (int n = 0; n < (tier >= 3 ? 2 : 1); n++)
                            KitPart(head, aim, s, new float3((n - (tier >= 3 ? .5f : 0f)) * .03f * b, .03f * b, .08f * b), quaternion.RotateX(1.5708f), new float3(.022f * b, .11f, .022f * b), KitDark);
                    }
                    if ((equipment & KitArmour) != 0)
                    {
                        var sand = new float4(.58f, .52f, .38f, 0);
                        for (int side = -1; side <= 1; side += 2)
                            for (int n = 0; n < 3; n++)
                                KitPart(at, rot, s, new float3(side * .15f, .25f, -.39f + n * .11f), quaternion.RotateY(n * .2f - .2f), new float3(.05f, .04f, .1f) * b, sand);
                        KitPart(at, rot, s, new float3(0, .25f, -.43f), new float3(.22f, .04f, .05f) * b, sand);                          // across the tailgate
                        if (tier >= 2)
                        {
                            for (int side = -1; side <= 1; side += 2)
                                KitPart(at, rot, s, new float3(side * .166f, .265f, .025f), new float3(.012f, .13f, .17f) * b, KitSteel);   // door plates
                            var mount = at + math.rotate(rot, new float3(0, .15f, -.27f) * s);
                            KitPart(mount, aim, s, new float3(0, .25f, .09f), new float3(.15f, .08f, .012f) * b, KitSteel);                  // gun shield
                        }
                        if (tier >= 3)
                        {
                            for (int side = -1; side <= 1; side += 2)
                                KitPart(at, rot, s, new float3(side * .13f, .365f, .03f), new float3(.012f, .012f, .2f), KitDark);         // cage rails
                            for (int n = 0; n < 4; n++)
                                KitPart(at, rot, s, new float3(0, .37f, -.06f + n * .06f), new float3(.27f, .012f, .012f), KitDark);       // cage bars
                            for (int side = -1; side <= 1; side += 2)
                                for (int e = 0; e < 2; e++)
                                    KitPart(at, rot, s, new float3(side * .13f, .34f, e == 0 ? -.06f : .12f), new float3(.012f, .06f, .012f), KitDark);   // posts
                        }
                    }
                    break;
                }
                case Kind.AirDefense:
                    if ((equipment & KitSensor) != 0)
                    {
                        // aamodel (2026-12-20): the Search Radar line raises a surveillance radar on a telescoping mast at the
                        // hull's rear left corner, above the turret's own radar (which sweeps within ~.37 of the ring); it
                        // spins slower than the turret's; wider by tier, and tier 3 adds an IFF bar on top
                        var post = new float3(-.17f, .345f, -.47f);
                        float mast = .40f;
                        KitPart(at, rot, s, post + new float3(0, .02f, 0), new float3(.07f * b, .04f, .07f * b), KitDark);       // mast foot
                        KitPart(at, rot, s, post + new float3(0, mast * .3f, 0), new float3(.034f * b, mast * .6f, .034f * b), KitSteel);
                        KitPart(at, rot, s, post + new float3(0, mast * .75f, 0), new float3(.024f * b, mast * .5f, .024f * b), KitSteel);
                        var spin = math.mul(quaternion.RotateY(time * 1.6f + slot), quaternion.RotateX(-.25f));
                        float w = .24f + .05f * tier;
                        var head = post + new float3(0, mast + .07f, 0);
                        KitPart(at, rot, s, head, spin, new float3(w, .11f, .02f) * b, KitOlive);
                        KitPart(at, rot, s, head + math.rotate(spin, new float3(0, 0, .05f * b)), spin, new float3(.025f, .025f, .08f) * b, KitDark);
                        if (tier >= 3) KitPart(at, rot, s, head + new float3(0, .09f * b, 0), spin, new float3(.18f, .03f, .016f) * b, KitDark);
                    }
                    if ((equipment & KitAtgm) != 0)
                    {
                        // aamodel: short-range SAM canisters on rails outboard of the turret's rear flanks (behind the gun
                        // housings), pitched up and traversing with the turret: one a side, two a side from tier 2
                        var swivel = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                        var ringAt = at + math.rotate(rot, AdRing * s);
                        for (int side = -1; side <= 1; side += 2)
                        {
                            KitPart(ringAt, swivel, s, new float3(side * .19f, .065f, -.16f), new float3(.05f, .03f, .09f) * b, KitDark);   // rail bracket
                            for (int n = 0; n < (tier >= 2 ? 2 : 1); n++)
                            {
                                var c = new float3(side * (.215f + n * .055f), .14f + n * .02f, -.15f);
                                KitPart(ringAt, swivel, s, c, quaternion.RotateX(1.05f), new float3(.048f * b, .30f, .048f * b), KitOlive);
                                KitPart(ringAt, swivel, s, c + math.rotate(quaternion.RotateX(1.05f), new float3(0, .152f, 0)), quaternion.RotateX(1.05f), new float3(.04f * b, .008f, .04f * b), KitLight);   // nose cap
                            }
                        }
                    }
                    break;
                case Kind.Apc:
                    if ((equipment & KitExhaust) != 0)
                    {
                        float h = .24f + .05f * tier;
                        for (int side = -1; side <= 1; side += 2)
                            for (int n = 0; n < (tier >= 2 ? 2 : 1); n++)
                            {
                                var stack = new float3(side * .26f, .32f + h * .5f, -.40f + n * .1f);
                                KitPart(at, rot, s, stack, new float3(.05f * b, h, .05f * b), KitDark);
                                KitPart(at, rot, s, stack + new float3(0, h * .5f + .01f, 0), new float3(.075f * b, .02f, .075f * b), KitSteel);
                            }
                    }
                    if ((equipment & KitSlat) != 0) SlatCage(at, rot, s, .33f, .30f, tier, b);
                    break;
                case Kind.Ifv:
                    if ((equipment & KitTools) != 0)
                    {
                        // toolbox on the rear deck and spare track links on the glacis; more stowage by tier
                        KitPart(at, rot, s, new float3(-.12f, .50f, -.48f), new float3(.18f, .07f, .10f) * b, KitTan);
                        for (int t = -1; t <= 1; t++)
                            KitPart(at, rot, s, new float3(t * .085f, .38f, .55f), quaternion.RotateX(.9f), new float3(.075f, .02f, .06f) * b, KitDark);
                        if (tier >= 2) KitPart(at, rot, s, new float3(.25f, .33f, -.1f), new float3(.07f, .08f, .26f) * b, KitTan);
                        if (tier >= 3)
                            for (int side = -1; side <= 1; side += 2)
                                KitPart(at, rot, s, new float3(side * .2f, .32f, -.62f), new float3(.06f, .11f, .04f) * b, KitOlive);
                    }
                    if ((equipment & (KitAtgm | KitOptics)) != 0)
                    {
                        var swivel = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                        if ((equipment & KitAtgm) != 0)
                        {
                            // twin anti-tank missile box on the turret's left side
                            KitPart(at, swivel, s, new float3(-.24f, .50f, .02f), new float3(.09f * b, .09f * b, .34f), KitOlive);
                            KitPart(at, swivel, s, new float3(-.24f, .50f, .19f), new float3(.08f * b, .08f * b, .012f), KitDark);
                        }
                        if ((equipment & KitOptics) != 0) TurretSight(at, swivel, s, new float3(.12f, .56f, -.04f), b);
                    }
                    if ((equipment & KitSlat) != 0)
                        for (int side = -1; side <= 1; side += 2)
                            for (int n = 0; n < tier + 1; n++)   // spaced armour: bolted plates standing off the hull side
                                KitPart(at, rot, s, new float3(side * .34f, .30f, -.36f + n * .24f), new float3(.025f, .13f * b, .21f), KitOlive);
                    break;
                case Kind.AutoTank:
                    if ((equipment & KitTools) != 0)
                    {
                        // maintenance pods along the hull sides with a service light; tier 3 a manipulator arm
                        for (int side = -1; side <= 1; side += 2)
                            for (int n = 0; n < (tier >= 2 ? 2 : 1); n++)
                            {
                                var pod = new float3(side * .31f, .27f, -.25f + n * .3f);
                                KitPart(at, rot, s, pod, new float3(.08f * b, .08f * b, .22f), KitLight);
                                KitPart(at, rot, s, pod + new float3(0, .04f * b + .005f, 0), new float3(.025f, .01f, .18f), KitCyan);
                            }
                        if (tier >= 3)
                        {
                            var swing = quaternion.RotateY(Mathf.Sin(time * .4f + slot) * .8f);
                            KitPart(at, rot, s, new float3(0, .44f, -.45f), new float3(.04f, .12f, .04f) * b, KitSteel);
                            KitPart(at, rot, s, new float3(0, .52f, -.45f) + math.rotate(swing, new float3(0, 0, .08f)), math.mul(swing, quaternion.RotateX(1.2f)), new float3(.03f, .18f, .03f) * b, KitSteel);
                        }
                    }
                    break;
                case Kind.Truck:
                    if ((equipment & KitTools) != 0) Workshop(at, rot, s, slot, tier, b, time);
                    if ((equipment & KitSmoke) != 0)
                        for (int side = -1; side <= 1; side += 2) Dischargers(at, rot, s, new float3(side * .25f, .52f, .38f), side, 0f, 2, b);
                    break;
                case Kind.SpGun:
                    if ((equipment & KitAmmo) != 0)
                    {
                        // shell racks along the rear hull sides: brass rounds standing in a dark frame
                        int rounds = 2 + tier;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            KitPart(at, rot, s, new float3(side * .32f, .25f, -.5f + rounds * .035f), new float3(.05f, .02f, rounds * .07f + .02f), KitDark);
                            for (int r = 0; r < rounds; r++)
                                KitPart(at, rot, s, new float3(side * .32f, .30f, -.47f + r * .07f), new float3(.04f * b, .11f, .04f * b), KitBrass);
                            KitPart(at, rot, s, new float3(side * .32f, .35f, -.5f + rounds * .035f), new float3(.05f, .015f, rounds * .07f + .02f), KitDark);
                        }
                    }
                    break;
                case Kind.Launcher:
                    if ((equipment & KitPods) != 0) ExtraTubes(at, rot, s, slot, tier, b, close);
                    break;
            }
        }

        /// <summary>A cluster of smoke-grenade tubes on a block, splayed outward and up.</summary>
        void Dischargers(float3 at, quaternion rot, float s, float3 local, int side, float yawBase, int tubes, float b)
        {
            KitPart(at, rot, s, local, quaternion.RotateY(yawBase), new float3(.11f, .04f, .08f) * b, KitDark);
            for (int i = 0; i < tubes; i++)
            {
                var turn = math.mul(quaternion.RotateY(yawBase + side * (.25f + i * .3f)), quaternion.RotateX(.75f));
                var tip = local + new float3((i - (tubes - 1) * .5f) * .028f * b, .045f * b, 0);
                KitPart(at, rot, s, tip, turn, new float3(.032f, .10f, .032f) * b, KitDark);
                KitPart(at, rot, s, tip + math.rotate(turn, new float3(0, .05f * b, 0)), turn, new float3(.026f, .008f, .026f) * b, KitOlive);
            }
        }

        /// <summary>R49: a commander's sight on a turret: a dark box with a lens facing forward.</summary>
        void TurretSight(float3 at, quaternion turretRot, float s, float3 local, float b)
        {
            KitPart(at, turretRot, s, local, new float3(.07f, .07f, .09f) * b, KitDark);
            KitPart(at, turretRot, s, local + new float3(0, .01f * b, .046f * b), new float3(.05f, .04f, .012f) * b, KitLens);
        }

        /// <summary>R49: a slat-armour cage: vertical bars standing off both hull sides (and the rear from tier 2), on a rail.</summary>
        void SlatCage(float3 at, quaternion rot, float s, float halfWidth, float y, int tier, float b)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                KitPart(at, rot, s, new float3(side * halfWidth, y + .09f * b, 0), new float3(.015f, .015f, .9f), KitDark);   // the top rail
                for (int n = 0; n < 7; n++)
                    KitPart(at, rot, s, new float3(side * halfWidth, y, -.42f + n * .14f), new float3(.012f, .18f * b, .012f), KitDark);
            }
            if (tier >= 2)
                for (int n = 0; n < 4; n++)
                    KitPart(at, rot, s, new float3(-.24f + n * .16f, y, -.58f), new float3(.012f, .18f * b, .012f), KitDark);
        }

        /// <summary>A camouflage net pitched over the field gun like a low tent, with leafy tufts (more by tier).</summary>
        void CamoNet(float3 at, quaternion rot, float s, int slot, int tier, float b)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                KitPart(at, rot, s, new float3(side * .19f, .36f, .02f), quaternion.RotateZ(side * -.42f), new float3(.42f, .025f, .95f), Leaf[side < 0 ? 0 : 1]);
                KitPart(at, rot, s, new float3(side * .38f, .12f, .02f), quaternion.RotateZ(side * -.25f), new float3(.03f, .22f, .85f), Leaf[3]);   // the drape to the ground
            }
            int tufts = 3 + 3 * tier;
            for (int i = 0; i < tufts; i++)
            {
                int seed = slot * 37 + i * 11;
                float x = (Trait(seed, 1) - .5f) * .6f, z = (Trait(seed, 2) - .5f) * .85f;
                float y = .30f + .12f * (1f - math.abs(x) / .3f);
                KitPart(at, rot, s, new float3(x, y, z), quaternion.EulerZXY(Trait(seed, 3) * .4f - .2f, Trait(seed, 4) * 3f, x * -1.2f),
                    new float3(.14f, .05f, .12f) * b, Leaf[i & 3]);
            }
        }

        /// <summary>The support truck's mobile workshop: a slewing yellow crane on the bed and toolboxes along the sides.</summary>
        void Workshop(float3 at, quaternion rot, float s, int slot, int tier, float b, float time)
        {
            var bed = new float3(0, .49f, -.30f);
            KitPart(at, rot, s, bed + new float3(0, .03f, 0), new float3(.14f, .06f, .14f) * b, KitYellow);
            var slew = quaternion.RotateY(Mathf.Sin(time * .3f + slot * 1.7f) * .7f);
            var crane = math.mul(rot, slew);
            var top = at + math.rotate(rot, (bed + new float3(0, .18f, 0)) * s);
            KitPart(top, crane, s, new float3(0, -.06f, 0), new float3(.07f * b, .12f, .07f * b), KitYellow);   // column
            const float boom = .44f, lift = -.8f;
            var boomTurn = quaternion.RotateX(lift);
            var mid = math.rotate(boomTurn, new float3(0, boom * .5f, 0));
            KitPart(top, crane, s, mid, boomTurn, new float3(.05f * b, boom, .05f * b), KitYellow);
            var tip = math.rotate(boomTurn, new float3(0, boom, 0));
            KitPart(top, crane, s, tip - new float3(0, .1f, 0), new float3(.012f, .2f, .012f), KitDark);           // hook line
            KitPart(top, crane, s, tip - new float3(0, .21f, 0), new float3(.05f, .03f, .04f) * b, KitDark);       // hook block
            for (int side = -1; side <= 1; side += 2)
                for (int n = 0; n < tier; n++)
                    KitPart(at, rot, s, new float3(side * .37f, .22f, .10f - n * .17f), new float3(.05f, .10f * b, .14f), n == 1 ? KitTan : KitRedBox);
        }

        /// <summary>The missile battery's extra salvo: a row of launch tubes riding on top of its pod (raised with it).</summary>
        void ExtraTubes(float3 at, quaternion rot, float s, int slot, int tier, float b, bool close)
        {
            PodFrame(slot, !close, out var podHinge, out var pod);   // airhimars: traversed and elevated with the pod
            var podRot = math.mul(rot, pod);
            var hinge = at + math.rotate(rot, podHinge * s);
            float top = close ? .19f : .24f;
            int n = tier >= 3 ? 4 : 2;
            for (int i = 0; i < n; i++)
            {
                float x = (i - (n - 1) * .5f) * (n == 4 ? .105f : .14f);
                KitPart(hinge, podRot, s, new float3(x, top + .045f * b, .27f), new float3(.095f, .085f * b, .5f), KitOlive);
                KitPart(hinge, podRot, s, new float3(x, top + .045f * b, .525f), new float3(.07f, .06f * b, .012f), KitDark);   // tube mouth
            }
        }

        // ---------------------------------------------------------------- aircraft

        /// <summary>Kit on an aircraft in its drawn frame (map position <paramref name="pos"/>, Unity rotation, model scale).</summary>
        void AirKit(Kind kind, int slot, float3 pos, quaternion rot, float s, bool close, float phaseA)
        {
            int equipment = kitEquipment;
            if (close || kitBay) BasicAirKit(kind, MapSpace.W(pos), rot, s, close, (equipment & KitFlares) != 0);   // aircombat
            if (equipment == 0) return;
            int tier = KitTier(equipment);
            float b = close ? 1f : 1.3f;
            var at = MapSpace.W(pos);
            switch (kind)
            {
                case Kind.Heli:
                    if ((equipment & KitFlares) != 0)
                    {
                        float k = .28f * s;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Dispenser(at, rot, k, HeliDispenser * new float3(side, 1, 1), b);
                            if (tier >= 2) Dispenser(at, rot, k, new float3(side * .31f, .17f, -.06f), b);
                            if (tier >= 3) Dispenser(at, rot, k, new float3(side * .05f, .225f, -.60f), b);
                        }
                    }
                    if ((equipment & KitAtgm) != 0)
                    {
                        // R49: anti-tank missile rails on the stub wings, more rounds by tier
                        float k = .28f * s;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            KitPart(at, rot, k, new float3(side * .345f, .15f, .02f), new float3(.04f, .03f, .3f), KitDark);   // aircombat: under the rebuilt wingtips
                            for (int n = 0; n < tier + 1; n++)
                                KitPart(at, rot, k, new float3(side * (.33f + n * .035f), .12f, .04f), new float3(.03f * b, .03f * b, .26f), KitOlive);
                        }
                    }
                    break;
                case Kind.Bomber:
                    if ((equipment & KitFlares) != 0)
                    {
                        float k = .64f * s;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Dispenser(at, rot, k, new float3(side * .09f, -.03f, -.42f), b);
                            if (tier >= 2) Dispenser(at, rot, k, new float3(side * .24f, -.03f, -.08f), b);
                            if (tier >= 3) Dispenser(at, rot, k, new float3(side * .09f, -.03f, -.30f), b);
                        }
                    }
                    break;
                case Kind.Fighter:
                    if ((equipment & KitRocketPods) != 0)
                    {
                        float k = .48f * s;
                        for (int side = -1; side <= 1; side += 2)
                            for (int n = 0; n < tier; n++)
                            {
                                // air lane 2026-12-23: the redesigned Warthog carries a bomb, a missile and a rocket pod a side at
                                // x .225 / .33 / .44 (build_military.warthog); the kit's pods hang between and outboard of them
                                var pod = new float3(side * (n == 0 ? .275f : n == 1 ? .385f : .50f), -.095f, .02f);
                                KitPart(at, rot, k, pod + new float3(0, .045f, 0), new float3(.012f, .04f, .07f), KitDark);    // pylon
                                KitPart(at, rot, k, pod, new float3(.05f * b, .05f * b, .20f), new float4(.22f, .24f, .22f, 0));
                                KitPart(at, rot, k, pod + new float3(0, 0, .105f), new float3(.036f * b, .036f * b, .02f), KitDark);   // the tubes' front cap
                            }
                    }
                    break;
                case Kind.Jet:
                {
                    // 2026-12-19 the fighter jet (remodelled: nose +z at .70, span +-.45; tools/blender/build_military.py
                    // JET_KIT_STATIONS): the model carries six missiles; Missile Racks hang one more a side per tier on its
                    // empty stations (belly, mid wing, outer wing: 8 / 10 / 12 a sortie); Flares add dispensers by the tail
                    float k = .48f * s;
                    if ((equipment & KitRocketPods) != 0)
                        for (int side = -1; side <= 1; side += 2)
                            for (int n = 0; n < tier; n++)
                            {
                                // (x, up, forward) of the round, and the pylon's reach up to the wing or belly
                                var rail = n == 0 ? new float3(side * .046f, -.074f, -.10f) : n == 1 ? new float3(side * .25f, -.034f, -.15f) : new float3(side * .37f, -.028f, -.19f);
                                float reach = n == 0 ? .026f : n == 1 ? .044f : .036f;
                                KitPart(at, rot, k, rail + new float3(0, .008f + reach * .5f, .01f), new float3(.008f, reach, .12f), KitDark);   // pylon
                                KitPart(at, rot, k, rail, new float3(.02f * b, .02f * b, .23f), KitMissile);
                                KitPart(at, rot, k, rail + new float3(0, 0, .125f), new float3(.014f * b, .014f * b, .025f), KitDark);   // seeker
                                KitPart(at, rot, k, rail + new float3(0, 0, -.10f), new float3(.05f * b, .004f, .03f), KitMissile);   // tail fins
                                KitPart(at, rot, k, rail + new float3(0, 0, -.10f), new float3(.004f, .05f * b, .03f), KitMissile);
                            }
                    if ((equipment & KitFlares) != 0)
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Dispenser(at, rot, k, new float3(side * .07f, -.06f, -.46f), b);
                            if (tier >= 2) Dispenser(at, rot, k, new float3(side * .105f, -.045f, -.36f), b);
                            if (tier >= 3) Dispenser(at, rot, k, new float3(side * .05f, .058f, -.50f), b);
                        }
                    break;
                }
                case Kind.Drone:
                {
                    float k = .12f * s;
                    if (!strikeDrone[slot] && (equipment & KitSensor) != 0)
                    {
                        // thermal camera: a gimballed ball under the nose, slowly turning
                        float size = (.12f + .02f * tier) * b;
                        var gimbal = quaternion.RotateY(Mathf.Sin(Time.time * .7f + slot) * .9f);
                        KitPart(at, rot, k, new float3(0, -.12f, .2f), gimbal, new float3(size, size, size), KitDark);
                        KitPart(at, rot, k, new float3(0, -.12f, .2f) + math.rotate(gimbal, new float3(0, 0, size * .5f)), gimbal, new float3(size * .5f, size * .5f, .02f), KitLens);
                    }
                    if (strikeDrone[slot] && (equipment & KitAmmo) != 0)
                    {
                        // shaped charge: a larger warhead nose with a yellow band
                        float size = (.15f + .03f * tier) * b;
                        KitPart(at, rot, k, new float3(0, .02f, .30f), quaternion.RotateZ(math.PI * .25f), new float3(size, size, .24f), KitOlive);
                        KitPart(at, rot, k, new float3(0, .02f, .21f), quaternion.RotateZ(math.PI * .25f), new float3(size * 1.05f, size * 1.05f, .03f), KitYellow);
                        KitPart(at, rot, k, new float3(0, .02f, .43f), quaternion.RotateZ(math.PI * .25f), new float3(size * .5f, size * .5f, .04f), KitDark);
                    }
                    break;
                }
                case Kind.Swarm:
                    if ((equipment & KitPods) != 0)
                    {
                        // each drone of the swarm (same orbit as AddAircraft) carries extra munition pods under it
                        float k = .07f * s;
                        for (int d = 0; d < 6; d++)
                        {
                            float a = phaseA * 1.3f + d * 1.047f;
                            var dp = pos + new float3(Mathf.Cos(a) * 0.12f, Mathf.Sin(a * 2) * 0.03f, Mathf.Sin(a) * 0.12f);
                            var dat = MapSpace.W(dp);
                            var drot = quaternion.RotateY(MapSpace.Yaw(a + 1.57f));
                            for (int n = 0; n < (tier >= 2 ? 2 : 1); n++)
                            {
                                float x = tier >= 2 ? (n == 0 ? -.16f : .16f) : 0f;
                                KitPart(dat, drot, k, new float3(x, -.12f, 0), new float3(.2f, .14f, .42f) * (tier >= 3 ? 1.25f : 1f) * b, KitOlive);
                                KitPart(dat, drot, k, new float3(x, -.12f, .22f), new float3(.12f, .1f, .04f) * b, KitRedBox);
                            }
                        }
                    }
                    break;
            }
        }

        /// <summary>aircombat (2026-12-28): set per drawn aircraft before AddAircraft: a bomber on its run with the bay open.</summary>
        bool kitBay;
        /// <summary>The helicopter's basic dispenser (model units, right side; mirrored), on the tail boom's root.</summary>
        static readonly float3 HeliDispenser = new float3(.062f, .19f, -.46f);

        /// <summary>
        /// aircombat: what every aircraft carries: a basic flare and chaff dispenser by the tail (close zoom; the Flares kit
        /// draws its heavier ones instead), and a bomber's bomb-bay doors, hanging open while it is on its run (the server's
        /// open-bay bit, seen by everyone: the doors are visible), over the dark bay.
        /// </summary>
        void BasicAirKit(Kind kind, float3 at, quaternion rot, float s, bool close, bool flaresKit)
        {
            if (kind == Kind.Bomber && kitBay)
            {
                float k = .64f * s;
                // build_military.bomber: the bay doors at (0, -.034, -.05) model units, .16 wide and .22 long
                KitPart(at, rot, k, new float3(0, -.028f, -.05f), new float3(.15f, .004f, .21f), KitDark);
                for (int side = -1; side <= 1; side += 2)
                    KitPart(at, rot, k, new float3(side * .077f, -.034f, -.05f), quaternion.RotateZ(side * .3f), new float3(.006f, .07f, .21f), new float4(.28f, .29f, .3f, 0));
            }
            if (!close || flaresKit) return;
            switch (kind)
            {
                case Kind.Heli: { float k = .28f * s; for (int side = -1; side <= 1; side += 2) Dispenser(at, rot, k, HeliDispenser * new float3(side, 1, 1), .8f); break; }
                case Kind.Bomber: { float k = .64f * s; for (int side = -1; side <= 1; side += 2) Dispenser(at, rot, k, new float3(side * .09f, -.03f, -.42f), .8f); break; }
                case Kind.Jet: { float k = .48f * s; for (int side = -1; side <= 1; side += 2) Dispenser(at, rot, k, new float3(side * .07f, -.06f, -.46f), .8f); break; }
                case Kind.Fighter: { float k = .48f * s; for (int side = -1; side <= 1; side += 2) Dispenser(at, rot, k, new float3(side * .085f, -.02f, -.42f), .8f); break; }
            }
        }

        void Dispenser(float3 at, quaternion rot, float k, float3 local, float b)
        {
            KitPart(at, rot, k, local, new float3(.05f, .05f, .11f) * b, KitDark);
            KitPart(at, rot, k, local + new float3(0, 0, -.06f * b), new float3(.04f, .04f, .01f) * b, KitFlare);
        }

        // ---------------------------------------------------------------- infantry

        /// <summary>Upgrade kit on a rigged soldier (offsets in model units like the barracks kit in AddRigged).</summary>
        void RiggedKit(int role, float3 at, quaternion rot, float s, float build, float kitDrop, float kitForward, float kitLean, int equipment, int seed)
        {
            var torsoRot = kitLean != 0f ? math.mul(rot, quaternion.RotateX(kitLean)) : rot;
            if ((equipment & KitArmour) != 0 && role == (int)Detail.Engineer - (int)Detail.Rifle)
            {
                // Armoured Vests: a combat helmet shell over the hard hat (its team-coloured brim still shows)
                var helmet = at + math.rotate(rot, new float3(0, .955f - kitDrop, kitForward) * s);
                batches[(int)Model.Plate].Add(InstanceData.TRS(helmet, torsoRot, new float3(.19f, .065f, .21f) * s, KitOlive));
            }
            if ((equipment & KitCamo) != 0)
            {
                int n = 4 + 2 * KitTier(equipment);
                for (int i = 0; i < n && i < GhillieSpots.Length; i++)
                {
                    var o = GhillieSpots[i];
                    var p = at + math.rotate(rot, new float3(o.x * build, o.y - kitDrop, o.z * build + kitForward) * s);
                    var turn = math.mul(torsoRot, quaternion.EulerZXY(Trait(seed, 30 + i) * .8f - .4f, Trait(seed, 40 + i) * 3f, Trait(seed, 50 + i) * .6f - .3f));
                    batches[(int)Model.Plate].Add(InstanceData.TRS(p, turn, new float3(.07f, .02f, .085f) * s, Leaf[(seed + i) & 3]));
                }
            }
        }

        /// <summary>Upgrade kit on the procedural figure, in its chest frame.</summary>
        void ProceduralKit(Detail torso, float3 torsoOrigin, quaternion chest, float scale, int equipment, float life)
        {
            if ((equipment & KitArmour) != 0)
            {
                batches[(int)Model.Plate].Add(InstanceData.TRS(torsoOrigin + math.rotate(chest, new float3(0, .55f, .1f) * scale), chest, new float3(.21f, .2f, .045f) * scale, KitOlive));
                batches[(int)Model.Plate].Add(InstanceData.TRS(torsoOrigin + math.rotate(chest, new float3(0, .56f, -.105f) * scale), chest, new float3(.2f, .19f, .04f) * scale, KitOlive));
                if (torso == Detail.Engineer)
                    batches[(int)Model.Plate].Add(InstanceData.TRS(torsoOrigin + math.rotate(chest, new float3(0, .92f, 0) * scale), chest, new float3(.18f, .07f, .2f) * scale, KitOlive));
            }
            if ((equipment & KitCamo) != 0)
            {
                int n = 4 + 2 * KitTier(equipment), seed = (int)(life * 1000f);
                for (int i = 0; i < n && i < GhillieSpots.Length; i++)
                {
                    var p = torsoOrigin + math.rotate(chest, GhillieSpots[i] * scale);
                    var turn = math.mul(chest, quaternion.EulerZXY(Trait(seed, 30 + i) * .8f - .4f, Trait(seed, 40 + i) * 3f, 0));
                    batches[(int)Model.Plate].Add(InstanceData.TRS(p, turn, new float3(.11f, .045f, .13f) * scale, Leaf[i & 3]));
                }
            }
        }

        /// <summary>
        /// Operational-zoom kit on the simple soldier figure: only what changes the silhouette or colour enough to read
        /// at a few pixels: the ghillie hump, body armour and the slung rocket.
        /// </summary>
        void SimpleKit(float3 foot, float heading, float scale, int equipment, Detail torso)
        {
            bool flame = torso == Detail.Flamer || torso == Detail.FlameRifle;
            if ((equipment & (KitCamo | KitArmour | 64)) == 0 && !flame) return;
            var at = MapSpace.W(foot);
            var rot = quaternion.RotateY(MapSpace.Yaw(heading));
            if (flame)   // R47: a flame trooper's twin fuel tanks read as a dark hump with a red band
            {
                KitPart(at, rot, scale, new float3(0, .62f, -.17f), new float3(.3f, .34f, .16f), KitDark);
                KitPart(at, rot, scale, new float3(0, .7f, -.17f), new float3(.31f, .06f, .17f), KitRedBox);
            }
            if ((equipment & KitCamo) != 0)
            {
                KitPart(at, rot, scale, new float3(0, .66f, -.05f), new float3(.40f, .34f, .36f), Leaf[0]);
                KitPart(at, rot, scale, new float3(0, .95f, 0), quaternion.RotateY(.6f), new float3(.3f, .1f, .3f), Leaf[1]);
            }
            else if ((equipment & KitArmour) != 0)
                KitPart(at, rot, scale, new float3(0, .62f, .02f), new float3(.34f, .24f, .32f), KitOlive);
            if ((equipment & 64) != 0 && torso != Detail.Engineer)
                KitPart(at, rot, scale, new float3(.04f, .68f, -.16f), quaternion.RotateZ(.55f), new float3(.07f, .62f, .07f), new float4(.30f, .33f, .24f, 0));
        }
    }
}
