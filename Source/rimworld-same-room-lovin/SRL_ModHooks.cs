using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace SameRoomLovin
{
    /// <summary>
    /// What other lovin' mods add to lovin', given here too for lovin' that those mods' own code never sees. Each hook
    /// calls the other mod's own method through reflection, so this mod needs no reference to it: a hook does nothing
    /// while its mod isn't active, and turns itself off with a warning if the method is missing or fails.
    /// <list type="bullet">
    /// <item>Romance On The Rim raises its Romance need at the end of vanilla's lovin'. Lovers sharing a bed get
    /// vanilla's job, so they get it from Romance On The Rim itself; this mod gives it at the end of its own lovin' jobs
    /// (separate beds and groups).</item>
    /// <item>Intimacy replaces vanilla's lovin' with its own, and its own lovin' raises its Intimacy need. While it is
    /// active, lovers sharing a bed get this mod's own lovin' job too, since vanilla's would give them nothing of
    /// Intimacy's, and every lovin' of this mod's follows Intimacy: its rules for who can never have lovin', its
    /// Intimacy need, and its pregnancy roll (with its contraceptives and chance setting).</item>
    /// </list>
    /// </summary>
    public static class SRL_ModHooks
    {
        public const string RomanceOnTheRimPackageId = "telardo.RomanceOnTheRim";

        /// <summary>What Romance On The Rim adds to its Romance need at the end of vanilla's lovin'.</summary>
        public const float RomanceOnTheRimGainFromLovin = 0.5f;

        private const string RomanceOnTheRimNeedDefName = "RomanceOnTheRim_Need_Romance";

        public const string IntimacyPackageId = "LovelyDovey.Sex.WithEuterpe";

        /// <summary>
        /// What Intimacy's own lovin' adds to its Intimacy need (its CommonChecks.intimacyFromLovin), used when that
        /// field can't be read.
        /// </summary>
        public const float IntimacyDefaultGainFromLovin = 0.2f;

        private const string IntimacyNeedDefName = "SEX_Intimacy";

        /// <summary>
        /// Romance On The Rim's RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float), which raises a pawn's
        /// Romance need when the need is active for it. Null while the mod isn't active or the method can't be used.
        /// </summary>
        private static Action<Pawn, float> romanceOnTheRimGain = FindRomanceOnTheRimGain(out romanceOnTheRimStatus);

        private static string romanceOnTheRimStatus;

        /// <summary>
        /// Whether Intimacy is active. It replaces vanilla's lovin' with its own, so while it is, lovers sharing a bed
        /// get this mod's own lovin' job instead of vanilla's.
        /// </summary>
        public static readonly bool IntimacyActive = ModsConfig.IsActive(IntimacyPackageId);

        /// <summary>Intimacy's CommonChecks.TryGainIntimacy(Pawn, float), which raises its Intimacy need.</summary>
        private static Action<Pawn, float> intimacyGain;

        /// <summary>Intimacy's CommonChecks.intimacyFromLovin, what its own lovin' adds to the need.</summary>
        private static FieldInfo intimacyGainField;

        /// <summary>
        /// Intimacy's SexUtilities.CanEverDoLovin(Pawn): false for pawns it never lets have lovin' (asexual, an
        /// ideoligion against lovin', hediffs such as Anomaly's inhumanized, or too young).
        /// </summary>
        private static Func<Pawn, bool> intimacyCanEverDoLovin;

        /// <summary>
        /// Intimacy's SexUtilities.DoPregnancy(Pawn, Pawn), the pregnancy roll at the end of its own lovin': a
        /// contraceptive carried by either pawn is used up instead, and its chance setting applies.
        /// </summary>
        private static Action<Pawn, Pawn> intimacyPregnancy;

        private static string intimacyStatus = FindIntimacyHooks();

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

        /// <summary>Sets up the Intimacy hooks that can be used, and returns their status for the diagnostic report.</summary>
        private static string FindIntimacyHooks()
        {
            if (!IntimacyActive)
            {
                return "not active";
            }
            Type checks = GenTypes.GetTypeInAnyAssembly("LoveyDoveySexWithEuterpe.CommonChecks");
            Type sex = GenTypes.GetTypeInAnyAssembly("LoveyDoveySexWithEuterpe.SexUtilities");
            List<string> missing = new List<string>();
            intimacyGain = Bind<Action<Pawn, float>>(checks, "CommonChecks", "TryGainIntimacy", missing, "its Intimacy need won't be raised", typeof(Pawn), typeof(float));
            intimacyCanEverDoLovin = Bind<Func<Pawn, bool>>(sex, "SexUtilities", "CanEverDoLovin", missing, "pawns it never lets have lovin', such as asexual ones, can still have it", typeof(Pawn));
            intimacyPregnancy = Bind<Action<Pawn, Pawn>>(sex, "SexUtilities", "DoPregnancy", missing, "pregnancy uses this mod's own roll, without its contraceptives or chance setting", typeof(Pawn), typeof(Pawn));
            intimacyGainField = checks?.GetField("intimacyFromLovin", BindingFlags.Public | BindingFlags.Static);
            if (intimacyGainField != null && intimacyGainField.FieldType != typeof(float))
            {
                intimacyGainField = null;
            }
            string status = "active: it replaces vanilla's lovin', so lovers sharing a bed get this mod's lovin' job too. Every lovin' here "
                + (intimacyCanEverDoLovin != null ? "follows its rules for who can never have lovin', " : "")
                + (intimacyGain != null ? "raises its Intimacy need (+" + IntimacyGainFromLovin().ToStringPercent() + ", as its own lovin' does), " : "")
                + (intimacyPregnancy != null ? "leaves pregnancy to its own roll (contraceptives, its chance setting), " : "")
                + "and uses vanilla's lovin' cooldown, which Intimacy shares";
            if (missing.Count > 0)
            {
                status += ". Not found, so not in use: " + string.Join("; ", missing);
                Log.Warning("[Same Room Lovin'] Intimacy is active, but some of its methods this mod calls weren't found: " + string.Join("; ", missing) + ".");
            }
            return status;
        }

        /// <summary>
        /// A delegate for the public static method <paramref name="name"/> of <paramref name="type"/> with
        /// <paramref name="parameters"/>, or null after adding what is missing, and what that means, to
        /// <paramref name="missing"/>.
        /// </summary>
        private static T Bind<T>(Type type, string typeName, string name, List<string> missing, string effect, params Type[] parameters) where T : Delegate
        {
            MethodInfo method = type?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, parameters, null);
            if (method != null)
            {
                try
                {
                    return (T)Delegate.CreateDelegate(typeof(T), method);
                }
                catch (ArgumentException)
                {
                    // A method by that name and parameters, but returning something else: as missing.
                }
            }
            missing.Add(typeName + "." + name + " (" + effect + ")");
            return null;
        }

        private static float IntimacyGainFromLovin()
        {
            return intimacyGainField != null ? (float)intimacyGainField.GetValue(null) : IntimacyDefaultGainFromLovin;
        }

        /// <summary>For the diagnostic report: each hooked mod, and which of its hooks are in use.</summary>
        public static IEnumerable<string> Status
        {
            get
            {
                yield return "Romance On The Rim [" + RomanceOnTheRimPackageId + "]: " + romanceOnTheRimStatus;
                yield return "Intimacy [" + IntimacyPackageId + "]: " + intimacyStatus;
            }
        }

        /// <summary>Whether a hooked mod is active but one of its hooks couldn't be set up, for the diagnostic report.</summary>
        public static bool HasProblem => (romanceOnTheRimGain == null && ModsConfig.IsActive(RomanceOnTheRimPackageId))
            || (IntimacyActive && (intimacyGain == null || intimacyCanEverDoLovin == null || intimacyPregnancy == null));

        /// <summary>
        /// Why a hooked mod never lets <paramref name="pawn"/> have lovin', or null if none does. The pawn is named only
        /// while diagnostic logging is on.
        /// </summary>
        public static string WhyModsRuleOutLovin(Pawn pawn)
        {
            Func<Pawn, bool> canEver = intimacyCanEverDoLovin;
            if (canEver == null)
            {
                return null;
            }
            try
            {
                if (canEver(pawn))
                {
                    return null;
                }
            }
            catch (Exception e)
            {
                intimacyCanEverDoLovin = null;
                intimacyStatus += ". Its rules for who can never have lovin' failed and were turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Intimacy's SexUtilities.CanEverDoLovin failed and is turned off; this mod's lovin' won't follow its rules for who can never have lovin' from now on. " + e);
                return null;
            }
            return SRL_Diagnostics.Enabled
                ? "Intimacy never lets " + SRL_Diagnostics.Name(pawn) + " have lovin' (an asexual trait, their ideoligion, a hediff such as inhumanized, or too young)"
                : "Intimacy rules it out";
        }

        /// <summary>
        /// Gives <paramref name="pawn"/> what the hooked mods add at the end of lovin'. Called once per pawn for each
        /// lovin' of this mod's that ends with the full outcome, as the mods' own lovin' gives these once each.
        /// Returns what changed, for diagnostic logging, or null while that is off or no hook is in use.
        /// </summary>
        public static string GiveModLovinOutcomes(Pawn pawn)
        {
            string romance = GiveRomanceOnTheRimOutcome(pawn);
            string intimacy = GiveIntimacyOutcome(pawn);
            return romance == null ? intimacy : intimacy == null ? romance : romance + "; " + intimacy;
        }

        private static string GiveRomanceOnTheRimOutcome(Pawn pawn)
        {
            Action<Pawn, float> gain = romanceOnTheRimGain;
            if (gain == null)
            {
                return null;
            }
            Need need = SRL_Diagnostics.Enabled ? FindNeed(pawn, RomanceOnTheRimNeedDefName) : null;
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
            return SRL_Diagnostics.Enabled ? DescribeNeedChange("Romance On The Rim's Romance need", need, before) : null;
        }

        private static string GiveIntimacyOutcome(Pawn pawn)
        {
            Action<Pawn, float> gain = intimacyGain;
            if (gain == null)
            {
                return null;
            }
            Need need = SRL_Diagnostics.Enabled ? FindNeed(pawn, IntimacyNeedDefName) : null;
            float before = need?.CurLevel ?? 0f;
            try
            {
                gain(pawn, IntimacyGainFromLovin());
            }
            catch (Exception e)
            {
                intimacyGain = null;
                intimacyStatus += ". Its Intimacy need hook failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Intimacy's Intimacy need hook failed and is turned off; this mod's lovin' won't raise the need from now on. " + e);
                return SRL_Diagnostics.Enabled ? "Intimacy's Intimacy need: the hook failed" : null;
            }
            return SRL_Diagnostics.Enabled ? DescribeNeedChange("Intimacy's Intimacy need", need, before) : null;
        }

        private static Need FindNeed(Pawn pawn, string defName)
        {
            List<Need> needs = pawn.needs?.AllNeeds;
            if (needs == null)
            {
                return null;
            }
            foreach (Need need in needs)
            {
                if (need.def.defName == defName)
                {
                    return need;
                }
            }
            return null;
        }

        private static string DescribeNeedChange(string label, Need need, float before)
        {
            if (need == null)
            {
                return label + ": the pawn has none";
            }
            return need.CurLevel > before
                ? label + " " + before.ToStringPercent() + " to " + need.CurLevel.ToStringPercent()
                : label + " unchanged at " + before.ToStringPercent() + " (inactive for this pawn, or already full)";
        }

        /// <summary>
        /// Leaves the pregnancy roll for lovin' between <paramref name="pawn"/> and <paramref name="partner"/> to a hooked
        /// mod, if one does pregnancy its own way. Both pawns' outcomes call this, but the mod rolls once per pair, as its
        /// own lovin' does: in the outcome of the pawn with the lower ID. Returns false when no mod takes the roll, so
        /// this mod rolls itself. <paramref name="pregnancy"/> is what came of it, for diagnostic logging, or null while
        /// that is off.
        /// </summary>
        public static bool TryModPregnancy(Pawn pawn, Pawn partner, out string pregnancy)
        {
            Action<Pawn, Pawn> roll = intimacyPregnancy;
            pregnancy = null;
            if (roll == null)
            {
                return false;
            }
            if (pawn.thingIDNumber > partner.thingIDNumber)
            {
                if (SRL_Diagnostics.Enabled)
                {
                    pregnancy = "pregnancy left to Intimacy, rolled once for the pair in " + SRL_Diagnostics.Name(partner) + "'s outcome";
                }
                return true;
            }
            Pawn mother = pawn.gender == Gender.Female ? pawn : partner.gender == Gender.Female ? partner : null;
            bool wasPregnant = mother != null && mother.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
            int itemsBefore = SRL_Diagnostics.Enabled ? CarriedItems(pawn) + CarriedItems(partner) : 0;
            try
            {
                roll(pawn, partner);
            }
            catch (Exception e)
            {
                intimacyPregnancy = null;
                intimacyStatus += ". Its pregnancy roll failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Intimacy's pregnancy roll failed and is turned off; this mod's lovin' uses its own pregnancy roll from now on. " + e);
                return false;
            }
            if (!SRL_Diagnostics.Enabled)
            {
                return true;
            }
            Pawn father = pawn.gender == Gender.Male ? pawn : partner.gender == Gender.Male ? partner : null;
            bool pregnant = mother != null && mother.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
            pregnancy = "pregnancy left to Intimacy: "
                + (mother == null || father == null ? "no roll, as it needs a male and a female partner"
                    : CarriedItems(pawn) + CarriedItems(partner) < itemsBefore ? "a contraceptive was used up, so no pregnancy"
                    : wasPregnant ? "already pregnant"
                    : pregnant ? "pregnant"
                    : "none");
            return true;
        }

        /// <summary>How many items <paramref name="pawn"/> carries, to tell when Intimacy uses up a contraceptive.</summary>
        private static int CarriedItems(Pawn pawn)
        {
            int count = 0;
            if (pawn.inventory != null)
            {
                foreach (Thing thing in pawn.inventory.innerContainer)
                {
                    count += thing.stackCount;
                }
            }
            return count;
        }
    }
}
