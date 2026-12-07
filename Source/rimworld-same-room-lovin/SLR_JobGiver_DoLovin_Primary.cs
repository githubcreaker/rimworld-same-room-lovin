using RimWorld;
using Verse;
using Verse.AI;
using System.Collections.Generic;

namespace SameRoomLovin
{
    class SRL_JobGiver_DoLovin_Primary : ThinkNode_JobGiver
    {
        /// <summary>
        /// Vanilla's own lovin' job giver. Lovers sharing a bed get their job from it, so mods that patch it apply.
        /// </summary>
        private static readonly JobGiver_DoLovin vanillaDoLovin = new JobGiver_DoLovin();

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
                KeyValuePair<Pawn, Building_Bed> chosen = partnersInMyRoom.RandomElement();
                Pawn partnerInMyRoom = chosen.Key;
                if (partnerInMyRoom == null || !partnerInMyRoom.health.capacities.CanBeAwake || Find.TickManager.TicksGame < partnerInMyRoom.mindState.canLovinTick)
                {
                    return null;
                }
                if (!pawn.CanReserve(partnerInMyRoom) || !partnerInMyRoom.CanReserve(pawn))
                {
                    return null;
                }
                if (chosen.Value == pawn.CurrentBed())
                {
                    return VanillaLovinJob(pawn, partnerInMyRoom);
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

        /// <summary>
        /// Lovin' with <paramref name="partner"/>, who shares <paramref name="pawn"/>'s bed: vanilla's own job
        /// (JobDefOf.Lovin, run by JobDriver_Lovin), as the game gives it without this mod, so mods that change vanilla's
        /// lovin' work for these lovers. Null when vanilla's job giver, or a mod patching it, gives no job.
        /// </summary>
        private static Job VanillaLovinJob(Pawn pawn, Pawn partner)
        {
            Job job = vanillaDoLovin.TryIssueJobPackage(pawn, default(JobIssueParams)).Job;
            if (job == null || job.def != JobDefOf.Lovin || job.targetA.Thing == partner)
            {
                return job;
            }
            // In a bed for three or more, vanilla takes the first lover in it; keep the partner chosen here.
            return JobMaker.MakeJob(JobDefOf.Lovin, partner, pawn.CurrentBed());
        }
    }
}
