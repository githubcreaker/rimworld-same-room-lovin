using UnityEngine;
using Verse;

namespace SameRoomLovin
{

    public class SRL_Settings : ModSettings
    {
        /// <summary>
        /// The mod's only setting: the chance, in percent, that lovin' starts as a group.
        /// </summary>
        public static int groupChance = 5;

        public void DoWindowContents(Rect canvas)
        {
            Listing_Standard listingStandard = new Listing_Standard();
            listingStandard.Begin(canvas);
            listingStandard.Label("Group Lovin' Chance: " + groupChance + "%");
            groupChance = (int)listingStandard.Slider(groupChance, 0f, 100f);
            listingStandard.End();
        }

        /// <summary>
        /// The part that writes our settings to file. Note that saving is by ref.
        /// </summary>
        public override void ExposeData()
        {
            Scribe_Values.Look(ref groupChance, "SRL_group_chance");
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