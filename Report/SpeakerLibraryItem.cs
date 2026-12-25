using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SoundCalcs.Domain;

namespace SoundCalcs.Report
{
    /// <summary>A row of octave band values as the library shows them.</summary>
    public class SpeakerBandRow
    {
        public string Name { get; set; }
        /// <summary>Seven texts, 125 Hz … 8 kHz; "–" where the sheet gives nothing.</summary>
        public string[] Values { get; set; }
    }

    /// <summary>A library speaker as the list and the data sheet card show it.</summary>
    public class SpeakerLibraryItem
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public SpeakerLibraryEntry Entry { get; }
        readonly SpeakerSheet _sheet;
        readonly string _words, _letters;

        /// <param name="translate">Gives the window's words for the English ones, so that both are found; null = English only.</param>
        public SpeakerLibraryItem(SpeakerLibraryEntry entry, Func<string, string> translate = null)
        {
            Entry = entry;
            _sheet = entry.SheetOrData;
            var what = new[] { _sheet.Description, KindText, MountingText };
            IEnumerable<string> said = translate == null ? what : what.Concat(what.Select(translate));
            _words = string.Join(" ", entry.Name, entry.Manufacturer, entry.Model, string.Join(" ", entry.Codes ?? new string[0]), string.Join(" ", said), _sheet.Protection, En54 ? VoiceAlarm : "").ToLowerInvariant();
            _letters = Letters(_words);
        }

        public string Name => Entry.Name;
        public string Manufacturer => Entry.Manufacturer ?? "";
        /// <summary>What the speaker is. A number stays on one line with its unit.</summary>
        public string Description => Regex.Replace(_sheet.Description ?? "", @"(?<=\d) (?=(W|Ω|inch)\b)", "\u00a0");
        public bool IsOwn => !Entry.IsBuiltIn;

        const string VoiceAlarm = "EN 54-24";
        /// <summary>The sheet says that the speaker is certified for voice alarm systems. False when it does not say it.</summary>
        public bool En54 => _sheet.En54;
        /// <summary>For the list, beside the name: "EN 54-24"; "EN 54-24*" when it holds only with what the data sheet card names; else "".</summary>
        public string En54Text => En54 ? VoiceAlarm.Replace(' ', '\u00a0') + (string.IsNullOrEmpty(_sheet.En54OnlyWith) ? "" : "*") : "";

        // ------------------------------------------------------------------ list columns

        /// <summary>dB, 1 W, 1 m, at 1 kHz: the number people know a speaker by.</summary>
        public double? LevelAt1k => _sheet.Sensitivity1kDb ?? (_sheet.HasOctaveLevels ? _sheet.OctaveSplDb[3] : null);
        /// <summary>For the list: at 1 kHz, or over the whole range when the sheet gives only that.</summary>
        public double? Level => LevelAt1k ?? _sheet.BroadbandDb;
        public double? PowerW => _sheet.RatedPowerW;

        /// <summary>
        /// Opening angles at 1 and 4 kHz: "160° / 50°", with two planes "210×80° / 94×22°" (horizontal × vertical). Once when
        /// both are the same, as they are for a sheet that gives one angle for all.
        /// </summary>
        public string AnglesText
        {
            get
            {
                if (HasDirectivityFile) return "CSV file";
                if (!_sheet.HasCoverage) return Entry.Data.ProfileSource == ProfileSourceType.SimpleOmni ? "" : N(2 * Entry.Data.ConeHalfAngleDeg) + "° cone";
                double[] h = Entry.Data.CoverageAngleByBandDeg, v = Entry.Data.HasTwoPlanes ? Entry.Data.VerticalAngleByBandDeg : null;
                string At(int k) => N(h[k]) + (v == null ? "" : "×" + N(v[k])) + "°";
                return h == null ? "" : At(3) == At(5) ? At(3) : $"{At(3)} / {At(5)}";
            }
        }

        public string MountingText =>
            _sheet.Mounting == SpeakerMounting.Ceiling ? "Ceiling" : _sheet.Mounting == SpeakerMounting.Wall ? "Wall"
            : _sheet.Mounting == SpeakerMounting.CeilingOrWall ? "Ceiling, wall" : "";

        public SpeakerKind Kind => _sheet.Kind;
        public string KindText => NameOf(_sheet.Kind);

        /// <summary>What people call the kinds; "" for one that is not known.</summary>
        public static string NameOf(SpeakerKind kind) =>
            kind == SpeakerKind.Recessed ? "Recessed" : kind == SpeakerKind.SurfaceMounted ? "Surface-mounted" : kind == SpeakerKind.Pendant ? "Pendant"
            : kind == SpeakerKind.SoundProjector ? "Sound projector" : kind == SpeakerKind.Column ? "Column" : kind == SpeakerKind.Horn ? "Horn"
            : kind == SpeakerKind.PointSource ? "Point source" : kind == SpeakerKind.Garden ? "Garden" : "";

        /// <summary>"IP65"; "IP32*" when it holds only with an accessory, which the data sheet card names.</summary>
        public string ProtectionText => ProtectionClass.CodeOf(_sheet.Protection) + (ProtectionClass.IsConditional(_sheet.Protection) ? "*" : "");

        public string OriginText => IsOwn ? "Own" : "Data sheet";

        /// <summary>Whether the user chooses how it hangs; the others are made for one of the two.</summary>
        public bool HangsEitherWay => _sheet.Mounting == SpeakerMounting.CeilingOrWall || _sheet.Mounting == SpeakerMounting.Unknown;

        /// <summary>
        /// Whether all words of the search are in the name, the maker, the code or the description. Spaces and dashes in a
        /// code do not matter: "lbc 3086" finds LBC3086/41. The other choices narrow it down: a kind, and an IP class of which
        /// both numbers are reached, and a certificate to EN 54-24. A speaker whose sheet does not say it is left out by them.
        /// </summary>
        public bool Matches(string search, string manufacturer, SpeakerKind kind = SpeakerKind.Unknown, string protection = "", bool en54 = false)
        {
            if (en54 && !En54) return false;
            if (!string.IsNullOrEmpty(manufacturer) && !string.Equals(Manufacturer, manufacturer, StringComparison.OrdinalIgnoreCase)) return false;
            if (kind != SpeakerKind.Unknown && Kind != kind) return false;
            if (!string.IsNullOrEmpty(protection) && !ProtectionClass.IsAtLeast(_sheet.Protection, protection)) return false;
            string s = (search ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return true;
            return s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .All(w => _words.Contains(w) || Letters(w).Length > 0 && _letters.Contains(Letters(w)));
        }

        static string Letters(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray());

        // ------------------------------------------------------------------ data sheet

        public SpeakerPolar Polar() => SpeakerPolar.Of(Entry.Data);

        /// <summary>Octave levels and opening angles; empty when the speaker has neither.</summary>
        public List<SpeakerBandRow> Bands
        {
            get
            {
                var rows = new List<SpeakerBandRow>();
                void Add(string name, double?[] v)
                {
                    if (v != null && v.Any(x => x != null)) rows.Add(new SpeakerBandRow { Name = name, Values = v.Select(x => x == null ? "–" : N(x.Value)).ToArray() });
                }
                Add("dB", _sheet.OctaveSplDb);
                bool two = _sheet.VerticalDeg != null && _sheet.VerticalDeg.Any(x => x != null);
                Add(two ? "Horiz. °" : "Angle °", _sheet.HorizontalDeg);
                Add("Vert. °", _sheet.VerticalDeg);
                return rows;
            }
        }

        /// <summary>What the numbers in <see cref="Bands"/> are; "" when there are none.</summary>
        public string BandsText
        {
            get
            {
                bool levels = _sheet.HasOctaveLevels, angles = Bands.Any(r => r.Name != "dB");
                return string.Join(" ", new[] { levels ? "dB: 1 W in the octave band, 1 m." : "", angles ? "Angle: full opening angle to −6 dB." : "" }.Where(x => x.Length > 0));
            }
        }

        /// <summary>The other values, and which level the calculation uses.</summary>
        public List<KeyValuePair<string, string>> Values
        {
            get
            {
                var rows = new List<KeyValuePair<string, string>>();
                void Add(string key, string value) { if (!string.IsNullOrEmpty(value)) rows.Add(new KeyValuePair<string, string>(key, value)); }
                SpeakerProfileMapping d = Entry.Data;
                Add("Product code", Entry.Model);
                Add("Also", string.Join(", ", Entry.Codes ?? new string[0]));
                Add("Kind", KindText);
                Add("Made for", _sheet.Mounting == SpeakerMounting.Ceiling ? "Ceiling" : _sheet.Mounting == SpeakerMounting.Wall ? "Wall or bracket"
                    : _sheet.Mounting == SpeakerMounting.CeilingOrWall ? "Ceiling or wall" : "");
                Add("IP class", _sheet.Protection);
                Add(VoiceAlarm, !En54 ? "Not stated" : "Certified" + (string.IsNullOrEmpty(_sheet.En54Certificate) ? "" : $" ({_sheet.En54Certificate})")
                    + (string.IsNullOrEmpty(_sheet.En54OnlyWith) ? "" : ", only with " + _sheet.En54OnlyWith));
                Add("Power", _sheet.RatedPowerW == null ? "" : N(_sheet.RatedPowerW.Value) + " W" + (_sheet.MaxPowerW == null ? "" : $", at most {N(_sheet.MaxPowerW.Value)} W"));
                Add("Taps", _sheet.TapsW == null ? "" : SpeakerSheet.TapsText(_sheet.TapsW) + " W");
                Add("Frequency range", _sheet.LowHz == null || _sheet.HighHz == null ? "" : $"{Hz(_sheet.LowHz.Value)} to {Hz(_sheet.HighHz.Value)}");
                Add("Level at 1 kHz", LevelAt1k == null ? "" : $"{N(LevelAt1k.Value)} dB (1 W, 1 m)");
                Add("Level of noise", _sheet.BroadbandDb == null ? "" : $"{N(_sheet.BroadbandDb.Value)} dB (1 W, 1 m, over its whole range)");
                Add("Level calculated with", d.SensitivityDb == null ? $"{N(d.OnAxisSplDb)} dB at 1 m"
                    : $"{N(d.SensitivityDb.Value)} dB (1 W, 1 m)" + (_sheet.HasOctaveLevels ? ", the mean energy of the octave levels" : ""));
                if (d.LevelIsCalculated) Add($"At {N(d.TapPowerW.Value)} W", $"{N(d.OnAxisSplDb)} dB at 1 m");
                if (HasDirectivityFile) Add("Directivity file", Path.GetFileName(d.DirectivityFilePath));
                else if (d.ProfileSource != ProfileSourceType.SimpleOmni) Add(d.IsColumn ? "Outside the beam" : "Behind the speaker", $"{N(-d.OffAxisAttenuationDb)} dB quieter (assumed)");
                return rows;
            }
        }

        bool HasDirectivityFile => !string.IsNullOrEmpty(Entry.Data.DirectivityFilePath);

        /// <summary>Where the values are from; never empty.</summary>
        public string Source => !string.IsNullOrWhiteSpace(_sheet.Source) ? _sheet.Source : "Entered by hand, no source given";
        /// <summary>A web address that can be opened, or "".</summary>
        public string SourceUrl => WebAddress(_sheet.SourceUrl);

        internal static string WebAddress(string text) =>
            Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out Uri u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u.AbsoluteUri : "";

        /// <summary>What is wrong or assumed, one sentence a line; empty when nothing.</summary>
        public string Remarks
        {
            get
            {
                var said = _sheet.Assumptions(Entry.Data);
                if (HasDirectivityFile && !PolarTable.TryLoad(Entry.Data.DirectivityFilePath, out _, out string error))
                    said.Insert(0, $"The directivity file {Path.GetFileName(Entry.Data.DirectivityFilePath)} can't be used ({error}): the opening angles are used instead.");
                return string.Join("\n", said);
            }
        }

        static string N(double v) => v.ToString("0.##", Inv);
        static string Hz(double v) => v >= 1000 ? (v / 1000).ToString("0.##", Inv) + " kHz" : v.ToString("0", Inv) + " Hz";
    }
}
