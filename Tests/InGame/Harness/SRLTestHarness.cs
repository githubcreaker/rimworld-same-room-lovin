using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorldTests;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // In-game test for Same Room Lovin'. Inert unless the game is started with `-srltest=single` or `-srltest=group`.
    public class SRLTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const int TimeoutTicks = 30000;
        private const int SettleTicks = 1500;

        private string scenario;
        private bool active, setupDone, finished, quitRequested;
        private FieldInfo chanceField;
        private object oldChance;
        private int setupTick, passTick = -1, quitFrame;
        private readonly List<Pawn> pawns = new List<Pawn>();
        private readonly Dictionary<Pawn, Building_Bed> bedOf = new Dictionary<Pawn, Building_Bed>();
        private readonly Dictionary<Pawn, JobDef> lastJob = new Dictionary<Pawn, JobDef>();
        private readonly Dictionary<Pawn, List<string>> jobsSeen = new Dictionary<Pawn, List<string>>();
        private int errorsBefore;

        public SRLTestComponent(Game game)
        {
            active = TestBatch.Scenario("srltest", out scenario) && (scenario == "single" || scenario == "group") && !SRLTestPrereq.Skipped;
        }

        public override void GameComponentUpdate()
        {
            if (!active) return;
            if (quitRequested)
            {
                if (++quitFrame == 30) TestBatch.ExitOrContinue("srltest", "single", "group", StartGroup);
                return;
            }
            if (finished) return;
            if (!setupDone)
            {
                if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent) return;
                setupDone = true;
                try { Setup(); }
                catch (Exception e) { Finish(false, "setup exception: " + e); }
                return;
            }
            SRLTestSpeed.RunFast();
        }

        private static void StartGroup()
        {
            SRLTestPrereqComponent.ResetStart();
            LongEventHandler.QueueLongEvent(() =>
            {
                Root_Play.SetupForQuickTestPlay();
                PageUtility.InitGameStart();
            }, "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
        }

        private void Setup()
        {
            Map map = Find.CurrentMap;
            bool group = scenario == "group";
            int n = group ? 3 : 2;

            // Which copy of the mod, which folders and which DLL did the game load?
            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            if (mcp == null) { Finish(false, "Same Room Lovin' is not among the running mods"); return; }
            Log.Message(P + "mod packageId=" + mcp.PackageIdPlayerFacing + " root=" + mcp.RootDir);
            Log.Message(P + "folders loaded=" + string.Join(" | ", mcp.foldersToLoadDescendingOrder));
            foreach (Assembly a in mcp.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + a.GetName().Name + " mvid=" + a.ManifestModule.ModuleVersionId + " path=" + a.Location);

            Type settings = GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_Settings");
            if (settings == null) { Finish(false, "type SameRoomLovin.SRL_Settings not found"); return; }
            FieldInfo groupChance = settings.GetField("groupChance", BindingFlags.Public | BindingFlags.Static);
            chanceField = groupChance;
            oldChance = groupChance.GetValue(null);
            groupChance.SetValue(null, group ? 100 : 0);

            foreach (string d in new[] { "SRL_Lovin_Standard", "SRL_Lovin_Group_Primary", "SRL_Lovin_Group_Secondary" })
                if (DefDatabase<JobDef>.GetNamedSilentFail(d) == null) { Finish(false, "JobDef missing: " + d); return; }

            ThinkTreeDef humanlike = DefDatabase<ThinkTreeDef>.GetNamed("Humanlike");
            bool patched = humanlike.thinkRoot.ThisAndChildrenRecursive.Any(t => t.GetType().FullName == "SameRoomLovin.SRL_ThinkNode_ChancePerHour");
            bool vanillaLovinLeft = humanlike.thinkRoot.ThisAndChildrenRecursive.Any(t => t.GetType() == typeof(JobGiver_DoLovin));
            Log.Message(P + "think tree patched=" + patched + " vanillaJobGiverDoLovinStillPresent=" + vanillaLovinLeft);
            if (!patched) { Finish(false, "Humanlike think tree patch not applied"); return; }

            DebugSettings.alwaysDoLovin = true;

            // A closed, roofed bedroom with one single bed per pawn.
            CellRect rect = FindRoomRect(map, 9, 6);
            foreach (IntVec3 c in rect)
            {
                foreach (Thing t in c.GetThingList(map).ToList())
                    if (!(t is Pawn)) t.Destroy(DestroyMode.Vanish);
            }
            foreach (IntVec3 c in rect.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, c, map, WipeMode.Vanish);
            }
            foreach (IntVec3 c in rect.ContractedBy(1))
                map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);

            for (int i = 0; i < n; i++)
            {
                IntVec3 bedPos = new IntVec3(rect.minX + 1 + i * 2, 0, rect.minZ + 1);
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, bedPos, map, Rot4.North, WipeMode.Vanish);

                PawnGenerationRequest req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                    forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false,
                    fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: i % 2 == 0 ? Gender.Male : Gender.Female);
                Pawn p = PawnGenerator.GeneratePawn(req);
                GenSpawn.Spawn(p, bed.Position, map);
                p.ownership.ClaimBedIfNonMedical(bed);
                pawns.Add(p);
                bedOf[p] = bed;
                jobsSeen[p] = new List<string>();
            }
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    pawns[i].relations.AddDirectRelation(PawnRelationDefOf.Lover, pawns[j]);
            // The lovers aren't married: an ideoligion against sharing a bed with a non-spouse rules them out of each
            // other's lovin'.
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);

            foreach (Pawn p in pawns)
            {
                p.needs.rest.CurLevel = 0.05f;
                if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
                p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, bedOf[p]), JobCondition.InterruptForced);
            }

            Room room = bedOf[pawns[0]].GetRoom();
            Log.Message(P + "setup scenario=" + scenario + " groupChance=" + groupChance.GetValue(null) + " rect=" + rect
                + " room=" + room?.ID + " roomBeds=" + room?.ContainedBeds.Count() + " pawns="
                + string.Join(", ", pawns.Select(p => p.LabelShort + "(" + p.gender + ", bed " + bedOf[p].Position + ")")) + (cleared.Length > 0 ? "; " + cleared.TrimEnd(' ', ';') : ""));
            if (pawns.Select(p => bedOf[p].GetRoom()).Distinct().Count() != 1) { Finish(false, "beds are not in one room"); return; }

            errorsBefore = ErrorCount();
            setupTick = Find.TickManager.TicksGame;
            SRLTestSpeed.RunFast();
        }

        private static CellRect FindRoomRect(Map map, int w, int h)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 50f, useCenter: true))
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
            throw new Exception("no clear land for the test room");
        }

        public override void GameComponentTick()
        {
            if (!active || !setupDone || finished || pawns.Count == 0) return;
            int t = Find.TickManager.TicksGame - setupTick;
            foreach (Pawn p in pawns)
            {
                JobDef jd = p.CurJobDef;
                lastJob.TryGetValue(p, out JobDef prev);
                if (jd != prev)
                {
                    lastJob[p] = jd;
                    string name = jd?.defName ?? "none";
                    if (!jobsSeen[p].Contains(name)) jobsSeen[p].Add(name);
                    Log.Message(P + "t=" + t + " " + p.LabelShort + ": " + (prev?.defName ?? "none") + " -> " + name
                        + " (posture " + p.GetPosture() + ", in own bed " + (p.CurrentBed() == bedOf[p]) + ")");
                }
            }

            if (passTick < 0 && Satisfied()) passTick = t;
            if (passTick >= 0 && t - passTick >= SettleTicks) Finish(true, "all expected lovin' jobs ran and every pawn got the lovin' memory");
            else if (t > TimeoutTicks) Finish(false, "timeout after " + t + " ticks");
        }

        private bool Satisfied() => AllGotMemory() && RanExpectedJobs(out _);

        private bool AllGotMemory() => pawns.All(p => LovinMemories(p).Any());

        private bool RanExpectedJobs(out string detail)
        {
            if (scenario == "group")
            {
                int primary = pawns.Count(p => jobsSeen[p].Contains("SRL_Lovin_Group_Primary"));
                int secondary = pawns.Count(p => jobsSeen[p].Contains("SRL_Lovin_Group_Secondary"));
                detail = primary + " pawn(s) started group lovin' (1 needed) and " + secondary + " joined it (2 needed)";
                return primary >= 1 && secondary >= 2;
            }
            int standard = pawns.Count(p => jobsSeen[p].Contains("SRL_Lovin_Standard"));
            detail = standard + " of " + pawns.Count + " pawns had this mod's lovin'";
            return standard == pawns.Count;
        }

        private static IEnumerable<Thought_Memory> LovinMemories(Pawn p) =>
            p.needs?.mood?.thoughts?.memories?.Memories.Where(m => m.def == ThoughtDefOf.GotSomeLovin) ?? Enumerable.Empty<Thought_Memory>();

        private static int ErrorCount() => Log.Messages.Count(m => m.type == LogMessageType.Error);

        private void Finish(bool pass, string reason)
        {
            finished = true;
            int t = setupTick > 0 ? Find.TickManager.TicksGame - setupTick : 0;
            List<LogMessage> errors = Log.Messages.Where(m => m.type == LogMessageType.Error).Skip(errorsBefore).ToList();
            foreach (Pawn p in pawns)
            {
                Log.Message(P + "pawn " + p.LabelShort + " jobs=[" + string.Join(", ", jobsSeen[p]) + "] lovinMemories="
                    + string.Join(", ", LovinMemories(p).Select(m => m.otherPawn?.LabelShort ?? "?")) + " canLovinTick=" + p.mindState.canLovinTick
                    + " pregnant=" + (HediffDefOf.PregnantHuman != null && p.health.hediffSet.HasHediff(HediffDefOf.PregnantHuman)));
            }
            foreach (LogMessage e in errors.Take(5))
                Log.Message(P + "error seen: " + e.text.Split('\n')[0]);
            if (pass && errors.Count > 0) { pass = false; reason += ", but " + errors.Count + " error(s) were logged"; }
            // The result's checks, each on its own line, as the other scenarios log theirs, so that the runner counts them.
            // None before the setup has finished, as then nothing was tried.
            if (setupTick > 0)
            {
                bool jobs = RanExpectedJobs(out string detail);
                Log.Message(P + "TEST lovin-jobs " + (jobs ? "PASS" : "FAIL") + ": " + detail);
                int remembered = pawns.Count(p => LovinMemories(p).Any());
                Log.Message(P + "TEST lovin-memories " + (AllGotMemory() ? "PASS" : "FAIL") + ": " + remembered + " of "
                    + pawns.Count + " pawns got the lovin' memory");
                Log.Message(P + "TEST no-errors " + (errors.Count == 0 ? "PASS" : "FAIL") + ": " + errors.Count
                    + " error(s) logged during the run");
            }
            Log.Message(P + "RESULT " + (pass ? "PASS" : "FAIL") + " scenario=" + scenario + TestBatch.ResultId("srltest", pass) + " ticks=" + t + " errors=" + errors.Count + " : " + reason);
            if (GenCommandLine.TryGetCommandLineArg("srltestnext", out _)) chanceField?.SetValue(null, oldChance);
            quitRequested = true;
        }
    }
}
