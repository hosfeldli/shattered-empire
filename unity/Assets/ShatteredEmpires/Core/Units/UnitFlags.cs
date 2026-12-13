namespace SE.Core.Units
{
    /// <summary>
    /// Behaviour bits of the unit record's flags (record [8]; combat's request in docs/agents/REQUESTS.md, server
    /// actionGame.unitRecord / sim/behaviour.js): bits 17-19 posture, bits 20-21 suppression level.
    /// </summary>
    public static class UnitFlags
    {
        public enum Posture { Stand, Cover, Prone, Rush, Retreat, Dive, HullDown, Reversing }

        /// <summary>0 calm, 1 shaken, 2 suppressed, 3 pinned.</summary>
        public static int Suppression(int flags) => (flags >> 20) & 3;

        public static Posture PostureOf(int flags) => (Posture)((flags >> 17) & 7);

        public static bool Reversing(int flags) => PostureOf(flags) == Posture.Reversing;
    }
}
