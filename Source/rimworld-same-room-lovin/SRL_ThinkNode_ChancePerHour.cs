using RimWorld;
using Verse;
using Verse.AI;
using System.Linq;
using System.Collections.Generic;

namespace SameRoomLovin
{
    public class SRL_ThinkNode_ChancePerHour : ThinkNode_ChancePerHour
    {
        /// <summary>
        /// The mean time between lovin', in hours, for this pawn and the first of its lovers here; -1 when there are none.
        /// The game checks this once an hour for each pawn lying down, so diagnostic logging here logs only changes.
        /// </summary>
        protected override float MtbHours(Pawn pawn)
        {
            if (pawn.CurrentBed() == null)
            {
                return -1f;
            }
            Dictionary<Pawn, string> ruledOut = SRL_Diagnostics.Enabled ? new Dictionary<Pawn, string>() : null;
            Dictionary<Pawn, Building_Bed> partnersInMyRoom = SRL_LovePartnerRelationUtility.FindPartnersInMyRoom(pawn, ruledOut);
            float mtbHours = partnersInMyRoom == null ? -1f : LovePartnerRelationUtility.GetLovinMtbHours(pawn, partnersInMyRoom.First().Key);
            if (ruledOut != null)
            {
                SRL_Diagnostics.RoomCheck(pawn, partnersInMyRoom, ruledOut, mtbHours);
            }
            return mtbHours;
        }
    }
}
