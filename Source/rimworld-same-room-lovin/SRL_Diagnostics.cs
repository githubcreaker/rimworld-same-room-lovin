using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>
    /// Diagnostic logging, for troubleshooting players' reports. While the setting is on, this mod writes what it
    /// decides to the game's log, each line starting with <see cref="Prefix"/>. Call sites check <see cref="Enabled"/>
    /// before building any text, so the setting costs nothing while it is off. RimWorld stops logging altogether after
    /// 10,000 messages, so nothing here logs every tick, the hourly room check logs only when its result changes, and a
    /// group's outcomes come as one message per member rather than one per pair.
    /// </summary>
    public static class SRL_Diagnostics
    {
        public const string Prefix = "[Same Room Lovin'] ";

        public static bool Enabled => SRL_Settings.diagnosticLogging;

        /// <summary>
        /// The last room check logged for each pawn, by <c>thingIDNumber</c>: its text without the chance, and the
        /// lovin' interval it showed. An unchanged result isn't logged again.
        /// </summary>
        private static readonly Dictionary<int, (string text, float mtbHours)> lastRoomCheck = new Dictionary<int, (string text, float mtbHours)>();

        /// <summary>
        /// Forgets the room checks logged so far, so that each is logged again: for the report, and for each save loaded
        /// or new colony, whose pawns can have the same IDs as before.
        /// </summary>
        internal static void ForgetRoomChecks()
        {
            lastRoomCheck.Clear();
        }

        public static void Write(string text)
        {
            Log.Message(Prefix + text);
        }

        public static string Name(Pawn? pawn)
        {
            return pawn == null ? "nobody" : pawn.LabelShort;
        }

        public static string Names(IEnumerable<Pawn> pawns)
        {
            string names = string.Join(", ", pawns.Select(Name));
            return names.Length == 0 ? "nobody" : names;
        }

        public static string Hours(int ticks)
        {
            return (ticks / (float)GenDate.TicksPerHour).ToString("0.0", CultureInfo.InvariantCulture) + " h";
        }

        /// <summary>How long <paramref name="pawn"/>'s lovin' cooldown has left to run.</summary>
        public static string CooldownLeft(Pawn pawn)
        {
            return Hours(pawn.mindState.canLovinTick - Find.TickManager.TicksGame);
        }

        /// <summary>
        /// What <paramref name="pawn"/> is doing, as its job's <c>defName</c> and the mod that job comes from.
        /// </summary>
        public static string Doing(Pawn? pawn)
        {
            Job? job = pawn?.CurJob;
            return job == null ? "doing nothing" : "doing " + DefName(job.def);
        }

        /// <summary>
        /// A job's def name, and the mod it comes from unless that is the base game. A saved job whose def didn't load
        /// (removed with its mod) has none until the game ends it.
        /// </summary>
        public static string DefName(Def? def)
        {
            if (def == null)
            {
                return "an unknown job";
            }
            ModContentPack mod = def.modContentPack;
            return mod == null || mod.IsCoreMod ? def.defName : def.defName + " (from " + mod.Name + ")";
        }

        /// <summary>Who holds the reservation that stops <paramref name="claimant"/> reserving <paramref name="target"/>.</summary>
        public static string ReservedBy(Pawn claimant, Thing target)
        {
            Pawn? reserver = claimant.Map?.reservationManager.FirstRespectedReserver(target, claimant);
            return reserver == null ? "something" : Name(reserver) + ", " + Doing(reserver);
        }

        /// <summary>
        /// Why vanilla gives the pair no lovin' chance (LovePartnerRelationUtility.GetLovinMtbHours isn't positive).
        /// Vanilla's reasons are checked here; any other comes from a mod that changes the lovin' chance.
        /// </summary>
        public static string WhyNoLovinChance(Pawn pawn, Pawn partner)
        {
            List<string> reasons = new List<string>();
            foreach (Pawn p in new[] { pawn, partner })
            {
                if (p.Dead)
                {
                    reasons.Add(Name(p) + " is dead");
                    continue;
                }
                if (p.needs?.food?.Starving == true)
                {
                    reasons.Add(Name(p) + " is starving");
                }
                if (p.health.hediffSet.BleedRateTotal > 0f)
                {
                    reasons.Add(Name(p) + " is bleeding");
                }
                if (p.health.hediffSet.InLabor())
                {
                    reasons.Add(Name(p) + " is in labor");
                }
            }
            return "no lovin' chance: " + (reasons.Count > 0 ? string.Join(", ", reasons) : "not for any of vanilla's reasons, so likely another mod");
        }

        /// <summary>
        /// Why the lovin' interval vanilla gives <paramref name="pawn"/> and <paramref name="partner"/> is infinite, a chance of
        /// zero: vanilla's age factor is zero at 14 and younger, and extreme pain or no consciousness also make it infinite.
        /// </summary>
        public static string WhyZeroLovinChance(Pawn pawn, Pawn partner)
        {
            List<string> reasons = new List<string>();
            foreach (Pawn p in new[] { pawn, partner })
            {
                if (p.ageTracker.AgeBiologicalYearsFloat <= 14f)
                {
                    reasons.Add(Name(p) + " is 14 or younger");
                }
                if (p.health.hediffSet.PainTotal >= 1f)
                {
                    reasons.Add(Name(p) + " is in extreme pain");
                }
                if (p.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness) <= 0f)
                {
                    reasons.Add(Name(p) + " has no consciousness");
                }
            }
            return "no lovin' chance (vanilla's chance is zero for the pair): " + (reasons.Count > 0 ? string.Join(", ", reasons) : "not for any of vanilla's reasons, so likely another mod");
        }

        /// <summary>
        /// Why the pair's ideoligions keep them from sharing a bed (BedUtility.WillingToShareBed is false): each pawn
        /// whose ideoligion forbids it, with the precept that does.
        /// </summary>
        public static string WhyUnwillingToShareBed(Pawn pawn, Pawn partner)
        {
            List<string> reasons = new List<string>();
            foreach (Pawn p in new[] { pawn, partner })
            {
                Precept? precept = SRL_Ideoligions.PreceptAgainstSharingBed(p, p == pawn ? partner : pawn);
                if (precept != null)
                {
                    reasons.Add(Name(p) + "'s (" + PreceptLabel(precept) + ")");
                }
            }
            return "ideoligion forbids sharing a bed: " + (reasons.Count > 0 ? string.Join(" and ", reasons) : "no precept found, so likely another mod's");
        }

        /// <summary>
        /// Why the pair's ideoligions penalize their lovin' (see <see cref="SRL_Ideoligions.PenalizingPrecept"/>): each
        /// pawn whose ideoligion does, with the precept that does.
        /// </summary>
        public static string WhyPenalized(Pawn pawn, Pawn partner)
        {
            List<string> reasons = new List<string>();
            foreach (Pawn p in new[] { pawn, partner })
            {
                Precept? precept = SRL_Ideoligions.PenalizingPrecept(p, p == pawn ? partner : pawn);
                if (precept != null)
                {
                    reasons.Add(Name(p) + "'s (" + PreceptLabel(precept) + ")");
                }
            }
            return "ideoligion penalizes their lovin': " + string.Join(" and ", reasons);
        }

        /// <summary>A precept as the ideoligion screen names it, such as "Physical love: Spouse only (strict)".</summary>
        private static string PreceptLabel(Precept precept)
        {
            return precept.def.issue != null || precept.def.tipLabelOverride != null ? precept.TipLabel : precept.LabelCap;
        }

        /// <summary>
        /// Adds the love partners lying in <paramref name="bed"/> to <paramref name="ruledOut"/>, with
        /// <paramref name="reason"/>: the bed was passed over as a whole. Another mod's beds that overlap can each list a
        /// pawn lying where they meet, so a lover the game says lies in another bed is left to that one, as in
        /// <see cref="SRL_LovePartnerRelationUtility.FindPartnersInMyRoom"/>.
        /// </summary>
        public static void RuleOutBed(Pawn pawn, Building_Bed bed, Dictionary<Pawn, string> ruledOut, string reason)
        {
            foreach (Pawn occupant in bed.CurOccupants)
            {
                if (occupant == pawn || !LovePartnerRelationUtility.LovePartnerRelationExists(pawn, occupant))
                {
                    continue;
                }
                Building_Bed occupantBed = occupant.CurrentBed();
                if (occupantBed == null || occupantBed == bed)
                {
                    ruledOut[occupant] = reason;
                }
            }
        }

        /// <summary>
        /// Logs the hourly room check for <paramref name="pawn"/>, lying in a bed: which lovers could have lovin' with it,
        /// why the others can't, which of the first can't start lovin' now (<paramref name="notNow"/>, which may be null)
        /// and why, and the chance to start. Logged only when that changes for this pawn, leaving out why a lover can't
        /// start now (the time left on a cooldown changes every hour), and see <see cref="SimilarChance"/> for the
        /// chance. Not logged for pawns without lovers.
        /// </summary>
        public static void RoomCheck(Pawn pawn, Dictionary<Pawn, Building_Bed>? found, Dictionary<Pawn, string> ruledOut, Dictionary<Pawn, string>? notNow,
            float mtbHours)
        {
            Building_Bed bed = pawn.CurrentBed();
            Room? room = bed?.GetRoom();
            // ExistingLovePartners returns a list the game reuses, so copy it.
            List<Pawn> lovers = LovePartnerRelationUtility.ExistingLovePartners(pawn, allowDead: false).Select(r => r.otherPawn).Where(p => !p.Dead).Distinct().ToList();
            if (bed == null || lovers.Count == 0)
            {
                return;
            }
            foreach (Pawn lover in lovers)
            {
                if ((found == null || !found.ContainsKey(lover)) && !ruledOut.ContainsKey(lover))
                {
                    ruledOut[lover] = WhereIs(pawn, lover, room);
                }
            }
            StringBuilder text = new StringBuilder("Room check: ");
            text.Append(Name(pawn)).Append(" lies in ").Append(bed.LabelShort);
            if (bed.Medical)
            {
                text.Append(" (a hospital bed: no lovin' for patients)");
            }
            if (room != null)
            {
                text.Append(SRL_LovePartnerRelationUtility.IsOutdoors(room) ? ", outdoors" : ", in " + room.GetRoomRoleLabel());
            }
            if (found == null)
            {
                text.Append(". No lover here can have lovin' with them now");
            }
            else
            {
                text.Append(". Lovers here who could have lovin' with them: ");
                text.Append(string.Join(", ", found.Select(kv => Name(kv.Key) + (kv.Value == bed ? " (same bed)" : " (another bed)"))));
            }
            if (ruledOut.Count > 0)
            {
                text.Append(". Ruled out: ");
                text.Append(string.Join(", ", ruledOut.Select(kv => Name(kv.Key) + " (" + kv.Value + ")")));
            }
            string state = text.ToString();
            string notNowText = "";
            if (found != null && notNow != null && notNow.Count > 0)
            {
                string heading = notNow.Count == found.Count ? ". None of them can start lovin' now: " : ". Can't start lovin' now: ";
                state += heading + string.Join(", ", notNow.Keys.Select(Name));
                notNowText = heading + string.Join(", ", notNow.Select(kv => Name(kv.Key) + " (" + kv.Value + ")"));
            }
            if (lastRoomCheck.TryGetValue(pawn.thingIDNumber, out (string text, float mtbHours) last) && last.text == state && SimilarChance(last.mtbHours, mtbHours))
            {
                return;
            }
            lastRoomCheck[pawn.thingIDNumber] = (state, mtbHours);
            text.Append(notNowText);
            if (mtbHours > 0f)
            {
                // The chance is with the lovers who can start lovin' now (see SRL_JobGiver_DoLovin_Primary).
                text.Append(notNowText.Length > 0 ? ". Chance to start with the others: on average once every " : ". Chance to start: on average once every ")
                    .Append(mtbHours.ToString("0.0", CultureInfo.InvariantCulture)).Append(" h");
            }
            Write(text.Append('.').ToString());
        }

        /// <summary>
        /// Whether two lovin' intervals (mean hours between lovin', not positive when there is no partner to roll for)
        /// show the same chance, so the room check needn't be logged again: both without a roll, or within a quarter of
        /// each other. A partner is found only with a finite interval. Opinions and pain shift the interval a little every
        /// hour, and logging each shift would flood the log; a shift that adds up to more than a quarter is logged.
        /// </summary>
        private static bool SimilarChance(float lastHours, float hours)
        {
            if (lastHours <= 0f || hours <= 0f)
            {
                return lastHours <= 0f && hours <= 0f;
            }
            return Math.Max(lastHours, hours) <= 1.25f * Math.Min(lastHours, hours);
        }

        /// <summary>Why <paramref name="lover"/> wasn't found in <paramref name="pawn"/>'s room.</summary>
        private static string WhereIs(Pawn pawn, Pawn lover, Room? room)
        {
            if (!lover.Spawned || lover.Map != pawn.Map)
            {
                return "not on this map";
            }
            Building_Bed loverBed = lover.CurrentBed();
            if (loverBed == null)
            {
                return "not in bed";
            }
            if (room == null || loverBed.GetRoom() != room)
            {
                return "in a bed in another room";
            }
            if (SRL_LovePartnerRelationUtility.IsOutdoors(room) && SRL_Settings.OutdoorRange(SRL_Settings.outdoorBeds) <= 0f)
            {
                return "in another bed outdoors, and the outdoor-beds setting counts only lovers sharing a bed there";
            }
            return "not counted, for no known reason";
        }

        /// <summary>Logs the end of one of this mod's lovin' jobs, and what <paramref name="other"/> is doing now.</summary>
        public static void LovinJobEnded(Pawn pawn, string what, Pawn? other, JobCondition condition)
        {
            string text = Name(pawn) + "'s " + what + " ended: " + condition;
            if (other != null)
            {
                text += "; " + Name(other) + " is now " + Doing(other);
            }
            Write(text + ".");
        }

        /// <summary>
        /// Writes the setup report: versions, settings, where lovin' sits in the think trees, the lovin' jobs and their
        /// drivers, other mods' Harmony patches on lovin' code, and the mod list. Logged as one message, as a warning
        /// when it finds a problem. Also forgets the room checks logged so far, so they are all logged again.
        /// </summary>
        public static void Report()
        {
            ForgetRoomChecks();
            StringBuilder text = new StringBuilder(Prefix + "Diagnostic report. Diagnostic logging is on; turn it off in the mod settings when done.\n");
            bool problem = false;
            try
            {
                ModMetaData? meta = SRL_Mod.Instance?.Content?.ModMetaData;
                text.Append("  Mod: ").Append(meta?.Name).Append(' ').Append(meta?.ModVersion).Append(" [").Append(meta?.PackageIdPlayerFacing).Append("], RimWorld ").Append(VersionControl.CurrentVersionStringWithRev).Append('\n');
                text.Append("  Settings: group lovin' chance ").Append(SRL_Settings.groupChance).Append("%, group outcomes ").Append(SRL_Settings.groupOutcomes)
                    .Append(", beds outdoors ").Append(SRL_Settings.outdoorBeds);
                // Shown, and in effect, only while Ideology is active.
                if (ModsConfig.IdeologyActive)
                {
                    text.Append(", ideoligions ").Append(SRL_Settings.ideoligions).Append(", no precept penalties ").Append(SRL_Settings.noPreceptPenalties ? "on" : "off");
                }
                // Shown, and in effect, only without the Harmony patch that saves this mod's lovin' as Wait jobs.
                if (SRL_Removal.Shown)
                {
                    text.Append(", prepare to remove this mod ").Append(SRL_Settings.prepareRemoval ? "on" : "off");
                }
                text.Append('\n');
                if (DebugSettings.alwaysDoLovin)
                {
                    text.Append("  The debug setting \"always do lovin'\" is on.\n");
                }
                text.Append("  Lovin' cooldown: ").Append(SRL_LovinUtility.CooldownSource).Append('\n');
                problem |= !SRL_LovinUtility.UsesVanillaCooldown;
                text.Append("  Hooks into other lovin' mods:\n");
                foreach (string status in SRL_ModHooks.Status)
                {
                    text.Append("    ").Append(status).Append('\n');
                }
                problem |= SRL_ModHooks.HasProblem;
                List<string> registered = SameRoomLovinAPI.OtherModsRegistered.ToList();
                text.Append("  Other mods using this mod's API (SameRoomLovinAPI v").Append(SameRoomLovinAPI.Version).Append("):").Append(registered.Count == 0 ? " none\n" : "\n");
                foreach (string line in registered)
                {
                    text.Append("    ").Append(line).Append('\n');
                }
                problem |= SameRoomLovinAPI.AnyFailed;
                problem |= AppendThinkTrees(text);
                AppendLovinJobs(text);
                AppendHarmonyPatches(text);
                List<ModMetaData> mods = ModsConfig.ActiveModsInLoadOrder.ToList();
                text.Append("  Active mods in load order (").Append(mods.Count).Append("):\n");
                for (int i = 0; i < mods.Count; i++)
                {
                    text.Append("    ").Append(i + 1).Append(". ").Append(mods[i].Name).Append(" [").Append(mods[i].PackageIdPlayerFacing).Append("]\n");
                }
            }
            catch (Exception e)
            {
                text.Append("  The report stopped here: ").Append(e).Append('\n');
                problem = true;
            }
            string report = text.ToString().TrimEnd();
            if (problem)
            {
                Log.Warning(report);
            }
            else
            {
                Log.Message(report);
            }
        }

        /// <summary>
        /// Lists the lovin' nodes in every think tree, and what sits in the Humanlike tree's lying-down nodes, where
        /// this mod's patch puts its own. Returns whether something is wrong: the Humanlike tree, which humanlike pawns
        /// think with, never reaches this mod's job giver. Finding the giver in some other tree doesn't make up for that.
        /// </summary>
        private static bool AppendThinkTrees(StringBuilder text)
        {
            List<KeyValuePair<string, ThinkNode>> found = new List<KeyValuePair<string, ThinkNode>>();
            List<string> treesWithOurGiver = new List<string>();
            text.Append("  Lovin' nodes in the think trees:\n");
            foreach (ThinkTreeDef tree in DefDatabase<ThinkTreeDef>.AllDefsListForReading)
            {
                int before = found.Count;
                FindLovinNodes(tree.thinkRoot, "", found, 0);
                for (int i = before; i < found.Count; i++)
                {
                    text.Append("    ").Append(tree.defName).Append(": ").Append(found[i].Key).Append('\n');
                    if (found[i].Value is SRL_JobGiver_DoLovin_Primary && !treesWithOurGiver.Contains(tree.defName))
                    {
                        treesWithOurGiver.Add(tree.defName);
                    }
                }
            }
            ThinkTreeDef humanlike = DefDatabase<ThinkTreeDef>.GetNamedSilentFail("Humanlike");
            if (humanlike?.thinkRoot != null)
            {
                foreach (ThinkNode node in humanlike.thinkRoot.subNodes.OfType<ThinkNode_ConditionalLyingDown>())
                {
                    text.Append("  Humanlike's lying-down nodes: ").Append(string.Join(", ", node.subNodes.Select(NodeName))).Append('\n');
                }
            }
            bool problem = false;
            if (humanlike?.thinkRoot == null || !RunsOurGiver(humanlike.thinkRoot, new HashSet<ThinkTreeDef> { humanlike }, 0))
            {
                text.Append("  PROBLEM: this mod's lovin' job giver isn't in the Humanlike think tree, so this mod can't start lovin' for pawns using it");
                if (treesWithOurGiver.Count > 0)
                {
                    text.Append(" (the giver is only in ").Append(string.Join(", ", treesWithOurGiver)).Append(')');
                }
                text.Append(". Another mod has probably replaced the lying-down part of the Humanlike think tree, which this mod patches; loading this mod after that one may help.\n");
                problem = true;
            }
            if (found.Any(kv => kv.Value is ThinkNode_ChancePerHour_Lovin || kv.Value is JobGiver_DoLovin))
            {
                text.Append("  NOTE: vanilla's own lovin' nodes are in a think tree too, put back by another mod, so pawns using that tree can also get lovin' from them.\n");
            }
            return problem;
        }

        /// <summary>
        /// Adds to <paramref name="found"/>, with their paths, the nodes under <paramref name="node"/> that are this mod's or
        /// have "lovin" in their class name. Subtrees are left out: they are think trees of their own, listed separately.
        /// </summary>
        private static void FindLovinNodes(ThinkNode node, string path, List<KeyValuePair<string, ThinkNode>> found, int depth)
        {
            if (node == null || depth > 64)
            {
                return;
            }
            string here = path.Length == 0 ? NodeName(node) : path + " > " + NodeName(node);
            Type type = node.GetType();
            if (type.Assembly == typeof(SRL_Diagnostics).Assembly || type.Name.Contains("lovin", StringComparison.OrdinalIgnoreCase))
            {
                found.Add(new KeyValuePair<string, ThinkNode>(here, node));
            }
            if (node is ThinkNode_Subtree || node.subNodes == null)
            {
                return;
            }
            foreach (ThinkNode subNode in node.subNodes)
            {
                FindLovinNodes(subNode, here, found, depth + 1);
            }
        }

        /// <summary>
        /// Whether <paramref name="node"/>, or anything it runs, is this mod's job giver. That includes the trees it runs:
        /// a subtree node's copy of its tree (one of its subnodes), and every tree with the insert tag of a
        /// subtrees-by-tag node, as the game matches them. <paramref name="tagTrees"/> holds the trees already followed.
        /// </summary>
        private static bool RunsOurGiver(ThinkNode node, HashSet<ThinkTreeDef> tagTrees, int depth)
        {
            if (node == null || depth > 64)
            {
                return false;
            }
            if (node is SRL_JobGiver_DoLovin_Primary)
            {
                return true;
            }
            if (node is ThinkNode_SubtreesByTag byTag)
            {
                foreach (ThinkTreeDef tree in DefDatabase<ThinkTreeDef>.AllDefsListForReading)
                {
                    if (tree.insertTag == byTag.insertTag && tagTrees.Add(tree) && RunsOurGiver(tree.thinkRoot, tagTrees, depth + 1))
                    {
                        return true;
                    }
                }
            }
            return node.subNodes != null && node.subNodes.Any(subNode => RunsOurGiver(subNode, tagTrees, depth + 1));
        }

        private static string NodeName(ThinkNode node)
        {
            return TypeName(node.GetType(), full: false);
        }

        /// <summary>A type's name, and its assembly unless that is the game's own.</summary>
        private static string TypeName(Type type, bool full)
        {
            return (full ? type.FullName : type.Name) + AssemblyTag(type);
        }

        /// <summary>" [assembly]" for a type outside the game's own assembly, so the mod it comes from can be told.</summary>
        private static string AssemblyTag(Type type)
        {
            return type.Assembly == typeof(Pawn).Assembly ? "" : " [" + type.Assembly.GetName().Name + "]";
        }

        /// <summary>
        /// Lists the jobs with "lovin" in their <c>defName</c>, with their drivers and the mods they come from.
        /// </summary>
        private static void AppendLovinJobs(StringBuilder text)
        {
            text.Append("  Lovin' jobs:\n");
            foreach (JobDef def in DefDatabase<JobDef>.AllDefsListForReading)
            {
                if (def.defName.Contains("lovin", StringComparison.OrdinalIgnoreCase))
                {
                    text.Append("    ").Append(DefName(def)).Append(": driver ").Append(def.driverClass == null ? "none" : TypeName(def.driverClass, full: true)).Append('\n');
                }
            }
        }

        /// <summary>
        /// Lists every mod's Harmony patches on lovin' code: this mod's classes, and vanilla's lovin' classes and methods.
        /// Harmony is reached by reflection, so this mod doesn't need it.
        /// </summary>
        private static void AppendHarmonyPatches(StringBuilder text)
        {
            Type? harmony = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("HarmonyLib.Harmony", throwOnError: false))
                .OfType<Type>()
                .OrderByDescending(type => type.Assembly.GetName().Version)
                .FirstOrDefault();
            if (harmony == null)
            {
                text.Append("  Harmony isn't loaded, so no mod patches lovin' code with it.\n");
                return;
            }
            MethodInfo? getAllPatchedMethods = harmony.GetMethod("GetAllPatchedMethods", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            MethodInfo? getPatchInfo = harmony.GetMethod("GetPatchInfo", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(MethodBase) }, null);
            if (getAllPatchedMethods == null || getPatchInfo == null
                || getAllPatchedMethods.Invoke(null, null) is not IEnumerable<MethodBase> methods)
            {
                text.Append("  Harmony ").Append(harmony.Assembly.GetName().Version).Append(" is loaded, but this report can't read its patches.\n");
                return;
            }
            text.Append("  Harmony ").Append(harmony.Assembly.GetName().Version).Append(" patches on lovin' code:\n");
            int count = 0;
            List<MethodBase> patched = methods.Where(IsLovinCode).ToList();
            foreach (MethodBase method in patched.OrderBy(m => m.DeclaringType?.FullName, StringComparer.Ordinal).ThenBy(m => m.Name, StringComparer.Ordinal))
            {
                object? patches = getPatchInfo.Invoke(null, new object[] { method });
                if (patches == null)
                {
                    continue;
                }
                // Prefixes, Postfixes, Transpilers, Finalizers and, in Harmony 3, the Inner kinds: lists of Patch.
                foreach (FieldInfo kind in patches.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!(kind.GetValue(patches) is System.Collections.IEnumerable list) || list is string)
                    {
                        continue;
                    }
                    string kindName = kind.Name.EndsWith("xes", StringComparison.Ordinal) ? kind.Name.Substring(0, kind.Name.Length - 2) : kind.Name.TrimEnd('s');
                    foreach (object patch in list)
                    {
                        string? owner = patch.GetType().GetField("owner")?.GetValue(patch) as string;
                        MethodInfo? patchMethod = patch.GetType().GetProperty("PatchMethod")?.GetValue(patch) as MethodInfo;
                        text.Append("    ").Append(method.DeclaringType == null ? "" : method.DeclaringType.FullName + ".").Append(method.Name)
                            .Append(": ").Append(kindName.ToLowerInvariant()).Append(" by ").Append(owner);
                        if (patchMethod?.DeclaringType != null)
                        {
                            text.Append(" (").Append(patchMethod.DeclaringType.FullName).Append('.').Append(patchMethod.Name).Append(AssemblyTag(patchMethod.DeclaringType)).Append(')');
                        }
                        text.Append('\n');
                        count++;
                    }
                }
            }
            if (count == 0)
            {
                text.Append("    none\n");
            }
        }

        /// <summary>Whether <paramref name="method"/> is lovin' code: in this mod, or in a vanilla lovin' class or method.</summary>
        private static bool IsLovinCode(MethodBase method)
        {
            if (method.Name.Contains("lovin", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // Nested types too, so patches on the compiler's classes for JobDriver_Lovin's lambdas count.
            for (Type? type = method.DeclaringType; type != null; type = type.DeclaringType)
            {
                if (type.Assembly == typeof(SRL_Diagnostics).Assembly || type == typeof(LovePartnerRelationUtility) || type.Name.Contains("lovin", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// Writes the diagnostic report once per launch when diagnostic logging is on. It waits until the game has finished
    /// loading, so that mods which patch with Harmony from their own startup code have done so.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class SRL_DiagnosticsStartup
    {
        static SRL_DiagnosticsStartup()
        {
            if (SRL_Diagnostics.Enabled)
            {
                LongEventHandler.ExecuteWhenFinished(SRL_Diagnostics.Report);
            }
        }
    }
}
