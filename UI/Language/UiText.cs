using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace SoundCalcs.UI.Language
{
    /// <summary>The languages of the window. The report has its own (<see cref="Report.ReportLanguage"/>).</summary>
    public enum UiLanguage { English, Estonian }

    /// <summary>
    /// The window's texts in the chosen language (the same way as in LightCalcs). The code, the calculation and the stored data
    /// speak English; a text is translated only where the window shows it, so logs and files stay the same in every language. A text is found
    /// whole, by a pattern with {0} for what changes in it (<see cref="EstonianTexts"/>), or sentence by sentence; one that is not
    /// found is shown in English.
    /// </summary>
    public static class UiText
    {
        private const int CacheSize = 2000, DeepestPart = 6, Telling = 15;

        private static UiLanguage _language;
        private static readonly ConcurrentDictionary<string, string> Cache = new ConcurrentDictionary<string, string>();

        /// <summary>The window's language; set before a window is made.</summary>
        public static UiLanguage Language
        {
            get => _language;
            set { _language = value; Cache.Clear(); }
        }

        /// <summary>As stored in the user's preferences.</summary>
        public static string Code(UiLanguage language) => language == UiLanguage.Estonian ? "et" : "en";

        public static UiLanguage FromCode(string code) => string.Equals(code, "et", StringComparison.OrdinalIgnoreCase) ? UiLanguage.Estonian : UiLanguage.English;

        /// <summary>
        /// The language to begin with: the user's own choice, and before the first one Estonian on a computer that is set to Estonian
        /// (its formats or Windows itself), English on any other.
        /// </summary>
        public static UiLanguage Chosen(string code, params CultureInfo[] computer) =>
            !string.IsNullOrEmpty(code) ? FromCode(code)
            : computer.Any(c => c != null && c.TwoLetterISOLanguageName == "et") ? UiLanguage.Estonian : UiLanguage.English;

        /// <summary>The report's words in the window's language, for results the window shows with them.</summary>
        public static Report.ReportText ReportWords => new Report.ReportText(_language == UiLanguage.Estonian ? Report.ReportLanguage.Estonian : Report.ReportLanguage.English);

        /// <summary><paramref name="text"/> in the window's language.</summary>
        public static string T(string text)
        {
            return _language == UiLanguage.English ? text : Estonian(text);
        }

        /// <summary><paramref name="text"/> in Estonian whatever the window's language is: the report has its own.</summary>
        public static string Estonian(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            if (Cache.TryGetValue(text, out string known)) return known;
            bool keepsUnits = text.IndexOf(NoBreak) >= 0;            // "8 inch" on one line
            string found = Find(keepsUnits ? text.Replace(NoBreak, ' ') : text, 0) ?? text;
            if (keepsUnits) found = Unit.Replace(found, NoBreak.ToString());
            if (Cache.Count >= CacheSize) Cache.Clear();
            Cache[text] = found;
            return found;
        }

        /// <summary>A text with places for values, such as "Go to {0}"; the values are translated too, but not a name (:n).</summary>
        public static string T(string pattern, params object[] values)
        {
            string translation = T(pattern);
            return string.Format(CultureInfo.CurrentCulture, translation,
                values.Select((v, i) => v is string s && translation.IndexOf("{" + i.ToString(CultureInfo.InvariantCulture) + NameMark + "}", StringComparison.Ordinal) < 0 ? T(s) : v).ToArray());
        }

        // ------------------------------------------------------------------ finding

        /// <summary>
        /// Every text in Estonian: the window's, the built-in speakers' and, for what neither has, the report's own words
        /// (<see cref="Report.ReportText"/>), because the names of the requirements and quantities are written there.
        /// </summary>
        private static readonly Lazy<Dictionary<string, string>> Texts = new Lazy<Dictionary<string, string>>(() =>
        {
            var all = new Dictionary<string, string>(EstonianTexts.All);
            foreach (KeyValuePair<string, string> e in EstonianCatalogueTexts.All) all.Add(e.Key, e.Value);
            var english = new Report.ReportText(Report.ReportLanguage.English);
            var estonian = new Report.ReportText(Report.ReportLanguage.Estonian);
            foreach (FieldInfo f in typeof(Report.ReportText).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.FieldType == typeof(string)))
            {
                var key = (string)f.GetValue(english);
                if (key.IndexOf('{') < 0 && !all.ContainsKey(key)) all.Add(key, (string)f.GetValue(estonian));
            }
            return all;
        });

        private sealed class Pattern
        {
            public string Translation, Start, End, Longest;
            public int Letters;
            public bool OnlyInside, ManySentences;
            public Regex Regex;
            /// <summary>The places the translation leaves out: only a plural's ending may stand there.</summary>
            public List<string> LeftOut;
            /// <summary>The places between quotation marks, and those marked with :n, hold names the user gave, which are never translated.</summary>
            public HashSet<string> Names;
        }

        // So common that they are looked for only inside another text
        private static readonly HashSet<string> OnlyInside = new HashSet<string> { "{0} or {1}", "{0} and {1}" };

        // What is a word and not a unit or a quantity's sign
        private static readonly Regex Word = new Regex(@"(?<![^\W_])(?!(dBA|kHz|STI|SPL)(?![^\W_]))[^\W\d_]{3,}", RegexOptions.CultureInvariant);

        private const char NoBreak = '\u00a0';
        private static readonly Regex Unit = new Regex(@"(?<=\d) (?=(W|Ω|tolli)\b)", RegexOptions.CultureInvariant);

        private const string NameMark = ":n";
        private static readonly Regex Place = new Regex(@"\{(\d+)(" + NameMark + @")?\}", RegexOptions.CultureInvariant);

        // The most telling pattern first: "{0} speaker{1} placed" before "{0} speaker{1}"
        private static readonly Lazy<List<Pattern>> Patterns = new Lazy<List<Pattern>>(() =>
            Texts.Value.Where(e => Place.IsMatch(e.Key)).Select(e => Read(e.Key, e.Value)).OrderByDescending(p => p.Letters).ToList());

        private static IEnumerable<string> Places(string text) => Place.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value);

        // "s", " is", "s are": nothing the user would miss
        private static bool IsEnding(string value) => value.Length <= 6 && value.All(c => char.IsLetter(c) || c == ' ');

        private static Pattern Read(string key, string translation)
        {
            string[] fixedParts = Regex.Split(key, @"\{\d+\}");
            string regex = string.Concat(Regex.Split(key, @"(\{\d+\})").Select(p =>
                Place.Match(p) is Match m && m.Success ? $"(?<p{m.Groups[1].Value}>.*?)" : Regex.Escape(p)));
            return new Pattern
            {
                Translation = translation, Start = fixedParts.First(), End = fixedParts.Last(), Longest = fixedParts.OrderByDescending(p => p.Length).First(),
                Letters = fixedParts.Sum(p => p.Length), OnlyInside = OnlyInside.Contains(key), ManySentences = key.Contains(". "),
                Regex = new Regex("^" + regex + "$", RegexOptions.CultureInvariant | RegexOptions.Singleline),
                LeftOut = Places(key).Except(Places(translation)).ToList(),
                Names = new HashSet<string>(Regex.Matches(key, @"['“]\{(\d+)\}['”]").Cast<Match>().Concat(Place.Matches(translation).Cast<Match>().Where(m => m.Groups[2].Success)).Select(m => m.Groups[1].Value))
            };
        }

        // "25 Dec 18:37" and "25 Dec 2026 18:37", as the window writes the time of a calculation
        private static readonly string[] EnglishMonths = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" },
            Months = { "jaan", "veebr", "märts", "apr", "mai", "juuni", "juuli", "aug", "sept", "okt", "nov", "dets" };
        private static readonly Regex Day = new Regex(@"^(\d{1,2}) (" + string.Join("|", EnglishMonths) + @")((?: \d{4})?(?: \d{2}:\d{2})?)$", RegexOptions.CultureInvariant);

        /// <summary>The translation, or null when nothing of the text is known.</summary>
        private static string Find(string text, int depth)
        {
            string core = text.Trim();
            if (core.Length == 0 || depth > DeepestPart || !core.Any(char.IsLetter)) return null;
            string found = FindCore(core, depth);
            // The last part of a sentence: "at 1 m." is there as "at 1 m"
            if (found == null && core.EndsWith(".", StringComparison.Ordinal) && !core.EndsWith("..", StringComparison.Ordinal))
                found = Find(core.Substring(0, core.Length - 1), depth + 1) is string open ? open + "." : null;
            if (found == null) return null;
            int before = text.IndexOf(core, StringComparison.Ordinal);
            return text.Substring(0, before) + found + text.Substring(before + core.Length);
        }

        private static string FindCore(string text, int depth)
        {
            if (FindWhole(text) is string whole) return whole;
            Match share = Share.Match(text);
            // "Concrete or plaster 86 %": before the pattern "{0} or {1}", which would take the name apart
            if (share.Success && FindWhole(share.Groups[1].Value) is string name) return name + share.Groups[2].Value;
            if (Day.Match(text) is Match day && day.Success) return day.Groups[1].Value + ". " + Months[Array.IndexOf(EnglishMonths, day.Groups[2].Value)] + day.Groups[3].Value;
            if (text.IndexOf('\n') >= 0) return InParts(text, "\n", depth);
            return ByPattern(text, depth, true) ?? InSentences(text, depth) ?? InParts(text, " · ", depth, true) ?? ByPattern(text, depth, letters: Telling) ?? InParts(text, ", ", depth, true) ??
                ByPattern(text, depth) ?? InParts(text, ". ", depth) ?? InParts(text, "; ", depth) ?? InParts(text, " · ", depth) ?? InParts(text, ", ", depth) ??
                (share.Success && Find(share.Groups[1].Value, depth + 1) is string what ? what + share.Groups[2].Value : null);
        }

        private static string FindWhole(string text) =>
            Texts.Value.TryGetValue(text, out string whole) ? whole
            : char.IsLower(text[0]) && Texts.Value.TryGetValue(char.ToUpperInvariant(text[0]) + text.Substring(1), out whole) ? InSentence(whole) : null;

        // "glass" is in the table as "Glass", and so is "glass 25 %"
        private static string InSentence(string text) =>
            text.StartsWith("Revit", StringComparison.Ordinal) || text.Length > 1 && char.IsUpper(text[1]) ? text : char.ToLowerInvariant(text[0]) + text.Substring(1);

        private static readonly Regex Share = new Regex(@"^(\D+)( \(?\d+ %\)?)$", RegexOptions.CultureInvariant);

        /// <summary>
        /// A text of several sentences where each of them is known, alone or as a text of two or more. Looked for before the patterns of
        /// one sentence, whose places would take in the sentences that follow. Null when a sentence is not known.
        /// </summary>
        private static string InSentences(string text, int depth)
        {
            string[] parts = text.Split(new[] { ". " }, StringSplitOptions.None);
            if (parts.Length < 2 || depth >= DeepestPart) return null;
            var rest = new string[parts.Length + 1];      // the translation from each sentence to the end
            rest[parts.Length] = "";
            for (int from = parts.Length - 1; from >= 0; from--)
                for (int next = from + 1; next <= parts.Length && rest[from] == null; next++)
                {
                    if (rest[next] == null || from == 0 && next == parts.Length) continue;
                    string some = string.Join(". ", parts.Skip(from).Take(next - from)) + (next < parts.Length ? "." : "");
                    if (!Texts.Value.TryGetValue(some, out string known)) known = ByPattern(some, depth + 1, sentence: true);
                    if (known != null) rest[from] = known + (next < parts.Length ? " " + rest[next] : "");
                }
            return rest[0];
        }

        /// <param name="letters">Only patterns with at least so many: a short one, such as "{0} W each", would take in the parts of a list before it.</param>
        /// <param name="sentence">The text stands alone as a sentence, so patterns that belong inside another text do not count.</param>
        private static string ByPattern(string text, int depth, bool manySentences = false, bool sentence = false, int letters = 0)
        {
            foreach (Pattern p in Patterns.Value)
            {
                if (p.Letters < letters || manySentences && !p.ManySentences || p.OnlyInside && (depth == 0 || sentence) || text.IndexOf(p.Longest, StringComparison.Ordinal) < 0 ||
                    !text.StartsWith(p.Start, StringComparison.Ordinal) || !text.EndsWith(p.End, StringComparison.Ordinal)) continue;
                Match m = p.Regex.Match(text);
                if (!m.Success || !p.LeftOut.All(n => IsEnding(m.Groups["p" + n].Value))) continue;
                string filled = Place.Replace(p.Translation, place =>
                {
                    string number = place.Groups[1].Value, value = m.Groups["p" + number].Value;
                    return p.Names.Contains(number) ? value : Find(value, depth + 1) ?? value;
                });
                return One(filled);
            }
            return null;
        }

        /// <summary>The text part by part; null when it has one part only or none of them is known.</summary>
        /// <param name="all">Also null when one of them is not known.</param>
        private static string InParts(string text, string separator, int depth, bool all = false)
        {
            List<string> parts = Split(text, separator);
            if (parts.Count < 2) return null;
            bool any = false;
            for (int i = 0; i < parts.Count; i++)
            {
                string found = null;
                if (separator == ". " && i < parts.Count - 1 && Find(parts[i] + ".", depth + 1) is string sentence && sentence.EndsWith(".", StringComparison.Ordinal))
                    found = sentence.Substring(0, sentence.Length - 1);
                found = found ?? Find(parts[i], depth + 1);
                if (found == null && all && Word.IsMatch(parts[i])) return null;
                if (found == null) continue;
                parts[i] = found;
                any = true;
            }
            return any ? string.Join(separator, parts) : null;
        }

        /// <summary>The parts between the separators; what stands in brackets stays together.</summary>
        private static List<string> Split(string text, string separator)
        {
            var parts = new List<string>();
            int open = 0;
            foreach (string piece in text.Split(new[] { separator }, StringSplitOptions.None))
            {
                if (open > 0) parts[parts.Count - 1] += separator + piece;
                else parts.Add(piece);
                open = Math.Max(0, open + piece.Count(c => c == '(') - piece.Count(c => c == ')'));
            }
            return parts;
        }

        // Estonian counts "1 kõlar" but "2 kõlarit"
        private static readonly Dictionary<string, string> Single = new Dictionary<string, string>
        {
            ["kõlarit"] = "kõlar", ["ruumi"] = "ruum", ["seina"] = "sein", ["posti"] = "post", ["tüüpi"] = "tüüp", ["seinatüüpi"] = "seinatüüp", ["kõlaritüüpi"] = "kõlaritüüp",
            ["mudelit"] = "mudel", ["lõiku"] = "lõik", ["seinalõiku"] = "seinalõik", ["joont"] = "joon", ["elementi"] = "element", ["punkti"] = "punkt",
            ["suunaparandust"] = "suunaparandus", ["välja"] = "väli", ["kõrgust"] = "kõrgus"
        };

        private static readonly Regex OneOf = new Regex(@"(?<![\d.,])1 (lingitud |kustutatud |sisestatud |muud )?(\w+)", RegexOptions.CultureInvariant);

        private static string One(string text) =>
            OneOf.Replace(text, m => Single.TryGetValue(m.Groups[2].Value, out string one) ? "1 " + (m.Groups[1].Value == "muud " ? "muu " : m.Groups[1].Value) + one : m.Value);
    }
}
