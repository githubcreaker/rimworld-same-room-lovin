using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>
    /// For other mods. This mod lets pawns start lovin' with lovers in other beds in the same room, and with several
    /// at once (group lovin'), in its own lovin' jobs, which mods that patch vanilla's lovin' don't see. Lovers sharing
    /// a bed get vanilla's lovin' job, unless Intimacy is active. Through this class another mod can:
    /// <list type="bullet">
    /// <item>keep pawns from starting lovin', or from being chosen for it (<see cref="AddStartCheck"/>,
    /// <see cref="AddPartnerCheck"/>);</item>
    /// <item>add to what pawns get when this mod's lovin' ends (<see cref="AddLovinFinished"/>);</item>
    /// <item>take over its pregnancy roll (<see cref="AddPregnancyHandler"/>);</item>
    /// <item>tell lovin' jobs apart and see who is in them (<see cref="IsLovinJob"/>,
    /// <see cref="CurrentLovinPartners"/>).</item>
    /// </list>
    /// Every method takes and returns only .NET and RimWorld types, so a mod can call them by reflection, with no
    /// reference to this mod's assembly and no dependency on it. Register once, at startup (from a
    /// [StaticConstructorOnStartup] class), when
    /// <c>ModLister.GetActiveModWithIdentifier("githubcreaker.SameRoomLovin", ignorePostfix: true)</c> finds it active.
    /// The diagnostic report lists every registration. This mod's own hooks into Romance On The Rim, Intimacy, Way Better
    /// Romance and the Vanilla Expanded Framework's lovin' approaches (<see cref="SRL_ModHooks"/>) use the same lists,
    /// ahead of other mods' registrations, which are asked in the mods' load order.
    /// <para>
    /// The contract: callbacks are called on the main thread. Most come during the game's ticks, but not all: lovin'
    /// that is interrupted, for example by drafting a pawn, ends and gives its outcome at once, which can be outside a
    /// tick. Checks are asked often, every hour for each pawn in bed and each lover in its room, and again each time it
    /// could start lovin', so keep them cheap and free of side effects. Registrations last until the game closes,
    /// through every save loaded and colony started, so read what you need from the pawns rather than keeping a map or
    /// game. A callback that throws is turned off, with a warning naming its owner, until the game restarts; the others
    /// carry on. These method names will not get overloads: later versions add methods under new names and raise
    /// <see cref="Version"/>, so GetMethod(name) keeps finding them.
    /// </para>
    /// </summary>
    public static class SameRoomLovinAPI
    {
        /// <summary>This API's version, raised whenever it changes. A field read at run time, so callers see the
        /// installed version.</summary>
        public static readonly int Version = 1;

        private sealed class Registration<T> where T : class
        {
            public readonly string owner;
            public readonly string kind;
            public readonly T callback;
            public readonly object original;
            public readonly bool ownHook;
            /// <summary>
            /// The owner's place in the mod list: -1 for this mod's own hooks, which come first, and int.MaxValue for an
            /// owner that isn't a loaded mod.
            /// </summary>
            private readonly int loadOrder;
            public bool failed;

            public Registration(string owner, string kind, T callback, object original, bool ownHook)
            {
                this.owner = owner;
                this.kind = kind;
                this.callback = callback;
                this.original = original;
                this.ownHook = ownHook;
                loadOrder = ownHook ? -1 : LoadOrder(owner);
            }

            /// <summary>
            /// Whether this registration is asked after <paramref name="other"/>: this mod's own hooks first, then
            /// other mods' in the mods' load order, then owners that aren't loaded mods, by name.
            /// </summary>
            public bool ComesAfter(Registration<T> other)
            {
                if (loadOrder != other.loadOrder)
                {
                    return loadOrder > other.loadOrder;
                }
                // This mod's own hooks keep the order SRL_ModHooks adds them in.
                return !ownHook && string.CompareOrdinal(owner, other.owner) > 0;
            }
        }

        private const string StartCheckKind = "start check";
        private const string PartnerCheckKind = "partner check";
        private const string FinishedKind = "lovin'-finished callback";
        private const string PregnancyKind = "pregnancy handler";

        private static readonly List<Registration<Func<Pawn, string?>>> startChecks = new List<Registration<Func<Pawn, string?>>>();
        private static readonly List<Registration<Func<Pawn, Pawn, string?>>> partnerChecks = new List<Registration<Func<Pawn, Pawn, string?>>>();
        private static readonly List<Registration<Func<Pawn, IReadOnlyList<Pawn>, string?>>> finishedCallbacks = new List<Registration<Func<Pawn, IReadOnlyList<Pawn>, string?>>>();
        // Returns null when the handler leaves the roll to the next one or to this mod; otherwise what came of it.
        private static readonly List<Registration<Func<Pawn, Pawn, string?>>> pregnancyHandlers = new List<Registration<Func<Pawn, Pawn, string?>>>();

        /// <summary>
        /// Adds a check on whether a pawn may start lovin'. This mod's job giver asks it before any lovin' it gives:
        /// in separate beds, in groups, and in a shared bed (before it hands that to vanilla's lovin' job giver). Group
        /// lovin' asks it again as it starts, with the pawn still lying in its bed.
        /// <paramref name="whyNot"/> gets the pawn that would start lovin', and returns null to allow it, or a short
        /// reason not to, which diagnostic logging writes to the log. <paramref name="owner"/> is your mod's package ID.
        /// </summary>
        public static void AddStartCheck(string owner, Func<Pawn, string?> whyNot)
        {
            Add(startChecks, owner, whyNot, whyNot, StartCheckKind, ownHook: false);
        }

        /// <summary>
        /// Adds a check on whether a lover may be chosen for lovin', alone or as one of a group. Group lovin' asks it
        /// again for each partner as it starts, with the starter still lying in its bed. <paramref name="whyNot"/>
        /// gets the pawn starting lovin' and the lover, and returns null to allow it, or a short reason not to, which
        /// diagnostic logging writes to the log. It is never asked about two partners who join the same group, lovers or
        /// not, though by default they get the full outcome with each other too: the player's settings decide that.
        /// <paramref name="owner"/> is your mod's package ID.
        /// </summary>
        public static void AddPartnerCheck(string owner, Func<Pawn, Pawn, string?> whyNot)
        {
            Add(partnerChecks, owner, whyNot, whyNot, PartnerCheckKind, ownHook: false);
        }

        /// <summary>
        /// Adds a callback for the outcome of this mod's lovin'. It is called once for each pawn whose lovin' ends with
        /// the full outcome (the mood memory, the cooldown and a pregnancy roll), after that outcome, with the pawns it
        /// got it with: its partner, or the members of its group it got the full outcome with. That list is read-only and
        /// shared with the other callbacks, so copy it to keep or change it. Lovin' between two
        /// pawns gives the outcome however it ends, interrupted or not, as vanilla's does; members who leave group
        /// lovin' early get no outcome and no call. It reports outcomes, not when lovin' starts or ends. It isn't called for vanilla's lovin' job, which lovers sharing a bed get unless
        /// Intimacy is active: a patch on vanilla's JobDriver_Lovin still covers those. Drafting or downing a pawn whose
        /// outcome is still being given (the one it is called for, or one whose callback this call came from) ends its
        /// lovin' job as the game is finishing it: the game logs an error as it clears the job, as it would for
        /// vanilla's lovin', and the pawn still gets its outcome once. Change what a pawn does on a later tick instead.
        /// <paramref name="owner"/> is your mod's package ID.
        /// </summary>
        public static void AddLovinFinished(string owner, Action<Pawn, IReadOnlyList<Pawn>> finished)
        {
            Func<Pawn, IReadOnlyList<Pawn>, string?>? call = finished == null ? null : (pawn, partners) =>
            {
                finished(pawn, partners);
                return null;
            };
            Add(finishedCallbacks, owner, call, finished, FinishedKind, ownHook: false);
        }

        /// <summary>
        /// Adds a handler that can take over this mod's pregnancy roll. It is called where this mod would roll
        /// pregnancy at the end of its lovin': in each pawn's outcome, with that pawn and the partner, so twice for each
        /// pair, as vanilla's lovin' rolls in each. Return true when you have dealt with pregnancy for that call, and
        /// this mod doesn't roll; return false to leave it to the next handler or to this mod. To roll once per pair,
        /// roll only when pawn.thingIDNumber &lt; partner.thingIDNumber, and return true from both calls. Handlers are
        /// asked after this mod's own (Intimacy's roll, while Intimacy is active), in the mods' load order.
        /// <paramref name="owner"/> is your mod's package ID.
        /// </summary>
        public static void AddPregnancyHandler(string owner, Func<Pawn, Pawn, bool> handled)
        {
            Func<Pawn, Pawn, string?>? call = handled == null ? null : (pawn, partner) => handled(pawn, partner) ? "" : null;
            Add(pregnancyHandlers, owner, call, handled, PregnancyKind, ownHook: false);
        }

        /// <summary>
        /// Whether <paramref name="def"/> is a lovin' job: vanilla's <c>Lovin</c>, or one of this mod's three
        /// (<c>SRL_Lovin_Standard</c>, <c>SRL_Lovin_Group_Primary</c>, <c>SRL_Lovin_Group_Secondary</c>). Their names won't
        /// change, so a mod that keeps its own list of jobs can also add them to it by name.
        /// </summary>
        public static bool IsLovinJob(JobDef? def)
        {
            return def != null && (def == JobDefOf.Lovin || def == SRL_JobDefOf.SRL_Lovin_Standard || def == SRL_JobDefOf.SRL_Lovin_Group_Primary || def == SRL_JobDefOf.SRL_Lovin_Group_Secondary);
        }

        /// <summary>
        /// Who is in lovin' with <paramref name="pawn"/> right now, in vanilla's lovin' job or one of this mod's: its
        /// partner, or everyone else still in its group lovin' (not all of whom need be its lovers). Empty when it
        /// isn't in lovin', and once its partner's side has ended, even before its own job ends at its next tick. In a
        /// group of more than eight, whose members finish a few at a time, that can be many ticks later, the more the larger
        /// the group. The list is read-only and may be shared, so copy it to keep or change it.
        /// </summary>
        public static IReadOnlyList<Pawn> CurrentLovinPartners(Pawn? pawn)
        {
            // Most calls are for pawns not in lovin': no list for them.
            if (pawn == null || !IsLovinJob(pawn.CurJobDef))
            {
                return Array.Empty<Pawn>();
            }
            List<Pawn> partners = new List<Pawn>();
            AddCurrentLovinPartners(pawn, partners);
            return partners;
        }

        // The inspection pane supplies its own empty list so a repaint doesn't allocate another one.
        internal static void AddCurrentLovinPartners(Pawn pawn, List<Pawn> partners)
        {
            Job job = pawn.CurJob;
            if (job == null) return;
            // Only pawns still in the same lovin': when one side's job ends, the other's ends only at its next tick or, in
            // a large group, up to many ticks later.
            if (job.def == JobDefOf.Lovin || job.def == SRL_JobDefOf.SRL_Lovin_Standard)
            {
                if (job.targetA.Thing is Pawn partner && partner.CurJob != null && partner.CurJob.def == job.def && partner.CurJob.targetA.Thing == pawn)
                {
                    partners.Add(partner);
                }
            }
            else if (job.def == SRL_JobDefOf.SRL_Lovin_Group_Primary)
            {
                AddGroupMembers(pawn, pawn, partners);
            }
            else if (job.def == SRL_JobDefOf.SRL_Lovin_Group_Secondary && job.targetA.Thing is Pawn starter && LeadsGroupWith(starter, pawn))
            {
                partners.Add(starter);
                AddGroupMembers(starter, pawn, partners);
            }
        }

        /// <summary>Whether <paramref name="starter"/> still leads group lovin' that <paramref name="member"/> is part of.</summary>
        private static bool LeadsGroupWith(Pawn starter, Pawn member)
        {
            Job job = starter.CurJob;
            if (job == null || job.def != SRL_JobDefOf.SRL_Lovin_Group_Primary || job.targetQueueA == null)
            {
                return false;
            }
            foreach (LocalTargetInfo target in job.targetQueueA)
            {
                if (target.Pawn == member)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Adds the partners still in <paramref name="starter"/>'s group lovin', other than <paramref name="except"/>.</summary>
        private static void AddGroupMembers(Pawn starter, Pawn except, List<Pawn> into)
        {
            List<LocalTargetInfo> queue = starter.CurJob.targetQueueA;
            if (queue == null)
            {
                return;
            }
            foreach (LocalTargetInfo target in queue)
            {
                Pawn member = target.Pawn;
                if (member != null && member != except && !into.Contains(member) && member.CurJob != null
                    && member.CurJob.def == SRL_JobDefOf.SRL_Lovin_Group_Secondary && member.CurJob.targetA.Thing == starter)
                {
                    into.Add(member);
                }
            }
        }

        // This mod's own hooks (SRL_ModHooks). Their messages name the mod themselves, and they turn themselves off
        // on failure with their own status note.

        internal static void AddOwnStartCheck(string owner, Func<Pawn, string?> whyNot)
        {
            Add(startChecks, owner, whyNot, whyNot, StartCheckKind, ownHook: true);
        }

        internal static void AddOwnPartnerCheck(string owner, Func<Pawn, Pawn, string?> whyNot)
        {
            Add(partnerChecks, owner, whyNot, whyNot, PartnerCheckKind, ownHook: true);
        }

        /// <summary><paramref name="finished"/> returns what changed, for diagnostic logging, or null.</summary>
        internal static void AddOwnLovinFinished(string owner, Func<Pawn, IReadOnlyList<Pawn>, string?> finished)
        {
            Add(finishedCallbacks, owner, finished, finished, FinishedKind, ownHook: true);
        }

        /// <summary>
        /// <paramref name="roll"/> returns null to leave the roll to this mod, or what came of it for diagnostic
        /// logging ("" while that is off).
        /// </summary>
        internal static void AddOwnPregnancyHandler(string owner, Func<Pawn, Pawn, string?> roll)
        {
            Add(pregnancyHandlers, owner, roll, roll, PregnancyKind, ownHook: true);
        }

        private static void Add<T>(List<Registration<T>> list, string owner, T? callback, object? original, string kind, bool ownHook) where T : class
        {
            if (string.IsNullOrEmpty(owner))
            {
                throw new ArgumentException("Give your mod's package ID as the owner.", nameof(owner));
            }
            if (callback == null || original == null)
            {
                throw new ArgumentNullException(nameof(callback), "No " + kind + " given.");
            }
            foreach (Registration<T> existing in list)
            {
                if (existing.owner == owner && Equals(existing.original, original))
                {
                    return;
                }
            }
            // Kept in a set order, whatever order the mods' startup code runs in (RimWorld runs it in no set order):
            // this mod's own hooks first, so a mod's rules that this mod follows for it (such as Intimacy's pregnancy
            // roll) apply before other mods' callbacks; then other mods' in load order; each owner's in the order it
            // added them.
            Registration<T> registration = new Registration<T>(owner, kind, callback, original, ownHook);
            int at = list.FindIndex(existing => existing.ComesAfter(registration));
            list.Insert(at < 0 ? list.Count : at, registration);
        }

        private static int LoadOrder(string owner)
        {
            List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
            for (int i = 0; i < mods.Count; i++)
            {
                if (string.Equals(mods[i].PackageIdPlayerFacing, owner, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mods[i].PackageId, owner, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return int.MaxValue;
        }

        private static void Fail<T>(Registration<T> registration, Exception e) where T : class
        {
            registration.failed = true;
            Log.Warning("[Same Room Lovin'] " + registration.owner + "'s " + registration.kind + " failed and is turned off. " + e);
        }

        /// <summary>Why a registered check doesn't let <paramref name="pawn"/> start lovin', or null if none rules it out.</summary>
        internal static string? WhyRuledOutStarting(Pawn pawn)
        {
            for (int i = 0; i < startChecks.Count; i++)
            {
                Registration<Func<Pawn, string?>> check = startChecks[i];
                if (check.failed)
                {
                    continue;
                }
                string? reason;
                try
                {
                    reason = check.callback(pawn);
                }
                catch (Exception e)
                {
                    Fail(check, e);
                    continue;
                }
                if (reason != null)
                {
                    return Reason(check.owner, check.ownHook, reason);
                }
            }
            return null;
        }

        /// <summary>
        /// Why a registered check doesn't let <paramref name="partner"/> be chosen for lovin' by
        /// <paramref name="pawn"/>, or null if none rules it out.
        /// </summary>
        internal static string? WhyRuledOutPartner(Pawn pawn, Pawn partner)
        {
            for (int i = 0; i < partnerChecks.Count; i++)
            {
                Registration<Func<Pawn, Pawn, string?>> check = partnerChecks[i];
                if (check.failed)
                {
                    continue;
                }
                string? reason;
                try
                {
                    reason = check.callback(pawn, partner);
                }
                catch (Exception e)
                {
                    Fail(check, e);
                    continue;
                }
                if (reason != null)
                {
                    return Reason(check.owner, check.ownHook, reason);
                }
            }
            return null;
        }

        private static string Reason(string owner, bool ownHook, string reason)
        {
            if (ownHook)
            {
                return reason;
            }
            return (reason.Length > 0 ? reason : "ruled out") + " (" + owner + ")";
        }

        /// <summary>
        /// Calls the lovin'-finished callbacks for <paramref name="pawn"/>. Returns what they changed, for diagnostic
        /// logging, or null while that is off or there is nothing to say.
        /// </summary>
        internal static string? GiveLovinFinished(Pawn pawn, IReadOnlyList<Pawn> partners)
        {
            StringBuilder? text = null;
            List<string>? others = null;
            for (int i = 0; i < finishedCallbacks.Count; i++)
            {
                Registration<Func<Pawn, IReadOnlyList<Pawn>, string?>> callback = finishedCallbacks[i];
                if (callback.failed)
                {
                    continue;
                }
                string? result;
                try
                {
                    result = callback.callback(pawn, partners);
                }
                catch (Exception e)
                {
                    Fail(callback, e);
                    continue;
                }
                if (!SRL_Diagnostics.Enabled)
                {
                    continue;
                }
                if (!callback.ownHook)
                {
                    (others ??= new List<string>()).Add(callback.owner);
                }
                else if (result != null)
                {
                    (text ??= new StringBuilder()).Append(text.Length > 0 ? "; " : "").Append(result);
                }
            }
            if (others != null)
            {
                (text ??= new StringBuilder()).Append(text.Length > 0 ? "; " : "").Append("end-of-lovin' callbacks of ").Append(string.Join(", ", others));
            }
            return text?.ToString();
        }

        /// <summary>
        /// Leaves the pregnancy roll for <paramref name="pawn"/>'s outcome with <paramref name="partner"/> to the first
        /// registered handler that takes it. Returns false when none does, so this mod rolls itself.
        /// <paramref name="pregnancy"/> is what came of it, for diagnostic logging, or null while that is off.
        /// </summary>
        internal static bool TryHandlePregnancy(Pawn pawn, Pawn partner, out string? pregnancy)
        {
            pregnancy = null;
            for (int i = 0; i < pregnancyHandlers.Count; i++)
            {
                Registration<Func<Pawn, Pawn, string?>> handler = pregnancyHandlers[i];
                if (handler.failed)
                {
                    continue;
                }
                string? result;
                try
                {
                    result = handler.callback(pawn, partner);
                }
                catch (Exception e)
                {
                    Fail(handler, e);
                    continue;
                }
                if (result == null)
                {
                    continue;
                }
                if (SRL_Diagnostics.Enabled)
                {
                    pregnancy = handler.ownHook ? result : "pregnancy left to " + handler.owner;
                }
                return true;
            }
            return false;
        }

        /// <summary>For the diagnostic report: each other mod registered here, and what it registered.</summary>
        internal static IEnumerable<string> OtherModsRegistered
        {
            get
            {
                List<string> owners = new List<string>();
                Dictionary<string, List<string>> kinds = new Dictionary<string, List<string>>();
                void Collect<T>(List<Registration<T>> list) where T : class
                {
                    foreach (Registration<T> registration in list)
                    {
                        if (registration.ownHook)
                        {
                            continue;
                        }
                        if (!kinds.TryGetValue(registration.owner, out List<string>? ofOwner))
                        {
                            owners.Add(registration.owner);
                            kinds[registration.owner] = ofOwner = new List<string>();
                        }
                        ofOwner.Add(registration.kind + (registration.failed ? " (failed, turned off)" : ""));
                    }
                }
                Collect(startChecks);
                Collect(partnerChecks);
                Collect(finishedCallbacks);
                Collect(pregnancyHandlers);
                foreach (string owner in owners)
                {
                    yield return owner + ": " + string.Join(", ", kinds[owner]);
                }
            }
        }

        /// <summary>Whether a registered callback has failed and been turned off, for the diagnostic report.</summary>
        internal static bool AnyFailed => AnyFailedIn(startChecks) || AnyFailedIn(partnerChecks) || AnyFailedIn(finishedCallbacks) || AnyFailedIn(pregnancyHandlers);

        private static bool AnyFailedIn<T>(List<Registration<T>> list) where T : class
        {
            foreach (Registration<T> registration in list)
            {
                if (registration.failed)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
