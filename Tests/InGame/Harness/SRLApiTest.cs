using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Registers with SameRoomLovinAPI the way another mod would: by reflection, with no reference to this mod's
    // assembly, from a [StaticConstructorOnStartup] class. Only `-srltest=api` registers anything.
    [StaticConstructorOnStartup]
    public static class ApiTestRegistration
    {
        public const string Owner = "srltest.api";
        public const string BrokenOwner = "srltest.api.broken";
        // Asked straight after BrokenOwner (the next name), so its callbacks show that the ones after a callback that
        // throws still run in the same call.
        public const string LaterOwner = "srltest.api.later";
        // Two loaded mods: the harness, and a test mod with no content that loads after it (TestMods/SRLApiOther). Both
        // are asked before the owners above, which aren't loaded mods, and in load order: the harness first, though it
        // registers last and its package ID sorts after the other's.
        public const string LoadedOwner = "srltest.harness";
        public const string OtherOwner = "srltest.apiother";
        public const string StartReason = "blocked by the test's start check";
        public const string PartnerReason = "blocked by the test's partner check";

        public static readonly HashSet<Pawn> blockedStarters = new HashSet<Pawn>();
        public static readonly HashSet<Pawn> blockedPartners = new HashSet<Pawn>();
        public static readonly HashSet<Pawn> takePregnancyOf = new HashSet<Pawn>();
        public static readonly HashSet<Pawn> otherTakesPregnancyOf = new HashSet<Pawn>();
        public static readonly Dictionary<Pawn, int> startCalls = new Dictionary<Pawn, int>();
        public static readonly List<(Pawn pawn, Pawn partner)> partnerCalls = new List<(Pawn, Pawn)>();
        public static readonly List<(Pawn pawn, List<Pawn> partners)> finishedCalls = new List<(Pawn, List<Pawn>)>();
        public static readonly List<(Pawn pawn, Pawn partner, bool taken)> pregnancyCalls = new List<(Pawn, Pawn, bool)>();
        public static readonly List<(Pawn pawn, Pawn partner, bool taken)> otherPregnancyCalls = new List<(Pawn, Pawn, bool)>();
        public static readonly List<string> callOrder = new List<string>();
        // Every call to the test's callbacks, in order, by kind: who was asked, for which pawn and partner.
        public static readonly List<(string kind, string owner, Pawn pawn, Pawn partner)> trace = new List<(string, string, Pawn, Pawn)>();
        // How often each of BrokenOwner's callbacks was called, by kind.
        public static readonly Dictionary<string, int> brokenCalls = new Dictionary<string, int>();
        public static readonly string result;

        static ApiTestRegistration()
        {
            if (GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "api")
            {
                result = Register();
            }
        }

        public static Type Api => GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SameRoomLovinAPI");

        public static void Call(string method, string owner, Delegate callback)
        {
            Api.GetMethod(method, BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { owner, callback });
        }

        private static string Register()
        {
            if (Api == null) return "SameRoomLovin.SameRoomLovinAPI not found";
            try
            {
                Func<Pawn, string> start = StartCheck;
                Call("AddStartCheck", Owner, start);
                Call("AddStartCheck", Owner, start); // the same again: ignored
                Call("AddPartnerCheck", Owner, new Func<Pawn, Pawn, string>(PartnerCheck));
                Call("AddLovinFinished", Owner, new Action<Pawn, IReadOnlyList<Pawn>>(Finished));
                Call("AddPregnancyHandler", Owner, new Func<Pawn, Pawn, bool>(Pregnancy));
                // One of each kind that throws, each asked after srltest.api's (by name, as neither is a loaded mod).
                Call("AddStartCheck", BrokenOwner, new Func<Pawn, string>(BrokenStart));
                Call("AddPartnerCheck", BrokenOwner, new Func<Pawn, Pawn, string>(BrokenPartner));
                Call("AddLovinFinished", BrokenOwner, new Action<Pawn, IReadOnlyList<Pawn>>(BrokenFinished));
                Call("AddPregnancyHandler", BrokenOwner, new Func<Pawn, Pawn, bool>(BrokenPregnancy));
                // One of each kind that does nothing, asked after the broken ones.
                Call("AddStartCheck", LaterOwner, new Func<Pawn, string>(LaterStart));
                Call("AddPartnerCheck", LaterOwner, new Func<Pawn, Pawn, string>(LaterPartner));
                Call("AddLovinFinished", LaterOwner, new Action<Pawn, IReadOnlyList<Pawn>>(LaterFinished));
                Call("AddPregnancyHandler", LaterOwner, new Func<Pawn, Pawn, bool>(LaterPregnancy));
                Call("AddStartCheck", OtherOwner, new Func<Pawn, string>(OtherModCheck));
                Call("AddPregnancyHandler", OtherOwner, new Func<Pawn, Pawn, bool>(OtherPregnancy));
                Call("AddStartCheck", LoadedOwner, new Func<Pawn, string>(LoadedModCheck));
                return "registered";
            }
            catch (Exception e)
            {
                return "registration failed: " + e;
            }
        }

        public const string StartKind = "start check", PartnerKind = "partner check", FinishedKind = "lovin'-finished callback", PregnancyKind = "pregnancy handler";

        private static void Trace(string kind, string owner, Pawn pawn, Pawn partner = null) => trace.Add((kind, owner, pawn, partner));

        private static string StartCheck(Pawn pawn)
        {
            startCalls[pawn] = startCalls.TryGetValue(pawn, 0) + 1;
            callOrder.Add(Owner);
            Trace(StartKind, Owner, pawn);
            return blockedStarters.Contains(pawn) ? StartReason : null;
        }

        private static string LoadedModCheck(Pawn pawn)
        {
            callOrder.Add(LoadedOwner);
            Trace(StartKind, LoadedOwner, pawn);
            return null;
        }

        private static string OtherModCheck(Pawn pawn)
        {
            callOrder.Add(OtherOwner);
            Trace(StartKind, OtherOwner, pawn);
            return null;
        }

        private static string PartnerCheck(Pawn pawn, Pawn partner)
        {
            partnerCalls.Add((pawn, partner));
            Trace(PartnerKind, Owner, pawn, partner);
            return blockedPartners.Contains(partner) ? PartnerReason : null;
        }

        private static void Finished(Pawn pawn, IReadOnlyList<Pawn> partners)
        {
            finishedCalls.Add((pawn, partners.ToList()));
            Trace(FinishedKind, Owner, pawn);
        }

        private static bool Pregnancy(Pawn pawn, Pawn partner)
        {
            bool take = takePregnancyOf.Contains(pawn) && takePregnancyOf.Contains(partner);
            pregnancyCalls.Add((pawn, partner, take));
            Trace(PregnancyKind, Owner, pawn, partner);
            return take;
        }

        // A second pregnancy handler, from a loaded mod, so asked before srltest.api's.
        private static bool OtherPregnancy(Pawn pawn, Pawn partner)
        {
            bool take = otherTakesPregnancyOf.Contains(pawn) && otherTakesPregnancyOf.Contains(partner);
            otherPregnancyCalls.Add((pawn, partner, take));
            Trace(PregnancyKind, OtherOwner, pawn, partner);
            return take;
        }

        private static Exception Broken(string kind, Pawn pawn, Pawn partner = null)
        {
            brokenCalls[kind] = brokenCalls.TryGetValue(kind, 0) + 1;
            Trace(kind, BrokenOwner, pawn, partner);
            return new InvalidOperationException("the test's broken " + kind);
        }

        private static string BrokenStart(Pawn pawn) => throw Broken(StartKind, pawn);
        private static string BrokenPartner(Pawn pawn, Pawn partner) => throw Broken(PartnerKind, pawn, partner);
        private static void BrokenFinished(Pawn pawn, IReadOnlyList<Pawn> partners) => throw Broken(FinishedKind, pawn);
        private static bool BrokenPregnancy(Pawn pawn, Pawn partner) => throw Broken(PregnancyKind, pawn, partner);

        private static string LaterStart(Pawn pawn)
        {
            Trace(StartKind, LaterOwner, pawn);
            return null;
        }

        private static string LaterPartner(Pawn pawn, Pawn partner)
        {
            Trace(PartnerKind, LaterOwner, pawn, partner);
            return null;
        }

        private static void LaterFinished(Pawn pawn, IReadOnlyList<Pawn> partners) => Trace(FinishedKind, LaterOwner, pawn);

        private static bool LaterPregnancy(Pawn pawn, Pawn partner)
        {
            Trace(PregnancyKind, LaterOwner, pawn, partner);
            return false;
        }
    }

    // SameRoomLovinAPI, used by stand-in mods (ApiTestRegistration): its start and partner checks rule pawns out of
    // this mod's lovin' (a shared bed included), duplicates are ignored, a callback of any kind that throws is turned off
    // with a warning while the others carry on (the next owner's in the same call), its lovin'-finished callback gets each pawn once with its partners, the
    // first pregnancy handler to take a roll ends it, registrations are asked in load order (two loaded mods, then
    // owners that aren't loaded mods), and the queries see who is in lovin', also right after one side's job ends. Then
    // the game is saved and loaded, and the registrations still apply to the loaded game's pawns. Needs diagnostic
    // logging on in the scratch settings, and the test mod srltest.apiother loaded after the harness.
    public class SRLApiTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SaveName = "srltest-api";
        private const int Calls = 40;
        private const string ApiHeader = "  Other mods using this mod's API (SameRoomLovinAPI v1):";
        private const int ApiLineCount = 6; // the header and five owners
        private const int BrokenLine = 4;
        private const string BrokenKinds = "start check, partner check, lovin'-finished callback, pregnancy handler";
        private static readonly string[] Kinds = BrokenKinds.Split(new[] { ", " }, StringSplitOptions.None);

        private enum Stage { Start, Wait, Running, Again, Interrupt, BackToBed, Saving, Loading, AfterLoad, AfterLoadRunning, Done }

        // Static, as loading the saved game makes the component anew.
        private static Stage stage = Stage.Start;
        private static int stageTick, runErrorBaseline, quitFrame;
        private static bool anyFail, finished, quitRequested;
        private static readonly List<string> outcomes = new List<string>();
        private static readonly List<Pawn> pawns = new List<Pawn>();
        private static Pawn a, b, c, d, e, f, g;
        private static Building_Bed[] beds;
        private static int[] pawnIds;
        private static Game gameBeforeReload;
        // Where the log stood when a round's lovin' started: the round's outcome messages must come after it.
        private static SRLLogMark roundMark;
        // The broken callbacks' warnings, collected as the run goes: the log keeps only its last 1000 messages.
        private static readonly HashSet<LogMessage> brokenWarnings = new HashSet<LogMessage>();

        private readonly bool active;

        public SRLApiTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "api" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static string Names(IEnumerable<Pawn> ps) => string.Join("/", ps.Select(p => p.LabelShort));
        private static bool SameSet(IEnumerable<Pawn> x, params Pawn[] y) => x.Count() == y.Length && y.All(x.Contains);
        private static int LoadIndex(string packageId) => LoadedModManager.RunningModsListForReading.FindIndex(m => m.PackageId == packageId);

        // Exactly these rolls, each once: a duplicate, a missing direction or a stray pair fails.
        private static bool SameRolls(List<(Pawn pawn, Pawn partner, bool taken)> got, List<(Pawn pawn, Pawn partner, bool taken)> expected) =>
            got.Count == expected.Count && expected.All(x => got.Count(y => y == x) == 1);

        private static string Rolls(List<(Pawn pawn, Pawn partner, bool taken)> rolls) =>
            rolls.Count + " calls: " + string.Join(", ", rolls.Select(x => x.pawn.LabelShort + "+" + x.partner.LabelShort + "=" + (x.taken ? "taken" : "declined")));

        private static string BrokenCounts() => string.Join(", ", Kinds.Select(k => k + " " + ApiTestRegistration.brokenCalls.TryGetValue(k, 0)));

        private static void NoteBrokenWarnings()
        {
            foreach (LogMessage m in Log.Messages.ToList())
                if (m.text.StartsWith(D + ApiTestRegistration.BrokenOwner + "'s ")) brokenWarnings.Add(m);
        }

        // Logs a fresh diagnostic report and returns its lines on the API, its header included.
        private static List<string> ApiReportLines(out LogMessage report)
        {
            SRLLogMark mark = new SRLLogMark();
            ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            report = mark.Since().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            return report?.text.Split('\n').SkipWhile(l => l != ApiHeader).Take(ApiLineCount).ToList() ?? new List<string>();
        }

        private static List<string> ExpectedApiLines(string broken) => new List<string>
        {
            ApiHeader,
            "    " + ApiTestRegistration.LoadedOwner + ": start check",
            "    " + ApiTestRegistration.OtherOwner + ": start check, pregnancy handler",
            "    " + ApiTestRegistration.Owner + ": start check, partner check, lovin'-finished callback, pregnancy handler",
            "    " + ApiTestRegistration.BrokenOwner + ": " + broken,
            "    " + ApiTestRegistration.LaterOwner + ": start check, partner check, lovin'-finished callback, pregnancy handler",
        };

        private static string TraceEntry((string kind, string owner, Pawn pawn, Pawn partner) call) =>
            call.owner + "(" + call.pawn?.LabelShort + (call.partner != null ? "+" + call.partner.LabelShort : "") + ")";

        // The rolls each pregnancy handler should see in one round: srltest.apiother is a loaded mod, so it is asked
        // first, for every roll, and takes e and f's; srltest.api is asked for the rest and takes c and d's; the rolls
        // both leave go on to the broken handler, if it still runs, and then to this mod.
        private static List<(Pawn pawn, Pawn partner, bool taken)> ExpectedOtherRolls() => new List<(Pawn pawn, Pawn partner, bool taken)>
        {
            (c, d, false), (d, c, false), (e, f, true), (f, e, true), (e, g, false), (g, e, false), (f, g, false), (g, f, false),
        };

        private static List<(Pawn pawn, Pawn partner, bool taken)> ExpectedApiRolls() => new List<(Pawn pawn, Pawn partner, bool taken)>
        {
            (c, d, true), (d, c, true), (e, g, false), (g, e, false), (f, g, false), (g, f, false),
        };

        private static void SetCallbackPawns()
        {
            ApiTestRegistration.blockedStarters.Clear();
            ApiTestRegistration.blockedPartners.Clear();
            ApiTestRegistration.takePregnancyOf.Clear();
            ApiTestRegistration.otherTakesPregnancyOf.Clear();
            ApiTestRegistration.blockedStarters.Add(a);
            ApiTestRegistration.blockedPartners.Add(d);
            ApiTestRegistration.takePregnancyOf.UnionWith(new[] { c, d });
            ApiTestRegistration.otherTakesPregnancyOf.UnionWith(new[] { e, f });
        }

        // Gives b (shared bed), d (separate beds, with c) and e (group, with f and g) a lovin' job and starts them.
        private static bool StartLovin()
        {
            Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 0)).FirstOrDefault(x => x != null);
            Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
            Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
            if (shared == null || separate == null || group == null) return false;
            roundMark = new SRLLogMark();
            ApiTestRegistration.finishedCalls.Clear();
            ApiTestRegistration.pregnancyCalls.Clear();
            ApiTestRegistration.otherPregnancyCalls.Clear();
            b.jobs.StartJob(shared, JobCondition.InterruptForced);
            d.jobs.StartJob(separate, JobCondition.InterruptForced);
            e.jobs.StartJob(group, JobCondition.InterruptForced);
            return true;
        }

        // Once per pawn of this mod's lovin', with its partners; nothing for vanilla's job in the shared bed.
        private static bool FinishedRight(out string detail)
        {
            List<(Pawn pawn, List<Pawn> partners)> calls = ApiTestRegistration.finishedCalls;
            bool Once(Pawn p, params Pawn[] with) => calls.Count(x => x.pawn == p) == 1 && SameSet(calls.First(x => x.pawn == p).partners, with);
            detail = calls.Count + " calls: " + string.Join(", ", calls.Select(x => x.pawn.LabelShort + "[" + Names(x.partners) + "]")) + " (expected none for the shared bed's vanilla job)";
            return calls.Count == 5 && Once(c, d) && Once(d, c) && Once(e, f, g) && Once(f, e, g) && Once(g, e, f);
        }

        private static Pawn FindPawn(int id) => Find.CurrentMap.mapPawns.AllPawns.FirstOrDefault(p => p.thingIDNumber == id);

        private static object Api(string method, params object[] args) => ApiTestRegistration.Api.GetMethod(method, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        private static bool IsLovinJob(JobDef def) => (bool)Api("IsLovinJob", def);
        private static List<Pawn> Partners(Pawn p) => ((IReadOnlyList<Pawn>)Api("CurrentLovinPartners", p)).ToList();

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        // What calling the API with a bad argument throws, by reflection.
        private static string Throws(string method, string owner, Delegate callback)
        {
            try
            {
                ApiTestRegistration.Call(method, owner, callback);
                return "nothing";
            }
            catch (TargetInvocationException e)
            {
                return e.InnerException?.GetType().Name ?? "TargetInvocationException";
            }
        }

        private void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private void NextStage(Stage s)
        {
            stage = s;
            stageTick = Now;
        }

        private static CellRect FindClearRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 60f, useCenter: true))
            {
                CellRect r = new CellRect(cell.x + 6, cell.z + 6, w, h);
                if (!r.InBounds(map)) continue;
                if (r.Cells.All(x => x.GetTerrain(map) is TerrainDef t && !t.IsWater && t.passability == Traversability.Standable && x.GetFirstPawn(map) == null
                                     && x.GetEdifice(map) == null && x.GetThingList(map).All(th => th.def.destroyable) && !x.Fogged(map)))
                    return r;
            }
            throw new Exception("no clear land for a " + w + "x" + h + " test room");
        }

        private Pawn MakePawn(Map map, IntVec3 at, Gender gender)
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
            pawns.Add(p);
            return p;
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
                    // Save now, load on a later frame: LoadGame disposes the current game at once.
                    GameDataSaveLoader.SaveGame(SaveName);
                    NextStage(Stage.Loading);
                }
                else if (stage == Stage.Loading)
                {
                    Log.Message(P + "saved '" + SaveName + "'; loading it");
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
            DebugSettings.alwaysDoLovin = false;
            // Everyone in a group gets the full outcome with everyone else, so each gets the callbacks with all of them.
            FieldInfo groupOutcomes = ModType("SameRoomLovin.SRL_Settings").GetField("groupOutcomes", BindingFlags.Public | BindingFlags.Static);
            groupOutcomes.SetValue(null, Enum.Parse(groupOutcomes.FieldType, "Everyone"));
            runErrorBaseline = Errors().Count;

            Outcome("api-registered", ApiTestRegistration.result == "registered", "registration by reflection at startup: " + (ApiTestRegistration.result ?? "never ran"));
            if (ApiTestRegistration.result != "registered") { Finish("nothing to test without the API"); return; }
            int version = (int)ApiTestRegistration.Api.GetField("Version", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            string noOwner = Throws("AddStartCheck", null, new Func<Pawn, string>(p => null));
            string noCallback = Throws("AddPartnerCheck", "srltest.api.bad", null);
            Outcome("api-version-and-arguments", version == 1 && noOwner == "ArgumentException" && noCallback == "ArgumentNullException",
                "Version=" + version + "; no owner throws " + noOwner + "; no callback throws " + noCallback);

            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            List<string> apiLines = report?.text.Split('\n').SkipWhile(l => l != ApiHeader).Take(ApiLineCount).ToList() ?? new List<string>();
            Outcome("diagnostics-report-lists", diagOn && report != null && report.type == LogMessageType.Message && apiLines.SequenceEqual(ExpectedApiLines(BrokenKinds)),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type) + "; " + string.Join(" | ", apiLines));

            string[] lovinJobs = { "Lovin", "SRL_Lovin_Standard", "SRL_Lovin_Group_Primary", "SRL_Lovin_Group_Secondary" };
            Outcome("is-lovin-job", lovinJobs.All(n => IsLovinJob(DefDatabase<JobDef>.GetNamed(n))) && !IsLovinJob(JobDefOf.LayDown) && !IsLovinJob(null),
                string.Join(", ", lovinJobs.Concat(new[] { "LayDown" }).Select(n => n + "=" + IsLovinJob(DefDatabase<JobDef>.GetNamed(n)))) + ", null=" + IsLovinJob(null));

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
            string bedBans = SRLTestIdeo.ClearBedSharingBans(pawns);
            beds = new[] { doubleBed, doubleBed }.Concat(singles).ToArray();
            pawnIds = pawns.Select(p => p.thingIDNumber).ToArray();
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " + " + d.LabelShort
                + " (lovers) and " + e.LabelShort + " with lovers " + f.LabelShort + " and " + g.LabelShort + " in single beds. " + bedBans);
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
                        foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
                        SetCallbackPawns();
                        ApiTestRegistration.startCalls.Clear();
                        ApiTestRegistration.partnerCalls.Clear();

                        // The start check rules a out, though a shares a bed and would otherwise get vanilla's job.
                        SRLLogMark mark = new SRLLogMark();
                        int aJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(a, 0) != null);
                        string aLine = mark.Last(D, a.LabelShort + " starts no lovin'");
                        Outcome("start-check", aJobs == 0 && aLine.Contains(a.LabelShort + " starts no lovin': " + ApiTestRegistration.StartReason + " (srltest.api)."),
                            a.LabelShort + " (sharing a bed) got " + aJobs + " lovin' jobs in " + Calls + " calls; " + aLine);

                        // The partner check rules d out as c's partner, and gets both pawns.
                        mark = new SRLLogMark();
                        int cJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(c, 0) != null);
                        string cLine = mark.Last(D, c.LabelShort + " starts no lovin' with " + d.LabelShort);
                        bool pairsRight = ApiTestRegistration.partnerCalls.Count(x => x.pawn == c) == Calls && ApiTestRegistration.partnerCalls.Where(x => x.pawn == c).All(x => x.partner == d);
                        Outcome("partner-check", cJobs == 0 && pairsRight && cLine.Contains(": " + ApiTestRegistration.PartnerReason + " (srltest.api)."),
                            c.LabelShort + " got " + cJobs + " lovin' jobs in " + Calls + " calls; partner check called " + ApiTestRegistration.partnerCalls.Count(x => x.pawn == c) + " times with ("
                            + c.LabelShort + ", " + d.LabelShort + ")=" + pairsRight + "; " + cLine);

                        // Registered twice, the start check still runs once per call.
                        int cStartCalls = ApiTestRegistration.startCalls.TryGetValue(c, 0);
                        Outcome("duplicate-ignored", cStartCalls == Calls, "start check called " + cStartCalls + " times for " + Calls + " calls for " + c.LabelShort);

                        // Loaded mods' checks come first, in load order: the harness, then srltest.apiother, which loads
                        // after it, though they registered in the other order and their names sort the other way. Then
                        // owners that aren't loaded mods.
                        ApiTestRegistration.callOrder.Clear();
                        GiveLovinJob(c, 0);
                        string order = string.Join(", ", ApiTestRegistration.callOrder);
                        string expectedOrder = ApiTestRegistration.LoadedOwner + ", " + ApiTestRegistration.OtherOwner + ", " + ApiTestRegistration.Owner;
                        int harnessAt = LoadIndex(ApiTestRegistration.LoadedOwner), otherAt = LoadIndex(ApiTestRegistration.OtherOwner);
                        Outcome("load-order", order == expectedOrder && harnessAt >= 0 && otherAt > harnessAt,
                            "start checks asked for one call, in this order: " + order + " (expected " + expectedOrder + "); load order "
                            + ApiTestRegistration.LoadedOwner + "=" + harnessAt + ", " + ApiTestRegistration.OtherOwner + "=" + otherAt + " (-1: not loaded)");

                        // The broken start check threw once, was turned off with a warning, and the rest carried on.
                        NoteBrokenWarnings();
                        LogMessage warning = brokenWarnings.LastOrDefault(m => m.text.StartsWith(D + "srltest.api.broken's start check failed and is turned off."));
                        List<string> apiLines = ApiReportLines(out LogMessage report);
                        string expectedLine = ExpectedApiLines("start check (failed, turned off), partner check, lovin'-finished callback, pregnancy handler")[BrokenLine];
                        int brokenStarts = ApiTestRegistration.brokenCalls.TryGetValue("start check", 0);
                        Outcome("failing-callback-turned-off", brokenStarts == 1 && warning?.type == LogMessageType.Warning
                                                               && apiLines.Count == ApiLineCount && apiLines[BrokenLine] == expectedLine && report?.type == LogMessageType.Warning,
                            "broken start check called " + brokenStarts + " time(s); warning " + (warning == null ? "missing" : "logged as " + warning.type)
                            + "; report again, logged as " + report?.type + ": " + (apiLines.Count == ApiLineCount ? apiLines[BrokenLine] : "(missing)"));

                        bool started = StartLovin();
                        Job shared = b.CurJob, separate = d.CurJob, group = e.CurJob;
                        Outcome("jobs-given", started && shared?.def == JobDefOf.Lovin && shared.targetA.Thing == a && separate?.def.defName == "SRL_Lovin_Standard"
                                              && separate.targetA.Thing == c && group?.def.defName == "SRL_Lovin_Group_Primary",
                            b.LabelShort + " " + shared?.def.defName + " with " + shared?.targetA.Thing?.LabelShort + "; " + d.LabelShort + " " + separate?.def.defName + " with "
                            + separate?.targetA.Thing?.LabelShort + "; " + e.LabelShort + " " + group?.def.defName);
                        if (!started) { Finish("the giver gave no job to start"); return; }
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        string jobs = string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName));
                        bool running = a.CurJobDef == JobDefOf.Lovin && b.CurJobDef == JobDefOf.Lovin && c.CurJobDef?.defName == "SRL_Lovin_Standard" && d.CurJobDef?.defName == "SRL_Lovin_Standard"
                                       && e.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && f.CurJobDef?.defName == "SRL_Lovin_Group_Secondary" && g.CurJobDef?.defName == "SRL_Lovin_Group_Secondary";
                        Outcome("lovin-running", running, jobs);
                        if (!running) { Finish("lovin' did not run as expected"); return; }
                        // Group lovin' asks the partner check about its starter with each partner, once as the job giver
                        // chooses them and again as it starts, but never about the two partners with each other, though they
                        // get the full outcome together (lovin-finished, below). The README tells mod authors so.
                        int AskedAbout(Pawn starter, Pawn partner) => ApiTestRegistration.partnerCalls.Count(x => x.pawn == starter && x.partner == partner);
                        Outcome("partner-check-group-pairs", AskedAbout(e, f) >= 2 && AskedAbout(e, g) >= 2 && AskedAbout(f, g) == 0 && AskedAbout(g, f) == 0,
                            "partner check asked about the starter with each partner " + AskedAbout(e, f) + " and " + AskedAbout(e, g) + " times (at least 2 each expected), and about the two partners with each other "
                            + (AskedAbout(f, g) + AskedAbout(g, f)) + " times (0 expected)");
                        Pawn bystander = Find.CurrentMap.mapPawns.FreeColonistsSpawned.FirstOrDefault(p => !pawns.Contains(p) && !InLovin(p));
                        bool partnersRight = SameSet(Partners(a), b) && SameSet(Partners(b), a) && SameSet(Partners(c), d) && SameSet(Partners(d), c)
                                             && SameSet(Partners(e), f, g) && SameSet(Partners(f), e, g) && SameSet(Partners(g), e, f) && (bystander == null || Partners(bystander).Count == 0);
                        Outcome("current-lovin-partners", partnersRight,
                            string.Join(", ", pawns.Select(p => p.LabelShort + "=" + Names(Partners(p)))) + (bystander == null ? "" : "; bystander " + bystander.LabelShort + "=" + Names(Partners(bystander))));
                        // Called through a delegate, as a mod would after looking the method up once, so only the
                        // method's own allocations count. A pawn not in lovin', and null, get no new list.
                        Pawn idle = Find.CurrentMap.mapPawns.AllPawnsSpawned.FirstOrDefault(p => !pawns.Contains(p) && !InLovin(p));
                        var current = (Func<Pawn, IReadOnlyList<Pawn>>)Delegate.CreateDelegate(typeof(Func<Pawn, IReadOnlyList<Pawn>>),
                            ApiTestRegistration.Api.GetMethod("CurrentLovinPartners", BindingFlags.Public | BindingFlags.Static));
                        int found = current(idle).Count + current(null).Count;
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        for (int i = 0; i < 1000; i++) found += current(idle).Count + current(null).Count;
                        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                        Outcome("current-lovin-partners-no-garbage", idle != null && found == 0 && allocated == 0,
                            "2,000 calls for " + (idle?.LabelShort ?? "(no pawn out of lovin')") + ", not in lovin', and for null: " + found + " partners, " + allocated
                            + " bytes allocated (0 and 0 expected)");
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        Outcome("lovin-finished", FinishedRight(out string finishedDetail), finishedDetail);

                        // Each handler is asked once in each pawn's outcome with each partner, until one takes the roll.
                        string cOutcome = roundMark.Last(D, c.LabelShort + " gets lovin' with " + d.LabelShort + ": ");
                        string eOutcome = roundMark.Last(D, e.LabelShort + "'s group lovin' outcomes.");
                        string toOther = "With " + f.LabelShort + ": the full outcome; pregnancy left to srltest.apiother.";
                        string withG = "With " + g.LabelShort + ": the full outcome; pregnancy ";
                        Outcome("pregnancy-handler", SameRolls(ApiTestRegistration.pregnancyCalls, ExpectedApiRolls()) && cOutcome.Contains("; pregnancy left to srltest.api;"),
                            "srltest.api's handler: " + Rolls(ApiTestRegistration.pregnancyCalls) + " (expected c and d's taken, and the four with g declined); " + cOutcome);
                        Outcome("competing-pregnancy-handlers", SameRolls(ApiTestRegistration.otherPregnancyCalls, ExpectedOtherRolls()) && eOutcome.Contains(toOther)
                                                                && eOutcome.Contains(withG) && !eOutcome.Contains(withG + "left to"),
                            "srltest.apiother's handler, asked first: " + Rolls(ApiTestRegistration.otherPregnancyCalls) + " (expected all 8, e and f's taken); " + eOutcome);
                        string callbacksOf = "end-of-lovin' callbacks of " + ApiTestRegistration.Owner + ", " + ApiTestRegistration.LaterOwner;
                        Outcome("diagnostics-outcome-lines", cOutcome.Contains(callbacksOf) && eOutcome.Contains(callbacksOf)
                                                             && !cOutcome.Contains(ApiTestRegistration.BrokenOwner) && !eOutcome.Contains(ApiTestRegistration.BrokenOwner),
                            "outcome messages name the callbacks' owners, and not the broken one: " + cOutcome + " || " + eOutcome);

                        // Each kind of broken callback threw once, was turned off with a warning naming its owner and
                        // kind, and the callbacks around it carried on (the checks above).
                        NoteBrokenWarnings();
                        List<string> apiLines = ApiReportLines(out LogMessage report);
                        List<string> expectedLines = ExpectedApiLines(string.Join(", ", Kinds.Select(k => k + " (failed, turned off)")));
                        bool eachOnce = Kinds.All(k => ApiTestRegistration.brokenCalls.TryGetValue(k, 0) == 1
                                                       && brokenWarnings.Count(m => m.type == LogMessageType.Warning && m.text.StartsWith(D + "srltest.api.broken's " + k + " failed and is turned off.")) == 1);
                        Outcome("failing-callbacks-each-kind", eachOnce && brokenWarnings.Count == Kinds.Length && apiLines.SequenceEqual(expectedLines),
                            "broken calls: " + BrokenCounts() + "; " + brokenWarnings.Count + " warning(s): " + string.Join(" | ", brokenWarnings.Select(m => m.type + " " + m.text.Substring(D.Length).Split(new[] { " failed" }, StringSplitOptions.None)[0]))
                            + "; report: " + (apiLines.Count == ApiLineCount ? apiLines[BrokenLine] : "(missing)"));

                        // In the call in which each broken callback threw, the callback after it still ran: the next
                        // call of that kind is srltest.api.later's, for the same pawn and partner. Had the call stopped
                        // at the exception, the next would be the first callback of a later call.
                        List<string> afterBroken = new List<string>();
                        bool laterRan = true;
                        foreach (string kind in Kinds)
                        {
                            List<(string kind, string owner, Pawn pawn, Pawn partner)> calls = ApiTestRegistration.trace.Where(x => x.kind == kind).ToList();
                            int at = calls.FindIndex(x => x.owner == ApiTestRegistration.BrokenOwner);
                            (string kind, string owner, Pawn pawn, Pawn partner) next = at >= 0 && at + 1 < calls.Count ? calls[at + 1] : default;
                            laterRan &= at >= 0 && next.owner == ApiTestRegistration.LaterOwner && next.pawn == calls[at].pawn && next.partner == calls[at].partner;
                            afterBroken.Add(kind + ": " + (at < 0 ? "the broken one never ran" : TraceEntry(calls[at]) + " then " + (next.owner == null ? "nothing" : TraceEntry(next))));
                        }
                        Outcome("callbacks-after-a-failing-one", laterRan, string.Join("; ", afterBroken) + " (expected " + ApiTestRegistration.LaterOwner + " for the same pawns)");
                    }
                    // A second round, to end one side of each lovin' and ask the other side straight away.
                    for (int k = 0; k < pawns.Count; k++)
                    {
                        pawns[k].mindState.canLovinTick = Now + 1000000;
                        pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
                    }
                    NextStage(Stage.Again);
                    return;

                case Stage.Again:
                    if (t < 60 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    {
                        if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not back in bed: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
                        if (!StartLovin()) { Finish("the giver gave no job for the second round"); return; }
                    }
                    NextStage(Stage.Interrupt);
                    return;

                case Stage.Interrupt:
                    if (t == 30)
                    {
                        string jobs = string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName));
                        if (!pawns.All(InLovin)) { Finish("second round not running: " + jobs); return; }
                        // End one side, then ask the other before its own job notices at its next tick.
                        string Ended(Pawn leaving, Pawn asked, out List<Pawn> partners)
                        {
                            leaving.jobs.EndCurrentJob(JobCondition.InterruptForced);
                            partners = Partners(asked);
                            return leaving.LabelShort + " left; " + asked.LabelShort + " (job " + asked.CurJobDef?.defName + ") is with [" + Names(partners) + "]";
                        }
                        string shared = Ended(b, a, out List<Pawn> aWith);
                        string pair = Ended(c, d, out List<Pawn> dWith);
                        string member = Ended(f, e, out List<Pawn> eWith);
                        List<Pawn> gWith = Partners(g);
                        string starter = Ended(e, g, out List<Pawn> gAfter);
                        Outcome("partners-after-interruption", aWith.Count == 0 && dWith.Count == 0 && SameSet(eWith, g) && SameSet(gWith, e) && gAfter.Count == 0,
                            shared + "; " + pair + "; " + member + ", and " + g.LabelShort + " with [" + Names(gWith) + "]; " + starter + " (expected: nobody, nobody, "
                            + g.LabelShort + " and " + e.LabelShort + ", nobody)");
                    }
                    if (t < 120) return;
                    // Back to bed, held on cooldown, then saved and loaded.
                    for (int k = 0; k < pawns.Count; k++)
                    {
                        pawns[k].mindState.canLovinTick = Now + 1000000;
                        pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
                    }
                    NextStage(Stage.BackToBed);
                    return;

                case Stage.BackToBed:
                    if (t < 60 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not back in bed before saving: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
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
                        if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not in bed after loading: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
                        // The registrations belong to the API, not to the game: they apply to the loaded game's pawns,
                        // and the broken callbacks stay off.
                        SetCallbackPawns();
                        string brokenBefore = BrokenCounts();
                        SRLLogMark mark = new SRLLogMark();
                        int aJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(a, 0) != null);
                        int cJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(c, 0) != null);
                        string aLine = mark.Last(D, a.LabelShort + " starts no lovin'");
                        string cLine = mark.Last(D, c.LabelShort + " starts no lovin' with " + d.LabelShort);
                        ApiTestRegistration.callOrder.Clear();
                        GiveLovinJob(c, 0);
                        string order = string.Join(", ", ApiTestRegistration.callOrder);
                        string expectedOrder = ApiTestRegistration.LoadedOwner + ", " + ApiTestRegistration.OtherOwner + ", " + ApiTestRegistration.Owner;
                        List<string> apiLines = ApiReportLines(out _);
                        List<string> expectedLines = ExpectedApiLines(string.Join(", ", Kinds.Select(k => k + " (failed, turned off)")));
                        Outcome("registrations-after-reload", aJobs == 0 && aLine.Contains(ApiTestRegistration.StartReason) && cJobs == 0 && cLine.Contains(ApiTestRegistration.PartnerReason)
                                                              && order == expectedOrder && BrokenCounts() == brokenBefore && apiLines.SequenceEqual(expectedLines),
                            a.LabelShort + " got " + aJobs + " and " + c.LabelShort + " " + cJobs + " lovin' jobs in " + Calls + " calls each; start checks asked in this order: " + order
                            + "; broken calls " + BrokenCounts() + " (before: " + brokenBefore + "); report: " + string.Join(" | ", apiLines.Skip(1)));
                        if (!StartLovin()) { Finish("the giver gave no job after loading"); return; }
                    }
                    NextStage(Stage.AfterLoadRunning);
                    return;

                case Stage.AfterLoadRunning:
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' after loading still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        bool finishedRight = FinishedRight(out string finishedDetail);
                        bool rollsRight = SameRolls(ApiTestRegistration.pregnancyCalls, ExpectedApiRolls()) && SameRolls(ApiTestRegistration.otherPregnancyCalls, ExpectedOtherRolls());
                        bool brokenStayedOff = Kinds.All(k => ApiTestRegistration.brokenCalls.TryGetValue(k, 0) == 1);
                        Outcome("callbacks-after-reload", finishedRight && rollsRight && brokenStayedOff,
                            "lovin'-finished: " + finishedDetail + "; srltest.apiother's handler " + Rolls(ApiTestRegistration.otherPregnancyCalls) + "; srltest.api's handler "
                            + Rolls(ApiTestRegistration.pregnancyCalls) + "; broken calls " + BrokenCounts());
                        List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    }
                    Finish("all stages ran");
                    return;
            }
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=api tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
