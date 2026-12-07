using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SameRoomLovin
{
    public static class SRL_LovePartnerRelationUtility
    {
        /// <summary>
        /// Love partners lying in a bed in the same room as <paramref name="pawn"/> who could have lovin' with it now,
        /// with their beds; null if there are none.
        /// </summary>
        public static Dictionary<Pawn, Building_Bed> GetPartnersInMyRoom(Pawn pawn)
        {
            Building_Bed building_Bed = pawn.CurrentBed();
            if (building_Bed == null)
            {
                return null;
            }
            if (!LovePartnerRelationUtility.HasAnyLovePartner(pawn))
            {
                return null;
            }
            Room room = pawn.CurrentBed().GetRoom();
            if (room == null)
            {
                return null;
            }
            IEnumerable<Building_Bed> RoomBeds = room.ContainedBeds;
            Dictionary<Pawn, Building_Bed> curOccupants = new Dictionary<Pawn, Building_Bed>();
            foreach (Building_Bed bed in RoomBeds)
            {
                // Patients in hospital beds are left alone, as vanilla does for the pawn starting lovin'.
                if (bed.Medical)
                {
                    continue;
                }
                foreach (Pawn curOccupant in bed.CurOccupants)
                {
                    // GetLovinMtbHours is negative when vanilla would rule lovin' out for this pair:
                    // either pawn starving, bleeding, in labor or in too much pain.
                    if (curOccupant != pawn && LovePartnerRelationUtility.LovePartnerRelationExists(pawn, curOccupant) && LovePartnerRelationUtility.GetLovinMtbHours(pawn, curOccupant) > 0f)
                    {
                        curOccupants.Add(curOccupant, bed);
                    }
                }
            }
            if(curOccupants.Count == 0)
            {
                return null;
            }

            return curOccupants;
        }
    }
}
