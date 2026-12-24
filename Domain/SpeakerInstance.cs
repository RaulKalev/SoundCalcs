using Newtonsoft.Json;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// A single speaker instance extracted from the Revit host model.
    /// Positions and orientations are in meters (converted from Revit feet).
    /// </summary>
    public class SpeakerInstance
    {
        public SpeakerInstance Clone() => (SpeakerInstance)MemberwiseClone();


        /// <summary>
        /// Revit ElementId as integer for round-tripping. Below zero: a suggested speaker (<see cref="IsSuggested"/>).
        /// </summary>
        public int ElementId { get; set; }

        /// <summary>The speaker comes from a suggested layout and is not in the Revit model.</summary>
        [JsonIgnore]
        public bool IsSuggested => ElementId < 0;

        /// <summary>
        /// Composite key: "FamilyName : TypeName"
        /// </summary>
        public string TypeKey { get; set; }

        /// <summary>
        /// Position in meters.
        /// </summary>
        public Vec3 Position { get; set; }

        /// <summary>
        /// Forward-facing direction (normalized). Defaults to -Z (downward).
        /// </summary>
        public Vec3 FacingDirection { get; set; } = new Vec3(0, 0, -1);

        /// <summary>
        /// Level name for display purposes.
        /// </summary>
        public string LevelName { get; set; } = "";

        /// <summary>
        /// Elevation of the assigned level in meters (e.g. Level 1 = 0, Level 2 = 3.5).
        /// </summary>
        public double LevelElevationM { get; set; }

        /// <summary>
        /// Speaker height above its assigned level in meters (Position.Z - LevelElevationM).
        /// </summary>
        public double ElevationFromLevelM { get; set; }

        /// <summary>
        /// A/B line designation read from the configured Revit parameter (e.g. "A", "B").
        /// Empty string when the parameter is not configured or not set on the element.
        /// </summary>
        public string AbLine { get; set; } = "";

        /// <summary>
        /// Horizontal angle of the family's own facing in Revit, degrees (0 = East, CCW).
        /// Null when the family faces straight up or down, or for speakers saved before this was recorded.
        /// </summary>
        public double? ModelAimDeg { get; set; }

        /// <summary>
        /// The user's aim correction from the plan viewer, degrees relative to <see cref="ModelAimDeg"/>.
        /// Null when the speaker keeps the family's facing. Relative, so it survives moving the speaker
        /// to another wall (the family turns, the correction turns with it).
        /// </summary>
        public double? AimOffsetDeg { get; set; }

        /// <summary>
        /// What the family says about the speaker, while it is being read; grouping moves it to
        /// <see cref="SpeakerTypeGroup.FamilyData"/>.
        /// </summary>
        public SpeakerFamilyData FamilyData { get; set; }

        public override string ToString() => $"{TypeKey} @ {Position} [Id={ElementId}]";
    }
}
