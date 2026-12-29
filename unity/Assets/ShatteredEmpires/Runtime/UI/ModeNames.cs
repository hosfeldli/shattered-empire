namespace SE.Runtime.UI
{
    /// <summary>
    /// The wave mode's player-facing names in one place (mire2, 2026-12-28; the user: "rename the mire in the UI"). The
    /// title screen, the setup page, the lobby, the Victory choice, the HUD's wave panel, the Field Guide, the loading
    /// tips and the mode's own screen all read these, so a new name is one edit here. baseui (2026-12-28b): the user
    /// picked "Black Tide". Internal ids (blight*, horde, Mire* classes and shaders) keep their old names. The server's
    /// matching constants are in server/sim/modeNames.js.
    /// </summary>
    public static class ModeNames
    {
        /// <summary>The mode, as a menu item and a Victory choice ("Black Tide").</summary>
        public const string Mode = "Black Tide";
        /// <summary>The enemy, the living mass of tar, as a title ("The Black Tide") and in a sentence ("the Black Tide").</summary>
        public const string Enemy = "The Black Tide";
        public const string EnemyLower = "the Black Tide";
        /// <summary>The mode and the enemy in capitals, for kickers and the wave panel's caption.</summary>
        public const string ModeUpper = "BLACK TIDE", EnemyUpper = "THE BLACK TIDE";
        /// <summary>Its heart (the Purge's last target) and a hive, by name.</summary>
        public const string Heart = "Heart of the Black Tide", Hive = "Black Tide hive";
    }
}
