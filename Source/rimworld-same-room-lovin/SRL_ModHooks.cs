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
    /// <item>Way Better Romance keeps asexual pawns from starting vanilla's lovin' and leaves sex-repulsed partners out
    /// of it, through its patches on vanilla's lovin' job giver. Lovers sharing a bed get vanilla's job (unless Intimacy
    /// is active), so it applies to them itself; this mod's own job giver follows the same rules. Its hookups and dates
    /// leave vanilla's lovin' job alone, and this mod adds its own lovin' jobs to that list.</item>
    /// </list>
    /// Set up at startup, once the game's defs are loaded. Each hook registers with <see cref="SameRoomLovinAPI"/>, as
    /// other mods can, and this mod's lovin' calls them through it.
    /// </summary>
    [StaticConstructorOnStartup]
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

        public const string WayBetterRomancePackageId = "divineDerivative.Romance";

        /// <summary>Whether Way Better Romance is active.</summary>
        public static readonly bool WayBetterRomanceActive = ModsConfig.IsActive(WayBetterRomancePackageId);

        /// <summary>
        /// Way Better Romance's SexualityUtility.IsAsexual(Pawn). Its prefix on vanilla's JobGiver_DoLovin.TryGiveJob
        /// keeps asexual pawns from starting lovin'.
        /// </summary>
        private static Func<Pawn, bool> wayBetterRomanceIsAsexual;

        /// <summary>
        /// Way Better Romance's SexualityUtility.SexRepulsed(Pawn, Pawn): asexual, with an asexual rating below 20%. Its
        /// patches on vanilla's lovin' leave such partners out (RomanceUtilities.GetPartnerInMyBedForLovin).
        /// </summary>
        private static Func<Pawn, Pawn, bool> wayBetterRomanceSexRepulsed;

        /// <summary>Whether this mod's lovin' jobs are on Way Better Romance's list of jobs its hookups and dates never interrupt.</summary>
        private static bool wayBetterRomanceLeavesLovinAlone;

        private static string wayBetterRomanceStatus = FindWayBetterRomanceHooks();

        /// <summary>Set last, once every hook above is set up; only its initializer matters.</summary>
        private static readonly bool hooksRegistered = RegisterHooks();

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

        /// <summary>Sets up the Way Better Romance hooks that can be used, and returns their status for the diagnostic report.</summary>
        private static string FindWayBetterRomanceHooks()
        {
            if (!WayBetterRomanceActive)
            {
                return "not active";
            }
            Type sexuality = GenTypes.GetTypeInAnyAssembly("BetterRomance.SexualityUtility");
            List<string> missing = new List<string>();
            wayBetterRomanceIsAsexual = Bind<Func<Pawn, bool>>(sexuality, "SexualityUtility", "IsAsexual", missing, "asexual pawns can still start lovin' in separate beds and groups", typeof(Pawn));
            wayBetterRomanceSexRepulsed = Bind<Func<Pawn, Pawn, bool>>(sexuality, "SexualityUtility", "SexRepulsed", missing, "sex-repulsed partners can still be chosen in separate beds and groups", typeof(Pawn), typeof(Pawn));
            wayBetterRomanceLeavesLovinAlone = AddToWayBetterRomanceCantInterruptJobs();
            if (!wayBetterRomanceLeavesLovinAlone)
            {
                missing.Add("PawnAvailabilityExtensions.CantInterruptJobs (its hookups and dates can interrupt this mod's lovin')");
            }
            // While Intimacy is active, lovers sharing a bed get this mod's job too, so these rules cover them as well.
            string status = (IntimacyActive
                    ? "active: Intimacy is active too, so lovers sharing a bed get this mod's lovin' job, not vanilla's. In all of this mod's lovin', "
                    : "active: lovers sharing a bed get vanilla's lovin' job, which it patches itself. In separate beds and groups, ")
                + (wayBetterRomanceIsAsexual != null ? "asexual pawns don't start lovin', " : "")
                + (wayBetterRomanceSexRepulsed != null ? "sex-repulsed partners are left out, " : "")
                + (wayBetterRomanceLeavesLovinAlone ? "its hookups and dates don't interrupt this mod's lovin', " : "")
                + "as with vanilla's lovin'. Its lovin' interval and age settings, love relations and asexual lovin' memories reach all of this mod's lovin' through the vanilla code it patches";
            if (missing.Count > 0)
            {
                status += ". Not found, so not in use: " + string.Join("; ", missing);
                Log.Warning("[Same Room Lovin'] Way Better Romance is active, but some of its code this mod uses wasn't found: " + string.Join("; ", missing) + ".");
            }
            return status;
        }

        /// <summary>
        /// Registers the active mods' hooks with <see cref="SameRoomLovinAPI"/>, in the order they are asked: Intimacy's
        /// rules before Way Better Romance's, and Romance On The Rim's need before Intimacy's.
        /// </summary>
        private static bool RegisterHooks()
        {
            if (ModsConfig.IsActive(RomanceOnTheRimPackageId))
            {
                SameRoomLovinAPI.AddOwnLovinFinished(RomanceOnTheRimPackageId, (pawn, _) => GiveRomanceOnTheRimOutcome(pawn));
            }
            if (IntimacyActive)
            {
                SameRoomLovinAPI.AddOwnStartCheck(IntimacyPackageId, WhyIntimacyRulesOut);
                SameRoomLovinAPI.AddOwnPartnerCheck(IntimacyPackageId, (_, partner) => WhyIntimacyRulesOut(partner));
                SameRoomLovinAPI.AddOwnLovinFinished(IntimacyPackageId, (pawn, _) => GiveIntimacyOutcome(pawn));
                SameRoomLovinAPI.AddOwnPregnancyHandler(IntimacyPackageId, RollIntimacyPregnancy);
            }
            if (WayBetterRomanceActive)
            {
                SameRoomLovinAPI.AddOwnStartCheck(WayBetterRomancePackageId, WhyWayBetterRomanceRulesOutStarting);
                SameRoomLovinAPI.AddOwnPartnerCheck(WayBetterRomancePackageId, (_, partner) => WhyWayBetterRomanceRulesOutPartner(partner));
            }
            return true;
        }

        /// <summary>
        /// Adds this mod's lovin' jobs to Way Better Romance's PawnAvailabilityExtensions.CantInterruptJobs, the jobs its
        /// hookups and dates never interrupt, where vanilla's lovin' job already is. Returns whether they are on it.
        /// </summary>
        private static bool AddToWayBetterRomanceCantInterruptJobs()
        {
            Type availability = GenTypes.GetTypeInAnyAssembly("BetterRomance.PawnAvailabilityExtensions");
            FieldInfo field = availability?.GetField("CantInterruptJobs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                if (!(field?.GetValue(null) is List<JobDef> jobs))
                {
                    return false;
                }
                foreach (JobDef def in new[] { SRL_JobDefOf.SRL_Lovin_Standard, SRL_JobDefOf.SRL_Lovin_Group_Primary, SRL_JobDefOf.SRL_Lovin_Group_Secondary })
                {
                    if (def != null && !jobs.Contains(def))
                    {
                        jobs.Add(def);
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("[Same Room Lovin'] Couldn't add this mod's lovin' jobs to Way Better Romance's jobs not to interrupt. " + e);
                return false;
            }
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
                yield return "Way Better Romance [" + WayBetterRomancePackageId + "]: " + wayBetterRomanceStatus;
            }
        }

        /// <summary>Whether a hooked mod is active but one of its hooks couldn't be set up, for the diagnostic report.</summary>
        public static bool HasProblem => (romanceOnTheRimGain == null && ModsConfig.IsActive(RomanceOnTheRimPackageId))
            || (IntimacyActive && (intimacyGain == null || intimacyCanEverDoLovin == null || intimacyPregnancy == null))
            || (WayBetterRomanceActive && (wayBetterRomanceIsAsexual == null || wayBetterRomanceSexRepulsed == null || !wayBetterRomanceLeavesLovinAlone));

        /// <summary>
        /// Why Intimacy never lets <paramref name="pawn"/> have lovin', or null if it does. The pawn is named only while
        /// diagnostic logging is on, as in the other checks.
        /// </summary>
        private static string WhyIntimacyRulesOut(Pawn pawn)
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

        /// <summary>Why Way Better Romance doesn't let <paramref name="pawn"/> start lovin' (asexual), or null.</summary>
        private static string WhyWayBetterRomanceRulesOutStarting(Pawn pawn)
        {
            Func<Pawn, bool> isAsexual = wayBetterRomanceIsAsexual;
            if (isAsexual == null)
            {
                return null;
            }
            try
            {
                if (!isAsexual(pawn))
                {
                    return null;
                }
            }
            catch (Exception e)
            {
                wayBetterRomanceIsAsexual = null;
                wayBetterRomanceStatus += ". Its asexual check failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Way Better Romance's SexualityUtility.IsAsexual failed and is turned off; asexual pawns can start this mod's lovin' from now on. " + e);
                return null;
            }
            return SRL_Diagnostics.Enabled
                ? "Way Better Romance doesn't let asexual pawns start lovin', and " + SRL_Diagnostics.Name(pawn) + " is asexual"
                : "Way Better Romance rules it out";
        }

        /// <summary>Why Way Better Romance leaves <paramref name="partner"/> out of lovin' (sex-repulsed), or null.</summary>
        private static string WhyWayBetterRomanceRulesOutPartner(Pawn partner)
        {
            Func<Pawn, Pawn, bool> sexRepulsed = wayBetterRomanceSexRepulsed;
            if (sexRepulsed == null)
            {
                return null;
            }
            try
            {
                // As its own check on vanilla's lovin' partner does: without the other pawn.
                if (!sexRepulsed(partner, null))
                {
                    return null;
                }
            }
            catch (Exception e)
            {
                wayBetterRomanceSexRepulsed = null;
                wayBetterRomanceStatus += ". Its sex repulsion check failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Way Better Romance's SexualityUtility.SexRepulsed failed and is turned off; sex-repulsed partners can be chosen for this mod's lovin' from now on. " + e);
                return null;
            }
            return SRL_Diagnostics.Enabled
                ? SRL_Diagnostics.Name(partner) + " is sex-repulsed (asexual, with an asexual rating below 20%), and Way Better Romance leaves such partners out of lovin'"
                : "Way Better Romance rules it out";
        }

        /// <summary>
        /// Raises <paramref name="pawn"/>'s Romance need at the end of lovin', once per lovin' with the full outcome, as
        /// Romance On The Rim's own patch does for vanilla's. Returns what changed, for diagnostic logging, or null.
        /// </summary>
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

        /// <summary>Raises <paramref name="pawn"/>'s Intimacy need, as <see cref="GiveRomanceOnTheRimOutcome"/> does Romance's.</summary>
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
        /// Leaves the pregnancy roll for lovin' between <paramref name="pawn"/> and <paramref name="partner"/> to
        /// Intimacy. Both pawns' outcomes call this, but Intimacy rolls once per pair, as its own lovin' does: in the
        /// outcome of the pawn with the lower ID. Returns null when the roll can't be left to it, so this mod rolls
        /// itself; otherwise what came of it, for diagnostic logging, or "" while that is off.
        /// </summary>
        private static string RollIntimacyPregnancy(Pawn pawn, Pawn partner)
        {
            Action<Pawn, Pawn> roll = intimacyPregnancy;
            if (roll == null)
            {
                return null;
            }
            if (pawn.thingIDNumber > partner.thingIDNumber)
            {
                return SRL_Diagnostics.Enabled ? "pregnancy left to Intimacy, rolled once for the pair in " + SRL_Diagnostics.Name(partner) + "'s outcome" : "";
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
                return null;
            }
            if (!SRL_Diagnostics.Enabled)
            {
                return "";
            }
            Pawn father = pawn.gender == Gender.Male ? pawn : partner.gender == Gender.Male ? partner : null;
            bool pregnant = mother != null && mother.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
            return "pregnancy left to Intimacy: "
                + (mother == null || father == null ? "no roll, as it needs a male and a female partner"
                    : CarriedItems(pawn) + CarriedItems(partner) < itemsBefore ? "a contraceptive was used up, so no pregnancy"
                    : wasPregnant ? "already pregnant"
                    : pregnant ? "pregnant"
                    : "none");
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
