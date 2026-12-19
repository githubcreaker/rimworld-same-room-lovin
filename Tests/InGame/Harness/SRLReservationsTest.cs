using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Reservations during group lovin', as vanilla's lovin' holds them for a pair. S has three lovers in single beds in
    // one room: P1 and P2 join S's group lovin'; X is on lovin' cooldown when it starts. D is a colonist standing in the
    // room, as a doctor or builder would.
    //   partner-left-before-start: after the job giver chose P1 and P2, P1 gets up and D reserves P1's bed. With only P2
    //     left, S and P2 get this mod's lovin' job for a pair in separate beds, with no reservation error, and S doesn't
    //     keep P1 reserved.
    //   pair-no-stray-lie-down: in the same case, S's group job leaves no lie-down job queued as it hands over to
    //     lovin' as a pair, which lies down again as it ends. One left queued would send S back to bed after its next job.
    //   late-leaver-keeps-job, no-bond-with-non-member: asking the first partner ends its job, whose finish action has
    //     the second get up and D take its bed. The second keeps its new job (no reservation error), and with Biotech,
    //     the second has the psychic-bonding gene and bonds with no one, as it never joined.
    //   departed-member-not-counted: asking the second partner ends its job, whose finish action takes the first,
    //     already in the group, out again. The group goes on with the second only: S holds only the second, both
    //     have the second-only group, and with Biotech, the first has the psychic-bonding gene and bonds with no one.
    //   pair-cooldown-refused, pair-veto-refused: after the job giver chose P1 and P2, P1 gets up, and P2 goes on lovin'
    //     cooldown, or another mod's partner check rules P2 out. As a fresh call of the job giver would, the start
    //     refuses P2, so with no partner left there is no lovin'.
    //   starter-cooldown-refused, starter-veto-refused, lover-gone-refused, lover-starving-refused,
    //     lover-medical-refused: after the job giver chose P1 and P2, P1 gets up, and then S goes on lovin' cooldown, or
    //     the test's start check rules S out, or P2 is no longer S's lover, starts starving, or has its bed made a
    //     hospital bed. As a fresh call of the job giver would, the start refuses, so there is no lovin' and P2 gets no
    //     outcome (its cooldown isn't set).
    //   starter-interrupted: asking the second partner ends its job, whose finish action drafts S after the first
    //     partner has joined. The start stops with no error, the first partner leaves the group, and no one gets an
    //     outcome (no lovin' memory, no cooldown).
    //   walker-gets-no-outcome: the second partner is stunned as the group starts, so it joins but hasn't reached its
    //     bed's lovin' step; S is drafted then, which ends the group. S and the first partner get their outcomes with
    //     each other, and no one gets any with the second.
    //   group-event-starter-left: the test's hook on InitiatedLovin drafts S at the group's first event. No more events
    //     are recorded for S, the group doesn't start, and no one gets an outcome.
    //   group-event-partner-left: the hook drafts the second partner at the group's first event, the first partner's.
    //     No event is recorded for the second; the group starts with the first only, and the second gets no outcome.
    //   pair-event-starter-left, pair-event-partner-left: with only P2 left, S and P2 try lovin' as a pair; with Biotech,
    //     P2 has the psychic-bonding gene. The hook drafts S, or P2, at the pair's event: there is no bond.
    //   no-bond-before-arrival, no-bond-if-never-arrived, bond-on-arrival: with Biotech, the second partner has the
    //     psychic-bonding gene and is stunned as the group starts, so it joins but can't yet reach its bed's lovin' step
    //     (as when its sleeping spot moves and it walks there). It has no bond with S then. Drafted before it gets there,
    //     it never bonds; left alone, it bonds with S once it gets there.
    //   pair-starter-interrupted: with only P2 left, S and P2 try lovin' as a pair in separate beds, and asking P2 ends
    //     its job, whose finish action drafts S. The pair's start stops with no error, and neither gets an outcome.
    //   group-end-partner-taken, group-interrupted-partner-taken: S's group lovin' with P1 and P2 ends, as its time runs
    //     out or as S is drafted, and the test's lovin'-finished callback drafts P2 while S's outcomes are given, as
    //     another mod's callback could (or an effect that downs P2). P2 stayed to the end: it gets its outcome with S
    //     (the lovin' memory and the cooldown), the callbacks are asked for it, and S and P1 get theirs with P2. P1
    //     and P2, under the default Everyone setting, get theirs with each other too. Everyone's outcomes are given
    //     once: one callback call and one outcome line each.
    //   group-end-nested-callbacks: the same as the time runs out, but the callback also drafts S when it is called
    //     for P2, while S's outcomes are still being given. Ending S's job makes the game run its lovin' toil's finish
    //     actions again; S still gets its outcomes once. The game's own error as it clears that job (the toil is
    //     returned to its pool while its finish actions run) is allowed, and no other.
    //   group-end-self-drafted: the same as the time runs out, but the callback drafts each pawn it is called for, so
    //     every member's job ends while its own outcomes are given. Each gets them once.
    //   pair-chooses-free-lover: S has three lovers here, and P1 and X are on lovin' cooldown. Each of 30 calls of the
    //     job giver, with group lovin' never rolled, gives S lovin' with P2, and logs why P1 and X were left out.
    //   pair-end-self-drafted: S and P2 have lovin' as a pair, S's time runs out, and the test's lovin'-finished
    //     callback drafts each pawn it is called for. Each gets its outcome with the other once; the game's own error
    //     as it clears a job ended that way is allowed, and no other.
    //   partner-check-sees-starter-in-bed: the test's partner check, registered for the whole run, rules a partner out
    //     when the starter has no bed (CurrentBed() is null), as another mod's check may. Every time it was asked, at
    //     the job giver's choice or when a group starts, the starter lay in its bed, so it ruled no one out that way.
    //   one-left-pair-job: in a second room, T shares a double bed with its spouse SP and has a lover L in a single bed.
    //     After the job giver chose SP and L, L gets up: T and SP get vanilla's lovin' job, as the job giver gives a
    //     couple sharing a bed, not this mod's group jobs.
    //   member-bed-held: each member holds its own bed during the lovin', so no one can take the bed away.
    //   left-partner-released: when P1 is drafted out, S releases P1 (others can rescue or tend it), and still holds P2.
    //   starter-not-taken: X, off cooldown, doesn't choose S while S leads the group; the reason is logged.
    //   resume-holds-bed, resume-bed-taken: a group saved as v1.4.0 saved it, with no partner holding its bed, and D
    //     holding P1's. After loading, P2 holds its bed again, and P1 leaves the group, which goes on with P2.
    //   duration-rolled-at-start: over the whole run, this mod rolled a lovin' duration once for each lovin' it started,
    //     group or pair, as its start messages log, and never for a group start that was called off or turned to lovin'
    //     as a pair.
    //   no-errors: no error logged during the run, counted as the game logs them (ErrorWatch), but the game's own as
    //     it clears a lovin' job the test's callback ended, accepted only in the stages that do so. The scenario then
    //     logs how many it accepted, and the runner excuses that many such records in the game's log, and no other.
    // Active only with `-srltest=reservations`. Diagnostic logging is on. State that must survive the save-and-reload
    // step is static.
    public class SRLReservationsTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SaveName = "srltest-reservations";
        private enum Stage { Start, WaitBeds, SkipCheck, WaitBedsLate, LateCheck, WaitBedsDeparted, DepartedCheck, WaitBedsCooldown, CooldownCheck, WaitBedsVeto, VetoCheck, WaitBedsRefuse, RefuseCheck, WaitBedsInterrupt, InterruptCheck, WaitBedsWalker, WalkerCheck, WaitBedsGroupEvent, GroupEventCheck, WaitBedsPairEvent, PairEventCheck, WaitBedsArrive, ArriveCheck, WaitBedsPairInterrupt, PairInterruptCheck, WaitBedsGroupEnd, GroupEndRunning, GroupEndCheck, WaitBedsPairChoice, WaitBedsPairSelf, PairSelfRunning, PairSelfCheck, WaitBedsShared, SharedCheck, WaitBedsGroup, Grouped, AfterDraft, AfterX, WaitBedsReload, ReloadGrouped, Saving, Loading, AfterLoad, Done }

        private readonly bool active;
        private static Stage stage = Stage.Start;
        private static int stageTick, quitFrame, ticksSinceLoad;
        private static bool finished, quitRequested, anyFail;
        private static readonly List<string> outcomes = new List<string>();
        private static SRLLogMark runMark, stageMark, loadMark;
        private static Pawn s, p1, p2, x, d;
        private static Building_Bed bedS, bedP1, bedP2, bedX;
        // The late-leaver stage: the first and second partner asked, the second's bed, its job once it got up, its gene.
        private static Pawn first, second;
        private static Building_Bed secondBed;
        private static Job secondWait;
        private static Gene bondGene;
        // The departed-member stage: the first partner's bed, and whether the second's finish action has run.
        private static Building_Bed firstBed;
        private static bool departedDone;
        // The veto stage: the partner the test's partner check rules out, when set.
        private const string VetoOwner = "srltest.reservations", VetoReason = "ruled out by the reservations test's partner check";
        private const string NoBedReason = "the reservations test's partner check needs the starter in its bed";
        private static Pawn vetoed;
        private static bool vetoRegistered;
        // How often the test's partner check was asked, and how often the starter had no bed then.
        private static int checkCalls, checkNoBed;
        // The refused-start stages, in order, and the one running; the pawn the test's start check rules out, when set.
        private static readonly string[] refusals = { "starter-cooldown", "starter-veto", "lover-gone", "lover-starving", "lover-medical" };
        private static int refusal;
        private const string StartVetoReason = "ruled out by the reservations test's start check";
        private static Pawn startVetoed;
        // The interrupted-start stage: whether the second partner's finish action has drafted S.
        private static bool draftedS;
        // The arrival stages, in order, and the one running: the second partner is stunned for StunTicks as the group
        // starts; what was seen a few ticks in, before it could get to its bed.
        private static readonly string[] arrivals = { "drafted", "arrives" };
        private static int arrival;
        private const int StunTicks = 40;
        private static bool earlySeen;
        private static string earlyJob, earlyBonds;
        // The group-event stages, in order, and the one running: who the hook drafts at the group's first InitiatedLovin.
        private static readonly string[] groupEvents = { "starter", "partner" };
        private static int groupEvent;
        // The pair-event stages, in order, and the one running: who the hook drafts at the pair's InitiatedLovin.
        private static readonly string[] pairEvents = { "starter", "partner" };
        private static int pairEvent;
        // The group-end stages, in order, and the one running: how S's group ends, and what the test's lovin'-finished
        // callback does while watched. "time": S's time runs out, and the callback drafts the second partner once,
        // when it is called for S. "drafted": the same, but S is drafted. "nested": as "time", and the callback also
        // drafts S when it is called for the second. "self": S's time runs out, and the callback drafts each pawn it
        // is called for; the pair-self stages use it too. The callback records whom it was called for.
        private static readonly string[] groupEnds = { "time", "drafted", "nested", "self" };
        private static int groupEnd;
        private static string endMode;
        private static bool watchingEnd, draftedAtEnd;
        // ErrorWatch's counts as the current group-end or pair-self stage began: errors logged, and how many accepted.
        private static int stageErrors0, stageAccepted0;
        private static readonly List<Pawn> finishedFor = new List<Pawn>();
        // The second room: T and its spouse SP share bedT; T's lover L lies in bedL.
        private static Pawn tp, sp, lp;
        private static Building_Bed bedT, bedL;
        private static readonly Dictionary<string, string> ids = new Dictionary<string, string>();

        public SRLReservationsTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "reservations" && !SRLTestPrereq.Skipped;
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        // Rules out the partner the veto stage sets, and, like a mod that reads the starter's bed, any partner of a
        // starter with no bed.
        private static string Veto(Pawn pawn, Pawn partner)
        {
            checkCalls++;
            if (partner != null && partner == vetoed) return VetoReason;
            if (pawn.CurrentBed() != null) return null;
            checkNoBed++;
            return NoBedReason;
        }

        private static bool InLovin(Pawn p) => JobOf(p).Contains("Lovin");

        private static void Finished(Pawn pawn, IReadOnlyList<Pawn> partners)
        {
            if (!watchingEnd) return;
            finishedFor.Add(pawn);
            if (endMode == "self")
            {
                draftedAtEnd = true;
                pawn.drafter.Drafted = true;
            }
            else if (pawn == s && !draftedAtEnd)
            {
                draftedAtEnd = true;
                second.drafter.Drafted = true;
            }
            else if (endMode == "nested" && pawn == second)
            {
                s.drafter.Drafted = true;
            }
        }

        private static bool ReachedBed(Pawn p) =>
            (bool)ModType("SameRoomLovin.JobDriver_Lovin_Group_Secondary").GetMethod("ReachedBed", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { p });

        private static string StartVeto(Pawn pawn) => pawn != null && pawn == startVetoed ? StartVetoReason : null;

        private static bool LovinMemory(Pawn p) => p.needs.mood.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin);

        private static bool LovinMemoryWith(Pawn p, Pawn other) =>
            p.needs.mood.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.otherPawn == other);

        private static void ClearLovinMemories(params Pawn[] pawns)
        {
            foreach (Pawn p in pawns) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
        }

        private static string Bonds(params Pawn[] pawns) =>
            string.Join(", ", pawns.SelectMany(p => p.health.hediffSet.hediffs.OfType<Hediff_PsychicBond>().Select(h => p.LabelShort + "-" + h.target?.LabelShort)));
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

        // How many diagnostic lines since the mark start with text.
        private static int Lines(SRLLogMark mark, string text) => mark.Count(m => m.text.StartsWith(D + text, StringComparison.Ordinal));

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

        private static Building_Bed SpawnBed(Map map, IntVec3 at, ThingDef def = null)
        {
            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(def ?? ThingDefOf.Bed, ThingDefOf.WoodLog);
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
            foreach (Pawn p in new[] { s, p1, p2, x, tp, sp, lp }) p.mindState.canLovinTick = Now + 10000000;
        }

        // Moves p two cells in front of its bed, standing.
        private static void GetUp(Pawn p, Building_Bed bed)
        {
            p.jobs.StopAll();
            p.Position = new IntVec3(bed.Position.x, 0, bed.Position.z + 2);
            p.Notify_Teleported();
            Stand(p);
        }

        private static CellRect BuildRoom(Map map, int w, int h)
        {
            CellRect rect = FindClearRect(map, w, h);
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
            return rect;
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
            if (!vetoRegistered)
            {
                ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("AddPartnerCheck", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { VetoOwner, new Func<Pawn, Pawn, string>(Veto) });
                ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("AddStartCheck", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { VetoOwner, new Func<Pawn, string>(StartVeto) });
                ModType("SameRoomLovin.SameRoomLovinAPI").GetMethod("AddLovinFinished", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { VetoOwner, new Action<Pawn, IReadOnlyList<Pawn>>(Finished) });
                ReservationsPatches.Apply();
                DurationRolls.Apply();
                ErrorWatch.Install();
                vetoRegistered = true;
            }
            Map map = Find.CurrentMap;
            CellRect rect = BuildRoom(map, 13, 6);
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
            CellRect rect2 = BuildRoom(map, 9, 6);
            bedT = SpawnBed(map, new IntVec3(rect2.minX + 2, 0, rect2.minZ + 1), DefDatabase<ThingDef>.GetNamed("DoubleBed"));
            bedL = SpawnBed(map, new IntVec3(rect2.minX + 5, 0, rect2.minZ + 1));
            tp = MakePawn(map, bedT.GetSleepingSlotPos(0), Gender.Male);
            sp = MakePawn(map, bedT.GetSleepingSlotPos(1), Gender.Female);
            lp = MakePawn(map, bedL.Position, Gender.Female);
            tp.relations.AddDirectRelation(PawnRelationDefOf.Spouse, sp);
            tp.relations.AddDirectRelation(PawnRelationDefOf.Lover, lp);
            string cleared = SRLTestIdeo.ClearBedSharingBans(new[] { tp, sp });
            LieDown(tp, bedT);
            LieDown(sp, bedT);
            LieDown(lp, bedL);
            Log.Message(P + "room " + rect2 + ": T=" + tp.LabelShort + " and its spouse SP=" + sp.LabelShort + " share a double bed; T's lover L=" + lp.LabelShort + " in a single bed. " + cleared);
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
                    string skipped = D + p1.LabelShort + " can't join " + s.LabelShort + "'s group lovin': they have left their bed.";
                    string onlyOne = D + s.LabelShort + "'s group lovin' can't start: only " + p2.LabelShort + " can still join, so the two try lovin' as a pair.";
                    int skips = stageMark.Count(m => m.text == skipped);
                    int onlyOnes = stageMark.Count(m => m.text == onlyOne);
                    int errors = Errors(stageMark);
                    Thing sWith = s.CurJob?.targetA.Thing, p2With = p2.CurJob?.targetA.Thing;
                    bool pass = JobOf(s) == "SRL_Lovin_Standard" && sWith == p2 && JobOf(p2) == "SRL_Lovin_Standard" && p2With == s && JobOf(p1) == "Wait"
                                && d.CanReserve(p1) && skips == 1 && onlyOnes == 1 && errors == 0;
                    Outcome("partner-left-before-start", pass,
                        "P1 got up and D reserved P1's bed after the job giver chose P1 and P2; then S " + JobOf(s) + " with " + sWith?.LabelShort + ", P2 " + JobOf(p2) + " with "
                        + p2With?.LabelShort + " (SRL_Lovin_Standard with each other expected), P1 " + JobOf(p1) + " (Wait expected); can D reserve P1: " + d.CanReserve(p1)
                        + " (held by " + Holder(p1, d) + "; true expected); \"" + skipped + "\" logged " + skips + " time(s), \"" + onlyOne + "\" " + onlyOnes
                        + " (1 and 1 expected); " + errors + " error(s) (0 expected)");
                    int lieDowns = s.jobs.jobQueue.Count(q => q.job.def == JobDefOf.LayDown);
                    Outcome("pair-no-stray-lie-down", JobOf(s) == "SRL_Lovin_Standard" && lieDowns == 0,
                        "S's group lovin' turned to lovin' as a pair with P2; then S " + JobOf(s) + " (SRL_Lovin_Standard expected), with " + lieDowns
                        + " lie-down job(s) queued (0 expected: the pair job lies down again as it ends)");
                    ResetRoom();
                    Next(Stage.WaitBedsLate);
                    return;
                }

                case Stage.WaitBedsLate:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    second = group.targetQueueA[1].Pawn;
                    secondBed = (Building_Bed)group.targetQueueB[1].Thing;
                    GeneDef bonding = ModsConfig.BiotechActive ? DefDatabase<GeneDef>.GetNamedSilentFail("PsychicBonding") : null;
                    bondGene = bonding == null || second.genes == null ? null : second.genes.AddGene(bonding, xenogene: true);
                    secondWait = null;
                    // Asking the first partner ends its job; that job's finish action has the second get up and D take its bed.
                    first.jobs.curDriver.AddFinishAction(_ =>
                    {
                        if (secondWait != null) return;
                        GetUp(second, secondBed);
                        secondWait = second.CurJob;
                        d.Reserve(secondBed, d.CurJob);
                    });
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.LateCheck);
                    return;
                }

                case Stage.LateCheck:
                {
                    if (t < 5) return;
                    List<LocalTargetInfo> queue = s.CurJob?.targetQueueA;
                    string skipped = D + second.LabelShort + " can't join " + s.LabelShort + "'s group lovin': they have left their bed.";
                    int skips = stageMark.Count(m => m.text == skipped);
                    int errors = Errors(stageMark);
                    bool keptJob = secondWait != null && second.CurJob == secondWait && JobOf(second) == "Wait";
                    bool dHolds = d.CurJob != null && Find.CurrentMap.reservationManager.ReservedBy(secondBed, d, d.CurJob);
                    Outcome("late-leaver-keeps-job", keptJob && JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(first) == "SRL_Lovin_Group_Secondary" && queue != null && queue.Count == 1
                                                     && queue[0].Thing == first && dHolds && skips == 1 && errors == 0,
                        "the second partner asked, " + second.LabelShort + ", got up when the first, " + first.LabelShort + ", was asked; it kept its job: " + keptJob + " (now "
                        + JobOf(second) + "; true expected); S " + JobOf(s) + " with " + Names(queue) + " (the first only expected), the first " + JobOf(first) + "; D still holds the second's bed: "
                        + dHolds + "; \"" + skipped + "\" logged " + skips + " time(s) (1 expected); " + errors + " error(s) (0 expected)");
                    if (bondGene != null)
                    {
                        string bonds = Bonds(s, first, second);
                        Outcome("no-bond-with-non-member", bonds.Length == 0,
                            "the second partner, with the psychic-bonding gene, never joined; psychic bonds among S and the two: " + (bonds.Length == 0 ? "none" : bonds) + " (none expected)");
                        second.genes.RemoveGene(bondGene);
                    }
                    else Log.Message(P + "TEST no-bond-with-non-member SKIP: Biotech isn't active");
                    ResetRoom();
                    Next(Stage.WaitBedsDeparted);
                    return;
                }

                case Stage.WaitBedsDeparted:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    firstBed = (Building_Bed)group.targetQueueB[0].Thing;
                    second = group.targetQueueA[1].Pawn;
                    GeneDef bonding = ModsConfig.BiotechActive ? DefDatabase<GeneDef>.GetNamedSilentFail("PsychicBonding") : null;
                    bondGene = bonding == null || first.genes == null ? null : first.genes.AddGene(bonding, xenogene: true);
                    departedDone = false;
                    // Asking the second partner ends its job; that job's finish action takes the first, already asked, out.
                    second.jobs.curDriver.AddFinishAction(_ =>
                    {
                        if (departedDone) return;
                        departedDone = true;
                        GetUp(first, firstBed);
                    });
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.DepartedCheck);
                    return;
                }

                case Stage.DepartedCheck:
                {
                    if (t < 5) return;
                    List<LocalTargetInfo> queue = s.CurJob?.targetQueueA;
                    List<LocalTargetInfo> secondGroup = second.CurJob?.targetQueueA;
                    string started = stageMark.Last(D, s.LabelShort + " starts group lovin' with ");
                    bool startNamesSecondOnly = started.StartsWith(D + s.LabelShort + " starts group lovin' with " + second.LabelShort + ", for ", StringComparison.Ordinal);
                    int errors = Errors(stageMark);
                    bool pass = departedDone && JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(second) == "SRL_Lovin_Group_Secondary" && !InLovin(first)
                                && queue != null && queue.Count == 1 && queue[0].Thing == second && secondGroup != null && secondGroup.Count == 2 && secondGroup[0].Thing == s
                                && secondGroup[1].Thing == second && d.CanReserve(first) && startNamesSecondOnly && errors == 0;
                    Outcome("departed-member-not-counted", pass,
                        "the first partner, " + first.LabelShort + ", was taken out of the group as the second, " + second.LabelShort + ", was asked (" + departedDone + "); then S " + JobOf(s)
                        + " with " + Names(queue) + " (the second only expected), the second " + JobOf(second) + " with group " + Names(secondGroup) + " ([S, the second] expected), the first "
                        + JobOf(first) + "; can D reserve the first: " + d.CanReserve(first) + " (held by " + Holder(first, d) + "; true expected); start message: \"" + started
                        + "\" (the second only expected); " + errors + " error(s) (0 expected)");
                    if (bondGene != null)
                    {
                        string bonds = Bonds(s, first, second);
                        Outcome("departed-member-no-bond", bonds.Length == 0,
                            "the first partner, with the psychic-bonding gene, left before the group started; psychic bonds among S and the two: " + (bonds.Length == 0 ? "none" : bonds)
                            + " (none expected)");
                        first.genes.RemoveGene(bondGene);
                    }
                    else Log.Message(P + "TEST departed-member-no-bond SKIP: Biotech isn't active");
                    ResetRoom();
                    Next(Stage.WaitBedsCooldown);
                    return;
                }

                case Stage.WaitBedsCooldown:
                case Stage.WaitBedsVeto:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    // P1 gets up after the job giver chose it; P2, the one partner left, can no longer have lovin' with S.
                    GetUp(p1, bedP1);
                    if (stage == Stage.WaitBedsCooldown) p2.mindState.canLovinTick = Now + 60000;
                    else vetoed = p2;
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(stage == Stage.WaitBedsCooldown ? Stage.CooldownCheck : Stage.VetoCheck);
                    return;
                }

                case Stage.CooldownCheck:
                case Stage.VetoCheck:
                {
                    if (t < 5) return;
                    bool cooldown = stage == Stage.CooldownCheck;
                    string refused = D + p2.LabelShort + " can't join " + s.LabelShort + "'s group lovin': " + (cooldown ? "they are on lovin' cooldown for another " : VetoReason);
                    string noOne = D + s.LabelShort + "'s group lovin' can't start: no partner can join.";
                    int refusals = stageMark.Count(m => m.text.StartsWith(refused, StringComparison.Ordinal));
                    int noOnes = stageMark.Count(m => m.text == noOne);
                    int errors = Errors(stageMark);
                    Outcome(cooldown ? "pair-cooldown-refused" : "pair-veto-refused", !InLovin(s) && !InLovin(p2) && refusals == 1 && noOnes == 1 && errors == 0,
                        "after the job giver chose P1 and P2, P1 got up and " + (cooldown ? "P2 went on lovin' cooldown" : "the test's partner check rules P2 out") + "; then S " + JobOf(s)
                        + ", P2 " + JobOf(p2) + " (no lovin' expected); \"" + refused + "...\" logged " + refusals + " time(s), \"" + noOne + "\" " + noOnes + " (1 and 1 expected); "
                        + errors + " error(s) (0 expected)");
                    vetoed = null;
                    ResetRoom();
                    refusal = 0;
                    Next(cooldown ? Stage.WaitBedsVeto : Stage.WaitBedsRefuse);
                    return;
                }

                case Stage.WaitBedsRefuse:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    // P1 gets up after the job giver chose it; then S, or P2, the one partner left, no longer qualifies.
                    // Earlier stages' groups got their outcomes when they were interrupted, so the memories go first.
                    foreach (Pawn p in new[] { s, p2 }) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    GetUp(p1, bedP1);
                    switch (refusals[refusal])
                    {
                        case "starter-cooldown": s.mindState.canLovinTick = Now + 60000; break;
                        case "starter-veto": startVetoed = s; break;
                        case "lover-gone": s.relations.RemoveDirectRelation(PawnRelationDefOf.Lover, p2); break;
                        case "lover-starving": p2.needs.food.CurLevel = 0f; break;
                        case "lover-medical": bedP2.Medical = true; break;
                    }
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.RefuseCheck);
                    return;
                }

                case Stage.RefuseCheck:
                {
                    if (t < 5) return;
                    string name = refusals[refusal];
                    bool starter = name.StartsWith("starter", StringComparison.Ordinal);
                    string refused = starter
                        ? D + s.LabelShort + "'s group lovin' can't start: " + (name == "starter-cooldown" ? "on lovin' cooldown for another " : StartVetoReason)
                        : D + p2.LabelShort + " can't join " + s.LabelShort + "'s group lovin': " + (name == "lover-gone" ? "not a lover"
                            : name == "lover-starving" ? "no lovin' chance: " + p2.LabelShort + " is starving" : "in a hospital bed");
                    string noOne = D + s.LabelShort + "'s group lovin' can't start: no partner can join.";
                    int refusedLines = stageMark.Count(m => m.text.StartsWith(refused, StringComparison.Ordinal));
                    int noOnes = stageMark.Count(m => m.text == noOne);
                    int errors = Errors(stageMark);
                    bool p2NoOutcome = p2.mindState.canLovinTick <= Now && !LovinMemory(p2);
                    Outcome(name + "-refused", !InLovin(s) && !InLovin(p2) && p2NoOutcome && refusedLines == 1 && noOnes == (starter ? 0 : 1) && errors == 0,
                        "after the job giver chose P1 and P2, P1 got up, then " + name + "; S " + JobOf(s) + ", P2 " + JobOf(p2) + " (no lovin' expected); P2 got no outcome: " + p2NoOutcome
                        + " (true expected); \"" + refused + "...\" logged " + refusedLines + " time(s) (1 expected), \"" + noOne + "\" " + noOnes + " (" + (starter ? 0 : 1) + " expected); "
                        + errors + " error(s) (0 expected)");
                    startVetoed = null;
                    if (!LovePartnerRelationUtility.LovePartnerRelationExists(s, p2)) s.relations.AddDirectRelation(PawnRelationDefOf.Lover, p2);
                    p2.needs.food.CurLevel = p2.needs.food.MaxLevel;
                    bedP2.Medical = false;
                    ResetRoom();
                    if (++refusal < refusals.Length) Next(Stage.WaitBedsRefuse);
                    else Next(Stage.WaitBedsInterrupt);
                    return;
                }

                case Stage.WaitBedsInterrupt:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    second = group.targetQueueA[1].Pawn;
                    foreach (Pawn p in new[] { s, first, second }) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    draftedS = false;
                    // Asking the second partner ends its job; that job's finish action drafts S, after the first has joined.
                    second.jobs.curDriver.AddFinishAction(_ =>
                    {
                        if (draftedS) return;
                        draftedS = true;
                        s.drafter.Drafted = true;
                    });
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.InterruptCheck);
                    return;
                }

                case Stage.InterruptCheck:
                {
                    if (t < 5) return;
                    string interrupted = D + s.LabelShort + "'s group lovin' can't start: " + s.LabelShort + " was interrupted while asking its partners, and is now ";
                    int lines = stageMark.Count(m => m.text.StartsWith(interrupted, StringComparison.Ordinal));
                    int errors = Errors(stageMark);
                    Pawn[] three = { s, first, second };
                    string outcomes = string.Join(", ", three.Where(p => LovinMemory(p) || p.mindState.canLovinTick > Now).Select(p => p.LabelShort));
                    Outcome("starter-interrupted", draftedS && s.Drafted && three.All(p => !InLovin(p)) && outcomes.Length == 0 && lines == 1 && errors == 0,
                        "the second partner's old job drafted S (" + draftedS + ") after the first, " + first.LabelShort + ", had joined; then S " + JobOf(s) + " (drafted: " + s.Drafted + "), the first "
                        + JobOf(first) + ", the second " + JobOf(second) + " (no lovin' expected); got an outcome (lovin' memory or cooldown): " + (outcomes.Length == 0 ? "no one" : outcomes)
                        + " (no one expected); \"" + interrupted + "...\" logged " + lines + " time(s) (1 expected); " + errors + " error(s) (0 expected)");
                    s.drafter.Drafted = false;
                    ResetRoom();
                    Next(Stage.WaitBedsWalker);
                    return;
                }

                case Stage.WaitBedsWalker:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    second = group.targetQueueA[1].Pawn;
                    ClearLovinMemories(s, first, second);
                    // Stunned, the second partner takes its new job but can't get to its bed's lovin' step until the stun ends.
                    second.stances.stunner.StunFor(StunTicks, null, addBattleLog: false, showMote: false);
                    earlySeen = false;
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.WalkerCheck);
                    return;
                }

                case Stage.WalkerCheck:
                {
                    if (!earlySeen)
                    {
                        if (t < 5) return;
                        earlySeen = true;
                        earlyJob = JobOf(second);
                        // Drafting S ends the group while the second partner is still on its way.
                        s.drafter.Drafted = true;
                        return;
                    }
                    if (t < StunTicks + 30) return;
                    string ended = D + s.LabelShort + "'s group lovin' ends with " + first.LabelShort;
                    string endLine = stageMark.Last(D, s.LabelShort + "'s group lovin' ends with ");
                    bool firstOnly = endLine.StartsWith(ended + ";", StringComparison.Ordinal) || endLine == ended + ".";
                    string aboutSecond = string.Join(", ", new[] { s, first }.Where(p => LovinMemoryWith(p, second)).Select(p => p.LabelShort));
                    bool eachOther = LovinMemoryWith(s, first) && LovinMemoryWith(first, s);
                    int errors = Errors(stageMark);
                    Outcome("walker-gets-no-outcome", earlyJob == "SRL_Lovin_Group_Secondary" && firstOnly && aboutSecond.Length == 0 && eachOther && !LovinMemory(second) && errors == 0,
                        "the second partner, " + second.LabelShort + ", joined while stunned (" + earlyJob + "; SRL_Lovin_Group_Secondary expected), and S was drafted before it got to its bed; "
                        + "end message: \"" + endLine + "\" (the first, " + first.LabelShort + ", only expected); a lovin' memory with the second: " + (aboutSecond.Length == 0 ? "no one" : aboutSecond)
                        + " (no one expected); S and the first with each other: " + eachOther + " (true expected); the second has one: " + LovinMemory(second) + " (false expected); "
                        + errors + " error(s) (0 expected)");
                    s.drafter.Drafted = false;
                    ResetRoom();
                    groupEvent = 0;
                    Next(Stage.WaitBedsGroupEvent);
                    return;
                }

                case Stage.WaitBedsGroupEvent:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    second = group.targetQueueA[1].Pawn;
                    ClearLovinMemories(s, first, second);
                    Pawn leaver = groupEvents[groupEvent] == "starter" ? s : second;
                    ReservationsPatches.Watch(s, () => leaver.drafter.Drafted = true);
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.GroupEventCheck);
                    return;
                }

                case Stage.GroupEventCheck:
                {
                    if (t < 5) return;
                    int events = ReservationsPatches.Stop();
                    string startedLine = D + s.LabelShort + " starts group lovin' with ";
                    int starts = stageMark.Count(m => m.text.StartsWith(startedLine, StringComparison.Ordinal));
                    Pawn[] three = { s, first, second };
                    string outcomes = string.Join(", ", three.Where(p => LovinMemory(p) || p.mindState.canLovinTick > Now).Select(p => p.LabelShort));
                    int errors = Errors(stageMark);
                    if (groupEvents[groupEvent] == "starter")
                    {
                        Outcome("group-event-starter-left", s.Drafted && three.All(p => !InLovin(p)) && events == 1 && starts == 0 && outcomes.Length == 0 && errors == 0,
                            "the hook drafted S at its group's first InitiatedLovin; S " + JobOf(s) + " (drafted: " + s.Drafted + "), the first " + JobOf(first) + ", the second " + JobOf(second)
                            + " (no lovin' expected); InitiatedLovin recorded for S " + events + " time(s) (1 expected); \"" + startedLine + "...\" logged " + starts + " time(s) (0 expected); "
                            + "got an outcome (lovin' memory or cooldown): " + (outcomes.Length == 0 ? "no one" : outcomes) + " (no one expected); " + errors + " error(s) (0 expected)");
                        s.drafter.Drafted = false;
                    }
                    else
                    {
                        string started = stageMark.Last(D, s.LabelShort + " starts group lovin' with ");
                        // ", for " ends the list of partners; a comma alone could be followed by another name.
                        bool firstOnly = started.StartsWith(startedLine + first.LabelShort + ", for ", StringComparison.Ordinal);
                        bool groupGoesOn = JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(first) == "SRL_Lovin_Group_Secondary";
                        Outcome("group-event-partner-left", second.Drafted && !InLovin(second) && groupGoesOn && events == 1 && starts == 1 && firstOnly && outcomes.Length == 0 && errors == 0,
                            "the hook drafted the second partner, " + second.LabelShort + ", at the group's first InitiatedLovin, the first partner's; the second " + JobOf(second) + " (drafted: "
                            + second.Drafted + "; out of lovin' expected); S " + JobOf(s) + ", the first " + JobOf(first) + " (the group going on expected); InitiatedLovin recorded for S "
                            + events + " time(s) (1 expected); start message: \"" + started + "\", logged " + starts + " time(s) (once, with the first, " + first.LabelShort + ", only expected); "
                            + "got an outcome (lovin' memory or cooldown): " + (outcomes.Length == 0 ? "no one" : outcomes) + " (no one expected); " + errors + " error(s) (0 expected)");
                        second.drafter.Drafted = false;
                    }
                    ResetRoom();
                    if (++groupEvent < groupEvents.Length) Next(Stage.WaitBedsGroupEvent);
                    else
                    {
                        pairEvent = 0;
                        Next(Stage.WaitBedsPairEvent);
                    }
                    return;
                }

                case Stage.WaitBedsPairEvent:
                {
                    if (!AllInBed(t)) return;
                    GeneDef bonding = ModsConfig.BiotechActive ? DefDatabase<GeneDef>.GetNamedSilentFail("PsychicBonding") : null;
                    if (bonding == null || p2.genes == null)
                    {
                        foreach (string name in pairEvents) Log.Message(P + "TEST pair-event-" + name + "-left SKIP: Biotech isn't active");
                        arrival = 0;
                        Next(Stage.WaitBedsArrive);
                        return;
                    }
                    Job group = GroupJob();
                    if (group == null) return;
                    ClearLovinMemories(s, p2);
                    // P1 gets up after the job giver chose it, so S and P2 try lovin' as a pair.
                    GetUp(p1, bedP1);
                    bondGene = p2.genes.AddGene(bonding, xenogene: true);
                    Pawn leaver = pairEvents[pairEvent] == "starter" ? s : p2;
                    ReservationsPatches.Watch(s, () => leaver.drafter.Drafted = true);
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.PairEventCheck);
                    return;
                }

                case Stage.PairEventCheck:
                {
                    if (t < 5) return;
                    int events = ReservationsPatches.Stop();
                    string name = pairEvents[pairEvent];
                    Pawn leaver = name == "starter" ? s : p2;
                    string bonds = Bonds(s, p1, p2);
                    int errors = Errors(stageMark);
                    Outcome("pair-event-" + name + "-left", events == 1 && leaver.Drafted && !InLovin(leaver) && bonds.Length == 0 && errors == 0,
                        "with only P2 left, S and P2 tried lovin' as a pair, and the hook drafted " + (name == "starter" ? "S" : "P2") + " at its InitiatedLovin (" + events
                        + " recorded for S; 1 expected); then S " + JobOf(s) + ", P2 " + JobOf(p2) + " (the drafted one out of lovin' expected); psychic bonds among S, P1 and P2: "
                        + (bonds.Length == 0 ? "none" : bonds) + " (none expected); " + errors + " error(s) (0 expected)");
                    leaver.drafter.Drafted = false;
                    p2.genes.RemoveGene(bondGene);
                    ResetRoom();
                    if (++pairEvent < pairEvents.Length) Next(Stage.WaitBedsPairEvent);
                    else
                    {
                        arrival = 0;
                        Next(Stage.WaitBedsArrive);
                    }
                    return;
                }

                case Stage.WaitBedsArrive:
                {
                    if (!AllInBed(t)) return;
                    GeneDef bonding = ModsConfig.BiotechActive ? DefDatabase<GeneDef>.GetNamedSilentFail("PsychicBonding") : null;
                    if (bonding == null)
                    {
                        foreach (string test in new[] { "no-bond-before-arrival", "no-bond-if-never-arrived", "bond-on-arrival" })
                            Log.Message(P + "TEST " + test + " SKIP: Biotech isn't active");
                        Next(Stage.WaitBedsPairInterrupt);
                        return;
                    }
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    second = group.targetQueueA[1].Pawn;
                    if (second.genes == null) throw new Exception("the second partner has no genes");
                    bondGene = second.genes.AddGene(bonding, xenogene: true);
                    // Stunned, the second partner takes its new job but can't start any of its steps until the stun ends.
                    second.stances.stunner.StunFor(StunTicks, null, addBattleLog: false, showMote: false);
                    earlySeen = false;
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.ArriveCheck);
                    return;
                }

                case Stage.ArriveCheck:
                {
                    string name = arrivals[arrival];
                    if (!earlySeen)
                    {
                        if (t < 5) return;
                        earlySeen = true;
                        earlyJob = JobOf(second);
                        earlyBonds = Bonds(s, first, second);
                        if (name == "drafted") second.drafter.Drafted = true;
                        if (name == "arrives")
                            Outcome("no-bond-before-arrival", earlyJob == "SRL_Lovin_Group_Secondary" && second.stances.stunner.Stunned && earlyBonds.Length == 0,
                                "the second partner, " + second.LabelShort + ", with the psychic-bonding gene, joined while stunned: " + earlyJob + " (SRL_Lovin_Group_Secondary expected), stunned "
                                + second.stances.stunner.Stunned + "; psychic bonds among S and the two before it got to its bed: " + (earlyBonds.Length == 0 ? "none" : earlyBonds) + " (none expected)");
                        return;
                    }
                    if (t < StunTicks + 30) return;
                    string bonds = Bonds(s, first, second);
                    int errors = Errors(stageMark);
                    if (name == "drafted")
                    {
                        Outcome("no-bond-if-never-arrived", earlyJob == "SRL_Lovin_Group_Secondary" && !InLovin(second) && earlyBonds.Length == 0 && bonds.Length == 0 && errors == 0,
                            "the second partner, " + second.LabelShort + ", with the psychic-bonding gene, joined while stunned (" + earlyJob + "; SRL_Lovin_Group_Secondary expected), and was drafted "
                            + "before it got to its bed; now " + JobOf(second) + " (no lovin' expected); psychic bonds among S and the two: before " + (earlyBonds.Length == 0 ? "none" : earlyBonds)
                            + ", now " + (bonds.Length == 0 ? "none" : bonds) + " (none expected); " + errors + " error(s) (0 expected)");
                        second.drafter.Drafted = false;
                        second.genes.RemoveGene(bondGene);
                    }
                    else
                    {
                        string expected = second.LabelShort + "-" + s.LabelShort;
                        bool bonded = bonds.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries).Contains(expected);
                        Outcome("bond-on-arrival", JobOf(second) == "SRL_Lovin_Group_Secondary" && JobOf(s) == "SRL_Lovin_Group_Primary" && bonded && errors == 0,
                            "the second partner, " + second.LabelShort + ", with the psychic-bonding gene, joined while stunned and got to its bed once the stun ended; S " + JobOf(s) + ", the second "
                            + JobOf(second) + " (both in the group expected); psychic bonds among S and the two: " + (bonds.Length == 0 ? "none" : bonds) + " (" + expected + " expected); "
                            + errors + " error(s) (0 expected)");
                        // The bond and the gene stay: removing the gene would tear the bond. No later stage looks at bonds.
                    }
                    ResetRoom();
                    if (++arrival < arrivals.Length) Next(Stage.WaitBedsArrive);
                    else Next(Stage.WaitBedsPairInterrupt);
                    return;
                }

                case Stage.WaitBedsPairInterrupt:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    foreach (Pawn p in new[] { s, p2 }) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    // P1 gets up after the job giver chose it, so S and P2 try lovin' as a pair; asking P2 ends its job,
                    // whose finish action drafts S.
                    GetUp(p1, bedP1);
                    draftedS = false;
                    p2.jobs.curDriver.AddFinishAction(_ =>
                    {
                        if (draftedS) return;
                        draftedS = true;
                        s.drafter.Drafted = true;
                    });
                    stageMark = new SRLLogMark();
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.PairInterruptCheck);
                    return;
                }

                case Stage.PairInterruptCheck:
                {
                    if (t < 5) return;
                    string interrupted = D + s.LabelShort + "'s lovin' with " + p2.LabelShort + " can't start: " + s.LabelShort + " was interrupted while asking " + p2.LabelShort + ", and is now ";
                    int lines = stageMark.Count(m => m.text.StartsWith(interrupted, StringComparison.Ordinal));
                    int errors = Errors(stageMark);
                    Pawn[] two = { s, p2 };
                    string outcomes = string.Join(", ", two.Where(p => LovinMemory(p) || p.mindState.canLovinTick > Now).Select(p => p.LabelShort));
                    Outcome("pair-starter-interrupted", draftedS && s.Drafted && two.All(p => !InLovin(p)) && outcomes.Length == 0 && lines == 1 && errors == 0,
                        "with only P2 left, S and P2 tried lovin' as a pair, and P2's old job drafted S (" + draftedS + "); then S " + JobOf(s) + " (drafted: " + s.Drafted + "), P2 " + JobOf(p2)
                        + " (no lovin' expected); got an outcome (lovin' memory or cooldown): " + (outcomes.Length == 0 ? "no one" : outcomes) + " (no one expected); \"" + interrupted
                        + "...\" logged " + lines + " time(s) (1 expected); " + errors + " error(s) (0 expected)");
                    s.drafter.Drafted = false;
                    ResetRoom();
                    groupEnd = 0;
                    Next(Stage.WaitBedsGroupEnd);
                    return;
                }

                case Stage.WaitBedsGroupEnd:
                {
                    if (!AllInBed(t)) return;
                    Job group = GroupJob();
                    if (group == null) return;
                    first = group.targetQueueA[0].Pawn;
                    second = group.targetQueueA[1].Pawn;
                    ClearLovinMemories(s, first, second);
                    stageMark = new SRLLogMark();
                    stageErrors0 = ErrorWatch.Errors;
                    stageAccepted0 = ErrorWatch.Accepted;
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.GroupEndRunning);
                    return;
                }

                // Once both partners lie in their beds' lovin' step, the group ends: its time runs out a few ticks
                // later, or S is drafted now.
                case Stage.GroupEndRunning:
                {
                    if (t < 10) return;
                    if (JobOf(s) != "SRL_Lovin_Group_Primary" || !ReachedBed(first) || !ReachedBed(second))
                    {
                        if (t < 300) return;
                        Finish("group-end: S's group with " + first.LabelShort + " and " + second.LabelShort + " didn't get going: S " + JobOf(s) + ", the first " + JobOf(first)
                               + " (reached its bed: " + ReachedBed(first) + "), the second " + JobOf(second) + " (reached its bed: " + ReachedBed(second) + ")");
                        return;
                    }
                    finishedFor.Clear();
                    draftedAtEnd = false;
                    endMode = groupEnds[groupEnd];
                    // The pawns whose lovin' job the callback ends inside the game's cleanup of it, with that job's driver.
                    if (endMode == "nested") ErrorWatch.Open((s, "JobDriver_Lovin_Group_Primary"));
                    else if (endMode == "self")
                        ErrorWatch.Open((s, "JobDriver_Lovin_Group_Primary"), (first, "JobDriver_Lovin_Group_Secondary"), (second, "JobDriver_Lovin_Group_Secondary"));
                    watchingEnd = true;
                    if (endMode == "drafted")
                    {
                        s.drafter.Drafted = true;
                    }
                    else
                    {
                        s.jobs.curDriver.GetType().GetField("ticksLeft", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s.jobs.curDriver, 3);
                    }
                    Next(Stage.GroupEndCheck);
                    return;
                }

                case Stage.GroupEndCheck:
                {
                    if (t < 10) return;
                    watchingEnd = false;
                    string mode = groupEnds[groupEnd];
                    Pawn[] members = { s, first, second };
                    ErrorWatch.Close();
                    int errors = ErrorWatch.Errors - stageErrors0, cleanupErrors = ErrorWatch.Accepted - stageAccepted0;
                    string OutcomeLine(Pawn p) => p.LabelShort + "'s group lovin' outcomes.";
                    bool givenOnce = members.All(p => finishedFor.Count(q => q == p) == 1 && Lines(stageMark, OutcomeLine(p)) == 1);
                    string once = string.Join(", ", members.Select(p => p.LabelShort + " " + finishedFor.Count(q => q == p) + "/" + Lines(stageMark, OutcomeLine(p))));
                    // Under the default Everyone setting each member gets the full outcome with each of the others.
                    string missing = string.Join(", ", members.SelectMany(a => members.Where(b => b != a && !LovinMemoryWith(a, b)).Select(b => a.LabelShort + " with " + b.LabelShort)));
                    string noCooldown = string.Join(", ", members.Where(p => p.mindState.canLovinTick <= Now).Select(p => p.LabelShort));
                    Pawn[] drafted = mode == "self" ? members : mode == "time" ? new[] { second } : new[] { s, second };
                    // Ending a pawn's job from its own lovin' toil's finish actions makes the game log an error of its own.
                    bool errorsOk = mode == "time" || mode == "drafted" ? errors == 0 : errors == cleanupErrors;
                    string name = mode == "time" ? "group-end-partner-taken" : mode == "drafted" ? "group-interrupted-partner-taken"
                        : mode == "nested" ? "group-end-nested-callbacks" : "group-end-self-drafted";
                    string how = mode == "time" ? "as its time ran out, and the test's lovin'-finished callback drafted the second as S's outcomes were given"
                        : mode == "drafted" ? "as S was drafted, and the test's lovin'-finished callback drafted the second as S's outcomes were given"
                        : mode == "nested" ? "as its time ran out, and the test's lovin'-finished callback drafted the second as S's outcomes were given, and S as the second's were"
                        : "as its time ran out, and the test's lovin'-finished callback drafted each pawn it was called for";
                    Outcome(name, draftedAtEnd && drafted.All(p => p.Drafted) && members.All(p => !InLovin(p)) && givenOnce && missing.Length == 0 && noCooldown.Length == 0 && errorsOk,
                        "S's group with the first, " + first.LabelShort + ", and the second, " + second.LabelShort + ", ended " + how + " (" + draftedAtEnd + "); drafted: "
                        + string.Join(", ", members.Where(p => p.Drafted).Select(p => p.LabelShort)) + " (" + string.Join(", ", drafted.Select(p => p.LabelShort)) + " expected); S " + JobOf(s)
                        + ", the first " + JobOf(first) + ", the second " + JobOf(second) + " (no lovin' expected); callbacks asked / outcome lines logged: " + once
                        + " (1/1 each expected); lovin' memories missing: " + (missing.Length == 0 ? "none" : missing) + " (none expected); not on cooldown: "
                        + (noCooldown.Length == 0 ? "no one" : noCooldown) + " (no one expected); " + errors + " error(s), " + cleanupErrors + " of them the game's as it cleared a job ended this way ("
                        + (mode == "time" || mode == "drafted" ? "0 expected" : "only those expected") + ")");
                    foreach (Pawn p in members) p.drafter.Drafted = false;
                    ResetRoom();
                    if (++groupEnd < groupEnds.Length) Next(Stage.WaitBedsGroupEnd);
                    else Next(Stage.WaitBedsPairChoice);
                    return;
                }

                case Stage.WaitBedsPairChoice:
                {
                    if (!AllInBed(t)) return;
                    s.mindState.canLovinTick = 0;
                    p2.mindState.canLovinTick = 0;
                    SRLLogMark mark = new SRLLogMark();
                    List<Job> jobs = Enumerable.Range(0, 30).Select(_ => GiveLovinJob(s, 0)).ToList();
                    HoldOffLovin();
                    int withP2 = jobs.Count(j => j?.def.defName == "SRL_Lovin_Standard" && j.targetA.Pawn == p2);
                    string LeftOut(Pawn p) => D + s.LabelShort + " starts no lovin' with " + p.LabelShort + ": they are on lovin' cooldown for another ";
                    int p1Lines = mark.Count(m => m.text.StartsWith(LeftOut(p1), StringComparison.Ordinal));
                    int xLines = mark.Count(m => m.text.StartsWith(LeftOut(x), StringComparison.Ordinal));
                    int errors = Errors(mark);
                    Outcome("pair-chooses-free-lover", withP2 == 30 && p1Lines == 30 && xLines == 30 && errors == 0,
                        "30 calls of the job giver for S, with group lovin' never rolled, while its lovers P1 and X are on cooldown and P2 is free: " + withP2
                        + " gave S lovin' with P2 (30 expected; the rest: " + string.Join(", ", jobs.Where(j => !(j?.def.defName == "SRL_Lovin_Standard" && j.targetA.Pawn == p2))
                            .GroupBy(j => j == null ? "null" : j.def.defName + " with " + j.targetA.Pawn?.LabelShort).Select(g => g.Key + " x" + g.Count()))
                        + "); \"" + LeftOut(p1) + "...\" logged " + p1Lines + " time(s), and the same for X " + xLines + " time(s) (30 each expected); " + errors + " error(s) (0 expected)");
                    Next(Stage.WaitBedsPairSelf);
                    return;
                }

                // S and P2 have lovin' as a pair (P1 and X are still on cooldown); once it has started, S's time runs
                // out a few ticks later, and the test's lovin'-finished callback drafts each pawn it is called for.
                case Stage.WaitBedsPairSelf:
                {
                    if (!AllInBed(t)) return;
                    s.mindState.canLovinTick = 0;
                    p2.mindState.canLovinTick = 0;
                    Job pair = GiveLovinJob(s, 0);
                    if (pair?.def.defName != "SRL_Lovin_Standard" || pair.targetA.Pawn != p2)
                    {
                        Finish("pair-self: S got no lovin' job with P2 as a pair: " + (pair == null ? "null" : pair.def.defName + " with " + pair.targetA.Pawn?.LabelShort));
                        return;
                    }
                    ClearLovinMemories(s, p2);
                    stageMark = new SRLLogMark();
                    stageErrors0 = ErrorWatch.Errors;
                    stageAccepted0 = ErrorWatch.Accepted;
                    s.jobs.StartJob(pair, JobCondition.InterruptForced);
                    Next(Stage.PairSelfRunning);
                    return;
                }

                case Stage.PairSelfRunning:
                {
                    if (t < 10) return;
                    JobDriver driver = s.jobs.curDriver;
                    FieldInfo startedField = driver?.GetType().GetField("lovinStarted", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (JobOf(s) != "SRL_Lovin_Standard" || JobOf(p2) != "SRL_Lovin_Standard" || startedField == null || !(bool)startedField.GetValue(driver))
                    {
                        if (t < 300) return;
                        Finish("pair-self: S's lovin' with P2 didn't get going: S " + JobOf(s) + ", P2 " + JobOf(p2));
                        return;
                    }
                    finishedFor.Clear();
                    draftedAtEnd = false;
                    endMode = "self";
                    ErrorWatch.Open((s, "JobDriver_Lovin_Standard"), (p2, "JobDriver_Lovin_Standard"));
                    watchingEnd = true;
                    driver.GetType().GetField("ticksLeft", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(driver, 3);
                    Next(Stage.PairSelfCheck);
                    return;
                }

                case Stage.PairSelfCheck:
                {
                    if (t < 10) return;
                    watchingEnd = false;
                    Pawn[] two = { s, p2 };
                    ErrorWatch.Close();
                    int errors = ErrorWatch.Errors - stageErrors0, cleanupErrors = ErrorWatch.Accepted - stageAccepted0;
                    string OutcomeLine(Pawn p) => p.LabelShort + " gets lovin' with " + (p == s ? p2 : s).LabelShort + ": ";
                    bool givenOnce = two.All(p => finishedFor.Count(q => q == p) == 1 && Lines(stageMark, OutcomeLine(p)) == 1);
                    string once = string.Join(", ", two.Select(p => p.LabelShort + " " + finishedFor.Count(q => q == p) + "/" + Lines(stageMark, OutcomeLine(p))));
                    bool memories = LovinMemoryWith(s, p2) && LovinMemoryWith(p2, s);
                    Outcome("pair-end-self-drafted",
                        draftedAtEnd && two.All(p => p.Drafted && !InLovin(p) && p.mindState.canLovinTick > Now) && givenOnce && memories && errors == cleanupErrors,
                        "S's lovin' with P2 as a pair ended as its time ran out, and the test's lovin'-finished callback drafted each pawn it was called for (" + draftedAtEnd + "); S " + JobOf(s)
                        + " (drafted: " + s.Drafted + "), P2 " + JobOf(p2) + " (drafted: " + p2.Drafted + "; both drafted, out of lovin', expected); callbacks asked / outcome lines logged: " + once
                        + " (1/1 each expected); lovin' memories, S with P2: " + LovinMemoryWith(s, p2) + ", P2 with S: " + LovinMemoryWith(p2, s) + "; on cooldown, S: " + (s.mindState.canLovinTick > Now)
                        + ", P2: " + (p2.mindState.canLovinTick > Now) + " (all expected); " + errors + " error(s), " + cleanupErrors + " of them the game's as it cleared a job ended this way (only those expected)");
                    foreach (Pawn p in two) p.drafter.Drafted = false;
                    ResetRoom();
                    Next(Stage.WaitBedsShared);
                    return;
                }

                case Stage.WaitBedsShared:
                {
                    if (t < 30 || (new[] { tp, sp, lp }.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    foreach (Pawn p in new[] { tp, sp, lp }) p.mindState.canLovinTick = 0;
                    Job group = GiveLovinJob(tp, 100);
                    List<Pawn> partners = group?.targetQueueA?.Select(q => q.Pawn).ToList() ?? new List<Pawn>();
                    if (group?.def.defName != "SRL_Lovin_Group_Primary" || !partners.Contains(sp) || !partners.Contains(lp))
                    {
                        Finish("T got no group lovin' job with SP and L: " + (group?.def.defName ?? "null") + " with " + Names(group?.targetQueueA));
                        return;
                    }
                    GetUp(lp, bedL);
                    stageMark = new SRLLogMark();
                    tp.jobs.StartJob(group, JobCondition.InterruptForced);
                    Next(Stage.SharedCheck);
                    return;
                }

                case Stage.SharedCheck:
                {
                    if (t < 5) return;
                    string onlyOne = D + tp.LabelShort + "'s group lovin' can't start: only " + sp.LabelShort + " can still join, so the two try lovin' as a pair.";
                    string vanilla = D + tp.LabelShort + " shares a bed with " + sp.LabelShort + ", so vanilla's lovin' job giver decides: it gives vanilla's lovin' job.";
                    int onlyOnes = stageMark.Count(m => m.text == onlyOne);
                    int vanillas = stageMark.Count(m => m.text == vanilla);
                    int errors = Errors(stageMark);
                    bool pair = JobOf(tp) == "Lovin" && tp.CurJob.targetA.Thing == sp && JobOf(sp) == "Lovin" && sp.CurJob.targetA.Thing == tp;
                    Outcome("one-left-pair-job", pair && JobOf(lp) == "Wait" && onlyOnes == 1 && vanillas == 1 && errors == 0,
                        "L got up after the job giver chose SP and L; then T " + JobOf(tp) + " with " + tp.CurJob?.targetA.Thing?.LabelShort + ", SP " + JobOf(sp) + " with "
                        + sp.CurJob?.targetA.Thing?.LabelShort + " (vanilla's Lovin with each other expected), L " + JobOf(lp) + "; \"" + onlyOne + "\" logged " + onlyOnes
                        + " time(s), \"" + vanilla + "\" " + vanillas + " (1 and 1 expected); " + errors + " error(s) (0 expected)");
                    LieDown(tp, bedT);
                    LieDown(sp, bedT);
                    LieDown(lp, bedL);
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
                    Log.Message(P + "afterward: S " + JobOf(s) + ", P2 " + JobOf(p2) + ", X " + JobOf(x));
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
                    int noBedLines = runMark.Count(m => m.text.Contains(NoBedReason));
                    Outcome("partner-check-sees-starter-in-bed", checkCalls > 0 && checkNoBed == 0 && noBedLines == 0,
                        "the test's partner check was asked " + checkCalls + " time(s) (some expected); the starter had no bed in " + checkNoBed + " of them (0 expected); \""
                        + NoBedReason + "\" logged " + noBedLines + " time(s) (0 expected)");
                    int starts = DurationRolls.GroupStarts + DurationRolls.PairStarts;
                    Outcome("duration-rolled-at-start", starts > 0 && DurationRolls.Rolls == starts,
                        "this mod rolled a lovin' duration " + DurationRolls.Rolls + " time(s), and logged " + DurationRolls.GroupStarts + " start(s) of group lovin' and "
                        + DurationRolls.PairStarts + " of lovin' between two pawns (expected one roll for each start, and none for a group start that was called off or turned to lovin' as a pair)");
                    int unexpected = ErrorWatch.Errors - ErrorWatch.Accepted;
                    Outcome("no-errors", unexpected == 0, ErrorWatch.Errors + " error(s) logged during the run, counted as the game logged them; " + ErrorWatch.Accepted
                        + " of them the game's own as it cleared a lovin' job that the test's callback ended, in the stages that do so; " + unexpected + " other(s) (0 expected)"
                        + (unexpected > 0 ? ": " + ErrorWatch.Unexpected(3) : ""));
                    // The runner excuses this many of the game's records of those errors in its log, and no other error record.
                    Log.Message(P + "expected error records: " + ErrorWatch.Accepted);
                    Finish("all stages ran");
                    return;
                }
            }
        }

        // Counts the errors logged after the scenario starts, as the game logs them: the game keeps only its last 1,000
        // log messages, so a count read from those at the end could miss some. A stage that has the test's callback end
        // pawns' lovin' jobs inside the game's cleanup of them opens a window for those pawns. Clearing such a job
        // returns its toils to the game's pool while their finish actions still run, and Toil.Cleanup throws. While the
        // window is open, such an error is accepted once per pawn, when it is that in full: the game's header for an
        // exception in that pawn's lovin' job, at its lovin' toil (index 3), then a NullReferenceException whose first
        // stack frame is Toil.Cleanup. Every other error is unexpected.
        private static class ErrorWatch
        {
            private static readonly object gate = new object();
            private static readonly FieldInfo gameQueue = AccessTools.Field(typeof(Log), "messageQueue");
            private static readonly string[] headers = { "Exception in JobDriver fixed tick ", "Exception in CheckCurrentToilEndOrFail " };
            // The open window: each pawn, and the end of the header the game gives its error, from "for pawn".
            private static List<(Pawn pawn, string tail)> window;
            private static readonly HashSet<Pawn> accepted = new HashSet<Pawn>();
            private static readonly List<string> unexpected = new List<string>();
            private static int errors, acceptedCount;

            internal static int Errors { get { lock (gate) return errors; } }
            internal static int Accepted { get { lock (gate) return acceptedCount; } }

            // The first lines of the first `max` unexpected errors.
            internal static string Unexpected(int max)
            {
                lock (gate) return string.Join(" || ", unexpected.Take(max));
            }

            internal static void Install()
            {
                MethodInfo target = AccessTools.Method(typeof(LogMessageQueue), nameof(LogMessageQueue.Enqueue), new[] { typeof(LogMessage), typeof(bool).MakeByRefType() });
                new Harmony("srltest.reservations.errors").Patch(target, postfix: new HarmonyMethod(typeof(ErrorWatch), nameof(Postfix)));
            }

            // Opens the window for these pawns, each with the type name of its lovin' job's driver.
            internal static void Open(params (Pawn pawn, string driver)[] pawns)
            {
                lock (gate)
                {
                    window = pawns.Select(p => (p.pawn, "for pawn " + p.pawn.ToStringSafe() + " driver=" + p.driver + " (toilIndex=3)")).ToList();
                    accepted.Clear();
                }
            }

            internal static void Close()
            {
                lock (gate) window = null;
            }

            private static void Postfix(LogMessageQueue __instance, LogMessage msg)
            {
                if (msg.type != LogMessageType.Error || __instance != gameQueue.GetValue(null)) return;
                lock (gate)
                {
                    errors++;
                    if (Accept(msg.text)) acceptedCount++;
                    else unexpected.Add((msg.text ?? "").Split('\n')[0]);
                }
            }

            private static bool Accept(string text)
            {
                if (window == null || text == null) return false;
                string[] lines = text.Split('\n');
                if (lines.Length < 3 || !lines[1].StartsWith("System.NullReferenceException:", StringComparison.Ordinal)) return false;
                string frame = lines.Skip(2).Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("at ", StringComparison.Ordinal));
                if (frame == null || !(frame.StartsWith("at Verse.AI.Toil.Cleanup(", StringComparison.Ordinal) || frame.StartsWith("at Verse.AI.Toil.Cleanup (", StringComparison.Ordinal))) return false;
                string header = lines[0].TrimEnd('\r');
                foreach ((Pawn pawn, string tail) in window)
                {
                    if (accepted.Contains(pawn)) continue;
                    foreach (string start in headers)
                    {
                        string expected = start + tail;
                        // The game adds the job when the driver still has it.
                        if (header == expected || header.StartsWith(expected + " driver.job=(", StringComparison.Ordinal))
                        {
                            accepted.Add(pawn);
                            return true;
                        }
                    }
                }
                return false;
            }
        }

        // The test's count of this mod's lovin' duration rolls (SRL_LovinUtility.RandomLovinDurationTicks) and of the
        // lovin' starts it logs right after rolling, group and pair.
        private static class DurationRolls
        {
            internal static int Rolls, GroupStarts, PairStarts;

            internal static void Apply()
            {
                Harmony harmony = new Harmony("srltest.reservations.durations");
                harmony.Patch(AccessTools.Method(ModType("SameRoomLovin.SRL_LovinUtility"), "RandomLovinDurationTicks"), postfix: new HarmonyMethod(typeof(DurationRolls), nameof(Rolled)));
                harmony.Patch(AccessTools.Method(ModType("SameRoomLovin.SRL_Diagnostics"), "Write"), postfix: new HarmonyMethod(typeof(DurationRolls), nameof(Written)));
            }

            private static void Rolled() => Rolls++;

            private static void Written(string text)
            {
                if (text.Contains(" starts group lovin' with ")) GroupStarts++;
                else if (text.Contains(" starts lovin' with ")) PairStarts++;
            }
        }

        // The test's hook on vanilla's history events: counts the InitiatedLovin events of the watched pawn, and runs the
        // watched action once, at that pawn's first InitiatedLovin, as another mod's callback could.
        private static class ReservationsPatches
        {
            private static Pawn doer;
            private static Action atFirstEvent;
            private static int events;

            internal static void Apply()
            {
                MethodInfo target = typeof(HistoryEventsManager).GetMethod("RecordEvent", new[] { typeof(HistoryEvent), typeof(bool) });
                new Harmony("srltest.reservations").Patch(target, postfix: new HarmonyMethod(typeof(ReservationsPatches), nameof(Postfix)));
            }

            internal static void Watch(Pawn pawn, Action action)
            {
                doer = pawn;
                atFirstEvent = action;
                events = 0;
            }

            // Stops watching; how many InitiatedLovin events the watched pawn had.
            internal static int Stop()
            {
                doer = null;
                atFirstEvent = null;
                return events;
            }

            private static void Postfix(HistoryEvent historyEvent)
            {
                if (doer == null || historyEvent.def != HistoryEventDefOf.InitiatedLovin) return;
                // Another pawn's event neither counts nor uses up the action.
                if (!historyEvent.args.TryGetArg(HistoryEventArgsNames.Doer, out Pawn by) || by != doer) return;
                events++;
                Action action = atFirstEvent;
                atFirstEvent = null;
                action?.Invoke();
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
