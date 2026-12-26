using System;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Readability (2026-11-16 feedback): every ground unit has a team-coloured outline circle that keeps a
    /// minimum on-screen size at any zoom; enemy units carry a floating role glyph (what the unit is); soldiers
    /// wear their team colour on the helmet and shoulders (a skinned overlay mesh on the same bones); squads show
    /// as many men as they have left (the server's man count follows squad health, so casualties remove men).
    /// Nothing here allocates per frame and every instance count is bounded by the units drawn.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Whether an owner is hostile to the viewer (enemy role glyphs). Unset: no glyphs.</summary>
        public Func<int, bool> IsHostile;
        /// <summary>
        /// Optional exact men count for a unit id (a server field when one exists); -1 or unset falls back to the
        /// squad's full strength scaled by its health, which is how the server scales squad HP with its men.
        /// </summary>
        public Func<int, int> MenOf;
        /// <summary>Whether an owner is the viewer (unset: every friendly ring takes the own tint). Friendly = not IsHostile.</summary>
        public Func<int, bool> IsOwn;
        /// <summary>
        /// 0.8.1 (user: "add slight circles back around friendly troops"): a subtle thin ring under every friendly ground
        /// unit (yours in your team colour, allies' in a muted tint) at all battle zooms, well under the selection ring's
        /// weight, fading out toward strategic zoom where the badges take over. Enemies keep no always-on ring.
        /// </summary>
        public static bool FriendlyRings = true;
        /// <summary>0.9.0 (Settings › Interface, off by default): the same subtle ring under enemy ground units, in a muted enemy tint.</summary>
        public static bool EnemyRings;
        const float FriendlyRingAlpha = .15f, AllyRingAlpha = .11f, EnemyRingAlpha = .12f;

        // team overlay (helmet / cap and shoulder pads) per rig role, drawn with the same baked animation frame
        readonly InstanceBatch[] soldierTeam = new InstanceBatch[9];
        // floating role glyphs: billboarded plates, no shadows
        InstanceBatch glyphs;
        byte[] menMax = new byte[0];
        // per-slot ground ring diameter (set once when a slot is (re)assigned, see RingSizeOf)
        float[] ringSize = new float[0];
        float3 figureTeam = new float3(.8f, .8f, .8f);
        quaternion cameraRotation = quaternion.identity;
        Func<int, float4> lastCivColor;

        /// <summary>
        /// Full strength of each squad type in men, matching the server (actionDefinitions.js SQUAD_MEN, B/E): its
        /// HP is men x HP per man and the living count is ceil(hp / maxHp x men), which AliveMen mirrors.
        /// </summary>
        public static int SquadMen(string type) => type switch
        {
            "rifle_squad" => 12, "militia" => 10, "special_forces" => 8, "anti_armor" => 5,   // exo_infantry: a vehicle (IFV) since 2026-11-18
            "mortar_team" => 4, "engineer" => 1, "repair_drone_team" => 3, _ => 6,
        };

        void CreateReadability()
        {
            CreateCloseSoldiers();   // bodycam2 (UnitRenderer.CloseSoldier.cs)
            for (int r = 0; r < rigs.Length; r++)
                if (rigs[r] != null && rigs[r].TeamMesh != null)
                    soldierTeam[r] = new InstanceBatch(rigs[r].TeamMesh, rigs[r].Material, 128)
                    {
                        Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off,
                        // client phase 3 (B9): team overlay LODs follow the body's (same distances)
                        GpuCull = true, Lods = new[] { rigs[r].TeamLods[1], rigs[r].TeamLods[2] }, LodDistances = SoldierLodDistances,
                    };
            CreateStanceRings();   // UnitRenderer.Stance.cs
            CreateBadges();        // UnitRenderer.Badges.cs
            glyphs = new InstanceBatch(MeshKit.Box, RenderResources.Instanced, 256)
            { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off };
        }

        void EnsureReadability(int s)
        {
            if (menMax.Length < s) Array.Resize(ref menMax, s);
            if (ringSize.Length < s) Array.Resize(ref ringSize, s);
        }

        /// <summary>
        /// When the player last gave an order (unscaled time; set by the HUD on Commander.OrderIssued). Every selected
        /// unit's ring sends out one expanding pulse for <see cref="OrderPulseSeconds"/>, so an order reads as received
        /// (SC2 / CoH3). One timestamp, not one per unit: an order always goes to the current selection.
        /// </summary>
        public static float OrderPulseAt = -10f;
        /// <summary>The unit under the cursor (set by the HUD's hover pick; 0 = none): it shows its ring and, if hostile, its glyph.</summary>
        public static int HoverId;
        /// <summary>Camera distance from which every ground unit gets its faint team ring again (closer: selected / hovered only).</summary>
        public static float TeamRingDistance = 30f;
        /// <summary>Camera distance from which every enemy shows its role glyph (closer: only the hovered one).</summary>
        public static float GlyphDistance = 38f;
        const float OrderPulseSeconds = .4f;
        // this frame's pulse progress 0..1, or -1 when no pulse is running (BeginReadability)
        float orderPulse = -1f;

        void BeginReadability(Func<int, float4> civColor)
        {
            lastCivColor = civColor;
            float age = Time.unscaledTime - OrderPulseAt;
            orderPulse = age >= 0f && age < OrderPulseSeconds ? age / OrderPulseSeconds : -1f;
            foreach (var b in soldierTeam) b?.Clear();
            ClearCloseSoldiers();   // bodycam2 (UnitRenderer.CloseSoldier.cs)
            glyphs?.Clear();
            ClearStanceRings(); ClearBadges();
            BeginContactShadows(readabilityCamDist);
            var cam = Camera.main;
            if (cam != null) { var q = cam.transform.rotation; cameraRotation = new quaternion(q.x, q.y, q.z, q.w); }
        }

        void UploadReadability() { foreach (var b in soldierTeam) b?.Upload(); UploadCloseSoldiers(); glyphs?.Upload(); UploadStanceRings(); UploadBadges(); UploadContactShadows(); UploadIcons(); }
        void DrawReadability()
        {
            if ((ProbeSkip & 1) == 0) foreach (var b in soldierTeam) b?.Draw();
            DrawCloseSoldiers();
            if (!HideOverlays) { glyphs?.Draw(); DrawStanceRings(); DrawBadges(); }   // bodycam2: none in first person
            DrawContactShadows();
            if (!HideOverlays) DrawIcons();
        }
        void DisposeReadability() { foreach (var b in soldierTeam) b?.Dispose(); DisposeCloseSoldiers(); glyphs?.Dispose(); DisposeStanceRings(); DisposeBadges(); DisposeContactShadows(); DisposeIcons(); }
        float readabilityCamDist = 10f;   // this frame's camera distance (set before BeginReadability)
        int ReadabilityInstances()
        {
            int n = (glyphs != null ? glyphs.Count : 0) + StanceRingInstances() + BadgeInstances() + ContactShadowInstances() + IconInstances();
            foreach (var b in soldierTeam) if (b != null) n += b.Count;
            return n;
        }

        /// <summary>
        /// fb/readable (2026-12-23, coordinator review: "solid, saturated, glossy blue helmets read as cartoonish"): the team
        /// colour on a soldier's helmet cover and shoulder patches as field paint (TeamPalette.FieldPaint's recipe in
        /// fb/artaudit: 70% of the chroma at .85 of the value), then laid over a drab cover so it reads as a dyed cover, not a
        /// sticker. Ownership at range is carried by the ground team rings and the unit icons (UnitRenderer.Icons.cs).
        /// -perf-off readable keeps the old worn colour.
        /// </summary>
        static float3 HelmetPaint(float3 team)
        {
            if (PerfFlags.OffReadable) return TeamWear(team);
            float l = math.dot(team, new float3(.3f, .59f, .11f));
            var paint = math.saturate(math.lerp(new float3(l), team, .7f) * .85f + .015f);
            return math.lerp(new float3(.34f, .35f, .28f), paint, .62f);
        }

        /// <summary>The team colour as worn: strong and saturated, never dark.</summary>
        static float3 TeamWear(float3 team) => math.saturate(team * 1.08f + .05f);

        /// <summary>Men still standing in a squad (at least one while it lives).</summary>
        int AliveMen(int slot, int id, int hp)
        {
            int full = Math.Max(1, Math.Min(MaxFigures, (int)menMax[slot]));
            int exact = MenOf != null ? MenOf(id) : -1;
            if (exact >= 0) return Math.Max(1, Math.Min(full, exact));
            // the wire carries hp as a rounded percentage: allow its half-percent error at the boundaries
            return Math.Max(1, Math.Min(full, (int)Math.Ceiling(full * Mathf.Clamp01(hp / 100f) - .05f)));
        }

        /// <summary>Whether figure f of a full-strength squad has fallen (a fixed, id-seeded order, so the rest keep their places).</summary>
        static bool Fallen(int f, int id, int full, int alive) => (f * 7 + (id & 1023)) % full >= alive;

        /// <summary>World diameter of a squad's team ring (outer edge; the thin band's inner edge is 0.93 of it).</summary>
        const float SquadRingSize = .6f;
        /// <summary>The farthest a squad's man (his feet) may stand from the squad's centre: inside the ring's band, less his width.</summary>
        const float SquadRingReach = SquadRingSize * .465f - .035f;

        /// <summary>
        /// The ground ring's world diameter by footprint (overhaul §27): a squad's ring holds its men (.6); a one-man
        /// unit (the engineer) gets a ring his own size (.30) rather than an empty squad circle; vehicles follow their
        /// drawn hulls (true-scale meshes, UnitRenderer.Update), so a tank's ring is wider than a buggy's.
        /// Cached per slot when the slot is assigned (<see cref="ringSize"/>): nothing is looked up per frame.
        /// </summary>
        static float RingSizeOf(Kind kind, int men)
        {
            switch (kind)
            {
                case Kind.Infantry: case Kind.Mortar: case Kind.Exo: return men <= 1 ? .30f : SquadRingSize;
                case Kind.AutoTank: return .46f;   // 2026-11-20: tanks drawn larger (TankVisualScale; 1.1 since 2026-12-22)
                case Kind.SpGun: return .38f;
                case Kind.Tank: return .41f;
                case Kind.Apc: case Kind.Launcher: return .34f;
                case Kind.Ifv: return .35f;
                case Kind.ArmoredCar: case Kind.AirDefense: return .33f;
                case Kind.Truck: return .31f;
                case Kind.FieldGun: return .29f;
                case Kind.Buggy: case Kind.Technical: return .27f;
                default: return .30f;
            }
        }

        /// <summary>How far a squad's men may stand from its centre: inside its own ring's band (a one-man ring is small).</summary>
        float RingReach(int slot)
        {
            float size = slot < ringSize.Length && ringSize[slot] > 0 ? ringSize[slot] : SquadRingSize;
            return Mathf.Min(SquadRingReach, size * .465f - .035f);
        }

        /// <summary>
        /// The height the flat team ring is laid at: the highest ground under its edge (four points), so on a
        /// slope the uphill side is not buried (it read as an open "C" with the men standing past it).
        /// </summary>
        float RingGround(in SE.Core.World.TerrainView view, float x, float ground, float z, int slot)
        {
            float r = (ringSize[slot] > 0 ? ringSize[slot] : .30f) * .5f;
            float h = ground;
            h = Mathf.Max(h, view.GroundHeight(x + r, z)); h = Mathf.Max(h, view.GroundHeight(x - r, z));
            h = Mathf.Max(h, view.GroundHeight(x, z + r)); h = Mathf.Max(h, view.GroundHeight(x, z - r));
            return h;
        }

        /// <summary>
        /// The team outline circle under a ground unit. It keeps a minimum on-screen size as the camera pulls back,
        /// so troops are easy to find at any zoom; the selection ring replaces it when selected.
        /// </summary>
        /// <summary>Capture staging (-fb-shots, shots2 2026-12-20): no ground rings in the staged screenshots.</summary>
        public static bool CaptureHideRings;

        void GroundRing(float x, float ground, float z, int slot, float4 team, bool selected, float camDist, int style = RingSolid, int flags = 0, bool marked = true, int friend = 0)
        {
            if (CaptureHideRings) return;
            // combat state on the ring (ui, 2026-12-12; flag bits 17-19 posture, 20-21 suppression, server behaviour.js):
            // suppressed: the ring turns amber; pinned or broken: red; in cover or hull-down: a faint green inner ring.
            // Shaken (level 1) is left alone so a skirmish does not light up every ring. No per-unit cost beyond one
            // extra instance for units in cover.
            int posture = (flags >> 17) & 7, supp = (flags >> 20) & 3;
            // declutter (battle feel, 2026-12-12): combat-state rings only on the selection and the hovered unit; the
            // zoomed-out team rings of everything else stay plain and faint (the selection panel shows the state too)
            if (!marked) posture = supp = 0;
            bool pinned = supp == 3 || posture == 4, suppressed = supp == 2;
            // one fixed world size per unit footprint (RingSizeOf), centred on the unit's (interpolated) position: it
            // never follows the men's spread, casualties or formation. A squad's men are kept inside it (RingReach,
            // AddSquad). Only far out does a minimum on-screen size take over, and that changes only with the zoom.
            float baseSize = ringSize[slot] > 0 ? ringSize[slot] : .30f;
            bool wide = baseSize >= .5f;
            float size = Mathf.Max(baseSize, camDist * (wide ? .0105f : .0095f)) * (HighContrast ? 1.15f : 1f);
            float lift = .012f + camDist * .0009f;   // 2026-11-19: more clearance with distance (the coarse terrain LOD far out)
            // unmarked team rings (zoomed out) fade in over 30-40 and stay faint; hovered rings read clearly
            float teamAlpha = HighContrast ? .9f : marked ? .42f : .22f * Mathf.Clamp01((camDist - TeamRingDistance) / 10f + .25f);
            var colour = selected ? new float4(.54f, .92f, .62f, .35f)
                : new float4(TeamWear(team.xyz), teamAlpha);
            // 0.8.1 subtle friendly ring (friend 1: yours, 2: an ally's): thin band, low alpha, fading out over the last
            // 10 units before strategic zoom; an ally's tint is muted toward grey so your own troops read first
            bool subtle = friend > 0 && !marked && !selected && !HighContrast;
            if (subtle)
            {
                float fade = Mathf.Clamp01((StrategicDistance - camDist) / 10f);
                float a = Mathf.Max(friend == 1 ? FriendlyRingAlpha : friend == 3 ? EnemyRingAlpha : AllyRingAlpha, camDist >= TeamRingDistance ? teamAlpha : 0f) * fade;
                // an enemy's ring (friend 3, optional): its colour pulled toward a dull brick red, so it reads as hostile without shouting
                var tint = friend == 1 ? colour.xyz : friend == 3 ? math.lerp(colour.xyz, new float3(.62f, .36f, .32f), .5f) : math.lerp(colour.xyz, new float3(.62f, .64f, .6f), .45f);
                colour = new float4(tint, a);
            }
            // a wide (squad) ring uses the thin band, the same line weight as a vehicle's ring
            // the stance shows in the outline's style (UnitRenderer.Stance.cs): solid, dashed, double or dotted
            var batch = subtle ? batches[(int)Model.RingThin] : StanceRing(style, wide) ?? batches[(int)(wide ? Model.RingThin : Model.Ring)];
            if (subtle) { PutRing(batch, (int)Model.RingThin, new float3(x, ground + lift, z), new float3(size), colour); return; }
            // a broken outline shows less colour: a touch more opaque so it reads as strongly as a solid ring
            if (style == RingDashed || style == RingDotted) colour.w = Mathf.Min(1f, colour.w + (HighContrast ? 0f : .12f));
            if (pinned) colour = new float4(.95f, .34f, .27f, Mathf.Max(colour.w, .55f));
            else if (suppressed) colour = new float4(.95f, .74f, .32f, Mathf.Max(colour.w, .45f));
            PutRing(batch, RingTarget(style, wide), new float3(x, ground + lift, z), new float3(selected && !wide ? size * 1.12f : size), colour);   // B1: through the Burst emitter (UnitRenderer.Emit.cs)
            var plain = batches[(int)(wide ? Model.RingThin : Model.Ring)]; int plainT = (int)(wide ? Model.RingThin : Model.Ring);
            var at = new float3(x, ground + lift, z);
            float drawn = selected && !wide ? size * 1.12f : size;
            // shape, not only colour (colourblind players): one outer halo ring when suppressed, two when pinned or broken
            if (pinned || suppressed) PutRing(plain, plainT, at, new float3(drawn * 1.14f), new float4(colour.xyz, colour.w * .7f));
            if (pinned) PutRing(plain, plainT, at, new float3(drawn * 1.28f), new float4(colour.xyz, colour.w * .5f));
            if (!pinned && !suppressed && (posture == 1 || posture == 6))
                PutRing(plain, plainT, at, new float3(size * .82f), new float4(.56f, .86f, .58f, .28f));
            // selection polish: a soft inner glow band, and a second line far out so the selection reads at strategic zoom
            // (alpha stays at or under 1, below the bloom threshold: HANDOFF_UI.md)
            if (selected)
            {
                PutRing(plain, plainT, at, new float3(drawn * .9f), new float4(.54f, .92f, .62f, .14f));
                if (camDist > 60f) PutRing(plain, plainT, at, new float3(drawn * 1.06f), new float4(.54f, .92f, .62f, .3f));
                // order acknowledged: one ring grows out of the selection ring and fades (ease-out; one instance per selected unit)
                if (orderPulse >= 0f)
                {
                    float t = 1f - (1f - orderPulse) * (1f - orderPulse);
                    PutRing(plain, plainT, at, new float3(drawn * (1.02f + .38f * t)), new float4(.62f, .95f, .68f, .5f * (1f - orderPulse)));
                }
            }
        }

        // ------------------------------------------------------------------ role glyphs
        const int GlyphRifle = 0, GlyphMilitia = 1, GlyphEngineer = 2, GlyphSpecial = 3, GlyphExo = 4, GlyphAntiArmor = 5, GlyphMortar = 6,
            GlyphArmor = 7, GlyphCarrier = 8, GlyphRecon = 9, GlyphArtillery = 10, GlyphAirDefense = 11, GlyphSupply = 12;

        int GlyphOf(int slot, Kind kind)
        {
            switch (kind)
            {
                case Kind.Infantry:
                    switch (torsoOf[slot])
                    {
                        case Detail.Engineer: return GlyphEngineer;
                        case Detail.Militia: return GlyphMilitia;
                        case Detail.Special: return GlyphSpecial;
                        case Detail.AntiArmor: return GlyphAntiArmor;
                        default: return GlyphRifle;
                    }
                case Kind.Exo: return GlyphExo;
                case Kind.Mortar: return GlyphMortar;
                case Kind.Tank: case Kind.AutoTank: return GlyphArmor;
                case Kind.Apc: case Kind.Ifv: return GlyphCarrier;
                case Kind.ArmoredCar: case Kind.Buggy: case Kind.Technical: return GlyphRecon;
                case Kind.FieldGun: case Kind.SpGun: case Kind.Launcher: return GlyphArtillery;
                case Kind.AirDefense: return GlyphAirDefense;
                default: return GlyphSupply;
            }
        }

        /// <summary>One plate of a glyph: centre (Unity space), in-plane angle, width and height, layer toward the camera.</summary>
        void GlyphBar(float3 centre, float angle, float w, float h, float layer, float depth, float4 colour)
        {
            var q = math.mul(cameraRotation, quaternion.RotateZ(angle));
            var at = centre + math.rotate(q, new float3(0, -h * .5f, -layer));
            glyphs.Add(InstanceData.TRS(at, q, new float3(w, h, depth), colour));
        }

        /// <summary>
        /// A floating role glyph above an enemy unit, NATO-style on a dark card with a team-coloured frame: X rifles,
        /// / militia, Π engineers, Λ anti-armour, ↑ with a base mortars, an oval armour, a dot artillery, and so on.
        /// It faces the camera and keeps a constant on-screen size. Six plates at most.
        /// </summary>
        void RoleGlyph(int slot, Kind kind, float3 mapPos, float4 team, float camDist)
        {
            if (glyphs == null) return;
            float s = Mathf.Clamp(camDist * .0075f, .07f, 1.1f);   // about a strategic badge's size: constant on screen
            var centre = MapSpace.W(mapPos) + new float3(0, .16f + s * .85f, 0);
            float th = s * .04f;
            var frame = new float4(TeamWear(team.xyz), .25f);
            var card = new float4(.10f, .11f, .12f, 0);
            var ink = new float4(.96f, .96f, .93f, .2f);
            GlyphBar(centre, 0, s * 1.08f, s * .80f, 0, th, frame);
            GlyphBar(centre, 0, s * .92f, s * .64f, th, th, card);
            float L = 2.2f * th, w = s * .085f;
            const float diag = .6f;   // atan(.64 / .92)
            switch (GlyphOf(slot, kind))
            {
                case GlyphRifle:
                    GlyphBar(centre, diag, w, s * 1.0f, L, th, ink); GlyphBar(centre, -diag, w, s * 1.0f, L, th, ink); break;
                case GlyphExo:
                    GlyphBar(centre, diag, w * 1.8f, s * 1.0f, L, th, ink); GlyphBar(centre, -diag, w * 1.8f, s * 1.0f, L, th, ink); break;
                case GlyphSpecial:
                    GlyphBar(centre, diag, w, s * .9f, L, th, ink); GlyphBar(centre, -diag, w, s * .9f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, s * .24f, 0)), 1.5708f, w, s * .7f, L, th, ink); break;
                case GlyphMilitia:
                    GlyphBar(centre, -diag, w, s * 1.0f, L, th, ink); break;
                case GlyphAntiArmor:
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(-s * .17f, 0, 0)), -.55f, w, s * .66f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(s * .17f, 0, 0)), .55f, w, s * .66f, L, th, ink); break;
                case GlyphEngineer:
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, s * .1f, 0)), 1.5708f, w, s * .62f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(-s * .27f, -s * .05f, 0)), 0, w, s * .3f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(s * .27f, -s * .05f, 0)), 0, w, s * .3f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, -s * .05f, 0)), 0, w, s * .3f, L, th, ink); break;
                case GlyphMortar:
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, s * .06f, 0)), 0, w, s * .42f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, -s * .17f, 0)), 0, s * .17f, s * .17f, L, th, ink); break;
                case GlyphArmor:
                case GlyphCarrier:
                case GlyphRecon:
                    // the tracks oval, as two rails closed by short ends
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, s * .15f, 0)), 1.5708f, w, s * .5f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, -s * .15f, 0)), 1.5708f, w, s * .5f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(-s * .27f, 0, 0)), 0, w, s * .3f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(s * .27f, 0, 0)), 0, w, s * .3f, L, th, ink);
                    if (kind == Kind.ArmoredCar || kind == Kind.Buggy || kind == Kind.Technical) GlyphBar(centre, -diag, w * .8f, s * .9f, L * 1.4f, th, ink);
                    else if (kind == Kind.Apc) GlyphBar(centre, 0, w * .8f, s * .3f, L * 1.4f, th, ink);
                    else if (kind == Kind.Ifv) { GlyphBar(centre, diag, w * .8f, s * .4f, L * 1.4f, th, ink); GlyphBar(centre, -diag, w * .8f, s * .4f, L * 1.4f, th, ink); }   // mechanised infantry: X in the tracks oval
                    break;
                case GlyphArtillery:
                    GlyphBar(centre, .785f, s * .22f, s * .22f, L, th, ink); break;
                case GlyphAirDefense:
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(-s * .13f, s * .02f, 0)), -.62f, w, s * .5f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(s * .13f, s * .02f, 0)), .62f, w, s * .5f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, -s * .19f, 0)), 1.5708f, w, s * .6f, L, th, ink); break;
                default:
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(0, s * .05f, 0)), 1.5708f, w, s * .62f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(-s * .18f, -s * .15f, 0)), .785f, s * .12f, s * .12f, L, th, ink);
                    GlyphBar(centre + math.rotate(cameraRotation, new float3(s * .18f, -s * .15f, 0)), .785f, s * .12f, s * .12f, L, th, ink); break;
            }
        }

        /// <summary>The team-colour overlay for one rigged soldier (same transform and animation frame as the body).</summary>
        void AddTeamGear(int role, in InstanceData body, float frame)
        {
            var batch = soldierTeam[role];
            if (batch == null) return;
            var d = body;
            d.Color = new float4(figureTeam, 2 + frame);
            batch.Add(d);
        }

        /// <summary>The overlay with the body's two-pose blend (docs/art/ANIMATION.md §4), in the team colour.</summary>
        void AddTeamGear(int role, in InstanceData body, float frameA, float frameB, float weight, bool upperOnly)
        {
            var batch = soldierTeam[role];
            if (batch == null) return;
            var d = body;
            d.Color = SoldierRig.Blend(figureTeam, frameA, frameB, weight, upperOnly);
            batch.Add(d);
        }
    }
}
