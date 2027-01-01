using System.Linq;
using RimWorld;
using RimWorldTests;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Each scenario loads a test mod after Same Room Lovin' that rearranges the Humanlike think tree; diagnostic logging
    // is on from startup, and the startup report is checked:
    // - `brokentree`: vanilla's lovin' nodes put back in place of the mod's, and the mod's giver only in an unused
    //   tree. The report must flag that as a problem, as a warning.
    // - `tagtree`: Humanlike reaches the mod's nodes through a ThinkNode_SubtreesByTag. No problem.
    // - `subtree`: Humanlike reaches them through a ThinkNode_Subtree. No problem.
    // - `wraptree`: a test mod loaded before Same Room Lovin' has put vanilla's lovin' node inside a ThinkNode_Priority
    //   of its own, next to an empty one. The mod's patch must replace vanilla's node there, not add its own beside the
    //   wrapper and leave vanilla's running. No problem, and no vanilla lovin' node left anywhere.
    public class SRLReportTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private static readonly string[] Scenarios = { "brokentree", "tagtree", "subtree", "wraptree" };
        private const string Giver = "SRL_ThinkNode_ChancePerHour [SameRoomLovin] > ThinkNode_Tagger > SRL_JobGiver_DoLovin_Primary [SameRoomLovin]\n";
        private readonly string scenario;
        private bool done;
        private int quitFrame;

        public SRLReportTestComponent(Game game)
        {
            if (GenCommandLine.TryGetCommandLineArg("srltest", out string s) && Scenarios.Contains(s) && !SRLTestPrereq.Skipped) scenario = s;
        }

        public override void GameComponentUpdate()
        {
            if (scenario == null) return;
            if (done)
            {
                if (++quitFrame == 30) Root.Shutdown();
                return;
            }
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent) return;
            // These four reports can finish on the first frame, before the prerequisite component updates.
            SRLTestPrereqComponent.EnsureStarted();
            done = true;
            LogMessage report = Log.Messages.ToList().FirstOrDefault(m => m.text.StartsWith("[Same Room Lovin'] Diagnostic report"));
            string[] expected;
            bool expectProblem = scenario == "brokentree";
            switch (scenario)
            {
                case "brokentree":
                    expected = new[]
                    {
                        "  PROBLEM: this mod's lovin' job giver isn't in the Humanlike think tree, so this mod can't start lovin' for pawns using it (the giver is only in SRLTest_UnusedTree).",
                        "  NOTE: vanilla's own lovin' nodes are in a think tree too",
                        "  Humanlike's lying-down nodes: ThinkNode_ChancePerHour_Lovin\n",
                        "    SRLTest_UnusedTree: ThinkNode_Priority > SRL_JobGiver_DoLovin_Primary [SameRoomLovin]\n",
                    };
                    break;
                case "tagtree":
                    expected = new[] { "  Humanlike's lying-down nodes: ThinkNode_SubtreesByTag\n", "    SRLTest_TaggedLovin: " + Giver };
                    break;
                case "wraptree":
                    expected = new[] { "  Humanlike's lying-down nodes: ThinkNode_Priority\n", " > ThinkNode_ConditionalLyingDown > ThinkNode_Priority > " + Giver };
                    break;
                default:
                    expected = new[] { "  Humanlike's lying-down nodes: ThinkNode_Subtree\n", "    SRLTest_SubtreeLovin: " + Giver };
                    break;
            }
            string[] forbidden = scenario == "wraptree" ? new[] { "NOTE: vanilla's own lovin' nodes", "ThinkNode_ChancePerHour_Lovin" } : new string[0];
            string[] missing = report == null ? expected : expected.Where(x => !report.text.Contains(x)).Concat(forbidden.Where(x => report.text.Contains(x)).Select(x => "unexpected " + x)).ToArray();
            bool typeOk = report != null && report.type == (expectProblem ? LogMessageType.Warning : LogMessageType.Message) && report.text.Contains("PROBLEM") == expectProblem;
            bool ok = typeOk && missing.Length == 0;
            if (scenario == "wraptree")
            {
                // The wrapper is still the only lying-down node, holding this mod's node in vanilla's place and its other
                // child as it was.
                ThinkNode lyingDown = DefDatabase<ThinkTreeDef>.GetNamed("Humanlike").thinkRoot.subNodes.FirstOrDefault(n => n is ThinkNode_ConditionalLyingDown);
                ThinkNode wrapper = lyingDown?.subNodes.Count == 1 ? lyingDown.subNodes[0] : null;
                string Kids(ThinkNode n) => n == null ? "(none)" : "[" + string.Join(", ", n.subNodes.Select(k => k.GetType().Name + (k.subNodes.Count == 0 ? " (empty)" : ""))) + "]";
                bool structureOk = wrapper != null && wrapper.GetType() == typeof(ThinkNode_Priority) && wrapper.subNodes.Count == 2
                                   && wrapper.subNodes[0].GetType().Name == "SRL_ThinkNode_ChancePerHour" && wrapper.subNodes[1].GetType() == typeof(ThinkNode_Priority) && wrapper.subNodes[1].subNodes.Count == 0;
                TestLog.Test(P, "wraptree-structure", structureOk, "lying-down nodes " + Kids(lyingDown) + ", the wrapper's " + Kids(wrapper)
                            + " (expected one ThinkNode_Priority holding SRL_ThinkNode_ChancePerHour and an empty ThinkNode_Priority)");
                ok &= structureOk;
            }
            TestLog.Test(P, scenario + "-report", ok, (report == null ? "no report" : "logged as " + report.type + ", PROBLEM " + (report.text.Contains("PROBLEM") ? "flagged" : "not flagged") + " (expected " + (expectProblem ? "flagged" : "not flagged") + ")")
                        + (missing.Length == 0 ? "" : "; missing: " + string.Join(" | ", missing.Select(x => x.Trim()))));
            if (report != null) Log.Message(P + "report as logged:\n" + report.text);
            Log.Message(TestLog.Result(P, scenario, ok));
        }
    }
}
