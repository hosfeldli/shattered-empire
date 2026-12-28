namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/unitexit (2026-12-28, user: "make it so vehicles and troops actually come out of their buildings with animations"):
    /// the renderer's side of a unit coming out of its facility. The roll-out itself (where a vehicle is drawn as it drives
    /// out of the bay, and the heading it faces) is UnitStore.Emerge; the door opening on the building is
    /// CityRenderer.FacilityDoors.cs. Here: a squad that came out of a door is built on the managed AddSquad path while
    /// its men file out (exitFile and the doorway, set per squad in PassTwo), in single file FileGap apart, each man drawn
    /// only once he is through the doorway. No allocation; a handful of squads at a time.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Spacing of the men filing out of a door (map units at operational scale 1: about 1.7 m).</summary>
        const float FileGap = .062f;
        bool exitFile;
        float exitDoorX, exitDoorZ, exitDirX, exitDirZ;
    }
}
