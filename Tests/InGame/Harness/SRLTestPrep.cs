using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace SRLTest
{
    // A place in the game's log, to find what was logged after it, so that a check can't be met by an older message
    // with the same text. Log.Messages keeps only the last 1000 entries and folds a message identical to the one before
    // it into that entry (repeats + 1), so the mark holds each entry with its count: a message logged since is an entry
    // the mark doesn't hold, or one repeated since.
    public sealed class SRLLogMark
    {
        private readonly Dictionary<LogMessage, int> seen = new Dictionary<LogMessage, int>(ReferenceEqualityComparer.Instance);

        public SRLLogMark()
        {
            foreach (LogMessage m in Log.Messages.ToList()) seen[m] = m.repeats;
        }

        public List<LogMessage> Since() => Log.Messages.ToList().Where(m => !seen.TryGetValue(m, out int repeats) || m.repeats > repeats).ToList();

        // The last message logged since the mark that starts with prefix followed by text, or "(none)". Matched at the
        // start, so that a pawn's name can't be found inside another's ("Kay's" in "McKay's").
        public string Last(string prefix, string text) => Since().LastOrDefault(m => m.text.StartsWith(prefix + text, StringComparison.Ordinal))?.text ?? "(none)";

        // How many times a message that passes the test was logged since the mark, repeats included: counting entries
        // would count two identical messages in a row once. The game counts a message repeated in a row only up to 99
        // times and drops the rest, so a check that counts more than 99 identical lines in a row gets 99.
        public int Count(Func<LogMessage, bool> test) => Log.Messages.ToList().Where(test).Sum(m => m.repeats - (seen.TryGetValue(m, out int before) ? before : 0));
    }

    // The game speed for the `-quicktest` scenarios. Ultrafast with the game's own UltraSpeedBoost tweak value (a
    // private static, set by reflection) lifts the cap from 15 to 20,000 ticks per frame, so only the frame's time
    // budget (about 45 ms) limits it, and hundreds of ticks pass between two frames. The scenarios act in
    // GameComponentTick, so that doesn't change what they see. A stage that GameComponentUpdate handles (saving, then
    // loading) must Hold() first, or the rest of the frame's ticks run before it. A check that samples drawing once
    // per frame, such as an animation, would see only scattered ticks at this speed.
    public static class SRLTestSpeed
    {
        private static readonly FieldInfo boost = typeof(TickManager).GetField("UltraSpeedBoost", BindingFlags.NonPublic | BindingFlags.Static);
        private static bool reported;

        public static void RunFast()
        {
            if (boost == null)
            {
                if (!reported) Log.Warning("[SRLTEST] TickManager.UltraSpeedBoost not found; running at plain Ultrafast");
                reported = true;
            }
            else if (!(bool)boost.GetValue(null)) boost.SetValue(null, true);
            // A raid or a similar event would otherwise force normal speed for a while.
            DebugViewSettings.neverForceNormalSpeed = true;
            if (Find.TickManager.CurTimeSpeed != TimeSpeed.Ultrafast) Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
        }

        // Stops ticking straight after this tick: the game checks for a pause after each tick of a frame. Call it from
        // GameComponentTick before handing over to a stage that GameComponentUpdate handles.
        public static void Hold() => Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
    }

    // Getting random `-quicktest` pawns ready for the scenarios that load other lovin' mods. Everything here goes
    // through reflection or def names, so it is safe to call without those mods.
    public static class SRLTestPrep
    {
        public const string IntimacyId = "LovelyDovey.Sex.WithEuterpe";
        public const string RotRId = "telardo.RomanceOnTheRim";
        public const string WbrId = "divineDerivative.Romance";
        public const string HighmateId = "vanillaracesexpanded.highmate";
        public const string CharmweaversId = "ReSplice.XOTR.Charmweavers";
        public const string VefId = "OskarPotocki.VanillaFactionsExpanded.Core";

        public static Need NeedNamed(Pawn p, string defName) => p.needs?.AllNeeds.Find(n => n.def.defName == defName);

        // Harmony's patches of one kind ("Prefixes", "Postfixes", "Transpilers") on a method, by owner, or "none". Read
        // by reflection, with no Harmony types in this assembly's signatures, so it is safe to call without Harmony.
        public static string PatchOwners(MethodBase method, string kind)
        {
            Type harmony = GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony");
            object info = harmony?.GetMethod("GetPatchInfo", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, new object[] { method });
            if (info == null) return "none";
            List<string> owners = new List<string>();
            foreach (object patch in (System.Collections.IEnumerable)Member(info, kind))
                owners.Add((string)Member(patch, "owner"));
            return owners.Count == 0 ? "none" : string.Join(", ", owners);
        }

        // A field or property: Harmony's Patches has its lists as fields, which a later version may make properties.
        private static object Member(object x, string name) =>
            x.GetType().GetField(name)?.GetValue(x) ?? x.GetType().GetProperty(name)?.GetValue(x) ?? throw new Exception(x.GetType().Name + " has no " + name);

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
        public static string ClearIntimacyBlockingTraits(Pawn p)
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
        public static string ClearIntimacyBlockingPrecepts(IEnumerable<Pawn> pawns)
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

        // Way Better Romance's asexual traits (vanilla's Asexual and its own), which would keep a pawn from starting lovin'.
        // They are also its orientation traits, and a pawn left with none gets a random one again the next time Way
        // Better Romance looks (`EnsureTraits`), which can be asexual. So the pawn gets Way Better Romance's Straight
        // instead: the test couples are a man and a woman.
        public static string ClearWbrAsexualTraits(Pawn p)
        {
            FieldInfo field = GenTypes.GetTypeInAnyAssembly("BetterRomance.SexualityUtility")?.GetField("asexualTraits", BindingFlags.Public | BindingFlags.Static);
            if (!(field?.GetValue(null) is List<TraitDef> aceTraits)) return "";
            List<string> removed = new List<string>();
            foreach (Trait trait in p.story.traits.allTraits.ToList())
                if (aceTraits.Contains(trait.def))
                {
                    p.story.traits.RemoveTrait(trait);
                    removed.Add(trait.def.defName);
                }
            if (removed.Count == 0) return "";
            p.story.traits.GainTrait(new Trait(DefDatabase<TraitDef>.GetNamed("Straight")));
            return p.LabelShort + " lost " + string.Join("/", removed) + " for Straight; ";
        }

        // Makes a pawn asexual, removing traits that can't go with it.
        public static void MakeAsexual(Pawn p)
        {
            TraitDef asexual = DefDatabase<TraitDef>.GetNamed("Asexual");
            foreach (Trait trait in p.story.traits.allTraits.ToList())
                if (trait.def.ConflictsWith(asexual) || trait.def == asexual) p.story.traits.RemoveTrait(trait);
            p.story.traits.GainTrait(new Trait(asexual));
            p.needs.AddOrRemoveNeedsAsAppropriate();
        }
    }

    // What a scenario needs from the game, other than mods: some need a DLC. A scenario whose DLC isn't active is
    // skipped, not failed: SRLTestPrereqComponent logs `[SRLTEST] RESULT SKIP scenario=<name> : <why>` and quits, and
    // the scenarios that need one stay inert (they check Skipped). The runner reads the same needs from runner.toml to skip
    // a scenario without starting the game when a DLC isn't installed.
    public static class SRLTestPrereq
    {
        private static bool found;
        private static string missing;

        // What this launch's scenario needs and doesn't have, or null.
        public static string Missing
        {
            get
            {
                if (!found)
                {
                    found = true;
                    missing = Find();
                }
                return missing;
            }
        }

        // The mods the runner asked this launch to load (-srltestmods=) that aren't active, or null. A mod can fail to load,
        // and scenarios that adapt to the mods they find would then pass without it.
        public static string NotLoaded
        {
            get
            {
                if (!modsChecked)
                {
                    modsChecked = true;
                    if (GenCommandLine.TryGetCommandLineArg("srltestmods", out string mods))
                    {
                        List<string> absent = mods.Split(',').Select(m => m.Trim()).Where(m => m.Length > 0 && ModLister.GetActiveModWithIdentifier(m, ignorePostfix: true) == null).ToList();
                        notLoaded = absent.Count == 0 ? null : string.Join(", ", absent);
                    }
                }
                return notLoaded;
            }
        }

        private static bool modsChecked;
        private static string notLoaded;

        // Whether the scenario doesn't run: it needs a DLC that isn't active (a skip), or a mod the runner asked for isn't
        // loaded (a failure).
        public static bool Skipped => Missing != null || NotLoaded != null;

        private static string Find()
        {
            if (!GenCommandLine.TryGetCommandLineArg("srltest", out string scenario)) return null;
            List<string> needs = new List<string>();
            // Intimacy, Highmate and Charmweavers require Biotech themselves. `fixes` runs without a DLC, skipping the
            // checks that need one.
            if ((ModsConfig.IsActive(SRLTestPrep.IntimacyId) || ModsConfig.IsActive(SRLTestPrep.HighmateId) || ModsConfig.IsActive(SRLTestPrep.CharmweaversId))
                && !ModsConfig.BiotechActive) needs.Add("Biotech");
            if (scenario == "ideology" && !ModsConfig.IdeologyActive) needs.Add("Ideology");
            return needs.Count == 0 ? null : "needs the " + string.Join(" and ", needs) + " DLC" + (needs.Count > 1 ? "s" : "") + ", which isn't active";
        }
    }

    public class SRLTestPrereqComponent : GameComponent
    {
        // Whether this launch has logged its start line. Static: a scenario that loads a save makes a new game, with a
        // new component, and the line is logged once per launch.
        private static bool started;
        private bool logged;
        private int quitFrame;

        public SRLTestPrereqComponent(Game game)
        {
        }

        public override void GameComponentUpdate()
        {
            // The runner waits for this line to know that the game reached the scenario, and reads from it where this
            // mod's DLL was loaded from (none in the scenarios without it), to confirm that the game loaded the copy it
            // put in Mods.
            if (!started && GenCommandLine.TryGetCommandLineArg("srltest", out string name))
            {
                started = true;
                GenCommandLine.TryGetCommandLineArg("srltestrun", out string run);
                List<string> dll = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "SameRoomLovin").Select(a => a.Location).ToList();
                Log.Message("[SRLTEST] start scenario=" + name + " run=" + run + " srl=" + (dll.Count == 0 ? "none" : string.Join("|", dll)));
            }
            if (!SRLTestPrereq.Skipped) return;
            if (logged)
            {
                if (++quitFrame == 30) Root.Shutdown();
                return;
            }
            if (Current.ProgramState != ProgramState.Playing || LongEventHandler.ShouldWaitForEvent) return;
            logged = true;
            GenCommandLine.TryGetCommandLineArg("srltest", out string scenario);
            if (SRLTestPrereq.NotLoaded != null)
                Log.Message("[SRLTEST] RESULT FAIL scenario=" + scenario + " : mods this run should load aren't active: " + SRLTestPrereq.NotLoaded);
            else
                Log.Message("[SRLTEST] RESULT SKIP scenario=" + scenario + " : " + SRLTestPrereq.Missing);
        }
    }

    // Vanilla can queue an ideoligion for removal while it generates the world and then give it to a faction, so the
    // queue still holds it when the game starts. On the first tick the game removes it anyway and logs an error that
    // the faction holds a removed ideoligion, and a save made after that logs another as it loads, that the faction had
    // no ideoligions. Both errors fail any scenario in such a random test world, whatever this mod does. So as a new
    // test game starts, before its first tick, this takes any ideoligion a faction holds out of the queue, as the game
    // itself won't queue one that a faction holds (IdeoManager.CanRemoveIdeo). If the faction loses it later, the game
    // queues it again. A loaded save's queue is left as it is, so a queue saved wrong still shows its errors.
    public class SRLTestIdeoQueueComponent : GameComponent
    {
        private static readonly FieldInfo ToRemove = typeof(IdeoManager).GetField("toRemove", BindingFlags.NonPublic | BindingFlags.Instance);

        public SRLTestIdeoQueueComponent(Game game)
        {
        }

        public override void StartedNewGame()
        {
            if (!GenCommandLine.TryGetCommandLineArg("srltest", out string scenario) || scenario.NullOrEmpty()) return;
            if (!(ToRemove?.GetValue(Find.IdeoManager) is List<Ideo> queued))
            {
                Log.Warning("[SRLTEST] can't read the game's queue of ideoligions to remove (IdeoManager.toRemove)");
                return;
            }
            for (int i = queued.Count - 1; i >= 0; i--)
            {
                Ideo ideo = queued[i];
                Faction holder = Find.FactionManager.AllFactions.FirstOrDefault(f => f.ideos != null && f.ideos.Has(ideo));
                if (holder == null) continue;
                queued.RemoveAt(i);
                Log.Message("[SRLTEST] took " + ideo.name + " out of the game's queue of ideoligions to remove, as " + holder.Name
                    + " holds it (a vanilla world-generation slip that would log errors)");
            }
        }
    }
}
