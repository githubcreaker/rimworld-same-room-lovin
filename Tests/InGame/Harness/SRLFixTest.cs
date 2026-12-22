using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Checks the fixes for review bugs 1-7 in one session. Active only with `-srltest=fixes`. Runs on the base game: the
    // two checks that need a DLC (pregnancy, Biotech; the pleasure pulse, Anomaly) are skipped without it, and the
    // cooldown comparison leaves out its pleasure-pulse pawn. State that must survive the save-and-reload step is static.
    public class SRLFixTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string SaveName = "srltest-groupsave";

        private enum Stage { Start, Eligibility, SuspendSetup, SuspendRunning, SuspendAfter, GroupSetup, GroupRunning, GroupSaving, GroupLoading, GroupAfterLoad, GroupAfterLeave, Done }

        private static Stage stage = Stage.Start;
        private static int stageTick, quitFrame, runErrorBaseline, suspendErrorBaseline;
        private static SRLLogMark beforeSave;
        private static bool anyFail, quitRequested, finished;
        private static readonly List<string> outcomes = new List<string>();
        private static readonly List<Pawn> stagePawns = new List<Pawn>();
        private static string groupStarterId, leaverId, sleeperId;
        private static Game gameBeforeReload;
        private static readonly List<string> groupPartnerIds = new List<string>();
        private static readonly List<CellRect> usedRects = new List<CellRect>();
        // A married couple alone in a double bed.
        private static Pawn spouseA, spouseB;
        private static Building_Bed doubleBed;

        private readonly bool active;

        public SRLFixTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "fixes" && !SRLTestPrereq.Skipped;
        }

        // ---------- reflection into the mod ----------

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        private static object CallStatic(string type, string method, params object[] args) =>
            (ModType(type).GetMethod(method, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("method not found: " + type + "." + method)).Invoke(null, args);

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        // ---------- helpers ----------

        private static int ErrorCount() => Log.Messages.Count(m => m.type == LogMessageType.Error);

        private static void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        // A check that can't run here, such as one needing a DLC that isn't active. Not a failure.
        private static void Skip(string test, string reason)
        {
            string line = test + " SKIP: " + reason;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        // The partners a lovin' job is with: a group job's queue, or a pair job's target.
        private static List<Pawn> JobPartners(Job job) =>
            job == null ? new List<Pawn>() : job.targetQueueA != null && job.targetQueueA.Count > 0 ? job.targetQueueA.Select(x => x.Pawn).ToList() : new List<Pawn> { job.targetA.Pawn };

        private static int Now => Find.TickManager.TicksGame;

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

        private static Pawn MakePawn(Map map, IntVec3 at, Gender gender, XenotypeDef xenotype = null)
        {
            if (!(at.GetEdifice(map) is Building_Bed) && !at.Standable(map)) at = CellFinder.RandomClosewalkCellNear(at, map, 10);
            PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender, forcedXenotype: xenotype);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            stagePawns.Add(p);
            return p;
        }

        private static void Release(IEnumerable<Pawn> pawns)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
        }

        // Also holds the pawns on lovin' cooldown until the harness calls the giver (Release): otherwise a pawn's own
        // hourly roll can start lovin' first and reserve the partners the harness expects.
        private static void LieDownAll(IList<Pawn> pawns, IList<Building_Bed> beds)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Find.TickManager.TicksGame + 1000000;
            for (int i = 0; i < pawns.Count; i++)
                if (!beds[i].Medical) pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
        }

        private static bool AllInBed(IEnumerable<Pawn> pawns) => pawns.All(p => p.CurrentBed() != null);

        private static void ClearStagePawns()
        {
            foreach (Pawn p in stagePawns)
                if (!p.Destroyed) p.Destroy(DestroyMode.Vanish);
            stagePawns.Clear();
        }

        private static Pawn FindPawn(string id) => Find.CurrentMap.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.ThingID == id);

        private static IEnumerable<Pawn> LovinMemoryPartners(Pawn p) =>
            p.needs?.mood?.thoughts?.memories?.Memories.Where(m => m.def == ThoughtDefOf.GotSomeLovin).Select(m => m.otherPawn) ?? Enumerable.Empty<Pawn>();

        private static void NextStage(Stage s)
        {
            stage = s;
            stageTick = Now;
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
                else if (stage == Stage.GroupSaving)
                {
                    // Save now, load on a later frame: LoadGame disposes the current game at once, so a queued save would see it torn down.
                    beforeSave = new SRLLogMark();
                    GameDataSaveLoader.SaveGame(SaveName);
                    NextStage(Stage.GroupLoading);
                    return;
                }
                else if (stage == Stage.GroupLoading)
                {
                    Log.Message(P + "saved '" + SaveName + "' mid-group-lovin'; reloading it (errors so far: " + ErrorCount() + ")");
                    gameBeforeReload = Current.Game;
                    stage = Stage.GroupAfterLoad;
                    GameDataSaveLoader.LoadGame(SaveName);
                    return;
                }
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

        private void Start()
        {
            Map map = Find.CurrentMap;
            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            if (mcp == null) { Finish("Same Room Lovin' is not among the running mods"); return; }
            foreach (Assembly asm in mcp.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " mvid=" + asm.ManifestModule.ModuleVersionId + " path=" + asm.Location);
            foreach (string defName in new[] { "SRL_Lovin_Standard", "SRL_Lovin_Group_Primary", "SRL_Lovin_Group_Secondary" })
            {
                JobDef def = DefDatabase<JobDef>.GetNamed(defName);
                Outcome("bug2-xml " + defName, !def.suspendable, "suspendable=" + def.suspendable);
            }
            DebugSettings.alwaysDoLovin = false;
            Find.Storyteller.difficulty.noBabiesOrChildren = false;
            runErrorBaseline = ErrorCount();
            Log.Message(P + "biotech=" + ModsConfig.BiotechActive + " anomaly=" + ModsConfig.AnomalyActive + " errorsBeforeRun=" + runErrorBaseline);

            TestCooldownFactor(map);
            TestVanillaCooldown(map);
            TestPregnancyRefusal(map);
            ClearStagePawns();

            // A married couple alone in a double bed, for the group roll with only one partner who can join. Made before
            // the eligibility room's pawns, which the Eligibility stage finds at the end of `stagePawns`.
            doubleBed = MakeRoom(map, 1, DefDatabase<ThingDef>.GetNamed("DoubleBed"))[0];
            spouseA = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            spouseB = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            spouseA.relations.AddDirectRelation(PawnRelationDefOf.Spouse, spouseB);
            string cleared = SRLTestIdeo.ClearBedSharingBans(new[] { spouseA, spouseB });
            LieDownAll(new[] { spouseA, spouseB }, new[] { doubleBed, doubleBed });
            Log.Message(P + "shared bed: " + spouseA.LabelShort + " + " + spouseB.LabelShort + " (spouses). " + cleared);

            // Bugs 3 and 4: A has four partners in the room; only E may be chosen.
            List<Building_Bed> beds = MakeRoom(map, 5);
            Pawn a = MakePawn(map, beds[0].Position, Gender.Male);
            Pawn b = MakePawn(map, beds[1].Position, Gender.Female);
            Pawn c = MakePawn(map, beds[2].Position, Gender.Female);
            Pawn d = MakePawn(map, beds[3].Position, Gender.Female);
            Pawn e = MakePawn(map, beds[4].Position, Gender.Female);
            foreach (Pawn partner in new[] { b, c, d, e })
                a.relations.AddDirectRelation(PawnRelationDefOf.Lover, partner);
            BodyPartRecord torso = b.RaceProps.body.corePart;
            Hediff cut = HediffMaker.MakeHediff(HediffDefOf.Cut, b, torso);
            cut.Severity = 4f;
            b.health.AddHediff(cut, torso);
            LieDownAll(new[] { a, b, c, d, e }, beds);
            Log.Message(P + "eligibility room: A=" + a.LabelShort + " B(bleeding)=" + b.LabelShort + " C(hospital bed)=" + c.LabelShort + " D(starving)=" + d.LabelShort + " E(healthy)=" + e.LabelShort);
            NextStage(Stage.Eligibility);
        }

        // The mod calls vanilla's private JobDriver_Lovin.GenerateRandomMinTicksToNextLovin by reflection, with its own copy as fallback.
        private static void TestVanillaCooldown(Map map)
        {
            Type util = ModType("SameRoomLovin.SRL_LovinUtility");
            FieldInfo field = util.GetField("vanillaMinTicksToNextLovin", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo own = util.GetMethod("OwnMinTicksToNextLovin", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo pub = util.GetMethod("GenerateRandomMinTicksToNextLovin", BindingFlags.Public | BindingFlags.Static);
            if (field == null || own == null || pub == null) { Outcome("cooldown-vanilla-found", false, "mod members missing: field=" + (field != null) + " own=" + (own != null) + " public=" + (pub != null)); return; }
            Delegate original = (Delegate)field.GetValue(null);
            Outcome("cooldown-vanilla-found", original != null && original.Target is JobDriver_Lovin && original.Method.Name == "GenerateRandomMinTicksToNextLovin",
                "delegate=" + (original == null ? "null" : original.Method.DeclaringType?.Name + "." + original.Method.Name + " on " + original.Target?.GetType().Name));
            if (original == null) return;

            // Same seed, same pawn: vanilla's method and the mod's copy must give the same ticks. With Anomaly, one pawn
            // has the pleasure pulse, which shortens the cooldown.
            List<Pawn> pawns = new List<Pawn> { MakePawn(map, map.Center, Gender.Male), MakePawn(map, map.Center, Gender.Female) };
            if (ModsConfig.AnomalyActive)
            {
                Pawn pulsed = MakePawn(map, map.Center, Gender.Female);
                pulsed.health.AddHediff(HediffDefOf.PleasurePulse);
                pawns.Add(pulsed);
            }
            int Seeded(int seed, Func<int> f) { Rand.PushState(seed); try { return f(); } finally { Rand.PopState(); } }
            int compared = 0, mismatches = 0; string firstMismatch = null;
            foreach (Pawn p in pawns)
                for (int seed = 1; seed <= 300; seed++)
                {
                    int viaMod = Seeded(seed, () => (int)pub.Invoke(null, new object[] { p }));
                    int viaVanilla = Seeded(seed, () => (int)original.DynamicInvoke(p));
                    int viaCopy = Seeded(seed, () => (int)own.Invoke(null, new object[] { p }));
                    compared++;
                    if (viaMod != viaVanilla || viaVanilla != viaCopy) { mismatches++; firstMismatch ??= p.LabelShort + " seed " + seed + ": mod=" + viaMod + " vanilla=" + viaVanilla + " copy=" + viaCopy; }
                }
            Outcome("cooldown-matches-vanilla", mismatches == 0, compared + " seeded calls over " + pawns.Count + " pawns ("
                + (ModsConfig.AnomalyActive ? "one with pleasure pulse" : "none with pleasure pulse: Anomaly isn't active") + "): mismatches=" + mismatches + (firstMismatch == null ? "" : " first: " + firstMismatch));

            // Fallback when the method is missing: the copy's value.
            Pawn q = pawns[0];
            field.SetValue(null, null);
            int missing = Seeded(7, () => (int)pub.Invoke(null, new object[] { q }));
            int copy7 = Seeded(7, () => (int)own.Invoke(null, new object[] { q }));
            Outcome("cooldown-fallback-missing", missing == copy7, "with no vanilla method: " + missing + " (copy gives " + copy7 + ")");

            // Fallback when the method throws: the copy's value, and vanilla's is not tried again.
            int warningsBefore = Log.Messages.Count(m => m.type == LogMessageType.Warning && m.text.Contains("Vanilla's lovin' cooldown failed"));
            field.SetValue(null, new Func<Pawn, int>(_ => throw new InvalidOperationException("simulated game change")));
            int thrown = Seeded(7, () => (int)pub.Invoke(null, new object[] { q }));
            bool cleared = field.GetValue(null) == null;
            int warningsAfter = Log.Messages.Count(m => m.type == LogMessageType.Warning && m.text.Contains("Vanilla's lovin' cooldown failed"));
            field.SetValue(null, original);
            Outcome("cooldown-fallback-throws", thrown == copy7 && cleared && warningsAfter == warningsBefore + 1,
                "after a throwing vanilla method: " + thrown + " (copy gives " + copy7 + "), vanilla cleared=" + cleared + ", warnings logged=" + (warningsAfter - warningsBefore));
            foreach (Pawn p in pawns) if (!p.Destroyed) p.Destroy(DestroyMode.Vanish);
            foreach (Pawn p in pawns) stagePawns.Remove(p);
        }

        private static void TestCooldownFactor(Map map)
        {
            if (!ModsConfig.AnomalyActive) { Skip("bug6-cooldown", "Anomaly isn't active, so there is no pleasure pulse"); return; }
            if (HediffDefOf.PleasurePulse == null) { Outcome("bug6-cooldown", false, "Anomaly's PleasurePulse hediff not available"); return; }
            Pawn p = MakePawn(map, map.Center, Gender.Male);
            double without = Enumerable.Range(0, 3000).Average(_ => (int)CallStatic("SameRoomLovin.SRL_LovinUtility", "GenerateRandomMinTicksToNextLovin", p));
            p.health.AddHediff(HediffDefOf.PleasurePulse);
            double with = Enumerable.Range(0, 3000).Average(_ => (int)CallStatic("SameRoomLovin.SRL_LovinUtility", "GenerateRandomMinTicksToNextLovin", p));
            double ratio = with / without;
            Outcome("bug6-cooldown", ratio > 0.45 && ratio < 0.55, "mean cooldown " + (without / 2500).ToString("0.00") + "h without pleasure pulse, " + (with / 2500).ToString("0.00") + "h with it (ratio " + ratio.ToString("0.000") + ", expected 0.5)");
        }

        // A man and a woman who can conceive together. Random colonists can be infertile (a xenotype, a gene, an
        // implant), so make baseliners and try again until the pair's pregnancy chance is above 0. Null if 10 tries fail.
        private static (Pawn father, Pawn mother) MakeFertilePair(Map map)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Pawn father = MakePawn(map, map.Center, Gender.Male, XenotypeDefOf.Baseliner), mother = MakePawn(map, map.Center, Gender.Female, XenotypeDefOf.Baseliner);
                if (PregnancyUtility.PregnancyChanceForPartners(mother, father) > 0f) return (father, mother);
                foreach (Pawn p in new[] { father, mother })
                {
                    stagePawns.Remove(p);
                    p.Destroy(DestroyMode.Vanish);
                }
            }
            return (null, null);
        }

        private static void TestPregnancyRefusal(Map map)
        {
            if (!ModsConfig.BiotechActive) { Skip("bug5-pregnancy", "Biotech isn't active, so there is no pregnancy"); return; }
            // Genes that each add metabolism, none conflicting, adding up past the +5 limit. Both parents get them all,
            // so every child gene set is over the limit and GetInheritedGeneSet reports failure.
            (Pawn father, Pawn mother) = MakeFertilePair(map);
            (Pawn father2, Pawn mother2) = MakeFertilePair(map);
            if (father == null || father2 == null) { Outcome("bug5-pregnancy", false, "test setup: no fertile pair of baseliners in 10 tries"); return; }
            // Other colonists can remember these outcomes. Clear bed bans now, before the shared-bed check can
            // remove a precept that their memories still reference when the group is saved.
            string cleared = SRLTestIdeo.ClearBedSharingBans(map.mapPawns.FreeColonistsSpawned);
            if (cleared.Length > 0) Log.Message(P + "before pregnancy checks: " + cleared);
            List<GeneDef> costly = new List<GeneDef>();
            int sum = 0;
            foreach (GeneDef g in DefDatabase<GeneDef>.AllDefs.Where(g => g.biostatMet > 0 && g.biostatArc <= 0 && g.prerequisite == null && g.endogeneCategory == EndogeneCategory.None && !g.sterilize
                && !(g.statFactors?.Any(s => s.stat == StatDefOf.Fertility) ?? false) && !(g.statOffsets?.Any(s => s.stat == StatDefOf.Fertility) ?? false)).OrderByDescending(g => g.biostatMet))
            {
                if (costly.Any(x => x.ConflictsWith(g))) continue;
                Gene gf = father.genes.AddGene(g, xenogene: false), gm = mother.genes.AddGene(g, xenogene: false);
                if (PregnancyUtility.PregnancyChanceForPartners(mother, father) <= 0f) { father.genes.RemoveGene(gf); mother.genes.RemoveGene(gm); continue; }
                costly.Add(g);
                sum += g.biostatMet;
                if (sum > GeneTuning.BiostatRange.max + 3) break;
            }
            float chance = PregnancyUtility.PregnancyChanceForPartners(mother, father);
            Log.Message(P + "pregnancy test genes: " + string.Join(", ", costly.Select(g => g.defName + "(+" + g.biostatMet + ")")) + "; pair pregnancy chance factor=" + chance.ToString("0.00"));
            PregnancyUtility.GetInheritedGeneSet(father, mother, out bool success);
            if (success) { Outcome("bug5-pregnancy", false, "could not build an incompatible pair (genes " + string.Join(",", costly.Select(g => g.defName)) + ")"); return; }
            for (int i = 0; i < 200; i++) CallStatic("SameRoomLovin.SRL_LovinUtility", "ApplyLovinOutcome", father, mother);
            bool refusedPregnant = mother.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
            string failText = "CombinedGenesExceedMetabolismLimits".Translate().Resolve();
            IList live = (IList)typeof(Messages).GetField("liveMessages", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            bool messageShown = live.Cast<Message>().Any(m => m.text != null && m.text.Contains(failText))
                || Find.Archive.ArchivablesListForReading.OfType<Message>().Any(m => m.text != null && m.text.Contains(failText));

            for (int i = 0; i < 200 && !mother2.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman); i++) CallStatic("SameRoomLovin.SRL_LovinUtility", "ApplyLovinOutcome", father2, mother2);
            bool controlPregnant = mother2.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
            Outcome("bug5-pregnancy", !refusedPregnant && messageShown && controlPregnant,
                "over-limit pair (+" + sum + " metabolism from " + costly.Count + " genes) pregnant=" + refusedPregnant + ", failure message shown=" + messageShown
                + "; control pair pregnant=" + controlPregnant + " (fertility " + mother2.GetStatValue(StatDefOf.Fertility).ToString("0.00") + ")");
        }

        private void Step()
        {
            Map map = Find.CurrentMap;
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.Eligibility:
                    if (t < 30 || (!AllInBed(stagePawns) && t < 600)) return;
                    {
                        Release(stagePawns);
                        Pawn a = stagePawns[stagePawns.Count - 5];
                        List<Pawn> partners = stagePawns.Skip(stagePawns.Count - 4).ToList();
                        Pawn e = partners[3];
                        string lying = string.Join(", ", stagePawns.Skip(stagePawns.Count - 5).Select(p => p.LabelShort + (p.CurrentBed() != null ? " in bed" : " NOT in bed")));
                        bool allInBed = AllInBed(stagePawns);
                        bool bleeding = partners[0].health.hediffSet.BleedRateTotal > 0f;
                        partners[2].needs.food.CurLevel = 0f;
                        bool starving = partners[2].needs.food.Starving;
                        // A healthy pawn won't lie down in a hospital bed, so C's bed becomes one while C is lying in it.
                        Building_Bed cBed = partners[1].CurrentBed();
                        if (cBed != null) cBed.Medical = true;
                        bool cInHospitalBed = cBed != null && cBed.Medical && cBed.CurOccupants.Contains(partners[1]);
                        IDictionary found = (IDictionary)CallStatic("SameRoomLovin.SRL_LovePartnerRelationUtility", "GetPartnersInMyRoom", a);
                        List<Pawn> eligible = found == null ? new List<Pawn>() : found.Keys.Cast<Pawn>().ToList();
                        Job group = GiveLovinJob(a, 100);
                        Job single = GiveLovinJob(a, 0);
                        List<Pawn> groupPartners = JobPartners(group);
                        bool pass = allInBed && bleeding && starving && cInHospitalBed && eligible.Count == 1 && eligible[0] == e && groupPartners.Count == 1 && groupPartners[0] == e && single?.targetA.Pawn == e;
                        Outcome("bug3+4-eligibility", pass, "pawns: " + lying + "; B bleeding=" + bleeding + ", C lying in hospital bed=" + cInHospitalBed + ", D starving=" + starving
                            + "; partners offered=[" + string.Join(", ", eligible.Select(p => p.LabelShort)) + "], partners at a group chance of 100%=[" + string.Join(", ", groupPartners.Select(p => p.LabelShort))
                            + "], single job partner=" + (single?.targetA.Pawn?.LabelShort ?? "none") + " (expected only " + e.LabelShort + ")");

                        // Group lovin' rolled with only one partner who can join: the two have lovin' as a pair. The couple
                        // alone in the double bed get vanilla's job, which mods that change vanilla's lovin' see, and A,
                        // whose only partner who can join is E in another bed, this mod's pair job.
                        List<Job> fromA = Enumerable.Range(0, 10).Select(_ => GiveLovinJob(spouseA, 100)).ToList();
                        List<Job> fromB = Enumerable.Range(0, 10).Select(_ => GiveLovinJob(spouseB, 100)).ToList();
                        bool Vanilla(Job j, Pawn partner) => j != null && j.def == JobDefOf.Lovin && j.targetA.Pawn == partner && j.targetB.Thing == doubleBed;
                        string Jobs(List<Job> jobs) => string.Join(", ", jobs.GroupBy(j => j == null ? "none" : j.def.defName + " with " + string.Join("+", JobPartners(j).Select(x => x?.LabelShort)))
                            .Select(g => g.Key + " x" + g.Count()));
                        bool lone = fromA.All(j => Vanilla(j, spouseB)) && fromB.All(j => Vanilla(j, spouseA)) && group?.def.defName == "SRL_Lovin_Standard" && group.targetA.Pawn == e;
                        Outcome("lone-partner-pair-job", lone, "at a group chance of 100%, 10 calls each: " + spouseA.LabelShort + " gets " + Jobs(fromA) + "; " + spouseB.LabelShort + " gets " + Jobs(fromB)
                            + " (vanilla's Lovin with each other in the double bed expected); " + a.LabelShort + " gets " + Jobs(new List<Job> { group }) + " (SRL_Lovin_Standard with " + e.LabelShort + " expected)");
                    }
                    ClearStagePawns();
                    {
                        List<Building_Bed> beds = MakeRoom(map, 2);
                        Pawn x = MakePawn(map, beds[0].Position, Gender.Male), y = MakePawn(map, beds[1].Position, Gender.Female);
                        x.relations.AddDirectRelation(PawnRelationDefOf.Lover, y);
                        LieDownAll(new[] { x, y }, beds);
                    }
                    NextStage(Stage.SuspendSetup);
                    return;

                case Stage.SuspendSetup:
                    if (t < 30 || (!AllInBed(stagePawns) && t < 600)) return;
                    {
                        Release(stagePawns);
                        Pawn x = stagePawns[0];
                        Job job = GiveLovinJob(x, 0);
                        if (job == null) { Outcome("bug2-suspend", false, "the giver offered no lovin' job (in bed: " + string.Join(", ", stagePawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null))) + ")"); suspendErrorBaseline = ErrorCount(); NextStage(Stage.SuspendAfter); return; }
                        suspendErrorBaseline = ErrorCount();
                        x.jobs.StartJob(job, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.SuspendRunning);
                    return;

                case Stage.SuspendRunning:
                    if (t < 30) return;
                    {
                        Pawn x = stagePawns[0], y = stagePawns[1];
                        string before = x.LabelShort + "=" + x.CurJobDef?.defName + ", " + y.LabelShort + "=" + y.CurJobDef?.defName;
                        x.jobs.StartJob(JobMaker.MakeJob(JobDefOf.Vomit), JobCondition.InterruptForced, null, resumeCurJobAfterwards: true);
                        List<string> queued = x.jobs.jobQueue.Select(q => q.job.def.defName).ToList();
                        bool pass = before.Contains("SRL_Lovin_Standard") && !queued.Any(n => n.StartsWith("SRL_"));
                        Outcome("bug2-suspend", pass, "before vomiting: " + before + "; queued afterward: [" + string.Join(", ", queued) + "] (an SRL job here would resume later)");
                    }
                    NextStage(Stage.SuspendAfter);
                    return;

                case Stage.SuspendAfter:
                    if (t < 300) return;
                    {
                        int errors = ErrorCount() - suspendErrorBaseline;
                        Outcome("bug2-suspend-aftermath", errors == 0, errors + " error(s) in the 300 ticks after vomiting; partner now " + stagePawns[1].CurJobDef?.defName);
                    }
                    ClearStagePawns();
                    {
                        List<Building_Bed> beds = MakeRoom(map, 4);
                        Pawn g = MakePawn(map, beds[0].Position, Gender.Male);
                        Pawn h = MakePawn(map, beds[1].Position, Gender.Female);
                        Pawn i = MakePawn(map, beds[2].Position, Gender.Female);
                        Pawn j = MakePawn(map, beds[3].Position, Gender.Male);
                        foreach (Pawn partner in new[] { h, i, j }) g.relations.AddDirectRelation(PawnRelationDefOf.Lover, partner);
                        LieDownAll(stagePawns, beds);
                    }
                    NextStage(Stage.GroupSetup);
                    return;

                case Stage.GroupSetup:
                    if (t < 30 || (!AllInBed(stagePawns) && t < 600)) return;
                    {
                        Release(stagePawns);
                        Pawn g = stagePawns[0];
                        Job job = GiveLovinJob(g, 100);
                        if (job == null || job.def.defName != "SRL_Lovin_Group_Primary" || job.targetQueueA?.Count != 3)
                        {
                            // Diagnostics: why a partner was left out of the group.
                            IDictionary inRoom = CallStatic("SameRoomLovin.SRL_LovePartnerRelationUtility", "GetPartnersInMyRoom", g) as IDictionary;
                            Log.Message(P + "starter " + g.LabelShort + ": canBeAwake=" + g.health.capacities.CanBeAwake + " lovinTickLeft=" + (g.mindState.canLovinTick - Find.TickManager.TicksGame) + " job=" + g.CurJobDef?.defName + " room=" + g.CurrentBed()?.GetRoom()?.ID);
                            foreach (Pawn op in stagePawns.Skip(1))
                                Log.Message(P + "partner " + op.LabelShort + ": inRoomList=" + (inRoom != null && inRoom.Contains(op)) + " mtb=" + LovePartnerRelationUtility.GetLovinMtbHours(g, op).ToString("0.00")
                                    + " canBeAwake=" + op.health.capacities.CanBeAwake + " lovinTickLeft=" + (op.mindState.canLovinTick - Find.TickManager.TicksGame)
                                    + " starterCanReserve=" + g.CanReserve(op) + " partnerCanReserveStarter=" + op.CanReserve(g)
                                    + " reserverOfPartner=" + Find.CurrentMap.reservationManager.FirstRespectedReserver(op, g)?.LabelShort + " reserverOfStarter=" + Find.CurrentMap.reservationManager.FirstRespectedReserver(g, op)?.LabelShort
                                    + " job=" + op.CurJobDef?.defName + " bed=" + (op.CurrentBed() != null) + " room=" + op.CurrentBed()?.GetRoom()?.ID + " lover=" + LovePartnerRelationUtility.LovePartnerRelationExists(g, op)
                                    + " hediffs=[" + string.Join(", ", op.health.hediffSet.hediffs.Select(h => h.def.defName)) + "]");
                        }
                        if (job == null || job.def.defName != "SRL_Lovin_Group_Primary" || job.targetQueueA?.Count != 3) { Finish("the giver did not offer group lovin' with 3 partners: " + job?.def.defName + " partners=" + job?.targetQueueA?.Count + " (in bed: " + string.Join(", ", stagePawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null))) + ")"); return; }
                        g.jobs.StartJob(job, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.GroupRunning);
                    return;

                case Stage.GroupRunning:
                    if (t < 60) return;
                    {
                        Pawn g = stagePawns[0];
                        string state = string.Join(", ", stagePawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName));
                        if (g.CurJobDef?.defName != "SRL_Lovin_Group_Primary" || stagePawns.Skip(1).Any(p => p.CurJobDef?.defName != "SRL_Lovin_Group_Secondary")) { Finish("group lovin' was not running before the save: " + state); return; }
                        groupStarterId = g.ThingID;
                        groupPartnerIds.Clear();
                        groupPartnerIds.AddRange(stagePawns.Skip(1).Select(p => p.ThingID));
                        leaverId = stagePawns[3].ThingID;
                        sleeperId = stagePawns[2].ThingID;
                        Log.Message(P + "group running before save: " + state);
                    }
                    SRLTestSpeed.Hold();
                    stage = Stage.GroupSaving; // GameComponentUpdate saves and loads, before any further tick
                    return;

                case Stage.GroupAfterLoad:
                    if (Current.Game == gameBeforeReload) return; // the old game can still tick before the reload replaces it
                    {
                        Pawn g = FindPawn(groupStarterId);
                        List<Pawn> partners = groupPartnerIds.Select(FindPawn).ToList();
                        int loadErrors = beforeSave.Count(m => m.type == LogMessageType.Error);
                        int preceptWarnings = beforeSave.Count(m => m.type == LogMessageType.Warning
                            && (m.text.Contains("xml node name: sourcePrecept") || m.text.Contains("Could not resolve reference to object with loadID Precept_")));
                        if (g == null || partners.Any(p => p == null)) { Finish("test pawns not found after reload"); return; }
                        bool starterOk = g.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && g.CurJob.targetQueueA?.Count == 3;
                        bool partnersOk = partners.All(p => p.CurJobDef?.defName == "SRL_Lovin_Group_Secondary" && p.CurJob.targetA.Pawn == g && p.CurJob.targetQueueA?.Count == 4);
                        Outcome("bug1-reload", starterOk && partnersOk && loadErrors == 0 && preceptWarnings == 0,
                            "after reload: " + g.LabelShort + "=" + g.CurJobDef?.defName + " (partners listed " + g.CurJob?.targetQueueA?.Count + "), "
                            + string.Join(", ", partners.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName + " (group listed " + p.CurJob?.targetQueueA?.Count + ")"))
                            + "; errors during save and reload=" + loadErrors + "; unresolved precept warnings=" + preceptWarnings);
                        Pawn leaver = FindPawn(leaverId);
                        leaver.jobs.EndCurrentJob(JobCondition.InterruptForced);
                        Log.Message(P + leaver.LabelShort + " leaves the group early");
                        // Keep the group going long enough for the anesthetic check below.
                        FieldInfo ticksField = g.jobs.curDriver.GetType().GetField("ticksLeft", BindingFlags.NonPublic | BindingFlags.Instance);
                        if (ticksField != null && (int)ticksField.GetValue(g.jobs.curDriver) < 400) ticksField.SetValue(g.jobs.curDriver, 400);
                    }
                    NextStage(Stage.GroupAfterLeave);
                    return;

                case Stage.GroupAfterLeave:
                    {
                        Pawn g = FindPawn(groupStarterId);
                        Pawn sleeper = FindPawn(sleeperId);
                        if (t == 5)
                            Outcome("bug7-group-continues", g.CurJobDef?.defName == "SRL_Lovin_Group_Primary", "5 ticks after one partner left, the starter's job is " + g.CurJobDef?.defName);
                        if (t == 10)
                        {
                            Hediff anesthetic = HediffMaker.MakeHediff(HediffDefOf.Anesthetic, sleeper);
                            anesthetic.Severity = 1f;
                            sleeper.health.AddHediff(anesthetic);
                            Log.Message(P + sleeper.LabelShort + " is put under anesthetic: can be awake=" + sleeper.health.capacities.CanBeAwake + ", downed=" + sleeper.Downed + ", job=" + sleeper.CurJobDef?.defName);
                        }
                        if (t == 20)
                            Outcome("secondary-unconscious-leaves", !sleeper.health.capacities.CanBeAwake && sleeper.CurJobDef?.defName != "SRL_Lovin_Group_Secondary" && g.CurJobDef?.defName == "SRL_Lovin_Group_Primary",
                                "10 ticks after anesthetic: " + sleeper.LabelShort + " can be awake=" + sleeper.health.capacities.CanBeAwake + ", job=" + sleeper.CurJobDef?.defName + "; the starter's job=" + g.CurJobDef?.defName);
                        if (g.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && t < 4000) return;
                        List<Pawn> partners = groupPartnerIds.Select(FindPawn).ToList();
                        Pawn leaver = FindPawn(leaverId);
                        List<Pawn> credited = LovinMemoryPartners(g).ToList();
                        List<Pawn> departed = new List<Pawn> { leaver, sleeper };
                        List<Pawn> stayers = partners.Where(p => !departed.Contains(p)).ToList();
                        bool pass = stayers.All(credited.Contains) && !departed.Any(credited.Contains) && stayers.All(p => LovinMemoryPartners(p).Contains(g));
                        Outcome("bug7-credit", pass, "group ended after " + t + " more ticks; " + g.LabelShort + " remembers lovin' with [" + string.Join(", ", credited.Select(p => p?.LabelShort))
                            + "] (expected the stayers " + string.Join(", ", stayers.Select(p => p.LabelShort)) + ", not " + string.Join(" or ", departed.Select(p => p.LabelShort)) + ")");
                        string Memories(Pawn p) => p.LabelShort + " remembers [" + string.Join(", ", LovinMemoryPartners(p).Select(o => o?.LabelShort)) + "]";
                        bool departedGetNothing = departed.All(p => !LovinMemoryPartners(p).Any());
                        bool stayersSkipDeparted = stayers.All(p => !departed.Any(LovinMemoryPartners(p).Contains));
                        Outcome("departed-count-for-nobody", departedGetNothing && stayersSkipDeparted,
                            "departed: " + string.Join("; ", departed.Select(Memories)) + " (expected nothing); stayers: " + string.Join("; ", stayers.Select(Memories)) + " (expected no departed partner)");
                        int runErrors = ErrorCount() - runErrorBaseline;
                        Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the whole run");
                    }
                    Finish("all stages ran");
                    return;
            }
        }

        private static void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            List<string> errors = Log.Messages.Where(m => m.type == LogMessageType.Error).Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]).ToList();
            foreach (string e in errors)
                Log.Message(P + "error seen: " + e);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=fixes tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: "))
                        + " skipped=" + outcomes.Count(o => o.Contains(" SKIP: ")) + " : " + reason);
            quitRequested = true;
        }
    }
}
