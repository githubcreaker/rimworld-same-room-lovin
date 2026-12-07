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

    public class SRL_Settings : ModSettings
    {
        /// <summary>
        /// The chance, in percent, that lovin' starts as a group.
        /// </summary>
        public static int groupChance = 5;

        public static GroupOutcomeMode groupOutcomes = GroupOutcomeMode.Everyone;

        public static OutdoorBedsMode outdoorBeds = OutdoorBedsMode.AnyDistance;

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

        public void DoWindowContents(Rect canvas)
        {
            Listing_Standard listingStandard = new Listing_Standard();
            listingStandard.Begin(canvas);
            listingStandard.Label("Group Lovin' Chance: " + groupChance + "%");
            groupChance = (int)listingStandard.Slider(groupChance, 0f, 100f);

            listingStandard.GapLine();
            listingStandard.Label("In group lovin', what members get from each other:");
            GroupOutcomeOption(listingStandard, GroupOutcomeMode.Everyone, "All participants receive everything",
                "Every member gets the lovin' mood thought, the lovin' history events, a pregnancy chance and a psychic bond chance with every other member, lover or not.");
            GroupOutcomeOption(listingStandard, GroupOutcomeMode.MoodThoughtsForAll, "Mood thoughts for all, the rest for lovers only",
                "Every member gets the lovin' mood thought with every other member. History events, pregnancy and psychic bonds happen only between lovers (lover, fiancé or spouse).");
            GroupOutcomeOption(listingStandard, GroupOutcomeMode.LoversOnly, "Only lovers receive anything",
                "Members get nothing from members who aren't their lover, fiancé or spouse. The pawn who started the group is always a lover of everyone in it.");

            listingStandard.GapLine();
            listingStandard.Label("Beds outdoors (single and group lovin'):");
            const string outdoorsExplained = "Outdoors means any bed where the game would give the \"slept outside\" mood thought, or any area open to the map edge. The game counts all of that ground as one room.";
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.AnyDistance, "Outdoors counts as its own room, regardless of distance",
                outdoorsExplained + " With this option, partners in beds anywhere outdoors on the map count as being in the same room.");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.WithinLongDistance, "Outdoors within a long distance (24 cells)",
                outdoorsExplained + " With this option, partners outdoors count when their beds are at most 24 cells apart.");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.WithinMediumDistance, "Outdoors within a medium distance (12 cells)",
                outdoorsExplained + " With this option, partners outdoors count when their beds are at most 12 cells apart.");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.WithinShortDistance, "Outdoors within a short distance (6 cells)",
                outdoorsExplained + " With this option, partners outdoors count when their beds are at most 6 cells apart.");
            OutdoorBedsOption(listingStandard, OutdoorBedsMode.EnclosedRoomsOnly, "Enclosed rooms only, outdoors does not count",
                outdoorsExplained + " With this option, partners in separate beds outdoors never count as being in the same room. Lovers sharing a bed outdoors can still have lovin'.");
            listingStandard.End();
        }

        private static void GroupOutcomeOption(Listing_Standard listing, GroupOutcomeMode mode, string label, string tooltip)
        {
            if (listing.RadioButton(label, groupOutcomes == mode, 12f, tooltip))
            {
                groupOutcomes = mode;
            }
        }

        private static void OutdoorBedsOption(Listing_Standard listing, OutdoorBedsMode mode, string label, string tooltip)
        {
            if (listing.RadioButton(label, outdoorBeds == mode, 12f, tooltip))
            {
                outdoorBeds = mode;
            }
        }

        /// <summary>
        /// The part that writes our settings to file. Note that saving is by ref.
        /// </summary>
        public override void ExposeData()
        {
            Scribe_Values.Look(ref groupChance, "SRL_group_chance");
            Scribe_Values.Look(ref groupOutcomes, "SRL_group_outcomes", GroupOutcomeMode.Everyone);
            Scribe_Values.Look(ref outdoorBeds, "SRL_outdoor_beds", OutdoorBedsMode.AnyDistance);
            base.ExposeData();
        }
    }

    public class SRL_Mod : Mod
    {
        /// <summary>
        /// A reference to our settings.
        /// </summary>
        public SRL_Settings settings;

        /// <summary>
        /// A mandatory constructor which resolves the reference to our settings.
        /// </summary>
        /// <param name="content"></param>
        public SRL_Mod(ModContentPack content) : base(content)
        {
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
        /// Override SettingsCategory to show up in the list of settings.
        /// Using .Translate() is optional, but does allow for localisation.
        /// </summary>
        /// <returns>The (translated) mod name.</returns>
        public override string SettingsCategory()
        {
            return "SameRoomLovin";//.Translate();
        }
    }
}