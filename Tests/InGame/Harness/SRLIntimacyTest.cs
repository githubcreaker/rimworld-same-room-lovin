using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Records calls into Intimacy (LovelyDovey.Sex.WithEuterpe) and where they came from: this mod (`srl`), Intimacy's
    // own lovin' job (`intimacy-lovin`) or anything else (`other`). Only `-srltest=intimacy` touches this class.
    public static class IntimacyWatch
    {
        public class Call
        {
            public string method;
            public Pawn pawn, partner;
            public float amount, before, after;
            public bool result;
            public string source;
        }

        public static readonly List<Call> calls = new List<Call>();
        private static Call pendingGain;

        public static Type T(string name) => GenTypes.GetTypeInAnyAssembly("LoveyDoveySexWithEuterpe." + name) ?? throw new Exception("LoveyDoveySexWithEuterpe." + name + " not found");

        public static string Apply()
        {
            Harmony harmony = new Harmony("srltest.intimacy");
            Patch(harmony, AccessTools.Method(T("CommonChecks"), "TryGainIntimacy", new[] { typeof(Pawn), typeof(float) }), nameof(TryGainPrefix), null);
            Patch(harmony, AccessTools.Method(T("Need_Intimacy"), "GainIntimacy", new[] { typeof(float) }), nameof(GainPrefix), nameof(GainPostfix));
            Patch(harmony, AccessTools.Method(T("SexUtilities"), "DoPregnancy", new[] { typeof(Pawn), typeof(Pawn) }), nameof(DoPregnancyPrefix), null);
            Patch(harmony, AccessTools.Method(T("SexUtilities"), "ContraceptiveCheck", new[] { typeof(Pawn), typeof(Pawn) }), null, nameof(ContraceptivePostfix));
            return "watching CommonChecks.TryGainIntimacy, Need_Intimacy.GainIntimacy, SexUtilities.DoPregnancy and SexUtilities.ContraceptiveCheck";
        }

        private static void Patch(Harmony harmony, MethodInfo target, string prefix, string postfix)
        {
            if (target == null) throw new Exception("method to watch not found (" + prefix + "/" + postfix + ")");
            harmony.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(IntimacyWatch), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(IntimacyWatch), postfix));
        }

        public static Need Intimacy(Pawn p) => p.needs?.AllNeeds.Find(n => n.def.defName == "SEX_Intimacy");

        private static string Source()
        {
            foreach (StackFrame frame in new StackTrace().GetFrames() ?? Array.Empty<StackFrame>())
            {
                MethodBase m = frame.GetMethod();
                string text = (m?.DeclaringType?.FullName ?? "") + "." + (m?.Name ?? "");
                if (text.Contains("SameRoomLovin.")) return "srl";
                if (text.Contains("LoveyDoveySexWithEuterpe.JobDriver_Sex")) return "intimacy-lovin";
            }
            return "other";
        }

        public static void TryGainPrefix(Pawn pawn, float amount)
        {
            calls.Add(new Call { method = "TryGainIntimacy", pawn = pawn, amount = amount, source = Source() });
        }

        public static void GainPrefix(Need __instance, float amount, Pawn ___pawn)
        {
            pendingGain = new Call { method = "GainIntimacy", pawn = ___pawn, amount = amount, before = __instance.CurLevel, source = Source() };
        }

        public static void GainPostfix(Need __instance, Pawn ___pawn)
        {
            if (pendingGain == null || pendingGain.pawn != ___pawn) return;
            pendingGain.after = __instance.CurLevel;
            calls.Add(pendingGain);
            pendingGain = null;
        }

        public static void DoPregnancyPrefix(Pawn initiator, Pawn partner)
        {
            calls.Add(new Call { method = "DoPregnancy", pawn = initiator, partner = partner, source = Source() });
        }

        public static void ContraceptivePostfix(Pawn initiator, Pawn recipient, bool __result)
        {
            calls.Add(new Call { method = "ContraceptiveCheck", pawn = initiator, partner = recipient, result = __result, source = Source() });
        }

        public static List<Call> Of(string method, Pawn p, string source) => calls.Where(c => c.method == method && c.pawn == p && c.source == source).ToList();
        public static bool Any(string method) => calls.Any(c => c.method == method);
    }

    // Intimacy hooks: with Intimacy active, lovers sharing a bed get this mod's own lovin' job; every lovin' raises
    // Intimacy's need once per pawn, leaves pregnancy to Intimacy's roll (once per pair, contraceptives and its chance
    // setting), and pawns Intimacy never lets have lovin' (asexual) get none. Needs Harmony and Intimacy loaded before
    // this mod, and diagnostic logging on in the scratch settings.
    public class SRLIntimacyTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40;
        private const float StartLevel = 0.35f;
        private const float PregnancyMultiplier = 1000f;

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame;
        private bool anyFail, finished, quitRequested;
        private float gainAmount;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, e, f, g, h, i;
        private Building_Bed doubleBed;
        private Thing contraceptive;

        public SRLIntimacyTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "intimacy";
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private static string Level(Pawn p) => IntimacyWatch.Intimacy(p) is Need n ? n.CurLevel.ToString("0.000") : "none";
        private static bool Pregnant(Pawn p) => p.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman);
        private bool CanEverDoLovin(Pawn p) => (bool)IntimacyWatch.T("SexUtilities").GetMethod("CanEverDoLovin").Invoke(null, new object[] { p });
        private bool CanCurrentlyDoLovin(Pawn p) => (bool)IntimacyWatch.T("SexUtilities").GetMethod("CanCurrentlyDoLovin").Invoke(null, new object[] { p });

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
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

        private static CellRect FindClearRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 60f, useCenter: true))
            {
                CellRect r = new CellRect(cell.x + 6, cell.z + 6, w, h);
                if (!r.InBounds(map)) continue;
                if (r.Cells.All(x => x.GetTerrain(map) is TerrainDef t && !t.IsWater && t.passability == Traversability.Standable && x.GetFirstPawn(map) == null
                                     && x.GetEdifice(map) == null && x.GetThingList(map).All(th => th.def.destroyable) && !x.Fogged(map)))
                    return r;
            }
            throw new Exception("no clear land for a " + w + "x" + h + " test room");
        }

        private Pawn MakePawn(Map map, IntVec3 at, Gender gender)
        {
            PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender);
            Pawn p = PawnGenerator.GeneratePawn(req);
            GenSpawn.Spawn(p, at, map);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
            // Held on cooldown until the harness starts lovin' itself, so neither mod's own lovin' gets in first.
            p.mindState.canLovinTick = Now + 1000000;
            pawns.Add(p);
            return p;
        }

        private static bool RemovesNeed(List<DefModExtension> extensions)
        {
            foreach (DefModExtension ext in extensions ?? new List<DefModExtension>())
                if (ext.GetType().Name == "IntimacyModExtension" && ext.GetType().GetField("preceptRemovesIntimacyNeed")?.GetValue(ext) is bool removes && removes)
                    return true;
            return false;
        }

        private static bool PreventsLovin(List<DefModExtension> extensions)
        {
            foreach (DefModExtension ext in extensions ?? new List<DefModExtension>())
                if (ext.GetType().Name == "IntimacyModExtension" && ext.GetType().GetField("preventsLovin")?.GetValue(ext) is bool prevents && prevents)
                    return true;
            return false;
        }

        // Random traits that Intimacy says rule out lovin' (asexual and the like), or that remove its need (solitary,
        // and through its patches psychopath, recluse), would spoil the pairs meant to have lovin'. So would genes that
        // remove the need.
        private static string ClearLovinBlockingTraits(Pawn p)
        {
            List<string> removed = new List<string>();
            foreach (Trait trait in p.story.traits.allTraits.ToList())
            {
                List<NeedDef> disables = trait.CurrentData?.disablesNeeds;
                if (PreventsLovin(trait.def.modExtensions) || disables != null && disables.Any(n => n.defName == "SEX_Intimacy"))
                {
                    p.story.traits.RemoveTrait(trait);
                    removed.Add(trait.def.defName);
                }
            }
            if (p.genes != null)
                foreach (Gene gene in p.genes.GenesListForReading.ToList())
                    if (gene.def.disablesNeeds != null && gene.def.disablesNeeds.Any(n => n.defName == "SEX_Intimacy"))
                    {
                        p.genes.RemoveGene(gene);
                        removed.Add("gene " + gene.def.defName);
                    }
            p.needs.AddOrRemoveNeedsAsAppropriate();
            return removed.Count == 0 ? "" : p.LabelShort + " lost " + string.Join("/", removed) + "; ";
        }

        // The `-quicktest` colony's random ideoligion may have one of Intimacy's precepts against lovin'
        // (`Lovin_Prohibited`, `Lovin_Horrible`), which rule it out for every pawn, or one that removes its need.
        private static string ClearLovinBlockingPrecepts(IEnumerable<Pawn> pawns)
        {
            List<string> removed = new List<string>();
            foreach (Ideo ideo in pawns.Select(p => p.Ideo).Where(x => x != null).Distinct())
                foreach (Precept precept in ideo.PreceptsListForReading.ToList())
                    if (PreventsLovin(precept.def.modExtensions) || RemovesNeed(precept.def.modExtensions))
                    {
                        ideo.RemovePrecept(precept);
                        removed.Add(ideo.name + ": " + precept.def.defName);
                    }
            return removed.Count == 0 ? "" : "removed precepts " + string.Join(", ", removed) + "; ";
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
                else if (Find.TickManager.CurTimeSpeed != TimeSpeed.Superfast) Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
            }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception ex) { Finish("exception in stage " + stage + ": " + ex); }
        }

        private void Start()
        {
            ModContentPack srl = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "githubcreaker.sameroomlovin");
            ModContentPack intimacy = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "lovelydovey.sex.witheuterpe");
            if (srl == null || intimacy == null) { Finish("missing mods: srl=" + (srl != null) + " intimacy=" + (intimacy != null)); return; }
            foreach (Assembly asm in srl.assemblies.loadedAssemblies.Concat(intimacy.assemblies.loadedAssemblies))
                Log.Message(P + "assembly " + asm.GetName().Name + " " + asm.GetName().Version + " mvid=" + asm.ManifestModule.ModuleVersionId);
            Log.Message(P + "Intimacy " + intimacy.ModMetaData.ModVersion + " root=" + intimacy.RootDir + " folders=" + string.Join(" | ", intimacy.foldersToLoadDescendingOrder));
            List<string> order = LoadedModManager.RunningModsListForReading.Select(m => m.PackageIdPlayerFacing).ToList();
            Log.Message(P + "running mods: " + string.Join(", ", order));
            DebugSettings.alwaysDoLovin = false;

            // Startup: Intimacy's removal of vanilla's JobGiver_DoLovin must have found it (this mod loaded after Intimacy).
            List<string> patchErrors = Errors().Select(m => m.text.Split('\n')[0]).Where(t => t.Contains("JobGiver_DoLovin") || t.Contains("Patch operation")).ToList();
            Outcome("startup-no-patch-errors", patchErrors.Count == 0,
                "load order " + (order.IndexOf("LovelyDovey.Sex.WithEuterpe") < order.IndexOf("githubcreaker.SameRoomLovin") ? "Intimacy before this mod" : "this mod before Intimacy")
                + "; " + (patchErrors.Count == 0 ? "no patch errors" : string.Join(" | ", patchErrors)));
            runErrorBaseline = Errors().Count;

            List<string> givers = new List<string>();
            void Walk(ThinkNode node)
            {
                if (node == null) return;
                string name = node.GetType().FullName;
                if (name.Contains("DoLovin") || name.Contains("GetIntimacy")) givers.Add(name);
                foreach (ThinkNode sub in node.subNodes) Walk(sub);
            }
            Walk(DefDatabase<ThinkTreeDef>.GetNamed("Humanlike").thinkRoot);
            Outcome("think-tree", givers.Contains("SameRoomLovin.SRL_JobGiver_DoLovin_Primary") && givers.Contains("LoveyDoveySexWithEuterpe.JobGiver_GetIntimacy") && !givers.Contains("RimWorld.JobGiver_DoLovin"),
                "Humanlike lovin' givers: " + string.Join(", ", givers));

            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            string hookLine = report?.text.Split('\n').FirstOrDefault(l => l.Contains("Intimacy [LovelyDovey.Sex.WithEuterpe]")) ?? "(missing)";
            Outcome("diagnostics-report-hook", diagOn && report != null && report.type == LogMessageType.Message && !report.text.Contains("PROBLEM")
                && hookLine.StartsWith("    Intimacy [LovelyDovey.Sex.WithEuterpe]: active: it replaces vanilla's lovin'") && hookLine.Contains("follows its rules for who can never have lovin'")
                && hookLine.Contains("raises its Intimacy need (+20%") && hookLine.Contains("leaves pregnancy to its own roll") && !hookLine.Contains("Not found"),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + "; hook line: " + hookLine));

            Log.Message(P + IntimacyWatch.Apply());
            gainAmount = (float)IntimacyWatch.T("CommonChecks").GetField("intimacyFromLovin").GetValue(null);
            object settings = IntimacyWatch.T("IntimacyALovinExpansion").GetField("settings").GetValue(null);
            settings.GetType().GetField("pregnancyChanceMultiplier").SetValue(settings, PregnancyMultiplier);
            Log.Message(P + "Intimacy's intimacyFromLovin=" + gainAmount + "; pregnancyChanceMultiplier set to " + PregnancyMultiplier
                + "; contraceptivesSystemEnabled=" + settings.GetType().GetField("contraceptivesSystemEnabled").GetValue(settings));

            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 19, 6);
            foreach (IntVec3 cell in rect)
                foreach (Thing t in cell.GetThingList(map).ToList())
                    if (!(t is Pawn)) t.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 cell in rect.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, cell, map, WipeMode.Vanish);
            }
            foreach (IntVec3 cell in rect.ContractedBy(1))
                map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            Building_Bed Spawn(ThingDef def, int x)
            {
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(def, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, new IntVec3(rect.minX + x, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                return bed;
            }
            doubleBed = Spawn(DefDatabase<ThingDef>.GetNamed("DoubleBed"), 1);
            Building_Bed bedC = Spawn(ThingDefOf.Bed, 4), bedD = Spawn(ThingDefOf.Bed, 6);
            Building_Bed bedE = Spawn(ThingDefOf.Bed, 8), bedF = Spawn(ThingDefOf.Bed, 10), bedG = Spawn(ThingDefOf.Bed, 12);
            Building_Bed bedH = Spawn(ThingDefOf.Bed, 14), bedI = Spawn(ThingDefOf.Bed, 16);
            // Spouses share the double bed (some ideoligions only let married lovers share one).
            a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            c = MakePawn(map, bedC.Position, Gender.Male);
            d = MakePawn(map, bedD.Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            // A group: e is the lover of both f and g.
            e = MakePawn(map, bedE.Position, Gender.Male);
            f = MakePawn(map, bedF.Position, Gender.Female);
            g = MakePawn(map, bedG.Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, g);
            // h is asexual, which vanilla allows lovin' for but Intimacy doesn't; i is h's lover.
            h = MakePawn(map, bedH.Position, Gender.Male);
            i = MakePawn(map, bedI.Position, Gender.Female);
            h.relations.AddDirectRelation(PawnRelationDefOf.Lover, i);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns) + ClearLovinBlockingPrecepts(pawns) + string.Concat(pawns.Select(ClearLovinBlockingTraits));
            TraitDef asexual = DefDatabase<TraitDef>.GetNamed("Asexual");
            foreach (Trait trait in h.story.traits.allTraits.ToList())
                if (trait.def.ConflictsWith(asexual) || trait.def == asexual) h.story.traits.RemoveTrait(trait);
            h.story.traits.GainTrait(new Trait(asexual));
            h.needs.AddOrRemoveNeedsAsAppropriate();
            // c carries one contraceptive: Intimacy's roll uses it up instead of a pregnancy.
            contraceptive = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("SEX_Contraceptive"));
            c.inventory.innerContainer.TryAdd(contraceptive);
            Building_Bed[] beds = { doubleBed, doubleBed, bedC, bedD, bedE, bedF, bedG, bedH, bedI };
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " (carrying a contraceptive) + " + d.LabelShort
                + " (lovers) in single beds; " + e.LabelShort + " with lovers " + f.LabelShort + " and " + g.LabelShort + "; asexual " + h.LabelShort + " with lover " + i.LabelShort
                + " in single beds. " + cleared + "fertility " + string.Join(", ", new[] { b, d, f, g }.Select(p => p.LabelShort + "=" + p.GetStatValue(StatDefOf.Fertility).ToString("0.00"))));
            NextStage(Stage.Wait);
        }

        private void Step()
        {
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.Wait:
                    if (t < 60 || (pawns.Any(p => p.CurrentBed() == null) && t < 600)) return;
                    {
                        if (pawns.Any(p => p.CurrentBed() == null)) { Finish("pawns not in bed: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        foreach (Pawn p in pawns)
                        {
                            p.mindState.canLovinTick = -1;
                            if (IntimacyWatch.Intimacy(p) is Need n) n.CurLevel = StartLevel;
                        }
                        Outcome("intimacy-need-present", pawns.All(p => IntimacyWatch.Intimacy(p) != null), "Intimacy need " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + Level(p))));
                        List<Pawn> eligible = new List<Pawn> { a, b, c, d, e, f, g, i };
                        Outcome("intimacy-rules", eligible.All(CanEverDoLovin) && !CanEverDoLovin(h),
                            "CanEverDoLovin " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + CanEverDoLovin(p))) + " (expected false only for asexual " + h.LabelShort + ")");

                        // The asexual pair: no lovin' job for either, whatever the roll.
                        int hJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(h, 0) != null);
                        int iJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(i, 0) != null);
                        string hLine = LastDiag(D + h.LabelShort + " starts no lovin'"), iLine = LastDiag(D + i.LabelShort + " starts no lovin'");
                        Outcome("asexual-no-lovin", hJobs == 0 && iJobs == 0 && hLine.Contains("Intimacy never lets " + h.LabelShort + " have lovin'") && iLine.Contains("Intimacy never lets " + h.LabelShort + " have lovin'"),
                            h.LabelShort + " got " + hJobs + " and " + i.LabelShort + " got " + iJobs + " lovin' jobs in " + Calls + " calls each; " + hLine + " || " + iLine);

                        Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(a, 0)).FirstOrDefault(j => j != null);
                        Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(c, 0)).FirstOrDefault(j => j != null);
                        Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(j => j != null && j.def.defName == "SRL_Lovin_Group_Primary");
                        ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
                        string sharedLine = LastDiag(D + a.LabelShort + " gets this mod's lovin' job with " + b.LabelShort);
                        Outcome("jobs-given", shared?.def.defName == "SRL_Lovin_Standard" && shared.targetA.Thing == b && separate?.def.defName == "SRL_Lovin_Standard" && group != null
                                              && sharedLine.Contains("in a shared bed: Intimacy is active"),
                            "shared bed " + shared?.def.defName + ", separate beds " + separate?.def.defName + ", group " + group?.def.defName + "; " + sharedLine);
                        if (shared == null || separate == null || group == null) { Finish("the giver gave no job to start"); return; }
                        IntimacyWatch.calls.Clear();
                        a.jobs.StartJob(shared, JobCondition.InterruptForced);
                        c.jobs.StartJob(separate, JobCondition.InterruptForced);
                        e.jobs.StartJob(group, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        string jobs = string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName));
                        bool running = a.CurJobDef?.defName == "SRL_Lovin_Standard" && b.CurJobDef?.defName == "SRL_Lovin_Standard" && a.CurrentBed() == doubleBed && b.CurrentBed() == doubleBed
                                       && c.CurJobDef?.defName == "SRL_Lovin_Standard" && d.CurJobDef?.defName == "SRL_Lovin_Standard"
                                       && e.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && f.CurJobDef?.defName == "SRL_Lovin_Group_Secondary" && g.CurJobDef?.defName == "SRL_Lovin_Group_Secondary";
                        string startLine = LastDiag(D + a.LabelShort + " starts lovin' with " + b.LabelShort);
                        Outcome("lovin-running", running && startLine.Contains("in a shared bed"), jobs + "; " + startLine);
                        if (!running) { Finish("lovin' did not run as expected"); return; }
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        Pawn[] lovers = { a, b, c, d, e, f, g };
                        string Describe(Pawn p) => p.LabelShort + "(" + Level(p) + "): " + string.Join("; ", IntimacyWatch.calls.Where(x => x.pawn == p || x.partner == p)
                            .Select(x => x.method + "/" + x.source + (x.method == "GainIntimacy" ? " " + x.before.ToString("0.000") + "->" + x.after.ToString("0.000")
                                : x.method == "TryGainIntimacy" ? " +" + x.amount.ToString("0.##") : x.method == "ContraceptiveCheck" ? " used=" + x.result : " " + x.pawn.LabelShort + "+" + x.partner?.LabelShort)));
                        string all = string.Join(" | ", lovers.Select(Describe));

                        // The need: once per pawn, from this mod (Need_Intimacy.GainIntimacy is what TryGainIntimacy calls).
                        bool watched = IntimacyWatch.Any("GainIntimacy");
                        bool needOk = lovers.All(p =>
                        {
                            if (!(IntimacyWatch.Intimacy(p) is Need need)) return false;
                            float level = need.CurLevel;
                            bool byLevel = level > StartLevel + gainAmount - 0.06f && level < StartLevel + gainAmount + 0.005f;
                            List<IntimacyWatch.Call> gains = IntimacyWatch.Of("GainIntimacy", p, "srl");
                            bool byWatch = !watched || (gains.Count == 1 && Math.Abs(gains[0].amount - gainAmount) < 0.001f && IntimacyWatch.calls.Count(x => x.method == "GainIntimacy" && x.pawn == p) == 1);
                            return byLevel && byWatch;
                        });
                        Outcome("intimacy-need-once-each", needOk, "expected +" + gainAmount + " once per pawn from this mod (watch " + (watched ? "saw GainIntimacy" : "saw no GainIntimacy calls; judged by level") + "): " + all);

                        // Pregnancy: Intimacy's roll once per pair, in the lower-ID pawn's outcome. With the default group
                        // outcomes (everyone gets everything), f and g, who aren't lovers, are a pair too; Intimacy finds no
                        // father there and rolls nothing.
                        List<IntimacyWatch.Call> rolls = IntimacyWatch.calls.Where(x => x.method == "DoPregnancy" || x.method == "ContraceptiveCheck").ToList();
                        string method = IntimacyWatch.Any("DoPregnancy") ? "DoPregnancy" : "ContraceptiveCheck";
                        List<IntimacyWatch.Call> pairRolls = rolls.Where(x => x.method == method).ToList();
                        (Pawn, Pawn)[] pairs = { (a, b), (c, d), (e, f), (e, g), (f, g) };
                        bool oncePerPair = pairRolls.Count == pairs.Length && pairRolls.All(x => x.source == "srl")
                                           && pairs.All(pr => pairRolls.Count(x => (x.pawn == pr.Item1 && x.partner == pr.Item2) || (x.pawn == pr.Item2 && x.partner == pr.Item1)) == 1);
                        Outcome("pregnancy-roll-once-per-pair", oncePerPair, method + " calls: " + string.Join("; ", pairRolls.Select(x => x.pawn.LabelShort + "+" + x.partner?.LabelShort + "/" + x.source)));
                        bool contraceptiveUsed = !c.inventory.innerContainer.Contains(contraceptive) && contraceptive.Destroyed;
                        Outcome("contraceptive-used", contraceptiveUsed && !Pregnant(d),
                            c.LabelShort + "'s contraceptive " + (contraceptiveUsed ? "used up" : "still carried") + "; " + d.LabelShort + (Pregnant(d) ? " pregnant" : " not pregnant"));
                        Outcome("pregnancy-chance-setting", Pregnant(b) && Pregnant(f) && Pregnant(g),
                            "with Intimacy's pregnancy chance multiplier at " + PregnancyMultiplier + ": " + string.Join(", ", new[] { b, f, g }.Select(p => p.LabelShort + (Pregnant(p) ? " pregnant" : " not pregnant") + " (fertility " + p.GetStatValue(StatDefOf.Fertility).ToString("0.00") + ")")));

                        // The cooldown is shared: Intimacy's own lovin' waits for it too.
                        Outcome("cooldown-shared", lovers.All(p => p.mindState.canLovinTick > Now && !CanCurrentlyDoLovin(p)),
                            string.Join(", ", lovers.Select(p => p.LabelShort + " cooldown " + (p.mindState.canLovinTick - Now) + " ticks, Intimacy CanCurrentlyDoLovin=" + CanCurrentlyDoLovin(p))));

                        (Pawn who, string line)[] lines =
                        {
                            (a, D + a.LabelShort + " gets lovin' with " + b.LabelShort + ": next lovin' in "),
                            (b, D + b.LabelShort + " gets lovin' with " + a.LabelShort + ": next lovin' in "),
                            (c, D + c.LabelShort + " gets lovin' with " + d.LabelShort + ": next lovin' in "),
                            (d, D + d.LabelShort + " gets lovin' with " + c.LabelShort + ": next lovin' in "),
                            (e, D + e.LabelShort + "'s group lovin' outcomes."),
                            (f, D + f.LabelShort + "'s group lovin' outcomes."),
                            (g, D + g.LabelShort + "'s group lovin' outcomes."),
                        };
                        List<string> missing = new List<string>();
                        foreach ((Pawn who, string line) in lines)
                        {
                            string text = LastDiag(line);
                            IntimacyWatch.Call gain = IntimacyWatch.Of("GainIntimacy", who, "srl").FirstOrDefault();
                            string expected = gain == null ? "Intimacy's Intimacy need " : "Intimacy's Intimacy need " + gain.before.ToStringPercent() + " to " + gain.after.ToStringPercent();
                            if (!text.Contains(expected) || !text.Contains("pregnancy left to Intimacy")) missing.Add(who.LabelShort + " expected '" + expected + "' and 'pregnancy left to Intimacy' in: " + text);
                        }
                        Outcome("diagnostics-outcome-lines", missing.Count == 0,
                            (missing.Count == 0 ? "each outcome line reports the Intimacy need change and Intimacy's pregnancy roll" : string.Join(" | ", missing))
                            + "; e.g. " + LastDiag(lines[2].line) + " || " + LastDiag(lines[4].line));
                        List<string> runErrors = Errors().Skip(runErrorBaseline).Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("no-errors", runErrors.Count == 0, runErrors.Count + " error(s) logged during the run" + (runErrors.Count == 0 ? "" : ": " + string.Join(" | ", runErrors.Take(5))));
                    }
                    Finish("all stages ran");
                    return;
            }
        }

        private void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            stage = Stage.Done;
            quitRequested = true;
            if (reason != "all stages ran") anyFail = true;
            foreach (string err in Errors().Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=intimacy tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
