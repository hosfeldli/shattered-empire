using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.Session
{
    /// <summary>
    /// Power-user controls added in the UI pass of 2026-12-12 (keys in InputFacade, read by Hud.Navigation.cs and ControlGroups):
    /// camera bookmarks (four saved views per match: position, zoom and turn) and Ctrl+Shift+number, which adds the selection to a
    /// control group instead of replacing it. Presentation and controls only: the group roster goes to the server with the same
    /// 'group' command as Ctrl+number.
    /// </summary>
    public sealed partial class Commander
    {
        struct Bookmark { public Vector3 Focus; public float Distance, Yaw; public bool Set; }
        readonly Bookmark[] bookmarks = new Bookmark[4];
        object bookmarkMatch;

        /// <summary>Bookmarks belong to one match: a new welcome (match, map) clears them.</summary>
        void BookmarksForThisMatch()
        {
            if (ReferenceEquals(bookmarkMatch, session.Welcome)) return;
            bookmarkMatch = session.Welcome;
            for (int i = 0; i < bookmarks.Length; i++) bookmarks[i] = default;
        }

        /// <summary>Saves the current view as bookmark <paramref name="slot"/> (0-3).</summary>
        public void SaveBookmark(int slot)
        {
            if (slot < 0 || slot >= bookmarks.Length) return;
            BookmarksForThisMatch();
            bookmarks[slot] = new Bookmark { Focus = cam.Focus, Distance = cam.TargetDistance, Yaw = cam.Yaw, Set = true };
        }

        /// <summary>Cuts straight to bookmark <paramref name="slot"/> (no glide: power users chain them); Backspace returns. False when empty.</summary>
        public bool RecallBookmark(int slot)
        {
            if (slot < 0 || slot >= bookmarks.Length) return false;
            BookmarksForThisMatch();
            var b = bookmarks[slot];
            if (!b.Set) return false;
            cam.JumpTo(b.Focus, b.Distance);   // remembered for Backspace (back to previous view)
            cam.FollowTarget = null;
            cam.Focus = b.Focus; cam.Distance = b.Distance; cam.Yaw = b.Yaw;   // and arrive at once
            return true;
        }

        /// <summary>Ctrl+Shift+number: add the selected units to control group k (1-9), keeping its members.</summary>
        public void AddToGroup(int k)
        {
            if (k < 1 || k > 9) return;
            if (units.Selected.Count == 0) { Say($"Select units to add to group {k}", false, Time.unscaledTime); return; }
            if (!groups.TryGetValue(k, out var g)) groups[k] = g = new HashSet<int>();
            g.RemoveWhere(id => !session.Units.SlotOf.ContainsKey(id));
            int before = g.Count;
            foreach (var id in units.Selected) g.Add(id);
            if (session.ActionRts && !session.Spectator)
                session.Net?.Command(new JObject { ["c"] = "group", ["group"] = k, ["units"] = new JArray(new List<int>(g).ToArray()) });
            Say($"Group {k}: +{g.Count - before} · {g.Count} units", true, Time.unscaledTime);
        }
    }
}
