using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using static SRLTest.SRLRemovalShared;

namespace SRLTest
{
    // Use the removal tests' two pairs and group of three. Draw the same group in a narrow pane to force
    // the job onto two lines with an overflow count, then widen it again without advancing a tick.
    public class SRLPartnerReportTest : GameComponent
    {
        private readonly bool active;
        private Pawn[] pawns;
        private const int LargeStarter = 7, GroupSize = 40;
        private int since, tests, failed, quit;
        private bool started, ready;

        public SRLPartnerReportTest(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string s) && s == "partners" && !SRLTestPrereq.Skipped;
        }

        public override void GameComponentUpdate()
        {
            if (!active) return;
            if (quit > 0) { if (++quit == 30) Root.Shutdown(); return; }
            if (ready || Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent) return;
            try
            {
                if (pawns == null)
                {
                    SRLTestColony.StopRandomEvents();
                    Pawn[] group = LargeGroup();
                    pawns = BuildRoom(out string room).Concat(group).ToArray();
                    Log.Message("[SRLTEST] " + room);
                    since = Now;
                }
                SRLTestSpeed.RunFast();
            }
            catch (Exception e) { Finish(e); }
        }

        public override void GameComponentTick()
        {
            if (!active || quit > 0 || pawns == null || ready) return;
            try
            {
                if (!started)
                {
                    if (Now - since < 60 || (Now - since < 600 && pawns.Any(p => p.CurrentBed() == null))) return;
                    SRLTestColony.HoldCooldown(pawns, false);
                    foreach (int i in new[] { 1, 3, 4, LargeStarter }) StartLovin(pawns[i], GiveLovinJob(pawns[i], i >= 4 ? 100 : 0));
                    started = true;
                    since = Now;
                }
                if (Now - since < 30) return;
                if (!pawns.All(SRLTestColony.InLovin)) throw new Exception(string.Join(", ", pawns.Select(Describe)));
                SRLTestSpeed.Hold();
                ready = true;
            }
            catch (Exception e) { Finish(e); }
        }

        private static Pawn[] LargeGroup()
        {
            Map map = Find.CurrentMap;
            CellRect room = SRLTestColony.ClearField(map, 29, 21, TerrainDefOf.Concrete).ContractedBy(3);
            SRLTestColony.BuildRoom(map, room);
            var group = new Pawn[GroupSize];
            var beds = new Building_Bed[GroupSize];
            for (int i = 0; i < group.Length; i++)
            {
                beds[i] = SRLTestColony.SpawnBed(map, new IntVec3(room.minX + 1 + i % 10 * 2, 0, room.minZ + 1 + i / 10 * 3));
                group[i] = SRLTestColony.MakePawn(map, beds[i].Position, i == 0 ? Gender.Male : Gender.Female);
                if (i > 0) group[0].relations.AddDirectRelation(PawnRelationDefOf.Lover, group[i]);
            }
            SRLTestIdeo.ClearBedSharingBans(group.ToList());
            for (int i = 0; i < group.Length; i++) SRLTestColony.PutToBed(group[i], beds[i]);
            return group;
        }

        private void Check(string test, bool ok, string detail)
        {
            if (!ok) failed++;
            tests++;
            Log.Message($"[SRLTEST] TEST {test} {(ok ? "PASS" : "FAIL")}: {detail}");
        }

        // Stop the second lookup ourselves on a broken build, before the recursion can crash the game.
        private sealed class JobTab : ITab
        {
            private bool reading;
            public bool Nested;
            public string Report;

            public override bool IsVisible
            {
                get
                {
                    if (reading) { Nested = true; return false; }
                    reading = true;
                    try
                    {
                        Report = SelPawn.GetJobReport();
                        return !Report.NullOrEmpty();
                    }
                    finally { reading = false; }
                }
            }

            protected override void FillTab() { }
        }

        private void CheckTab(Pawn pawn, string expected)
        {
            Find.Selector.ClearSelection();
            string plain = pawn.GetJobReport();
            Find.Selector.Select(pawn, playSound: false);
            var tab = new JobTab();
            pawn.def.inspectorTabsResolved.Add(tab);
            try
            {
                string outer = pawn.GetJobReport();
                Check("job-tab", !tab.Nested && tab.Report == plain && outer == expected,
                    $"nested lookup={tab.Nested}, tab '{tab.Report}', pane '{outer}'");
            }
            finally { pawn.def.inspectorTabsResolved.Remove(tab); }
        }

        private const int Narrow = 102;
        public static void NarrowPane(ref Rect rect) => rect.width = Narrow + 16;

        // The game calls GameComponentOnGUI even in scenarios that don't load Harmony. Keep the
        // temporary patch in a separate method so those games can load the component.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WithNarrowPane(Action drawPane)
        {
            var harmony = new Harmony("srltest.partners");
            MethodInfo draw = AccessTools.Method(typeof(InspectPaneFiller), nameof(InspectPaneFiller.DrawInspectString));
            MethodInfo resize = AccessTools.Method(typeof(SRLPartnerReportTest), nameof(NarrowPane));
            harmony.Patch(draw, prefix: new HarmonyMethod(resize) { priority = Priority.Low });
            try { drawPane(); }
            finally { harmony.Unpatch(draw, resize); }
        }

        // Measure the driver's report once the name list and text measurements are cached. Leave selection,
        // recording and the rest of the inspection pane out of the measurement.
        private static long ReportBytes(Pawn pawn)
        {
            const int calls = 200;
            if (pawn.GetJobReport()?.StartsWith("Lovin' with ", StringComparison.Ordinal) != true)
                throw new InvalidOperationException("No partner names to measure for " + pawn.LabelShort);
            for (int i = 0; i < 50; i++) pawn.GetJobReport();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < calls; i++) pawn.GetJobReport();
            return (GC.GetAllocatedBytesForCurrentThread() - before) / calls;
        }

        public override void GameComponentOnGUI()
        {
            if (!ready || quit > 0 || Event.current.type != EventType.Repaint) return;
            Vector2 mouse = Event.current.mousePosition;
            try
            {
                string[] names = { "Finn", "Sam", "Jess", "Ali", "Montgomery", "Alexandria", "Christopher" };
                for (int i = 0; i < names.Length; i++) pawns[i].Name = new NameSingle(names[i]);
                var tips = (Dictionary<int, ActiveTip>)typeof(TooltipHandler).GetField("activeTips", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                void Select(int index)
                {
                    if (Find.Selector.SingleSelectedThing == pawns[index]) return;
                    Find.Selector.ClearSelection();
                    Find.Selector.Select(pawns[index], playSound: false);
                }
                float drawnAt = 0f;
                string Render(string label, int width, int row)
                {
                    Text.Font = GameFont.Small;
                    Event.current.mousePosition = new Vector2(25, (row + 0.5f) * (Text.LineHeight + Text.SpaceBetweenLines));
                    tips.Clear();
                    var drawn = TextRecorder.Record(() => InspectPaneFiller.DrawInspectString(label, new Rect(0, 0, width + 16, 140)));
                    drawnAt = drawn.Count == 0 ? float.NaN : drawn[0].at.y;
                    return string.Join("", drawn.Select(d => d.text));
                }
                void Draw(string test, int selected, string expected, int width = 392, int row = 1, string tip = null, string newline = "\n")
                {
                    Select(selected);
                    // Known lines on both sides of the job. Get the duty and job together from the game.
                    string Surround(string job) => "Above" + newline + job + newline + "Below";
                    Pawn p = pawns[selected];
                    string job = p.GetJobReport().EndWithPeriod();
                    if (p.lord != null)
                        job = p.GetInspectString().Split('\n').Select(line => line.TrimEnd('\r')).Single(line => line.EndsWith(job, StringComparison.Ordinal));
                    string text = Render(Surround(job), width, row);
                    string hover = tips.Count == 0 ? null : string.Join("/", tips.Values.Select(t => t.signal.text));
                    bool ok = text == Surround(expected) && hover == tip
                        && Text.CalcHeight(expected, width) <= Text.CalcHeight("A\nA", width);
                    Check(test, ok, $"{text.Replace(newline, "|")}, tip {hover ?? "none"}");
                }
                string line = SRLTestColony.HookLine("Partner names: ");
                Check("report-line", line == "Partner names: all lovin' jobs, with a tooltip for long lists", line);
                Draw("shared", 0, "Lovin' with Sam.");
                Draw("shared-crlf", 0, "Lovin' with Sam.", newline: "\r\n");
                Draw("separate", 2, "Lovin' with Ali.");
                Draw("group-member", 5, "Lovin' with Montgomery and Christopher.");
                string all = SRLTestColony.CurrentPartners(pawns[4]).Select(p => p.LabelShort).ToCommaList(useAnd: true);
                const string shortJob = "Lovin' with 2 others.";
                Draw("first-line", 4, shortJob, 102, 1, all);
                Draw("second-line", 4, shortJob, 102, 2, all);
                Draw("above-job", 4, shortJob, 102, 0);
                Draw("below-job", 4, shortJob, 102, 3);
                Draw("group-crlf", 4, shortJob, Narrow, 2, all, "\r\n");
                Draw("below-crlf", 4, shortJob, Narrow, 3, null, "\r\n");
                Draw("wide-again", 4, "Lovin' with " + all + ".");
                CheckTab(pawns[4], "Lovin' with " + all + ".");

                // Text too long for the pane scrolls, and the tooltip must move with it. The game keeps the last offset,
                // so a text that fits must ignore it.
                FieldInfo scroll = typeof(InspectPaneFiller).GetField("inspectStringScrollPos", BindingFlags.Static | BindingFlags.NonPublic);
                void DrawScrolled(string test, int above, int below, int row, string tip)
                {
                    const int rows = 5;
                    Select(4);
                    Text.Font = GameFont.Small;
                    float offset = rows * (Text.LineHeight + Text.SpaceBetweenLines);
                    string Surround(string job) => string.Concat(Enumerable.Repeat("Above\n", above)) + job + string.Concat(Enumerable.Repeat("\nBelow", below));
                    string label = Surround(pawns[4].GetJobReport());
                    scroll.SetValue(null, Vector2.zero);
                    Render(label, Narrow, row);
                    float unscrolled = drawnAt;
                    scroll.SetValue(null, new Vector2(0f, offset));
                    string text = Render(label, Narrow, row);
                    string hover = tips.Count == 0 ? null : string.Join("/", tips.Values.Select(t => t.signal.text));
                    // How far the game itself moved the text.
                    float moved = unscrolled - drawnAt, expected = above + below > 4 ? offset : 0f;
                    scroll.SetValue(null, Vector2.zero);
                    Check(test, text == Surround(shortJob) && hover == tip && Mathf.Abs(moved - expected) < 1f,
                        $"{above} lines above and {below} below, drawn {moved} higher ({expected} expected), tip {hover ?? "none"} on row {row}");
                }
                DrawScrolled("scrolled", 8, 6, 3, all);
                DrawScrolled("scrolled-above-job", 8, 6, 2, null);
                DrawScrolled("old-scroll-offset", 1, 1, 1, all);

                // A prefix below normal priority changes the width after the mod's old prefix ran.
                WithNarrowPane(() => Draw("pane-resize", 4, shortJob, tip: all));

                // Give the game a real caravan report without advancing the caravan or interrupting the jobs.
                var caravan = new Lord { faction = Faction.OfPlayer, lordManager = Find.CurrentMap.lordManager };
                caravan.SetJob(new LordJob_FormAndSendCaravan());
                pawns[0].lord = pawns[4].lord = caravan;
                try
                {
                    Draw("caravan-shared", 0, "Forming caravan: Lovin' with Sam.");
                    Draw("caravan-group", 4, "Forming caravan: " + shortJob, 150, 2, all);
                    Draw("caravan-below", 4, "Forming caravan: " + shortJob, 150, 3);
                }
                finally { pawns[0].lord = pawns[4].lord = null; }
                Draw("duty-ended", 4, "Lovin' with " + all + ".", 150);

                // Switch jobs between templates so the same pawn's cached report cannot satisfy this check.
                var keys = LanguageDatabase.activeLanguage.keyedReplacements;
                var template = keys["SRL_LovinWith"];
                var count = keys["SRL_Others"];
                string previous = template.value, previousCount = count.value;
                try
                {
                    template.value = "hat Sex mit {0}.";
                    count.value = "{0} weiteren Personen";
                    Draw("lowercase-shared", 0, "Hat Sex mit Sam.");
                    Draw("lowercase-group", 4, "Hat Sex mit 2 weiteren Personen.", 130, 2, all);
                }
                finally
                {
                    template.value = previous;
                    count.value = previousCount;
                }

                // Another mod can make vanilla's text name the partner. This mod's jobs don't use that text, and
                // vanilla's own job then has the name already. A Chinese text ends in its own full stop.
                string vanilla = JobDefOf.Lovin.reportString;
                try
                {
                    JobDefOf.Lovin.reportString = "lovin' with TargetA.";
                    Draw("vanilla-target", 2, "Lovin' with Ali.");
                    Draw("vanilla-target-shared", 0, "Lovin' with Sam.");
                    JobDefOf.Lovin.reportString = "lovin'\u3002";
                    Draw("full-stop", 2, "Lovin' (Ali).");
                    Draw("full-stop-shared", 0, "Lovin' (Sam).");
                }
                finally { JobDefOf.Lovin.reportString = vanilla; }

                // An existing translation can predate all three keys. Change selection between checks so
                // the cached English text can't supply the answer. Restore the actual replacements afterward.
                var one = keys["SRL_OneOther"];
                Name shortName = pawns[1].Name;
                try
                {
                    keys.Remove("SRL_LovinWith");
                    keys.Remove("SRL_OneOther");
                    keys.Remove("SRL_Others");
                    Draw("missing-keys-separate", 2, "Lovin' (Ali).");
                    Draw("missing-keys-shared", 0, "Lovin' (Sam).");
                    Draw("missing-keys-plural", 4, "Lovin' (+2).", 78, 1, all);
                    const string longName = "A particularly long name";
                    pawns[1].Name = new NameSingle(longName);
                    Draw("missing-keys-singular", 0, "Lovin' (+1).", 78, 1, longName);
                }
                finally
                {
                    keys["SRL_LovinWith"] = template;
                    keys["SRL_OneOther"] = one;
                    keys["SRL_Others"] = count;
                    pawns[1].Name = shortName;
                }

                var partners = SRLTestColony.CurrentPartners(pawns[4]);
                partners[0].Name = new NameSingle("Avery");
                partners[1].Name = new NameSingle("Dee");
                Draw("renamed", 4, "Lovin' with Avery and Dee.", 120);
                partners[1].Name = new NameSingle("StrawberryFields");
                Draw("one-other", 4, "Lovin' with Avery and 1 other.", 120, 2, "Avery and StrawberryFields");
                partners[1].jobs.EndCurrentJob(JobCondition.InterruptForced);
                Draw("partner-left", 4, "Lovin' with Avery.", 120);
                pawns[4].CurJob.reportStringOverride = "Another job report.";
                Draw("override", 4, "Another job report.", 102);

                Select(LargeStarter);
                for (int i = 1; i < GroupSize; i++) pawns[LargeStarter + i].Name = new NameSingle($"Guest{i:00}");
                var members = SRLTestColony.CurrentPartners(pawns[LargeStarter]);
                var expectedMembers = pawns.Skip(LargeStarter + 1).ToHashSet();
                string[] labels = members.Select(p => p.LabelShort).ToArray();
                string everyone = labels.ToCommaList(useAnd: true);
                string summary = Render(pawns[LargeStarter].GetJobReport(), 392, 1);
                ActiveTip largeTip = tips.Values.SingleOrDefault();
                float height = largeTip?.TipRect.height ?? 0f;
                Check("large-tooltip", members.Count == GroupSize - 1 && expectedMembers.SetEquals(members) && largeTip?.signal.text == everyone
                    && height > 0 && height + 14 <= UI.screenHeight && Text.CalcHeight(summary, 392) <= Text.CalcHeight("A\nA", 392),
                    $"{members.Count} names, tooltip height {height}, screen height {UI.screenHeight}, '{summary}'");

                // Guest01 through Guest39 are distinct and the same length. Count the names actually
                // drawn, then check both the order of the visible names and the number left out.
                int visible = expectedMembers.Count(p => summary.Contains(p.LabelShort, StringComparison.Ordinal));
                int hidden = expectedMembers.Count - visible;
                string expectedList = labels.Take(visible).Append(hidden + " others").ToCommaList(useAnd: true);
                Check("large-count", visible > 0 && hidden > 1 && summary == "Lovin' with " + expectedList + ".",
                    $"{visible} visible, {hidden} left out, '{summary}'");

                // Allow small differences between jobs, but not a new list of 39 partners on every repaint.
                const int allowance = 256;
                Select(2);
                long pair = ReportBytes(pawns[2]);
                Select(LargeStarter);
                long starter = ReportBytes(pawns[LargeStarter]);
                Select(LargeStarter + 1);
                long member = ReportBytes(pawns[LargeStarter + 1]);
                Check("report-allocations", Math.Max(starter, member) <= pair + allowance,
                    $"bytes per report: pair {pair}, starter {starter}, member {member} (limit {pair + allowance} for the group)");
                Finish(null);
            }
            catch (Exception e) { Finish(e); }
            finally
            {
                Event.current.mousePosition = mouse;
                Find.Selector.ClearSelection();
            }
        }

        private void Finish(Exception error)
        {
            quit = 1;
            Log.Message($"[SRLTEST] RESULT {(failed == 0 && error == null ? "PASS" : "FAIL")} scenario=partners tests={tests} failed={failed} : {error?.ToString() ?? "all stages ran"}");
        }
    }
}
