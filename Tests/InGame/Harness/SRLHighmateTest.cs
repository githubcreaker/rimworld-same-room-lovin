using System;
using System.Collections;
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
    // Vanilla Races Expanded - Highmate's lovin' approaches and memories in this mod's own jobs, with the Vanilla Expanded
    // Framework it requires. Its two approaches are framework pregnancy approaches: lovin' for pleasure makes lovin' 125%
    // as long and sets the pair's pregnancy chance to 0; psychic conception sets it to 20, so vanilla's 5% roll always
    // succeeds. The framework sets the chance in its postfix on PregnancyUtility.PregnancyChanceForPartners, which this
    // mod's pregnancy roll calls too; the duration comes from this mod's hook (SRL_ModHooks). Highmate's perfect-body
    // memories replace the lovin' memory of a pawn whose partner has its perfect-body gene, in its postfix on
    // MemoryThoughtHandler.TryGainMemory, which needs the partner passed with the memory. All checked in separate beds,
    // and lovin' for pleasure in a group too. Lovin' in this mod's jobs gets a fixed base duration (a Harmony patch), so
    // the check can see what the approach makes of it. `-srltest=highmate-approaches`.
    //
    // With Intimacy - Friends n' Lovers loaded too (`-srltest=highmate-intimacy`), pregnancy is left to Intimacy's own
    // roll, which checks for a contraceptive and then rolls 5% times the pair's chance times its pregnancy chance
    // setting. Two pairs set to psychic conception have lovin' in separate beds, with that setting at 25%: the pair
    // carrying a contraceptive uses it up and isn't pregnant, and Intimacy's roll for the other pair is 25%.
    public class SRLHighmateTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string Scenario = "highmate-approaches", IntimacyScenario = "highmate-intimacy";
        // Intimacy's pregnancy chance setting in the Intimacy scenario, and the roll it makes of psychic conception's 20.
        private const float IntimacyMultiplier = 0.25f, IntimacyRoll = 0.05f * 20f * IntimacyMultiplier;
        private const int Calls = 40;
        private const int BaseTicks = 1000;
        // Lovin' for pleasure makes lovin' 125% as long, as the framework works it out.
        private const int LongerTicks = (int)(BaseTicks * 1.25f);
        private const string Longer = "(125% as long, for their lovin' approach)";

        private enum Stage { Start, Wait, Running, Done }

        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        // Woman p1 and man p2: lovers in separate beds, set to lovin' for pleasure. Woman q1 and man q2: lovers in
        // separate beds, set to psychic conception. Man g1, the lover of women g2 (lovin' for pleasure with him) and g3
        // (no approach), in separate beds. r1 (perfect body) and r2: lovers in separate beds.
        private Pawn p1, p2, q1, q2, g1, g2, g3, r1, r2;
        private Def forPleasure, conception;
        private ThoughtDef perfectLovin, perfectBody;
        private float pleasurePlain, conceptionPlain;
        private SRLLogMark lovinMark;
        // The Intimacy scenario: p1 and p2 are set to psychic conception too, and p1 carries this contraceptive.
        private Thing contraceptive;
        private readonly bool active, intimacy;

        public SRLHighmateTestComponent(Game game)
        {
            bool given = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario);
            intimacy = given && scenario == IntimacyScenario;
            active = given && (scenario == Scenario || intimacy) && !SRLTestPrereq.Skipped;
        }

        private string ScenarioName => intimacy ? IntimacyScenario : Scenario;

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private Pawn[] Lovers => new[] { p1, p2, q1, q2, g1, g2, g3, r1, r2 };

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        // The pair's pregnancy approach, set on both pawns as the social tab does (see SRLCharmweaversTest.SetApproach).
        private static void SetApproach(Def approach, Pawn x, Pawn y)
        {
            MethodInfo get = ModType("VEF.Pawns.VanillaExpandedFramework_Pawn_RelationsTracker_ExposeData_Patch")
                .GetMethod("GetAdditionalPregnancyApproachData", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("GetAdditionalPregnancyApproachData not found");
            x.relations.GetPregnancyApproachForPartner(y);
            foreach ((Pawn p, Pawn q) in new[] { (x, y), (y, x) })
            {
                object data = get.Invoke(null, new object[] { p.relations });
                ((IDictionary)data.GetType().GetField("partners").GetValue(data))[q] = approach;
            }
        }

        private static float PlainChance(Pawn woman, Pawn man) =>
            (float)typeof(PregnancyUtility).GetMethod("PregnancyChanceForPartnersWithoutPregnancyApproach", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { woman, man });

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

        private Pawn MakePawn(Map map, IntVec3 at, Gender gender)
        {
            PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender, forcedXenotype: XenotypeDefOf.Baseliner);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            // Held on cooldown until the harness asks for lovin' itself.
            p.mindState.canLovinTick = Now + 1000000;
            pawns.Add(p);
            return p;
        }

        // A woman and a man whose pregnancy chance without an approach is above 0. Random adults can be infertile, so
        // make the pair again until it is. Null if 10 tries fail.
        private (Pawn woman, Pawn man) MakeFertilePair(Map map, IntVec3 womanAt, IntVec3 manAt)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Pawn woman = MakePawn(map, womanAt, Gender.Female), man = MakePawn(map, manAt, Gender.Male);
                if (PregnancyUtility.PregnancyChanceForPartners(woman, man) > 0f) return (woman, man);
                foreach (Pawn p in new[] { woman, man })
                {
                    pawns.Remove(p);
                    p.Destroy(DestroyMode.Vanish);
                }
            }
            return (null, null);
        }

        // The lovin' ticks left in the pawn's job, from this mod's job drivers, or -1.
        private static int TicksLeft(Pawn p) =>
            p.jobs.curDriver?.GetType().GetField("ticksLeft", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(p.jobs.curDriver) is int ticks ? ticks : -1;

        private static int Pregnancies(Pawn p) => p.health.hediffSet.hediffs.Count(h => h.def == HediffDefOf.PregnantHuman);

        private static bool BondedTo(Pawn p, Pawn other) => p.health.hediffSet.hediffs.OfType<Hediff_PsychicBond>().Any(h => h.target == other);

        // The pawn's memories of a def about another pawn.
        private static int Memories(Pawn p, ThoughtDef def, Pawn other) =>
            p.needs?.mood?.thoughts.memories.Memories.Count(m => m.def == def && m.otherPawn == other) ?? -1;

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
            if (srl == null) { Finish("this mod isn't loaded"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = Errors().Count;

            Type approachType = GenTypes.GetTypeInAnyAssembly("VEF.Pawns.PregnancyApproachDef");
            forPleasure = approachType == null ? null : GenDefDatabase.GetDefSilentFail(approachType, "VRE_LovinForPleasure");
            conception = approachType == null ? null : GenDefDatabase.GetDefSilentFail(approachType, "VRE_PsychicConception");
            GeneDef highLibido = DefDatabase<GeneDef>.GetNamedSilentFail("VRE_Libido_VeryHigh");
            GeneDef bonding = DefDatabase<GeneDef>.GetNamedSilentFail("PsychicBonding");
            GeneDef perfect = DefDatabase<GeneDef>.GetNamedSilentFail("VRE_PerfectBody");
            perfectLovin = DefDatabase<ThoughtDef>.GetNamedSilentFail("VRE_GotSomeLovin");
            perfectBody = DefDatabase<ThoughtDef>.GetNamedSilentFail("VRE_WhatAPerfectBody");
            bool loaded = ModsConfig.IsActive(SRLTestPrep.HighmateId) && ModsConfig.IsActive(SRLTestPrep.VefId) && ModsConfig.IsActive(SRLTestPrep.IntimacyId) == intimacy;
            bool defsFound = forPleasure != null && conception != null && highLibido != null && bonding != null && perfect != null && perfectLovin != null && perfectBody != null;
            Outcome("mods-loaded", loaded && defsFound,
                "Highmate and the framework active" + (intimacy ? ", with Intimacy" : ", without Intimacy") + "=" + loaded + "; VRE_LovinForPleasure=" + (forPleasure != null) + ", VRE_PsychicConception=" + (conception != null)
                + ", genes VRE_Libido_VeryHigh=" + (highLibido != null) + ", PsychicBonding=" + (bonding != null) + ", VRE_PerfectBody=" + (perfect != null)
                + ", memories VRE_GotSomeLovin=" + (perfectLovin != null) + ", VRE_WhatAPerfectBody=" + (perfectBody != null) + "; errors while loading: " + runErrorBaseline);
            if (!defsFound) { Finish("Highmate's defs are missing"); return; }
            HighmatePatches.Apply();

            // The startup report: the framework hook is in use with Highmate's approaches, and Highmate's patch on vanilla's
            // cooldown calculation, which refills its Lovin' need after every lovin', is listed.
            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = Log.Messages.ToList().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            string hookLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("Vanilla Expanded Framework [" + SRLTestPrep.VefId + "]:"))?.Trim() ?? "(missing)";
            string cooldownLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("GenerateRandomMinTicksToNextLovin") && l.Contains("com.VEHighmate"))?.Trim() ?? "(missing)";
            Outcome("diagnostics-report", diagOn && report != null && report.type == LogMessageType.Message && !report.text.Contains("PROBLEM")
                                          && hookLine.Contains("VRE_PsychicConception") && hookLine.Contains("VRE_LovinForPleasure")
                                          && hookLine.Contains("apply in this mod's lovin' jobs too: how long lovin' lasts") && !hookLine.Contains("Not found") && cooldownLine != "(missing)",
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + "; hook line: " + hookLine
                                                                                                      + " | Highmate's cooldown patch: " + cooldownLine));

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
            List<Building_Bed> beds = Enumerable.Range(0, 9).Select(k =>
            {
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, new IntVec3(rect.minX + 1 + 2 * k, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                return bed;
            }).ToList();
            (p1, p2) = MakeFertilePair(map, beds[0].Position, beds[1].Position);
            if (p1 == null) { Finish("no fertile pair for lovin' for pleasure in 10 tries"); return; }
            (q1, q2) = MakeFertilePair(map, beds[2].Position, beds[3].Position);
            if (q1 == null) { Finish("no fertile pair for psychic conception in 10 tries"); return; }
            g1 = MakePawn(map, beds[4].Position, Gender.Male);
            g2 = MakePawn(map, beds[5].Position, Gender.Female);
            g3 = MakePawn(map, beds[6].Position, Gender.Female);
            r1 = MakePawn(map, beds[7].Position, Gender.Male);
            r2 = MakePawn(map, beds[8].Position, Gender.Female);
            p1.relations.AddDirectRelation(PawnRelationDefOf.Lover, p2);
            q1.relations.AddDirectRelation(PawnRelationDefOf.Lover, q2);
            g1.relations.AddDirectRelation(PawnRelationDefOf.Lover, g2);
            g1.relations.AddDirectRelation(PawnRelationDefOf.Lover, g3);
            r1.relations.AddDirectRelation(PawnRelationDefOf.Lover, r2);
            // The genes the approaches ask for in the social tab, and the perfect body.
            foreach (Pawn p in new[] { p1, p2, g1, g2 }) p.genes.AddGene(highLibido, xenogene: true);
            foreach (Pawn p in intimacy ? new[] { p1, p2, q1, q2 } : new[] { q1, q2 }) p.genes.AddGene(bonding, xenogene: true);
            r1.genes.AddGene(perfect, xenogene: true);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            if (intimacy)
            {
                cleared += " " + SRLTestPrep.ClearIntimacyBlockingPrecepts(pawns) + string.Concat(new[] { p1, p2, q1, q2 }.Select(SRLTestPrep.ClearIntimacyBlockingTraits));
                contraceptive = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("SEX_Contraceptive"));
                if (!p1.inventory.innerContainer.TryAdd(contraceptive)) { Finish("couldn't give " + p1.LabelShort + " a contraceptive"); return; }
            }
            SetApproach(intimacy ? conception : forPleasure, p1, p2);
            SetApproach(conception, q1, q2);
            SetApproach(forPleasure, g1, g2);
            // Chances without the approaches, while no one is pregnant yet.
            pleasurePlain = PlainChance(p1, p2);
            conceptionPlain = PlainChance(q1, q2);
            Pawn[] order = { p1, p2, q1, q2, g1, g2, g3, r1, r2 };
            for (int k = 0; k < order.Length; k++) order[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < order.Length; k++) order[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ", all in single beds: " + p1.LabelShort + " + " + p2.LabelShort
                        + (intimacy ? " (psychic conception, " + p1.LabelShort + " carrying a contraceptive); " : " (lovin' for pleasure); ") + q1.LabelShort + " + " + q2.LabelShort
                        + " (psychic conception); " + g1.LabelShort + " with lovers " + g2.LabelShort + " (lovin' for pleasure) and " + g3.LabelShort + "; " + r1.LabelShort
                        + " (perfect body) + " + r2.LabelShort + ". " + cleared);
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
                        if (intimacy)
                        {
                            if (StartIntimacyLovin()) NextStage(Stage.Running);
                            return;
                        }
                        foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
                        Job pleasureJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(p1, 0)).FirstOrDefault(x => x != null);
                        Job conceptionJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(q1, 0)).FirstOrDefault(x => x != null);
                        Job groupJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(g1, 100)).FirstOrDefault(x => x != null);
                        Job perfectJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(r2, 0)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        List<Pawn> groupPartners = groupJob?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        bool right = pleasureJob?.def.defName == "SRL_Lovin_Standard" && pleasureJob.targetA.Thing == p2
                                     && conceptionJob?.def.defName == "SRL_Lovin_Standard" && conceptionJob.targetA.Thing == q2
                                     && groupJob?.def.defName == "SRL_Lovin_Group_Primary" && groupPartners.Count == 2 && groupPartners.Contains(g2) && groupPartners.Contains(g3)
                                     && perfectJob?.def.defName == "SRL_Lovin_Standard" && perfectJob.targetA.Thing == r1;
                        Outcome("jobs-given", right, p1.LabelShort + " " + pleasureJob?.def.defName + " with " + pleasureJob?.targetA.Thing?.LabelShort + "; "
                                                     + q1.LabelShort + " " + conceptionJob?.def.defName + " with " + conceptionJob?.targetA.Thing?.LabelShort + "; "
                                                     + g1.LabelShort + " " + groupJob?.def.defName + " with " + string.Join("/", groupPartners.Select(p => p.LabelShort)) + "; "
                                                     + r2.LabelShort + " " + perfectJob?.def.defName + " with " + perfectJob?.targetA.Thing?.LabelShort);
                        if (!right) { Finish("lovin' didn't start as expected"); return; }
                        lovinMark = new SRLLogMark();
                        HighmatePatches.fixedDuration = BaseTicks;
                        p1.jobs.StartJob(pleasureJob, JobCondition.InterruptForced);
                        q1.jobs.StartJob(conceptionJob, JobCondition.InterruptForced);
                        g1.jobs.StartJob(groupJob, JobCondition.InterruptForced);
                        r2.jobs.StartJob(perfectJob, JobCondition.InterruptForced);
                        HighmatePatches.fixedDuration = 0;

                        // Each job has set its timer and no tick has run since. Lovin' for pleasure makes lovin' 125% as
                        // long, in separate beds and in a group where one partner is set to it; psychic conception
                        // doesn't change it.
                        int pTicks = TicksLeft(p1), gTicks = TicksLeft(g1), qTicks = TicksLeft(q1), rTicks = TicksLeft(r2);
                        string pStart = lovinMark.Last(D, p1.LabelShort + " starts lovin' with " + p2.LabelShort);
                        string gStart = lovinMark.Last(D, g1.LabelShort + " starts group lovin' with ");
                        Outcome("lovin-for-pleasure-duration", pTicks == LongerTicks && gTicks == LongerTicks && qTicks == BaseTicks && rTicks == BaseTicks
                                                               && pStart.Contains(Longer) && gStart.Contains(Longer),
                            "base duration " + BaseTicks + " ticks: " + p1.LabelShort + "'s lovin' lasts " + pTicks + " and " + g1.LabelShort + "'s group lovin' " + gTicks + " ("
                            + LongerTicks + " expected), " + q1.LabelShort + "'s (psychic conception) " + qTicks + " and " + r2.LabelShort + "'s " + rTicks + " (" + BaseTicks
                            + " expected); both start messages should say \"" + Longer + "\": " + pStart + " | " + gStart);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t <= 30 || (Lovers.Any(InLovin) && t < 6000)) return;
                    {
                        if (Lovers.Any(InLovin)) { Finish("lovin' still running after 6000 ticks"); return; }
                        if (intimacy)
                        {
                            EvaluateIntimacy();
                            Finish("all stages ran");
                            return;
                        }
                        MethodInfo forPartners = typeof(PregnancyUtility).GetMethod("PregnancyChanceForPartners", BindingFlags.Public | BindingFlags.Static);
                        string chanceOwners = SRLTestPrep.PatchOwners(forPartners, "Postfixes");

                        // Lovin' for pleasure: the pair's chance is 0, so this mod's roll is 0% and no one is pregnant.
                        float pleasureChance = PregnancyUtility.PregnancyChanceForPartners(p1, p2);
                        string p1Line = lovinMark.Last(D, p1.LabelShort + " gets lovin' with " + p2.LabelShort + ": "), p2Line = lovinMark.Last(D, p2.LabelShort + " gets lovin' with " + p1.LabelShort + ": ");
                        const string NoChance = "pregnancy chance 0%, none";
                        Outcome("lovin-for-pleasure-pregnancy", pleasurePlain > 0f && pleasureChance == 0f && p1Line.Contains(NoChance) && p2Line.Contains(NoChance) && Pregnancies(p1) == 0,
                            p1.LabelShort + " and " + p2.LabelShort + "'s chance " + pleasurePlain.ToString("0.000") + " without the approach, " + pleasureChance.ToString("0.000")
                            + " with it (0 expected); postfixes on PregnancyChanceForPartners: " + chanceOwners + "; " + p1.LabelShort + " pregnant " + Pregnancies(p1)
                            + " times (0 expected); both outcome messages should say \"" + NoChance + "\": " + p1Line + " | " + p2Line);

                        // Psychic conception: the pair's chance is 20, so this mod's 5% roll is 100% on both sides, as each
                        // partner rolls as in vanilla. The second pregnancy merges into the first, so the woman has one.
                        float conceptionChance = PregnancyUtility.PregnancyChanceForPartners(q1, q2);
                        string q1Line = lovinMark.Last(D, q1.LabelShort + " gets lovin' with " + q2.LabelShort + ": "), q2Line = lovinMark.Last(D, q2.LabelShort + " gets lovin' with " + q1.LabelShort + ": ");
                        const string Sure = "pregnancy chance 100%, pregnant";
                        Outcome("psychic-conception-pregnancy", Math.Abs(conceptionChance - 20f) < 0.0001f && q1Line.Contains(Sure) && q2Line.Contains(Sure) && Pregnancies(q1) == 1,
                            q1.LabelShort + " and " + q2.LabelShort + "'s chance " + conceptionPlain.ToString("0.000") + " without the approach, " + conceptionChance.ToString("0.000")
                            + " with it (20 expected); " + q1.LabelShort + " pregnant " + Pregnancies(q1) + " times (1 expected); both outcome messages should say \""
                            + Sure + "\": " + q1Line + " | " + q2Line);

                        // The psychic bonding gene that psychic conception asks for bonds the pair at their first lovin'.
                        Outcome("psychic-bond", BondedTo(q1, q2) && BondedTo(q2, q1),
                            q1.LabelShort + " bonded to " + q2.LabelShort + "=" + BondedTo(q1, q2) + ", " + q2.LabelShort + " to " + q1.LabelShort + "=" + BondedTo(q2, q1));

                        // Perfect body: r2's lovin' memory with r1 is replaced by Highmate's two, both about r1; r1 keeps the
                        // usual one.
                        int r2Plain = Memories(r2, ThoughtDefOf.GotSomeLovin, r1), r2Perfect = Memories(r2, perfectLovin, r1), r2Body = Memories(r2, perfectBody, r1);
                        int r1Plain = Memories(r1, ThoughtDefOf.GotSomeLovin, r2);
                        Outcome("perfect-body-memories", r2Plain == 0 && r2Perfect == 1 && r2Body == 1 && r1Plain == 1,
                            r2.LabelShort + "'s memories about " + r1.LabelShort + " (perfect body): GotSomeLovin " + r2Plain + " (0 expected), VRE_GotSomeLovin " + r2Perfect
                            + ", VRE_WhatAPerfectBody " + r2Body + " (1 each expected); " + r1.LabelShort + "'s GotSomeLovin about " + r2.LabelShort + " " + r1Plain + " (1 expected)");

                        // Everyone else got the usual lovin' memory. In the group, the starter and its two lovers got it about
                        // each other, and the two lovers about each other too, as group outcomes are set to Everyone.
                        List<(Pawn who, Pawn with)> pairs = new List<(Pawn, Pawn)>
                            { (p1, p2), (p2, p1), (q1, q2), (q2, q1), (g1, g2), (g1, g3), (g2, g1), (g3, g1), (g2, g3), (g3, g2) };
                        List<string> without = pairs.Where(x => Memories(x.who, ThoughtDefOf.GotSomeLovin, x.with) < 1).Select(x => x.who.LabelShort + " about " + x.with.LabelShort).ToList();
                        Outcome("lovin-memories", without.Count == 0, without.Count == 0 ? "every other lover has the lovin' memory about each partner" : "no lovin' memory: " + string.Join(", ", without));

                        List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    }
                    Finish("all stages ran");
                    return;
            }
        }

        // The Intimacy scenario: both pairs set to psychic conception start lovin' in separate beds, with Intimacy's
        // pregnancy chance setting at 25% and its log on; everyone else stays on cooldown. False if lovin' didn't start.
        private bool StartIntimacyLovin()
        {
            Log.Message(P + IntimacyWatch.Apply());
            object settings = IntimacyWatch.T("IntimacyALovinExpansion").GetField("settings", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            settings.GetType().GetField("pregnancyChanceMultiplier").SetValue(settings, IntimacyMultiplier);
            settings.GetType().GetField("logging").SetValue(settings, true);
            foreach (Pawn p in new[] { p1, p2, q1, q2 }) p.mindState.canLovinTick = -1;
            Job protectedJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(p1, 0)).FirstOrDefault(x => x != null);
            Job scaledJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(q1, 0)).FirstOrDefault(x => x != null);
            bool right = protectedJob?.def.defName == "SRL_Lovin_Standard" && protectedJob.targetA.Thing == p2 && scaledJob?.def.defName == "SRL_Lovin_Standard"
                         && scaledJob.targetA.Thing == q2;
            Outcome("jobs-given", right, p1.LabelShort + " " + protectedJob?.def.defName + " with " + protectedJob?.targetA.Thing?.LabelShort + "; "
                                         + q1.LabelShort + " " + scaledJob?.def.defName + " with " + scaledJob?.targetA.Thing?.LabelShort);
            if (!right) { Finish("lovin' didn't start as expected"); return false; }
            lovinMark = new SRLLogMark();
            p1.jobs.StartJob(protectedJob, JobCondition.InterruptForced);
            q1.jobs.StartJob(scaledJob, JobCondition.InterruptForced);
            return true;
        }

        private void EvaluateIntimacy()
        {
            // Intimacy's pregnancy roll for a pair, called by this mod once per pair.
            int RollCalls(Pawn x, Pawn y) =>
                IntimacyWatch.calls.Count(c => c.method == "DoPregnancy" && ((c.pawn == x && c.partner == y) || (c.pawn == y && c.partner == x)));

            // The pair with a contraceptive: Intimacy uses it up before rolling, whatever the chance.
            float protectedChance = PregnancyUtility.PregnancyChanceForPartners(p1, p2);
            int protectedCalls = RollCalls(p1, p2);
            string p1Line = lovinMark.Last(D, p1.LabelShort + " gets lovin' with " + p2.LabelShort + ": "), p2Line = lovinMark.Last(D, p2.LabelShort + " gets lovin' with " + p1.LabelShort + ": ");
            const string UsedUp = "pregnancy left to Intimacy: a contraceptive was used up, so no pregnancy";
            Outcome("intimacy-contraceptive", Math.Abs(protectedChance - 20f) < 0.0001f && protectedCalls == 1 && contraceptive.Destroyed && Pregnancies(p1) == 0
                                              && (p1Line.Contains(UsedUp) || p2Line.Contains(UsedUp)),
                p1.LabelShort + " and " + p2.LabelShort + "'s chance " + protectedChance.ToString("0.000") + " (20 expected); Intimacy's pregnancy roll called "
                + protectedCalls + " times for them (once expected); contraceptive used up=" + contraceptive.Destroyed
                + "; " + p1.LabelShort + " pregnant " + Pregnancies(p1) + " times (0 expected); an outcome message should say \"" + UsedUp + "\": " + p1Line + " | " + p2Line);

            // The pair without one: Intimacy rolls once, 5% x 20 x its 25% setting, and logs the roll. Both the calls and
            // the logged rolls are counted: the game folds an identical message logged straight after another into one
            // entry, so two rolls in a row showed as one.
            float scaledChance = PregnancyUtility.PregnancyChanceForPartners(q1, q2);
            int scaledCalls = RollCalls(q1, q2);
            string q1Line = lovinMark.Last(D, q1.LabelShort + " gets lovin' with " + q2.LabelShort + ": "), q2Line = lovinMark.Last(D, q2.LabelShort + " gets lovin' with " + q1.LabelShort + ": ");
            string rollPrefix = "Pregnancy chance for " + q2.Name + " and " + q1.Name + " was ";
            bool IsRoll(LogMessage m) => m.text.StartsWith(rollPrefix, StringComparison.Ordinal);
            int rollsLogged = lovinMark.Count(IsRoll);
            List<float> rolls = lovinMark.Since().Where(IsRoll)
                .Select(m => float.TryParse(m.text.Substring(rollPrefix.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ? x : -1f).ToList();
            Outcome("intimacy-scaled-roll", Math.Abs(scaledChance - 20f) < 0.0001f && scaledCalls == 1 && rollsLogged == 1 && rolls.Count == 1
                                            && Math.Abs(rolls[0] - IntimacyRoll) < 0.0001f && q1Line.Contains("pregnancy left to Intimacy") && q2Line.Contains("pregnancy left to Intimacy"),
                q1.LabelShort + " and " + q2.LabelShort + "'s chance " + scaledChance.ToString("0.000") + " (20 expected); Intimacy's pregnancy roll called " + scaledCalls
                + " times for them and logged " + rollsLogged + " times: "
                + (rolls.Count == 0 ? "none logged" : string.Join(", ", rolls.Select(x => x.ToString("0.000")))) + " (one of " + IntimacyRoll.ToString("0.000")
                + " expected, with its setting at " + IntimacyMultiplier.ToStringPercent() + "); both outcome messages should leave pregnancy to Intimacy: " + q1Line + " | " + q2Line);

            List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
            Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=" + ScenarioName + " tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }

    // The `highmate-approaches` scenario's Harmony patch: a fixed base duration for lovin' in this mod's jobs while the
    // scenario sets one.
    internal static class HighmatePatches
    {
        public static int fixedDuration;

        public static void Apply()
        {
            MethodInfo target = AccessTools.Method(GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_LovinUtility"), "RandomLovinDurationTicks")
                                ?? throw new Exception("SRL_LovinUtility.RandomLovinDurationTicks not found");
            new Harmony("srltest.highmate").Patch(target, prefix: new HarmonyMethod(typeof(HighmatePatches), nameof(FixedDuration)));
        }

        private static bool FixedDuration(ref int __result)
        {
            if (fixedDuration <= 0) return true;
            __result = fixedDuration;
            return false;
        }
    }
}
