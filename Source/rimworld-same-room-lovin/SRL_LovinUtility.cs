using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace SameRoomLovin
{
    /// <summary>
    /// The parts of vanilla's JobDriver_Lovin (RimWorld 1.7) that all three of this mod's job drivers share.
    /// </summary>
    public static class SRL_LovinUtility
    {
        public const int TicksBetweenHeartMotes = 100;

        private const float PregnancyChance = 0.05f;

        /// <summary>The status text that Jobs_SRL.xml gives this mod's three lovin' jobs.</summary>
        internal const string DefaultReport = "lovin'.";

        private static readonly SimpleCurve LovinIntervalHoursFromAgeCurve = new SimpleCurve
        {
            new CurvePoint(16f, 1.5f),
            new CurvePoint(22f, 1.5f),
            new CurvePoint(30f, 4f),
            new CurvePoint(50f, 12f),
            new CurvePoint(75f, 36f)
        };

        /// <summary>
        /// How long one lovin' session lasts, as in vanilla. Never inlined, so that the in-game tests can fix it with a
        /// Harmony patch to check how lovin' approaches change it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int RandomLovinDurationTicks()
        {
            return (int)(2500f * Mathf.Clamp(Rand.Range(0.1f, 1.1f), 0.1f, 2f));
        }

        // Zero means the approach cannot give a duration for this roll. Keep vanilla's float
        // arithmetic, but compare in double because int.MaxValue rounds up to 2^31 as a float.
        internal static int ScaledDurationTicks(int baseTicks, float factor)
        {
            float ticks = baseTicks * factor;
            return ticks >= 1f && (double)ticks <= int.MaxValue ? (int)ticks : 0;
        }

        /// <summary>
        /// The status text to show for one of this mod's lovin' jobs whose def has <paramref name="report"/>: vanilla's own
        /// for lovin', which the game translates, unless a translation of this mod or another mod's patch gives the job its
        /// own. Read each time it is shown rather than copied into the defs at startup: changing the language at the title
        /// screen loads the defs again but doesn't run startup code again. A vanilla text that names the job's targets
        /// (TargetA, or anything in braces, such as {0}), as only another mod's could, isn't used, as these jobs don't all
        /// have the partner as their first.
        /// </summary>
        internal static string ReportString(string report)
        {
            string vanilla = JobDefOf.Lovin.reportString;
            bool usable = !vanilla.NullOrEmpty() && !vanilla.Contains('{') && vanilla.IndexOf("Target", StringComparison.OrdinalIgnoreCase) < 0;
            return usable && report == DefaultReport ? vanilla : report;
        }

        public static void TryCreatePsychicBond(Pawn pawn, Pawn partner)
        {
            if (InteractionWorker_RomanceAttempt.CanCreatePsychicBondBetween(pawn, partner) && InteractionWorker_RomanceAttempt.TryCreatePsychicBondBetween(pawn, partner) && (PawnUtility.ShouldSendNotificationAbout(pawn) || PawnUtility.ShouldSendNotificationAbout(partner)))
            {
                Find.LetterStack.ReceiveLetter("LetterPsychicBondCreatedLovinLabel".Translate(), "LetterPsychicBondCreatedLovinText".Translate(pawn.Named("BONDPAWN"), partner.Named("OTHERPAWN")), LetterDefOf.PositiveEvent, new LookTargets(pawn, partner));
            }
        }

        /// <summary>
        /// Whether <paramref name="pawn"/> gets the full lovin' outcome and a psychic bond chance with
        /// <paramref name="member"/>, another pawn in its group, under <paramref name="groupOutcomes"/>, the group-outcome
        /// setting the group goes by. Lovers always do.
        /// </summary>
        public static bool GetsFullGroupOutcome(Pawn pawn, Pawn member, GroupOutcomeMode groupOutcomes)
        {
            return groupOutcomes == GroupOutcomeMode.Everyone || LovePartnerRelationUtility.LovePartnerRelationExists(pawn, member);
        }

        /// <summary>
        /// What <paramref name="pawn"/> gets from <paramref name="members"/>, the others in its group, when group lovin'
        /// ends. The group's starter, for which <paramref name="groupOutcomes"/> is null, gets the full outcome with each
        /// of them, as they are all its lovers; anyone else gets the full outcome, only the mood thought, or nothing from
        /// each member, depending on <paramref name="groupOutcomes"/>, the group-outcome setting as the group started
        /// (see <see cref="JobDriver_Lovin_Group_Secondary.groupOutcomes"/>). Diagnostic logging writes one message for
        /// all of them rather than one per member: a group's outcomes grow with the square of its size.
        /// </summary>
        public static void ApplyGroupLovinOutcomes(Pawn pawn, List<Pawn> members, GroupOutcomeMode? groupOutcomes)
        {
            StringBuilder? log = SRL_Diagnostics.Enabled && members.Count > 0 ? new StringBuilder(SRL_Diagnostics.Name(pawn) + "'s group lovin' outcomes.") : null;
            // The starter and groups set to Everyone can give callbacks the original list.
            GroupOutcomeMode mode = groupOutcomes ?? GroupOutcomeMode.Everyone;
            bool everyone = mode == GroupOutcomeMode.Everyone;
            List<Pawn> fullOutcomeWith = everyone ? members : new List<Pawn>();
            foreach (Pawn member in members)
            {
                log?.Append(" With ").Append(SRL_Diagnostics.Name(member)).Append(": ");
                if (everyone || GetsFullGroupOutcome(pawn, member, mode))
                {
                    string? pregnancy = GiveLovinOutcome(pawn, member);
                    if (!everyone)
                    {
                        fullOutcomeWith.Add(member);
                    }
                    log?.Append("the full outcome; ").Append(pregnancy).Append('.');
                    continue;
                }
                bool thought = mode == GroupOutcomeMode.MoodThoughtsForAll;
                if (thought)
                {
                    GainLovinThought(pawn, member);
                }
                log?.Append(thought ? "only the mood thought" : "nothing").Append(" (they aren't lovers, and group outcomes were set to ").Append(mode).Append(" as the group started).");
            }
            // Other mods' end-of-lovin' gains come once per lovin', as in vanilla, not once per member.
            bool fullOutcome = fullOutcomeWith.Count > 0;
            string? modOutcomes = fullOutcome ? SameRoomLovinAPI.GiveLovinFinished(pawn, fullOutcomeWith) : null;
            if (log != null)
            {
                // Each full outcome sets the cooldown afresh, so the last one counts.
                log.Append(fullOutcome ? " Next lovin' in " + SRL_Diagnostics.CooldownLeft(pawn) + " at the earliest." : " The lovin' cooldown is unchanged.");
                if (modOutcomes != null)
                {
                    log.Append(' ').Append(modOutcomes).Append('.');
                }
                SRL_Diagnostics.Write(log.ToString());
            }
        }

        /// <summary>The "got some lovin'" mood memory, stronger when either pawn has the love enhancer.</summary>
        private static void GainLovinThought(Pawn pawn, Pawn partner)
        {
            if (pawn.needs.mood == null)
            {
                return;
            }
            Thought_Memory thought_Memory = (Thought_Memory)ThoughtMaker.MakeThought(ThoughtDefOf.GotSomeLovin);
            if ((pawn.health != null && pawn.health.hediffSet != null && pawn.health.hediffSet.hediffs.Any((Hediff h) => h.def == HediffDefOf.LoveEnhancer)) || (partner.health != null && partner.health.hediffSet != null && partner.health.hediffSet.hediffs.Any((Hediff h) => h.def == HediffDefOf.LoveEnhancer)))
            {
                thought_Memory.moodPowerFactor = 1.5f;
            }
            pawn.needs.mood.thoughts.memories.TryGainMemory(thought_Memory, partner);
        }

        /// <summary>
        /// What happens to <paramref name="pawn"/> when its lovin' with <paramref name="partner"/> ends:
        /// the mood memory, history events, the cooldown, (with Biotech) a pregnancy roll, and what other mods add to
        /// the end of lovin' (see <see cref="SameRoomLovinAPI"/>).
        /// </summary>
        public static void ApplyLovinOutcome(Pawn pawn, Pawn partner)
        {
            string? pregnancy = GiveLovinOutcome(pawn, partner);
            string? modOutcomes = SameRoomLovinAPI.GiveLovinFinished(pawn, new[] { partner });
            if (SRL_Diagnostics.Enabled)
            {
                SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + " gets lovin' with " + SRL_Diagnostics.Name(partner) + ": next lovin' in " + SRL_Diagnostics.CooldownLeft(pawn)
                    + " at the earliest; " + pregnancy + (modOutcomes != null ? "; " + modOutcomes : "") + ".");
            }
        }

        /// <summary>
        /// Gives <paramref name="pawn"/> the outcome of lovin' with <paramref name="partner"/> (see
        /// <see cref="ApplyLovinOutcome"/>). Returns the pregnancy roll and its result for diagnostic logging, or null
        /// while that is off.
        /// </summary>
        private static string? GiveLovinOutcome(Pawn pawn, Pawn partner)
        {
            GainLovinThought(pawn, partner);
            // As vanilla's lovin' records them, unless the no precept penalties setting is on: ideoligions' precepts react
            // to these events with their thoughts for lovin', penalties included.
            if (!SRL_Ideoligions.SkipLovinEvents)
            {
                Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.GotLovin, pawn.Named(HistoryEventArgsNames.Doer)));
                HistoryEventDef def = (pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, partner) ? HistoryEventDefOf.GotLovin_Spouse : HistoryEventDefOf.GotLovin_NonSpouse);
                Find.HistoryEventsManager.RecordEvent(new HistoryEvent(def, pawn.Named(HistoryEventArgsNames.Doer)));
            }
            int cooldownTicks = GenerateRandomMinTicksToNextLovin(pawn);
            pawn.mindState.canLovinTick = Find.TickManager.TicksGame + cooldownTicks;
            // A mod that does pregnancy its own way (Intimacy, or one registered through the API) rolls instead.
            if (SameRoomLovinAPI.TryHandlePregnancy(pawn, partner, out string? modPregnancy))
            {
                return modPregnancy;
            }
            // For diagnostic logging: the pregnancy chance (negative when there is no roll) and what came of it.
            float pregnancyChance = -1f;
            string pregnancy = "no roll: Biotech isn't active";
            if (ModsConfig.BiotechActive)
            {
                Pawn? father = ((pawn.gender == Gender.Male) ? pawn : ((partner.gender == Gender.Male) ? partner : null));
                Pawn? mother = ((pawn.gender == Gender.Female) ? pawn : ((partner.gender == Gender.Female) ? partner : null));
                pregnancy = "no roll: needs a male and a female partner";
                if (father != null && mother != null)
                {
                    pregnancyChance = PregnancyChance * PregnancyUtility.PregnancyChanceForPartners(mother, father);
                    pregnancy = "none";
                }
                if (father != null && mother != null && Rand.Chance(pregnancyChance))
                {
                    // As in vanilla 1.7: no pregnancy when the child's combined genes would exceed the metabolism limits.
                    GeneSet inheritedGeneSet = PregnancyUtility.GetInheritedGeneSet(father, mother, out bool success);
                    if (success)
                    {
                        Hediff_Pregnant hediff_Pregnant = (Hediff_Pregnant)HediffMaker.MakeHediff(HediffDefOf.PregnantHuman, mother);
                        hediff_Pregnant.SetParents(null, father, inheritedGeneSet);
                        mother.health.AddHediff(hediff_Pregnant);
                        pregnancy = "pregnant";
                    }
                    else
                    {
                        pregnancy = "failed: the child's combined genes would exceed the metabolism limits";
                        if (PawnUtility.ShouldSendNotificationAbout(father) || PawnUtility.ShouldSendNotificationAbout(mother))
                        {
                            Messages.Message("MessagePregnancyFailed".Translate(father.Named("FATHER"), mother.Named("MOTHER")) + ": " + "CombinedGenesExceedMetabolismLimits".Translate(), new LookTargets(father, mother), MessageTypeDefOf.NegativeEvent);
                        }
                    }
                }
            }
            return SRL_Diagnostics.Enabled ? "pregnancy " + (pregnancyChance >= 0f ? "chance " + pregnancyChance.ToStringPercent("0.#") + ", " : "") + pregnancy : null;
        }

        /// <summary>
        /// Vanilla's own cooldown calculation, the private JobDriver_Lovin.GenerateRandomMinTicksToNextLovin, so that
        /// game updates to it apply here too. Null when it can't be used; then the mod's own copy is used instead.
        /// </summary>
        private static Func<Pawn, int>? vanillaMinTicksToNextLovin = FindVanillaMinTicksToNextLovin();

        private static Func<Pawn, int>? FindVanillaMinTicksToNextLovin()
        {
            MethodInfo? method = typeof(JobDriver_Lovin).GetMethod("GenerateRandomMinTicksToNextLovin", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Pawn) }, null);
            if (method == null || method.ReturnType != typeof(int))
            {
                Log.Warning("[Same Room Lovin'] This version of RimWorld has no JobDriver_Lovin.GenerateRandomMinTicksToNextLovin(Pawn) returning int; using the mod's own copy of the lovin' cooldown.");
                return null;
            }
            try
            {
                // The method only reads the pawn it is given, so any instance will do.
                return (Func<Pawn, int>)Delegate.CreateDelegate(typeof(Func<Pawn, int>), new JobDriver_Lovin(), method);
            }
            catch (Exception e)
            {
                Log.Warning("[Same Room Lovin'] Couldn't use vanilla's lovin' cooldown; using the mod's own copy. " + e);
                return null;
            }
        }

        /// <summary>
        /// Whether vanilla's own cooldown calculation is in use. The diagnostic report is a warning while it isn't.
        /// </summary>
        internal static bool UsesVanillaCooldown => vanillaMinTicksToNextLovin != null;

        /// <summary>Which cooldown calculation is in use, for the diagnostic report.</summary>
        public static string CooldownSource => vanillaMinTicksToNextLovin != null
            ? "vanilla's own (JobDriver_Lovin.GenerateRandomMinTicksToNextLovin)"
            : "the mod's own copy, because vanilla's couldn't be used (see the warning earlier in the log)";

        /// <summary>The lovin' cooldown for <paramref name="pawn"/>, in ticks, as vanilla's lovin' sets it.</summary>
        public static int GenerateRandomMinTicksToNextLovin(Pawn pawn)
        {
            Func<Pawn, int>? vanilla = vanillaMinTicksToNextLovin;
            if (vanilla != null)
            {
                try
                {
                    return vanilla(pawn);
                }
                catch (Exception e)
                {
                    // A game update changed the method so it no longer works this way; don't try it again.
                    vanillaMinTicksToNextLovin = null;
                    Log.Warning("[Same Room Lovin'] Vanilla's lovin' cooldown failed; using the mod's own copy from now on. " + e);
                }
            }
            return OwnMinTicksToNextLovin(pawn);
        }

        /// <summary>The mod's copy of vanilla 1.7's cooldown calculation, used when vanilla's own can't be called.</summary>
        private static int OwnMinTicksToNextLovin(Pawn pawn)
        {
            if (DebugSettings.alwaysDoLovin)
            {
                return 100;
            }
            float num = LovinIntervalHoursFromAgeCurve.Evaluate(pawn.ageTracker.AgeBiologicalYearsFloat);
            if (ModsConfig.BiotechActive && pawn.genes != null)
            {
                foreach (Gene item in pawn.genes.GenesListForReading)
                {
                    num *= item.def.lovinMTBFactor;
                }
            }
            // Hediffs such as Anomaly's pleasure pulse shorten the cooldown, as in vanilla 1.7.
            foreach (Hediff hediff in pawn.health.hediffSet.hediffs)
            {
                HediffComp_GiveLovinMTBFactor lovinMTBFactorComp = hediff.TryGetComp<HediffComp_GiveLovinMTBFactor>();
                if (lovinMTBFactorComp != null)
                {
                    num *= lovinMTBFactorComp.Props.lovinMTBFactor;
                }
            }
            num = Rand.Gaussian(num, 0.3f);
            if (num < 0.5f)
            {
                num = 0.5f;
            }
            return (int)(num * 2500f);
        }
    }
}
