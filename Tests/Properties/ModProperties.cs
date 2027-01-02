using System;
using System.Globalization;
using System.Reflection;
using RimWorld;
using SameRoomLovin;
using Verse;
using Verse.AI;

namespace RimWorldTests;

internal static class ModProperties
{
    internal static void Register(PropertySuite suite)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
        var outdoorCells = typeof(SRL_Settings).GetMethod("OutdoorCells", hidden)
            .CreateDelegate<Func<OutdoorBedsMode, string?>>();
        suite.Add("outdoor-distance-text", sample =>
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(sample.Pick("culture", "ar-SA", "de-DE", "fa-IR", "fr-FR"));
                // Translations match these numbers literally in their replacement rules.
                if (outdoorCells(OutdoorBedsMode.WithinShortDistance) != "6"
                    || outdoorCells(OutdoorBedsMode.WithinMediumDistance) != "12"
                    || outdoorCells(OutdoorBedsMode.WithinLongDistance) != "24"
                    || outdoorCells(OutdoorBedsMode.AnyDistance) != null
                    || outdoorCells(OutdoorBedsMode.EnclosedRoomsOnly) != null)
                    throw new Exception("Outdoor bed distances no longer match the translation options");
            }
            finally { CultureInfo.CurrentCulture = previous; }
        });

        var chance = typeof(SRL_JobGiver_DoLovin_Primary).GetMethod("HourlyChance", hidden)
            .CreateDelegate<Func<float, float>>();
        suite.Add("hourly-chance", sample =>
        {
            float first = sample.Int("first", 1, 4096) / 64f;
            float later = first + sample.Int("delay", 0, 2048) / 64f;
            float a = chance(first), b = chance(later);
            if (!(0 < b && b <= a && a <= 1) ||
                (first <= 1 ? a != 1f : Math.Abs(a * first - 1f) > 1e-6f))
                throw new Exception($"Unexpected probabilities {a} and {b} for {first} and {later} hours");
        });

        suite.Add("approach-duration", sample =>
        {
            int ticks = sample.Int("ticks", 250, 2750);
            float factor = sample.Int("hundredths", 1, 500) / 100f;
            float limit = 2147483648f / ticks;
            foreach (float candidate in new[]
            {
                factor, 0f, -1f, float.NaN, float.PositiveInfinity, float.Epsilon, float.MaxValue,
                MathF.BitDecrement(limit), limit, MathF.BitIncrement(limit)
            })
            {
                int expected;
                try { expected = Math.Max(0, checked((int)(ticks * candidate))); }
                catch (OverflowException) { expected = 0; }
                int actual = SRL_LovinUtility.ScaledDurationTicks(ticks, candidate);
                if (actual != expected)
                    throw new Exception($"Scaling {ticks} ticks by {candidate} gave {actual}, expected {expected}");
            }
            if (SRL_LovinUtility.ScaledDurationTicks(1024, 1f / 1024) != 1 ||
                SRL_LovinUtility.ScaledDurationTicks(1024, 2_097_152f) != 0)
                throw new Exception("The timer must accept one tick and reject exactly 2^31 ticks");
        });

        // Each callback is registered once by the API, even across repeated cases.
        string? verdict = null;
        bool handles = false;
        Func<Pawn, string?> start = _ => verdict;
        Func<Pawn, Pawn, bool> handler = (_, _) => handles;
        suite.Add("hook-results", sample =>
        {
            const string owner = "test.hooks";
            SameRoomLovinAPI.AddStartCheck(owner, start);
            SameRoomLovinAPI.AddPregnancyHandler(owner, handler);
            var pawn = new Pawn();
            verdict = sample.Pick<string?>("verdict", null, "", "busy");
            handles = sample.Pick("handles", false, true);
            bool logging = sample.Pick("logging", false, true);
            bool previous = SRL_Settings.diagnosticLogging;
            try
            {
                SRL_Settings.diagnosticLogging = logging;
                string? expected = verdict switch { null => null, "" => "ruled out (test.hooks)", _ => "busy (test.hooks)" };
                if (SameRoomLovinAPI.WhyRuledOutStarting(pawn) != expected)
                    throw new Exception("Only a null verdict allows the job to start.");
                bool handled = SameRoomLovinAPI.TryHandlePregnancy(pawn, new Pawn(), out string? report);
                if (handled != handles || report != (logging && handles ? "pregnancy left to " + owner : null))
                    throw new Exception("The pregnancy handler's decision must be independent of its diagnostic text.");
            }
            finally
            {
                SRL_Settings.diagnosticLogging = previous;
            }
        });

        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var joining = typeof(JobDriver_Lovin_Group_Primary).GetMethod("CanJoin", instance)
            .CreateDelegate<Func<JobDriver_Lovin_Group_Primary, Pawn?, Building_Bed?, bool>>();
        var leading = typeof(JobDriver_Lovin_Group_Secondary).GetMethod("InitiatorStillLeading", instance)
            .CreateDelegate<Func<JobDriver_Lovin_Group_Secondary, bool>>();
        suite.Add("missing-group-targets", sample =>
        {
            Pawn? partner = sample.Pick("partner", false, true) ? new Pawn() : null;
            Building_Bed? bed = sample.Pick("bed", false, true) ? new Building_Bed() : null;
            if (joining(new JobDriver_Lovin_Group_Primary(), partner, bed))
                throw new Exception("A missing or unspawned partner or bed cannot join a group.");
            var job = new Job();
            if (partner != null) job.targetA = partner;
            var member = new JobDriver_Lovin_Group_Secondary { job = job };
            if (leading(member))
                throw new Exception("A missing starter or a starter without a job cannot lead a group.");
            if (SameRoomLovinAPI.IsLovinJob(null) || SameRoomLovinAPI.CurrentLovinPartners(partner).Count != 0)
                throw new Exception("A missing pawn or job must have no current partners.");
        });

        suite.Add("group-leader", sample =>
        {
            bool listed = sample.Pick("listed", false, true);
            bool ended = sample.Pick("ended", false, true);
            var starter = new Pawn();
            var member = new Pawn();
            var group = new JobDef();
            var job = new Job { def = group };
            job.GetTargetQueue(TargetIndex.A).Add(listed ? member : new Pawn());
            starter.jobs = new Pawn_JobTracker(starter)
            {
                curJob = job,
                curDriver = new JobDriver_Lovin_Group_Primary { groupEnded = ended }
            };
            var joiningJob = new JobDriver_Lovin_Group_Secondary { pawn = member, job = new Job { targetA = starter } };
            JobDef? previous = SRL_JobDefOf.SRL_Lovin_Group_Primary;
            try
            {
                SRL_JobDefOf.SRL_Lovin_Group_Primary = group;
                if (leading(joiningJob) != (listed && !ended))
                    throw new Exception("Only a live group that lists the member can still lead it.");
                job.targetQueueA = null;
                if (leading(joiningJob))
                    throw new Exception("A group with no partner list cannot lead a member.");
            }
            finally
            {
                SRL_JobDefOf.SRL_Lovin_Group_Primary = previous;
            }
        });

        var similar = typeof(SRL_Diagnostics).GetMethod("SimilarChance", hidden)
            .CreateDelegate<Func<float, float, bool>>();
        suite.Add("room-check-threshold", sample =>
        {
            int first = sample.Int("first", 1, 10000) * 4;
            int second = first + first / 4 + sample.Int("offset", -2, 2);
            int noRoll = sample.Int("noRoll", -10, 0);
            if (similar(first, second) != (4 * second <= 5 * first) ||
                similar(first, second) != similar(second, first) ||
                similar(noRoll, first) || similar(first, noRoll) || !similar(noRoll, 0))
                throw new Exception("Room check logging disagrees with the quarter-change rule");
        });
    }
}
