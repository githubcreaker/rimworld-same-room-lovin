using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SameRoomLovin
{
    /// <summary>Names the selected pawn's current partners. Nothing is written to a job or its def.</summary>
    [StaticConstructorOnStartup]
    internal static class SRL_PartnerReport
    {
        internal static bool Active { get; }
        internal static bool Failed { get; }
        private static bool buildingReport;
        private static readonly List<Pawn> reportPartners = new List<Pawn>();

        static SRL_PartnerReport()
        {
            if (GenTypes.GetTypeInAnyAssembly("HarmonyLib.Harmony") == null) return;
            try
            {
                Patch();
                Active = true;
            }
            catch (Exception e)
            {
                Failed = true;
                Log.Warning("[Same Room Lovin'] Couldn't patch the inspection pane. Only this mod's jobs will name partners, without a tooltip. " + e);
            }
        }

        // Keep all references to Harmony here so the mod still loads without it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch()
        {
            var harmony = new HarmonyLib.Harmony("githubcreaker.SameRoomLovin");
            // Give other prefixes a chance to resize the pane before we measure it.
            harmony.Patch(typeof(InspectPaneFiller).GetMethod(nameof(InspectPaneFiller.DrawInspectString)),
                prefix: new HarmonyLib.HarmonyMethod(typeof(SRL_PartnerReport), nameof(BeforeDraw)) { priority = HarmonyLib.Priority.Last });
        }

        // A replacement pane may read the current job directly and never call DrawInspectString. The drivers
        // supply a complete report even then. Leave queued jobs and other pawns alone.
        internal static string ForDriver(JobDriver driver, string report)
        {
            Pawn pawn = driver.pawn;
            if (buildingReport || pawn?.jobs?.curDriver != driver || Find.UIRoot is not UIRoot_Play || Find.Selector.SingleSelectedThing != pawn) return report;
            return ForPawn(pawn, report.CapitalizeFirst().EndWithPeriod()).Text;
        }

        private static Display ForPawn(Pawn pawn, string original, float? width = null)
        {
            // Measuring the pane asks each tab whether it is visible. A tab that reads the job gets the
            // ordinary report, without starting another measurement or changing the list in use.
            buildingReport = true;
            try
            {
                float available = width ?? PaneWidth();
                SameRoomLovinAPI.AddCurrentLovinPartners(pawn, reportPartners);
                return ForPartners(pawn, original, available, reportPartners);
            }
            finally
            {
                reportPartners.Clear();
                buildingReport = false;
            }
        }

        private static float PaneWidth()
        {
            // The standard pane starts at 432 units, with 12 on each side and 16 for the scrollbar.
            const float fallback = 392f;
            try
            {
                if (MainButtonDefOf.Inspect?.TabWindow is not IInspectPane pane) return fallback;
                float width = InspectPaneUtility.PaneWidthFor(pane) - 40f;
                return width > 0f && float.IsFinite(width) ? width : fallback;
            }
            catch (Exception e)
            {
                Log.WarningOnce("[Same Room Lovin'] Couldn't measure the inspection pane. Using its standard width. " + e, 157863411);
                return fallback;
            }
        }

        // The game draws the whole inspection text as one label. Change only the job's own line, leaving any
        // replacement report from another mod alone. Here we also see vanilla's shared-bed job and the actual width.
        private static void BeforeDraw(ref string str, Rect rect, Vector2 ___inspectStringScrollPos)
        {
            if (buildingReport || Find.Selector.SingleSelectedThing is not Pawn pawn || !SameRoomLovinAPI.IsLovinJob(pawn.CurJobDef)
                || str.NullOrEmpty() || !PawnUtility.ShouldDisplayJobReport(pawn)
                || !string.IsNullOrEmpty(pawn.jobs.curDriver?.GetReportStringOverride())) return;

            float width = rect.width - 16f;
            bool measured = width > 0f && float.IsFinite(width);
            string original;
            if (pawn.CurJobDef == JobDefOf.Lovin)
            {
                original = JobDefOf.Lovin.reportString.CapitalizeFirst().EndWithPeriod();
                ForPawn(pawn, original, measured ? width : null);
                if (last.names == null) return;
            }
            else
            {
                // ForDriver ran as the game built this label.
                if (last.job != pawn.CurJob.loadID || last.names == null) return;
                original = last.display.Text;
            }

            // Pawn.GetInspectString can put a duty such as forming a caravan before the job. Measure the
            // whole line, but replace only the job. A later line can follow either LF or CRLF.
            if (original.NullOrEmpty() || !FindJob(str, original, out int start, out int lineStart)) return;
            int end = start + original.Length;
            string prefix = str[lineStart..start];
            if (!measured) width = last.width;
            Display display = last.display;
            if (width != last.width || prefix.Length != 0)
            {
                if (width != resized.width || prefix != resized.prefix)
                    resized = (width, prefix, Fit(last.original, last.names, width, prefix));
                display = resized.display;
            }

            if (display.Text != original) str = str[..start] + display.Text + str[end..];
            if (display.Tip == null || !measured || !Mouse.IsOver(rect)) return;
            Text.Font = GameFont.Small;

            // The scroll offset can belong to a previous selection. The game uses it only when the text scrolls.
            float top = rect.y;
            if (lineStart > 0)
            {
                int above = lineStart - 1;
                if (above > 0 && str[above] == '\n' && str[above - 1] == '\r') above--;
                top += Text.CalcHeight(str[..above], width) + Text.SpaceBetweenLines;
            }
            if (Text.CalcHeight(str, width) > rect.height) top -= ___inspectStringScrollPos.y;
            float height = Text.CalcHeight(prefix + display.Text, width) + Text.SpaceBetweenLines;
            TooltipHandler.TipRegion(new Rect(rect.x, top, width, height), display.Tip);
        }

        private static bool FindJob(string text, string report, out int start, out int lineStart)
        {
            lineStart = 0;
            for (start = text.IndexOf(report, StringComparison.Ordinal); start >= 0;
                 start = text.IndexOf(report, start + 1, StringComparison.Ordinal))
            {
                int end = start + report.Length;
                if (end < text.Length && text[end] != '\n' && text[end] != '\r') continue;
                lineStart = text.AsSpan(0, start).LastIndexOfAny('\r', '\n') + 1;
                if (start == lineStart || (start > lineStart + 2 && text[start - 2] == ':' && text[start - 1] == ' ')) return true;
            }
            return false;
        }

        // Reuse the last measurement across repaints. Never hold on to pawns or jobs.
        private readonly record struct Display(string Text, string? Tip);
        private static (int job, string language, string original, string[] names, float width, Display display) last;
        private static (float width, string prefix, Display display) resized;

        private static bool SameNames(List<Pawn> partners, string[] names)
        {
            if (partners.Count != names.Length) return false;
            for (int i = 0; i < names.Length; i++)
                if (partners[i].LabelShort != names[i]) return false;
            return true;
        }

        private static Display ForPartners(Pawn pawn, string original, float width, List<Pawn> partners)
        {
            if (partners.Count == 0)
            {
                last = default;
                return new Display(original, null);
            }
            string language = LanguageDatabase.activeLanguage.folderName;
            if (last.names != null && last.job == pawn.CurJob.loadID && last.language == language && last.original == original && last.width == width
                && SameNames(partners, last.names))
                return last.display;

            string[] names = new string[partners.Count];
            for (int i = 0; i < names.Length; i++) names[i] = partners[i].LabelShort;
            last = (pawn.CurJob.loadID, language, original, names, width, Fit(original, names, width));
            resized = default;
            return last.display;
        }

        private static Display Fit(string original, string[] names, float width, string prefix = "")
        {
            // Keep a job's own translated wording. Without a translation of the new keys use the game's own
            // report and punctuation that works in any language, so an existing translation stays in that language.
            // This mod's jobs don't show a vanilla text that names a target, so compare with what they show instead.
            string standard = SRL_LovinUtility.ReportString(SRL_LovinUtility.DefaultReport);
            bool translated = "SRL_LovinWith".CanTranslate() && original == standard.CapitalizeFirst().EndWithPeriod()
                && (LanguageDatabase.activeLanguage != LanguageDatabase.defaultLanguage || original == "Lovin'.");
            // Match Pawn.GetJobReport's capitalization before measuring and looking for the line in BeforeDraw.
            // The game adds its period even after a Chinese or Japanese full stop (U+3002), so remove both.
            string With(string list) => translated ? "SRL_LovinWith".Translate(list).Resolve().CapitalizeFirst().EndWithPeriod()
                : original.TrimEnd('.', '\u3002') + " (" + list + ").";

            GameFont font = Text.Font;
            bool wrap = Text.WordWrap;
            try
            {
                Text.Font = GameFont.Small;
                Text.WordWrap = true;
                float limit = Text.CalcHeight("A\nA", width);
                string all = names.ToCommaList(useAnd: true);
                string report = With(all);
                string? tooltip = null;
                if (Text.CalcHeight(prefix + report, width) > limit)
                {
                    tooltip = all;
                    // Measure the complete sentence, including the count, stopping at the first name that won't fit.
                    report = original;
                    for (int n = 0; n < names.Length; n++)
                    {
                        int remaining = names.Length - n;
                        string key = remaining == 1 ? "SRL_OneOther" : "SRL_Others";
                        string more = key.CanTranslate() ? key.Translate(remaining).Resolve() : "+" + remaining;
                        string candidate = With(names.Take(n).Append(more).ToCommaList(useAnd: true));
                        if (Text.CalcHeight(prefix + candidate, width) > limit) break;
                        report = candidate;
                    }
                }
                return new Display(report, tooltip);
            }
            finally
            {
                Text.WordWrap = wrap;
                Text.Font = font;
            }
        }
    }
}
