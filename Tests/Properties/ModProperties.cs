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
