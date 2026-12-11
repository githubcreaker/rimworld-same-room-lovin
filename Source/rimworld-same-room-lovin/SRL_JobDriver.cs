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


    /// <summary>
    /// The pawn that starts group lovin'. The other members are listed in the job itself, so they are saved with it:
    /// job.targetQueueA holds the partners and job.targetQueueB their beds, in the same order.
    /// </summary>
    public class JobDriver_Lovin_Group_Primary : JobDriver
    {
        private int ticksLeft;

        /// <summary>
        /// Whether the group has ended: set as the lovin' toil ends, before anyone's outcomes. The game clears this job
        /// only after those, so a partner whose job ends while they are given (something another mod does at the end of
        /// lovin' can down or interrupt it) has still stayed to the end. If something ends this job while they are
        /// given, the game runs the lovin' toil's finish actions again as it clears the job; this also keeps the group
        /// from ending twice. Not saved: it is set and read within one call.
        /// </summary>
        internal bool groupEnded;

        /// <summary>
        /// Whether this job is handing over to lovin' as a pair, which lies down again as it ends, so this job doesn't.
        /// Not saved: it is set and read within one call.
        /// </summary>
        private bool handedToPair;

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

        /// <summary>
        /// Why <paramref name="partner"/> can't join this pawn's group lovin' in <paramref name="bed"/> now, or null if it
        /// can. Asked when the group starts, as the job giver's checks may be out of date by then: the partner must still
        /// lie in its bed, still count as a lover here (see <see cref="SRL_LovePartnerRelationUtility.WhyNotPartnerHere"/>),
        /// pass every check the job giver makes on a partner (cooldown, other mods' checks), and be able to hold its bed.
        /// </summary>
        private string WhyCantJoin(Pawn partner, Building_Bed bed)
        {
            if (partner == null || bed == null || !partner.Spawned || !bed.Spawned || partner.Map != pawn.Map)
            {
                return "they or their bed are no longer here";
            }
            if (partner.CurrentBed() != bed)
            {
                return "they have left their bed";
            }
            string problem = SRL_LovePartnerRelationUtility.WhyNotPartnerHere(pawn, Bed, partner, bed) ?? SRL_JobGiver_DoLovin_Primary.WhyNotWith(pawn, partner);
            if (problem != null)
            {
                return problem;
            }
            if (!partner.CanReserve(bed, bed.SleepingSlotsCount, 0))
            {
                return SRL_Diagnostics.Enabled ? "their bed is reserved by " + SRL_Diagnostics.ReservedBy(partner, bed) : "bed reserved";
            }
            return null;
        }

        /// <summary>Whether <paramref name="partner"/> can join now (see <see cref="WhyCantJoin"/>); diagnostic logging says why not.</summary>
        private bool CanJoin(Pawn partner, Building_Bed bed)
        {
            string problem = WhyCantJoin(partner, bed);
            if (problem != null && SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(partner) + " can't join " + SRL_Diagnostics.Name(pawn) + "'s group lovin': " + problem + ".");
            }
            return problem == null;
        }

        /// <summary>
        /// Whether <paramref name="partner"/>, sharing this pawn's bed or not, can be in its group lovin' (see
        /// <see cref="SRL_Ideoligions.WhyRuledOutOfGroup"/>); diagnostic logging says why not.
        /// </summary>
        private bool CanJoinGroup(Pawn partner, Building_Bed bed)
        {
            string problem = SRL_Ideoligions.WhyRuledOutOfGroup(pawn, Bed, partner, bed);
            if (problem != null && SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(partner) + " can't join " + SRL_Diagnostics.Name(pawn) + "'s group lovin': " + problem + ".");
            }
            return problem == null;
        }

        /// <summary>
        /// Whether <paramref name="partner"/> can join alongside the first <paramref name="count"/> partners in
        /// <paramref name="joining"/>, lying in <paramref name="joiningBeds"/>: all of them, or with
        /// <paramref name="askedOnly"/>, those in the group now (see
        /// <see cref="SRL_LovePartnerRelationUtility.WhyNotWithMember"/>); diagnostic logging says why not.
        /// </summary>
        private bool CanJoinWith(Pawn partner, Building_Bed bed, List<Pawn> joining, List<Building_Bed> joiningBeds, int count, bool askedOnly)
        {
            // Only ideoligions rule a member out, so there is nothing to ask while they are ignored.
            if (SRL_Ideoligions.Mode == IdeoligionMode.Ignore)
            {
                return true;
            }
            for (int i = 0; i < count; i++)
            {
                if (askedOnly && !IsActivePartner(joining[i]))
                {
                    continue;
                }
                string problem = SRL_LovePartnerRelationUtility.WhyNotWithMember(partner, bed, joining[i], joiningBeds[i]);
                if (problem != null)
                {
                    if (SRL_Diagnostics.Enabled)
                    {
                        SRL_Diagnostics.Write(SRL_Diagnostics.Name(partner) + " can't join " + SRL_Diagnostics.Name(pawn) + "'s group lovin': " + problem + ".");
                    }
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Ends the jobs of the <paramref name="asked"/> partners still in this pawn's group, when this pawn was taken
        /// away while asking them. Their group never started, so they get no outcomes. Reads nothing from this job: it
        /// is over, and may already be back in the game's pool.
        /// </summary>
        private void CallOff(List<Pawn> asked)
        {
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s group lovin' can't start: " + SRL_Diagnostics.Name(pawn) + " was interrupted while asking its partners, and is now "
                    + SRL_Diagnostics.Doing(pawn) + ".");
            }
            foreach (Pawn partner in asked)
            {
                if (IsActivePartner(partner))
                {
                    partner.jobs.EndCurrentJob(JobCondition.Incompletable);
                }
            }
        }

        /// <summary>Logs, with diagnostic logging on, why the group can't start.</summary>
        private void NoGroup(string why)
        {
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s group lovin' can't start: " + why + ".");
            }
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

        /// <summary>
        /// The partners taking part in this pawn's group lovin' as it ends: still in it, and in their beds. One still on
        /// its way to its bed has had no lovin' yet, so it counts for no one, as one who left early doesn't.
        /// </summary>
        private List<Pawn> ActivePartners()
        {
            List<Pawn> active = new List<Pawn>();
            if (job.targetQueueA == null)
            {
                return active;
            }
            foreach (LocalTargetInfo target in job.targetQueueA)
            {
                if (IsActivePartner(target.Pawn) && JobDriver_Lovin_Group_Secondary.ReachedBed(target.Pawn))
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
            // As vanilla's KeepLyingDown, except when this job hands over to lovin' as a pair. That job is started
            // directly, not from the queue, and lies down again as it ends, so a lie-down queued here would stay queued
            // and send the pawn back to bed once its next job ends.
            AddFinishAction(delegate
            {
                if (!handedToPair && !pawn.Drafted)
                {
                    pawn.jobs.jobQueue.EnqueueFirst(JobMaker.MakeJob(JobDefOf.LayDown, job.GetTarget(BedInd)));
                }
            });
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
                // The pawn is in its bed (the toil before this one saw to it), but a job starts with the pawn standing,
                // until its lovin' toil lays it down. The checks below, other mods' partner checks among them, and
                // vanilla's job giver on the pair path find the pawn's bed by its posture, as they did when the job giver
                // chose the partners, so the pawn lies down now.
                pawn.jobs.posture = PawnPosture.LayingInBed;
                // The job giver's checks on this pawn may be out of date too (a cooldown, another mod's start check).
                string cantStart = SRL_JobGiver_DoLovin_Primary.WhyCantStart(pawn, Bed);
                if (cantStart != null)
                {
                    NoGroup(cantStart);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A);
                List<LocalTargetInfo> beds = job.GetTargetQueue(TargetIndex.B);
                // Between the job giver's choice and now, a partner can leave its bed, another pawn can reserve that bed,
                // or the job giver's checks can come out otherwise (no longer lovers, a cooldown, another mod's check, an
                // ideoligion), so each partner is checked again before any is asked, with the others joining before it.
                List<Pawn> joining = new List<Pawn>();
                List<Building_Bed> joiningBeds = new List<Building_Bed>();
                Pawn pairOnly = null;
                Building_Bed pairOnlyBed = null;
                for (int i = 0; i < partners.Count && i < beds.Count; i++)
                {
                    Pawn partner = partners[i].Pawn;
                    Building_Bed partnerBed = beds[i].Thing as Building_Bed;
                    if (!CanJoin(partner, partnerBed) || !CanJoinWith(partner, partnerBed, joining, joiningBeds, joining.Count, askedOnly: false))
                    {
                        continue;
                    }
                    if (!CanJoinGroup(partner, partnerBed))
                    {
                        if (pairOnly == null)
                        {
                            pairOnly = partner;
                            pairOnlyBed = partnerBed;
                        }
                        continue;
                    }
                    joining.Add(partner);
                    joiningBeds.Add(partnerBed);
                }
                // A partner sharing this pawn's bed whom the Ideoligions setting keeps out of group lovin' only can still
                // have lovin' with it as a pair, as in the job giver.
                if (joining.Count == 0 && pairOnly != null)
                {
                    joining.Add(pairOnly);
                    joiningBeds.Add(pairOnlyBed);
                }
                if (joining.Count == 0)
                {
                    NoGroup("no partner can join");
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // With one partner left, the two try lovin' as a pair, as the job giver gives one partner who can join:
                // lovers sharing a bed then get vanilla's job, through vanilla's job giver and the mods patching it.
                if (joining.Count == 1)
                {
                    NoGroup(joining[0] == pairOnly
                        ? "no partner can join, so " + SRL_Diagnostics.Name(pawn) + " and " + SRL_Diagnostics.Name(pairOnly) + " try lovin' as a pair in their shared bed"
                        : "only " + SRL_Diagnostics.Name(joining[0]) + " can still join, so the two try lovin' as a pair");
                    Job pair = SRL_JobGiver_DoLovin_Primary.PairJob(pawn, Bed, joining[0], joiningBeds[0]);
                    if (pair != null)
                    {
                        handedToPair = true;
                        pawn.jobs.StartJob(pair, JobCondition.InterruptForced);
                    }
                    else
                    {
                        EndJobWith(JobCondition.Incompletable);
                    }
                    return;
                }
                List<LocalTargetInfo> group = new List<LocalTargetInfo> { pawn };
                group.AddRange(joining.Select(p => (LocalTargetInfo)p));
                for (int i = 0; i < joining.Count; i++)
                {
                    // Asking a partner ends its job, and whatever runs then can change another partner's state, so each
                    // is checked again just before it is asked, with the partners already in. One that can't join now
                    // keeps its own job.
                    if (i > 0 && !(CanJoin(joining[i], joiningBeds[i]) && CanJoinGroup(joining[i], joiningBeds[i]) && CanJoinWith(joining[i], joiningBeds[i], joining, joiningBeds, i, askedOnly: true)))
                    {
                        continue;
                    }
                    Job newJob = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Group_Secondary, pawn, joiningBeds[i]);
                    newJob.targetQueueA = new List<LocalTargetInfo>(group);
                    joining[i].jobs.StartJob(newJob, JobCondition.InterruptForced);
                    // What runs as the partner's old job ends can take this pawn away too (drafting it, say).
                    if (pawn.jobs.curDriver != this)
                    {
                        CallOff(joining.GetRange(0, i + 1));
                        return;
                    }
                }
                // The group is who is in it once every partner has been asked: asking one can take an earlier one out
                // again, through what runs as its old job ends. Not a check that a partner's current job is the one it
                // was given: a job that fails to start goes back to the game's pool, and the partner's next job can be
                // the same object.
                List<Pawn> joined = new List<Pawn>();
                List<LocalTargetInfo> joinedBeds = new List<LocalTargetInfo>();
                for (int i = 0; i < joining.Count; i++)
                {
                    if (IsActivePartner(joining[i]))
                    {
                        joined.Add(joining[i]);
                        joinedBeds.Add(joiningBeds[i]);
                    }
                }
                // Only partners who joined stay in this job and in each partner's group, and only they are reserved.
                if (joined.Count < partners.Count)
                {
                    foreach (LocalTargetInfo target in partners)
                    {
                        Pawn partner = target.Pawn;
                        if (partner != null && !joined.Contains(partner) && pawn.Map.reservationManager.ReservedBy(partner, pawn, job))
                        {
                            pawn.Map.reservationManager.Release(partner, pawn, job);
                        }
                    }
                    job.targetQueueA = joined.Select(p => (LocalTargetInfo)p).ToList();
                    job.targetQueueB = joinedBeds;
                }
                if (joined.Count < joining.Count)
                {
                    List<LocalTargetInfo> joinedGroup = new List<LocalTargetInfo>(job.targetQueueA);
                    joinedGroup.Insert(0, pawn);
                    foreach (Pawn partner in joined)
                    {
                        partner.CurJob.targetQueueA = new List<LocalTargetInfo>(joinedGroup);
                    }
                }
                if (joined.Count == 0)
                {
                    NoGroup("no partner could join");
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // One InitiatedLovin for each partner, as vanilla records one for each lovin' it starts. What runs then
                // can take this pawn or a partner away too, so each is checked before its event.
                foreach (Pawn partner in joined)
                {
                    if (pawn.jobs.curDriver != this)
                    {
                        break;
                    }
                    if (IsActivePartner(partner))
                    {
                        Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.InitiatedLovin, pawn.Named(HistoryEventArgsNames.Doer)));
                    }
                }
                if (pawn.jobs.curDriver != this)
                {
                    CallOff(joined);
                    return;
                }
                joined.RemoveAll(partner => !IsActivePartner(partner));
                if (joined.Count == 0)
                {
                    NoGroup("no partner is still in it");
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                foreach (Pawn partner in joined)
                {
                    ((JobDriver_Lovin_Group_Secondary)partner.jobs.curDriver).groupStarted = true;
                }
                // Psychic bonds only now that the group is final, so a partner who was asked but didn't join bonds with no
                // one, and only for members who have reached their beds: one still on its way bonds when it gets there
                // (see JobDriver_Lovin_Group_Secondary.BondWithGroup), and not at all if it leaves first.
                List<Pawn> inBed = new List<Pawn>();
                foreach (Pawn partner in joined)
                {
                    if (JobDriver_Lovin_Group_Secondary.TakesPart(partner, pawn))
                    {
                        JobDriver_Lovin_Group_Secondary.BondWithGroup(pawn, partner, inBed);
                        inBed.Add(partner);
                    }
                }
                // Rolled only now that the group starts, as lovin' between two pawns rolls once it starts.
                float longer = SRL_ModHooks.LovinDurationFactor(pawn, joined);
                ticksLeft = (int)(SRL_LovinUtility.RandomLovinDurationTicks() * longer);
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " starts group lovin' with " + SRL_Diagnostics.Names(joined) + ", for " + SRL_Diagnostics.Hours(ticksLeft)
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
                if (groupEnded)
                {
                    return;
                }
                groupEnded = true;
                // The group as it ends: this pawn and the partners still taking part. Each of those partners gets
                // this final list in its own job and is marked as counted, so a partner who left early counts for
                // nobody and gets no outcomes itself.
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
                    ((JobDriver_Lovin_Group_Secondary)partner.jobs.curDriver).inFinalGroup = true;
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

        /// <summary>
        /// Whether this job's hold on its bed has been checked since the job started or was loaded. Not saved: v1.4.0
        /// and earlier didn't reserve the bed, and a job loaded from their saves resumes without
        /// <see cref="TryMakePreToilReservations"/>, so each job checks once.
        /// </summary>
        private bool bedChecked;

        /// <summary>
        /// Whether this pawn's outcomes have been given. If something ends this job while they are given (another
        /// mod's end-of-lovin' callback that drafts or downs the pawn), the game runs the lovin' toil's finish actions
        /// again as it clears the job; this keeps the pawn from getting them twice. Not saved: it is set and read
        /// within one call.
        /// </summary>
        private bool outcomesGiven;

        /// <summary>
        /// Whether the group has started: the starter sets it once every partner has been asked. A partner whose group
        /// never started, as the starter was interrupted while asking its partners, gets no outcomes. Saved, and true
        /// when missing: a group is saved only once it has started, and v1.4.0 and earlier didn't save it.
        /// </summary>
        internal bool groupStarted;

        /// <summary>
        /// Whether this pawn has reached its bed for the lovin'. A partner can join while still on its way there (its
        /// sleeping spot can change, as when the bed gets another owner), and bonds only once there. Saved, and true when
        /// missing: v1.4.0 and earlier bonded at the start.
        /// </summary>
        private bool arrived;

        /// <summary>
        /// Whether the starter counted this pawn in the group as it ended. Only then does this pawn get its outcomes, so
        /// it and the starter agree on who took part. The starter counts a partner by its job's target, which another mod
        /// could change while the lovin' goes on; this pawn then leaves at its next tick, with outcomes only if the group
        /// ended before the change. Saved, and true when missing, as in saves made before it was saved. As the job
        /// finishes loading, it is set back to false while the starter still leads a group with this pawn in it, so only
        /// a group that had ended before the save counts this pawn.
        /// </summary>
        internal bool inFinalGroup;

        /// <summary>Whether <paramref name="member"/> has reached its bed for the group lovin' it is in.</summary>
        internal static bool ReachedBed(Pawn member)
        {
            return member?.jobs?.curDriver is JobDriver_Lovin_Group_Secondary driver && driver.arrived;
        }

        /// <summary>Whether <paramref name="member"/> takes part in <paramref name="starter"/>'s started group lovin' and has reached its bed.</summary>
        internal static bool TakesPart(Pawn member, Pawn starter)
        {
            return member != null && member.jobs?.curDriver is JobDriver_Lovin_Group_Secondary driver && driver.initiator == starter && driver.groupStarted && driver.arrived
                   && starter.CurJob != null && starter.CurJob.def == SRL_JobDefOf.SRL_Lovin_Group_Primary;
        }

        /// <summary>
        /// Psychic bonds for <paramref name="member"/>, now taking part in <paramref name="starter"/>'s group lovin': with
        /// the starter, and with each of <paramref name="others"/> also taking part, from the side of each of the two that
        /// gets the full outcome with the other. Vanilla's lovin' tries one bond, from the starter's side; a bond forms
        /// the same way from either side, so trying both never forms a second. What runs as a bond forms can take a pawn
        /// away, so both are checked before each one.
        /// </summary>
        internal static void BondWithGroup(Pawn starter, Pawn member, IEnumerable<Pawn> others)
        {
            if (!TakesPart(member, starter))
            {
                return;
            }
            SRL_LovinUtility.TryCreatePsychicBond(starter, member);
            if (!TakesPart(member, starter))
            {
                return;
            }
            SRL_LovinUtility.TryCreatePsychicBond(member, starter);
            foreach (Pawn other in others)
            {
                if (other == member || other == starter)
                {
                    continue;
                }
                if (SRL_LovinUtility.GetsFullGroupOutcome(member, other) && TakesPart(member, starter) && TakesPart(other, starter))
                {
                    SRL_LovinUtility.TryCreatePsychicBond(member, other);
                }
                if (SRL_LovinUtility.GetsFullGroupOutcome(other, member) && TakesPart(member, starter) && TakesPart(other, starter))
                {
                    SRL_LovinUtility.TryCreatePsychicBond(other, member);
                }
            }
        }

        /// <summary>
        /// Makes sure this pawn holds its bed, reserving it if no one does. False if another pawn holds it, which can
        /// only happen to a job loaded from a v1.4.0 or earlier save.
        /// </summary>
        private bool HoldBed()
        {
            Building_Bed bed = job.GetTarget(BedInd).Thing as Building_Bed;
            if (bed == null || pawn.Map.reservationManager.ReservedBy(bed, pawn, job))
            {
                return true;
            }
            return pawn.Reserve(bed, job, bed.SleepingSlotsCount, 0, null, errorOnFailed: false);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ticksLeft, "ticksLeft", 0);
            Scribe_Values.Look(ref groupStarted, "groupStarted", defaultValue: true);
            Scribe_Values.Look(ref arrived, "arrived", defaultValue: true);
            Scribe_Values.Look(ref inFinalGroup, "inFinalGroup", defaultValue: true);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && InitiatorStillLeading())
            {
                inFinalGroup = false;
            }
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // Holds its own bed during the lovin', as both sides of vanilla's lovin' do.
            Building_Bed bed = job.GetTarget(BedInd).Thing as Building_Bed;
            return bed == null || pawn.Reserve(bed, job, bed.SleepingSlotsCount, 0, null, errorOnFailed);
        }

        /// <summary>
        /// Whether the starter still leads the group lovin' with this pawn in it: its job is still the group's, the group
        /// hasn't ended (see <see cref="JobDriver_Lovin_Group_Primary.groupEnded"/>), and its partners include this pawn.
        /// Another mod could make this job name the starter of another group, which never took this pawn in.
        /// </summary>
        private bool InitiatorStillLeading()
        {
            Pawn starter = initiator;
            Job starterJob = starter?.CurJob;
            if (starterJob == null || starterJob.def != SRL_JobDefOf.SRL_Lovin_Group_Primary || starterJob.targetQueueA == null
                || (starter.jobs.curDriver is JobDriver_Lovin_Group_Primary leader && leader.groupEnded))
            {
                return false;
            }
            // Checked every tick, so it builds no list.
            List<LocalTargetInfo> partners = starterJob.targetQueueA;
            for (int i = 0; i < partners.Count; i++)
            {
                if (partners[i].Pawn == pawn)
                {
                    return true;
                }
            }
            return false;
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
                arrived = true;
                // Psychic bonds: arriving before the group has started, this pawn bonds when the starter starts it.
                if (groupStarted)
                {
                    BondWithGroup(initiator, pawn, OtherMembers());
                }
            };
            toil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil;

            Toil toil2 = Toils_LayDown.LayDown(BedInd, hasBed: true, lookForOtherJobs: false, canSleep: false, gainRestAndHealth: false);
            toil2.FailOn(() => !InitiatorStillLeading());
            toil2.AddPreTickAction(delegate
            {
                if (!bedChecked)
                {
                    bedChecked = true;
                    if (!HoldBed())
                    {
                        if (SRL_Diagnostics.Enabled)
                        {
                            SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " leaves " + SRL_Diagnostics.Name(initiator) + "'s group lovin': " + SRL_Diagnostics.Name(pawn) + "'s bed is reserved by "
                                + SRL_Diagnostics.ReservedBy(pawn, job.GetTarget(BedInd).Thing) + ".");
                        }
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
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
                // leaves it out of the final group, so no one else gets any with it either. Nor for a pawn the starter
                // didn't count as the group ended (see inFinalGroup). A group that never started gives none.
                if (!groupStarted || InitiatorStillLeading() || outcomesGiven || !inFinalGroup)
                {
                    return;
                }
                // The group has ended. The starter has replaced this job's list with the members still taking part.
                outcomesGiven = true;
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
