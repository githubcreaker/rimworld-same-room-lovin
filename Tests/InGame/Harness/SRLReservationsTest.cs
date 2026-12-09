using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Reservations during group lovin', as vanilla's lovin' holds them for a pair. S has three lovers in single beds in
    // one room: P1 and P2 join S's group lovin'; X is on lovin' cooldown when it starts. D is a colonist standing in the
    // room, as a doctor or builder would.
    //   member-bed-held: each member holds its own bed during the lovin', so no one can take the bed away.
    //   left-partner-released: when P1 is drafted out, S releases P1 (others can rescue or tend it), and still holds P2.
    //   starter-not-taken: X, off cooldown, doesn't choose S while S leads the group; the reason is logged.
    // Active only with `-srltest=reservations`. Diagnostic logging is on.
    public class SRLReservationsTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private enum Stage { Start, WaitBeds, Grouped, AfterDraft, AfterX, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, quitFrame, runErrorBaseline;
        private bool finished, quitRequested, anyFail;
        private readonly List<string> outcomes = new List<string>();
        private Pawn s, p1, p2, x, d;
        private Building_Bed bedS, bedP1, bedP2, bedX;

        public SRLReservationsTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "reservations";
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static int Now => Find.TickManager.TicksGame;
        private static int ErrorCount() => Log.Messages.ToList().Count(m => m.type == LogMessageType.Error);

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            return (Job)typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(giver, new object[] { pawn });
        }

        private static string JobOf(Pawn p) => p.CurJobDef?.defName ?? "none";

        // Who holds a reservation on t that `asker` respects, or "nobody".
        private static string Holder(Thing t, Pawn asker) => asker.Map.reservationManager.FirstRespectedReserver(t, asker)?.LabelShort ?? "nobody";

        private void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private void Next(Stage st)
        {
            stage = st;
            stageTick = Now;
        }

        private static CellRect FindClearRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 60f, useCenter: true))
            {
                CellRect r = new CellRect(cell.x + 6, cell.z + 6, w, h);
                if (!r.InBounds(map)) continue;
                if (r.Cells.All(c => c.GetTerrain(map) is TerrainDef t && !t.IsWater && t.passability == Traversability.Standable && c.GetFirstPawn(map) == null
                                     && c.GetEdifice(map) == null && c.GetThingList(map).All(th => th.def.destroyable) && !c.Fogged(map)))
                    return r;
            }
            throw new Exception("no clear land for a " + w + "x" + h + " test room");
        }

        private static Pawn MakePawn(Map map, IntVec3 at, Gender gender)
        {
            Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
                allowPregnant: false, allowAddictions: false, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender));
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            // Held off lovin' until the test gives it, so no pawn's own hourly roll starts any first.
            p.mindState.canLovinTick = Now + 10000000;
            return p;
        }

        private static Building_Bed SpawnBed(Map map, IntVec3 at)
        {
            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
            bed.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(bed, at, map, Rot4.North, WipeMode.Vanish);
            return bed;
        }

        private static void LieDown(Pawn p, Building_Bed bed)
        {
            p.ownership.ClaimBedIfNonMedical(bed);
            p.jobs.StopAll();
            p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, bed), JobCondition.InterruptForced);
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
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();
            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 13, 6);
            foreach (IntVec3 c in rect)
                foreach (Thing t in c.GetThingList(map).ToList())
                    if (!(t is Pawn)) t.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 c in rect.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, c, map, WipeMode.Vanish);
            }
            foreach (IntVec3 c in rect.ContractedBy(1)) map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
            int z = rect.minZ + 1;
            bedS = SpawnBed(map, new IntVec3(rect.minX + 1, 0, z));
            bedP1 = SpawnBed(map, new IntVec3(rect.minX + 3, 0, z));
            bedP2 = SpawnBed(map, new IntVec3(rect.minX + 5, 0, z));
            bedX = SpawnBed(map, new IntVec3(rect.minX + 7, 0, z));
            s = MakePawn(map, bedS.Position, Gender.Male);
            p1 = MakePawn(map, bedP1.Position, Gender.Female);
            p2 = MakePawn(map, bedP2.Position, Gender.Female);
            x = MakePawn(map, bedX.Position, Gender.Female);
            d = MakePawn(map, new IntVec3(rect.minX + 10, 0, z + 2), Gender.Male);
            foreach (Pawn lover in new[] { p1, p2, x }) s.relations.AddDirectRelation(PawnRelationDefOf.Lover, lover);
            LieDown(s, bedS);
            LieDown(p1, bedP1);
            LieDown(p2, bedP2);
            LieDown(x, bedX);
            d.jobs.StopAll();
            d.jobs.StartJob(JobMaker.MakeJob(JobDefOf.Wait, 100000), JobCondition.InterruptForced);
            Log.Message(P + "room " + rect + ": S=" + s.LabelShort + " with lovers P1=" + p1.LabelShort + ", P2=" + p2.LabelShort + ", X=" + x.LabelShort + " in single beds; D="
                        + d.LabelShort + " stands by");
            Next(Stage.WaitBeds);
        }

        private void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.WaitBeds:
                    if (t < 30 || (new[] { s, p1, p2, x }.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    s.mindState.canLovinTick = 0;
                    p1.mindState.canLovinTick = 0;
                    p2.mindState.canLovinTick = 0;
                    Job group = GiveLovinJob(s, 100);
                    if (group?.def.defName != "SRL_Lovin_Group_Primary") { Finish("S got no group lovin' job: " + (group?.def.defName ?? "null")); return; }
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.Grouped);
                    return;

                case Stage.Grouped:
                    if (t < 20) return;
                    if (JobOf(s) != "SRL_Lovin_Group_Primary" || JobOf(p1) != "SRL_Lovin_Group_Secondary" || JobOf(p2) != "SRL_Lovin_Group_Secondary")
                    {
                        Finish("the group didn't start: S " + JobOf(s) + ", P1 " + JobOf(p1) + ", P2 " + JobOf(p2));
                        return;
                    }
                    Outcome("member-bed-held", !d.CanReserve(bedP1) && !d.CanReserve(bedP2) && !d.CanReserve(bedS),
                        "during group lovin', can D reserve P1's bed: " + d.CanReserve(bedP1) + " (held by " + Holder(bedP1, d) + "), P2's: " + d.CanReserve(bedP2)
                        + " (held by " + Holder(bedP2, d) + "), S's: " + d.CanReserve(bedS) + " (held by " + Holder(bedS, d) + "); false expected for all three");
                    p1.drafter.Drafted = true;
                    Next(Stage.AfterDraft);
                    return;

                case Stage.AfterDraft:
                    if (t < 5) return;
                    bool groupGoes = JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(p2) == "SRL_Lovin_Group_Secondary";
                    Outcome("left-partner-released", groupGoes && d.CanReserve(p1) && !d.CanReserve(p2),
                        "after P1 was drafted out (now " + JobOf(p1) + "), the group goes on=" + groupGoes + "; can D reserve P1, to rescue or tend it: " + d.CanReserve(p1)
                        + " (held by " + Holder(p1, d) + "; true expected), P2, still in the group: " + d.CanReserve(p2) + " (held by " + Holder(p2, d) + "; false expected)");
                    p1.drafter.Drafted = false;
                    x.mindState.canLovinTick = 0;
                    int before = Log.Messages.ToList().Count;
                    List<Job> fromX = Enumerable.Range(0, 20).Select(_ => GiveLovinJob(x, 0)).ToList();
                    string reason = D + x.LabelShort + " starts no lovin' with " + s.LabelShort + ": they are in lovin' already.";
                    int reasons = Log.Messages.ToList().Skip(before).Where(m => m.text.Contains(reason)).Sum(m => m.repeats);
                    Outcome("starter-not-taken", fromX.All(j => j == null) && reasons == 20,
                        "20 calls of the job giver for X, whose only lover here, S, leads the group: " + string.Join(", ", fromX.GroupBy(j => j == null ? "null" : j.def.defName + " with "
                        + j.targetA.Thing?.LabelShort).Select(g => g.Key + " x" + g.Count())) + " (only null expected); \"" + reason + "\" logged " + reasons + " times (20 expected)");
                    Job stolen = fromX.FirstOrDefault(j => j != null);
                    if (stolen != null) x.jobs.StartJob(stolen, JobCondition.InterruptForced);
                    Next(Stage.AfterX);
                    return;

                case Stage.AfterX:
                    if (t < 5) return;
                    Log.Message(P + "afterwards: S " + JobOf(s) + ", P2 " + JobOf(p2) + ", X " + JobOf(x));
                    int runErrors = ErrorCount() - runErrorBaseline;
                    Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=reservations tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
