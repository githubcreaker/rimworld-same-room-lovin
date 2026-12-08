using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Runs a real save through several nights and records every lovin' job. Active only with `-srltest=save`.
    //   phase 0: the first 3000 ticks after loading (lets lovin' jobs that were saved mid-way finish)
    //   phase 1: two natural nights (no debug settings, the player's own mod settings)
    //   phase 2: one stress night with DebugSettings.alwaysDoLovin, so every couple in bed tries lovin'
    // It passes when all three phases ran, no error mentioned this mod, every lovin' start had the job its beds call
    // for (vanilla's in a shared bed, unless Intimacy is active; this mod's in separate beds) and, if any couple sleeps
    // in separate beds in one room, this mod's lovin' started at least once.
    public class SRLSaveTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const int PostLoadTicks = 3000;
        private const int NaturalNights = 2;
        // An 81-colonist colony needed about 27 minutes for all three phases at 50-80 ticks/s.
        private static readonly TimeSpan RealTimeLimit = TimeSpan.FromMinutes(45);
        private static readonly string[] PhaseNames = { "post-load", "natural", "stress" };

        private bool active, started, finished, quitRequested, intimacyActive;
        private int quitFrame, phase, phaseStartTick, nightsInPhase, lastHour = -1, startTick;
        private DateTime realStart, phaseRealStart;
        private Map map;

        private readonly Dictionary<Pawn, JobDef> lastJob = new Dictionary<Pawn, JobDef>();
        private readonly Dictionary<Pawn, int> jobStart = new Dictionary<Pawn, int>();
        private readonly Dictionary<string, int>[] starts = { new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>() };
        private readonly int[] separateBedStarts = new int[3], sameBedStarts = new int[3], completed = new int[3], interrupted = new int[3], wrongJob = new int[3];
        private int separateBedCouples;
        private readonly HashSet<Pawn>[] lovinPawns = { new HashSet<Pawn>(), new HashSet<Pawn>(), new HashSet<Pawn>() };
        private readonly int[] phaseTicks = new int[3];
        private readonly double[] phaseSeconds = new double[3];
        private readonly HashSet<LogMessage> seenErrors = new HashSet<LogMessage>();
        private readonly List<string> modErrors = new List<string>();
        private int otherErrors, loadModErrors;

        public SRLSaveTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string s) && s == "save";
        }

        private static bool IsSrl(JobDef d) => d != null && d.defName.StartsWith("SRL_Lovin_");
        private static bool IsLovin(JobDef d) => d != null && (IsSrl(d) || d == JobDefOf.Lovin);

        public override void GameComponentUpdate()
        {
            if (!active) return;
            if (quitRequested)
            {
                if (++quitFrame == 30) Root.Shutdown();
                return;
            }
            if (finished) return;
            if (!started)
            {
                if (Current.ProgramState != ProgramState.Playing || Find.Maps.Count == 0 || LongEventHandler.ShouldWaitForEvent) return;
                started = true;
                try { Start(); }
                catch (Exception e) { Log.Error(P + "start failed: " + e); Finish("start exception", allPhasesRan: false); }
                return;
            }
            DebugViewSettings.neverForceNormalSpeed = true;
            if (Find.TickManager.CurTimeSpeed != TimeSpeed.Ultrafast) Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
            if (DateTime.UtcNow - realStart > RealTimeLimit) Finish("real-time limit reached in phase " + PhaseNames[phase], allPhasesRan: false);
        }

        private void Start()
        {
            realStart = phaseRealStart = DateTime.UtcNow;
            map = Find.Maps.OrderByDescending(m => m.mapPawns.FreeColonistsSpawnedCount).First();

            // Errors logged while loading: count the ones that mention this mod.
            foreach (LogMessage m in Log.Messages.Where(m => m.type == LogMessageType.Error).ToList())
            {
                seenErrors.Add(m);
                if (MentionsMod(m)) { loadModErrors++; modErrors.Add("[load] " + FirstLine(m.text)); }
            }
            int loadErrorsTotal = seenErrors.Count;
            Log.ResetMessageCount();

            ModContentPack mcp = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageIdPlayerFacing.ToLowerInvariant().Contains("sameroomlovin"));
            Log.Message(P + "mod packageId=" + mcp?.PackageIdPlayerFacing + " folders=" + (mcp == null ? "-" : string.Join(" | ", mcp.foldersToLoadDescendingOrder)));
            foreach (Assembly a in mcp?.assemblies.loadedAssemblies ?? new List<Assembly>())
                Log.Message(P + "assembly " + a.GetName().Name + " mvid=" + a.ManifestModule.ModuleVersionId);
            Type settings = GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_Settings");
            // The mod's own answer, so the test expects what the mod decides: with Intimacy, shared beds get its job too.
            intimacyActive = (bool)(GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SRL_ModHooks")?.GetField("IntimacyActive", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) ?? false);
            Log.Message(P + "groupChance setting=" + settings?.GetField("groupChance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                + " running mods=" + LoadedModManager.RunningModsListForReading.Count + " errors during load=" + loadErrorsTotal + " (mentioning this mod: " + loadModErrors + ")"
                + " Intimacy active=" + intimacyActive);

            Census();

            foreach (Pawn p in AllHumanlikes())
            {
                lastJob[p] = p.CurJobDef;
                if (IsLovin(p.CurJobDef))
                {
                    jobStart[p] = Find.TickManager.TicksGame;
                    Log.Message(P + "loaded mid-lovin': " + p.LabelShort + " " + p.CurJobDef.defName + " partner=" + PartnerOf(p)?.LabelShort);
                }
            }

            startTick = phaseStartTick = Find.TickManager.TicksGame;
            lastHour = GenLocalDate.HourOfDay(map);
            Log.Message(P + "start: day " + GenDate.DaysPassed + ", " + GenLocalDate.HourFloat(map).ToString("0.00") + "h on map " + map);
            Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
        }

        private void Census()
        {
            List<Pawn> colonists = Find.Maps.SelectMany(m => m.mapPawns.FreeColonistsSpawned).ToList();
            var pairs = new List<(Pawn a, Pawn b)>();
            for (int i = 0; i < colonists.Count; i++)
                for (int j = i + 1; j < colonists.Count; j++)
                    if (LovePartnerRelationUtility.LovePartnerRelationExists(colonists[i], colonists[j])) pairs.Add((colonists[i], colonists[j]));
            int sameBed = 0, sameRoom = 0, apart = 0, noBed = 0;
            foreach ((Pawn a, Pawn b) in pairs)
            {
                Building_Bed ba = a.ownership?.OwnedBed, bb = b.ownership?.OwnedBed;
                string where;
                if (ba == null || bb == null) { noBed++; where = "no bed for one or both"; }
                else if (ba == bb) { sameBed++; where = "same bed"; }
                else if (ba.Map == bb.Map && ba.GetRoom() == bb.GetRoom()) { sameRoom++; where = "separate beds, same room"; }
                else { apart++; where = "different rooms"; }
                Log.Message(P + "couple " + a.LabelShort + " + " + b.LabelShort + ": " + where);
            }
            separateBedCouples = sameRoom;
            Log.Message(P + "census: colonists=" + colonists.Count + " (on " + Find.Maps.Count(m => m.mapPawns.FreeColonistsSpawnedCount > 0) + " map(s))"
                + " couples=" + pairs.Count + " sameBed=" + sameBed + " separateBedsSameRoom=" + sameRoom + " differentRooms=" + apart + " noBed=" + noBed);
        }

        private static IEnumerable<Pawn> AllHumanlikes() =>
            Find.Maps.SelectMany(m => m.mapPawns.AllPawnsSpawned).Where(p => p.RaceProps.Humanlike).ToList();

        private static Pawn PartnerOf(Pawn p)
        {
            Job j = p.CurJob;
            if (j == null) return null;
            if (j.def.defName == "SRL_Lovin_Group_Primary") return null;
            return j.targetA.Thing as Pawn;
        }

        public override void GameComponentTick()
        {
            if (!active || !started || finished) return;
            int now = Find.TickManager.TicksGame;

            foreach (Pawn p in AllHumanlikes())
            {
                JobDef jd = p.CurJobDef;
                lastJob.TryGetValue(p, out JobDef prev);
                if (jd == prev) continue;
                lastJob[p] = jd;

                if (IsLovin(prev) && jobStart.TryGetValue(p, out int began))
                {
                    int dur = now - began;
                    bool done = p.mindState.canLovinTick > began;
                    if (done) completed[phase]++; else interrupted[phase]++;
                    Log.Message(P + "[" + PhaseNames[phase] + "] " + p.LabelShort + " finished " + prev.defName + " after " + dur + " ticks"
                        + (done ? "" : " (ended early: no lovin' cooldown set)") + " -> " + (jd?.defName ?? "none"));
                    jobStart.Remove(p);
                }
                if (IsLovin(jd))
                {
                    jobStart[p] = now;
                    starts[phase].TryGetValue(jd.defName, out int c);
                    starts[phase][jd.defName] = c + 1;
                    lovinPawns[phase].Add(p);
                    Pawn partner = PartnerOf(p);
                    string beds = "";
                    if (partner != null && jd.defName != "SRL_Lovin_Group_Secondary")
                    {
                        bool same = p.CurrentBed() != null && p.CurrentBed() == partner.CurrentBed();
                        if (same) sameBedStarts[phase]++; else separateBedStarts[phase]++;
                        beds = same ? ", same bed" : ", separate beds";
                        // Group jobs fit any beds; a pair's job must fit its beds.
                        bool expectVanilla = same && !intimacyActive;
                        if ((jd == JobDefOf.Lovin) != expectVanilla)
                        {
                            wrongJob[phase]++;
                            beds += " (WRONG JOB: expected " + (expectVanilla ? "vanilla's Lovin" : "this mod's job") + ")";
                        }
                    }
                    Log.Message(P + "[" + PhaseNames[phase] + "] " + GenLocalDate.HourFloat(map).ToString("00.0") + "h " + p.LabelShort + " started " + jd.defName
                        + (partner != null ? " with " + partner.LabelShort : "") + beds);
                }
            }

            if (now % 30 == 0) ScanErrors();

            int hour = GenLocalDate.HourOfDay(map);
            bool morning = lastHour < 7 && hour >= 7;
            lastHour = hour;

            if (phase == 0 && now - phaseStartTick >= PostLoadTicks)
            {
                NextPhase();
                JumpToEvening();
            }
            else if (phase == 1 && morning && ++nightsInPhase >= NaturalNights)
            {
                NextPhase();
                DebugSettings.alwaysDoLovin = true;
                JumpToEvening();
            }
            else if (phase == 2 && morning)
            {
                Finish("completed " + NaturalNights + " natural nights and 1 stress night", allPhasesRan: true);
            }
        }

        private void NextPhase()
        {
            int now = Find.TickManager.TicksGame;
            phaseTicks[phase] = now - phaseStartTick;
            phaseSeconds[phase] = (DateTime.UtcNow - phaseRealStart).TotalSeconds;
            phase++;
            nightsInPhase = 0;
            phaseStartTick = now;
            phaseRealStart = DateTime.UtcNow;
            Log.Message(P + "=== phase " + PhaseNames[phase] + " begins");
        }

        private void JumpToEvening()
        {
            float h = GenLocalDate.HourFloat(map);
            if (h >= 6f && h < 21f)
            {
                int add = (int)((21f - h) * GenDate.TicksPerHour);
                Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + add);
                phaseStartTick = Find.TickManager.TicksGame;
                Log.Message(P + "time jump " + h.ToString("0.00") + "h -> " + GenLocalDate.HourFloat(map).ToString("0.00") + "h (+" + add + " ticks)");
            }
            lastHour = GenLocalDate.HourOfDay(map);
        }

        private static bool MentionsMod(LogMessage m)
        {
            string s = (m.text ?? "") + "\n" + m.StackTrace;
            return s.Contains("SameRoomLovin") || s.Contains("SRL_");
        }

        private static string FirstLine(string s) => (s ?? "").Split('\n')[0];

        private void ScanErrors()
        {
            // A snapshot: Log.Messages is the live queue, and logging below adds to it.
            foreach (LogMessage m in Log.Messages.Where(m => m.type == LogMessageType.Error).ToList())
            {
                if (!seenErrors.Add(m)) continue;
                if (MentionsMod(m)) { modErrors.Add("[" + PhaseNames[phase] + "] " + FirstLine(m.text)); Log.Message(P + "MOD ERROR: " + FirstLine(m.text)); }
                else otherErrors++;
            }
        }

        private void Finish(string reason, bool allPhasesRan)
        {
            finished = true;
            ScanErrors();
            phaseTicks[phase] = Find.TickManager.TicksGame - phaseStartTick;
            phaseSeconds[phase] = (DateTime.UtcNow - phaseRealStart).TotalSeconds;
            for (int i = 0; i <= phase && i < 3; i++)
            {
                Log.Message(P + "SUMMARY " + PhaseNames[i] + ": ticks=" + phaseTicks[i] + " (" + (phaseSeconds[i] > 0 ? (phaseTicks[i] / phaseSeconds[i]).ToString("0") : "-") + " ticks/s)"
                    + " starts={" + string.Join(", ", starts[i].Select(kv => kv.Key + ":" + kv.Value)) + "}"
                    + " separateBeds=" + separateBedStarts[i] + " sameBed=" + sameBedStarts[i]
                    + " completed=" + completed[i] + " endedEarly=" + interrupted[i] + " wrongJob=" + wrongJob[i] + " pawnsInvolved=" + lovinPawns[i].Count);
            }
            foreach (string e in modErrors.Distinct().Take(10)) Log.Message(P + "mod error: " + e);
            int vanilla = starts.Sum(d => d.TryGetValue("Lovin", out int v) ? v : 0);
            int srl = starts.Sum(d => d.Where(kv => kv.Key.StartsWith("SRL_")).Sum(kv => kv.Value));
            int wrong = wrongJob.Sum();
            bool srlExpected = separateBedCouples > 0;
            bool pass = allPhasesRan && modErrors.Count == 0 && wrong == 0 && srl + vanilla > 0 && (!srlExpected || srl > 0);
            Log.Message(P + "RESULT " + (pass ? "PASS" : "FAIL") + " scenario=save allPhasesRan=" + allPhasesRan + " srlJobStarts=" + srl + " vanillaLovinStarts=" + vanilla
                + " wrongJobStarts=" + wrong + " separateBedCouples=" + separateBedCouples + " modErrors=" + modErrors.Count + " otherErrorsDuringRun=" + otherErrors + " : " + reason);
            quitRequested = true;
        }
    }
}
