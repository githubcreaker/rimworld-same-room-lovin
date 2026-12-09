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
    //   partner-left-before-start: after the job giver chose P1 and P2, P1 gets up and D reserves P1's bed. The group
    //     starts with P2 only, with no reservation error, and S doesn't keep P1 reserved.
    //   member-bed-held: each member holds its own bed during the lovin', so no one can take the bed away.
    //   left-partner-released: when P1 is drafted out, S releases P1 (others can rescue or tend it), and still holds P2.
    //   starter-not-taken: X, off cooldown, doesn't choose S while S leads the group; the reason is logged.
    //   resume-holds-bed, resume-bed-taken: a group saved as v1.4.0 saved it, with no partner holding its bed, and D
    //     holding P1's. After loading, P2 holds its bed again, and P1 leaves the group, which goes on with P2.
    // Active only with `-srltest=reservations`. Diagnostic logging is on. State that must survive the save-and-reload
    // step is static.
    public class SRLReservationsTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SaveName = "srltest-reservations";
        private enum Stage { Start, WaitBeds, SkipCheck, WaitBedsGroup, Grouped, AfterDraft, AfterX, WaitBedsReload, ReloadGrouped, Saving, Loading, AfterLoad, Done }

        private readonly bool active;
        private static Stage stage = Stage.Start;
        private static int stageTick, quitFrame, ticksSinceLoad;
        private static bool finished, quitRequested, anyFail;
        private static readonly List<string> outcomes = new List<string>();
        private static SRLLogMark runMark, stageMark, loadMark;
        private static Pawn s, p1, p2, x, d;
        private static Building_Bed bedS, bedP1, bedP2, bedX;
        private static readonly Dictionary<string, string> ids = new Dictionary<string, string>();

        public SRLReservationsTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "reservations";
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static int Now => Find.TickManager.TicksGame;

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            return (Job)typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(giver, new object[] { pawn });
        }

        private static string JobOf(Pawn p) => p.CurJobDef?.defName ?? "none";

        private static string Names(IEnumerable<LocalTargetInfo> targets) => targets == null ? "(none)" : "[" + string.Join(", ", targets.Select(t => t.Thing?.LabelShort ?? "null")) + "]";

        // Who holds a reservation on t that `asker` respects, or "nobody".
        private static string Holder(Thing t, Pawn asker) => asker.Map.reservationManager.FirstRespectedReserver(t, asker)?.LabelShort ?? "nobody";

        private static int Errors(SRLLogMark mark) => mark.Count(m => m.type == LogMessageType.Error);

        private static void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private static void Next(Stage st)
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

        private static void Stand(Pawn p)
        {
            p.jobs.StopAll();
            p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.Wait, 100000), JobCondition.InterruptForced);
        }

        // Held off lovin' until the test gives it, so no pawn's own hourly roll starts any first.
        private static void HoldOffLovin()
        {
            foreach (Pawn p in new[] { s, p1, p2, x }) p.mindState.canLovinTick = Now + 10000000;
        }

        // Ends any lovin', puts the four back to bed and has D stand by again, holding nothing.
        private static void ResetRoom()
        {
            Stand(d);
            LieDown(s, bedS);
            LieDown(p1, bedP1);
            LieDown(p2, bedP2);
            LieDown(x, bedX);
            HoldOffLovin();
        }

        private static bool AllInBed(int t) => t >= 30 && (new[] { s, p1, p2, x }.All(p => p.CurrentBed() != null) || t >= 600);

        // S's group lovin' job with P1 and P2, given at a group chance of 100%, or null after Finish.
        private static Job GroupJob()
        {
            s.mindState.canLovinTick = 0;
            p1.mindState.canLovinTick = 0;
            p2.mindState.canLovinTick = 0;
            Job group = GiveLovinJob(s, 100);
            List<Pawn> partners = group?.targetQueueA?.Select(t => t.Pawn).ToList() ?? new List<Pawn>();
            if (group?.def.defName != "SRL_Lovin_Group_Primary" || !partners.Contains(p1) || !partners.Contains(p2))
            {
                Finish("S got no group lovin' job with P1 and P2: " + (group?.def.defName ?? "null") + " with " + Names(group?.targetQueueA));
                return null;
            }
            return group;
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
                else if (stage == Stage.Saving)
                {
                    // Save now, load on a later frame: LoadGame disposes the current game at once.
                    GameDataSaveLoader.SaveGame(SaveName);
                    stage = Stage.Loading;
                }
                else if (stage == Stage.Loading)
                {
                    loadMark = new SRLLogMark();
                    ticksSinceLoad = 0;
                    stage = Stage.AfterLoad;
                    GameDataSaveLoader.LoadGame(SaveName);
                }
                else SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Saving || stage == Stage.Loading || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        private static void Start()
        {
            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            if (mcp == null) { Finish("Same Room Lovin' is not among the running mods"); return; }
            foreach (Assembly asm in mcp.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runMark = new SRLLogMark();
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
            ResetRoom();
            Log.Message(P + "room " + rect + ": S=" + s.LabelShort + " with lovers P1=" + p1.LabelShort + ", P2=" + p2.LabelShort + ", X=" + x.LabelShort + " in single beds; D="
                        + d.LabelShort + " stands by");
            Next(Stage.WaitBeds);
        }

        private static void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.WaitBeds:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    // P1 gets up after the job giver chose it, and D takes its bed.
                    p1.jobs.StopAll();
                    p1.Position = new IntVec3(bedP1.Position.x, 0, bedP1.Position.z + 2);
                    p1.Notify_Teleported();
                    Stand(p1);
                    d.Reserve(bedP1, d.CurJob);
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.SkipCheck);
                    return;
                }

                case Stage.SkipCheck:
                {
                    if (t < 5) return;
                    List<LocalTargetInfo> queue = s.CurJob?.targetQueueA;
                    List<LocalTargetInfo> p2Group = p2.CurJob?.targetQueueA;
                    string skipped = D + p1.LabelShort + " can't join " + s.LabelShort + "'s group lovin': they have left their bed.";
                    int skips = stageMark.Count(m => m.text == skipped);
                    string started = stageMark.Last(D, s.LabelShort + " starts group lovin' with ");
                    bool startNamesP2Only = started.StartsWith(D + s.LabelShort + " starts group lovin' with " + p2.LabelShort + ", for ", StringComparison.Ordinal);
                    int errors = Errors(stageMark);
                    bool pass = JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(p2) == "SRL_Lovin_Group_Secondary" && JobOf(p1) == "Wait"
                                && queue != null && queue.Count == 1 && queue[0].Thing == p2 && p2Group != null && p2Group.Count == 2 && p2Group[0].Thing == s && p2Group[1].Thing == p2
                                && d.CanReserve(p1) && skips == 1 && startNamesP2Only && errors == 0;
                    Outcome("partner-left-before-start", pass,
                        "P1 got up and D reserved P1's bed after the job giver chose P1 and P2; then S " + JobOf(s) + " with " + Names(queue) + " ([P2] expected), P1 " + JobOf(p1)
                        + " (Wait expected), P2 " + JobOf(p2) + " with group " + Names(p2Group) + " ([S, P2] expected); can D reserve P1: " + d.CanReserve(p1) + " (held by "
                        + Holder(p1, d) + "; true expected); \"" + skipped + "\" logged " + skips + " time(s) (1 expected); start message: \"" + started + "\" (P2 only expected); "
                        + errors + " error(s) (0 expected)");
                    ResetRoom();
                    Next(Stage.WaitBedsGroup);
                    return;
                }

                case Stage.WaitBedsGroup:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.Grouped);
                    return;
                }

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
                {
                    if (t < 5) return;
                    bool groupGoes = JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(p2) == "SRL_Lovin_Group_Secondary";
                    Outcome("left-partner-released", groupGoes && d.CanReserve(p1) && !d.CanReserve(p2),
                        "after P1 was drafted out (now " + JobOf(p1) + "), the group goes on=" + groupGoes + "; can D reserve P1, to rescue or tend it: " + d.CanReserve(p1)
                        + " (held by " + Holder(p1, d) + "; true expected), P2, still in the group: " + d.CanReserve(p2) + " (held by " + Holder(p2, d) + "; false expected)");
                    p1.drafter.Drafted = false;
                    x.mindState.canLovinTick = 0;
                    SRLLogMark mark = new SRLLogMark();
                    List<Job> fromX = Enumerable.Range(0, 20).Select(_ => GiveLovinJob(x, 0)).ToList();
                    x.mindState.canLovinTick = Now + 10000000;
                    string reason = D + x.LabelShort + " starts no lovin' with " + s.LabelShort + ": they are in lovin' already.";
                    int reasons = mark.Count(m => m.text == reason);
                    Outcome("starter-not-taken", fromX.All(j => j == null) && reasons == 20,
                        "20 calls of the job giver for X, whose only lover here, S, leads the group: " + string.Join(", ", fromX.GroupBy(j => j == null ? "null" : j.def.defName + " with "
                        + j.targetA.Thing?.LabelShort).Select(g => g.Key + " x" + g.Count())) + " (only null expected); \"" + reason + "\" logged " + reasons + " times (20 expected)");
                    Job stolen = fromX.FirstOrDefault(j => j != null);
                    if (stolen != null) x.jobs.StartJob(stolen, JobCondition.InterruptForced);
                    Next(Stage.AfterX);
                    return;
                }

                case Stage.AfterX:
                    if (t < 5) return;
                    Log.Message(P + "afterwards: S " + JobOf(s) + ", P2 " + JobOf(p2) + ", X " + JobOf(x));
                    ResetRoom();
                    Next(Stage.WaitBedsReload);
                    return;

                case Stage.WaitBedsReload:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.ReloadGrouped);
                    return;
                }

                case Stage.ReloadGrouped:
                {
                    if (t < 20) return;
                    if (JobOf(s) != "SRL_Lovin_Group_Primary" || JobOf(p1) != "SRL_Lovin_Group_Secondary" || JobOf(p2) != "SRL_Lovin_Group_Secondary")
                    {
                        Finish("the group to save didn't start: S " + JobOf(s) + ", P1 " + JobOf(p1) + ", P2 " + JobOf(p2));
                        return;
                    }
                    // As v1.4.0 saved a group: the partners hold no bed. D then holds P1's.
                    ReservationManager reservations = Find.CurrentMap.reservationManager;
                    foreach ((Pawn partner, Building_Bed bed) in new[] { (p1, bedP1), (p2, bedP2) })
                        if (reservations.ReservedBy(bed, partner, partner.CurJob)) reservations.Release(bed, partner, partner.CurJob);
                    d.Reserve(bedP1, d.CurJob);
                    Log.Message(P + "before saving: P1's bed held by " + Holder(bedP1, s) + ", P2's by " + Holder(bedP2, s) + " (D and nobody expected)");
                    foreach ((string key, Thing thing) in new (string, Thing)[] { ("S", s), ("P1", p1), ("P2", p2), ("D", d), ("bedP1", bedP1), ("bedP2", bedP2) })
                        ids[key] = thing.ThingID;
                    SRLTestSpeed.Hold();
                    stage = Stage.Saving;
                    return;
                }

                case Stage.AfterLoad:
                {
                    if (++ticksSinceLoad < 5) return;
                    Map map = Find.CurrentMap;
                    Thing Get(string key) => map.listerThings.AllThings.FirstOrDefault(th => th.ThingID == ids[key]);
                    s = (Pawn)Get("S");
                    p1 = (Pawn)Get("P1");
                    p2 = (Pawn)Get("P2");
                    d = (Pawn)Get("D");
                    bedP1 = (Building_Bed)Get("bedP1");
                    bedP2 = (Building_Bed)Get("bedP2");
                    if (s == null || p1 == null || p2 == null || d == null || bedP1 == null || bedP2 == null)
                    {
                        Finish("pawns or beds missing after loading");
                        return;
                    }
                    bool p2Holds = p2.CurJob != null && map.reservationManager.ReservedBy(bedP2, p2, p2.CurJob);
                    Outcome("resume-holds-bed", JobOf(p2) == "SRL_Lovin_Group_Secondary" && p2Holds && !d.CanReserve(bedP2),
                        "after loading a group saved with no partner holding its bed, P2 " + JobOf(p2) + "; P2 holds its bed: " + p2Holds + "; can D reserve it: " + d.CanReserve(bedP2)
                        + " (held by " + Holder(bedP2, d) + "; false expected)");
                    string left = D + p1.LabelShort + " leaves " + s.LabelShort + "'s group lovin': " + p1.LabelShort + "'s bed is reserved by " + d.LabelShort + ", ";
                    int leaves = loadMark.Count(m => m.text.StartsWith(left, StringComparison.Ordinal));
                    int errors = Errors(loadMark);
                    bool dHolds = d.CurJob != null && map.reservationManager.ReservedBy(bedP1, d, d.CurJob);
                    Outcome("resume-bed-taken", JobOf(p1) != "SRL_Lovin_Group_Secondary" && JobOf(s) == "SRL_Lovin_Group_Primary" && dHolds && leaves == 1 && errors == 0,
                        "P1, whose bed D held when the game was saved, is now " + JobOf(p1) + " (out of the group expected); S " + JobOf(s) + " (the group goes on); D still holds P1's bed: "
                        + dHolds + "; \"" + left + "...\" logged " + leaves + " time(s) (1 expected); " + errors + " error(s) since loading (0 expected)");
                    int runErrors = Errors(runMark);
                    Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
                    Finish("all stages ran");
                    return;
                }
            }
        }

        private static void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string e in (runMark?.Since() ?? new List<LogMessage>()).Where(m => m.type == LogMessageType.Error).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + e);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=reservations tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
