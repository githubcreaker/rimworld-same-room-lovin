using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Situations no other scenario covers, each with its own lovers in a room of their own, all at once: prisoners, a bed
    // destroyed or given another use during lovin', a wall gone, a break-up, downed lovers, labor, a partner who passes
    // out, and deathrest. Each checks whether lovin' is offered, whether it goes on once things change, that vanilla's
    // rule for interrupted lovin' (it still counts) holds, and that nobody is left in lovin' or reserved. A pawn in
    // deathrest is left alone. The labor and deathrest cases need Biotech. `-srltest=edge-cases`.
    public class SRLEdgeCasesTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const int Columns = 5, Width = 11, Height = 8;
        // When the change comes, counted from the start of lovin', which lasts at least 250 ticks.
        private const int ChangeAt = 60, LookAt = 90;

        private sealed class Case
        {
            public string name;
            public CellRect room;
            public List<Pawn> pawns = new List<Pawn>();
            public List<Building_Bed> beds = new List<Building_Bed>();
            public int count;
            // Who is in deathrest from the start.
            public int deathresting = -1;
            // Done before anyone goes to bed, with everyone asleep, and during lovin'.
            public Action<Case> prepare, beforeOffer, change;
            // Whether the first pawn is offered lovin', and whether it goes on after the change.
            public bool offered = true, goesOn = true;
            // Who should have the lovin' memory at the end; by default everyone if lovin' was offered, or nobody.
            public Func<Case, bool> outcome;
            public string job = "no job", log = "";
            public bool allInBed, started, wentOn;
        }

        private readonly bool active;
        private readonly List<Case> cases = new List<Case>();
        private bool finished;
        private int tests, failed, skipped, quitFrame, toBed = -1, start = -1;
        private SRLLogCounter log;
        private Func<Pawn, Job> give;

        public SRLEdgeCasesTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string s) && s == "edge-cases" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;

        private void Outcome(string test, bool pass, string detail)
        {
            tests++;
            if (!pass) failed++;
            Log.Message(P + "TEST " + test + " " + (pass ? "PASS" : "FAIL") + ": " + detail);
        }

        private static bool Remembers(Pawn p) => SRLTestColony.Memories(p) > 0;

        private static bool Deathrests(Pawn p) => p.Deathresting && p.CurJobDef == JobDefOf.Deathrest && p.CurrentBed() != null;

        // ---------- the cases ----------

        private void AddCases()
        {
            Map map = Find.CurrentMap;
            cases.Add(new Case { name = "prisoners", count = 2 });
            cases.Add(new Case { name = "prisoner-group", count = 3 });
            cases.Add(new Case { name = "partner-bed-destroyed", count = 2, change = c => c.beds[1].Destroy(), goesOn = false });
            cases.Add(new Case { name = "starter-bed-destroyed", count = 2, change = c => c.beds[0].Destroy(), goesOn = false });
            // The other two carry on; a partner who leaves a group early counts for nobody.
            cases.Add(new Case { name = "group-partner-bed-destroyed", count = 3, change = c => c.beds[1].Destroy(), outcome = c => Remembers(c.pawns[0]) && !Remembers(c.pawns[1]) && Remembers(c.pawns[2]) });
            cases.Add(new Case { name = "group-starter-bed-destroyed", count = 3, change = c => c.beds[0].Destroy(), goesOn = false });
            cases.Add(new Case
            {
                name = "wall-and-roof-removed", count = 2, change = c =>
                {
                    SRLTestColony.SetRoof(map, c.room, null);
                    foreach (IntVec3 x in c.room.EdgeCells) x.GetEdifice(map)?.Destroy();
                }
            });
            cases.Add(new Case { name = "break-up", count = 2, change = c => c.pawns[0].relations.RemoveDirectRelation(PawnRelationDefOf.Lover, c.pawns[1]) });
            cases.Add(new Case { name = "break-up-in-a-group", count = 3, change = c => c.pawns[0].relations.RemoveDirectRelation(PawnRelationDefOf.Lover, c.pawns[1]) });
            cases.Add(new Case { name = "downed-partner", count = 2, prepare = c => RemoveLegs(c.pawns[1]) });
            cases.Add(new Case { name = "downed-starter", count = 2, prepare = c => RemoveLegs(c.pawns[0]) });
            // Vanilla ends a job in bed when its bed gets another use, unless the pawn is a patient in a bed made medical.
            cases.Add(new Case { name = "partner-bed-made-medical", count = 2, change = c => c.beds[1].Medical = true, goesOn = false });
            cases.Add(new Case { name = "sick-partner-bed-made-medical", count = 2, prepare = c => c.pawns[1].health.AddHediff(DefDatabase<HediffDef>.GetNamed("Flu")), change = c => c.beds[1].Medical = true });
            cases.Add(new Case { name = "partner-bed-made-for-prisoners", count = 2, change = c => c.beds[1].ForPrisoners = true, goesOn = false });
            cases.Add(new Case { name = "partner-passes-out", count = 2, change = c => c.pawns[1].health.AddHediff(HediffDefOf.Anesthetic), goesOn = false });
            if (!ModsConfig.BiotechActive)
            {
                foreach (string name in new[] { "partner-in-labor", "deathresting-partner", "deathresting-starter", "group-with-a-lover-in-deathrest", "partner-starts-deathrest" })
                {
                    skipped++;
                    Log.Message(P + "TEST " + name + " SKIP: needs Biotech");
                }
                return;
            }
            cases.Add(new Case { name = "partner-in-labor", count = 2, beforeOffer = c => StartLabor(c.pawns[1], c.beds[1]), offered = false });
            cases.Add(new Case { name = "deathresting-partner", count = 2, deathresting = 1, offered = false, outcome = c => !c.pawns.Any(Remembers) && Deathrests(c.pawns[1]) });
            cases.Add(new Case { name = "deathresting-starter", count = 2, deathresting = 0, offered = false, outcome = c => !c.pawns.Any(Remembers) && Deathrests(c.pawns[0]) });
            cases.Add(new Case { name = "group-with-a-lover-in-deathrest", count = 4, deathresting = 3, outcome = c => c.pawns.Take(3).All(Remembers) && !Remembers(c.pawns[3]) && Deathrests(c.pawns[3]) });
            cases.Add(new Case
            {
                name = "partner-starts-deathrest", count = 2, prepare = c => GiveDeathrest(c.pawns[1]), change = c => StartDeathrest(c.pawns[1], c.beds[1]), goesOn = false,
                outcome = c => c.pawns.All(Remembers) && Deathrests(c.pawns[1])
            });
        }

        private static void RemoveLegs(Pawn p)
        {
            foreach (BodyPartRecord leg in p.RaceProps.body.AllParts.Where(x => x.def == BodyPartDefOf.Leg).ToList()) p.health.AddHediff(HediffDefOf.MissingBodyPart, leg);
        }

        // Labor gets a pawn out of bed, so she is put back.
        private static void StartLabor(Pawn p, Building_Bed bed)
        {
            p.health.AddHediff(HediffDefOf.PregnancyLabor);
            p.jobs.StopAll();
            p.jobs.Notify_TuckedIntoBed(bed);
        }

        // The gene that lets a pawn deathrest, which needs the one before it.
        private static void GiveDeathrest(Pawn p)
        {
            foreach (string gene in new[] { "Hemogenic", "Deathrest" })
            {
                GeneDef def = DefDatabase<GeneDef>.GetNamed(gene);
                if (!p.genes.HasActiveGene(def)) p.genes.AddGene(def, xenogene: true);
            }
        }

        private static void StartDeathrest(Pawn p, Building_Bed bed) => p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.Deathrest, bed), JobCondition.InterruptForced);

        // ---------- the run ----------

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
                if (log == null)
                {
                    log = new SRLLogCounter();
                    Setup();
                }
                SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception: " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || toBed < 0) return;
            try { Step(); }
            catch (Exception e) { Finish("exception: " + e); }
        }

        private void Setup()
        {
            Map map = Find.CurrentMap;
            SRLTestColony.StopRandomEvents();
            give = SRLTestColony.JobGiver();
            AddCases();
            CellRect field = SRLTestColony.ClearField(map, Columns * Width + 2, (cases.Count + Columns - 1) / Columns * Height + 2, TerrainDefOf.Concrete);
            Faction other = Find.FactionManager.AllFactionsVisible.First(f => f != Faction.OfPlayer && f.def.humanlikeFaction && !f.def.permanentEnemy);
            for (int i = 0; i < cases.Count; i++)
            {
                Case c = cases[i];
                bool prison = c.name.StartsWith("prisoner");
                c.room = new CellRect(field.minX + 1 + i % Columns * Width, field.minZ + 1 + i / Columns * Height, 9, 6);
                SRLTestColony.BuildRoom(map, c.room);
                for (int k = 0; k < c.count; k++)
                {
                    Building_Bed bed = SRLTestColony.SpawnBed(map, new IntVec3(c.room.minX + 1 + k * 2, 0, c.room.minZ + 1));
                    if (prison) bed.ForPrisoners = true;
                    c.beds.Add(bed);
                    Pawn p = SRLTestColony.MakePawn(map, bed.Position, k % 2 == 0 ? Gender.Male : Gender.Female, prison ? other : null);
                    if (prison) p.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
                    p.equipment?.DestroyAllEquipment();
                    c.pawns.Add(p);
                }
                for (int k = 1; k < c.count; k++) c.pawns[0].relations.AddDirectRelation(PawnRelationDefOf.Lover, c.pawns[k]);
                c.prepare?.Invoke(c);
            }
            // Again, as becoming a prisoner clears a pawn's cooldown: nobody may start before being asked.
            SRLTestColony.HoldCooldown(cases.SelectMany(c => c.pawns), true);
            SRLTestIdeo.ClearBedSharingBans(cases.SelectMany(c => c.pawns));
            foreach (Case c in cases)
                for (int k = 0; k < c.count; k++)
                {
                    SRLTestColony.PutToBed(c.pawns[k], c.beds[k]);
                    if (k != c.deathresting) continue;
                    GiveDeathrest(c.pawns[k]);
                    StartDeathrest(c.pawns[k], c.beds[k]);
                }
            toBed = Now;
        }

        private void Step()
        {
            if (start < 0)
            {
                if (Now - toBed < 120) return;
                start = Now;
                cases.ForEach(StartLovin);
                SRLTestColony.Set("groupChance", 0);
                return;
            }
            int t = Now - start;
            // Once it has begun, whoever isn't in lovin' starts none of its own.
            if (t >= 30) SRLTestColony.HoldCooldown(cases.SelectMany(c => c.pawns).Where(p => !SRLTestColony.InLovin(p)), true);
            if (t == ChangeAt)
                foreach (Case c in cases)
                {
                    c.log += "before the change: " + State(c);
                    c.change?.Invoke(c);
                }
            if (t == LookAt)
                foreach (Case c in cases)
                {
                    c.wentOn = c.pawns.Count(SRLTestColony.InLovin) >= 2;
                    c.log += "; soon after: " + State(c);
                }
            if (t <= LookAt || (cases.Any(c => c.pawns.Any(SRLTestColony.InLovin)) && t < 5000)) return;
            List<ReservationManager.Reservation> held = SRLTestColony.PawnReservations(Find.CurrentMap);
            foreach (Case c in cases)
            {
                bool remembered = c.outcome != null ? c.outcome(c) : c.offered ? c.pawns.All(Remembers) : !c.pawns.Any(Remembers);
                bool clean = !c.pawns.Any(SRLTestColony.InLovin) && !held.Any(r => c.pawns.Contains(r.Target.Thing as Pawn));
                Outcome(c.name, c.allInBed && c.started == c.offered && c.wentOn == (c.offered && c.goesOn) && remembered && clean,
                    (c.allInBed ? "" : "not everyone was in bed; ") + "offered " + c.job + "; " + c.log + "; at the end: " + State(c) + (clean ? "" : "; someone is still in lovin' or reserved"));
            }
            Outcome("no-errors", log.ErrorCount == 0, log.FirstErrors);
            Finish("all stages ran");
        }

        private void StartLovin(Case c)
        {
            SRLTestColony.HoldCooldown(c.pawns, false);
            SRLTestColony.Set("groupChance", c.count > 2 ? 100 : 0);
            c.beforeOffer?.Invoke(c);
            c.allInBed = c.pawns.All(p => p.CurrentBed() != null);
            Job job = give(c.pawns[0]);
            c.started = job != null;
            if (!c.started)
            {
                // Nor may one of the others start it.
                Job reverse = c.pawns.Skip(1).Select(give).FirstOrDefault(j => j != null);
                c.started = reverse != null;
                job = reverse;
            }
            else c.pawns[0].jobs.StartJob(job, JobCondition.InterruptForced);
            if (job != null) c.job = job.def.defName;
        }

        private static string State(Case c) => string.Join(", ", c.pawns.Select(p =>
            (p.CurJobDef?.defName ?? "no job") + (p.CurrentBed() == null ? " (not in bed)" : "") + (Remembers(p) ? " (lovin' memory)" : "")));

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            Log.Message(P + "RESULT " + (failed > 0 || reason != "all stages ran" ? "FAIL" : "PASS") + " scenario=edge-cases tests=" + tests + " failed=" + failed + " skipped=" + skipped + " : " + reason);
        }
    }
}
