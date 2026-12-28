using System;
using System.Collections.Generic;
using SameRoomLovin;
using Verse;

/// <summary>Stands in for the mod author's own code, which the README's example calls.</summary>
internal static class YourMod
{
    internal static void GiveLovinOutcome(Pawn pawn, IReadOnlyList<Pawn> partners)
    {
    }
}

/// <summary>
/// The README's example calls these by reflection, so the compiler can't check what it passes. These are the same calls
/// made directly: keep them in step with the example.
/// </summary>
internal static class DirectCalls
{
    internal static void Register()
    {
        SameRoomLovinAPI.AddStartCheck("your.packageid", new Func<Pawn, string>(pawn => null));
        SameRoomLovinAPI.AddLovinFinished("your.packageid", new Action<Pawn, IReadOnlyList<Pawn>>(YourMod.GiveLovinOutcome));
    }
}
