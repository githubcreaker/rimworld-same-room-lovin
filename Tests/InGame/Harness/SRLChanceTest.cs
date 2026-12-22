using System;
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
    // The hourly lovin' chance and the pair partner it leads to. A pawn in a bedroom with two lovers, b and c, in beds of
    // their own. A stand-in patch on vanilla's GetLovinMtbHours, as a mod changing vanilla's lovin' chance would make,
    // gives the pawn a mean of 10 hours between lovin' with b and 30 with c: vanilla's own differ by tens of times or
    // barely, with the pawns' ages, looks and opinions. The hourly roll uses the chances of the lovers who can have lovin'
    // now, averaged: with one lover on cooldown, the other's, whichever the room search finds first; with both free, the
    // average of the two (15 hours); with neither, no roll. The job giver picks the pair's partner in proportion to each
    // one's chance, b three times as often as c, counted over 2,000 calls. With diagnostic logging on, the room check
    // names the lovers who can't start lovin' now and why, and is logged again when who they are changes, not when only
    // the time left on a cooldown does. Then with means of half an hour and 2 hours: the game's hourly roll comes up
    // every time for a mean under an hour, so each lover's chance counts up to 1, and the pawn's is 75% (a mean of 1.33
    // hours), with b picked twice as often as c. Diagnostic logging is otherwise off. Needs Harmony. `-srltest=chance`.
    public class SRLChanceTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ", D = "[Same Room Lovin'] ";
        private const int ChoiceCalls = 2000;
        private const float HoursWithB = 10f, HoursWithC = 30f, ShortHoursWithB = 0.5f, ShortHoursWithC = 2f;

        private enum Stage { Start, Wait, Done }

        private Stage stage = Stage.Start;
        private int stageTick, quitFrame, runErrorBaseline;
        private bool anyFail, quitRequested, finished;
        private readonly List<string> outcomes = new List<string>();
        // Read by the stand-in patch.
        private static Pawn a, b, c;
        private static float hoursWithB = HoursWithB, hoursWithC = HoursWithC;
        private Func<Pawn, float> mtbHours;
        private Func<Pawn, Job> tryGiveJob;

        private readonly bool active;

        public SRLChanceTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "chance" && !SRLTestPrereq.Skipped;
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        private static FieldInfo Setting(string name) => ModType("SameRoomLovin.SRL_Settings").GetField(name, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("setting not found: " + name);

        private static int Now => Find.TickManager.TicksGame;

        private static int ErrorCount() => Log.Messages.Count(m => m.type == LogMessageType.Error);

        // The stand-in patch: the pawn's intervals with b and c, either way round, where vanilla gives a chance at all.
        public static void MtbPostfix(Pawn pawn, Pawn partner, ref float __result)
        {
            if (__result <= 0f || a == null) return;
            Pawn other = pawn == a ? partner : partner == a ? pawn : null;
            if (other != null && other == b) __result = hoursWithB;
            else if (other != null && other == c) __result = hoursWithC;
        }

        private static string H(float hours) => hours.ToString("0.00", CultureInfo.InvariantCulture) + " h";

        // Within a hundredth of a percent: the mod adds the chances up in the room search's order.
        private static bool Close(float x, float y) => Math.Abs(x - y) <= 0.0001f * Math.Max(1f, Math.Abs(y));

        // Whether a room check line ends with the chance given, as the mod rounds it to one decimal: within 0.05 h, as
        // the mod's sum and this test's can round either side of a boundary.
        private static bool EndsWithChance(string line, string text, float hours)
        {
            int start = line.LastIndexOf(text, StringComparison.Ordinal);
            if (start < 0 || !line.EndsWith(" h.", StringComparison.Ordinal)) return false;
            string number = line.Substring(start + text.Length, line.Length - " h.".Length - start - text.Length);
            return float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out float logged) && Math.Abs(logged - hours) <= 0.051f;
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
            if (!active || finished || stage != Stage.Wait) return;
            try
            {
                int t = Now - stageTick;
                Pawn[] pawns = { a, b, c };
                if (t < 30 || (!pawns.All(p => p.CurrentBed() != null) && t < 900)) return;
                List<Pawn> notInBed = pawns.Where(p => p.CurrentBed() == null).ToList();
                if (notInBed.Count > 0) { Finish("pawns didn't lie down: " + string.Join(", ", notInBed.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                if (!CheckAll()) return;
                int runErrors = ErrorCount() - runErrorBaseline;
                Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the run");
                Finish("all stages ran");
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        // ---------- setup ----------

        private void Start()
        {
            Map map = Find.CurrentMap;
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();
            if ((bool)Setting("diagnosticLogging").GetValue(null)) { Finish("diagnostic logging is on; this scenario turns it on only for its log checks"); return; }

            new Harmony("srltest.chance").Patch(AccessTools.Method(typeof(LovePartnerRelationUtility), "GetLovinMtbHours", new[] { typeof(Pawn), typeof(Pawn) }),
                postfix: new HarmonyMethod(typeof(SRLChanceTestComponent), nameof(MtbPostfix)));
            object node = Activator.CreateInstance(ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour"));
            mtbHours = (Func<Pawn, float>)Delegate.CreateDelegate(typeof(Func<Pawn, float>), node, node.GetType().GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance));
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            tryGiveJob = (Func<Pawn, Job>)Delegate.CreateDelegate(typeof(Func<Pawn, Job>), giver, giver.GetType().GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance));

            // A bedroom with three single beds side by side.
            CellRect rect = FindRect(map, 9, 6);
            BuildRoom(map, rect);
            List<Building_Bed> beds = Enumerable.Range(0, 3).Select(i => SpawnBed(map, new IntVec3(rect.minX + 1 + i * 3, 0, rect.minZ + 1))).ToList();
            a = MakePawn(map, beds[0].Position, Gender.Male);
            b = MakePawn(map, beds[1].Position, Gender.Female);
            c = MakePawn(map, beds[2].Position, Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Lover, b);
            a.relations.AddDirectRelation(PawnRelationDefOf.Lover, c);
            List<Pawn> pawns = new List<Pawn> { a, b, c };
            SRLTestIdeo.ClearBedSharingBans(pawns);
            // Held on lovin' cooldown, so none starts lovin' on its own before the checks.
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Now + 1000000;
            for (int i = 0; i < pawns.Count; i++) pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++) pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
            Log.Message(P + "bedroom: " + a.LabelShort + " with lovers " + b.LabelShort + " and " + c.LabelShort + ", each in a bed of their own");
            NextStage(Stage.Wait);
        }

        private static CellRect FindRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 75f, useCenter: true))
            {
                CellRect r = new CellRect(c.x + 6, c.z + 6, w, h);
                if (!r.InBounds(map)) continue;
                bool ok = true;
                foreach (IntVec3 cell in r)
                {
                    TerrainDef t = cell.GetTerrain(map);
                    if (t == null || t.IsWater || t.passability != Traversability.Standable || cell.GetFirstPawn(map) != null || cell.GetEdifice(map) != null || cell.GetThingList(map).Any(x => !x.def.destroyable)) { ok = false; break; }
                }
                if (ok) return r;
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

        private static void Cooldown(Pawn p, bool on) => p.mindState.canLovinTick = on ? Now + 1000000 : -1;

        // ---------- checks ----------

        // All in one tick, so nothing about the pawns changes between the checks. False when the setup failed, which
        // finishes the run.
        private bool CheckAll()
        {
            Cooldown(a, false);
            float mB = LovePartnerRelationUtility.GetLovinMtbHours(a, b), mC = LovePartnerRelationUtility.GetLovinMtbHours(a, c);
            List<Pawn> found = (ModType("SameRoomLovin.SRL_LovePartnerRelationUtility").GetMethod("GetPartnersInMyRoom", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { a }) as Dictionary<Pawn, Building_Bed>)?.Keys.ToList() ?? new List<Pawn>();
            string setup = "intervals, with the stand-in patch: with " + b.LabelShort + " " + H(mB) + ", with " + c.LabelShort + " " + H(mC) + "; the room search finds ["
                           + string.Join(", ", found.Select(p => p.LabelShort)) + "]";
            Log.Message(P + setup);
            if (mB != HoursWithB || mC != HoursWithC || found.Count != 2 || !found.Contains(b) || !found.Contains(c))
            {
                Finish("test setup: " + setup + " (expected both found, with the stand-in patch's " + H(HoursWithB) + " and " + H(HoursWithC) + ")");
                return false;
            }
            float average = 2f / (1f / mB + 1f / mC);

            // One lover on cooldown, each in turn: the chance is the other's, whichever of them the room search finds
            // first.
            Cooldown(b, true);
            Cooldown(c, false);
            float withC = mtbHours(a);
            Cooldown(b, false);
            Cooldown(c, true);
            float withB = mtbHours(a);
            Outcome("lover-on-cooldown-left-out", Close(withC, mC) && Close(withB, mB),
                "with " + b.LabelShort + " on cooldown " + H(withC) + " (expected " + H(mC) + ", " + c.LabelShort + "'s); with " + c.LabelShort + " on cooldown "
                + H(withB) + " (expected " + H(mB) + ", " + b.LabelShort + "'s); " + found[0].LabelShort + " is found first");

            // Both free: the average of their chances.
            Cooldown(c, false);
            float withBoth = mtbHours(a);
            Outcome("chance-averages-free-lovers", Close(withBoth, average),
                "both free: " + H(withBoth) + " (expected " + H(average) + ", the interval of the average of their chances; the first found, " + found[0].LabelShort + ", alone gives "
                + H(found[0] == b ? mB : mC) + ")");

            // Neither free: no roll.
            Cooldown(b, true);
            Cooldown(c, true);
            float withNeither = mtbHours(a);
            Outcome("no-roll-without-free-lovers", withNeither < 0f, "both on cooldown: " + withNeither + " (expected -1, no roll)");

            CheckChoice("partner-weighted-by-chance", mB, mC);
            CheckRoomCheckLog(mC, average);

            // Means under an hour: each lover's chance counts up to 1, as the game's roll comes up every time.
            hoursWithB = ShortHoursWithB;
            hoursWithC = ShortHoursWithC;
            try
            {
                Cooldown(b, false);
                Cooldown(c, false);
                float shortB = LovePartnerRelationUtility.GetLovinMtbHours(a, b), shortC = LovePartnerRelationUtility.GetLovinMtbHours(a, c);
                float capped = 2f / (Math.Min(1f, 1f / shortB) + Math.Min(1f, 1f / shortC)), uncapped = 2f / (1f / shortB + 1f / shortC);
                float withShort = mtbHours(a);
                Outcome("chance-capped-per-lover", Close(withShort, capped),
                    "means of " + H(shortB) + " with " + b.LabelShort + " and " + H(shortC) + " with " + c.LabelShort + ", both free: " + H(withShort) + " (expected " + H(capped)
                    + ", a chance of " + (1f / capped).ToString("0%", CultureInfo.InvariantCulture) + " an hour; without the ceiling of 1 per lover " + H(uncapped) + ")");
                CheckChoice("partner-capped-weights", shortB, shortC);
            }
            finally
            {
                hoursWithB = HoursWithB;
                hoursWithC = HoursWithC;
            }

            foreach (Pawn p in new[] { a, b, c }) Cooldown(p, true);
            return true;
        }

        // Both free, group lovin' never rolled: the job giver's pair partner, over many calls, in proportion to each
        // one's chance (up to 1 each), within four standard deviations; equal odds would give each half, and always picking
        // the likelier lover all of them to that one.
        private void CheckChoice(string name, float mB, float mC)
        {
            FieldInfo groupChance = Setting("groupChance");
            object oldChance = groupChance.GetValue(null);
            int withB = 0, withC = 0;
            List<string> other = new List<string>();
            Cooldown(b, false);
            Cooldown(c, false);
            try
            {
                groupChance.SetValue(null, 0);
                for (int i = 0; i < ChoiceCalls; i++)
                {
                    Job job = tryGiveJob(a);
                    if (job?.def.defName == "SRL_Lovin_Standard" && job.targetA.Pawn == b) withB++;
                    else if (job?.def.defName == "SRL_Lovin_Standard" && job.targetA.Pawn == c) withC++;
                    else if (other.Count < 5) other.Add(job == null ? "no job" : job.def.defName + " with " + job.targetA.Pawn?.LabelShort);
                }
            }
            finally { groupChance.SetValue(null, oldChance); }
            double chanceB = Math.Min(1.0, 1.0 / mB), chanceC = Math.Min(1.0, 1.0 / mC);
            double expected = chanceB / (chanceB + chanceC);
            double share = (double)withB / ChoiceCalls;
            double margin = 4 * Math.Sqrt(expected * (1 - expected) / ChoiceCalls);
            Outcome(name, withB + withC == ChoiceCalls && Math.Abs(share - expected) <= margin,
                ChoiceCalls + " calls: " + b.LabelShort + " " + withB + "x, " + c.LabelShort + " " + withC + "x, other " + (ChoiceCalls - withB - withC) + "x"
                + (other.Count > 0 ? " (" + string.Join(", ", other) + ")" : "") + "; " + b.LabelShort + "'s share " + share.ToString("0.000", CultureInfo.InvariantCulture) + " (expected "
                + expected.ToString("0.000", CultureInfo.InvariantCulture) + " ± " + margin.ToString("0.000", CultureInfo.InvariantCulture) + ", from their chances)");
        }

        // With diagnostic logging on, the room check: who can't start lovin' now and why, with the chance of the others;
        // not logged again when only the time left on the cooldown changes; logged again when who changes.
        private void CheckRoomCheckLog(float mC, float average)
        {
            FieldInfo diagnostics = Setting("diagnosticLogging");
            string prefix = "Room check: " + a.LabelShort + " lies in ";
            string cooldown = " (they are on lovin' cooldown for another ";
            List<string> steps = new List<string>();
            bool ok = true;
            void Step(string what, Func<string, bool> expected, bool expectLogged)
            {
                SRLLogMark mark = new SRLLogMark();
                mtbHours(a);
                int lines = mark.Count(m => m.text.StartsWith(D + prefix, StringComparison.Ordinal));
                string last = mark.Last(D, prefix);
                bool right = expectLogged ? lines == 1 && expected(last) : lines == 0;
                ok &= right;
                steps.Add(what + ": " + (lines == 0 ? "not logged" : lines + " line(s), " + last) + (right ? "" : " WRONG"));
            }
            diagnostics.SetValue(null, true);
            try
            {
                Cooldown(b, true);
                Cooldown(c, false);
                Step(b.LabelShort + " on cooldown", l => l.Contains(". Can't start lovin' now: " + b.LabelShort + cooldown)
                    && EndsWithChance(l, ". Chance to start with the others: on average once every ", mC), true);
                b.mindState.canLovinTick += 5000;
                Step("only the time left changed", null, false);
                Cooldown(c, true);
                Step("both on cooldown", l => l.Contains(". None of them can start lovin' now: ") && l.Contains(b.LabelShort + cooldown) && l.Contains(c.LabelShort + cooldown)
                    && !l.Contains("Chance to start"), true);
                Cooldown(b, false);
                Cooldown(c, false);
                Step("both free", l => !l.Contains("start lovin' now") && EndsWithChance(l, ". Chance to start: on average once every ", average), true);
            }
            finally { diagnostics.SetValue(null, false); }
            Outcome("room-check-names-lovers-not-free", ok, string.Join(" || ", steps));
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=chance tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
