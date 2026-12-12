using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // ReSplice: Charmweavers, with the Vanilla Expanded Framework it requires. Its no-libido gene (`RS_Libido_None`) means
    // "never lovin'": Charmweavers' patches set vanilla's lovin' chance (GetLovinMtbHours) to none for a pair with the
    // gene and stop vanilla's lovin' job giver. This mod's room check asks vanilla's lovin' chance, so the rule holds in
    // a shared bed, in separate beds and in a group, with the pawn starting or chosen. Its "lovin' for hemogen" (a
    // Vanilla Expanded Framework pregnancy approach) halves the pregnancy chance, which reaches this mod's roll through
    // vanilla code; its feeding at the end of lovin', longer lovin' and feeding effect on the lovin' toil come from the
    // framework's patches on vanilla's lovin' job, and from this mod's hook (SRL_ModHooks) in its own jobs. Checked in a
    // shared bed, in separate beds, in group lovin' that a charmweaver starts and between two partners who join a group.
    // Lovin' in this mod's jobs gets a fixed base duration (a Harmony patch), so the check can see what the approach
    // makes of it. A lovin' approach whose worker always throws runs first: it must be turned off on its own, leaving
    // lovin' for hemogen working. A second one, set for the first partner in a charmweaver's group, fails for the first
    // time in that group's outcomes: the next partner, set to lovin' for hemogen, must still be fed in the same call.
    // `-srltest=charmweavers`.
    public class SRLCharmweaversTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40;
        private const float HemogenStart = 0.3f;
        // Lovin' for hemogen gives 0.1 hemogen; the charmweaver's hemogen drain takes far less during one lovin'.
        private const float HemogenGainAtLeast = 0.05f;
        // How this mod's outcome messages name the approach's effect at the end of lovin'.
        private const string EffectPrefix = "Vanilla Expanded Framework's lovin' approach effect: ", HemogenLabel = "Lovin' for hemogen (pregnancy chance ×50%)";
        private const string ApproachEffect = EffectPrefix + HemogenLabel;
        // The base duration, in ticks, of lovin' for hemogen in this mod's jobs, and of the failing approach's lovin',
        // which is shorter so that it ends (and fails) first.
        private const int BaseTicks = 1000, FailingBaseTicks = 200;
        // Lovin' for hemogen makes lovin' 110% as long, as the framework works it out.
        private const int LongerTicks = (int)(BaseTicks * 1.1f);
        private const string FailingName = "SRLTest_FailingApproach", FailingLabel = "srltest failing approach";
        // A second approach that always fails, for a group: it must fail for the first time in the group's own call.
        private const string FailingInGroupName = "SRLTest_FailingInGroup", FailingInGroupLabel = "srltest failing group approach";

        private enum Stage { Start, Wait, Running, Done }

        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        // a (no libido) and b share a double bed; h (no libido) and i are lovers in separate beds; e is the lover of f (no
        // libido) and g; charmweaver c and d share a double bed and charmweaver c2 and d2 are lovers in separate beds,
        // both pairs set to lovin' for hemogen; charmweaver e2 is the lover of f2 (set to lovin' for hemogen) and g2 (not
        // set), in separate beds; s3 is the lover of charmweaver e3 and of f3, who are lovers set to lovin' for hemogen,
        // in separate beds. After the no-libido checks, e and g (lovers in separate beds) are set to the failing approach.
        // Charmweaver e4 is the lover of f4 (set to the second failing approach) and g4 (lovin' for hemogen), in separate
        // beds; her group lists f4 first.
        private Pawn a, b, h, i, e, f, g, c, d, c2, d2, e2, f2, g2, s3, e3, f3, e4, f4, g4;
        private GeneDef noLibido;
        private float cHemogenBefore, c2HemogenBefore, e2HemogenBefore, e3HemogenBefore, e4HemogenBefore;
        private bool toilChecked, toilEffectRight;
        private int e3ToilActions = -1, f3ToilActions = -1;
        private SRLLogMark lovinMark;
        private readonly bool active;

        public SRLCharmweaversTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "charmweavers" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static Gene_Hemogen Hemogen(Pawn p) => p.genes?.GetFirstGeneOfType<Gene_Hemogen>();
        private static float BloodLoss(Pawn p) => p.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss)?.Severity ?? 0f;
        private static readonly PropertyInfo CurToil = typeof(JobDriver).GetProperty("CurToil", BindingFlags.NonPublic | BindingFlags.Instance);

        // The lovin' toil the pawn is in (made by Toils_LayDown.LayDown), or null.
        private static Toil LovinToil(Pawn p) => InLovin(p) && CurToil.GetValue(p.jobs.curDriver) is Toil toil && toil.debugName == "LayDown" ? toil : null;

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        private static int JobsIn(Pawn pawn) => Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(pawn, 0) != null);

        // The pair's pregnancy approach, set on both pawns as the social tab does: the Vanilla Expanded Framework keeps
        // it in a dictionary of partners per pawn.
        private static void SetApproach(Def approach, Pawn x, Pawn y)
        {
            MethodInfo get = ModType("VEF.Pawns.VanillaExpandedFramework_Pawn_RelationsTracker_ExposeData_Patch")
                .GetMethod("GetAdditionalPregnancyApproachData", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("GetAdditionalPregnancyApproachData not found");
            // The social tab reads vanilla's approach before the player can pick another, and that read stores Normal
            // for a pair that has none. Without it, the first later read stores Normal then, and the framework's
            // SetPregnancyApproach postfix removes the approach set here.
            x.relations.GetPregnancyApproachForPartner(y);
            foreach ((Pawn p, Pawn q) in new[] { (x, y), (y, x) })
            {
                object data = get.Invoke(null, new object[] { p.relations });
                ((IDictionary)data.GetType().GetField("partners").GetValue(data))[q] = approach;
            }
        }

        private static bool HasApproach(Pawn x, Pawn y)
        {
            MethodInfo get = ModType("VEF.Pawns.VanillaExpandedFramework_Pawn_RelationsTracker_ExposeData_Patch").GetMethod("GetAdditionalPregnancyApproachData", BindingFlags.Public | BindingFlags.Static);
            object data = get.Invoke(null, new object[] { x.relations });
            return ((IDictionary)data.GetType().GetField("partners").GetValue(data)).Contains(y);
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

        private Pawn MakePawn(Map map, IntVec3 at, Gender gender, XenotypeDef xenotype = null)
        {
            PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender, forcedXenotype: xenotype ?? XenotypeDefOf.Baseliner);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            // Held on cooldown until the harness asks for lovin' itself.
            p.mindState.canLovinTick = Now + 1000000;
            pawns.Add(p);
            return p;
        }

        // A charmweaver woman and a baseliner man for the pregnancy-factor check, which needs their chance above 0 without
        // the approach. Random adults can be infertile (a sterilizing hediff, a gene), so make the pair again until it is.
        // Null if 10 tries fail.
        private (Pawn woman, Pawn man) MakeFertilePair(Map map, IntVec3 womanAt, IntVec3 manAt, XenotypeDef womanXenotype)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Pawn woman = MakePawn(map, womanAt, Gender.Female, womanXenotype), man = MakePawn(map, manAt, Gender.Male);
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

        // A group job holds its partners in queue A and their beds in queue B, in the same order: move a partner to the
        // front of both together.
        private static void PutPartnerFirst(Job job, Pawn partner)
        {
            List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A), beds = job.GetTargetQueue(TargetIndex.B);
            int k = partners.FindIndex(x => x.Pawn == partner);
            if (k <= 0) return;
            LocalTargetInfo movedPartner = partners[k], movedBed = beds[k];
            partners.RemoveAt(k);
            beds.RemoveAt(k);
            partners.Insert(0, movedPartner);
            beds.Insert(0, movedBed);
        }

        // Whether each partner in a group job's queue A has its own bed at the same place in queue B.
        private static bool BedsMatch(Job job)
        {
            List<LocalTargetInfo> partners = job.GetTargetQueue(TargetIndex.A), beds = job.GetTargetQueue(TargetIndex.B);
            return partners.Count == beds.Count && partners.Select((x, k) => x.Pawn?.CurrentBed() != null && beds[k].Thing == x.Pawn.CurrentBed()).All(ok => ok);
        }

        private static void Hold(IEnumerable<Pawn> ps)
        {
            foreach (Pawn p in ps) p.mindState.canLovinTick = Now + 1000000;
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
            if (srl == null) { Finish("this mod isn't loaded"); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = Errors().Count;

            noLibido = DefDatabase<GeneDef>.GetNamedSilentFail("RS_Libido_None");
            XenotypeDef charmweaver = DefDatabase<XenotypeDef>.GetNamedSilentFail("RS_Charmweaver");
            Type approachType = GenTypes.GetTypeInAnyAssembly("VEF.Pawns.PregnancyApproachDef");
            Def forHemogen = approachType == null ? null : GenDefDatabase.GetDefSilentFail(approachType, "RS_LovinForHemogen");
            bool loaded = ModsConfig.IsActive(SRLTestPrep.CharmweaversId) && ModsConfig.IsActive(SRLTestPrep.VefId);
            Outcome("mods-loaded", loaded && noLibido != null && charmweaver != null && forHemogen != null,
                "Charmweavers and the framework active=" + loaded + "; RS_Libido_None=" + (noLibido != null) + ", RS_Charmweaver=" + (charmweaver != null)
                + ", RS_LovinForHemogen=" + (forHemogen != null) + "; errors while loading: " + runErrorBaseline);
            if (noLibido == null || charmweaver == null || forHemogen == null) { Finish("Charmweavers' defs are missing"); return; }
            // Lovin' approaches of the scenario's own whose workers always throw (CharmweaversPatches).
            Def failingApproach = (Def)Activator.CreateInstance(approachType), failingInGroup = (Def)Activator.CreateInstance(approachType);
            failingApproach.defName = FailingName;
            failingApproach.label = FailingLabel;
            failingInGroup.defName = FailingInGroupName;
            failingInGroup.label = FailingInGroupLabel;
            // A def hashes and compares by its name's hash, which the game sets only for defs it loads: without it, the two
            // count as one def in the mod's set of approaches turned off.
            failingApproach.ResolveDefNameHash();
            failingInGroup.ResolveDefNameHash();
            CharmweaversPatches.failing.Add(failingApproach);
            CharmweaversPatches.failing.Add(failingInGroup);
            CharmweaversPatches.Apply();
            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = Log.Messages.ToList().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            string hookLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("Vanilla Expanded Framework [" + SRLTestPrep.VefId + "]:"))?.Trim() ?? "(missing)";
            Outcome("diagnostics-report-hook", diagOn && report != null && report.type == LogMessageType.Message && !report.text.Contains("PROBLEM") && hookLine.Contains("RS_LovinForHemogen")
                                               && hookLine.Contains("too: how long lovin' lasts, their effect at the end of lovin', their change to the lovin' toil") && !hookLine.Contains("Not found"),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + "; hook line: " + hookLine));

            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 39, 6);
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
            ThingDef doubleDef = DefDatabase<ThingDef>.GetNamed("DoubleBed");
            Building_Bed shared = Spawn(doubleDef, 1), charmShared = Spawn(doubleDef, 4);
            List<Building_Bed> singles = Enumerable.Range(0, 16).Select(k => Spawn(ThingDefOf.Bed, 7 + 2 * k)).ToList();
            a = MakePawn(map, shared.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, shared.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            c = MakePawn(map, charmShared.GetSleepingSlotPos(0), Gender.Female, charmweaver);
            d = MakePawn(map, charmShared.GetSleepingSlotPos(1), Gender.Male);
            c.relations.AddDirectRelation(PawnRelationDefOf.Spouse, d);
            h = MakePawn(map, singles[0].Position, Gender.Male);
            i = MakePawn(map, singles[1].Position, Gender.Female);
            h.relations.AddDirectRelation(PawnRelationDefOf.Lover, i);
            e = MakePawn(map, singles[2].Position, Gender.Male);
            f = MakePawn(map, singles[3].Position, Gender.Female);
            g = MakePawn(map, singles[4].Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, g);
            (c2, d2) = MakeFertilePair(map, singles[5].Position, singles[6].Position, charmweaver);
            if (c2 == null) { Finish("no fertile pair of a charmweaver and a baseliner in 10 tries"); return; }
            c2.relations.AddDirectRelation(PawnRelationDefOf.Lover, d2);
            e2 = MakePawn(map, singles[7].Position, Gender.Female, charmweaver);
            f2 = MakePawn(map, singles[8].Position, Gender.Male);
            g2 = MakePawn(map, singles[9].Position, Gender.Male);
            e2.relations.AddDirectRelation(PawnRelationDefOf.Lover, f2);
            e2.relations.AddDirectRelation(PawnRelationDefOf.Lover, g2);
            s3 = MakePawn(map, singles[10].Position, Gender.Male);
            e3 = MakePawn(map, singles[11].Position, Gender.Female, charmweaver);
            f3 = MakePawn(map, singles[12].Position, Gender.Female);
            s3.relations.AddDirectRelation(PawnRelationDefOf.Lover, e3);
            s3.relations.AddDirectRelation(PawnRelationDefOf.Lover, f3);
            e3.relations.AddDirectRelation(PawnRelationDefOf.Lover, f3);
            e4 = MakePawn(map, singles[13].Position, Gender.Female, charmweaver);
            f4 = MakePawn(map, singles[14].Position, Gender.Male);
            g4 = MakePawn(map, singles[15].Position, Gender.Male);
            e4.relations.AddDirectRelation(PawnRelationDefOf.Lover, f4);
            e4.relations.AddDirectRelation(PawnRelationDefOf.Lover, g4);
            foreach (Pawn p in new[] { a, h, f }) p.genes.AddGene(noLibido, xenogene: true);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            SetApproach(forHemogen, c, d);
            SetApproach(forHemogen, c2, d2);
            SetApproach(forHemogen, e2, f2);
            SetApproach(forHemogen, e3, f3);
            SetApproach(failingApproach, e, g);
            SetApproach(failingInGroup, e4, f4);
            SetApproach(forHemogen, e4, g4);
            foreach (Pawn p in new[] { c, c2, e2, e3, e4 })
            {
                Gene_Hemogen hemogen = Hemogen(p);
                if (hemogen == null) { Finish(p.LabelShort + ", a charmweaver, has no hemogen gene"); return; }
                hemogen.Value = HemogenStart;
            }
            Building_Bed[] beds = { shared, shared, charmShared, charmShared, singles[0], singles[1], singles[2], singles[3], singles[4], singles[5], singles[6], singles[7], singles[8], singles[9], singles[10], singles[11], singles[12], singles[13], singles[14], singles[15] };
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " (no libido) + " + b.LabelShort + " share a double bed; " + h.LabelShort + " (no libido) + "
                + i.LabelShort + " and " + e.LabelShort + " with lovers " + f.LabelShort + " (no libido) and " + g.LabelShort + " in single beds; charmweaver "
                + c.LabelShort + " + " + d.LabelShort + " share a double bed and charmweaver " + c2.LabelShort + " + " + d2.LabelShort
                + " are in single beds, both pairs set to lovin' for hemogen; charmweaver " + e2.LabelShort + " and lovers " + f2.LabelShort + " (lovin' for hemogen) and "
                + g2.LabelShort + " are in single beds; " + s3.LabelShort + "'s lovers charmweaver " + e3.LabelShort + " and " + f3.LabelShort + ", lovers too and set to lovin' for hemogen, are with " + s3.LabelShort + " in single beds; "
                + e.LabelShort + " and " + g.LabelShort + " are set to a lovin' approach that always fails; charmweaver " + e4.LabelShort + " and lovers " + f4.LabelShort
                + " (a second approach that always fails) and " + g4.LabelShort + " (lovin' for hemogen) are in single beds. " + cleared);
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

                        // A shared bed: no lovin', either way round.
                        SRLLogMark mark = new SRLLogMark();
                        int aJobs = JobsIn(a), bJobs = JobsIn(b);
                        Outcome("no-libido-shared-bed", aJobs == 0 && bJobs == 0,
                            a.LabelShort + " (no libido) got " + aJobs + " and " + b.LabelShort + " " + bJobs + " lovin' jobs in " + Calls + " calls each; "
                            + mark.Last(D, b.LabelShort + " shares a bed with " + a.LabelShort));

                        // Separate beds: the same rule, either way round.
                        mark = new SRLLogMark();
                        int hJobs = JobsIn(h), iJobs = JobsIn(i);
                        Outcome("no-libido-separate-beds", hJobs == 0 && iJobs == 0,
                            h.LabelShort + " (no libido) got " + hJobs + " and " + i.LabelShort + " " + iJobs + " lovin' jobs in " + Calls + " calls each; "
                            + mark.Last(D, h.LabelShort + " starts no lovin'") + " | " + mark.Last(D, i.LabelShort + " starts no lovin'"));

                        // Group lovin': the lover with no libido doesn't join, which leaves g the only partner, so the two
                        // have lovin' as a pair.
                        mark = new SRLLogMark();
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        List<Pawn> joined = group == null ? new List<Pawn>() : group.targetQueueA?.Count > 0 ? group.targetQueueA.Select(x => x.Pawn).ToList() : new List<Pawn> { group.targetA.Pawn };
                        string groupLine = mark.Last(D, e.LabelShort + " rolled group lovin'");
                        Outcome("no-libido-group", group?.def.defName == "SRL_Lovin_Standard" && joined.Count == 1 && joined[0] == g && groupLine.Contains("Only " + g.LabelShort + " can join"),
                            e.LabelShort + "'s lovin' at a group chance of 100%: " + (group == null ? "not given" : group.def.defName + " with " + string.Join("/", joined.Select(p => p.LabelShort)))
                            + " (expected this mod's pair job with " + g.LabelShort + " only, not " + f.LabelShort + "); " + groupLine);

                        // Lovin' for hemogen, in a shared bed, in separate beds, in a group a charmweaver starts and in one she
                        // joins with her feeding partner; and before them, lovin' with the failing approach.
                        Hold(pawns.Except(new[] { c, d, c2, d2, e2, f2, g2, s3, e3, f3, e, g, e4, f4, g4 }));
                        cHemogenBefore = Hemogen(c).Value;
                        c2HemogenBefore = Hemogen(c2).Value;
                        e2HemogenBefore = Hemogen(e2).Value;
                        e3HemogenBefore = Hemogen(e3).Value;
                        e4HemogenBefore = Hemogen(e4).Value;
                        Job failingJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 0)).FirstOrDefault(x => x != null);
                        Job sharedJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c, 0)).FirstOrDefault(x => x != null);
                        Job separateJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c2, 0)).FirstOrDefault(x => x != null);
                        Job groupJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e2, 100)).FirstOrDefault(x => x != null);
                        Job joiningJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(s3, 100)).FirstOrDefault(x => x != null);
                        Job orderedJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e4, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        List<Pawn> groupPartners = groupJob?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        List<Pawn> joiningPartners = joiningJob?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        // The group's outcomes go to its partners in the order of the job's queue: f4 (the failing
                        // approach) first.
                        if (orderedJob != null) PutPartnerFirst(orderedJob, f4);
                        List<Pawn> orderedPartners = orderedJob?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        bool orderedBedsRight = orderedJob != null && BedsMatch(orderedJob);
                        bool right = sharedJob?.def == JobDefOf.Lovin && sharedJob.targetA.Thing == d && separateJob?.def.defName == "SRL_Lovin_Standard" && separateJob.targetA.Thing == d2
                                     && groupJob?.def.defName == "SRL_Lovin_Group_Primary" && groupPartners.Count == 2 && groupPartners.Contains(f2) && groupPartners.Contains(g2)
                                     && joiningJob?.def.defName == "SRL_Lovin_Group_Primary" && joiningPartners.Count == 2 && joiningPartners.Contains(e3) && joiningPartners.Contains(f3)
                                     && failingJob?.def.defName == "SRL_Lovin_Standard" && failingJob.targetA.Thing == g
                                     && orderedJob?.def.defName == "SRL_Lovin_Group_Primary" && orderedPartners.SequenceEqual(new[] { f4, g4 }) && orderedBedsRight;
                        Outcome("hemogen-jobs-given", right, c.LabelShort + " " + sharedJob?.def.defName + " with " + sharedJob?.targetA.Thing?.LabelShort + "; "
                                                             + c2.LabelShort + " " + separateJob?.def.defName + " with " + separateJob?.targetA.Thing?.LabelShort + "; "
                                                             + e2.LabelShort + " " + groupJob?.def.defName + " with " + string.Join("/", groupPartners.Select(p => p.LabelShort)) + "; "
                                                             + s3.LabelShort + " " + joiningJob?.def.defName + " with " + string.Join("/", joiningPartners.Select(p => p.LabelShort)) + "; "
                                                             + e.LabelShort + " (failing approach) " + failingJob?.def.defName + " with " + failingJob?.targetA.Thing?.LabelShort + "; "
                                                             + e4.LabelShort + " " + orderedJob?.def.defName + " with " + string.Join("/", orderedPartners.Select(p => p.LabelShort))
                                                             + " (" + f4.LabelShort + "/" + g4.LabelShort + " expected), each with their own bed=" + orderedBedsRight);
                        if (!right) { Finish("lovin' for hemogen didn't start as expected"); return; }
                        lovinMark = new SRLLogMark();
                        // The failing approach first, with a shorter lovin', so that its toil change and then its effect
                        // at the end of lovin' fail before lovin' for hemogen needs them.
                        CharmweaversPatches.fixedDuration = FailingBaseTicks;
                        e.jobs.StartJob(failingJob, JobCondition.InterruptForced);
                        CharmweaversPatches.fixedDuration = BaseTicks;
                        c.jobs.StartJob(sharedJob, JobCondition.InterruptForced);
                        c2.jobs.StartJob(separateJob, JobCondition.InterruptForced);
                        e2.jobs.StartJob(groupJob, JobCondition.InterruptForced);
                        s3.jobs.StartJob(joiningJob, JobCondition.InterruptForced);
                        e4.jobs.StartJob(orderedJob, JobCondition.InterruptForced);
                        CharmweaversPatches.fixedDuration = 0;

                        // Each job has set its timer and no tick has run since, so the timers are the full durations. The
                        // approach makes lovin' 110% as long; the group whose starter has no approach with its partners,
                        // and the failing approach (at 100%), keep their base.
                        int c2Ticks = TicksLeft(c2), e2Ticks = TicksLeft(e2), s3Ticks = TicksLeft(s3), eTicks = TicksLeft(e);
                        string c2Start = lovinMark.Last(D, c2.LabelShort + " starts lovin' with " + d2.LabelShort);
                        string e2Start = lovinMark.Last(D, e2.LabelShort + " starts group lovin' with ");
                        const string Longer = "(110% as long, for their lovin' approach)";
                        Outcome("lovin-for-hemogen-duration", c2Ticks == LongerTicks && e2Ticks == LongerTicks && s3Ticks == BaseTicks && eTicks == FailingBaseTicks
                                                              && c2Start.Contains(Longer) && e2Start.Contains(Longer),
                            "base duration " + BaseTicks + " ticks: " + c2.LabelShort + "'s lovin' lasts " + c2Ticks + " and " + e2.LabelShort + "'s group lovin' " + e2Ticks + " ("
                            + LongerTicks + " expected), " + s3.LabelShort + "'s group lovin' " + s3Ticks + " (" + BaseTicks + " expected); base " + FailingBaseTicks + ": "
                            + e.LabelShort + "'s lovin' " + eTicks + " (" + FailingBaseTicks + " expected); both start messages should say \"" + Longer + "\": " + c2Start + " | " + e2Start);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    Pawn[] lovers = { c, d, c2, d2, e2, f2, g2, s3, e3, f3, e, g, e4, f4, g4 };
                    if (!toilChecked && ((new[] { c2, d2, e3, f3 }.All(p => LovinToil(p) != null)) || t > 300))
                    {
                        // The approach's feeding effect is one more pre-tick action on the charmweaver's lovin' toil; the
                        // partner's toil, made by the same code, has none. The failing approach's toil change has already
                        // failed by now, in the lovin' started first.
                        toilChecked = true;
                        int charmActions = LovinToil(c2)?.preTickActions?.Count ?? -1, partnerActions = LovinToil(d2)?.preTickActions?.Count ?? -1;
                        toilEffectRight = partnerActions >= 0 && charmActions == partnerActions + 1;
                        Outcome("lovin-for-hemogen-toil-effect", toilEffectRight,
                            c2.LabelShort + "'s lovin' toil has " + charmActions + " pre-tick actions, " + d2.LabelShort + "'s " + partnerActions + " (one more expected for " + c2.LabelShort + ")");
                        e3ToilActions = LovinToil(e3)?.preTickActions?.Count ?? -1;
                        f3ToilActions = LovinToil(f3)?.preTickActions?.Count ?? -1;
                    }
                    if (t <= 30 || (lovers.Any(InLovin) && t < 6000)) return;
                    {
                        if (lovers.Any(InLovin)) { Finish("lovin' still running after 6000 ticks"); return; }
                        float cGain = Hemogen(c).Value - cHemogenBefore, c2Gain = Hemogen(c2).Value - c2HemogenBefore;
                        Outcome("lovin-for-hemogen-shared-bed", cGain >= HemogenGainAtLeast && BloodLoss(d) > 0f,
                            c.LabelShort + "'s hemogen " + cHemogenBefore.ToString("0.000") + " to " + Hemogen(c).Value.ToString("0.000") + " (at least +" + HemogenGainAtLeast
                            + " expected); " + d.LabelShort + "'s blood loss " + BloodLoss(d).ToString("0.000"));
                        // The approach's pregnancy chance factor (x0.5) is the framework's patch on
                        // PregnancyUtility.PregnancyChanceForPartners, which this mod's pregnancy roll calls too.
                        MethodInfo withoutApproach = typeof(PregnancyUtility).GetMethod("PregnancyChanceForPartnersWithoutPregnancyApproach", BindingFlags.NonPublic | BindingFlags.Static);
                        float plain = (float)withoutApproach.Invoke(null, new object[] { c2, d2 });
                        float withApproach = PregnancyUtility.PregnancyChanceForPartners(c2, d2);
                        string expected = "pregnancy chance " + (0.05f * withApproach).ToStringPercent("0.#");
                        string c2Line = lovinMark.Last(D, c2.LabelShort + " gets lovin' with " + d2.LabelShort + ": ");
                        MethodInfo forPartners = typeof(PregnancyUtility).GetMethod("PregnancyChanceForPartners", BindingFlags.Public | BindingFlags.Static);
                        Outcome("hemogen-pregnancy-factor", plain > 0f && Math.Abs(withApproach - 0.5f * plain) < 0.0001f && c2Line.Contains(expected),
                            c2.LabelShort + " and " + d2.LabelShort + "'s chance " + plain.ToString("0.000") + " without the approach, " + withApproach.ToString("0.000")
                            + " with it (x0.5 expected); postfixes on PregnancyChanceForPartners: "
                            + SRLTestPrep.PatchOwners(forPartners, "Postfixes") + "; approach set for the pair: " + HasApproach(c2, d2) + "; this mod's outcome message should say \"" + expected + "\": " + c2Line);
                        // In this mod's own jobs the hook gives what the framework's patches give in vanilla's.
                        Outcome("lovin-for-hemogen-separate-beds", c2Gain >= HemogenGainAtLeast && BloodLoss(d2) > 0f && c2Line.Contains(ApproachEffect + " with " + d2.LabelShort),
                            c2.LabelShort + "'s hemogen " + c2HemogenBefore.ToString("0.000") + " to " + Hemogen(c2).Value.ToString("0.000") + " (at least +" + HemogenGainAtLeast
                            + " expected); " + d2.LabelShort + "'s blood loss " + BloodLoss(d2).ToString("0.000") + "; outcome message: " + c2Line);
                        float e2Gain = Hemogen(e2).Value - e2HemogenBefore;
                        string e2Line = lovinMark.Last(D, e2.LabelShort + "'s group lovin' outcomes.");
                        Outcome("lovin-for-hemogen-group", e2Gain >= HemogenGainAtLeast && BloodLoss(f2) > 0f && BloodLoss(g2) == 0f && e2Line.EndsWith(ApproachEffect + " with " + f2.LabelShort + "."),
                            e2.LabelShort + "'s hemogen " + e2HemogenBefore.ToString("0.000") + " to " + Hemogen(e2).Value.ToString("0.000") + " (at least +" + HemogenGainAtLeast
                            + " expected); blood loss of " + f2.LabelShort + " (lovin' for hemogen) " + BloodLoss(f2).ToString("0.000") + ", of " + g2.LabelShort + " (not set) "
                            + BloodLoss(g2).ToString("0.000") + " (none expected); outcome message: " + e2Line);
                        // Between two partners who join a group: the feeding at the end of lovin' applies, but the feeding
                        // effect doesn't, as the joining charmweaver's job's first target is the starter, not her partner.
                        float e3Gain = Hemogen(e3).Value - e3HemogenBefore;
                        bool e3Fed = e3Gain >= HemogenGainAtLeast && BloodLoss(f3) > 0f && BloodLoss(s3) == 0f;
                        string e3Line = lovinMark.Last(D, e3.LabelShort + "'s group lovin' outcomes.");
                        Outcome("lovin-for-hemogen-joining-partners", e3Fed && e3Line.EndsWith(ApproachEffect + " with " + f3.LabelShort + ".") && f3ToilActions >= 0 && e3ToilActions == f3ToilActions,
                            "in " + s3.LabelShort + "'s group, " + e3.LabelShort + "'s hemogen " + e3HemogenBefore.ToString("0.000") + " to " + Hemogen(e3).Value.ToString("0.000") + " (at least +"
                            + HemogenGainAtLeast + " expected); blood loss of " + f3.LabelShort + " (lovin' for hemogen) " + BloodLoss(f3).ToString("0.000") + ", of " + s3.LabelShort
                            + " (not set) " + BloodLoss(s3).ToString("0.000") + " (none expected); lovin' toil pre-tick actions " + e3.LabelShort + " " + e3ToilActions + ", "
                            + f3.LabelShort + " " + f3ToilActions + " (the same expected: no feeding effect aimed at the starter); outcome message: " + e3Line);
                        // The failing approach failed first, in both places, and was turned off on its own: one warning
                        // each, and lovin' for hemogen still changed the toil and fed the charmweavers afterward.
                        List<LogMessage> failingWarnings = lovinMark.Since().Where(m => m.type == LogMessageType.Warning && m.text.Contains(FailingName)).ToList();
                        int toilWarnings = failingWarnings.Where(m => m.text.Contains("failed to change this mod's lovin' toil")).Sum(m => m.repeats);
                        int effectWarnings = failingWarnings.Where(m => m.text.Contains("failed at the end of this mod's lovin'")).Sum(m => m.repeats);
                        string eLine = lovinMark.Last(D, e.LabelShort + " gets lovin' with " + g.LabelShort + ": "), gLine = lovinMark.Last(D, g.LabelShort + " gets lovin' with " + e.LabelShort + ": ");
                        string FailingEffect(Pawn partner) => EffectPrefix + FailingLabel + " with " + partner.LabelShort;
                        const string FailedNow = " failed, so it's turned off", TurnedOff = " (turned off after it failed)";
                        bool linesRight = (eLine.Contains(FailingEffect(g) + FailedNow) && gLine.Contains(FailingEffect(e) + TurnedOff))
                                          || (gLine.Contains(FailingEffect(e) + FailedNow) && eLine.Contains(FailingEffect(g) + TurnedOff));
                        bool othersFed = c2Gain >= HemogenGainAtLeast && e2Gain >= HemogenGainAtLeast && e3Fed;
                        Type diagnostics = ModType("SameRoomLovin.SRL_Diagnostics");
                        SRLLogMark reportMark = new SRLLogMark();
                        diagnostics.GetMethod("Report", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                        LogMessage report = reportMark.Since().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
                        string hookLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("Vanilla Expanded Framework [" + SRLTestPrep.VefId + "]:"))?.Trim() ?? "(missing)";
                        bool reportRight = report?.type == LogMessageType.Warning && hookLine.Contains(FailingName + "'s change to the lovin' toil failed and was turned off")
                                           && hookLine.Contains(FailingName + "'s effect at the end of lovin' failed and was turned off") && !hookLine.Contains("RS_LovinForHemogen's");
                        Outcome("failing-approach-isolated", toilWarnings == 1 && effectWarnings == 1 && linesRight && toilEffectRight && othersFed && reportRight,
                            "warnings naming " + FailingName + ": " + toilWarnings + " for the lovin' toil, " + effectWarnings + " for the end of lovin' (one each expected); outcome messages: "
                            + eLine + " | " + gLine + "; afterward lovin' for hemogen changed " + c2.LabelShort + "'s toil=" + toilEffectRight + " and fed " + c2.LabelShort + ", "
                            + e2.LabelShort + " and " + e3.LabelShort + "=" + othersFed + "; the diagnostic report, logged as " + (report?.type.ToString() ?? "nothing")
                            + " (a warning expected), says: " + hookLine);
                        // A failure doesn't stop the partners after it in the same call: e4's group lists f4, whose approach
                        // fails here for the first time, before g4. Only a charmweaver's own call feeds, so g4's blood loss
                        // comes from e4's call alone.
                        float e4Gain = Hemogen(e4).Value - e4HemogenBefore;
                        string e4Line = lovinMark.Last(D, e4.LabelShort + "'s group lovin' outcomes.");
                        int groupEffectWarnings = lovinMark.Since().Where(m => m.type == LogMessageType.Warning && m.text.Contains(FailingInGroupName)
                                                                               && m.text.Contains("failed at the end of this mod's lovin'")).Sum(m => m.repeats);
                        string sameCall = EffectPrefix + FailingInGroupLabel + " with " + f4.LabelShort + FailedNow + ", " + HemogenLabel + " with " + g4.LabelShort + ".";
                        Outcome("failing-approach-same-call", groupEffectWarnings == 1 && e4Line.EndsWith(sameCall) && e4Gain >= HemogenGainAtLeast && BloodLoss(g4) > 0f,
                            "in " + e4.LabelShort + "'s group, " + e4.LabelShort + "'s hemogen " + e4HemogenBefore.ToString("0.000") + " to " + Hemogen(e4).Value.ToString("0.000")
                            + " (at least +" + HemogenGainAtLeast + " expected); blood loss of " + g4.LabelShort + " (lovin' for hemogen, after " + f4.LabelShort + ") "
                            + BloodLoss(g4).ToString("0.000") + "; warnings for " + FailingInGroupName + " at the end of lovin': " + groupEffectWarnings
                            + " (one expected); the outcome message should end \"" + sameCall + "\": " + e4Line);
                        CheckBrokenDurations();
                        List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    }
                    Finish("all stages ran");
                    return;
            }
        }

        // Lovin' approaches whose duration factor isn't a number above 0, as only a broken def could have: the factor is
        // ignored (lovin' lasts as long as without it), with one warning and a line in the diagnostic report for each
        // approach, and lovin' for hemogen's factor still counts beside it. Asked of the mod's duration factor directly,
        // for h (who has no libido, so starts no lovin') with i and b, at the end of the run. The report is logged as a
        // plain message before the broken factors and as a warning after; the approach that failed earlier in the run
        // would make it a warning anyway, so the mod's record of it is set aside until then.
        private void CheckBrokenDurations()
        {
            Type approachType = ModType("VEF.Pawns.PregnancyApproachDef");
            FieldInfo multiplier = approachType.GetField("lovinDurationMultiplier") ?? throw new Exception("PregnancyApproachDef.lovinDurationMultiplier not found");
            Def forHemogen = GenDefDatabase.GetDefSilentFail(approachType, "RS_LovinForHemogen");
            float hemogenFactor = (float)multiplier.GetValue(forHemogen);
            Type hooks = ModType("SameRoomLovin.SRL_ModHooks");
            MethodInfo factorOf = hooks.GetMethod("LovinDurationFactor", BindingFlags.NonPublic | BindingFlags.Static)
                                  ?? throw new Exception("SRL_ModHooks.LovinDurationFactor not found");
            float Factor(params Pawn[] partners) => (float)factorOf.Invoke(null, new object[] { h, partners });
            HashSet<Def> Failed(string name) => hooks.GetField(name, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as HashSet<Def>
                                                ?? throw new Exception("SRL_ModHooks." + name + " not found");
            LogMessage Report()
            {
                SRLLogMark reportMark = new SRLLogMark();
                ModType("SameRoomLovin.SRL_Diagnostics").GetMethod("Report", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                return reportMark.Since().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            }
            HashSet<Def> failedEffects = Failed("failedApproachEffects"), failedToils = Failed("failedApproachToils");
            List<Def> setAsideEffects = failedEffects.ToList(), setAsideToils = failedToils.ToList();
            failedEffects.Clear();
            failedToils.Clear();
            LogMessage reportBefore = Report();
            SetApproach(forHemogen, h, b);
            SRLLogMark mark = new SRLLogMark();
            List<string> steps = new List<string>(), names = new List<string>();
            bool right = true;
            foreach (float bad in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            {
                Def broken = (Def)Activator.CreateInstance(approachType);
                broken.defName = "SRLTest_BrokenDuration" + names.Count;
                broken.label = "srltest broken duration " + names.Count;
                broken.ResolveDefNameHash();
                multiplier.SetValue(broken, bad);
                names.Add(broken.defName);
                SetApproach(broken, h, i);
                float alone = Factor(i), again = Factor(i), beside = Factor(i, b);
                int warnings = mark.Count(m => m.type == LogMessageType.Warning && m.text.Contains(broken.defName));
                bool ok = alone == 1f && again == 1f && Math.Abs(beside - hemogenFactor) < 0.0001f && warnings == 1;
                right &= ok;
                steps.Add(bad + ": " + alone + ", again " + again + ", beside lovin' for hemogen " + beside + ", " + warnings + " warning(s)" + (ok ? "" : " WRONG"));
            }
            LogMessage reportAfter = Report();
            failedEffects.UnionWith(setAsideEffects);
            failedToils.UnionWith(setAsideToils);
            string hookLine = reportAfter?.text.Split('\n')
                .FirstOrDefault(l => l.Contains("Vanilla Expanded Framework [" + SRLTestPrep.VefId + "]:"))?.Trim() ?? "(missing)";
            List<string> unreported = names.Where(n => !hookLine.Contains(n + "'s lovin' duration factor, ")).ToList();
            Outcome("broken-approach-duration", right && unreported.Count == 0,
                "factors for 0, -1, NaN and infinity, each with its own approach, alone and asked again (1 expected each time), and beside lovin' for hemogen ("
                + hemogenFactor + " expected), with one warning each: " + string.Join("; ", steps) + "; not in the diagnostic report: "
                + (unreported.Count == 0 ? "none" : string.Join(", ", unreported)));
            string Level(LogMessage report) => report == null ? "missing" : report.type == LogMessageType.Warning ? "a warning" : "a plain message";
            Outcome("broken-approach-report-warning", reportBefore?.type == LogMessageType.Message && reportAfter?.type == LogMessageType.Warning,
                "the diagnostic report, with the approach that failed earlier set aside, was " + Level(reportBefore) + " before the broken factors and "
                + Level(reportAfter) + " after (a plain message, then a warning, expected)");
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=charmweavers tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }

    // The charmweavers scenario's Harmony patches: a fixed base duration for lovin' in this mod's jobs while the scenario
    // sets one, and failures for the scenario's own lovin' approach, which has the framework's base worker (whose methods
    // do nothing) and isn't in the def database.
    internal static class CharmweaversPatches
    {
        public static int fixedDuration;
        public static readonly HashSet<Def> failing = new HashSet<Def>();

        public static void Apply()
        {
            Harmony harmony = new Harmony("srltest.charmweavers");
            Type worker = GenTypes.GetTypeInAnyAssembly("VEF.Pawns.PregnancyApproachWorker") ?? throw new Exception("VEF.Pawns.PregnancyApproachWorker not found");
            Patch(harmony, AccessTools.Method(GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_LovinUtility"), "RandomLovinDurationTicks"), nameof(FixedDuration));
            Patch(harmony, AccessTools.Method(worker, "PostLovinEffect"), nameof(FailFor));
            Patch(harmony, AccessTools.Method(worker, "ModifyLovinToil"), nameof(FailFor));
        }

        private static void Patch(Harmony harmony, MethodInfo target, string prefix)
        {
            if (target == null) throw new Exception("method to patch not found (" + prefix + ")");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(CharmweaversPatches), prefix));
        }

        private static bool FixedDuration(ref int __result)
        {
            if (fixedDuration <= 0) return true;
            __result = fixedDuration;
            return false;
        }

        // Charmweavers' worker calls these base methods too, so only the failing approaches' workers throw, as a broken
        // worker of another mod's would.
        private static void FailFor(object __instance)
        {
            if (__instance.GetType().GetField("def")?.GetValue(__instance) is Def def && failing.Contains(def))
                throw new InvalidOperationException("srltest: the failing lovin' approach's worker always throws");
        }
    }
}
