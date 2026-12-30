using SE.Core;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/turrets (2026-12-26): the empty defence slots of the player's own bases, drawn on the ground as clear blue
    /// outlines with a turret symbol (server defenceSlots.js; the site record's 'dslots', ObjectiveSite.DefenceSlots).
    /// Clicking one (Commander.Selection, <see cref="PickDefenceSlot"/>) opens the perimeter wheel on it to build a turret.
    /// Ready slots are blue, quiet until they matter (AnimateDefenceSlots); slots the base's tier does not open yet are dim grey-blue; a slot a
    /// road now crosses is a faint red. One instanced batch of SE/GroundDecal quads for the outlines and one for the
    /// symbols, a few dozen instances at most: no allocation per frame. -perf-off defslots turns it off.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        InstanceBatch slotRings, slotIcons;
        Material slotRingMat, slotIconMat;
        Texture2D slotRingTex, slotIconTex;
        bool slotInit;

        /// <summary>The slot under the pointer (set by the Commander each frame): drawn brighter. -1 none.</summary>
        public static int HoverSlotSite = -1, HoverSlot = -1;

        void InitDefenceSlots()
        {
            slotInit = true;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) return;
            var quad = SE.Runtime.Effects.FadingMarks.Quad("SE defence slot quad");
            slotRingTex = SlotTexture(false); slotIconTex = SlotTexture(true);
            slotRingMat = new Material(shader) { name = "SE defence slot ring", enableInstancing = true, renderQueue = 2460 };
            slotRingMat.SetTexture("_MainTex", slotRingTex);
            slotIconMat = new Material(shader) { name = "SE defence slot icon", enableInstancing = true, renderQueue = 2461 };
            slotIconMat.SetTexture("_MainTex", slotIconTex);
            var bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            slotRings = new InstanceBatch(quad, slotRingMat, 32) { Bounds = bounds, Buffering = 2, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };
            slotIcons = new InstanceBatch(quad, slotIconMat, 32) { Bounds = bounds, Buffering = 2, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };
        }

        /// <summary>
        /// The outline: a crisp double ring with four corner brackets and a faint fill, like a placement marker. The
        /// symbol: a turret seen from above (a round mount on a square pad, the barrel pointing out) inside a shield.
        /// </summary>
        static Texture2D SlotTexture(bool icon)
        {
            const int S = 256;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = icon ? "SE defence slot icon" : "SE defence slot ring", wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float u = (x + .5f) / S - .5f, v = (y + .5f) / S - .5f, r = Mathf.Sqrt(u * u + v * v) * 2f;
                float a;
                if (!icon)
                {
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(r - .9f) * 30f);
                    float inner = Mathf.Clamp01(1f - Mathf.Abs(r - .78f) * 70f) * .55f;
                    // corner brackets of a square just outside the ring
                    float ax = Mathf.Abs(u), az = Mathf.Abs(v), edge = .47f;
                    float bracket = 0f;
                    if (ax > .3f && az > .3f)
                        bracket = Mathf.Max(Mathf.Clamp01(1f - Mathf.Abs(ax - edge) * 90f) * (az > .36f ? 1f : 0f),
                                            Mathf.Clamp01(1f - Mathf.Abs(az - edge) * 90f) * (ax > .36f ? 1f : 0f));
                    float fill = r < .9f ? .14f : 0f;
                    a = Mathf.Clamp01(Mathf.Max(Mathf.Max(ring, inner), Mathf.Max(bracket, fill)));
                }
                else
                {
                    // shield: flat top, straight sides, a point at the bottom (v negative is down in the texture)
                    float sw = v > -.05f ? .3f : .3f * Mathf.Clamp01((v + .38f) / .33f);
                    float sd = Mathf.Max(Mathf.Abs(u) - sw, Mathf.Max(v - .34f, -.38f - v));
                    float outline = Mathf.Clamp01(1f - Mathf.Abs(sd + .02f) * 70f);
                    float shieldFill = sd < -.02f ? .22f : 0f;
                    // turret: a round mount and a barrel pointing up (outward)
                    float mount = Mathf.Clamp01((.11f - Mathf.Sqrt(u * u + (v + .02f) * (v + .02f))) * 60f);
                    float barrel = (Mathf.Abs(u) < .028f && v > 0f && v < .27f) ? 1f : 0f;
                    float pad = Mathf.Clamp01(1f - Mathf.Abs(Mathf.Max(Mathf.Abs(u), Mathf.Abs(v + .02f)) - .17f) * 80f) * .8f;
                    a = Mathf.Clamp01(Mathf.Max(Mathf.Max(outline, shieldFill), Mathf.Max(Mathf.Max(mount, barrel), pad)));
                }
                px[y * S + x] = new Color(1f, 1f, 1f, a);
            }
            t.SetPixels32(px);
            t.Apply(true);
            return t;
        }

        /// <summary>
        /// fixall (2026-12-27): how loudly the slots draw, set each frame by the Hud (Hud.TurretChoice PublishSlotFocus) and the
        /// Commander. SlotEmphasis: a base whose slots show in full (its wheel open or the base selected), 0 every base, -1 none.
        /// SlotFocusSite/SlotFocus: one slot clicked, only it draws; SlotFocus 0 (a turret clicked) draws none; -1 no focus.
        /// The pointer's ground point (map space), valid on the frame it was set.
        /// </summary>
        public static int SlotEmphasis = -1, SlotFocusSite = -1, SlotFocus = -1, PointerFrame = -10;
        public static float PointerX, PointerZ;

        /// <summary>
        /// Per frame (from Animate): an outline and a symbol for the empty slots of the player's own bases. Quiet by default
        /// (fixall 2026-12-27, the user: "clear but not so busy"): a ready slot is a faint, still blue mark and a locked or
        /// road-blocked one is not drawn. Near the pointer, with the base's wheel or the defense wheel open, or with the base
        /// selected, they come up in full: ready slots bright and breathing, locked ones grey, blocked ones red. A slot clicked
        /// shows alone; a turret clicked hides them all.
        /// </summary>
        void AnimateDefenceSlots(float time, float distance)
        {
            if (PerfFlags.OffDefenceSlots || !ActionRts) return;
            if (!slotInit) InitDefenceSlots();
            if (slotRings == null) return;
            slotRings.Clear(); slotIcons.Clear();
            DrawStamps(time);   // fb/buildfeel: placements settling
            // a slot is about a turret's pad across; from far out it grows so it still reads at tactical zoom
            float size = math.max(.95f, distance * .012f);
            bool ghost = DrawTurretGhost(size);
            bool pointer = PointerFrame >= Time.frameCount - 1;
            int focusSite = SlotFocusSite, focus = SlotFocus, emphasis = SlotEmphasis;
            float dt = math.min(.1f, math.max(0f, time - slotFadeTime));
            slotFadeTime = time;
            if (focus == 0) { System.Array.Clear(SlotFade, 0, SlotFade.Length); slotRings.Upload(); slotIcons.Upload(); SyncSlotClearings(time); return; }   // (the ghost, drawn above, still shows)
            // the clicked slot is gone (a turret is going up on it): its base's slots show in full instead
            if (focus > 0 && !HasSlot(focusSite, focus)) { emphasis = focusSite; focus = -1; }
            foreach (var s in objectiveByTile.Values)
            {
                var d = s.DefenceSlots;
                if (d == null || s.Memory) continue;
                if (focus > 0 && s.Id != focusSite) continue;
                bool siteLoud = emphasis == 0 || emphasis == s.Id;
                for (int i = 0; i + 4 < d.Length; i += 5)
                {
                    int slot = (int)d[i], state = (int)d[i + 4];
                    if (focus > 0 && slot != focus) continue;
                    if (ghost && s.Id == PendingSite && slot == PendingSlot) continue;   // drawn as the predicted site
                    float x = d[i + 1], z = d[i + 2], yaw = d[i + 3];
                    bool hover = s.Id == HoverSlotSite && slot == HoverSlot;
                    float near = 0f;
                    if (pointer)
                    {
                        float dx = world.Grid.DxWrap(PointerX, x), dz = z - PointerZ;
                        near = 1f - math.smoothstep(size * 1.3f, size * 3.4f, math.sqrt(dx * dx + dz * dz));
                    }
                    float target = hover || focus > 0 || siteLoud ? 1f : near;
                    // eased per slot so the marks rise and settle rather than pop (about a fifth of a second)
                    int key = (s.Id * 8 + slot) & (SlotFade.Length - 1);
                    float e = SlotFade[key] = math.lerp(SlotFade[key], target, 1f - math.exp(-dt * 12f));
                    float4 col;
                    if (state == 0)
                    {
                        float breathe = .82f + .18f * math.sin(time * 2.4f + slot * 1.1f);
                        col = hover ? new float4(.7f, .92f, 1f, 1f) : new float4(math.lerp(new float3(.5f, .7f, .9f), new float3(.28f, .66f, 1f), e), math.lerp(.26f, breathe, e));
                    }
                    else if (state == 1) col = hover ? new float4(.62f, .72f, .86f, .85f) : new float4(.48f, .58f, .72f, .5f * e);
                    else col = new float4(1f, .35f, .3f, (hover ? .7f : .5f) * e);
                    if (col.w < .03f) continue;
                    var p = MapSpace.W(new float3(x, world.GroundHeight(x, z) + .025f, z));
                    float k = size * (hover ? 1.12f : math.lerp(.8f, 1f, e));
                    float ring = state == 0 ? math.lerp(.55f, 1f, e) : 1f;   // a quiet slot is mostly its symbol
                    slotRings.Add(InstanceData.TRS(p, 0f, new float3(k, 1, k), new float4(col.xyz, col.w * ring)));
                    // the symbol faces out from the base, as the turret will
                    slotIcons.Add(InstanceData.TRS(p, MapSpace.Yaw(yaw), new float3(k * .62f, 1, k * .62f), new float4(col.xyz, math.min(1f, col.w + .1f))));
                }
            }
            slotRings.Upload(); slotIcons.Upload();
            SyncSlotClearings(time);
        }

        /// <summary>
        /// fb/polishmove (2026-12-28, jank item: about 15 frames passed between the one-click turret order and its build site
        /// appearing: a server tick, the snapshot and its decode): the client predicts the site. The Hud calls
        /// <see cref="PredictTurret"/> as it sends perimeterTurret; from the next frame the slot is drawn as a site going up (a
        /// stamp ring closing onto the pad, the outline solid and warm, the symbol lit) until the turret's own record arrives
        /// at that spot, the server refuses (<see cref="CancelTurretPrediction"/>) or 4 s pass. Two instances in the slot
        /// batches, no allocation.
        /// </summary>
        public static int PendingSite = -1, PendingSlot = -1;
        static float pendingAt = -10f, pendingX, pendingZ, pendingYaw;
        static bool pendingPlaced;

        public static void PredictTurret(int site, int slot)
        {
            PendingSite = site; PendingSlot = slot; pendingAt = Time.unscaledTime; pendingPlaced = false;
            pendingSound = !PerfFlags.OffBuildFeel;   // fb/buildfeel: the order lands with a thud
        }
        static bool pendingSound;

        // ------------------------------------------------------------------ fb/buildfeel: placement stamps
        struct Stamp { public float X, Z, Size, At; public bool Fresh, Sound; }
        static readonly Stamp[] stamps = new Stamp[16];
        static int stampNext;

        /// <summary>
        /// fb/buildfeel (2026-12-28): a placement the server accepted (Commander.BuildFeel.cs, Commander.Rings.cs FieldBuildClick):
        /// a warm placement ring that closes onto the footprint (diameter <paramref name="size"/>) in a quarter second and fades
        /// over a second, so the ghost reads as settling into the ground; the first frame also sends a thud and a puff of dust
        /// (ConstructionFx kind 5). Sixteen at most at once, no allocation.
        /// </summary>
        public static void StampPlacement(float x, float z, float size, bool sound)
        {
            if (PerfFlags.OffBuildFeel) return;
            stamps[stampNext++ & 15] = new Stamp { X = x, Z = z, Size = math.max(.3f, size), At = Time.unscaledTime, Fresh = true, Sound = sound };
        }

        void DrawStamps(float time)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < stamps.Length; i++)
            {
                ref var s = ref stamps[i];
                float age = now - s.At;
                if (s.Size <= 0f || age < 0f || age > 1.2f) continue;
                float y = world.GroundHeight(s.X, s.Z);
                if (s.Fresh)
                {
                    s.Fresh = false;
                    if (s.Sound) ConstructionFx.Add(new BuildFx { At = new float3(s.X, y, s.Z), Kind = 5, Radius = s.Size * .45f, Owner = -1 });
                }
                float close = math.saturate(age / .25f), ease = close * (2f - close);
                float k = s.Size / .9f * math.lerp(1.9f, 1.08f, ease);
                float alpha = age < .25f ? .95f : .95f * math.saturate((1.2f - age) / .95f);
                var p = MapSpace.W(new float3(s.X, y + .027f, s.Z));
                slotRings.Add(InstanceData.TRS(p, 0f, new float3(k, 1, k), new float4(1f, .86f, .52f, alpha)));
                if (age < .4f) slotRings.Add(InstanceData.TRS(p, 0f, new float3(k * .82f, 1, k * .82f), new float4(1f, .95f, .8f, (1f - age / .4f) * .6f)));
            }
        }

        public static void CancelTurretPrediction(int site, int slot)
        {
            if (site == PendingSite && slot == PendingSlot) { PendingSite = PendingSlot = -1; pendingPlaced = false; }
        }

        bool DrawTurretGhost(float size)
        {
            if (PendingSite < 0) return false;
            float age = Time.unscaledTime - pendingAt;
            if (age > 4f) { PendingSite = PendingSlot = -1; pendingPlaced = false; return false; }
            if (!pendingPlaced)
            {
                // the slot's spot and facing, read once from the site's empty slots (it leaves them once the server accepts)
                foreach (var s in objectiveByTile.Values)
                {
                    if (s.Id != PendingSite || s.DefenceSlots == null) continue;
                    var d = s.DefenceSlots;
                    for (int i = 0; i + 4 < d.Length; i += 5)
                        if ((int)d[i] == PendingSlot) { pendingX = d[i + 1]; pendingZ = d[i + 2]; pendingYaw = d[i + 3]; pendingPlaced = true; }
                }
                if (!pendingPlaced) { PendingSite = PendingSlot = -1; return false; }
                if (pendingSound) { pendingSound = false; ConstructionFx.Add(new BuildFx { At = new float3(pendingX, world.GroundHeight(pendingX, pendingZ), pendingZ), Kind = 5, Radius = .25f, Owner = -1 }); }   // fb/buildfeel
            }
            // the real site has arrived: the prediction hands over to it
            foreach (var b in structures.Buildings.Values)
            {
                if (b.Type != "city_turret" || !b.HasPosition) continue;
                float bx = world.Grid.DxWrap(pendingX, b.X), bz = b.Z - pendingZ;
                if (bx * bx + bz * bz < .16f) { PendingSite = PendingSlot = -1; pendingPlaced = false; return false; }
            }
            var p = MapSpace.W(new float3(pendingX, world.GroundHeight(pendingX, pendingZ) + .026f, pendingZ));
            float stamp = math.saturate(age / .22f), k = size * math.lerp(1.7f, 1f, stamp * (2f - stamp));
            float pulse = .85f + .15f * math.sin(age * 9f);
            var warm = new float4(1f, .86f, .52f, 1f);
            slotRings.Add(InstanceData.TRS(p, 0f, new float3(k, 1, k), new float4(warm.xyz, (1f - stamp) * .9f + stamp * .95f * pulse)));
            slotIcons.Add(InstanceData.TRS(p, MapSpace.Yaw(pendingYaw), new float3(size * .62f, 1, size * .62f), new float4(warm.xyz, 1f)));
            return true;
        }

        readonly float[] SlotFade = new float[1024];
        float slotFadeTime;

        bool HasSlot(int siteId, int slot)
        {
            foreach (var s in objectiveByTile.Values)
            {
                if (s.Id != siteId || s.DefenceSlots == null || s.Memory) continue;
                var d = s.DefenceSlots;
                for (int i = 0; i + 4 < d.Length; i += 5) if ((int)d[i] == slot) return true;
            }
            return false;
        }

        /// <summary>
        /// fixall (2026-12-26): no tree stands over a defence slot. Trees are client scatter, so the terrain keeps a disc
        /// round each empty slot of your bases, and round every perimeter turret (so the trees do not grow back against it
        /// once the slot is filled), free of trees and shrubs (TerrainRenderer.SetClearings). Checked once a second; the
        /// terrain rebuilds chunks only when the set changes. No allocation unless it does.
        /// </summary>
        void SyncSlotClearings(float time)
        {
            if (clearTerrain == null || time < nextClearSync) return;
            nextClearSync = time + 1f;
            slotClearings.Clear();
            foreach (var s in objectiveByTile.Values)
            {
                var d = s.DefenceSlots;
                if (d == null || s.Memory) continue;
                for (int i = 0; i + 4 < d.Length && slotClearings.Count < MaxClearings; i += 5) slotClearings.Add(new float3(d[i + 1], d[i + 2], SlotClearRadius));
            }
            foreach (var b in structures.Buildings.Values)
            {
                if (b.Type == "city_turret" && b.HasPosition && slotClearings.Count < MaxClearings) slotClearings.Add(new float3(b.X, b.Z, SlotClearRadius));
                // fb/buildfeel: no shrub or tree grows up through a finished field defence and its dressing (its body's reach and a margin)
                else if (!PerfFlags.OffDefenceDress && b.HasPosition && !b.Memory && RoadsideDefense(b.Type) && slotClearings.Count < MaxClearings)
                    slotClearings.Add(new float3(b.X, b.Z, DefenceClearRadius(b.Type)));
            }
            // and a field position being built: no ferns or shrubs growing up through its pit and formwork
            foreach (var s in buildSites.Values)
                // fb/polishfx (item 32): every site being built, not only field positions (a turret going up in a base slot left
                // the empty-slot list, so its disc lapsed after the grace and ferns grew back through it), and out to its corners
                if (!PerfFlags.OffSiteFerns) { if (!s.Memory && slotClearings.Count < MaxClearings) slotClearings.Add(new float3(s.X, s.Z, math.max(s.HalfW, s.HalfD) * 1.45f + .05f)); }
                else if (s.Field && !s.Memory && slotClearings.Count < MaxClearings) slotClearings.Add(new float3(s.X, s.Z, math.max(s.HalfW, s.HalfD) * 1.15f + .05f));
            // fb/trailer2 (trailer s3: a hedge sprang up over a slot for a second after the one-click turret order): the slot
            // leaves the empty list before its turret's site arrives, so for one sync the disc was gone and the trees grew
            // back. A disc stays for a few seconds after it was last wanted, covering the hand-over from slot to site.
            int wanted = slotClearings.Count;
            for (int k = 0; k < wanted; k++)
            {
                var c = slotClearings[k]; int at = -1;
                for (int j = 0; j < recentClearings.Count; j++) { var r = recentClearings[j]; if (math.abs(r.x - c.x) < .05f && math.abs(r.y - c.y) < .05f) { at = j; break; } }
                if (at >= 0) recentClearings[at] = new float4(c, time); else if (recentClearings.Count < MaxClearings) recentClearings.Add(new float4(c, time));
            }
            for (int j = recentClearings.Count - 1; j >= 0; j--)
            {
                var r = recentClearings[j];
                if (time - r.w > ClearingGrace) { recentClearings.RemoveAt(j); continue; }
                if (r.w < time && slotClearings.Count < MaxClearings) slotClearings.Add(r.xyz);
            }
            clearTerrain.SetClearings(slotClearings);
        }
        /// <summary>
        /// rcpolish (2026-12-28): the tree-free disc round a finished field defence: its whole drawn body (berm, blast ring,
        /// the SAM site's radar mast, dump and camouflage net; <see cref="VisualExtent"/>) plus a canopy's overhang, so no
        /// tree stands beside or through the berm. Before, the disc reached only the blast ring (a tree grew through the
        /// SAM site's net).
        /// </summary>
        static float DefenceClearRadius(string type)
        {
            float r = DefenseClearance(type) + .22f, ext = VisualExtent(type, out _);
            if (type == "aa_battery" || type == "artillery_post") ext += .12f;   // the dump and net beyond the berm
            return math.max(r, ext + .3f);
        }
        const float ClearingGrace = 6f;
        readonly System.Collections.Generic.List<float4> recentClearings = new System.Collections.Generic.List<float4>();
        const int MaxClearings = 256;
        const float SlotClearRadius = .8f;   // the outline's radius (.48) plus a canopy
        readonly System.Collections.Generic.List<float3> slotClearings = new System.Collections.Generic.List<float3>();
        float nextClearSync;
        Landscape.TerrainRenderer clearTerrain;

        void DrawDefenceSlots(WrapImages images)
        {
            if (PerfFlags.OffDefenceSlots || slotRings == null || slotRings.Count == 0) return;
            slotRings.DrawImages(images); slotIcons.DrawImages(images);
        }

        /// <summary>The player's empty defence slot nearest (x, z) within its outline, for a click or the hover: site id, slot and state.</summary>
        public bool PickDefenceSlot(float x, float z, float distance, out int siteId, out int slot, out int state)
        {
            siteId = slot = state = -1;
            if (PerfFlags.OffDefenceSlots || !ActionRts) return false;
            float reach = math.max(.95f, distance * .012f) * .55f, best = reach * reach;
            foreach (var s in objectiveByTile.Values)
            {
                var d = s.DefenceSlots;
                if (d == null || s.Memory) continue;
                for (int i = 0; i + 4 < d.Length; i += 5)
                {
                    float dx = world.Grid.DxWrap(x, d[i + 1]), dz = d[i + 2] - z, dd = dx * dx + dz * dz;
                    if (dd >= best) continue;
                    best = dd; siteId = s.Id; slot = (int)d[i]; state = (int)d[i + 4];
                }
            }
            return siteId >= 0;
        }

        void DisposeDefenceSlots()
        {
            slotRings?.Dispose(); slotIcons?.Dispose();
            if (slotRingMat != null) Object.Destroy(slotRingMat);
            if (slotIconMat != null) Object.Destroy(slotIconMat);
            if (slotRingTex != null) Object.Destroy(slotRingTex);
            if (slotIconTex != null) Object.Destroy(slotIconTex);
        }
    }
}
