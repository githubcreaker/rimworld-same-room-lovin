using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using static SRLTest.SRLRemovalShared;

namespace SRLTest
{
    // What the removal scenarios share: the room of lovers, the saves that removal and removal-prep make and the load
    // scenarios load, and the list of the lovers with the job each should have when loaded without this mod.
    // Loading a save runs off the main thread, as one of the game's asynchronous long events. LoadedGame() runs there
    // too, before the first tick, so it sees the pawns as loaded; but messages logged off the main thread reach
    // Log.Messages only when it is next read on the main thread, so both scenarios count the messages from loading in
    // the first GameComponentUpdate after it. Jobs are compared by loadID, as the game reuses ended Job objects.
    public static class SRLRemovalShared
    {
        public const string SaveName = "srltest-removal", PrepSaveName = "srltest-removal-prep";
        public static string ListPath(string saveName) => Path.Combine(GenFilePaths.SaveDataFolderPath, saveName + ".txt");
        public static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        public static string Describe(Pawn p) => p.LabelShort + "=" + p.CurJobDef?.defName + "/" + p.jobs?.curDriver?.GetType().Name;
        public static int Now => Find.TickManager.TicksGame;
        public static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        public static bool ModJob(Pawn p) => p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false;

        public static void SetGroupChance(int chance) => ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, chance);

        private static ThinkTreeDef Humanlike => DefDatabase<ThinkTreeDef>.GetNamed("Humanlike");

        // This mod's job giver as registered in the Humanlike think tree. A job the game takes from it records it, and
        // the save keeps its key, which loading without this mod can't find.
        public static ThinkNode LovinNode()
        {
            Type giver = ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary");
            return Humanlike.thinkRoot.ChildrenRecursive.FirstOrDefault(n => giver.IsInstanceOfType(n)) ?? throw new Exception("this mod's job giver isn't in the Humanlike think tree");
        }

        public static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            SetGroupChance(groupChance);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(LovinNode(), new object[] { pawn });
        }

        // Starts a job from this mod's job giver as the game would, with the giver and its think tree recorded.
        public static void StartLovin(Pawn pawn, Job job) => pawn.jobs.StartJob(job, JobCondition.InterruptForced, LovinNode(), thinkTree: Humanlike);

        // Whether a pawn's job came from this mod's job giver.
        public static bool FromLovinNode(Pawn p) => p.CurJob?.jobGiver != null && p.CurJob.jobGiver == LovinNode();

        // A line of the lover list: the pawn, the job it should have when loaded without this mod, and 1 if the job came
        // from this mod's job giver, so that loading logs a warning that the think node is missing.
        public static string ListLine(Pawn p, string job) => p.ThingID + " " + job + " " + (FromLovinNode(p) ? 1 : 0);

        // Whether the settings page shows "Prepare to remove this mod": only without the Harmony patch.
        public static bool PrepareShown() =>
            (bool)ModType("SameRoomLovin.SRL_Removal").GetProperty("Shown", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        // Whether the setting's checkbox is offered, for the given program state (Entry is the title screen). Restored at once.
        public static bool PrepareCanTurnOn(ProgramState state)
        {
            ProgramState was = Current.ProgramState;
            Current.ProgramState = state;
            try { return (bool)ModType("SameRoomLovin.SRL_Removal").GetProperty("CanTurnOn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null); }
            finally { Current.ProgramState = was; }
        }

        public static Mod SrlMod() => LoadedModManager.ModHandles.First(m => m.GetType().FullName == "SameRoomLovin.SRL_Mod");

        // The status line about Harmony from the hooks part of the diagnostic report, or why there is none.
        public static string HarmonyLine()
        {
            string[] hooks = ((IEnumerable<string>)ModType("SameRoomLovin.SRL_ModHooks").GetProperty("Status", BindingFlags.Public | BindingFlags.Static).GetValue(null)).ToArray();
            return hooks.FirstOrDefault(l => l.StartsWith("Harmony [brrainz.harmony]: ")) ?? "no Harmony line in " + string.Join(" | ", hooks);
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
            // Held on cooldown until the harness starts lovin' itself, so no lovin' gets in first.
            p.mindState.canLovinTick = Now + 1000000;
            return p;
        }

        // A walled, roofed room with a double bed and five single beds, and seven lovers lying down in them: a and b,
        // spouses, share the double bed; c and d are lovers in separate beds; e is the lover of f and g. Returns a to g.
        public static Pawn[] BuildRoom(out string description)
        {
            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 15, 6);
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
            List<Building_Bed> singles = Enumerable.Range(0, 5).Select(k => Spawn(ThingDefOf.Bed, 4 + 2 * k)).ToList();
            Pawn a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            Pawn b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            Pawn c = MakePawn(map, singles[0].Position, Gender.Male);
            Pawn d = MakePawn(map, singles[1].Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            Pawn e = MakePawn(map, singles[2].Position, Gender.Male);
            Pawn f = MakePawn(map, singles[3].Position, Gender.Female);
            Pawn g = MakePawn(map, singles[4].Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, g);
            Pawn[] pawns = { a, b, c, d, e, f, g };
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns.ToList());
            Building_Bed[] beds = new[] { doubleBed, doubleBed }.Concat(singles).ToArray();
            for (int k = 0; k < pawns.Length; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Length; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            description = "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " + " + d.LabelShort
                          + " (lovers) and " + e.LabelShort + " with lovers " + f.LabelShort + " and " + g.LabelShort + " in single beds. " + cleared;
            return pawns;
        }
    }

    // Hooks on the game's job saving for the removal scenario's checks of this mod's save patch, which do nothing unless
    // one of those checks has set them: what a pawn's job tracker holds just before the game's own code would save it,
    // and another pawn's jobs written while a pawn's job is being written.
    internal static class SRLSaveWatch
    {
        // While set, the game's own code is skipped for this job tracker, and what it would have seen is kept in Seen.
        public static Pawn_JobTracker SkipFor;
        public static string Seen;
        // While set, writing this job writes the jobs in Nested too, inside it.
        public static Job NestIn;
        public static Pawn_JobTracker Nested;
        private static bool installed;

        public static void Install()
        {
            if (installed) return;
            installed = true;
            Harmony harmony = new Harmony("srltest.removal");
            harmony.Patch(AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.ExposeData)),
                prefix: new HarmonyMethod(typeof(SRLSaveWatch), nameof(BeforeGameCode)) { priority = Priority.Last });
            harmony.Patch(AccessTools.Method(typeof(Job), nameof(Job.ExposeData)), postfix: new HarmonyMethod(typeof(SRLSaveWatch), nameof(AfterJob)));
        }

        // The last prefix, so it runs after this mod's, just before the game's own code.
        private static bool BeforeGameCode(Pawn_JobTracker __instance)
        {
            if (__instance != SkipFor) return true;
            Seen = __instance.curJob?.def?.defName + "/" + __instance.curDriver?.GetType().Name;
            return false;
        }

        private static void AfterJob(Job __instance)
        {
            if (__instance != NestIn || Scribe.mode != LoadSaveMode.Saving) return;
            NestIn = null;
            Nested.ExposeData();
        }
    }

    // Saving during lovin' with Harmony loaded, with diagnostic logging on. Lovers sharing a bed, a pair in separate beds
    // and a group of three are in lovin' when the game is saved. The save holds each pawn in this mod's lovin' as doing
    // the game's Wait job with its Wait driver, with this mod's def and driver in an extra entry, and names none of this
    // mod's jobs or drivers anywhere else; vanilla's lovin' in the shared bed is saved as usual. The live game is
    // untouched by saving: the same jobs and drivers go on. Two more checks of the save patch follow, in the same frame:
    // with no writer for the extra entry the job is saved as it is, not as a Wait job; and a lover's jobs saved while
    // another lover's job is being written leave the other saved as a Wait job, with both put back after. Loaded with
    // this mod, the jobs are put back with the same partners and run to the end. The save and a list of the lovers are
    // left for removal-load. `-srltest=removal`.
    public class SRLRemovalTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const int Calls = 40;

        private enum Stage { Start, Wait, Running, Saving, Continue, Loading, AfterLoad, Finishing, Done }

        // Static, as loading the saved game makes the component anew.
        private static Stage stage = Stage.Start;
        private static int stageTick, runErrorBaseline, quitFrame, loadedTick;
        private static bool anyFail, finished, quitRequested, loadLogPending;
        private static readonly List<string> outcomes = new List<string>();
        // a and b share a double bed; c and d are lovers in separate beds; e is the lover of f and g.
        private static readonly List<Pawn> pawns = new List<Pawn>();
        private static Pawn a, b, c, d, e, f, g;
        private static int[] pawnIds;
        private static readonly Dictionary<int, Before> before = new Dictionary<int, Before>();
        private static SRLLogMark loadMark;

        // A pawn's job as it was just before saving.
        private sealed class Before
        {
            public Job job;
            public string def;
            public JobDriver driver;
            public int loadID, expiry;
            public bool checkOverride, enemies;
            public TargetIndex scaling;
            public string partners, giver;
        }

        private readonly bool active;

        public SRLRemovalTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "removal" && !SRLTestPrereq.Skipped;
        }

        private static Pawn[] Lovers => new[] { a, b, c, d, e, f, g };
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || ModJob(p);
        private static Pawn FindPawn(int id) => Find.CurrentMap.mapPawns.AllPawns.FirstOrDefault(p => p.thingIDNumber == id);

        private static string Partners(Pawn p) =>
            string.Join("/", ((IReadOnlyList<Pawn>)ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("CurrentLovinPartners", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { p })).Select(x => x.thingIDNumber).OrderBy(x => x));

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
                    GameDataSaveLoader.SaveGame(SRLRemovalShared.SaveName);
                    CheckLiveState();
                    CheckSaveFormat();
                    CheckSaveWithoutWriter();
                    CheckNestedSave();
                    File.WriteAllLines(ListPath(SaveName), Lovers.Select(p => ListLine(p, ModJob(p) ? "Wait" : p.CurJobDef.defName)));
                    NextStage(Stage.Continue);
                }
                else if (stage == Stage.Loading)
                {
                    Log.Message(P + "loading '" + SRLRemovalShared.SaveName + "' with this mod");
                    loadMark = new SRLLogMark();
                    stage = Stage.AfterLoad;
                    GameDataSaveLoader.LoadGame(SRLRemovalShared.SaveName);
                }
                else if (stage != Stage.AfterLoad)
                {
                    if (loadLogPending) CheckLoadLog();
                    SRLTestSpeed.RunFast();
                }
            }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        // Runs once the save has loaded, with every pawn spawned and before the first tick.
        public override void LoadedGame()
        {
            if (!active || finished || stage != Stage.AfterLoad) return;
            try { CheckRestored(); }
            catch (Exception ex) { Finish("exception after loading: " + ex); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Saving || stage == Stage.Loading || stage == Stage.AfterLoad || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        private void Start()
        {
            ModContentPack srl = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "githubcreaker.sameroomlovin");
            if (srl == null) { Finish("this mod isn't loaded"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = SRLRemovalShared.Errors().Count;
            string harmonyLine = HarmonyLine();
            bool shown = PrepareShown();
            SRLSaveWatch.Install();
            Outcome("harmony-hook", harmonyLine.Contains("]: active") && !shown, harmonyLine + "; the setting \"Prepare to remove this mod\" is " + (shown ? "SHOWN" : "hidden") + " (expected hidden)");

            pawns.Clear();
            pawns.AddRange(BuildRoom(out string room));
            a = pawns[0]; b = pawns[1]; c = pawns[2]; d = pawns[3]; e = pawns[4]; f = pawns[5]; g = pawns[6];
            pawnIds = pawns.Select(p => p.thingIDNumber).ToArray();
            Log.Message(P + room);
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
                        foreach (Pawn p in Lovers) p.mindState.canLovinTick = -1;
                        Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 0)).FirstOrDefault(x => x != null);
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
                        SetGroupChance(5);
                        bool right = shared?.def == JobDefOf.Lovin && shared.targetA.Thing == a && separate?.def.defName == "SRL_Lovin_Standard" && separate.targetA.Thing == c
                                     && group?.def.defName == "SRL_Lovin_Group_Primary";
                        Outcome("jobs-given", right, "shared bed " + shared?.def.defName + ", separate beds " + separate?.def.defName + ", group " + group?.def.defName
                                                     + " (expected Lovin, SRL_Lovin_Standard, SRL_Lovin_Group_Primary)");
                        if (!right) { Finish("lovin' didn't start as expected"); return; }
                        StartLovin(b, shared);
                        StartLovin(d, separate);
                        StartLovin(e, group);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t < 30) return;
                    if (!Lovers.All(InLovin)) { Finish("lovin' not running before saving: " + string.Join(", ", Lovers.Select(SRLRemovalShared.Describe))); return; }
                    before.Clear();
                    foreach (Pawn p in Lovers)
                    {
                        Job job = p.CurJob;
                        before[p.thingIDNumber] = new Before
                        {
                            job = job, def = job.def.defName, driver = p.jobs.curDriver, loadID = job.loadID, expiry = job.expiryInterval, checkOverride = job.checkOverrideOnExpire,
                            enemies = job.expireRequiresEnemiesNearby, scaling = job.intervalScalingTarget, partners = ModJob(p) ? Partners(p) : "",
                            giver = job.jobGiver?.GetType().Name ?? "none"
                        };
                    }
                    Log.Message(P + "saving during lovin': " + string.Join(", ", Lovers.Select(SRLRemovalShared.Describe)));
                    SRLTestSpeed.Hold();
                    stage = Stage.Saving; // GameComponentUpdate saves, before any further tick
                    return;

                case Stage.Continue:
                    // Lovin' lasts at least 250 ticks: 90 after it started, every job is still going.
                    if (t < 60) return;
                    {
                        List<string> wrong = Lovers.Where(p => p.CurJob != before[p.thingIDNumber].job || p.CurJob.loadID != before[p.thingIDNumber].loadID
                                                               || p.jobs.curDriver != before[p.thingIDNumber].driver)
                            .Select(SRLRemovalShared.Describe).ToList();
                        Outcome("continues-after-save", wrong.Count == 0,
                            wrong.Count == 0 ? "60 ticks after saving, every lover still has the same job and driver" : "changed: " + string.Join(", ", wrong));
                    }
                    SRLTestSpeed.Hold();
                    stage = Stage.Loading;
                    return;

                case Stage.Finishing:
                    {
                        int since = Now - loadedTick;
                        List<Pawn> without = Lovers.Where(p => !(p.needs?.mood?.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.age <= since) ?? false)).ToList();
                        if (without.Count > 0 && t < 4000) return;
                        Outcome("finished-after-load", without.Count == 0,
                            without.Count == 0 ? "every lover got a lovin' memory after loading, " + t + " ticks in" : "no lovin' memory since loading for " + string.Join(", ", without.Select(SRLRemovalShared.Describe)));
                        int runErrors = SRLRemovalShared.Errors().Count - runErrorBaseline;
                        Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
                        Finish("all stages ran");
                    }
                    return;
            }
        }

        // Right after saving, in the same frame: the save swapped nothing for good.
        private void CheckLiveState()
        {
            List<string> wrong = new List<string>();
            foreach (Pawn p in Lovers)
            {
                Before was = before[p.thingIDNumber];
                Job job = p.CurJob;
                if (job != was.job || job.loadID != was.loadID || p.jobs.curDriver != was.driver || job.def.defName != was.def || job.expiryInterval != was.expiry || job.checkOverrideOnExpire != was.checkOverride
                    || job.expireRequiresEnemiesNearby != was.enemies || job.intervalScalingTarget != was.scaling)
                    wrong.Add(SRLRemovalShared.Describe(p) + " expiry " + job?.expiryInterval);
            }
            Outcome("live-state-unchanged", wrong.Count == 0,
                wrong.Count == 0 ? "after saving, every lover has the same job object, def, expiry and driver as before" : "changed by saving: " + string.Join(", ", wrong));
        }

        private void CheckSaveFormat()
        {
            string path = GenFilePaths.FilePathForSavedGame(SRLRemovalShared.SaveName);
            XmlDocument doc = new XmlDocument();
            doc.Load(path);
            List<string> problems = new List<string>(), seen = new List<string>();
            foreach (Pawn p in Lovers)
            {
                Before was = before[p.thingIDNumber];
                XmlNode jobs = doc.SelectSingleNode("//thing[id='" + p.ThingID + "']/jobs");
                if (jobs == null) { problems.Add(p.LabelShort + ": no saved jobs"); continue; }
                string curDef = jobs["curJob"]?["def"]?.InnerText, curExpiry = jobs["curJob"]?["expiryInterval"]?.InnerText;
                // A job from this mod's job giver keeps its key, as in a real game; the others have none.
                if ((jobs["curJob"]?["lastJobGiverKey"] != null) != (was.giver != "none"))
                    problems.Add(p.LabelShort + ": saved giver key " + (jobs["curJob"]?["lastJobGiverKey"]?.InnerText ?? "none") + " for a job from " + was.giver);
                string driverClass = jobs["curDriver"]?.Attributes?["Class"]?.Value;
                XmlNode entry = jobs["SameRoomLovin_job"];
                string saved = p.LabelShort + " " + curDef + "/" + driverClass + (entry != null ? " + " + entry["def"]?.InnerText + "/" + entry["driver"]?.Attributes?["Class"]?.Value : "");
                seen.Add(saved);
                if (was.def.StartsWith("SRL_Lovin"))
                {
                    string expectedDriver = "SameRoomLovin." + was.driver.GetType().Name;
                    if (curDef != "Wait" || driverClass != "JobDriver_Wait" || curExpiry != "15" || jobs["curDriver"]?["curToilIndex"]?.InnerText != "0"
                        || entry == null || entry["def"]?.InnerText != was.def || entry["driver"]?.Attributes?["Class"]?.Value != expectedDriver
                        || entry["expiryInterval"]?.InnerText != was.expiry.ToString())
                        problems.Add(saved + " (expected Wait/JobDriver_Wait, expiry 15, on toil 0 + " + was.def + "/" + expectedDriver + ", expiry " + was.expiry + ")");
                }
                else if (curDef != was.def || driverClass != "JobDriver_Lovin" || entry != null)
                    problems.Add(saved + " (expected vanilla's job saved as usual)");
            }
            // Without the extra entries, the save names none of this mod's jobs or drivers, only its empty world component.
            foreach (XmlNode n in doc.SelectNodes("//SameRoomLovin_job").Cast<XmlNode>().ToList()) n.ParentNode.RemoveChild(n);
            string rest = doc.OuterXml;
            int jobDefs = Regex.Matches(rest, "SRL_Lovin_").Count;
            List<string> classes = Regex.Matches(rest, "Class=\"SameRoomLovin\\.([A-Za-z_]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            if (jobDefs != 0 || classes.Count != 1 || classes[0] != "SRL_WorldComp")
                problems.Add("outside the extra entries: " + jobDefs + " mention(s) of this mod's job defs, classes " + string.Join(", ", classes) + " (expected none, and SRL_WorldComp once)");
            Outcome("save-format", problems.Count == 0,
                (problems.Count == 0 ? "saved " : "") + string.Join("; ", seen) + (problems.Count == 0 ? "; outside the extra entries only SRL_WorldComp names this mod" : " | " + string.Join(" | ", problems)));
        }

        // Whether pawn p's job, def, expiry and driver are as they were before saving.
        private static bool AsBefore(Pawn p)
        {
            Before was = before[p.thingIDNumber];
            Job job = p.CurJob;
            return job == was.job && job.loadID == was.loadID && job.def.defName == was.def && job.expiryInterval == was.expiry && p.jobs.curDriver == was.driver;
        }

        // The save patch when the game's saver is saving but has no writer, so the extra entry can't be written: the job
        // is left to be saved as it is. The game's own code is skipped, as it would log that the writer is missing; the
        // harness's last prefix records what it would have saved.
        private void CheckSaveWithoutWriter()
        {
            Pawn p = Lovers.First(ModJob);
            Before was = before[p.thingIDNumber];
            SRLSaveWatch.Seen = null;
            SRLSaveWatch.SkipFor = p.jobs;
            try
            {
                Scribe.mode = LoadSaveMode.Saving;
                p.jobs.ExposeData();
            }
            finally
            {
                SRLSaveWatch.SkipFor = null;
                Scribe.saver.ForceStop();
            }
            string expected = was.def + "/" + was.driver.GetType().Name;
            bool intact = AsBefore(p);
            Outcome("save-without-writer", SRLSaveWatch.Seen == expected && intact && Scribe.mode == LoadSaveMode.Inactive,
                "with no writer for the extra entry, the game's code would save " + p.LabelShort + "'s job as " + (SRLSaveWatch.Seen ?? "(nothing seen)") + " (expected " + expected
                + ", the job as it is)" + (intact ? ", and it is as before" : "; changed: " + SRLRemovalShared.Describe(p)));
        }

        // One lover's jobs written while another lover's job is being written, as another mod's saving code could: each
        // is saved as a Wait job with its own extra entry, and both are put back once written. The inner jobs are written
        // inside the outer job's node.
        private void CheckNestedSave()
        {
            Pawn[] mod = Lovers.Where(ModJob).ToArray();
            Pawn outer = mod[0], inner = mod[1];
            string xml;
            SRLSaveWatch.NestIn = outer.CurJob;
            SRLSaveWatch.Nested = inner.jobs;
            try { xml = Scribe.saver.DebugOutputFor(outer.jobs); }
            finally { SRLSaveWatch.NestIn = null; SRLSaveWatch.Nested = null; }
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(xml);
            XmlNode outerNode = doc.DocumentElement, innerNode = outerNode?["curJob"];
            string Saved(XmlNode n) => n?["curJob"]?["def"]?.InnerText + "/" + n?["curDriver"]?.Attributes?["Class"]?.Value + " + " + (n?["SameRoomLovin_job"]?["def"]?.InnerText ?? "no entry");
            string Want(Pawn p) => "Wait/JobDriver_Wait + " + before[p.thingIDNumber].def;
            string savedOuter = Saved(outerNode), savedInner = innerNode?["SameRoomLovin_job"] != null ? Saved(innerNode) : "nothing nested";
            bool intact = AsBefore(outer) && AsBefore(inner);
            Outcome("nested-save", savedOuter == Want(outer) && savedInner == Want(inner) && intact,
                outer.LabelShort + " saved as " + savedOuter + " (expected " + Want(outer) + "), " + inner.LabelShort + " inside it as " + savedInner + " (expected " + Want(inner) + ")"
                + (intact ? "; both are as before" : "; changed: " + SRLRemovalShared.Describe(outer) + ", " + SRLRemovalShared.Describe(inner)));
        }

        // Loaded with this mod, before the first tick: each job is put back as it was, with the same partners.
        private void CheckRestored()
        {
            List<Pawn> loaded = pawnIds.Select(FindPawn).ToList();
            if (loaded.Any(p => p == null)) { Finish("test pawns not found after loading"); return; }
            pawns.Clear();
            pawns.AddRange(loaded);
            a = loaded[0]; b = loaded[1]; c = loaded[2]; d = loaded[3]; e = loaded[4]; f = loaded[5]; g = loaded[6];
            List<string> wrong = new List<string>(), states = new List<string>();
            foreach (Pawn p in Lovers)
            {
                Before was = before[p.thingIDNumber];
                Job job = p.CurJob;
                string partners = ModJob(p) ? Partners(p) : "", giver = job?.jobGiver?.GetType().Name ?? "none";
                states.Add(SRLRemovalShared.Describe(p) + (partners != "" ? " with " + partners : "") + (giver != "none" ? " from " + giver : ""));
                if (job == null || giver != was.giver || job.def.defName != was.def || job.loadID != was.loadID || p.jobs.curDriver?.GetType() != was.driver.GetType() || job.expiryInterval != was.expiry
                    || job.checkOverrideOnExpire != was.checkOverride || job.expireRequiresEnemiesNearby != was.enemies || job.intervalScalingTarget != was.scaling || partners != was.partners)
                    wrong.Add(SRLRemovalShared.Describe(p) + " expiry " + job?.expiryInterval + " partners " + partners + " giver " + giver + " (expected " + was.def + ", partners " + was.partners + ", giver " + was.giver + ")");
            }
            Outcome("restored-after-load", wrong.Count == 0,
                wrong.Count == 0 ? "before the first tick, every lover's job is back as saved: " + string.Join(", ", states) : "not as saved: " + string.Join(", ", wrong));
            loadedTick = Now;
            loadLogPending = true;
            NextStage(Stage.Finishing);
        }

        // On the main thread, in the first frame after loading.
        private void CheckLoadLog()
        {
            loadLogPending = false;
            int putBackWarnings = loadMark.Count(m => m.text.Contains("couldn't be put back")), cleanups = loadMark.Count(m => m.text.Contains("Cleaning up invalid job state"));
            int loadMessages = loadMark.Since().Count;
            Outcome("load-log", putBackWarnings == 0 && cleanups == 0 && loadMessages > 0,
                putBackWarnings + " put-back warning(s), " + cleanups + " job cleanup(s) (expected 0 and 0), among " + loadMessages + " message(s) logged while loading");
        }

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string err in SRLRemovalShared.Errors().Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=removal tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }

    // The "Prepare to remove this mod" setting, without Harmony and with diagnostic logging on. The setting is shown,
    // and off when the game starts. Lovers in separate beds and a group of three are in this mod's lovin' when it is
    // turned on with the game paused: their lovin' ends within a few frames, before the next tick, with one diagnostic
    // line each. While it is on, this mod gives no lovin' job to lovers in separate beds or a group, even at a group
    // chance of 100%, and gives vanilla's job to lovers sharing a bed, whose lovin' runs to the end; over an in-game
    // hour, no lover starts this mod's lovin'. The save made then names none of this mod's jobs, and once the setting is
    // off, lovin' in separate beds starts again. The save and a list of the lovers are left for removal-prep-load.
    // Then (despawn-while-ending) lovin' in separate beds runs again, with one of the two last in the map's list of
    // spawned pawns, and the test's lovin'-finished callback takes the two lovers sharing a bed off the map when that
    // pawn's lovin' ends; the setting goes on, and the loop that ends this mod's lovin' carries on with the shorter list,
    // with no error.
    // `-srltest=removal-prep`.
    public class SRLRemovalPrepTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40, WatchTicks = 2500;
        private const string EndReason = "this mod is being prepared for removal";

        private enum Stage { Start, TitleScreen, Wait, Running, SaveOther, Ending, Watch, Saving, Off, DespawnWait, DespawnEnding, LoadingOther, AfterLoadOther, OtherCheck, Done }
        private const string OtherSaveName = "srltest-removal-prep-other";

        private static Stage stage = Stage.Start;
        private static int stageTick, runErrorBaseline, quitFrame, pausedAt, endFrames, loadedAt, otherFrames;
        private static bool onAfterLoad;
        private static int titleFrames, titleErrorBaseline;
        private static TitleScreenSettingsDialog titleDialog;
        // The loadID of each job in this mod's lovin' in the other save, by pawn.
        private static readonly Dictionary<int, int> otherJobs = new Dictionary<int, int>();
        private static bool anyFail, finished, quitRequested;
        private static readonly List<string> outcomes = new List<string>();
        // a and b share a double bed; c and d are lovers in separate beds; e is the lover of f and g.
        private static readonly List<Pawn> pawns = new List<Pawn>();
        private static Pawn a, b, c, d, e, f, g;
        private static readonly List<string> sawModJob = new List<string>();
        private static SRLLogMark endMark, watchMark;
        // The check with pawns taken off the map: the pawn whose lovin'-finished callback takes a and b off, whether it
        // ran, and the frames and errors since the setting went on.
        private static Pawn despawnFor;
        private static bool despawnRegistered, despawned;
        private static int despawnFrames, despawnErrorBaseline;

        private readonly bool active;

        public SRLRemovalPrepTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "removal-prep" && !SRLTestPrereq.Skipped;
        }

        // The pawns in this mod's lovin' when the setting is turned on.
        private static Pawn[] ModLovers => new[] { c, d, e, f, g };

        private static FieldInfo PrepareField =>
            ModType("SameRoomLovin.SRL_Settings").GetField("prepareRemoval", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("setting prepareRemoval not found");

        private static bool Preparing
        {
            get => (bool)PrepareField.GetValue(null);
            set => PrepareField.SetValue(null, value);
        }

        private static string WithReason(SRLLogMark mark) => mark.Since().LastOrDefault(m => m.text.Contains("in another bed, and " + EndReason))?.text ?? "(none)";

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
                else if (stage == Stage.TitleScreen) TitleScreenStep();
                else if (stage == Stage.SaveOther) SaveOtherThenTurnOn();
                else if (stage == Stage.Ending) Ending();
                else if (stage == Stage.DespawnEnding) DespawnEnding();
                else if (stage == Stage.Saving) Saving();
                else if (stage == Stage.LoadingOther)
                {
                    Log.Message(P + "loading '" + OtherSaveName + "' with the setting on");
                    stage = Stage.AfterLoadOther;
                    GameDataSaveLoader.LoadGame(OtherSaveName);
                }
                else if (stage == Stage.OtherCheck) CheckOther();
                else if (stage != Stage.Done && stage != Stage.AfterLoadOther) SRLTestSpeed.RunFast();
            }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || !(stage == Stage.Wait || stage == Stage.Running || stage == Stage.Watch || stage == Stage.Off || stage == Stage.DespawnWait)) return;
            try { Step(); }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        // The other save loaded, before the first tick: loading it turned the setting off.
        public override void LoadedGame()
        {
            if (!active || finished || stage != Stage.AfterLoadOther) return;
            try
            {
                onAfterLoad = Preparing;
                SRLTestSpeed.Hold();
                loadedAt = Now;
                otherFrames = 0;
                stage = Stage.OtherCheck;
            }
            catch (Exception ex) { Finish("exception after loading: " + ex); }
        }

        private void Start()
        {
            ModContentPack srl = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "githubcreaker.sameroomlovin");
            if (srl == null) { Finish("this mod isn't loaded"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = Errors().Count;
            string harmonyLine = HarmonyLine();
            ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            string report = Log.Messages.ToList().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"))?.text ?? "";
            string settingsLine = report.Split('\n').FirstOrDefault(l => l.StartsWith("  Settings: ")) ?? "(no settings line)";
            bool shown = PrepareShown(), on = Preparing;
            Outcome("setting-shown", harmonyLine.Contains("]: not loaded") && shown && !on && settingsLine.EndsWith(", prepare to remove this mod off"),
                harmonyLine + "; shown=" + shown + ", on=" + on + " (expected shown and off); report: " + settingsLine.Trim());
            titleFrames = 0;
            stage = Stage.TitleScreen; // GameComponentUpdate opens the settings page, drawn as at the title screen
        }

        // The settings page as drawn at the title screen: the program state is Entry while its contents are drawn, and
        // Playing again right after.
        // What the page drew, read from the game itself after each repaint. Checkboxes and radio buttons register a
        // mouseover region (MouseoverSounds.frameCalls) and labels don't; and every row measures its text with
        // Text.CalcHeight, which keeps the last text in Text.tmpTextGUIContent. Nothing in the window measures text
        // after the mod's own contents, so that is the last row's text.
        private sealed class DrawnPage
        {
            public int Repaints;
            public List<UnityEngine.Rect> Regions = new List<UnityEngine.Rect>();
            public string LastText = "(not drawn)";

            public string Describe() => Repaints + " repaint(s), " + Regions.Count + " clickable region(s), last row's text '" + LastText + "'";
        }

        private static readonly FieldInfo FrameCalls = typeof(Verse.Sound.MouseoverSounds).GetField("frameCalls", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("MouseoverSounds.frameCalls not found");
        private static readonly FieldInfo LastMeasured = typeof(Text).GetField("tmpTextGUIContent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Text.tmpTextGUIContent not found");

        // The settings page, drawn first as in a game and then, once AsTitleScreen is set, as at the title screen: the
        // program state is Entry only while its contents are drawn, and Playing again right after.
        private sealed class TitleScreenSettingsDialog : Dialog_ModSettings
        {
            public bool AsTitleScreen, StateRestored = true;
            public readonly DrawnPage InGame = new DrawnPage(), AtTitle = new DrawnPage();

            public TitleScreenSettingsDialog(Mod mod) : base(mod) { }

            public override void DoWindowContents(UnityEngine.Rect inRect)
            {
                System.Collections.IList calls = (System.Collections.IList)FrameCalls.GetValue(null);
                int before = calls.Count;
                bool repaint = UnityEngine.Event.current.type == UnityEngine.EventType.Repaint;
                ProgramState was = Current.ProgramState;
                if (AsTitleScreen) Current.ProgramState = ProgramState.Entry;
                try { base.DoWindowContents(inRect); }
                finally
                {
                    Current.ProgramState = was;
                    StateRestored &= Current.ProgramState == ProgramState.Playing;
                }
                if (!repaint) return;
                DrawnPage page = AsTitleScreen ? AtTitle : InGame;
                page.Repaints++;
                page.Regions.Clear();
                for (int i = before; i < calls.Count; i++)
                {
                    object call = calls[i];
                    page.Regions.Add((UnityEngine.Rect)call.GetType().GetField("rect").GetValue(call));
                }
                page.LastText = ((UnityEngine.GUIContent)LastMeasured.GetValue(null))?.text ?? "(none)";
            }
        }

        // With the setting left on from an earlier game, as it would be after going back to the title screen: the page
        // there offers no checkbox, only a line saying to load the game first. Drawn as in a game for the first 45
        // frames, then as at the title screen; the screenshot shows the title screen.
        private void TitleScreenStep()
        {
            titleFrames++;
            if (titleFrames == 1)
            {
                titleErrorBaseline = Errors().Count;
                Preparing = true;
                titleDialog = new TitleScreenSettingsDialog(SrlMod());
                Find.WindowStack.Add(titleDialog);
            }
            else if (titleFrames == 45)
            {
                titleDialog.AsTitleScreen = true;
            }
            else if (titleFrames == 90)
            {
                ScreenshotTaker.TakeNonSteamShot("srl-settings-title");
                Log.Message(P + "screenshot requested: " + GenFilePaths.ScreenshotFolderPath + "/srl-settings-title.png");
            }
            else if (titleFrames == 150)
            {
                bool open = Find.WindowStack.IsOpen(titleDialog);
                Find.WindowStack.TryRemove(titleDialog, doCloseSound: false);
                Preparing = false;
                int errors = Errors().Count - titleErrorBaseline;
                bool inGame = PrepareCanTurnOn(ProgramState.Playing), atTitle = PrepareCanTurnOn(ProgramState.Entry);
                string note = "SRL_PrepareRemoval_LoadGameFirst".Translate().Resolve().StripTags(), label = "SRL_PrepareRemoval".Translate().Resolve().StripTags();
                // The pages drawn: the same rows, except that the last is the checkbox in a game and the load-first line,
                // with no clickable control, at the title screen. The runner draws this scenario offscreen even with
                // --headless: a headless game draws no UI.
                DrawnPage game = titleDialog.InGame, title = titleDialog.AtTitle;
                bool sameAbove = game.Regions.Count == title.Regions.Count + 1 && title.Regions.SequenceEqual(game.Regions.Take(title.Regions.Count))
                    && title.Regions.All(r => r.y < game.Regions.Last().y);
                Outcome("title-screen", open && game.Repaints > 0 && title.Repaints > 0 && game.LastText == label && title.LastText == note && sameAbove
                        && titleDialog.StateRestored && errors == 0,
                    "page drawn in a game: " + game.Describe() + " (expected the checkbox '" + label + "' last); at the title screen: " + title.Describe()
                    + " (expected the load-first line last, and every clickable region but the in-game last one, which is the checkbox's): " + (sameAbove ? "so" : "NOT so")
                    + "; open " + open + ", program state restored " + titleDialog.StateRestored + ", errors while drawing " + errors);

                // The rule the page asks, without drawing it: SRL_Removal.CanTurnOn in each program state, and the
                // load-first line's text.
                Outcome("title-screen-eligibility", inGame && !atTitle && note.StartsWith("Prepare to remove this mod - "),
                    "setting can be turned on in a game " + inGame + " (expected true), at the title screen " + atTitle + " (expected false); load-first line '" + note + "'");
            }
            else if (titleFrames > 150) BuildRoomAndWait();
        }

        private void BuildRoomAndWait()
        {
            pawns.Clear();
            pawns.AddRange(BuildRoom(out string room));
            a = pawns[0]; b = pawns[1]; c = pawns[2]; d = pawns[3]; e = pawns[4]; f = pawns[5]; g = pawns[6];
            Log.Message(P + room);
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
                        // a and b stay on cooldown until the setting is on (Ending): their lovin' isn't started here, so
                        // they could start it themselves, and would then get no job when asked there.
                        foreach (Pawn p in ModLovers) p.mindState.canLovinTick = -1;
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
                        SetGroupChance(5);
                        bool right = separate?.def.defName == "SRL_Lovin_Standard" && separate.targetA.Thing == c && group?.def.defName == "SRL_Lovin_Group_Primary";
                        Outcome("jobs-given", right, "with the setting off, separate beds " + separate?.def.defName + ", group " + group?.def.defName
                                                     + " (expected SRL_Lovin_Standard, SRL_Lovin_Group_Primary)");
                        if (!right) { Finish("lovin' didn't start as expected"); return; }
                        StartLovin(d, separate);
                        StartLovin(e, group);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t < 30) return;
                    if (!ModLovers.All(ModJob)) { Finish("this mod's lovin' not running: " + string.Join(", ", ModLovers.Select(Describe))); return; }
                    SRLTestSpeed.Hold();
                    stage = Stage.SaveOther; // GameComponentUpdate saves another colony's game, then turns the setting on
                    return;

                case Stage.Watch:
                    foreach (Pawn p in pawns)
                        if (ModJob(p) && sawModJob.Count < 10) sawModJob.Add(Describe(p) + " at tick " + Now);
                    {
                        int since = Now - pausedAt;
                        bool sharedDone = new[] { a, b }.All(p => p.needs?.mood?.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.age <= since) ?? false);
                        if (t < WatchTicks || (!sharedDone && t < 4000)) return;
                        int checks = watchMark.Count(m => m.text.StartsWith(D + "Room check: ")), starts = watchMark.Count(m => m.text.StartsWith(D) && m.text.Contains(" starts no lovin'"));
                        Outcome("no-lovin-while-on", sawModJob.Count == 0,
                            (sawModJob.Count == 0 ? "over " + t + " ticks with the setting on, no lover was in this mod's lovin'" : "this mod's lovin' while on: " + string.Join(", ", sawModJob))
                            + "; logged " + checks + " room check(s) that changed and " + starts + " job giver call(s) that started no lovin'");
                        Outcome("shared-bed-lovin", sharedDone, sharedDone ? a.LabelShort + " and " + b.LabelShort + " got vanilla's lovin' in their shared bed with the setting on"
                                                                           : "no lovin' memory for " + string.Join(", ", new[] { a, b }.Select(Describe)));
                    }
                    SRLTestSpeed.Hold();
                    stage = Stage.Saving;
                    return;

                case Stage.Off:
                    if (t < 30) return;
                    if (t == 30)
                        foreach (Pawn p in new[] { c, d })
                            if (p.CurrentBed() == null && p.ownership.OwnedBed != null) p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, p.ownership.OwnedBed), JobCondition.InterruptForced);
                    if ((c.CurrentBed() == null || d.CurrentBed() == null) && t < 600) return;
                    {
                        c.mindState.canLovinTick = -1;
                        d.mindState.canLovinTick = -1;
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
                        SetGroupChance(5);
                        Outcome("lovin-after-turning-off", separate?.def.defName == "SRL_Lovin_Standard" && separate.targetA.Thing == c,
                            "with the setting off again, " + d.LabelShort + " in bed=" + (d.CurrentBed() != null) + " with " + c.LabelShort + " in bed=" + (c.CurrentBed() != null)
                            + " gets " + (separate?.def.defName ?? "no job") + " (expected SRL_Lovin_Standard)");
                        if (separate == null)
                        {
                            Outcome("despawn-while-ending", false, "no lovin' in separate beds to end");
                            ThenLoadOther();
                            return;
                        }
                        StartLovin(d, separate);
                    }
                    NextStage(Stage.DespawnWait);
                    return;

                case Stage.DespawnWait:
                    if (t < 30) return;
                    if (!ModJob(c) || !ModJob(d))
                    {
                        Outcome("despawn-while-ending", false, "this mod's lovin' in separate beds isn't running: " + Describe(c) + ", " + Describe(d));
                        ThenLoadOther();
                        return;
                    }
                    {
                        // d last in the map's list of spawned pawns, as a pawn spawned last would be; a and b come before it.
                        FieldInfo spawnedField = typeof(MapPawns).GetField("pawnsSpawned", BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new Exception("MapPawns.pawnsSpawned not found");
                        List<Pawn> spawned = (List<Pawn>)spawnedField.GetValue(Find.CurrentMap.mapPawns);
                        spawned.Remove(d);
                        spawned.Add(d);
                        if (!despawnRegistered)
                        {
                            ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("AddLovinFinished", BindingFlags.Public | BindingFlags.Static)
                                .Invoke(null, new object[] { "srltest.removalprep", new Action<Pawn, IReadOnlyList<Pawn>>(DespawnSharedBed) });
                            despawnRegistered = true;
                        }
                        despawnFor = d;
                        despawned = false;
                        despawnFrames = 0;
                        despawnErrorBaseline = Errors().Count;
                        Preparing = true;
                    }
                    SRLTestSpeed.Hold();
                    stage = Stage.DespawnEnding; // checked frame by frame
                    return;
            }
        }

        // The test's lovin'-finished callback: when d's lovin' ends, a and b, both before d in the map's list of spawned
        // pawns, are taken off the map, as another mod's callback could do.
        private static void DespawnSharedBed(Pawn pawn, IReadOnlyList<Pawn> partners)
        {
            if (pawn != despawnFor) return;
            despawnFor = null;
            foreach (Pawn p in new[] { a, b })
                if (p.Spawned) p.DeSpawn();
            despawned = true;
        }

        // A few frames after the setting went on with d last in the list: the loop that ends this mod's lovin' met the
        // shorter list with no error, and ended both lovers' lovin'.
        private void DespawnEnding()
        {
            if (++despawnFrames < 3) return;
            List<string> errors = Errors().Skip(despawnErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
            Outcome("despawn-while-ending", despawned && !a.Spawned && !b.Spawned && !ModJob(c) && !ModJob(d) && errors.Count == 0,
                "with " + d.LabelShort + " last in the map's list, the callback despawned " + a.LabelShort + " and " + b.LabelShort + " as its lovin' ended: " + despawned
                + " (spawned now: " + a.Spawned + ", " + b.Spawned + "); " + Describe(c) + ", " + Describe(d) + " (expected neither in this mod's lovin'); " + errors.Count
                + " error(s) since the setting went on (0 expected)" + (errors.Count > 0 ? ": " + errors[0] : ""));
            // Excused from the run's no-errors check, which this check already reports.
            runErrorBaseline += errors.Count;
            ThenLoadOther();
        }

        // On again, for a game saved during this mod's lovin' as another colony: loading it turns the setting off.
        private static void ThenLoadOther()
        {
            Preparing = true;
            SRLTestSpeed.Hold();
            stage = Stage.LoadingOther;
        }

        // Paused, during lovin': a save made now stands for another colony, then the setting goes on.
        private void SaveOtherThenTurnOn()
        {
            GameDataSaveLoader.SaveGame(OtherSaveName);
            otherJobs.Clear();
            foreach (Pawn p in ModLovers) otherJobs[p.thingIDNumber] = p.CurJob.loadID;
            Log.Message(P + "saved '" + OtherSaveName + "'; turning the setting on, paused, during lovin': " + string.Join(", ", ModLovers.Select(Describe)));
            pausedAt = Now;
            endFrames = 0;
            endMark = new SRLLogMark();
            Preparing = true;
            stage = Stage.Ending; // checked frame by frame, with the game paused
        }

        // A few frames after loading the other save, still paused: its lovin' goes on.
        private void CheckOther()
        {
            if (++otherFrames < 3) return;
            bool paused = Find.TickManager.Paused && Now == loadedAt, on = Preparing;
            List<string> wrong = new List<string>(), states = new List<string>();
            foreach (KeyValuePair<int, int> kv in otherJobs)
            {
                Pawn p = Find.CurrentMap.mapPawns.AllPawns.FirstOrDefault(x => x.thingIDNumber == kv.Key);
                if (p == null) { wrong.Add(kv.Key + " not found"); continue; }
                states.Add(Describe(p));
                if (!ModJob(p) || p.CurJob.loadID != kv.Value) wrong.Add(Describe(p) + " (expected the same lovin' job as saved)");
            }
            Outcome("off-after-loading-another-save", !onAfterLoad && !on && paused && wrong.Count == 0 && states.Count == 5,
                "on before loading; after loading it is " + (onAfterLoad ? "ON" : "off") + ", and " + otherFrames + " frames later, paused (" + (paused ? "no tick since" : "TICKS RAN") + "), "
                + (wrong.Count == 0 ? "the other save's lovin' goes on: " + string.Join(", ", states) : "ended: " + string.Join(", ", wrong)));
            int runErrors = Errors().Count - runErrorBaseline;
            Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
            Finish("all stages ran");
        }

        // Paused, a few frames after the setting was turned on: no tick has run since.
        private void Ending()
        {
            if (++endFrames < 3) return;
            bool paused = Find.TickManager.Paused && Now == pausedAt;
            List<string> still = ModLovers.Where(ModJob).Select(Describe).ToList();
            Outcome("lovin-ended-while-paused", paused && still.Count == 0,
                (still.Count == 0 ? endFrames + " frames after turning it on, paused (" + (paused ? "no tick since" : "TICKS RAN") + "), no lover is in this mod's lovin': " + string.Join(", ", ModLovers.Select(Describe))
                    : "still in this mod's lovin': " + string.Join(", ", still)));
            int ended = endMark.Count(m => m.text.StartsWith(D) && m.text.Contains(") ends: " + EndReason + "."));
            Outcome("end-messages", ended == 5, ended + " diagnostic line(s) that lovin' ends as " + EndReason + " (expected 5, one per pawn)");

            // While it is on: no job for lovers in separate beds or a group, even at a group chance of 100%, and
            // vanilla's job for lovers sharing a bed.
            foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
            List<Job> separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).Where(x => x != null).ToList();
            List<Job> group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).Concat(Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(f, 100))).Where(x => x != null).ToList();
            Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 100)).FirstOrDefault(x => x != null);
            SetGroupChance(5);
            // The think node's hourly room check, which logs why each lover is ruled out, run for d now.
            Type node = ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour");
            float mtb = (float)node.GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Activator.CreateInstance(node), new object[] { d });
            string reason = WithReason(endMark);
            Outcome("jobs-while-preparing", separate.Count == 0 && group.Count == 0 && shared?.def == JobDefOf.Lovin && shared.targetA.Thing == a && mtb < 0f && reason != "(none)",
                "separate beds " + separate.Count + " job(s), group " + group.Count + " job(s) (expected 0 and 0), shared bed " + (shared?.def.defName ?? "no job") + " (expected Lovin); "
                + d.LabelShort + "'s room check gives a mean time of " + mtb + " hours (expected -1, no lover) and logged: " + reason);
            if (shared != null) StartLovin(b, shared);
            watchMark = new SRLLogMark();
            NextStage(Stage.Watch);
        }

        private void Saving()
        {
            GameDataSaveLoader.SaveGame(PrepSaveName);
            string xml = File.ReadAllText(GenFilePaths.FilePathForSavedGame(PrepSaveName));
            int entries = Regex.Matches(xml, "SameRoomLovin_job").Count, jobDefs = Regex.Matches(xml, "SRL_Lovin_").Count;
            List<string> classes = Regex.Matches(xml, "Class=\"SameRoomLovin\\.([A-Za-z_]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Outcome("save-format", entries == 0 && jobDefs == 0 && classes.Count == 1 && classes[0] == "SRL_WorldComp",
                "saved with the setting on: " + string.Join(", ", pawns.Select(Describe)) + "; " + entries + " extra job entries, " + jobDefs + " mention(s) of this mod's job defs (expected 0 and 0), classes "
                + string.Join(", ", classes) + " (expected SRL_WorldComp once)");
            File.WriteAllLines(ListPath(PrepSaveName), pawns.Select(p => ListLine(p, p.CurJobDef?.defName ?? "none")));
            Preparing = false;
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Now + 1000000;
            NextStage(Stage.Off);
        }

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            Preparing = false;
            if (reason != "all stages ran") anyFail = true;
            foreach (string err in Errors().Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=removal-prep tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }

    // Loading the save of the removal or removal-prep scenario without this mod (and without Harmony): from a quick-test
    // game, the harness loads it. The only errors are the game's two about this mod's empty world component, and the
    // game cleans up no job. Every lover is spawned and in the colonist bar, doing the job it was saved with; those that
    // were in this mod's lovin' with Harmony are doing the Wait job, which ends on its own. Drafting works, and a new
    // save names nothing of this mod's. `-srltest=removal-load` and `-srltest=removal-prep-load`.
    public class SRLRemovalLoadTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string ResaveName = "srltest-removal-resaved";

        private enum Stage { Start, Loading, AfterLoad, Settle, Resave, Done }

        private static Stage stage = Stage.Start;
        private static int stageTick, runErrorBaseline, quitFrame;
        private static bool anyFail, finished, quitRequested, loadLogPending;
        private static string scenarioName, saveName;
        private static readonly List<string> outcomes = new List<string>();
        // Each lover's ThingID, and the job it should have when loaded without this mod.
        private static readonly List<(string id, string job, bool fromGiver)> expected = new List<(string, string, bool)>();
        // The loadID of the Wait job each former lover was loaded with.
        private static readonly Dictionary<string, int> waitJobIds = new Dictionary<string, int>();
        private static readonly List<Pawn> lovers = new List<Pawn>();
        private static SRLLogMark loadMark;

        private readonly bool active;

        public SRLRemovalLoadTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && (scenario == "removal-load" || scenario == "removal-prep-load") && !SRLTestPrereq.Skipped;
            if (!active) return;
            scenarioName = scenario;
            saveName = scenario == "removal-load" ? SaveName : PrepSaveName;
        }

        // The game's two errors about the world component, which it can't make without this mod and leaves out.
        private static bool WorldCompError(LogMessage m) =>
            m.text.StartsWith("Could not find class SameRoomLovin.SRL_WorldComp ")
            || m.text.StartsWith("SaveableFromNode exception: System.ArgumentException: Can't load abstract class RimWorld.Planet.WorldComponent");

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
                else if (stage == Stage.Loading)
                {
                    Log.Message(P + "loading '" + saveName + "' without this mod");
                    loadMark = new SRLLogMark();
                    stage = Stage.AfterLoad;
                    GameDataSaveLoader.LoadGame(saveName);
                }
                else if (stage == Stage.Resave) Resave();
                else if (stage == Stage.Settle)
                {
                    if (loadLogPending) CheckLoadLog();
                    SRLTestSpeed.RunFast();
                }
            }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        public override void LoadedGame()
        {
            if (!active || finished || stage != Stage.AfterLoad) return;
            try { CheckAsLoaded(); }
            catch (Exception ex) { Finish("exception after loading: " + ex); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage != Stage.Settle) return;
            try { Settle(); }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        private void Start()
        {
            bool modLoaded = LoadedModManager.RunningModsListForReading.Any(m => m.PackageId == "githubcreaker.sameroomlovin")
                             || GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_JobSaving") != null;
            Outcome("mod-not-loaded", !modLoaded, modLoaded ? "this mod is loaded" : "this mod isn't loaded; Harmony " + (GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony") != null ? "is" : "isn't"));
            if (modLoaded) { Finish("this mod is loaded"); return; }
            if (!File.Exists(ListPath(saveName)) || !File.Exists(GenFilePaths.FilePathForSavedGame(saveName)))
            {
                Finish("no save '" + saveName + "' or its lover list in " + GenFilePaths.SaveDataFolderPath);
                return;
            }
            expected.Clear();
            foreach (string line in File.ReadAllLines(ListPath(saveName)).Where(l => l.Trim() != ""))
            {
                string[] parts = line.Split(' ');
                expected.Add((parts[0], parts[1], parts.Length > 2 && parts[2] == "1"));
            }
            Log.Message(P + "lovers in the save: " + string.Join(", ", expected.Select(x => x.id + " " + x.job + (x.fromGiver ? " (from this mod's job giver)" : ""))));
            runErrorBaseline = SRLRemovalShared.Errors().Count;
            stage = Stage.Loading;
        }

        // On the main thread, in the first frame after loading.
        private void CheckLoadLog()
        {
            loadLogPending = false;
            List<LogMessage> loadErrors = SRLRemovalShared.Errors().Skip(runErrorBaseline).ToList();
            int worldComp = loadErrors.Count(WorldCompError);
            List<string> other = loadErrors.Where(m => !WorldCompError(m)).Select(m => m.text.Split('\n')[0]).ToList();
            int cleanups = loadMark.Count(m => m.text.Contains("Cleaning up invalid job state"));
            // One warning for each job from this mod's job giver, whose think node is gone.
            int thinkNodes = loadMark.Count(m => m.type == LogMessageType.Warning && m.text.StartsWith("Could not find think node with key ")), fromGiver = expected.Count(x => x.fromGiver);
            Outcome("load-errors", worldComp == 2 && other.Count == 0 && cleanups == 0 && thinkNodes == fromGiver,
                worldComp + " error(s) about this mod's world component (expected 2), " + other.Count + " other error(s), " + cleanups + " job cleanup(s) (expected 0), "
                + thinkNodes + " missing think node warning(s) (expected " + fromGiver + ", one per job from this mod's job giver)" + (other.Count > 0 ? ": " + string.Join(" | ", other.Take(3)) : ""));
        }

        // Loaded without this mod, before the first tick.
        private void CheckAsLoaded()
        {
            Map map = Find.CurrentMap;
            lovers.Clear();
            waitJobIds.Clear();
            List<string> wrong = new List<string>(), states = new List<string>();
            foreach ((string id, string job, bool _) in expected)
            {
                Pawn p = map.listerThings.ThingsInGroup(ThingRequestGroup.Pawn).OfType<Pawn>().FirstOrDefault(x => x.ThingID == id);
                if (p == null) { wrong.Add(id + " not on the map"); continue; }
                lovers.Add(p);
                states.Add(SRLRemovalShared.Describe(p));
                bool listed = p.Spawned && map.mapPawns.AllPawnsSpawned.Contains(p) && map.mapPawns.FreeColonists.Contains(p);
                bool right = job == "Wait" ? p.CurJobDef == JobDefOf.Wait && p.jobs.curDriver is JobDriver_Wait && p.CurJob.expiryInterval == 15
                    : (p.CurJobDef?.defName ?? "none") == job && (job == "none" || p.jobs.curDriver != null);
                if (!listed || !right) wrong.Add(SRLRemovalShared.Describe(p) + (listed ? "" : " NOT LISTED AS A SPAWNED COLONIST") + " (expected " + job + ")");
                if (job == "Wait" && p.CurJob != null) waitJobIds[id] = p.CurJob.loadID;
            }
            Outcome("pawns-as-loaded", wrong.Count == 0 && lovers.Count == expected.Count,
                wrong.Count == 0 ? "before the first tick, every lover is a spawned colonist, doing " + string.Join(", ", states) : string.Join(", ", wrong));
            loadLogPending = true;
            NextStage(Stage.Settle);
        }

        private void Settle()
        {
            if (Now - stageTick < 120) return;
            List<string> stillWaiting = lovers.Where(p => waitJobIds.TryGetValue(p.ThingID, out int waitId) && (p.CurJob == null || p.CurJob.loadID == waitId))
                .Select(SRLRemovalShared.Describe).ToList();
            Outcome("wait-ended", stillWaiting.Count == 0,
                stillWaiting.Count > 0 ? "still on the saved Wait job: " + string.Join(", ", stillWaiting)
                : (waitJobIds.Count == 0 ? "no lover was saved on a Wait job; 120 ticks after loading: " : "120 ticks after loading, every former lover has moved on: ")
                  + string.Join(", ", lovers.Select(SRLRemovalShared.Describe)));
            int errorsBefore = SRLRemovalShared.Errors().Count;
            List<string> drafting = new List<string>();
            foreach (Pawn p in lovers)
            {
                try
                {
                    p.drafter.Drafted = true;
                    bool drafted = p.Drafted;
                    p.drafter.Drafted = false;
                    if (!drafted || p.Drafted) drafting.Add(p.LabelShort + " drafted=" + drafted + " after undrafting=" + p.Drafted);
                }
                catch (Exception ex) { drafting.Add(p.LabelShort + " threw " + ex.GetType().Name + ": " + ex.Message); }
            }
            int draftErrors = SRLRemovalShared.Errors().Count - errorsBefore;
            Outcome("drafting", drafting.Count == 0 && draftErrors == 0,
                drafting.Count == 0 && draftErrors == 0 ? "every lover drafts and undrafts without errors" : string.Join(", ", drafting) + "; " + draftErrors + " error(s)");
            SRLTestSpeed.Hold();
            stage = Stage.Resave;
        }

        private void Resave()
        {
            GameDataSaveLoader.SaveGame(ResaveName);
            string xml = File.ReadAllText(GenFilePaths.FilePathForSavedGame(ResaveName));
            int mentions = Regex.Matches(xml, "SameRoomLovin").Count, jobDefs = Regex.Matches(xml, "SRL_Lovin_").Count;
            Outcome("resave-clean", mentions == 0 && jobDefs == 0, "saved again without this mod: " + mentions + " mention(s) of SameRoomLovin, " + jobDefs + " of its job defs (expected 0 and 0)");
            List<string> other = SRLRemovalShared.Errors().Skip(runErrorBaseline).Where(m => !WorldCompError(m)).Select(m => m.text.Split('\n')[0]).ToList();
            Outcome("no-other-errors", other.Count == 0, other.Count + " error(s) in the run other than the two about the world component" + (other.Count > 0 ? ": " + string.Join(" | ", other.Take(3)) : ""));
            Finish("all stages ran");
        }

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string err in SRLRemovalShared.Errors().Skip(runErrorBaseline).Where(m => !WorldCompError(m)).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=" + scenarioName + " tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
