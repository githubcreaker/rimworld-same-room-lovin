using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>
    /// The "Prepare to remove this mod" setting, for games without Harmony. Without it, this mod's lovin' jobs are saved
    /// by their own def and driver (see <see cref="SRL_JobSaving"/>), and a save made during them leaves those pawns with
    /// a broken job once this mod is gone. While the setting is on, this mod starts no lovin' of its own and ends any
    /// already in progress, so a save made then loads cleanly without it. Lovers sharing a bed still get vanilla's
    /// lovin', which the game saves itself. The setting isn't saved, can be turned on only while a game is loaded, and is
    /// turned off whenever a game is loaded or started.
    /// </summary>
    internal static class SRL_Removal
    {
        private const string Reason = "this mod is being prepared for removal";

        /// <summary>Whether the setting is shown: only when this mod's lovin' jobs are saved by their own def and driver.</summary>
        internal static bool Shown => !SRL_JobSaving.Active;

        /// <summary>
        /// Whether the setting can be turned on: when it is shown and a game is loaded. It applies only to the game in
        /// progress, and loading a game turns it off, so at the title screen the settings say to load the game first.
        /// </summary>
        internal static bool CanTurnOn => Shown && Current.ProgramState == ProgramState.Playing;

        internal static bool Preparing => SRL_Settings.prepareRemoval && Shown;

        /// <summary>
        /// Why a pawn lying in <paramref name="bed"/> can't have lovin' with a lover lying in <paramref name="partnerBed"/>
        /// while this mod is being prepared for removal, or null if it can (or the setting is off). Lovers sharing a bed
        /// get vanilla's job, except while Intimacy is active, when it is this mod's (see SRL_JobGiver_DoLovin_Primary.PairJob).
        /// </summary>
        internal static string? WhyRuledOut(Building_Bed bed, Building_Bed partnerBed)
        {
            if (!Preparing)
            {
                return null;
            }
            if (partnerBed != bed)
            {
                return "in another bed, and " + Reason;
            }
            return SRL_ModHooks.IntimacyActive ? Reason + ", and while Intimacy is active lovin' in a shared bed is this mod's too" : null;
        }

        /// <summary>
        /// Ends this mod's lovin' on every map, as drafting a pawn would. Called each frame while this mod is being
        /// prepared for removal (see <see cref="SRL_WorldComp"/>), paused or not, so that a save made then holds none of
        /// this mod's jobs. These jobs can't be suspended, so none wait in a pawn's job queue.
        /// </summary>
        internal static void EndThisModsLovin()
        {
            List<Map> maps = Find.Maps;
            for (int m = 0; m < maps.Count; m++)
            {
                // The game's own list: ending a pawn's lovin' gives its outcome, and another mod's end-of-lovin' callback
                // can take pawns off the map then, so the next index is kept inside the list. A pawn skipped as the list shrinks
                // has its lovin' ended on the next frame.
                IReadOnlyList<Pawn> pawns = maps[m].mapPawns.AllPawnsSpawned;
                for (int i = pawns.Count - 1; i >= 0; i = Math.Min(i, pawns.Count) - 1)
                {
                    Pawn pawn = pawns[i];
                    if (!SRL_JobSaving.IsThisModsJob(pawn.CurJob))
                    {
                        continue;
                    }
                    if (SRL_Diagnostics.Enabled)
                    {
                        SRL_Diagnostics.Write(SRL_Diagnostics.Name(pawn) + "'s lovin' (" + pawn.CurJob.def.defName + ") ends: " + Reason + ".");
                    }
                    try
                    {
                        pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                    }
                    catch (Exception e)
                    {
                        // Logged once per pawn: this runs every frame.
                        Log.ErrorOnce("[Same Room Lovin'] Couldn't end " + pawn.LabelShort + "'s lovin' to prepare for removal: " + e, pawn.thingIDNumber ^ 0x5352_4C52);
                    }
                }
            }
        }
    }
}
