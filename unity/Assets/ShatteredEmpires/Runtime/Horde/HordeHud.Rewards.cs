using System;
using SE.Runtime.Input;
using SE.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;
using G = SE.Runtime.Horde.HordeGlyphs;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// BREATHER REWARDS (blightally 2026-12-22; server hordeRewards.js, docs/blight/DESIGN.md §10): a compact card picker
    /// under the wave panel while the breather's offer is open. Three cards (the server's title and detail line, a glyph
    /// by kind, the key 1 / 2 / 3); a click or the number key sends blightPick { i } and the chosen card stays lit for a
    /// moment. The server validates and applies the pick; an offer left open is chosen for you when the wave starts.
    /// While the cards wait for a choice the number keys are theirs (control groups resume once chosen).
    /// Cost: rebuilt only when the offer changes (HordeState.RewardRevision); per frame three key reads.
    /// </summary>
    public sealed partial class HordeHud
    {
        /// <summary>The viewer's seat (its own offer is shown); -1 for a spectator.</summary>
        public int MyCiv = -1;
        /// <summary>Sends the pick (GameBootstrap: the blightPick command).</summary>
        public Action<int> PickReward;
        /// <summary>True while an offer waits for this viewer's choice: the number keys pick (Hud.Base suppresses control groups).</summary>
        public static bool CapturesDigits { get; private set; }

        VisualElement rewardBox;
        Label rewardHead, rewardHint;
        readonly VisualElement[] rewardCards = new VisualElement[3];
        readonly Label[] rewardKey = new Label[3], rewardTitle = new Label[3], rewardDetail = new Label[3];
        readonly HordeGlyph[] rewardGlyph = new HordeGlyph[3];
        int rewardRev = -1, rewardShownCiv = -2, rewardSent = -1, rewardSentWave = -1;
        float rewardPickedAt = -100f;
        bool rewardShown;

        void BuildRewards()
        {
            rewardBox = El("se-blight-reward", root);
            var head = El("se-blight-reward-head", rewardBox);
            rewardHead = Txt("se-blight-reward-kicker", head);
            rewardHint = Txt("se-blight-reward-hint", head);
            var row = El("se-blight-reward-row", rewardBox);
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var card = El("se-blight-reward-card", row);
                card.pickingMode = PickingMode.Position;
                card.RegisterCallback<ClickEvent>(_ => ChooseReward(index));
                var top = El("se-blight-reward-top", card);
                rewardKey[i] = Txt("se-blight-reward-key", top);
                rewardKey[i].text = (i + 1).ToString();
                rewardGlyph[i] = new HordeGlyph(G.Kind.Trophy, G.Rot, "se-blight-reward-glyph");
                top.Add(rewardGlyph[i]);
                rewardTitle[i] = Txt("se-blight-reward-title", top);
                rewardDetail[i] = Txt("se-blight-reward-detail", card);
                rewardCards[i] = card;
            }
            UiKit.Fx(rewardBox, "se-fx--pop");   // hidden until an offer opens (UiKit.Show / Hide fade it)
        }

        static (G.Kind, Color) RewardGlyph(int kind) => kind switch
        {
            HordeState.RewardSquad => (G.Kind.Mass, G.Bone),
            HordeState.RewardArmour => (G.Kind.Mass, G.Amber),
            HordeState.RewardWorks => (G.Kind.Gate, G.Amber),
            HordeState.RewardUpgrade => (G.Kind.Trophy, G.Rot),
            HordeState.RewardBarrage => (G.Kind.Warn, G.Ember),
            _ => (G.Kind.Hive, G.Rot),
        };

        void ChooseReward(int i)
        {
            if (lastOffer == null || lastOffer.Picked >= 0 || rewardSentWave == lastOffer.Wave || i < 0 || i >= lastOffer.Count) return;
            rewardSent = i; rewardSentWave = lastOffer.Wave; rewardPickedAt = Time.unscaledTime;
            PickReward?.Invoke(i);
            ShowRewardState(lastOffer);
        }

        /// <summary>Capture hook (GameBootstrap.FeedbackShots, group reward): the choice a click or number key makes.</summary>
        public void DevChooseReward(int i) => ChooseReward(i);

        HordeState.RewardOffer lastOffer;

        /// <summary>Per frame from Update: the picker for this viewer's open offer (and a moment after the choice).</summary>
        void UpdateRewards(HordeState s, float time)
        {
            if (rewardBox == null) BuildRewards();
            var offer = MyCiv >= 0 && s.Phase != HordeState.Wave && s.Phase != HordeState.Over ? s.RewardFor(MyCiv) : null;
            // a pick the server reports that this client did not send (made elsewhere, or before a reconnect): shown briefly
            if (offer != null && offer.Picked >= 0 && rewardSentWave != offer.Wave) { rewardSentWave = offer.Wave; rewardSent = offer.Picked; rewardPickedAt = Time.unscaledTime; }
            bool chosen = offer != null && (offer.Picked >= 0 || rewardSentWave == offer.Wave);
            bool open = offer != null && (!chosen || Time.unscaledTime - rewardPickedAt < 2.6f);
            CapturesDigits = offer != null && !chosen;
            if (!open)
            {
                if (rewardShown) { rewardShown = false; UiKit.Hide(rewardBox); }
                lastOffer = offer;
                return;
            }
            if (s.RewardRevision != rewardRev || rewardShownCiv != MyCiv || !ReferenceEquals(offer, lastOffer))
            {
                rewardRev = s.RewardRevision; rewardShownCiv = MyCiv; lastOffer = offer;
                for (int i = 0; i < 3; i++)
                {
                    bool has = i < offer.Count;
                    rewardCards[i].style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
                    if (!has) continue;
                    var o = offer.Options[i];
                    rewardTitle[i].text = o.Title.ToUpperInvariant();
                    rewardDetail[i].text = o.Detail;
                    var (k, c) = RewardGlyph(o.Kind);
                    rewardGlyph[i].Set(k, c);
                }
                ShowRewardState(offer);
            }
            if (!rewardShown) { rewardShown = true; UiKit.Show(rewardBox); }
            // under the wave panel
            float top = panel.worldBound.yMax - root.worldBound.yMin + 8f;
            if (!float.IsNaN(top) && Mathf.Abs(rewardBox.style.top.value.value - top) > .5f) rewardBox.style.top = top;
            if (!chosen && !InputFacade.Ctrl && !InputFacade.Shift && !InputFacade.Alt)
                for (int d = 1; d <= 3; d++)
                    if (InputFacade.Pressed(KeyCode.Alpha0 + d) || InputFacade.Pressed(KeyCode.Keypad0 + d)) { ChooseReward(d - 1); break; }
            if (!chosen && s.Countdown >= 0) rewardHint.text = s.Countdown > 0 && s.Countdown <= HeldAfter ? $"PRESS 1 · 2 · 3   ·   {Clock(s.Countdown)}" : "PRESS 1 · 2 · 3";
        }

        void ShowRewardState(HordeState.RewardOffer offer)
        {
            int picked = offer.Picked >= 0 ? offer.Picked : rewardSentWave == offer.Wave ? rewardSent : -1;
            rewardHead.text = picked >= 0 ? "REWARD CHOSEN" : "BREATHER REWARD · CHOOSE ONE";
            if (picked >= 0) rewardHint.text = offer.Picked >= 0 ? "ON ITS WAY" : "SENDING…";
            rewardBox.EnableInClassList("se-blight-reward--chosen", picked >= 0);
            for (int i = 0; i < 3; i++)
            {
                rewardCards[i].EnableInClassList("se-blight-reward-card--picked", picked == i);
                rewardCards[i].EnableInClassList("se-blight-reward-card--dim", picked >= 0 && picked != i);
            }
        }
    }
}
