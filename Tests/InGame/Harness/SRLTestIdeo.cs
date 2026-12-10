using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace SRLTest
{
    // For the scenarios that put a couple in a shared bed.
    public static class SRLTestIdeo
    {
        // The `-quicktest` colony's ideoligion is random. A precept that makes pawns unwilling to share a bed can send
        // the test couple out of their double bed; vanilla Ideology's `Lovin_Prohibited` bans it even for spouses.
        // Removes such precepts from the pawns' ideoligions, so call it before the beds are claimed. Returns what it
        // removed, for the log. Removed as when replaced: otherwise, for a precept never picked at random (such as
        // `Lovin_Horrible`), vanilla adds a random one for the same issue in its place, which may ban sharing a bed too.
        public static string ClearBedSharingBans(IEnumerable<Pawn> pawns)
        {
            List<string> removed = new List<string>();
            foreach (Ideo ideo in pawns.Select(p => p.Ideo).Where(x => x != null).Distinct())
                foreach (Precept precept in ideo.PreceptsListForReading.ToList())
                    if (precept.def.comps != null && precept.def.comps.Any(c => c is PreceptComp_UnwillingToDo u && u.eventDef != null && u.eventDef.defName.StartsWith("SharedBed")))
                    {
                        ideo.RemovePrecept(precept, replacing: true);
                        removed.Add(ideo.name + ": " + precept.def.defName);
                    }
            return removed.Count == 0 ? "" : "removed precepts against sharing a bed: " + string.Join(", ", removed) + "; ";
        }
    }
}
