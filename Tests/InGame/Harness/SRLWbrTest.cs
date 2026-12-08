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
    // Way Better Romance hooks: in separate beds and groups, asexual pawns don't start this mod's lovin' and
    // sex-repulsed partners are left out, as Way Better Romance's own patches do for vanilla's lovin'; its hookups and
    // dates treat this mod's lovin' jobs as ones never to interrupt; and its asexual lovin' memory reaches this mod's
    // lovin' through vanilla's TryGainMemory. Needs Harmony and Way Better Romance loaded before this mod, and
    // diagnostic logging on in the scratch settings.
    public class SRLWbrTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string WbrHarmonyId = "rimworld.divineDerivative.romance";
        private const int Calls = 40;
        // Way Better Romance calls an asexual pawn sex-repulsed below 0.2; at 0.9 its lovin' memory is the good one.
        private const float AceRating = 0.9f, RepulsedRating = 0.1f;

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, e, f, g, h, i, j;
        private Building_Bed doubleBed;

        public SRLWbrTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "wbr";
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static Type Wbr(string name) => ModType("BetterRomance." + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);

        private static bool IsAsexual(Pawn p) => (bool)Wbr("SexualityUtility").GetMethod("IsAsexual", new[] { typeof(Pawn) }).Invoke(null, new object[] { p });
        private static bool SexRepulsed(Pawn p) => (bool)Wbr("SexualityUtility").GetMethod("SexRepulsed", new[] { typeof(Pawn), typeof(Pawn) }).Invoke(null, new object[] { p, null });
        private static float Rating(Pawn p) => (float)Wbr("SexualityUtility").GetMethod("AsexualRating", new[] { typeof(Pawn) }).Invoke(null, new object[] { p });
        private static string Availability(Pawn p) => Wbr("PawnAvailabilityExtensions").GetMethod("Availability", new[] { typeof(Pawn) }).Invoke(null, new object[] { p })?.ToString();
        private static List<JobDef> CantInterruptJobs() => (List<JobDef>)Wbr("PawnAvailabilityExtensions").GetField("CantInterruptJobs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        private static List<TraitDef> AsexualTraits() => (List<TraitDef>)Wbr("SexualityUtility").GetField("asexualTraits", BindingFlags.Public | BindingFlags.Static).GetValue(null);

        private static void SetRating(Pawn p, float rating)
        {
            Rating(p); // Way Better Romance adds its sex repulsion comp to a pawn that lacks it.
            ThingComp comp = p.AllComps.First(x => x.GetType().FullName == "BetterRomance.Comp_SexRepulsion");
            comp.GetType().GetField("rating").SetValue(comp, rating);
        }

        private static List<Thought_Memory> Memories(Pawn p, string defName) =>
            p.needs?.mood?.thoughts.memories.Memories.Where(m => m.def.defName == defName).ToList() ?? new List<Thought_Memory>();

        private static string MemoryList(Pawn p) =>
            p.LabelShort + ": " + string.Join(", ", p.needs?.mood?.thoughts.memories.Memories.Where(m => m.def.defName.Contains("Lovin")).Select(m => m.def.defName + " " + m.MoodOffset().ToString("+0;-0")) ?? Enumerable.Empty<string>());

        // Harmony's patch lists, walked with loops: a lambda over Harmony's types would tie this harness to one
        // Harmony build.
        private static bool PatchedBy(MethodBase method, string kind, string owner)
        {
            if (method == null) return false;
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) return false;
            IEnumerable<Patch> list = kind == "prefix" ? info.Prefixes : kind == "postfix" ? info.Postfixes : info.Transpilers;
            foreach (Patch patch in list)
                if (patch.owner == owner) return true;
            return false;
        }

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
            // Held on cooldown until the harness starts lovin' itself, so no lovin' gets in first.
            p.mindState.canLovinTick = Now + 1000000;
            // Way Better Romance calls everyone outside recreation time busy; with Anything all day, only the job counts.
            for (int hour = 0; hour < 24; hour++) p.timetable?.SetAssignment(hour, TimeAssignmentDefOf.Anything);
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
            ModContentPack wbr = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "divinederivative.romance");
            if (srl == null || wbr == null) { Finish("missing mods: srl=" + (srl != null) + " wbr=" + (wbr != null)); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies.Concat(wbr.assemblies.loadedAssemblies))
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            Log.Message(P + "Way Better Romance " + wbr.ModMetaData.ModVersion + " root=" + wbr.RootDir + " folders=" + string.Join(" | ", wbr.foldersToLoadDescendingOrder));
            List<string> order = LoadedModManager.RunningModsListForReading.Select(m => m.PackageIdPlayerFacing).ToList();
            Log.Message(P + "running mods: " + string.Join(", ", order));
            DebugSettings.alwaysDoLovin = false;

            // Way Better Romance's newest build is for 1.6; on 1.7 it must load and patch without errors.
            List<string> startupErrors = Errors().Select(m => m.text.Split('\n')[0]).ToList();
            Outcome("startup-no-errors", startupErrors.Count == 0, startupErrors.Count + " error(s) before the test" + (startupErrors.Count == 0 ? "" : ": " + string.Join(" | ", startupErrors.Take(5))));
            runErrorBaseline = Errors().Count;

            (MethodBase method, string kind, string label)[] patches =
            {
                (AccessTools.Method(typeof(JobGiver_DoLovin), "TryGiveJob"), "prefix", "JobGiver_DoLovin.TryGiveJob prefix (asexual pawns)"),
                (AccessTools.Method(typeof(JobGiver_DoLovin), "TryGiveJob"), "transpiler", "JobGiver_DoLovin.TryGiveJob transpiler (sex-repulsed partners)"),
                (AccessTools.Method(typeof(JobDriver_Lovin), "GenerateRandomMinTicksToNextLovin"), "transpiler", "JobDriver_Lovin.GenerateRandomMinTicksToNextLovin transpiler (cooldown)"),
                (AccessTools.Method(typeof(MemoryThoughtHandler), "TryGainMemory", new[] { typeof(Thought_Memory), typeof(Pawn) }), "prefix", "MemoryThoughtHandler.TryGainMemory prefix (asexual memories)"),
                (AccessTools.Method(typeof(LovePartnerRelationUtility), "LovePartnerRelationExists"), "postfix", "LovePartnerRelationUtility.LovePartnerRelationExists postfix (love relations)"),
            };
            List<string> found = new List<string>(), missing = new List<string>();
            foreach ((MethodBase method, string kind, string label) in patches)
                (PatchedBy(method, kind, WbrHarmonyId) ? found : missing).Add(label);
            Outcome("wbr-patches", missing.Count == 0, "patched by " + WbrHarmonyId + ": " + string.Join("; ", found) + (missing.Count == 0 ? "" : "; MISSING: " + string.Join("; ", missing)));

            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            // Run by hand with Intimacy loaded too, the report says lovers sharing a bed get this mod's job (the later
            // checks then fail by design: Intimacy gives asexual pawns no lovin' at all).
            bool intimacy = ModsConfig.IsActive("LovelyDovey.Sex.WithEuterpe");
            LogMessage report = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            string hookLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("Way Better Romance [divineDerivative.Romance]:")) ?? "(missing)";
            Outcome("diagnostics-report-hook", diagOn && report != null && report.type == LogMessageType.Message && !report.text.Contains("PROBLEM")
                && hookLine.StartsWith("    Way Better Romance [divineDerivative.Romance]: active: " + (intimacy ? "Intimacy is active too, so lovers sharing a bed get this mod's lovin' job" : "lovers sharing a bed get vanilla's lovin' job"))
                && hookLine.Contains("asexual pawns don't start lovin'")
                && hookLine.Contains("sex-repulsed partners are left out") && hookLine.Contains("its hookups and dates don't interrupt this mod's lovin'") && !hookLine.Contains("Not found"),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + "; hook line: " + hookLine));

            List<JobDef> cantInterrupt = CantInterruptJobs();
            string[] srlJobs = { "SRL_Lovin_Standard", "SRL_Lovin_Group_Primary", "SRL_Lovin_Group_Secondary" };
            Outcome("cant-interrupt-list", cantInterrupt.Contains(JobDefOf.Lovin) && srlJobs.All(n => cantInterrupt.Any(x => x?.defName == n)),
                "Way Better Romance's CantInterruptJobs holds " + string.Join(", ", new[] { "Lovin" }.Concat(srlJobs).Select(n => n + "=" + cantInterrupt.Any(x => x?.defName == n))));

            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 21, 6);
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
            List<Building_Bed> singles = Enumerable.Range(0, 8).Select(k => Spawn(ThingDefOf.Bed, 4 + 2 * k)).ToList();
            // Spouses share the double bed (some ideoligions only let married lovers share one).
            a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            // c is asexual but not sex-repulsed: c starts no lovin', but d can start it with c.
            c = MakePawn(map, singles[0].Position, Gender.Male);
            d = MakePawn(map, singles[1].Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            // f is sex-repulsed: neither e nor f gets lovin'.
            e = MakePawn(map, singles[2].Position, Gender.Male);
            f = MakePawn(map, singles[3].Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            // A group: g is the lover of h, i and j; i is sex-repulsed, so only h and j join.
            g = MakePawn(map, singles[4].Position, Gender.Male);
            h = MakePawn(map, singles[5].Position, Gender.Female);
            i = MakePawn(map, singles[6].Position, Gender.Female);
            j = MakePawn(map, singles[7].Position, Gender.Female);
            foreach (Pawn lover in new[] { h, i, j }) g.relations.AddDirectRelation(PawnRelationDefOf.Lover, lover);

            // Random asexual traits (Way Better Romance's ace traits included) would spoil the pairs meant to have lovin'.
            List<TraitDef> aceTraits = AsexualTraits();
            List<string> cleared = new List<string>();
            foreach (Pawn p in pawns)
                foreach (Trait trait in p.story.traits.allTraits.ToList())
                    if (aceTraits.Contains(trait.def))
                    {
                        p.story.traits.RemoveTrait(trait);
                        cleared.Add(p.LabelShort + " lost " + trait.def.defName);
                    }
            TraitDef asexual = DefDatabase<TraitDef>.GetNamed("Asexual");
            foreach ((Pawn p, float rating) in new[] { (c, AceRating), (f, RepulsedRating), (i, RepulsedRating) })
            {
                foreach (Trait trait in p.story.traits.allTraits.ToList())
                    if (trait.def.ConflictsWith(asexual)) p.story.traits.RemoveTrait(trait);
                p.story.traits.GainTrait(new Trait(asexual));
                SetRating(p, rating);
            }

            string bedBans = SRLTestIdeo.ClearBedSharingBans(pawns);
            Building_Bed[] beds = new[] { doubleBed, doubleBed }.Concat(singles).ToArray();
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; asexual " + c.LabelShort + " + " + d.LabelShort
                + " (lovers); " + e.LabelShort + " + sex-repulsed " + f.LabelShort + " (lovers); " + g.LabelShort + " with lovers " + h.LabelShort + ", sex-repulsed " + i.LabelShort
                + " and " + j.LabelShort + "; all but the spouses in single beds. " + bedBans + (cleared.Count == 0 ? "" : string.Join("; ", cleared) + ". ")
                + "Asexual and rating: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + IsAsexual(p) + "/" + Rating(p).ToString("0.00"))));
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
                        Pawn[] aces = { c, f, i }, repulsed = { f, i };
                        Outcome("wbr-rules", pawns.All(p => IsAsexual(p) == aces.Contains(p) && SexRepulsed(p) == repulsed.Contains(p)),
                            "IsAsexual/SexRepulsed " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + IsAsexual(p) + "/" + SexRepulsed(p)))
                            + " (expected asexual " + c.LabelShort + ", " + f.LabelShort + ", " + i.LabelShort + "; sex-repulsed " + f.LabelShort + ", " + i.LabelShort + ")");

                        // Asexual pawns start no lovin', whatever the roll.
                        int cJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(c, 0) != null);
                        int fJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(f, 0) != null);
                        string cLine = LastDiag(D + c.LabelShort + " starts no lovin'"), fLine = LastDiag(D + f.LabelShort + " starts no lovin'");
                        Outcome("asexual-no-start", cJobs == 0 && fJobs == 0
                                                    && cLine.Contains("Way Better Romance doesn't let asexual pawns start lovin', and " + c.LabelShort + " is asexual")
                                                    && fLine.Contains("Way Better Romance doesn't let asexual pawns start lovin', and " + f.LabelShort + " is asexual"),
                            c.LabelShort + " got " + cJobs + " and " + f.LabelShort + " got " + fJobs + " lovin' jobs in " + Calls + " calls each; " + cLine + " || " + fLine);

                        // A sex-repulsed lover is left out.
                        int eJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(e, 0) != null);
                        string eLine = LastDiag(D + e.LabelShort + " starts no lovin' with " + f.LabelShort);
                        Outcome("sex-repulsed-left-out", eJobs == 0 && eLine.Contains(f.LabelShort + " is sex-repulsed (asexual, with an asexual rating below 20%), and Way Better Romance leaves such partners out of lovin'"),
                            e.LabelShort + " got " + eJobs + " lovin' jobs in " + Calls + " calls; " + eLine);

                        Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(a, 0)).FirstOrDefault(x => x != null);
                        string sharedLine = LastDiag(D + a.LabelShort + " shares a bed with " + b.LabelShort);
                        Job withAce = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
                        string aceLine = LastDiag(D + d.LabelShort + " gets this mod's lovin' job with " + c.LabelShort);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(g, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        string groupLine = LastDiag(D + g.LabelShort + " rolled group lovin'");
                        List<Pawn> joined = group?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        Outcome("shared-bed-vanilla", shared?.def == JobDefOf.Lovin && shared.targetA.Thing == b && sharedLine.Contains("it gives vanilla's lovin' job"),
                            "shared bed " + shared?.def.defName + " with " + shared?.targetA.Thing?.LabelShort + "; " + sharedLine);
                        Outcome("asexual-partner-ok", withAce?.def.defName == "SRL_Lovin_Standard" && withAce.targetA.Thing == c && aceLine.Contains("in separate beds"),
                            d.LabelShort + " got " + withAce?.def.defName + " with " + withAce?.targetA.Thing?.LabelShort + " (asexual, not sex-repulsed); " + aceLine);
                        Outcome("group-leaves-out-sex-repulsed", group?.def.defName == "SRL_Lovin_Group_Primary" && joined.Count == 2 && joined.Contains(h) && joined.Contains(j)
                                                                 && groupLine.Contains(i.LabelShort + " can't join: " + i.LabelShort + " is sex-repulsed"),
                            "group " + group?.def.defName + " with " + string.Join(", ", joined.Select(p => p.LabelShort)) + "; " + groupLine);
                        if (shared == null || withAce == null || group == null) { Finish("the giver gave no job to start"); return; }
                        a.jobs.StartJob(shared, JobCondition.InterruptForced);
                        d.jobs.StartJob(withAce, JobCondition.InterruptForced);
                        g.jobs.StartJob(group, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        string jobs = string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName));
                        bool running = a.CurJobDef == JobDefOf.Lovin && b.CurJobDef == JobDefOf.Lovin
                                       && c.CurJobDef?.defName == "SRL_Lovin_Standard" && d.CurJobDef?.defName == "SRL_Lovin_Standard"
                                       && g.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && h.CurJobDef?.defName == "SRL_Lovin_Group_Secondary" && j.CurJobDef?.defName == "SRL_Lovin_Group_Secondary"
                                       && !InLovin(e) && !InLovin(f) && !InLovin(i);
                        Outcome("lovin-running", running, jobs);
                        if (!running) { Finish("lovin' did not run as expected"); return; }

                        // Its hookups and dates (ordered ones too) only skip pawns it calls CantInterruptJob.
                        Pawn[] lovers = { a, b, c, d, g, h, j };
                        Outcome("hookups-leave-lovin-alone", lovers.All(p => Availability(p) == "CantInterruptJob"),
                            "Way Better Romance's availability: " + string.Join(", ", lovers.Select(p => p.LabelShort + " (" + p.CurJobDef?.defName + ")=" + Availability(p))));
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        // Its memory patch reaches this mod's lovin' through vanilla's TryGainMemory.
                        Outcome("asexual-memory", Memories(c, "LovinAsexualPositive").Any(m => m.otherPawn == d) && Memories(c, "GotSomeLovin").Count == 0
                                                  && Memories(d, "GotSomeLovin").Any(m => m.otherPawn == c) && Memories(a, "GotSomeLovin").Count > 0,
                            string.Join(" | ", new[] { c, d, a }.Select(MemoryList)) + " (expected LovinAsexualPositive for asexual " + c.LabelShort + ", GotSomeLovin for the others)");
                        Pawn[] lovers = { a, b, c, d, g, h, j };
                        Outcome("cooldown-set", lovers.All(p => p.mindState.canLovinTick > Now),
                            string.Join(", ", pawns.Select(p => p.LabelShort + " " + (p.mindState.canLovinTick - Now) + " ticks")) + "; " + LastDiag(D + c.LabelShort + " gets lovin' with " + d.LabelShort));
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=wbr tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
