using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Records every call to Romance On The Rim's RomanceUtility.TryAffectRomanceNeedLevel(Pawn, float): who, how much,
    // the need before and after, and where it came from (vanilla's lovin' job through RotR's own transpiler, this mod's
    // hook, or something else in RotR). Only `-srltest=rotr` touches this class.
    public static class RotRWatch
    {
        public class Call
        {
            public Pawn pawn;
            public float offset, before, after;
            public string source;
        }

        public static readonly List<Call> calls = new List<Call>();
        private static Call pending;

        public static string Apply()
        {
            Type utility = GenTypes.GetTypeInAnyAssembly("RomanceOnTheRim.RomanceUtility") ?? throw new Exception("RomanceOnTheRim.RomanceUtility not found");
            MethodInfo target = AccessTools.Method(utility, "TryAffectRomanceNeedLevel", new[] { typeof(Pawn), typeof(float) });
            Harmony harmony = new Harmony("srltest.rotr");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(RotRWatch), nameof(Prefix)), postfix: new HarmonyMethod(typeof(RotRWatch), nameof(Postfix)));
            return "watching " + utility.FullName + "." + target.Name;
        }

        public static Need Romance(Pawn p) => p.needs?.AllNeeds.Find(n => n.def.defName == "RomanceOnTheRim_Need_Romance");

        public static void Prefix(Pawn pawn, float offset)
        {
            string source = "other";
            foreach (StackFrame frame in new StackTrace().GetFrames() ?? Array.Empty<StackFrame>())
            {
                MethodBase m = frame.GetMethod();
                string text = (m?.DeclaringType?.FullName ?? "") + "." + (m?.Name ?? "");
                if (text.Contains("SameRoomLovin.")) { source = "srl"; break; }
                if (text.Contains("JobDriver_Lovin") || text.Contains("MakeNewToils")) { source = "vanilla-lovin"; break; }
            }
            pending = new Call { pawn = pawn, offset = offset, before = Romance(pawn)?.CurLevel ?? -1f, source = source };
        }

        public static void Postfix(Pawn pawn)
        {
            if (pending == null || pending.pawn != pawn) return;
            pending.after = Romance(pawn)?.CurLevel ?? -1f;
            calls.Add(pending);
            pending = null;
        }

        // No lambdas over Harmony types in this assembly: the compiler caches them in static fields, and the game's
        // startup scan of static fields then fails to load HarmonyLib types in runs without Harmony.
        public static List<string> TranspilerOwners(MethodBase method)
        {
            List<string> owners = new List<string>();
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) return owners;
            foreach (Patch patch in info.Transpilers) owners.Add(patch.owner);
            return owners;
        }

        public static List<Call> Of(Pawn p, string source) => calls.Where(c => c.pawn == p && c.source == source).ToList();
    }

    // Romance On The Rim's Romance need from lovin': lovers sharing a bed get it from RotR's own transpiler on vanilla's
    // lovin' job, lovers in separate beds and groups from this mod's hook. Each pawn gets it exactly once per lovin'.
    // Needs Harmony and Romance On The Rim loaded, and diagnostic logging on in the scratch settings.
    public class SRLRotRTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40;
        private const float StartLevel = 0.35f;

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, e, f, g;
        private Building_Bed doubleBed;

        public SRLRotRTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "rotr";
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static int ErrorCount() => Log.Messages.ToList().Count(m => m.type == LogMessageType.Error);
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static string Level(Pawn p) => RotRWatch.Romance(p) is Need n ? n.CurLevel.ToString("0.000") : "none";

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
            // Held on cooldown until the harness starts lovin' itself, so no pawn's own hourly roll gets in first.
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
            ModContentPack rotr = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "telardo.romanceontherim");
            if (srl == null || rotr == null) { Finish("missing mods: srl=" + (srl != null) + " rotr=" + (rotr != null)); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies.Concat(rotr.assemblies.loadedAssemblies))
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            Log.Message(P + "Romance On The Rim " + rotr.ModMetaData.ModVersion + " root=" + rotr.RootDir + " folders=" + string.Join(" | ", rotr.foldersToLoadDescendingOrder));
            Log.Message(P + "running mods: " + string.Join(", ", LoadedModManager.RunningModsListForReading.Select(m => m.PackageIdPlayerFacing)));
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();

            MethodInfo lambda = typeof(JobDriver_Lovin).GetMethod("<MakeNewToils>b__12_4", BindingFlags.Instance | BindingFlags.NonPublic);
            List<string> owners = lambda == null ? new List<string>() : RotRWatch.TranspilerOwners(lambda);
            Outcome("rotr-transpiler-active", owners.Contains("Telardo.RomanceOnTheRim"),
                "JobDriver_Lovin.<MakeNewToils>b__12_4 " + (lambda == null ? "missing" : "transpilers by " + string.Join(", ", owners)));

            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            const string hookLine = "  Hooks into other lovin' mods:\n    Romance On The Rim [telardo.RomanceOnTheRim]: active: lovers in separate beds and groups get its Romance need from lovin' (+0.5, once per lovin'), through RomanceUtility.TryAffectRomanceNeedLevelForPawn\n    Intimacy [LovelyDovey.Sex.WithEuterpe]: not active\n";
            Outcome("diagnostics-report-hook", diagOn && report != null && report.type == LogMessageType.Message && report.text.Contains(hookLine) && !report.text.Contains("PROBLEM"),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + "; hook line: "
                + (report.text.Split('\n').FirstOrDefault(l => l.Contains("Romance On The Rim [")) ?? "(missing)")));

            Log.Message(P + RotRWatch.Apply());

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
            doubleBed = Spawn(DefDatabase<ThingDef>.GetNamed("DoubleBed"), 1);
            Building_Bed bedC = Spawn(ThingDefOf.Bed, 4), bedD = Spawn(ThingDefOf.Bed, 6);
            Building_Bed bedE = Spawn(ThingDefOf.Bed, 8), bedF = Spawn(ThingDefOf.Bed, 10), bedG = Spawn(ThingDefOf.Bed, 12);
            // Spouses share the double bed (some ideoligions only let married lovers share one).
            a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            c = MakePawn(map, bedC.Position, Gender.Male);
            d = MakePawn(map, bedD.Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            // A group: e is the lover of both f and g.
            e = MakePawn(map, bedE.Position, Gender.Male);
            f = MakePawn(map, bedF.Position, Gender.Female);
            g = MakePawn(map, bedG.Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, g);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            Building_Bed[] beds = { doubleBed, doubleBed, bedC, bedD, bedE, bedF, bedG };
            for (int i = 0; i < pawns.Count; i++) pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++) pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " + " + d.LabelShort
                + " (lovers) in single beds; " + e.LabelShort + " with lovers " + f.LabelShort + " and " + g.LabelShort + " in single beds; " + cleared);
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
                        foreach (Pawn p in pawns)
                        {
                            p.mindState.canLovinTick = -1;
                            if (RotRWatch.Romance(p) is Need n) n.CurLevel = StartLevel;
                        }
                        bool needsActive = pawns.All(p => RotRWatch.Romance(p) != null && (bool)RotRWatch.Romance(p).GetType().GetProperty("IsActive").GetValue(RotRWatch.Romance(p)));
                        Outcome("romance-need-active", needsActive, "Romance need (level, active) " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + Level(p) + "/"
                            + (RotRWatch.Romance(p) is Need n ? n.GetType().GetProperty("IsActive").GetValue(n) : "none"))));
                        if (!needsActive) { Finish("Romance On The Rim's need isn't active for every test pawn"); return; }

                        Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(a, 0)).FirstOrDefault(j => j != null);
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c, 0)).FirstOrDefault(j => j != null);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(j => j != null && j.def.defName == "SRL_Lovin_Group_Primary");
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        Outcome("jobs-given", shared?.def == JobDefOf.Lovin && separate?.def.defName == "SRL_Lovin_Standard" && group != null,
                            "shared bed " + shared?.def.defName + ", separate beds " + separate?.def.defName + ", group " + group?.def.defName);
                        if (shared == null || separate == null || group == null) { Finish("the giver gave no job to start"); return; }
                        RotRWatch.calls.Clear();
                        a.jobs.StartJob(shared, JobCondition.InterruptForced);
                        c.jobs.StartJob(separate, JobCondition.InterruptForced);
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
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        string Describe(Pawn p) => p.LabelShort + ": " + string.Join("; ", RotRWatch.calls.Where(x => x.pawn == p)
                            .Select(x => x.source + " +" + x.offset.ToString("0.##") + " " + x.before.ToString("0.000") + "->" + x.after.ToString("0.000")));
                        bool Gained(List<RotRWatch.Call> l) => l.Count == 1 && Math.Abs(l[0].offset - 0.5f) < 0.001f && l[0].after - l[0].before > 0.49f;

                        Outcome("shared-bed-from-rotr-only", new[] { a, b }.All(p => Gained(RotRWatch.Of(p, "vanilla-lovin")) && RotRWatch.Of(p, "srl").Count == 0),
                            "expected one +0.5 from RotR's own patch on vanilla's lovin' and none from this mod: " + Describe(a) + " | " + Describe(b));
                        Outcome("separate-beds-from-hook", new[] { c, d }.All(p => Gained(RotRWatch.Of(p, "srl")) && RotRWatch.Of(p, "vanilla-lovin").Count == 0),
                            "expected one +0.5 from this mod's hook: " + Describe(c) + " | " + Describe(d));
                        Outcome("group-from-hook-once-each", new[] { e, f, g }.All(p => Gained(RotRWatch.Of(p, "srl")) && RotRWatch.Of(p, "vanilla-lovin").Count == 0),
                            "expected one +0.5 each from this mod's hook, the starter included: " + Describe(e) + " | " + Describe(f) + " | " + Describe(g));
                        List<RotRWatch.Call> others = RotRWatch.calls.Where(x => x.source == "other").ToList();
                        Log.Message(P + "other RotR need changes during the run (its own interactions): " + (others.Count == 0 ? "none" : string.Join("; ", others.Select(x => x.pawn.LabelShort + " +" + x.offset))));

                        // Each outcome line should report the change the watch saw (the need drifts down a little during lovin').
                        (Pawn who, string line)[] lines =
                        {
                            (c, D + c.LabelShort + " gets lovin' with " + d.LabelShort + ": next lovin' in "),
                            (d, D + d.LabelShort + " gets lovin' with " + c.LabelShort + ": next lovin' in "),
                            (e, D + e.LabelShort + "'s group lovin' outcomes."),
                            (f, D + f.LabelShort + "'s group lovin' outcomes."),
                            (g, D + g.LabelShort + "'s group lovin' outcomes."),
                        };
                        List<string> missing = new List<string>();
                        foreach ((Pawn who, string line) in lines)
                        {
                            RotRWatch.Call call = RotRWatch.Of(who, "srl").FirstOrDefault();
                            string expected = call == null ? "(no call)" : "Romance On The Rim's Romance need " + call.before.ToStringPercent() + " to " + call.after.ToStringPercent();
                            if (call == null || !LastDiag(line).Contains(expected)) missing.Add(who.LabelShort + " expected '" + expected + "' in: " + LastDiag(line));
                        }
                        Outcome("diagnostics-outcome-lines", missing.Count == 0,
                            (missing.Count == 0 ? "each outcome line reports its pawn's Romance need change" : string.Join(" | ", missing))
                            + "; e.g. " + LastDiag(lines[0].line) + " || " + LastDiag(lines[2].line));
                        int runErrors = ErrorCount() - runErrorBaseline;
                        Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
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
            foreach (string err in Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=rotr tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
