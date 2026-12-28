using System;
using System.Collections.Generic;
using SE.Runtime.Social;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Who plays with whom (fb/titlescreen 2026-12-24, user: "too hard to tell who will be on what team, especially when
    /// switching to the Mire game mode"). The setup pages and the lobby show every seat inside a card for its side: the
    /// team's colour down the edge, its name ("Team 2 · Red"), "your team" on yours. In the Blight's co-op modes
    /// (everything but Versus, where the server puts every seat on one side: sim/actionGame.js) there is one card, "Your
    /// squad · allied against the Mire", facing a card for the Mire itself. Each card has its own "+ Add AI"; an AI row
    /// has "Move ›" to the other team and ✕ to remove it. The format follows the cards (a third AI on one side makes
    /// it 3v3 with an empty seat on the other), so nothing has to be worked out from a format picker.
    /// </summary>
    public sealed partial class MainMenuView
    {
        static readonly string[] TeamNames = { "Blue", "Red", "Gold", "Green", "Violet", "Teal" };
        static string TeamName(int team) => TeamNames[((team % TeamNames.Length) + TeamNames.Length) % TeamNames.Length];
        /// <summary>The squad's colour against the Mire (ember brass) and the Mire's own (rot green).</summary>
        static readonly Color SquadColor = new Color(.93f, .55f, .24f), MireColor = new Color(.45f, .62f, .30f);
        // mire2: a player count, 1 to 8 (the user: "it should just be amount of player selections"); ids are the server formats
        static readonly (string id, string label)[] SquadOptions = { ("1v1", "1"), ("2v2", "2"), ("3v3", "3"), ("4v4", "4"), ("ffa5", "5"), ("ffa6", "6"), ("ffa7", "7"), ("ffa8", "8") };

        VisualElement skirmishSquadRow;
        Segmented skirmishSquadSeg;

        /// <summary>The Blight's co-op modes put every seat on one side (Versus keeps the teams).</summary>
        static bool BlightCoop(string objective, MatchRulesOptions rules) => objective == "horde" && (rules?.BlightMode ?? "survival") != "versus";
        bool SkirmishCoop => BlightCoop(skirmish.Objective, skirmish.Rules);

        /// <summary>The server's squad size against the Blight (matches.js hordeSeats): the team size, or an FFA's count; 1 to 8.</summary>
        static int SquadOf(string format)
        {
            int ts = MapPreview.TeamSizeOf(format), seats = MapPreview.Seats(format);
            return Mathf.Clamp(ts > 1 ? ts : seats > 2 ? seats : 1, 1, 8);
        }
        /// <summary>The Blight's co-op drops the seats past the squad (server): left out of the map preview too.</summary>
        ulong SquadSpareMask()
        {
            if (!SkirmishCoop) return 0;
            int squad = SquadOf(SkirmishFormat), seats = MapPreview.Seats(SkirmishFormat);
            ulong mask = 0;
            for (int s = squad; s < seats && s < 63; s++) mask |= 1UL << s;
            return mask;
        }
        static string SquadFormat(int squad) => squad <= 1 ? "1v1" : squad <= 4 ? $"{squad}v{squad}" : $"ffa{Mathf.Min(8, squad)}";

        /// <summary>A side's card: the colour down its edge and as a swatch, its name and a short tag ("your team").</summary>
        static VisualElement TeamCard(VisualElement parent, Color color, string title, string tag, string cls = null)
        {
            var card = Box("se-team-card" + (cls != null ? " " + cls : ""), parent);
            card.style.borderLeftColor = color;
            var head = Box("se-team-card-head", card);
            Box("se-team-card-swatch", head).style.backgroundColor = color;
            Line(title, "se-team-card-title", head);
            if (!string.IsNullOrEmpty(tag)) Line(tag, "se-team-card-tag", head);
            Box("se-menu-spacer", head);
            return card;
        }

        static VisualElement CardHead(VisualElement card) => card.Q(className: "se-team-card-head");

        /// <summary>The "vs" between two cards, and the Mire's card (its mode and difficulty, and what co-op means).</summary>
        VisualElement MireCard(VisualElement parent, MatchRulesOptions rules, string note)
        {
            Line("against", "se-team-vs", parent);
            var card = TeamCard(parent, MireColor, ModeNames.Enemy, OptionLabel(BlightModeOptions, rules?.BlightMode ?? "survival") + " · " + OptionLabel(BlightDifficultyOptions, rules?.BlightDifficulty ?? "veteran"), "se-team-card--mire");
            Line(note, "se-team-card-note", card);
            return card;
        }

        // ------------------------------------------------------------------ setup pages (New Skirmish, Blight, Watch AI)
        void FillSkirmishAis()
        {
            if (skirmishAiList == null) return;
            UiKit.EnterAdded(skirmishAiList, skirmishAiList.childCount);   // added seats ease in
            skirmishAiList.Clear();
            string format = SkirmishFormat;
            bool coop = SkirmishCoop;
            if (skirmishFormatSeg != null) skirmishFormatSeg.style.display = coop ? DisplayStyle.None : DisplayStyle.Flex;
            if (skirmishSquadRow != null) skirmishSquadRow.style.display = coop ? DisplayStyle.Flex : DisplayStyle.None;
            if (skirmishSquadSeg != null) skirmishSquadSeg.Value = SquadFormat(SquadOf(format));
            if (coop) FillSquad(format);
            else if (format.StartsWith("ffa", StringComparison.Ordinal)) FillFreeForAll(format);
            else FillTeams(format);
            // a custom map: which team starts on which base (MainMenu.Builder.cs, MAP_BUILDER_TEAMS.md)
            if (!SkirmishRandom || skirmish.Map != "custom" || skirmishSketch == null) return;
            BaseOwnerRows(skirmishAiList, skirmishSketch, MapPreview.Seats(format), MapPreview.TeamSizeOf(format), SkirmishClosedMask(), format.StartsWith("ffa", StringComparison.Ordinal), true,
                next => { skirmishSketch = next; skirmishCustom = next.ToEntry(); SyncSkirmish(); });
        }

        /// <summary>Your row: your colour, name and income.</summary>
        void YouRow(VisualElement parent, Color color)
        {
            var you = Box("se-ai-row se-ai-row--you", parent);
            Box("se-team-dot", you).style.backgroundColor = color;
            Line("You", "se-ai-row-name", you);
            Line(string.IsNullOrEmpty(game.PlayerName) ? "Commander" : game.PlayerName, "se-ai-row-tag", you);
            IncomeControl(you, skirmish.PlayerIncome, true, v => skirmish.PlayerIncome = v);   // Ticket 4
        }

        /// <summary>An AI row: its name, personality, income, and (optional) Move › and ✕.</summary>
        void AiRow(VisualElement parent, AiSeatOption ai, string who, Color color, Action move, string moveTip, Action remove, string removeTip)
        {
            var row = Box("se-ai-row", parent);
            Box("se-team-dot", row).style.backgroundColor = color;
            Line(who, "se-ai-row-name", row);
            ai.Difficulty = "adaptive";
            Cycle(PersonalityIds, PersonalityNames, ai.Personality, v => ai.Personality = v, row, "Personality: Warlord attacks early, Merchant builds an economy, Builder fortifies");
            IncomeControl(row, ai.Income, true, v => ai.Income = v);   // Ticket 4
            if (move != null) SmallButton("Move ›", move, row, moveTip).AddToClassList("se-team-move");
            var x = UiKit.IconButton("close", remove ?? (() => { }), remove != null ? removeTip : removeTip ?? "Every side needs at least one player", row, 26);
            x.AddToClassList("se-lobby-icon");
            x.SetEnabled(remove != null);
        }

        static Button AddButton(VisualElement parent, string text, Action click, string tip)
        {
            var b = UiKit.Button(text, click, parent, "plus", "se-team-add");
            b.tooltip = tip;
            return b;
        }

        // ---- the Blight's co-op: one squad, all allied, against the Mire
        void FillSquad(string format)
        {
            int squad = SquadOf(format);
            int allies = watching ? squad : squad - 1;
            var card = TeamCard(skirmishAiList, SquadColor, watching ? "The squad" : "Your squad", "allied against " + ModeNames.EnemyLower, "se-team-card--squad");
            if (!watching) YouRow(card, SquadColor);
            for (int i = 0; i < allies && i < skirmish.Ais.Count; i++)
            {
                var ai = skirmish.Ais[i];
                ai.Closed = false;
                int index = i;
                bool canRemove = squad > 1;
                AiRow(card, ai, watching ? $"AI commander {i + 1}" : "AI ally", SquadColor, null, null,
                    canRemove ? () => { skirmish.Ais.RemoveAt(index); SetSkirmishFormat(SquadFormat(squad - 1)); } : null,
                    canRemove ? "Take this AI out of the squad" : "The squad needs at least one commander");
            }
            foreach (var ai in skirmish.Ais) ai.Closed = false;   // the server keeps the first seats of the squad and drops the rest
            if (squad < 8)
                AddButton(card, watching ? "Add an AI commander" : "Add an AI ally", () => SetSkirmishFormat(SquadFormat(squad + 1)),
                    "Another AI base beside yours, on your side (up to eight in a squad)");
            MireCard(skirmishAiList, skirmish.Rules, squad == 1 && !watching ? "You alone against every wave. Add an AI ally to share the walls."
                : "Every seat above fights on one side. " + ModeNames.Enemy + " is the only enemy.");
            if (skirmishSides != null)
                skirmishSides.text = squad == 1 ? (watching ? "One AI commander against " + ModeNames.EnemyLower : "Solo against " + ModeNames.EnemyLower)
                    : $"{squad} commanders allied against {ModeNames.EnemyLower}" + (watching ? "" : $" · you and {allies} AI {(allies == 1 ? "ally" : "allies")}");
        }

        // ---- two teams
        List<List<AiSeatOption>> TeamLists(int ts)
        {
            var lists = new List<List<AiSeatOption>> { new List<AiSeatOption>(), new List<AiSeatOption>() };
            for (int i = 0; i < skirmish.Ais.Count; i++)
            {
                if (skirmish.Ais[i].Closed) continue;
                int team = Mathf.Clamp((i + SeatBase) / ts, 0, 1);
                lists[team].Add(skirmish.Ais[i]);
            }
            return lists;
        }

        int Members(List<List<AiSeatOption>> lists, int team) => lists[team].Count + (!watching && team == 0 ? 1 : 0);

        /// <summary>Two teams as listed: the format becomes the larger side's size, the smaller side gets empty seats.</summary>
        bool ApplyTeams(List<List<AiSeatOption>> lists)
        {
            if (Members(lists, 0) < 1 || Members(lists, 1) < 1) { SetStatus(watching ? "Each team needs at least one AI nation" : "Each team needs at least one player"); return false; }
            int size = Mathf.Max(Members(lists, 0), Members(lists, 1));
            if (size > 4) { SetStatus("A team holds at most four players"); return false; }
            var seats = new List<AiSeatOption>();
            for (int t = 0; t < 2; t++)
            {
                int humans = !watching && t == 0 ? 1 : 0;
                for (int k = 0; k < size - humans; k++)
                    seats.Add(k < lists[t].Count ? lists[t][k] : new AiSeatOption { Difficulty = "adaptive", Personality = "random", Closed = true });
            }
            skirmish.Ais.Clear();
            skirmish.Ais.AddRange(seats);
            SetSkirmishFormat($"{size}v{size}");
            return true;
        }

        void FillTeams(string format)
        {
            int ts = Mathf.Max(1, MapPreview.TeamSizeOf(format));
            bool versus = skirmish.Objective == "horde";   // Blight Versus: the teams each hold out against the same Mire
            var perTeam = new int[2];
            for (int t = 0; t < 2; t++)
            {
                int team = t;
                Color color = MapPreview.TeamColor(t);
                string tag = !watching && t == 0 ? "your team" : null;
                var card = TeamCard(skirmishAiList, color, $"Team {t + 1} · {TeamName(t)}", tag, !watching && t == 0 ? "se-team-card--yours" : null);
                for (int seat = t * ts; seat < (t + 1) * ts; seat++)
                {
                    if (!watching && seat == 0) { YouRow(card, color); perTeam[0]++; continue; }
                    int i = seat - SeatBase;
                    if (i < 0 || i >= skirmish.Ais.Count) continue;
                    var ai = skirmish.Ais[i];
                    if (ai.Closed)
                    {
                        var empty = Box("se-ai-row se-ai-row--closed", card);
                        Box("se-team-dot se-team-dot--empty", empty);
                        Line("Empty seat (uneven sides)", "se-ai-row-name se-ai-row-name--closed", empty);
                        SmallButton("+ AI", () => { ai.Closed = false; SyncSkirmish(); }, empty, "Put an AI in this seat");
                        continue;
                    }
                    perTeam[t]++;
                    string who = watching ? $"AI nation {seat + 1}" : t == 0 ? "AI ally" : "AI rival";
                    AiRow(card, ai, who, color,
                        () => { var l = TeamLists(ts); l[team].Remove(ai); l[1 - team].Add(ai); ApplyTeams(l); },
                        $"Move this AI to Team {2 - t} · {TeamName(1 - t)}",
                        () => { var l = TeamLists(ts); l[team].Remove(ai); ApplyTeams(l); },
                        "Remove this AI (the format shrinks, or its seat is left empty)");
                }
                var lists = TeamLists(ts);
                if (Members(lists, t) < 4)
                    AddButton(card, "Add AI", () => { var l = TeamLists(ts); l[team].Add(new AiSeatOption { Difficulty = "adaptive", Personality = "random" }); ApplyTeams(l); },
                        $"Another AI on Team {t + 1} (up to four a side)");
                if (versus) Line("Holds its own walls against " + ModeNames.EnemyLower, "se-team-card-note", card);
                if (t == 0) Line("vs", "se-team-vs", skirmishAiList);
            }
            if (skirmishSides != null)
                skirmishSides.text = (watching ? $"{perTeam[0]} v {perTeam[1]} AI nations" : $"{perTeam[0]} v {perTeam[1]} · Team 1 is yours") +
                    (versus ? " · both teams against " + ModeNames.EnemyLower + ", and its spite against each other" : "") + MapStartsNote(format);
        }

        // ---- free for all: every nation for itself
        void FillFreeForAll(string format)
        {
            int n = Mathf.Max(3, MapPreview.Seats(format));
            var card = TeamCard(skirmishAiList, new Color(.86f, .84f, .78f), "Free for all", "every nation for itself", "se-team-card--ffa");
            if (!watching) YouRow(card, MapPreview.TeamColor(0));
            var open = new List<AiSeatOption>();
            foreach (var ai in skirmish.Ais) if (!ai.Closed) open.Add(ai);
            int players = open.Count + (watching ? 0 : 1);
            for (int i = 0; i < open.Count; i++)
            {
                var ai = open[i];
                int seat = i + SeatBase;
                AiRow(card, ai, $"Player {seat + 1} · {TeamName(seat)}", MapPreview.TeamColor(seat), null, null,
                    () =>
                    {
                        skirmish.Ais.Remove(ai);
                        skirmish.Ais.RemoveAll(a => a.Closed);
                        int left = players - 1;
                        SetSkirmishFormat(left >= 3 ? "ffa" + left : "1v1");
                    }, "Remove this AI (one player fewer)");
            }
            if (players < 8)
                AddButton(card, "Add AI player", () =>
                {
                    skirmish.Ais.RemoveAll(a => a.Closed);
                    skirmish.Ais.Add(new AiSeatOption { Difficulty = "adaptive", Personality = "random" });
                    SetSkirmishFormat("ffa" + (players + 1));
                }, "Another AI nation in the free for all (up to eight players)");
            if (skirmishSides != null) skirmishSides.text = $"Free for all · {players} {(watching ? "AI nations" : "players")}" + MapStartsNote(format);
        }

        string MapStartsNote(string format) =>
            !SkirmishRandom && FindMap(skirmish.Map) is MapCatalogEntry sm && sm.Players > MapPreview.Seats(format) ? $" · {sm.Name} has {sm.Players} starts; the spare ones stay neutral" : "";

        // ------------------------------------------------------------------ lobby: the room's seats by side
        /// <summary>The lobby's seats: one squad card in the Blight's co-op, otherwise a card per team (or the FFA's players).</summary>
        void FillLobbySeats(MatchRoom r, bool random, int[] perTeam, ref ulong closedMask)
        {
            int teamSize = Mathf.Max(1, r.TeamSize);
            int teams = perTeam.Length;
            var rules = MatchRulesOptions.FromJson(r.Rules);
            bool coop = BlightCoop(r.Objective, rules);
            int myTeam = r.You >= 0 && r.You < r.Seats.Count ? r.Seats[r.You].Team : -1;
            if (coop)
            {
                var card = TeamCard(lobbySeats, SquadColor, "The squad", "everyone allied against " + ModeNames.EnemyLower, "se-team-card--squad");
                for (int i = 0; i < r.Seats.Count; i++)
                {
                    if (!r.Seats[i].Closed) perTeam[0]++;
                    else if (i < 63) closedMask |= 1UL << i;
                    SeatRow(r, i, card, random, true);
                }
                MireCard(lobbySeats, rules, "Every seat fights on one side; " + ModeNames.EnemyLower + " is the only enemy. Teams do not matter in this mode.");
                return;
            }
            bool ffa = teamSize == 1 && teams > 2;
            for (int t = 0; t < teams; t++)
            {
                Color color = MapPreview.TeamColor(t);
                var team = TeamCard(lobbySeats, color, (ffa ? "Player " : "Team ") + (t + 1) + " · " + TeamName(t), t == myTeam ? (ffa ? "you" : "your team") : null,
                    "se-lobby-team" + (t == myTeam ? " se-team-card--yours" : ""));
                var head = CardHead(team);
                if (t != myTeam && myTeam >= 0 && HasFreeSeat(r, t))
                {
                    int target = t;
                    SmallButton(ffa ? "Take seat" : "Join team", () => game.SendLobby(LobbyMessages.Team(target)), head, ffa ? "Move to this seat" : $"Move to Team {t + 1} · {TeamName(t)}");
                }
                for (int i = t * teamSize; i < Mathf.Min(r.Seats.Count, (t + 1) * teamSize); i++)
                {
                    if (!r.Seats[i].Closed) perTeam[t]++;
                    else if (i < 63) closedMask |= 1UL << i;
                    SeatRow(r, i, team, random);
                }
                if (r.Objective == "horde") Line("Holds its own walls against " + ModeNames.EnemyLower, "se-team-card-note", team);
                if (!ffa && t + 1 < teams) Line("vs", "se-team-vs", lobbySeats);
            }
        }
    }
}
