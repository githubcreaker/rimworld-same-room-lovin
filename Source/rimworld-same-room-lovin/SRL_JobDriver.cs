using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    public class JobDriver_Lovin_Standard : JobDriver
    {
        private int ticksLeft;

        private TargetIndex PartnerInd = TargetIndex.A;

        private TargetIndex BedInd = TargetIndex.B;

        private Pawn Partner => (Pawn)(Thing)job.GetTarget(PartnerInd);

        private Building_Bed Bed => (Building_Bed)(Thing)job.GetTarget(BedInd);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ticksLeft, "ticksLeft", 0);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (pawn.Reserve(Partner, job, 1, -1, null, errorOnFailed))
            {
                return pawn.Reserve(Bed, job, Bed.SleepingSlotsCount, 0, null, errorOnFailed);
            }
            return false;
        }

        public override bool CanBeginNowWhileLyingDown()
        {
            return JobInBedUtility.InBedOrRestSpotNow(pawn, job.GetTarget(BedInd));
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(BedInd);
            this.FailOnDespawnedOrNull(PartnerInd);
            this.FailOn(() => !Partner.health.capacities.CanBeAwake);
            this.KeepLyingDown(BedInd);
            AddFinishAction(delegate (JobCondition condition)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.LovinJobEnded(pawn, "lovin' with " + SRL_Diagnostics.Name(Partner), Partner, condition);
                }
            });
            yield return Toils_Bed.ClaimBedIfNonMedical(BedInd);
            yield return Toils_Bed.GotoBed(BedInd);
            Toil toil = ToilMaker.MakeToil("MakeNewToils");
            toil.initAction = delegate
            {
                if (Partner.CurJob == null || Partner.CurJob.def != SRL_JobDefOf.SRL_Lovin_Standard)
                {
                    // The partner joins from their own bed; if they have left it, there is no lovin' to have.
                    Building_Bed partnerBed = Partner.CurrentBed();
                    if (partnerBed == null)
                    {
                        if (SRL_Diagnostics.Enabled)
                        {
                            SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s lovin' with " + SRL_Diagnostics.Name(Partner) + " can't start: they have left their bed.");
                        }
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    Job newJob = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Standard, pawn, partnerBed);
                    Partner.jobs.StartJob(newJob, JobCondition.InterruptForced);
                    float longer = SRL_ModHooks.LovinDurationFactor(pawn, new[] { Partner });
                    ticksLeft = (int)(SRL_LovinUtility.RandomLovinDurationTicks() * longer);
                    if (SRL_Diagnostics.Enabled)
                    {
                        SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " starts lovin' with " + SRL_Diagnostics.Name(Partner) + (partnerBed == Bed ? ", in a shared bed" : ", in separate beds")
                            + ", for " + SRL_Diagnostics.Hours(ticksLeft) + SRL_ModHooks.DescribeDurationFactor(longer) + ".");
                    }
                    Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.InitiatedLovin, pawn.Named(HistoryEventArgsNames.Doer)));
                    SRL_LovinUtility.TryCreatePsychicBond(pawn, Partner);
                }
                else
                {
                    ticksLeft = 9999999;
                }
            };
            toil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil;
            Toil toil2 = Toils_LayDown.LayDown(BedInd, hasBed: true, lookForOtherJobs: false, canSleep: false, gainRestAndHealth: false);
            toil2.FailOn(() => Partner.CurJob == null || Partner.CurJob.def != SRL_JobDefOf.SRL_Lovin_Standard);
            toil2.AddPreTickAction(delegate
            {
                ticksLeft--;
                if (ticksLeft <= 0)
                {
                    ReadyForNextToil();
                }
                else if (pawn.IsHashIntervalTick(SRL_LovinUtility.TicksBetweenHeartMotes))
                {
                    FleckMaker.ThrowMetaIcon(pawn.Position, pawn.Map, FleckDefOf.Heart);
                }
            });
            toil2.AddFinishAction(delegate
            {
                SRL_LovinUtility.ApplyLovinOutcome(pawn, Partner);
            });
            toil2.socialMode = RandomSocialMode.Off;
            SRL_ModHooks.ModifyLovinToil(toil2, pawn, Partner);
            yield return toil2;
        }
    }


    /// <summary>
    /// The pawn that starts group lovin'. The other members are listed in the job itself, so they are saved with it:
    /// job.targetQueueA holds the partners and job.targetQueueB their beds, in the same order.
    /// </summary>
    public class JobDriver_Lovin_Group_Primary : JobDriver
    {
        private int ticksLeft;

        private TargetIndex BedInd = TargetIndex.A;

        private Building_Bed Bed => (Building_Bed)(Thing)job.GetTarget(BedInd);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ticksLeft, "ticksLeft", 0);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(Bed, job, Bed.SleepingSlotsCount, 0, null, errorOnFailed))
            {
                return false;
            }
            // Drop any partner that can no longer be reserved; the rest still get their lovin'.
            List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A);
            List<LocalTargetInfo> beds = job.GetTargetQueue(TargetIndex.B);
            for (int i = partners.Count - 1; i >= 0; i--)
            {
                Pawn partner = partners[i].Pawn;
                if (partner == null || partner == pawn || i >= beds.Count || !pawn.Reserve(partner, job, 1, -1, null, errorOnFailed: false))
                {
                    partners.RemoveAt(i);
                    if (i < beds.Count)
                    {
                        beds.RemoveAt(i);
                    }
                }
            }
            return partners.Count > 0;
        }

        /// <summary>Whether <paramref name="partner"/> is still in this pawn's group lovin'.</summary>
        private bool IsActivePartner(Pawn partner)
        {
            return partner != null && partner.CurJob != null && partner.CurJob.def == SRL_JobDefOf.SRL_Lovin_Group_Secondary && partner.CurJob.targetA.Thing == pawn;
        }

        /// <summary>Whether any partner is still in this pawn's group lovin'. Checked every tick, so it builds no list.</summary>
        private bool AnyActivePartner()
        {
            List<LocalTargetInfo> partners = job.targetQueueA;
            if (partners == null)
            {
                return false;
            }
            for (int i = 0; i < partners.Count; i++)
            {
                if (IsActivePartner(partners[i].Pawn))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Partners already checked by <see cref="ReleaseLeftPartners"/> since they left. Not saved: after loading, each
        /// is checked once more, and the reservation released then is already gone.
        /// </summary>
        private HashSet<Pawn> released;

        /// <summary>
        /// Releases this pawn's reservation on each partner who has left the group, so that others can rescue, tend or
        /// feed them while the group goes on. Vanilla's lovin' ends, and with it the reservation, as soon as the partner
        /// leaves.
        /// </summary>
        private void ReleaseLeftPartners()
        {
            List<LocalTargetInfo> partners = job.targetQueueA;
            if (partners == null)
            {
                return;
            }
            for (int i = 0; i < partners.Count; i++)
            {
                Pawn partner = partners[i].Pawn;
                if (partner == null || IsActivePartner(partner))
                {
                    continue;
                }
                if (released == null)
                {
                    released = new HashSet<Pawn>();
                }
                if (released.Add(partner) && pawn.Map.reservationManager.ReservedBy(partner, pawn, job))
                {
                    pawn.Map.reservationManager.Release(partner, pawn, job);
                }
            }
        }

        /// <summary>The partners still in this pawn's group lovin'.</summary>
        private List<Pawn> ActivePartners()
        {
            List<Pawn> active = new List<Pawn>();
            if (job.targetQueueA == null)
            {
                return active;
            }
            foreach (LocalTargetInfo target in job.targetQueueA)
            {
                if (IsActivePartner(target.Pawn))
                {
                    active.Add(target.Pawn);
                }
            }
            return active;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(BedInd);
            this.FailOn(() => !pawn.health.capacities.CanBeAwake);
            this.KeepLyingDown(BedInd);
            AddFinishAction(delegate (JobCondition condition)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.LovinJobEnded(pawn, "group lovin'", null, condition);
                }
            });
            yield return Toils_Bed.ClaimBedIfNonMedical(BedInd);
            yield return Toils_Bed.GotoBed(BedInd);
            Toil toil = ToilMaker.MakeToil("MakeNewToils");
            toil.initAction = delegate
            {
                ticksLeft = SRL_LovinUtility.RandomLovinDurationTicks();
                List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A);
                List<LocalTargetInfo> beds = job.GetTargetQueue(TargetIndex.B);
                // Only partners who actually join are in the group each of them is given.
                List<LocalTargetInfo> joining = new List<LocalTargetInfo>();
                List<LocalTargetInfo> joiningBeds = new List<LocalTargetInfo>();
                for (int i = 0; i < partners.Count && i < beds.Count; i++)
                {
                    if (partners[i].Pawn != null && beds[i].Thing != null)
                    {
                        joining.Add(partners[i]);
                        joiningBeds.Add(beds[i]);
                    }
                }
                List<LocalTargetInfo> group = new List<LocalTargetInfo> { pawn };
                group.AddRange(joining);
                for (int i = 0; i < joining.Count; i++)
                {
                    Pawn partner = joining[i].Pawn;
                    Job newJob = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Group_Secondary, pawn, joiningBeds[i]);
                    newJob.targetQueueA = new List<LocalTargetInfo>(group);
                    partner.jobs.StartJob(newJob, JobCondition.InterruptForced);
                    Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.InitiatedLovin, pawn.Named(HistoryEventArgsNames.Doer)));
                    SRL_LovinUtility.TryCreatePsychicBond(pawn, partner);
                }
                float longer = SRL_ModHooks.LovinDurationFactor(pawn, joining.Select(t => t.Pawn));
                ticksLeft = (int)(ticksLeft * longer);
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " starts group lovin' with " + SRL_Diagnostics.Names(joining.Select(t => t.Pawn)) + ", for " + SRL_Diagnostics.Hours(ticksLeft)
                        + SRL_ModHooks.DescribeDurationFactor(longer) + ".");
                }
            };
            toil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil;
            // One lovin' toil for the whole group. It ends when the time is up or when every partner has left;
            // partners who leave early are not counted when it ends, by anyone.
            Toil toil2 = Toils_LayDown.LayDown(BedInd, hasBed: true, lookForOtherJobs: false, canSleep: false, gainRestAndHealth: false);
            toil2.FailOn(() => !AnyActivePartner());
            toil2.AddPreTickAction(delegate
            {
                ReleaseLeftPartners();
                ticksLeft--;
                if (ticksLeft <= 0)
                {
                    ReadyForNextToil();
                }
                else if (pawn.IsHashIntervalTick(SRL_LovinUtility.TicksBetweenHeartMotes))
                {
                    FleckMaker.ThrowMetaIcon(pawn.Position, pawn.Map, FleckDefOf.Heart);
                }
            });
            toil2.AddFinishAction(delegate
            {
                // The group as it ends: this pawn and the partners still taking part. Each of those partners gets
                // this final list in its own job, so a partner who left early counts for nobody.
                List<Pawn> active = ActivePartners();
                if (SRL_Diagnostics.Enabled)
                {
                    List<Pawn> left = job.targetQueueA == null ? new List<Pawn>() : job.targetQueueA.Select(t => t.Pawn).Where(p => p != null && !active.Contains(p)).ToList();
                    SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s group lovin' ends with " + SRL_Diagnostics.Names(active) + (left.Count > 0 ? "; left early: " + SRL_Diagnostics.Names(left) : "") + ".");
                }
                List<LocalTargetInfo> finalGroup = new List<LocalTargetInfo> { pawn };
                foreach (Pawn partner in active)
                {
                    finalGroup.Add(partner);
                }
                foreach (Pawn partner in active)
                {
                    partner.CurJob.targetQueueA = new List<LocalTargetInfo>(finalGroup);
                }
                SRL_LovinUtility.ApplyGroupLovinOutcomes(pawn, active, starter: true);
            });
            toil2.socialMode = RandomSocialMode.Off;
            // No lovin' approach changes this toil (SRL_ModHooks.ModifyLovinToil): approaches expect the job's target A
            // to be the partner, and here it is the bed.
            yield return toil2;
        }
    }

    /// <summary>
    /// A partner joining group lovin'. Target A is the pawn that started it, target B this pawn's bed, and
    /// job.targetQueueA the whole group (the starter first), saved with the job. When the group ends, the starter
    /// replaces that list with the members still taking part.
    /// </summary>
    public class JobDriver_Lovin_Group_Secondary : JobDriver
    {
        private int ticksLeft;

        private TargetIndex InitiatorInd = TargetIndex.A;

        private TargetIndex BedInd = TargetIndex.B;

        private Pawn initiator => (Pawn)(Thing)job.GetTarget(InitiatorInd);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ticksLeft, "ticksLeft", 0);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // Holds its own bed during the lovin', as both sides of vanilla's lovin' do.
            Building_Bed bed = job.GetTarget(BedInd).Thing as Building_Bed;
            return bed == null || pawn.Reserve(bed, job, bed.SleepingSlotsCount, 0, null, errorOnFailed);
        }

        private bool InitiatorStillLeading()
        {
            return initiator != null && initiator.CurJob != null && initiator.CurJob.def == SRL_JobDefOf.SRL_Lovin_Group_Primary;
        }

        /// <summary>Everyone else in the group. Jobs from older saves have no list; for those it is just the starter.</summary>
        private List<Pawn> OtherMembers()
        {
            List<Pawn> others = new List<Pawn>();
            if (job.targetQueueA == null)
            {
                if (initiator != null)
                {
                    others.Add(initiator);
                }
                return others;
            }
            foreach (LocalTargetInfo target in job.targetQueueA)
            {
                Pawn member = target.Pawn;
                if (member != null && member != pawn)
                {
                    others.Add(member);
                }
            }
            return others;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(BedInd);
            // A partner who can't stay awake leaves the group; the others carry on.
            this.FailOn(() => !pawn.health.capacities.CanBeAwake);
            this.KeepLyingDown(BedInd);
            AddFinishAction(delegate (JobCondition condition)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.LovinJobEnded(pawn, "part in " + SRL_Diagnostics.Name(initiator) + "'s group lovin'", initiator, condition);
                }
            });
            yield return Toils_Bed.ClaimBedIfNonMedical(BedInd);
            yield return Toils_Bed.GotoBed(BedInd);
            Toil toil = ToilMaker.MakeToil("MakeNewToils");
            toil.initAction = delegate
            {
                // This job is only started by the group's starter, which keeps it going until the time is up.
                if (!InitiatorStillLeading())
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                ticksLeft = 9999999;
                foreach (Pawn member in OtherMembers())
                {
                    if (SRL_LovinUtility.GetsFullGroupOutcome(pawn, member))
                    {
                        SRL_LovinUtility.TryCreatePsychicBond(pawn, member);
                    }
                }
            };
            toil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil;

            Toil toil2 = Toils_LayDown.LayDown(BedInd, hasBed: true, lookForOtherJobs: false, canSleep: false, gainRestAndHealth: false);
            toil2.FailOn(() => !InitiatorStillLeading());
            toil2.AddPreTickAction(delegate
            {
                ticksLeft--;
                if (ticksLeft <= 0)
                {
                    ReadyForNextToil();
                }
                else if (pawn.IsHashIntervalTick(SRL_LovinUtility.TicksBetweenHeartMotes))
                {
                    FleckMaker.ThrowMetaIcon(pawn.Position, pawn.Map, FleckDefOf.Heart);
                }
            });
            toil2.AddFinishAction(delegate
            {
                // Leaving while the starter still leads is leaving early: no outcomes for this pawn, and the starter
                // leaves it out of the final group, so no one else gets any with it either.
                if (InitiatorStillLeading())
                {
                    return;
                }
                // The group has ended. The starter has replaced this job's list with the members still taking part.
                SRL_LovinUtility.ApplyGroupLovinOutcomes(pawn, OtherMembers(), starter: false);
            });
            toil2.socialMode = RandomSocialMode.Off;
            // Only the lovin' approach with the starter changes this toil: approaches aim their change at the job's
            // target A, which is the starter, so one with another joining partner would show on the wrong pawn. Its
            // effect at the end of lovin' still applies, with every member this pawn gets the full outcome with.
            SRL_ModHooks.ModifyLovinToil(toil2, pawn, initiator);
            yield return toil2;
        }
    }
}
