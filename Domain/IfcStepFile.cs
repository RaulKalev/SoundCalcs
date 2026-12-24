using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SoundCalcs.Domain.Ifc
{
    /// <summary>Reference to another entity: #123.</summary>
    public sealed class StepRef
    {
        public int Id { get; }
        public StepRef(int id) { Id = id; }
        public override string ToString() => "#" + Id;
    }

    /// <summary>Enumeration value: .POSITIVE., .T., .MILLI.</summary>
    public sealed class StepEnum
    {
        public string Name { get; }
        public StepEnum(string name) { Name = name; }
        public override string ToString() => "." + Name + ".";
    }

    /// <summary>Typed value: IFCLABEL('x'), IFCLENGTHMEASURE(0.3).</summary>
    public sealed class StepTyped
    {
        public string Type { get; }
        public object Value { get; }
        public StepTyped(string type, object value) { Type = type; Value = value; }
        public override string ToString() => $"{Type}({Value})";
    }

    /// <summary>One entity instance of the DATA section. Arguments are parsed on first use.</summary>
    public sealed class StepEntity
    {
        private List<object> _args;

        public int Id { get; }
        /// <summary>Upper-case entity type, e.g. IFCWALL.</summary>
        public string Type { get; }
        public string RawArgs { get; }

        public StepEntity(int id, string type, string rawArgs)
        {
            Id = id;
            Type = type;
            RawArgs = rawArgs;
        }

        /// <summary>
        /// Arguments: <see cref="StepRef"/>, string, double, long, <see cref="StepEnum"/>, <see cref="StepTyped"/>,
        /// List&lt;object&gt; for aggregates, null for $ and *.
        /// </summary>
        public List<object> Args => _args ?? (_args = StepArgParser.Parse(RawArgs));

        public object Arg(int i) => i < Args.Count ? Args[i] : null;

        public override string ToString() => $"#{Id}={Type}({RawArgs})";
    }

    /// <summary>
    /// Minimal ISO 10303-21 (STEP physical file, ".ifc") reader: the DATA section as entities by id.
    /// Enough to read IFC walls without a full IFC toolkit. The file is read from end to end once, noting where each
    /// entity stands; entities left out then are read later from their place (<see cref="Fetch"/>), so what a large
    /// model is not asked about costs neither time nor memory.
    /// </summary>
    public sealed class StepFile : IDisposable
    {
        private readonly StepScanner _scan;
        private int[] _ids = new int[0];
        private long[] _places = new long[0];

        public Dictionary<int, StepEntity> Entities { get; } = new Dictionary<int, StepEntity>();

        /// <summary>FILE_SCHEMA, e.g. IFC2X3 or IFC4.</summary>
        public string Schema => _scan.Schema;

        public StepEntity Get(int id) => Entities.TryGetValue(id, out StepEntity e) ? e : null;
        public StepEntity Get(object reference) => reference is StepRef r ? Get(r.Id) : null;

        public IEnumerable<StepEntity> OfType(params string[] types)
        {
            var set = new HashSet<string>(types, StringComparer.OrdinalIgnoreCase);
            foreach (StepEntity e in Entities.Values)
                if (set.Contains(e.Type)) yield return e;
        }

        private StepFile(Stream stream) { _scan = new StepScanner(stream); }

        /// <summary>
        /// Reads a file from end to end, keeping the entities of the types <paramref name="keepType"/> accepts (null = all).
        /// The stream stays open for <see cref="Fetch"/> until the file is disposed.
        /// </summary>
        public static StepFile Open(Stream stream, Func<string, bool> keepType = null)
        {
            var file = new StepFile(stream);
            var ids = new List<int>();
            var places = new List<long>();
            bool ascending = true;
            while (file._scan.Next(keepType, out int id, out long place, out StepEntity entity))
            {
                if (ids.Count > 0 && id < ids[ids.Count - 1]) ascending = false;
                ids.Add(id);
                places.Add(place);
                if (entity != null) file.Entities[id] = entity;
            }
            file._ids = ids.ToArray();
            file._places = places.ToArray();
            if (!ascending) Array.Sort(file._ids, file._places);
            return file;
        }

        public static StepFile Parse(TextReader reader, Func<string, bool> keepType = null) =>
            Open(new MemoryStream(Encoding.UTF8.GetBytes(reader.ReadToEnd())), keepType);

        /// <summary>The entities with these ids, read from the file when they were left out before. Unknown ids are skipped.</summary>
        public List<StepEntity> Fetch(IEnumerable<int> ids)
        {
            var wanted = new List<int>(new HashSet<int>(ids));
            var places = new List<long>();
            foreach (int id in wanted)
            {
                if (Entities.ContainsKey(id)) continue;
                int i = Array.BinarySearch(_ids, id);
                if (i >= 0) places.Add(_places[i]);
            }
            // In the file's order, so neighbours come from the same block
            places.Sort();
            foreach (long place in places)
            {
                _scan.Seek(place);
                if (_scan.Next(null, out int id, out _, out StepEntity entity)) Entities[id] = entity;
            }
            var found = new List<StepEntity>(wanted.Count);
            foreach (int id in wanted)
                if (Entities.TryGetValue(id, out StepEntity e)) found.Add(e);
            return found;
        }

        public void Dispose() => _scan.Dispose();
    }

    /// <summary>
    /// The statements of a STEP file one after another. Works on the file's bytes: most of a model is body geometry that
    /// is only passed over, and turning it into text first took most of the reading time.
    /// </summary>
    internal sealed class StepScanner : IDisposable
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[1 << 18];
        private int _length, _pos, _block = 1 << 18;
        private long _start;   // where in the file _buffer begins
        private byte[] _text = new byte[1024];
        private int _count;
        // The entity types met so far by the hash of their name, and whether they are kept
        private readonly Dictionary<ulong, (string Name, bool Keep)> _types = new Dictionary<ulong, (string, bool)>();

        public string Schema { get; private set; } = "";

        public StepScanner(Stream stream) { _stream = stream; }

        public void Dispose() => _stream.Dispose();

        /// <summary>Goes to a statement's place in the file.</summary>
        public void Seek(long place)
        {
            if (place >= _start && place < _start + _length) { _pos = (int)(place - _start); return; }
            _stream.Seek(place, SeekOrigin.Begin);
            _start = place;
            _length = _pos = 0;
            _block = 1 << 16;   // picking entities here and there: smaller reads (the file can be on a network drive)
        }

        private int Read()
        {
            if (_pos == _length && !Fill()) return -1;
            return _buffer[_pos++];
        }

        private bool Fill()
        {
            _start += _length;
            _pos = 0;
            _length = _stream.Read(_buffer, 0, _block);
            return _length > 0;
        }

        /// <summary>The next byte outside comments; -1 at the end.</summary>
        private int ReadCode()
        {
            int c = Read();
            while (c == '/')
            {
                int next = Read();
                if (next != '*') { if (next >= 0) _pos--; return c; }
                int prev = 0;
                while ((c = Read()) >= 0 && !(prev == '*' && c == '/')) prev = c;
                if (c >= 0) c = Read();
            }
            return c;
        }

        private static bool IsSpace(int c) => c == ' ' || c == '\n' || c == '\r' || c == '\t';

        /// <summary>
        /// The next entity: its id and place, and the entity itself when <paramref name="keepType"/> accepts its type
        /// (null = every type). False at the end of the file.
        /// </summary>
        public bool Next(Func<string, bool> keepType, out int id, out long place, out StepEntity entity)
        {
            while (true)
            {
                id = 0;
                place = -1;
                entity = null;
                int c = ReadCode();
                while (IsSpace(c) || c == ';') c = ReadCode();
                if (c < 0) return false;
                if (c != '#')
                {
                    Collect(c, true);
                    string header = Encoding.UTF8.GetString(_text, 0, _count);
                    if (header.StartsWith("FILE_SCHEMA", StringComparison.OrdinalIgnoreCase))
                    {
                        int q1 = header.IndexOf('\''), q2 = q1 >= 0 ? header.IndexOf('\'', q1 + 1) : -1;
                        if (q2 > q1) Schema = header.Substring(q1 + 1, q2 - q1 - 1).ToUpperInvariant();
                    }
                    continue;
                }

                place = _start + _pos - 1;
                bool numbered = false;
                while ((c = ReadCode()) >= '0' && c <= '9') { id = id * 10 + (c - '0'); numbered = true; }
                while (IsSpace(c)) c = ReadCode();
                if (!numbered || c != '=') { Collect(c, false); continue; }

                // The type's name, up to its arguments
                _count = 0;
                ulong hash = 14695981039346656037UL;
                while ((c = ReadCode()) >= 0 && c != '(' && c != ';')
                {
                    if (IsSpace(c)) continue;
                    if (c >= 'a' && c <= 'z') c -= 32;
                    Add(c);
                    hash = (hash ^ (uint)c) * 1099511628211UL;
                }
                if (c != '(') continue;
                if (!_types.TryGetValue(hash, out var type))
                {
                    string name = Encoding.UTF8.GetString(_text, 0, _count);
                    _types[hash] = type = (name, keepType == null || keepType(name));
                }
                bool keep = keepType == null || type.Keep;
                Collect(-1, keep);
                if (!keep) return true;
                int close = _count - 1;
                while (close >= 0 && _text[close] != ')') close--;
                if (close >= 0) entity = new StepEntity(id, type.Name, Encoding.UTF8.GetString(_text, 0, close));
                return true;
            }
        }

        /// <summary>
        /// Goes to the end of the statement, keeping what is on the way in <see cref="_text"/> when asked to
        /// (line breaks between values left out). <paramref name="first"/>: a byte already read, or -1.
        /// </summary>
        private void Collect(int first, bool keep)
        {
            _count = 0;
            bool inString = false;
            int c = first >= 0 ? first : ReadCode();
            while (c >= 0)
            {
                if (c == '\'') inString = !inString;   // '' inside a string toggles twice: stays correct
                else if (!inString)
                {
                    if (c == ';') return;
                    if (c == '\r' || c == '\n') { c = ReadCode(); continue; }
                }
                if (keep) Add(c);
                c = inString ? Read() : ReadCode();
            }
        }

        private void Add(int c)
        {
            if (_count == _text.Length) Array.Resize(ref _text, _count * 2);
            _text[_count++] = (byte)c;
        }
    }

    internal static class StepArgParser
    {
        public static List<object> Parse(string raw)
        {
            int pos = 0;
            var list = new List<object>();
            ParseListBody(raw, ref pos, list, topLevel: true);
            return list;
        }

        private static void ParseListBody(string s, ref int pos, List<object> list, bool topLevel)
        {
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == ')') { pos++; return; }
            while (pos < s.Length)
            {
                list.Add(ParseValue(s, ref pos));
                SkipWs(s, ref pos);
                if (pos >= s.Length) return;
                if (s[pos] == ',') { pos++; continue; }
                if (s[pos] == ')') { pos++; return; }
                pos++; // tolerate junk
            }
        }

        private static object ParseValue(string s, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) return null;
            char c = s[pos];
            if (c == '$' || c == '*') { pos++; return null; }
            if (c == '#')
            {
                int start = ++pos;
                while (pos < s.Length && char.IsDigit(s[pos])) pos++;
                return new StepRef(int.Parse(s.Substring(start, pos - start), CultureInfo.InvariantCulture));
            }
            if (c == '\'') return ParseString(s, ref pos);
            if (c == '.')
            {
                int end = s.IndexOf('.', pos + 1);
                if (end < 0) { pos = s.Length; return null; }
                string name = s.Substring(pos + 1, end - pos - 1);
                pos = end + 1;
                return new StepEnum(name.ToUpperInvariant());
            }
            if (c == '(')
            {
                pos++;
                var list = new List<object>();
                ParseListBody(s, ref pos, list, topLevel: false);
                return list;
            }
            if (c == '"')
            {
                int end = s.IndexOf('"', pos + 1);
                string bin = end < 0 ? s.Substring(pos + 1) : s.Substring(pos + 1, end - pos - 1);
                pos = end < 0 ? s.Length : end + 1;
                return bin;
            }
            if (char.IsLetter(c))
            {
                int start = pos;
                while (pos < s.Length && (char.IsLetterOrDigit(s[pos]) || s[pos] == '_')) pos++;
                string type = s.Substring(start, pos - start).ToUpperInvariant();
                SkipWs(s, ref pos);
                object inner = null;
                if (pos < s.Length && s[pos] == '(')
                {
                    pos++;
                    var args = new List<object>();
                    ParseListBody(s, ref pos, args, topLevel: false);
                    inner = args.Count == 1 ? args[0] : args;
                }
                return new StepTyped(type, inner);
            }

            // Number
            int ns = pos;
            while (pos < s.Length && "+-0123456789.Ee".IndexOf(s[pos]) >= 0) pos++;
            string num = s.Substring(ns, pos - ns);
            if (num.IndexOfAny(new[] { '.', 'E', 'e' }) < 0 &&
                long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
                return l;
            if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            if (pos == ns) pos++; // unknown character: skip
            return null;
        }

        private static string ParseString(string s, ref int pos)
        {
            var sb = new StringBuilder();
            pos++; // opening quote
            while (pos < s.Length)
            {
                char c = s[pos++];
                if (c == '\'')
                {
                    if (pos < s.Length && s[pos] == '\'') { sb.Append('\''); pos++; continue; }
                    break;
                }
                sb.Append(c);
            }
            return DecodeString(sb.ToString());
        }

        /// <summary>ISO 10303-21 string escapes: \X2\…\X0\ (UTF-16 hex), \X\hh (ISO 8859-1), \S\c, \\.</summary>
        internal static string DecodeString(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\') { sb.Append(s[i]); continue; }
                if (string.CompareOrdinal(s, i, "\\X2\\", 0, 4) == 0)
                {
                    int end = s.IndexOf("\\X0\\", i + 4, StringComparison.Ordinal);
                    if (end < 0) break;
                    string hex = s.Substring(i + 4, end - i - 4);
                    for (int k = 0; k + 4 <= hex.Length; k += 4)
                        sb.Append((char)Convert.ToInt32(hex.Substring(k, 4), 16));
                    i = end + 3;
                }
                else if (string.CompareOrdinal(s, i, "\\X4\\", 0, 4) == 0)
                {
                    int end = s.IndexOf("\\X0\\", i + 4, StringComparison.Ordinal);
                    if (end < 0) break;
                    string hex = s.Substring(i + 4, end - i - 4);
                    for (int k = 0; k + 8 <= hex.Length; k += 8)
                        sb.Append(char.ConvertFromUtf32(Convert.ToInt32(hex.Substring(k, 8), 16)));
                    i = end + 3;
                }
                else if (string.CompareOrdinal(s, i, "\\X\\", 0, 3) == 0 && i + 5 <= s.Length)
                {
                    sb.Append((char)Convert.ToInt32(s.Substring(i + 3, 2), 16));
                    i += 4;
                }
                else if (string.CompareOrdinal(s, i, "\\S\\", 0, 3) == 0 && i + 3 < s.Length)
                {
                    sb.Append((char)(s[i + 3] + 128));
                    i += 3;
                }
                else if (i + 1 < s.Length && s[i + 1] == '\\')
                {
                    sb.Append('\\');
                    i++;
                }
                else sb.Append('\\');
            }
            return sb.ToString();
        }

        private static void SkipWs(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        }
    }
}
