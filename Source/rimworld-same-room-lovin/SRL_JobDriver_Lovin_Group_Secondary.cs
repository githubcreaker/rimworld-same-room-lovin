using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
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

        private Pawn? initiator => (Pawn)(Thing)job.GetTarget(InitiatorInd);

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

        /// <summary>
        /// The tick this pawn finishes at, once the group has ended with it in it. The starter sets it as it sets
        /// <see cref="inFinalGroup"/>, so that a large group's members finish over several ticks rather than all in one.
        /// Something that ends this job before then, such as drafting the pawn, gives it its outcomes at once. Saved, and 0
        /// when missing or when the starter didn't count this pawn, which then finishes at its next tick.
        /// </summary>
        internal int finishTick;

        /// <summary>
        /// The group-outcome setting as the group started, which this pawn's outcomes and psychic bonds go by. The members
        /// were checked for each other under it as the group started (see
        /// <see cref="SRL_LovePartnerRelationUtility.WhyNotWithMember"/>), so a change to the setting applies to groups
        /// started after it. The starter sets it as it sets <see cref="groupStarted"/>. Saved, and the current setting
        /// when missing, as in saves made with v1.5.1 and earlier.
        /// </summary>
        internal GroupOutcomeMode groupOutcomes;

        /// <summary>Whether <paramref name="member"/> has reached its bed for the group lovin' it is in.</summary>
        internal static bool ReachedBed(Pawn? member)
        {
            return member?.jobs?.curDriver is JobDriver_Lovin_Group_Secondary driver && driver.arrived;
        }

        /// <summary>Whether <paramref name="member"/> takes part in <paramref name="starter"/>'s started group lovin' and has reached its bed.</summary>
        internal static bool TakesPart(Pawn? member, Pawn starter)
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
            if (!TakesPart(member, starter))
            {
                return;
            }
            // The group-outcome setting as the group started, the same in every member's job.
            GroupOutcomeMode groupOutcomes = ((JobDriver_Lovin_Group_Secondary)member.jobs.curDriver).groupOutcomes;
            foreach (Pawn other in others)
            {
                if (other == member || other == starter)
                {
                    continue;
                }
                if (SRL_LovinUtility.GetsFullGroupOutcome(member, other, groupOutcomes) && TakesPart(member, starter) && TakesPart(other, starter))
                {
                    SRL_LovinUtility.TryCreatePsychicBond(member, other);
                }
                if (SRL_LovinUtility.GetsFullGroupOutcome(other, member, groupOutcomes) && TakesPart(member, starter) && TakesPart(other, starter))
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
            Building_Bed? bed = job.GetTarget(BedInd).Thing as Building_Bed;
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
            Scribe_Values.Look(ref finishTick, "finishTick", 0);
            // Always written, as the default is the current setting, which can differ when the save is loaded.
            Scribe_Values.Look(ref groupOutcomes, "groupOutcomes", SRL_Settings.groupOutcomes, forceSave: true);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && InitiatorStillLeading())
            {
                inFinalGroup = false;
            }
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // Holds its own bed during the lovin', as both sides of vanilla's lovin' do.
            Building_Bed? bed = job.GetTarget(BedInd).Thing as Building_Bed;
            return bed == null || pawn.Reserve(bed, job, bed.SleepingSlotsCount, 0, null, errorOnFailed);
        }

        /// <summary>
        /// Whether the starter still leads the group lovin' with this pawn in it: its job is still the group's, the group
        /// hasn't ended (see <see cref="JobDriver_Lovin_Group_Primary.groupEnded"/>), and its partners include this pawn.
        /// Another mod could make this job name the starter of another group, which never took this pawn in.
        /// </summary>
        private bool InitiatorStillLeading()
        {
            Pawn? starter = initiator;
            if (starter?.CurJob is not Job starterJob || starterJob.def != SRL_JobDefOf.SRL_Lovin_Group_Primary || starterJob.targetQueueA == null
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
            List<Pawn> others = new List<Pawn>(job.targetQueueA?.Count > 1 ? job.targetQueueA.Count - 1 : 1);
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
                Pawn? member = target.Pawn;
                if (member != null && member != pawn)
                {
                    others.Add(member);
                }
            }
            return others;
        }

        protected override string ReportStringProcessed(string str)
        {
            return SRL_PartnerReport.ForDriver(this, base.ReportStringProcessed(SRL_LovinUtility.ReportString(str)));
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
                if (groupStarted && initiator is Pawn starter)
                {
                    BondWithGroup(starter, pawn, OtherMembers());
                }
            };
            toil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil;

            Toil toil2 = Toils_LayDown.LayDown(BedInd, hasBed: true, lookForOtherJobs: false, canSleep: false, gainRestAndHealth: false);
            toil2.FailOn(() => !InitiatorStillLeading() && Find.TickManager.TicksGame >= finishTick);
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
                SRL_LovinUtility.ApplyGroupLovinOutcomes(pawn, OtherMembers(), groupOutcomes);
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
