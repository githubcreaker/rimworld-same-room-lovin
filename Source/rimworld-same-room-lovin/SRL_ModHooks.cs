using System;
using System.Reflection;
using RimWorld;
using Verse;

namespace SameRoomLovin
{
    /// <summary>
    /// What other mods add to the end of vanilla's lovin', given here too at the end of this mod's own lovin' jobs
    /// (separate beds and groups), which those mods' patches on vanilla's job never see. Lovers sharing a bed get
    /// vanilla's job, so they get these from the mods themselves. Each hook calls the other mod's own method through
    /// reflection, so this mod needs no reference to it: a hook does nothing while its mod isn't active, and turns
    /// itself off with a warning if the method is missing or fails.
    /// </summary>
    public static class SRL_ModHooks
    {
        public const string RomanceOnTheRimPackageId = "telardo.RomanceOnTheRim";

        /// <summary>What Romance On The Rim adds to its Romance need at the end of vanilla's lovin'.</summary>
        public const float RomanceOnTheRimGainFromLovin = 0.5f;

        private const string RomanceOnTheRimNeedDefName = "RomanceOnTheRim_Need_Romance";

        /// <summary>
        /// Romance On The Rim's RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float), which raises a pawn's
        /// Romance need when the need is active for it. Null while the mod isn't active or the method can't be used.
        /// </summary>
        private static Action<Pawn, float> romanceOnTheRimGain = FindRomanceOnTheRimGain(out romanceOnTheRimStatus);

        private static string romanceOnTheRimStatus;

        private static Action<Pawn, float> FindRomanceOnTheRimGain(out string status)
        {
            if (!ModsConfig.IsActive(RomanceOnTheRimPackageId))
            {
                status = "not active";
                return null;
            }
            Type type = GenTypes.GetTypeInAnyAssembly("RomanceOnTheRim.RomanceUtility");
            Type[] parameters = { typeof(Pawn), typeof(float) };
            // The ...ForPawn method is the one it keeps for other mods; the other is what its own patch calls.
            MethodInfo method = type?.GetMethod("TryAffectRomanceNeedLevelForPawn", BindingFlags.Public | BindingFlags.Static, null, parameters, null)
                ?? type?.GetMethod("TryAffectRomanceNeedLevel", BindingFlags.Public | BindingFlags.Static, null, parameters, null);
            if (method == null)
            {
                status = "active, but its RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float) wasn't found, so lovers in separate beds and groups don't get its Romance need from lovin'";
                Log.Warning("[Same Room Lovin'] Romance On The Rim is active, but its RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float) wasn't found, so lovin' between separate beds and group lovin' won't raise its Romance need. Lovers sharing a bed still get it from Romance On The Rim itself.");
                return null;
            }
            try
            {
                Action<Pawn, float> gain = (Action<Pawn, float>)Delegate.CreateDelegate(typeof(Action<Pawn, float>), method);
                status = "active: lovers in separate beds and groups get its Romance need from lovin' (+" + RomanceOnTheRimGainFromLovin + ", once per lovin'), through " + type.Name + "." + method.Name;
                return gain;
            }
            catch (Exception e)
            {
                status = "active, but its " + type.Name + "." + method.Name + " couldn't be used (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Couldn't use Romance On The Rim's " + type.Name + "." + method.Name + "; lovin' between separate beds and group lovin' won't raise its Romance need. " + e);
                return null;
            }
        }

        /// <summary>For the diagnostic report: each hook, and whether it is in use.</summary>
        public static string Status => "Romance On The Rim [" + RomanceOnTheRimPackageId + "]: " + romanceOnTheRimStatus;

        /// <summary>Whether a hook's mod is active but the hook couldn't be set up, for the diagnostic report.</summary>
        public static bool HasProblem => romanceOnTheRimGain == null && ModsConfig.IsActive(RomanceOnTheRimPackageId);

        /// <summary>
        /// Gives <paramref name="pawn"/> what the hooked mods add at the end of vanilla's lovin'. Called once per pawn
        /// for each lovin' of this mod's that ends with the full outcome, as vanilla's lovin' gives these once each.
        /// Returns what changed, for diagnostic logging, or null while that is off or no hook is in use.
        /// </summary>
        public static string GiveModLovinOutcomes(Pawn pawn)
        {
            Action<Pawn, float> gain = romanceOnTheRimGain;
            if (gain == null)
            {
                return null;
            }
            Need need = SRL_Diagnostics.Enabled ? pawn.needs?.AllNeeds.Find(n => n.def.defName == RomanceOnTheRimNeedDefName) : null;
            float before = need?.CurLevel ?? 0f;
            try
            {
                gain(pawn, RomanceOnTheRimGainFromLovin);
            }
            catch (Exception e)
            {
                // Romance On The Rim changed so this no longer works; don't try it again.
                romanceOnTheRimGain = null;
                romanceOnTheRimStatus = "active, but its Romance need hook failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Romance On The Rim's Romance need hook failed and is turned off; lovin' between separate beds and group lovin' won't raise the need from now on. " + e);
                return SRL_Diagnostics.Enabled ? "Romance On The Rim's Romance need: the hook failed" : null;
            }
            if (!SRL_Diagnostics.Enabled)
            {
                return null;
            }
            if (need == null)
            {
                return "Romance On The Rim's Romance need: the pawn has none";
            }
            return need.CurLevel > before
                ? "Romance On The Rim's Romance need " + before.ToStringPercent() + " to " + need.CurLevel.ToStringPercent()
                : "Romance On The Rim's Romance need unchanged at " + before.ToStringPercent() + " (inactive for this pawn, or already full)";
        }
    }
}
