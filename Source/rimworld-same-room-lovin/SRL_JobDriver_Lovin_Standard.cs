using System.Collections.Generic;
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

        /// <summary>
        /// Whether this pawn's outcomes have been given. If something ends this job while they are given (another
        /// mod's end-of-lovin' callback that drafts or downs the pawn), the game runs the lovin' toil's finish actions
        /// again as it clears the job; this keeps the pawn from getting them twice. Not saved: it is set and read
        /// within one call.
        /// </summary>
        private bool outcomesGiven;

        /// <summary>
        /// Whether the lovin' has started: the pawn starting it sets it for both once its partner has taken the job. A
        /// partner whose lovin' never started, as the starter was taken away while asking it, gets no outcomes. Saved,
        /// and true when missing, as v1.4.0 and earlier didn't save it. Such a job saved before its lovin' started sets
        /// it again as it starts, or ends before the lovin' toil, which alone gives outcomes.
        /// </summary>
        private bool lovinStarted;

        /// <summary>
        /// The partner this pawn's lovin' started with, for its outcomes. Another mod could change the job's target while
        /// it runs; the lovin' then ends, with this partner. Saved, so a change made after loading is caught too. A save
        /// made before it was saved has none; the job's target is then that partner, taken as the job finishes loading,
        /// before anything can change it.
        /// </summary>
        private Pawn lovinPartner;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ticksLeft, "ticksLeft", 0);
            Scribe_Values.Look(ref lovinStarted, "lovinStarted", defaultValue: true);
            Scribe_References.Look(ref lovinPartner, "lovinPartner");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && lovinPartner == null)
            {
                lovinPartner = job?.GetTarget(PartnerInd).Thing as Pawn;
            }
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

        /// <summary>
        /// Whether a lord has sent this pawn or the partner away since the job giver chose them (something that ran as a
        /// pawn's old job ended, say): then neither starts lovin', as the job giver would have decided. Diagnostic
        /// logging says who and why.
        /// </summary>
        private bool SentAway(Pawn partner)
        {
            Pawn onDuty = SRL_JobGiver_DoLovin_Primary.WhyOnDuty(pawn) != null ? pawn : SRL_JobGiver_DoLovin_Primary.WhyOnDuty(partner) != null ? partner : null;
            if (onDuty != null && SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s lovin' with " + SRL_Diagnostics.Name(partner) + " can't start: " + SRL_Diagnostics.Name(onDuty) + " is "
                    + SRL_JobGiver_DoLovin_Primary.WhyOnDuty(onDuty) + ".");
            }
            return onDuty != null;
        }

        protected override string ReportStringProcessed(string str)
        {
            return SRL_PartnerReport.ForDriver(this, base.ReportStringProcessed(SRL_LovinUtility.ReportString(str)));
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
                Pawn partner = Partner;
                if (partner.CurJob == null || partner.CurJob.def != SRL_JobDefOf.SRL_Lovin_Standard)
                {
                    // The partner joins from their own bed; if they have left it, there is no lovin' to have.
                    Building_Bed partnerBed = partner.CurrentBed();
                    if (partnerBed == null)
                    {
                        if (SRL_Diagnostics.Enabled)
                        {
                            SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s lovin' with " + SRL_Diagnostics.Name(partner) + " can't start: they have left their bed.");
                        }
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    if (SentAway(partner))
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    Job newJob = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Standard, pawn, partnerBed);
                    partner.jobs.StartJob(newJob, JobCondition.InterruptForced);
                    // What runs as the partner's old job ends can take this pawn away (drafting it, say). This job is then
                    // over, and nothing more is read from it: it may already be back in the game's pool.
                    if (pawn.jobs.curDriver != this)
                    {
                        if (SRL_Diagnostics.Enabled)
                        {
                            SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s lovin' with " + SRL_Diagnostics.Name(partner) + " can't start: " + SRL_Diagnostics.Name(pawn)
                                + " was interrupted while asking " + SRL_Diagnostics.Name(partner) + ", and is now " + SRL_Diagnostics.Doing(pawn) + ".");
                        }
                        if (partner.jobs.curDriver is JobDriver_Lovin_Standard asked && asked.Partner == pawn)
                        {
                            partner.jobs.EndCurrentJob(JobCondition.Incompletable);
                        }
                        return;
                    }
                    // The partner may not have the job any more: it can fail to start, or end as it starts.
                    if (!(partner.jobs.curDriver is JobDriver_Lovin_Standard partnerDriver) || partnerDriver.Partner != pawn)
                    {
                        if (SRL_Diagnostics.Enabled)
                        {
                            SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s lovin' with " + SRL_Diagnostics.Name(partner) + " can't start: " + SRL_Diagnostics.Name(partner)
                                + " didn't take it, and is now " + SRL_Diagnostics.Doing(partner) + ".");
                        }
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    // What runs as the partner's old job ends can also send either pawn away. Neither job has started
                    // lovin' yet, so both end without an outcome.
                    if (SentAway(partner))
                    {
                        partner.jobs.EndCurrentJob(JobCondition.Incompletable);
                        if (pawn.jobs.curDriver == this)
                        {
                            EndJobWith(JobCondition.Incompletable);
                        }
                        return;
                    }
                    lovinStarted = true;
                    partnerDriver.lovinStarted = true;
                    lovinPartner = partner;
                    partnerDriver.lovinPartner = pawn;
                    float longer = SRL_ModHooks.LovinDurationFactor(pawn, new[] { partner });
                    ticksLeft = (int)(SRL_LovinUtility.RandomLovinDurationTicks() * longer);
                    if (SRL_Diagnostics.Enabled)
                    {
                        SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " starts lovin' with " + SRL_Diagnostics.Name(partner) + (partnerBed == Bed ? ", in a shared bed" : ", in separate beds")
                            + ", for " + SRL_Diagnostics.Hours(ticksLeft) + SRL_ModHooks.DescribeDurationFactor(longer) + ".");
                    }
                    // As vanilla's lovin' does, right after asking the partner. What runs as the event is recorded can
                    // take either pawn away; then there is no bond, and the lovin' toil ends on its own.
                    Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.InitiatedLovin, pawn.Named(HistoryEventArgsNames.Doer)));
                    if (pawn.jobs.curDriver == this && partner.jobs.curDriver == partnerDriver)
                    {
                        SRL_LovinUtility.TryCreatePsychicBond(pawn, partner);
                    }
                }
                else
                {
                    ticksLeft = 9999999;
                }
            };
            toil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil;
            Toil toil2 = Toils_LayDown.LayDown(BedInd, hasBed: true, lookForOtherJobs: false, canSleep: false, gainRestAndHealth: false);
            // The partner's side of this lovin': its pair job, with this pawn.
            toil2.FailOn(() => Partner.CurJob == null || Partner.CurJob.def != SRL_JobDefOf.SRL_Lovin_Standard || Partner.CurJob.targetA.Thing != pawn);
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
                // No outcomes with a partner who isn't there: one that failed to load (its race's mod removed, say)
                // loads as no target, and this job ends at its first tick.
                Pawn partner = lovinPartner ?? Partner;
                if (lovinStarted && !outcomesGiven && partner != null)
                {
                    outcomesGiven = true;
                    SRL_LovinUtility.ApplyLovinOutcome(pawn, partner);
                }
            });
            toil2.socialMode = RandomSocialMode.Off;
            SRL_ModHooks.ModifyLovinToil(toil2, pawn, Partner);
            yield return toil2;
        }
    }
}
