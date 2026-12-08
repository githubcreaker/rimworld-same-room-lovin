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
        // The harness's own package ID, so a loaded mod: asked before the owners above, though it registers last.
        public const string LoadedOwner = "srltest.harness";
        public const string StartReason = "blocked by the test's start check";
        public const string PartnerReason = "blocked by the test's partner check";

        public static readonly HashSet<Pawn> blockedStarters = new HashSet<Pawn>();
        public static readonly HashSet<Pawn> blockedPartners = new HashSet<Pawn>();
        public static readonly HashSet<Pawn> takePregnancyOf = new HashSet<Pawn>();
        public static readonly Dictionary<Pawn, int> startCalls = new Dictionary<Pawn, int>();
        public static readonly List<(Pawn pawn, Pawn partner)> partnerCalls = new List<(Pawn, Pawn)>();
        public static readonly List<(Pawn pawn, List<Pawn> partners)> finishedCalls = new List<(Pawn, List<Pawn>)>();
        public static readonly List<(Pawn pawn, Pawn partner, bool taken)> pregnancyCalls = new List<(Pawn, Pawn, bool)>();
        public static readonly List<string> callOrder = new List<string>();
        public static int brokenCalls;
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
                Call("AddStartCheck", BrokenOwner, new Func<Pawn, string>(Broken));
                Call("AddStartCheck", LoadedOwner, new Func<Pawn, string>(LoadedModCheck));
                return "registered";
            }
            catch (Exception e)
            {
                return "registration failed: " + e;
            }
        }

        private static string StartCheck(Pawn pawn)
        {
            startCalls[pawn] = startCalls.TryGetValue(pawn, 0) + 1;
            callOrder.Add(Owner);
            return blockedStarters.Contains(pawn) ? StartReason : null;
        }

        private static string LoadedModCheck(Pawn pawn)
        {
            callOrder.Add(LoadedOwner);
            return null;
        }

        private static string PartnerCheck(Pawn pawn, Pawn partner)
        {
            partnerCalls.Add((pawn, partner));
            return blockedPartners.Contains(partner) ? PartnerReason : null;
        }

        private static void Finished(Pawn pawn, IReadOnlyList<Pawn> partners)
        {
            finishedCalls.Add((pawn, partners.ToList()));
        }

        private static bool Pregnancy(Pawn pawn, Pawn partner)
        {
            bool take = takePregnancyOf.Contains(pawn) && takePregnancyOf.Contains(partner);
            pregnancyCalls.Add((pawn, partner, take));
            return take;
        }

        private static string Broken(Pawn pawn)
        {
            brokenCalls++;
            throw new InvalidOperationException("the test's broken start check");
        }
    }

    // SameRoomLovinAPI, used by a stand-in mod (ApiTestRegistration): its start and partner checks rule pawns out of
    // this mod's lovin' (a shared bed included), duplicates are ignored, a callback that throws is turned off with a
    // warning, its lovin'-finished callback gets each pawn once with its partners, its pregnancy handler takes the roll
    // when it says so, registrations are asked in load order, and the queries see who is in lovin', also right after
    // one side's job ends. Needs diagnostic logging on in the scratch settings.
    public class SRLApiTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40;

        private enum Stage { Start, Wait, Running, Again, Interrupt, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, e, f, g;
        private Building_Bed[] beds;

        public SRLApiTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "api";
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static string Names(IEnumerable<Pawn> ps) => string.Join("/", ps.Select(p => p.LabelShort));
        private static bool SameSet(IEnumerable<Pawn> x, params Pawn[] y) => x.Count() == y.Length && y.All(x.Contains);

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
                else if (Find.TickManager.CurTimeSpeed != TimeSpeed.Superfast) Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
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
            List<string> apiLines = report?.text.Split('\n').SkipWhile(l => !l.StartsWith("  Other mods using this mod's API")).Take(4).ToList() ?? new List<string>();
            Outcome("diagnostics-report-lists", diagOn && report != null && report.type == LogMessageType.Message && apiLines.Count == 4
                && apiLines[0] == "  Other mods using this mod's API (SameRoomLovinAPI v1):"
                && apiLines[1] == "    srltest.harness: start check"
                && apiLines[2] == "    srltest.api: start check, partner check, lovin'-finished callback, pregnancy handler"
                && apiLines[3] == "    srltest.api.broken: start check",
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
                        ApiTestRegistration.blockedStarters.Add(a);
                        ApiTestRegistration.blockedPartners.Add(d);
                        ApiTestRegistration.takePregnancyOf.Add(c);
                        ApiTestRegistration.takePregnancyOf.Add(d);
                        ApiTestRegistration.startCalls.Clear();
                        ApiTestRegistration.partnerCalls.Clear();

                        // The start check rules a out, though a shares a bed and would otherwise get vanilla's job.
                        int aJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(a, 0) != null);
                        string aLine = LastDiag(D + a.LabelShort + " starts no lovin'");
                        Outcome("start-check", aJobs == 0 && aLine.Contains(a.LabelShort + " starts no lovin': " + ApiTestRegistration.StartReason + " (srltest.api)."),
                            a.LabelShort + " (sharing a bed) got " + aJobs + " lovin' jobs in " + Calls + " calls; " + aLine);

                        // The partner check rules d out as c's partner, and gets both pawns.
                        int cJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(c, 0) != null);
                        string cLine = LastDiag(D + c.LabelShort + " starts no lovin' with " + d.LabelShort);
                        bool pairsRight = ApiTestRegistration.partnerCalls.Count(x => x.pawn == c) == Calls && ApiTestRegistration.partnerCalls.Where(x => x.pawn == c).All(x => x.partner == d);
                        Outcome("partner-check", cJobs == 0 && pairsRight && cLine.Contains(": " + ApiTestRegistration.PartnerReason + " (srltest.api)."),
                            c.LabelShort + " got " + cJobs + " lovin' jobs in " + Calls + " calls; partner check called " + ApiTestRegistration.partnerCalls.Count(x => x.pawn == c) + " times with ("
                            + c.LabelShort + ", " + d.LabelShort + ")=" + pairsRight + "; " + cLine);

                        // Registered twice, the start check still runs once per call.
                        int cStartCalls = ApiTestRegistration.startCalls.TryGetValue(c, 0);
                        Outcome("duplicate-ignored", cStartCalls == Calls, "start check called " + cStartCalls + " times for " + Calls + " calls for " + c.LabelShort);

                        // A loaded mod's check comes before owners that aren't loaded mods, though it registered last.
                        ApiTestRegistration.callOrder.Clear();
                        GiveLovinJob(c, 0);
                        string order = string.Join(", ", ApiTestRegistration.callOrder);
                        Outcome("load-order", order == ApiTestRegistration.LoadedOwner + ", " + ApiTestRegistration.Owner,
                            "start checks asked for one call, in this order: " + order + " (" + ApiTestRegistration.LoadedOwner + " registered last)");

                        // The broken check threw once, was turned off with a warning, and the rest carried on.
                        LogMessage warning = Log.Messages.ToList().LastOrDefault(m => m.text.StartsWith(D + "srltest.api.broken's start check failed and is turned off."));
                        MethodInfo reportMethod = ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report", BindingFlags.Public | BindingFlags.Static);
                        reportMethod.Invoke(null, null);
                        LogMessage report = DiagLines().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
                        string brokenLine = report?.text.Split('\n').FirstOrDefault(l => l.StartsWith("    srltest.api.broken:")) ?? "(missing)";
                        Outcome("failing-callback-turned-off", ApiTestRegistration.brokenCalls == 1 && warning?.type == LogMessageType.Warning
                                                               && brokenLine == "    srltest.api.broken: start check (failed, turned off)" && report?.type == LogMessageType.Warning,
                            "broken check called " + ApiTestRegistration.brokenCalls + " time(s); warning " + (warning == null ? "missing" : "logged as " + warning.type)
                            + "; report again, logged as " + report?.type + ": " + brokenLine);

                        Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 0)).FirstOrDefault(x => x != null);
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        Outcome("jobs-given", shared?.def == JobDefOf.Lovin && shared.targetA.Thing == a && separate?.def.defName == "SRL_Lovin_Standard" && separate.targetA.Thing == c
                                              && group?.def.defName == "SRL_Lovin_Group_Primary",
                            b.LabelShort + " " + shared?.def.defName + " with " + shared?.targetA.Thing?.LabelShort + "; " + d.LabelShort + " " + separate?.def.defName + " with "
                            + separate?.targetA.Thing?.LabelShort + "; " + e.LabelShort + " " + group?.def.defName);
                        if (shared == null || separate == null || group == null) { Finish("the giver gave no job to start"); return; }
                        ApiTestRegistration.finishedCalls.Clear();
                        ApiTestRegistration.pregnancyCalls.Clear();
                        b.jobs.StartJob(shared, JobCondition.InterruptForced);
                        d.jobs.StartJob(separate, JobCondition.InterruptForced);
                        e.jobs.StartJob(group, JobCondition.InterruptForced);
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
                        Pawn bystander = Find.CurrentMap.mapPawns.FreeColonistsSpawned.FirstOrDefault(p => !pawns.Contains(p) && !InLovin(p));
                        bool partnersRight = SameSet(Partners(a), b) && SameSet(Partners(b), a) && SameSet(Partners(c), d) && SameSet(Partners(d), c)
                                             && SameSet(Partners(e), f, g) && SameSet(Partners(f), e, g) && SameSet(Partners(g), e, f) && (bystander == null || Partners(bystander).Count == 0);
                        Outcome("current-lovin-partners", partnersRight,
                            string.Join(", ", pawns.Select(p => p.LabelShort + "=" + Names(Partners(p)))) + (bystander == null ? "" : "; bystander " + bystander.LabelShort + "=" + Names(Partners(bystander))));
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        // Once per pawn of this mod's lovin', with its partners; nothing for vanilla's job.
                        List<(Pawn pawn, List<Pawn> partners)> calls = ApiTestRegistration.finishedCalls;
                        bool Once(Pawn p, params Pawn[] with) => calls.Count(x => x.pawn == p) == 1 && SameSet(calls.First(x => x.pawn == p).partners, with);
                        Outcome("lovin-finished", calls.Count == 5 && Once(c, d) && Once(d, c) && Once(e, f, g) && Once(f, e, g) && Once(g, e, f),
                            calls.Count + " calls: " + string.Join(", ", calls.Select(x => x.pawn.LabelShort + "[" + Names(x.partners) + "]")) + " (expected none for the shared bed's vanilla job)");

                        // Asked in each pawn's outcome: taken for c and d, left to this mod for the group.
                        List<(Pawn pawn, Pawn partner, bool taken)> rolls = ApiTestRegistration.pregnancyCalls;
                        bool rollsRight = rolls.Count == 8 && rolls.Count(x => x.taken) == 2 && rolls.Where(x => x.taken).All(x => (x.pawn == c && x.partner == d) || (x.pawn == d && x.partner == c))
                                          && rolls.Count(x => !x.taken && new[] { e, f, g }.Contains(x.pawn) && new[] { e, f, g }.Contains(x.partner)) == 6;
                        string cOutcome = LastDiag(D + c.LabelShort + " gets lovin' with " + d.LabelShort + ": ");
                        string eOutcome = LastDiag(D + e.LabelShort + "'s group lovin' outcomes.");
                        Outcome("pregnancy-handler", rollsRight && cOutcome.Contains("pregnancy left to srltest.api") && eOutcome.Contains("the full outcome; pregnancy") && !eOutcome.Contains("left to srltest.api"),
                            rolls.Count + " calls: " + string.Join(", ", rolls.Select(x => x.pawn.LabelShort + "+" + x.partner.LabelShort + "=" + (x.taken ? "taken" : "declined"))) + "; " + cOutcome + " || " + eOutcome);
                        Outcome("diagnostics-outcome-lines", cOutcome.Contains("end-of-lovin' callbacks of srltest.api") && eOutcome.Contains("end-of-lovin' callbacks of srltest.api"),
                            "outcome messages name the callback's owner: " + cOutcome + " || " + eOutcome);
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
                        Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 0)).FirstOrDefault(x => x != null);
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        if (shared == null || separate == null || group == null) { Finish("the giver gave no job for the second round"); return; }
                        b.jobs.StartJob(shared, JobCondition.InterruptForced);
                        d.jobs.StartJob(separate, JobCondition.InterruptForced);
                        e.jobs.StartJob(group, JobCondition.InterruptForced);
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
                    {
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
