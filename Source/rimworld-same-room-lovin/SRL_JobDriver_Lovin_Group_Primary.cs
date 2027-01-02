using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>
    /// The pawn that starts group lovin'. The other members are listed in the job itself, so they are saved with it:
    /// job.targetQueueA holds the partners and job.targetQueueB their beds, in the same order.
    /// </summary>
    public class JobDriver_Lovin_Group_Primary : JobDriver
    {
        /// <summary>
        /// About how many outcomes a group's members get in one tick as the group ends. Each member gets one with every
        /// other, so they grow with the square of the group's size, and the game goes through every pawn on the map for the
        /// history events of each: 50 partners finishing in one tick froze a colony of 200 for a quarter of a second.
        /// Groups of up to eight still finish together.
        /// </summary>
        private const int OutcomesPerTick = 60;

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

        /// <summary>
        /// The group-outcome setting as this pawn chooses and asks its partners, which the group then keeps (see
        /// <see cref="JobDriver_Lovin_Group_Secondary.groupOutcomes"/>). Not saved: it is set and read within one call.
        /// </summary>
        private GroupOutcomeMode groupOutcomes;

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
                Pawn? partner = partners[i].Pawn;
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
        private bool IsActivePartner(Pawn? partner)
        {
            return partner != null && partner.CurJob != null && partner.CurJob.def == SRL_JobDefOf.SRL_Lovin_Group_Secondary && partner.CurJob.targetA.Thing == pawn;
        }

        /// <summary>
        /// Why <paramref name="partner"/> can't join this pawn's group lovin' in <paramref name="bed"/> now, or null if it
        /// can. Asked when the group starts, as the job giver's checks may be out of date by then: the partner must still
        /// lie in its bed, still count as a lover here (see <see cref="SRL_LovePartnerRelationUtility.WhyNotPartnerHere"/>),
        /// pass every check the job giver makes on a partner (cooldown, other mods' checks), and be able to hold its bed.
        /// </summary>
        private string? WhyCantJoin(Pawn partner, Building_Bed bed)
        {
            if (partner.CurrentBed() != bed)
            {
                return "they have left their bed";
            }
            string? problem = SRL_LovePartnerRelationUtility.WhyNotPartnerHere(pawn, Bed, partner, bed) ?? SRL_JobGiver_DoLovin_Primary.WhyNotWith(pawn, partner);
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
        private bool CanJoin([NotNullWhen(true)] Pawn? partner, [NotNullWhen(true)] Building_Bed? bed)
        {
            string? problem;
            if (partner == null || bed == null || !partner.Spawned || !bed.Spawned || partner.Map != pawn.Map)
            {
                problem = "they or their bed are no longer here";
            }
            else
            {
                problem = WhyCantJoin(partner, bed);
                if (problem == null)
                {
                    return true;
                }
            }
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(partner) + " can't join " + SRL_Diagnostics.Name(pawn) + "'s group lovin': " + problem + ".");
            }
            return false;
        }

        /// <summary>
        /// Whether <paramref name="partner"/>, sharing this pawn's bed or not, can be in its group lovin' (see
        /// <see cref="SRL_Ideoligions.WhyRuledOutOfGroup"/>); diagnostic logging says why not.
        /// </summary>
        private bool CanJoinGroup(Pawn partner, Building_Bed bed)
        {
            string? problem = SRL_Ideoligions.WhyRuledOutOfGroup(pawn, Bed, partner, bed);
            if (problem != null && SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(partner) + " can't join " + SRL_Diagnostics.Name(pawn) + "'s group lovin': " + problem + ".");
            }
            return problem == null;
        }

        /// <summary>
        /// Whether <paramref name="partner"/>, lying in <paramref name="bed"/>, can join alongside the first
        /// <paramref name="count"/> partners in <paramref name="joining"/>: all of them, or with
        /// <paramref name="askedOnly"/>, those in the group now (see
        /// <see cref="SRL_LovePartnerRelationUtility.WhyNotWithMember"/>); diagnostic logging says why not.
        /// </summary>
        private bool CanJoinWith(Pawn partner, Building_Bed bed, List<(Pawn partner, Building_Bed bed)> joining, int count, bool askedOnly)
        {
            // Only ideoligions rule a member out, so there is nothing to ask while they are ignored.
            if (SRL_Ideoligions.Mode == IdeoligionMode.Ignore)
            {
                return true;
            }
            for (int i = 0; i < count; i++)
            {
                (Pawn member, Building_Bed memberBed) = joining[i];
                if (askedOnly && !IsActivePartner(member))
                {
                    continue;
                }
                string? problem = SRL_LovePartnerRelationUtility.WhyNotWithMember(partner, bed, member, memberBed, groupOutcomes);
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
        private HashSet<Pawn>? released;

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
            List<Pawn> active = new List<Pawn>(job.targetQueueA?.Count ?? 0);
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

        /// <summary>
        /// The partners who can still join as the group starts, each with its bed, in the job's order. Between the job
        /// giver's choice and now, a partner can leave its bed, another pawn can reserve that bed, or the job giver's
        /// checks can come out otherwise (no longer lovers, a cooldown, another mod's check, an ideoligion), so each
        /// partner is checked again before any is asked, with the others joining before it. If none can join, a partner
        /// sharing this pawn's bed whom the Ideoligions setting keeps out of group lovin' only is the one returned, with
        /// <paramref name="pairOnly"/> set: the two can still have lovin' as a pair, as in the job giver.
        /// </summary>
        private List<(Pawn partner, Building_Bed bed)> ChooseJoining(out bool pairOnly)
        {
            List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A);
            List<LocalTargetInfo> beds = job.GetTargetQueue(TargetIndex.B);
            List<(Pawn partner, Building_Bed bed)> joining = new List<(Pawn partner, Building_Bed bed)>();
            (Pawn partner, Building_Bed bed) pairOnlyPartner = default;
            for (int i = 0; i < partners.Count && i < beds.Count; i++)
            {
                Pawn? partner = partners[i].Pawn;
                Building_Bed? partnerBed = beds[i].Thing as Building_Bed;
                if (!CanJoin(partner, partnerBed) || !CanJoinWith(partner, partnerBed, joining, joining.Count, askedOnly: false))
                {
                    continue;
                }
                if (!CanJoinGroup(partner, partnerBed))
                {
                    if (pairOnlyPartner.partner == null)
                    {
                        pairOnlyPartner = (partner, partnerBed);
                    }
                    continue;
                }
                joining.Add((partner, partnerBed));
            }
            pairOnly = joining.Count == 0 && pairOnlyPartner.partner != null;
            if (pairOnly)
            {
                joining.Add(pairOnlyPartner);
            }
            return joining;
        }

        /// <summary>
        /// Hands over to lovin' as a pair with <paramref name="partner"/>, the one partner left, lying in
        /// <paramref name="partnerBed"/>, as the job giver gives one partner who can join: lovers sharing a bed then get
        /// vanilla's job, through vanilla's job giver and the mods patching it. With <paramref name="pairOnly"/>, the
        /// partner is one the Ideoligions setting keeps out of group lovin' only (see <see cref="ChooseJoining"/>). Ends
        /// this job if there is no pair job to start.
        /// </summary>
        private void StartAsPair(Pawn partner, Building_Bed partnerBed, bool pairOnly)
        {
            NoGroup(pairOnly
                ? "no partner can join, so " + SRL_Diagnostics.Name(pawn) + " and " + SRL_Diagnostics.Name(partner) + " try lovin' as a pair in their shared bed"
                : "only " + SRL_Diagnostics.Name(partner) + " can still join, so the two try lovin' as a pair");
            Job? pair = SRL_JobGiver_DoLovin_Primary.PairJob(pawn, Bed, partner, partnerBed);
            if (pair != null)
            {
                handedToPair = true;
                pawn.jobs.StartJob(pair, JobCondition.InterruptForced);
            }
            else
            {
                EndJobWith(JobCondition.Incompletable);
            }
        }

        /// <summary>
        /// Asks each partner in <paramref name="joining"/> to join, by starting its part of the group lovin'. Asking a
        /// partner ends its job, and whatever runs then can change another partner's state, so each is checked again
        /// just before it is asked, with the partners already in; one that can't join now keeps its own job. Returns
        /// false if what ran took this pawn away (drafting it, say), once the partners already asked are called off.
        /// </summary>
        private bool AskToJoin(List<(Pawn partner, Building_Bed bed)> joining)
        {
            List<LocalTargetInfo> group = new List<LocalTargetInfo> { pawn };
            group.AddRange(joining.Select(j => (LocalTargetInfo)j.partner));
            for (int i = 0; i < joining.Count; i++)
            {
                (Pawn partner, Building_Bed partnerBed) = joining[i];
                if (i > 0 && !(CanJoin(partner, partnerBed) && CanJoinGroup(partner, partnerBed) && CanJoinWith(partner, partnerBed, joining, i, askedOnly: true)))
                {
                    continue;
                }
                Job newJob = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Group_Secondary, pawn, partnerBed);
                newJob.targetQueueA = new List<LocalTargetInfo>(group);
                partner.jobs.StartJob(newJob, JobCondition.InterruptForced);
                // What runs as the partner's old job ends can take this pawn away too (drafting it, say).
                if (pawn.jobs.curDriver != this)
                {
                    CallOff(joining.Take(i + 1).Select(j => j.partner).ToList());
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The partners in the group once every partner in <paramref name="joining"/> has been asked: asking one can
        /// take an earlier one out again, through what runs as its old job ends. Not a check that a partner's current
        /// job is the one it was given: a job that fails to start goes back to the game's pool, and the partner's next
        /// job can be the same object. Only these partners stay in this job and in each partner's group, and only they
        /// stay reserved.
        /// </summary>
        private List<Pawn> KeepJoined(List<(Pawn partner, Building_Bed bed)> joining)
        {
            List<Pawn> joined = new List<Pawn>();
            List<LocalTargetInfo> joinedBeds = new List<LocalTargetInfo>();
            foreach ((Pawn partner, Building_Bed partnerBed) in joining)
            {
                if (IsActivePartner(partner))
                {
                    joined.Add(partner);
                    joinedBeds.Add(partnerBed);
                }
            }
            List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A);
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
            return joined;
        }

        /// <summary>
        /// Starts the group with the <paramref name="joined"/> partners: records the history events, marks the group
        /// as started for each partner, forms psychic bonds and rolls how long the group lasts. What runs as the events
        /// are recorded can take this pawn or a partner away too: this pawn's partners are then called off, and a
        /// partner taken away is left out, ending this job if none is left.
        /// </summary>
        private void StartGroup(List<Pawn> joined)
        {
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
                JobDriver_Lovin_Group_Secondary partnerDriver = (JobDriver_Lovin_Group_Secondary)partner.jobs.curDriver;
                partnerDriver.groupStarted = true;
                partnerDriver.groupOutcomes = groupOutcomes;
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
            (ticksLeft, float longer) = SRL_ModHooks.LovinDuration(pawn, joined);
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " starts group lovin' with " + SRL_Diagnostics.Names(joined) + ", for " + SRL_Diagnostics.Hours(ticksLeft)
                    + SRL_ModHooks.DescribeDurationFactor(longer) + ".");
            }
        }

        protected override string ReportStringProcessed(string str)
        {
            return SRL_PartnerReport.ForDriver(this, base.ReportStringProcessed(SRL_LovinUtility.ReportString(str)));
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
                // until its lovin' toil lays it down. The checks from here on, other mods' partner checks among them, and
                // vanilla's job giver on the pair path find the pawn's bed by its posture, as they did when the job giver
                // chose the partners, so the pawn lies down now.
                pawn.jobs.posture = PawnPosture.LayingInBed;
                // The members are checked for each other under this setting, so the group keeps it to its end.
                groupOutcomes = SRL_Settings.groupOutcomes;
                // The job giver's checks on this pawn may be out of date too (a cooldown, another mod's start check).
                string? cantStart = SRL_JobGiver_DoLovin_Primary.WhyCantStart(pawn, Bed);
                if (cantStart != null)
                {
                    NoGroup(cantStart);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                List<(Pawn partner, Building_Bed bed)> joining = ChooseJoining(out bool pairOnly);
                if (joining.Count == 0)
                {
                    NoGroup("no partner can join");
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (joining.Count == 1)
                {
                    StartAsPair(joining[0].partner, joining[0].bed, pairOnly);
                    return;
                }
                if (!AskToJoin(joining))
                {
                    return;
                }
                List<Pawn> joined = KeepJoined(joining);
                if (joined.Count == 0)
                {
                    NoGroup("no partner could join");
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                StartGroup(joined);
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
                List<LocalTargetInfo> finalGroup = new List<LocalTargetInfo>(active.Count + 1) { pawn };
                foreach (Pawn partner in active)
                {
                    finalGroup.Add(partner);
                }
                // The partners finish a few at a time, each with an outcome for every other member (see OutcomesPerTick).
                int finishingPerTick = active.Count == 0 ? 1 : Math.Max(1, OutcomesPerTick / active.Count);
                // Partners whose turn in this tick is already over can't finish before the next one. When not all finish
                // together, the first ones are due then too, or they would finish along with the second ones.
                int firstTick = Find.TickManager.TicksGame + (active.Count > finishingPerTick ? 1 : 0);
                for (int i = 0; i < active.Count; i++)
                {
                    // Usually the job already lists the final group. Job.Clone shares the queue, so
                    // replace a different list instead of editing it in place.
                    Job memberJob = active[i].CurJob;
                    if (memberJob.targetQueueA == null || !memberJob.targetQueueA.SequenceEqual(finalGroup))
                    {
                        memberJob.targetQueueA = new List<LocalTargetInfo>(finalGroup);
                    }
                    JobDriver_Lovin_Group_Secondary partnerDriver = (JobDriver_Lovin_Group_Secondary)active[i].jobs.curDriver;
                    partnerDriver.inFinalGroup = true;
                    partnerDriver.finishTick = firstTick + i / finishingPerTick;
                }
                // The starter gets the full outcome with each partner, whatever the setting.
                SRL_LovinUtility.ApplyGroupLovinOutcomes(pawn, active, groupOutcomes: null);
            });
            toil2.socialMode = RandomSocialMode.Off;
            // No lovin' approach changes this toil (SRL_ModHooks.ModifyLovinToil): approaches expect the job's target A
            // to be the partner, and here it is the bed.
            yield return toil2;
        }
    }
}
