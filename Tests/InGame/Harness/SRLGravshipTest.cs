using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // A gravship takes off during lovin' and lands on a new map, by the game's own code for both, without the cutscenes.
    // At takeoff the game takes everything aboard off the map, the beds first, then the pawns one by one. A couple and a
    // group are aboard; two couples and another group are split between the ship and the ground; and one couple stays
    // behind, still in lovin' when its map is abandoned. No lovin' may go on with a pawn who has left, nothing may stay
    // reserved, and interrupted lovin' still counts, as in vanilla. After landing, everyone aboard can have lovin' again.
    // Needs Odyssey. `-srltest=gravship`.
    public class SRLGravshipTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";

        private enum Stage { Start, ToBed, Lovin, Takeoff, Away, Landing, ToBedAgain, LovinAgain }

        // Lovers, the first of whom starts the lovin'. `aboard` says which of them the ship takes.
        private sealed class Lovers
        {
            public string name;
            public bool[] aboard;
            public readonly List<Pawn> pawns = new List<Pawn>();
            public readonly List<Building_Bed> beds = new List<Building_Bed>();
            public IEnumerable<Pawn> Aboard => pawns.Where((p, i) => aboard[i]);
            public IEnumerable<Pawn> Behind => pawns.Where((p, i) => !aboard[i]);
        }

        private readonly bool active;
        private readonly List<Lovers> all = new List<Lovers>();
        private Stage stage = Stage.Start;
        private bool finished;
        private int stageTick, quitFrame, tests, failed;
        private SRLLogCounter log;
        private Func<Pawn, Job> give;
        private Building_GravEngine engine;
        private Gravship ship;
        private Map home;

        public SRLGravshipTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string s) && s == "gravship" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;
        private List<Pawn> Aboard => all.SelectMany(l => l.Aboard).ToList();
        private List<Pawn> Behind => all.SelectMany(l => l.Behind).ToList();
        private Lovers Named(string name) => all.First(l => l.name == name);

        private void Outcome(string test, bool pass, string detail)
        {
            tests++;
            if (!pass) failed++;
            Log.Message(P + "TEST " + test + " " + (pass ? "PASS" : "FAIL") + ": " + detail);
        }

        private void Next(Stage s)
        {
            stage = s;
            stageTick = Now;
        }

        private static string State(IEnumerable<Pawn> pawns) => string.Join(", ", pawns.Select(p => (p.Spawned ? "" : "off the map, ") + (p.CurJobDef?.defName ?? "no job")
            + (p.CurrentBed() == null ? "" : " in bed") + (SRLTestColony.Memories(p) > 0 ? " (lovin' memory)" : "")));

        private string States(Func<Lovers, IEnumerable<Pawn>> which) => string.Join("; ", all.Where(l => which(l).Any()).Select(l => l.name + ": " + State(which(l))));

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
                // Takeoff and landing happen between ticks, as in the game.
                if (stage == Stage.Start) Setup();
                else if (stage == Stage.Takeoff) TakeOff();
                else if (stage == Stage.Landing) Land();
                if (!finished) SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        // The ship: 25x13 cells of substructure around the engine, with a cabin for a couple, one for a group and beds on
        // the open deck. The beds on the ground are just beyond it.
        private void Setup()
        {
            log = new SRLLogCounter();
            SRLTestColony.StopRandomEvents();
            give = SRLTestColony.JobGiver();
            home = Find.CurrentMap;
            // Soil, as substructure can't be laid over a floor.
            CellRect field = SRLTestColony.ClearField(home, 33, 29, TerrainDefOf.Soil);
            IntVec3 center = field.CenterCell;
            CellRect hull = CellRect.CenteredOn(center, 25, 13);
            foreach (IntVec3 c in hull) home.terrainGrid.SetFoundation(c, TerrainDefOf.Substructure);
            engine = (Building_GravEngine)GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.GravEngine), center, home, WipeMode.Vanish);
            engine.SetFaction(Faction.OfPlayer);
            IntVec3 At(int x, int z) => center + new IntVec3(x, 0, z);
            // The ship takes off in the direction its console faces.
            GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.PilotConsole), At(0, 4), home, Rot4.North, WipeMode.Vanish).SetFaction(Faction.OfPlayer);
            SRLTestColony.BuildRoom(home, CellRect.FromLimits(At(-12, -6), At(-6, 0)));
            SRLTestColony.BuildRoom(home, CellRect.FromLimits(At(4, -6), At(12, 0)));
            Add("couple aboard", (At(-11, -5), true), (At(-9, -5), true));
            Add("group aboard", (At(5, -5), true), (At(7, -5), true), (At(9, -5), true));
            Add("couple, starter aboard", (At(-10, 3), true), (At(-10, 9), false));
            Add("couple, partner aboard", (At(-5, 9), false), (At(-5, 3), true));
            Add("split group", (At(4, 3), true), (At(7, 3), true), (At(4, 9), false));
            Add("couple left behind", (At(9, 9), false), (At(11, 9), false));
            SRLTestIdeo.ClearBedSharingBans(all.SelectMany(l => l.pawns));
            GoToBed(all.SelectMany(l => l.pawns.Zip(l.beds, (p, b) => (p, b))));
            int cells = engine.ValidSubstructure.Count;
            if (cells != hull.Area) throw new Exception("the ship holds " + cells + " cells, not " + hull.Area);
            Next(Stage.ToBed);
        }

        private void Add(string name, params (IntVec3 at, bool aboard)[] places)
        {
            Lovers l = new Lovers { name = name, aboard = places.Select(p => p.aboard).ToArray() };
            for (int i = 0; i < places.Length; i++)
            {
                l.beds.Add(SRLTestColony.SpawnBed(home, places[i].at));
                l.pawns.Add(SRLTestColony.MakePawn(home, places[i].at, i % 2 == 0 ? Gender.Male : Gender.Female));
                if (i > 0) l.pawns[0].relations.AddDirectRelation(PawnRelationDefOf.Lover, l.pawns[i]);
            }
            all.Add(l);
        }

        private static void GoToBed(IEnumerable<(Pawn pawn, Building_Bed bed)> pairs)
        {
            foreach ((Pawn pawn, Building_Bed bed) in pairs.ToList()) SRLTestColony.PutToBed(pawn, bed);
        }

        // Starts each one's lovin', as a group when there is more than one partner. Returns who was offered none.
        private string StartLovin(IEnumerable<List<Pawn>> groups)
        {
            List<string> none = new List<string>();
            foreach (List<Pawn> group in groups)
            {
                SRLTestColony.HoldCooldown(group, false);
                SRLTestColony.Set("groupChance", group.Count > 2 ? 100 : 0);
                Job job = give(group[0]);
                if (job == null) none.Add(group[0].LabelShort + " (" + State(group) + ")");
                else group[0].jobs.StartJob(job, JobCondition.InterruptForced);
            }
            SRLTestColony.Set("groupChance", 0);
            return none.Count == 0 ? "" : "no lovin' offered to " + string.Join(", ", none) + "; ";
        }

        private void Step()
        {
            int elapsed = Now - stageTick;
            switch (stage)
            {
                case Stage.ToBed:
                    if (elapsed < 120) return;
                    string none = StartLovin(all.Select(l => l.pawns));
                    if (none != "") Finish(none);
                    else Next(Stage.Lovin);
                    return;
                case Stage.Lovin:
                    // Lovin' lasts at least 250 ticks, so the takeoff and the ground check after it come well before its end.
                    if (elapsed < 60) return;
                    Outcome("everyone-in-lovin-before-takeoff", all.All(l => l.pawns.All(SRLTestColony.InLovin)), States(l => l.pawns));
                    Next(Stage.Takeoff);
                    SRLTestSpeed.Hold();
                    return;
                case Stage.Away:
                    if (elapsed < 60) return;
                    SRLTestColony.HoldCooldown(Behind.Where(p => !SRLTestColony.InLovin(p)), true);
                    Lovers behind = Named("couple left behind");
                    List<Pawn> parted = Behind.Except(behind.pawns).ToList();
                    int held = home.reservationManager.ReservationsReadOnly.Count(r => Aboard.Contains(r.Claimant) || Aboard.Contains(r.Target.Thing as Pawn) || parted.Contains(r.Target.Thing as Pawn));
                    Outcome("left-behind", !parted.Any(SRLTestColony.InLovin) && parted.All(p => p.CurrentBed() != null) && behind.pawns.All(SRLTestColony.InLovin) && held == 0,
                        States(l => l.Behind) + "; " + held + " reservations left by or on those aboard or parted");
                    Next(Stage.Landing);
                    SRLTestSpeed.Hold();
                    return;
                case Stage.ToBedAgain:
                    if (elapsed < 120) return;
                    // Those split by the takeoff have no lover here.
                    string alone = string.Join(", ", new[] { "couple, starter aboard", "couple, partner aboard" }.SelectMany(n => Named(n).Aboard).Where(p =>
                    {
                        SRLTestColony.HoldCooldown(new[] { p }, false);
                        bool offered = give(p) != null;
                        SRLTestColony.HoldCooldown(new[] { p }, true);
                        return offered;
                    }).Select(p => p.LabelShort));
                    foreach (Pawn p in Aboard) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    string refused = StartLovin(Together());
                    Outcome("lovin-offered-after-landing", alone == "" && refused == "", alone == "" && refused == "" ? "to everyone whose lover is aboard" : refused + "offered to " + alone + ", whose lover isn't there");
                    Next(Stage.LovinAgain);
                    return;
                case Stage.LovinAgain:
                    List<Pawn> together = Together().SelectMany(l => l).ToList();
                    if (elapsed >= 30) SRLTestColony.HoldCooldown(Aboard.Where(p => !SRLTestColony.InLovin(p)), true);
                    if (elapsed < 100 || (together.Any(SRLTestColony.InLovin) && elapsed < 6000)) return;
                    int left = SRLTestColony.PawnReservations(engine.Map).Count;
                    Outcome("lovin-after-landing", together.All(p => SRLTestColony.Memories(p) > 0 && !SRLTestColony.InLovin(p)) && left == 0,
                        "after " + elapsed + " ticks, " + State(together) + "; " + left + " reservations left on pawns");
                    Outcome("no-errors", log.ErrorCount == 0, log.FirstErrors);
                    Finish("all stages ran");
                    return;
            }
        }

        // The lovers who are together on the ship.
        private List<List<Pawn>> Together() => all.Select(l => l.Aboard.ToList()).Where(l => l.Count > 1).ToList();

        private void TakeOff()
        {
            List<Pawn> aboard = Aboard;
            ship = GravshipUtility.GenerateGravship(engine);
            string taken = ship.Pawns.Count() + " pawns taken";
            Outcome("takeoff", ship.Pawns.Count() == aboard.Count && aboard.All(p => ship.ContainsPawn(p) && !p.Spawned && p.CurJob == null && p.jobs.jobQueue.Count == 0) && log.ErrorCount == 0,
                taken + ", " + States(l => l.Aboard) + "; errors: " + log.FirstErrors);
            // On its way to a place far enough that it doesn't arrive by itself.
            PlanetTile from = home.Tile;
            ship.SetFaction(engine.Faction);
            ship.Tile = from;
            ship.destinationTile = TileFinder.RandomSettlementTileFor(Faction.OfPlayer, extraValidator: t => Find.WorldGrid.ApproxDistanceInTiles(from, t) > 20f);
            Find.WorldObjects.Add(ship);
            Next(Stage.Away);
        }

        private void Land()
        {
            Settlement place = SettleUtility.AddNewHome(ship.destinationTile, Faction.OfPlayer);
            Map map = GetOrGenerateMapUtility.GetOrGenerateMap(ship.destinationTile, new IntVec3(120, 1, 120), null);
            Find.WorldObjects.Remove(ship);
            Current.Game.CurrentMap = map;
            // The ship left no anchor, so the old map is lost, with the couple still in lovin' there.
            Lovers behind = Named("couple left behind");
            bool still = behind.pawns.All(SRLTestColony.InLovin);
            GravshipUtility.AbandonMap(home);
            Outcome("map-abandoned", still && !Find.Maps.Contains(home) && !behind.pawns.Any(p => p.Spawned || p.CurJob != null) && log.ErrorCount == 0,
                (still ? "" : "the couple wasn't in lovin' any more; ") + "the couple left behind: " + State(behind.pawns) + "; errors: " + log.FirstErrors);
            // Interrupted lovin' counts for both of a couple. Of a group, those taken before the starter left it early.
            List<string> forgot = all.Where(l => l.pawns.Count == 2 && l.pawns.Any(p => SRLTestColony.Memories(p) == 0)).Select(l => l.name).ToList();
            Outcome("interrupted-lovin-counts", forgot.Count == 0, States(l => l.pawns));
            // The game lets a ship land only on open, empty ground, so its own rule is asked about every cell.
            IntVec3 site = SRLTestColony.ClearField(map, 33, 29, TerrainDefOf.Soil).CenterCell;
            MethodInfo valid = typeof(Designator_MoveGravship).GetMethod("IsValidCell", BindingFlags.NonPublic | BindingFlags.Static);
            foreach (IntVec3 c in CellRect.CenteredOn(site, 25, 13))
            {
                AcceptanceReport report = (AcceptanceReport)valid.Invoke(null, new object[] { c, map });
                if (!report.Accepted) throw new Exception("the game wouldn't let the ship land at " + c + ": " + report.Reason);
            }
            GravshipPlacementUtility.PlaceGravshipInMap(ship, site, map, out List<Thing> spawned);
            typeof(GravshipPlacementUtility).GetMethod("PostSwapMap", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { ship, spawned });
            Current.Game.Gravship = null;
            Outcome("landing", engine.Map == map && all.All(l => l.Aboard.All(p => p.Map == map) && l.beds.Where((b, i) => l.aboard[i]).All(b => b.Map == map)) && log.ErrorCount == 0,
                place.Label + ", " + Aboard.Count(p => p.Map == map) + " of " + Aboard.Count + " pawns there; errors: " + log.FirstErrors);
            Aboard.ForEach(SRLTestColony.KeepAsleep);
            SRLTestColony.HoldCooldown(Aboard, true);
            GoToBed(all.SelectMany(l => l.pawns.Zip(l.beds, (p, b) => (p, b)).Where((x, i) => l.aboard[i])));
            Next(Stage.ToBedAgain);
        }

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            Log.Message(P + "RESULT " + (failed > 0 || reason != "all stages ran" ? "FAIL" : "PASS") + " scenario=gravship tests=" + tests + " failed=" + failed + " : " + reason);
        }
    }
}
