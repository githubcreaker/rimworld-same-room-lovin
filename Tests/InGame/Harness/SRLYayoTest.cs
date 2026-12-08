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

namespace SRLTest
{
    // Yayo's Animation (Continued) with this mod. Yayo's animates a pawn by the `defName` of its current job, from its
    // prefix on PawnRenderer.ParallelGetPreRenderResults, which runs only for pawns being drawn. Its lovin' animation
    // is for vanilla's job ("Lovin"). Lovers sharing a bed (vanilla's job), a pair in separate beds and a group of
    // three (this mod's jobs) start lovin' with the camera on them, and for a full cycle of Yayo's lovin' animation
    // (360 ticks) at normal speed the scenario reads what Yayo's worked out for each pawn (its PawnDrawData, by
    // reflection) and what reached the renderer (each body matrix and facing drawn, from a Harmony prefix on
    // PawnRenderer.RenderPawnInternal), against vanilla's own pose for the pawn in its bed. Vanilla's job is animated,
    // which shows the pawns were drawn and Yayo's was running; this mod's jobs were seen by Yayo's and left lying
    // still, as without it. Lovin' then ends with the usual outcome, and nothing logs an error. `-srltest=yayo`.
    public class SRLYayoTestComponent : GameComponent
    {
        private const string P = "[SRLTEST] ";
        private const string YayoId = "com.yayo.yayoAni.continued";
        private const int Calls = 40;
        // Frames left out at the start of sampling, while Yayo's still holds what it worked out for the pawns' LayDown
        // jobs.
        private const int WarmupFrames = 10;
        // Game ticks sampled: one cycle of Yayo's lovin' animation, which repeats every 360 ticks and tilts the pawn only
        // in the first 160 of them (the rest only bobs it), so a shorter window can see the shift without the tilt.
        // Sampling gives up after MaxSampleFrames frames, in case the game stops ticking.
        private const int SampleTicks = 360, MaxSampleFrames = 6000;
        // Long enough that lovin' outlasts the sampling at normal speed.
        private const int MinLovinTicks = 1500;

        private enum Stage { Start, Wait, Sampling, Running, Done }

        private Stage stage = Stage.Start;
        private int stageTick, runErrorBaseline, quitFrame, roundStart, frame, sampleStart, sampled;
        private bool anyFail, finished, quitRequested;
        private readonly List<string> outcomes = new List<string>();
        // a and b share a double bed; c and d are lovers in separate beds; e is the lover of f and g.
        private readonly List<Pawn> pawns = new List<Pawn>();
        private Pawn a, b, c, d, e, f, g;
        private CellRect room;
        private static MethodInfo getData;
        private readonly Dictionary<Pawn, Seen> seen = new Dictionary<Pawn, Seen>();
        // The facing that has each pawn in the shared bed look at its partner, from the cells they lie in.
        private readonly Dictionary<Pawn, Rot4> towardPartner = new Dictionary<Pawn, Rot4>();
        // What reached the renderer for each lover, recorded while `recording` is set.
        private static readonly Dictionary<Pawn, Drawn> drawn = new Dictionary<Pawn, Drawn>();
        private static bool recording;

        private readonly bool active;

        // What Yayo's had worked out for one pawn over the sampled frames.
        private sealed class Seen
        {
            public int Samples, InLovin, NotDrawn, OtherJob, WithRot, Moved;
            public float MaxAngle, MaxOffset;
            public readonly HashSet<string> States = new HashSet<string>();
            public readonly HashSet<string> YayoJobs = new HashSet<string>();
        }

        // What the renderer drew for one pawn over the sampled frames. Yayo's postfixes on PawnRenderer.GetBodyPos and
        // BodyAngle add its offsets to vanilla's pose, and its turn sets the facing; reading Yayo's data alone passed
        // with both postfixes removed. Each draw is compared with vanilla's own pose for the pawn plus Yayo's offsets
        // at that moment, and the shift and turn are measured from the first draw.
        private sealed class Drawn
        {
            public int Calls, Mismatched;
            public string FirstMismatch;
            public Matrix4x4 First;
            public float MinX, MaxX, MinZ, MaxZ, MinTurn, MaxTurn;
            public readonly HashSet<Matrix4x4> Matrices = new HashSet<Matrix4x4>();
            public readonly HashSet<int> Facings = new HashSet<int>();
            public float ShiftRange => new Vector2(MaxX - MinX, MaxZ - MinZ).magnitude;
            public float TurnRange => MaxTurn - MinTurn;
        }

        // Vanilla's pose for a pawn: copies of PawnRenderer's own methods without any Harmony patches (reverse
        // patches), so neither Yayo's postfixes nor anything else changes what they give. In bed, GetBodyPos doesn't use
        // `drawLoc`, and BodyAngle doesn't use the flags.
        private static class VanillaPose
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Vector3 GetBodyPos(PawnRenderer renderer, Vector3 drawLoc, PawnPosture posture, out bool showBody) =>
                throw new NotImplementedException("reverse patch not applied");

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static float BodyAngle(PawnRenderer renderer, PawnRenderFlags flags) => throw new NotImplementedException("reverse patch not applied");

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Rot4 LayingFacing(PawnRenderer renderer) => throw new NotImplementedException("reverse patch not applied");

            public static void Apply()
            {
                foreach (string name in new[] { "GetBodyPos", "BodyAngle", "LayingFacing" })
                    Harmony.ReversePatch(AccessTools.Method(typeof(PawnRenderer), name) ?? throw new Exception("PawnRenderer." + name + " not found"),
                        new HarmonyMethod(typeof(VanillaPose), name));
            }
        }

        public SRLYayoTestComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) && scenario == "yayo" && !SRLTestPrereq.Skipped;
        }

        private int Now => Find.TickManager.TicksGame;
        private static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly(name) ?? throw new Exception("type not found: " + name);
        private static List<LogMessage> Errors() => Log.Messages.ToList().Where(m => m.type == LogMessageType.Error).ToList();
        private static bool InLovin(Pawn p) => p.CurJobDef == JobDefOf.Lovin || (p.CurJobDef?.defName.StartsWith("SRL_Lovin") ?? false);
        private Pawn[] Lovers => new[] { a, b, c, d, e, f, g };
        private Pawn[] Vanilla => new[] { a, b };
        private Pawn[] ThisMods => new[] { c, d, e, f, g };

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
            frame = 0;
        }

        // The facing that has a pawn in bed look at its partner. The renderer turns the pawn's sprite, facing and all,
        // by the body angle vanilla gives a pawn in bed, (bed rotation + 2): 180° in a bed whose head is north, where
        // facing east looks west. So it is the direction to the partner's cell turned back by that much.
        private static Rot4 FacingToward(Pawn p, Pawn partner)
        {
            IntVec3 from = p.Position, to = partner.Position;
            Rot4 direction = to.x > from.x ? Rot4.East : to.x < from.x ? Rot4.West : to.z > from.z ? Rot4.North : Rot4.South;
            Rot4 body = p.CurrentBed()?.Rotation ?? Rot4.South;
            body.AsInt += 2;
            return new Rot4((direction.AsInt - body.AsInt + 4) % 4);
        }

        private static CellRect FindClearRect(Map map, int w, int hgt)
        {
            IntVec3 center = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? map.Center;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 60f, useCenter: true))
            {
                CellRect r = new CellRect(cell.x + 6, cell.z + 6, w, hgt);
                if (!r.InBounds(map)) continue;
                if (r.Cells.All(x => x.GetTerrain(map) is TerrainDef t && !t.IsWater && t.passability == Traversability.Standable && x.GetFirstPawn(map) == null
                                     && x.GetEdifice(map) == null && x.GetThingList(map).All(th => th.def.destroyable) && !x.Fogged(map)))
                    return r;
            }
            throw new Exception("no clear land for a " + w + "x" + hgt + " test room");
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
            // Held on cooldown until the harness starts lovin' itself.
            p.mindState.canLovinTick = Now + 1000000;
            pawns.Add(p);
            return p;
        }

        // Yayo's draw data for a pawn, from its own PawnDataUtility.GetData. Yayo's marks it [PrepatcherField], which
        // RimWorld 1.7 supports itself (RimWorldWaylith.PrepatcherCompat.dll): the data is a field added to Pawn, and
        // Yayo's fallback dictionary stays empty. Its `jobName` is null until the pawn is drawn.
        private static object DrawData(Pawn p) => getData.Invoke(null, new object[] { p });

        // Harmony prefix on PawnRenderer.RenderPawnInternal: the matrix and facing the pawn's body is drawn with, in the
        // map (portraits and the colonist bar's cache are left out), against what vanilla's pose and Yayo's data give.
        private static void RecordDraw(PawnRenderer __instance, PawnDrawParms parms)
        {
            if (!recording || parms.pawn == null || parms.Portrait || parms.Cache) return;
            lock (drawn)
            {
                Pawn p = parms.pawn;
                if (!drawn.TryGetValue(p, out Drawn d)) return;
                Matrix4x4 m = parms.matrix;
                if (d.Calls++ == 0) d.First = m;
                d.Matrices.Add(m);
                d.Facings.Add(parms.facing.AsInt);
                float dx = m.m03 - d.First.m03, dz = m.m23 - d.First.m23, turn = Mathf.DeltaAngle(YAngle(d.First), YAngle(m));
                d.MinX = Math.Min(d.MinX, dx);
                d.MaxX = Math.Max(d.MaxX, dx);
                d.MinZ = Math.Min(d.MinZ, dz);
                d.MaxZ = Math.Max(d.MaxZ, dz);
                d.MinTurn = Math.Min(d.MinTurn, turn);
                d.MaxTurn = Math.Max(d.MaxTurn, turn);

                object data = DrawData(p);
                Vector3 expectedPos = VanillaPose.GetBodyPos(__instance, p.DrawPos, p.GetPosture(), out _) + Field<Vector3>(data, "posOffset")
                                      + p.ageTracker.CurLifeStage.bodyDrawOffset;
                float expectedAngle = VanillaPose.BodyAngle(__instance, parms.flags) + Field<float>(data, "angleOffset");
                Rot4 expectedFacing = Field<Rot4?>(data, "fixedRot") ?? VanillaPose.LayingFacing(__instance);
                Vector3 drawnPos = new Vector3(m.m03, m.m13, m.m23);
                if ((drawnPos - expectedPos).magnitude > 0.001f || Math.Abs(Mathf.DeltaAngle(YAngle(m), expectedAngle)) > 0.01f || parms.facing != expectedFacing)
                {
                    d.Mismatched++;
                    d.FirstMismatch = d.FirstMismatch ?? "drawn at " + drawnPos.ToString("F3") + ", " + YAngle(m).ToString("0.0") + "°, facing " + parms.facing.ToStringHuman()
                                      + "; vanilla's pose plus Yayo's offsets " + expectedPos.ToString("F3") + ", " + Mathf.DeltaAngle(0f, expectedAngle).ToString("0.0")
                                      + "°, facing " + expectedFacing.ToStringHuman();
                }
            }
        }

        // The body's turn about the vertical axis, from Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, up), one).
        private static float YAngle(Matrix4x4 m) => Mathf.Atan2(m.m02, m.m00) * Mathf.Rad2Deg;

        private static T Field<T>(object data, string name) => (T)data.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance).GetValue(data);

        private void SampleFrame()
        {
            foreach (Pawn p in Lovers)
            {
                if (!seen.TryGetValue(p, out Seen s)) seen[p] = s = new Seen();
                s.Samples++;
                if (!InLovin(p)) continue;
                s.InLovin++;
                object data = DrawData(p);
                string yayoJob = Field<string>(data, "jobName");
                if (yayoJob == null) { s.NotDrawn++; continue; }
                s.YayoJobs.Add(yayoJob);
                if (yayoJob != p.CurJobDef.defName) { s.OtherJob++; continue; }
                float angle = Field<float>(data, "angleOffset");
                Vector3 offset = Field<Vector3>(data, "posOffset");
                Rot4? rot = Field<Rot4?>(data, "fixedRot");
                if (rot.HasValue) s.WithRot++;
                if (angle != 0f || offset != Vector3.zero) s.Moved++;
                s.MaxAngle = Math.Max(s.MaxAngle, Math.Abs(angle));
                s.MaxOffset = Math.Max(s.MaxOffset, offset.magnitude);
                s.States.Add(angle.ToString("0.000") + "/" + offset.x.ToString("0.000") + "/" + offset.z.ToString("0.000"));
            }
        }

        private string Describe(Pawn p)
        {
            Seen s = seen.TryGetValue(p, out Seen x) ? x : new Seen();
            return p.LabelShort + " (" + p.CurJobDef?.defName + "): " + s.InLovin + "/" + s.Samples + " frames in lovin', Yayo's job " + string.Join("/", s.YayoJobs)
                   + (s.NotDrawn > 0 ? ", not drawn " + s.NotDrawn : "") + (s.OtherJob > 0 ? ", another job " + s.OtherJob : "")
                   + ", turned " + s.WithRot + ", moved " + s.Moved + ", " + s.States.Count + " poses, max angle " + s.MaxAngle.ToString("0.0")
                   + ", max offset " + s.MaxOffset.ToString("0.000") + "; " + DescribeDrawn(p);
        }

        private string DescribeDrawn(Pawn p)
        {
            Drawn d = drawn.TryGetValue(p, out Drawn x) ? x : new Drawn();
            string facingExpected = towardPartner.TryGetValue(p, out Rot4 toward) ? "looking at its partner: " + toward.ToStringHuman()
                : "vanilla's lying facing " + VanillaPose.LayingFacing(p.Drawer.renderer).ToStringHuman();
            return "drawn " + d.Calls + " times, " + d.Matrices.Count + " body poses, facing " + string.Join("/", d.Facings.Select(i => new Rot4(i).ToStringHuman()))
                   + " (" + facingExpected + "), shift range " + d.ShiftRange.ToString("0.000") + ", turn range " + d.TurnRange.ToString("0.0") + "°, "
                   + (d.Mismatched == 0 ? "every draw vanilla's pose plus Yayo's offsets" : d.Mismatched + " draws not vanilla's pose plus Yayo's offsets, first " + d.FirstMismatch);
        }

        // Every draw is vanilla's pose plus Yayo's offsets, and both the shift and the turn reach the renderer (either
        // alone made enough distinct matrices to pass), facing the partner.
        private bool DrawnAnimated(Pawn p) =>
            drawn.TryGetValue(p, out Drawn d) && d.Calls >= sampled / 2 && d.Mismatched == 0 && d.Matrices.Count >= 3 && d.ShiftRange > 0.01f && d.TurnRange > 0.5f
            && d.Facings.Count == 1 && d.Facings.Single() == towardPartner[p].AsInt;

        // One pose, and it is vanilla's: with Yayo's offsets zero, every draw matched vanilla's own position, angle and
        // lying facing for the pawn in its bed.
        private bool DrawnStill(Pawn p) => drawn.TryGetValue(p, out Drawn d) && d.Calls >= sampled / 2 && d.Mismatched == 0 && d.Matrices.Count == 1
                                          && d.Facings.Count == 1;

        private void Evaluate()
        {
            towardPartner[a] = FacingToward(a, b);
            towardPartner[b] = FacingToward(b, a);
            // Vanilla's job in a shared bed: Yayo's lovin' animation turns the pawn towards its partner and moves and
            // tilts it, pose by pose, and the renderer draws those poses. This is the control: it shows the pawns were
            // drawn and Yayo's animated them.
            List<string> notAnimated = Vanilla.Where(p => !seen.TryGetValue(p, out Seen s) || s.InLovin < sampled / 2 || s.NotDrawn > 0 || s.OtherJob > 0
                                                          || s.WithRot < s.InLovin || s.Moved == 0 || s.States.Count < 3 || !DrawnAnimated(p)).Select(Describe).ToList();
            Outcome("vanilla-lovin-animated", notAnimated.Count == 0,
                notAnimated.Count == 0 ? "Yayo's animates vanilla's lovin' in a shared bed: " + string.Join("; ", Vanilla.Select(Describe))
                    : "not animated as expected: " + string.Join("; ", notAnimated));

            // This mod's jobs: Yayo's sees each pawn's job (its `jobName` is the job's `defName`), has no animation for it,
            // and leaves the pawn as the game lays it in bed: no angle, offset or turn, and vanilla's own pose drawn.
            List<string> notStill = ThisMods.Where(p => !seen.TryGetValue(p, out Seen s) || s.InLovin < sampled / 2 || s.NotDrawn > 0 || s.OtherJob > 0
                                                         || s.WithRot > 0 || s.Moved > 0 || !DrawnStill(p)).Select(Describe).ToList();
            Outcome("this-mods-lovin-lying-still", notStill.Count == 0,
                notStill.Count == 0 ? "Yayo's sees this mod's jobs and has no animation for them: " + string.Join("; ", ThisMods.Select(Describe))
                    : "not as expected: " + string.Join("; ", notStill));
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
                else if (stage == Stage.Sampling)
                {
                    // Normal speed: about one tick a frame, so the frames sampled see the animation as a player would,
                    // until a full cycle of it has gone by.
                    if (Find.TickManager.CurTimeSpeed != TimeSpeed.Normal) Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
                    if (++frame == 1) Find.CameraDriver.SetRootPosAndSize(room.CenterVector3, 9f);
                    if (frame <= WarmupFrames) return;
                    if (!recording)
                    {
                        lock (drawn)
                        {
                            drawn.Clear();
                            foreach (Pawn p in Lovers) drawn[p] = new Drawn();
                        }
                        recording = true;
                        sampleStart = Now;
                        sampled = 0;
                    }
                    SampleFrame();
                    sampled++;
                    if (Now - sampleStart < SampleTicks && sampled < MaxSampleFrames) return;
                    recording = false;
                    Log.Message(P + "sampled " + sampled + " frames over " + (Now - sampleStart) + " ticks");
                    if (Now - sampleStart < SampleTicks) { Finish("only " + (Now - sampleStart) + " ticks went by in " + sampled + " frames at normal speed"); return; }
                    Evaluate();
                    NextStage(Stage.Running);
                }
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
            ModContentPack srl = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == "githubcreaker.sameroomlovin");
            if (srl == null) { Finish("this mod isn't loaded"); return; }
            ModContentPack yayo = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.PackageId == YayoId.ToLowerInvariant());
            Type core = GenTypes.GetTypeInAnyAssembly("YayoAnimation.Core");
            Type utility = GenTypes.GetTypeInAnyAssembly("YayoAnimation.Data.PawnDataUtility");
            getData = utility?.GetMethod("GetData", BindingFlags.Public | BindingFlags.Static);
            object settings = core?.GetField("settings", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            bool lovinOn = settings != null && Field<bool>(settings, "lovinEnabled") && Field<bool>(settings, "anyJobEnabled");
            // The prefix that works out each pawn's animation as it is drawn.
            string prefixes = SRLTestPrep.PatchOwners(typeof(PawnRenderer).GetMethod("ParallelGetPreRenderResults", BindingFlags.NonPublic | BindingFlags.Instance), "Prefixes");
            bool ready = yayo != null && getData != null && lovinOn && prefixes.Contains("com.yayo.yayoAni");
            Outcome("yayo-loaded", ready,
                "Yayo's Animation " + (yayo == null ? "not loaded" : "loaded from " + yayo.RootDir) + "; its GetData " + (getData == null ? "not found" : "found")
                + "; prefixes on PawnRenderer.ParallelGetPreRenderResults: " + prefixes + "; its lovin' and job animations " + (lovinOn ? "on" : "off or not found")
                + "; maximum zoom " + (settings == null ? "?" : Field<CameraZoomRange>(settings, "maximumZoomLevel").ToString()));
            if (!ready) { Finish("Yayo's Animation isn't ready"); return; }
            VanillaPose.Apply();
            new Harmony("srltest.yayo").Patch(AccessTools.Method(typeof(PawnRenderer), "RenderPawnInternal") ?? throw new Exception("PawnRenderer.RenderPawnInternal not found"),
                prefix: new HarmonyMethod(typeof(SRLYayoTestComponent), nameof(RecordDraw)));
            DebugSettings.alwaysDoLovin = false;
            runErrorBaseline = Errors().Count;

            Map map = Find.CurrentMap;
            room = FindClearRect(map, 15, 6);
            foreach (IntVec3 cell in room)
                foreach (Thing t in cell.GetThingList(map).ToList())
                    if (!(t is Pawn)) t.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 cell in room.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, cell, map, WipeMode.Vanish);
            }
            foreach (IntVec3 cell in room.ContractedBy(1))
                map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            Building_Bed Spawn(ThingDef def, int x)
            {
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(def, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, new IntVec3(room.minX + x, 0, room.minZ + 1), map, Rot4.North, WipeMode.Vanish);
                return bed;
            }
            Building_Bed doubleBed = Spawn(DefDatabase<ThingDef>.GetNamed("DoubleBed"), 1);
            List<Building_Bed> singles = Enumerable.Range(0, 5).Select(k => Spawn(ThingDefOf.Bed, 4 + 2 * k)).ToList();
            a = MakePawn(map, doubleBed.GetSleepingSlotPos(0), Gender.Male);
            b = MakePawn(map, doubleBed.GetSleepingSlotPos(1), Gender.Female);
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
            c = MakePawn(map, singles[0].Position, Gender.Male);
            d = MakePawn(map, singles[1].Position, Gender.Female);
            c.relations.AddDirectRelation(PawnRelationDefOf.Lover, d);
            e = MakePawn(map, singles[2].Position, Gender.Male);
            f = MakePawn(map, singles[3].Position, Gender.Female);
            g = MakePawn(map, singles[4].Position, Gender.Female);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, f);
            e.relations.AddDirectRelation(PawnRelationDefOf.Lover, g);
            string cleared = SRLTestIdeo.ClearBedSharingBans(pawns);
            Building_Bed[] beds = new[] { doubleBed, doubleBed }.Concat(singles).ToArray();
            for (int k = 0; k < pawns.Count; k++) pawns[k].ownership.ClaimBedIfNonMedical(beds[k]);
            foreach (Pawn p in pawns) p.jobs.StopAll();
            for (int k = 0; k < pawns.Count; k++) pawns[k].jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, beds[k]), JobCondition.InterruptForced);
            Log.Message(P + "room at " + room + ": " + a.LabelShort + " + " + b.LabelShort + " (spouses) share a double bed; " + c.LabelShort + " + " + d.LabelShort
                        + " (lovers) and " + e.LabelShort + " with lovers " + f.LabelShort + " and " + g.LabelShort + " in single beds. " + cleared);
            NextStage(Stage.Wait);
        }

        // Gives b (shared bed), d (separate beds, with c) and e (group, with f and g) a lovin' job and starts them, each
        // lasting at least MinLovinTicks. Null when the jobs are as expected, else what was given.
        private string StartLovin()
        {
            foreach (Pawn p in Lovers) p.mindState.canLovinTick = -1;
            // At a group chance of 100%: with a its only partner, the group roll still gives the shared bed vanilla's job.
            Job shared = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(b, 100)).FirstOrDefault(x => x != null);
            Job separate = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(d, 0)).FirstOrDefault(x => x != null);
            Job group = Enumerable.Range(0, Calls).Select(_ => GiveLovinJob(e, 100)).FirstOrDefault(x => x != null);
            ModType("SameRoomLovin.SRL_Settings").GetField("groupChance", BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
            string given = b.LabelShort + " " + shared?.def.defName + " with " + shared?.targetA.Thing?.LabelShort + "; " + d.LabelShort + " " + separate?.def.defName + " with "
                           + separate?.targetA.Thing?.LabelShort + "; " + e.LabelShort + " " + group?.def.defName;
            bool right = shared?.def == JobDefOf.Lovin && shared.targetA.Thing == a && separate?.def.defName == "SRL_Lovin_Standard" && separate.targetA.Thing == c
                         && group?.def.defName == "SRL_Lovin_Group_Primary";
            if (!right) return given;
            roundStart = Now;
            List<string> durations = new List<string>();
            foreach ((Pawn starter, Job job) in new[] { (b, shared), (d, separate), (e, group) })
            {
                starter.jobs.StartJob(job, JobCondition.InterruptForced);
                // Pawns already lying in their beds run the job's first toils at once, so the duration is set by now.
                FieldInfo ticks = starter.jobs.curDriver?.GetType().GetField("ticksLeft", BindingFlags.NonPublic | BindingFlags.Instance);
                if (ticks == null) return given + "; " + starter.LabelShort + "'s job driver has no ticksLeft";
                int left = (int)ticks.GetValue(starter.jobs.curDriver);
                if (left < MinLovinTicks) ticks.SetValue(starter.jobs.curDriver, MinLovinTicks);
                durations.Add(starter.LabelShort + " " + left + (left < MinLovinTicks ? "->" + MinLovinTicks : ""));
            }
            Log.Message(P + "lovin' started; ticks left: " + string.Join(", ", durations));
            return null;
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
                        string wrong = StartLovin();
                        Outcome("jobs-given", wrong == null, wrong ?? "shared bed vanilla's Lovin, separate beds and a group this mod's jobs");
                        if (wrong != null) { Finish("lovin' didn't start as expected"); return; }
                    }
                    // GameComponentUpdate samples at normal speed; no more ticks at this frame's speed.
                    SRLTestSpeed.Hold();
                    NextStage(Stage.Sampling);
                    return;

                case Stage.Running:
                    if (t <= 30 || (Lovers.Any(InLovin) && t < 6000)) return;
                    {
                        if (Lovers.Any(InLovin)) { Finish("lovin' still running 6000 ticks after sampling: " + string.Join(", ", Lovers.Select(p => p.LabelShort + "=" + p.CurJobDef?.defName))); return; }
                        int since = Now - roundStart;
                        List<string> without = Lovers.Where(p => !(p.needs?.mood?.thoughts.memories.Memories.Any(m => m.def == ThoughtDefOf.GotSomeLovin && m.age <= since) ?? false))
                            .Select(p => p.LabelShort).ToList();
                        Outcome("lovin-outcomes", without.Count == 0,
                            without.Count == 0 ? "every lover has a lovin' memory" : "no lovin' memory: " + string.Join(", ", without));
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
            Log.Message(P + "RESULT " + (anyFail ? "FAIL" : "PASS") + " scenario=yayo tests=" + outcomes.Count + " failed=" + outcomes.Count(o => o.Contains(" FAIL: ")) + " : " + reason);
        }
    }
}
