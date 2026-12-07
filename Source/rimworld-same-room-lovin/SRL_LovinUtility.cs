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

        private static readonly SimpleCurve LovinIntervalHoursFromAgeCurve = new SimpleCurve
        {
            new CurvePoint(16f, 1.5f),
            new CurvePoint(22f, 1.5f),
            new CurvePoint(30f, 4f),
            new CurvePoint(50f, 12f),
            new CurvePoint(75f, 36f)
        };

        /// <summary>How long one lovin' session lasts, as in vanilla.</summary>
        public static int RandomLovinDurationTicks()
        {
            return (int)(2500f * Mathf.Clamp(Rand.Range(0.1f, 1.1f), 0.1f, 2f));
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
        /// <paramref name="member"/>, another pawn in its group, under the group-outcome setting. Lovers always do.
        /// </summary>
        public static bool GetsFullGroupOutcome(Pawn pawn, Pawn member)
        {
            return SRL_Settings.groupOutcomes == GroupOutcomeMode.Everyone || LovePartnerRelationUtility.LovePartnerRelationExists(pawn, member);
        }

        /// <summary>
        /// What <paramref name="pawn"/> gets from <paramref name="member"/>, another pawn in its group, when group lovin' ends:
        /// the full outcome, only the mood thought, or nothing, depending on the group-outcome setting.
        /// </summary>
        public static void ApplyGroupLovinOutcome(Pawn pawn, Pawn member)
        {
            if (GetsFullGroupOutcome(pawn, member))
            {
                ApplyLovinOutcome(pawn, member);
            }
            else if (SRL_Settings.groupOutcomes == GroupOutcomeMode.MoodThoughtsForAll)
            {
                GainLovinThought(pawn, member);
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
        /// the mood memory, history events, the cooldown and (with Biotech) a pregnancy roll.
        /// </summary>
        public static void ApplyLovinOutcome(Pawn pawn, Pawn partner)
        {
            GainLovinThought(pawn, partner);
            Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.GotLovin, pawn.Named(HistoryEventArgsNames.Doer)));
            HistoryEventDef def = (pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, partner) ? HistoryEventDefOf.GotLovin_Spouse : HistoryEventDefOf.GotLovin_NonSpouse);
            Find.HistoryEventsManager.RecordEvent(new HistoryEvent(def, pawn.Named(HistoryEventArgsNames.Doer)));
            pawn.mindState.canLovinTick = Find.TickManager.TicksGame + GenerateRandomMinTicksToNextLovin(pawn);
            if (ModsConfig.BiotechActive)
            {
                Pawn father = ((pawn.gender == Gender.Male) ? pawn : ((partner.gender == Gender.Male) ? partner : null));
                Pawn mother = ((pawn.gender == Gender.Female) ? pawn : ((partner.gender == Gender.Female) ? partner : null));
                if (father != null && mother != null && Rand.Chance(PregnancyChance * PregnancyUtility.PregnancyChanceForPartners(mother, father)))
                {
                    // As in vanilla 1.7: no pregnancy when the child's combined genes would exceed the metabolism limits.
                    GeneSet inheritedGeneSet = PregnancyUtility.GetInheritedGeneSet(father, mother, out bool success);
                    if (success)
                    {
                        Hediff_Pregnant hediff_Pregnant = (Hediff_Pregnant)HediffMaker.MakeHediff(HediffDefOf.PregnantHuman, mother);
                        hediff_Pregnant.SetParents(null, father, inheritedGeneSet);
                        mother.health.AddHediff(hediff_Pregnant);
                    }
                    else if (PawnUtility.ShouldSendNotificationAbout(father) || PawnUtility.ShouldSendNotificationAbout(mother))
                    {
                        Messages.Message("MessagePregnancyFailed".Translate(father.Named("FATHER"), mother.Named("MOTHER")) + ": " + "CombinedGenesExceedMetabolismLimits".Translate(), new LookTargets(father, mother), MessageTypeDefOf.NegativeEvent);
                    }
                }
            }
        }

        public static int GenerateRandomMinTicksToNextLovin(Pawn pawn)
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
