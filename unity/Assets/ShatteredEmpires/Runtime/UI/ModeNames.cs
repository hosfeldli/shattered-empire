namespace SE.Runtime.UI
{
    /// <summary>
    /// The wave mode's player-facing names in one place (mire2, 2026-12-28; the user: "rename the mire in the UI"). The
    /// title screen, the setup page, the lobby, the Victory choice, the HUD's wave panel and the Mire's screen all read
    /// these, so a new name is one edit here. Kept as they are until the user picks the new name.
    /// </summary>
    public static class ModeNames
    {
        /// <summary>The mode, as a menu item and a Victory choice ("Blight").</summary>
        public const string Mode = "Blight";
        /// <summary>The enemy, the living mass of tar, as a title ("The Mire") and in a sentence ("the Mire").</summary>
        public const string Enemy = "The Mire";
        public const string EnemyLower = "the Mire";
        /// <summary>The mode and the enemy in capitals, for kickers and the wave panel's caption.</summary>
        public const string ModeUpper = "BLIGHT", EnemyUpper = "THE MIRE";
    }
}
