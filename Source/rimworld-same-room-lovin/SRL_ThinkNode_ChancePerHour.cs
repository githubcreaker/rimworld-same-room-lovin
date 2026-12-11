using RimWorld;
using Verse;
using Verse.AI;
using System.Collections.Generic;

namespace SameRoomLovin
{
    public class SRL_ThinkNode_ChancePerHour : ThinkNode_ChancePerHour
    {
        /// <summary>
        /// The mean time between lovin', in hours, for this pawn and the first of its lovers here; -1 when there are none,
        /// when the pawn isn't in a bed, or when it is on lovin' cooldown with diagnostic logging off.
        /// The game checks this once an hour for each pawn lying down, so diagnostic logging here logs only changes.
        /// </summary>
        protected override float MtbHours(Pawn pawn)
        {
            if (pawn.CurrentBed() == null)
            {
                return -1f;
            }
            // A pawn on lovin' cooldown starts no lovin' (see SRL_JobGiver_DoLovin_Primary.WhyCantStart), so the room
            // isn't searched: most pawns in bed are on cooldown most of the time. With diagnostic logging on it still is,
            // so the hourly room check, and the cooldown as the reason when the roll comes up, are logged as before.
            if (Find.TickManager.TicksGame < pawn.mindState.canLovinTick && !SRL_Diagnostics.Enabled)
            {
                return -1f;
            }
            Dictionary<Pawn, string> ruledOut = SRL_Diagnostics.Enabled ? new Dictionary<Pawn, string>() : null;
            // The partner search has already worked out the first partner's mean time; it isn't asked for again.
            Dictionary<Pawn, Building_Bed> partnersInMyRoom = SRL_LovePartnerRelationUtility.FindPartnersInMyRoom(pawn, ruledOut, out float mtbHours);
            if (ruledOut != null)
            {
                SRL_Diagnostics.RoomCheck(pawn, partnersInMyRoom, ruledOut, mtbHours);
            }
            return mtbHours;
        }
    }
}
