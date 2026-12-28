using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorldTests;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Checks the settings: their defaults, the settings page (it fits its window, and scrolls in a shorter one), its
    // three buttons that set every setting at once, saving them, and what the group-outcome and beds-outdoors settings
    // do. The ideology scenario checks what the two Ideology settings do, and removal-prep the "Prepare to remove this
    // mod" setting. Also checks the translations, the mod's name in the list of mod settings, the status text of the
    // three lovin' jobs, and diagnostic logging with its report. The language scenario runs the same checks after
    // switching at the menu.
    public class SRLSettingsTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";

        private enum Stage { Start, Ui, OutdoorWait, GroupSetup, GroupWait, GroupRunning, GroupEnding, Persistence, Done }

        // The starter is everyone's lover. In the mixed groups, partners 1 and 3 are also lovers of
        // each other, while partner 2 is only the starter's lover. Logging is on for runs 1 and 2 only.
        private static readonly (string mode, int size, bool mixed)[] GroupRuns =
        {
            ("Everyone", 3, false), ("MoodThoughtsForAll", 3, false), ("Everyone", 8, false), ("LoversOnly", 3, false),
            ("LoversOnly", 4, true), ("MoodThoughtsForAll", 4, true)
        };
        private string RunLabel => GroupRuns[groupModeIndex].mode + (GroupRuns[groupModeIndex].size == 3 ? "" : "-" + GroupRuns[groupModeIndex].size);
        // Partner beds sit 4, 10, 20 and 40 cells from the tested pawn's bed.
        private static readonly int[] PartnerOffsets = { 4, 10, 20, 40 };
        private static readonly (string mode, int partners)[] OutdoorExpectations =
        {
            ("AnyDistance", 4), ("WithinLongDistance", 3), ("WithinMediumDistance", 2), ("WithinShortDistance", 1), ("EnclosedRoomsOnly", 0)
        };

        // What each of the page's three buttons sets, in the order drawn. All three also set the group chance to 5% and
        // turn off "No ideoligion penalties" and diagnostic logging. They go by their translation keys, so Moderate Default
        // is "Modern" here, its name in 1.5.6.
        private static readonly (string button, string group, string outdoor, string cells, string ideoligions)[] DefaultButtons =
        {
            ("Classic", "Everyone", "AnyDistance", null, "Ignore"),
            ("Modern", "MoodThoughtsForAll", "WithinMediumDistance", "12", "FollowBedSharing"),
            ("Restrictive", "LoversOnly", "EnclosedRoomsOnly", null, "AvoidPenalizedLovin")
        };

        private readonly bool active;
        private readonly string scenario;
        private Stage stage = Stage.Start;
        private float hoverStart;
        private int stageTick, uiFrames, uiErrorBaseline, runErrorBaseline, groupModeIndex, lovinBefore, nonSpouseBefore, heardBefore, quitFrame;
        private bool anyFail, finished, quitRequested;
        private CountingSettingsDialog dialog;
        private ShortSettingsWindow shortWindow;
        // The settings page's height as drawn, the room the settings window gives it, and where it was scrolled to
        // after asking for far past its end.
        private float pageHeight, pageRoom, pageScroll;
        private readonly List<string> outcomes = new List<string>();
        private readonly List<Pawn> stagePawns = new List<Pawn>();
        private readonly List<CellRect> usedRects = new List<CellRect>();
        private Pawn outdoorPawn, indoorPawn, indoorPartner, sharedA, sharedB;
        private Building_Bed sharedBed;
        private const string D = "[Same Room Lovin'] ";
        private int diagBeforeWindow = -1, diagInWindow = -1;
        private readonly List<Pawn> outdoorPartners = new List<Pawn>();
        private readonly List<Building_Bed> outdoorBeds = new List<Building_Bed>();

        public SRLSettingsTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out scenario) && (scenario == "settings" || scenario == "language") && !SRLTestPrereq.Skipped;
        }

        // ---------- reflection into the mod ----------

        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);

        private static object CallStatic(string type, string method, params object[] args) =>
            (ModType(type).GetMethod(method, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("method not found: " + type + "." + method)).Invoke(null, args);

        private static FieldInfo SettingField(string name) =>
            ModType("SameRoomLovin.SRL_Settings").GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("setting not found: " + name);

        private static void SetSetting(string field, string enumType, string value) =>
            SettingField(field).SetValue(null, Enum.Parse(ModType("SameRoomLovin." + enumType), value));

        private static string GetSetting(string field) => SettingField(field).GetValue(null).ToString();

        private static List<Pawn> PartnersInRoom(Pawn pawn) =>
            ((Dictionary<Pawn, Building_Bed>)CallStatic("SameRoomLovin.SRL_LovePartnerRelationUtility", "GetPartnersInMyRoom", pawn))?.Keys.ToList() ?? new List<Pawn>();

        private static bool IsOutdoors(Room room) => (bool)CallStatic("SameRoomLovin.SRL_LovePartnerRelationUtility", "IsOutdoors", room);

        // Under the group-outcome setting as it is now.
        private static bool GetsFullGroupOutcome(Pawn a, Pawn b) =>
            (bool)CallStatic("SameRoomLovin.SRL_LovinUtility", "GetsFullGroupOutcome", a, b, SettingField("groupOutcomes").GetValue(null));

        private static Job GiveLovinJob(Pawn pawn, int groupChance)
        {
            SettingField("groupChance").SetValue(null, groupChance);
            object giver = Activator.CreateInstance(ModType("SameRoomLovin.SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            MethodInfo tryGiveJob = typeof(ThinkNode_JobGiver).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
        }

        private static Mod SrlMod() => LoadedModManager.ModHandles.First(m => m.GetType().FullName == "SameRoomLovin.SRL_Mod");

        // ---------- helpers ----------

        private static int ErrorCount() => Log.Messages.ToList().Count(m => m.type == LogMessageType.Error);

        // Diagnostic lines: each LogMessage counts its identical repeats in `repeats` (1 for a single message).
        private static List<LogMessage> DiagLines() => Log.Messages.ToList().Where(m => m.text.StartsWith(D)).ToList();
        private static int DiagTotal() => DiagLines().Sum(m => m.repeats);
        private static int DiagCount(string contains) => DiagLines().Where(m => m.text.Contains(contains)).Sum(m => m.repeats);
        private static string LastDiag(string contains) => DiagLines().LastOrDefault(m => m.text.Contains(contains))?.text ?? "(none)";
        private static void SetDiagnostics(bool on) => SettingField("diagnosticLogging").SetValue(null, on);

        private static int EventCount(HistoryEventDef def) => Find.HistoryEventsManager.GetRecentCountWithinTicks(def, Find.TickManager.TicksGame + 1000);

        private void Outcome(string test, bool pass, string detail)
        {
            if (!pass) anyFail = true;
            string line = test + " " + (pass ? "PASS" : "FAIL") + ": " + detail;
            outcomes.Add(line);
            Log.Message(P + "TEST " + line);
        }

        private static int Now => Find.TickManager.TicksGame;

        private void NextStage(Stage s)
        {
            stage = s;
            stageTick = Now;
        }

        private static string Names(IEnumerable<Pawn> pawns) => "[" + string.Join(", ", pawns.Select(p => p?.LabelShort)) + "]";

        private CellRect FindClearRect(Map map, int w, int h, bool outdoors)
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
                    if (t == null || t.IsWater || t.passability != Traversability.Standable || cell.GetFirstPawn(map) != null || cell.GetEdifice(map) != null || cell.GetThingList(map).Any(x => !x.def.destroyable) || cell.Fogged(map) || (outdoors && cell.Roofed(map)))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                {
                    usedRects.Add(r.ExpandedBy(2));
                    return r;
                }
            }
            throw new Exception("no clear land for a " + w + "x" + h + " test area");
        }

        private static Building_Bed SpawnBed(Map map, IntVec3 at)
        {
            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
            bed.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(bed, at, map, Rot4.North, WipeMode.Vanish);
            return bed;
        }

        // outdoor-distance-message: empty beds one cell across and 6, 12 and 24 cells along from the tested pawn's bed are
        // each a fraction of a cell past the matching outdoor limit. With diagnostic logging on, the reason each is ruled
        // out gives its distance to two decimals, so it never reads as the limit itself.
        private void CheckDistanceMessage(Map map)
        {
            bool diagnosticsWere = (bool)SettingField("diagnosticLogging").GetValue(null);
            SetDiagnostics(true);
            MethodInfo whyBedRuledOut = ModType("SameRoomLovin.SRL_LovePartnerRelationUtility").GetMethod("WhyBedRuledOut", BindingFlags.NonPublic | BindingFlags.Static)
                                        ?? throw new Exception("method not found: SRL_LovePartnerRelationUtility.WhyBedRuledOut");
            bool ok = true;
            List<string> reasons = new List<string>();
            foreach ((string mode, string distance) in new[] { ("WithinShortDistance", "6.08"), ("WithinMediumDistance", "12.04"), ("WithinLongDistance", "24.02") })
            {
                float range = (float)CallStatic("SameRoomLovin.SRL_Settings", "OutdoorRange", Enum.Parse(ModType("SameRoomLovin.OutdoorBedsMode"), mode));
                int cells = (int)Math.Round(range);
                Building_Bed bed = SpawnBed(map, outdoorBeds[0].Position + new IntVec3(cells, 0, 1));
                string reason = (string)whyBedRuledOut.Invoke(null, new object[] { outdoorBeds[0], bed, range });
                bed.Destroy();
                string expected = "in a bed outdoors " + distance + " cells away; the outdoor-beds setting allows " + cells;
                ok &= reason == expected;
                reasons.Add(mode + ": " + (reason ?? "not ruled out") + (reason == expected ? "" : " (expected: " + expected + ")"));
            }
            SetDiagnostics(diagnosticsWere);
            Outcome("outdoor-distance-message", ok, string.Join("; ", reasons));
        }

        private void CheckLanguage(string name, List<string> problems, string detail) =>
            Outcome(name, problems.Count == 0, problems.Count == 0 ? detail : string.Join("; ", problems));

        private static JobDef[] JobDefs() =>
            new[] { "SRL_Lovin_Standard", "SRL_Lovin_Group_Primary", "SRL_Lovin_Group_Secondary" }
                .Select(n => DefDatabase<JobDef>.GetNamed(n)).ToArray();

        private static bool JobsBound(JobDef[] defs) => defs.All(def =>
            ModType("SameRoomLovin.SRL_JobDefOf").GetField(def.defName)?.GetValue(null) == def);

        // Use the settings page's formatter on both sides of the switch. Older builds used Translate directly.
        private static string Outdoor(string key, string cells)
        {
            var format = ModType("SameRoomLovin.SRL_Settings").GetMethod("OutdoorText", BindingFlags.NonPublic | BindingFlags.Static)
                ?.CreateDelegate<Func<string, string, TaggedString>>();
            return format != null ? format(key, cells) : key.Translate(cells ?? "");
        }

        // Start in English without -quicktest. Queue the new colony behind the game's own reload of its definitions.
        [StaticConstructorOnStartup]
        private static class LanguageSwitch
        {
            internal static JobDef[] Before;
            internal static bool EnglishAtMenu;

            static LanguageSwitch()
            {
                if (GenCommandLine.TryGetCommandLineArg("srltest", out string name) && name == "language")
                    LongEventHandler.QueueLongEvent(Switch, "LoadingLongEvent", false, Abort);
            }

            private static void Switch()
            {
                Before = JobDefs();
                EnglishAtMenu = GenScene.InEntryScene && Current.Game == null && LanguageDatabase.activeLanguage.folderName == "English"
                    && JobsBound(Before) && Before.All(d => d.reportString == "lovin'.") && SrlMod().SettingsCategory() == "Same Room Lovin'"
                    && Outdoor("SRL_OutdoorBeds_WithinLongDistance", "24") == "Outdoors within a long distance (24 cells)"
                    && Outdoor("SRL_OutdoorBeds_WithinDistance_Desc", "24") == "With this option, partners outdoors count when their beds are at most 24 cells apart.";
                Log.Message(P + "switching from " + LanguageDatabase.activeLanguage.folderName + " to German at the menu, English checks=" + EnglishAtMenu);
                LanguageDatabase.SelectLanguage(LanguageDatabase.AllLoadedLanguages.Single(l => l.folderName == "German (Deutsch)"));
                LongEventHandler.QueueLongEvent(WaitAtMenu(), "LoadingLongEvent");
                LongEventHandler.QueueLongEvent(() =>
                {
                    Root_Play.SetupForQuickTestPlay();
                    PageUtility.InitGameStart();
                }, "GeneratingMap", true, Abort);
            }

            // Starting a map immediately after a language reload can stall the engine in 1.7.
            private static System.Collections.IEnumerable WaitAtMenu()
            {
                float until = UnityEngine.Time.realtimeSinceStartup + 5f;
                while (UnityEngine.Time.realtimeSinceStartup < until) yield return null;
            }

            private static void Abort(Exception error) => LongEventHandler.ExecuteWhenFinished(() =>
            {
                Log.Error(P + "RESULT FAIL scenario=language : " + error);
                Root.Shutdown();
            });
        }

        // job-reports: the status text of this mod's three lovin' jobs, as the game shows it for a pawn doing them. It is
        // vanilla's own for lovin', in the game's language, unless a translation (the test-only German file's, for a
        // group's partner) or another mod's patch gives the job its own. It is read as it is shown, so it follows
        // vanilla's when that changes, as it does when the player changes the language at the title screen. A vanilla
        // text that names the job's target isn't used: a group's starter has its bed there. This mod may ship a German
        // translation that gives the jobs their own texts, so the two jobs checked against vanilla's are put back to the
        // text in this mod's defs first; the test-only file loads later, so the partner's job keeps that one's.
        private void CheckJobReports(bool english)
        {
            const string unset = "lovin'.", changed = "SRLTest vanilla text.", own = "SRLTest own text.";
            Pawn pawn = Find.CurrentMap.mapPawns.FreeColonistsSpawned.First();
            JobDef[] defs = JobDefs();
            const string german = "hat Lovin' in der Gruppe.";
            string vanilla = JobDefOf.Lovin.reportString;
            string[] loaded = defs.Select(def => def.reportString).ToArray();
            bool ok = english ? vanilla == unset && loaded.All(text => text == unset) : vanilla != unset && loaded[2] == german;
            List<string> details = new List<string> { "vanilla's text '" + vanilla + "', the jobs' own '" + string.Join("', '", loaded) + "'" };
            void Check(string when, string first, string second, string third)
            {
                string[] expected = { first, second, third };
                string[] shown = defs.Select(def => JobMaker.MakeJob(def, pawn, pawn).GetReport(pawn)).ToArray();
                bool same = shown.SequenceEqual(expected);
                ok &= same;
                details.Add(when + ": '" + string.Join("', '", shown) + "'" + (same ? "" : " (expected '" + string.Join("', '", expected) + "')"));
            }
            string Partner(string text) => english ? text : german;
            try
            {
                defs[0].reportString = defs[1].reportString = unset;
                Check("with no text of their own", vanilla, vanilla, Partner(vanilla));
                JobDefOf.Lovin.reportString = changed;
                Check("with vanilla's text changed", changed, changed, Partner(changed));
                defs[0].reportString = own;
                Check("with the pair job's own text", own, changed, Partner(changed));
                defs[0].reportString = unset;
                foreach (string target in new[] { "TargetA", "{TARGETA_labelShort}", "{0}", "{0_labelShort}" })
                {
                    JobDefOf.Lovin.reportString = "SRLTest lovin' " + target + ".";
                    Check("with " + target + " in vanilla's text", unset, unset, Partner(unset));
                }
            }
            finally
            {
                JobDefOf.Lovin.reportString = vanilla;
                for (int i = 0; i < defs.Length; i++) defs[i].reportString = loaded[i];
            }
            Outcome("job-reports", ok, string.Join("; ", details));
        }

        // Without Harmony the job drivers supply the names, including when a translation has its own report.
        private void CheckPartnerNames()
        {
            Pawn member = stagePawns[1];
            Find.Selector.ClearSelection();
            Find.Selector.Select(member, playSound: false);
            string report = member.GetJobReport();
            Find.Selector.ClearSelection();
            string plain = member.GetJobReport();
            string names = new[] { stagePawns[0].LabelShort, stagePawns[2].LabelShort }.ToCommaList(useAnd: true);
            bool english = LanguageDatabase.activeLanguage.folderName == "English";
            string expected = english ? "Lovin' with " + names + "." : plain.TrimEnd('.') + " (" + names + ").";
            Outcome("partner-names", report == expected && plain != report, $"selected '{report}', expected '{expected}', unselected '{plain}'");
            if (english) return;

            // The member has its own job translation. The starter uses the lower-case keyed sentence.
            // Read the driver directly because the game capitalizes its answer a second time.
            Pawn starter = stagePawns[0];
            Find.Selector.Select(starter, playSound: false);
            string driver = starter.jobs.curDriver.GetReport();
            Find.Selector.ClearSelection();
            string list = SRLTestColony.CurrentPartners(starter).Select(p => p.LabelShort).ToCommaList(useAnd: true);
            string one = "SRL_OneOther".Translate(1).Resolve(), several = "SRL_Others".Translate(2).Resolve();
            Outcome("translated-partners", driver == "Hat Sex mit " + list + "." && one == "1 weiteren Person" && several == "2 weiteren Personen",
                $"starter '{driver}', partners '{list}', counts '{one}' and '{several}'");
        }

        // Without Harmony nothing measures the text as it is drawn, so the job's own text must fit two lines of the
        // pane, with as many names as it can and a count for the rest.
        private void CheckLongPartnerList()
        {
            Pawn starter = stagePawns[0];
            List<Pawn> partners = SRLTestColony.CurrentPartners(starter);
            Dictionary<Pawn, Name> names = partners.ToDictionary(p => p, p => p.Name);
            GameFont font = Text.Font;
            bool wrap = Text.WordWrap;
            try
            {
                for (int i = 0; i < partners.Count; i++) partners[i].Name = new NameSingle("Partner with a particularly long name " + (i + 1));
                string[] labels = partners.Select(p => p.LabelShort).ToArray();
                Find.Selector.ClearSelection();
                Find.Selector.Select(starter, playSound: false);
                string report = starter.GetJobReport();
                // The pane leaves 12 units free on each side, and 16 for a scrollbar.
                float width = InspectPaneUtility.PaneWidthFor((IInspectPane)MainButtonDefOf.Inspect.TabWindow) - 40f;
                Text.Font = GameFont.Small;
                Text.WordWrap = true;
                float twoLines = Text.CalcHeight("A\nA", width);
                string Sentence(int named)
                {
                    int left = labels.Length - named;
                    string more = (left == 1 ? "SRL_OneOther" : "SRL_Others").Translate(left).Resolve();
                    return "SRL_LovinWith".Translate(labels.Take(named).Append(more).ToCommaList(useAnd: true)).Resolve().CapitalizeFirst();
                }
                int most = Enumerable.Range(0, labels.Length).TakeWhile(n => Text.CalcHeight(Sentence(n), width) <= twoLines).Count() - 1;
                Outcome("long-partner-list", most > 0 && most < labels.Length - 1 && report == Sentence(most),
                    "two lines of " + width + " units fit " + most + " of " + labels.Length + " names; the job reads '" + report + "'");
            }
            finally
            {
                Text.Font = font;
                Text.WordWrap = wrap;
                Find.Selector.ClearSelection();
                foreach (Pawn p in partners) p.Name = names[p];
            }
        }

        // Derive the expected pairs from the room we set up, independently of the mod's eligibility check.
        private bool ExpectFullOutcome(Pawn a, Pawn b)
        {
            if (a == b) return false;
            var run = GroupRuns[groupModeIndex];
            if (run.mode == "Everyone" || a == stagePawns[0] || b == stagePawns[0]) return true;
            return run.mixed && ((a == stagePawns[1] && b == stagePawns[3]) || (a == stagePawns[3] && b == stagePawns[1]));
        }

        // What other mods hear when a group ends: each member once, with only those it got the full outcome with.
        private void CheckCallbacks()
        {
            List<(int tick, int pawn, int[] with)> heard = SRLTestColony.Outcomes().Skip(heardBefore).ToList();
            List<string> wrong = new List<string>();
            foreach (Pawn p in stagePawns)
            {
                List<Pawn> expected = stagePawns.Where(q => ExpectFullOutcome(p, q)).ToList();
                List<int[]> got = heard.Where(o => o.pawn == p.thingIDNumber).Select(o => o.with).ToList();
                if (got.Count != 1 || !got[0].OrderBy(id => id).SequenceEqual(expected.Select(q => q.thingIDNumber).OrderBy(id => id)))
                    wrong.Add(p.LabelShort + " heard of " + got.Count + " time(s), with " + string.Join(" and ", got.Select(ids => Names(stagePawns.Where(q => ids.Contains(q.thingIDNumber)))))
                              + " (expected once, with " + Names(expected) + ")");
            }
            Outcome("group-callbacks-" + RunLabel, wrong.Count == 0, wrong.Count == 0
                ? "each of the " + stagePawns.Count + " members once, with " + (GroupRuns[groupModeIndex].mode == "Everyone" ? "everyone else" : "each of their lovers")
                : string.Join("; ", wrong));
        }

        private List<Building_Bed> MakeRoom(Map map, int beds)
        {
            CellRect rect = FindClearRect(map, beds * 2 + 3, 6, outdoors: false);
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
                result.Add(SpawnBed(map, new IntVec3(rect.minX + 1 + i * 2, 0, rect.minZ + 1)));
            return result;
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
            stagePawns.Add(p);
            return p;
        }

        private static void Release(IEnumerable<Pawn> pawns)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = -1;
        }

        // Also holds the pawns on lovin' cooldown until the test calls the giver (Release): otherwise a pawn's own
        // hourly roll can start lovin' first and reserve the partners the test expects.
        private static void LieDownAll(IList<Pawn> pawns, IList<Building_Bed> beds)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = Now + 1000000;
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            if (cleared.Length > 0) Log.Message(P + cleared);
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].ownership.ClaimBedIfNonMedical(beds[i]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int i = 0; i < pawns.Count; i++)
                pawns[i].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[i]), JobCondition.InterruptForced);
        }

        private static bool AllInBed(IEnumerable<Pawn> pawns) => pawns.All(p => p.CurrentBed() != null);

        private void ClearStagePawns()
        {
            foreach (Pawn p in stagePawns)
                if (!p.Destroyed) p.Destroy(DestroyMode.Vanish);
            stagePawns.Clear();
        }

        private static IEnumerable<Pawn> LovinMemoryPartners(Pawn p) =>
            p.needs?.mood?.thoughts?.memories?.Memories.Where(m => m.def == ThoughtDefOf.GotSomeLovin).Select(m => m.otherPawn) ?? Enumerable.Empty<Pawn>();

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
                else if (stage == Stage.Ui) UiStep();
                else SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        public override void GameComponentTick()
        {
            if (!active || finished || stage == Stage.Start || stage == Stage.Ui || stage == Stage.Done) return;
            try { Step(); }
            catch (Exception e) { Finish("exception in stage " + stage + ": " + e); }
        }

        private void Start()
        {
            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            if (mcp == null) { Finish("Same Room Lovin' is not among the running mods"); return; }
            foreach (Assembly asm in mcp.assemblies.loadedAssemblies)
                Log.Message(P + "assembly " + asm.GetName().Name + " mvid=" + asm.ManifestModule.ModuleVersionId);
            ModMetaData meta = mcp.ModMetaData;
            Log.Message(P + "mod identity: name=" + meta.Name + " packageId=" + meta.PackageIdPlayerFacing + " authors=" + meta.AuthorsString + " url=" + meta.Url
                + " supportedVersions=" + string.Join(",", meta.SupportedVersionsReadOnly.Select(v => v.ToString())) + " incompatibleWith=" + string.Join(",", meta.IncompatibleWith)
                + " PublishedFileId.txt present=" + File.Exists(Path.Combine(meta.RootDir.FullName, "About", "PublishedFileId.txt")) + " folder=" + mcp.FolderName);
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = ErrorCount();
            string groupDefault = GetSetting("groupOutcomes"), outdoorDefault = GetSetting("outdoorBeds"), diagDefault = GetSetting("diagnosticLogging");
            string ideoDefault = GetSetting("ideoligions"), penaltiesDefault = GetSetting("noPreceptPenalties"), chanceDefault = GetSetting("groupChance");
            Outcome("settings-defaults", groupDefault == "Everyone" && outdoorDefault == "AnyDistance" && diagDefault == "False" && ideoDefault == "Ignore" && penaltiesDefault == "False"
                                         && chanceDefault == "5",
                "with no saved settings, groupOutcomes=" + groupDefault + " outdoorBeds=" + outdoorDefault + " diagnosticLogging=" + diagDefault + " ideoligions=" + ideoDefault
                + " noPreceptPenalties=" + penaltiesDefault + " groupChance=" + chanceDefault + " (expected Everyone, AnyDistance, False, Ignore, False, 5)");
            // The settings page's text comes from Languages/<language>/Keyed. A German run uses a test-only German file
            // loaded after this mod, so that it wins over a translation this mod may ship. Its labels keep a lower-case
            // word after a colon, both outside and inside a replacement. The tooltip picks its words by the number of cells.
            // A key of the test mod's own, in English only, must fall back to English. Which language is
            // expected goes by that test mod: the game falls back to English without a word if it can't find the one
            // it was started in.
            CheckLanguage("translation-keys", TestLanguage.Keys("SRL_", TranslationKeys.All),
                "all " + TranslationKeys.All.Length + " English keys match the list in both directions");
            ModContentPack fixture = LoadedModManager.RunningModsListForReading.FirstOrDefault(m =>
                string.Equals(m.PackageIdPlayerFacing, "srltest.german", StringComparison.OrdinalIgnoreCase));
            bool english = fixture == null;
            if (!english)
            {
                CheckLanguage("english-fallback", TestLanguage.Fallback("SRLTest_EnglishOnly"), "the full English-only text, including any developer accents");
                CheckLanguage("job-injection", TestLanguage.Injected(fixture.RootDir), "the test translation reached the partner job");
            }
            if (scenario == "language")
            {
                JobDef[] current = JobDefs();
                Outcome("language-switch", LanguageSwitch.EnglishAtMenu && !english && LanguageSwitch.Before != null
                    && current.All(def => !LanguageSwitch.Before.Contains(def)) && JobsBound(current),
                    "the three English jobs at the main menu were replaced and the mod now holds all three current jobs");
                CheckLanguage("current-defs", TestLanguage.StaleDefs(SrlMod().GetType().Assembly), "no old definition remains in the mod");
            }
            string chance = "SRL_GroupChance".Translate(5);
            string anyLabel = Outdoor("SRL_OutdoorBeds_AnyDistance", null);
            string longLabel = Outdoor("SRL_OutdoorBeds_WithinLongDistance", "24");
            string mediumLabel = Outdoor("SRL_OutdoorBeds_WithinMediumDistance", "12");
            string shortLabel = Outdoor("SRL_OutdoorBeds_WithinShortDistance", "6");
            string distances = string.Join(" ", new[] { "24", "12", "6" }.Select(cells => Outdoor("SRL_OutdoorBeds_WithinDistance_Desc", cells)));
            bool textOk = english
                ? chance == "Group Lovin' Chance: 5%" && longLabel == "Outdoors within a long distance (24 cells)"
                : chance == "Gruppen-Lovin'-Chance: 5 %"
                  && anyLabel == "Im Freien: ohne Begrenzung" && longLabel == "Im Freien: bis zu vierundzwanzig Felder"
                  && mediumLabel == "Im Freien: bis zu zwölf Felder" && shortLabel == "Im Freien: bis zu 6 Felder"
                  && distances == "Betten im Freien mit 24 Feldern Abstand. Betten im Freien mit 12 Feldern Abstand. Betten im Freien mit nur 6 Feldern Abstand.";
            Outcome("translations", textOk, "group chance label '" + chance
                + "'; outdoor labels '" + anyLabel + "', '" + longLabel + "', '" + mediumLabel + "', '" + shortLabel + "'; distance tooltips '" + distances + "'");
            string name = SrlMod().SettingsCategory(), expectedName = english ? "Same Room Lovin'" : "Lovin' im selben Raum";
            Outcome("settings-name", name == expectedName, "the mod is listed in the mod settings as '" + name + "' (expected '" + expectedName + "')");
            CheckJobReports(english);
            stage = Stage.Ui;
        }

        // The settings page, counting how often its contents are drawn. Started with -Headless, the game draws no UI at
        // all, and a page that is never drawn logs no errors either.
        // It also finds the page's buttons as drawn, and can hold the mouse over one or press them.
        private sealed class CountingSettingsDialog : Dialog_ModSettings
        {
            public int Drawn;
            public UnityEngine.Rect Inner;
            // The buttons' rectangles on the screen: the clickable regions 30 units tall, which only buttons are here.
            public List<UnityEngine.Rect> Buttons = new List<UnityEngine.Rect>();
            // What each button says, read from the text drawn inside it the next time the page is drawn once
            // ReadCaptions is set.
            public bool ReadCaptions;
            public List<string> Captions = new List<string>();
            // The button the mouse is held over, or -1, and the tooltip each one gave the last time it was drawn that
            // way.
            public int Hover = -1;
            public readonly Dictionary<int, string> Tips = new Dictionary<int, string>();
            // Called once, the next time the page takes input, with what presses a button.
            public Action<Action<int>> OnInput;

            private static readonly FieldInfo FrameCalls = typeof(Verse.Sound.MouseoverSounds).GetField("frameCalls", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new Exception("MouseoverSounds.frameCalls not found");
            private static readonly FieldInfo ActiveTips = typeof(TooltipHandler).GetField("activeTips", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new Exception("TooltipHandler.activeTips not found");

            public CountingSettingsDialog(Mod mod) : base(mod) { }

            public override void DoWindowContents(UnityEngine.Rect inRect)
            {
                Drawn++;
                Inner = inRect;
                if (UnityEngine.Event.current.type != UnityEngine.EventType.Repaint)
                {
                    base.DoWindowContents(inRect);
                    Action<Action<int>> onInput = OnInput;
                    OnInput = null;
                    onInput?.Invoke(button => WithMouseOver(Buttons[button], () =>
                    {
                        // A click is both: the button goes down under the mouse, and comes up there.
                        foreach (UnityEngine.EventType type in new[] { UnityEngine.EventType.MouseDown, UnityEngine.EventType.MouseUp })
                        {
                            UnityEngine.Event.current.type = type;
                            base.DoWindowContents(inRect);
                        }
                    }));
                    return;
                }
                System.Collections.IList calls = (System.Collections.IList)FrameCalls.GetValue(null);
                int before = calls.Count;
                List<(string text, UnityEngine.Vector2 at)> texts = null;
                if (Hover >= 0)
                {
                    // The tooltips this draw asks for: the game notes the frame in each, new or not. One can be there
                    // already, from an earlier frame or because the real mouse lies over that button.
                    Dictionary<int, ActiveTip> tips = (Dictionary<int, ActiveTip>)ActiveTips.GetValue(null);
                    Dictionary<ActiveTip, int> frames = tips.Values.ToDictionary(tip => tip, tip => tip.lastTriggerFrame);
                    foreach (ActiveTip tip in frames.Keys) tip.lastTriggerFrame = -1;
                    WithMouseOver(Buttons[Hover], () => base.DoWindowContents(inRect));
                    Tips[Hover] = string.Join(" // ", tips.Values.Where(tip => tip.lastTriggerFrame != -1).Select(tip => tip.signal.text));
                    foreach (KeyValuePair<ActiveTip, int> was in frames)
                        if (was.Key.lastTriggerFrame == -1) was.Key.lastTriggerFrame = was.Value;
                }
                else if (ReadCaptions) texts = TextRecorder.Record(() => base.DoWindowContents(inRect));
                else base.DoWindowContents(inRect);
                Buttons = calls.Cast<object>().Skip(before).Select(c => (UnityEngine.Rect)c.GetType().GetField("rect").GetValue(c))
                    .Where(r => Math.Abs(r.height - 30f) < 0.1f).ToList();
                if (texts == null) return;
                ReadCaptions = false;
                Captions = Buttons.Select(b => string.Join(" // ", texts.Where(t => b.Contains(t.at)).Select(t => t.text))).ToList();
            }

            // Draws with the mouse over the middle of a rectangle on the screen. The engine works out where the mouse
            // is in each group and scroll view from its own pointer, so that is what moves, and moves back afterward.
            private static void WithMouseOver(UnityEngine.Rect onScreen, Action draw)
            {
                UnityStubs.Gui.IGuiBackend gui = UnityStubs.Gui.GuiBackend.Current;
                FieldInfo pointer = gui.GetType().GetField("physMouse", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new Exception("the engine's pointer (physMouse) not found in " + gui.GetType());
                UnityEngine.Event current = UnityEngine.Event.current;
                object pointerWas = pointer.GetValue(gui);
                UnityEngine.Vector2 mouseWas = current.mousePosition;
                UnityEngine.EventType typeWas = current.type;
                UnityEngine.Vector2 at = UnityEngine.GUIUtility.ScreenToGUIPoint(onScreen.center);
                UnityEngine.Vector2 device = gui.GuiToDevicePoint(at);
                try
                {
                    pointer.SetValue(gui, Activator.CreateInstance(pointer.FieldType, device.x, device.y));
                    current.mousePosition = at;
                    draw();
                }
                finally
                {
                    pointer.SetValue(gui, pointerWas);
                    current.mousePosition = mouseWas;
                    current.type = typeWas;
                }
            }
        }

        // defaults-<button>: with every setting changed to something else, pressing the button sets all of them, and
        // leaves "Prepare to remove this mod" as it was, on or off. Classic comes last, so that the rest of the run
        // starts from the defaults.
        private void CheckDefaultButtons(Action<int> press)
        {
            for (int i = DefaultButtons.Length - 1; i >= 0; i--)
            {
                (string button, string group, string outdoor, string _, string ideoligions) = DefaultButtons[i];
                // Another button's choice, or for beds outdoors one that no button makes.
                (string _, string otherGroup, string _, string _, string otherIdeoligions) = DefaultButtons[(i + 1) % DefaultButtons.Length];
                bool ok = true;
                List<string> presses = new List<string>();
                foreach (bool preparing in new[] { true, false })
                {
                    SettingField("groupChance").SetValue(null, 37);
                    SetSetting("groupOutcomes", "GroupOutcomeMode", otherGroup);
                    SetSetting("outdoorBeds", "OutdoorBedsMode", "WithinShortDistance");
                    SetSetting("ideoligions", "IdeoligionMode", otherIdeoligions);
                    SettingField("noPreceptPenalties").SetValue(null, true);
                    SetDiagnostics(true);
                    // Set and cleared within this call, as while it is on the mod ends its lovin' every frame.
                    SettingField("prepareRemoval").SetValue(null, preparing);
                    string before = AllSettings();
                    press(i);
                    string after = AllSettings(), expected = "5 " + group + " " + outdoor + " " + ideoligions + " False False " + preparing;
                    SettingField("prepareRemoval").SetValue(null, false);
                    SetDiagnostics(false);
                    ok &= after == expected;
                    presses.Add("'" + before + "' to '" + after + "'" + (after == expected ? "" : " (expected '" + expected + "')"));
                }
                Outcome("defaults-" + button.ToLowerInvariant(), ok, "pressing " + button + " Default changed " + string.Join(", and ", presses)
                    + " (group chance, group outcomes, beds outdoors, ideoligions, no penalties, logging, prepare removal)");
            }
        }

        private static string AllSettings() => string.Join(" ",
            new[] { "groupChance", "groupOutcomes", "outdoorBeds", "ideoligions", "noPreceptPenalties", "diagnosticLogging", "prepareRemoval" }.Select(GetSetting));

        // defaults-buttons: three buttons of one size, side by side and not touching, each with its own caption, as the
        // other checks tell them apart by their order. defaults-tooltips: each one's tooltip names everything it sets,
        // in the page's own words, and nothing in it is an untranslated key.
        private void CheckDefaultTooltips()
        {
            List<UnityEngine.Rect> b = dialog.Buttons;
            List<string> captions = DefaultButtons.Select(d => ("SRL_" + d.button + "Default").Translate().Resolve()).ToList();
            Outcome("defaults-buttons", b.Count == 3 && b.All(r => r.y == b[0].y && Math.Abs(r.width - b[0].width) < 0.1f) && b[0].xMax < b[1].x && b[1].xMax < b[2].x
                    && dialog.Captions.SequenceEqual(captions),
                b.Count + " button(s) on the page (3 expected, side by side): " + string.Join(", ", b) + "; they say '" + string.Join("', '", dialog.Captions)
                + "' (expected '" + string.Join("', '", captions) + "')");
            string off = ": " + "Off".Translate();
            List<string> wrong = new List<string>();
            for (int i = 0; i < DefaultButtons.Length; i++)
            {
                (string button, string group, string outdoor, string cells, string ideoligions) = DefaultButtons[i];
                string tip = dialog.Tips.TryGetValue(i, out string text) ? text : "";
                List<string> parts = new List<string>
                {
                    ("SRL_" + button + "Default_Desc").Translate(), "SRL_GroupChance".Translate(5),
                    "SRL_GroupOutcomes".Translate() + " " + ("SRL_GroupOutcomes_" + group).Translate(),
                    "SRL_OutdoorBeds".Translate() + " " + Outdoor("SRL_OutdoorBeds_" + outdoor, cells), "SRL_DiagnosticLogging".Translate() + off
                };
                List<string> ideology = new List<string>
                {
                    "SRL_Ideoligions".Translate() + " " + ("SRL_Ideoligions_" + ideoligions).Translate(), "SRL_NoPreceptPenalties".Translate() + off
                };
                wrong.AddRange(parts.Where(p => !tip.Contains(p)).Select(p => button + " lacks '" + p + "'"));
                wrong.AddRange(ideology.Where(p => tip.Contains(p) != ModsConfig.IdeologyActive).Select(p => button + (ModsConfig.IdeologyActive ? " lacks '" : " has, without Ideology, '") + p + "'"));
                if (tip.Contains("SRL_") || tip.Contains('{')) wrong.Add(button + " shows a key or a placeholder");
                Log.Message(P + "tooltip of " + button + " Default: " + tip.Replace("\n", " | "));
            }
            Outcome("defaults-tooltips", wrong.Count == 0, wrong.Count == 0 ? "each names everything its button sets" : string.Join("; ", wrong));
        }

        // The settings page in a window too short for it, as a wordy translation would need.
        private sealed class ShortSettingsWindow : Window
        {
            private readonly Mod mod;
            public int Drawn;
            public UnityEngine.Rect Inner;

            public ShortSettingsWindow(Mod mod)
            {
                this.mod = mod;
            }

            public override UnityEngine.Vector2 InitialSize => new UnityEngine.Vector2(900f, 320f);

            public override void DoWindowContents(UnityEngine.Rect inRect)
            {
                Drawn++;
                Inner = inRect;
                mod.DoSettingsWindowContents(inRect);
            }
        }

        private static FieldInfo SettingsField(string name) =>
            GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_Settings").GetField(name, BindingFlags.NonPublic | BindingFlags.Static);

        // Whether the mod's settings page keeps a scroll position and its height. A build from before the page
        // scrolled has neither; the checks on scrolling then fail and the others still run.
        private static bool CanScroll => SettingsField("scrollPosition") != null && SettingsField("contentHeight") != null;

        private const string NoScroll = "this build's settings page keeps no scroll position or height (SRL_Settings.scrollPosition, contentHeight), so it can't scroll";

        // Asks the page to scroll far past its end; the scroll view keeps it within the page.
        private static void ScrollFarDown() => SettingsField("scrollPosition").SetValue(null, new UnityEngine.Vector2(0f, 99999f));

        private static float Scroll() => ((UnityEngine.Vector2)SettingsField("scrollPosition").GetValue(null)).y;

        // The settings page: open it, take a screenshot, close it, and check it was drawn with nothing logged as an
        // error. It fits the settings window, so asked to scroll far down, it stays at the top. Then the same page in a
        // window too short for it: asked to scroll far down, it scrolls to its last row (the scrollbar shows in a
        // second screenshot).
        private void UiStep()
        {
            uiFrames++;
            if (uiFrames == 1)
            {
                uiErrorBaseline = ErrorCount();
                dialog = new CountingSettingsDialog(SrlMod());
                Find.WindowStack.Add(dialog);
            }
            else if (uiFrames == 60)
            {
                if (CanScroll) ScrollFarDown();
            }
            else if (uiFrames == 90)
            {
                ScreenshotTaker.TakeNonSteamShot("srl-settings");
                Log.Message(P + "screenshot requested: " + GenFilePaths.ScreenshotFolderPath + "/srl-settings.png");
            }
            else if (uiFrames == 92)
            {
                dialog.ReadCaptions = true;
            }
            else if (uiFrames is 95 or 100 or 105)
            {
                // The mouse over each button in turn, then left over the last until its tooltip shows (after 0.45 s).
                if (dialog.Buttons.Count == 3) dialog.Hover = (uiFrames - 95) / 5;
                hoverStart = UnityEngine.Time.realtimeSinceStartup;
            }
            else if (uiFrames == 110)
            {
                if (UnityEngine.Time.realtimeSinceStartup < hoverStart + 1f) uiFrames--;
                else ScreenshotTaker.TakeNonSteamShot("srl-settings-tooltip");
            }
            else if (uiFrames == 125)
            {
                dialog.Hover = -1;
                CheckDefaultTooltips();
                if (dialog.Buttons.Count == 3) dialog.OnInput = CheckDefaultButtons;
            }
            else if (uiFrames == 150)
            {
                bool open = Find.WindowStack.IsOpen(dialog);
                pageHeight = CanScroll ? (float)SettingsField("contentHeight").GetValue(null) : 0f;
                // Dialog_ModSettings gives the page its inner rectangle below a 40-unit title, above the close button.
                pageRoom = dialog.Inner.height - 40f - Window.CloseButSize.y;
                pageScroll = CanScroll ? Scroll() : 0f;
                Find.WindowStack.TryRemove(dialog, doCloseSound: false);
                int errors = ErrorCount() - uiErrorBaseline;
                Outcome("settings-page", open && dialog.Drawn > 0 && errors == 0, "settings dialog " + (open ? "was open" : "was NOT open")
                    + " throughout; its contents were drawn " + dialog.Drawn + " time(s); errors while drawing it=" + errors);
                Outcome("settings-page-fits", CanScroll && pageHeight > 200f && pageHeight < pageRoom && pageScroll == 0f, !CanScroll ? NoScroll
                    : "the page is " + pageHeight.ToString("0.#") + " units tall in " + pageRoom.ToString("0.#") + " units of room (more than 200, and less than the room, expected); "
                    + "asked to scroll far down, it is at " + pageScroll.ToString("0.#") + " (0 expected: nothing to scroll)");
                uiErrorBaseline = ErrorCount();
                shortWindow = new ShortSettingsWindow(SrlMod());
                Find.WindowStack.Add(shortWindow);
            }
            else if (uiFrames == 210)
            {
                if (CanScroll) ScrollFarDown();
            }
            else if (uiFrames == 240)
            {
                ScreenshotTaker.TakeNonSteamShot("srl-settings-short");
                Log.Message(P + "screenshot requested: " + GenFilePaths.ScreenshotFolderPath + "/srl-settings-short.png");
            }
            else if (uiFrames == 300)
            {
                bool open = Find.WindowStack.IsOpen(shortWindow);
                Find.WindowStack.TryRemove(shortWindow, doCloseSound: false);
                int errors = ErrorCount() - uiErrorBaseline;
                if (!CanScroll)
                {
                    Outcome("settings-page-scrolls", false, NoScroll + "; in a window " + shortWindow.Inner.height.ToString("0.#") + " units tall inside (drawn " + shortWindow.Drawn
                        + " time(s)); errors while drawing it=" + errors);
                }
                else
                {
                    float height = (float)SettingsField("contentHeight").GetValue(null);
                    float scroll = Scroll();
                    // AdjustRectsForScrollView takes 6 units off the top and the bottom of a page that scrolls.
                    float bottom = height - (shortWindow.Inner.height - 12f);
                    // Back to the top, for the page's next showing.
                    SettingsField("scrollPosition").SetValue(null, UnityEngine.Vector2.zero);
                    // The scrollbar narrows the page, so a line that just fit may wrap: the page can be taller here.
                    Outcome("settings-page-scrolls", open && shortWindow.Drawn > 0 && height >= pageHeight && bottom > 0f && Math.Abs(scroll - bottom) < 1f && errors == 0,
                        "in a window " + shortWindow.Inner.height.ToString("0.#") + " units tall inside (drawn " + shortWindow.Drawn + " time(s)), the page is " + height.ToString("0.#")
                        + " units tall (at least " + pageHeight.ToString("0.#") + " expected, its height in the settings window; the scrollbar may make a line wrap); asked to scroll far down, it is at "
                        + scroll.ToString("0.#") + " (" + bottom.ToString("0.#") + " expected: its last row at the bottom); errors while drawing it=" + errors);
                }
                SetupOutdoor();
                NextStage(Stage.OutdoorWait);
            }
        }

        private void SetupOutdoor()
        {
            Map map = Find.CurrentMap;
            // No walls keep the colony's own colonists away from these beds: one coming to tend a lover would reserve them,
            // and the job giver would give no job. So the colonists do no work from here on.
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned)
                if (p.workSettings.Initialized) p.workSettings.DisableAll();
            CellRect strip = FindClearRect(map, PartnerOffsets.Last() + 2, 3, outdoors: true);
            IntVec3 origin = new IntVec3(strip.minX, 0, strip.minZ);
            outdoorBeds.Clear();
            outdoorPartners.Clear();
            outdoorBeds.Add(SpawnBed(map, origin));
            foreach (int offset in PartnerOffsets)
                outdoorBeds.Add(SpawnBed(map, origin + new IntVec3(offset, 0, 0)));
            outdoorPawn = MakePawn(map, outdoorBeds[0].Position, Gender.Male);
            for (int i = 1; i < outdoorBeds.Count; i++)
            {
                Pawn partner = MakePawn(map, outdoorBeds[i].Position, Gender.Female);
                outdoorPawn.relations.AddDirectRelation(PawnRelationDefOf.Lover, partner);
                outdoorPartners.Add(partner);
            }
            List<Building_Bed> roomBeds = MakeRoom(map, 2);
            indoorPawn = MakePawn(map, roomBeds[0].Position, Gender.Male);
            indoorPartner = MakePawn(map, roomBeds[1].Position, Gender.Female);
            indoorPawn.relations.AddDirectRelation(PawnRelationDefOf.Lover, indoorPartner);
            LieDownAll(new[] { outdoorPawn }.Concat(outdoorPartners).ToList(), outdoorBeds);
            LieDownAll(new[] { indoorPawn, indoorPartner }, roomBeds);
            // Two lovers sharing a double bed outdoors.
            CellRect sharedRect = FindClearRect(map, 4, 4, outdoors: true);
            sharedBed = (Building_Bed)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("DoubleBed"), ThingDefOf.WoodLog);
            sharedBed.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(sharedBed, new IntVec3(sharedRect.minX + 1, 0, sharedRect.minZ + 1), map, Rot4.North, WipeMode.Vanish);
            sharedA = MakePawn(map, sharedBed.GetSleepingSlotPos(0), Gender.Male);
            sharedB = MakePawn(map, sharedBed.GetSleepingSlotPos(1), Gender.Female);
            // Spouses: some ideoligions only let married lovers share a bed.
            sharedA.relations.AddDirectRelation(PawnRelationDefOf.Spouse, sharedB);
            LieDownAll(new[] { sharedA, sharedB }, new[] { sharedBed, sharedBed });
            Log.Message(P + "outdoor strip at " + origin + ": " + outdoorPawn.LabelShort + " with partners " + Names(outdoorPartners) + " at 4, 10, 20, 40 cells; indoor room: " + indoorPawn.LabelShort + " + " + indoorPartner.LabelShort);
        }

        private void Step()
        {
            Map map = Find.CurrentMap;
            int t = Now - stageTick;
            switch (stage)
            {
                case Stage.OutdoorWait:
                    if (t < 30 || (!AllInBed(stagePawns) && t < 600)) return;
                    {
                        if (!AllInBed(stagePawns)) { Finish("pawns not in bed: " + string.Join(", ", stagePawns.Select(p => p.LabelShort + "=" + (p.CurrentBed() != null)))); return; }
                        Release(stagePawns);
                        Room room = outdoorBeds[0].GetRoom();
                        bool sameRoom = outdoorBeds.All(b => b.GetRoom() == room);
                        Outcome("outdoor-room", IsOutdoors(room) && sameRoom && !IsOutdoors(indoorPawn.CurrentBed().GetRoom()),
                            "strip beds outdoors=" + IsOutdoors(room) + " (psychologically outdoors=" + room.PsychologicallyOutdoors + ", proper room=" + room.ProperRoom + "), all in one room=" + sameRoom
                            + "; test room outdoors=" + IsOutdoors(indoorPawn.CurrentBed().GetRoom()));
                        foreach ((string mode, int expected) in OutdoorExpectations)
                        {
                            SetSetting("outdoorBeds", "OutdoorBedsMode", mode);
                            List<Pawn> offered = PartnersInRoom(outdoorPawn);
                            List<Pawn> expectedPartners = outdoorPartners.Take(expected).ToList();
                            bool exact = offered.Count == expected && expectedPartners.All(offered.Contains);
                            List<Pawn> indoor = PartnersInRoom(indoorPawn);
                            bool indoorOk = indoor.Count == 1 && indoor[0] == indoorPartner;
                            Outcome("outdoor-" + mode, exact && indoorOk,
                                "outdoors offered " + Names(offered) + " (expected the nearest " + expected + " of 4: " + Names(expectedPartners) + "); indoor room offered " + Names(indoor));
                        }
                        CheckDistanceMessage(map);
                        SetSetting("outdoorBeds", "OutdoorBedsMode", "EnclosedRoomsOnly");
                        Job none = GiveLovinJob(outdoorPawn, 0);
                        SetSetting("outdoorBeds", "OutdoorBedsMode", "AnyDistance");
                        Job single = GiveLovinJob(outdoorPawn, 0);
                        Outcome("outdoor-job-giver", none == null && single?.def.defName == "SRL_Lovin_Standard",
                            "enclosed rooms only gives " + (none?.def.defName ?? "no job") + "; any distance gives " + (single?.def.defName ?? "no job") + " with " + single?.targetA.Pawn?.LabelShort);
                        // Diagnostics: the giver picks one partner at random, so tally 40 calls and show each partner's checks.
                        Dictionary<string, int> tally = new Dictionary<string, int>();
                        for (int k = 0; k < 40; k++)
                        {
                            Job j = GiveLovinJob(outdoorPawn, 0);
                            string key = j == null ? "null" : j.def.defName + ":" + j.targetA.Pawn?.LabelShort;
                            tally[key] = tally.TryGetValue(key, out int n) ? n + 1 : 1;
                        }
                        Log.Message(P + "job-giver tally over 40 calls: " + string.Join(", ", tally.Select(kv => kv.Key + "=" + kv.Value)));
                        Log.Message(P + "starter " + outdoorPawn.LabelShort + ": canBeAwake=" + outdoorPawn.health.capacities.CanBeAwake + " lovinTickLeft=" + (outdoorPawn.mindState.canLovinTick - Now) + " bed=" + (outdoorPawn.CurrentBed() != null) + " job=" + outdoorPawn.CurJobDef?.defName);
                        foreach (Pawn op in outdoorPartners)
                            Log.Message(P + "partner " + op.LabelShort + ": dist=" + op.Position.DistanceTo(outdoorPawn.Position).ToString("0.0") + " canBeAwake=" + op.health.capacities.CanBeAwake + " lovinTickLeft=" + (op.mindState.canLovinTick - Now)
                                + " starterCanReserve=" + outdoorPawn.CanReserve(op) + " partnerCanReserveStarter=" + op.CanReserve(outdoorPawn)
                                + " reserverOfPartner=" + map.reservationManager.FirstRespectedReserver(op, outdoorPawn)?.LabelShort + " reserverOfStarter=" + map.reservationManager.FirstRespectedReserver(outdoorPawn, op)?.LabelShort
                                + " job=" + op.CurJobDef?.defName + " inBed=" + (op.CurrentBed() != null) + " downed=" + op.Downed + " mental=" + op.MentalStateDef?.defName);
                        // Lovers sharing a bed outdoors count under every option, enclosed rooms only included.
                        foreach (string mode in new[] { "EnclosedRoomsOnly", "WithinShortDistance", "AnyDistance" })
                        {
                            SetSetting("outdoorBeds", "OutdoorBedsMode", mode);
                            List<Pawn> offered = PartnersInRoom(sharedA);
                            Job shared = GiveLovinJob(sharedA, 0);
                            Outcome("outdoor-shared-bed-" + mode, offered.Count == 1 && offered[0] == sharedB && shared?.def == JobDefOf.Lovin && shared.targetA.Pawn == sharedB,
                                sharedA.LabelShort + " and " + sharedB.LabelShort + " in one double bed (outdoors=" + IsOutdoors(sharedBed.GetRoom()) + ", same bed=" + (sharedA.CurrentBed() == sharedB.CurrentBed() && sharedA.CurrentBed() == sharedBed)
                                + "): offered " + Names(offered) + ", giver gives " + (shared?.def.defName ?? "no job") + " with " + shared?.targetA.Pawn?.LabelShort);
                        }
                        SetSetting("outdoorBeds", "OutdoorBedsMode", "AnyDistance");
                    }
                    ClearStagePawns();
                    groupModeIndex = 0;
                    NextStage(Stage.GroupSetup);
                    return;

                case Stage.GroupSetup:
                    {
                        // Vanilla remembers only the last 20 events of each kind; the 8-pawn group records 56 lovin' events.
                        HistoryEventDefOf.GotLovin.maxRemembered = 1000;
                        HistoryEventDefOf.GotLovin_NonSpouse.maxRemembered = 1000;
                        SetSetting("groupOutcomes", "GroupOutcomeMode", GroupRuns[groupModeIndex].mode);
                        if (groupModeIndex == 1)
                        {
                            // Diagnostic logging is on for this group run only; the rest of the run checks it stays silent while off.
                            diagBeforeWindow = DiagTotal();
                            SetDiagnostics(true);
                            // This scenario runs without Harmony, so the report should say so.
                            CallStatic("SameRoomLovin.SRL_Diagnostics", "Report");
                            LogMessage report = DiagLines().LastOrDefault(m => m.text.StartsWith(D + "Diagnostic report"));
                            Outcome("diagnostics-report-no-harmony", report != null && report.type == LogMessageType.Message && report.text.Contains("  Harmony isn't loaded, so no mod patches lovin' code with it.")
                                && report.text.Contains("SRL_JobGiver_DoLovin_Primary [SameRoomLovin]") && !report.text.Contains("PROBLEM"),
                                report == null ? "no report logged" : "report logged as " + report.type + "; Harmony line: " + report.text.Split('\n').FirstOrDefault(l => l.Contains("Harmony")));
                            string namesLine = report?.text.Split('\n').FirstOrDefault(l => l.StartsWith("    Partner names: ")) ?? "(missing)";
                            Outcome("diagnostics-report-partner-names", namesLine == "    Partner names: this mod's jobs only, without a tooltip (Harmony not loaded)", namesLine.Trim());
                        }
                        int size = GroupRuns[groupModeIndex].size;
                        List<Building_Bed> beds = MakeRoom(map, size);
                        Pawn g = MakePawn(map, beds[0].Position, Gender.Male);
                        for (int k = 1; k < size; k++)
                            g.relations.AddDirectRelation(PawnRelationDefOf.Lover, MakePawn(map, beds[k].Position, Gender.Female));
                        bool mixed = GroupRuns[groupModeIndex].mixed;
                        if (mixed) stagePawns[1].relations.AddDirectRelation(PawnRelationDefOf.Lover, stagePawns[3]);
                        LieDownAll(stagePawns, beds);
                        Log.Message(P + "group test " + RunLabel + ": starter " + g.LabelShort + " is the lover of " + Names(stagePawns.Skip(1))
                            + (mixed ? $"; {stagePawns[1].LabelShort} and {stagePawns[3].LabelShort} are also lovers" : ", who are not lovers of each other"));
                    }
                    NextStage(Stage.GroupWait);
                    return;

                case Stage.GroupWait:
                    if (t < 30 || (!AllInBed(stagePawns) && t < 600)) return;
                    {
                        Pawn g = stagePawns[0];
                        var wrong = new List<string>();
                        foreach (Pawn a in stagePawns)
                            foreach (Pawn b in stagePawns)
                                if (a != b && GetsFullGroupOutcome(a, b) != ExpectFullOutcome(a, b))
                                    wrong.Add(a.LabelShort + " with " + b.LabelShort);
                        Outcome("group-gate-" + RunLabel, wrong.Count == 0, "wrong full outcome or psychic bond eligibility: "
                            + (wrong.Count == 0 ? "none" : string.Join(", ", wrong)));
                        lovinBefore = EventCount(HistoryEventDefOf.GotLovin);
                        nonSpouseBefore = EventCount(HistoryEventDefOf.GotLovin_NonSpouse);
                        heardBefore = SRLTestColony.Outcomes().Count;
                        Release(stagePawns);
                        Job job = GiveLovinJob(g, 100);
                        if (job == null || job.def.defName != "SRL_Lovin_Group_Primary" || job.targetQueueA?.Count != stagePawns.Count - 1) { Finish("the giver did not offer group lovin' with " + (stagePawns.Count - 1) + " partners: " + job?.def.defName + " partners=" + job?.targetQueueA?.Count); return; }
                        g.jobs.StartJob(job, JobCondition.InterruptForced);
                    }
                    NextStage(Stage.GroupRunning);
                    return;

                case Stage.GroupRunning:
                    {
                        Pawn g = stagePawns[0];
                        if (t == 30 && (g.CurJobDef?.defName != "SRL_Lovin_Group_Primary" || stagePawns.Skip(1).Any(p => p.CurJobDef?.defName != "SRL_Lovin_Group_Secondary")))
                        {
                            Finish("group lovin' was not running: " + string.Join(", ", stagePawns.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName)));
                            return;
                        }
                        if (t == 30 && groupModeIndex == 0) CheckPartnerNames();
                        if (t == 30 && groupModeIndex == 2) CheckLongPartnerList();
                        if (g.CurJobDef?.defName == "SRL_Lovin_Group_Primary" && t < 4000) return;
                    }
                    NextStage(Stage.GroupEnding);
                    return;

                case Stage.GroupEnding:
                    if (stagePawns.Skip(1).Any(p => p.CurJobDef?.defName == "SRL_Lovin_Group_Secondary") && t < 30) return;
                    {
                        Pawn g = stagePawns[0], h = stagePawns[1], i = stagePawns[2];
                        List<Pawn> others = stagePawns.Skip(1).ToList();
                        int n = stagePawns.Count;
                        string mode = GroupRuns[groupModeIndex].mode;
                        int expectedEvents = stagePawns.Sum(a => stagePawns.Count(b => ExpectFullOutcome(a, b)));
                        int lovin = EventCount(HistoryEventDefOf.GotLovin) - lovinBefore;
                        int nonSpouse = EventCount(HistoryEventDefOf.GotLovin_NonSpouse) - nonSpouseBefore;
                        var wrongMemories = new List<string>();
                        foreach (Pawn a in stagePawns)
                        {
                            var remembered = LovinMemoryPartners(a).ToHashSet();
                            foreach (Pawn b in stagePawns)
                                if (a != b && remembered.Contains(b) != (mode != "LoversOnly" || ExpectFullOutcome(a, b)))
                                    wrongMemories.Add(a.LabelShort + " with " + b.LabelShort);
                        }
                        bool cooldowns = stagePawns.All(p => p.mindState.canLovinTick > Now);
                        Outcome("group-" + RunLabel, wrongMemories.Count == 0 && lovin == expectedEvents && nonSpouse == expectedEvents && cooldowns,
                            "wrong memories: " + (wrongMemories.Count == 0 ? "none" : string.Join(", ", wrongMemories)) + "; "
                            + "lovin' history events=" + lovin + ", non-spouse events=" + nonSpouse + " (expected " + expectedEvents + " each); cooldowns set=" + cooldowns);
                        CheckCallbacks();
                        if (groupModeIndex == 1)
                        {
                            string G = g.LabelShort, H = h.LabelShort, I = i.LabelShort;
                            string[] lines =
                            {
                                G + " rolled group lovin' (100% chance).",
                                G + " starts group lovin' with ",
                                G + "'s group lovin' ends with ",
                                G + "'s group lovin' ended: Succeeded.",
                                H + "'s part in " + G + "'s group lovin' ended: ",
                                I + "'s part in " + G + "'s group lovin' ended: ",
                            };
                            List<string> missing = lines.Where(x => DiagCount(x) == 0).ToList();
                            bool giverOk = LastDiag(G + " rolled group lovin'").Contains(H + " joins.") && LastDiag(G + " rolled group lovin'").Contains(I + " joins.");
                            // One outcome message per member, each covering every other member.
                            string gOut = LastDiag(D + G + "'s group lovin' outcomes."), hOut = LastDiag(D + H + "'s group lovin' outcomes."), iOut = LastDiag(D + I + "'s group lovin' outcomes.");
                            string notLovers = ": only the mood thought (they aren't lovers, and group outcomes were set to MoodThoughtsForAll as the group started).";
                            bool outcomesOk = gOut.Contains(" With " + H + ": the full outcome; pregnancy ") && gOut.Contains(" With " + I + ": the full outcome; pregnancy ")
                                && hOut.Contains(" With " + G + ": the full outcome; pregnancy ") && hOut.Contains(" With " + I + notLovers)
                                && iOut.Contains(" With " + G + ": the full outcome; pregnancy ") && iOut.Contains(" With " + H + notLovers)
                                && new[] { gOut, hOut, iOut }.All(x => x.EndsWith(" at the earliest. end-of-lovin' callbacks of srltest.harness."));
                            int outcomeMessages = new[] { G, H, I }.Sum(x => DiagCount(D + x + "'s group lovin' outcomes."));
                            int perPair = new[] { G, H, I }.Sum(x => DiagCount(D + x + " gets lovin' with ") + DiagCount(D + x + " gets only the mood thought") + DiagCount(D + x + " gets nothing"));
                            Outcome("diagnostics-group-lines", missing.Count == 0 && giverOk && outcomesOk && outcomeMessages == 3 && perPair == 0 && !LastDiag(D + G + "'s group lovin' ends with ").Contains("left early"),
                                (missing.Count == 0 ? "all expected lines logged" : "missing: " + string.Join(" | ", missing)) + "; outcome messages=" + outcomeMessages + " (expected 3), per-pair lines=" + perPair + " (expected 0); "
                                + LastDiag(G + " rolled group lovin'") + " || " + LastDiag(D + G + "'s group lovin' ends with ") + " || " + gOut + " || " + hOut);
                        }
                        if (groupModeIndex == 2)
                        {
                            SetDiagnostics(false);
                            diagInWindow = DiagTotal();
                            // What the group's end wrote: one outcome message and one job-end line per member, plus the starter's
                            // summary. The per-pair version wrote n(n-1) outcome lines instead of n.
                            string G = g.LabelShort;
                            int outcomeMessages = stagePawns.Sum(p => DiagCount(D + p.LabelShort + "'s group lovin' outcomes."));
                            int endedLines = DiagCount(D + G + "'s group lovin' ended: ") + others.Sum(p => DiagCount(D + p.LabelShort + "'s part in " + G + "'s group lovin' ended: "));
                            int summary = DiagCount(D + G + "'s group lovin' ends with ");
                            int perPair = stagePawns.Sum(p => DiagCount(D + p.LabelShort + " gets lovin' with ") + DiagCount(D + p.LabelShort + " gets only the mood thought") + DiagCount(D + p.LabelShort + " gets nothing"));
                            bool everyoneListed = stagePawns.All(p => stagePawns.Where(q => q != p).All(q => LastDiag(D + p.LabelShort + "'s group lovin' outcomes.").Contains(" With " + q.LabelShort + ": the full outcome; ")));
                            int longest = stagePawns.Max(p => LastDiag(D + p.LabelShort + "'s group lovin' outcomes.").Length);
                            int written = outcomeMessages + endedLines + summary;
                            Outcome("diagnostics-big-group", outcomeMessages == n && endedLines == n && summary == 1 && perPair == 0 && everyoneListed,
                                "group of " + n + ": the end wrote " + written + " messages (expected " + (2 * n + 1) + "; one per pair would be " + (n * (n - 1) + n + 1) + "): outcome messages=" + outcomeMessages
                                + ", job-end lines=" + endedLines + ", summaries=" + summary + ", per-pair lines=" + perPair + "; every message lists every other member=" + everyoneListed
                                + "; longest outcome message " + longest + " chars; e.g. " + LastDiag(D + G + "'s group lovin' outcomes."));
                        }
                    }
                    ClearStagePawns();
                    groupModeIndex++;
                    NextStage(groupModeIndex < GroupRuns.Length ? Stage.GroupSetup : Stage.Persistence);
                    return;

                case Stage.Persistence:
                    {
                        Mod mod = SrlMod();
                        SetSetting("groupOutcomes", "GroupOutcomeMode", "LoversOnly");
                        SetSetting("outdoorBeds", "OutdoorBedsMode", "WithinMediumDistance");
                        SetSetting("ideoligions", "IdeoligionMode", "AvoidPenalizedLovin");
                        SettingField("noPreceptPenalties").SetValue(null, true);
                        SettingField("groupChance").SetValue(null, 5);
                        // Never written: set and cleared within this tick, as while it is on the mod ends its lovin' every frame.
                        SettingField("prepareRemoval").SetValue(null, true);
                        mod.WriteSettings();
                        SettingField("prepareRemoval").SetValue(null, false);
                        string file = (string)typeof(LoadedModManager).GetMethod("GetSettingsFilename", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { mod.Content.FolderName, mod.GetType().Name });
                        string xml = File.ReadAllText(file);
                        bool written = xml.Contains("<SRL_group_outcomes>LoversOnly</SRL_group_outcomes>") && xml.Contains("<SRL_outdoor_beds>WithinMediumDistance</SRL_outdoor_beds>")
                                       && xml.Contains("<SRL_ideoligions>AvoidPenalizedLovin</SRL_ideoligions>") && xml.Contains("<SRL_no_precept_penalties>True</SRL_no_precept_penalties>");
                        bool removalWritten = xml.IndexOf("remov", StringComparison.OrdinalIgnoreCase) >= 0 || xml.IndexOf("prepar", StringComparison.OrdinalIgnoreCase) >= 0;
                        Outcome("prepare-removal-not-saved", !removalWritten, "the settings file " + (removalWritten ? "mentions" : "doesn't mention") + " Prepare to remove this mod, written while it was on");
                        bool quietWhileOff = diagBeforeWindow == 0 && diagInWindow >= 0 && DiagTotal() == diagInWindow;
                        Outcome("diagnostics-off-quiet", quietWhileOff,
                            "diagnostic lines before switching it on=" + diagBeforeWindow + " (expected 0); after switching it off again=" + (DiagTotal() - diagInWindow) + " (expected 0)");
                        SetDiagnostics(true);
                        mod.WriteSettings();
                        bool diagWritten = File.ReadAllText(file).Contains("<SRL_diagnostic_logging>True</SRL_diagnostic_logging>");
                        SetDiagnostics(false);
                        typeof(LoadedModManager).GetMethod("ReadModSettings").MakeGenericMethod(ModType("SameRoomLovin.SRL_Settings")).Invoke(null, new object[] { mod.Content.FolderName, mod.GetType().Name });
                        string diagRead = GetSetting("diagnosticLogging");
                        SetDiagnostics(false);
                        Outcome("diagnostics-setting-saved", diagWritten && diagRead == "True", "written=" + diagWritten + "; read back=" + diagRead);
                        SetSetting("groupOutcomes", "GroupOutcomeMode", "Everyone");
                        SetSetting("outdoorBeds", "OutdoorBedsMode", "AnyDistance");
                        SetSetting("ideoligions", "IdeoligionMode", "Ignore");
                        SettingField("noPreceptPenalties").SetValue(null, false);
                        typeof(LoadedModManager).GetMethod("ReadModSettings").MakeGenericMethod(ModType("SameRoomLovin.SRL_Settings")).Invoke(null, new object[] { mod.Content.FolderName, mod.GetType().Name });
                        string readGroup = GetSetting("groupOutcomes"), readOutdoor = GetSetting("outdoorBeds"), readIdeo = GetSetting("ideoligions"), readPenalties = GetSetting("noPreceptPenalties");
                        Outcome("settings-saved", written && readGroup == "LoversOnly" && readOutdoor == "WithinMediumDistance" && readIdeo == "AvoidPenalizedLovin" && readPenalties == "True",
                            "written to " + Path.GetFileName(file) + "=" + written + "; read back groupOutcomes=" + readGroup + " outdoorBeds=" + readOutdoor + " ideoligions=" + readIdeo
                            + " noPreceptPenalties=" + readPenalties);
                        // The group chance's entry is left out at 0%, not at the 5% it starts at, as every version of the mod
                        // wrote it: a file without the entry, such as one an earlier version wrote for a player who chose
                        // 0%, must load as 0%. 5% is written and loads as 5%. Each read starts from another value.
                        SettingField("groupChance").SetValue(null, 0);
                        mod.WriteSettings();
                        string atZero = File.ReadAllText(file);
                        bool zeroLeftOut = !atZero.Contains("SRL_group_chance");
                        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(atZero, @"\s*<SRL_group_chance>[^<]*</SRL_group_chance>", ""));
                        SettingField("groupChance").SetValue(null, 37);
                        typeof(LoadedModManager).GetMethod("ReadModSettings").MakeGenericMethod(ModType("SameRoomLovin.SRL_Settings")).Invoke(null, new object[] { mod.Content.FolderName, mod.GetType().Name });
                        string zeroRead = GetSetting("groupChance");
                        SettingField("groupChance").SetValue(null, 5);
                        mod.WriteSettings();
                        bool fiveWritten = File.ReadAllText(file).Contains("<SRL_group_chance>5</SRL_group_chance>");
                        SettingField("groupChance").SetValue(null, 37);
                        typeof(LoadedModManager).GetMethod("ReadModSettings").MakeGenericMethod(ModType("SameRoomLovin.SRL_Settings")).Invoke(null, new object[] { mod.Content.FolderName, mod.GetType().Name });
                        string fiveRead = GetSetting("groupChance");
                        SettingField("groupChance").SetValue(null, 5);
                        Outcome("group-chance-saved", zeroLeftOut && zeroRead == "0" && fiveWritten && fiveRead == "5",
                            "at 0% the file " + (zeroLeftOut ? "leaves the entry out" : "has the entry") + " (expected left out); a file without it read back as " + zeroRead + "% (expected 0%); at 5% the entry "
                            + (fiveWritten ? "is written" : "is NOT written") + ", read back as " + fiveRead + "% (expected 5%)");
                        SetSetting("groupOutcomes", "GroupOutcomeMode", "Everyone");
                        SetSetting("outdoorBeds", "OutdoorBedsMode", "AnyDistance");
                        SetSetting("ideoligions", "IdeoligionMode", "Ignore");
                        SettingField("noPreceptPenalties").SetValue(null, false);
                        mod.WriteSettings();
                        int runErrors = ErrorCount() - runErrorBaseline;
                        Outcome("no-errors", runErrors == 0, runErrors + " error(s) logged during the whole run");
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
            List<string> errors = Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).Skip(runErrorBaseline).Take(5).Select(m => m.text.Split('\n')[0]).ToList();
            foreach (string e in errors)
                Log.Message(P + "error seen: " + e);
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=" + scenario + " tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
