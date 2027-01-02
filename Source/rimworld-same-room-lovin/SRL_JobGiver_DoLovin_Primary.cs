using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using System;
using System.Collections.Generic;
using System.Text;

namespace SameRoomLovin
{
    class SRL_JobGiver_DoLovin_Primary : ThinkNode_JobGiver
    {
        /// <summary>
        /// Vanilla's own lovin' job giver. Lovers sharing a bed get their job from it, so mods that patch it apply,
        /// except while Intimacy, which replaces vanilla's lovin', is active (see <see cref="SRL_ModHooks"/>).
        /// </summary>
        private static readonly JobGiver_DoLovin vanillaDoLovin = new JobGiver_DoLovin();

        protected override Job? TryGiveJob(Pawn pawn)
        {
            int groupChance = SRL_Settings.groupChance;


            string? cantStart = WhyCantStart(pawn, pawn.CurrentBed());
            if (cantStart != null)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.Write(Name(pawn) + " starts no lovin': " + cantStart + ".");
                }
                return null;
            }
            // The lovers in this pawn's room that the room search allows (see SRL_LovePartnerRelationUtility), with each
            // one's mean time between lovin'. Whether each can have lovin' now is checked below, as the partner is chosen.
            Dictionary<Pawn, float> partnerMtbHours = new Dictionary<Pawn, float>();
            Dictionary<Pawn, Building_Bed>? partnersInMyRoom = SRL_LovePartnerRelationUtility.FindPartnersInMyRoom(pawn, null, partnerMtbHours);
            if (partnersInMyRoom == null)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.Write(Name(pawn) + " starts no lovin': no lover here can have lovin' now (the last room check says why).");
                }
                return null;
            }

            // While this mod is being prepared for removal, only lovers sharing a bed are found, and they get vanilla's
            // job as a pair, as beds for more than two could otherwise give them this mod's group job.
            if (SRL_Removal.Preparing || Rand.RangeInclusive(1, 100) > groupChance)
            {
                // The partner is chosen at random among the lovers who can have lovin' now: one who can't (on cooldown,
                // reserved, ruled out by another mod) would otherwise cost the pawn its chance whenever it was chosen.
                // Each is as likely as its own chance of lovin' with the pawn makes it, its share of the hourly roll's
                // chance (see MtbHoursWithFreeLovers). Weighted reservoir sampling, so the choice allocates nothing.
                KeyValuePair<Pawn, Building_Bed> chosen = default(KeyValuePair<Pawn, Building_Bed>);
                float totalChance = 0f;
                foreach (KeyValuePair<Pawn, Building_Bed> partner in partnersInMyRoom)
                {
                    string? problem = WhyNotWith(pawn, partner.Key);
                    if (problem != null)
                    {
                        if (SRL_Diagnostics.Enabled)
                        {
                            SRL_Diagnostics.Write(Name(pawn) + " starts no lovin' with " + Name(partner.Key) + ": " + problem + ".");
                        }
                        continue;
                    }
                    float chance = HourlyChance(partnerMtbHours[partner.Key]);
                    totalChance += chance;
                    if (Rand.Chance(chance / totalChance))
                    {
                        chosen = partner;
                    }
                }
                return chosen.Key == null ? null : PairJob(pawn, pawn.CurrentBed(), chosen.Key, chosen.Value);
            }

            // Group lovin': the partners and their beds travel in the job's target queues, so they are saved with it.
            // The job is made once a second partner can join: with only one, the pawn tries lovin' with that partner as a
            // pair, so lovers sharing a bed still get vanilla's job.
            StringBuilder? log = SRL_Diagnostics.Enabled ? new StringBuilder(Name(pawn) + " rolled group lovin' (" + groupChance + "% chance).") : null;
            Building_Bed bed = pawn.CurrentBed();
            KeyValuePair<Pawn, Building_Bed> first = default(KeyValuePair<Pawn, Building_Bed>);
            // A partner sharing the pawn's bed whom the Ideoligions setting keeps out of group lovin' only: if no one else
            // can join, the two try lovin' as a pair.
            KeyValuePair<Pawn, Building_Bed> pairOnly = default(KeyValuePair<Pawn, Building_Bed>);
            Job? job = null;
            // The partners who joined so far count only for ideoligions (see WhyNotWithMembers), so they are kept only
            // while ideoligions are followed.
            List<(Pawn partner, Building_Bed bed)>? joined = SRL_Ideoligions.Mode == IdeoligionMode.Ignore ? null : new List<(Pawn partner, Building_Bed bed)>();
            foreach (KeyValuePair<Pawn, Building_Bed> partner in partnersInMyRoom)
            {
                string? problem = WhyNotWith(pawn, partner.Key) ?? WhyNotWithMembers(partner.Key, partner.Value, joined);
                if (problem != null)
                {
                    log?.Append(' ').Append(Name(partner.Key)).Append(" can't join: ").Append(problem).Append('.');
                    continue;
                }
                problem = SRL_Ideoligions.WhyRuledOutOfGroup(pawn, bed, partner.Key, partner.Value);
                if (problem != null)
                {
                    log?.Append(' ').Append(Name(partner.Key)).Append(" can't join: ").Append(problem).Append('.');
                    if (pairOnly.Key == null)
                    {
                        pairOnly = partner;
                    }
                    continue;
                }
                log?.Append(' ').Append(Name(partner.Key)).Append(" joins.");
                joined?.Add((partner.Key, partner.Value));
                if (first.Key == null)
                {
                    first = partner;
                    continue;
                }
                if (job == null)
                {
                    job = JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Group_Primary, bed);
                    job.GetTargetQueue(TargetIndex.A).Add(first.Key);
                    job.GetTargetQueue(TargetIndex.B).Add(first.Value);
                }
                job.GetTargetQueue(TargetIndex.A).Add(partner.Key);
                job.GetTargetQueue(TargetIndex.B).Add(partner.Value);
            }
            if (log != null)
            {
                SRL_Diagnostics.Write(log.Append(job != null ? " They get this mod's group lovin' job."
                    // Only an attempt: vanilla's job giver, or a mod patching it, may still give no job. PairJob's own
                    // message says what came of it.
                    : first.Key != null ? " Only " + Name(first.Key) + " can join, so the two try lovin' as a pair."
                    : pairOnly.Key != null ? " No one can join, so " + Name(pawn) + " and " + Name(pairOnly.Key) + " try lovin' as a pair in their shared bed."
                    : " No one can join, so no lovin'.").ToString());
            }
            KeyValuePair<Pawn, Building_Bed> pair = first.Key != null ? first : pairOnly;
            if (job == null && pair.Key != null)
            {
                return PairJob(pawn, bed, pair.Key, pair.Value);
            }
            return job;
        }

        /// <summary>
        /// Lovin' between <paramref name="pawn"/>, who lies in <paramref name="bed"/>, and <paramref name="partner"/>, who lies in
        /// <paramref name="partnerBed"/>: vanilla's job when they share a bed (unless Intimacy is active), else this mod's.
        /// Also used by group lovin' left with one partner when it starts.
        /// </summary>
        internal static Job? PairJob(Pawn pawn, Building_Bed bed, Pawn partner, Building_Bed partnerBed)
        {
            bool sharedBed = partnerBed == bed;
            // Intimacy replaces vanilla's lovin', so vanilla's job would give these lovers nothing of Intimacy's.
            if (sharedBed && !SRL_ModHooks.IntimacyActive)
            {
                return VanillaLovinJob(pawn, partner);
            }
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(Name(pawn) + " gets this mod's lovin' job with " + Name(partner)
                    + (sharedBed ? ", in a shared bed: Intimacy is active, and it replaces vanilla's lovin'." : ", in separate beds."));
            }
            return JobMaker.MakeJob(SRL_JobDefOf.SRL_Lovin_Standard, partner, bed);
        }

        private static string Name(Pawn? pawn)
        {
            return SRL_Diagnostics.Name(pawn);
        }

        /// <summary>
        /// Why <paramref name="partner"/>, lying in <paramref name="partnerBed"/>, can't join a group whose other partners
        /// so far are <paramref name="members"/>, each with its bed, or null if it can (see
        /// <see cref="SRL_LovePartnerRelationUtility.WhyNotWithMember"/>). Only ideoligions rule a member out, so
        /// <paramref name="members"/> is null while they are ignored.
        /// </summary>
        internal static string? WhyNotWithMembers(Pawn partner, Building_Bed partnerBed, List<(Pawn partner, Building_Bed bed)>? members)
        {
            if (members == null)
            {
                return null;
            }
            foreach ((Pawn member, Building_Bed memberBed) in members)
            {
                // The group's start checks again, under the setting then (see JobDriver_Lovin_Group_Primary.groupOutcomes).
                string? problem = SRL_LovePartnerRelationUtility.WhyNotWithMember(partner, partnerBed, member, memberBed, SRL_Settings.groupOutcomes);
                if (problem != null)
                {
                    return problem;
                }
            }
            return null;
        }

        /// <summary>
        /// Why <paramref name="pawn"/>, lying in <paramref name="bed"/>, can't start lovin' now, or null if it can. The
        /// details are worked out only for diagnostic logging. Also asked again when group lovin' starts.
        /// </summary>
        internal static string? WhyCantStart(Pawn pawn, Building_Bed? bed)
        {
            if (Find.TickManager.TicksGame < pawn.mindState.canLovinTick)
            {
                return SRL_Diagnostics.Enabled ? "on lovin' cooldown for another " + SRL_Diagnostics.CooldownLeft(pawn) : "cooldown";
            }
            if (bed == null)
            {
                return "not in a bed";
            }
            if (bed.Medical)
            {
                return "in a hospital bed";
            }
            if (!pawn.health.capacities.CanBeAwake)
            {
                return "can't be awake";
            }
            string? duty = WhyOnDuty(pawn);
            if (duty != null)
            {
                return duty;
            }
            return SameRoomLovinAPI.WhyRuledOutStarting(pawn);
        }

        /// <summary>
        /// Why <paramref name="pawn"/>'s lord keeps it from lovin', or null if it doesn't. Lords that leave no time for long
        /// needs keep pawns from going to rest (vanilla's JobGiver_GetRest checks the same): pawns leaving the map when
        /// their quest ends, boarding a shuttle or forming a caravan. Lovin' would hold them up for as long. Vanilla's own
        /// lovin' doesn't check this, but it only finds a lover in the same bed, where this mod finds one in the room.
        /// </summary>
        internal static string? WhyOnDuty(Pawn pawn)
        {
            LordToil? toil = pawn.GetLord()?.CurLordToil;
            if (toil == null || toil.AllowSatisfyLongNeeds)
            {
                return null;
            }
            return SRL_Diagnostics.Enabled ? "on a duty that leaves no time for long needs (" + toil.GetType().Name + ")" : "on duty";
        }

        /// <summary>
        /// The chance of lovin' in an hour for a pair with a mean of <paramref name="mtbHours"/> hours between lovin', as
        /// the game's hourly roll (Rand.MTBEventOccurs) gives it: at most 1, which it is for any mean under an hour, as
        /// with Royalty's psychic love.
        /// </summary>
        private static float HourlyChance(float mtbHours)
        {
            return Math.Min(1f, 1f / mtbHours);
        }

        /// <summary>
        /// The mean time between lovin', in hours, for <paramref name="pawn"/> with those of <paramref name="partners"/>
        /// who can have lovin' now (see <see cref="WhyNotWith"/>), whose own are in <paramref name="partnerMtbHours"/>; -1
        /// when none can. Its chance per hour is the average of theirs (see <see cref="HourlyChance"/>), as if the pawn
        /// picked one of them at random each hour and rolled vanilla's chance for the two. The job giver then picks a
        /// pair's partner in proportion to each one's chance, so the roll and the partner agree, and a lover who can't have
        /// lovin' now changes neither. More lovers don't make lovin' more frequent. For diagnostic logging,
        /// <paramref name="notNow"/>, when it isn't null, is filled with the others and why.
        /// </summary>
        internal static float MtbHoursWithFreeLovers(Pawn pawn, Dictionary<Pawn, Building_Bed>? partners, Dictionary<Pawn, float> partnerMtbHours,
            Dictionary<Pawn, string>? notNow)
        {
            if (partners == null)
            {
                return -1f;
            }
            int free = 0;
            float totalChance = 0f;
            foreach (Pawn partner in partners.Keys)
            {
                string? problem = WhyNotWith(pawn, partner);
                if (problem == null)
                {
                    free++;
                    totalChance += HourlyChance(partnerMtbHours[partner]);
                }
                else if (notNow != null)
                {
                    notNow[partner] = problem;
                }
            }
            return free == 0 ? -1f : free / totalChance;
        }

        /// <summary>
        /// Why <paramref name="pawn"/> can't start lovin' with <paramref name="partner"/> now, or null if it can.
        /// The details are worked out only for diagnostic logging. Also asked again when group lovin' starts.
        /// </summary>
        internal static string? WhyNotWith(Pawn pawn, Pawn? partner)
        {
            if (partner == null)
            {
                return "gone";
            }
            if (!partner.health.capacities.CanBeAwake)
            {
                return "they can't be awake";
            }
            // A group's starter reserves its partners but no one reserves it, so check for lovin' itself: starting
            // lovin' with a pawn already in some would end that.
            if (SameRoomLovinAPI.IsLovinJob(partner.CurJobDef))
            {
                return "they are in lovin' already";
            }
            if (Find.TickManager.TicksGame < partner.mindState.canLovinTick)
            {
                return SRL_Diagnostics.Enabled ? "they are on lovin' cooldown for another " + SRL_Diagnostics.CooldownLeft(partner) : "cooldown";
            }
            string? duty = WhyOnDuty(partner);
            if (duty != null)
            {
                return SRL_Diagnostics.Enabled ? "they are " + duty : duty;
            }
            string? ruledOut = SameRoomLovinAPI.WhyRuledOutPartner(pawn, partner);
            if (ruledOut != null)
            {
                return ruledOut;
            }
            if (!pawn.CanReserve(partner))
            {
                return SRL_Diagnostics.Enabled ? "they are reserved by " + SRL_Diagnostics.ReservedBy(pawn, partner) : "reserved";
            }
            if (!partner.CanReserve(pawn))
            {
                return SRL_Diagnostics.Enabled ? "they can't reserve " + Name(pawn) + ", who is reserved by " + SRL_Diagnostics.ReservedBy(partner, pawn) : "reserved";
            }
            return null;
        }

        /// <summary>
        /// Lovin' with <paramref name="partner"/>, who shares <paramref name="pawn"/>'s bed: vanilla's own job
        /// (JobDefOf.Lovin, run by JobDriver_Lovin), as the game gives it without this mod, so mods that change vanilla's
        /// lovin' work for these lovers. Null when vanilla's job giver, or a mod patching it, gives no job.
        /// </summary>
        /// <remarks>
        /// In a bed for three or more, vanilla's job giver decides about the first of the pawn's lovers lying in it
        /// (LovePartnerRelationUtility.GetPartnerInMyBed), not about the partner chosen here. While Harmony is loaded
        /// and its patch works, the bed lists the partner chosen here first while the job giver is asked
        /// (<see cref="SRL_BedOrder"/>), so the job giver, and every mod's patch on it, decide about that partner.
        /// Should a mod's patch still give the job with another lover, the job is turned to the partner chosen here,
        /// keeping whatever the patch set on it; a later patch that checked that job judged the other lover, as the job
        /// is turned only once all of them have run. Without Harmony no mod can patch the job giver, and it decides
        /// about the first lover: when it gives no job, and that lover is another one who can't have lovin' with the
        /// pawn now by this mod's own rules, such as one on lovin' cooldown, the pawn gets the job the job giver makes,
        /// with the partner chosen here. Vanilla's checks for the pawn and this partner are among this mod's own, which
        /// were done already.
        /// </remarks>
        private static Job? VanillaLovinJob(Pawn pawn, Pawn partner)
        {
            Building_Bed? bed = pawn.CurrentBed();
            Job? job = SRL_BedOrder.AskListingFirst(vanillaDoLovin, pawn, bed, partner);
            if (job == null && !SRL_BedOrder.HarmonyLoaded)
            {
                Pawn? vanillaPick = LovePartnerRelationUtility.GetPartnerInMyBed(pawn);
                string? pickProblem = vanillaPick == null || vanillaPick == partner || bed == null ? null
                    : SRL_LovePartnerRelationUtility.WhyNotPartnerHere(pawn, bed, vanillaPick, bed) ?? WhyNotWith(pawn, vanillaPick);
                if (pickProblem != null)
                {
                    if (SRL_Diagnostics.Enabled)
                    {
                        SRL_Diagnostics.Write(Name(pawn) + " shares a bed with " + Name(partner) + ", but vanilla's lovin' job giver decides about " + Name(vanillaPick)
                            + ", the first of " + Name(pawn) + "'s lovers in that bed, and gives no job: " + Name(vanillaPick) + " can't have lovin' with " + Name(pawn)
                            + " now (" + pickProblem + "). " + Name(pawn) + " gets vanilla's lovin' job with " + Name(partner) + " instead.");
                    }
                    return JobMaker.MakeJob(JobDefOf.Lovin, partner, bed);
                }
            }
            if (job == null || job.def != JobDefOf.Lovin || job.targetA.Thing == partner)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    SRL_Diagnostics.Write(Name(pawn) + " shares a bed with " + Name(partner) + ", so vanilla's lovin' job giver decides: "
                        + (job == null ? "it gives no job, so no lovin'. A mod patching JobGiver_DoLovin may have stopped it (see the report's Harmony patches)."
                            : job.def == JobDefOf.Lovin ? "it gives vanilla's lovin' job."
                            : "it gives " + SRL_Diagnostics.DefName(job.def) + " instead of vanilla's lovin' job."));
                }
                return job;
            }
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(Name(pawn) + " shares a bed with " + Name(partner) + ", and vanilla's lovin' job giver gives its lovin' job with " + Name(job.targetA.Pawn)
                    + ", another of " + Name(pawn) + "'s lovers in that bed; " + Name(pawn) + " gets that job with " + Name(partner) + " instead.");
            }
            job.targetA = partner;
            return job;
        }
    }
}
