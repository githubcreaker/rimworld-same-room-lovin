using RimWorld.Planet;

namespace SameRoomLovin
{
    /// <summary>
    /// No longer used: group lovin' now keeps its members in the job, which is saved. The class stays because
    /// saves made with earlier versions list this world component, and loading them would fail to find it.
    /// </summary>
    public class SRL_WorldComp : WorldComponent
    {
        public SRL_WorldComp(World world) : base(world)
        {
        }
    }
}
