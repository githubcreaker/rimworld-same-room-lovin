using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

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
    /// Intimacy need, and its pregnancy roll (with its contraceptives and chance setting). This mod also adds its lovin'
    /// jobs to Intimacy's list of the jobs it counts as lovin' going on.</item>
    /// <item>Way Better Romance keeps asexual pawns from starting vanilla's lovin' and leaves sex-repulsed partners out
    /// of it, through its patches on vanilla's lovin' job giver. Lovers sharing a bed get vanilla's job (unless Intimacy
    /// is active), so it applies to them itself; this mod's own job giver follows the same rules. Its hookups and dates
    /// leave vanilla's lovin' job alone, and this mod adds its own lovin' jobs to that list.</item>
    /// <item>The Vanilla Expanded Framework's lovin' approaches (pregnancy approaches that other mods add, such as
    /// ReSplice: Charmweavers' lovin' for hemogen) change vanilla's lovin' job through the framework's patches: how long
    /// lovin' lasts, the lovin' toil, and an effect at the end. This mod's own lovin' jobs get the same. Their pregnancy
    /// chance is a patch on vanilla code that this mod's pregnancy roll calls, so that applies without a hook.</item>
    /// </list>
    /// Set up at startup, once the game's defs are loaded, each mod on its own: if one mod's setup fails, its hooks are
    /// turned off and the other mods' still work. The checks, the effects at the end of lovin' and Intimacy's
    /// pregnancy roll register with <see cref="SameRoomLovinAPI"/>, as other mods can, and this mod's lovin' calls them
    /// through it. This mod's job drivers call the lovin' approaches' duration and toil changes themselves, and its
    /// lovin' jobs are added once to Intimacy's and Way Better Romance's lists.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class SRL_ModHooks
    {
        /// <summary>
        /// Whether the mod with <paramref name="packageId"/> is active, whichever copy of it is. With the same mod both
        /// in the game's Mods folder and from the Workshop, the game adds <c>_steam</c> to the Workshop copy's package ID,
        /// which ModsConfig.IsActive would then miss.
        /// </summary>
        internal static bool IsModActive(string packageId)
        {
            return ModLister.GetActiveModWithIdentifier(packageId, ignorePostfix: true) != null;
        }

        public const string RomanceOnTheRimPackageId = "telardo.RomanceOnTheRim";

        /// <summary>What Romance On The Rim adds to its Romance need at the end of vanilla's lovin'.</summary>
        public const float RomanceOnTheRimGainFromLovin = 0.5f;

        private const string RomanceOnTheRimNeedDefName = "RomanceOnTheRim_Need_Romance";

        /// <summary>
        /// For the warnings that the Romance On The Rim hook can't be used: which lovin' then doesn't raise its Romance
        /// need. While Intimacy is active, lovers sharing a bed get this mod's lovin' job too, not vanilla's, which
        /// Romance On The Rim patches.
        /// </summary>
        private static string RomanceNeedNotRaised => IntimacyActive
            ? "no lovin' will raise its Romance need, as with Intimacy lovers sharing a bed get this mod's lovin' too."
            : "lovin' between separate beds and group lovin' won't raise its Romance need. Lovers sharing a bed still get it from Romance On The Rim itself.";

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
        private static Action<Pawn, float>? romanceOnTheRimGain;

        /// <summary>Romance On The Rim's status for the diagnostic report. Each mod's status is set in the static constructor.</summary>
        private static string romanceOnTheRimStatus;

        /// <summary>
        /// Whether Intimacy is active. It replaces vanilla's lovin' with its own, so while it is, lovers sharing a bed
        /// get this mod's own lovin' job instead of vanilla's.
        /// </summary>
        public static readonly bool IntimacyActive = IsModActive(IntimacyPackageId);

        /// <summary>Intimacy's CommonChecks.TryGainIntimacy(Pawn, float), which raises its Intimacy need.</summary>
        private static Action<Pawn, float>? intimacyGain;

        /// <summary>Intimacy's CommonChecks.intimacyFromLovin, what its own lovin' adds to the need.</summary>
        private static FieldInfo? intimacyGainField;

        /// <summary>
        /// Intimacy's SexUtilities.CanEverDoLovin(Pawn): false for pawns it never lets have lovin' (asexual, an
        /// ideoligion against lovin', hediffs such as Anomaly's inhumanized, or too young).
        /// </summary>
        private static Func<Pawn, bool>? intimacyCanEverDoLovin;

        /// <summary>
        /// Intimacy's SexUtilities.DoPregnancy(Pawn, Pawn), the pregnancy roll at the end of its own lovin': a
        /// contraceptive carried by either pawn is used up instead, and its chance setting applies.
        /// </summary>
        private static Action<Pawn, Pawn>? intimacyPregnancy;

        /// <summary>Whether this mod's lovin' jobs are on Intimacy's list of jobs it counts as lovin' going on.</summary>
        private static bool intimacyKnowsLovinJobs;

        private static string intimacyStatus;

        public const string WayBetterRomancePackageId = "divineDerivative.Romance";

        /// <summary>Whether Way Better Romance is active.</summary>
        public static readonly bool WayBetterRomanceActive = IsModActive(WayBetterRomancePackageId);

        /// <summary>
        /// For the warnings and the report, what follows when Way Better Romance's asexual check can't be used. Lovers
        /// sharing a bed get vanilla's job, which it patches itself. While Intimacy is active they get this mod's too, but
        /// Intimacy's own rules leave out every pawn with one of Way Better Romance's asexual traits.
        /// </summary>
        private static string AsexualPawnsCanStart => IntimacyActive
            ? "only Intimacy's own rules keep asexual pawns from starting lovin'"
            : "asexual pawns can start lovin' in separate beds and groups";

        /// <summary>The same for its sex repulsion check, on partners: sex-repulsed pawns are asexual ones.</summary>
        private static string SexRepulsedCanBeChosen => IntimacyActive
            ? "only Intimacy's own rules leave sex-repulsed partners out"
            : "sex-repulsed partners can be chosen in separate beds and groups";

        /// <summary>
        /// Way Better Romance's SexualityUtility.IsAsexual(Pawn). Its prefix on vanilla's JobGiver_DoLovin.TryGiveJob
        /// keeps asexual pawns from starting lovin'.
        /// </summary>
        private static Func<Pawn, bool>? wayBetterRomanceIsAsexual;

        /// <summary>
        /// Way Better Romance's SexualityUtility.SexRepulsed(Pawn, Pawn): asexual, with an asexual rating below 20%. Its
        /// patches on vanilla's lovin' leave such partners out (RomanceUtilities.GetPartnerInMyBedForLovin).
        /// </summary>
        private static Func<Pawn, Pawn?, bool>? wayBetterRomanceSexRepulsed;

        /// <summary>Whether this mod's lovin' jobs are on Way Better Romance's list of jobs its hookups and dates never interrupt.</summary>
        private static bool wayBetterRomanceLeavesLovinAlone;

        private static string wayBetterRomanceStatus;

        public const string VanillaExpandedFrameworkPackageId = "OskarPotocki.VanillaFactionsExpanded.Core";

        /// <summary>Whether the Vanilla Expanded Framework is active.</summary>
        public static readonly bool VanillaExpandedFrameworkActive = IsModActive(VanillaExpandedFrameworkPackageId);

        /// <summary>
        /// The framework's VanillaExpandedFramework_Pawn_RelationsTracker_ExposeData_Patch.GetAdditionalPregnancyApproachData
        /// (Pawn_RelationsTracker): a pawn's lovin' approaches, whose <see cref="approachPartners"/> field maps each
        /// partner to a PregnancyApproachDef. Null while the framework isn't active or the approaches can't be read.
        /// </summary>
        private static Func<Pawn_RelationsTracker, object?>? approachData;

        /// <summary>PregnancyApproachData.partners, set along with <see cref="approachData"/>.</summary>
        private static FieldInfo? approachPartners;

        /// <summary>PregnancyApproachDef.lovinDurationMultiplier: how much longer lovin' lasts with the approach.</summary>
        private static FieldInfo? approachDuration;

        /// <summary>PregnancyApproachDef.Worker, the approach's PregnancyApproachWorker.</summary>
        private static PropertyInfo? approachWorker;

        /// <summary>PregnancyApproachWorker.PostLovinEffect(Pawn, Pawn), the approach's effect at the end of lovin'.</summary>
        private static MethodInfo? approachPostLovinEffect;

        /// <summary>PregnancyApproachWorker.ModifyLovinToil(Toil, Pawn, Pawn), the approach's change to the lovin' toil.</summary>
        private static MethodInfo? approachModifyLovinToil;

        /// <summary>
        /// Lovin' approaches (PregnancyApproachDefs) whose effect at the end of lovin' failed. Each is turned off on its
        /// own, as its worker belongs to whichever mod added it; the other approaches still apply.
        /// </summary>
        private static readonly HashSet<Def> failedApproachEffects = new HashSet<Def>();

        /// <summary>Lovin' approaches whose change to the lovin' toil failed, each turned off on its own in the same way.</summary>
        private static readonly HashSet<Def> failedApproachToils = new HashSet<Def>();

        /// <summary>Lovin' approaches that gave an invalid tick count, warned about once each.</summary>
        private static readonly HashSet<Def> brokenApproachDurations = new HashSet<Def>();

        private static string approachStatus;

        /// <summary>
        /// Sets up each active mod's hooks, then registers them. The fields' initializers above have run by then, so
        /// which mods are active is known.
        /// </summary>
        static SRL_ModHooks()
        {
            romanceOnTheRimStatus = SetUp("Romance On The Rim", FindRomanceOnTheRimHooks, () => romanceOnTheRimGain = null);
            intimacyStatus = SetUp("Intimacy", FindIntimacyHooks, () =>
            {
                intimacyGain = null;
                intimacyGainField = null;
                intimacyCanEverDoLovin = null;
                intimacyPregnancy = null;
            });
            wayBetterRomanceStatus = SetUp("Way Better Romance", FindWayBetterRomanceHooks, () =>
            {
                wayBetterRomanceIsAsexual = null;
                wayBetterRomanceSexRepulsed = null;
            });
            approachStatus = SetUp("the Vanilla Expanded Framework", FindApproachHooks, () =>
            {
                approachData = null;
                approachPartners = null;
                approachDuration = null;
                approachWorker = null;
                approachPostLovinEffect = null;
                approachModifyLovinToil = null;
            });
            RegisterHooks();
        }

        /// <summary>
        /// Runs one mod's <paramref name="setUp"/> and returns its status. A setup that throws, which none is meant to,
        /// has that mod's hooks turned off by <paramref name="turnOff"/>, with a warning. Uncaught, it would keep this
        /// class from loading, and with it every hook and this mod's own lovin' jobs, which use this class.
        /// </summary>
        private static string SetUp(string mod, Func<string> setUp, Action turnOff)
        {
            try
            {
                return setUp();
            }
            catch (Exception e)
            {
                turnOff();
                Log.Warning("[Same Room Lovin'] Setting up this mod's hooks into " + mod + " failed, so none of them are in use; the other mods' hooks still are. " + e);
                return "active, but setting up its hooks failed, so none of them are in use (see the warning earlier in the log)";
            }
        }

        /// <summary>
        /// Sets up the Romance On The Rim hook if it can be used, and returns its status for the diagnostic report.
        /// </summary>
        private static string FindRomanceOnTheRimHooks()
        {
            if (!IsModActive(RomanceOnTheRimPackageId))
            {
                return "not active";
            }
            Type? type = GenTypes.GetTypeInAnyAssembly("RomanceOnTheRim.RomanceUtility");
            Type[] parameters = { typeof(Pawn), typeof(float) };
            // The ...ForPawn method is the one it keeps for other mods; the other is what its own patch calls.
            MethodInfo? method = type?.GetMethod("TryAffectRomanceNeedLevelForPawn", BindingFlags.Public | BindingFlags.Static, null, parameters, null)
                ?? type?.GetMethod("TryAffectRomanceNeedLevel", BindingFlags.Public | BindingFlags.Static, null, parameters, null);
            // While Intimacy is active, lovers sharing a bed get this mod's lovin' job too, not vanilla's, which Romance On
            // The Rim patches, so this mod gives them the need as well.
            string whose = IntimacyActive ? "all lovers (with Intimacy, lovers sharing a bed get this mod's lovin' too)" : "lovers in separate beds and groups";
            if (type == null || method == null)
            {
                Log.Warning("[Same Room Lovin'] Romance On The Rim is active, but its RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float) wasn't found, so " + RomanceNeedNotRaised);
                return "active, but its RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float) wasn't found, so " + whose + " don't get its Romance need from lovin'";
            }
            try
            {
                romanceOnTheRimGain = (Action<Pawn, float>)Delegate.CreateDelegate(typeof(Action<Pawn, float>), method);
                return "active: " + whose + " get its Romance need from lovin' (+" + RomanceOnTheRimGainFromLovin + ", once per lovin'), through " + type.Name + "." + method.Name;
            }
            catch (Exception e)
            {
                Log.Warning("[Same Room Lovin'] Couldn't use Romance On The Rim's " + type.Name + "." + method.Name + ", so " + RomanceNeedNotRaised + " " + e);
                return "active, but its " + type.Name + "." + method.Name + " couldn't be used (see the warning earlier in the log)";
            }
        }

        /// <summary>Sets up the Intimacy hooks that can be used, and returns their status for the diagnostic report.</summary>
        private static string FindIntimacyHooks()
        {
            if (!IntimacyActive)
            {
                return "not active";
            }
            Type? checks = GenTypes.GetTypeInAnyAssembly("LoveyDoveySexWithEuterpe.CommonChecks");
            Type? sex = GenTypes.GetTypeInAnyAssembly("LoveyDoveySexWithEuterpe.SexUtilities");
            List<string> missing = new List<string>();
            intimacyGain = Bind<Action<Pawn, float>>(checks, "CommonChecks", "TryGainIntimacy", missing, "its Intimacy need won't be raised", typeof(Pawn), typeof(float));
            intimacyCanEverDoLovin = Bind<Func<Pawn, bool>>(sex, "SexUtilities", "CanEverDoLovin", missing, "pawns it never lets have lovin', such as asexual ones, can still have it", typeof(Pawn));
            intimacyPregnancy = Bind<Action<Pawn, Pawn>>(sex, "SexUtilities", "DoPregnancy", missing, "pregnancy uses this mod's own roll, without its contraceptives or chance setting", typeof(Pawn), typeof(Pawn));
            intimacyGainField = checks?.GetField("intimacyFromLovin", BindingFlags.Public | BindingFlags.Static);
            if (intimacyGainField != null && intimacyGainField.FieldType != typeof(float))
            {
                intimacyGainField = null;
            }
            if (intimacyGain != null && intimacyGainField == null)
            {
                missing.Add("CommonChecks.intimacyFromLovin (its need is raised by " + IntimacyDefaultGainFromLovin.ToStringPercent()
                    + ", what its own lovin' added when this mod was last updated)");
            }
            intimacyKnowsLovinJobs = AddToIntimacyLovinJobs(sex);
            if (!intimacyKnowsLovinJobs)
            {
                missing.Add("SexUtilities.lovinJobs (a seduction the player orders can interrupt this mod's lovin')");
            }
            string status = "active: it replaces vanilla's lovin', so lovers sharing a bed get this mod's lovin' job too. Every lovin' here "
                + (intimacyCanEverDoLovin != null ? "follows its rules for who can never have lovin', " : "")
                + (intimacyGain != null ? "raises its Intimacy need (+" + IntimacyGainFromLovin().ToStringPercent()
                    + (intimacyGainField != null ? ", as its own lovin' does), " : ", what its own lovin' added when this mod was last updated), ") : "")
                + (intimacyPregnancy != null ? "leaves pregnancy to its own roll (contraceptives, its chance setting), " : "")
                + (intimacyKnowsLovinJobs ? "counts as lovin' going on for its seduction and social activities, " : "")
                + "and uses vanilla's lovin' cooldown, which Intimacy shares";
            if (missing.Count > 0)
            {
                status += ". Not found, so not in use: " + string.Join("; ", missing);
                Log.Warning("[Same Room Lovin'] Intimacy is active, but some of its code this mod uses wasn't found: " + string.Join("; ", missing) + ".");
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
            Type? sexuality = GenTypes.GetTypeInAnyAssembly("BetterRomance.SexualityUtility");
            List<string> missing = new List<string>();
            wayBetterRomanceIsAsexual = Bind<Func<Pawn, bool>>(sexuality, "SexualityUtility", "IsAsexual", missing, AsexualPawnsCanStart, typeof(Pawn));
            wayBetterRomanceSexRepulsed = Bind<Func<Pawn, Pawn?, bool>>(sexuality, "SexualityUtility", "SexRepulsed", missing, SexRepulsedCanBeChosen, typeof(Pawn), typeof(Pawn));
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
        /// Sets up the Vanilla Expanded Framework's lovin' approach hooks that can be used, and returns their status for
        /// the diagnostic report.
        /// </summary>
        private static string FindApproachHooks()
        {
            if (!VanillaExpandedFrameworkActive)
            {
                return "not active";
            }
            const string Patch = "VanillaExpandedFramework_Pawn_RelationsTracker_ExposeData_Patch";
            Type? patch = GenTypes.GetTypeInAnyAssembly("VEF.Pawns." + Patch);
            Type? data = GenTypes.GetTypeInAnyAssembly("VEF.Pawns.PregnancyApproachData");
            Type? def = GenTypes.GetTypeInAnyAssembly("VEF.Pawns.PregnancyApproachDef");
            Type? worker = GenTypes.GetTypeInAnyAssembly("VEF.Pawns.PregnancyApproachWorker");
            List<string> missing = new List<string>();
            approachData = Bind<Func<Pawn_RelationsTracker, object?>>(patch, Patch, "GetAdditionalPregnancyApproachData", missing, "lovin' approaches can't be read, so none apply", typeof(Pawn_RelationsTracker));
            approachPartners = data?.GetField("partners", BindingFlags.Public | BindingFlags.Instance);
            if (approachPartners == null || !typeof(IDictionary).IsAssignableFrom(approachPartners.FieldType))
            {
                missing.Add("PregnancyApproachData.partners (lovin' approaches can't be read, so none apply)");
                approachPartners = null;
                approachData = null;
            }
            approachDuration = def?.GetField("lovinDurationMultiplier", BindingFlags.Public | BindingFlags.Instance);
            if (approachDuration == null || approachDuration.FieldType != typeof(float))
            {
                missing.Add("PregnancyApproachDef.lovinDurationMultiplier (lovin' lasts as long as without the approach)");
                approachDuration = null;
            }
            approachWorker = def?.GetProperty("Worker", BindingFlags.Public | BindingFlags.Instance);
            if (approachWorker == null || worker == null || !worker.IsAssignableFrom(approachWorker.PropertyType))
            {
                missing.Add("PregnancyApproachDef.Worker (no effects at the end of lovin' or changes to the lovin' toil)");
                approachWorker = null;
            }
            approachPostLovinEffect = worker?.GetMethod("PostLovinEffect", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Pawn), typeof(Pawn) }, null);
            if (approachPostLovinEffect == null)
            {
                missing.Add("PregnancyApproachWorker.PostLovinEffect (no effects at the end of lovin', such as lovin' for hemogen's feeding)");
            }
            approachModifyLovinToil = worker?.GetMethod("ModifyLovinToil", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Toil), typeof(Pawn), typeof(Pawn) }, null);
            if (approachModifyLovinToil == null)
            {
                missing.Add("PregnancyApproachWorker.ModifyLovinToil (no changes to the lovin' toil, such as lovin' for hemogen's feeding effect)");
            }
            List<string> parts = new List<string>();
            if (approachData != null)
            {
                if (approachDuration != null)
                {
                    parts.Add("how long lovin' lasts");
                }
                if (approachWorker != null && approachPostLovinEffect != null)
                {
                    parts.Add("their effect at the end of lovin'");
                }
                if (approachWorker != null && approachModifyLovinToil != null)
                {
                    parts.Add("their change to the lovin' toil (not for a group's starter, whose job's first target is its bed, nor between two partners who join a group, where it is the starter)");
                }
            }
            string loaded;
            try
            {
                // Only for the status, so it's caught here rather than turning off every lovin' approach hook.
                loaded = def == null || !typeof(Def).IsAssignableFrom(def) ? "" : string.Join(", ", GenDefDatabase.GetAllDefsInDatabaseForDef(def).Select(d => d.defName));
            }
            catch (Exception)
            {
                loaded = "unknown";
            }
            string status = "active: " + (IntimacyActive ? "" : "lovers sharing a bed get vanilla's lovin' job, which it patches itself. ")
                + "Its lovin' approaches (pregnancy approaches that other mods add; loaded: " + (loaded.Length > 0 ? loaded : "none") + ") "
                + (parts.Count > 0 ? "apply in this mod's lovin' jobs too: " + string.Join(", ", parts) : "don't apply in this mod's lovin' jobs")
                + ". Their pregnancy chance reaches this mod's pregnancy roll through the vanilla code the framework patches";
            if (missing.Count > 0)
            {
                status += ". Not found, so not in use: " + string.Join("; ", missing);
                Log.Warning("[Same Room Lovin'] The Vanilla Expanded Framework is active, but some of its code this mod uses for lovin' approaches wasn't found: " + string.Join("; ", missing) + ".");
            }
            return status;
        }

        /// <summary>
        /// Registers the active mods' hooks with <see cref="SameRoomLovinAPI"/>, in the order they are asked: Intimacy's
        /// rules before Way Better Romance's, and Romance On The Rim's need before Intimacy's.
        /// </summary>
        private static void RegisterHooks()
        {
            if (IsModActive(RomanceOnTheRimPackageId))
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
            if (VanillaExpandedFrameworkActive)
            {
                SameRoomLovinAPI.AddOwnLovinFinished(VanillaExpandedFrameworkPackageId, GiveApproachOutcomes);
            }
        }

        /// <summary>
        /// Adds this mod's lovin' jobs to Intimacy's SexUtilities.lovinJobs, the jobs it counts as lovin' going on. Its own
        /// AI already leaves this mod's lovin' alone (the jobs can't be casually interrupted), but a seduction the player
        /// orders and its social activities check only this list. Returns whether they are on it.
        /// </summary>
        private static bool AddToIntimacyLovinJobs(Type? sexUtilities)
        {
            FieldInfo? field = sexUtilities?.GetField("lovinJobs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                if (!(field?.GetValue(null) is HashSet<string> jobs))
                {
                    return false;
                }
                foreach (JobDef? def in new[] { SRL_JobDefOf.SRL_Lovin_Standard, SRL_JobDefOf.SRL_Lovin_Group_Primary, SRL_JobDefOf.SRL_Lovin_Group_Secondary })
                {
                    if (def != null)
                    {
                        jobs.Add(def.defName);
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("[Same Room Lovin'] Couldn't add this mod's lovin' jobs to Intimacy's lovin' jobs. " + e);
                return false;
            }
        }

        /// <summary>
        /// Adds this mod's lovin' jobs to Way Better Romance's PawnAvailabilityExtensions.CantInterruptJobs, the jobs its
        /// hookups and dates never interrupt, where vanilla's lovin' job already is. Returns whether they are on it.
        /// </summary>
        private static bool AddToWayBetterRomanceCantInterruptJobs()
        {
            Type? availability = GenTypes.GetTypeInAnyAssembly("BetterRomance.PawnAvailabilityExtensions");
            FieldInfo? field = availability?.GetField("CantInterruptJobs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                if (!(field?.GetValue(null) is List<JobDef> jobs))
                {
                    return false;
                }
                foreach (JobDef? def in new[] { SRL_JobDefOf.SRL_Lovin_Standard, SRL_JobDefOf.SRL_Lovin_Group_Primary, SRL_JobDefOf.SRL_Lovin_Group_Secondary })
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
        private static T? Bind<T>(Type? type, string typeName, string name, List<string> missing, string effect, params Type[] parameters) where T : Delegate
        {
            MethodInfo? method = type?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, parameters, null);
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

        /// <summary>
        /// What Intimacy's own lovin' adds to its Intimacy need. The first read runs Intimacy's CommonChecks static
        /// constructor, at startup while this mod sets up its Intimacy hooks, so a read that fails is turned off and
        /// the usual amount used instead, rather than failing that setup. With the field's type checked, only that
        /// constructor failing makes it fail, and then TryGainIntimacy, on the same class, fails too: the need hook is
        /// turned off at the first lovin' outcome, and this mod's lovin' and its other hooks go on.
        /// </summary>
        private static float IntimacyGainFromLovin()
        {
            FieldInfo? field = intimacyGainField;
            if (field == null)
            {
                return IntimacyDefaultGainFromLovin;
            }
            try
            {
                return ReadFloat(field, null);
            }
            catch (Exception e)
            {
                intimacyGainField = null;
                Log.Warning("[Same Room Lovin'] Couldn't read Intimacy's CommonChecks.intimacyFromLovin, so this mod's lovin' will try to raise the Intimacy need by "
                    + IntimacyDefaultGainFromLovin.ToStringPercent() + " instead, what Intimacy's own lovin' added when this mod was last updated. " + Unwrap(e));
                return IntimacyDefaultGainFromLovin;
            }
        }

        /// <summary>For the diagnostic report: each hooked mod, and which of its hooks are in use.</summary>
        public static IEnumerable<string> Status
        {
            get
            {
                yield return "Romance On The Rim [" + RomanceOnTheRimPackageId + "]: " + romanceOnTheRimStatus;
                yield return "Intimacy [" + IntimacyPackageId + "]: " + intimacyStatus;
                yield return "Way Better Romance [" + WayBetterRomancePackageId + "]: " + wayBetterRomanceStatus;
                yield return "Vanilla Expanded Framework [" + VanillaExpandedFrameworkPackageId + "]: " + approachStatus;
                yield return "Harmony [" + SRL_JobSaving.HarmonyPackageId + "]: " + SRL_JobSaving.Status;
                yield return "Beds for three or more: " + SRL_BedOrder.Status;
                yield return "Partner names: " + (SRL_PartnerReport.Active ? "all lovin' jobs, with a tooltip for long lists"
                    : "this mod's jobs only, without a tooltip (" + (SRL_PartnerReport.Failed ? "patch failed" : "Harmony not loaded") + ")");
            }
        }

        /// <summary>
        /// For the diagnostic report, which is logged as a warning while this is true: whether a hooked mod is active
        /// but one of its hooks couldn't be set up or was turned off, or a lovin' approach's duration factor is
        /// ignored.
        /// </summary>
        public static bool HasProblem => (romanceOnTheRimGain == null && IsModActive(RomanceOnTheRimPackageId))
            || (IntimacyActive && (intimacyGain == null || intimacyGainField == null || intimacyCanEverDoLovin == null || intimacyPregnancy == null || !intimacyKnowsLovinJobs))
            || (WayBetterRomanceActive && (wayBetterRomanceIsAsexual == null || wayBetterRomanceSexRepulsed == null || !wayBetterRomanceLeavesLovinAlone))
            || (VanillaExpandedFrameworkActive && (approachData == null || approachDuration == null || approachWorker == null || approachPostLovinEffect == null || approachModifyLovinToil == null
                || failedApproachEffects.Count > 0 || failedApproachToils.Count > 0 || brokenApproachDurations.Count > 0))
            || SRL_JobSaving.Failed || SRL_BedOrder.Failed || SRL_PartnerReport.Failed;

        /// <summary>
        /// Why Intimacy never lets <paramref name="pawn"/> have lovin', or null if it does. The pawn is named only while
        /// diagnostic logging is on, as in the other checks.
        /// </summary>
        private static string? WhyIntimacyRulesOut(Pawn pawn)
        {
            Func<Pawn, bool>? canEver = intimacyCanEverDoLovin;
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
        private static string? WhyWayBetterRomanceRulesOutStarting(Pawn pawn)
        {
            Func<Pawn, bool>? isAsexual = wayBetterRomanceIsAsexual;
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
                Log.Warning("[Same Room Lovin'] Way Better Romance's SexualityUtility.IsAsexual failed and is turned off, so from now on " + AsexualPawnsCanStart + ". " + e);
                return null;
            }
            return SRL_Diagnostics.Enabled
                ? "Way Better Romance doesn't let asexual pawns start lovin', and " + SRL_Diagnostics.Name(pawn) + " is asexual"
                : "Way Better Romance rules it out";
        }

        /// <summary>Why Way Better Romance leaves <paramref name="partner"/> out of lovin' (sex-repulsed), or null.</summary>
        private static string? WhyWayBetterRomanceRulesOutPartner(Pawn partner)
        {
            Func<Pawn, Pawn?, bool>? sexRepulsed = wayBetterRomanceSexRepulsed;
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
                Log.Warning("[Same Room Lovin'] Way Better Romance's SexualityUtility.SexRepulsed failed and is turned off, so from now on " + SexRepulsedCanBeChosen + ". " + e);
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
        private static string? GiveRomanceOnTheRimOutcome(Pawn pawn)
        {
            Action<Pawn, float>? gain = romanceOnTheRimGain;
            if (gain == null)
            {
                return null;
            }
            Need? need = SRL_Diagnostics.Enabled ? FindNeed(pawn, RomanceOnTheRimNeedDefName) : null;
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
                Log.Warning("[Same Room Lovin'] Romance On The Rim's Romance need hook failed and is turned off, so from now on " + RomanceNeedNotRaised + " " + e);
                return SRL_Diagnostics.Enabled ? "Romance On The Rim's Romance need: the hook failed" : null;
            }
            return SRL_Diagnostics.Enabled ? DescribeNeedChange("Romance On The Rim's Romance need", need, before) : null;
        }

        /// <summary>Raises <paramref name="pawn"/>'s Intimacy need, as <see cref="GiveRomanceOnTheRimOutcome"/> does Romance's.</summary>
        private static string? GiveIntimacyOutcome(Pawn pawn)
        {
            Action<Pawn, float>? gain = intimacyGain;
            if (gain == null)
            {
                return null;
            }
            Need? need = SRL_Diagnostics.Enabled ? FindNeed(pawn, IntimacyNeedDefName) : null;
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

        private static Need? FindNeed(Pawn pawn, string defName)
        {
            List<Need>? needs = pawn.needs?.AllNeeds;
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

        private static string DescribeNeedChange(string label, Need? need, float before)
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
        private static string? RollIntimacyPregnancy(Pawn pawn, Pawn partner)
        {
            Action<Pawn, Pawn>? roll = intimacyPregnancy;
            if (roll == null)
            {
                return null;
            }
            if (pawn.thingIDNumber > partner.thingIDNumber)
            {
                return SRL_Diagnostics.Enabled ? "pregnancy left to Intimacy, rolled once for the pair in " + SRL_Diagnostics.Name(partner) + "'s outcome" : "";
            }
            Pawn? mother = pawn.gender == Gender.Female ? pawn : partner.gender == Gender.Female ? partner : null;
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
            Pawn? father = pawn.gender == Gender.Male ? pawn : partner.gender == Gender.Male ? partner : null;
            bool pregnant = mother != null && mother.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
            return "pregnancy left to Intimacy: "
                + (mother == null || father == null ? "no roll, as it needs a male and a female partner"
                    : CarriedItems(pawn) + CarriedItems(partner) < itemsBefore ? "a contraceptive was used up, so no pregnancy"
                    : wasPregnant ? "already pregnant"
                    : pregnant ? "pregnant"
                    : "none");
        }

        /// <summary>
        /// The framework's lovin' approach for <paramref name="pawn"/>'s lovin' with <paramref name="partner"/> (a
        /// PregnancyApproachDef), or null.
        /// </summary>
        private static Def? ApproachFor(Pawn pawn, Pawn partner)
        {
            Func<Pawn_RelationsTracker, object?>? data = approachData;
            FieldInfo? partners = approachPartners;
            if (data == null || partners == null || pawn?.relations == null || partner == null)
            {
                return null;
            }
            try
            {
                object? approaches = data(pawn.relations);
                return approaches == null ? null : (partners.GetValue(approaches) as IDictionary)?[partner] as Def;
            }
            catch (Exception e)
            {
                approachData = null;
                approachStatus += ". Reading lovin' approaches failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] Reading the Vanilla Expanded Framework's lovin' approaches failed and is turned off; they won't apply in this mod's lovin' jobs from now on. " + e);
                return null;
            }
        }

        /// <summary>
        /// Roll once for the pair or group. Pick the largest factor that gives a usable duration
        /// on this roll, even if it shortens the job. With none, keep the original duration.
        /// </summary>
        internal static (int ticks, float factor) LovinDuration(Pawn pawn, IEnumerable<Pawn> partners)
        {
            int baseTicks = SRL_LovinUtility.RandomLovinDurationTicks();
            FieldInfo? duration = approachDuration;
            if (approachData == null || duration == null)
            {
                return (baseTicks, 1f);
            }
            int ticks = baseTicks;
            float factor = 0f;
            foreach (Pawn partner in partners)
            {
                Def? approach = ApproachFor(pawn, partner);
                if (approach == null)
                {
                    continue;
                }
                float own = ReadFloat(duration, approach);
                int scaled = SRL_LovinUtility.ScaledDurationTicks(baseTicks, own);
                if (scaled == 0)
                {
                    if (brokenApproachDurations.Add(approach))
                    {
                        string problem = approach.defName + "'s lovin' duration factor, " + own + ", can't scale " + baseTicks
                            + " ticks to a duration between 1 and " + int.MaxValue + " ticks";
                        approachStatus += ". " + problem + ", so it's ignored for this roll (see the warning earlier in the log)";
                        Log.Warning("[Same Room Lovin'] " + problem + ". Ignoring this Vanilla Expanded Framework factor for this roll.");
                    }
                    continue;
                }
                if (own > factor)
                {
                    ticks = scaled;
                    factor = own;
                }
            }
            return (ticks, factor == 0f ? 1f : factor);
        }

        /// <summary>For diagnostic logging: what <see cref="LovinDuration"/> changed, or "".</summary>
        internal static string DescribeDurationFactor(float factor)
        {
            return factor == 1f ? "" : " (" + factor.ToStringPercent() + " as long, for their lovin' approach)";
        }

        /// <summary>
        /// Lets the framework's lovin' approach between <paramref name="pawn"/> and <paramref name="partner"/> change
        /// <paramref name="pawn"/>'s lovin' toil, as its patch on vanilla's lovin' job does. Approaches aim their change
        /// at the job's target A, which is the partner in vanilla's job, so only call this with the partner that is
        /// target A.
        /// </summary>
        internal static void ModifyLovinToil(Toil toil, Pawn pawn, Pawn? partner)
        {
            MethodInfo? modify = approachModifyLovinToil;
            PropertyInfo? worker = approachWorker;
            if (modify == null || worker == null || partner == null)
            {
                return;
            }
            Def? approach = ApproachFor(pawn, partner);
            if (approach == null || failedApproachToils.Contains(approach))
            {
                return;
            }
            try
            {
                modify.Invoke(worker.GetValue(approach), new object[] { toil, pawn, partner });
            }
            catch (Exception e)
            {
                failedApproachToils.Add(approach);
                approachStatus += ". " + approach.defName + "'s change to the lovin' toil failed and was turned off (see the warning earlier in the log)";
                Log.Warning("[Same Room Lovin'] The Vanilla Expanded Framework's lovin' approach " + approach.defName + " failed to change this mod's lovin' toil, so it won't change it from now on; other approaches still do. " + Unwrap(e));
            }
        }

        /// <summary>
        /// Gives <paramref name="pawn"/> the framework's lovin' approach effect at the end of its lovin' with each of
        /// <paramref name="partners"/> (such as lovin' for hemogen's feeding), as its patch on vanilla's lovin' job does.
        /// Returns which approaches applied, for diagnostic logging, or null.
        /// </summary>
        private static string? GiveApproachOutcomes(Pawn pawn, IReadOnlyList<Pawn> partners)
        {
            MethodInfo? effect = approachPostLovinEffect;
            PropertyInfo? worker = approachWorker;
            if (effect == null || worker == null)
            {
                return null;
            }
            List<string>? given = null;
            foreach (Pawn partner in partners)
            {
                Def? approach = ApproachFor(pawn, partner);
                if (approach == null)
                {
                    continue;
                }
                string result = "";
                if (failedApproachEffects.Contains(approach))
                {
                    result = " (turned off after it failed)";
                }
                else
                {
                    try
                    {
                        effect.Invoke(worker.GetValue(approach), new object[] { pawn, partner });
                    }
                    catch (Exception e)
                    {
                        // Only this approach is turned off: the other partners' approaches still apply, now and later.
                        failedApproachEffects.Add(approach);
                        approachStatus += ". " + approach.defName + "'s effect at the end of lovin' failed and was turned off (see the warning earlier in the log)";
                        Log.Warning("[Same Room Lovin'] The Vanilla Expanded Framework's lovin' approach " + approach.defName + " failed at the end of this mod's lovin', so its effect there is turned off from now on; other approaches still apply. " + Unwrap(e));
                        result = " failed, so it's turned off";
                    }
                }
                if (SRL_Diagnostics.Enabled)
                {
                    (given ??= new List<string>()).Add(approach.label + " with " + SRL_Diagnostics.Name(partner) + result);
                }
            }
            return given == null ? null : "Vanilla Expanded Framework's lovin' approach effect: " + string.Join(", ", given);
        }

        // Both fields are checked for type float when the hooks are bound.
        private static float ReadFloat(FieldInfo field, object? instance) =>
            field.GetValue(instance) is float value ? value : throw new InvalidCastException(field.Name + " did not return a float.");

        /// <summary>The exception a method called through reflection threw, rather than its wrapper.</summary>
        private static Exception Unwrap(Exception e)
        {
            return e is TargetInvocationException wrapped && wrapped.InnerException != null ? wrapped.InnerException : e;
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
