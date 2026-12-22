using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Stand-ins for other mods' Harmony patches on vanilla lovin'. Only `-srltest=compat` touches this class,
    // so the other scenarios run without Harmony loaded.
    public static class CompatPatches
    {
        // Like VE Highmate, which refills its Lovin' need in a postfix on JobDriver_Lovin.GenerateRandomMinTicksToNextLovin.
        public static readonly Dictionary<Pawn, int> cooldownCalls = new Dictionary<Pawn, int>();
        // Like ReSplice: Charmweavers, which vetoes lovin' for Libido None in a postfix on JobGiver_DoLovin.TryGiveJob.
        public static readonly HashSet<Pawn> vetoed = new HashSet<Pawn>();
        public static readonly Dictionary<Pawn, int> giverCalls = new Dictionary<Pawn, int>();
        // Like a mod changing vanilla's lovin' chance: scales LovePartnerRelationUtility.GetLovinMtbHours, or makes it infinite (no chance).
        public static float mtbFactor = 1f;
        public static bool mtbInfinite;
        // Calls to GetLovinMtbHours, by the pawn asking.
        public static readonly Dictionary<Pawn, int> mtbCalls = new Dictionary<Pawn, int>();

        public static string Apply()
        {
            Harmony harmony = new Harmony("srltest.compat");
            MethodInfo cooldown = AccessTools.Method(typeof(JobDriver_Lovin), "GenerateRandomMinTicksToNextLovin", new[] { typeof(Pawn) });
            MethodInfo giver = AccessTools.Method(typeof(JobGiver_DoLovin), "TryGiveJob", new[] { typeof(Pawn) });
            harmony.Patch(cooldown, postfix: new HarmonyMethod(typeof(CompatPatches), nameof(CooldownPostfix)));
            harmony.Patch(giver, postfix: new HarmonyMethod(typeof(CompatPatches), nameof(GiverPostfix)));
            MethodInfo mtb = AccessTools.Method(typeof(LovePartnerRelationUtility), "GetLovinMtbHours", new[] { typeof(Pawn), typeof(Pawn) });
            harmony.Patch(mtb, postfix: new HarmonyMethod(typeof(CompatPatches), nameof(MtbPostfix)));
            return "Harmony " + typeof(Harmony).Assembly.GetName().Version + "; patched " + string.Join(", ", harmony.GetPatchedMethods().Select(m => m.DeclaringType?.Name + "." + m.Name));
        }

        public static void CooldownPostfix(Pawn pawn) => cooldownCalls[pawn] = cooldownCalls.TryGetValue(pawn, out int n) ? n + 1 : 1;

        public static void GiverPostfix(Pawn pawn, ref Job __result)
        {
            giverCalls[pawn] = giverCalls.TryGetValue(pawn, out int n) ? n + 1 : 1;
            if (vetoed.Contains(pawn)) __result = null;
        }

        public static void MtbPostfix(Pawn pawn, ref float __result)
        {
            mtbCalls[pawn] = mtbCalls.TryGetValue(pawn, out int n) ? n + 1 : 1;
            if (__result > 0f) __result = mtbInfinite ? float.PositiveInfinity : __result * mtbFactor;
        }

        public static int Calls(Dictionary<Pawn, int> d, Pawn p) => d.TryGetValue(p, out int n) ? n : 0;

        // Like another mod's bunk bed with several sleeping slots on one cell, whose occupants come out once for each
        // slot: the beds in `doubled` list each pawn lying in them twice. Patched only for the check that uses it, under
        // its own Harmony ID, so the diagnostic report and the other checks see the patches above alone.
        public static readonly HashSet<Building_Bed> doubled = new HashSet<Building_Bed>();
        // Like another mod's beds that overlap, each listing a pawn lying where they meet: each bed here also lists its
        // pawn, after its own occupants.
        public static readonly Dictionary<Building_Bed, Pawn> alsoLists = new Dictionary<Building_Bed, Pawn>();
        private const string BedsId = "srltest.compat.beds";
        private static MethodInfo Occupants => AccessTools.PropertyGetter(typeof(Building_Bed), nameof(Building_Bed.CurOccupants));

        public static void PatchBeds() => new Harmony(BedsId).Patch(Occupants, postfix: new HarmonyMethod(typeof(CompatPatches), nameof(OccupantsPostfix)));

        public static void UnpatchBeds()
        {
            doubled.Clear();
            alsoLists.Clear();
            new Harmony(BedsId).Unpatch(Occupants, HarmonyPatchType.All, BedsId);
        }

        public static void OccupantsPostfix(Building_Bed __instance, ref IEnumerable<Pawn> __result)
        {
            if (doubled.Contains(__instance)) __result = Twice(__result.ToList());
            if (alsoLists.TryGetValue(__instance, out Pawn extra))
            {
                List<Pawn> listed = __result.ToList();
                if (!listed.Contains(extra)) listed.Add(extra);
                __result = listed;
            }
        }

        private static IEnumerable<Pawn> Twice(List<Pawn> occupants)
        {
            foreach (Pawn p in occupants)
            {
                yield return p;
                yield return p;
            }
        }
    }

    // Lovers sharing a bed get vanilla's own lovin' job, through vanilla's job giver, so other mods' patches apply;
    // lovers in separate beds keep the mod's own job. Active only with `-srltest=compat` (needs Harmony loaded).
    public class SRLCompatTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const int Calls = 40;

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, e;
        private Building_Bed doubleBed;
        private const string D = "[Same Room Lovin'] ";

        public SRLCompatTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "compat" && !SRLTestPrereq.Skipped;
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        private static Job GiveLovinJob(Pawn pawn, int groupChance = 0)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        private static List<Job> GiveMany(Pawn pawn, int groupChance = 0) => Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(pawn, groupChance)).ToList();

        private static string Tally(IEnumerable<Job> jobs) =>
            string.Join(", ", jobs.GroupBy(j => j == null ? "null" : j.def.defName + ":" + j.targetA.Pawn?.LabelShort + "@" + (j.targetB.Thing?.def.defName ?? "-")).Select(g => g.Key + "=" + g.Count()));

        private static int ErrorCount() => Log.Messages.ToList().Count(m => m.type == LogMessageType.Error);

        // Diagnostic lines: each LogMessage counts its identical repeats in `repeats` (1 for a single message).
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static int DiagCount(string contains) => DiagLines().Where(m => m.text.Contains(contains)).Sum(m => m.repeats);
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";

        private static float MtbHours(Pawn pawn)
        {
            object node = Activator.CreateInstance(ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour"));
            return (float)ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour").GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(node, new object[] { pawn });
        }

        private static int Now => Find.TickManager.TicksGame;

        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);

        private static bool Remembers(Pawn p, Pawn other) =>
            p.needs?.mood?.thoughts?.memories?.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.otherPawn == other) ?? false;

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
                else SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        private void Start()
        {
            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            if (mcp == null) { Finish("Same Room Lovin' is not among the running mods"); return; }
            foreach (Assembly asm in mcp.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " mvid=" + asm.ManifestModule.ModuleVersionId);
            Log.Message(P + "running mods: " + string.Join(", ", LoadedModManager.RunningModsListForReading.Select(m => m.PackageIdPlayerFacing)));
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();
            // The run script saves diagnosticLogging=True in the scratch settings before launch, so the report ran at startup.
            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage startup = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            Outcome("diagnostics-startup-report", diagOn && startup != null && startup.type == LogMessageType.Message && !startup.text.Contains("PROBLEM"),
                "diagnosticLogging=" + diagOn + "; startup report " + (startup == null ? "missing" : "logged as " + startup.type + ", " + startup.text.Split('\n').Length + " lines"));
            Log.Message(P + CompatPatches.Apply());
            ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report").Invoke(null, null);
            LogMessage report = DiagLines().Last(m => m.text.StartsWith(D + "Diagnostic report"));
            string[] expected =
            {
                "  Mod: Same Room Lovin' (Continued) " + LoadedModManager.RunningModsListForReading.First(m => m.PackageId == "githubcreaker.sameroomlovin").ModMetaData.ModVersion + " [githubcreaker.SameRoomLovin], RimWorld 1.7",
                "  Lovin' cooldown: vanilla's own",
                "Humanlike: ThinkNode_Priority > ThinkNode_ConditionalLyingDown > SRL_ThinkNode_ChancePerHour [SameRoomLovin] > ThinkNode_Tagger > SRL_JobGiver_DoLovin_Primary [SameRoomLovin]",
                "Humanlike's lying-down nodes: SRL_ThinkNode_ChancePerHour [SameRoomLovin]",
                "    Lovin: driver RimWorld.JobDriver_Lovin\n",
                "    SRL_Lovin_Standard (from Same Room Lovin' (Continued)): driver SameRoomLovin.JobDriver_Lovin_Standard [SameRoomLovin]",
                "    RimWorld.JobGiver_DoLovin.TryGiveJob: postfix by srltest.compat (SRLTest.CompatPatches.GiverPostfix [SRLTestHarness])",
                "    RimWorld.JobDriver_Lovin.GenerateRandomMinTicksToNextLovin: postfix by srltest.compat (SRLTest.CompatPatches.CooldownPostfix [SRLTestHarness])",
                "  Active mods in load order",
            };
            List<string> missing = expected.Where(x => !report.text.Contains(x)).ToList();
            Outcome("diagnostics-report", missing.Count == 0 && report.type == LogMessageType.Message && !report.text.Contains("PROBLEM"),
                missing.Count == 0 ? "report after patching lists the stand-in patches, think-tree path, jobs and cooldown" : "missing: " + string.Join(" | ", missing));
            Log.Message(P + "report as logged:\n" + report.text);
            CheckCooldownFallbackReport();

            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 9, 6);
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
            Building_Bed bedC = Spawn(ThingDefOf.Bed, 1), bedD = Spawn(ThingDefOf.Bed, 3);
            doubleBed = Spawn(DefDatabase<ThingDef>.GetNamed("DoubleBed"), 5);
            // Spouses: some ideoligions only let married lovers share a bed.
            a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            c = MakePawn(map, bedC.Position, Gender.Male);
            d = MakePawn(map, bedD.Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            // A lover of a's who is not on the map, for the room check's "ruled out" list.
            e = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: Gender.Female));
            Find.WorldPawns.PassToWorld(e, RimWorld.Planet.PawnDiscardDecideMode.KeepForever);
            a.relations.AddDirectRelation(PawnRelationDefOf.Lover, e);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            Building_Bed[] beds = { doubleBed, doubleBed, bedC, bedD };
            for (int i = 0; i < pawns.Count; i++) pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++) pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
            // Held off until the checks: the game's own lovin' chance could otherwise start lovin' while the pawns settle in,
            // and every check would then find the partner in lovin' already.
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Now + 10000000;
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " + " + d.LabelShort + " (lovers) in single beds; " + cleared);
            NextStage(Stage.Wait);
        }

        // Vanilla's cooldown calculation set aside, as a game update that breaks it would: the mod then uses its own copy
        // of it, which mods that hook vanilla's don't reach, so the diagnostic report is a warning that names it. Put
        // back right away, as the checks after it use vanilla's.
        private void CheckCooldownFallbackReport()
        {
            FieldInfo vanilla = ModType("SameRoomLovin.SRL_LovinUtility").GetField("vanillaMinTicksToNextLovin", BindingFlags.NonPublic | BindingFlags.Static)
                                ?? throw new Exception("SRL_LovinUtility.vanillaMinTicksToNextLovin not found");
            object original = vanilla.GetValue(null);
            LogMessage report;
            vanilla.SetValue(null, null);
            try
            {
                ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report").Invoke(null, null);
                report = DiagLines().Last(m => m.text.StartsWith(D + "Diagnostic report"));
            }
            finally
            {
                vanilla.SetValue(null, original);
            }
            const string ownCopy = "  Lovin' cooldown: the mod's own copy";
            string line = report.text.Split('\n').FirstOrDefault(l => l.StartsWith("  Lovin' cooldown: ")) ?? "(missing)";
            Outcome("diagnostics-cooldown-fallback", original != null && report.type == LogMessageType.Warning && report.text.Contains(ownCopy),
                "with vanilla's cooldown " + (original == null ? "already unused" : "set aside") + ", the report was logged as " + report.type
                + " (a warning expected), cooldown line: " + line);
        }

        private void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.Wait:
                    if (t < 30 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    {
                        if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not in bed: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        // The checks and the jobs they start all run in this tick, so the game's own lovin' can't come between.
                        foreach (Pawn p in pawns) p.mindState.canLovinTick = 0;

                        List<Job> shared = GiveMany(a), sharedOther = GiveMany(b);
                        bool sharedOk = shared.Count(j => j != null) >= Calls / 2 && shared.All(j => j == null || (j.def == JobDefOf.Lovin && j.targetA.Pawn == b && j.targetB.Thing == doubleBed))
                                        && sharedOther.Count(j => j != null) >= Calls / 2 && sharedOther.All(j => j == null || (j.def == JobDefOf.Lovin && j.targetA.Pawn == a && j.targetB.Thing == doubleBed));
                        Outcome("shared-bed-vanilla-job", sharedOk && CompatPatches.Calls(CompatPatches.giverCalls, a) > 0,
                            Calls + " calls each: " + a.LabelShort + " gets " + Tally(shared) + "; " + b.LabelShort + " gets " + Tally(sharedOther)
                            + "; vanilla JobGiver_DoLovin patch ran " + CompatPatches.Calls(CompatPatches.giverCalls, a) + " times for " + a.LabelShort);

                        int giverBefore = CompatPatches.Calls(CompatPatches.giverCalls, c);
                        List<Job> separate = GiveMany(c);
                        bool separateOk = separate.Count(j => j != null) >= Calls / 2 && separate.All(j => j == null || (j.def.defName == "SRL_Lovin_Standard" && j.targetA.Pawn == d));
                        Outcome("separate-beds-srl-job", separateOk && CompatPatches.Calls(CompatPatches.giverCalls, c) == giverBefore,
                            Calls + " calls: " + c.LabelShort + " gets " + Tally(separate) + "; vanilla giver consulted " + (CompatPatches.Calls(CompatPatches.giverCalls, c) - giverBefore) + " times (expected 0)");

                        CompatPatches.vetoed.Add(a);
                        List<Job> vetoed = GiveMany(a);
                        CompatPatches.vetoed.Clear();
                        Outcome("shared-bed-veto-honored", vetoed.All(j => j == null),
                            "with a stand-in patch on JobGiver_DoLovin.TryGiveJob refusing " + a.LabelShort + ": " + Tally(vetoed) + " (expected only null)");

                        string sharedLine = a.LabelShort + " shares a bed with " + b.LabelShort + ", so vanilla's lovin' job giver decides: ";
                        int sharedGiven = DiagCount(sharedLine + "it gives vanilla's lovin' job."), sharedVetoed = DiagCount(sharedLine + "it gives no job, so no lovin'.");
                        int separateGiven = DiagCount(c.LabelShort + " gets this mod's lovin' job with " + d.LabelShort + ", in separate beds.");
                        Outcome("diagnostics-giver", sharedGiven >= Calls / 2 && sharedVetoed >= Calls / 2 && separateGiven >= Calls / 2,
                            "lines for the shared bed: given " + sharedGiven + ", vetoed " + sharedVetoed + "; separate beds given " + separateGiven
                            + "; last shared-bed line: " + LastDiag(sharedLine));

                        string roomA = D + "Room check: " + a.LabelShort + " lies in ", roomC = D + "Room check: " + c.LabelShort + " lies in ";
                        float mtbA = MtbHours(a);
                        int linesA = DiagCount(roomA);
                        MtbHours(a);
                        float mtbC = MtbHours(c);
                        string lastA = LastDiag(roomA), lastC = LastDiag(roomC);
                        bool roomOk = mtbA > 0f && mtbC > 0f && linesA >= 1 && DiagCount(roomA) == linesA
                                      && lastA.Contains("Lovers here who could have lovin' with them: " + b.LabelShort + " (same bed)") && lastA.Contains(e.LabelShort + " (not on this map)")
                                      && lastA.Contains("Chance to start: on average once every") && lastC.Contains(d.LabelShort + " (another bed)");
                        Outcome("diagnostics-room-check", roomOk, "unchanged check not logged again=" + (DiagCount(roomA) == linesA) + "; " + lastA + " || " + lastC);

                        // Only the chance changes (the same lovers in the same beds), through the stand-in patch on vanilla's
                        // GetLovinMtbHours: to none and back, then by a tenth (not logged) and by a half (logged). With no
                        // chance (an infinite interval, as vanilla gives a lover 14 or younger) the lover is ruled out, so
                        // there is no roll.
                        List<string> steps = new List<string>();
                        bool chanceOk = true;
                        void Step(string what, float factor, bool infinite, bool expectLogged)
                        {
                            CompatPatches.mtbFactor = factor;
                            CompatPatches.mtbInfinite = infinite;
                            int before = DiagCount(roomA);
                            float mtb = MtbHours(a);
                            bool logged = DiagCount(roomA) > before;
                            string last = LastDiag(roomA);
                            bool right = infinite
                                ? mtb < 0f && last.Contains("No lover here can have lovin' with them now")
                                  && last.Contains(b.LabelShort + " (no lovin' chance (vanilla's chance is zero for the pair): not for any of vanilla's reasons, so likely another mod)")
                                  && !last.Contains("Chance to start")
                                : last.EndsWith("Chance to start: on average once every " + mtb.ToString("0.0", CultureInfo.InvariantCulture) + " h.");
                            bool ok = logged == expectLogged && (!expectLogged || right);
                            chanceOk &= ok;
                            steps.Add(what + " (" + mtb.ToString("0.0", CultureInfo.InvariantCulture) + " h) " + (logged ? "logged" : "not logged") + (ok ? "" : " WRONG"));
                        }
                        Step("no chance", 1f, true, true);
                        Step("no chance again", 1f, true, false);
                        Step("back", 1f, false, true);
                        Step("x1.1", 1.1f, false, false);
                        Step("x1.5", 1.5f, false, true);
                        Step("x1.0", 1f, false, true);
                        CompatPatches.mtbFactor = 1f;
                        CompatPatches.mtbInfinite = false;
                        Outcome("diagnostics-room-check-chance", chanceOk, string.Join("; ", steps));

                        // The hourly check takes the lovin' interval the partner search worked out for the first partner,
                        // rather than asking vanilla's GetLovinMtbHours for it again: one call for a's one lover here.
                        CompatPatches.mtbCalls.Remove(a);
                        float interval = MtbHours(a);
                        int intervalCalls = CompatPatches.Calls(CompatPatches.mtbCalls, a);
                        float vanillaInterval = LovePartnerRelationUtility.GetLovinMtbHours(a, b);
                        Outcome("interval-once-per-lover", intervalCalls == 1 && Math.Abs(interval - vanillaInterval) < 0.0001f,
                            "the hourly check for " + a.LabelShort + " (one lover here, " + b.LabelShort + ") asked GetLovinMtbHours " + intervalCalls + " times (once expected) and gave "
                            + interval.ToString("0.00", CultureInfo.InvariantCulture) + " h; vanilla gives " + vanillaInterval.ToString("0.00", CultureInfo.InvariantCulture) + " h");

                        // Group lovin' rolled with only one partner who can join: the two try lovin' as a pair, so the
                        // couple in the shared bed get vanilla's job through vanilla's job giver, and the pair in separate
                        // beds this mod's pair job.
                        string loneLine = a.LabelShort + " rolled group lovin' (100% chance). " + b.LabelShort + " joins. Only " + b.LabelShort + " can join, so the two try lovin' as a pair.";
                        int giverBeforeLone = CompatPatches.Calls(CompatPatches.giverCalls, a), loneLinesBefore = DiagCount(loneLine);
                        List<Job> loneShared = GiveMany(a, 100), loneSeparate = GiveMany(c, 100);
                        bool loneOk = loneShared.All(j => j != null && j.def == JobDefOf.Lovin && j.targetA.Pawn == b && j.targetB.Thing == doubleBed)
                                      && loneSeparate.All(j => j != null && j.def.defName == "SRL_Lovin_Standard" && j.targetA.Pawn == d)
                                      && CompatPatches.Calls(CompatPatches.giverCalls, a) - giverBeforeLone == Calls && DiagCount(loneLine) - loneLinesBefore == Calls;
                        Outcome("lone-partner-group-roll", loneOk,
                            "at a group chance of 100%, " + Calls + " calls each: " + a.LabelShort + " gets " + Tally(loneShared) + "; " + c.LabelShort + " gets " + Tally(loneSeparate)
                            + "; vanilla JobGiver_DoLovin patch ran " + (CompatPatches.Calls(CompatPatches.giverCalls, a) - giverBeforeLone) + " times for " + a.LabelShort
                            + "; diagnostic lines \"" + loneLine + "\": " + (DiagCount(loneLine) - loneLinesBefore) + "; last: " + LastDiag(a.LabelShort + " rolled group lovin'"));

                        // The same roll while a mod patching vanilla's job giver refuses a: no job, and no message says the
                        // two have lovin'. The roll's message only says they try, and vanilla's giver's message says no job.
                        string noJobLine = sharedLine + "it gives no job, so no lovin'.";
                        int loneVetoBefore = DiagCount(loneLine), noJobBefore = DiagCount(noJobLine);
                        CompatPatches.vetoed.Add(a);
                        List<Job> loneVetoed = GiveMany(a, 100);
                        CompatPatches.vetoed.Clear();
                        int loneVetoLines = DiagCount(loneLine) - loneVetoBefore, noJobLines = DiagCount(noJobLine) - noJobBefore;
                        Outcome("lone-partner-veto", loneVetoed.All(j => j == null) && loneVetoLines == Calls && noJobLines == Calls,
                            "at a group chance of 100%, with the stand-in patch refusing " + a.LabelShort + ", " + Calls + " calls: " + Tally(loneVetoed) + " (expected only null); \""
                            + loneLine + "\" logged " + loneVetoLines + " times and \"" + noJobLine + "\" " + noJobLines + " times (" + Calls + " each expected); last: "
                            + LastDiag(a.LabelShort + " rolled group lovin'"));

                        // GetPartnersInMyRoom(Pawn), the one public method outside SameRoomLovinAPI that the README says
                        // keeps its signature. A mod built against it binds to this exact signature. GetMethod's binder also
                        // takes a parameter that a Pawn can be passed to, such as Thing, which a compiled caller doesn't bind
                        // to, so the parameter and return types are compared exactly.
                        MethodInfo lookup = ModType("SameRoomLovin.SRL_LovePartnerRelationUtility").GetMethod("GetPartnersInMyRoom", BindingFlags.Public | BindingFlags.Static,
                            null, new[] { typeof(Pawn) }, null);
                        string lookupSignature = lookup == null ? null
                            : lookup.ReturnType + " GetPartnersInMyRoom(" + string.Join(", ", lookup.GetParameters().Select(x => x.ParameterType.FullName)) + ")";
                        bool exactSignature = lookup != null && lookup.ReturnType == typeof(Dictionary<Pawn, Building_Bed>)
                                              && lookup.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(Pawn) });
                        Dictionary<Pawn, Building_Bed> foundA = null, foundC = null;
                        if (exactSignature)
                        {
                            foundA = (Dictionary<Pawn, Building_Bed>)lookup.Invoke(null, new object[] { a });
                            foundC = (Dictionary<Pawn, Building_Bed>)lookup.Invoke(null, new object[] { c });
                        }
                        string Found(Dictionary<Pawn, Building_Bed> found) => found == null ? "null" : string.Join(", ", found.Select(kv => kv.Key.LabelShort + " in " + kv.Value?.def.defName));
                        bool lookupOk = foundA != null && foundA.Count == 1 && foundA.TryGetValue(b, out Building_Bed bedOfB) && bedOfB == doubleBed
                                        && foundC != null && foundC.Count == 1 && foundC.TryGetValue(d, out Building_Bed bedOfD) && bedOfD == d.CurrentBed();
                        Outcome("partner-lookup-signature", exactSignature && lookupOk, lookup == null ? "public static GetPartnersInMyRoom(Pawn) not found"
                            : "found " + lookupSignature + (exactSignature ? "" : " (expected exactly Dictionary<Pawn, Building_Bed> GetPartnersInMyRoom(Pawn))") + "; for " + a.LabelShort + ": " + Found(foundA) + " (" + b.LabelShort + " in the double bed expected); for " + c.LabelShort + ": "
                              + Found(foundC) + " (" + d.LabelShort + " in its bed expected)");

                        // Beds that list each pawn in them twice, as another mod's bunk beds might: the room search finds
                        // each lover once, in its bed, the hourly check gives the usual interval, and the job giver still
                        // gives the pair job, with no exception. The exception is caught here, so that a build without the
                        // fix fails only this check.
                        Building_Bed bedOfC = c.CurrentBed(), bedOfDNow = d.CurrentBed();
                        int occupantsListed = 0, doubleErrorsBefore = ErrorCount();
                        float doubledMtbA = 0f, doubledMtbC = 0f;
                        Dictionary<Pawn, Building_Bed> doubledA = null, doubledC = null;
                        List<Job> doubledJobs = null;
                        string doubledProblem = null;
                        Dictionary<Pawn, Building_Bed> PartnersOf(Pawn p) => (Dictionary<Pawn, Building_Bed>)ModType("SameRoomLovin.SRL_LovePartnerRelationUtility")
                            .GetMethod("GetPartnersInMyRoom", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Pawn) }, null).Invoke(null, new object[] { p });
                        CompatPatches.PatchBeds();
                        try
                        {
                            CompatPatches.doubled.Add(doubleBed);
                            CompatPatches.doubled.Add(bedOfDNow);
                            occupantsListed = doubleBed.CurOccupants.Count();
                            doubledA = PartnersOf(a);
                            doubledC = PartnersOf(c);
                            doubledMtbA = MtbHours(a);
                            doubledMtbC = MtbHours(c);
                            doubledJobs = GiveMany(c);
                        }
                        catch (Exception ex)
                        {
                            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                            doubledProblem = inner.GetType().Name + ": " + inner.Message;
                        }
                        finally
                        {
                            CompatPatches.UnpatchBeds();
                        }
                        int doubleErrors = ErrorCount() - doubleErrorsBefore;
                        bool doubledOk = doubledProblem == null && occupantsListed == 4 && doubleBed.CurOccupants.Count() == 2
                                         && doubledA != null && doubledA.Count == 1 && doubledA.TryGetValue(b, out Building_Bed doubledBedOfB) && doubledBedOfB == doubleBed
                                         && doubledC != null && doubledC.Count == 1 && doubledC.TryGetValue(d, out Building_Bed doubledBedOfD) && doubledBedOfD == bedOfDNow
                                         && Math.Abs(doubledMtbA - LovePartnerRelationUtility.GetLovinMtbHours(a, b)) < 0.0001f
                                         && Math.Abs(doubledMtbC - LovePartnerRelationUtility.GetLovinMtbHours(c, d)) < 0.0001f
                                         && doubledJobs.Count(j => j != null) >= Calls / 2 && doubledJobs.All(j => j == null || (j.def.defName == "SRL_Lovin_Standard" && j.targetA.Pawn == d))
                                         && doubleErrors == 0;
                        Outcome("doubled-occupants", doubledOk,
                            (doubledProblem != null ? "threw " + doubledProblem + "; " : "") + "the double bed listed " + occupantsListed + " occupants (4 expected; 2 once unpatched: "
                            + doubleBed.CurOccupants.Count() + "); found for " + a.LabelShort + ": " + Found(doubledA) + "; for " + c.LabelShort + ": " + Found(doubledC)
                            + " (each lover once, in its bed, expected, " + c.LabelShort + "'s own bed being " + bedOfC?.def.defName + "); hourly intervals "
                            + doubledMtbA.ToString("0.00", CultureInfo.InvariantCulture) + " h and " + doubledMtbC.ToString("0.00", CultureInfo.InvariantCulture) + " h (vanilla's "
                            + LovePartnerRelationUtility.GetLovinMtbHours(a, b).ToString("0.00", CultureInfo.InvariantCulture) + " h and "
                            + LovePartnerRelationUtility.GetLovinMtbHours(c, d).ToString("0.00", CultureInfo.InvariantCulture) + " h expected); " + c.LabelShort + " gets "
                            + (doubledJobs == null ? "nothing (not reached)" : Tally(doubledJobs)) + "; " + doubleErrors + " error(s) logged");

                        // Beds that overlap, as another mod's might: the bed that comes first in the room also lists the lover
                        // lying in the other bed. The room search finds the lover in the bed it lies in, and the job giver
                        // still gives the pair job for separate beds. A build that keeps the first bed listing the lover
                        // takes the pair for one sharing a bed, and gives no job.
                        Room overlapRoom = bedOfC.GetRoom();
                        List<Building_Bed> roomBeds = overlapRoom.ContainedBeds.ToList();
                        bool cFirst = roomBeds.IndexOf(bedOfC) < roomBeds.IndexOf(bedOfDNow);
                        Pawn overlapStarter = cFirst ? c : d, overlapLover = cFirst ? d : c;
                        Building_Bed starterBed = cFirst ? bedOfC : bedOfDNow, loverBed = cFirst ? bedOfDNow : bedOfC;
                        bool overlapListed = false;
                        int overlapErrorsBefore = ErrorCount();
                        Dictionary<Pawn, Building_Bed> overlapFound = null;
                        List<Job> overlapJobs = null;
                        string overlapProblem = null;
                        CompatPatches.PatchBeds();
                        try
                        {
                            CompatPatches.alsoLists[starterBed] = overlapLover;
                            overlapListed = starterBed.CurOccupants.Contains(overlapLover);
                            overlapFound = PartnersOf(overlapStarter);
                            overlapJobs = GiveMany(overlapStarter);
                        }
                        catch (Exception ex)
                        {
                            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                            overlapProblem = inner.GetType().Name + ": " + inner.Message;
                        }
                        finally
                        {
                            CompatPatches.UnpatchBeds();
                        }
                        int overlapErrors = ErrorCount() - overlapErrorsBefore;
                        bool indoors = overlapRoom.ProperRoom && !overlapRoom.PsychologicallyOutdoors;
                        bool overlapOk = overlapProblem == null && indoors && overlapListed && !starterBed.CurOccupants.Contains(overlapLover)
                                         && overlapFound != null && overlapFound.Count == 1 && overlapFound.TryGetValue(overlapLover, out Building_Bed overlapBed) && overlapBed == loverBed
                                         && overlapJobs.Count(j => j != null) >= Calls / 2
                                         && overlapJobs.All(j => j == null || (j.def.defName == "SRL_Lovin_Standard" && j.targetA.Pawn == overlapLover))
                                         && overlapErrors == 0;
                        Outcome("overlapping-beds", overlapOk,
                            (overlapProblem != null ? "threw " + overlapProblem + "; " : "") + overlapStarter.LabelShort + "'s bed, before " + overlapLover.LabelShort + "'s among the room's " + roomBeds.Count + " beds"
                            + (indoors ? "" : " (not an indoor room, so not the order the mod uses)") + ", also listed " + overlapLover.LabelShort + "=" + overlapListed
                            + "; found for " + overlapStarter.LabelShort + ": " + Found(overlapFound) + " (" + overlapLover.LabelShort + " in its own " + loverBed.def.defName + " expected); "
                            + overlapStarter.LabelShort + " gets " + (overlapJobs == null ? "nothing (not reached)" : Tally(overlapJobs)) + " (the pair job with " + overlapLover.LabelShort
                            + " expected); " + overlapErrors + " error(s) logged");

                        // The same with a bed that is passed over: the double bed, a hospital bed for this check only, also
                        // lists the lover lying in its own bed. The room check says the lover could have lovin', and doesn't
                        // list it as ruled out too, while a lover who does lie in the hospital bed is ruled out for it. The
                        // field is set directly, as the game's own setter would take the bed from its owners.
                        FieldInfo medical = typeof(Building_Bed).GetField("medicalInt", BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new Exception("Building_Bed.medicalInt not found");
                        MethodInfo findPartners = ModType("SameRoomLovin.SRL_LovePartnerRelationUtility").GetMethod("FindPartnersInMyRoom", BindingFlags.NonPublic | BindingFlags.Static)
                            ?? throw new Exception("FindPartnersInMyRoom not found");
                        Dictionary<Pawn, string> hospitalRuledOut = new Dictionary<Pawn, string>(), patientRuledOut = new Dictionary<Pawn, string>();
                        Dictionary<Pawn, Building_Bed> hospitalFound = null;
                        bool hospitalListed = false;
                        string hospitalLine = "(none)", hospitalProblem = null;
                        CompatPatches.PatchBeds();
                        try
                        {
                            medical.SetValue(doubleBed, true);
                            CompatPatches.alsoLists[doubleBed] = overlapLover;
                            hospitalListed = doubleBed.Medical && doubleBed.CurOccupants.Contains(overlapLover);
                            findPartners.Invoke(null, new object[] { a, patientRuledOut, null });
                            hospitalFound = (Dictionary<Pawn, Building_Bed>)findPartners.Invoke(null, new object[] { overlapStarter, hospitalRuledOut, null });
                            SRLLogMark hospitalMark = new SRLLogMark();
                            // An interval unlike any real one: the room check is logged only when its text or its chance changes.
                            ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("RoomCheck", BindingFlags.Public | BindingFlags.Static)
                                .Invoke(null, new object[] { overlapStarter, hospitalFound, hospitalRuledOut, null, 100000f });
                            hospitalLine = hospitalMark.Last(D, "Room check: " + overlapStarter.LabelShort + " lies in ");
                        }
                        catch (Exception ex)
                        {
                            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                            hospitalProblem = inner.GetType().Name + ": " + inner.Message;
                        }
                        finally
                        {
                            medical.SetValue(doubleBed, false);
                            CompatPatches.UnpatchBeds();
                        }
                        bool patientOk = patientRuledOut.Count == 1 && patientRuledOut.TryGetValue(b, out string patientReason) && patientReason == "in a hospital bed";
                        Outcome("overlapping-hospital-bed", hospitalProblem == null && hospitalListed && patientOk && hospitalRuledOut.Count == 0
                                                            && hospitalFound != null && hospitalFound.Count == 1 && hospitalFound.TryGetValue(overlapLover, out Building_Bed hospitalLoverBed) && hospitalLoverBed == loverBed
                                                            && hospitalLine.Contains("Lovers here who could have lovin' with them: " + overlapLover.LabelShort + " (another bed)") && !hospitalLine.Contains("Ruled out"),
                            (hospitalProblem != null ? "threw " + hospitalProblem + "; " : "") + "a hospital bed also listed " + overlapLover.LabelShort + "=" + hospitalListed + "; found for " + overlapStarter.LabelShort + ": "
                            + Found(hospitalFound) + "; ruled out: " + (hospitalRuledOut.Count == 0 ? "no one" : string.Join(", ", hospitalRuledOut.Select(kv => kv.Key.LabelShort + " (" + kv.Value + ")")))
                            + " (no one expected); for " + a.LabelShort + ", in that bed: " + (patientRuledOut.Count == 0 ? "no one" : string.Join(", ", patientRuledOut.Select(kv => kv.Key.LabelShort + " (" + kv.Value + ")")))
                            + " (" + b.LabelShort + " expected); " + hospitalLine);

                        // A saved job whose def didn't load (removed with its mod) has none until the game ends it. The
                        // diagnostic lines that say what a pawn is doing must still describe it rather than throw.
                        Job jobBefore = b.jobs.curJob;
                        string doingNoDef = null, noDefProblem = null;
                        b.jobs.curJob = new Job();
                        try
                        {
                            doingNoDef = (string)ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Doing", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { b });
                        }
                        catch (Exception ex)
                        {
                            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                            noDefProblem = inner.GetType().Name + ": " + inner.Message;
                        }
                        finally
                        {
                            b.jobs.curJob = jobBefore;
                        }
                        Outcome("doing-job-without-def", noDefProblem == null && doingNoDef == "doing an unknown job",
                            "with a job that has no def, " + b.LabelShort + " is described as " + (noDefProblem != null ? "nothing: it threw " + noDefProblem : "\"" + doingNoDef + "\"")
                            + " (\"doing an unknown job\" expected); job put back=" + (b.jobs.curJob == jobBefore));

                        Job start = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(a)).FirstOrDefault(j => j != null);
                        Job startSeparate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c)).FirstOrDefault(j => j != null);
                        if (start == null || startSeparate == null) { Finish("the giver gave no job to start: shared=" + start?.def.defName + " separate=" + startSeparate?.def.defName); return; }
                        CompatPatches.cooldownCalls.Clear();
                        a.jobs.StartJob(start, JobCondition.InterruptForced);
                        c.jobs.StartJob(startSeparate, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        bool vanillaPair = a.CurJobDef == JobDefOf.Lovin && b.CurJobDef == JobDefOf.Lovin && a.jobs.curDriver?.GetType() == typeof(JobDriver_Lovin) && b.jobs.curDriver?.GetType() == typeof(JobDriver_Lovin)
                                           && b.CurJob.targetA.Pawn == a && b.CurJob.targetB.Thing == doubleBed;
                        bool modPair = c.CurJobDef?.defName == "SRL_Lovin_Standard" && d.CurJobDef?.defName == "SRL_Lovin_Standard";
                        Outcome("lovin-running", vanillaPair && modPair,
                            string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName + "/" + p.jobs.curDriver?.GetType().Name + " with " + p.CurJob?.targetA.Pawn?.LabelShort + " in " + p.CurJob?.targetB.Thing?.def.defName)));
                        if (!vanillaPair || !modPair) { Finish("lovin' did not run as expected"); return; }
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 4000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 4000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        bool sharedOutcome = Remembers(a, b) && Remembers(b, a) && a.mindState.canLovinTick > Now && b.mindState.canLovinTick > Now;
                        Outcome("shared-bed-outcome", sharedOutcome && CompatPatches.Calls(CompatPatches.cooldownCalls, a) == 1 && CompatPatches.Calls(CompatPatches.cooldownCalls, b) == 1,
                            "memories " + Remembers(a, b) + "/" + Remembers(b, a) + "; cooldowns set " + (a.mindState.canLovinTick > Now) + "/" + (b.mindState.canLovinTick > Now)
                            + "; stand-in cooldown patch (VE Highmate's hook) ran " + CompatPatches.Calls(CompatPatches.cooldownCalls, a) + "/" + CompatPatches.Calls(CompatPatches.cooldownCalls, b) + " times (expected 1 each)");
                        bool separateOutcome = Remembers(c, d) && Remembers(d, c) && c.mindState.canLovinTick > Now && d.mindState.canLovinTick > Now;
                        Outcome("separate-beds-cooldown-patch", separateOutcome && CompatPatches.Calls(CompatPatches.cooldownCalls, c) == 1 && CompatPatches.Calls(CompatPatches.cooldownCalls, d) == 1,
                            "memories " + Remembers(c, d) + "/" + Remembers(d, c) + "; cooldowns set " + (c.mindState.canLovinTick > Now) + "/" + (d.mindState.canLovinTick > Now)
                            + "; stand-in cooldown patch ran " + CompatPatches.Calls(CompatPatches.cooldownCalls, c) + "/" + CompatPatches.Calls(CompatPatches.cooldownCalls, d) + " times through the mod's own job (expected 1 each)");
                        string[] lovinLines =
                        {
                            c.LabelShort + " starts lovin' with " + d.LabelShort + ", in separate beds, for ",
                            c.LabelShort + "'s lovin' with " + d.LabelShort + " ended: Succeeded; " + d.LabelShort + " is now doing ",
                            d.LabelShort + "'s lovin' with " + c.LabelShort + " ended: ",
                            c.LabelShort + " gets lovin' with " + d.LabelShort + ": next lovin' in ",
                            d.LabelShort + " gets lovin' with " + c.LabelShort + ": next lovin' in ",
                        };
                        List<string> missingLines = lovinLines.Where(x => DiagCount(x) == 0).ToList();
                        Outcome("diagnostics-lovin-lines", missingLines.Count == 0,
                            (missingLines.Count == 0 ? "start, end and outcome lines logged" : "missing: " + string.Join(" | ", missingLines))
                            + "; e.g. " + LastDiag(c.LabelShort + " gets lovin' with ") + " || " + LastDiag(d.LabelShort + "'s lovin' with "));
                        ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").SetValue(null, false);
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
            foreach (string e in Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + e);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=compat tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
