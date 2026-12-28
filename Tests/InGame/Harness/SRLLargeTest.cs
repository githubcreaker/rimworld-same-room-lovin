using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // 200 colonists in one large room, each asleep in a bed of its own, picked at random. Shared by the `large` scenarios.
    public sealed class SRLLargeColony
    {
        public const int Count = 200;
        private const int PerRow = 20, Rows = Count / PerRow;

        public readonly Map map = Find.CurrentMap;
        public readonly CellRect room;
        public readonly List<Pawn> pawns = new List<Pawn>();
        public readonly List<Building_Bed> beds = new List<Building_Bed>();
        // Each colonist's bed is the one with the same index.
        public readonly List<Building_Bed> bedOf;
        public readonly Dictionary<Pawn, HashSet<Pawn>> lovers = new Dictionary<Pawn, HashSet<Pawn>>();

        // Neighbors in `pawns` are a man and a woman; lovers are left to the scenario.
        public SRLLargeColony()
        {
            int width = PerRow * 2 + 3, height = Rows * 3 + 3;
            room = SRLTestColony.ClearField(map, width + 6, height + 6, TerrainDefOf.Concrete).ContractedBy(3);
            SRLTestColony.BuildRoom(map, room);
            for (int row = 0; row < Rows; row++)
                for (int i = 0; i < PerRow; i++)
                    beds.Add(SRLTestColony.SpawnBed(map, new IntVec3(room.minX + 1 + i * 2, 0, room.minZ + 1 + row * 3)));
            bedOf = beds.InRandomOrder().ToList();
            for (int i = 0; i < Count; i++)
            {
                Pawn p = SRLTestColony.MakePawn(map, bedOf[i].Position, i % 2 == 0 ? Gender.Male : Gender.Female);
                pawns.Add(p);
                lovers[p] = new HashSet<Pawn>();
            }
            SRLTestIdeo.ClearBedSharingBans(pawns);
            for (int i = 0; i < Count; i++) SRLTestColony.PutToBed(pawns[i], bedOf[i]);
        }

        public bool Pair(Pawn a, Pawn b)
        {
            if (a == b || !lovers[a].Add(b)) return false;
            lovers[b].Add(a);
            a.relations.AddDirectRelation(PawnRelationDefOf.Lover, b);
            return true;
        }

        public void Part(Pawn a, Pawn b)
        {
            a.relations.RemoveDirectRelation(PawnRelationDefOf.Lover, b);
            lovers[a].Remove(b);
            lovers[b].Remove(a);
        }

        public void PairNeighbors()
        {
            for (int i = 0; i < Count; i += 2) Pair(pawns[i], pawns[i + 1]);
        }

        // Makes every ten neighbors all lovers of each other. Not everyone in one circle: the game follows lovers' lovers
        // to find who may share a bedroom, and logs an error once that takes 200 colonists. Returns the couples made.
        public List<(Pawn a, Pawn b)> AddLovers()
        {
            List<(Pawn a, Pawn b)> added = new List<(Pawn a, Pawn b)>();
            for (int i = 0; i < Count; i++)
                for (int k = i + 1; k < Count && k / 10 == i / 10; k++)
                    if (Pair(pawns[i], pawns[k])) added.Add((pawns[i], pawns[k]));
            return added;
        }

        public int NotInBed => pawns.Count(p => p.CurrentBed() == null);
    }

    // The work of a scenario with a large colony that runs in one game: stages, checks and the result.
    public abstract class SRLLargeTestBase : GameComponent
    {
        protected const string P = "[SRLTEST] ";
        // Microseconds per pawn, at the best of the passes: the same generous bounds as in `scale`.
        protected const double MaxSearchMicros = 1000, MaxGiverMicros = 2000;
        private const int Passes = 5;

        private readonly bool active;
        private readonly string scenario;
        private bool started, finished;
        private int quitFrame, tests, failed, frame, lastFrame = -1;
        private long lastStamp;
        // The time between ticks run in the same frame, and the lovin' started, since the stage began.
        private readonly List<double> tickMs = new List<double>();
        private readonly Dictionary<Pawn, JobDef> lastJob = new Dictionary<Pawn, JobDef>();
        protected readonly Dictionary<string, int> starts = new Dictionary<string, int>();
        protected int mostAtOnce, stageTick;
        protected SRLLargeColony colony;
        protected SRLLogCounter log;
        protected Func<Pawn, float> search;
        protected Func<Pawn, Job> give;

        protected SRLLargeTestBase(string name)
        {
            scenario = name;
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string s) && s == name && !SRLTestPrereq.Skipped;
        }

        protected static int Now => Find.TickManager.TicksGame;
        protected int Elapsed => Now - stageTick;

        // Called once, with everyone asleep, and then after every tick.
        protected abstract void Begin();
        protected abstract void Step();

        protected void Outcome(string test, bool pass, string detail)
        {
            tests++;
            if (!pass) failed++;
            Log.Message(P + "TEST " + test + " " + (pass ? "PASS" : "FAIL") + ": " + detail);
        }

        protected void ResetStage()
        {
            stageTick = Now;
            tickMs.Clear();
            starts.Clear();
            mostAtOnce = 0;
        }

        public override void GameComponentUpdate()
        {
            if (!active) return;
            frame++;
            if (finished)
            {
                if (++quitFrame == 30) Root.Shutdown();
                return;
            }
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent) return;
            try
            {
                if (colony == null)
                {
                    log = new SRLLogCounter();
                    SRLTestColony.StopRandomEvents();
                    search = SRLTestColony.HourlySearch();
                    give = SRLTestColony.JobGiver();
                    colony = new SRLLargeColony();
                    stageTick = Now;
                }
                SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception during setup: " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || colony == null) return;
            // Ticks in the same frame follow each other, so the time between them is a tick's.
            long now = Stopwatch.GetTimestamp();
            if (frame == lastFrame) tickMs.Add((now - lastStamp) * 1000.0 / Stopwatch.Frequency);
            lastFrame = frame;
            try
            {
                if (started)
                {
                    Watch();
                    Step();
                }
                else if (Elapsed >= 60 && colony.NotInBed == 0)
                {
                    started = true;
                    Begin();
                }
                else if (Elapsed > 900) Finish(colony.NotInBed + " colonists aren't in bed");
            }
            catch (Exception e) { Finish("exception: " + e); }
            lastStamp = Stopwatch.GetTimestamp();
        }

        private void Watch()
        {
            int busy = 0;
            foreach (Pawn p in colony.pawns)
            {
                JobDef def = p.CurJobDef;
                bool lovin = SRLTestColony.IsLovin(def);
                if (lovin) busy++;
                lastJob.TryGetValue(p, out JobDef before);
                if (def == before) continue;
                lastJob[p] = def;
                if (lovin) starts[def.defName] = starts.TryGetValue(def.defName, out int c) ? c + 1 : 1;
            }
            mostAtOnce = Math.Max(mostAtOnce, busy);
            if (Now % 2000 == 0) colony.pawns.ForEach(SRLTestColony.KeepAsleep);
        }

        protected int Started(string def) => starts.TryGetValue(def, out int c) ? c : 0;

        // What the stage's ticks took and the lovin' in it, for comparing builds. Not checked: a tick's time depends on the
        // computer and on everything else in the game.
        protected string Ticks()
        {
            if (tickMs.Count == 0) return "no ticks timed";
            List<double> s = tickMs.OrderBy(x => x).ToList();
            return Elapsed + " ticks, mean " + s.Average().ToString("0.00") + " ms, median " + s[s.Count / 2].ToString("0.00") + ", 99th percentile " + s[(int)(s.Count * 0.99)].ToString("0.0")
                   + ", slowest " + s[s.Count - 1].ToString("0") + " ms; lovin' jobs started " + (starts.Count == 0 ? "none" : string.Join(", ", starts.Select(k => k.Key + " " + k.Value)))
                   + "; most colonists in lovin' at once " + mostAtOnce;
        }

        // Everyone out of lovin', with nothing left reserved. False while some still are.
        protected bool Ended(string test, string detail = "")
        {
            SRLTestColony.HoldCooldown(colony.pawns, true);
            int busy = colony.pawns.Count(SRLTestColony.InLovin);
            if (Elapsed < 5 || (busy > 0 && Elapsed < 6000)) return false;
            int held = SRLTestColony.PawnReservations(colony.map).Count;
            Outcome(test, busy == 0 && held == 0, detail + busy + " colonists still in lovin' after " + Elapsed + " ticks, " + held + " reservations left on pawns");
            return true;
        }

        // Runs the code to be timed until the runtime has compiled it for speed, which it does in the background after
        // enough calls: about two seconds.
        protected void WarmUp(params Action<Pawn>[] calls)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 2000)
            {
                foreach (Action<Pawn> call in calls) colony.pawns.ForEach(call);
                System.Threading.Thread.Sleep(100);
            }
        }

        // Microseconds per colonist, at the best of the passes.
        protected double Time(Action<Pawn> call)
        {
            double best = double.MaxValue;
            for (int pass = 0; pass < Passes; pass++)
            {
                long t0 = Stopwatch.GetTimestamp();
                colony.pawns.ForEach(call);
                best = Math.Min(best, (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency / colony.pawns.Count);
            }
            return best;
        }

        protected void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            // The game stops logging after 10,000 messages, and the result must be logged.
            Log.ResetMessageCount();
            Log.Message(P + "RESULT " + (failed > 0 || reason != "all stages ran" ? "FAIL" : "PASS") + " scenario=" + scenario + " tests=" + tests + " failed=" + failed + " : " + reason);
        }
    }

    // 200 colonists in one large room, then in the open. Each one's room search must find exactly its lovers, within
    // generous time bounds: with one lover each, with items all over the floor, with nine lovers each, and outdoors at each
    // kind of distance setting. Then the colony plays, indoors and outdoors, with default settings and with lovin' as
    // often as it can be, in groups; nothing may be left over when that ends. Last, groups with 20 and 50 partners, who
    // finish a few at a time, and one with 50 where some are disturbed while they wait for their turn. `-srltest=large`.
    public class SRLLargeTestComponent : SRLLargeTestBase
    {
        private enum Stage { Quiet, Default, Often, Ending, Group, GroupEnding, Disturb, DisturbEnding }

        private Stage stage;
        private bool outdoors;
        private int partners;
        private Pawn starter;
        private Func<Pawn, HashSet<Pawn>> find;
        private List<(Pawn a, Pawn b)> added;
        // The big group's members in its lovin' at the last tick it went on, and those who had left before.
        private readonly HashSet<Pawn> taking = new HashSet<Pawn>();
        private readonly List<string> leftEarly = new List<string>();
        // Who was disturbed while a group's members were finishing, how and when.
        private readonly Dictionary<Pawn, string> disturbed = new Dictionary<Pawn, string>();
        private int disturbedAt;

        public SRLLargeTestComponent(Game game) : base("large") { }

        private string Where => outdoors ? "outdoors" : "indoors";

        private void Next(Stage s)
        {
            stage = s;
            ResetStage();
        }

        protected override void Begin()
        {
            find = SRLTestColony.RoomSearch();
            colony.PairNeighbors();
            SRLTestColony.HoldCooldown(colony.pawns, false);
            WarmUp(p => search(p), p => give(p));
            Room barracks = colony.beds[0].GetRoom();
            Search("indoors-one-lover", !barracks.PsychologicallyOutdoors && barracks.ProperRoom);
            List<Thing> items = new List<Thing>();
            foreach (IntVec3 c in colony.room.ContractedBy(1))
                if (c.GetEdifice(colony.map) == null) items.Add(GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Steel), c, colony.map));
            Search("indoors-floor-full-of-items", items.Count > SRLLargeColony.Count);
            foreach (Thing i in items) i.Destroy(DestroyMode.Vanish);
            added = colony.AddLovers();
            Search("indoors-nine-lovers", colony.lovers.Values.All(l => l.Count == 9));
            SRLTestColony.HoldCooldown(colony.pawns, true);
            Next(Stage.Quiet);
        }

        private void GoOutdoors()
        {
            SRLTestColony.HoldCooldown(colony.pawns, false);
            SRLTestColony.SetRoof(colony.map, colony.room, null);
            Room yard = colony.beds[0].GetRoom();
            Search("walls-without-roof", yard.PsychologicallyOutdoors && yard.ProperRoom);
            foreach (IntVec3 c in colony.room.EdgeCells) c.GetEdifice(colony.map)?.Destroy(DestroyMode.Vanish);
            Room open = colony.beds[0].GetRoom();
            Search("open-ground-nine-lovers", open.PsychologicallyOutdoors && open.TouchesMapEdge);
            foreach ((Pawn a, Pawn b) in added) colony.Part(a, b);
            Search("open-ground-one-lover", colony.lovers.Values.All(l => l.Count == 1));
            SRLTestColony.SetMode("outdoorBeds", "WithinMediumDistance");
            Search("open-ground-within-12-cells", true, 12f);
            SRLTestColony.SetMode("outdoorBeds", "EnclosedRoomsOnly");
            Search("open-ground-setting-off", true, 0f);
            SRLTestColony.SetMode("outdoorBeds", "AnyDistance");
            foreach ((Pawn a, Pawn b) in added) colony.Pair(a, b);
            SRLTestColony.HoldCooldown(colony.pawns, true);
            outdoors = true;
        }

        private void StartGroup()
        {
            colony.pawns.ForEach(SRLTestColony.KeepAsleep);
            // The starter's other lovers sit this one out.
            SRLTestColony.HoldCooldown(colony.pawns.Take(partners + 1), false);
            foreach (Pawn p in colony.pawns) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
            SRLTestColony.Outcomes().Clear();
            starter.jobs.StartJob(give(starter), JobCondition.InterruptForced);
            taking.Clear();
            leftEarly.Clear();
        }

        private static string FinishedOver()
        {
            List<int> ticks = SRLTestColony.Outcomes().Select(o => o.tick).ToList();
            return ticks.Count + " members finished over " + (ticks.Max() - ticks.Min() + 1) + " ticks";
        }

        // The last ones to finish, each disturbed in a way of its own.
        private void DisturbWaiting()
        {
            List<Pawn> waiting = colony.pawns.Take(partners + 1).Where(SRLTestColony.InLovin).Reverse().Take(5).ToList();
            if (waiting.Count < 5) throw new Exception("only " + waiting.Count + " members still wait to finish");
            disturbedAt = Now;
            void Do(int i, string how, Action<Pawn> disturb)
            {
                disturbed[waiting[i]] = how;
                disturb(waiting[i]);
            }
            Do(0, "drafted", p => p.drafter.Drafted = true);
            Do(1, "interrupted", p => p.jobs.EndCurrentJob(JobCondition.InterruptForced));
            Do(2, "anesthetized", p => p.health.AddHediff(HediffDefOf.Anesthetic));
            Do(3, "bed destroyed", p => p.CurrentBed().Destroy());
            Do(4, "killed", p => p.Kill(null));
            colony.pawns.Remove(waiting[4]);
        }

        // Each one disturbed stayed to the end of the group, so gets its outcome at once, and only once. The rest finish as
        // they would have.
        private void CheckDisturbed()
        {
            List<(int tick, int pawn, int[] with)> got = SRLTestColony.Outcomes();
            HashSet<int> group = got.Select(o => o.pawn).ToHashSet();
            List<string> wrong = new List<string>();
            foreach (KeyValuePair<Pawn, string> d in disturbed)
            {
                List<int> at = got.Where(o => o.pawn == d.Key.thingIDNumber).Select(o => o.tick - disturbedAt).ToList();
                if (at.Count != 1 || at[0] > 1) wrong.Add(d.Value + ": " + (at.Count == 0 ? "no outcome" : at.Count + " outcomes, after " + string.Join("/", at) + " ticks"));
            }
            int rest = got.Count(o => !disturbed.Keys.Any(p => p.thingIDNumber == o.pawn)), wrongPartners = got.Count(o => !SRLTestColony.WithEveryoneElse(o, group));
            Outcome("disturbed-while-finishing", wrong.Count == 0 && rest == partners + 1 - disturbed.Count && group.Count == partners + 1 && wrongPartners == 0,
                string.Join(", ", disturbed.Values) + " while waiting to finish; without one outcome at once: " + (wrong.Count == 0 ? "none" : string.Join("; ", wrong)) + "; " + FinishedOver() + "; outcomes not with everyone else, each once: " + wrongPartners);
        }

        private void WatchGroup()
        {
            if (!SRLTestColony.InLovin(starter)) return;
            if (Elapsed <= 2) taking.UnionWith(colony.pawns.Where(SRLTestColony.InLovin));
            foreach (Pawn p in taking.Where(p => !SRLTestColony.InLovin(p)).ToList())
            {
                taking.Remove(p);
                leftEarly.Add(p.LabelShort + " after " + Elapsed + " ticks, now " + (p.InMentalState ? p.MentalStateDef.defName : p.CurJobDef?.defName ?? "no job"));
            }
        }

        // Each colonist's search finds its lovers whose beds are within `range` of its own, and no one else.
        private void Search(string test, bool setUpRight, float range = float.PositiveInfinity)
        {
            int found = 0, wrong = 0;
            foreach (Pawn p in colony.pawns)
            {
                HashSet<Pawn> got = find(p);
                found += got.Count;
                IntVec3 at = p.CurrentBed().Position;
                if (!got.SetEquals(colony.lovers[p].Where(l => (l.CurrentBed().Position - at).LengthHorizontal <= range))) wrong++;
            }
            double searching = Time(p => search(p));
            object chance = SRLTestColony.Get("groupChance");
            SRLTestColony.Set("groupChance", 0);
            double pair = Time(p => give(p));
            SRLTestColony.Set("groupChance", 100);
            double group = Time(p => give(p));
            SRLTestColony.Set("groupChance", chance);
            Outcome(test, setUpRight && wrong == 0 && searching <= MaxSearchMicros && Math.Max(pair, group) <= MaxGiverMicros,
                (setUpRight ? "" : "the room isn't set up as meant; ") + colony.pawns.Count + " searches found " + found + " lovers, " + wrong + " of them wrong; per colonist " + searching.ToString("0")
                + " µs for the hourly search (limit " + MaxSearchMicros + "), " + pair.ToString("0") + " and " + group.ToString("0") + " µs for the job giver without and with groups (limit " + MaxGiverMicros + ")");
        }

        protected override void Step()
        {
            switch (stage)
            {
                case Stage.Quiet:
                    if (Elapsed < 1000) return;
                    Log.Message(P + "everyone on cooldown, " + Where + ": " + Ticks());
                    SRLTestColony.HoldCooldown(colony.pawns, false);
                    Next(Stage.Default);
                    return;
                case Stage.Default:
                    if (Elapsed < 3000) return;
                    Log.Message(P + "default settings, " + Where + ": " + Ticks());
                    DebugSettings.alwaysDoLovin = true;
                    SRLTestColony.Set("groupChance", 100);
                    SRLTestColony.HoldCooldown(colony.pawns, false);
                    Next(Stage.Often);
                    return;
                case Stage.Often:
                    if (Elapsed % 1000 == 0) SRLTestColony.HoldCooldown(colony.pawns, false);
                    if (Elapsed < 3000) return;
                    Outcome(Where + "-lovin-as-often-as-possible", mostAtOnce >= SRLLargeColony.Count / 2 && Started("SRL_Lovin_Group_Primary") > 0, Ticks());
                    DebugSettings.alwaysDoLovin = false;
                    Next(Stage.Ending);
                    return;
                case Stage.Ending:
                    if (!Ended(Where + "-ends-clean")) return;
                    if (!outdoors)
                    {
                        GoOutdoors();
                        Next(Stage.Quiet);
                        return;
                    }
                    Next(Stage.Group);
                    return;
                case Stage.Group:
                    partners = partners == 0 ? 20 : 50;
                    // Pawns take their turns in a tick in the order they were made. The first group's starter comes before
                    // its partners and the second's after them, so its partners see the group's end only a tick later.
                    starter = colony.pawns[partners == 20 ? 0 : partners];
                    foreach (Pawn p in colony.pawns.Take(partners + 1)) colony.Pair(starter, p);
                    StartGroup();
                    Next(Stage.GroupEnding);
                    return;
                case Stage.GroupEnding:
                    WatchGroup();
                    if (Elapsed < 5 || !Ended("group-with-" + partners + "-partners-ends-clean")) return;
                    List<Pawn> remember = colony.pawns.Where(p => SRLTestColony.Memories(p) > 0).ToList();
                    Outcome("group-with-" + partners + "-partners", mostAtOnce == partners + 1 && taking.SetEquals(remember) && leftEarly.Count == 0,
                        mostAtOnce + " colonists in it, " + remember.Count + " with a lovin' memory from it; left early: " + (leftEarly.Count == 0 ? "none" : string.Join(", ", leftEarly)) + "; " + Ticks());
                    string wrong = SRLTestColony.FinishedWrong(colony.pawns.Take(partners + 1).ToList(), starter);
                    Outcome("group-with-" + partners + "-partners-finishes-a-few-at-a-time", wrong == null, wrong ?? FinishedOver() + ", each once, with everyone else");
                    Next(partners < 50 ? Stage.Group : Stage.Disturb);
                    return;
                case Stage.Disturb:
                    // Everyone back in bed first.
                    if (Elapsed == 0 || (colony.NotInBed > 0 && Elapsed < 900)) return;
                    StartGroup();
                    SRLTestColony.EndSoon(starter);
                    Next(Stage.DisturbEnding);
                    return;
                case Stage.DisturbEnding:
                    if (disturbed.Count == 0)
                    {
                        if (SRLTestColony.InLovin(starter)) return;
                        DisturbWaiting();
                        return;
                    }
                    if (!Ended("disturbed-group-ends-clean")) return;
                    CheckDisturbed();
                    Outcome("no-errors", log.ErrorCount == 0, log.FirstErrors);
                    Finish("all stages ran");
                    return;
            }
        }
    }

    // 200 colonists with diagnostic logging on. The room check, which runs hourly for every colonist in bed, is logged only
    // when it changes, so a colony where nothing changes must not fill the game's log, which stops at 10,000 messages.
    // How fast it fills with default settings, and with lovin' as often as it can be, is measured. `-srltest=large-logging`.
    public class SRLLargeLoggingTestComponent : SRLLargeTestBase
    {
        private enum Stage { FirstChecks, Quiet, Default, Often, Ending }

        private const int GameLimit = 10000;
        private Stage stage;
        private int linesBefore;

        public SRLLargeLoggingTestComponent(Game game) : base("large-logging") { }

        private void Next(Stage s)
        {
            stage = s;
            ResetStage();
            linesBefore = log.ModLines;
            // Each stage gets the whole of the game's message limit.
            Log.ResetMessageCount();
        }

        private int Lines => log.ModLines - linesBefore;

        // How long the stage could go on before the game stops logging.
        private string Rate()
        {
            double perHour = Lines / (Elapsed / (double)GenDate.TicksPerHour);
            return Lines + " lines in " + (Elapsed / (double)GenDate.TicksPerHour).ToString("0.0") + " h, " + perHour.ToString("0") + " an hour" + (perHour > 0 ? ": the game's limit of " + GameLimit
                   + " messages would last " + (GameLimit / perHour).ToString("0") + " h" : "") + "; " + Ticks();
        }

        protected override void Begin()
        {
            if (!(bool)SRLTestColony.Get("diagnosticLogging")) throw new Exception("diagnostic logging is off");
            colony.PairNeighbors();
            colony.AddLovers();
            SRLTestColony.HoldCooldown(colony.pawns, false);
            WarmUp(p => search(p));
            double searching = Time(p => search(p));
            Outcome("search-time", searching <= MaxSearchMicros, "nine lovers each, logging on: " + searching.ToString("0") + " µs per colonist for the hourly search (limit " + MaxSearchMicros + ")");
            SRLTestColony.HoldCooldown(colony.pawns, true);
            Next(Stage.FirstChecks);
        }

        protected override void Step()
        {
            switch (stage)
            {
                case Stage.FirstChecks:
                    if (Elapsed < GenDate.TicksPerHour + 100) return;
                    Outcome("state-logged-once", Lines >= SRLLargeColony.Count && Lines <= SRLLargeColony.Count * 3 / 2,
                        "everyone just went on cooldown, " + SRLLargeColony.Count + " colonists: " + Rate());
                    Next(Stage.Quiet);
                    return;
                case Stage.Quiet:
                    if (Elapsed < GenDate.TicksPerHour + 100) return;
                    Outcome("nothing-new-nothing-logged", Lines <= SRLLargeColony.Count / 10, "everyone still on cooldown: " + Rate());
                    SRLTestColony.HoldCooldown(colony.pawns, false);
                    Next(Stage.Default);
                    return;
                case Stage.Default:
                    if (Elapsed < GenDate.TicksPerHour + 100) return;
                    Outcome("default-settings", Lines > 0 && Lines < GameLimit / 2, Rate());
                    DebugSettings.alwaysDoLovin = true;
                    SRLTestColony.Set("groupChance", 100);
                    SRLTestColony.HoldCooldown(colony.pawns, false);
                    Next(Stage.Often);
                    return;
                case Stage.Often:
                    if (Elapsed < GenDate.TicksPerHour) return;
                    Outcome("lovin-as-often-as-possible", mostAtOnce >= SRLLargeColony.Count / 2 && Lines > 0, Rate());
                    DebugSettings.alwaysDoLovin = false;
                    Next(Stage.Ending);
                    return;
                case Stage.Ending:
                    if (!Ended("ends-clean")) return;
                    Outcome("no-errors", log.ErrorCount == 0, log.FirstErrors);
                    Finish("all stages ran");
                    return;
            }
        }
    }

    // 200 colonists saved and loaded during lovin', 60 couples, 10 groups of four and one of 40, with Harmony loaded: this
    // mod then saves its jobs as the game's own Wait jobs and puts them back. Saving must leave the lovin' running, and
    // after loading every colonist must be in the same lovin' job with the same partners and get its lovin' memory when it
    // ends. The large group is saved after it has ended, with some of its members still waiting to finish: they must finish
    // after loading, a few at a time, and nobody twice. `-srltest=large-save`.
    public class SRLLargeSaveTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string SaveName = "srltest-large-save";
        private const int Couples = 60, LargeGroup = 40;
        // The first colonist in the large group, who starts it.
        private const int LargeStarter = SRLLargeColony.Count - LargeGroup;

        private enum Stage { Start, ToBed, Running, Finishing, Save, Load, Loaded, Ending }

        // Static, as loading the saved game makes the component anew.
        private static Stage stage = Stage.Start;
        private static int stageTick, quitFrame, tests, failed;
        private static bool finished;
        private static SRLLogCounter log;
        private static SRLLargeColony colony;
        private static Game gameBefore;
        private static readonly Dictionary<int, string> before = new Dictionary<int, string>();
        private static readonly HashSet<int> largeGroup = new HashSet<int>();
        private static int starterId, finishedBefore;
        private static readonly Stopwatch loading = new Stopwatch();
        private static Action checkQueues;

        private readonly bool active;

        public SRLLargeSaveTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string s) && s == "large-save" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;

        private static void Outcome(string test, bool pass, string detail)
        {
            tests++;
            if (!pass) failed++;
            Log.Message(P + "TEST " + test + " " + (pass ? "PASS" : "FAIL") + ": " + detail);
        }

        private static void Next(Stage s)
        {
            stage = s;
            stageTick = Now;
        }

        private static List<Pawn> Colonists() => Find.CurrentMap.mapPawns.FreeColonistsSpawned.Where(p => before.ContainsKey(p.thingIDNumber)).ToList();

        // A colonist's lovin' job and its partners, by ID, to compare across the load.
        private static string JobOf(Pawn p) => p.CurJobDef?.defName + " with " + string.Join("/", SRLTestColony.CurrentPartners(p).Select(x => x.thingIDNumber).OrderBy(x => x));

        // Which colonists aren't in the lovin' they were in before saving.
        private static List<string> Changed(ICollection<int> except = null) => Colonists().Where(p => except?.Contains(p.thingIDNumber) != true && JobOf(p) != before[p.thingIDNumber])
            .Select(p => p.LabelShort + " was in " + before[p.thingIDNumber] + ", now " + JobOf(p)).ToList();

        private static string Few(List<string> all) => all.Count == 0 ? "none" : all.Count + " (" + string.Join(" | ", all.Take(4)) + ")";

        // The starter fixes the membership lists before giving its own outcome. Inspect them then, while
        // all the partners still have their jobs. A job that ends can return its lists to the game.
        private static void WatchQueues(Pawn starter)
        {
            var expected = new List<LocalTargetInfo> { starter };
            expected.AddRange(starter.CurJob.targetQueueA);
            Pawn[] members = colony.pawns.Skip(LargeStarter + 1).ToArray();
            var original = members.Select(p => p.CurJob.targetQueueA).ToArray();
            if (expected.Count != LargeGroup || !largeGroup.SetEquals(expected.Select(t => t.Pawn.thingIDNumber))
                || original.Distinct().Count() != members.Length || original.Any(q => q == null || !q.SequenceEqual(expected)))
                throw new InvalidOperationException("The large group's partners didn't start with independent lists of the whole group in order.");

            // Two stale lists of the right length. One has the wrong order, the other a duplicate.
            // Job.Clone shares the list, so editing a stale list in place would also change the clone.
            (original[0][1], original[0][2]) = (original[0][2], original[0][1]);
            original[1][1] = original[1][2];
            Job[] clones = members.Take(2).Select(p => p.CurJob.Clone()).ToArray();
            var snapshots = clones.Select(job => job.targetQueueA.ToArray()).ToArray();
            checkQueues = () =>
            {
                var final = members.Select(p => p.CurJob?.targetQueueA).ToArray();
                int kept = Enumerable.Range(2, members.Length - 2).Count(i => ReferenceEquals(original[i], final[i]));
                Outcome("unchanged-lists", kept == members.Length - 2, $"kept {kept} of {members.Length - 2} matching partner lists");
                int correct = final.Count(q => q != null && q.SequenceEqual(expected));
                int distinct = final.Distinct().Count();
                Outcome("final-lists", correct == members.Length && distinct == members.Length,
                    $"{correct} of {members.Length} lists have the final group in order, {distinct} distinct lists");
                bool preserved = Enumerable.Range(0, clones.Length).All(i => original[i].SequenceEqual(snapshots[i])
                    && clones[i].targetQueueA.SequenceEqual(snapshots[i]));
                Outcome("clones-preserved", preserved, "both original lists and the cloned jobs unchanged: " + preserved);
            };
            SRLTestColony.ModType("SameRoomLovinAPI").GetMethod("AddLovinFinished").Invoke(null, new object[]
            {
                "srltest.harness", new Action<Pawn, IReadOnlyList<Pawn>>(static (pawn, _) =>
                {
                    if (pawn.thingIDNumber != starterId || checkQueues == null) return;
                    checkQueues();
                    checkQueues = null;
                })
            });
        }

        public override void GameComponentUpdate()
        {
            if (!active) return;
            if (finished)
            {
                if (++quitFrame == 30) Root.Shutdown();
                return;
            }
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent) return;
            try
            {
                switch (stage)
                {
                    case Stage.Start:
                        log = new SRLLogCounter();
                        SRLTestColony.StopRandomEvents();
                        colony = new SRLLargeColony();
                        Next(Stage.ToBed);
                        break;
                    case Stage.Save:
                        Save();
                        return;
                    case Stage.Load:
                        if (Current.Game == gameBefore) return;
                        loading.Stop();
                        Next(Stage.Loaded);
                        // A tick or two has passed, so the large group's members are finishing again: they have a check of their own.
                        List<string> changed = Changed(largeGroup);
                        Outcome("same-lovin-after-loading", Colonists().Count == SRLLargeColony.Count && changed.Count == 0,
                            Colonists().Count + " colonists, loaded in " + (loading.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s; in other lovin' than when saved: " + Few(changed));
                        break;
                }
                SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        private static void Step()
        {
            int elapsed = Now - stageTick;
            switch (stage)
            {
                case Stage.ToBed:
                    if (elapsed < 60 || (colony.NotInBed > 0 && elapsed < 900)) return;
                    if (colony.NotInBed > 0) Finish(colony.NotInBed + " colonists aren't in bed");
                    else
                    {
                        StartLovin();
                        Next(Stage.Running);
                    }
                    return;
                case Stage.Running:
                    // Lovin' lasts at least 250 ticks.
                    if (elapsed < 100) return;
                    int pairs = colony.pawns.Count(p => p.CurJobDef?.defName == "SRL_Lovin_Standard"), starters = colony.pawns.Count(p => p.CurJobDef?.defName == "SRL_Lovin_Group_Primary"),
                        joined = colony.pawns.Count(p => p.CurJobDef?.defName == "SRL_Lovin_Group_Secondary");
                    int groups = (LargeStarter - 2 * Couples) / 4;
                    Outcome("everyone-in-lovin", pairs == 2 * Couples && starters == groups + 1 && joined == 3 * groups + LargeGroup - 1, pairs + " colonists in lovin' as couples, " + starters + " groups with " + joined + " partners");
                    WatchQueues(colony.pawns[LargeStarter]);
                    SRLTestColony.EndSoon(colony.pawns[LargeStarter]);
                    Next(Stage.Finishing);
                    return;
                case Stage.Finishing:
                    finishedBefore = SRLTestColony.Outcomes().Count(o => largeGroup.Contains(o.pawn));
                    if (finishedBefore < 10 && elapsed < 100) return;
                    if (checkQueues != null) { Finish("The starter's callback didn't check the partner lists."); return; }
                    foreach (Pawn p in colony.pawns) before[p.thingIDNumber] = JobOf(p);
                    Next(Stage.Save);
                    SRLTestSpeed.Hold();
                    return;
                case Stage.Loaded:
                    // A few ticks on, every job still runs: a job that loaded wrong ends at its first tick.
                    if (elapsed < 5) return;
                    List<string> changed = Changed(largeGroup);
                    Outcome("lovin-goes-on-after-loading", changed.Count == 0, "in other lovin' than when saved, 5 ticks after loading: " + Few(changed));
                    Next(Stage.Ending);
                    return;
                case Stage.Ending:
                    List<Pawn> all = Colonists();
                    SRLTestColony.HoldCooldown(all.Where(p => !SRLTestColony.InLovin(p)), true);
                    int busy = all.Count(SRLTestColony.InLovin);
                    if (busy > 0 && elapsed < 6000) return;
                    int without = all.Count(p => SRLTestColony.Memories(p) == 0), held = SRLTestColony.PawnReservations(Find.CurrentMap).Count;
                    Outcome("lovin-ends-with-its-outcome", busy == 0 && without == 0 && held == 0,
                        busy + " colonists still in lovin' after " + elapsed + " ticks, " + without + " without a lovin' memory, " + held + " reservations left on pawns");
                    string wrong = SRLTestColony.FinishedWrong(all.Where(p => largeGroup.Contains(p.thingIDNumber)).ToList(), all.First(p => p.thingIDNumber == starterId));
                    Outcome("large-group-finishes-after-loading", finishedBefore >= 10 && finishedBefore < LargeGroup && wrong == null,
                        finishedBefore + " of " + LargeGroup + " members had finished when saved; " + (wrong ?? "the rest finished after loading, each once, with everyone else"));
                    Outcome("no-errors", log.ErrorCount == 0, log.FirstErrors);
                    Finish("all stages ran");
                    return;
            }
        }

        private static void StartLovin()
        {
            List<Pawn> starters = new List<Pawn>();
            for (int i = 0; i < 2 * Couples; i += 2)
            {
                colony.Pair(colony.pawns[i], colony.pawns[i + 1]);
                starters.Add(colony.pawns[i]);
            }
            for (int i = 2 * Couples; i < LargeStarter; i += 4)
            {
                for (int k = 1; k < 4; k++) colony.Pair(colony.pawns[i], colony.pawns[i + k]);
                starters.Add(colony.pawns[i]);
            }
            for (int i = LargeStarter + 1; i < SRLLargeColony.Count; i++) colony.Pair(colony.pawns[LargeStarter], colony.pawns[i]);
            starters.Add(colony.pawns[LargeStarter]);
            starterId = colony.pawns[LargeStarter].thingIDNumber;
            largeGroup.UnionWith(colony.pawns.Skip(LargeStarter).Select(p => p.thingIDNumber));
            SRLTestColony.Outcomes().Clear();
            SRLTestColony.HoldCooldown(colony.pawns, false);
            SRLTestColony.Set("groupChance", 100);
            Func<Pawn, Job> give = SRLTestColony.JobGiver();
            foreach (Pawn p in starters) p.jobs.StartJob(give(p), JobCondition.InterruptForced);
            SRLTestColony.Set("groupChance", 0);
        }

        private static void Save()
        {
            Stopwatch clock = Stopwatch.StartNew();
            GameDataSaveLoader.SaveGame(SaveName);
            clock.Stop();
            List<string> changed = Changed();
            Outcome("saving-leaves-lovin-running", changed.Count == 0, "saved in " + (clock.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s, "
                + (new System.IO.FileInfo(GenFilePaths.FilePathForSavedGame(SaveName)).Length / 1048576.0).ToString("0.0") + " MB; in other lovin' than before saving: " + Few(changed));
            gameBefore = Current.Game;
            colony = null;
            stage = Stage.Load;
            loading.Restart();
            GameDataSaveLoader.LoadGame(SaveName);
        }

        private static void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            Log.Message(P + "RESULT " + (failed > 0 || reason != "all stages ran" ? "FAIL" : "PASS") + " scenario=large-save tests=" + tests + " failed=" + failed + " : " + reason);
        }
    }
}
