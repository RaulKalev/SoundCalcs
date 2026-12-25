#!/usr/bin/env python3
"""Checks that the window speaks both its languages.

  - XAML: every text goes through {t:T '…'} and is in UI/Language/EstonianTexts.cs; a bound text goes through the converter Tr,
    unless it is a number or a name (DATA below)
  - C#: every text that the window can show is in EstonianTexts.cs (interpolated and joined texts as patterns with {0}, {1}…)
  - a translation uses only the places its English text has

Usage: scripts/textcheck.py          Exit code 1 when a text is missing.
       scripts/textcheck.py --wrap   First puts plain texts of the XAML into {t:T '…'} and bound ones through Tr (also after a merge).

A text that needs no translation (a unit, a name, something only a developer sees) goes into SAME or DEVELOPER below.
"""
import glob
import html
import os
import re
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
TABLES = ['EstonianTexts.cs', 'EstonianCatalogueTexts.cs']      # in UI/Language; a text may be in one of them only

# The same in every language
SAME = {'SoundCalcs', 'RT60', 'STI', 'STI-PA', 'SPL', 'NC', 'NR', 'Lw', 'IP', 'EN 54-24', 'Ø', 'A4', 'A3', 'English', 'Eesti', 'Eesti keel', 'Segoe UI', 'Arial', 'CSV', 'PDF', 'IFC', 'R (dB)', 'IP65', '1438-CPR-0550'}
UNITS = re.compile(r'(?<![^\W_])(k?Hz|dBA?|dB\(A\)|mm|cm|kg|ms|NC-\d+|NR-|NC|NR|STI|SPL|RT60)(?![^\W_])')

# Code whose texts reach the window
SOURCES = ['UI/*.cs', 'UI/Shortcuts/*.cs', 'UI/ViewModels/*.cs', 'UI/Converters/*.cs',
           'Domain/FirstSteps.cs', 'Domain/ModelWall.cs', 'Domain/NoisePresets.cs', 'Domain/PageSummaries.cs', 'Domain/PolarTable.cs', 'Domain/RoomSelection.cs',
           'Domain/RunPreflight.cs', 'Domain/SpeakerLayout.cs', 'Domain/SpeakerLibrary.cs', 'Domain/SpeakerPlacement.cs', 'Domain/CeilingTiles.cs', 'Domain/SpeakerResponsePresets.cs', 'Domain/SpeakerSheet.cs',
           'Domain/SurfaceMaterials.cs', 'Domain/WallInsulation.cs', 'Domain/WallLineGroup.cs',
           'Report/AreaComparison.cs', 'Report/CriteriaEvaluator.cs', 'Report/JobDifference.cs', 'Report/RoomResultList.cs', 'Report/SpeakerLibraryItem.cs', 'Compute/LayoutSuggester.cs',
           'IO/SpeakerLibraryStore.cs', 'IO/SpeakerPictures.cs', 'Revit/ProjectModelStorage.cs', 'Revit/SpeakerRotationStorage.cs', 'Revit/SpeakerPlacer.cs',
           'Visualization/FilledRegionRenderer.cs', 'Visualization/HeatmapMath.cs']

# Statements whose texts nobody reads in the window: logs, names of styles, Revit transactions, files
DEVELOPER_CONTEXT = re.compile(r'(\bcase\s*$|\bLog|Debug\.WriteLine|SetResourceReference|FindResource|\bContains|StartsWith|EndsWith|IndexOf|Path\.Combine|\.Equals\(|new Regex\(|Regex\.\w+\(|'
                               r'DllImport|RegisterAttached|PropertyChangedEventArgs\(|\bnew Transaction|InTransaction|SetDocumentation|ToString|nameof|new Guid|Brush\(|Colou?r\(|'
                               r'const string (SchemaName|JsonField|SavedField|ByField|RegionTypePrefix|LegendTypePrefix)|'
                               r'(SchemaName|JsonField|SavedField|ByField|FieldName|Key|\w+Names|NotTheQuantity|RegionTypePrefix)\s*=)\(?[^;]*$')
DEVELOPER = {
    # stored data and names of files, formats and Revit's things
    'OST_DataDevices', '{0}Step.{1}', 'SC_Heatmap_', 'Legend_', 'CaptionButton', 'CaptionCloseButton', 'Invert', 'PDF (*.pdf)|*.pdf', '.pdf', 'SoundCalcs speakers.json', '.bad.json', 'https://www.google.com/search?q={0}', 'hz',
    'SoundCalcs – {0} – {1}', '{0} – {1} – {2}.pdf', ' – rooms.csv', ' – grid values.csv', 'Boundary',
    # the log's words
    'placed to ({0}, {1}) ft instead of ({2}, {3}) ft', 'band {0}, rectangle', 'not met', ', RT60(500Hz)={0}s',
    '{0} from centerlines', '{0} from the IFC file', '{0} from shapes', '{0} approximated', '{0} door(s)/window(s), {1} standing free (glazing, curtain panels)',
    '{0} opening(s) without a door', ' ({0} more inside walls)', ', {0} thinner than {1} mm left out', '{0} on other levels skipped', '{0} of other phases skipped', '{0} unreadable',
    # the names of the scales of a wall's sound insulation
    'Rw ', 'STC ',
    # the beginning of a text that is in the table whole
    'Both', 'All {0}', 'Full height, ', 'Without speakers', '1 room echoes', '1 file', 'Quick preview of', 'Horizontal angle', 'Vertical angle',
}
DEVELOPER_TEXT = re.compile(r'(Ctrl|Alt|Shift)\+|(Left|Right|Up|Down|Home|End|Insert|Delete|Space| arrow)$|/select,|\[SoundCalcs\]|Page(Model|Speakers|Room|Run|Results)$|(Viewer|Control|Curve|Text|Surface|Accent|Status)\.\w+$|Accent$|'
                            r'(concrete|cmu|brick|stud|metal|glass|door|partition|curtain)_\w+$')

# What a binding shows as it is: numbers with their units, names the user or a maker gave, files. Everything else goes through Tr.
DATA = {'ProgressPercent', 'Name', 'Path', 'LineStyleName', 'SelectedWallGroup.LineStyleName', 'LengthText', 'RowName', 'DisplayName', 'SelectedSpeakerGroup.TypeName',
        'SelectedSpeakerGroup.ConeFullAngleText', 'LevelAt1mText', 'RoomName', 'FloorAreaText', 'CeilingText', 'Selected.Name', 'Selected.SourceUrl', 'LogoPath',
        'Draft.DirectivityFilePath', 'Number', 'Count', 'LastOutput.ReceiverCount', 'AnglesText', 'NameTip'}
DATA_PATH = re.compile(r'\w+Step\.IsToDo$|.*\[\d+\]$')

SHOWN = r'(?:ui:ShortcutTip\.)?Text|Content|Header|ToolTip|Title|Tag|AutomationProperties\.Name|AutomationProperties\.HelpText'
ATTRIBUTE = re.compile(r'(?<![\w.:])(' + SHOWN + r')="([^"{][^"]*)"')
BOUND = re.compile(r'(?<![\w.:])((?:' + SHOWN + r')="|Property="(?:Text|ToolTip|Content|Header|AutomationProperties\.Name)"\s+Value=")(\{Binding\b[^"]*\})"')
# The text columns of tables, whose Binding is the text itself
COLUMN = re.compile(r'(<DataGridTextColumn\b[^>]*?\bBinding=")(\{Binding\b[^"]*\})"')
CHOICES = re.compile(r'\bDisplayMemberPath="(\w+)"')
# A list of plain texts: no template and no DisplayMemberPath says how a choice is shown
PLAIN_LIST = re.compile(r'<ComboBox\b(?=[^<>]*\bItemsSource=)(?![^<>]*\b(?:ItemTemplate|DisplayMemberPath)=)[^<>]*?(\n *)ItemsSource="[^"]*"[^<>]*/>')
SETTER = re.compile(r'(Property="(?:Text|ToolTip|Content|Header|AutomationProperties\.Name)"\s+Value)="([^"{][^"]*)"')
WRAPPED = re.compile(r"\{t:T '((?:(?!&apos;)[^'\\])*)'\}")   # no ' inside: the markup compiler refuses it, so ’ stands for it
ELEMENT_TEXT = re.compile(r'<(TextBlock|Run|Label|Button|ToggleButton|RadioButton|CheckBox|ComboBoxItem|GroupBox)((?:\s[^<>]*)?)>([^<>]*[^\W\d_]{2}[^<>]*)</\1>')


# ---------------------------------------------------------------- texts of C# code
ESCAPES = {'n': '\n', 'r': '\r', 't': '\t', '"': '"', '\\': '\\', '0': '\0', "'": "'"}
CHARACTER = re.compile(r"'(\\u[0-9a-fA-F]{4}|\\.|[^\\'])'")


def starts(s, i):
    return re.match(r'[$@]{0,2}"', s[i:i + 3])


def literal(s, i):
    """The string literal at s[i]: its parts (text, or ('code', …) for a value put in) and where it ends."""
    j, interpolated, verbatim = i, False, False
    while s[j] in '$@':
        interpolated |= s[j] == '$'
        verbatim |= s[j] == '@'
        j += 1
    j += 1
    parts, now = [], ''
    while s[j] != '"' or (verbatim and s[j + 1:j + 2] == '"'):
        c = s[j]
        if verbatim and c == '"':
            now += '"'
            j += 2
        elif c == '\\' and not verbatim:
            if s[j + 1] == 'u':
                now += chr(int(s[j + 2:j + 6], 16))
                j += 6
            else:
                now += ESCAPES[s[j + 1]]
                j += 2
        elif interpolated and c in '{}' and s[j + 1] == c:
            now += c
            j += 2
        elif interpolated and c == '{':
            k = operand_end(s, j + 1, '')
            parts += [now, ('code', s[j + 1:k], j + 1)]
            now, j = '', k + 1
        else:
            now += c
            j += 1
    return parts + [now], j + 1


def operand_end(s, k, stops):
    """Where an expression ends: at a closing bracket of an outer level, or at one of the stops on its own level."""
    depth = 0
    while k < len(s):
        if starts(s, k):
            k = literal(s, k)[1]
            continue
        m = CHARACTER.match(s, k)
        if m:
            k = m.end()
            continue
        if s[k] in '([{':
            depth += 1
        elif s[k] in ')]}':
            if depth == 0:
                return k
            depth -= 1
        elif depth == 0 and s[k] in stops:
            return k
        k += 1
    return k


def texts(s):
    """(position, text, what stands before it in its statement) of every text; joined ones as one, with {0}… for what is not a text."""
    found, i = [], 0

    def inner(parts):
        for p in parts:
            if isinstance(p, tuple):
                found.extend((p[2] + at, t, before) for at, t, before in texts(p[1]))

    while i < len(s):
        if s.startswith('//', i):
            i = s.find('\n', i) if s.find('\n', i) >= 0 else len(s)
        elif s.startswith('/*', i):
            i = s.index('*/', i) + 2
        elif CHARACTER.match(s, i):
            i = CHARACTER.match(s, i).end()
        elif starts(s, i):
            begin = i
            parts, i = literal(s, i)
            inner(parts)
            while True:
                plus = re.compile(r'\s*\+\s*').match(s, i)
                if not plus:
                    break
                k = plus.end()
                if starts(s, k):
                    more, i = literal(s, k)
                else:
                    i = operand_end(s, k, ';,:?+')
                    more = [('code', s[k:i], k)]
                inner(more)
                parts += more
            number, text = 0, ''
            for p in parts:
                if isinstance(p, tuple):
                    text += '{%d}' % number
                    number += 1
                else:
                    text += p
            statement = max(s.rfind(c, 0, begin) for c in ';{}') + 1
            found.append((begin, text, s[statement:begin]))
        else:
            i += 1
    return found


def places(text):
    return re.sub(r'\{\d+(:[^}]*)?\}', '{}', text)


def shape(text):
    """Patterns are compared without numbers, and without what joins them to the text around."""
    return re.sub(r'^[\s.]+', '', re.sub(r'(\{\})+$', '{}', places(text))).strip()


def read(path):
    with open(path, encoding='utf-8-sig') as f:
        return f.read()


def needs_translation(text):
    return re.search(r'[^\W\d_]{2}', UNITS.sub('', re.sub(r'\{\d+(:[^}]*)?\}', '', text))) and text.strip() not in SAME


class Known:
    """What UI/Language/UiText.cs finds in the tables, but stricter: every part of a text has to be there."""
    TOO_COMMON = {'{0} or {1}', '{0} and {1}'}

    def __init__(self, table):
        self.keys = set(table)
        self.shapes = {shape(k) for k in table}
        self.patterns = []
        for k in table:
            fixed = re.split(r'\{\d+\}', k)
            if len(fixed) > 1 and k not in self.TOO_COMMON:
                quoted = [bool(re.search(r"['“]$", a)) for a in fixed[:-1]]
                self.patterns.append((fixed[0], fixed[-1], re.compile('(.*?)'.join(map(re.escape, fixed)), re.S), quoted, sum(map(len, fixed))))
        self.patterns.sort(key=lambda p: -p[-1])
        # A plural's ending has a place of its own: "{0} piece{1} of wall"
        self.all = '\n'.join(table) + '\n' + '\n'.join(re.sub(r'(?<=[a-z])\{\d+\}(?![^\W_])', e, k) for k in table for e in ('', 's') if '{1}' in k)
        self.seen = {}

    def __call__(self, text, depth=0):
        if text not in self.seen:
            self.seen[text] = False                        # a text inside itself
            self.seen[text] = self.find(text, depth)
        return self.seen[text]

    def find(self, text, depth):
        core = text.strip()
        if not needs_translation(core) or core in self.keys or shape(core) in self.shapes or core[0].islower() and core[0].upper() + core[1:] in self.keys:
            return True
        if '\n' in core:
            return all(self(line, depth) for line in core.split('\n'))
        if depth < 5:
            for start, end, regex, quoted, _ in self.patterns:
                if core.startswith(start) and core.endswith(end):
                    m = regex.fullmatch(core)
                    if m and m.groups() != (core,) and all(q or self(v, depth + 1) for q, v in zip(quoted, m.groups())):
                        return True
            for separator in ('. ', '; ', ' · ', ', '):
                parts = core.split(separator)
                if len(parts) > 1 and all(self(p, depth + 1) or separator == '. ' and self(p + '.', depth + 1) for p in parts):
                    return True
            if core.endswith('.') and not core.endswith('..') and self(core[:-1], depth + 1):
                return True
        return self.is_piece(text) or self.is_filled_in(core)

    def is_filled_in(self, text):
        """A pattern of the code that the table has with its pieces filled in: "Has to be met {0}." is there as "Has to be met at every listening point."."""
        fixed = re.split(r'\{\d+\}', text)
        return len(fixed) > 1 and sum(map(len, fixed)) >= 8 and re.search('^' + '.*?'.join(map(re.escape, fixed)) + '$', self.all, re.M) is not None

    def is_piece(self, text):
        """A piece that the code puts into a longer text, such as "speaker" or ", {0} left out": the table has it inside a text."""
        if re.match(r'[^\W_a-zõäöü]', re.sub(r'\{\d+\}', '', text)) and not text.startswith((' ', ',', ';', '.')):
            return False                                   # begins with a capital letter: a text of its own
        return re.search(r'(?<![^\W\d_])' + r'[^\n]{0,40}?'.join(re.escape(p.strip()) for p in re.split(r'\{\d+\}', text) if p.strip(' ,;.')), self.all) is not None


def is_text(binding):
    """Whether a binding's text is to be translated and is not yet."""
    inner = binding[len('{Binding'):-1].strip()
    if 'UpdateSourceTrigger' in inner or 'Converter=' in inner:          # a field to type in; a converter gives its own text
        return False
    formatted = re.search(r"StringFormat=('[^']*'|[^,]*)", inner)
    if formatted:                                                        # "Height of {0}", but not "{0:F1} dB"
        return re.search(r'[^\W\d_]{4}', re.sub(r'\{[^}]*\}', '', formatted.group(1))) is not None
    path = re.match(r'(?:Path=)?([\w.\[\]]+)(?:,|$)', inner)
    return not path or path.group(1) not in DATA and not DATA_PATH.match(path.group(1))


def wrap(text):
    def translated(m):
        binding = m.group(2)
        if not is_text(binding):
            return m.group(0)
        pattern = re.search(r",\s*StringFormat=('[^']*')", binding)
        if pattern:
            return m.group(1) + binding.replace(pattern.group(0), '')[:-1] + ', Converter={StaticResource Tr}, ConverterParameter=' + pattern.group(1) + '}"'
        return m.group(1) + binding[:-1] + (' ' if binding == '{Binding}' else ', ') + 'Converter={StaticResource Tr}}"'

    def put(m):
        if not needs_translation(html.unescape(m.group(2))) or re.fullmatch(r'[a-z]{2}', m.group(2)):   # a language's code
            return m.group(0)
        return m.group(1) + "=\"{t:T '" + m.group(2).replace('&apos;', "'").replace("'", '’') + "'}\""

    def lift(m):
        element, attributes, inner = m.groups()
        name = 'Text' if element.endswith('TextBlock') else 'Content'
        if not re.search(r'\n', attributes):
            return f"<{element}{attributes} {name}=\"{' '.join(inner.split())}\" />"
        indent = re.search(r'\n( *)[^\n]*$', attributes).group(1)
        return f"<{element}{attributes}\n{indent}{name}=\"{' '.join(inner.split())}\" />"
    text = SETTER.sub(put, ATTRIBUTE.sub(put, ELEMENT_TEXT.sub(lift, text)))
    text = CHOICES.sub(lambda m: m.group(0) if m.group(1) in DATA - {'DisplayName'} else f'ItemTemplate="{{StaticResource Choice.{m.group(1)}}}"', text)
    text = PLAIN_LIST.sub(lambda m: m.group(0).replace(m.group(1) + 'ItemsSource=', m.group(1) + 'ItemTemplate="{StaticResource Choice.Text}"' + m.group(1) + 'ItemsSource='), text)
    return COLUMN.sub(translated, BOUND.sub(translated, text))


def main():
    problems, table = [], {}
    for file in TABLES:
        for m in re.finditer(r'^\s*\["((?:[^"\\]|\\.)*)"\] = "((?:[^"\\]|\\.)*)",', read(os.path.join(ROOT, 'UI', 'Language', file)), re.M):
            key, value = (literal('"' + g + '"', 0)[0][0] for g in m.groups())
            if key in table:
                problems.append(f'{file}: "{key}" is there twice')
            table[key] = value
            extra = set(re.findall(r'\{\d+\}', value.replace(':n}', '}'))) - set(re.findall(r'\{\d+\}', key))
            if extra:
                problems.append(f'{file}: the translation of "{key}" has {", ".join(sorted(extra))}, which the text does not have')
    for m in re.finditer(r'= et \? "((?:[^"\\]|\\.)*)"\s*: "((?:[^"\\]|\\.)*)"', read(os.path.join(ROOT, 'Report', 'ReportText.cs'))):
        table.setdefault(literal('"' + m.group(2) + '"', 0)[0][0], '')      # UiText looks there too
    known = Known(table)

    for path in sorted(glob.glob(os.path.join(ROOT, 'UI', '**', '*.xaml'), recursive=True)):
        name, text = os.path.relpath(path, ROOT), read(path)
        if '--wrap' in sys.argv:
            new = wrap(text)
            if new != text:
                if 'xmlns:t=' not in new:
                    new = re.sub(r'(\s+)(xmlns:x="[^"]+")', r'\1\2\1xmlns:t="clr-namespace:SoundCalcs.UI.Language"', new, count=1)
                with open(path, encoding='utf-8') as f:
                    bom = f.read(1) == '\ufeff'
                with open(path, 'w', encoding='utf-8-sig' if bom else 'utf-8', newline='') as f:
                    f.write(new)
                text = new
        for pattern in (ATTRIBUTE, SETTER):
            for m in pattern.finditer(text):
                if needs_translation(html.unescape(m.group(2))) and not re.fullmatch(r'[a-z]{2}', m.group(2)):
                    problems.append(f"{name}:{text.count(chr(10), 0, m.start()) + 1}: \"{m.group(2)}\" is not in {{t:T '…'}} (scripts/textcheck.py --wrap does it)")
        for m in ELEMENT_TEXT.finditer(re.sub(r'<!--.*?-->', lambda c: re.sub(r'[^\n]', ' ', c.group(0)), text, flags=re.S)):
            problems.append(f'{name}:{text.count(chr(10), 0, m.start(3)) + 1}: "{m.group(3).strip()}" is the text of an element: give it as an attribute, in {{t:T}}')
        for pattern in (BOUND, COLUMN):
            for m in pattern.finditer(text):
                if is_text(m.group(2)):
                    problems.append(f'{name}:{text.count(chr(10), 0, m.start()) + 1}: {m.group(2)} needs Converter={{StaticResource Tr}}, or its path belongs in DATA (scripts/textcheck.py)')
        for m in re.finditer(r"Converter=\{StaticResource Tr\}, ConverterParameter='([^']*)'", text):
            if m.group(1).strip() not in table:
                problems.append(f'{name}:{text.count(chr(10), 0, m.start()) + 1}: no Estonian for "{m.group(1).strip()}"')
        for m in CHOICES.finditer(text):
            if m.group(1) not in DATA - {'DisplayName'}:
                problems.append(f'{name}:{text.count(chr(10), 0, m.start()) + 1}: {m.group(0)} shows English: use ItemTemplate="{{StaticResource Choice.{m.group(1)}}}"')
        for m in PLAIN_LIST.finditer(text):
            problems.append(f'{name}:{text.count(chr(10), 0, m.start()) + 1}: the choices of this list show English: use ItemTemplate="{{StaticResource Choice.Text}}"')
        if len(re.findall(r"\{t:T ", text)) != len(WRAPPED.findall(text)):
            problems.append(f"{name}: a {{t:T '…'}} has a ' or \\ in its text; write ’ for '")
        for m in WRAPPED.finditer(text):
            t = html.unescape(m.group(1)).replace('’', "'")
            if not known(t):
                problems.append(f'{name}:{text.count(chr(10), 0, m.start()) + 1}: no Estonian for "{t}"')

    for pattern in SOURCES:
        for path in sorted(glob.glob(os.path.join(ROOT, pattern))):
            name, code = os.path.relpath(path, ROOT), read(path)
            for at, t, before in texts(code):
                if not needs_translation(t) or DEVELOPER_CONTEXT.search(before) or t in DEVELOPER or DEVELOPER_TEXT.match(t):
                    continue
                if known(t):
                    continue
                problems.append(f'{name}:{code.count(chr(10), 0, at) + 1}: no Estonian for "{t[:200]}"')

    if problems:
        print('\n'.join(problems))
        print(f'{len(problems)} problem(s) with the texts')
        return 1
    print(f'Text checks passed ({len(table)} texts in Estonian)')
    return 0


if __name__ == '__main__':
    sys.exit(main())
