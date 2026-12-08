using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    // shared bed, in separate beds and in group lovin' that a charmweaver starts. `-srltest=charmweavers`.
    public class SRLCharmweaversTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40;
        private const float HemogenStart = 0.3f;
        // Lovin' for hemogen gives 0.1 hemogen; the charmweaver's hemogen drain takes far less during one lovin'.
        private const float HemogenGainAtLeast = 0.05f;
        // How this mod's outcome messages name the approach's effect at the end of lovin'.
        private const string ApproachEffect = "Vanilla Expanded Framework's lovin' approach effect: Lovin' for hemogen (pregnancy chance ×50%)";

        private enum Stage { Start, Wait, Running, Done }

        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        // a (no libido) and b share a double bed; h (no libido) and i are lovers in separate beds; e is the lover of f (no
        // libido) and g; charmweaver c and d share a double bed and charmweaver c2 and d2 are lovers in separate beds,
        // both pairs set to lovin' for hemogen; charmweaver e2 is the lover of f2 (set to lovin' for hemogen) and g2 (not
        // set), in separate beds.
        private Pawn a, b, h, i, e, f, g, c, d, c2, d2, e2, f2, g2;
        private GeneDef noLibido;
        private float cHemogenBefore, c2HemogenBefore, e2HemogenBefore;
        private bool toilChecked;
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

        // Harmony's postfixes on a method, by owner, read by reflection (no Harmony types in this assembly's signatures).
        private static string PostfixOwners(MethodBase method)
        {
            Type harmony = GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony");
            object info = harmony?.GetMethod("GetPatchInfo", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, new object[] { method });
            if (info == null) return "none";
            List<string> owners = new List<string>();
            foreach (object patch in (IEnumerable)Member(info, "Postfixes"))
                owners.Add((string)Member(patch, "owner"));
            return owners.Count == 0 ? "none" : string.Join(", ", owners);
        }

        private static object Member(object x, string name) =>
            x.GetType().GetField(name)?.GetValue(x) ?? x.GetType().GetProperty(name)?.GetValue(x) ?? throw new Exception(x.GetType().Name + " has no " + name);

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
            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = Log.Messages.ToList().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            string hookLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("Vanilla Expanded Framework [" + SRLTestPrep.VefId + "]:"))?.Trim() ?? "(missing)";
            Outcome("diagnostics-report-hook", diagOn && report != null && report.type == LogMessageType.Message && !report.text.Contains("PROBLEM") && hookLine.Contains("RS_LovinForHemogen")
                                               && hookLine.Contains("too: how long lovin' lasts, their effect at the end of lovin', their change to the lovin' toil") && !hookLine.Contains("Not found"),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + "; hook line: " + hookLine));

            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 29, 6);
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
            List<Building_Bed> singles = Enumerable.Range(0, 10).Select(k => Spawn(ThingDefOf.Bed, 7 + 2 * k)).ToList();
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
            c2 = MakePawn(map, singles[5].Position, Gender.Female, charmweaver);
            d2 = MakePawn(map, singles[6].Position, Gender.Male);
            c2.relations.AddDirectRelation(PawnRelationDefOf.Lover, d2);
            e2 = MakePawn(map, singles[7].Position, Gender.Female, charmweaver);
            f2 = MakePawn(map, singles[8].Position, Gender.Male);
            g2 = MakePawn(map, singles[9].Position, Gender.Male);
            e2.relations.AddDirectRelation(PawnRelationDefOf.Lover, f2);
            e2.relations.AddDirectRelation(PawnRelationDefOf.Lover, g2);
            foreach (Pawn p in new[] { a, h, f }) p.genes.AddGene(noLibido, xenogene: true);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            SetApproach(forHemogen, c, d);
            SetApproach(forHemogen, c2, d2);
            SetApproach(forHemogen, e2, f2);
            foreach (Pawn p in new[] { c, c2, e2 })
            {
                Gene_Hemogen hemogen = Hemogen(p);
                if (hemogen == null) { Finish(p.LabelShort + ", a charmweaver, has no hemogen gene"); return; }
                hemogen.Value = HemogenStart;
            }
            Building_Bed[] beds = { shared, shared, charmShared, charmShared, singles[0], singles[1], singles[2], singles[3], singles[4], singles[5], singles[6], singles[7], singles[8], singles[9] };
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " (no libido) + " + b.LabelShort + " share a double bed; " + h.LabelShort + " (no libido) + "
                + i.LabelShort + " and " + e.LabelShort + " with lovers " + f.LabelShort + " (no libido) and " + g.LabelShort + " in single beds; charmweaver "
                + c.LabelShort + " + " + d.LabelShort + " share a double bed and charmweaver " + c2.LabelShort + " + " + d2.LabelShort
                + " are in single beds, both pairs set to lovin' for hemogen; charmweaver " + e2.LabelShort + " and lovers " + f2.LabelShort + " (lovin' for hemogen) and "
                + g2.LabelShort + " are in single beds. " + cleared);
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

                        // Group lovin': the lover with no libido doesn't join.
                        mark = new SRLLogMark();
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        List<Pawn> joined = group?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        Outcome("no-libido-group", group != null && joined.Count == 1 && joined[0] == g,
                            e.LabelShort + "'s group lovin' " + (group == null ? "not given" : "with " + string.Join("/", joined.Select(p => p.LabelShort))) + " (expected "
                            + g.LabelShort + " only, not " + f.LabelShort + "); " + mark.Last(D, e.LabelShort + " rolled group lovin'"));

                        // Lovin' for hemogen, in a shared bed, in separate beds and in a group.
                        Hold(pawns.Except(new[] { c, d, c2, d2, e2, f2, g2 }));
                        cHemogenBefore = Hemogen(c).Value;
                        c2HemogenBefore = Hemogen(c2).Value;
                        e2HemogenBefore = Hemogen(e2).Value;
                        Job sharedJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c, 0)).FirstOrDefault(x => x != null);
                        Job separateJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c2, 0)).FirstOrDefault(x => x != null);
                        Job groupJob = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e2, 100)).FirstOrDefault(x => x != null);
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        List<Pawn> groupPartners = groupJob?.GetTargetQueue(TargetIndex.A).Select(x => x.Pawn).ToList() ?? new List<Pawn>();
                        bool right = sharedJob?.def == JobDefOf.Lovin && sharedJob.targetA.Thing == d && separateJob?.def.defName == "SRL_Lovin_Standard" && separateJob.targetA.Thing == d2
                                     && groupJob?.def.defName == "SRL_Lovin_Group_Primary" && groupPartners.Count == 2 && groupPartners.Contains(f2) && groupPartners.Contains(g2);
                        Outcome("hemogen-jobs-given", right, c.LabelShort + " " + sharedJob?.def.defName + " with " + sharedJob?.targetA.Thing?.LabelShort + "; "
                                                             + c2.LabelShort + " " + separateJob?.def.defName + " with " + separateJob?.targetA.Thing?.LabelShort + "; "
                                                             + e2.LabelShort + " " + groupJob?.def.defName + " with " + string.Join("/", groupPartners.Select(p => p.LabelShort)));
                        if (!right) { Finish("lovin' for hemogen didn't start as expected"); return; }
                        lovinMark = new SRLLogMark();
                        c.jobs.StartJob(sharedJob, JobCondition.InterruptForced);
                        c2.jobs.StartJob(separateJob, JobCondition.InterruptForced);
                        e2.jobs.StartJob(groupJob, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    Pawn[] lovers = { c, d, c2, d2, e2, f2, g2 };
                    if (!toilChecked && ((LovinToil(c2) != null && LovinToil(d2) != null) || t > 300))
                    {
                        // The approach's feeding effect is one more pre-tick action on the charmweaver's lovin' toil; the
                        // partner's toil, made by the same code, has none.
                        toilChecked = true;
                        int charmActions = LovinToil(c2)?.preTickActions?.Count ?? -1, partnerActions = LovinToil(d2)?.preTickActions?.Count ?? -1;
                        Outcome("lovin-for-hemogen-toil-effect", partnerActions >= 0 && charmActions == partnerActions + 1,
                            c2.LabelShort + "'s lovin' toil has " + charmActions + " pre-tick actions, " + d2.LabelShort + "'s " + partnerActions + " (one more expected for " + c2.LabelShort + ")");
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
                            + PostfixOwners(forPartners) + "; approach set for the pair: " + HasApproach(c2, d2) + "; this mod's outcome message should say \"" + expected + "\": " + c2Line);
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
                        string c2Start = lovinMark.Last(D, c2.LabelShort + " starts lovin' with " + d2.LabelShort);
                        string e2Start = lovinMark.Last(D, e2.LabelShort + " starts group lovin' with ");
                        const string Longer = "(110% as long, for their lovin' approach)";
                        Outcome("lovin-for-hemogen-duration", c2Start.Contains(Longer) && e2Start.Contains(Longer),
                            "both start messages should say \"" + Longer + "\": " + c2Start + " | " + e2Start);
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=charmweavers tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
