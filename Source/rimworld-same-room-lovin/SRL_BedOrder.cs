using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>
    /// Vanilla's lovin' job giver decides only about the first of a pawn's lovers lying in its bed, in the order of the
    /// bed's occupants (LovePartnerRelationUtility.GetPartnerInMyBed, and Way Better Romance's replacement for it, which
    /// reads the same list). In a bed for three or more, such as Three in a Bed's, that may not be the lover this mod
    /// chose. So, while Harmony is loaded, the bed lists that lover first among its occupants, only while this mod asks
    /// vanilla's job giver about the pawn: vanilla's job giver, and every mod's patch on it, then decide about the lover
    /// this mod chose, and whatever they decide stands. The one exception is a patch that gives a job with another
    /// lover: this mod turns that job to its own choice once all the patches have run, so a later patch that checked
    /// the job judged the other lover (see SRL_JobGiver_DoLovin_Primary). Without Harmony no mod can patch the job
    /// giver, so its answer comes from vanilla's own checks alone, which this mod can repeat.
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class SRL_BedOrder
    {
        /// <summary>Whether Harmony is loaded, so that other mods may have patched vanilla's lovin' job giver.</summary>
        internal static bool HarmonyLoaded { get; }

        /// <summary>Whether the bed lists the chosen lover first while this mod asks vanilla's lovin' job giver.</summary>
        internal static bool Active { get; }

        /// <summary>Whether Harmony is loaded but the patch couldn't be applied, for the diagnostic report.</summary>
        internal static bool Failed { get; }

        /// <summary>For the diagnostic report.</summary>
        internal static string Status { get; }

        // The bed and the lover it lists first, while this mod asks vanilla's lovin' job giver; null otherwise. Read and
        // written on the main thread only, as the job givers run. A patch on the job giver that asks this mod about
        // another pawn meanwhile sets its own, and the outer ones are put back once it is answered.
        private static Building_Bed? listingBed;
        private static Pawn? listedFirst;

        static SRL_BedOrder()
        {
            if (GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony") == null)
            {
                Status = "Harmony not loaded, so vanilla's lovin' job giver decides about the first of a pawn's lovers in the bed; when it gives no job only because that lover can't have lovin' now, this mod gives vanilla's job with the lover it chose";
                return;
            }
            HarmonyLoaded = true;
            MethodInfo? getter = typeof(Building_Bed).GetProperty(nameof(Building_Bed.CurOccupants), BindingFlags.Public | BindingFlags.Instance)?.GetGetMethod();
            try
            {
                if (getter == null)
                {
                    throw new MissingMemberException(nameof(Building_Bed), nameof(Building_Bed.CurOccupants));
                }
                ApplyPatch(getter);
                Active = true;
                Status = "active, so vanilla's lovin' job giver decides about the lover this mod chose";
            }
            catch (Exception e)
            {
                Failed = true;
                Status = "listing the chosen lover first failed and was turned off (see the warning earlier in the log), so vanilla's lovin' job giver decides about the first of a pawn's lovers in the bed";
                Log.Warning("[Same Room Lovin'] Couldn't patch Building_Bed.CurOccupants with Harmony, so in a bed for three or more vanilla's lovin' job giver decides about the first of a pawn's lovers in the bed, which may not be the lover this mod chose: " + e);
            }
        }

        // The only code here that names Harmony's types. Kept out of line, so that without Harmony nothing else in this
        // assembly needs them; no lambdas or fields here, which would bring Harmony's types into a class of their own.
        // A postfix that returns the list (a pass-through postfix), as Harmony runs those after every postfix that
        // returns nothing; and last among them, so that the bed's list is put in order after any other mod's patch on it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyPatch(MethodInfo getter)
        {
            HarmonyLib.Harmony harmony = new HarmonyLib.Harmony("githubcreaker.SameRoomLovin");
            harmony.Patch(getter, postfix: new HarmonyLib.HarmonyMethod(typeof(SRL_BedOrder), nameof(AfterCurOccupants)) { priority = HarmonyLib.Priority.Last });
        }

        /// <summary>
        /// Asks vanilla's lovin' job giver <paramref name="giver"/> about <paramref name="pawn"/>, with
        /// <paramref name="partner"/> listed first among <paramref name="bed"/>'s occupants while the patch is active and
        /// the bed has more than two sleeping spots.
        /// </summary>
        internal static Job? AskListingFirst(ThinkNode_JobGiver giver, Pawn pawn, Building_Bed? bed, Pawn? partner)
        {
            if (!Active || bed == null || partner == null || bed.SleepingSlotsCount <= 2)
            {
                return giver.TryIssueJobPackage(pawn, default(JobIssueParams)).Job;
            }
            Building_Bed? outerBed = listingBed;
            Pawn? outerFirst = listedFirst;
            listingBed = bed;
            listedFirst = partner;
            try
            {
                return giver.TryIssueJobPackage(pawn, default(JobIssueParams)).Job;
            }
            finally
            {
                listingBed = outerBed;
                listedFirst = outerFirst;
            }
        }

        private static IEnumerable<Pawn>? AfterCurOccupants(IEnumerable<Pawn>? occupants, Building_Bed __instance)
        {
            if (listingBed != null && __instance == listingBed && listedFirst != null && occupants != null)
            {
                return FirstThenOthers(occupants, listedFirst);
            }
            return occupants;
        }

        // The occupants with first at the front, if it is among them; the rest in their own order. Read twice, which
        // makes no list: the bed's own list of occupants is worked out anew each time it is read.
        private static IEnumerable<Pawn> FirstThenOthers(IEnumerable<Pawn> occupants, Pawn first)
        {
            bool found = false;
            foreach (Pawn occupant in occupants)
            {
                if (occupant == first)
                {
                    found = true;
                    break;
                }
            }
            if (found)
            {
                yield return first;
            }
            foreach (Pawn occupant in occupants)
            {
                if (occupant != first)
                {
                    yield return occupant;
                }
            }
        }
    }
}
