using System.Collections.Generic;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Source description for the compute engine. Revit-free.
    /// </summary>
    public class ComputeSource
    {
        public Vec3 Position { get; set; }
        public Vec3 FacingDirection { get; set; }

        /// <summary>
        /// Profile type + parameters for directivity lookup.
        /// </summary>
        public SpeakerProfileMapping Profile { get; set; }

        /// <summary>The Revit element the source was read from (0 = unknown, e.g. harness scenes).</summary>
        public int ElementId { get; set; }

        /// <summary>"Family: Type" of the speaker, for reports. Empty when unknown.</summary>
        public string TypeName { get; set; } = "";
    }

    /// <summary>
    /// A wall segment for transmission-loss calculations.
    /// Defined as a 2D line segment (plan view) with its sound insulation.
    /// </summary>
    public class ComputeWall
    {
        public Vec2 Start { get; set; }
        public Vec2 End { get; set; }

        /// <summary>Single-number sound insulation (STC or Rw) in dB. 0 = no wall: it blocks nothing.</summary>
        public int StcRating { get; set; }

        /// <summary>
        /// Laboratory sound reduction index R per octave band, dB. Null (older job files) = the rating's contour,
        /// <see cref="WallInsulation.FromRating"/>.
        /// </summary>
        public double[] InsulationByBand { get; set; }

        /// <summary>Half the physical wall thickness in meters, for proximity blocking.</summary>
        public double HalfThicknessM { get; set; } = 0.10;

        /// <summary>
        /// Height of the wall above <see cref="BaseElevationM"/> in metres. 0 = full height
        /// (floor to ceiling). Partial-height walls (screens, low partitions) only block paths
        /// that pass below their top edge; sound diffracts over the top.
        /// </summary>
        public double HeightM { get; set; }

        /// <summary>Elevation of the wall's base (its floor level) in metres.</summary>
        public double BaseElevationM { get; set; }

        /// <summary>
        /// A face of a column or other small solid: blocks sound but is no mirror (a surface this small scatters
        /// speech wavelengths instead of reflecting them), so it makes no image sources.
        /// </summary>
        public bool IsObstacle { get; set; }

        /// <summary>
        /// Per-octave-band absorption coefficients for reflection calculations.
        /// Null = use global default (backward compatible).
        /// </summary>
        public double[] AbsorptionByBand { get; set; }
    }

    /// <summary>
    /// Environment settings for future use (background noise, humidity, etc.).
    /// </summary>
    public class EnvironmentSettings
    {
        /// <summary>
        /// Broadband background noise in dB SPL (kept for backward compatibility).
        /// </summary>
        public double BackgroundNoiseDb { get; set; } = 35.0;

        /// <summary>
        /// Air temperature in Celsius. Used for speed of sound: c = 331.3 + 0.606 × T.
        /// </summary>
        public double TemperatureC { get; set; } = 20.0;

        /// <summary>
        /// Relative humidity as a percentage (0–100). Used for ISO 9613-1 air absorption.
        /// At low humidity, high-frequency absorption is greater. Default 50 %.
        /// </summary>
        public double RelativeHumidityPct { get; set; } = 50.0;

        /// <summary>
        /// Per-octave-band RT60 reverberation time in seconds (7 elements, 125 Hz – 8 kHz).
        /// </summary>
        public double[] RT60ByBand { get; set; } = (double[])OctaveBands.DefaultRT60.Clone();

        /// <summary>
        /// Per-octave-band background noise level in dB SPL (7 elements, 125 Hz – 8 kHz).
        /// </summary>
        public double[] BackgroundNoiseByBand { get; set; } = (double[])OctaveBands.DefaultBackgroundNoise.Clone();

        /// <summary>
        /// Speech weighting type for STI calculation (Male or Female).
        /// </summary>
        public SpeechWeightType SpeechWeightType { get; set; } = SpeechWeightType.Male;

        /// <summary>
        /// When true (default), STI, C80 and D50 are computed for standard IEC speech
        /// (male or female spectrum, per <see cref="SpeechWeightType"/>) played through each
        /// speaker's frequency response at its rated level. When false, for the speaker's
        /// full-range program, like the SPL maps.
        /// </summary>
        public bool UseSpeechSpectrumForSti { get; set; } = true;

        /// <summary>
        /// Room-shape-aware reverberation (Full quality): box-shaped rooms use the shoebox
        /// image-source lattice instead of the diffuse-field (Barron) model. Default on.
        /// </summary>
        public bool UseRoomShapeModel { get; set; } = true;

        /// <summary>Floor finish, used for floor reflections.</summary>
        public WallAbsorptionPreset FloorSurface { get; set; } = SurfaceMaterialCatalog.DefaultFloor;

        /// <summary>Ceiling finish, used for ceiling reflections.</summary>
        public WallAbsorptionPreset CeilingSurface { get; set; } = SurfaceMaterialCatalog.DefaultCeiling;
    }

    /// <summary>
    /// Complete input for an acoustic computation job.
    /// All positions in meters. No Revit types.
    /// </summary>
    public class AcousticJobInput
    {
        public string JobId { get; set; } = "";

        /// <summary>The project (document path, else title) and area the job was built for; empty in older files.</summary>
        public string ProjectKey { get; set; } = "";
        public string ProjectName { get; set; } = "";
        public string AreaId { get; set; } = "";
        public string AreaName { get; set; } = "";

        /// <summary>
        /// The grid and room settings the job was built with (grid spacing, receiver height, occupants, ...), for
        /// reports. Null in older files.
        /// </summary>
        public AnalysisSettings Settings { get; set; }

        /// <summary>Which speaker line the run included (A/B filter).</summary>
        public SpeakerLineFilterType SpeakerLineFilter { get; set; } = SpeakerLineFilterType.Both;

        public List<ComputeSource> Sources { get; set; } = new List<ComputeSource>();
        public List<Polygon> Surfaces { get; set; } = new List<Polygon>();
        public List<ReceiverPoint> Receivers { get; set; } = new List<ReceiverPoint>();
        
        /// <summary>
        /// The room polygons used for this analysis. 
        /// Passed through to output for visualization purposes (creating analysis surfaces).
        /// </summary>
        public List<RoomPolygon> Rooms { get; set; } = new List<RoomPolygon>();

        /// <summary>
        /// Wall segments with their sound insulation for transmission-loss calculation.
        /// </summary>
        public List<ComputeWall> Walls { get; set; } = new List<ComputeWall>();

        public EnvironmentSettings Environment { get; set; } = new EnvironmentSettings();

        /// <summary>
        /// Calculation fidelity: Draft (fast) or Full (accurate).
        /// </summary>
        public CalculationQuality Quality { get; set; } = CalculationQuality.Full;
    }
}
