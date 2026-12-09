using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace SameRoomLovin
{
    public static class SRL_LovePartnerRelationUtility
    {
        /// <summary>
        /// Love partners lying in a bed in the same room as <paramref name="pawn"/> who could have lovin' with it now,
        /// with their beds; null if there are none. Beds outdoors count only as far as the outdoor-bed setting allows,
        /// but a partner in <paramref name="pawn"/>'s own bed always counts, as in vanilla.
        /// </summary>
        public static Dictionary<Pawn, Building_Bed> GetPartnersInMyRoom(Pawn pawn)
        {
            return FindPartnersInMyRoom(pawn, null, out _);
        }

        /// <summary>
        /// <see cref="GetPartnersInMyRoom"/>, which for diagnostic logging also fills <paramref name="ruledOut"/>, when it isn't
        /// null, with the lovers passed over in the room's beds and why. <paramref name="firstMtbHours"/> is the mean time
        /// between lovin', in hours, for <paramref name="pawn"/> and the first partner found (the dictionary's first
        /// entry), as worked out while checking them; -1 when there are none.
        /// </summary>
        // Internal: other mods call GetPartnersInMyRoom. This was public with two parameters before v1.4.0, outside
        // SameRoomLovinAPI.
        internal static Dictionary<Pawn, Building_Bed> FindPartnersInMyRoom(Pawn pawn, Dictionary<Pawn, string> ruledOut, out float firstMtbHours)
        {
            firstMtbHours = -1f;
            Building_Bed building_Bed = pawn.CurrentBed();
            if (building_Bed == null)
            {
                return null;
            }
            if (!LovePartnerRelationUtility.HasAnyLovePartner(pawn))
            {
                return null;
            }
            Room room = building_Bed.GetRoom();
            if (room == null)
            {
                return null;
            }
            IEnumerable<Building_Bed> RoomBeds;
            float outdoorRange = float.PositiveInfinity;
            if (IsOutdoors(room))
            {
                outdoorRange = SRL_Settings.OutdoorRange(SRL_Settings.outdoorBeds);
                // When beds outdoors don't count, lovers sharing this pawn's bed still do: this mod's think-tree patch
                // replaces vanilla's lovin', so nothing else would give it to them.
                RoomBeds = outdoorRange <= 0f ? new[] { building_Bed } : BedsInRoom(pawn.Map, room);
            }
            else
            {
                RoomBeds = room.ContainedBeds;
            }
            Dictionary<Pawn, Building_Bed> curOccupants = new Dictionary<Pawn, Building_Bed>();
            foreach (Building_Bed bed in RoomBeds)
            {
                // Patients in hospital beds are left alone, as vanilla does for the pawn starting lovin'.
                if (bed.Medical)
                {
                    if (ruledOut != null)
                    {
                        SRL_Diagnostics.RuleOutBed(pawn, bed, ruledOut, "in a hospital bed");
                    }
                    continue;
                }
                if (bed != building_Bed && !float.IsPositiveInfinity(outdoorRange) && !bed.Position.InHorDistOf(building_Bed.Position, outdoorRange))
                {
                    if (ruledOut != null)
                    {
                        SRL_Diagnostics.RuleOutBed(pawn, bed, ruledOut, "in a bed outdoors " + Mathf.RoundToInt(bed.Position.DistanceTo(building_Bed.Position))
                            + " cells away; the outdoor-beds setting allows " + Mathf.RoundToInt(outdoorRange));
                    }
                    continue;
                }
                foreach (Pawn curOccupant in bed.CurOccupants)
                {
                    if (curOccupant == pawn || !LovePartnerRelationUtility.LovePartnerRelationExists(pawn, curOccupant))
                    {
                        continue;
                    }
                    // GetLovinMtbHours is negative when vanilla would rule lovin' out for this pair:
                    // either pawn starving, bleeding or in labor.
                    float mtbHours = LovePartnerRelationUtility.GetLovinMtbHours(pawn, curOccupant);
                    if (mtbHours > 0f)
                    {
                        if (curOccupants.Count == 0)
                        {
                            firstMtbHours = mtbHours;
                        }
                        curOccupants.Add(curOccupant, bed);
                    }
                    else if (ruledOut != null)
                    {
                        ruledOut[curOccupant] = SRL_Diagnostics.WhyNoLovinChance(pawn, curOccupant);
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
