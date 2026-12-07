using RimWorld;
using Verse;
using Verse.AI;
using System.Collections.Generic;

namespace SameRoomLovin
{
    class SRL_JobGiver_DoLovin_Primary : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            int groupChance = SRL_Settings.groupChance;


            if (Find.TickManager.TicksGame < pawn.mindState.canLovinTick)
            {
                return null;
            }
            if (pawn.CurrentBed() == null || pawn.CurrentBed().Medical || !pawn.health.capacities.CanBeAwake)
            {
                return null;
            }
            // Only partners who could have lovin' right now (see SRL_LovePartnerRelationUtility).
            Dictionary<Pawn, Building_Bed> partnersInMyRoom = SRL_LovePartnerRelationUtility.GetPartnersInMyRoom(pawn);
            if (partnersInMyRoom == null)
            {
                return null;
            }

            if (Rand.RangeInclusive(1, 100) > groupChance)
            {
                Pawn partnerInMyRoom = partnersInMyRoom.RandomElement().Key;
                if (partnerInMyRoom == null || !partnerInMyRoom.health.capacities.CanBeAwake || Find.TickManager.TicksGame < partnerInMyRoom.mindState.canLovinTick)
                {
                    return null;
                }
                if (!pawn.CanReserve(partnerInMyRoom) || !partnerInMyRoom.CanReserve(pawn))
                {
                    return null;
                }
                return JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Standard, partnerInMyRoom, pawn.CurrentBed());
            }

            // Group lovin': the partners and their beds travel in the job's target queues, so they are saved with it.
            Job job = null;
            foreach (KeyValuePair<Pawn, Building_Bed> partner in partnersInMyRoom)
            {
                if (partner.Key == null || !partner.Key.health.capacities.CanBeAwake || Find.TickManager.TicksGame < partner.Key.mindState.canLovinTick || !pawn.CanReserve(partner.Key) || !partner.Key.CanReserve(pawn))
                {
                    continue;
                }
                if (job == null)
                {
                    job = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Group_Primary, pawn.CurrentBed());
                }
                job.GetTargetQueue(TargetIndex.A).Add(partner.Key);
                job.GetTargetQueue(TargetIndex.B).Add(partner.Value);
            }
            return job;
        }
    }
}
