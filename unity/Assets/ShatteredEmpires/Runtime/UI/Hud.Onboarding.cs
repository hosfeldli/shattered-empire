using SE.Runtime.App;
using SE.Runtime.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Gameplay hints (UI pass 2026-12-12): short, one-time tips the first time something happens in a match — the first
    /// selection, the first attack on you, idle units, a lost order, control groups, the event log and the hide-interface key.
    /// <list type="bullet">
    /// <item>Each hint shows once per player (PlayerPrefs <c>se.hint.&lt;id&gt;</c>); Settings › Interface › Gameplay hints turns
    /// them off, and switching them back on shows them all again (<see cref="ResetHints"/>).</item>
    /// <item>Never blocking: a small card at the top left that fades after <see cref="HintSeconds"/> s or on a click, one at a
    /// time (a hint that arrives while another shows waits, at most one queued).</item>
    /// <item>Cheap: one pooled card built on first use; the triggers are checked once a second with no allocation.</item>
    /// </list>
    /// Keys are always the player's bound keys (InputFacade.Expand).
    /// </summary>
    public sealed partial class Hud
    {
        const float HintSeconds = 9f;
        static readonly string[] HintIds = { "select", "attacked", "idle", "groups", "log", "hide", "refused", "build" };

        /// <summary>Forgets every shown hint, so each shows again (Settings › Gameplay hints switched on).</summary>
        public static void ResetHints()
        {
            foreach (var id in HintIds) PlayerPrefs.DeleteKey("se.hint." + id);
            PlayerPrefs.Save();
        }

        VisualElement hintCard;
        Label hintText;
        float hintUntil, hintCheckAt, hintMatchStart = -1f;
        string queuedHintId, queuedHintText;
        object hintMatch;
        bool hintSawAttack;

        /// <summary>Shows a one-time hint (no-op when shown before, hints are off, or the player is a spectator).</summary>
        void Hint(string id, string text)
        {
            if (!GameSettings.GameplayHints || session.Spectator || !session.ActionRts) return;
            if (PlayerPrefs.GetInt("se.hint." + id, 0) != 0) return;
            if (hintCard != null && UiKit.IsShown(hintCard) && now < hintUntil)
            {
                if (queuedHintId == null) { queuedHintId = id; queuedHintText = text; }
                return;
            }
            PlayerPrefs.SetInt("se.hint." + id, 1);
            PlayerPrefs.Save();
            if (hintCard == null)
            {
                hintCard = UiKit.Fx(El("se-hint glass", root), "se-fx--down");
                hintCard.pickingMode = PickingMode.Position;
                var head = El("se-hint-head", hintCard);
                L("TIP", "se-hint-title", head);
                var close = L("×", "se-hint-close", head);
                close.tooltip = "Dismiss (Settings › Interface › Gameplay hints turns tips off)";
                hintText = L("", "se-hint-text", hintCard);
                hintCard.RegisterCallback<ClickEvent>(e => { hintUntil = 0f; UiKit.Hide(hintCard); e.StopPropagation(); });
                RegisterWheelKeepOut(hintCard);
            }
            hintText.text = InputFacade.Expand(text);
            hintUntil = now + HintSeconds;
            UiKit.Show(hintCard);
        }

        /// <summary>Per frame from Update (one comparison); the triggers run once a second.</summary>
        void UpdateHints(float time)
        {
            if (hintCard != null && hintUntil > 0f && time >= hintUntil)
            {
                hintUntil = 0f;
                UiKit.Hide(hintCard);
                if (queuedHintId != null) { string id = queuedHintId, t = queuedHintText; queuedHintId = null; Hint(id, t); }
            }
            if (time < hintCheckAt || !session.ActionRts || session.Spectator || !GameSettings.GameplayHints) return;
            hintCheckAt = time + 1f;
            if (!ReferenceEquals(hintMatch, session.Welcome)) { hintMatch = session.Welcome; hintMatchStart = time; hintSawAttack = false; }
            float played = time - hintMatchStart;

            if (units.Selected.Count > 0)
                Hint("select", "Right-click the ground to move, or an enemy to attack. {attack} then a click attack-moves. Ctrl+1–9 saves the selection as a control group; 1–9 recalls it.");
            if (units.Selected.Count >= 4 && played > 120f)
                Hint("groups", "Tip: Ctrl+Shift+1–9 adds the selection to a group without replacing it, and pressing a group's number twice centres the camera on it.");
            if (session.LastAlertTile >= 0 && !hintSawAttack)
            {
                hintSawAttack = true;
                Hint("attacked", "You are under attack. {alert} jumps to the latest alert (press again for the one before); {event_log} opens the event log of everything that happened.");
            }
            if (played > 240f && idleIds.Count >= 3)
                Hint("idle", "Some of your units have no orders. {idle_units} selects every idle unit and jumps to the next; Ctrl+{idle_units} selects them without moving the camera.");
            if (played > 600f)
                Hint("hide", "{toggle_hud} hides the interface for a clear view of the battle; Ctrl+{camera_1} saves a camera view and {camera_1} returns to it.");
        }

        /// <summary>The first refused order explains where the reason shows.</summary>
        void HintOnRefusal()
        {
            Hint("refused", "When an order can't be carried out, the reason shows at the cursor and in the event log ({event_log}).");
        }
    }
}
