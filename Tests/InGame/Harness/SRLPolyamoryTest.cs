using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // `polyamory`: Polyamory Beds (Meltup.PolyamoryBeds.Vanilla), with Harmony. The mod adds only defs: beds three, four
    // and five spots wide, built on vanilla's beds, with no code. Vanilla's lovin' job giver decides about the first of
    // a pawn's lovers lying in the bed; while this mod asks it, the bed lists the partner this mod chose first. A (first
    // spot), B, C and D (last spot) share its quad bed and are all lovers; G (first spot), H, I, J and K (last spot)
    // share its royal bed for five. The job giver is called with no group lovin' for the pair checks.
    //   bed-defs: each of the mod's beds (its slab beds only with Ideology) is a vanilla bed with three, four or five
    //     sleeping spots.
    //   bed-spots: the two beds have four and five sleeping spots, the pawns lie on them in claim order, and vanilla's
    //     job giver decides about B for A and about A for D when this mod isn't asking.
    //   two-lovers-ahead-on-cooldown: B and C are on lovin' cooldown, so this mod chooses D for A; vanilla's job giver
    //     gives its own job with D, and A gets that job.
    //   two-lovers-ahead-ruled-out: a partner check (SameRoomLovinAPI) rules B and C out for A; the same.
    //   last-spot-starts: D starts, and A and B are on lovin' cooldown; D gets vanilla's own job with C.
    //   each-lover-chosen: no one on cooldown; A gets vanilla's own job with whichever lover this mod chose, each of
    //     B, C and D chosen at least once, and no job is turned to another lover. Asked until each has been chosen,
    //     at least 30 and at most 300 times, so the random choice doesn't fail it by chance, with the game's debug
    //     setting for always lovin' on, which gives every pair the same lovin' chance and so each lover the same odds.
    //   report-line: the diagnostic report says the chosen lover is listed first.
    //   lovin-running, lovin-outcomes: A's job with D runs, D on the last spot, and A and D remember lovin' with each
    //     other, B and C with nobody.
    //   group-of-five: G has group lovin' with H, I, J and K in the royal bed for five, and each remembers lovin' with the
    //     other four.
    // Needs diagnostic logging on in the scratch settings, and Harmony and Polyamory Beds loaded. Without Ideology,
    // Polyamory Beds' own patch for its slab beds fails at startup (the game doesn't read MayRequire on a patch
    // operation); startup-no-errors sets that one error aside then, as the runner does.
    public class SRLPolyamoryTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string Owner = "srltest.polyamory";
        private const string Scenario = "polyamory";
        private const int Calls = 20;
        private const int ChoiceCalls = 30;
        private const int MaxChoiceCalls = 300;
        private const string Gives = ", so vanilla's lovin' job giver decides: it gives vanilla's lovin' job.";
        private const string Turned = ", and vanilla's lovin' job giver gives its lovin' job with ";

        // The mod's beds and their sleeping spots; the slab beds need Ideology.
        private static readonly (string def, int spots, bool ideology)[] BedDefs =
        {
            ("TripleSleepingSpot", 3, false), ("QuadSleepingSpot", 4, false), ("BedrollTriple", 3, false), ("BedrollQuad", 4, false),
            ("TripleBed", 3, false), ("QuadBed", 4, false), ("TripleRoyalBed", 3, false), ("QuadRoyalBed", 4, false), ("PentaRoyalBed", 5, false),
            ("SlabTripleBed", 3, true), ("SlabQuadBed", 4, true),
        };

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, g, h, i, j, k;
        private Pawn[] pairBed, groupBed;
        private Building_Bed bed1, bed2;
        private static bool checkRegistered;
        // The pairs the test's partner check rules out: each starter with its partner.
        private static readonly List<(Pawn starter, Pawn partner)> ruled = new List<(Pawn starter, Pawn partner)>();

        public SRLPolyamoryTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == Scenario && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();

        // Polyamory Beds' own error without Ideology: its patch for its slab beds stops at the missing slab double bed.
        private static bool SlabPatchError(string firstLine) =>
            firstLine.StartsWith("[Polyamory Beds (Vanilla Edition)] Patch operation Verse.PatchOperationSequence(", StringComparison.Ordinal)
            && firstLine.Contains("PatchOperationAttributeSet(/Defs/ThingDef [defName=\"SlabDoubleBed\"])");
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
            ModContentPack beds = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "meltup.polyamorybeds.vanilla");
            if (srl == null || beds == null) { Finish("missing mods: srl=" + (srl != null) + " polyamory=" + (beds != null)); return; }
            if (GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony") == null) { Finish("Harmony is not loaded, which this scenario needs"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            Log.Message(P + "Polyamory Beds root=" + beds.RootDir + " folders=" + string.Join(" | ", beds.foldersToLoadDescendingOrder));
            Log.Message(P + "running mods: " + string.Join(", ", LoadedModManager.RunningModsListForReading.Select(m => m.PackageIdPlayerFacing)));
            DebugSettings.alwaysDoLovin = false;

            List<string> startupErrors = Errors().Select(m => m.text.Split('\n')[0]).ToList();
            // Without Ideology, Polyamory Beds' own error, once.
            int setAside = !ModsConfig.IdeologyActive && startupErrors.Count(SlabPatchError) == 1 ? 1 : 0;
            if (setAside == 1) startupErrors.RemoveAll(SlabPatchError);
            Outcome("startup-no-errors", startupErrors.Count == 0, startupErrors.Count + " error(s) before the test" + (startupErrors.Count == 0 ? "" : ": " + string.Join(" | ", startupErrors.Take(5)))
                + (setAside == 1 ? "; set aside Polyamory Beds' own error for its slab beds without Ideology" : ""));
            runErrorBaseline = Errors().Count;

            List<string> defs = new List<string>();
            bool defsOk = true;
            foreach ((string defName, int spots, bool ideology) in BedDefs)
            {
                if (ideology && !ModsConfig.IdeologyActive) continue;
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                bool ok = def != null && def.IsBed && typeof(Building_Bed).IsAssignableFrom(def.thingClass) && BedUtility.GetSleepingSlotsCount(def.size) == spots;
                defsOk &= ok;
                defs.Add(defName + "=" + (def == null ? "missing" : def.thingClass?.Name + " " + BedUtility.GetSleepingSlotsCount(def.size) + " spots") + (ok ? "" : " (expected Building_Bed, " + spots + " spots)"));
            }
            Outcome("bed-defs", defsOk, string.Join(", ", defs) + (ModsConfig.IdeologyActive ? "" : "; slab beds left out without Ideology"));

            if (!checkRegistered)
            {
                ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("AddPartnerCheck", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { Owner, new Func<Pawn, Pawn, string>(PartnerCheck) });
                checkRegistered = true;
            }

            Map map = Find.CurrentMap;
            // A quad bed and a royal bed for five side by side, with a cell between them, inside walls.
            CellRect rect = FindClearRect(map, 13, 6);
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
            Building_Bed SpawnBed(string defName, int minX)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(defName);
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
                bed.SetFaction(Faction.OfPlayer);
                // A bed's position is its middle cell across, rounded down.
                GenSpawn.Spawn(bed, new IntVec3(minX + (def.size.x - 1) / 2, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                if (!bed.OccupiedRect().Cells.All(rect.ContractedBy(1).Contains))
                    throw new Exception(defName + " at " + bed.OccupiedRect() + " is not inside the room's walls " + rect);
                return bed;
            }
            bed1 = SpawnBed("QuadBed", rect.minX + 1);
            bed2 = SpawnBed("PentaRoyalBed", rect.minX + 6);
            a = MakePawn(map, bed1.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, bed1.GetSleepingSlotPos(1), Gender.Female);
            c = MakePawn(map, bed1.GetSleepingSlotPos(2), Gender.Female);
            d = MakePawn(map, bed1.GetSleepingSlotPos(3), Gender.Female);
            g = MakePawn(map, bed2.GetSleepingSlotPos(0), Gender.Male);
            h = MakePawn(map, bed2.GetSleepingSlotPos(1), Gender.Female);
            i = MakePawn(map, bed2.GetSleepingSlotPos(2), Gender.Female);
            j = MakePawn(map, bed2.GetSleepingSlotPos(3), Gender.Female);
            k = MakePawn(map, bed2.GetSleepingSlotPos(4), Gender.Female);
            pairBed = new[] { a, b, c, d };
            groupBed = new[] { g, h, i, j, k };
            foreach (Pawn[] inBed in new[] { pairBed, groupBed })
                for (int x = 0; x < inBed.Length; x++)
                    for (int y = x + 1; y < inBed.Length; y++)
                        inBed[x].relations.AddDirectRelation(PawnRelationDefOf.Lover, inBed[y]);

            string bedBans = SRLTestIdeo.ClearBedSharingBans(pawns);
            // Claimed in spot order: each owner gets the spot of its place among the owners.
            foreach (Pawn p in pairBed) p.ownership.ClaimBedIfNonMedical(bed1);
            foreach (Pawn p in groupBed) p.ownership.ClaimBedIfNonMedical(bed2);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            foreach (Pawn p in pairBed) p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, bed1), JobCondition.InterruptForced);
            foreach (Pawn p in groupBed) p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, bed2), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + string.Join(", ", pairBed.Select(p => p.LabelShort)) + " share a " + bed1.def.defName + ", "
                + string.Join(", ", groupBed.Select(p => p.LabelShort)) + " a " + bed2.def.defName + " (" + bed2.Stuff?.defName + "); all lovers within each bed. " + bedBans);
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
                            + "; beds at " + bed1.Position + " and " + bed2.Position);
                        return;
                    }
                    RunChecks();
                    if (!finished) NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        bool running = a.CurJobDef == JobDefOf.Lovin && d.CurJobDef == JobDefOf.Lovin && d.CurJob.targetA.Thing == a && !InLovin(b) && !InLovin(c) && Slot(d) == 3
                                       && g.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && groupBed.Skip(1).All(p => p.CurJobDef?.defName == "SRL_Lovin_Group_Secondary")
                                       && Slot(k) == 4;
                        Outcome("lovin-running", running, string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName + " spot " + Slot(p)))
                            + "; " + d.LabelShort + "'s job with " + d.CurJob?.targetA.Thing?.LabelShort + " (expected vanilla's lovin' for " + a.LabelShort + " and " + d.LabelShort
                            + ", " + d.LabelShort + " on the last spot, and the group in the other bed)");
                        if (!running) { Finish("lovin' did not run as expected"); return; }
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                    Outcome("lovin-outcomes", Remembers(a, d) && Remembers(d, a) && pairBed.All(p => pairBed.All(o => o == p || Remembers(p, o) == ((p == a && o == d) || (p == d && o == a)))),
                        string.Join(", ", pairBed.Select(RememberedList)) + " (expected " + a.LabelShort + " and " + d.LabelShort + " each other, " + b.LabelShort + " and " + c.LabelShort
                        + " nobody)");
                    Outcome("group-of-five", groupBed.All(p => groupBed.All(o => o == p || Remembers(p, o))),
                        string.Join(", ", groupBed.Select(RememberedList)) + " (expected each the other four)");
                    List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                    Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    Finish("all stages ran");
                    return;
            }
        }

        private string BedOrder() =>
            "beds' occupants " + string.Join(", ", bed1.CurOccupants.Select(p => p.LabelShort)) + " and " + string.Join(", ", bed2.CurOccupants.Select(p => p.LabelShort)) + "; vanilla decides about "
            + LovePartnerRelationUtility.GetPartnerInMyBed(a)?.LabelShort + " for " + a.LabelShort + " and " + LovePartnerRelationUtility.GetPartnerInMyBed(d)?.LabelShort
            + " for " + d.LabelShort;

        // The job giver's checks, all in one tick, so no pawn's own think tree starts lovin' in between.
        private void RunChecks()
        {
            int Held() => Now + 1000000;
            List<Job> Ask(Pawn pawn, int calls) => Enumerable.Range(0, calls).Select(_ => GiveLovinJob(pawn)).ToList();
            bool AllWith(List<Job> jobs, Pawn partner) => jobs.All(x => x?.def == JobDefOf.Lovin && x.targetA.Thing == partner && x.targetB.Thing == bed1);
            int TurnedLines(SRLLogMark mark, Pawn pawn) => mark.Count(m => m.text.StartsWith(D + pawn.LabelShort + " shares a bed with ", StringComparison.Ordinal) && m.text.Contains(Turned));

            foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
            SetGroupChance(0);

            Outcome("bed-spots", bed1.SleepingSlotsCount == 4 && bed2.SleepingSlotsCount == 5 && pairBed.Select(Slot).SequenceEqual(new[] { 0, 1, 2, 3 })
                                 && groupBed.Select(Slot).SequenceEqual(new[] { 0, 1, 2, 3, 4 }) && bed1.CurOccupants.SequenceEqual(pairBed) && bed2.CurOccupants.SequenceEqual(groupBed)
                                 && LovePartnerRelationUtility.GetPartnerInMyBed(a) == b && LovePartnerRelationUtility.GetPartnerInMyBed(d) == a,
                "sleeping spots " + bed1.SleepingSlotsCount + " and " + bed2.SleepingSlotsCount + "; spots " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + Slot(p)))
                + "; " + BedOrder() + " (expected 4 and 5 spots, in claim order, and " + b.LabelShort + ", then " + a.LabelShort + ")");

            // The two lovers ahead of D in the bed's list are on cooldown.
            SRLLogMark mark = new SRLLogMark();
            b.mindState.canLovinTick = Held();
            c.mindState.canLovinTick = Held();
            List<Job> jobs = Ask(a, Calls);
            int logged = Logged(mark, a.LabelShort + " shares a bed with " + d.LabelShort + Gives);
            Outcome("two-lovers-ahead-on-cooldown", AllWith(jobs, d) && logged == Calls,
                b.LabelShort + " and " + c.LabelShort + " on cooldown; " + Got(a, jobs) + "; logged " + logged + "x that vanilla's job giver gives its own job with " + d.LabelShort);
            b.mindState.canLovinTick = -1;
            c.mindState.canLovinTick = -1;

            // The same two ruled out by another mod's partner check, which vanilla's job giver doesn't know about.
            mark = new SRLLogMark();
            ruled.Add((a, b));
            ruled.Add((a, c));
            jobs = Ask(a, Calls);
            ruled.Clear();
            logged = Logged(mark, a.LabelShort + " shares a bed with " + d.LabelShort + Gives);
            int turned = TurnedLines(mark, a);
            Outcome("two-lovers-ahead-ruled-out", AllWith(jobs, d) && logged == Calls && turned == 0,
                b.LabelShort + " and " + c.LabelShort + " ruled out for " + a.LabelShort + "; " + Got(a, jobs) + "; logged " + logged + "x that vanilla's job giver gives its own job with "
                + d.LabelShort + ", " + turned + "x that its job was turned from another lover");

            // The pawn on the last spot starts, and the two lovers ahead of C in the bed's list are on cooldown.
            mark = new SRLLogMark();
            a.mindState.canLovinTick = Held();
            b.mindState.canLovinTick = Held();
            jobs = Ask(d, Calls);
            logged = Logged(mark, d.LabelShort + " shares a bed with " + c.LabelShort + Gives);
            Outcome("last-spot-starts", AllWith(jobs, c) && logged == Calls,
                a.LabelShort + " and " + b.LabelShort + " on cooldown; " + Got(d, jobs) + "; logged " + logged + "x that vanilla's job giver gives its own job with " + c.LabelShort);
            a.mindState.canLovinTick = -1;
            b.mindState.canLovinTick = -1;

            // No one on cooldown: this mod chooses among B, C and D at random, and vanilla's job giver decides about the one
            // chosen. Asked until each lover has been chosen, at least ChoiceCalls and at most MaxChoiceCalls times: after
            // 30 calls one of the three is still left out in about 1 run in 64,000, after 300 practically never, while a
            // choice that always leaves one out still fails. A fixed random seed would tie the check to how many random
            // numbers the job giver draws before it chooses. Those odds are for equal chances, but this mod picks each
            // lover by its chance of lovin' with A, which vanilla works out from their ages, looks and opinions, and which
            // can differ hundreds of times over. So the game's debug setting for always lovin' is on while A asks, and
            // vanilla gives every pair the same chance. The chance scenario checks the weighted choice.
            mark = new SRLLogMark();
            Pawn[] lovers = { b, c, d };
            jobs = new List<Job>();
            bool alwaysDoLovin = DebugSettings.alwaysDoLovin;
            DebugSettings.alwaysDoLovin = true;
            try
            {
                while (jobs.Count < MaxChoiceCalls && (jobs.Count < ChoiceCalls || !lovers.All(p => jobs.Any(x => x?.targetA.Thing == p))))
                    jobs.Add(GiveLovinJob(a));
            }
            finally { DebugSettings.alwaysDoLovin = alwaysDoLovin; }
            Dictionary<Pawn, int> chosen = lovers.ToDictionary(p => p, p => jobs.Count(x => x?.def == JobDefOf.Lovin && x.targetA.Thing == p && x.targetB.Thing == bed1));
            Dictionary<Pawn, int> gives = lovers.ToDictionary(p => p, p => Logged(mark, a.LabelShort + " shares a bed with " + p.LabelShort + Gives));
            turned = TurnedLines(mark, a);
            Outcome("each-lover-chosen", chosen.Values.Sum() == jobs.Count && lovers.All(p => chosen[p] > 0 && gives[p] == chosen[p]) && turned == 0,
                Got(a, jobs) + "; logged that vanilla's job giver gives its own job with " + string.Join(", ", lovers.Select(p => gives[p] + "x " + p.LabelShort)) + ", "
                + turned + "x that its job was turned from another lover (expected each lover at least once, every job vanilla's own; asked until each was chosen, "
                + ChoiceCalls + " to " + MaxChoiceCalls + " times)");

            string report = ReportLine();
            Outcome("report-line", report.StartsWith("Beds for three or more: active", StringComparison.Ordinal), report);

            // Lovin' that runs: A with D, as B and C are ruled out for A (they are then held on cooldown, so they start
            // no lovin' of their own); and group lovin' in the royal bed for five.
            ruled.Add((a, b));
            ruled.Add((a, c));
            Job pair = GiveLovinJob(a);
            ruled.Clear();
            b.mindState.canLovinTick = Held();
            c.mindState.canLovinTick = Held();
            SetGroupChance(100);
            Job group = GiveLovinJob(g);
            SetGroupChance(0);
            List<Pawn> joined = group?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
            if (pair?.def != JobDefOf.Lovin || pair.targetA.Thing != d || group?.def.defName != "SRL_Lovin_Group_Primary" || joined.Count != 4 || groupBed.Skip(1).Any(p => !joined.Contains(p)))
            {
                Finish("the job giver gave no lovin' to run: " + a.LabelShort + " got " + JobText(pair) + "; " + g.LabelShort + " got " + group?.def.defName + " with "
                    + string.Join(", ", joined.Select(p => p?.LabelShort)));
                return;
            }
            a.jobs.StartJob(pair, JobCondition.InterruptForced);
            g.jobs.StartJob(group, JobCondition.InterruptForced);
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=" + Scenario + " tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
