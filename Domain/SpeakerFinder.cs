using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Finding the speakers of an area without picking them: which families are speakers (the category also holds
    /// data sockets and access points), and which of them stand in the boundary on its level.
    /// </summary>
    public static class SpeakerFinder
    {
        static readonly string[] SpeakerWords = { "kolar", "ruupor", "valjuhaaldi", "speaker" };
        static readonly string[] SpeakerWholeWords = { "horn" };
        static readonly string[] OtherWords = { "regulaator", "voimendi", "volume control", "attenuator", "amplifier", "microphone", "mikrofon" };

        /// <summary>
        /// Whether a family type is a speaker: its IFC type is SPEAKER, its family or type name says so, or a
        /// speaker of the same family is already in the list (<paramref name="knownFamilies"/>).
        /// </summary>
        public static bool IsSpeaker(string familyName, string typeName, string ifcType, ICollection<string> knownFamilies)
        {
            if (knownFamilies != null && knownFamilies.Contains(familyName ?? "")) return true;
            if (string.Equals((ifcType ?? "").Trim(), "SPEAKER", StringComparison.OrdinalIgnoreCase)) return true;
            string name = SpeakerFamilyData.Simplify(familyName + " " + typeName);
            if (OtherWords.Any(name.Contains)) return false;
            return SpeakerWords.Any(name.Contains) || name.Split(' ').Any(SpeakerWholeWords.Contains);
        }

        /// <summary>
        /// The speakers inside the boundary (or on its edge, as wall speakers are) whose level is the boundary's floor.
        /// <paramref name="onOtherLevels"/> counts those inside in plan but on another floor. <paramref name="rooms"/>: the
        /// boundary's rooms, for those half a floor up on a level of their own.
        /// </summary>
        public static List<SpeakerInstance> InsideBoundary(IEnumerable<SpeakerInstance> speakers,
            IList<RoomPolygon> boundary, out int onOtherLevels, IList<RoomPolygon> rooms = null)
        {
            var inside = new List<SpeakerInstance>();
            onOtherLevels = 0;
            foreach (SpeakerInstance s in speakers)
            {
                var near = boundary.Where(b => RunPreflight.IsInsideOrNear(new[] { b }, s.Position)).ToList();
                if (near.Count == 0) continue;
                if (near.Any(b => Math.Abs(s.LevelElevationM - b.FloorElevationM) <= RunPreflight.LevelToleranceM) ||
                    RunPreflight.IsOnRaisedFloor(s, rooms)) inside.Add(s);
                else onOtherLevels++;
            }
            return inside;
        }
    }
}
