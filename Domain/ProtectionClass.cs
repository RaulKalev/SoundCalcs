using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// The IP class (EN 60529) as sheets print it: "IP65", "IP21C", "IP66/67", or one that holds only with an accessory,
    /// "IP32 with fire dome LBC3080/01". An X stands for a number that was not tested and counts as 0.
    /// </summary>
    public static class ProtectionClass
    {
        static readonly Regex Code = new Regex(@"(?<!\w)IP[ -]?(?<a>[0-6X][0-9X])(?<letters>[A-DHMSW]{0,2})(?:/(?:IP)?(?<b>[0-6X][0-9X]))?(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The classes the library filters by: what rooms and outdoor places usually ask for.</summary>
        public static readonly IReadOnlyList<string> Steps = new[] { "IP21", "IP32", "IP44", "IP54", "IP65", "IP66", "IP67" };

        public static bool IsValid(string text) => Code.IsMatch(text ?? "");

        /// <summary>The class alone, "IP32"; "" when the text names none.</summary>
        public static string CodeOf(string text)
        {
            Match m = Code.Match(text ?? "");
            if (!m.Success) return "";
            return ("IP" + m.Groups["a"].Value + m.Groups["letters"].Value + (m.Groups["b"].Success ? "/" + m.Groups["b"].Value : "")).ToUpperInvariant();
        }

        /// <summary>Whether the text says more than the class: what has to be added for it.</summary>
        public static bool IsConditional(string text)
        {
            Match m = Code.Match(text ?? "");
            return m.Success && text.Trim().Length > m.Value.Length;
        }

        /// <summary>Whether both numbers are at least those of <paramref name="wanted"/>; false without a class.</summary>
        public static bool IsAtLeast(string text, string wanted)
        {
            int[] want = Numbers(wanted).FirstOrDefault();
            return want == null || Numbers(text).Any(n => n[0] >= want[0] && n[1] >= want[1]);
        }

        static IEnumerable<int[]> Numbers(string text)
        {
            Match m = Code.Match(text ?? "");
            if (!m.Success) yield break;
            foreach (string group in new[] { "a", "b" })
                if (m.Groups[group].Success) yield return m.Groups[group].Value.Select(c => char.IsDigit(c) ? c - '0' : 0).ToArray();
        }
    }
}
