using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using SoundCalcs.Domain;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>
    /// ViewModel for a single speaker type group row in the Speakers tab.
    /// </summary>
    public class SpeakerGroupViewModel : INotifyPropertyChanged
    {
        private readonly SpeakerTypeGroup _group;
        private bool _hadData;

        public SpeakerGroupViewModel(SpeakerTypeGroup group)
        {
            _group = group;
            _hadData = HasData;
            AvailableProfiles = new List<ProfileSourceType>
                { ProfileSourceType.SimpleOmni, ProfileSourceType.SimpleConical, ProfileSourceType.WallMounted };
            if (group.Mapping.ProfileSource == ProfileSourceType.GllFile) AvailableProfiles.Add(ProfileSourceType.GllFile);
            Response = new BandFields(
                () => _group.Mapping.SpectrumShapeByBand ?? new double[OctaveBands.Count],
                v => { _group.Mapping.SpectrumShapeByBand = v; OnPropertyChanged(nameof(ResponsePreset)); OnPropertyChanged(nameof(ResponseText)); },
                -40, 20, "dB",
                () => new double[OctaveBands.Count]);
            Coverage = new BandFields(
                () => _group.Mapping.CoverageAngleByBandDeg,
                v => SetAngles(v, _group.Mapping.VerticalAngleByBandDeg),
                5, 360, "°",
                // First datasheet value entered: start every band from the cone's full angle.
                ConeAngles);
            Vertical = new BandFields(
                () => _group.Mapping.VerticalAngleByBandDeg,
                v => SetAngles(_group.Mapping.CoverageAngleByBandDeg ?? ConeAngles(), v),
                5, 360, "°",
                () => (double[])_group.Mapping.CoverageAngleByBandDeg?.Clone() ?? ConeAngles());
        }

        private double[] ConeAngles()
        {
            double full = System.Math.Min(360, 2 * _group.Mapping.ConeHalfAngleDeg);
            var v = new double[OctaveBands.Count];
            for (int i = 0; i < v.Length; i++) v[i] = full;
            return v;
        }

        /// <summary>New angles for the two planes; the off-axis level follows when they make the type a column.</summary>
        private void SetAngles(double[] horizontal, double[] vertical)
        {
            SpeakerProfileMapping m = _group.Mapping;
            bool wasColumn = m.IsColumn;
            m.CoverageAngleByBandDeg = horizontal;
            m.VerticalAngleByBandDeg = vertical;
            m.FitOffAxisToAngles(wasColumn);
            OnPropertyChanged(nameof(CoverageText));
            OnPropertyChanged(nameof(CoverageSummary));
            OnPropertyChanged(nameof(OffAxisAttenuationDb));
            Coverage.Refresh();
            Vertical.Refresh();
        }

        /// <summary>Per-band response in dB, one field per band (Speakers page detail card).</summary>
        public BandFields Response { get; }

        /// <summary>Per-band datasheet coverage angle, one field per band; empty = cone model.</summary>
        public BandFields Coverage { get; }

        /// <summary>The same in the vertical plane, when it differs (columns, line arrays); empty = as <see cref="Coverage"/>.</summary>
        public BandFields Vertical { get; }

        /// <summary>Header of the detail card.</summary>
        public string DisplayName => $"{FamilyName} : {TypeName}";

        /// <summary>Short description of the coverage model for the table.</summary>
        public string CoverageSummary => HasDirectivityFile ? "CSV file"
            : _group.Mapping.CoverageAngleByBandDeg != null
            ? "Datasheet"
            : $"Cone {_group.Mapping.ConeHalfAngleDeg:0.#}°";

        public bool HasDirectivityFile => DirectivityFilePath.Length > 0;

        public string DirectivityFileText => HasDirectivityFile ? DirectivityFilePath : "None: the coverage angles are used";

        private void DirectivityChanged()
        {
            OnPropertyChanged(nameof(DirectivityFilePath));
            OnPropertyChanged(nameof(HasDirectivityFile));
            OnPropertyChanged(nameof(DirectivityFileText));
            OnPropertyChanged(nameof(CoverageSummary));
        }

        /// <summary>Placeholder of empty coverage fields: the full angle the cone model uses.</summary>
        public string ConeFullAngleText => System.Math.Min(360, 2 * _group.Mapping.ConeHalfAngleDeg).ToString("0.#");

        /// <summary>Back to the cone model (clears the datasheet angles).</summary>
        public void ClearCoverage() => SetAngles(null, null);

        /// <summary>Back to one angle for both planes.</summary>
        public void ClearVertical() => SetAngles(_group.Mapping.CoverageAngleByBandDeg, null);

        public string TypeKey => _group.TypeKey;
        public string FamilyName => _group.FamilyName;
        public string TypeName => _group.TypeName;
        public int Count => _group.Count;

        /// <summary>The type's speakers. The plan is drawn again when they change.</summary>
        public IReadOnlyList<SpeakerInstance> Instances => _group.Instances;

        public int SampleElementId => _group.SampleElementId;

        public string LevelName
        {
            get
            {
                if (_group.Instances.Count == 0) return "";
                return _group.Instances[0].LevelName;
            }
        }

        // --- Level, tilt and family data ---

        /// <summary>Profiles to choose from. GLL files can't be read, so only a type that already has that profile lists it.</summary>
        public List<ProfileSourceType> AvailableProfiles { get; }

        /// <summary>What the Revit family says: "From the family: Bosch LB1-UM06E-1, 6 W". Empty when it says nothing.</summary>
        public string FamilyDataText =>
            string.IsNullOrEmpty(_group.FamilyData?.Summary) ? "" : "From the family: " + _group.FamilyData.Summary;

        /// <summary>The library speaker whose data the type has, or that it has none.</summary>
        public string ProductText
        {
            get
            {
                SpeakerProfileMapping m = _group.Mapping;
                if (string.IsNullOrEmpty(m.Product)) return m.IsDefault ? "None chosen: calculated as a general speaker" : "None chosen: the values below are your own";
                return SpeakerLibrary.HasProductData(m) ? m.Product : m.Product + ", values changed here";
            }
        }

        /// <summary>Whether a speaker was chosen or its values typed. Without either the calculation takes a general speaker.</summary>
        public bool HasData => !_group.Mapping.IsDefault;

        /// <summary>Where the library speaker's data are from; empty without one.</summary>
        public string ProductSourceText => string.IsNullOrEmpty(_group.Mapping.Product) ? "" : _group.Mapping.ProductSource ?? "";

        /// <summary>Datasheet sensitivity (dB, 1 W / 1 m); empty = the SPL column is typed.</summary>
        public string SensitivityText
        {
            get => Text(_group.Mapping.SensitivityDb);
            set { _group.Mapping.SensitivityDb = Optional(value, 50, 130, "dB"); LevelChanged(); }
        }

        /// <summary>Tap power in W; empty = unknown.</summary>
        public string TapPowerText
        {
            get => Text(_group.Mapping.TapPowerW);
            set { _group.Mapping.TapPowerW = Optional(value, 0.05, 5000, "W"); LevelChanged(); }
        }

        /// <summary>How the SPL column came about, or what is missing to calculate it.</summary>
        public string LevelText
        {
            get
            {
                SpeakerProfileMapping m = _group.Mapping;
                if (m.LevelIsCalculated)
                    return $"SPL at 1 m: {Text(m.OnAxisSplDb)} dB, from {Text(m.SensitivityDb)} dB at {Text(m.TapPowerW)} W.";
                if (m.SensitivityDb != null) return $"Enter the tap power too. Until then the SPL stays {Text(m.OnAxisSplDb)} dB.";
                if (m.TapPowerW != null) return $"Enter the sensitivity to calculate the SPL. Until then it stays {Text(m.OnAxisSplDb)} dB.";
                return "Enter both to calculate the SPL, or type it in the table.";
            }
        }

        /// <summary>Degrees the type's wall speakers tilt down (negative = up).</summary>
        public string TiltText
        {
            get => Text(_group.Mapping.TiltDownDeg);
            set
            {
                _group.Mapping.TiltDownDeg = Optional(value, -89, 89, "°") ?? 0;
                OnPropertyChanged(nameof(TiltText));
            }
        }

        private void LevelChanged()
        {
            _group.Mapping.UpdateLevel();
            OnPropertyChanged(nameof(SensitivityText));
            OnPropertyChanged(nameof(TapPowerText));
            OnPropertyChanged(nameof(OnAxisSplDb));
            OnPropertyChanged(nameof(LevelText));
        }

        private static string Text(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

        /// <summary>Empty = null; anything but a number in range throws, so the field shows why.</summary>
        private static double? Optional(string text, double min, double max, string unit)
        {
            string t = (text ?? "").Trim().Replace(',', '.');
            if (t.Length == 0) return null;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                throw new ArgumentException("Enter a number.");
            if (!(v >= min && v <= max))
                throw new ArgumentException($"Enter a value from {Text(min)} to {Text(max)} {unit}.");
            return v;
        }

        // --- Profile mapping ---

        public ProfileSourceType ProfileSource
        {
            get => _group.Mapping.ProfileSource;
            set
            {
                if (_group.Mapping.ProfileSource != value)
                {
                    _group.Mapping.ProfileSource = value;
                    OnPropertyChanged(nameof(ProfileSource));
                    OnPropertyChanged(nameof(IsGllFile));
                    OnPropertyChanged(nameof(IsSimpleConical));
                    OnPropertyChanged(nameof(IsWallMounted));
                }
            }
        }

        public bool IsGllFile => ProfileSource == ProfileSourceType.GllFile;
        public bool IsSimpleConical => ProfileSource == ProfileSourceType.SimpleConical;
        public bool IsWallMounted => ProfileSource == ProfileSourceType.WallMounted;

        public double OnAxisSplDb
        {
            get => _group.Mapping.OnAxisSplDb;
            set
            {
                if (value == _group.Mapping.OnAxisSplDb) return;
                _group.Mapping.OnAxisSplDb = value;
                // A typed level replaces the calculated one
                _group.Mapping.SensitivityDb = null;
                LevelChanged();
            }
        }

        // --- Frequency response (spectrum shape) ---
        public IEnumerable<string> AvailableResponsePresets => SpeakerResponsePresets.Names;

        /// <summary>Response preset name; choosing one fills <see cref="ResponseText"/>.</summary>
        public string ResponsePreset
        {
            get => SpeakerResponsePresets.NameFor(_group.Mapping.SpectrumShapeByBand);
            set
            {
                double[] values = SpeakerResponsePresets.Find(value);
                if (values == null) return; // "Custom": keep current values, edit the text
                _group.Mapping.SpectrumShapeByBand = values;
                OnPropertyChanged(nameof(ResponsePreset));
                OnPropertyChanged(nameof(ResponseText));
                Response.Refresh();
            }
        }

        /// <summary>Per-band response in dB, "125 250 500 1k 2k 4k 8k" separated by spaces.</summary>
        public string ResponseText
        {
            get => SpeakerResponsePresets.Format(_group.Mapping.SpectrumShapeByBand);
            set
            {
                if (!SpeakerResponsePresets.TryParse(value, out double[] values)) return; // ignore invalid input
                _group.Mapping.SpectrumShapeByBand = values;
                OnPropertyChanged(nameof(ResponseText));
                OnPropertyChanged(nameof(ResponsePreset));
            }
        }

        /// <summary>
        /// Datasheet −6 dB coverage angles (full, degrees) per band, "125 250 500 1k 2k 4k 8k".
        /// Empty = cone model from the Cone Angle column.
        /// </summary>
        public string CoverageText
        {
            get => _group.Mapping.CoverageAngleByBandDeg == null ? ""
                : SpeakerResponsePresets.Format(_group.Mapping.CoverageAngleByBandDeg);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) ClearCoverage();
                else if (SpeakerResponsePresets.TryParseBands(value, 5, 360, out double[] v)) SetAngles(v, _group.Mapping.VerticalAngleByBandDeg);
                // Anything else is ignored
            }
        }

        /// <summary>Polar table CSV replacing the cone model (conical / wall-mounted profiles).</summary>
        public string DirectivityFilePath
        {
            get => _group.Mapping.DirectivityFilePath ?? "";
            set
            {
                _group.Mapping.DirectivityFilePath = value?.Trim().Trim('"') ?? "";
                DirectivityChanged();
            }
        }

        public double ConeHalfAngleDeg
        {
            get => _group.Mapping.ConeHalfAngleDeg;
            set
            {
                _group.Mapping.ConeHalfAngleDeg = value;
                OnPropertyChanged(nameof(ConeHalfAngleDeg));
                OnPropertyChanged(nameof(CoverageSummary));
                OnPropertyChanged(nameof(ConeFullAngleText));
            }
        }

        public double OffAxisAttenuationDb
        {
            get => _group.Mapping.OffAxisAttenuationDb;
            set
            {
                _group.Mapping.OffAxisAttenuationDb = value;
                OnPropertyChanged(nameof(OffAxisAttenuationDb));
            }
        }

        /// <summary>
        /// Export mapping for persistence.
        /// </summary>
        public SpeakerProfileMapping GetMapping()
        {
            _group.Mapping.TypeKey = _group.TypeKey;
            return _group.Mapping;
        }

        /// <summary>
        /// Takes over the type's speakers and family data as they were read from the model again. The row stays, and so does a
        /// value being typed in it; its settings are replaced only when the family's data changed them.
        /// </summary>
        public void Update(SpeakerTypeGroup fresh)
        {
            _group.Instances = fresh.Instances;
            _group.FamilyData = fresh.FamilyData;
            if (!ReferenceEquals(fresh.Mapping, _group.Mapping)) ApplyMapping(fresh.Mapping);
            foreach (string name in new[] { nameof(Count), nameof(SampleElementId), nameof(LevelName), nameof(FamilyDataText), nameof(Instances) })
                OnPropertyChanged(name);
        }

        /// <summary>
        /// Apply a saved mapping.
        /// </summary>
        public void ApplyMapping(SpeakerProfileMapping mapping)
        {
            if (mapping == null) return;
            _group.Mapping = mapping;
            OnPropertyChanged(nameof(ProfileSource));
            OnPropertyChanged(nameof(IsGllFile));
            OnPropertyChanged(nameof(IsSimpleConical));
            OnPropertyChanged(nameof(OnAxisSplDb));
            OnPropertyChanged(nameof(SensitivityText));
            OnPropertyChanged(nameof(TapPowerText));
            OnPropertyChanged(nameof(LevelText));
            OnPropertyChanged(nameof(TiltText));
            OnPropertyChanged(nameof(ConeHalfAngleDeg));
            OnPropertyChanged(nameof(OffAxisAttenuationDb));
            OnPropertyChanged(nameof(IsWallMounted));
            OnPropertyChanged(nameof(ResponsePreset));
            OnPropertyChanged(nameof(ResponseText));
            OnPropertyChanged(nameof(CoverageText));
            OnPropertyChanged(nameof(CoverageSummary));
            OnPropertyChanged(nameof(ConeFullAngleText));
            DirectivityChanged();
            Response.Refresh();
            Coverage.Refresh();
            Vertical.Refresh();
        }

        /// <summary>
        /// Get the underlying domain group.
        /// </summary>
        public SpeakerTypeGroup GetGroup() => _group;

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            // Any value may make the data differ from the library speaker's
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProductText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProductSourceText)));
            if (HasData != _hadData)
            {
                _hadData = HasData;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasData)));
            }
        }
    }
}
