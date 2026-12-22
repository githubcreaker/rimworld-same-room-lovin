using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // A large colony: a 60-bed barracks holding 30 lover couples in random beds, and 10 couples' bedrooms. Times the
    // hourly check's room search (MtbHours) and the job giver for every pawn in the barracks, off and on lovin' cooldown,
    // with the memory each call allocates, against generous bounds: a change that makes them many times slower fails,
    // noise doesn't. A pawn on cooldown skips the search unless diagnostic logging is on. Diagnostic logging is off, as
    // players have it. Runs on the base game. `-srltest=scale`.
    public class SRLScaleTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const int BedsPerRow = 15, Rows = 4, Couples = 10, Passes = 20;
        // Microseconds per call, at the best of the passes.
        private const double MaxSearchMicros = 1000, MaxCooldownMicros = 20, MaxGiverMicros = 2000;

        private enum Stage { Start, Wait, WarmUp, Measure, Done }

        private Stage stage = Stage.Start;
        private int stageTick, quitFrame, runErrorBaseline;
        private bool anyFail, quitRequested, finished;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<CellRect> usedRects = new List<CellRect>();
        private readonly List<Pawn> barracks = new List<Pawn>(), couples = new List<Pawn>();
        private readonly Dictionary<Pawn, Pawn> loverOf = new Dictionary<Pawn, Pawn>();
        private readonly Stopwatch sinceWarmUp = new Stopwatch();
        private Func<Pawn, float> mtbHours;
        private Func<Pawn, Job> tryGiveJob;

        private readonly bool active;

        public SRLScaleTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "scale" && !SRLTestPrereq.Skipped;
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        private static FieldInfo Setting(string name) => ModType("SameRoomLovin.SRL_Settings").GetField(name, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("setting not found: " + name);

        private static int Now => Find.TickManager.TicksGame;

        private static int ErrorCount() => Log.Messages.Count(m => m.type == LogMessageType.Error);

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
                SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        // ---------- setup ----------

        private void Start()
        {
            Map map = Find.CurrentMap;
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();
            bool diagOn = (bool)Setting("diagnosticLogging").GetValue(null);
            if (diagOn) { Finish("diagnostic logging is on; this scenario times the mod as players run it"); return; }

            object node = Activator.CreateInstance(ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour"));
            mtbHours = (Func<Pawn, float>)Delegate.CreateDelegate(typeof(Func<Pawn, float>), node, node.GetType().GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance));
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            tryGiveJob = (Func<Pawn, Job>)Delegate.CreateDelegate(typeof(Func<Pawn, Job>), giver, giver.GetType().GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance));

            // The barracks: rows of beds with a walkway between them, every bed taken, lovers in random beds.
            CellRect rect = FindRect(map, BedsPerRow * 2 + 3, Rows * 3 + 3);
            BuildRoom(map, rect);
            List<Building_Bed> beds = new List<Building_Bed>();
            for (int row = 0; row < Rows; row++)
                for (int i = 0; i < BedsPerRow; i++)
                    beds.Add(SpawnBed(map, new IntVec3(rect.minX + 1 + i * 2, 0, rect.minZ + 1 + row * 3)));
            List<Building_Bed> shuffled = beds.InRandomOrder().ToList();
            for (int i = 0; i < beds.Count; i += 2)
            {
                Pawn a = MakePawn(map, shuffled[i].Position, Gender.Male), b = MakePawn(map, shuffled[i + 1].Position, Gender.Female);
                a.relations.AddDirectRelation(PawnRelationDefOf.Lover, b);
                loverOf[a] = b;
                loverOf[b] = a;
                barracks.Add(a);
                barracks.Add(b);
            }
            // The couples' bedrooms.
            List<Building_Bed> coupleBeds = new List<Building_Bed>();
            for (int k = 0; k < Couples; k++)
            {
                CellRect r = FindRect(map, 7, 6);
                BuildRoom(map, r);
                Building_Bed b1 = SpawnBed(map, new IntVec3(r.minX + 1, 0, r.minZ + 1)), b2 = SpawnBed(map, new IntVec3(r.minX + 3, 0, r.minZ + 1));
                Pawn a = MakePawn(map, b1.Position, Gender.Male), b = MakePawn(map, b2.Position, Gender.Female);
                a.relations.AddDirectRelation(PawnRelationDefOf.Lover, b);
                loverOf[a] = b;
                loverOf[b] = a;
                couples.Add(a);
                couples.Add(b);
                coupleBeds.Add(b1);
                coupleBeds.Add(b2);
            }
            List<Pawn> all = barracks.Concat(couples).ToList();
            SRLTestIdeo.ClearBedSharingBans(all);
            LieDown(all, shuffled.Concat(coupleBeds).ToList());
            Log.Message(P + "colony: " + Find.CurrentMap.mapPawns.FreeColonistsSpawnedCount + " colonists; a barracks of " + beds.Count + " beds and " + Couples + " couples' bedrooms");
            NextStage(Stage.Wait);
        }

        private CellRect FindRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 75f, useCenter: true))
            {
                CellRect r = new CellRect(c.x + 6, c.z + 6, w, h);
                if (!r.InBounds(map) || usedRects.Any(u => u.Overlaps(r))) continue;
                bool ok = true;
                foreach (IntVec3 cell in r)
                {
                    TerrainDef t = cell.GetTerrain(map);
                    if (t == null || t.IsWater || t.passability != Traversability.Standable || cell.GetFirstPawn(map) != null || cell.GetEdifice(map) != null || cell.GetThingList(map).Any(x => !x.def.destroyable)) { ok = false; break; }
                }
                if (!ok) continue;
                usedRects.Add(r.ExpandedBy(2));
                return r;
            }
            throw new Exception("no clear land for a " + w + "x" + h + " room");
        }

        private static void BuildRoom(Map map, CellRect rect)
        {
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
        }

        private static Building_Bed SpawnBed(Map map, IntVec3 at)
        {
            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
            bed.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(bed, at, map, Rot4.North, WipeMode.Vanish);
            return bed;
        }

        private static Pawn MakePawn(Map map, IntVec3 at, Gender gender)
        {
            PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            return p;
        }

        // Holds the pawns on lovin' cooldown, so none starts lovin' on its own before the timing.
        private static void LieDown(IList<Pawn> pawns, IList<Building_Bed> beds)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Now + 1000000;
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
        }

        private static void SetCooldown(IEnumerable<Pawn> pawns, bool on)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = on ? Now + 1000000 : -1;
        }

        // ---------- timing ----------

        private void Step()
        {
            int t = Now - stageTick;
            List<Pawn> all = barracks.Concat(couples).ToList();
            switch (stage)
            {
                case Stage.Wait:
                    if (t < 30 || (!all.All(p => p.CurrentBed() != null) && t < 900)) return;
                    {
                        List<Pawn> notInBed = all.Where(p => p.CurrentBed() == null).ToList();
                        if (notInBed.Count > 0) { Finish(notInBed.Count + " pawns didn't lie down: " + string.Join(", ", notInBed.Take(5).Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                    }
                    NextStage(Stage.WarmUp);
                    return;

                case Stage.WarmUp:
                    // Each path runs many times before the timing, and the timing waits a second, so the runtime has
                    // compiled them fully: the first calls run slower code.
                    if (!sinceWarmUp.IsRunning)
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            SetCooldown(all, false);
                            foreach (Pawn p in all) { mtbHours(p); tryGiveJob(p); }
                            SetCooldown(all, true);
                            foreach (Pawn p in all) mtbHours(p);
                        }
                        sinceWarmUp.Start();
                        return;
                    }
                    if (sinceWarmUp.ElapsedMilliseconds < 1000) return;
                    NextStage(Stage.Measure);
                    return;

                case Stage.Measure:
                    MeasureAll();
                    int runErrors = ErrorCount() - runErrorBaseline;
                    Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
                    Finish("all stages ran");
                    return;
            }
        }

        private void MeasureAll()
        {
            Pawn sample = barracks[0];
            Action<Pawn> search = p => mtbHours(p), give = p => tryGiveJob(p);
            FieldInfo groupChance = Setting("groupChance"), diagnostics = Setting("diagnosticLogging");

            // Each pawn's search finds its lover, and only its lover, and the hourly roll uses vanilla's interval for them.
            SetCooldown(barracks, false);
            List<string> wrong = new List<string>();
            foreach (Pawn p in barracks)
            {
                List<Pawn> found = (ModType("SameRoomLovin.SRL_LovePartnerRelationUtility").GetMethod("GetPartnersInMyRoom", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { p }) as IDictionary)?.Keys.Cast<Pawn>().ToList() ?? new List<Pawn>();
                float vanilla = LovePartnerRelationUtility.GetLovinMtbHours(p, loverOf[p]), ours = mtbHours(p);
                if (found.Count != 1 || found[0] != loverOf[p] || Math.Abs(ours - vanilla) > 0.001f)
                    wrong.Add(p.LabelShort + " found [" + string.Join(", ", found.Select(x => x.LabelShort)) + "], interval " + ours.ToString("0.0") + " h vs vanilla's " + vanilla.ToString("0.0") + " h");
            }
            Outcome("barracks-finds-each-lover", wrong.Count == 0,
                barracks.Count + " pawns in a " + barracks.Count + "-bed barracks, each with one lover in a random bed: " + (wrong.Count == 0 ? "each found its lover with vanilla's interval" : string.Join("; ", wrong.Take(5))));

            // The hourly search, off cooldown: the whole room is searched.
            string offText = Measure(barracks, search, out double offMicros, out double offBytes);
            Outcome("search-time", offMicros < MaxSearchMicros,
                "the hourly room search in the barracks: " + offText + "; for all " + barracks.Count + " pawns, " + (offMicros * barracks.Count / 1000).ToString("0.00")
                + " ms per game hour (bound " + MaxSearchMicros + " µs per call)");
            SetCooldown(couples, false);
            string coupleText = Measure(couples, search, out _, out _);
            Log.Message(P + "for comparison, in a couple's bedroom: " + coupleText);

            // On cooldown, the search is skipped: much faster, and nothing allocated.
            SetCooldown(barracks, true);
            List<Pawn> rolled = barracks.Where(p => mtbHours(p) >= 0f).ToList();
            string onText = Measure(barracks, search, out double onMicros, out double onBytes);
            Outcome("cooldown-skips-search", rolled.Count == 0 && onMicros < MaxCooldownMicros && onBytes == 0,
                "on cooldown: " + onText + " (bound " + MaxCooldownMicros + " µs, nothing allocated); " + (rolled.Count == 0 ? "no pawn got a roll" : rolled.Count + " pawns still got a roll")
                + "; off cooldown it took " + (offMicros / Math.Max(onMicros, 0.001)).ToString("0") + " times as long and allocated " + offBytes.ToString("0") + " bytes per call");

            // With diagnostic logging on, the search still runs on cooldown, so the room check is logged as before. The
            // sample's lover is let off cooldown: the chance counts only lovers who can have lovin' now.
            diagnostics.SetValue(null, true);
            float withLogging;
            SetCooldown(new[] { loverOf[sample] }, false);
            try { withLogging = mtbHours(sample); }
            finally
            {
                diagnostics.SetValue(null, false);
                SetCooldown(new[] { loverOf[sample] }, true);
            }
            Outcome("cooldown-search-with-logging", withLogging > 0f && Math.Abs(withLogging - LovePartnerRelationUtility.GetLovinMtbHours(sample, loverOf[sample])) < 0.001f,
                sample.LabelShort + " on cooldown, with diagnostic logging on and " + loverOf[sample].LabelShort + " off it: interval " + withLogging.ToString("0.0") + " h (expected vanilla's for "
                + loverOf[sample].LabelShort + ")");

            // The job giver, off cooldown, with group lovin' rolled and not.
            SetCooldown(barracks, false);
            object oldChance = groupChance.GetValue(null);
            try
            {
                // At each setting, before timing it: every pawn is offered the pair job with its lover (group lovin' with
                // only one partner who can join is lovin' as a pair), so the time is that of a giver that works.
                groupChance.SetValue(null, 0);
                List<string> wrongPair = WrongJobs();
                string pairText = Measure(barracks, give, out double pairMicros, out _);
                groupChance.SetValue(null, 100);
                List<string> wrongGroup = WrongJobs();
                string groupText = Measure(barracks, give, out double groupMicros, out _);
                Outcome("giver-time", wrongPair.Count == 0 && wrongGroup.Count == 0 && pairMicros < MaxGiverMicros && groupMicros < MaxGiverMicros,
                    "the job giver in the barracks, group lovin' not rolled: " + pairText + "; rolled: " + groupText + " (bound " + MaxGiverMicros + " µs); pawns not offered the pair job with their lover: "
                    + (wrongPair.Count + wrongGroup.Count == 0 ? "none" : "not rolled [" + string.Join(", ", wrongPair.Take(5)) + "], rolled [" + string.Join(", ", wrongGroup.Take(5)) + "]"));
            }
            finally { groupChance.SetValue(null, oldChance); }
            SetCooldown(barracks.Concat(couples), true);
        }

        // The barracks pawns the job giver doesn't offer the pair job with their lover, with what it offered.
        private List<string> WrongJobs()
        {
            List<string> wrong = new List<string>();
            foreach (Pawn p in barracks)
            {
                Job job = tryGiveJob(p);
                if (job?.def.defName != "SRL_Lovin_Standard" || job.targetA.Pawn != loverOf[p])
                    wrong.Add(p.LabelShort + ": " + (job == null ? "no job" : job.def.defName + " with " + job.targetA.Pawn?.LabelShort));
            }
            return wrong;
        }

        // Calls the function for each pawn, in passes; returns the best pass's time and memory per call, as text too.
        private static string Measure(List<Pawn> pawns, Action<Pawn> call, out double bestMicros, out double bytesPerCall)
        {
            foreach (Pawn p in pawns) call(p);
            double best = double.MaxValue, total = 0;
            long leastBytes = long.MaxValue;
            for (int pass = 0; pass < Passes; pass++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                foreach (Pawn p in pawns) call(p);
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                double micros = elapsed * 1e6 / Stopwatch.Frequency / pawns.Count;
                best = Math.Min(best, micros);
                total += micros;
                leastBytes = Math.Min(leastBytes, allocated);
            }
            bestMicros = best;
            bytesPerCall = (double)leastBytes / pawns.Count;
            return best.ToString("0.00") + " µs per call at best (mean " + (total / Passes).ToString("0.00") + " µs, " + Passes + " passes over " + pawns.Count + " pawns), "
                   + bytesPerCall.ToString("0") + " bytes allocated per call";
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=scale tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
