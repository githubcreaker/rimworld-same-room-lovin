using System.Text.RegularExpressions;
using UnityEngine;
using Verse;

namespace SameRoomLovin
{
    /// <summary>
    /// What group members get from each other when group lovin' ends: the lovin' mood thought,
    /// the lovin' history events, a pregnancy chance and a psychic bond chance.
    /// "Lovers" are pawns with a lover, fiancé or spouse relation.
    /// </summary>
    public enum GroupOutcomeMode
    {
        /// <summary>Every member gets everything with every other member.</summary>
        Everyone,
        /// <summary>Every member gets the mood thought with every other member; the rest happens only between lovers.</summary>
        MoodThoughtsForAll,
        /// <summary>Members get nothing from members who aren't their lovers.</summary>
        LoversOnly
    }

    /// <summary>
    /// Whether partners in beds outdoors count as being in the same room, and how close their beds must be.
    /// The game treats all ground open to the map edge as one room.
    /// </summary>
    public enum OutdoorBedsMode
    {
        AnyDistance,
        WithinLongDistance,
        WithinMediumDistance,
        WithinShortDistance,
        EnclosedRoomsOnly
    }

    /// <summary>
    /// How ideoligions limit this mod's lovin' between separate beds and in groups (see <see cref="SRL_Ideoligions"/>).
    /// Shown, and in effect, only while Ideology is active.
    /// </summary>
    public enum IdeoligionMode
    {
        /// <summary>Ideoligions don't limit this mod's lovin', as in earlier versions; their precepts still react to it.</summary>
        Ignore,
        /// <summary>Only partners whose ideoligions would let the two share a bed, as vanilla's lovin' needs.</summary>
        FollowBedSharing,
        /// <summary>As <see cref="FollowBedSharing"/>, and no lovin' that either pawn's ideoligion penalizes.</summary>
        AvoidPenalizedLovin
    }

    public class SRL_Settings : ModSettings
    {
        private const int DefaultGroupChance = 5;

        /// <summary>
        /// The chance, in percent, that lovin' starts as a group.
        /// </summary>
        public static int groupChance = DefaultGroupChance;

        public static GroupOutcomeMode groupOutcomes = GroupOutcomeMode.Everyone;

        public static OutdoorBedsMode outdoorBeds = OutdoorBedsMode.AnyDistance;

        public static IdeoligionMode ideoligions = IdeoligionMode.Ignore;

        /// <summary>
        /// Whether this mod's lovin' records no "got some lovin'" history events, so that ideoligions give no penalty for
        /// it (see <see cref="SRL_Ideoligions.SkipLovinEvents"/>).
        /// </summary>
        public static bool noPreceptPenalties;

        /// <summary>
        /// Whether this mod writes what it decides to the game's log, for troubleshooting (see <see cref="SRL_Diagnostics"/>).
        /// </summary>
        public static bool diagnosticLogging;

        /// <summary>
        /// Whether this mod starts no lovin' of its own and ends any in progress, so that a save holds none of its jobs and
        /// loads without it (see <see cref="SRL_Removal"/>). Shown and in effect only without the Harmony patch that saves
        /// them as Wait jobs. Not saved, so that the mod works again if it is added back after its removal.
        /// </summary>
        internal static bool prepareRemoval;

        /// <summary>
        /// The furthest apart, in cells, two beds outdoors may be and still count as the same room under <paramref name="mode"/>:
        /// 0 when beds outdoors never count, <see cref="float.PositiveInfinity"/> when distance doesn't matter.
        /// </summary>
        public static float OutdoorRange(OutdoorBedsMode mode)
        {
            switch (mode)
            {
                case OutdoorBedsMode.WithinShortDistance:
                    return 6f;
                case OutdoorBedsMode.WithinMediumDistance:
                    return 12f;
                case OutdoorBedsMode.WithinLongDistance:
                    return 24f;
                case OutdoorBedsMode.AnyDistance:
                    return float.PositiveInfinity;
                default:
                    return 0f;
            }
        }

        /// <summary>Where the settings page is scrolled to, while it is taller than the window allows.</summary>
        private static Vector2 scrollPosition;

        /// <summary>The settings page's height as last drawn: it is known only once the page is drawn.</summary>
        private static float contentHeight;

        /// <summary>
        /// The settings page. Its text comes from the translation keys in Languages/English/Keyed/SameRoomLovin.xml.
        /// It scrolls when it is taller than the window allows, as with a wordy translation; the game's
        /// AdjustRectsForScrollView leaves room for the scrollbar only then, so a page that fits looks as it would
        /// without one.
        /// </summary>
        public void DoWindowContents(Rect canvas)
        {
            Rect outRect = canvas;
            Rect viewRect = new Rect(0f, 0f, canvas.width, contentHeight);
            Widgets.AdjustRectsForScrollView(canvas, ref outRect, ref viewRect);
            Widgets.BeginScrollView(outRect, ref scrollPosition, viewRect);
            // One column, in a rectangle at least as tall as the page: a listing clips what it draws to its rectangle,
            // and otherwise starts a new column where the page passes it (on the first frame, its height still unknown).
            Listing_Standard listingStandard = new Listing_Standard { maxOneColumn = true };
            listingStandard.Begin(new Rect(0f, 0f, viewRect.width, Mathf.Max(contentHeight, outRect.height)));
            DefaultsButtons(listingStandard);

            listingStandard.GapLine();
            listingStandard.Label("SRL_GroupChance".Translate(groupChance));
            // Rounded to the nearest whole percentage. Rounding down would show 100% only with the handle at the very end.
            groupChance = Mathf.RoundToInt(listingStandard.Slider(groupChance, 0f, 100f));

            listingStandard.GapLine();
            listingStandard.Label("SRL_GroupOutcomes".Translate());
            GroupOutcomeOption(listingStandard, GroupOutcomeMode.Everyone, "SRL_GroupOutcomes_Everyone", "SRL_GroupOutcomes_Everyone_Desc");
            GroupOutcomeOption(listingStandard, GroupOutcomeMode.MoodThoughtsForAll, "SRL_GroupOutcomes_MoodThoughtsForAll", "SRL_GroupOutcomes_MoodThoughtsForAll_Desc");
            GroupOutcomeOption(listingStandard, GroupOutcomeMode.LoversOnly, "SRL_GroupOutcomes_LoversOnly", "SRL_GroupOutcomes_LoversOnly_Desc");

            listingStandard.GapLine();
            listingStandard.Label("SRL_OutdoorBeds".Translate());
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.AnyDistance, "SRL_OutdoorBeds_AnyDistance", "SRL_OutdoorBeds_AnyDistance_Desc");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.WithinLongDistance, "SRL_OutdoorBeds_WithinLongDistance", "SRL_OutdoorBeds_WithinDistance_Desc");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.WithinMediumDistance, "SRL_OutdoorBeds_WithinMediumDistance", "SRL_OutdoorBeds_WithinDistance_Desc");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.WithinShortDistance, "SRL_OutdoorBeds_WithinShortDistance", "SRL_OutdoorBeds_WithinDistance_Desc");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.EnclosedRoomsOnly, "SRL_OutdoorBeds_EnclosedRoomsOnly", "SRL_OutdoorBeds_EnclosedRoomsOnly_Desc");

            // Ideoligions matter only with Ideology: without it, every pawn's ideoligion holds physical love free.
            if (ModsConfig.IdeologyActive)
            {
                listingStandard.GapLine();
                listingStandard.Label("SRL_Ideoligions".Translate());
                IdeoligionOption(listingStandard, IdeoligionMode.Ignore, "SRL_Ideoligions_Ignore", "SRL_Ideoligions_Ignore_Desc");
                IdeoligionOption(listingStandard, IdeoligionMode.FollowBedSharing, "SRL_Ideoligions_FollowBedSharing", "SRL_Ideoligions_FollowBedSharing_Desc");
                IdeoligionOption(listingStandard, IdeoligionMode.AvoidPenalizedLovin, "SRL_Ideoligions_AvoidPenalizedLovin", "SRL_Ideoligions_AvoidPenalizedLovin_Desc");
                listingStandard.CheckboxLabeled("SRL_NoPreceptPenalties".Translate(), ref noPreceptPenalties, "SRL_NoPreceptPenalties_Desc".Translate());
            }

            listingStandard.GapLine();
            bool wasLogging = diagnosticLogging;
            listingStandard.CheckboxLabeled("SRL_DiagnosticLogging".Translate(), ref diagnosticLogging, "SRL_DiagnosticLogging_Desc".Translate());
            if (diagnosticLogging && !wasLogging)
            {
                SRL_Diagnostics.Report();
            }

            // Without Harmony only: with it, this mod's lovin' is saved so that the mod can be removed at any time.
            if (SRL_Removal.Shown)
            {
                listingStandard.GapLine();
                if (SRL_Removal.CanTurnOn)
                {
                    listingStandard.CheckboxLabeled("SRL_PrepareRemoval".Translate(), ref prepareRemoval, "SRL_PrepareRemoval_Desc".Translate());
                }
                else
                {
                    // At the title screen: the setting applies only to the game in progress, and loading one turns it
                    // off, so a box ticked here would do nothing.
                    Color color = GUI.color;
                    GUI.color = Color.gray;
                    listingStandard.Label("SRL_PrepareRemoval_LoadGameFirst".Translate(), tooltip: "SRL_PrepareRemoval_Desc".Translate());
                    GUI.color = color;
                }
            }
            contentHeight = listingStandard.CurHeight;
            listingStandard.End();
            Widgets.EndScrollView();
        }

        /// <summary>
        /// A row of three buttons, each setting every saved setting at once. Classic is what a new installation starts
        /// with, and Moderate and Restrictive differ from it only in the three options given here. Moderate was called
        /// Modern in 1.5.6, and its translation keys keep that name so that existing translations still work.
        /// </summary>
        private static void DefaultsButtons(Listing_Standard listing)
        {
            const float Space = 10f;
            Rect rect = listing.GetRect(30f);
            rect.width = (rect.width - 2f * Space) / 3f;
            DefaultsButton(rect, "SRL_ClassicDefault", "SRL_ClassicDefault_Desc",
                GroupOutcomeMode.Everyone, OutdoorBedsMode.AnyDistance, IdeoligionMode.Ignore);
            rect.x += rect.width + Space;
            DefaultsButton(rect, "SRL_ModernDefault", "SRL_ModernDefault_Desc",
                GroupOutcomeMode.MoodThoughtsForAll, OutdoorBedsMode.WithinMediumDistance, IdeoligionMode.FollowBedSharing);
            rect.x += rect.width + Space;
            DefaultsButton(rect, "SRL_RestrictiveDefault", "SRL_RestrictiveDefault_Desc",
                GroupOutcomeMode.LoversOnly, OutdoorBedsMode.EnclosedRoomsOnly, IdeoligionMode.AvoidPenalizedLovin);
            listing.Gap(listing.verticalSpacing);
        }

        /// <summary>
        /// One of those buttons. <see cref="prepareRemoval"/> stays as it is: it isn't a preference but a step in
        /// removing the mod from the game in progress, and turning it off unnoticed could leave this mod's jobs in the
        /// save.
        /// </summary>
        private static void DefaultsButton(Rect rect, string labelKey, string tooltipKey,
            GroupOutcomeMode outcomes, OutdoorBedsMode outdoors, IdeoligionMode limits)
        {
            // The tooltip is put together only when it is needed.
            if (Mouse.IsOver(rect))
            {
                TooltipHandler.TipRegion(rect, DefaultsTooltip(tooltipKey, outcomes, outdoors, limits));
            }
            if (Widgets.ButtonText(rect, labelKey.Translate()))
            {
                groupChance = DefaultGroupChance;
                groupOutcomes = outcomes;
                outdoorBeds = outdoors;
                ideoligions = limits;
                noPreceptPenalties = false;
                diagnosticLogging = false;
            }
        }

        /// <summary>
        /// What a button sets, as a list in the page's own words. The ideoligion settings are set without Ideology too,
        /// but listed, like their options, only with it.
        /// </summary>
        private static string DefaultsTooltip(string tooltipKey, GroupOutcomeMode outcomes, OutdoorBedsMode outdoors, IdeoligionMode limits)
        {
            string off = ": " + "Off".Translate();
            string text = tooltipKey.Translate() + "\n\n- " + "SRL_GroupChance".Translate(DefaultGroupChance)
                + "\n- " + Choice("SRL_GroupOutcomes", outcomes)
                + "\n- " + Choice("SRL_OutdoorBeds", outdoors, OutdoorCells(outdoors));
            if (ModsConfig.IdeologyActive)
            {
                text += "\n- " + Choice("SRL_Ideoligions", limits) + "\n- " + "SRL_NoPreceptPenalties".Translate() + off;
            }
            return text + "\n- " + "SRL_DiagnosticLogging".Translate() + off;
        }

        /// <summary>
        /// A setting's heading and one of its options, whose key is the heading's followed by the option's name.
        /// </summary>
        private static string Choice(string headingKey, System.Enum option, string cells = null)
        {
            return headingKey.Translate() + " " + OutdoorText(headingKey + "_" + option, cells);
        }

        private static void GroupOutcomeOption(Listing_Standard listing, GroupOutcomeMode mode, string labelKey, string tooltipKey)
        {
            if (listing.RadioButton(labelKey.Translate(), groupOutcomes == mode, 12f, tooltipKey.Translate()))
            {
                groupOutcomes = mode;
            }
        }

        private static void IdeoligionOption(Listing_Standard listing, IdeoligionMode mode, string labelKey, string tooltipKey)
        {
            if (listing.RadioButton(labelKey.Translate(), ideoligions == mode, 12f, tooltipKey.Translate()))
            {
                ideoligions = mode;
            }
        }

        /// <summary>
        /// One outdoor-beds option. Its tooltip starts with what outdoors means. In the distance options' text, {0} is the
        /// distance in cells, taken from <see cref="OutdoorRange"/>.
        /// </summary>
        private static void OutdoorBedsOption(Listing_Standard listing, OutdoorBedsMode mode, string labelKey, string tooltipKey)
        {
            string cells = OutdoorCells(mode);
            string tooltip = "SRL_OutdoorBeds_Explained".Translate() + "\n\n" + OutdoorText(tooltipKey, cells);
            if (listing.RadioButton(OutdoorText(labelKey, cells), outdoorBeds == mode, 12f, tooltip))
            {
                outdoorBeds = mode;
            }
        }

        /// <summary>The distance in an option's text, or null for the two options without one.</summary>
        private static string OutdoorCells(OutdoorBedsMode mode)
        {
            return mode is OutdoorBedsMode.AnyDistance or OutdoorBedsMode.EnclosedRoomsOnly ? null : OutdoorRange(mode).ToString("0");
        }

        // RimWorld's full formatter capitalizes words after colons, even inside the text picked by {replace: ...}.
        // For the distance and its word forms, call the game's replacement function without that last step.
        private static TaggedString OutdoorText(string key, string cells)
        {
            TaggedString text = key.Translate();
            if (cells == null) return text;

            string words = text.RawText.Replace("{0}", cells);
            if (!words.Contains('{')) return words;
            words = Regex.Replace(words, @"\{replace:([^{}]*)\}", static match =>
                GrammarResolverSimple.ResolveFunction("replace", match.Groups[1].Value, match.Value));
            // Other grammar, including nested functions, still needs the original template and the game's parser.
            if (words.Contains('{')) return text.Formatted(cells);
            return words;
        }

        /// <summary>
        /// The part that writes our settings to file. Note that saving is by ref.
        /// </summary>
        public override void ExposeData()
        {
            // 0, not the 5 the field starts at. Every version of this mod has saved the chance this way, which leaves the
            // entry out at 0, so a settings file without it is one where the player chose 0%. With no settings file at
            // all, nothing is loaded and the chance stays 5%.
            Scribe_Values.Look(ref groupChance, "SRL_group_chance", defaultValue: 0);
            Scribe_Values.Look(ref groupOutcomes, "SRL_group_outcomes", GroupOutcomeMode.Everyone);
            Scribe_Values.Look(ref outdoorBeds, "SRL_outdoor_beds", OutdoorBedsMode.AnyDistance);
            Scribe_Values.Look(ref ideoligions, "SRL_ideoligions", IdeoligionMode.Ignore);
            Scribe_Values.Look(ref noPreceptPenalties, "SRL_no_precept_penalties", false);
            Scribe_Values.Look(ref diagnosticLogging, "SRL_diagnostic_logging", false);
            base.ExposeData();
        }
    }

    public class SRL_Mod : Mod
    {
        /// <summary>
        /// A reference to our settings.
        /// </summary>
        public SRL_Settings settings;

        /// <summary>The mod, once the game has created it; the diagnostic report reads its version from here.</summary>
        public static SRL_Mod Instance { get; private set; }

        /// <summary>
        /// A mandatory constructor which resolves the reference to our settings.
        /// </summary>
        /// <param name="content"></param>
        public SRL_Mod(ModContentPack content) : base(content)
        {
            Instance = this;
            this.settings = GetSettings<SRL_Settings>();
        }

        /// <summary>
        /// The (optional) GUI part to set your settings.
        /// </summary>
        /// <param name="inRect">A Unity Rect with the size of the settings window.</param>
        public override void DoSettingsWindowContents(Rect inRect)
        {
            settings.DoWindowContents(inRect);
        }

        /// <summary>
        /// The mod's name in the game's list of mod settings, and the title of its settings page. The file the settings are
        /// saved in is named after the mod's folder and this class, not after this.
        /// </summary>
        public override string SettingsCategory()
        {
            return "SRL_SettingsCategory".Translate();
        }
    }
}
