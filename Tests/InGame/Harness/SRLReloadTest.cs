using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Breaks this mod's hooks into Romance On The Rim and Way Better Romance as an update of either mod might, and
    // returns the warnings this logs: first with the other mod's type not found while the hooks are set up, then with its
    // methods throwing during lovin'. The hooks are put back afterward. Both mods need Harmony, so it is loaded wherever
    // this is called; nothing here names a Harmony type outside a method's body.
    public static class SRLBrokenHooks
    {
        private const string D = "[Same Room Lovin'] ";
        private const string HarmonyId = "srltest.brokenhooks";
        public const string Thrown = "srltest: the other mod's method throws";
        private static string hiddenType;

        private static Type Hooks => GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_ModHooks") ?? throw new Exception("SRL_ModHooks not found");
        private static FieldInfo Field(string name) => Hooks.GetField(name, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("SRL_ModHooks." + name + " not found");
        private static MethodInfo Method(string name) => Hooks.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("SRL_ModHooks." + name + " not found");

        public static void HideType(string typeName, ref Type __result)
        {
            if (typeName == hiddenType) __result = null;
        }

        // The warning starting with `start` that calling a method of SRL_ModHooks logs, or "(none)".
        private static string WarningFrom(string start, string method, params object[] args)
        {
            SRLLogMark mark = new SRLLogMark();
            Method(method).Invoke(null, args);
            return mark.Last(D, start);
        }

        private static string WarningWithout(string type, string start, string setUp)
        {
            MethodInfo find = AccessTools.Method(typeof(GenTypes), nameof(GenTypes.GetTypeInAnyAssembly), new[] { typeof(string), typeof(string) });
            new Harmony(HarmonyId).Patch(find, postfix: new HarmonyMethod(typeof(SRLBrokenHooks), nameof(HideType)));
            hiddenType = type;
            try
            {
                return WarningFrom(start, setUp);
            }
            finally
            {
                hiddenType = null;
                new Harmony(HarmonyId).Unpatch(find, HarmonyPatchType.All, HarmonyId);
            }
        }

        private static List<string> PuttingBack(string[] names, Func<List<string>> breakHooks)
        {
            object[] before = names.Select(n => Field(n).GetValue(null)).ToArray();
            try
            {
                return breakHooks();
            }
            finally
            {
                for (int k = 0; k < names.Length; k++) Field(names[k]).SetValue(null, before[k]);
            }
        }

        // Not found, then throwing.
        public static List<string> RomanceOnTheRim(Pawn pawn) => PuttingBack(new[] { "romanceOnTheRimGain", "romanceOnTheRimStatus" }, () =>
        {
            string missing = WarningWithout("RomanceOnTheRim.RomanceUtility", "Romance On The Rim is active, but ", "FindRomanceOnTheRimHooks");
            Field("romanceOnTheRimGain").SetValue(null, new Action<Pawn, float>((p, amount) => throw new InvalidOperationException(Thrown)));
            return new List<string> { missing, WarningFrom("Romance On The Rim's ", "GiveRomanceOnTheRimOutcome", pawn) };
        });

        // Not found, then the asexual check throwing, then the sex repulsion check.
        public static List<string> WayBetterRomance(Pawn pawn) =>
            PuttingBack(new[] { "wayBetterRomanceIsAsexual", "wayBetterRomanceSexRepulsed", "wayBetterRomanceLeavesLovinAlone", "wayBetterRomanceStatus" }, () =>
            {
                string missing = WarningWithout("BetterRomance.SexualityUtility", "Way Better Romance is active, but ", "FindWayBetterRomanceHooks");
                Field("wayBetterRomanceIsAsexual").SetValue(null, new Func<Pawn, bool>(p => throw new InvalidOperationException(Thrown)));
                Field("wayBetterRomanceSexRepulsed").SetValue(null, new Func<Pawn, Pawn, bool>((p, other) => throw new InvalidOperationException(Thrown)));
                return new List<string>
                {
                    missing,
                    WarningFrom("Way Better Romance's SexualityUtility.IsAsexual ", "WhyWayBetterRomanceRulesOutStarting", pawn),
                    WarningFrom("Way Better Romance's SexualityUtility.SexRepulsed ", "WhyWayBetterRomanceRulesOutPartner", pawn),
                };
            });
    }

    // Saving and loading during lovin', with diagnostic logging on and whichever other lovin' mods the runner loaded: none,
    // Romance On The Rim, Intimacy, Way Better Romance, or VE Highmate (with the Vanilla Expanded Framework). Lovers
    // sharing a bed, a pair in separate beds and a group of three are in lovin' when the game is saved. After loading,
    // the same jobs carry on with the same partners and end with the full outcome, and a second round started after
    // loading does the same. In both rounds every loaded mod still gets what it gets from lovin' (Romance On The Rim's
    // Romance need, Intimacy's need and pregnancy roll, Highmate's Lovin' need), and the outcome messages name this mod's
    // hooks. With Intimacy or Way Better Romance, an asexual pawn still starts no lovin' after loading. The diagnostic
    // report after loading says the same of the hooks as at startup, so none was turned off. The group is saved with
    // outcomes for everyone, and the setting turns to outcomes only between lovers before the save is loaded: the group
    // keeps the setting it started with, so f and g, lovers of e but not of each other, still get the full outcome with
    // each other. Last, with Romance On The Rim or Way Better Romance, its hooks are broken on purpose (SRLBrokenHooks),
    // and the warnings must say which lovin' that affects: with Intimacy, that isn't only separate beds and groups.
    // `-srltest=reload`.
    public class SRLReloadTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SaveName = "srltest-reload";
        private const int Calls = 40;
        private const string RotRNeed = "RomanceOnTheRim_Need_Romance", IntimacyNeed = "SEX_Intimacy", HighmateNeed = "VRE_Lovin";
        private const string RotRLabel = "Romance On The Rim's Romance need", IntimacyLabel = "Intimacy's Intimacy need";
        // Romance On The Rim starts its own romantic activities below 0.3; Intimacy's need and Highmate's are low enough
        // that a rise shows.
        private const float RotRStart = 0.35f, IntimacyStart = 0.35f, HighmateStart = 0.2f;

        private enum Stage { Start, Wait, Running, Saving, Loading, AfterLoad, Round1End, Round2Wait, Round2Running, Done }

        // Static, as loading the saved game makes the component anew.
        private static Stage stage = Stage.Start;
        private static int stageTick, runErrorBaseline, quitFrame, roundStart;
        private static bool anyFail, finished, quitRequested;
        private static bool rotr, intimacy, wbr, highmate;
        private static readonly List<string> outcomes = new List<string>();
        // a and b share a double bed; c and d are lovers in separate beds; e is the lover of f and g; with Intimacy or
        // Way Better Romance, h is asexual and i is h's lover.
        private static readonly List<Pawn> pawns = new List<Pawn>();
        private static Pawn a, b, c, d, e, f, g, h, i;
        private static int[] pawnIds;
        private static Game gameBeforeReload;
        private static string startupHooks;
        private static readonly Dictionary<int, string> jobsBeforeSave = new Dictionary<int, string>();
        private static readonly Dictionary<int, float[]> levelsBefore = new Dictionary<int, float[]>();
        // Where the log stood when the round's lovin' started: the round's outcome messages must come after it.
        private static SRLLogMark roundMark;
        // a's room check before saving: how many times it was logged when asked twice, and its text.
        private static int roomCheckLinesBefore;
        private static string roomCheckBefore;

        private readonly bool active;

        public SRLReloadTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "reload" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static Pawn[] Lovers => new[] { a, b, c, d, e, f, g };
        private static string SharedJob => intimacy ? "SRL_Lovin_Standard" : "Lovin";
        private static string RoomCheckPrefix => "Room check: " + a.LabelShort + " lies in ";

        // The room check as the hourly lovin' chance asks it with diagnostic logging on, with nobody found: logged only
        // when it differs from the last one logged for the pawn.
        private static void RoomCheck(Pawn p) =>
            ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("RoomCheck", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { p, null, new Dictionary<Pawn, string>(), null, -1f });

        private static void SetGroupOutcomes(string mode)
        {
            FieldInfo groupOutcomes = ModType("SameRoomLovin.SRL_Settings").GetField("groupOutcomes", BindingFlags.Public | BindingFlags.Static);
            groupOutcomes.SetValue(null, Enum.Parse(groupOutcomes.FieldType, mode));
        }

        private static Pawn FindPawn(int id) => Find.CurrentMap.mapPawns.AllPawns.FirstOrDefault(p => p.thingIDNumber == id);

        private static string Hooks() => string.Join("\n", (IEnumerable<string>)ModType("SameRoomLovin.SRL_ModHooks").GetProperty("Status", BindingFlags.Public | BindingFlags.Static).GetValue(null));

        private static List<Pawn> Partners(Pawn p) =>
            ((IReadOnlyList<Pawn>)ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("CurrentLovinPartners", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { p })).ToList();

        // A pawn's lovin' job and who is in it with it, by ID, so it can be compared across the load.
        private static string JobOf(Pawn p) => p.CurJobDef?.defName + " with " + string.Join("/", Partners(p).Select(x => x.thingIDNumber).OrderBy(x => x));

        // The partner a pair job's lovin' started with, as the job notes it for its outcomes.
        private static Pawn LovinPartnerNote(Pawn p) =>
            p.jobs.curDriver?.GetType().GetField("lovinPartner", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(p.jobs.curDriver) as Pawn;

        private static string Describe(Pawn p) => p.LabelShort + "=" + p.CurJobDef?.defName + "[" + string.Join("/", Partners(p).Select(x => x.LabelShort)) + "]";

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        private void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private static void NextStage(Stage s)
        {
            stage = s;
            stageTick = Now;
        }

        private static CellRect FindClearRect(Map map, int w, int hgt)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 60f, useCenter: true))
            {
                CellRect r = new CellRect(cell.x + 6, cell.z + 6, w, hgt);
                if (!r.InBounds(map)) continue;
                if (r.Cells.All(x => x.GetTerrain(map) is TerrainDef t && !t.IsWater && t.passability == Traversability.Standable && x.GetFirstPawn(map) == null
                                     && x.GetEdifice(map) == null && x.GetThingList(map).All(th => th.def.destroyable) && !x.Fogged(map)))
                    return r;
            }
            throw new Exception("no clear land for a " + w + "x" + hgt + " test room");
        }

        private static Pawn MakePawn(Map map, IntVec3 at, Gender gender)
        {
            PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            // Held on cooldown until the harness starts lovin' itself, so no lovin' (this mod's or another's) gets in first.
            p.mindState.canLovinTick = Now + 1000000;
            pawns.Add(p);
            return p;
        }

        private static void Hold(IEnumerable<Pawn> ps)
        {
            foreach (Pawn p in ps) p.mindState.canLovinTick = Now + 1000000;
        }

        // The loaded mods' needs, set low before a round so that the round's gains show, and recorded.
        private static void SetNeeds()
        {
            levelsBefore.Clear();
            foreach (Pawn p in Lovers)
            {
                if (rotr && SRLTestPrep.NeedNamed(p, RotRNeed) is Need r) r.CurLevel = RotRStart;
                if (intimacy && SRLTestPrep.NeedNamed(p, IntimacyNeed) is Need n) n.CurLevel = IntimacyStart;
                if (highmate && SRLTestPrep.NeedNamed(p, HighmateNeed) is Need l) l.CurLevel = HighmateStart;
                levelsBefore[p.thingIDNumber] = new[] { Level(p, RotRNeed), Level(p, IntimacyNeed), Level(p, HighmateNeed) };
            }
        }

        private static float Level(Pawn p, string need) => SRLTestPrep.NeedNamed(p, need)?.CurLevel ?? -1f;

        // Gives b (shared bed), d (separate beds, with c) and e (group, with f and g) a lovin' job and starts them.
        private static string StartLovin()
        {
            foreach (Pawn p in Lovers) p.mindState.canLovinTick = -1;
            SetNeeds();
            Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 0)).FirstOrDefault(x => x != null);
            Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
            Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
            string given = b.LabelShort + " " + shared?.def.defName + " with " + shared?.targetA.Thing?.LabelShort + "; " + d.LabelShort + " " + separate?.def.defName + " with "
                           + separate?.targetA.Thing?.LabelShort + "; " + e.LabelShort + " " + group?.def.defName;
            bool right = shared?.def.defName == SharedJob && shared.targetA.Thing == a && separate?.def.defName == "SRL_Lovin_Standard" && separate.targetA.Thing == c
                         && group?.def.defName == "SRL_Lovin_Group_Primary";
            if (!right) return given;
            roundStart = Now;
            roundMark = new SRLLogMark();
            b.jobs.StartJob(shared, JobCondition.InterruptForced);
            d.jobs.StartJob(separate, JobCondition.InterruptForced);
            e.jobs.StartJob(group, JobCondition.InterruptForced);
            return null;
        }

        private static void BackToBed()
        {
            Hold(pawns);
            foreach (Pawn p in pawns) p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, p.ownership.OwnedBed), JobCondition.InterruptForced);
        }

        // Each lover has a fresh lovin' memory and every loaded mod's gain from lovin', and each outcome message of this
        // mod's lovin', logged during the round, names the hooks for the loaded mods, none of them failed.
        private void CheckRound(string test)
        {
            List<string> problems = new List<string>();
            List<string> levels = new List<string>();
            int since = Now - roundStart;
            foreach (Pawn p in Lovers)
            {
                if (!(p.needs?.mood?.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.age <= since) ?? false))
                    problems.Add(p.LabelShort + " has no lovin' memory from this round");
                float[] before = levelsBefore[p.thingIDNumber];
                List<string> mine = new List<string>();
                // Romance On The Rim adds 0.5 and Intimacy 0.2 (less what the need falls during lovin'); Highmate refills.
                if (rotr) mine.Add(Change(p, "Romance", RotRNeed, before[0], before[0] + 0.3f, problems));
                if (intimacy) mine.Add(Change(p, "Intimacy", IntimacyNeed, before[1], before[1] + 0.1f, problems));
                if (highmate) mine.Add(Change(p, "Lovin'", HighmateNeed, before[2], 0.9f, problems));
                if (mine.Count > 0) levels.Add(p.LabelShort + " " + string.Join(", ", mine));
            }
            List<(string who, string line)> lines = new List<(string, string)>
            {
                (c.LabelShort, roundMark.Last(D, c.LabelShort + " gets lovin' with " + d.LabelShort + ": ")),
                (d.LabelShort, roundMark.Last(D, d.LabelShort + " gets lovin' with " + c.LabelShort + ": ")),
                (e.LabelShort, roundMark.Last(D, e.LabelShort + "'s group lovin' outcomes.")),
                (f.LabelShort, roundMark.Last(D, f.LabelShort + "'s group lovin' outcomes.")),
                (g.LabelShort, roundMark.Last(D, g.LabelShort + "'s group lovin' outcomes.")),
            };
            if (intimacy)
            {
                lines.Add((a.LabelShort, roundMark.Last(D, a.LabelShort + " gets lovin' with " + b.LabelShort + ": ")));
                lines.Add((b.LabelShort, roundMark.Last(D, b.LabelShort + " gets lovin' with " + a.LabelShort + ": ")));
            }
            foreach ((string who, string line) in lines)
            {
                if (line == "(none)") problems.Add("no outcome message for " + who + " from this round");
                if (rotr && !GainNamed(line, RotRLabel)) problems.Add(who + "'s outcome doesn't give the Romance need's gain: " + line);
                if (intimacy && (!GainNamed(line, IntimacyLabel) || !line.Contains("pregnancy left to Intimacy"))) problems.Add(who + "'s outcome doesn't give Intimacy's gain and roll: " + line);
                if (line.Contains("failed")) problems.Add(who + "'s outcome says a hook failed: " + line);
            }
            Outcome(test, problems.Count == 0,
                (problems.Count == 0 ? "every lover has a lovin' memory from this round" + (levels.Count > 0 ? ", and the needs rose: " + string.Join("; ", levels) : "")
                                       + "; " + lines.Count + " outcome messages from this round" + (rotr || intimacy ? ", each naming the hooks" : "")
                    : string.Join(" | ", problems)));
        }

        private static string Change(Pawn p, string label, string need, float before, float atLeast, List<string> problems)
        {
            float now = Level(p, need);
            if (now < atLeast) problems.Add(p.LabelShort + "'s " + label + " need " + before.ToString("0.00") + " to " + now.ToString("0.00") + " (expected at least " + atLeast.ToString("0.00") + ")");
            return label + " " + before.ToString("0.00") + " to " + now.ToString("0.00");
        }

        // The hook's line in an outcome message, "<label> <before>% to <after>%", rather than "unchanged" or a failure.
        private static bool GainNamed(string line, string label) => line.Contains(label + " ") && !line.Contains(label + " unchanged") && !line.Contains(label + ":");

        public override void GameComponentUpdate()
        {
            if (!active) return;
            if (quitRequested)
            {
                if (++quitFrame == 30) Root.Shutdown();
                return;
            }
            if (finished || Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent) return;
            try
            {
                if (stage == Stage.Start) Start();
                else if (stage == Stage.Saving)
                {
                    // Save now, load on a later frame: LoadGame disposes the current game at once.
                    GameDataSaveLoader.SaveGame(SaveName);
                    NextStage(Stage.Loading);
                }
                else if (stage == Stage.Loading)
                {
                    // The group in the save keeps outcomes for everyone, whatever the setting as it is loaded.
                    SetGroupOutcomes("LoversOnly");
                    Log.Message(P + "saved '" + SaveName + "' during lovin'; loading it with group outcomes set to LoversOnly");
                    gameBeforeReload = Current.Game;
                    stage = Stage.AfterLoad;
                    GameDataSaveLoader.LoadGame(SaveName);
                }
                else SRLTestSpeed.RunFast();
            }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        private void Start()
        {
            ModContentPack srl = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "githubcreaker.sameroomlovin");
            if (srl == null) { Finish("this mod isn't loaded"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            rotr = ModsConfig.IsActive(SRLTestPrep.RotRId);
            intimacy = ModsConfig.IsActive(SRLTestPrep.IntimacyId);
            wbr = ModsConfig.IsActive(SRLTestPrep.WbrId);
            highmate = ModsConfig.IsActive(SRLTestPrep.HighmateId);
            Log.Message(P + "other lovin' mods: Romance On The Rim=" + rotr + ", Intimacy=" + intimacy + ", Way Better Romance=" + wbr + ", Highmate=" + highmate);
            DebugSettings.alwaysDoLovin = false;
            SetGroupOutcomes("Everyone");
            runErrorBaseline = Errors().Count;

            // Each loaded mod's hook is in use, and the others say "not active".
            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            startupHooks = Hooks();
            string[] hookLines = startupHooks.Split('\n');
            bool HookRight(string name, bool loaded) => hookLines.Count(l => l.StartsWith(name + " [") && l.Contains("]: " + (loaded ? "active" : "not active"))) == 1;
            LogMessage report = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            Outcome("hooks-at-startup", diagOn && report != null && report.type == LogMessageType.Message && hookLines.All(l => report.text.Contains(l)) && !startupHooks.Contains("failed")
                                        && HookRight("Romance On The Rim", rotr) && HookRight("Intimacy", intimacy) && HookRight("Way Better Romance", wbr)
                                        && HookRight("Vanilla Expanded Framework", ModsConfig.IsActive(SRLTestPrep.VefId)),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type) + "; " + string.Join(" | ", hookLines));

            Map map = Find.CurrentMap;
            bool asexualPair = intimacy || wbr;
            CellRect rect = FindClearRect(map, asexualPair ? 19 : 15, 6);
            foreach (IntVec3 cell in rect)
                foreach (Thing t in cell.GetThingList(map).ToList())
                    if (!(t is Pawn)) t.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 cell in rect.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, cell, map, WipeMode.Vanish);
            }
            foreach (IntVec3 cell in rect.ContractedBy(1))
                map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            Building_Bed Spawn(ThingDef def, int x)
            {
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(def, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, new IntVec3(rect.minX + x, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                return bed;
            }
            Building_Bed doubleBed = Spawn(DefDatabase<ThingDef>.GetNamed("DoubleBed"), 1);
            List<Building_Bed> singles = Enumerable.Range(0, asexualPair ? 7 : 5).Select(k => Spawn(ThingDefOf.Bed, 4 + 2 * k)).ToList();
            a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            c = MakePawn(map, singles[0].Position, Gender.Male);
            d = MakePawn(map, singles[1].Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            e = MakePawn(map, singles[2].Position, Gender.Male);
            f = MakePawn(map, singles[3].Position, Gender.Female);
            g = MakePawn(map, singles[4].Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, g);
            if (asexualPair)
            {
                h = MakePawn(map, singles[5].Position, Gender.Male);
                i = MakePawn(map, singles[6].Position, Gender.Female);
                h.relations.AddDirectRelation(PawnRelationDefOf.Lover, i);
            }
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            // Way Better Romance's first, which swaps an asexual trait for Straight. Intimacy's would remove the trait
            // and leave no orientation, and Way Better Romance would roll a new one, which can be asexual again.
            if (wbr) cleared += string.Concat(pawns.Select(SRLTestPrep.ClearWbrAsexualTraits));
            if (intimacy) cleared += SRLTestPrep.ClearIntimacyBlockingPrecepts(pawns) + string.Concat(pawns.Select(SRLTestPrep.ClearIntimacyBlockingTraits));
            if (asexualPair) SRLTestPrep.MakeAsexual(h);
            if (highmate)
            {
                GeneDef dependency = DefDatabase<GeneDef>.GetNamed("VRE_LovinDependency");
                foreach (Pawn p in Lovers)
                {
                    p.genes.AddGene(dependency, xenogene: true);
                    p.needs.AddOrRemoveNeedsAsAppropriate();
                }
            }
            List<string> missingNeeds = new List<string>();
            foreach (Pawn p in Lovers)
            {
                if (rotr && SRLTestPrep.NeedNamed(p, RotRNeed) == null) missingNeeds.Add(p.LabelShort + " Romance");
                if (intimacy && SRLTestPrep.NeedNamed(p, IntimacyNeed) == null) missingNeeds.Add(p.LabelShort + " Intimacy");
                if (highmate && SRLTestPrep.NeedNamed(p, HighmateNeed) == null) missingNeeds.Add(p.LabelShort + " Lovin'");
            }
            if (missingNeeds.Count > 0) { Finish("test pawns without the loaded mods' needs: " + string.Join(", ", missingNeeds)); return; }
            Building_Bed[] beds = new[] { doubleBed, doubleBed }.Concat(singles).ToArray();
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            pawnIds = pawns.Select(p => p.thingIDNumber).ToArray();
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " + " + d.LabelShort
                + " (lovers) and " + e.LabelShort + " with lovers " + f.LabelShort + " and " + g.LabelShort + " in single beds"
                + (asexualPair ? "; asexual " + h.LabelShort + " with lover " + i.LabelShort : "") + (highmate ? "; every lover has Highmate's lovin' dependency" : "") + ". " + cleared);
            NextStage(Stage.Wait);
        }

        private void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.Wait:
                    if (t < 60 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    {
                        if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not in bed: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        string wrong = StartLovin();
                        Outcome("jobs-given", wrong == null, wrong ?? "shared bed " + SharedJob + ", separate beds and a group this mod's jobs");
                        if (wrong != null) { Finish("lovin' didn't start as expected"); return; }
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t < 30) return;
                    {
                        if (!Lovers.All(InLovin)) { Finish("lovin' not running before saving: " + string.Join(", ", Lovers.Select(Describe))); return; }
                        jobsBeforeSave.Clear();
                        foreach (Pawn p in Lovers) jobsBeforeSave[p.thingIDNumber] = JobOf(p);
                        SRLLogMark roomMark = new SRLLogMark();
                        RoomCheck(a);
                        RoomCheck(a);
                        roomCheckLinesBefore = roomMark.Count(m => m.text.StartsWith(D + RoomCheckPrefix));
                        roomCheckBefore = roomMark.Last(D, RoomCheckPrefix);
                        Log.Message(P + "saving during lovin': " + string.Join(", ", Lovers.Select(Describe)));
                    }
                    SRLTestSpeed.Hold();
                    stage = Stage.Saving; // GameComponentUpdate saves and loads, before any further tick
                    return;

                case Stage.AfterLoad:
                    if (Current.Game == gameBeforeReload) return; // the old game can still tick before the load replaces it
                    {
                        List<Pawn> loaded = pawnIds.Select(FindPawn).ToList();
                        if (loaded.Any(p => p == null)) { Finish("test pawns not found after loading"); return; }
                        pawns.Clear();
                        pawns.AddRange(loaded);
                        a = pawns[0]; b = pawns[1]; c = pawns[2]; d = pawns[3]; e = pawns[4]; f = pawns[5]; g = pawns[6];
                        h = pawns.Count > 7 ? pawns[7] : null;
                        i = pawns.Count > 8 ? pawns[8] : null;
                        // The same jobs, with the same partners, carry on.
                        List<string> changed = Lovers.Where(p => JobOf(p) != jobsBeforeSave[p.thingIDNumber]).Select(p => p.LabelShort + " " + jobsBeforeSave[p.thingIDNumber] + " -> " + JobOf(p)).ToList();
                        List<string> errors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("jobs-after-load", changed.Count == 0 && errors.Count == 0,
                            (changed.Count == 0 ? "the same lovin' jobs and partners: " + string.Join(", ", Lovers.Select(Describe)) : "changed: " + string.Join(", ", changed))
                            + "; errors so far: " + errors.Count + (errors.Count == 0 ? "" : " (" + string.Join(" | ", errors.Take(3)) + ")"));

                        // Each pair job's note of whom its lovin' started with is saved, so a later change to its target
                        // can't give the outcomes to someone else.
                        List<Pawn> inPairs = Lovers.Where(p => p.CurJobDef?.defName == "SRL_Lovin_Standard").ToList();
                        Outcome("pair-partner-after-load", inPairs.Count >= 2 && inPairs.All(p => LovinPartnerNote(p) != null && LovinPartnerNote(p) == p.CurJob.targetA.Thing),
                            "pair jobs' notes after loading: " + string.Join(", ", inPairs.Select(p => p.LabelShort + " with " + (LovinPartnerNote(p)?.LabelShort ?? "nobody") + " (job names "
                                + p.CurJob.targetA.Thing?.LabelShort + ")")) + " (expected each the partner its job names)");

                        // Diagnostic logging logs a pawn's room check again only when it changes, but after loading every
                        // pawn's is logged again: a's, unchanged since the save, where asking twice logged it once.
                        SRLLogMark roomMark = new SRLLogMark();
                        RoomCheck(a);
                        int linesAfter = roomMark.Count(m => m.text.StartsWith(D + RoomCheckPrefix));
                        string roomCheckAfter = roomMark.Last(D, RoomCheckPrefix);
                        Outcome("room-check-after-load", roomCheckLinesBefore == 1 && linesAfter == 1 && roomCheckAfter == roomCheckBefore,
                            "before saving, asked twice, logged " + roomCheckLinesBefore + " time(s) (once expected); after loading, asked once, logged " + linesAfter
                            + " time(s) (once expected), " + (roomCheckAfter == roomCheckBefore ? "the same text" : "a different text: " + roomCheckAfter) + ": " + roomCheckBefore);
                    }
                    NextStage(Stage.Round1End);
                    return;

                case Stage.Round1End:
                    if (t <= 30 || (Lovers.Any(InLovin) && t < 6000)) return;
                    {
                        if (Lovers.Any(InLovin)) { Finish("lovin' still running 6000 ticks after loading: " + string.Join(", ", Lovers.Select(Describe))); return; }
                        CheckRound("outcomes-of-lovin-saved-and-loaded");
                        // f and g aren't lovers of each other, so only outcomes for everyone give them lovin' together.
                        int since = Now - roundStart;
                        bool fRemembersG = f.needs.mood.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.otherPawn == g && m.age <= since);
                        bool gRemembersF = g.needs.mood.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.otherPawn == f && m.age <= since);
                        string fLine = roundMark.Last(D, f.LabelShort + "'s group lovin' outcomes.");
                        string gLine = roundMark.Last(D, g.LabelShort + "'s group lovin' outcomes.");
                        Outcome("group-outcomes-after-load", fRemembersG && gRemembersF && fLine.Contains(" With " + g.LabelShort + ": the full outcome")
                                                             && gLine.Contains(" With " + f.LabelShort + ": the full outcome"),
                            "saved with group outcomes for everyone, loaded with LoversOnly: f remembers g " + fRemembersG + ", g remembers f " + gRemembersF + "; f's outcomes: " + fLine
                            + " | g's: " + gLine);
                        SetGroupOutcomes("Everyone");
                        if (h != null)
                        {
                            // The rules the hooks follow still apply after loading: an asexual pawn starts no lovin'. Its
                            // lover is off cooldown too, so without the rule it would get a job.
                            h.mindState.canLovinTick = -1;
                            i.mindState.canLovinTick = -1;
                            SRLLogMark mark = new SRLLogMark();
                            int hJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(h, 0) != null);
                            string hLine = mark.Last(D, h.LabelShort + " starts no lovin'");
                            // Intimacy's start check is registered before Way Better Romance's, so with both loaded it
                            // gives the reason.
                            string rule = intimacy ? "Intimacy" : "Way Better Romance";
                            Outcome("asexual-after-load", hJobs == 0 && hLine.Contains(rule),
                                "asexual " + h.LabelShort + " got " + hJobs + " lovin' jobs in " + Calls + " calls; " + hLine + " (expected " + rule + "'s rule)");
                        }
                        BackToBed();
                    }
                    NextStage(Stage.Round2Wait);
                    return;

                case Stage.Round2Wait:
                    if (t < 60 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    {
                        if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not back in bed: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        string wrong = StartLovin();
                        if (wrong != null) { Outcome("jobs-given-after-load", false, wrong); Finish("lovin' didn't start after loading"); return; }
                    }
                    NextStage(Stage.Round2Running);
                    return;

                case Stage.Round2Running:
                    if (t <= 30 || (Lovers.Any(InLovin) && t < 6000)) return;
                    {
                        if (Lovers.Any(InLovin)) { Finish("lovin' started after loading still running after 6000 ticks: " + string.Join(", ", Lovers.Select(Describe))); return; }
                        CheckRound("outcomes-of-lovin-started-after-load");
                        // The report after loading says the same of the hooks as at startup: none was turned off.
                        SRLLogMark beforeReport = new SRLLogMark();
                        ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                        LogMessage report = beforeReport.Since().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
                        string hooks = Hooks();
                        bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
                        Outcome("report-after-load", diagOn && hooks == startupHooks && report != null && report.type == LogMessageType.Message && hooks.Split('\n').All(l => report.text.Contains(l)),
                            "diagnosticLogging=" + diagOn + "; report logged as " + report?.type + "; hooks " + (hooks == startupHooks ? "as at startup" : "changed: " + hooks.Replace("\n", " | ")));
                        if (rotr || wbr) CheckBrokenHookWarnings();
                        List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    }
                    Finish("all stages ran");
                    return;
            }
        }

        // Each warning about a broken hook names the lovin' it affects in this game.
        private void CheckBrokenHookWarnings()
        {
            List<(string expected, string warning)> pairs = new List<(string, string)>();
            if (rotr)
            {
                string notRaised = intimacy
                    ? "no lovin' will raise its Romance need, as with Intimacy lovers sharing a bed get this mod's lovin' too. "
                    : "lovin' between separate beds and group lovin' won't raise its Romance need. Lovers sharing a bed still get it from Romance On The Rim itself. ";
                List<string> warnings = SRLBrokenHooks.RomanceOnTheRim(a);
                pairs.Add(("wasn't found, so " + notRaised.TrimEnd(), warnings[0]));
                pairs.Add(("failed and is turned off, so from now on " + notRaised + "System.InvalidOperationException: " + SRLBrokenHooks.Thrown, warnings[1]));
            }
            if (wbr)
            {
                string starting = intimacy ? "only Intimacy's own rules keep asexual pawns from starting lovin'" : "asexual pawns can start lovin' in separate beds and groups";
                string partners = intimacy ? "only Intimacy's own rules leave sex-repulsed partners out" : "sex-repulsed partners can be chosen in separate beds and groups";
                List<string> warnings = SRLBrokenHooks.WayBetterRomance(a);
                pairs.Add(("wasn't found: SexualityUtility.IsAsexual (" + starting + "); SexualityUtility.SexRepulsed (" + partners + ").", warnings[0]));
                pairs.Add(("IsAsexual failed and is turned off, so from now on " + starting + ". System.InvalidOperationException: " + SRLBrokenHooks.Thrown, warnings[1]));
                pairs.Add(("SexRepulsed failed and is turned off, so from now on " + partners + ". System.InvalidOperationException: " + SRLBrokenHooks.Thrown, warnings[2]));
            }
            List<string> wrong = pairs.Where(x => !x.warning.Contains(x.expected)).Select(x => "expected '" + x.expected + "' in: " + x.warning.Split('\n')[0]).ToList();
            bool putBack = Hooks() == startupHooks;
            Outcome("broken-hook-warnings", wrong.Count == 0 && putBack,
                (wrong.Count == 0 ? pairs.Count + " warnings name the lovin' affected " + (intimacy ? "with" : "without") + " Intimacy: " + string.Join(" | ", pairs.Select(x => x.warning.Split('\n')[0])) : string.Join(" | ", wrong))
                + "; hooks put back=" + putBack);
        }

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string err in Errors().Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=reload tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
