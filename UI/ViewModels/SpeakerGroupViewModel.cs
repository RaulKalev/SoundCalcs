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

        private bool _namesFamily;

        /// <summary>Whether the table names the family too: another type in it has the same name.</summary>
        public bool NamesFamily
        {
            get => _namesFamily;
            set { if (_namesFamily == value) return; _namesFamily = value; OnPropertyChanged(nameof(RowName)); }
        }

        /// <summary>The type's name in the table.</summary>
        public string RowName => NamesFamily ? DisplayName : TypeName;

        /// <summary>Family and type.</summary>
        public string DisplayName => $"{FamilyName} : {TypeName}";

        public bool HasDirectivityFile => DirectivityFilePath.Length > 0;

        public string DirectivityFileText => HasDirectivityFile ? DirectivityFilePath : "None: the coverage angles are used";

        private void DirectivityChanged()
        {
            OnPropertyChanged(nameof(DirectivityFilePath));
            OnPropertyChanged(nameof(HasDirectivityFile));
            OnPropertyChanged(nameof(DirectivityFileText));
        }

        /// <summary>Placeholder of empty coverage fields: the full angle the cone model uses.</summary>
        public string ConeFullAngleText => System.Math.Min(360, 2 * _group.Mapping.ConeHalfAngleDeg).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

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

        /// <summary>What the Revit family says: "From the family: Bosch LB1-UM06E-1, 6 W". Empty when it says nothing.</summary>
        public string FamilyDataText =>
            string.IsNullOrEmpty(_group.FamilyData?.Summary) ? "" : "From the family: " + _group.FamilyData.Summary;

        /// <summary>Whether a speaker was chosen or its values typed. Without either the calculation takes a general speaker.</summary>
        public bool HasData => _group.Mapping.HasData;

        private bool HasProduct => !string.IsNullOrEmpty(_group.Mapping.Product);

        /// <summary>Where the type's data are from, for the table: the library speaker, the user, or nowhere yet.</summary>
        public string DataText => !HasData ? "Not chosen yet" : HasProduct ? _group.Mapping.Product : "Own values";

        /// <summary>The same as the card's first line, which asks when there is no answer yet.</summary>
        public string DataTitle => HasData ? DataText : "Which speaker is it?";

        /// <summary>What that means for the calculation, or where the library speaker's data are from.</summary>
        public string DataHint
        {
            get
            {
                if (!HasData) return $"Until you choose one, it is counted as a general {Text(OnAxisSplDb)} dB speaker";
                if (!HasProduct) return "Typed below, or read from the family";
                return SpeakerLibrary.HasProductData(_group.Mapping) ? _group.Mapping.ProductSource ?? "" : "From the library, with values changed below";
            }
        }

        public string ChooseText => HasData ? "Change…" : "Choose…";

        /// <summary>The level at 1 m, for the table.</summary>
        public string LevelAt1mText => OnAxisSplDb.ToString("0.#", CultureInfo.InvariantCulture) + " dB";

        /// <summary>Family and level, under the type's name.</summary>
        public string FamilyText => string.IsNullOrEmpty(LevelName) ? FamilyName : $"{FamilyName}, {LevelName}";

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

        /// <summary>What the power does to the level: nothing until the sensitivity is known too.</summary>
        public string PowerHint
        {
            get
            {
                SpeakerProfileMapping m = _group.Mapping;
                if (m.LevelIsCalculated) return $"The tap on the transformer. Gives {Text(m.OnAxisSplDb)} dB at 1 m";
                if (m.SensitivityDb != null) return $"The tap on the transformer. Until it is known, the speaker counts as {Text(m.OnAxisSplDb)} dB";
                return HasData ? "The tap on the transformer. It counts once the sensitivity is known" : "The tap on the transformer. It counts once a speaker is chosen";
            }
        }

        /// <summary>The level at 1 m as text; typing one replaces the calculated one.</summary>
        public string OnAxisText
        {
            get => Text(OnAxisSplDb);
            set => OnAxisSplDb = Optional(value, 20, 160, "dB") ?? throw new ArgumentException("Enter a number.");
        }

        /// <summary>The cone's half-angle as text.</summary>
        public string ConeText
        {
            get => Text(ConeHalfAngleDeg);
            set => ConeHalfAngleDeg = Optional(value, 5, 180, "°") ?? throw new ArgumentException("Enter a number.");
        }

        /// <summary>How the level at 1 m came about, or what is missing to calculate it.</summary>
        public string LevelText
        {
            get
            {
                SpeakerProfileMapping m = _group.Mapping;
                if (m.LevelIsCalculated)
                    return $"The level at 1 m is {Text(m.SensitivityDb)} dB at {Text(m.TapPowerW)} W. Typing one instead replaces the sensitivity.";
                if (m.SensitivityDb != null) return $"Enter the power above too. Until then the level at 1 m stays {Text(m.OnAxisSplDb)} dB.";
                if (m.TapPowerW != null) return "Enter the sensitivity to calculate the level at 1 m from the power, or type that level.";
                return "Enter the sensitivity and the power above to calculate the level at 1 m, or type that level.";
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
            LevelTextsChanged();
        }

        private void LevelTextsChanged()
        {
            foreach (string name in new[] { nameof(OnAxisSplDb), nameof(OnAxisText), nameof(LevelAt1mText), nameof(LevelText) }) OnPropertyChanged(name);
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
                    MountingChanged();
                }
            }
        }

        public bool IsGllFile => ProfileSource == ProfileSourceType.GllFile;

        // How it is mounted, as three buttons of which one is on (none for an old type that names a GLL file)
        public bool IsAllDirections { get => ProfileSource == ProfileSourceType.SimpleOmni; set { if (value) ProfileSource = ProfileSourceType.SimpleOmni; } }
        public bool IsCeilingMounted { get => ProfileSource == ProfileSourceType.SimpleConical; set { if (value) ProfileSource = ProfileSourceType.SimpleConical; } }
        public bool IsWallMounted { get => ProfileSource == ProfileSourceType.WallMounted; set { if (value) ProfileSource = ProfileSourceType.WallMounted; } }

        private void MountingChanged()
        {
            OnPropertyChanged(nameof(IsAllDirections));
            OnPropertyChanged(nameof(IsCeilingMounted));
            OnPropertyChanged(nameof(IsWallMounted));
        }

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
                OnPropertyChanged(nameof(ConeText));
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
            foreach (string name in new[] { nameof(Count), nameof(SampleElementId), nameof(LevelName), nameof(FamilyText), nameof(FamilyDataText), nameof(Instances) })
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
            MountingChanged();
            OnPropertyChanged(nameof(SensitivityText));
            OnPropertyChanged(nameof(TapPowerText));
            LevelTextsChanged();
            OnPropertyChanged(nameof(TiltText));
            OnPropertyChanged(nameof(ConeHalfAngleDeg));
            OnPropertyChanged(nameof(ConeText));
            OnPropertyChanged(nameof(OffAxisAttenuationDb));
            OnPropertyChanged(nameof(ResponsePreset));
            OnPropertyChanged(nameof(ResponseText));
            OnPropertyChanged(nameof(CoverageText));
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
            foreach (string text in new[] { nameof(DataText), nameof(DataTitle), nameof(DataHint), nameof(PowerHint) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(text));
            if (HasData != _hadData)
            {
                _hadData = HasData;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasData)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChooseText)));
            }
        }
    }
}
