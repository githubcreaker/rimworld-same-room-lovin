using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace SameRoomLovin
{
    public static class SRL_LovePartnerRelationUtility
    {
        /// <summary>
        /// Love partners lying in a bed in the same room as <paramref name="pawn"/>, with their beds; null if there are
        /// none. The room, vanilla's lovin' chance, hospital beds, the Ideoligions setting and the "Prepare to remove this
        /// mod" setting decide who counts. Beds outdoors count only as far as the outdoor-bed setting allows, but a partner
        /// in <paramref name="pawn"/>'s own bed always does, as in vanilla. Whether each is free for lovin' now (on
        /// cooldown, already in lovin', ruled out by another mod, or reserved) isn't checked: the job giver checks that
        /// once it chooses a partner.
        /// </summary>
        public static Dictionary<Pawn, Building_Bed>? GetPartnersInMyRoom(Pawn pawn)
        {
            return FindPartnersInMyRoom(pawn, null, null);
        }

        /// <summary>
        /// <see cref="GetPartnersInMyRoom"/>, which for diagnostic logging also fills <paramref name="ruledOut"/>, when it isn't
        /// null, with the lovers passed over in the room's beds and why. When <paramref name="mtbHours"/> isn't null, it is
        /// filled with the mean time between lovin', in hours, for <paramref name="pawn"/> and each partner found, as worked
        /// out while checking them, so the caller needn't ask vanilla for it again.
        /// </summary>
        // Internal: other mods call GetPartnersInMyRoom. This was public with two parameters before v1.4.0, outside
        // SameRoomLovinAPI.
        internal static Dictionary<Pawn, Building_Bed>? FindPartnersInMyRoom(Pawn pawn, Dictionary<Pawn, string>? ruledOut, Dictionary<Pawn, float>? mtbHours)
        {
            Building_Bed? building_Bed = pawn.CurrentBed();
            if (building_Bed == null)
            {
                return null;
            }
            if (!LovePartnerRelationUtility.HasAnyLovePartner(pawn))
            {
                return null;
            }
            Room? room = building_Bed.GetRoom();
            if (room == null)
            {
                return null;
            }
            float outdoorRange = OutdoorRangeIn(room);
            IEnumerable<Building_Bed> RoomBeds;
            if (!IsOutdoors(room))
            {
                RoomBeds = room.ContainedBeds;
            }
            else
            {
                // When beds outdoors don't count, lovers sharing this pawn's bed still do: this mod's think-tree patch
                // replaces vanilla's lovin', so nothing else would give it to them. WhyBedRuledOut would rule the
                // other beds out anyway; this skips looking for them.
                RoomBeds = outdoorRange <= 0f ? new[] { building_Bed } : BedsInRoom(pawn.Map, room);
            }
            Dictionary<Pawn, Building_Bed> curOccupants = new Dictionary<Pawn, Building_Bed>();
            foreach (Building_Bed bed in RoomBeds)
            {
                string? bedRuledOut = WhyBedRuledOut(building_Bed, bed, outdoorRange);
                if (bedRuledOut != null)
                {
                    if (ruledOut != null)
                    {
                        SRL_Diagnostics.RuleOutBed(pawn, bed, ruledOut, bedRuledOut);
                    }
                    continue;
                }
                foreach (Pawn curOccupant in bed.CurOccupants)
                {
                    // Another mod's bed can list a pawn more than once, as a bunk bed with several sleeping slots on one
                    // cell might. A lover found already is skipped.
                    if (curOccupant == pawn || curOccupants.ContainsKey(curOccupant))
                    {
                        continue;
                    }
                    string? loverRuledOut = WhyLoverRuledOut(pawn, curOccupant, out float loverMtbHours);
                    // A bed lists whoever lies on its sleeping spots, so another mod's beds that overlap can each list a
                    // pawn lying where they meet. A lover counts from the bed the game says it lies in, the one its
                    // lovin' job uses.
                    if (loverRuledOut != NotALover)
                    {
                        Building_Bed? loverBed = curOccupant.CurrentBed();
                        if (loverBed != null && loverBed != bed)
                        {
                            continue;
                        }
                    }
                    loverRuledOut = loverRuledOut ?? SRL_Ideoligions.WhyRuledOut(pawn, building_Bed, curOccupant, bed, inGroup: false);
                    if (loverRuledOut == null)
                    {
                        curOccupants.Add(curOccupant, bed);
                        if (mtbHours != null)
                        {
                            mtbHours[curOccupant] = loverMtbHours;
                        }
                    }
                    else if (ruledOut != null && loverRuledOut != NotALover)
                    {
                        ruledOut[curOccupant] = loverRuledOut;
                    }
                }
            }
            if(curOccupants.Count == 0)
            {
                return null;
            }

            return curOccupants;
        }

        /// <summary>
        /// Why <paramref name="partner"/>, lying in <paramref name="partnerBed"/>, isn't a lover that
        /// <see cref="FindPartnersInMyRoom"/> would find for <paramref name="pawn"/>, lying in <paramref name="bed"/>, or
        /// null if it is: asked again when group lovin' starts, with the same rules (the bed, the lover, and their
        /// ideoligions). The details are worked out only for
        /// diagnostic logging.
        /// </summary>
        internal static string? WhyNotPartnerHere(Pawn pawn, Building_Bed bed, Pawn partner, Building_Bed partnerBed)
        {
            Room? room = bed.GetRoom();
            if (room == null || partnerBed.GetRoom() != room)
            {
                return "in a bed in another room";
            }
            return WhyBedRuledOut(bed, partnerBed, OutdoorRangeIn(room)) ?? WhyLoverRuledOut(pawn, partner, out _) ?? SRL_Ideoligions.WhyRuledOut(pawn, bed, partner, partnerBed, inGroup: false);
        }

        /// <summary>
        /// Why <paramref name="partner"/>, lying in <paramref name="partnerBed"/>, can't be in a group with
        /// <paramref name="member"/>, lying in <paramref name="memberBed"/>, or null if it can, under
        /// <paramref name="groupOutcomes"/>, the group-outcome setting the group goes by. Members who get the full outcome
        /// with each other (see <see cref="SRL_LovinUtility.GetsFullGroupOutcome"/>) have lovin' with each other, lovin'
        /// history events included, so their ideoligions must allow it as for the starter and each partner (see
        /// <see cref="SRL_Ideoligions.WhyRuledOut"/>). The details are worked out only for diagnostic logging.
        /// </summary>
        internal static string? WhyNotWithMember(Pawn partner, Building_Bed partnerBed, Pawn member, Building_Bed memberBed, GroupOutcomeMode groupOutcomes)
        {
            if (!SRL_LovinUtility.GetsFullGroupOutcome(partner, member, groupOutcomes))
            {
                return null;
            }
            string? why = SRL_Ideoligions.WhyRuledOut(partner, partnerBed, member, memberBed, inGroup: true);
            return why != null && SRL_Diagnostics.Enabled ? "with " + SRL_Diagnostics.Name(member) + " in the group, " + why : why;
        }

        /// <summary>
        /// The reason <see cref="WhyLoverRuledOut"/> gives for a pawn that isn't a love partner. The room search doesn't
        /// log it: most pawns in the room's beds aren't lovers.
        /// </summary>
        private const string NotALover = "not a lover";

        /// <summary>
        /// Why a lover lying in <paramref name="partnerBed"/> can't have lovin' with a pawn lying in <paramref name="bed"/>,
        /// both in a room where beds count as far apart as <paramref name="outdoorRange"/> (see <see cref="OutdoorRangeIn"/>),
        /// or null if the bed doesn't stop it.
        /// </summary>
        private static string? WhyBedRuledOut(Building_Bed bed, Building_Bed partnerBed, float outdoorRange)
        {
            string? removal = SRL_Removal.WhyRuledOut(bed, partnerBed);
            if (removal != null)
            {
                return removal;
            }
            // Patients in hospital beds are left alone, as vanilla does for the pawn starting lovin'.
            if (partnerBed.Medical)
            {
                return "in a hospital bed";
            }
            if (partnerBed == bed || float.IsPositiveInfinity(outdoorRange) || partnerBed.Position.InHorDistOf(bed.Position, outdoorRange))
            {
                return null;
            }
            if (!SRL_Diagnostics.Enabled)
            {
                return "in a bed outdoors, too far away";
            }
            if (outdoorRange <= 0f)
            {
                return "in another bed outdoors, and the outdoor-beds setting counts only lovers sharing a bed there";
            }
            // Two decimals, as a bed just past the limit is a fraction of a cell past it: 6.08 cells away, where 6 are allowed.
            return "in a bed outdoors " + partnerBed.Position.DistanceTo(bed.Position).ToString("0.##", CultureInfo.InvariantCulture) + " cells away; the outdoor-beds setting allows "
                + Mathf.RoundToInt(outdoorRange);
        }

        /// <summary>
        /// Why <paramref name="partner"/> can't have lovin' with <paramref name="pawn"/> now, wherever they lie, or null if it
        /// can: it must be a love partner, and vanilla must give the pair a chance of lovin'. <paramref name="mtbHours"/> is
        /// the mean time between lovin', in hours, for the two: finite when the partner can have lovin', else -1 when it isn't
        /// worked out, or what vanilla gave.
        /// </summary>
        private static string? WhyLoverRuledOut(Pawn pawn, Pawn partner, out float mtbHours)
        {
            mtbHours = -1f;
            if (!LovePartnerRelationUtility.LovePartnerRelationExists(pawn, partner))
            {
                return NotALover;
            }
            // GetLovinMtbHours is negative when vanilla would rule lovin' out for this pair:
            // either pawn starving, bleeding or in labor.
            mtbHours = LovePartnerRelationUtility.GetLovinMtbHours(pawn, partner);
            if (mtbHours <= 0f)
            {
                return SRL_Diagnostics.Enabled ? SRL_Diagnostics.WhyNoLovinChance(pawn, partner) : "no lovin' chance";
            }
            // An infinite interval is a chance of zero: vanilla never rolls lovin' for the pair, as for a lover 14 or
            // younger. The pawn's hourly roll averages the chances of the lovers found who can have lovin' now, so such
            // a lover would otherwise lower the pawn's chance, and group lovin' would take it in.
            if (!float.IsFinite(mtbHours))
            {
                return SRL_Diagnostics.Enabled ? SRL_Diagnostics.WhyZeroLovinChance(pawn, partner) : "no lovin' chance";
            }
            return null;
        }

        /// <summary>
        /// How far apart, in cells, two beds in <paramref name="room"/> may be and still count as the same room: no limit
        /// indoors; outdoors, what the outdoor-beds setting allows (see <see cref="SRL_Settings.OutdoorRange"/>).
        /// </summary>
        private static float OutdoorRangeIn(Room room)
        {
            return IsOutdoors(room) ? SRL_Settings.OutdoorRange(SRL_Settings.outdoorBeds) : float.PositiveInfinity;
        }

        /// <summary>
        /// Whether <paramref name="room"/> is outdoors: somewhere the game would give the "slept outside" mood thought,
        /// or an area open to the map edge. The game treats all of that ground as one room.
        /// </summary>
        public static bool IsOutdoors(Room room)
        {
            return room.PsychologicallyOutdoors || !room.ProperRoom;
        }

        /// <summary>
        /// The beds in <paramref name="room"/>, from the map's list of beds. For the outdoors this is far cheaper than
        /// <see cref="Room.ContainedBeds"/>, which goes through every thing on the outdoor ground.
        /// </summary>
        private static IEnumerable<Building_Bed> BedsInRoom(Map map, Room room)
        {
            List<Thing> beds = map.listerThings.ThingsInGroup(ThingRequestGroup.Bed);
            for (int i = 0; i < beds.Count; i++)
            {
                if (beds[i] is Building_Bed bed && bed.GetRoom() == room)
                {
                    yield return bed;
                }
            }
        }
    }
}
