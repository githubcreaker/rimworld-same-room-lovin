using RimWorld.Planet;

namespace SameRoomLovin
{
    /// <summary>
    /// Saves nothing: group lovin' keeps its members in the job, which is saved. Earlier versions kept them here, and
    /// their saves list this world component, so the class stays for them to load. While this mod is being prepared for
    /// removal, it ends this mod's lovin' every frame, paused or not (see <see cref="SRL_Removal"/>).
    /// </summary>
    public class SRL_WorldComp : WorldComponent
    {
        public SRL_WorldComp(World world) : base(world)
        {
            // Made for each world a save loads or a new colony generates: preparing one colony for removal must not
            // end the lovin' of the next one loaded without restarting the game, and diagnostic logging logs each
            // pawn's room check again, as after reloading the same save nothing else would make it.
            SRL_Settings.prepareRemoval = false;
            SRL_Diagnostics.ForgetRoomChecks();
        }

        public override void WorldComponentUpdate()
        {
            if (SRL_Removal.Preparing)
            {
                SRL_Removal.EndThisModsLovin();
            }
        }
    }
}
