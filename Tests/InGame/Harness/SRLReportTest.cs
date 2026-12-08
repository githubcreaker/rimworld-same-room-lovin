using System.Linq;
using Verse;

namespace SRLTest
{
    // Each scenario loads a test mod after Same Room Lovin' that rearranges the Humanlike think tree; diagnostic logging
    // is on from startup, and the startup report is checked:
    // - `brokentree`: vanilla's lovin' nodes put back in place of the mod's, and the mod's giver only in an unused
    //   tree. The report must flag that as a problem, as a warning.
    // - `tagtree`: Humanlike reaches the mod's nodes through a ThinkNode_SubtreesByTag. No problem.
    // - `subtree`: Humanlike reaches them through a ThinkNode_Subtree. No problem.
    public class SRLReportTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private static readonly string[] Scenarios = { "brokentree", "tagtree", "subtree" };
        private const string Giver = "SRL_ThinkNode_ChancePerHour [SameRoomLovin] > ThinkNode_Tagger > SRL_JobGiver_DoLovin_Primary [SameRoomLovin]\n";
        private readonly string scenario;
        private bool done;
        private int quitFrame;

        public SRLReportTestComponent(Game game)
        {
            if (GenCommandLine.TryGetCommandLineArg("srltest", out string s) && Scenarios.Contains(s)) scenario = s;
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
                default:
                    expected = new[] { "  Humanlike's lying-down nodes: ThinkNode_Subtree\n", "    SRLTest_SubtreeLovin: " + Giver };
                    break;
            }
            string[] missing = report == null ? expected : expected.Where(x => !report.text.Contains(x)).ToArray();
            bool typeOk = report != null && report.type == (expectProblem ? LogMessageType.Warning : LogMessageType.Message) && report.text.Contains("PROBLEM") == expectProblem;
            bool ok = typeOk && missing.Length == 0;
            Log.Message(P + "TEST " + scenario + "-report " + (ok ? "PASS" : "FAIL") + ": " + (report == null ? "no report" : "logged as " + report.type + ", PROBLEM " + (report.text.Contains("PROBLEM") ? "flagged" : "not flagged") + " (expected " + (expectProblem ? "flagged" : "not flagged") + ")")
                        + (missing.Length == 0 ? "" : "; missing: " + string.Join(" | ", missing.Select(x => x.Trim()))));
            if (report != null) Log.Message(P + "report as logged:\n" + report.text);
            Log.Message(P + "RESULT " + (ok ? "PASS" : "FAIL") + " scenario=" + scenario);
        }
    }
}
