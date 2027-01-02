using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>
    /// Saves this mod's lovin' jobs so that a save made during them still loads without this mod. The game saves each
    /// pawn's current job by its def and its driver by class name, and a def it can't find leaves the pawn with a broken
    /// job it can't clear. So, while Harmony is loaded, a pawn in this mod's lovin' is saved as doing the game's own Wait
    /// job (the same job, with its def, expiry and driver swapped only while it is written), and this mod's def, expiry
    /// and driver go in an extra entry beside it. Loaded with this mod and Harmony, the entry puts the job back as it was.
    /// Loaded without either, the game never reads the entry and finds a Wait job that ends on its own within a quarter
    /// of a second.
    /// Without Harmony, the jobs are saved as before, and the "Prepare to remove this mod" setting is shown instead (see
    /// <see cref="SRL_Removal"/>). Saves from earlier versions have no extra entry and load as before.
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class SRL_JobSaving
    {
        public const string HarmonyPackageId = "brrainz.harmony";

        /// <summary>The extra entry in a pawn's saved job tracker. The game ignores entries that it doesn't read.</summary>
        private const string EntryName = "SameRoomLovin_job";

        /// <summary>How long the Wait job saved in place of this mod's lovin' lasts, loaded without this mod.</summary>
        private const int PlaceholderTicks = 15;

        // JobDriver's own fields for the toil it is on and when it started: a Wait driver saved on its first and only
        // toil carries on with it after loading, as one the game saved itself would.
        private static readonly FieldInfo? CurToilIndexField = typeof(JobDriver).GetField("curToilIndex", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? StartTickField = typeof(JobDriver).GetField("startTick", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>For the diagnostic report: whether this mod's lovin' jobs are saved so the mod can be removed.</summary>
        public static string Status { get; private set; }

        /// <summary>Whether Harmony is loaded but the patch couldn't be applied, for the diagnostic report.</summary>
        public static bool Failed { get; private set; }

        /// <summary>Whether the patch is applied, so that this mod can be removed from a game at any time.</summary>
        internal static bool Active { get; private set; }

        /// <summary>
        /// What one pawn's job tracker held before its save swapped in the Wait job, put back once it is written. Harmony
        /// keeps one for each call to ExposeData, passed from the prefix to the finalizer, so that a pawn's jobs saved
        /// while another pawn's are being written put back only their own.
        /// </summary>
        private sealed class Swapped
        {
            public required Pawn_JobTracker tracker;
            public required Job job;
            public required JobDef def;
            public required JobDriver driver;
            public int expiryInterval;
            public bool checkOverrideOnExpire;
            public bool expireRequiresEnemiesNearby;
            public TargetIndex intervalScalingTarget;
        }

        static SRL_JobSaving()
        {
            if (GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony") == null)
            {
                Status = "not loaded, so a save made during this mod's lovin' won't load cleanly without this mod (the settings show \"Prepare to remove this mod\" for that)";
                return;
            }
            if (CurToilIndexField == null || StartTickField == null || JobDefOf.Wait?.driverClass == null)
            {
                Failed = true;
                Status = "loaded, but saving this mod's lovin' jobs as Wait jobs failed and was turned off: the game's JobDriver has changed";
                Log.Warning("[Same Room Lovin'] JobDriver.curToilIndex or startTick wasn't found, so this mod's lovin' jobs are saved as before and a save made during them won't load cleanly without this mod.");
                return;
            }
            try
            {
                ApplyPatches();
                Active = true;
                Status = "active, so a save made during this mod's lovin' loads without this mod";
            }
            catch (Exception e)
            {
                Failed = true;
                Status = "loaded, but saving this mod's lovin' jobs as Wait jobs failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Couldn't patch the game's job saving with Harmony, so this mod's lovin' jobs are saved as before and a save made during them won't load cleanly without this mod: " + e);
            }
        }

        // The only code that names Harmony's types. Kept out of line, so that without Harmony nothing else in this
        // assembly needs them; no lambdas or fields here, which would bring Harmony's types into a class of their own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyPatches()
        {
            HarmonyLib.Harmony harmony = new HarmonyLib.Harmony("githubcreaker.SameRoomLovin");
            MethodInfo original = typeof(Pawn_JobTracker).GetMethod(nameof(Pawn_JobTracker.ExposeData), BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
                ?? throw new MissingMethodException(nameof(Pawn_JobTracker), nameof(Pawn_JobTracker.ExposeData));
            harmony.Patch(original,
                prefix: new HarmonyLib.HarmonyMethod(typeof(SRL_JobSaving), nameof(BeforeExposeData)),
                postfix: new HarmonyLib.HarmonyMethod(typeof(SRL_JobSaving), nameof(AfterExposeData)),
                finalizer: new HarmonyLib.HarmonyMethod(typeof(SRL_JobSaving), nameof(FinallyAfterExposeData)));
        }

        internal static bool IsThisModsJob(Job? job)
        {
            JobDef? def = job?.def;
            return def != null && (def == SRL_JobDefOf.SRL_Lovin_Standard || def == SRL_JobDefOf.SRL_Lovin_Group_Primary || def == SRL_JobDefOf.SRL_Lovin_Group_Secondary);
        }

        /// <summary>
        /// Saving: for a pawn in this mod's lovin', writes this mod's part of the job in the extra entry, then swaps in the
        /// Wait job for the game to write. Anything that goes wrong before the swap, including an extra entry that can't
        /// be written, leaves the job to be saved as before.
        /// </summary>
        private static void BeforeExposeData(Pawn_JobTracker __instance, out Swapped? __state)
        {
            __state = null;
            if (Scribe.mode != LoadSaveMode.Saving || CurToilIndexField == null || StartTickField == null)
            {
                return;
            }
            Job job = __instance.curJob;
            JobDriver driver = __instance.curDriver;
            if (!IsThisModsJob(job) || driver == null)
            {
                return;
            }
            JobDriver wait;
            try
            {
                wait = Activator.CreateInstance(JobDefOf.Wait.driverClass) as JobDriver
                    ?? throw new InvalidOperationException("Wait has no job driver.");
                wait.pawn = driver.pawn;
                wait.job = job;
                CurToilIndexField.SetValue(wait, 0);
                StartTickField.SetValue(wait, Find.TickManager.TicksGame);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[Same Room Lovin'] Couldn't make the Wait job to save in place of " + driver.pawn.ToStringSafe() + "'s lovin', so it is saved as before: " + e, 0x5352_4C53);
                return;
            }
            JobDef def = job.def;
            int expiryInterval = job.expiryInterval;
            bool checkOverrideOnExpire = job.checkOverrideOnExpire, expireRequiresEnemiesNearby = job.expireRequiresEnemiesNearby;
            TargetIndex intervalScalingTarget = job.intervalScalingTarget;
            if (!Scribe.EnterNode(EntryName))
            {
                return;
            }
            try
            {
                Scribe_Defs.Look(ref def, "def");
                Scribe_Values.Look(ref expiryInterval, "expiryInterval", -1, forceSave: true);
                Scribe_Values.Look(ref checkOverrideOnExpire, "checkOverrideOnExpire");
                Scribe_Values.Look(ref expireRequiresEnemiesNearby, "expireRequiresEnemiesNearby");
                Scribe_Values.Look(ref intervalScalingTarget, "intervalScalingTarget");
                Scribe_Deep.Look(ref driver, "driver");
            }
            finally
            {
                Scribe.ExitNode();
            }
            __state = new Swapped
            {
                tracker = __instance, job = job, def = job.def, driver = __instance.curDriver, expiryInterval = job.expiryInterval,
                checkOverrideOnExpire = job.checkOverrideOnExpire, expireRequiresEnemiesNearby = job.expireRequiresEnemiesNearby,
                intervalScalingTarget = job.intervalScalingTarget
            };
            // A Wait job that ends on its own: no distance-based expiry, and when it expires it ends rather than asking
            // the think tree, which could keep it going.
            job.def = JobDefOf.Wait;
            job.expiryInterval = PlaceholderTicks;
            job.checkOverrideOnExpire = false;
            job.expireRequiresEnemiesNearby = false;
            job.intervalScalingTarget = TargetIndex.None;
            __instance.curDriver = wait;
        }

        /// <summary>
        /// Loading: puts back this mod's job from the extra entry, before the game checks the pawn's job and while
        /// references are still to be resolved, so the driver's partners and bed resolve as they would in its usual place.
        /// </summary>
        private static void AfterExposeData(Pawn_JobTracker __instance, Pawn ___pawn)
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars || !Scribe.EnterNode(EntryName))
            {
                return;
            }
            JobDef? def = null;
            JobDriver? driver = null;
            int expiryInterval = -1;
            bool checkOverrideOnExpire = false, expireRequiresEnemiesNearby = false;
            TargetIndex intervalScalingTarget = TargetIndex.None;
            try
            {
                Scribe_Defs.Look(ref def, "def");
                Scribe_Values.Look(ref expiryInterval, "expiryInterval", -1);
                Scribe_Values.Look(ref checkOverrideOnExpire, "checkOverrideOnExpire");
                Scribe_Values.Look(ref expireRequiresEnemiesNearby, "expireRequiresEnemiesNearby");
                Scribe_Values.Look(ref intervalScalingTarget, "intervalScalingTarget");
                Scribe_Deep.Look(ref driver, "driver");
            }
            finally
            {
                Scribe.ExitNode();
            }
            Job job = __instance.curJob;
            if (driver != null)
            {
                // Set up as the game sets up a driver it loads itself, whether or not it is put back: the game set it up
                // to finish loading, and that needs the pawn.
                driver.pawn = ___pawn;
                driver.job = job;
            }
            if (job == null || job.def != JobDefOf.Wait || def == null || driver == null)
            {
                Log.Warning("[Same Room Lovin'] " + ___pawn.ToStringSafe() + "'s saved lovin' couldn't be put back (job " + job.ToStringSafe() + ", def " + def.ToStringSafe()
                            + ", driver " + driver.ToStringSafe() + "), so the pawn waits a moment and goes on as usual.");
                return;
            }
            job.def = def;
            job.expiryInterval = expiryInterval;
            job.checkOverrideOnExpire = checkOverrideOnExpire;
            job.expireRequiresEnemiesNearby = expireRequiresEnemiesNearby;
            job.intervalScalingTarget = intervalScalingTarget;
            __instance.curDriver = driver;
        }

        /// <summary>Saving: puts the pawn's job back as it was once the game has written it, even if writing it threw.</summary>
        private static Exception? FinallyAfterExposeData(Exception? __exception, Swapped? __state)
        {
            PutBack(__state);
            return __exception;
        }

        private static void PutBack(Swapped? s)
        {
            if (s == null)
            {
                return;
            }
            s.job.def = s.def;
            s.job.expiryInterval = s.expiryInterval;
            s.job.checkOverrideOnExpire = s.checkOverrideOnExpire;
            s.job.expireRequiresEnemiesNearby = s.expireRequiresEnemiesNearby;
            s.job.intervalScalingTarget = s.intervalScalingTarget;
            s.tracker.curDriver = s.driver;
        }
    }
}
