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
    // With `-srltest=brokensetup`, makes the mod's setup of its Romance On The Rim hook throw at startup, as reflection
    // on another mod's changed code could. It throws once the setup has bound the hook, so the hook must be turned off
    // again, not just left unbound. RimWorld runs every Mod constructor before any [StaticConstructorOnStartup] static
    // constructor, so the patch is in place before SRL_ModHooks sets up its hooks. The mod's patch on the inspection
    // pane fails too, as it would if the game's method changed. Other scenarios leave the mod alone.
    public class SRLBrokenSetupMod : Mod
    {
        public const string Thrown = "srltest: the setup of the Romance On The Rim hook throws";
        public const string PaneThrown = "srltest: the patch on the inspection pane throws";

        // Why a patch couldn't be made, or null; the scenario reports it.
        public static string patchProblem;

        public SRLBrokenSetupMod(ModContentPack content) : base(content)
        {
            if (GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "brokensetup") Patch();
        }

        // Apart from the constructor, so that scenarios without Harmony never load its types.
        private static void Patch()
        {
            try
            {
                Type hooks = GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_ModHooks") ?? throw new Exception("SameRoomLovin.SRL_ModHooks not found");
                MethodInfo setup = AccessTools.Method(hooks, "FindRomanceOnTheRimHooks") ?? throw new Exception("SRL_ModHooks.FindRomanceOnTheRimHooks not found");
                Type partnerReport = GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_PartnerReport") ?? throw new Exception("SameRoomLovin.SRL_PartnerReport not found");
                MethodInfo patchPane = AccessTools.Method(partnerReport, "Patch") ?? throw new Exception("SRL_PartnerReport.Patch not found");
                var harmony = new Harmony("srltest.brokensetup");
                harmony.Patch(setup, postfix: new HarmonyMethod(typeof(SRLBrokenSetupMod), nameof(Postfix)));
                harmony.Patch(patchPane, prefix: new HarmonyMethod(typeof(SRLBrokenSetupMod), nameof(BeforePanePatch)));
            }
            catch (Exception e)
            {
                patchProblem = e.ToString();
            }
        }

        // A postfix, so the setup has run and bound the hook first. A prefix would throw before anything was bound.
        public static void Postfix() => throw new InvalidOperationException(Thrown);

        // A prefix, so the mod's own patch is never made, as when Harmony itself throws.
        public static void BeforePanePatch() => throw new InvalidOperationException(PaneThrown);
    }

    // A hooked mod's setup that throws at startup turns off only that mod's hooks: SRL_ModHooks's static constructor
    // runs each mod's setup on its own. Romance On The Rim's setup, which runs first, throws once it has bound its hook
    // (SRLBrokenSetupMod), and Way Better Romance's, which runs after it, still works. One warning names Romance On The
    // Rim and carries the exception; the startup report is logged as a warning and says Romance On The Rim's hooks
    // failed to set up, while Way Better Romance's line is as usual; an asexual pawn starts no lovin', by Way Better
    // Romance's rule; and a pair in separate beds has this mod's lovin' to the end, without Romance On The Rim's need,
    // and with no errors. Were the exception to escape, SRL_ModHooks wouldn't load, and every lovin' job of this mod,
    // which calls it, would fail. The mod's patch on the inspection pane throws too (SRLBrokenSetupMod). One warning
    // says so, the report names it and counts it as a problem on its own, the pane has no patch of the mod's, and the pair's job
    // still names the partner. Needs Harmony, Romance On The Rim and Way Better Romance loaded before this mod, and
    // diagnostic logging on in the scratch settings.
    public class SRLBrokenSetupTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string D = "[Same Room Lovin'] ";
        private const int Calls = 40;

        private enum Stage { Start, Wait, Running, Done }

        private readonly bool active;
        private Stage stage = Stage.Start;
        private int stageTick, quitFrame;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn c, d, e, f;

        public SRLBrokenSetupTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "brokensetup" && !SRLTestPrereq.Skipped;
        }

        private static int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);

        private static bool GotLovinWith(Pawn p, Pawn other) =>
            p.needs?.mood?.thoughts.memories.Memories.Any(m => m.def.defName == "GotSomeLovin" && m.otherPawn == other) ?? false;

        // Apart from its caller, as the mod's own Harmony code is.
        private static bool PanePatched() =>
            Harmony.GetPatchInfo(AccessTools.Method(typeof(InspectPaneFiller), nameof(InspectPaneFiller.DrawInspectString)))?.Owners.Contains("githubcreaker.SameRoomLovin") ?? false;

        // Whether the report would be a warning if the Romance On The Rim hook had been set up.
        private static bool ProblemWithoutRomance()
        {
            Type hooks = ModType("SameRoomLovin.SRL_ModHooks");
            FieldInfo gain = hooks.GetField("romanceOnTheRimGain", BindingFlags.NonPublic | BindingFlags.Static);
            object was = gain.GetValue(null);
            gain.SetValue(null, new Action<Pawn, float>((_, _) => { }));
            try { return (bool)hooks.GetProperty("HasProblem", BindingFlags.Public | BindingFlags.Static).GetValue(null); }
            finally { gain.SetValue(null, was); }
        }

        private static Job GiveLovinJob(Pawn pawn)
        {
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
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
            // Held on cooldown until the harness starts lovin' itself, so no lovin' gets in first.
            p.mindState.canLovinTick = Now + 1000000;
            // Way Better Romance calls everyone outside recreation time busy; with Anything all day, only the job
            // counts.
            for (int hour = 0; hour < 24; hour++) p.timetable?.SetAssignment(hour, TimeAssignmentDefOf.Anything);
            pawns.Add(p);
            return p;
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
                else SRLTestSpeed.RunFast();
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
            DebugSettings.alwaysDoLovin = false;
            if (SRLBrokenSetupMod.patchProblem != null) { Finish("couldn't make the mod's setup throw: " + SRLBrokenSetupMod.patchProblem); return; }

            // One warning, counted with its repeats, for Romance On The Rim alone.
            const string Warning = D + "Setting up this mod's hooks into Romance On The Rim failed, so none of them are in use; the other mods' hooks still are. ";
            List<LogMessage> warnings = Log.Messages.ToList().Where(m => m.type == LogMessageType.Warning && m.text.StartsWith(D + "Setting up this mod's hooks")).ToList();
            int count = warnings.Sum(m => m.repeats);
            Outcome("setup-warning", count == 1 && warnings[0].text.StartsWith(Warning) && warnings[0].text.Contains(SRLBrokenSetupMod.Thrown),
                count + " warning(s) about setting up hooks (one expected, for Romance On The Rim, with the exception): "
                + (warnings.Count == 0 ? "none" : string.Join(" | ", warnings.Select(m => m.text.Split('\n')[0]))));

            bool diagOn = (bool)ModType("SameRoomLovin.SRL_Settings").GetField("diagnosticLogging").GetValue(null);
            LogMessage report = DiagLines().FirstOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
            string Line(string mod) => report?.text.Split('\n').FirstOrDefault(l => l.StartsWith("    " + mod + " [")) ?? "(missing)";
            string rotrLine = Line("Romance On The Rim"), wbrLine = Line("Way Better Romance");
            Outcome("startup-report", diagOn && report != null && report.type == LogMessageType.Warning
                && rotrLine == "    Romance On The Rim [telardo.RomanceOnTheRim]: active, but setting up its hooks failed, so none of them are in use (see the warning earlier in the log)"
                && wbrLine.StartsWith("    Way Better Romance [divineDerivative.Romance]: active: lovers sharing a bed get vanilla's lovin' job")
                && wbrLine.Contains("asexual pawns don't start lovin'") && wbrLine.Contains("sex-repulsed partners are left out")
                && wbrLine.Contains("its hookups and dates don't interrupt this mod's lovin'") && !wbrLine.Contains("Not found"),
                "diagnosticLogging=" + diagOn + "; startup report " + (report == null ? "missing" : "logged as " + report.type + " (a warning expected)")
                + "; " + rotrLine.Trim() + " || " + wbrLine.Trim());

            const string PaneWarning = D + "Couldn't patch the inspection pane. Only this mod's jobs will name partners, without a tooltip. ";
            List<LogMessage> paneWarnings = Log.Messages.ToList().Where(m => m.type == LogMessageType.Warning && m.text.StartsWith(D + "Couldn't patch")).ToList();
            int paneCount = paneWarnings.Sum(m => m.repeats);
            Outcome("pane-patch-warning", paneCount == 1 && paneWarnings[0].text.StartsWith(PaneWarning) && paneWarnings[0].text.Contains(SRLBrokenSetupMod.PaneThrown) && !PanePatched(),
                paneCount + " warning(s) about a failed patch (one expected, for the inspection pane, with the exception): "
                + (paneWarnings.Count == 0 ? "none" : string.Join(" | ", paneWarnings.Select(m => m.text.Split('\n')[0]))) + "; pane patched by the mod=" + PanePatched());
            string paneLine = report?.text.Split('\n').FirstOrDefault(l => l.StartsWith("    Partner names: ")) ?? "(missing)";
            bool problem = ProblemWithoutRomance();
            Outcome("pane-patch-report", paneLine == "    Partner names: this mod's jobs only, without a tooltip (patch failed)" && problem,
                paneLine.Trim() + "; a problem even with the Romance On The Rim hook in place=" + problem);

            Map map = Find.CurrentMap;
            CellRect rect = FindClearRect(map, 10, 6);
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
            List<Building_Bed> beds = Enumerable.Range(0, 4).Select(k =>
            {
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, new IntVec3(rect.minX + 1 + 2 * k, 0, rect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                return bed;
            }).ToList();
            // c is asexual, so starts no lovin' with d; e and f have lovin'.
            c = MakePawn(map, beds[0].Position, Gender.Male);
            d = MakePawn(map, beds[1].Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            e = MakePawn(map, beds[2].Position, Gender.Male);
            f = MakePawn(map, beds[3].Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            // Random asexual traits (Way Better Romance's ace traits included) would spoil the pair meant to have
            // lovin'.
            string cleared = string.Concat(pawns.Select(SRLTestPrep.ClearWbrAsexualTraits));
            SRLTestPrep.MakeAsexual(c);
            string bedBans = SRLTestIdeo.ClearBedSharingBans(pawns);
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + rect + ": asexual " + c.LabelShort + " + " + d.LabelShort + " (lovers), " + e.LabelShort + " + " + f.LabelShort
                + " (lovers), each in a single bed. " + bedBans + cleared);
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
                        foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
                        // Way Better Romance's start check, set up after Romance On The Rim's setup threw.
                        int cJobs = Enumerable.Range(0, Calls).Count(_ => GiveLovinJob(c) != null);
                        string cLine = LastDiag(D + c.LabelShort + " starts no lovin'");
                        Outcome("wbr-rule", cJobs == 0 && cLine.Contains("Way Better Romance doesn't let asexual pawns start lovin', and " + c.LabelShort + " is asexual"),
                            "asexual " + c.LabelShort + " got " + cJobs + " lovin' jobs in " + Calls + " calls; " + cLine);
                        Job job = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e)).FirstOrDefault(x => x != null);
                        if (job == null) { Finish(e.LabelShort + " got no lovin' job: " + LastDiag(D + e.LabelShort)); return; }
                        e.jobs.StartJob(job, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.Running);
                    return;

                case Stage.Running:
                    if (t == 30)
                    {
                        // This mod's job driver calls SRL_ModHooks as it starts.
                        bool running = e.CurJobDef?.defName == "SRL_Lovin_Standard" && f.CurJobDef?.defName == "SRL_Lovin_Standard";
                        Outcome("lovin-running", running, e.LabelShort + "=" + e.CurJobDef?.defName + ", " + f.LabelShort + "=" + f.CurJobDef?.defName + " (SRL_Lovin_Standard expected for both)");
                        if (!running) { Finish("lovin' did not run as expected"); return; }
                        Find.Selector.ClearSelection();
                        Find.Selector.Select(e, playSound: false);
                        string named = e.GetJobReport();
                        Find.Selector.ClearSelection();
                        Outcome("partner-named-without-patch", named == "Lovin' with " + f.LabelShort + ".", e.LabelShort + "'s job reads '" + named + "'");
                    }
                    if (t <= 30 || (pawns.Any(InLovin) && t < 6000)) return;
                    {
                        if (pawns.Any(InLovin)) { Finish("lovin' still running after 6000 ticks: " + string.Join(", ", pawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        // The outcome as usual, but nothing from the Romance On The Rim hook, which is off.
                        string eLine = LastDiag(D + e.LabelShort + " gets lovin' with " + f.LabelShort), fLine = LastDiag(D + f.LabelShort + " gets lovin' with " + e.LabelShort);
                        Outcome("outcome-without-romance-need", GotLovinWith(e, f) && GotLovinWith(f, e) && eLine != "(none)" && fLine != "(none)"
                                                                && !eLine.Contains("Romance On The Rim") && !fLine.Contains("Romance On The Rim"),
                            "lovin' memories " + e.LabelShort + "=" + GotLovinWith(e, f) + ", " + f.LabelShort + "=" + GotLovinWith(f, e)
                            + "; outcome lines, which shouldn't name Romance On The Rim: " + eLine + " || " + fLine);
                        // From startup on: had the exception escaped, the game would have logged SRL_ModHooks failing
                        // to load.
                        List<string> errors = Errors().Select(m => m.text.Split('\n')[0]).ToList();
                        Outcome("no-errors", errors.Count == 0, errors.Count + " error(s) logged since startup" + (errors.Count == 0 ? "" : ": " + string.Join(" | ", errors.Take(5))));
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
            foreach (string err in Errors().Take(5).Select(m => m.text.Split('\n')[0]))
                Log.Message(P + "error seen: " + err);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=brokensetup tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
