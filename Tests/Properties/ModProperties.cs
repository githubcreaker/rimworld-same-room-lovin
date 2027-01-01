using System;
using System.Reflection;
using SameRoomLovin;

namespace RimWorldTests;

internal static class ModProperties
{
    internal static void Register(PropertySuite suite)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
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
