using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SRLTest
{
    // Temporary and departing pawns. Lovers 14 or younger, whom vanilla gives no lovin' chance; pawns told to leave when
    // their quest ends, before the job giver chooses them or after it, as either pawn's old job ends; guests and slaves as
    // partners; and lovers whose quest ends, who leave the map or die during lovin',
    // in pairs and groups, with a save and reload while a group's departed partner is still in its list. Active only with
    // `-srltest=departures`, with diagnostic logging on. Runs on the base game; the slave check needs Ideology. State that
    // must survive the save and reload is static.
    public class SRLDeparturesTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SaveName = "srltest-departures";
        private const string Pair = "SRL_Lovin_Standard", GroupStarter = "SRL_Lovin_Group_Primary", GroupPartner = "SRL_Lovin_Group_Secondary";

        private enum Stage { Start, Checks, DutyAtStart, QuestEnd, LeaveMap, Death, StarterDies, GroupDepart, Saving, Loading, AfterLoad, Done }

        private static Stage stage = Stage.Start;
        // `phase`: how far the stage has got (0 = not started); `actTick`: when it last acted on the pawns.
        private static int stageTick, quitFrame, runErrorBaseline, stageErrorBaseline, loadErrorBaseline, phase, actTick;
        private static bool anyFail, quitRequested, finished, reloadChecked;
        private static readonly List<string> outcomes = new List<string>();
        private static readonly List<CellRect> usedRects = new List<CellRect>();
        private static Game gameBeforeReload;
        // Lovers told to leave as lovin' in separate beds starts, by a finish action on the starter's or the partner's
        // old job (standing in for another mod), sending away the starter or the partner. Each pair has its own room.
        // Diagnostic logging says who was sent away, and on what duty; when the partner's old job sends the starter away,
        // the game can instead take the starter out of its job while it asks, and the log says it was interrupted.
        private static readonly (string name, bool starterJob, bool sendsStarter, bool mayBeInterrupted)[] PairStartCases =
        {
            ("pair-start-starter-job-sends-partner", true, false, false),
            ("pair-start-starter-job-sends-starter", true, true, false),
            ("pair-start-partner-job-sends-partner", false, false, false),
            ("pair-start-partner-job-sends-starter", false, true, true),
        };
        private static readonly List<List<Pawn>> pairStartRooms = new List<List<Pawn>>();
        // Set before the zero-chance room's pawns lie down: the pawn's first room check, whether its own hourly check or
        // the test's call makes it, comes after it. Diagnostic logging logs a room check only when it changes.
        private static SRLLogMark chanceMark;
        private static SRLLogMark stageMark;
        private static string starterId, departedId;
        private static readonly List<string> stayerIds = new List<string>();
        // Each room's pawns, the pawn starting lovin' first.
        private static List<Pawn> chanceRoom, soloRoom, dutyRoom, sharedRoom, guestRoom, slaveRoom, questRoom, leaveRoom, deathRoom, starterRoom, groupRoom;

        private readonly bool active;

        public SRLDeparturesTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "departures" && !SRLTestPrereq.Skipped;
        }

        // ---------- reflection into the mod ----------

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        private static object CallStatic(string type, string method, params object[] args) =>
            (ModType(type).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("method not found: " + type + "." + method)).Invoke(null, args);

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        // The hourly check's lovin' interval for the pawn: -1 when there is no partner to roll for.
        private static float MtbHours(Pawn pawn)
        {
            object node = Activator.CreateInstance(ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour"));
            return (float)node.GetType().GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(node, new object[] { pawn });
        }

        private static List<Pawn> PartnersFound(Pawn pawn) =>
            (CallStatic("SameRoomLovin.SRL_LovePartnerRelationUtility", "GetPartnersInMyRoom", pawn) as IDictionary)?.Keys.Cast<Pawn>().ToList() ?? new List<Pawn>();

        private static string WhyNotWith(Pawn pawn, Pawn partner) => (string)CallStatic("SameRoomLovin.SRL_JobGiver_DoLovin_Primary", "WhyNotWith", pawn, partner);

        private static string WhyCantStart(Pawn pawn) => (string)CallStatic("SameRoomLovin.SRL_JobGiver_DoLovin_Primary", "WhyCantStart", pawn, pawn.CurrentBed());

        // ---------- helpers ----------

        private static int Now => Find.TickManager.TicksGame;

        private static int ErrorCount() => Log.Messages.Count(m => m.type == LogMessageType.Error);

        private static void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private static void Skip(string test, string reason)
        {
            string line = test + " SKIP: " + reason;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private static string JobOf(Pawn p) => p == null ? "(gone)" : p.CurJobDef?.defName ?? "none";

        private static string Describe(Job job) => job == null ? "no job" : job.def.defName + " with " + (job.targetQueueA != null && job.targetQueueA.Count > 0
            ? string.Join("/", job.targetQueueA.Select(t => t.Pawn?.LabelShort)) : job.targetA.Pawn?.LabelShort ?? job.targetA.Thing?.LabelShort);

        private static IEnumerable<Pawn> LovinMemoryPartners(Pawn p) =>
            p?.needs?.mood?.thoughts?.memories?.Memories.Where(m => m.def == ThoughtDefOf.GotSomeLovin).Select(m => m.otherPawn) ?? Enumerable.Empty<Pawn>();

        private static string Memories(Pawn p) => p.LabelShort + " remembers [" + string.Join(", ", LovinMemoryPartners(p).Select(o => o?.LabelShort)) + "]";

        private static Pawn FindPawn(string id) =>
            Find.CurrentMap.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.ThingID == id) ?? Find.WorldPawns.AllPawnsAliveOrDead.FirstOrDefault(p => p.ThingID == id);

        private static void NextStage(Stage s)
        {
            stage = s;
            stageTick = Now;
            phase = 0;
            stageErrorBaseline = ErrorCount();
        }

        private static List<Building_Bed> MakeRoom(Map map, int beds, ThingDef bedDef = null)
        {
            int w = beds * 2 + 3, h = 6;
            CellRect rect = FindRoomRect(map, w, h);
            usedRects.Add(rect.ExpandedBy(2));
            foreach (IntVec3 c in rect)
                foreach (Thing t in c.GetThingList(map).ToList())
                    if (!(t is Pawn)) t.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 c in rect.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, c, map, WipeMode.Vanish);
            }
            foreach (IntVec3 c in rect.ContractedBy(1))
                map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
            List<Building_Bed> result = new List<Building_Bed>();
            for (int i = 0; i < beds; i++)
            {
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(bedDef ?? ThingDefOf.Bed, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, new IntVec3(rect.minX + 1 + i * 2, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                result.Add(bed);
            }
            return result;
        }

        private static CellRect FindRoomRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 60f, useCenter: true))
            {
                CellRect r = new CellRect(c.x + 6, c.z + 6, w, h);
                if (!r.InBounds(map) || usedRects.Any(u => u.Overlaps(r))) continue;
                bool ok = true;
                foreach (IntVec3 cell in r)
                {
                    TerrainDef t = cell.GetTerrain(map);
                    if (t == null || t.IsWater || t.passability != Traversability.Standable || cell.GetFirstPawn(map) != null || cell.GetEdifice(map) != null || cell.GetThingList(map).Any(x => !x.def.destroyable)) { ok = false; break; }
                }
                if (ok) return r;
            }
            throw new Exception("no clear land for a test room");
        }

        private static Pawn MakePawn(Map map, IntVec3 at, Gender gender, Faction faction = null)
        {
            faction ??= Faction.OfPlayer;
            PawnKindDef kind = faction == Faction.OfPlayer ? PawnKindDefOf.Colonist : faction.def.basicMemberKind ?? PawnKindDefOf.Villager;
            PawnGenerationRequest req = new PawnGenerationRequest(kind, faction,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            return p;
        }

        // A room with a bed for each pawn: the first pawn is a lover of every other. Each pawn is made by the function
        // given, from its bed and its place in the room.
        private static List<Pawn> MakeLovers(Map map, int count, Func<int, Building_Bed, Pawn> make = null, ThingDef bedDef = null)
        {
            List<Building_Bed> beds = MakeRoom(map, bedDef == null ? count : 1, bedDef);
            List<Pawn> pawns = new List<Pawn>();
            for (int i = 0; i < count; i++)
            {
                Building_Bed bed = bedDef == null ? beds[i] : beds[0];
                IntVec3 at = bed.GetSleepingSlotPos(bedDef == null ? 0 : i);
                pawns.Add(make?.Invoke(i, bed) ?? MakePawn(map, at, i == 0 ? Gender.Male : Gender.Female));
            }
            foreach (Pawn partner in pawns.Skip(1))
                pawns[0].relations.AddDirectRelation(bedDef == null ? PawnRelationDefOf.Lover : PawnRelationDefOf.Spouse, partner);
            SRLTestIdeo.ClearBedSharingBans(pawns);
            LieDown(pawns, bedDef == null ? beds : pawns.Select(_ => beds[0]).ToList());
            return pawns;
        }

        // Holds the pawns on lovin' cooldown until the harness gives the job (Release): otherwise a pawn's own hourly roll
        // can start lovin' first.
        private static void LieDown(IList<Pawn> pawns, IList<Building_Bed> beds)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Now + 1000000;
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
        }

        private static void Release(IEnumerable<Pawn> pawns)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
        }

        private static bool AllInBed(IEnumerable<Pawn> pawns) => pawns.All(p => p.CurrentBed() != null);

        // Starts lovin' between the first pawn and the others, as the job giver offers it; null if it did, else why not.
        private static string StartLovin(List<Pawn> pawns)
        {
            Release(pawns);
            bool group = pawns.Count > 2;
            Job job = GiveLovinJob(pawns[0], group ? 100 : 0);
            string expected = group ? GroupStarter : Pair;
            if (job == null || job.def.defName != expected || (group && job.targetQueueA?.Count != pawns.Count - 1))
                return "the giver offered " + Describe(job) + ", not " + expected;
            pawns[0].jobs.StartJob(job, JobCondition.InterruptForced);
            return null;
        }

        private static bool Running(List<Pawn> pawns) => pawns.Count > 2
            ? JobOf(pawns[0]) == GroupStarter && pawns.Skip(1).All(p => JobOf(p) == GroupPartner)
            : pawns.All(p => JobOf(p) == Pair);

        // Shortens the running lovin' of the pawn, so the stage doesn't wait a game hour.
        private static void EndSoon(Pawn pawn, int ticks)
        {
            FieldInfo field = pawn.jobs.curDriver?.GetType().GetField("ticksLeft", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null && (int)field.GetValue(pawn.jobs.curDriver) > ticks) field.SetValue(pawn.jobs.curDriver, ticks);
        }

        // ---------- driving ----------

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
                    return;
                }
                else if (stage == Stage.Loading)
                {
                    loadErrorBaseline = ErrorCount();
                    Log.Message(P + "saved '" + SaveName + "' with a departed partner still in the group's list; reloading it");
                    gameBeforeReload = Current.Game;
                    stage = Stage.AfterLoad;
                    GameDataSaveLoader.LoadGame(SaveName);
                    return;
                }
                SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Done || stage == Stage.Saving || stage == Stage.Loading) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        private void Start()
        {
            Map map = Find.CurrentMap;
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();
            Faction visitors = Find.FactionManager.RandomNonHostileFaction(allowHidden: false, allowDefeated: false, allowNonHumanlike: false);
            Log.Message(P + "ideology=" + ModsConfig.IdeologyActive + " biotech=" + ModsConfig.BiotechActive + " visitors' faction=" + visitors?.Name + " errorsBeforeRun=" + runErrorBaseline);

            // A pawn with an adult lover and one aged 13, each in their own bed; and a pawn whose only lover is 13.
            chanceMark = new SRLLogMark();
            chanceRoom = MakeLovers(map, 3);
            chanceRoom[2].ageTracker.AgeBiologicalTicks = 13L * GenDate.TicksPerYear;
            soloRoom = MakeLovers(map, 2);
            soloRoom[1].ageTracker.AgeBiologicalTicks = 13L * GenDate.TicksPerYear;
            // Lovers who will be told to leave: in separate beds, and spouses sharing a double bed.
            dutyRoom = MakeLovers(map, 2);
            pairStartRooms.Clear();
            foreach (var _ in PairStartCases) pairStartRooms.Add(MakeLovers(map, 2));
            sharedRoom = MakeLovers(map, 2, bedDef: DefDatabase<ThingDef>.GetNamed("DoubleBed"));
            // A guest of another faction, and (with Ideology) a slave, each a colonist's lover in the colonist's room.
            if (visitors != null)
                guestRoom = MakeLovers(map, 2, (i, bed) =>
                {
                    if (i == 0) return null;
                    Pawn g = MakePawn(map, bed.Position, Gender.Female, visitors);
                    g.guest.SetGuestStatus(Faction.OfPlayer);
                    return g;
                });
            if (visitors != null && ModsConfig.IdeologyActive)
                slaveRoom = MakeLovers(map, 2, (i, bed) =>
                {
                    if (i == 0) return null;
                    bed.ForOwnerType = BedOwnerType.Slave;
                    Pawn s = MakePawn(map, bed.Position, Gender.Female, visitors);
                    s.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
                    return s;
                });
            questRoom = MakeLovers(map, 2);
            leaveRoom = MakeLovers(map, 2);
            deathRoom = MakeLovers(map, 2);
            starterRoom = MakeLovers(map, 3);
            groupRoom = MakeLovers(map, 4);
            NextStage(Stage.Checks);
        }

        private void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.Checks:
                {
                    List<Pawn> all = new[] { chanceRoom, soloRoom, dutyRoom, sharedRoom, guestRoom, slaveRoom }.Concat(pairStartRooms).Where(r => r != null).SelectMany(r => r).ToList();
                    if (t < 30 || (!AllInBed(all) && t < 600)) return;
                    if (!AllInBed(all)) { Finish("not every pawn lay down: " + string.Join(", ", all.Where(p => p.CurrentBed() == null).Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                    CheckZeroChance();
                    CheckLeavingDuty();
                    CheckGuestAndSlave();
                    NextStage(Stage.DutyAtStart);
                    return;
                }

                // A pawn is told to leave after the job giver chose the pair, by a finish action on the starter's old job
                // (it ends as the pair job starts) or the partner's (it ends as the partner is asked), sending away either
                // pawn. However it happens, the pair must not start lovin', and neither gets an outcome.
                case Stage.DutyAtStart:
                {
                    if (phase == 0)
                    {
                        phase = 1;
                        actTick = Now;
                        stageMark = new SRLLogMark();
                        for (int k = 0; k < PairStartCases.Length; k++)
                        {
                            var c = PairStartCases[k];
                            Pawn a = pairStartRooms[k][0], b = pairStartRooms[k][1];
                            Release(pairStartRooms[k]);
                            Job job = GiveLovinJob(a, 0);
                            if (job?.def.defName != Pair || job.targetA.Pawn != b) { Finish(c.name + ": the giver offered " + Describe(job)); return; }
                            Pawn owner = c.starterJob ? a : b, sent = c.sendsStarter ? a : b;
                            owner.jobs.curDriver.AddFinishAction(_ => LeaveQuestPartUtility.MakePawnsLeave(new[] { sent }, sendLetter: false, Quest.MakeRaw()));
                            a.jobs.StartJob(job, JobCondition.InterruptForced);
                        }
                        return;
                    }
                    if (Now - actTick < 5) return;
                    int errors = ErrorCount() - stageErrorBaseline;
                    for (int k = 0; k < PairStartCases.Length; k++)
                    {
                        var c = PairStartCases[k];
                        Pawn a = pairStartRooms[k][0], b = pairStartRooms[k][1], sent = c.sendsStarter ? a : b;
                        string toil = sent.GetLord()?.CurLordToil?.GetType().Name;
                        string line = stageMark.Last(D, a.LabelShort + "'s lovin' with " + b.LabelShort + " can't start");
                        string cantStart = D + a.LabelShort + "'s lovin' with " + b.LabelShort + " can't start: ";
                        string expected = cantStart + sent.LabelShort + " is on a duty that leaves no time for long needs (LordToil_ExitMap).";
                        bool logged = line == expected || (c.mayBeInterrupted && line.StartsWith(cantStart + a.LabelShort + " was interrupted while asking " + b.LabelShort + ", ", StringComparison.Ordinal));
                        bool noLovin = !LovinMemoryPartners(a).Contains(b) && !LovinMemoryPartners(b).Contains(a);
                        Outcome(c.name, toil == "LordToil_ExitMap" && JobOf(a) != Pair && JobOf(b) != Pair && noLovin && logged && errors == 0,
                            sent.LabelShort + " was told to leave as " + (c.starterJob ? "the starter " + a.LabelShort : "the partner " + b.LabelShort) + "'s old job ended (lord toil " + toil + "): "
                            + a.LabelShort + "=" + JobOf(a) + ", " + b.LabelShort + "=" + JobOf(b) + "; " + Memories(a) + ", " + Memories(b) + "; log: " + line + " (expected " + expected
                            + (c.mayBeInterrupted ? ", or that " + a.LabelShort + " was interrupted while asking" : "") + "); errors in the stage " + errors);
                    }
                    NextStage(Stage.QuestEnd);
                    return;
                }

                // A pawn's quest ends during lovin' (the game's own LeaveQuestPartUtility.MakePawnsLeave): it leaves the
                // colony, and its lord tells it to leave the map. Both get the lovin' outcome, whether the partner stays to
                // the end or its lord takes it away first (the pair ends when either stops, as vanilla's does); which one
                // happened is logged.
                case Stage.QuestEnd:
                {
                    Pawn a = questRoom[0], q = questRoom[1];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(questRoom);
                        if (why != null) { Finish("quest-end stage: " + why); return; }
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 30) return;
                        phase = 2;
                        actTick = Now;
                        if (!Running(questRoom)) { Finish("quest-end stage: lovin' wasn't running: " + string.Join(", ", questRoom.Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                        LeaveQuestPartUtility.MakePawnsLeave(new[] { q }, sendLetter: false, Quest.MakeRaw());
                        // The lovin' is cut to 600 more ticks: ending sooner means the lord took the partner away.
                        EndSoon(a, 600);
                        Log.Message(P + q.LabelShort + "'s quest ends during lovin': faction " + q.Faction?.Name + ", lord toil " + q.GetLord()?.CurLordToil?.GetType().Name + ", job " + JobOf(q));
                        return;
                    }
                    if (JobOf(a) == Pair && Now - actTick < 6000) return;
                    bool stayed = Now - actTick >= 595;
                    int errors = ErrorCount() - stageErrorBaseline;
                    bool remembered = LovinMemoryPartners(a).Contains(q) && LovinMemoryPartners(q).Contains(a);
                    Outcome("quest-ends-mid-lovin", remembered && q.Faction != Faction.OfPlayer && q.GetLord() != null && errors == 0,
                        q.LabelShort + "'s quest ended " + (Now - actTick) + " ticks before the lovin' ended (600 if it stayed to the end), so it stayed " + stayed + "; " + Memories(a) + ", " + Memories(q)
                        + "; its faction now " + q.Faction?.Name + ", lord " + q.GetLord()?.LordJob?.GetType().Name + "; errors " + errors);
                    NextStage(Stage.LeaveMap);
                    return;
                }

                // The partner leaves the map during lovin' (taken off it into the world, as boarding a shuttle or
                // transport pods does): the lovin' ends at once, and both get its outcome, as with vanilla's lovin'.
                case Stage.LeaveMap:
                {
                    Pawn a = leaveRoom[0], b = leaveRoom[1];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(leaveRoom);
                        if (why != null) Finish("leave-map stage: " + why);
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 30) return;
                        phase = 2;
                        actTick = Now;
                        if (!Running(leaveRoom)) { Finish("leave-map stage: lovin' wasn't running: " + string.Join(", ", leaveRoom.Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                        b.DeSpawn();
                        Find.WorldPawns.PassToWorld(b, PawnDiscardDecideMode.KeepForever);
                        Log.Message(P + b.LabelShort + " leaves the map during lovin'");
                        return;
                    }
                    if (Now - actTick < 5) return;
                    int errors = ErrorCount() - stageErrorBaseline;
                    bool remembered = LovinMemoryPartners(a).Contains(b) && LovinMemoryPartners(b).Contains(a);
                    Outcome("partner-leaves-map-mid-lovin", JobOf(a) != Pair && remembered && a.mindState.canLovinTick > Now && errors == 0,
                        "5 ticks after " + b.LabelShort + " left: " + a.LabelShort + "'s job " + JobOf(a) + ", on cooldown " + (a.mindState.canLovinTick > Now) + "; "
                        + Memories(a) + ", " + Memories(b) + "; errors " + errors);
                    NextStage(Stage.Death);
                    return;
                }

                // The partner dies during lovin': the lovin' ends at once, with no errors.
                case Stage.Death:
                {
                    Pawn a = deathRoom[0], b = deathRoom[1];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(deathRoom);
                        if (why != null) Finish("death stage: " + why);
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 30) return;
                        phase = 2;
                        actTick = Now;
                        if (!Running(deathRoom)) { Finish("death stage: lovin' wasn't running: " + string.Join(", ", deathRoom.Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                        b.Kill(null);
                        Log.Message(P + b.LabelShort + " dies during lovin'");
                        return;
                    }
                    if (Now - actTick < 5) return;
                    int errors = ErrorCount() - stageErrorBaseline;
                    Outcome("partner-dies-mid-lovin", JobOf(a) != Pair && b.Dead && LovinMemoryPartners(a).Contains(b) && errors == 0,
                        "5 ticks after " + b.LabelShort + " died: " + a.LabelShort + "'s job " + JobOf(a) + "; " + Memories(a) + " (as vanilla's lovin' gives it); errors " + errors);
                    NextStage(Stage.StarterDies);
                    return;
                }

                // The starter of group lovin' dies: the group ends at once, and its partners get the outcome with it.
                case Stage.StarterDies:
                {
                    Pawn g = starterRoom[0];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(starterRoom);
                        if (why != null) Finish("starter-dies stage: " + why);
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 60) return;
                        phase = 2;
                        actTick = Now;
                        if (!Running(starterRoom)) { Finish("starter-dies stage: group lovin' wasn't running: " + string.Join(", ", starterRoom.Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                        g.Kill(null);
                        Log.Message(P + g.LabelShort + ", who started group lovin', dies");
                        return;
                    }
                    if (Now - actTick < 5) return;
                    int errors = ErrorCount() - stageErrorBaseline;
                    List<Pawn> partners = starterRoom.Skip(1).ToList();
                    Outcome("group-starter-dies", partners.All(p => JobOf(p) != GroupPartner && LovinMemoryPartners(p).Contains(g)) && errors == 0,
                        "5 ticks after " + g.LabelShort + " died: " + string.Join(", ", partners.Select(p => p.LabelShort + "=" + JobOf(p))) + "; "
                        + string.Join(", ", partners.Select(Memories)) + "; errors " + errors);
                    NextStage(Stage.GroupDepart);
                    return;
                }

                // A partner leaves the map during group lovin': the group goes on without it. Then a save and reload,
                // while the departed partner, now a world pawn, is still in the starter's list.
                case Stage.GroupDepart:
                {
                    Pawn g = groupRoom[0], leaver = groupRoom[1];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(groupRoom);
                        if (why != null) Finish("group stage: " + why);
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 60) return;
                        phase = 2;
                        actTick = Now;
                        if (!Running(groupRoom)) { Finish("group stage: group lovin' wasn't running: " + string.Join(", ", groupRoom.Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                        leaver.DeSpawn();
                        Find.WorldPawns.PassToWorld(leaver, PawnDiscardDecideMode.KeepForever);
                        Log.Message(P + leaver.LabelShort + " leaves the map during group lovin'");
                        return;
                    }
                    if (Now - actTick < 5) return;
                    List<Pawn> stayers = groupRoom.Skip(2).ToList();
                    bool goesOn = JobOf(g) == GroupStarter && stayers.All(p => JobOf(p) == GroupPartner) && g.CurJob.targetQueueA.Any(x => x.Pawn == leaver);
                    Outcome("group-partner-leaves-map", goesOn && ErrorCount() - stageErrorBaseline == 0,
                        "5 ticks after " + leaver.LabelShort + " left: " + string.Join(", ", groupRoom.Select(p => p.LabelShort + "=" + JobOf(p))) + "; still in the starter's list "
                        + g.CurJob?.targetQueueA.Any(x => x.Pawn == leaver) + "; errors " + (ErrorCount() - stageErrorBaseline));
                    if (!goesOn) { Finish("group lovin' didn't go on after a partner left"); return; }
                    starterId = g.ThingID;
                    departedId = leaver.ThingID;
                    stayerIds.Clear();
                    stayerIds.AddRange(stayers.Select(p => p.ThingID));
                    SRLTestSpeed.Hold();
                    stage = Stage.Saving; // GameComponentUpdate saves and loads, before any further tick
                    return;
                }

                case Stage.AfterLoad:
                {
                    if (Current.Game == gameBeforeReload) return; // the old game can still tick before the reload replaces it
                    Pawn g = FindPawn(starterId), leaver = FindPawn(departedId);
                    List<Pawn> stayers = stayerIds.Select(FindPawn).ToList();
                    if (g == null || stayers.Any(p => p == null)) { Finish("test pawns not found after reload"); return; }
                    if (!reloadChecked)
                    {
                        // First tick after loading.
                        reloadChecked = true;
                        int loadErrors = ErrorCount() - loadErrorBaseline;
                        bool listed = leaver != null && g.CurJob?.targetQueueA?.Any(x => x.Pawn == leaver) == true;
                        bool worldPawn = leaver != null && !leaver.Spawned && Find.WorldPawns.Contains(leaver);
                        Outcome("group-reload-with-departed-partner", JobOf(g) == GroupStarter && stayers.All(p => JobOf(p) == GroupPartner) && worldPawn && listed && loadErrors == 0,
                            "after reload: " + g.LabelShort + "=" + JobOf(g) + ", " + string.Join(", ", stayers.Select(p => p.LabelShort + "=" + JobOf(p)))
                            + "; the departed partner " + (leaver == null ? "not found" : leaver.LabelShort + (leaver.Spawned ? " (spawned!)" : worldPawn ? " (a world pawn)" : " (not a world pawn!)"))
                            + ", still in the starter's list " + listed + "; errors during save and reload " + loadErrors);
                        EndSoon(g, 120);
                        stageTick = Now;
                        stageErrorBaseline = ErrorCount();
                        return;
                    }
                    // The partners' jobs end on their own ticks, up to a tick after the starter's.
                    if ((JobOf(g) == GroupStarter || stayers.Any(p => JobOf(p) == GroupPartner)) && Now - stageTick < 4000) return;
                    int errors = ErrorCount() - stageErrorBaseline;
                    bool stayersRemember = stayers.All(p => LovinMemoryPartners(p).Contains(g)) && stayers.All(p => LovinMemoryPartners(g).Contains(p));
                    bool departedForNobody = !LovinMemoryPartners(g).Any(p => p?.ThingID == departedId) && stayers.All(p => !LovinMemoryPartners(p).Any(o => o?.ThingID == departedId))
                                             && (leaver == null || !LovinMemoryPartners(leaver).Any());
                    Outcome("group-ends-after-reload", JobOf(g) != GroupStarter && stayers.All(p => JobOf(p) != GroupPartner) && stayersRemember && departedForNobody && errors == 0,
                        "group ended after " + (Now - stageTick) + " ticks (" + JobOf(g) + ", " + string.Join(", ", stayers.Select(JobOf)) + "); " + Memories(g) + ", " + string.Join(", ", stayers.Select(Memories))
                        + (leaver == null ? "" : ", " + Memories(leaver)) + " (expected the stayers and the starter, and nobody with the departed partner); errors " + errors);
                    int runErrors = ErrorCount() - runErrorBaseline;
                    Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the whole run");
                    Finish("all stages ran");
                    return;
                }
            }
        }

        // A lover 14 or younger has a lovin' interval of infinity in vanilla: no chance of lovin'. Such a lover must be left
        // out, so that the hourly roll uses the adult lover's interval and the adult is chosen; a pawn whose only lover is
        // 14 or younger gets no roll and no lovin'.
        private static void CheckZeroChance()
        {
            Pawn a = chanceRoom[0], adult = chanceRoom[1], child = chanceRoom[2];
            float vanillaChild = LovePartnerRelationUtility.GetLovinMtbHours(a, child), vanillaAdult = LovePartnerRelationUtility.GetLovinMtbHours(a, adult);
            Release(chanceRoom);
            List<Pawn> found = PartnersFound(a);
            float mtb = MtbHours(a);
            string roomCheck = chanceMark.Last(D, "Room check: " + a.LabelShort + " lies in ");
            Job job = GiveLovinJob(a, 100);
            Outcome("zero-chance-lover-left-out", found.Count == 1 && found[0] == adult && Math.Abs(mtb - vanillaAdult) < 0.001f && job?.def.defName == Pair && job.targetA.Pawn == adult,
                "vanilla's intervals: with the adult " + vanillaAdult.ToString("0.0") + " h, with the lover aged " + child.ageTracker.AgeBiologicalYears + " " + vanillaChild
                + "; partners found [" + string.Join(", ", found.Select(p => p.LabelShort)) + "] (expected only " + adult.LabelShort + "); the hourly roll's interval " + mtb.ToString("0.0")
                + " h; group lovin' rolled, and the giver offered " + Describe(job) + " (expected the pair job with " + adult.LabelShort + ")");
            string expected = child.LabelShort + " (no lovin' chance (vanilla's chance is zero for the pair): " + child.LabelShort + " is 14 or younger)";
            Outcome("zero-chance-logged", roomCheck.Contains(expected), "room check: " + roomCheck + " (expected it to rule out " + expected + ")");

            Pawn s = soloRoom[0];
            Release(soloRoom);
            float soloMtb = MtbHours(s);
            Job soloJob = GiveLovinJob(s, 0);
            Outcome("zero-chance-only-lover", soloMtb < 0f && soloJob == null,
                s.LabelShort + "'s only lover is " + soloRoom[1].ageTracker.AgeBiologicalYears + ": the hourly roll's interval " + soloMtb + " (expected -1, no roll); the giver offered " + Describe(soloJob));
        }

        // Pawns told to leave the map (the game's own MakePawnsLeave, as when a lodger's quest ends) are on a lord duty
        // that leaves no time for long needs: they start no lovin', and no one starts lovin' with them. Each pair is
        // offered lovin' first, so the check can't pass for another reason.
        private static void CheckLeavingDuty()
        {
            Pawn a = dutyRoom[0], l = dutyRoom[1];
            Release(dutyRoom);
            Job before = GiveLovinJob(a, 0);
            LeaveQuestPartUtility.MakePawnsLeave(new[] { l }, sendLetter: false, Quest.MakeRaw());
            Job after = GiveLovinJob(a, 0), byLeaver = GiveLovinJob(l, 0);
            string whyNot = WhyNotWith(a, l), cantStart = WhyCantStart(l);
            string toil = l.GetLord()?.CurLordToil?.GetType().Name;
            Outcome("leaving-duty-separate-beds", before?.def.defName == Pair && after == null && byLeaver == null
                    && whyNot == "they are on a duty that leaves no time for long needs (" + toil + ")" && cantStart == "on a duty that leaves no time for long needs (" + toil + ")",
                "before " + l.LabelShort + " was told to leave: " + Describe(before) + "; after (faction " + l.Faction?.Name + ", lord toil " + toil + ", in bed " + (l.CurrentBed() != null) + "): "
                + a.LabelShort + " is offered " + Describe(after) + " (" + whyNot + "), " + l.LabelShort + " is offered " + Describe(byLeaver) + " (" + cantStart + ")");

            Pawn x = sharedRoom[0], y = sharedRoom[1];
            Release(sharedRoom);
            Job shared = GiveLovinJob(x, 0);
            LeaveQuestPartUtility.MakePawnsLeave(new[] { y }, sendLetter: false, Quest.MakeRaw());
            Job sharedAfter = GiveLovinJob(x, 0), sharedByLeaver = GiveLovinJob(y, 0);
            Outcome("leaving-duty-shared-bed", shared?.def == JobDefOf.Lovin && shared.targetA.Pawn == y && sharedAfter == null && sharedByLeaver == null,
                "spouses in a double bed, before " + y.LabelShort + " was told to leave: " + Describe(shared) + " (expected vanilla's Lovin); after: " + x.LabelShort + " is offered "
                + Describe(sharedAfter) + ", " + y.LabelShort + " " + Describe(sharedByLeaver) + " (expected no job for either)");
        }

        // Guests and slaves lying in the colonist's room are partners like any lover there. Vanilla lets a guest share a
        // colonist's bed; a slave's bed is for slaves, so only this mod gives a colonist and a slave lovin'.
        private static void CheckGuestAndSlave()
        {
            if (guestRoom == null) Skip("guest-partner", "no non-hostile faction for a guest");
            else
            {
                Pawn host = guestRoom[0], guest = guestRoom[1];
                Release(guestRoom);
                Job job = GiveLovinJob(host, 0), byGuest = GiveLovinJob(guest, 0);
                Outcome("guest-partner", job?.def.defName == Pair && job.targetA.Pawn == guest && byGuest?.def.defName == Pair && byGuest.targetA.Pawn == host,
                    guest.LabelShort + " (a guest of " + guest.Faction?.Name + ", guest status " + guest.GuestStatus + "): " + host.LabelShort + " is offered " + Describe(job) + "; "
                    + guest.LabelShort + " is offered " + Describe(byGuest));
            }
            if (!ModsConfig.IdeologyActive) Skip("slave-partner", "Ideology isn't active");
            else if (slaveRoom == null) Skip("slave-partner", "no non-hostile faction to enslave a pawn from");
            else
            {
                Pawn master = slaveRoom[0], slave = slaveRoom[1];
                Release(slaveRoom);
                Job job = GiveLovinJob(master, 0);
                Outcome("slave-partner", slave.IsSlave && slave.CurrentBed()?.ForSlaves == true && job?.def.defName == Pair && job.targetA.Pawn == slave,
                    slave.LabelShort + " (slave " + slave.IsSlave + ", in a slave bed " + (slave.CurrentBed()?.ForSlaves == true) + "): " + master.LabelShort + " is offered " + Describe(job));
            }
        }

        private static void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string e in Log.Messages.Where(m => m.type == LogMessageType.Error).Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + e);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=departures tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: "))
                        + " skipped=" + outcomes.Count(o => o.Contains(" SKIP: ")) + " : " + reason);
        }
    }
}
