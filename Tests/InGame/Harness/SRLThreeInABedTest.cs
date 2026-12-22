using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Beds for three: vanilla's lovin' job giver decides about the first of a pawn's lovers lying in the bed, who may not
    // be the partner this mod's job giver chose. In the first bed, A (first spot), B (second) and C (third) are all
    // lovers; the job giver is called with no group lovin'. Two scenarios:
    //
    // `threeinabed`: Three in a Bed (ToumanLin.ThreeInABed), with Harmony. A double bed with its extra sleeper switched on
    // holds three, the third on a spot at the bed's foot that comes after the bed's own sleeping spots. While this mod
    // asks vanilla's job giver, the bed lists the partner this mod chose first, so vanilla's job giver, and the test's
    // patch on it, decide about that partner.
    //   extra-spot: the bed has three sleeping spots, the three lie on them in that order, and vanilla's job giver
    //     decides about B for A and about A for C when this mod isn't asking.
    //   first-lover-on-cooldown: B is on lovin' cooldown, so this mod chooses C for A; vanilla's job giver gives its
    //     own job with C, and A gets that job.
    //   extra-sleeper-starts: A is on lovin' cooldown; C gets vanilla's own job with B.
    //   first-lover-ruled-out: a partner check (SameRoomLovinAPI) rules B out for A, and the test's patch stops
    //     vanilla's job with B, as ReSplice: Charmweavers' does for a partner without libido; vanilla's job giver
    //     decides about C, so the patch has nothing to stop, and A gets vanilla's own job with C.
    //   first-lover-no-lovin-chance: B is starving, so this mod's room search leaves B out (vanilla gives the pair no
    //     lovin' chance), and the patch stops vanilla's job with B; the same.
    //   starter-veto-kept: the patch stops vanilla's job giver for A, as another mod's rule for the pawn might, while B
    //     and C can have lovin'; A gets no job, whichever partner was chosen, and vanilla's job giver decided about
    //     that partner each time. Asked until each partner has been chosen, at least 20 and at most 300 times, so the
    //     random choice doesn't fail it by chance, with the game's debug setting for always lovin' on, which gives
    //     every pair the same lovin' chance and so each partner the same odds.
    //   starter-veto-first-lover-ruled-out: the same with B ruled out for A, so the partner is always C.
    //   chosen-partner-veto-kept: B is ruled out for A, and the patch stops vanilla's job with C; A gets no job.
    //   passthrough-order-kept: the same, with a test patch on the bed's list of occupants that rebuilds it in claim
    //     order, a postfix returning the list (Harmony runs those after every postfix that returns nothing).
    //   nested-query-veto-kept: B is ruled out for A, H for G in the second bed, and while vanilla's job giver is
    //     asked about A, the patch asks this mod about G and stops vanilla's job with I; A gets vanilla's own job with
    //     C, G no job, as vanilla's job giver decided about I.
    //   other-lover-retargeted: B is ruled out for A, and the patch gives a job with B in place of vanilla's (as a mod
    //     choosing a lover by its own rules might), with a field set; A gets that same job, turned to C.
    //   occupant-order-kept: afterward, the beds list their occupants in their own order again.
    //   report-line: the diagnostic report says the chosen lover is listed first.
    //
    // `widebed`: a bed three spots wide from a test mod (srltest.widebed), as a mod can add with XML alone, without
    // Harmony, so no mod can patch vanilla's job giver and it decides about the first lover.
    //   wide-bed-spots: as extra-spot.
    //   first-lover-on-cooldown: B is on lovin' cooldown, so vanilla's job giver gives A no job; A gets vanilla's
    //     lovin' job with C from this mod.
    //   third-spot-starts: A is on lovin' cooldown; C gets vanilla's lovin' job with B.
    //   first-lover-retargeted: a partner check rules B out for A; vanilla's job giver gives its job with B, and A
    //     gets it turned to C.
    //   report-line: the diagnostic report says Harmony isn't loaded.
    //
    // Both, then:
    //   lovin-running, lovin-outcomes: A's job with C runs, C on the third spot, and A and C remember lovin' with each
    //     other, B with nobody.
    //   group-of-three: in the second bed, G (first spot) has group lovin' with H and I (third spot), and each
    //     remembers lovin' with the other two.
    // Needs diagnostic logging on in the scratch settings; `threeinabed` needs Harmony and Three in a Bed loaded before
    // this mod, `widebed` the test mod and no Harmony.
    public class SRLThreeInABedTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string Owner = "srltest.threeinabed";
        private const int Calls = 20;
        private const int MaxCalls = 300;
        private const string Gives = ", so vanilla's lovin' job giver decides: it gives vanilla's lovin' job.";
        private const string NoJob = ", so vanilla's lovin' job giver decides: it gives no job, so no lovin'.";

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active, wide;
        private readonly string scenario;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, g, h, i;
        private Building_Bed bed1, bed2;
        private static bool checkRegistered;
        // The pairs the test's partner check rules out: each starter with its partner.
        private static readonly List<(Pawn starter, Pawn partner)> ruled = new List<(Pawn starter, Pawn partner)>();

        public SRLThreeInABedTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out scenario) && (scenario == "threeinabed" || scenario == "widebed") && !SRLTestPrereq.Skipped;
            wide = scenario == "widebed";
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static bool Remembers(Pawn p, Pawn other) =>
            p.needs?.mood?.thoughts?.memories?.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.otherPawn == other) ?? false;
        private static string RememberedList(Pawn p) =>
            p.LabelShort + " remembers [" + string.Join(", ", p.needs?.mood?.thoughts?.memories?.Memories.Where(m => m.def == ThoughtDefOf.GotSomeLovin).Select(m => m.otherPawn?.LabelShort) ?? Enumerable.Empty<string>()) + "]";

        private static int Slot(Pawn p)
        {
            p.CurrentBed(out int? slot);
            return slot ?? -1;
        }

        private static string PartnerCheck(Pawn pawn, Pawn partner) => ruled.Contains((pawn, partner)) ? "ruled out by the test" : null;

        private static void SetGroupChance(int chance) =>
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, chance);

        private static Job GiveLovinJob(Pawn pawn)
        {
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        private static string JobText(Job job) => job == null ? "no job" : job.def.defName + " with " + job.targetA.Thing?.LabelShort + " in " + job.targetB.Thing?.LabelShort;

        private static string Got(Pawn pawn, List<Job> jobs) =>
            pawn.LabelShort + " got " + string.Join(", ", jobs.GroupBy(JobText).Select(x => x.Count() + "x " + x.Key)) + " in " + jobs.Count + " calls";

        // How many times a diagnostic line starting with text was logged since the mark.
        private static int Logged(SRLLogMark mark, string text) => mark.Count(m => m.text.StartsWith(D + text, StringComparison.Ordinal));

        // The line about the bed in the hooks part of the diagnostic report.
        private static string ReportLine() =>
            ((IEnumerable<string>)ModType("SameRoomLovin.SRL_ModHooks").GetProperty("Status", BindingFlags.Public | BindingFlags.Static).GetValue(null))
            .FirstOrDefault(l => l.StartsWith("Beds for three or more: ", StringComparison.Ordinal)) ?? "(none)";

        private bool AllWith(List<Job> jobs, Pawn partner) => jobs.Count == Calls && jobs.All(j => j?.def == JobDefOf.Lovin && j.targetA.Thing == partner && j.targetB.Thing == bed1);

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
            // Held on cooldown until the harness asks for lovin' itself, so no lovin' gets in first.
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
            ModContentPack beds = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == (wide ? "srltest.widebed" : "toumanlin.threeinabed"));
            if (srl == null || beds == null) { Finish("missing mods: srl=" + (srl != null) + " " + (wide ? "widebed" : "threeinabed") + "=" + (beds != null)); return; }
            bool harmony = GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony") != null;
            if (harmony == wide) { Finish("Harmony is " + (harmony ? "" : "not ") + "loaded, which this scenario doesn't expect"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies.Concat(beds.assemblies.loadedAssemblies))
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            if (!wide) Log.Message(P + "Three in a Bed " + beds.ModMetaData.ModVersion + " root=" + beds.RootDir + " folders=" + string.Join(" | ", beds.foldersToLoadDescendingOrder));
            Log.Message(P + "running mods: " + string.Join(", ", LoadedModManager.RunningModsListForReading.Select(m => m.PackageIdPlayerFacing)));
            DebugSettings.alwaysDoLovin = false;

            List<string> startupErrors = Errors().Select(m => m.text.Split('\n')[0]).ToList();
            Outcome("startup-no-errors", startupErrors.Count == 0, startupErrors.Count + " error(s) before the test" + (startupErrors.Count == 0 ? "" : ": " + string.Join(" | ", startupErrors.Take(5))));
            runErrorBaseline = Errors().Count;
            if (!checkRegistered)
            {
                ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("AddPartnerCheck", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { Owner, new Func<Pawn, Pawn, string>(PartnerCheck) });
                if (!wide) GiverPatch.Apply();
                checkRegistered = true;
            }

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
            Building_Bed SpawnBed(int minX)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(wide ? "SRLTest_TripleBed" : "DoubleBed");
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(def, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                // A bed's position is its middle cell across, rounded down. A bed over a wall replaces it, and a colonist
                // could then come in to tend one of the lovers, reserving them.
                GenSpawn.Spawn(bed, new IntVec3(minX + (def.size.x - 1) / 2, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                if (!bed.OccupiedRect().Cells.All(rect.ContractedBy(1).Contains))
                    throw new Exception(def.defName + " at " + bed.OccupiedRect() + " is not inside the room's walls " + rect);
                if (!wide)
                {
                    // Three in a Bed's own "extra sleeper" toggle.
                    ThingComp comp = bed.AllComps.FirstOrDefault(x2 => x2.GetType().FullName == "ThreeInABed.CompThreeInABed")
                                     ?? throw new Exception("the double bed has no Three in a Bed comp");
                    comp.GetType().GetMethod("ToggleExtraSleepers", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(comp, null);
                }
                return bed;
            }
            bed1 = SpawnBed(rect.minX + 1);
            bed2 = SpawnBed(rect.minX + 5);
            a = MakePawn(map, bed1.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, bed1.GetSleepingSlotPos(1), Gender.Female);
            c = MakePawn(map, bed1.GetSleepingSlotPos(2), Gender.Female);
            g = MakePawn(map, bed2.GetSleepingSlotPos(0), Gender.Male);
            h = MakePawn(map, bed2.GetSleepingSlotPos(1), Gender.Female);
            i = MakePawn(map, bed2.GetSleepingSlotPos(2), Gender.Female);
            foreach ((Pawn x, Pawn y) in new[] { (a, b), (a, c), (b, c), (g, h), (g, i), (h, i) })
                x.relations.AddDirectRelation(PawnRelationDefOf.Lover, y);

            string bedBans = SRLTestIdeo.ClearBedSharingBans(pawns);
            Building_Bed[] beds2 = { bed1, bed1, bed1, bed2, bed2, bed2 };
            // Claimed in spot order: each owner gets the spot of its place among the owners.
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds2[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds2[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + ", " + b.LabelShort + " and " + c.LabelShort + " share one " + bed1.def.defName
                + (wide ? "" : " with an extra sleeper") + ", " + g.LabelShort + ", " + h.LabelShort + " and " + i.LabelShort + " another; all lovers within each bed. " + bedBans);
            NextStage(Stage.Wait);
        }

        private void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.Wait:
                    if (t < 60 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    if (pawns.Any(p => p.CurrentBed() == null))
                    {
                        Finish("pawns not in bed: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null) + " (" + p.CurJobDef?.defName + " at " + p.Position
                            + (p.Spawned ? "" : ", not spawned") + (p.Downed ? ", downed" : "") + (p.InMentalState ? ", " + p.MentalStateDef?.defName : "") + ")"))
                            + "; beds at " + bed1.Position + " and " + bed2.Position + ", spots " + string.Join(" ", Enumerable.Range(0, 3).Select(k => bed1.GetSleepingSlotPos(k).ToString())));
                        return;
                    }
                    RunChecks();
                    if (!finished) NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        bool running = a.CurJobDef == JobDefOf.Lovin && c.CurJobDef == JobDefOf.Lovin && c.CurJob.targetA.Thing == a && !InLovin(b) && Slot(c) == 2
                                       && g.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && h.CurJobDef?.defName == "SRL_Lovin_Group_Secondary"
                                       && i.CurJobDef?.defName == "SRL_Lovin_Group_Secondary" && Slot(i) == 2;
                        Outcome("lovin-running", running, string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName + " spot " + Slot(p)))
                            + "; " + c.LabelShort + "'s job with " + c.CurJob?.targetA.Thing?.LabelShort + " (expected vanilla's lovin' for " + a.LabelShort + " and " + c.LabelShort
                            + ", " + c.LabelShort + " on the third spot, and the group in the other bed)");
                        if (!running) { Finish("lovin' did not run as expected"); return; }
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                    Outcome("lovin-outcomes", Remembers(a, c) && Remembers(c, a) && !Remembers(a, b) && !Remembers(b, a) && !Remembers(b, c) && !Remembers(c, b),
                        RememberedList(a) + ", " + RememberedList(b) + ", " + RememberedList(c) + " (expected " + a.LabelShort + " and " + c.LabelShort + " each other, "
                        + b.LabelShort + " nobody)");
                    Outcome("group-of-three", Remembers(g, h) && Remembers(g, i) && Remembers(h, g) && Remembers(h, i) && Remembers(i, g) && Remembers(i, h),
                        RememberedList(g) + ", " + RememberedList(h) + ", " + RememberedList(i) + " (expected each the other two)");
                    List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                    Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    Finish("all stages ran");
                    return;
            }
        }

        private string BedOrder() =>
            "beds' occupants " + string.Join(", ", bed1.CurOccupants.Select(p => p.LabelShort)) + " and " + string.Join(", ", bed2.CurOccupants.Select(p => p.LabelShort)) + "; vanilla decides about "
            + LovePartnerRelationUtility.GetPartnerInMyBed(a)?.LabelShort + " for " + a.LabelShort + " and " + LovePartnerRelationUtility.GetPartnerInMyBed(c)?.LabelShort
            + " for " + c.LabelShort;

        private bool BedOrderAsClaimed() =>
            bed1.CurOccupants.SequenceEqual(new[] { a, b, c }) && bed2.CurOccupants.SequenceEqual(new[] { g, h, i }) && LovePartnerRelationUtility.GetPartnerInMyBed(a) == b
            && LovePartnerRelationUtility.GetPartnerInMyBed(c) == a;

        // The job giver's checks, all in one tick, so no pawn's own think tree starts lovin' in between.
        private void RunChecks()
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
            SetGroupChance(0);

            Outcome(wide ? "wide-bed-spots" : "extra-spot", bed1.SleepingSlotsCount == 3 && bed2.SleepingSlotsCount == 3 && Slot(a) == 0 && Slot(b) == 1 && Slot(c) == 2
                                                           && Slot(g) == 0 && Slot(h) == 1 && Slot(i) == 2 && BedOrderAsClaimed(),
                "sleeping spots " + bed1.SleepingSlotsCount + " and " + bed2.SleepingSlotsCount + "; spots " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + Slot(p)))
                + "; " + BedOrder() + " (expected 3 spots each, in claim order, and " + b.LabelShort + ", then " + a.LabelShort + ")");

            if (wide) RunFallbackChecks();
            else RunListingChecks();

            string report = ReportLine();
            Outcome("report-line", report.StartsWith("Beds for three or more: " + (wide ? "Harmony not loaded" : "active"), StringComparison.Ordinal), report);

            // Lovin' that runs: A with C, as B is ruled out for A (B is then held on cooldown, so it starts no lovin' of
            // its own); and group lovin' in the second bed.
            ruled.Add((a, b));
            Job pair = GiveLovinJob(a);
            ruled.Clear();
            b.mindState.canLovinTick = Now + 1000000;
            SetGroupChance(100);
            Job group = GiveLovinJob(g);
            SetGroupChance(0);
            List<Pawn> joined = group?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
            if (pair?.def != JobDefOf.Lovin || pair.targetA.Thing != c || group?.def.defName != "SRL_Lovin_Group_Primary" || joined.Count != 2 || !joined.Contains(h) || !joined.Contains(i))
            {
                Finish("the job giver gave no lovin' to run: " + a.LabelShort + " got " + JobText(pair) + "; " + g.LabelShort + " got " + group?.def.defName + " with "
                    + string.Join(", ", joined.Select(p => p?.LabelShort)));
                return;
            }
            a.jobs.StartJob(pair, JobCondition.InterruptForced);
            g.jobs.StartJob(group, JobCondition.InterruptForced);
        }

        // Three in a Bed, with Harmony: the bed lists the chosen partner first while this mod asks vanilla's job giver.
        private void RunListingChecks()
        {
            int Held() => Now + 1000000;
            List<Job> Ask(Pawn pawn) => Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(pawn)).ToList();
            bool AskedAbout(Pawn partner) => GiverPatch.asked.Count == Calls && GiverPatch.asked.All(p => p == partner);
            bool Vanillas(List<Job> jobs) => GiverPatch.given.Count == Calls && jobs.Select((j, k) => j != null && ReferenceEquals(j, GiverPatch.given[k])).All(x => x);
            string Detail(Pawn pawn, List<Job> jobs) => Got(pawn, jobs) + "; vanilla's job giver gave its job with "
                + string.Join(", ", GiverPatch.asked.GroupBy(p => p?.LabelShort ?? "nobody").Select(x => x.Count() + "x " + x.Key)) + " (the test's patch stopped " + GiverPatch.vetoed
                + "); the jobs given " + (Vanillas(jobs) ? "are" : "are not all") + " vanilla's own";

            // The first lover vanilla's job giver would decide about is on cooldown.
            SRLLogMark mark = new SRLLogMark();
            b.mindState.canLovinTick = Held();
            GiverPatch.Reset();
            List<Job> jobs = Ask(a);
            int logged = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + Gives);
            Outcome("first-lover-on-cooldown", AllWith(jobs, c) && Vanillas(jobs) && AskedAbout(c) && logged == Calls,
                b.LabelShort + " on cooldown; " + Detail(a, jobs) + "; logged " + logged + "x that it gives vanilla's job with " + c.LabelShort);
            b.mindState.canLovinTick = -1;

            // The extra sleeper starts, and the lover on the first spot is on cooldown.
            mark = new SRLLogMark();
            a.mindState.canLovinTick = Held();
            GiverPatch.Reset();
            jobs = Ask(c);
            logged = Logged(mark, c.LabelShort + " shares a bed with " + b.LabelShort + Gives);
            Outcome("extra-sleeper-starts", jobs.All(j => j?.def == JobDefOf.Lovin && j.targetA.Thing == b && j.targetB.Thing == bed1) && Vanillas(jobs) && AskedAbout(b) && logged == Calls,
                a.LabelShort + " on cooldown; " + Detail(c, jobs) + "; logged " + logged + "x that it gives vanilla's job with " + b.LabelShort);
            a.mindState.canLovinTick = -1;

            // A partner check rules out the first lover, and a patch on vanilla's job giver stops its job with that lover,
            // as Charmweavers' does for one without libido.
            ruled.Add((a, b));
            GiverPatch.Reset();
            GiverPatch.vetoTarget = b;
            jobs = Ask(a);
            Outcome("first-lover-ruled-out", AllWith(jobs, c) && Vanillas(jobs) && AskedAbout(c) && GiverPatch.vetoed == 0,
                b.LabelShort + " ruled out for " + a.LabelShort + ", the test's patch stops vanilla's job with " + b.LabelShort + "; " + Detail(a, jobs));
            ruled.Clear();

            // The first lover has no lovin' chance (starving), and the patch stops vanilla's job with it.
            GiverPatch.Reset();
            GiverPatch.vetoTarget = b;
            b.needs.food.CurLevel = 0f;
            bool starving = b.needs.food.Starving;
            jobs = Ask(a);
            b.needs.food.CurLevel = b.needs.food.MaxLevel;
            Outcome("first-lover-no-lovin-chance", starving && AllWith(jobs, c) && Vanillas(jobs) && AskedAbout(c) && GiverPatch.vetoed == 0,
                b.LabelShort + " starving=" + starving + ", the test's patch stops vanilla's job with " + b.LabelShort + "; " + Detail(a, jobs));
            GiverPatch.vetoTarget = null;

            // A patch on vanilla's job giver stops the starting pawn's lovin', and both lovers are free. This mod chooses
            // between them at random, so it is asked until vanilla's job giver has decided about each, at least Calls and
            // at most MaxCalls times: after 20 calls one of the two is still left out in about 1 run in 500,000, after 300
            // practically never. Those odds are for equal chances, but this mod picks each lover by its chance of lovin'
            // with A, which vanilla works out from their ages, looks and opinions, and which can differ hundreds of times
            // over: one lover could then be left out, or chosen 100 times in a row, past the 99 repeats the game counts of
            // a log line. So the game's debug setting for always lovin' is on while A asks, and vanilla gives every pair the
            // same chance. The chance scenario checks the weighted choice.
            mark = new SRLLogMark();
            GiverPatch.Reset();
            GiverPatch.vetoStarter = a;
            jobs = new List<Job>();
            bool alwaysDoLovin = DebugSettings.alwaysDoLovin;
            DebugSettings.alwaysDoLovin = true;
            try
            {
                while (jobs.Count < MaxCalls && (jobs.Count < Calls || !GiverPatch.asked.Contains(b) || !GiverPatch.asked.Contains(c)))
                    jobs.Add(GiveLovinJob(a));
            }
            finally { DebugSettings.alwaysDoLovin = alwaysDoLovin; }
            int withB = Logged(mark, a.LabelShort + " shares a bed with " + b.LabelShort + NoJob);
            int withC = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + NoJob);
            Outcome("starter-veto-kept", jobs.All(j => j == null) && GiverPatch.vetoed == jobs.Count && withB > 0 && withC > 0 && withB + withC == jobs.Count
                                         && GiverPatch.asked.Count(p => p == b) == withB && GiverPatch.asked.Count(p => p == c) == withC,
                "the test's patch stops vanilla's job giver for " + a.LabelShort + "; " + Detail(a, jobs) + "; no job with " + b.LabelShort + " chosen " + withB + "x, with "
                + c.LabelShort + " " + withC + "x (expected no jobs, each partner chosen at least once, and vanilla's job giver deciding about the one chosen)");

            // The same, with the first lover ruled out by a partner check: the partner is always C.
            mark = new SRLLogMark();
            ruled.Add((a, b));
            GiverPatch.Reset();
            jobs = Ask(a);
            withC = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + NoJob);
            Outcome("starter-veto-first-lover-ruled-out", jobs.All(j => j == null) && GiverPatch.vetoed == Calls && AskedAbout(c) && withC == Calls,
                b.LabelShort + " ruled out for " + a.LabelShort + ", the test's patch stops vanilla's job giver for " + a.LabelShort + "; " + Detail(a, jobs)
                + "; logged " + withC + "x that it gives no job with " + c.LabelShort);
            GiverPatch.vetoStarter = null;

            // The first lover is ruled out, and the patch stops vanilla's job with the partner this mod chose.
            mark = new SRLLogMark();
            GiverPatch.Reset();
            GiverPatch.vetoTarget = c;
            jobs = Ask(a);
            withC = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + NoJob);
            Outcome("chosen-partner-veto-kept", jobs.All(j => j == null) && GiverPatch.vetoed == Calls && AskedAbout(c) && withC == Calls,
                b.LabelShort + " ruled out for " + a.LabelShort + ", the test's patch stops vanilla's job with " + c.LabelShort + "; " + Detail(a, jobs)
                + "; logged " + withC + "x that it gives no job with " + c.LabelShort);

            // The same, with another mod's patch on the bed's list that rebuilds it in claim order.
            mark = new SRLLogMark();
            GiverPatch.Reset();
            GiverPatch.claimOrder = true;
            jobs = Ask(a);
            GiverPatch.claimOrder = false;
            withC = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + NoJob);
            Outcome("passthrough-order-kept", jobs.All(j => j == null) && GiverPatch.vetoed == Calls && AskedAbout(c) && withC == Calls && GiverPatch.rebuilt > 0,
                b.LabelShort + " ruled out for " + a.LabelShort + ", the test's patch stops vanilla's job with " + c.LabelShort + ", and its list patch rebuilt the bed's list "
                + GiverPatch.rebuilt + "x in claim order; " + Detail(a, jobs) + "; logged " + withC + "x that it gives no job with " + c.LabelShort);
            GiverPatch.vetoTarget = null;

            // While vanilla's job giver is asked about A, the patch asks this mod about G in the other bed, where H is
            // ruled out for G, and stops vanilla's job with I.
            mark = new SRLLogMark();
            ruled.Add((g, h));
            GiverPatch.Reset();
            GiverPatch.vetoTarget = i;
            GiverPatch.nestedPawn = g;
            jobs = Ask(a);
            GiverPatch.nestedPawn = null;
            GiverPatch.vetoTarget = null;
            ruled.Remove((g, h));
            int nestedNoJob = Logged(mark, g.LabelShort + " shares a bed with " + i.LabelShort + NoJob);
            Outcome("nested-query-veto-kept", AllWith(jobs, c) && Vanillas(jobs) && AskedAbout(c) && GiverPatch.nestedJobs.Count == Calls && GiverPatch.nestedJobs.All(j => j == null)
                                              && GiverPatch.nestedAsked.Count == Calls && GiverPatch.nestedAsked.All(p => p == i) && GiverPatch.vetoed == Calls && nestedNoJob == Calls,
                b.LabelShort + " ruled out for " + a.LabelShort + " and " + h.LabelShort + " for " + g.LabelShort + "; the test's patch asks this mod about " + g.LabelShort
                + " while vanilla's job giver is asked about " + a.LabelShort + ", and stops vanilla's job with " + i.LabelShort + "; " + Detail(a, jobs) + "; " + Got(g, GiverPatch.nestedJobs)
                + ", vanilla's job giver giving its job with " + string.Join(", ", GiverPatch.nestedAsked.GroupBy(p => p?.LabelShort ?? "nobody").Select(x => x.Count() + "x " + x.Key))
                + "; logged " + nestedNoJob + "x that it gives " + g.LabelShort + " no job with " + i.LabelShort);

            // The first lover is ruled out, and the patch gives a job with that lover in place of vanilla's.
            mark = new SRLLogMark();
            GiverPatch.Reset();
            GiverPatch.giveWith = b;
            jobs = Ask(a);
            logged = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + ", and vanilla's lovin' job giver gives its lovin' job with " + b.LabelShort + ", another of "
                                  + a.LabelShort + "'s lovers in that bed; " + a.LabelShort + " gets that job with " + c.LabelShort + " instead.");
            Outcome("other-lover-retargeted", AllWith(jobs, c) && Vanillas(jobs) && AskedAbout(b) && jobs.All(j => j.expiryInterval == GiverPatch.Marker) && logged == Calls,
                "the test's patch gives its job with " + b.LabelShort + ", expiry " + GiverPatch.Marker + "; " + Detail(a, jobs) + "; expiry kept on "
                + jobs.Count(j => j?.expiryInterval == GiverPatch.Marker) + "; logged " + logged + "x that the job is turned to " + c.LabelShort);
            GiverPatch.giveWith = null;
            ruled.Clear();

            Outcome("occupant-order-kept", BedOrderAsClaimed(), BedOrder() + " after the calls (expected " + a.LabelShort + ", " + b.LabelShort + ", " + c.LabelShort + " and "
                                                                + g.LabelShort + ", " + h.LabelShort + ", " + i.LabelShort + ", and " + b.LabelShort + ", then " + a.LabelShort + ")");
        }

        // A bed three spots wide, without Harmony: vanilla's job giver decides about the first lover.
        private void RunFallbackChecks()
        {
            int Held() => Now + 1000000;
            List<Job> Ask(Pawn pawn) => Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(pawn)).ToList();

            // The first lover vanilla's job giver decides about is on cooldown.
            SRLLogMark mark = new SRLLogMark();
            b.mindState.canLovinTick = Held();
            List<Job> jobs = Ask(a);
            int logged = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + ", but vanilla's lovin' job giver decides about " + b.LabelShort + ", the first of "
                                      + a.LabelShort + "'s lovers in that bed, and gives no job: " + b.LabelShort + " can't have lovin' with " + a.LabelShort + " now (they are on lovin' cooldown");
            Outcome("first-lover-on-cooldown", AllWith(jobs, c) && logged == Calls, b.LabelShort + " on cooldown; " + Got(a, jobs) + "; logged " + logged + "x why "
                                                                                    + b.LabelShort + " can't, so " + a.LabelShort + " gets vanilla's job with " + c.LabelShort);
            b.mindState.canLovinTick = -1;

            // The pawn on the third spot starts, and the lover on the first spot is on cooldown.
            mark = new SRLLogMark();
            a.mindState.canLovinTick = Held();
            jobs = Ask(c);
            logged = Logged(mark, c.LabelShort + " shares a bed with " + b.LabelShort + ", but vanilla's lovin' job giver decides about " + a.LabelShort + ", the first of "
                                  + c.LabelShort + "'s lovers in that bed, and gives no job: " + a.LabelShort + " can't have lovin' with " + c.LabelShort + " now (they are on lovin' cooldown");
            Outcome("third-spot-starts", jobs.All(j => j?.def == JobDefOf.Lovin && j.targetA.Thing == b && j.targetB.Thing == bed1) && logged == Calls,
                a.LabelShort + " on cooldown; " + Got(c, jobs) + "; logged " + logged + "x why " + a.LabelShort + " can't, so " + c.LabelShort + " gets vanilla's job with " + b.LabelShort);
            a.mindState.canLovinTick = -1;

            // A partner check rules out the first lover, and vanilla gives its job with that lover.
            mark = new SRLLogMark();
            ruled.Add((a, b));
            jobs = Ask(a);
            logged = Logged(mark, a.LabelShort + " shares a bed with " + c.LabelShort + ", and vanilla's lovin' job giver gives its lovin' job with " + b.LabelShort + ", another of "
                                  + a.LabelShort + "'s lovers in that bed; " + a.LabelShort + " gets that job with " + c.LabelShort + " instead.");
            Outcome("first-lover-retargeted", AllWith(jobs, c) && logged == Calls,
                b.LabelShort + " ruled out for " + a.LabelShort + "; " + Got(a, jobs) + "; logged " + logged + "x that vanilla's job with " + b.LabelShort + " is turned to " + c.LabelShort);
            ruled.Clear();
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=" + scenario + " tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }

        // A postfix on vanilla's JobGiver_DoLovin.TryGiveJob: gives its job with `giveWith` in place of vanilla's, with
        // a field set, as a mod choosing a lover by its own rules might; records each job and its lover; then stops it
        // for `vetoStarter`, or with `vetoTarget`, as another mod's patch might; then asks this mod about `nestedPawn`,
        // recording that answer apart. And a postfix returning the bed's list of occupants that, while `claimOrder` is
        // set, rebuilds it in claim order, as another mod's patch on the list might. In a class of its own, so that only
        // the `threeinabed` scenario touches Harmony's types.
        private static class GiverPatch
        {
            internal const int Marker = 8123;
            internal static readonly List<Job> given = new List<Job>();
            internal static readonly List<Pawn> asked = new List<Pawn>();
            internal static readonly List<Job> nestedJobs = new List<Job>();
            internal static readonly List<Pawn> nestedAsked = new List<Pawn>();
            internal static Pawn vetoStarter, vetoTarget, giveWith, nestedPawn;
            internal static bool claimOrder;
            internal static int vetoed, rebuilt;
            private static bool nesting;

            // Out of line, so that the `widebed` scenario, run without Harmony, never needs Harmony's types.
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void Apply()
            {
                MethodInfo target = AccessTools.Method(typeof(JobGiver_DoLovin), "TryGiveJob");
                Harmony harmony = new Harmony(Owner);
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(GiverPatch), nameof(Postfix)));
                harmony.Patch(AccessTools.PropertyGetter(typeof(Building_Bed), nameof(Building_Bed.CurOccupants)), postfix: new HarmonyMethod(typeof(GiverPatch), nameof(ClaimOrder)));
            }

            internal static void Reset()
            {
                given.Clear();
                asked.Clear();
                nestedJobs.Clear();
                nestedAsked.Clear();
                vetoed = 0;
                rebuilt = 0;
            }

            private static IEnumerable<Pawn> ClaimOrder(IEnumerable<Pawn> occupants, Building_Bed __instance)
            {
                if (!claimOrder) return occupants;
                rebuilt++;
                return Enumerable.Range(0, __instance.SleepingSlotsCount).Select(__instance.GetCurOccupant).Where(p => p != null).ToList();
            }

            private static void Postfix(Pawn pawn, ref Job __result)
            {
                if (nesting)
                {
                    nestedAsked.Add(__result?.targetA.Pawn);
                    if (__result != null && vetoTarget != null && __result.targetA.Thing == vetoTarget)
                    {
                        __result = null;
                        vetoed++;
                    }
                    return;
                }
                if (__result != null && giveWith != null)
                {
                    __result = JobMaker.MakeJob(JobDefOf.Lovin, giveWith, __result.targetB);
                    __result.expiryInterval = Marker;
                }
                given.Add(__result);
                asked.Add(__result?.targetA.Pawn);
                if (__result != null && (pawn == vetoStarter || (vetoTarget != null && __result.targetA.Thing == vetoTarget)))
                {
                    __result = null;
                    vetoed++;
                }
                if (nestedPawn != null)
                {
                    nesting = true;
                    try { nestedJobs.Add(GiveLovinJob(nestedPawn)); }
                    finally { nesting = false; }
                }
            }
        }
    }
}
