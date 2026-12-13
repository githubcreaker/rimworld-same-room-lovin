using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Ideology's physical love precepts and the mod's two settings for them. Vanilla's lovin' needs a shared bed, and the
    // game lets two pawns share a bed only when both ideoligions allow it. With the Ideoligions setting on "follow bed
    // sharing", this mod's lovin' in separate beds follows the same rule, between the starter and each partner and
    // between group members who get lovin' outcomes with each other; on "avoid penalized lovin'", it also leaves out
    // lovin' that an ideoligion penalizes; on "ignore" (the default), it does neither. S lies in a single bed in a room
    // with its spouses W1 and W2 and its lover L, each in a single bed. S, W1 and W2 follow the colony's ideoligion; L
    // follows another, so the two can differ. The test sets each one's physical love precept.
    //   ideoligions-ignored-by-default: the settings default to ignoring ideoligions and recording the events their
    //     precepts react to. With both spouse only (strict), the room search finds W1, W2 and L. The checks below
    //     follow bed sharing, until the penalty runs.
    //   spouse-only-lover-ruled-out: both spouse only (strict). The room search finds W1 and W2, not L, and the room
    //     check names both pawns' precepts.
    //   spouse-only-pair-never-lover: the same, at a group chance of 0%: every job is this mod's pair job with a spouse.
    //   co-spouses-everyone-pair: the same, at 100%, with outcomes for everyone: the second spouse can't join, as the
    //     two spouses aren't each other's, so S tries lovin' as a pair with the first.
    //   co-spouses-lovers-only-group: with outcomes only between lovers, the two spouses get none with each other, so
    //     both join the group.
    //   free-group: both free: W1, W2 and L all join, with outcomes for everyone.
    //   prohibited-no-partners: both prohibited: no partner at all, spouses included, and no job.
    //   mixed-ideoligions: S's free, L's spouse only: L is ruled out, and the reason names L's precept only.
    //   start-recheck: the group is chosen with both free, then both turn spouse only before it starts. As it starts, L
    //     and the second spouse can't join, so S and the first spouse try lovin' as a pair.
    //   lovers-only-group-runs: spouse only, outcomes only between lovers, with L off cooldown too: the group is W1 and
    //     W2 only, it runs to its end, and S gets lovin' with both. Whoever the job giver chose, the group runs, so a
    //     lover let in by mistake gets its lovin' and its precept's penalty.
    //   lovers-only-group-kept: 30 ticks into that group, outcomes turn to everyone. The group keeps the setting it
    //     started with, under which W1 and W2 were let in together: they get nothing with each other, and the
    //     diagnostic log says so for both. Under the new setting they would have lovin' their precept forbids.
    //   no-precept-thoughts: after all of it, none of the four has a memory from a physical love precept's penalty
    //     (lovin' its ideoligion disapproves of), and no colonist has one for knowing of such lovin' by any of them.
    //   horrible-spouses-follow-bed-sharing: both horrible: spouses may share a bed, so W1 and W2 are found, L isn't.
    //   horrible-spouses-avoided: the same, avoiding penalized lovin': horrible penalizes lovin' even between spouses,
    //     so no one is found, and the room check names the precepts, for W1 as penalized and for L as no bed sharing.
    //   avoid-spouse-only-spouses: avoiding penalized lovin' with both spouse only: lovin' between spouses isn't
    //     penalized, so W1 and W2 are found.
    //   penalties-non-spouse, penalties-spouse, penalties-any-lovin: ignoring ideoligions, S and a partner have lovin'
    //     in separate beds to its end and get their precepts' penalties: the mood thought for both, and W2's opinion
    //     thought about S, as W2 shares S's ideoligion. Each run covers one of the history events this mod records: with
    //     L under spouse only (strict), GotLovin_NonSpouse; with W1 under horrible, GotLovin_Spouse; with W1 under
    //     prohibited, GotLovin.
    //   no-penalties-non-spouse, no-penalties-spouse, no-penalties-any-lovin: each run again with the no precept
    //     penalties setting on: the two remember their lovin' and get no penalty thought, nor does anyone about them.
    // Then S and W1 share a double bed. W1 now follows L's ideoligion, which holds physical love horrible; L follows S's,
    // which holds it free, as W2 does. Outcomes only between lovers, so members ask nothing of each other.
    //   shared-bed-group-follow: following bed sharing, W1 joins S's group lovin' with W2 and L.
    //   shared-bed-group-avoided: avoiding penalized lovin', the room search still finds W1, as the two can have
    //     vanilla's lovin' as a pair, but the group is W2 and L only, and the job giver says W1's precept penalizes it.
    //   shared-bed-pair-kept: with only W1 off cooldown, the group roll leaves the two vanilla's lovin' as a pair.
    //   shared-bed-reform: following bed sharing, W1's ideoligion turns to prohibited while the two still lie in the
    //     double bed, as after a reform: the group is W2 and L only, and the job giver says W1's precept forbids it.
    //   shared-bed-start-recheck: the group is chosen following bed sharing, with W1, then the setting turns to
    //     avoiding penalized lovin' before it starts. As it starts, W1 can't join; the group runs with W2 and L, and no
    //     one gets a penalty for lovin' they had. W1 still disapproves of the others' lovin' as one who knows of it, as
    //     it would of any lovin' S has: the setting asks only the ideoligions of those who have it.
    // Active only with `-srltest=ideology`, which needs the Ideology DLC. Diagnostic logging is on.
    public class SRLIdeologyTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const string SpouseOnly = "Lovin_SpouseOnly_Strict";
        private const string SpouseOnlyLabel = "Physical love: Spouse only (strict)";
        private const string ProhibitedLabel = "Physical love: Prohibited";
        private const string HorribleLabel = "Physical love: Horrible";
        private enum Stage { Start, WaitBeds, StartCheck, StartPairRuns, WaitBedsGroup, GroupRuns, WaitBedsPenalty, PenaltyRuns, WaitBedsShared, SharedGroupRuns, Done }

        private readonly bool active;
        private static Stage stage = Stage.Start;
        private static int stageTick, quitFrame;
        private static bool finished, quitRequested, anyFail;
        private static readonly List<string> outcomes = new List<string>();
        private static SRLLogMark runMark, stageMark;
        private static Pawn s, w1, w2, l, startPartner;
        private static List<Pawn> groupMembers;
        // Whether group outcomes turned to everyone while S, W1 and W2 were in the lovers-only group.
        private static bool outcomesSwitched, switchedMidGroup;
        // The penalty runs, ignoring ideoligions: S's partner is L or W1 (spouse), with both ideoligions holding the
        // precept named, which gives the two the thought named for their lovin', and those who know of it the other one.
        // Each runs without the no precept penalties setting, then with it, so the run is the index halved, with the
        // setting on when the index is odd.
        private static readonly (string name, bool spouse, string precept, string self, string knows)[] PenaltyRunList =
        {
            ("non-spouse", false, SpouseOnly, "GotLovin_Abhorrent", "Lovin_Know_Abhorrent"),
            ("spouse", true, "Lovin_Horrible", "GotLovin_Disapproved", "Lovin_Know_Disapproved"),
            ("any-lovin", true, "Lovin_Prohibited", "GotLovin_Abhorrent", "Lovin_Know_Abhorrent"),
        };
        private static int penaltyRun;
        private static (string name, bool spouse, string precept, string self, string knows) Run => PenaltyRunList[penaltyRun / 2];
        private static bool PenaltiesOff => penaltyRun % 2 == 1;
        private static Pawn RunPartner => Run.spouse ? w1 : l;
        private static string RunCheck => (PenaltiesOff ? "no-penalties-" : "penalties-") + Run.name;
        private static Building_Bed bedS, bedW1, bedW2, bedL, bedShared;
        private static Ideo ideoS, ideoL;

        public SRLIdeologyTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "ideology" && !SRLTestPrereq.Skipped;
        }

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static int Now => Find.TickManager.TicksGame;
        private static string JobOf(Pawn p) => p.CurJobDef?.defName ?? "none";
        private static bool InLovin(Pawn p) => JobOf(p).Contains("Lovin");
        private static string Names(IEnumerable<Pawn> pawns) => "[" + string.Join(", ", pawns.Select(p => p?.LabelShort ?? "null")) + "]";
        private static List<Pawn> Targets(Job job) => job?.targetQueueA?.Select(t => t.Pawn).ToList() ?? new List<Pawn>();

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
            stageMark = new SRLLogMark();
        }

        // Replaces the ideoligion's physical love precept. `replacing` keeps the game from adding a default in its place.
        private static void SetLovin(Ideo ideo, string defName)
        {
            foreach (Precept precept in ideo.PreceptsListForReading.ToList())
                if (precept.def.issue?.defName == "Lovin")
                    ideo.RemovePrecept(precept, replacing: true);
            ideo.AddPrecept(PreceptMaker.MakePrecept(DefDatabase<PreceptDef>.GetNamed(defName)), init: true);
        }

        private static void SetLovin(string forS, string forL)
        {
            SetLovin(ideoS, forS);
            SetLovin(ideoL, forL);
        }

        private static FieldInfo Setting(string name) =>
            ModType("SameRoomLovin.SRL_Settings").GetField(name, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("setting not found: " + name);

        private static void SetIdeoligions(string mode) => Setting("ideoligions").SetValue(null, Enum.Parse(Setting("ideoligions").FieldType, mode));

        // Removes every precept penalty memory from every colonist, so a run's own can be told apart.
        private static void ClearPenalties()
        {
            HashSet<ThoughtDef> penalties = PreceptThoughts();
            foreach (Pawn p in Find.CurrentMap.mapPawns.FreeColonistsSpawned)
                foreach (ThoughtDef def in penalties)
                    p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(def);
        }

        // The precept penalty memories held by the four, or by any colonist about one of them (the precepts' thoughts for
        // knowing of lovin' name its doer): the starting colonists' own lovin' isn't this test's.
        private static List<string> PenaltiesAboutTheFour()
        {
            HashSet<ThoughtDef> penalties = PreceptThoughts();
            Pawn[] four = { s, w1, w2, l };
            return Find.CurrentMap.mapPawns.FreeColonistsSpawned
                .SelectMany(p => p.needs.mood.thoughts.memories.Memories.Where(m => penalties.Contains(m.def) && (four.Contains(p) || four.Contains(m.otherPawn)))
                    .Select(m => p.LabelShort + ": " + m.def.defName + (m.otherPawn != null ? " about " + m.otherPawn.LabelShort : ""))).ToList();
        }

        private static void SetGroupOutcomes(string mode)
        {
            Type settings = ModType("SameRoomLovin.SRL_Settings");
            FieldInfo field = settings.GetField("groupOutcomes", BindingFlags.Public | BindingFlags.Static);
            field.SetValue(null, Enum.Parse(field.FieldType, mode));
        }

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            return (Job)typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(giver, new object[] { pawn });
        }

        // The partners the mod's room search finds for pawn, as other mods see them.
        private static List<Pawn> Partners(Pawn pawn)
        {
            object found = ModType("SameRoomLovin.SRL_LovePartnerRelationUtility").GetMethod("GetPartnersInMyRoom", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { pawn });
            return (found as Dictionary<Pawn, Building_Bed>)?.Keys.ToList() ?? new List<Pawn>();
        }

        // Runs the hourly lovin' chance check for pawn, which logs the room check when it changed, and returns the latest.
        private static string RoomCheck(Pawn pawn)
        {
            object node = Activator.CreateInstance(ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour"));
            ModType("SameRoomLovin.SRL_ThinkNode_ChancePerHour").GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(node, new object[] { pawn });
            return stageMark.Last(D, "Room check: " + pawn.LabelShort + " lies");
        }

        private static string Penalized(params (Pawn pawn, string label)[] penalizing) =>
            "ideoligion penalizes their lovin': " + string.Join(" and ", penalizing.Select(f => f.pawn.LabelShort + "'s (" + f.label + ")"));

        private static string Reason(params (Pawn pawn, string label)[] forbidding) =>
            "ideoligion forbids sharing a bed: " + string.Join(" and ", forbidding.Select(f => f.pawn.LabelShort + "'s (" + f.label + ")"));

        // Lets S and its partners start lovin' now; the others stay held off.
        private static void AllowLovin(params Pawn[] pawns)
        {
            HoldOffLovin();
            foreach (Pawn p in pawns) p.mindState.canLovinTick = 0;
        }

        private static void HoldOffLovin()
        {
            foreach (Pawn p in new[] { s, w1, w2, l }) p.mindState.canLovinTick = Now + 10000000;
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

        private static Pawn MakePawn(Map map, IntVec3 at, Gender gender, Ideo ideo)
        {
            Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
                allowPregnant: false, allowAddictions: false, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender));
            // Before any relation is added: changing a pawn's ideoligion divorces spouses its spouse-count precept forbids.
            if (p.Ideo != ideo) p.ideo.SetIdeo(ideo);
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

        // Tired again each time: a pawn left asleep through many stages (W2 through the penalty runs) wakes once rested and
        // leaves its bed, and with it a later stage's lovin'.
        private static void LieDown(Pawn p, Building_Bed bed)
        {
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            p.ownership.ClaimBedIfNonMedical(bed);
            p.jobs.StopAll();
            p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, bed), JobCondition.InterruptForced);
        }

        private static void ResetRoom()
        {
            LieDown(s, bedS);
            LieDown(w1, bedW1);
            LieDown(w2, bedW2);
            LieDown(l, bedL);
            HoldOffLovin();
        }

        private static bool AllInBed(int t) => t >= 30 && (new[] { s, w1, w2, l }.All(p => p.CurrentBed() != null) || t >= 600);

        private static bool LovinMemoryWith(Pawn p, Pawn other) =>
            p.needs.mood.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.otherPawn == other);

        // The penalties that Ideology's physical love precepts give, by the precepts' own definitions: mood thoughts for
        // the pawn who had lovin', and opinion thoughts about it for those who know of it.
        private static HashSet<ThoughtDef> PreceptThoughts() =>
            new HashSet<ThoughtDef>(DefDatabase<PreceptDef>.AllDefs.Where(d => d.issue?.defName == "Lovin" && d.comps != null).SelectMany(d => d.comps)
                .SelectMany(c => c is PreceptComp_SelfTookMemoryThought self ? new[] { self.thought } : c is PreceptComp_KnowsMemoryThought knows ? new[] { knows.thought } : new ThoughtDef[0])
                .Where(t => t != null && t.stages.Any(st => st.baseMoodEffect < 0f || st.baseOpinionOffset < 0f)));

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

        private static void Start()
        {
            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            if (mcp == null) { Finish("Same Room Lovin' is not among the running mods"); return; }
            foreach (Assembly asm in mcp.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            DebugSettings.alwaysDoLovin = false;
            runMark = new SRLLogMark();
            ideoS = Faction.OfPlayer.ideos?.PrimaryIdeo;
            ideoL = Find.IdeoManager.IdeosListForReading.FirstOrDefault(i => i != ideoS);
            if (ideoS == null || ideoL == null) { Finish("the colony needs an ideoligion and the world another: " + (ideoS?.name ?? "none") + ", " + (ideoL?.name ?? "none")); return; }
            SetLovin(SpouseOnly, SpouseOnly);
            Map map = Find.CurrentMap;
            CellRect rect = BuildRoom(map, 11, 6);
            int z = rect.minZ + 1;
            bedS = SpawnBed(map, new IntVec3(rect.minX + 1, 0, z));
            bedW1 = SpawnBed(map, new IntVec3(rect.minX + 3, 0, z));
            bedW2 = SpawnBed(map, new IntVec3(rect.minX + 5, 0, z));
            bedL = SpawnBed(map, new IntVec3(rect.minX + 7, 0, z));
            s = MakePawn(map, bedS.Position, Gender.Male, ideoS);
            w1 = MakePawn(map, bedW1.Position, Gender.Female, ideoS);
            w2 = MakePawn(map, bedW2.Position, Gender.Female, ideoS);
            l = MakePawn(map, bedL.Position, Gender.Female, ideoL);
            s.relations.AddDirectRelation(PawnRelationDefOf.Spouse, w1);
            s.relations.AddDirectRelation(PawnRelationDefOf.Spouse, w2);
            s.relations.AddDirectRelation(PawnRelationDefOf.Lover, l);
            ResetRoom();
            Log.Message(P + "room " + rect + ": S=" + s.LabelShort + " with spouses W1=" + w1.LabelShort + ", W2=" + w2.LabelShort + " (" + ideoS.name + ") and lover L="
                        + l.LabelShort + " (" + ideoL.name + "), in single beds");
            Next(Stage.WaitBeds);
        }

        private static void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.WaitBeds:
                    if (!AllInBed(t)) return;
                    Checks();
                    // start-recheck: the group is chosen with both free, then both turn spouse only before it starts.
                    SetLovin("Lovin_Free", "Lovin_Free");
                    SetGroupOutcomes("Everyone");
                    AllowLovin(s, w1, w2, l);
                    Job group = GiveLovinJob(s, 100);
                    List<Pawn> chosen = Targets(group);
                    if (group?.def.defName != "SRL_Lovin_Group_Primary" || chosen.Count != 3)
                    {
                        Outcome("start-recheck", false, "S got no group lovin' job with W1, W2 and L: " + (group?.def.defName ?? "null") + " with " + Names(chosen));
                        Finish("start-recheck had no group");
                        return;
                    }
                    SetLovin(SpouseOnly, SpouseOnly);
                    Next(Stage.StartCheck);
                    s.jobs.StartJob(group, JobCondition.InterruptForced);
                    return;
                case Stage.StartCheck:
                {
                    if (t < 60) return;
                    Job job = s.CurJob;
                    startPartner = job?.def.defName == "SRL_Lovin_Standard" ? job.targetA.Pawn : null;
                    Pawn other = startPartner == w1 ? w2 : w1;
                    string lLine = stageMark.Last(D, l.LabelShort + " can't join " + s.LabelShort + "'s group lovin': ");
                    string otherLine = stageMark.Last(D, other.LabelShort + " can't join " + s.LabelShort + "'s group lovin': ");
                    string pairLine = stageMark.Last(D, s.LabelShort + "'s group lovin' can't start: only " + startPartner?.LabelShort + " can still join");
                    bool pass = (startPartner == w1 || startPartner == w2)
                                && lLine.EndsWith(": " + Reason((s, SpouseOnlyLabel), (l, SpouseOnlyLabel)) + ".", StringComparison.Ordinal)
                                && otherLine.EndsWith(": with " + startPartner.LabelShort + " in the group, " + Reason((other, SpouseOnlyLabel), (startPartner, SpouseOnlyLabel)) + ".", StringComparison.Ordinal)
                                && pairLine != "(none)" && !InLovin(l) && !InLovin(other);
                    Outcome("start-recheck", pass, "S's job " + JobOf(s) + " with " + (startPartner?.LabelShort ?? "nobody") + "; L " + JobOf(l) + ", " + other.LabelShort + " " + JobOf(other)
                                                   + "; logged: " + lLine + " | " + otherLine + " | " + pairLine);
                    if (startPartner == null) { Finish("start-recheck gave no pair"); return; }
                    HoldOffLovin();
                    Next(Stage.StartPairRuns);
                    return;
                }
                case Stage.StartPairRuns:
                    if (t < 30) return;
                    if (InLovin(s) || InLovin(startPartner))
                    {
                        if (t > 20000) Finish("the pair's lovin' didn't end");
                        return;
                    }
                    Log.Message(P + "S's lovin' with " + startPartner.LabelShort + " ended after " + t + " ticks; S remembers it: " + LovinMemoryWith(s, startPartner));
                    SetGroupOutcomes("LoversOnly");
                    ResetRoom();
                    Next(Stage.WaitBedsGroup);
                    return;
                case Stage.WaitBedsGroup:
                {
                    if (!AllInBed(t)) return;
                    // lovers-only-group-runs: spouse only, outcomes only between lovers.
                    AllowLovin(s, w1, w2, l);
                    Job job = GiveLovinJob(s, 100);
                    groupMembers = Targets(job);
                    if (job?.def.defName != "SRL_Lovin_Group_Primary")
                    {
                        Outcome("lovers-only-group-runs", false, "S got no group lovin' job: " + (job?.def.defName ?? "null") + " with " + Names(groupMembers));
                        Finish("no group to run");
                        return;
                    }
                    foreach (Pawn p in new[] { s, w1, w2, l }) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    Next(Stage.GroupRuns);
                    s.jobs.StartJob(job, JobCondition.InterruptForced);
                    return;
                }
                case Stage.GroupRuns:
                    if (!outcomesSwitched && t >= 30)
                    {
                        // lovers-only-group-kept: outcomes turn to everyone while the group goes on.
                        outcomesSwitched = true;
                        switchedMidGroup = JobOf(s) == "SRL_Lovin_Group_Primary" && JobOf(w1) == "SRL_Lovin_Group_Secondary" && JobOf(w2) == "SRL_Lovin_Group_Secondary";
                        SetGroupOutcomes("Everyone");
                        Log.Message(P + "group outcomes set to Everyone " + t + " ticks into the group; S, W1 and W2 still in it: " + switchedMidGroup);
                    }
                    if (t < 60) return;
                    if (InLovin(s) || InLovin(w1) || InLovin(w2) || InLovin(l))
                    {
                        if (t > 20000) Finish("the group's lovin' didn't end");
                        return;
                    }
                    Outcome("lovers-only-group-runs", groupMembers.Count == 2 && groupMembers.Contains(w1) && groupMembers.Contains(w2)
                                                      && LovinMemoryWith(s, w1) && LovinMemoryWith(s, w2) && LovinMemoryWith(w1, s) && LovinMemoryWith(w2, s),
                        "group " + Names(groupMembers) + ", ended after " + t + " ticks; S remembers W1 " + LovinMemoryWith(s, w1) + ", W2 " + LovinMemoryWith(s, w2) + "; W1 remembers S " + LovinMemoryWith(w1, s)
                        + ", W2 remembers S " + LovinMemoryWith(w2, s) + "; W1 and W2 remember each other " + (LovinMemoryWith(w1, w2) && LovinMemoryWith(w2, w1)));
                    const string kept = ": nothing (they aren't lovers, and group outcomes were set to LoversOnly as the group started).";
                    string w1Outcomes = stageMark.Last(D, w1.LabelShort + "'s group lovin' outcomes.");
                    string w2Outcomes = stageMark.Last(D, w2.LabelShort + "'s group lovin' outcomes.");
                    Outcome("lovers-only-group-kept", switchedMidGroup && !LovinMemoryWith(w1, w2) && !LovinMemoryWith(w2, w1)
                                                      && w1Outcomes.Contains(" With " + w2.LabelShort + kept) && w2Outcomes.Contains(" With " + w1.LabelShort + kept),
                        "outcomes set to Everyone with the group going on " + switchedMidGroup + "; W1 remembers W2 " + LovinMemoryWith(w1, w2) + ", W2 remembers W1 " + LovinMemoryWith(w2, w1)
                        + "; W1's outcomes: " + w1Outcomes + " | W2's: " + w2Outcomes);
                    SetGroupOutcomes("LoversOnly");
                    HashSet<ThoughtDef> penalties = PreceptThoughts();
                    List<string> found = PenaltiesAboutTheFour();
                    Outcome("no-precept-thoughts", penalties.Count > 0 && found.Count == 0,
                        "checked " + penalties.Count + " thoughts (" + string.Join(", ", penalties.Select(d => d.defName)) + "); found " + (found.Count == 0 ? "none" : string.Join(", ", found)));
                    SetIdeoligions("Ignore");
                    penaltyRun = 0;
                    StartPenaltyRun();
                    return;
                case Stage.WaitBedsPenalty:
                {
                    if (!AllInBed(t)) return;
                    Pawn partner = RunPartner;
                    ClearPenalties();
                    foreach (Pawn p in new[] { s, partner }) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    // The others stay on cooldown, so the job giver's random pick gives the partner or no job.
                    AllowLovin(s, partner);
                    Job pair = null;
                    for (int i = 0; i < 60 && pair?.targetA.Pawn != partner; i++) pair = GiveLovinJob(s, 0);
                    if (pair?.def.defName != "SRL_Lovin_Standard" || pair.targetA.Pawn != partner)
                    {
                        Outcome(RunCheck, false, "S got no pair job with " + partner.LabelShort + ": " + (pair?.def.defName ?? "null"));
                        Finish("no pair for " + RunCheck);
                        return;
                    }
                    Next(Stage.PenaltyRuns);
                    s.jobs.StartJob(pair, JobCondition.InterruptForced);
                    return;
                }
                case Stage.PenaltyRuns:
                {
                    Pawn partner = RunPartner;
                    if (t < 60) return;
                    if (InLovin(s) || InLovin(partner))
                    {
                        if (t > 20000) Finish("the pair's lovin' didn't end");
                        return;
                    }
                    bool remembered = LovinMemoryWith(s, partner) && LovinMemoryWith(partner, s);
                    List<string> given = PenaltiesAboutTheFour();
                    string detail = "S and " + partner.LabelShort + " under " + Run.precept + ", ended after " + t + " ticks; they remember it " + remembered + "; penalties "
                                    + (given.Count == 0 ? "none" : string.Join(", ", given));
                    Func<Pawn, string, Pawn, bool> has = (holder, def, about) => holder.needs.mood.thoughts.memories.Memories.Any(m => m.def.defName == def && m.otherPawn == about);
                    Outcome(RunCheck, remembered && (PenaltiesOff ? given.Count == 0 : has(s, Run.self, null) && has(partner, Run.self, null) && has(w2, Run.knows, s)), detail);
                    if (++penaltyRun < PenaltyRunList.Length * 2)
                    {
                        StartPenaltyRun();
                        return;
                    }
                    Setting("noPreceptPenalties").SetValue(null, false);
                    StartSharedBed();
                    return;
                }
                case Stage.WaitBedsShared:
                {
                    if (t < 30 || !(s.CurrentBed() == bedShared && w1.CurrentBed() == bedShared && w2.CurrentBed() != null && l.CurrentBed() != null) && t < 600) return;
                    if (s.CurrentBed() != bedShared || w1.CurrentBed() != bedShared)
                    {
                        Outcome("shared-bed-group-avoided", false, "S and W1 aren't in the double bed: S " + JobOf(s) + ", W1 " + JobOf(w1));
                        Finish("no shared bed");
                        return;
                    }
                    SharedBedChecks();
                    // shared-bed-start-recheck: chosen following bed sharing, started avoiding penalized lovin'.
                    SetIdeoligions("FollowBedSharing");
                    AllowLovin(s, w1, w2, l);
                    Job sharedGroup = GiveLovinJob(s, 100);
                    groupMembers = Targets(sharedGroup);
                    if (sharedGroup?.def.defName != "SRL_Lovin_Group_Primary" || groupMembers.Count != 3)
                    {
                        Outcome("shared-bed-start-recheck", false, "S got no group lovin' job with W1, W2 and L: " + (sharedGroup?.def.defName ?? "null") + " with " + Names(groupMembers));
                        Finish("shared-bed-start-recheck had no group");
                        return;
                    }
                    SetIdeoligions("AvoidPenalizedLovin");
                    ClearPenalties();
                    foreach (Pawn p in new[] { s, w1, w2, l }) p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(ThoughtDefOf.GotSomeLovin);
                    Next(Stage.SharedGroupRuns);
                    s.jobs.StartJob(sharedGroup, JobCondition.InterruptForced);
                    return;
                }
                case Stage.SharedGroupRuns:
                {
                    if (t < 60) return;
                    if (InLovin(s) || InLovin(w2) || InLovin(l))
                    {
                        if (t > 20000) Finish("the group's lovin' didn't end");
                        return;
                    }
                    string w1Line = stageMark.Last(D, w1.LabelShort + " can't join " + s.LabelShort + "'s group lovin': ");
                    // The penalty thoughts for lovin' one had oneself name no other pawn.
                    HashSet<ThoughtDef> penaltyDefs = PreceptThoughts();
                    List<string> own = new[] { s, w1, w2, l }.SelectMany(p => p.needs.mood.thoughts.memories.Memories.Where(m => penaltyDefs.Contains(m.def) && m.otherPawn == null)
                        .Select(m => p.LabelShort + ": " + m.def.defName)).ToList();
                    bool w1Out = !LovinMemoryWith(w1, s) && !LovinMemoryWith(s, w1);
                    bool othersIn = LovinMemoryWith(s, w2) && LovinMemoryWith(s, l) && LovinMemoryWith(w2, s) && LovinMemoryWith(l, s);
                    Outcome("shared-bed-start-recheck", w1Line.EndsWith(": " + Penalized((w1, HorribleLabel)) + ".", StringComparison.Ordinal) && w1Out && othersIn && own.Count == 0,
                        "ended after " + t + " ticks; W1 left out " + w1Out + ", S had lovin' with W2 and L " + othersIn + "; penalties for their own lovin' "
                        + (own.Count == 0 ? "none" : string.Join(", ", own)) + "; all penalties " + string.Join(", ", PenaltiesAboutTheFour()) + "; logged: " + w1Line
                        + " | " + stageMark.Last(D, s.LabelShort + "'s group lovin' ends with "));
                    Finish("all stages ran");
                    return;
                }
            }
        }

        private static void StartPenaltyRun()
        {
            SetLovin(Run.precept, Run.precept);
            Setting("noPreceptPenalties").SetValue(null, PenaltiesOff);
            ResetRoom();
            Next(Stage.WaitBedsPenalty);
        }

        // S and W1 move into a double bed, W1 to L's ideoligion (horrible) and L to S's (free). W1 has one spouse, which
        // every spouse-count precept allows, so changing its ideoligion divorces no one.
        private static void StartSharedBed()
        {
            w1.ideo.SetIdeo(ideoL);
            l.ideo.SetIdeo(ideoS);
            SetLovin("Lovin_Free", "Lovin_Horrible");
            SetGroupOutcomes("LoversOnly");
            bedShared = (Building_Bed)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("DoubleBed"), ThingDefOf.WoodLog);
            bedShared.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(bedShared, bedL.Position + new IntVec3(1, 0, 0), Find.CurrentMap, Rot4.North, WipeMode.Vanish);
            LieDown(s, bedShared);
            LieDown(w1, bedShared);
            LieDown(w2, bedW2);
            LieDown(l, bedL);
            HoldOffLovin();
            Log.Message(P + "S and W1 share a double bed; W1 follows " + ideoL.name + " (horrible), L follows " + ideoS.name + " (free)");
            Next(Stage.WaitBedsShared);
        }

        private static void SharedBedChecks()
        {
            AllowLovin(s, w1, w2, l);

            // shared-bed-group-follow
            SetIdeoligions("FollowBedSharing");
            Job follow = GiveLovinJob(s, 100);
            List<Pawn> followGroup = Targets(follow);
            Outcome("shared-bed-group-follow", follow?.def.defName == "SRL_Lovin_Group_Primary" && followGroup.Count == 3 && followGroup.Contains(w1),
                (follow?.def.defName ?? "null") + " with " + Names(followGroup));

            // shared-bed-group-avoided
            SetIdeoligions("AvoidPenalizedLovin");
            List<Pawn> found = Partners(s);
            Job avoid = GiveLovinJob(s, 100);
            List<Pawn> avoidGroup = Targets(avoid);
            string avoidLine = stageMark.Last(D, s.LabelShort + " rolled group lovin'");
            Outcome("shared-bed-group-avoided", found.Count == 3 && found.Contains(w1) && avoid?.def.defName == "SRL_Lovin_Group_Primary" && avoidGroup.Count == 2 && !avoidGroup.Contains(w1)
                                                && avoidLine.Contains(" " + w1.LabelShort + " can't join: " + Penalized((w1, HorribleLabel)) + "."),
                "partners " + Names(found) + "; " + (avoid?.def.defName ?? "null") + " with " + Names(avoidGroup) + "; logged: " + avoidLine);

            // shared-bed-pair-kept
            AllowLovin(s, w1);
            Job pair = GiveLovinJob(s, 100);
            string pairLine = stageMark.Last(D, s.LabelShort + " rolled group lovin'");
            Outcome("shared-bed-pair-kept", pair?.def == JobDefOf.Lovin && pair.targetA.Pawn == w1
                                            && pairLine.EndsWith(" No one can join, so " + s.LabelShort + " and " + w1.LabelShort + " try lovin' as a pair in their shared bed.", StringComparison.Ordinal),
                (pair?.def.defName ?? "null") + " with " + (pair?.targetA.Pawn?.LabelShort ?? "nobody") + "; logged: " + pairLine);

            // shared-bed-reform: set back before any tick passes, so the game never moves W1 out of the bed.
            SetIdeoligions("FollowBedSharing");
            SetLovin(ideoL, "Lovin_Prohibited");
            AllowLovin(s, w1, w2, l);
            Job reform = GiveLovinJob(s, 100);
            List<Pawn> reformGroup = Targets(reform);
            string reformLine = stageMark.Last(D, s.LabelShort + " rolled group lovin'");
            bool stillShared = s.CurrentBed() == bedShared && w1.CurrentBed() == bedShared;
            SetLovin(ideoL, "Lovin_Horrible");
            Outcome("shared-bed-reform", stillShared && reform?.def.defName == "SRL_Lovin_Group_Primary" && reformGroup.Count == 2 && !reformGroup.Contains(w1)
                                         && reformLine.Contains(" " + w1.LabelShort + " can't join: " + Reason((w1, ProhibitedLabel)) + "."),
                "S and W1 still in the double bed " + stillShared + "; " + (reform?.def.defName ?? "null") + " with " + Names(reformGroup) + "; logged: " + reformLine);
        }

        // The checks that need no time to pass: each asks the job giver or the room search once.
        private static void Checks()
        {
            SetGroupOutcomes("Everyone");

            // ideoligions-ignored-by-default
            AllowLovin(s, w1, w2, l);
            string mode = Setting("ideoligions").GetValue(null).ToString(), noPenalties = Setting("noPreceptPenalties").GetValue(null).ToString();
            List<Pawn> byDefault = Partners(s);
            Outcome("ideoligions-ignored-by-default", mode == "Ignore" && noPenalties == "False" && byDefault.Count == 3 && byDefault.Contains(l),
                "ideoligions=" + mode + " noPreceptPenalties=" + noPenalties + " (expected Ignore, False); partners " + Names(byDefault));
            SetIdeoligions("FollowBedSharing");

            // spouse-only-lover-ruled-out
            AllowLovin(s, w1, w2, l);
            List<Pawn> partners = Partners(s);
            string room = RoomCheck(s);
            string lReason = l.LabelShort + " (" + Reason((s, SpouseOnlyLabel), (l, SpouseOnlyLabel)) + ")";
            Outcome("spouse-only-lover-ruled-out", partners.Count == 2 && partners.Contains(w1) && partners.Contains(w2) && room.Contains("Ruled out: " + lReason),
                "partners " + Names(partners) + "; room check: " + room);

            // spouse-only-pair-never-lover
            List<string> jobs = new List<string>();
            for (int i = 0; i < 20; i++)
            {
                Job job = GiveLovinJob(s, 0);
                jobs.Add((job?.def.defName ?? "null") + "/" + (job?.targetA.Pawn?.LabelShort ?? "-"));
            }
            Outcome("spouse-only-pair-never-lover", jobs.All(j => j == "SRL_Lovin_Standard/" + w1.LabelShort || j == "SRL_Lovin_Standard/" + w2.LabelShort),
                string.Join(", ", jobs.GroupBy(j => j).Select(g => g.Key + " x" + g.Count())));

            // co-spouses-everyone-pair
            Job pair = GiveLovinJob(s, 100);
            Pawn first = pair?.targetA.Pawn;
            Pawn second = first == w1 ? w2 : w1;
            string rolled = stageMark.Last(D, s.LabelShort + " rolled group lovin' (100% chance).");
            Outcome("co-spouses-everyone-pair", pair?.def.defName == "SRL_Lovin_Standard" && (first == w1 || first == w2)
                    && rolled.Contains(second.LabelShort + " can't join: with " + first.LabelShort + " in the group, " + Reason((second, SpouseOnlyLabel), (first, SpouseOnlyLabel)) + ".")
                    && rolled.Contains("Only " + first.LabelShort + " can join, so the two try lovin' as a pair."),
                (pair?.def.defName ?? "null") + " with " + (first?.LabelShort ?? "nobody") + "; logged: " + rolled);

            // co-spouses-lovers-only-group
            SetGroupOutcomes("LoversOnly");
            Job group = GiveLovinJob(s, 100);
            List<Pawn> members = Targets(group);
            Outcome("co-spouses-lovers-only-group", group?.def.defName == "SRL_Lovin_Group_Primary" && members.Count == 2 && members.Contains(w1) && members.Contains(w2),
                (group?.def.defName ?? "null") + " with " + Names(members));
            SetGroupOutcomes("Everyone");

            // free-group
            SetLovin("Lovin_Free", "Lovin_Free");
            group = GiveLovinJob(s, 100);
            members = Targets(group);
            Outcome("free-group", group?.def.defName == "SRL_Lovin_Group_Primary" && members.Count == 3 && members.Contains(w1) && members.Contains(w2) && members.Contains(l),
                (group?.def.defName ?? "null") + " with " + Names(members));

            // prohibited-no-partners
            SetLovin("Lovin_Prohibited", "Lovin_Prohibited");
            partners = Partners(s);
            room = RoomCheck(s);
            Job none = GiveLovinJob(s, 0);
            Outcome("prohibited-no-partners", partners.Count == 0 && none == null
                    && room.Contains(w1.LabelShort + " (" + Reason((s, ProhibitedLabel), (w1, ProhibitedLabel)) + ")")
                    && room.Contains(l.LabelShort + " (" + Reason((s, ProhibitedLabel), (l, ProhibitedLabel)) + ")"),
                "partners " + Names(partners) + "; job " + (none?.def.defName ?? "null") + "; room check: " + room);

            // mixed-ideoligions
            SetLovin("Lovin_Free", SpouseOnly);
            partners = Partners(s);
            room = RoomCheck(s);
            Outcome("mixed-ideoligions", partners.Count == 2 && partners.Contains(w1) && partners.Contains(w2) && room.Contains("Ruled out: " + l.LabelShort + " (" + Reason((l, SpouseOnlyLabel)) + ")"),
                "partners " + Names(partners) + "; room check: " + room);

            // horrible-spouses-follow-bed-sharing
            SetLovin("Lovin_Horrible", "Lovin_Horrible");
            partners = Partners(s);
            Outcome("horrible-spouses-follow-bed-sharing", partners.Count == 2 && partners.Contains(w1) && partners.Contains(w2), "partners " + Names(partners));

            // horrible-spouses-avoided
            SetIdeoligions("AvoidPenalizedLovin");
            partners = Partners(s);
            room = RoomCheck(s);
            string penalized = w1.LabelShort + " (ideoligion penalizes their lovin': " + s.LabelShort + "'s (" + HorribleLabel + ") and " + w1.LabelShort + "'s (" + HorribleLabel + "))";
            Outcome("horrible-spouses-avoided", partners.Count == 0 && room.Contains(penalized) && room.Contains(l.LabelShort + " (" + Reason((s, HorribleLabel), (l, HorribleLabel)) + ")"),
                "partners " + Names(partners) + "; room check: " + room);

            // avoid-spouse-only-spouses
            SetLovin(SpouseOnly, SpouseOnly);
            partners = Partners(s);
            Outcome("avoid-spouse-only-spouses", partners.Count == 2 && partners.Contains(w1) && partners.Contains(w2), "partners " + Names(partners));
            SetIdeoligions("FollowBedSharing");

            HoldOffLovin();
        }

        private static void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string e in (runMark?.Since() ?? new List<LogMessage>()).Where(m => m.type == LogMessageType.Error).Take(5).Select(m => m.text.Split('\n')[0]))
            {
                anyFail = true;
                Log.Message(P + "error seen: " + e);
            }
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=ideology tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
