using System;
using SE.Runtime.Effects;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Smooth unit icons (fb/icons, 2026-12-23; the user: "The icons in game are glitchy, smooth them out so they don't jolt").
    /// The 0.13.0 icons were rebuilt from scratch every frame. Units were binned into a screen-sized grid whose cell changed
    /// with every zoom step, and the bins were merged by a hard distance test. So an icon jumped whenever a unit crossed a
    /// cell edge, a group flickered between one and two icons at the merge distance, the size stepped with the count,
    /// rows of class icons reshuffled with the unit loop's order, and overlapping icons swapped draw order.
    /// <para>Now each icon is a <b>track</b> that lives across frames:</para>
    /// <list type="bullet">
    /// <item>A unit stays in the track it was in while it is within the track's keep radius, about 1.45 times the radius at
    /// which it joins one. Groups therefore merge and split with hysteresis, not at one edge.</item>
    /// <item>Two tracks of one owner, class and selection whose centres come closer than .85 of a cell merge. The absorbed one
    /// glides into the survivor while fading out.</item>
    /// <item>A unit that leaves its group starts a new track at the group's drawn position. It glides out to its own place
    /// while fading in.</item>
    /// <item>The drawn position, row offset and size ease toward their targets (about a tenth of a second), and the fade runs
    /// over .18 s, so nothing snaps.</item>
    /// <item>Rows of one owner's classes (a mixed army standing together) form with the same hysteresis. They are ordered by
    /// class, then by track, not by the unit loop.</item>
    /// <item>Icons draw in track order, which is stable for a track's lifetime, so overlapping icons never swap.</item>
    /// </list>
    /// Positions are the units' drawn (smoothed) positions, as before. Cost: one short hash probe per drawn unit and a few
    /// passes over the live tracks (a few hundred). Nothing allocates per frame. <c>-perf-off iconsmooth</c> restores 0.13.0.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        const int TrackCap = IconCapacity;
        int trackHigh, trackFree;
        int[] trFreeList = new int[TrackCap];
        bool[] trUsed = new bool[TrackCap];
        long[] trKey = new long[TrackCap];
        int[] trOwner = new int[TrackCap], trCount = new int[TrackCap], trAcc = new int[TrackCap], trMerge = new int[TrackCap];
        int[] trNext = new int[TrackCap], trRoot = new int[TrackCap], trStackPrev = new int[TrackCap], trMember = new int[TrackCap];
        byte[] trClass = new byte[TrackCap], trFrame = new byte[TrackCap], trFlags = new byte[TrackCap], trHover = new byte[TrackCap];
        float3[] trFill = new float3[TrackCap], trShow = new float3[TrackCap], trLast = new float3[TrackCap], trSum = new float3[TrackCap], trAim = new float3[TrackCap];
        float[] trAlpha = new float[TrackCap], trSize = new float[TrackCap];
        float2[] trOff = new float2[TrackCap], trOffAim = new float2[TrackCap];
        // stacks this frame (by root track): weighted centre and member count
        float3[] stSum = new float3[TrackCap];
        int[] stN = new int[TrackCap], stMembers = new int[TrackCap], stHead = new int[TrackCap];
        int[] slotTrack = Array.Empty<int>();
        int[] trBucket = new int[TableSize], trBucketStamp = new int[TableSize];
        int trStamp;
        float trHashCell;
        /// <summary>The zoom fade as drawn (eased over time toward the zoom's value; BeginIcons).</summary>
        float iconShown;
        readonly int[] rowScratch = new int[64];

        float JoinRadius(int n) => iconCell * Mathf.Min(2f, .9f + .2f * Mathf.Sqrt(Mathf.Max(1, n)));
        float KeepRadius(int n) => Mathf.Min(3f * iconCell, JoinRadius(n) * 1.45f);
        static float D2(float3 a, float3 b) { float dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz; }
        static long TrackKey(int owner, int cls, bool selected) => ((long)(owner & 0xFF) << 12) | ((long)(cls & 0xFF) << 4) | (selected ? 1L : 0L);
        static int CellHash(int cx, int cz) => Slot(((long)cx << 32) ^ (uint)cz);

        void ResetTracks()
        {
            if (trackHigh == 0) return;
            Array.Clear(trUsed, 0, trackHigh);
            trackHigh = 0; trackFree = 0;
            for (int i = 0; i < slotTrack.Length; i++) slotTrack[i] = -1;
        }

        void NextTrackStamp()
        {
            trStamp++;
            if (trStamp == int.MaxValue) { trStamp = 1; Array.Clear(trBucketStamp, 0, TableSize); }
        }

        void HashTrack(int t, float3 p)
        {
            int b = CellHash((int)math.floor(p.x / trHashCell), (int)math.floor(p.z / trHashCell));
            if (trBucketStamp[b] != trStamp) { trBucketStamp[b] = trStamp; trBucket[b] = -1; }
            trNext[t] = trBucket[b]; trBucket[b] = t;
        }

        /// <summary>Before the unit loop: hash the live tracks at last frame's centres (two cells a bucket: a 3 x 3 probe covers
        /// any join radius) and clear this frame's sums.</summary>
        void BeginTracks()
        {
            trHashCell = iconCell * 2f;
            NextTrackStamp();
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t]) continue;
                trSum[t] = 0f; trAcc[t] = 0; trHover[t] = 0;
                if (trMerge[t] < 0 && trCount[t] > 0) HashTrack(t, trLast[t]);
            }
        }

        int NearestTrack(long key, float3 p)
        {
            int bx = (int)math.floor(p.x / trHashCell), bz = (int)math.floor(p.z / trHashCell), best = -1;
            float bestD = float.MaxValue;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int b = CellHash(bx + dx, bz + dz);
                    if (trBucketStamp[b] != trStamp) continue;
                    for (int t = trBucket[b]; t >= 0; t = trNext[t])
                    {
                        if (trKey[t] != key || trMerge[t] >= 0) continue;
                        float d = D2(p, trLast[t]), r = JoinRadius(trCount[t]);
                        if (d < r * r && d < bestD) { bestD = d; best = t; }
                    }
                }
            return best;
        }

        int NewTrack(long key, byte cls, bool air, int owner, float4 team, bool hostile, bool selected, bool own, float3 p, int from)
        {
            int t;
            if (trackFree > 0) t = trFreeList[--trackFree];
            else if (trackHigh < TrackCap) t = trackHigh++;
            else return -1;
            bool parent = from >= 0 && from < trackHigh && trUsed[from];
            trUsed[t] = true; trKey[t] = key; trOwner[t] = owner; trClass[t] = cls;
            trFrame[t] = (byte)(air ? (hostile ? 3 : 2) : hostile ? 1 : 0);
            trFlags[t] = (byte)((selected ? 1 : 0) | (own ? 4 : 0));
            trFill[t] = IconFill(team.xyz);
            // a unit leaving a group starts where the group's icon is drawn and glides out (a split); a new one where it stands
            trShow[t] = parent ? trShow[from] : p;
            trOff[t] = parent ? trOff[from] : 0f;
            trSize[t] = parent ? trSize[from] : iconPx;
            trAlpha[t] = 0f;
            trLast[t] = p; trCount[t] = 1; trMerge[t] = -1; trStackPrev[t] = -1;
            trSum[t] = 0f; trAcc[t] = 0; trHover[t] = 0;
            HashTrack(t, p);
            return t;
        }

        /// <summary>One drawn unit into its icon track (map position; air units at their drawn height).</summary>
        void TrackUnit(int slot, byte cls, bool air, float x, float y, float z, int owner, float4 team, bool hostile, bool selected, bool hovered, bool own)
        {
            if (slot >= slotTrack.Length)
            {
                int old = slotTrack.Length;
                Array.Resize(ref slotTrack, Math.Max(slot + 1, Math.Max(256, old * 2)));
                for (int i = old; i < slotTrack.Length; i++) slotTrack[i] = -1;
            }
            long key = TrackKey(owner, cls, selected);
            var p = new float3(x, y, z);
            int prev = slotTrack[slot], c = -1;
            bool prevOk = prev >= 0 && prev < trackHigh && trUsed[prev];
            if (prevOk && trKey[prev] == key && trMerge[prev] < 0)
            {
                float r = KeepRadius(trCount[prev]);
                if (D2(p, trLast[prev]) < r * r) c = prev;   // hysteresis: it stays until well clear of its group
            }
            if (c < 0) c = NearestTrack(key, p);
            if (c < 0) c = NewTrack(key, cls, air, owner, team, hostile, selected, own, p, prevOk ? prev : -1);
            if (c < 0) return;
            slotTrack[slot] = c;
            trSum[c] += p; trAcc[c]++;
            if (hovered) trHover[c] = 2;
        }

        const int RowMax = 6;
        bool SameRow(int a, int b) => trOwner[a] == trOwner[b] && (trFlags[a] & 1) == (trFlags[b] & 1);

        /// <summary>The nearest row anchor (hashed this frame) of t's owner and selection within r that has room, or -1.</summary>
        int NearestAnchor(int t, float r)
        {
            int bx = (int)math.floor(trLast[t].x / trHashCell), bz = (int)math.floor(trLast[t].z / trHashCell), best = -1;
            float bestD = r * r;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int b = CellHash(bx + dx, bz + dz);
                    if (trBucketStamp[b] != trStamp) continue;
                    for (int o = trBucket[b]; o >= 0; o = trNext[o])
                    {
                        if (o == t || !SameRow(t, o) || stMembers[o] >= RowMax) continue;
                        float d = D2(trLast[t], trLast[o]);
                        if (d < bestD) { bestD = d; best = o; }
                    }
                }
            return best;
        }

        /// <summary>After the unit loop: centres, merges, rows, easing, then the icons and their count labels.</summary>
        void EndTracks()
        {
            float dt = Mathf.Min(.1f, Time.unscaledDeltaTime);
            float ease = 1f - Mathf.Exp(-dt * 11f), fade = dt / .18f;
            // 1. this frame's centres and counts
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t]) continue;
                if (trAcc[t] > 0) { trLast[t] = trSum[t] / trAcc[t]; trCount[t] = trAcc[t]; trFlags[t] = (byte)((trFlags[t] & ~2) | trHover[t]); }
                else trCount[t] = 0;
            }
            // 2. merges: two live tracks of one owner, class and selection closer than .85 cell become one; the smaller glides in
            NextTrackStamp();
            trHashCell = iconCell * 2f;
            for (int t = 0; t < trackHigh; t++) if (trUsed[t] && trCount[t] > 0) HashTrack(t, trLast[t]);
            float mergeD = .85f * iconCell;
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t] || trCount[t] == 0) continue;
                int bx = (int)math.floor(trLast[t].x / trHashCell), bz = (int)math.floor(trLast[t].z / trHashCell);
                for (int dz = -1; dz <= 1 && trCount[t] > 0; dz++)
                    for (int dx = -1; dx <= 1 && trCount[t] > 0; dx++)
                    {
                        int b = CellHash(bx + dx, bz + dz);
                        if (trBucketStamp[b] != trStamp) continue;
                        for (int o = trBucket[b]; o >= 0; o = trNext[o])
                        {
                            if (o == t || trCount[o] == 0 || trKey[o] != trKey[t] || D2(trLast[t], trLast[o]) > mergeD * mergeD) continue;
                            bool tKeeps = trCount[t] > trCount[o] || trCount[t] == trCount[o] && t < o;
                            int keep = tKeeps ? t : o, gone = tKeeps ? o : t;
                            int nk = trCount[keep], ng = trCount[gone];
                            trLast[keep] = (trLast[keep] * nk + trLast[gone] * ng) / (nk + ng);
                            trCount[keep] = nk + ng; trFlags[keep] |= (byte)(trFlags[gone] & 2);
                            trCount[gone] = 0; trMerge[gone] = keep;
                            if (gone == t) break;
                        }
                    }
            }
            // 3. a track that lost its units glides into the nearest live one of its kind (absorbed), else fades where it is
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t] || trCount[t] > 0) continue;
                int m = trMerge[t];
                if (m >= 0 && (!trUsed[m] || trCount[m] == 0)) m = -1;
                if (m < 0)
                {
                    float best = KeepRadius(1) * KeepRadius(1) * 2.25f;
                    for (int o = 0; o < trackHigh; o++)
                    {
                        if (!trUsed[o] || trCount[o] == 0 || trKey[o] != trKey[t]) continue;
                        float d = D2(trShow[t], trLast[o]);
                        if (d < best) { best = d; m = o; }
                    }
                }
                trMerge[t] = m;
            }
            // 4. rows: one owner's live groups (same selection) standing together, each row held by an anchor track. Last
            // frame's anchors stay anchors (unless one now stands on an older one); the rest join last frame's anchor while
            // within the keep distance, else the nearest anchor within the join distance, else anchor a row of their own.
            // No chaining, at most RowMax a row, so a battle line never collapses into one long row.
            float rowJoin = iconCell * 2.2f, rowKeep = iconCell * 2.9f;
            NextTrackStamp();
            trHashCell = rowKeep;
            for (int t = 0; t < trackHigh; t++) { trRoot[t] = -1; stMembers[t] = 0; }
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t] || trCount[t] == 0 || trStackPrev[t] != t) continue;
                int near = NearestAnchor(t, rowJoin * .6f);
                if (near >= 0) continue;
                trRoot[t] = t; stMembers[t] = 1; HashTrack(t, trLast[t]);
            }
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t] || trCount[t] == 0 || trRoot[t] >= 0) continue;
                int r = trStackPrev[t];
                if (!(r >= 0 && r < trackHigh && trRoot[r] == r && stMembers[r] < RowMax && SameRow(t, r) && D2(trLast[t], trLast[r]) < rowKeep * rowKeep))
                    r = NearestAnchor(t, rowJoin);
                if (r >= 0) { trRoot[t] = r; stMembers[r]++; }
                else { trRoot[t] = t; stMembers[t] = 1; HashTrack(t, trLast[t]); }
            }
            for (int t = 0; t < trackHigh; t++) { stN[t] = 0; stSum[t] = 0f; stHead[t] = -1; }
            for (int t = trackHigh - 1; t >= 0; t--)
            {
                if (!trUsed[t] || trCount[t] == 0) continue;
                int r = trRoot[t];
                stSum[r] += trLast[t] * trCount[t]; stN[r] += trCount[t];
                trMember[t] = stHead[r]; stHead[r] = t;
            }
            float step = iconPx * 1.32f;
            for (int r = 0; r < trackHigh; r++)
            {
                if (stMembers[r] == 0 || trRoot[r] != r) continue;
                if (stMembers[r] == 1) { trAim[r] = trLast[r]; trOffAim[r] = 0f; trStackPrev[r] = r; continue; }
                // members ordered by class, then track (insertion sort: a row is a handful of classes)
                int m = 0;
                for (int t = stHead[r]; t >= 0 && m < rowScratch.Length; t = trMember[t])
                {
                    int k = m++;
                    while (k > 0 && (trClass[rowScratch[k - 1]] > trClass[t] || trClass[rowScratch[k - 1]] == trClass[t] && rowScratch[k - 1] > t)) { rowScratch[k] = rowScratch[k - 1]; k--; }
                    rowScratch[k] = t;
                }
                var centre = stSum[r] / stN[r];
                for (int k = 0; k < m; k++)
                {
                    int t = rowScratch[k];
                    trAim[t] = centre; trOffAim[t] = new float2((k - (m - 1) * .5f) * step, 0f); trStackPrev[t] = r;
                }
            }
            // 5. ease toward the targets, fade, draw (in track order: stable while a track lives)
            bool labelsOk = iconAlpha >= .5f;
            float far = 8f * iconCell;
            for (int t = 0; t < trackHigh; t++)
            {
                if (!trUsed[t]) continue;
                bool alive = trCount[t] > 0;
                if (!alive)
                {
                    int m = trMerge[t];
                    trAim[t] = m >= 0 ? trShow[m] : trShow[t];
                    trOffAim[t] = m >= 0 ? trOff[m] : trOff[t];
                    trStackPrev[t] = -1;
                }
                if (D2(trShow[t], trAim[t]) > far * far) trShow[t] = trAim[t];   // a wrap of the map or a long jump: no slide across the map
                else trShow[t] = math.lerp(trShow[t], trAim[t], ease);
                trOff[t] = math.lerp(trOff[t], trOffAim[t], ease);
                float sizeAim = alive ? iconPx * Mathf.Min(1.4f, 1f + .09f * Mathf.Log(trCount[t], 2f)) : trSize[t];
                trSize[t] = Mathf.Lerp(trSize[t] > 0f ? trSize[t] : sizeAim, sizeAim, ease);
                trAlpha[t] = Mathf.MoveTowards(trAlpha[t], alive ? 1f : 0f, fade);
                if (!alive && trAlpha[t] <= 0f)
                {
                    trUsed[t] = false;
                    if (trackFree < TrackCap) trFreeList[trackFree++] = t;
                    continue;
                }
                if (icons.Count >= IconCapacity) continue;
                float a = iconAlpha * trAlpha[t];
                var w = MapSpace.W(trShow[t]);
                icons.Add(new InstanceData
                {
                    Row0 = new float4(w, trSize[t]),
                    Row1 = new float4(trClass[t], trFrame[t], a, trFlags[t]),
                    Row2 = new float4(trOff[t], 0, 0),
                    Color = new float4(trFill[t], 0),
                });
                if (labelsOk && alive && trCount[t] >= 2 && trAlpha[t] >= .5f)
                    Badges.Add(new Badge { MapPos = trShow[t], Count = trCount[t], Category = trClass[t], Owner = trOwner[t], Px = trSize[t], Offset = trOff[t] });
            }
            // the free list hands back low indices first next time only by chance; trim the high-water mark when the top is free
            while (trackHigh > 0 && !trUsed[trackHigh - 1]) trackHigh--;
            if (trackFree > 0)
            {
                int w = 0;
                for (int i = 0; i < trackFree; i++) if (trFreeList[i] < trackHigh) trFreeList[w++] = trFreeList[i];
                trackFree = w;
            }
        }
    }
}
