using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SRLTest
{
    // Counts what the game logs from the moment it is made, for scenarios that log a lot: Log.Messages keeps only the last
    // 1,000 messages, so an error can be gone from it by the end.
    public sealed class SRLLogCounter
    {
        private const string ModPrefix = "[Same Room Lovin'] ";
        private readonly List<string> errors = new List<string>();
        private int modLines;

        public SRLLogCounter()
        {
            Application.logMessageReceivedThreaded += Count;
        }

        // How many lines this mod wrote.
        public int ModLines => Volatile.Read(ref modLines);

        public int ErrorCount
        {
            get { lock (errors) return errors.Count; }
        }

        // The first errors, one line each, or "none".
        public string FirstErrors
        {
            get { lock (errors) return errors.Count == 0 ? "none" : string.Join(" || ", errors.Take(5)); }
        }

        private void Count(string text, string stackTrace, LogType type)
        {
            if (text != null && text.StartsWith(ModPrefix, StringComparison.Ordinal)) Interlocked.Increment(ref modLines);
            if (type == LogType.Log || type == LogType.Warning) return;
            lock (errors) errors.Add((text ?? "").Split('\n')[0]);
        }
    }

    // What the large-colony, edge-case and gravship scenarios share: this mod's settings and job giver, cleared ground,
    // rooms, beds and pawns.
    public static class SRLTestColony
    {
        // Long enough that a pawn held on cooldown stays on it for the whole scenario.
        public const int LongCooldown = 10000000;

        private static int Now => Find.TickManager.TicksGame;

        public static Type ModType(string name) => GenTypes.GetTypeInAnyAssembly("SameRoomLovin." + name) ?? throw new Exception("type not found: " + name);

        private static FieldInfo Setting(string name) =>
            ModType("SRL_Settings").GetField(name, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("setting not found: " + name);

        public static object Get(string setting) => Setting(setting).GetValue(null);

        public static void Set(string setting, object value) => Setting(setting).SetValue(null, value);

        public static void SetMode(string setting, string mode) => Set(setting, Enum.Parse(Setting(setting).FieldType, mode));

        // This mod's job giver, as the think tree asks it.
        public static Func<Pawn, Job> JobGiver()
        {
            object giver = Activator.CreateInstance(ModType("SRL_JobGiver_DoLovin_Primary"), nonPublic: true);
            return (Func<Pawn, Job>)Delegate.CreateDelegate(typeof(Func<Pawn, Job>), giver, giver.GetType().GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance));
        }

        // The hourly chance, which searches the room.
        public static Func<Pawn, float> HourlySearch()
        {
            object node = Activator.CreateInstance(ModType("SRL_ThinkNode_ChancePerHour"));
            return (Func<Pawn, float>)Delegate.CreateDelegate(typeof(Func<Pawn, float>), node, node.GetType().GetMethod("MtbHours", BindingFlags.NonPublic | BindingFlags.Instance));
        }

        // Who the room search finds for each pawn.
        public static Func<Pawn, HashSet<Pawn>> RoomSearch()
        {
            MethodInfo find = ModType("SRL_LovePartnerRelationUtility").GetMethod("GetPartnersInMyRoom", BindingFlags.Public | BindingFlags.Static);
            return p => new HashSet<Pawn>((find.Invoke(null, new object[] { p }) as IDictionary)?.Keys.Cast<Pawn>() ?? Enumerable.Empty<Pawn>());
        }

        public static List<Pawn> CurrentPartners(Pawn p) =>
            ((IReadOnlyList<Pawn>)ModType("SameRoomLovinAPI").GetMethod("CurrentLovinPartners", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { p })).ToList();

        // A line about the mod's hooks and patches from the diagnostic report, by how it starts.
        public static string HookLine(string start) =>
            ((IEnumerable<string>)ModType("SRL_ModHooks").GetProperty("Status", BindingFlags.Public | BindingFlags.Static).GetValue(null))
                .FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal)) ?? "(no line starts with '" + start + "')";

        public static bool IsLovin(JobDef def) => def != null && (def == JobDefOf.Lovin || def.defName.StartsWith("SRL_Lovin"));

        public static bool InLovin(Pawn p) => IsLovin(p.CurJobDef);

        public static int Memories(Pawn p) => p.needs?.mood?.thoughts.memories.Memories.Count(m => m.def == ThoughtDefOf.GotSomeLovin) ?? 0;

        // Every outcome of this mod's lovin' from the first call on, as its API reports them: when, whose and with whom, by
        // ID, as loading a save makes the pawns anew.
        public static List<(int tick, int pawn, int[] with)> Outcomes()
        {
            if (outcomes != null) return outcomes;
            outcomes = new List<(int, int, int[])>();
            ModType("SameRoomLovinAPI").GetMethod("AddLovinFinished").Invoke(null, new object[]
                { "srltest.harness", new Action<Pawn, IReadOnlyList<Pawn>>((p, others) => outcomes.Add((Now, p.thingIDNumber, others.Select(o => o.thingIDNumber).ToArray()))) });
            return outcomes;
        }

        private static List<(int, int, int[])> outcomes;

        // Whether an outcome is with everyone else in the group, each once, and with no one from outside it.
        public static bool WithEveryoneElse((int tick, int pawn, int[] with) outcome, ICollection<int> group) =>
            outcome.with.Length == group.Count - 1 && outcome.with.Append(outcome.pawn).ToHashSet().SetEquals(group);

        // What is wrong with how a group's members finished, or null. Everyone in it gets one outcome, with everyone else.
        // About 60 outcomes at most come in a tick: a large group's partners finish a few at a time, a small one's together.
        public static string FinishedWrong(ICollection<Pawn> group, Pawn starter)
        {
            int others = group.Count - 1, perTick = Math.Max(1, 60 / others);
            HashSet<int> ids = group.Select(p => p.thingIDNumber).ToHashSet();
            List<(int tick, int pawn, int[] with)> got = Outcomes().Where(o => ids.Contains(o.pawn)).ToList();
            if (got.Count != group.Count || got.Select(o => o.pawn).Distinct().Count() != group.Count) return got.Count + " outcomes for " + got.Select(o => o.pawn).Distinct().Count() + " of " + group.Count + " members";
            int wrong = got.Count(o => !WithEveryoneElse(o, ids));
            if (wrong > 0) return wrong + " members' outcomes aren't with each of the " + others + " others once";
            int most = got.Where(o => o.pawn != starter.thingIDNumber).GroupBy(o => o.tick).Max(g => g.Count());
            return most > perTick ? most + " partners finished in one tick, more than " + perTick : null;
        }

        // Ends a group's lovin' a few ticks from now, as its time running out does.
        public static void EndSoon(Pawn starter) =>
            ModType("JobDriver_Lovin_Group_Primary").GetField("ticksLeft", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(starter.jobs.curDriver, 5);

        // Reservations of pawns, which only lovin' makes here.
        public static List<ReservationManager.Reservation> PawnReservations(Map map) =>
            map.reservationManager.ReservationsReadOnly.Where(r => r.Target.Thing is Pawn).ToList();

        // Raids and diseases would disturb hundreds of sleeping colonists at random. SRLTestSpeed.RunFast stops mental breaks.
        public static void StopRandomEvents()
        {
            DebugSettings.alwaysDoLovin = false;
            DebugSettings.enableStoryteller = false;
            DebugSettings.enableRandomDiseases = false;
            // A predator hunting a colonist makes the others flee their beds. This also removes animals that come later.
            DebugSettings.noAnimals = true;
        }

        // Land near the center of the map with nothing that can't be destroyed (a steam geyser), cleared of everything but
        // the first colonists, who are moved outside it. Everyone else on the map goes too, as they may be hostile.
        public static CellRect ClearField(Map map, int width, int height, TerrainDef terrain)
        {
            foreach (IntVec3 center in GenRadial.RadialCellsAround(map.Center, 50f, useCenter: true))
            {
                CellRect field = CellRect.CenteredOn(center, width, height);
                if (!field.InBounds(map) || field.Cells.Any(c => c.GetThingList(map).Any(t => !(t is Pawn) && !t.def.destroyable))) continue;
                List<Pawn> first = map.mapPawns.FreeColonistsSpawned.ToList();
                foreach (IntVec3 c in field)
                {
                    if (c.Fogged(map)) map.fogGrid.Unfog(c);
                    map.roofGrid.SetRoof(c, null);
                    foreach (Thing t in c.GetThingList(map).ToList())
                        if (!t.Destroyed && !first.Contains(t)) t.Destroy(DestroyMode.Vanish);
                    map.terrainGrid.SetTerrain(c, terrain);
                }
                // Removing rock marks the roof it held up to fall at the next tick. Any roof there by then would fall
                // instead: that of a room built meanwhile, on whoever is in it.
                map.roofCollapseBuffer.Clear();
                // Last, as opening an ancient danger lets out what is in it.
                foreach (Pawn p in map.mapPawns.AllPawnsSpawned.Where(p => p.Faction != Faction.OfPlayer).ToList()) p.Destroy(DestroyMode.Vanish);
                foreach (Pawn p in first)
                {
                    // On open ground no walls keep them out: one coming to tend a lover would reserve that lover.
                    StopWork(p);
                    p.jobs.StopAll();
                    if (field.Contains(p.Position))
                    {
                        p.Position = CellFinder.RandomClosewalkCellNear(new IntVec3(field.minX - 4, 0, field.minZ - 4), map, 3);
                        p.Notify_Teleported();
                    }
                }
                return field;
            }
            throw new Exception("no clear land for a " + width + "x" + height + " field");
        }

        private static void StopWork(Pawn p)
        {
            if (p.workSettings != null && p.workSettings.Initialized) p.workSettings.DisableAll();
        }

        public static void BuildWalls(Map map, CellRect room)
        {
            foreach (IntVec3 c in room.EdgeCells)
            {
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, c, map, WipeMode.Vanish);
            }
        }

        public static void SetRoof(Map map, CellRect cells, RoofDef roof)
        {
            foreach (IntVec3 c in cells) map.roofGrid.SetRoof(c, roof);
        }

        public static void BuildRoom(Map map, CellRect room)
        {
            BuildWalls(map, room);
            SetRoof(map, room.ContractedBy(1), RoofDefOf.RoofConstructed);
        }

        public static Building_Bed SpawnBed(Map map, IntVec3 at)
        {
            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
            bed.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(bed, at, map, Rot4.North, WipeMode.Vanish);
            return bed;
        }

        public static Pawn MakePawn(Map map, IntVec3 at, Gender gender, Faction faction = null)
        {
            Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, faction ?? Faction.OfPlayer, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, allowPregnant: false, allowAddictions: false, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, fixedGender: gender));
            GenSpawn.Spawn(p, at, map);
            // A random ailment would change what the pawn does: a patient may stay in a bed made medical, for example.
            foreach (Hediff h in p.health.hediffSet.hediffs.Where(h => h.def.isBad).ToList()) p.health.RemoveHediff(h);
            StopWork(p);
            KeepAsleep(p);
            p.mindState.canLovinTick = Now + LongCooldown;
            return p;
        }

        // Fed, tired and well, so that the pawn stays in bed. A pregnancy from the test's own lovin' brings morning
        // sickness, and a pawn who vomits leaves its lovin' early.
        public static void KeepAsleep(Pawn p)
        {
            foreach (Hediff h in p.health.hediffSet.hediffs.Where(h => Sickening.Contains(h.def.defName)).ToList()) p.health.RemoveHediff(h);
            if (p.needs.food != null) p.needs.food.CurLevel = p.needs.food.MaxLevel;
            if (p.needs.rest != null) p.needs.rest.CurLevel = 0.05f;
        }

        public static void PutToBed(Pawn p, Building_Bed bed)
        {
            p.ownership.ClaimBedIfNonMedical(bed);
            p.jobs.StopAll();
            p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, bed), JobCondition.InterruptForced);
        }

        private static readonly HashSet<string> Sickening = new HashSet<string> { "PregnantHuman", "MorningSickness", "Heatstroke", "Hypothermia" };

        public static void HoldCooldown(IEnumerable<Pawn> pawns, bool on)
        {
            foreach (Pawn p in pawns) p.mindState.canLovinTick = on ? Now + LongCooldown : -1;
        }
    }
}
