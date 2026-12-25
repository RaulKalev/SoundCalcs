using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>Seven octave band fields as typed, bound as <c>Levels[0]</c> … <c>Levels[6]</c>.</summary>
    public class DraftBands : INotifyPropertyChanged
    {
        private readonly string[] _text = Enumerable.Repeat("", OctaveBands.Count).ToArray();

        public string this[int band]
        {
            get => _text[band];
            set
            {
                if (_text[band] == (value ?? "")) return;
                _text[band] = value ?? "";
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            }
        }

        internal void Show(double?[] values)
        {
            for (int k = 0; k < _text.Length; k++) _text[k] = SpeakerDraft.Text(values != null && values.Length == _text.Length ? values[k] : null);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>
    /// A library speaker being entered or changed: the fields hold what was typed, <see cref="TryBuild"/> makes the speaker or
    /// says what is wrong. Nothing is stored before that.
    /// </summary>
    public class SpeakerDraft : INotifyPropertyChanged
    {
        private readonly SpeakerLibraryEntry _from;
        private readonly bool _hadNoLevel;
        private string _problem = "", _note = "";
        private bool _tried;

        /// <param name="from">The speaker to change or copy; null for a new one.</param>
        public SpeakerDraft(SpeakerLibraryEntry from)
        {
            _from = from ?? new SpeakerLibraryEntry();
            SpeakerSheet s = _from.SheetOrData;
            Name = _from.Name;
            Manufacturer = _from.Manufacturer;
            Model = _from.Model;
            DirectivityFilePath = _from.Data?.DirectivityFilePath ?? "";
            Mounting = s.Mounting;
            Kind = s.Kind;
            Source = s.Source ?? "";
            SourceUrl = s.SourceUrl ?? "";
            Description = s.Description ?? "";
            En54 = s.En54;
            En54Certificate = s.En54Certificate ?? "";
            En54OnlyWith = s.En54OnlyWith ?? "";
            Show(s);
            // One saved from a type whose level at 1 m was typed has no sensitivity to ask for
            _hadNoLevel = from != null && !s.HasOctaveLevels && s.LevelDb == null;
            Levels.PropertyChanged += (o, e) => Changed();
            Horizontal.PropertyChanged += (o, e) => Changed();
            Vertical.PropertyChanged += (o, e) => Changed();
        }

        /// <summary>The name the speaker had, so that saving under another name does not leave the old one behind; "" for a new one or a copy.</summary>
        public string OldName => _from.IsBuiltIn ? "" : _from.Name;

        // ------------------------------------------------------------------ fields

        private string _name = "", _manufacturer = "", _model = "", _description = "", _rated = "", _max = "", _taps = "", _low = "", _high = "",
            _at1k = "", _source = "", _sourceUrl = "", _file = "", _protection = "", _certificate = "", _onlyWith = "";
        private bool _en54;
        private SpeakerMounting _mounting;
        private SpeakerKind _kind;

        public string Name { get => _name; set => Set(ref _name, value, nameof(Name)); }
        public string Manufacturer { get => _manufacturer; set => Set(ref _manufacturer, value, nameof(Manufacturer)); }
        public string Model { get => _model; set => Set(ref _model, value, nameof(Model)); }
        public string Description { get => _description; set => Set(ref _description, value, nameof(Description)); }
        /// <summary>IP class: "IP65".</summary>
        public string Protection { get => _protection; set => Set(ref _protection, value, nameof(Protection)); }
        /// <summary>The sheet says that the speaker is certified to EN 54-24. Never ticked by a paste: sheets name the standard beside accessories too.</summary>
        public bool En54
        {
            get => _en54;
            set { if (_en54 == value) return; _en54 = value; OnPropertyChanged(nameof(En54)); Changed(); }
        }
        public string En54Certificate { get => _certificate; set => Set(ref _certificate, value, nameof(En54Certificate)); }
        /// <summary>What the certificate holds only with: "fire dome LBC3081/02".</summary>
        public string En54OnlyWith { get => _onlyWith; set => Set(ref _onlyWith, value, nameof(En54OnlyWith)); }
        public string RatedPower { get => _rated; set => Set(ref _rated, value, nameof(RatedPower)); }
        public string MaxPower { get => _max; set => Set(ref _max, value, nameof(MaxPower)); }
        /// <summary>"6 / 3 / 1.5".</summary>
        public string Taps { get => _taps; set => Set(ref _taps, value, nameof(Taps)); }
        public string LowHz { get => _low; set => Set(ref _low, value, nameof(LowHz)); }
        public string HighHz { get => _high; set => Set(ref _high, value, nameof(HighHz)); }
        public string LevelAt1k { get => _at1k; set => Set(ref _at1k, value, nameof(LevelAt1k)); }
        public string Source { get => _source; set => Set(ref _source, value, nameof(Source)); }
        public string SourceUrl { get => _sourceUrl; set => Set(ref _sourceUrl, value, nameof(SourceUrl)); }

        /// <summary>Polar table CSV; replaces the opening angles.</summary>
        public string DirectivityFilePath
        {
            get => _file;
            set
            {
                Set(ref _file, value, nameof(DirectivityFilePath));
                OnPropertyChanged(nameof(HasDirectivityFile));
                OnPropertyChanged(nameof(DirectivityFileText));
            }
        }
        public bool HasDirectivityFile => _file.Length > 0;
        public string DirectivityFileText => HasDirectivityFile ? Path.GetFileName(_file) : "None: the opening angles are used";

        public DraftBands Levels { get; } = new DraftBands();
        public DraftBands Horizontal { get; } = new DraftBands();
        public DraftBands Vertical { get; } = new DraftBands();

        public IReadOnlyList<KeyValuePair<SpeakerMounting, string>> Mountings => AllMountings;

        private static readonly KeyValuePair<SpeakerMounting, string>[] AllMountings =
        {
            new KeyValuePair<SpeakerMounting, string>(SpeakerMounting.Unknown, "Not known"),
            new KeyValuePair<SpeakerMounting, string>(SpeakerMounting.Ceiling, "Ceiling"),
            new KeyValuePair<SpeakerMounting, string>(SpeakerMounting.Wall, "Wall or bracket"),
            new KeyValuePair<SpeakerMounting, string>(SpeakerMounting.CeilingOrWall, "Ceiling or wall")
        };

        public SpeakerMounting Mounting
        {
            get => _mounting;
            set { if (_mounting == value) return; _mounting = value; OnPropertyChanged(nameof(Mounting)); Changed(); }
        }

        public IReadOnlyList<KeyValuePair<SpeakerKind, string>> Kinds => AllKinds;

        private static readonly KeyValuePair<SpeakerKind, string>[] AllKinds = ((SpeakerKind[])Enum.GetValues(typeof(SpeakerKind)))
            .Select(k => new KeyValuePair<SpeakerKind, string>(k, k == SpeakerKind.Unknown ? "Not known" : SpeakerLibraryItem.NameOf(k))).ToArray();

        public SpeakerKind Kind
        {
            get => _kind;
            set { if (_kind == value) return; _kind = value; OnPropertyChanged(nameof(Kind)); Changed(); }
        }

        /// <summary>What a paste filled in; empty before one.</summary>
        public string Note { get => _note; private set { _note = value; OnPropertyChanged(nameof(Note)); } }

        /// <summary>What keeps the speaker from being saved; shown from the first try on.</summary>
        public string Problem { get => _problem; private set { if (_problem == value) return; _problem = value; OnPropertyChanged(nameof(Problem)); } }

        // ------------------------------------------------------------------ paste

        /// <summary>Fills in what the text of a data sheet says and leaves the other fields as they are.</summary>
        public void Paste(string text)
        {
            SpeakerSheet s = SpeakerSheetText.Parse(text);
            if (s == null)
            {
                Note = string.IsNullOrWhiteSpace(text) ? "The clipboard holds no text. Copy the data sheet's text or table first."
                    : "Nothing was recognised in the copied text. Copy the table with the octave bands together with its headings, or type the values.";
                return;
            }
            Show(s);
            Note = $"Filled in: {SpeakerSheetText.Summary(s)}. Compare them with the sheet, then name it as the source.";
        }

        /// <summary>Puts the values of <paramref name="s"/> into the fields; what it does not have stays.</summary>
        private void Show(SpeakerSheet s)
        {
            if (s.RatedPowerW != null) RatedPower = Text(s.RatedPowerW);
            if (s.MaxPowerW != null) MaxPower = Text(s.MaxPowerW);
            if (s.TapsW != null) Taps = SpeakerSheet.TapsText(s.TapsW);
            if (s.LowHz != null) LowHz = Text(s.LowHz);
            if (s.HighHz != null) HighHz = Text(s.HighHz);
            if (s.Sensitivity1kDb != null) LevelAt1k = Text(s.Sensitivity1kDb);
            if (!string.IsNullOrEmpty(s.Protection)) Protection = s.Protection;
            if (s.HasOctaveLevels) Levels.Show(s.OctaveSplDb);
            if (!s.HasCoverage) return;
            Horizontal.Show(s.HorizontalDeg);
            Vertical.Show(s.VerticalDeg);
        }

        // ------------------------------------------------------------------ build

        /// <summary>The speaker as typed, or what is wrong with it.</summary>
        public bool TryBuild(out SpeakerLibraryEntry entry)
        {
            _tried = true;
            entry = null;
            try
            {
                entry = Build();
                Problem = "";
                return true;
            }
            catch (ArgumentException ex)
            {
                Problem = ex.Message;
                return false;
            }
        }

        private SpeakerLibraryEntry Build()
        {
            if (Name.Trim().Length == 0) throw new ArgumentException("Give the speaker a name.");
            SpeakerSheet old = _from.SheetOrData;
            var sheet = new SpeakerSheet
            {
                Description = Description.Trim(), Mounting = Mounting, Kind = Kind, Protection = Protection.Trim(), Source = Source.Trim(), SourceUrl = SourceUrl.Trim(),
                En54 = En54, En54Certificate = En54 ? En54Certificate.Trim() : "", En54OnlyWith = En54 ? En54OnlyWith.Trim() : "",
                RatedPowerW = Number(RatedPower, "Rated power", 0.05, 5000, "W"), MaxPowerW = Number(MaxPower, "Maximum power", 0.05, 10000, "W"),
                TapsW = TapsOf(Taps), LowHz = Number(LowHz, "Lowest frequency", 10, 20000, "Hz"), HighHz = Number(HighHz, "Highest frequency", 100, 40000, "Hz"),
                Sensitivity1kDb = Number(LevelAt1k, "Level at 1 kHz", 50, 130, "dB"),
                OctaveSplDb = Bands(Levels, "Level", 30, 140, "dB"),
                HorizontalDeg = Bands(Horizontal, "Horizontal angle", 5, 360, "°"), VerticalDeg = Bands(Vertical, "Vertical angle", 0, 360, "°")
            };
            // Not in the form: it stays with the level it was given beside
            if (!sheet.HasOctaveLevels && !old.HasOctaveLevels && sheet.Sensitivity1kDb == old.Sensitivity1kDb) sheet.BroadbandDb = old.BroadbandDb;
            if (!sheet.HasOctaveLevels && sheet.LevelDb == null && !_hadNoLevel)
                throw new ArgumentException("Enter the levels per octave band, or at least the level at 1 kHz.");
            // The upper bands carry speech; without them the speaker would be calculated as almost silent
            if (sheet.HasOctaveLevels && sheet.OctaveSplDb.Skip(2).Take(4).Any(l => l == null))
                throw new ArgumentException("Enter the levels from 500 Hz to 4 kHz, or leave all of them empty. A band without a level is calculated as silent.");
            if (sheet.Protection.Length > 0 && !ProtectionClass.IsValid(sheet.Protection))
                throw new ArgumentException("Write the IP class as the sheet does, such as IP65, or leave it empty.");
            if (sheet.LowHz >= sheet.HighHz) throw new ArgumentException("The lowest frequency must be below the highest.");
            if (HasDirectivityFile && DirectivityFilePath != (_from.Data?.DirectivityFilePath ?? "") && !PolarTable.TryLoad(DirectivityFilePath, out _, out string error))
                throw new ArgumentException($"{Path.GetFileName(DirectivityFilePath)} can't be used: {error}");

            SpeakerLibraryEntry built = _from.With(sheet);
            built.Name = Name.Trim();
            built.Manufacturer = Manufacturer.Trim();
            built.Model = Model.Trim();
            // Another product has its own codes
            if (built.Model != _from.Model || built.Manufacturer != _from.Manufacturer) built.Codes = null;
            built.Data.DirectivityFilePath = DirectivityFilePath;
            // Omni ignores the file
            if (HasDirectivityFile && built.Data.ProfileSource == ProfileSourceType.SimpleOmni) built.Data.ProfileSource = ProfileSourceType.SimpleConical;
            // Changed values are no longer the maker's; what was said about unchanged ones still holds
            if (SameValues(sheet, old)) sheet.Note = old.Note ?? "";
            else if (_from.Name.Length > 0 && sheet.Source.Length > 0 && sheet.Source == (old.Source ?? "").Trim())
                sheet.Source = SpeakerLibrary.OwnSource(sheet.Source);
            return built;
        }

        private static bool SameValues(SpeakerSheet a, SpeakerSheet b)
        {
            bool Same(double?[] x, double?[] y) => (x ?? new double?[OctaveBands.Count]).SequenceEqual(y ?? new double?[OctaveBands.Count]);
            return Same(a.OctaveSplDb, b.OctaveSplDb) && Same(a.HorizontalDeg, b.HorizontalDeg) && Same(a.VerticalDeg, b.VerticalDeg)
                && a.Sensitivity1kDb == b.Sensitivity1kDb && a.RatedPowerW == b.RatedPowerW && a.MaxPowerW == b.MaxPowerW
                && (a.TapsW ?? new double[0]).SequenceEqual(b.TapsW ?? new double[0]) && a.LowHz == b.LowHz && a.HighHz == b.HighHz;
        }

        private static double?[] Bands(DraftBands typed, string what, double min, double max, string unit)
        {
            var v = new double?[OctaveBands.Count];
            for (int k = 0; k < v.Length; k++) v[k] = Number(typed[k], $"{what} at {OctaveBands.Labels[k]} Hz", min, max, unit);
            return v.All(x => x == null) ? null : v;
        }

        private static double[] TapsOf(string text)
        {
            double[] taps = (text ?? "").Split(new[] { '/', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => !t.Equals("W", StringComparison.OrdinalIgnoreCase)).Select(t => Number(t, "Taps", 0.05, 5000, "W").Value)
                .Distinct().OrderByDescending(t => t).ToArray();
            return taps.Length == 0 ? null : taps;
        }

        /// <summary>Empty is null; a dash, as sheets print for "not given", too.</summary>
        private static double? Number(string text, string what, double min, double max, string unit)
        {
            string t = (text ?? "").Trim().Replace(',', '.');
            if (t.Length == 0 || t == "-" || t == "–") return null;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) throw new ArgumentException($"{what}: “{text.Trim()}” is not a number.");
            if (!(v >= min && v <= max)) throw new ArgumentException($"{what}: enter a value from {Text(min)} to {Text(max)} {unit}.");
            return v;
        }

        internal static string Text(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

        private void Set(ref string field, string value, string name)
        {
            if (field == (value ?? "")) return;
            field = value ?? "";
            OnPropertyChanged(name);
            Changed();
        }

        /// <summary>After a first try to save, the message follows what is typed.</summary>
        private void Changed() { if (_tried) TryBuild(out _); }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
