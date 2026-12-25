using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Reads speaker data out of text copied from a data sheet (PDF, web page or spreadsheet): the octave table in either
    /// direction and the usual lines about power, level, range and angles, in several languages. Only what the text says is taken.
    /// </summary>
    public static class SpeakerSheetText
    {
        enum Kind { Word, Number, Dash, Band }

        sealed class Token
        {
            public Kind Kind;
            public string Text;
            /// <summary>The number, or the centre frequency of a band.</summary>
            public double Value;
        }

        /// <summary>The octaves a sheet may list; the ones the calculation does not use (31.5, 63, 16k) are passed over.</summary>
        static readonly double[] Octaves = { 31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

        enum Row { Other, Level, Horizontal, Vertical, Angle }

        const string Num = @"\d+(?:[.,]\d+)?";

        /// <summary>What was found, or null when the text holds nothing about a speaker.</summary>
        public static SpeakerSheet Parse(string text)
        {
            string t = Clean(text);
            var s = new SpeakerSheet();
            ReadTables(Tokens(t), s);
            ReadLines(t, s);
            return IsEmpty(s) ? null : s;
        }

        /// <summary>"level in 7 bands, opening angles in 7 bands, power" for the message after pasting.</summary>
        public static string Summary(SpeakerSheet s)
        {
            var parts = new List<string>();
            string In(double?[] v) => v.Count(b => b != null) + " bands";
            if (s.HasOctaveLevels) parts.Add("levels in " + In(s.OctaveSplDb));
            if (s.HasCoverage) parts.Add("opening angles in " + In(s.HorizontalDeg ?? s.VerticalDeg));
            if (s.Sensitivity1kDb != null) parts.Add("sensitivity at 1 kHz");
            if (s.RatedPowerW != null || s.MaxPowerW != null || s.TapsW != null) parts.Add("power");
            if (s.LowHz != null) parts.Add("frequency range");
            if (s.Protection.Length > 0) parts.Add("IP class");
            return string.Join(", ", parts);
        }

        static bool IsEmpty(SpeakerSheet s) => Summary(s).Length == 0;

        // ------------------------------------------------------------------ text

        static string Clean(string text)
        {
            string t = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            t = Regex.Replace(t, "[\u00A0\u2000-\u200A\u202F\t]", " ");           // the spaces PDFs and spreadsheets use
            t = Regex.Replace(t, "[\u2010\u2011]", "-");
            return Regex.Replace(t, @"(?<![\d.,])(\d{1,2}) (000)(?= ?Hz)", "$1$2");       // "1 000 Hz"
        }

        static readonly Regex Piece = new Regex(
            @"(?<band>(?<![\w.,])(?:(?:31[.,]5|63|125|250|500|1000|2000|4000|8000|16000) ?Hz|(?:[1248]|16) ?k(?:Hz)?)(?![\w]))" +
            // A number with a unit of its own ("1 W", "4 m", "20 kHz") is no value of a table
            @"|(?<word>(?<![\w.,])" + Num + @" ?(?:W|m|V|A|Hz|kHz|ohms?|mm|cm|kg|g)(?![\w])\S*)" +
            @"|(?<number>(?<![\w.,])(?:[<>≥≤] ?)?" + Num + @")(?= |\n|$|[°º;|]|dB)" +
            @"|(?<dash>(?<!\S)[-–—](?!\S))" +
            @"|(?<word>[^\s]+)", RegexOptions.Compiled);

        static List<Token> Tokens(string t)
        {
            var tokens = new List<Token>();
            foreach (Match m in Piece.Matches(t))
            {
                if (m.Groups["band"].Success)
                    tokens.Add(new Token { Kind = Kind.Band, Text = m.Value, Value = Hz(m.Value) });
                else if (m.Groups["number"].Success)
                    tokens.Add(new Token { Kind = Kind.Number, Text = m.Value, Value = Value(m.Value.TrimStart('<', '>', '≥', '≤', ' ')) });
                else if (m.Groups["dash"].Success) tokens.Add(new Token { Kind = Kind.Dash, Text = m.Value });
                else if (Regex.IsMatch(m.Value, @"\w")) tokens.Add(new Token { Kind = Kind.Word, Text = m.Value });
            }
            NameBands(tokens);
            return tokens;
        }

        /// <summary>A header without units ("125 250 500 1000 …"): five or more octaves in a row are bands, not values.</summary>
        static void NameBands(List<Token> t)
        {
            for (int i = 0; i < t.Count; i++)
            {
                int n = 0;
                while (i + n < t.Count && t[i + n].Kind != Kind.Dash && t[i + n].Kind != Kind.Word && Octaves.Contains(t[i + n].Value)
                    && (n == 0 || t[i + n].Value > t[i + n - 1].Value)) n++;
                if (n >= 5) foreach (Token band in t.Skip(i).Take(n)) band.Kind = Kind.Band;
                i += Math.Max(0, n - 1);
            }
        }

        static double Hz(string text)
        {
            Match m = Regex.Match(text, @"^([\d.,]+) ?(k?)");
            return Value(m.Groups[1].Value) * (m.Groups[2].Length > 0 ? 1000 : 1);
        }

        static double Value(string s) => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ octave tables

        static void ReadTables(List<Token> t, SpeakerSheet s)
        {
            int i = 0;
            string before = "";
            while (i < t.Count)
            {
                if (t[i].Kind != Kind.Band) { before += " " + t[i].Text; i++; continue; }
                int n = 0;
                while (i + n < t.Count && t[i + n].Kind == Kind.Band && (n == 0 || t[i + n].Value > t[i + n - 1].Value)) n++;
                if (n >= 5) { i = ReadRows(t, i + n, t.Skip(i).Take(n).Select(b => b.Value).ToList(), before, s); before = ""; continue; }
                int end = ReadColumns(t, i, before, s);
                before = end > i ? "" : before + " " + t[i].Text;
                i = Math.Max(end, i + 1);
            }
        }

        /// <summary>The bands are the header: a label and a value per band in each row.</summary>
        static int ReadRows(List<Token> t, int i, List<double> bands, string before, SpeakerSheet s)
        {
            while (i < t.Count)
            {
                string label = "";
                int start = i;
                while (i < t.Count && t[i].Kind == Kind.Word) label += " " + t[i++].Text;
                var values = new List<double?>();
                while (i < t.Count && (t[i].Kind == Kind.Number || t[i].Kind == Kind.Dash))
                {
                    values.Add(t[i].Kind == Kind.Number ? t[i].Value : (double?)null);
                    i++;
                }
                // "SPL 1.1": one watt, one metre
                if (values.Count == bands.Count + 1 && values[0] <= 2) values.RemoveAt(0);
                if (values.Count != bands.Count) return Math.Max(start, i);
                Row row = RowOf(label);
                if (row == Row.Other && label.Trim().Length == 0) row = RowOf(before);
                Put(s, row, bands, values);
            }
            return i;
        }

        /// <summary>Each band starts a row: its level, its angles, or both.</summary>
        static int ReadColumns(List<Token> t, int i, string before, SpeakerSheet s)
        {
            var bands = new List<double>();
            var rows = new List<List<double?>>();
            int at = i;
            while (at < t.Count && t[at].Kind == Kind.Band && (bands.Count == 0 || t[at].Value > bands[bands.Count - 1]))
            {
                int k = at + 1;
                var values = new List<double?>();
                while (k < t.Count && (t[k].Kind == Kind.Number || t[k].Kind == Kind.Dash))
                {
                    values.Add(t[k].Kind == Kind.Number ? t[k].Value : (double?)null);
                    k++;
                }
                if (values.Count == 0) break;
                bands.Add(t[at].Value);
                rows.Add(values);
                at = k;
            }
            if (bands.Count < 4) return i;

            var found = rows.Select(r => r.Where(v => v != null).ToList()).ToList();
            bool level = RowOf(before) == Row.Level || Regex.IsMatch(before, LevelWords, Options);
            bool angle = Regex.IsMatch(before, AngleWords + "|" + HorizontalWords, Options);
            // No heading was copied: levels lie closely together, angles reach 180° and more
            if (!level && !angle)
            {
                angle = s.HasOctaveLevels || found.Any(r => r.Any(v => v > 130));
                level = !angle;
            }
            // The heading before the last table names its own columns; a heading for both means both are in it
            if (level && angle && found.Max(r => r.Count) < 2)
            {
                angle = found.Any(r => r.Any(v => v > 130));
                level = !angle;
            }
            int column = 0;
            List<double?> Column(int c) => rows.Select(r =>
            {
                List<double?> dense = r.Count(v => v != null) == r.Count ? r : r.Where(v => v != null).ToList();
                return c < dense.Count ? dense[c] : null;
            }).ToList();
            if (level) Put(s, Row.Level, bands, Column(column++));
            if (angle)
            {
                Put(s, Row.Horizontal, bands, Column(column++));
                if (found.Any(r => r.Count > column)) Put(s, Row.Vertical, bands, Column(column));
            }
            return at;
        }

        const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        const string LevelWords = @"\bSPL\b|sensitiv|sound pressure|\bNPA\b|schalldruck|tundlikkus|helir[õo]hk";
        const string AngleWords = @"angle|winkel|nurk|kulma|coverage|dispersion|opening";
        const string HorizontalWords = @"\bH\.|\bH angle|horiz|\bhor\b|vaaka";
        const string VerticalWords = @"\bV\.|\bV angle|vert|pysty";

        static Row RowOf(string label)
        {
            if (Regex.IsMatch(label, @"\bmax|enint|\btotal|gesamt", Options)) return Row.Other;
            // The last word that says something counts: a page title may stand before the first row
            var found = new List<Tuple<int, Row>>();
            void Look(string words, Row row) { foreach (Match m in Regex.Matches(label, words, Options)) found.Add(Tuple.Create(m.Index, row)); }
            Look(LevelWords, Row.Level);
            Look(HorizontalWords, Row.Horizontal);
            Look(VerticalWords, Row.Vertical);
            if (found.All(f => f.Item2 == Row.Level)) Look(AngleWords, Row.Angle);
            return found.Count == 0 ? Row.Other : found.OrderBy(f => f.Item1).Last().Item2;
        }

        static void Put(SpeakerSheet s, Row row, List<double> bands, List<double?> values)
        {
            bool level = row == Row.Level;
            double min = level ? 30 : 5, max = level ? 140 : 360;
            if (row == Row.Other || values.Count(v => v >= min && v <= max) < 3) return;
            var all = new double?[OctaveBands.Count];
            for (int i = 0; i < bands.Count; i++)
            {
                int k = Array.IndexOf(OctaveBands.CenterFrequencies, bands[i]);
                if (k >= 0 && values[i] >= min && values[i] <= max) all[k] = values[i];
            }
            // The first table wins: a sheet's later ones are at full power or for another model
            if (level) s.OctaveSplDb = s.OctaveSplDb ?? all;
            else if (row == Row.Vertical) s.VerticalDeg = s.VerticalDeg ?? all;
            else s.HorizontalDeg = s.HorizontalDeg ?? all;
        }

        // ------------------------------------------------------------------ single lines

        static void ReadLines(string text, SpeakerSheet s)
        {
            string t = Regex.Replace(text, @"\s+", " ");
            Match Find(string pattern) => Regex.Match(t, pattern, Options);
            double? One(Match m) => m.Success ? Value(m.Groups["v"].Value) : (double?)null;
            string list = Num + @"(?: ?W)?(?: ?/ ?" + Num + @"(?: ?W)?)*";

            s.MaxPowerW = One(Find(@"(?:max(?:imum|\.)? ?power|maximale? ?leistung|puissance maximale|maksimaalne v[õo]imsus|maks\.? v[õo]imsus)[^\d]{0,20}(?<v>" + Num + ") ?W"));
            double[] rated = List(Find(@"(?:rated power|nominal power|nennleistung|nennbelastbarkeit|puissance nominale|nimiv[õo]imsus|nimellisteho)[^\d]{0,20}(?<v>" + list + @") ?W\b"));
            double[] taps = List(Find(@"(?:power tapping|power taps?|transformer taps?|tappings?|leistungsanpassung|leistungsabgriff\w*|v[õo]imsusastmed)[^\d]{0,20}(?<v>" + list + @") ?W\b"));
            if (taps == null && rated != null && rated.Length > 1) taps = rated;
            s.RatedPowerW = rated?.Max() ?? taps?.Max();
            s.TapsW = taps != null && taps.Length > 1 ? taps : null;

            // "SPL at 6 W / 1 W (1 kHz, 1 m) 102 dB / 94 dB", else a sensitivity of its own
            Match both = Find(@"W ?/ ?1 ?W ?\( ?1 ?kHz ?, ?1 ?m ?\)[^\d]{0,6}" + Num + @" ?(?:dB)?(?: ?\(\w+\))? ?/ ?(?<v>" + Num + ") ?dB");
            s.Sensitivity1kDb = One(both) ?? One(Find(@"(?:sensitivity|tundlikkus|empfindlichkeit|kennschalldruck\w*|sensibilit[ée])[^.;]{0,50}?(?<![\d.,])(?<v>\d{2,3}(?:[.,]\d+)?) ?dB"));
            if (s.Sensitivity1kDb < 50 || s.Sensitivity1kDb > 130) s.Sensitivity1kDb = null;

            foreach (Match m in Regex.Matches(t, "(?<a>" + Num + @") ?(?<ka>k?)(?:Hz)? ?(?:-|–|to|bis|à|kuni|\.\.\.?|…) ?(?<b>" + Num + @") ?(?<kb>k?)Hz", Options))
            {
                double low = Value(m.Groups["a"].Value) * (m.Groups["ka"].Length > 0 ? 1000 : 1);
                double high = Value(m.Groups["b"].Value) * (m.Groups["kb"].Length > 0 ? 1000 : 1);
                if (low < 20 || low > 1000 || high < 2000 || high > 40000) continue;
                s.LowHz = low;
                s.HighHz = high;
                break;
            }

            s.Protection = ProtectionClass.CodeOf(t);

            // Without a table, the usual two angles at 1 and 4 kHz
            if (!s.HasCoverage)
            {
                Match m = Find(@"1 ?kHz ?/ ?4 ?kHz ?(?:\(-? ?6 ?dB\))?[^\d]{0,14}(?<a>\d{1,3}) ?[°º] ?/ ?(?<b>\d{1,3}) ?[°º]");
                if (m.Success)
                {
                    s.HorizontalDeg = new double?[OctaveBands.Count];
                    s.HorizontalDeg[3] = Value(m.Groups["a"].Value);
                    s.HorizontalDeg[5] = Value(m.Groups["b"].Value);
                }
            }
        }

        static double[] List(Match m)
        {
            if (!m.Success) return null;
            double[] v = Regex.Matches(m.Groups["v"].Value, Num).Cast<Match>().Select(x => Value(x.Value)).Where(x => x > 0).Distinct().OrderByDescending(x => x).ToArray();
            return v.Length > 0 ? v : null;
        }
    }
}
