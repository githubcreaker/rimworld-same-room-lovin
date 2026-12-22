using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SRLTest
{
    // Temporary and departing pawns. Lovers 14 or younger, whom vanilla gives no lovin' chance; pawns told to leave when
    // their quest ends, before the job giver chooses them or after it, as either pawn's old job ends; guests and slaves as
    // partners; lovers whose quest ends, who leave the map or die during lovin', in pairs and groups, with a save and
    // reload while a group's departed partner is still in its list, and while a group that has just ended has partners
    // still to get their outcomes; a pair whose partner's job names someone else, or whose partner is gone as one that
    // failed to load leaves it; group partners whose jobs name someone else as their starter, before the group ends and
    // just after, or the starter of another group; and a pair and a group in lovin' loaded from a save made to look as
    // one from before the jobs saved whom they are with, whose jobs then name someone else. Active only with
    // `-srltest=departures`, with diagnostic logging on. Runs on the base game; the slave check needs Ideology. State that
    // must survive the save and reload is static.
    public class SRLDeparturesTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SaveName = "srltest-departures";
        private const string Pair = "SRL_Lovin_Standard", GroupStarter = "SRL_Lovin_Group_Primary", GroupPartner = "SRL_Lovin_Group_Secondary";

        private enum Stage { Start, Checks, DutyAtStart, QuestEnd, LeaveMap, Death, PartnerLost, StarterDies, GroupRetarget, GroupDepart, Saving, Loading, AfterLoad, Done }

        private static Stage stage = Stage.Start;
        // `phase`: how far the stage has got (0 = not started); `actTick`: when it last acted on the pawns.
        private static int stageTick, quitFrame, runErrorBaseline, stageErrorBaseline, loadErrorBaseline, phase, actTick;
        private static bool anyFail, quitRequested, finished, reloadChecked;
        // The group-retarget stage's state 5 ticks after the first partner's job was changed, for its outcome.
        private static bool retargetedLeft, strayLeft;
        private static string retargetState, strayState;
        // The older-save pair and group, by ID; what was taken out of their saved jobs; and their state 5 ticks after their
        // jobs were changed once loaded.
        private static readonly List<string> olderPairIds = new List<string>(), olderGroupIds = new List<string>();
        private static Dictionary<string, int> olderRemoved = new Dictionary<string, int>();
        private static bool olderChanged, olderRecorded, olderPairOver, olderMemberLeft;
        private static string olderState;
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
        private static string starterId, departedId, endedStarterId;
        private static readonly List<string> stayerIds = new List<string>(), endedIds = new List<string>();
        // Each room's pawns, the pawn starting lovin' first.
        private static List<Pawn> chanceRoom, soloRoom, dutyRoom, sharedRoom, guestRoom, slaveRoom, questRoom, leaveRoom, deathRoom, elsewhereRoom, otherPairRoom, goneRoom,
            starterRoom, retargetRoom, strayRoom, groupRoom, endedRoom, olderPairRoom, olderGroupRoom;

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

        // Takes the named fields out of the given pawns' saved jobs, as a save made before this mod saved them lacks them,
        // so the save loads as such a save would. Returns how many of each were taken out.
        private static Dictionary<string, int> MakeOlderSave(string path, List<string> pawnIds, params string[] fields)
        {
            XmlDocument doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(path);
            Dictionary<string, int> removed = fields.ToDictionary(f => f, _ => 0);
            foreach (string field in fields)
            {
                foreach (XmlNode node in doc.GetElementsByTagName(field).Cast<XmlNode>().ToList())
                {
                    for (XmlNode up = node.ParentNode; up != null; up = up.ParentNode)
                    {
                        if (up is XmlElement e && e["id"] != null && pawnIds.Contains(e["id"].InnerText))
                        {
                            node.ParentNode.RemoveChild(node);
                            removed[field]++;
                            break;
                        }
                    }
                }
            }
            doc.Save(path);
            return removed;
        }

        // On the first tick after loading: the older-save pair's partner has its job name the ended group's starter, and
        // the older-save group's first partner has its job name the other partner as its starter. False if their lovin'
        // didn't carry on after loading.
        private static bool ChangeOlderSaveJobs()
        {
            List<Pawn> pair = olderPairIds.Select(FindPawn).ToList(), group = olderGroupIds.Select(FindPawn).ToList();
            Pawn named = FindPawn(endedStarterId);
            if (named == null || pair.Any(p => JobOf(p) != Pair) || JobOf(group[0]) != GroupStarter || group.Skip(1).Any(p => JobOf(p) != GroupPartner))
            {
                olderState = "lovin' didn't carry on after loading: " + string.Join(", ", pair.Concat(group).Select(p => p == null ? "(not found)" : p.LabelShort + "=" + JobOf(p)));
                return false;
            }
            pair[1].CurJob.targetA = named;
            group[1].CurJob.targetA = group[2];
            Log.Message(P + "after loading the older save, " + pair[1].LabelShort + "'s lovin' job names " + named.LabelShort + " as its partner, not " + pair[0].LabelShort + "; "
                        + group[1].LabelShort + "'s group lovin' job names " + group[2].LabelShort + " as its starter, not " + group[0].LabelShort);
            return true;
        }

        // The older-save pair and group, once their lovin' has ended: each pair pawn has its outcome once, with the other;
        // the group's changed partner left at once with no outcomes for anyone, while the group went on.
        private void CheckOlderSave(Pawn named)
        {
            List<Pawn> pair = olderPairIds.Select(FindPawn).ToList(), group = olderGroupIds.Select(FindPawn).ToList();
            string taken = "taken out of the save: " + string.Join(", ", olderRemoved.Select(kv => kv.Key + " " + kv.Value));
            olderRemoved.TryGetValue("lovinPartner", out int partnersTaken);
            olderRemoved.TryGetValue("inFinalGroup", out int flagsTaken);
            if (!olderChanged)
            {
                Outcome("older-save-pair-partner-elsewhere", false, olderState + "; " + taken);
                Outcome("older-save-group-partner-elsewhere", false, olderState + "; " + taken);
                return;
            }
            bool pairRight = olderPairOver && LovinMemoryPartners(pair[0]).Count(p => p == pair[1]) == 1 && LovinMemoryPartners(pair[1]).Count(p => p == pair[0]) == 1
                             && !LovinMemoryPartners(pair[1]).Contains(named);
            Outcome("older-save-pair-partner-elsewhere", partnersTaken == 2 && pairRight,
                taken + " (2 lovinPartner expected); 5 ticks after " + pair[1].LabelShort + "'s job named " + named.LabelShort + ": " + olderState + " (expected both pair jobs over); "
                + Memories(pair[0]) + ", " + Memories(pair[1]) + " (expected each the other once, and " + named.LabelShort + " never)");
            bool leftForNobody = !LovinMemoryPartners(group[1]).Any() && group.All(p => !LovinMemoryPartners(p).Contains(group[1]));
            bool othersDone = LovinMemoryPartners(group[2]).Contains(group[0]) && LovinMemoryPartners(group[0]).Contains(group[2]) && group.All(p => JobOf(p) != GroupStarter && JobOf(p) != GroupPartner);
            Outcome("older-save-group-partner-elsewhere", flagsTaken == 2 && olderMemberLeft && leftForNobody && othersDone,
                taken + " (2 inFinalGroup expected); 5 ticks after " + group[1].LabelShort + "'s job named " + group[2].LabelShort + ": " + olderState + " (expected its lovin' over and the group "
                + "going on); after the group ended: " + string.Join(", ", group.Select(Memories)) + " (expected nobody with " + group[1].LabelShort + ", and " + group[2].LabelShort + " with "
                + group[0].LabelShort + " both ways); jobs " + string.Join(", ", group.Select(JobOf)));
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
                    olderRemoved = MakeOlderSave(GenFilePaths.FilePathForSavedGame(SaveName), olderPairIds.Concat(olderGroupIds).ToList(), "lovinPartner", "inFinalGroup");
                    Log.Message(P + "took out of the older-save pawns' saved jobs: " + string.Join(", ", olderRemoved.Select(kv => kv.Key + " " + kv.Value)));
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
            elsewhereRoom = MakeLovers(map, 2);
            otherPairRoom = MakeLovers(map, 2);
            goneRoom = MakeLovers(map, 2);
            starterRoom = MakeLovers(map, 3);
            retargetRoom = MakeLovers(map, 4);
            strayRoom = MakeLovers(map, 3);
            groupRoom = MakeLovers(map, 4);
            endedRoom = MakeLovers(map, 3);
            olderPairRoom = MakeLovers(map, 2);
            olderGroupRoom = MakeLovers(map, 3);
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
                    NextStage(Stage.PartnerLost);
                    return;
                }

                // The partner's job is still this mod's pair job, but names a pawn of another pair in lovin' as its
                // partner, as only another mod could make it: this pawn's lovin' ends at once, with its outcome, once, and
                // the other pair's goes on. The partner's own lovin' ends too, with its outcome with the pawn it had lovin'
                // with, not the pawn its job names now. Then a pair's partner is gone, as when the partner didn't load (its race's mod
                // removed, say): a saved reference to it loads as no target, and the job's own note of whom its lovin' is
                // with, which isn't saved, is empty. The pawn's lovin' ends at its next tick with no error and no outcome.
                case Stage.PartnerLost:
                {
                    Pawn a = elsewhereRoom[0], b = elsewhereRoom[1], c = otherPairRoom[0], lone = goneRoom[0];
                    if (phase == 0)
                    {
                        phase = 1;
                        foreach (List<Pawn> room in new[] { elsewhereRoom, otherPairRoom, goneRoom })
                        {
                            string why = StartLovin(room);
                            if (why != null) { Finish("partner-lost stage: " + why); return; }
                        }
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 30) return;
                        if (!Running(elsewhereRoom) || !Running(otherPairRoom) || !Running(goneRoom))
                        {
                            Finish("partner-lost stage: lovin' wasn't running: " + string.Join(", ", elsewhereRoom.Concat(otherPairRoom).Concat(goneRoom).Select(p => p.LabelShort + "=" + JobOf(p))));
                            return;
                        }
                        phase = 2;
                        actTick = Now;
                        stageErrorBaseline = ErrorCount();
                        b.CurJob.targetA = c;
                        Log.Message(P + b.LabelShort + "'s lovin' job now names " + c.LabelShort + " as its partner, not " + a.LabelShort);
                        return;
                    }
                    if (phase == 2)
                    {
                        if (Now - actTick < 5) return;
                        int errors = ErrorCount() - stageErrorBaseline;
                        int withB = LovinMemoryPartners(a).Count(p => p == b);
                        int bWithA = LovinMemoryPartners(b).Count(p => p == a), bWithC = LovinMemoryPartners(b).Count(p => p == c);
                        bool othersGoOn = Running(otherPairRoom);
                        Outcome("pair-partner-elsewhere", JobOf(a) != Pair && withB == 1 && JobOf(b) != Pair && bWithA == 1 && bWithC == 0 && othersGoOn && errors == 0,
                            "5 ticks after " + b.LabelShort + "'s job named " + c.LabelShort + ": " + a.LabelShort + "=" + JobOf(a) + " (expected its lovin' over), " + Memories(a) + " (expected "
                            + b.LabelShort + " once); " + b.LabelShort + "=" + JobOf(b) + " (expected its lovin' over), " + Memories(b) + " (expected " + a.LabelShort + " once, "
                            + c.LabelShort + " never); " + c.LabelShort + "'s own lovin' " + (othersGoOn ? "goes on" : "ended") + "; errors " + errors);
                        b.jobs.EndCurrentJob(JobCondition.InterruptForced);
                        EndSoon(c, 60);
                        phase = 3;
                        actTick = Now;
                        stageErrorBaseline = ErrorCount();
                        lone.CurJob.targetA = LocalTargetInfo.Invalid;
                        lone.jobs.curDriver.GetType().GetField("lovinPartner", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(lone.jobs.curDriver, null);
                        Log.Message(P + lone.LabelShort + "'s lovin' job now has no partner, as a partner that didn't load leaves it");
                        return;
                    }
                    if (Now - actTick < 5) return;
                    {
                        int errors = ErrorCount() - stageErrorBaseline;
                        bool noOutcome = !LovinMemoryPartners(lone).Any() && lone.mindState.canLovinTick < Now;
                        Outcome("pair-partner-gone", JobOf(lone) != Pair && noOutcome && errors == 0,
                            "5 ticks after its partner was gone: " + lone.LabelShort + "=" + JobOf(lone) + " (expected its lovin' over), " + Memories(lone) + " (expected nobody), on cooldown "
                            + (lone.mindState.canLovinTick >= Now) + " (expected not); errors " + errors
                            + (errors > 0 ? ": " + Log.Messages.Where(m => m.type == LogMessageType.Error).Last().text.Split('\n')[0] : ""));
                    }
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
                    NextStage(Stage.GroupRetarget);
                    return;
                }

                // A group partner's job is still this mod's, but names another partner as its starter, as only another mod
                // could make it: that partner leaves at its next tick with no outcomes, and nobody gets any with it, as a
                // partner leaving early; the group goes on. Then the starter's job ends, and a second partner's job is changed
                // the same way before that partner's next tick: the starter counted it as the group ended, so it gets its
                // outcomes with the group, and the starter has its with it. Meanwhile a partner of another group has its job
                // name this group's starter, whose group never took it in: it too leaves at its next tick with no outcomes,
                // and both groups go on without it.
                case Stage.GroupRetarget:
                {
                    Pawn g = retargetRoom[0], early = retargetRoom[1], late = retargetRoom[2], named = retargetRoom[3];
                    Pawn strayStarter = strayRoom[0], stray = strayRoom[1], strayOther = strayRoom[2];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(retargetRoom) ?? StartLovin(strayRoom);
                        if (why != null) Finish("group-retarget stage: " + why);
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 60) return;
                        if (!Running(retargetRoom) || !Running(strayRoom))
                        {
                            Finish("group-retarget stage: group lovin' wasn't running: " + string.Join(", ", retargetRoom.Concat(strayRoom).Select(p => p.LabelShort + "=" + JobOf(p))));
                            return;
                        }
                        phase = 2;
                        actTick = Now;
                        stageErrorBaseline = ErrorCount();
                        early.CurJob.targetA = named;
                        stray.CurJob.targetA = g;
                        Log.Message(P + early.LabelShort + "'s group lovin' job now names " + named.LabelShort + " as its starter, not " + g.LabelShort + "; " + stray.LabelShort + "'s names "
                                    + g.LabelShort + ", not " + strayStarter.LabelShort);
                        return;
                    }
                    if (phase == 2)
                    {
                        if (Now - actTick < 5) return;
                        retargetedLeft = JobOf(early) != GroupPartner && JobOf(g) == GroupStarter && JobOf(late) == GroupPartner && JobOf(named) == GroupPartner;
                        retargetState = string.Join(", ", retargetRoom.Select(p => p.LabelShort + "=" + JobOf(p)));
                        strayLeft = JobOf(stray) != GroupPartner && JobOf(strayStarter) == GroupStarter && JobOf(strayOther) == GroupPartner && JobOf(g) == GroupStarter;
                        strayState = string.Join(", ", strayRoom.Select(p => p.LabelShort + "=" + JobOf(p))) + ", " + g.LabelShort + "=" + JobOf(g);
                        phase = 3;
                        actTick = Now;
                        g.jobs.EndCurrentJob(JobCondition.InterruptForced);
                        late.CurJob.targetA = named;
                        strayStarter.jobs.EndCurrentJob(JobCondition.InterruptForced);
                        Log.Message(P + g.LabelShort + "'s group lovin' ends; before its next tick, " + late.LabelShort + "'s job names " + named.LabelShort + " as its starter. "
                                    + strayStarter.LabelShort + "'s group lovin' ends too");
                        return;
                    }
                    if (Now - actTick < 5) return;
                    {
                        int errors = ErrorCount() - stageErrorBaseline;
                        bool earlyForNobody = !LovinMemoryPartners(early).Any() && retargetRoom.All(p => !LovinMemoryPartners(p).Contains(early));
                        bool lateCounted = LovinMemoryPartners(late).Contains(g) && LovinMemoryPartners(g).Contains(late);
                        bool namedDone = LovinMemoryPartners(named).Contains(g) && LovinMemoryPartners(g).Contains(named);
                        bool allOver = retargetRoom.All(p => JobOf(p) != GroupStarter && JobOf(p) != GroupPartner);
                        Outcome("group-partner-elsewhere", retargetedLeft && earlyForNobody && lateCounted && namedDone && allOver && errors == 0,
                            "5 ticks after " + early.LabelShort + "'s job named " + named.LabelShort + ": " + retargetState + " (expected " + early.LabelShort + "'s lovin' over and the group going on); "
                            + "5 ticks after the group ended: " + string.Join(", ", retargetRoom.Select(Memories)) + " (expected nobody with " + early.LabelShort + ", and "
                            + late.LabelShort + " and " + named.LabelShort + " with " + g.LabelShort + " both ways); jobs " + string.Join(", ", retargetRoom.Select(JobOf)) + "; errors " + errors);
                        bool strayForNobody = !LovinMemoryPartners(stray).Any() && retargetRoom.Concat(strayRoom).All(p => !LovinMemoryPartners(p).Contains(stray));
                        bool strayOthersDone = LovinMemoryPartners(strayOther).Contains(strayStarter) && LovinMemoryPartners(strayStarter).Contains(strayOther)
                                               && strayRoom.All(p => JobOf(p) != GroupStarter && JobOf(p) != GroupPartner);
                        Outcome("group-partner-other-leader", strayLeft && strayForNobody && strayOthersDone && errors == 0,
                            "5 ticks after " + stray.LabelShort + "'s job named " + g.LabelShort + ": " + strayState + " (expected " + stray.LabelShort + "'s lovin' over and both groups going on); "
                            + "5 ticks after both groups ended: " + string.Join(", ", strayRoom.Select(Memories)) + " (expected nobody with " + stray.LabelShort + ", and " + strayOther.LabelShort
                            + " with " + strayStarter.LabelShort + " both ways); errors " + errors);
                    }
                    NextStage(Stage.GroupDepart);
                    return;
                }

                // A partner leaves the map during group lovin': the group goes on without it. Then a save and reload,
                // while the departed partner, now a world pawn, is still in the starter's list. Another group's starter
                // ends its lovin' just before the save, so its partners get their outcomes only after the load.
                case Stage.GroupDepart:
                {
                    Pawn g = groupRoom[0], leaver = groupRoom[1];
                    if (phase == 0)
                    {
                        phase = 1;
                        string why = StartLovin(groupRoom) ?? StartLovin(endedRoom) ?? StartLovin(olderPairRoom) ?? StartLovin(olderGroupRoom);
                        if (why != null) Finish("group stage: " + why);
                        return;
                    }
                    if (phase == 1)
                    {
                        if (t < 60) return;
                        phase = 2;
                        actTick = Now;
                        if (!Running(groupRoom) || !Running(endedRoom) || !Running(olderPairRoom) || !Running(olderGroupRoom))
                        {
                            Finish("group stage: lovin' wasn't running: " + string.Join(", ", groupRoom.Concat(endedRoom).Concat(olderPairRoom).Concat(olderGroupRoom).Select(p => p.LabelShort + "=" + JobOf(p))));
                            return;
                        }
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
                    // The game is paused before the next tick, so the ended group's partners are saved still in its lovin'.
                    if (!Running(endedRoom)) { Finish("group stage: the second group's lovin' wasn't running before the save: " + string.Join(", ", endedRoom.Select(p => p.LabelShort + "=" + JobOf(p)))); return; }
                    endedRoom[0].jobs.EndCurrentJob(JobCondition.InterruptForced);
                    endedStarterId = endedRoom[0].ThingID;
                    endedIds.Clear();
                    endedIds.AddRange(endedRoom.Skip(1).Select(p => p.ThingID));
                    Log.Message(P + endedRoom[0].LabelShort + "'s group lovin' ends just before the save, with " + string.Join(", ", endedRoom.Skip(1).Select(p => p.LabelShort + "=" + JobOf(p))));
                    if (!Running(olderPairRoom) || !Running(olderGroupRoom))
                    {
                        Finish("group stage: the older-save lovin' wasn't running before the save: " + string.Join(", ", olderPairRoom.Concat(olderGroupRoom).Select(p => p.LabelShort + "=" + JobOf(p))));
                        return;
                    }
                    olderPairIds.Clear();
                    olderPairIds.AddRange(olderPairRoom.Select(p => p.ThingID));
                    olderGroupIds.Clear();
                    olderGroupIds.AddRange(olderGroupRoom.Select(p => p.ThingID));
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
                        olderChanged = ChangeOlderSaveJobs();
                        return;
                    }
                    List<Pawn> olderPair = olderPairIds.Select(FindPawn).ToList(), olderGroup = olderGroupIds.Select(FindPawn).ToList();
                    if (olderChanged && !olderRecorded && Now - stageTick >= 5)
                    {
                        olderRecorded = true;
                        olderPairOver = olderPair.All(p => JobOf(p) != Pair);
                        olderMemberLeft = JobOf(olderGroup[1]) != GroupPartner && JobOf(olderGroup[0]) == GroupStarter && JobOf(olderGroup[2]) == GroupPartner;
                        olderState = string.Join(", ", olderPair.Concat(olderGroup).Select(p => p.LabelShort + "=" + JobOf(p)));
                        EndSoon(olderGroup[0], 60);
                    }
                    // The partners' jobs end on their own ticks, up to a tick after the starter's.
                    bool olderGoesOn = olderChanged && (!olderRecorded || olderGroup.Any(p => JobOf(p) == GroupStarter || JobOf(p) == GroupPartner));
                    if ((JobOf(g) == GroupStarter || stayers.Any(p => JobOf(p) == GroupPartner) || olderGoesOn) && Now - stageTick < 4000) return;
                    int errors = ErrorCount() - stageErrorBaseline;
                    bool stayersRemember = stayers.All(p => LovinMemoryPartners(p).Contains(g)) && stayers.All(p => LovinMemoryPartners(g).Contains(p));
                    bool departedForNobody = !LovinMemoryPartners(g).Any(p => p?.ThingID == departedId) && stayers.All(p => !LovinMemoryPartners(p).Any(o => o?.ThingID == departedId))
                                             && (leaver == null || !LovinMemoryPartners(leaver).Any());
                    Outcome("group-ends-after-reload", JobOf(g) != GroupStarter && stayers.All(p => JobOf(p) != GroupPartner) && stayersRemember && departedForNobody && errors == 0,
                        "group ended after " + (Now - stageTick) + " ticks (" + JobOf(g) + ", " + string.Join(", ", stayers.Select(JobOf)) + "); " + Memories(g) + ", " + string.Join(", ", stayers.Select(Memories))
                        + (leaver == null ? "" : ", " + Memories(leaver)) + " (expected the stayers and the starter, and nobody with the departed partner); errors " + errors);
                    // The group that ended just before the save: its partners, saved still in its lovin', got their outcomes
                    // once loaded, as the starter counted them.
                    Pawn endedStarter = FindPawn(endedStarterId);
                    List<Pawn> ended = endedIds.Select(FindPawn).ToList();
                    bool endedFound = endedStarter != null && ended.All(p => p != null);
                    bool endedRemember = endedFound && ended.All(p => LovinMemoryPartners(p).Contains(endedStarter) && LovinMemoryPartners(endedStarter).Contains(p) && JobOf(p) != GroupPartner);
                    Outcome("group-ended-at-save", endedRemember,
                        !endedFound ? "the ended group's pawns not found after reload"
                            : Memories(endedStarter) + ", " + string.Join(", ", ended.Select(Memories)) + " (expected each partner with the starter, both ways); jobs " + string.Join(", ", ended.Select(JobOf)));
                    CheckOlderSave(endedStarter);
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
            foreach (string e in Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + e);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=departures tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: "))
                        + " skipped=" + outcomes.Count(o => o.Contains(" SKIP: ")) + " : " + reason);
        }
    }
}
