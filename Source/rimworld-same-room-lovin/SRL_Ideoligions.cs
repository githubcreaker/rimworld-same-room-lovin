using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SameRoomLovin
{
    /// <summary>
    /// How ideoligions limit this mod's lovin' (the Ideoligions setting) and whether its lovin' records the history events
    /// that their precepts react to (the no precept penalties setting). Both settings are shown, and take effect, only
    /// while Ideology is active: without it, every pawn's ideoligion holds physical love free. Lovers sharing a bed can
    /// always have lovin' as a pair, as they would without this mod: the game lets two pawns share a bed only when both
    /// ideoligions allow it.
    /// </summary>
    internal static class SRL_Ideoligions
    {
        /// <summary>The Ideoligions setting in effect.</summary>
        internal static IdeoligionMode Mode => ModsConfig.IdeologyActive ? SRL_Settings.ideoligions : IdeoligionMode.Ignore;

        /// <summary>
        /// Whether this mod's lovin' records no "got some lovin'" history events, so that no precept reacts to it,
        /// penalties included (the no precept penalties setting).
        /// </summary>
        internal static bool SkipLovinEvents => SRL_Settings.noPreceptPenalties && ModsConfig.IdeologyActive;

        /// <summary>
        /// Why a pawn lying in <paramref name="bed"/> and <paramref name="partner"/>, lying in <paramref name="partnerBed"/>,
        /// can't have lovin' because of their ideoligions under the Ideoligions setting, or null if they can. Following
        /// bed sharing, both ideoligions must let the two share a bed (BedUtility.WillingToShareBed: Ideology's physical
        /// love precepts, such as spouse only or prohibited), as vanilla's lovin' needs a shared bed. Avoiding penalized
        /// lovin', neither ideoligion may penalize their lovin' either (see <see cref="PenalizingPrecept"/>). Lovers who
        /// share a bed are asked only in group lovin' (<paramref name="inGroup"/>), which only this mod gives: as a pair,
        /// they get vanilla's lovin', as they would without this mod. Sharing a bed doesn't mean they may: after an
        /// ideoligion's reform, the two stay in it until the game moves one out. The details are worked out only for
        /// diagnostic logging.
        /// </summary>
        internal static string? WhyRuledOut(Pawn pawn, Building_Bed bed, Pawn partner, Building_Bed partnerBed, bool inGroup)
        {
            IdeoligionMode mode = Mode;
            bool sharedBed = partnerBed == bed;
            if (mode == IdeoligionMode.Ignore || sharedBed && !inGroup)
            {
                return null;
            }
            if (!BedUtility.WillingToShareBed(pawn, partner))
            {
                return SRL_Diagnostics.Enabled ? SRL_Diagnostics.WhyUnwillingToShareBed(pawn, partner) : "ideoligion forbids sharing a bed";
            }
            if (mode == IdeoligionMode.AvoidPenalizedLovin && (PenalizingPrecept(pawn, partner) != null || PenalizingPrecept(partner, pawn) != null))
            {
                return SRL_Diagnostics.Enabled ? SRL_Diagnostics.WhyPenalized(pawn, partner) : "ideoligion penalizes their lovin'";
            }
            return null;
        }

        /// <summary>
        /// Why <paramref name="partner"/>, sharing <paramref name="pawn"/>'s bed, can't be in the pawn's group lovin',
        /// though the two may have lovin' as a pair, or null if it can (see <see cref="WhyRuledOut"/>). Partners in other
        /// beds are asked when the room search finds them.
        /// </summary>
        internal static string? WhyRuledOutOfGroup(Pawn pawn, Building_Bed bed, Pawn partner, Building_Bed partnerBed)
        {
            return partnerBed == bed ? WhyRuledOut(pawn, bed, partner, partnerBed, inGroup: true) : null;
        }

        /// <summary>
        /// The precept in <paramref name="pawn"/>'s ideoligion that gives a mood or opinion penalty for its lovin' with
        /// <paramref name="partner"/>, or null: a thought for the pawn itself, or for those who know of it, on one of the
        /// history events this mod records for the pawn when lovin' ends (GotLovin, and GotLovin_Spouse or
        /// GotLovin_NonSpouse). Such as Ideology's physical love: horrible, even between spouses.
        /// </summary>
        internal static Precept? PenalizingPrecept(Pawn pawn, Pawn partner)
        {
            Ideo? ideo = pawn.Ideo;
            if (ideo == null)
            {
                return null;
            }
            HistoryEventDef withPartner = pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, partner) ? HistoryEventDefOf.GotLovin_Spouse : HistoryEventDefOf.GotLovin_NonSpouse;
            List<Precept> precepts = ideo.PreceptsListForReading;
            for (int i = 0; i < precepts.Count; i++)
            {
                List<PreceptComp> comps = precepts[i].def.comps;
                for (int j = 0; j < comps.Count; j++)
                {
                    HistoryEventDef? eventDef = comps[j] is PreceptComp_SelfTookMemoryThought self ? self.eventDef
                        : comps[j] is PreceptComp_KnowsMemoryThought knows ? knows.eventDef
                        : null;
                    if (eventDef != null && (eventDef == HistoryEventDefOf.GotLovin || eventDef == withPartner) && IsPenalty(((PreceptComp_Thought)comps[j]).thought))
                    {
                        return precepts[i];
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The precept in <paramref name="pawn"/>'s ideoligion that keeps it from sharing a bed with
        /// <paramref name="other"/>, as BedUtility.WillingToShareBed asks, or null. For diagnostic logging.
        /// </summary>
        internal static Precept? PreceptAgainstSharingBed(Pawn pawn, Pawn other)
        {
            Ideo? ideo = pawn.Ideo;
            if (ideo == null)
            {
                return null;
            }
            HistoryEventDef withOther = pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, other) ? HistoryEventDefOf.SharedBed_Spouse : HistoryEventDefOf.SharedBed_NonSpouse;
            foreach (HistoryEventDef def in new[] { HistoryEventDefOf.SharedBed, withOther })
            {
                HistoryEvent ev = new HistoryEvent(def, pawn.Named(HistoryEventArgsNames.Doer));
                foreach (Precept precept in ideo.PreceptsListForReading)
                {
                    foreach (PreceptComp comp in precept.def.comps)
                    {
                        if (!comp.MemberWillingToDo(ev))
                        {
                            return precept;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>Whether a thought lowers mood or opinion at any of its stages.</summary>
        private static bool IsPenalty(ThoughtDef? thought)
        {
            if (thought?.stages == null)
            {
                return false;
            }
            foreach (ThoughtStage stage in thought.stages)
            {
                if (stage != null && (stage.baseMoodEffect < 0f || stage.baseOpinionOffset < 0f))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
