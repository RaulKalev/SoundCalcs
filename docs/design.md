# SoundCalcs UI design

SoundCalcs uses the same design language as the Sentinel plugin (`RaulKalev/Revit.Sentinel`, `docs/design/README.md`):
Apple-style clarity and hierarchy, built from native WPF so it behaves like a Windows window.

## Design system

- **Tokens** (`UI/Themes/Tokens.xaml`, identical to Sentinel): Segoe UI Variable. Type sizes: caption 11, secondary 12,
  body 13, emphasis 14, section 15, title 20. Controls are 32 DIP (28 compact), grid rows 36. Spacing 4/8/12/16/24.
  Radii: 4 small, 6 control, 10 card, 12 floating.
- **Palettes** (`DarkTheme.xaml`, `LightTheme.xaml`) hold semantic keys only (`Surface.*`, `Control.*`, `Text.*`,
  `Accent.*`, `Row.*`, `Status.*`, `Viewer.*`). Both define every key; the window and pages contain no colours.
- **ThemeManager** swaps the palette at runtime and follows Windows: high contrast (every key mapped to `SystemColors`),
  "Transparency effects" off (solid materials, no shadows), "Animation effects" off (fade only), and "Text size"
  (Accessibility): the sidebar, title, pages and status line scale with it, layout included. The dark/light
  choice, changed shortcuts, window placement, last page and page width are remembered in
  `%LocalAppData%\RK Tools\SoundCalcs\ui.json`.
- **Motion**: press feedback is instant (fill + 0.97 scale on pointer-down); hover fades in over 100 ms and out over
  150 ms on its own layer, so the palette's hover colour is reached exactly. Pages slide 8 DIP in the direction of
  travel in the sidebar (down the list: up from below; up the list: down from above), fading only with reduced motion.
- **Styles** (`SoundCalcsStyles.xaml`): Sentinel's buttons (primary / secondary / plain / destructive / icon),
  inputs, segmented control, sidebar items, lists, grid, menus, tooltips and scrollbars, plus SoundCalcs additions:
  numeric fields with units, the octave-band table, editable grid cells, a thin progress bar, settings rows and
  the floating viewer tools. The buttons of a segmented control stand beside each other in one panel and have no
  `GroupName`: with one, a closed window and the one opened after it uncheck each other's buttons without end.

## Layout

- **Sidebar** in workflow order: *Set up* (Model, Speakers, Room) then *Analysis* (Run, Results). Ctrl+1…5 switch
  pages (unless the user changed the keys). Each step shows how far it is with one mark at the right (`StepMark`): a green
  tick, an orange or red sign with what is open in its tooltip, and nothing while the step has not been started, because
  that is no fault. The marks come from the Run checklist (`RunPreflight.StatusOf`), so the two always agree. Run shows
  the progress while an analysis runs, then whether the shown area's results are current. Below 1240 px
  the sidebar is icon-only. *Settings* sits at the bottom.
- **Settings window** (`SettingsWindow`, Ctrl+comma; the same as in LightCalcs): sections in a sidebar, *General* (language, dark or
  light appearance) and *Keyboard shortcuts*. It holds what belongs to the user; what belongs to an area stays on the pages.
  Changes work and are saved at once. A new section is a `RadioButton` in its sidebar, a page and a line in `Nav_Checked`.
- **Title area** shows the page name and a one-line description, with the standard Windows caption buttons.
  The window uses WindowChrome, so Snap, Win+arrows, native resize borders and the DWM shadow work. The plugin's other
  windows get the same frame from `DialogFrame.Apply(this)` instead of the Windows title bar: their top 52 DIP move the
  window, so no controls go there.
- **Body**: the page on the left, the live plan on the right in a rounded surface. The splitter between them shows
  an accent line on hover; its position is remembered.
- **Area bar** above the pages: the project's areas in a list (each with a glyph and a caption: calculated with
  date and quality, *Out of date*, *Not calculated*) and icon buttons to add, duplicate, rename (the
  list turns into a text field: Enter or leaving it renames, Esc cancels) and delete (red; Undo on the status
  line). Every page edits the area chosen here and the plan shows it. The bar is disabled while a calculation runs.
- **Problem bar** between the area bar and the page: in red, why what the user asked for did not happen (`SayProblem`).
  It stays until the next message or until it is closed. What went well, was cancelled or is going on belongs on the
  status line. What SoundCalcs does by itself never covers a problem that is still to be read.
- **Next bar** under the set-up pages: *Continue to …*, always in the same place, however far the page is scrolled.
- **Busy cover** over the whole window while Revit reads the model (`WhileBusy`): what is being done and that Revit waits
  meanwhile. That work runs on the thread that draws the window, so it is said before it starts.
- **Status line** under the content: the last result with a glyph, and the progress while running. One short sentence or
  two that fit beside Undo; how it was done belongs in a tooltip (`WallsDetails`) or the log. After a
  destructive action it offers **Undo** (or *Draw again* after *Remove from view*) for 15 s or until the next
  message; Ctrl+Z does the same outside text fields. Destructive actions never ask first.

## Pages

- Each page has one primary (filled) button: what to do next. On the set-up pages it moves with the work
  (`Button.Next`, primary while its `Tag` is true): *Detect walls* until there are walls, *Add all on this floor* until there
  are speakers, *Choose…* for a speaker type without data, then *Continue to …*. *Continue* always works, only its look
  changes. Then *Calculate* and *Draw in Revit*. Other actions are secondary; destructive ones (*Clear*,
  *Remove from view*) are red plain buttons set apart on the right.
- **Three steps to a result** stand on the empty plan: read the walls, add the speakers, calculate. Only the step to do now has
  a button, which does the same as the page's own and opens that page. How far they are comes from the Run checklist
  (`Domain/FirstSteps.cs`, unit tested), so a speaker type without data is asked for before *Calculate*. Who starts with them
  finds the next step at the foot of the plan until there are results or it is closed; who works on the pages never sees it.
- **Words**: the window says what people say, and the exact term is in the tooltip or the report. *Requirements*, not criteria;
  *listening points*, not receivers or grid; *walls* or *floor*, not boundary; *Calculate*, not run a job or an analysis;
  *quick preview*, not draft. Rooms go by their name alone (`PlanFigureBuilder.RoomDisplayName`): how far the walls close
  around them is in the report's tables. A message says what to do next, never what a function was called.
- Results open by themselves when a run started by the user ends, if they are still on the Run page. Every page opens at its top.
- The mouse wheel moves the page (`PageWheel`, in `PageScroll`): a table with more rows than it shows scrolls first, and a
  closed list never changes its value under the wheel.
- There is no Save button: every change is written to `settings.json` 0.6 s after it is made (and on close).
- Settings are grouped cards with the label (and a short hint) on the left and the value on the right. Numbers are
  right aligned with the unit after the field. Reverberation and background noise share one octave-band table.
- **Validation is inline**: a value out of range or not a number turns the field red and replaces the hint under
  its label with what to enter (`FieldHint`); an octave-band table shows the first bad band on a line under it.
  The typed value stays as typed, and the Run checklist blocks until it is fixed.
- The **Model** page says in its first row where the walls came from and how much there is (*Walls read from 2. korrus*, *406
  pieces of wall, 14 rooms, 1253 m²*), or what to do when there are none. Under it is one table, **Wall types**: the wall in
  the model, what it is *Counted as* and its length, the longest first. It opens on *To check*: only the types whose name,
  rating and material said nothing, so that the thickness had to be guessed from (`WallLineGroup.NeedsCheck`, unit tested).
  *All* shows the rest. A row that was checked gets a green tick and stays until the page is opened again, so the table does
  not move under the hand; *These are right* keeps all guesses, with Undo. The selected walls are drawn in the accent colour on
  the plan, and a click on a wall of the plan selects it in the table. A guess never stops a run.
- Folded under Details: the selected walls' *Height and sound insulation* (its row shows both), calculating only one room,
  walls drawn as lines and sharing with colleagues. The sound insulation is R (dB) per octave band: the type's typical values
  until one is typed or *Paste* reads them from the clipboard (octaves, or 1/3 octaves that are combined). *Use type values*
  and choosing a wall type go back to the type's; *Paste* and *Use type values* offer Undo.
- **Follow changes in Revit** (Speakers page, above the table) and **Calculate again after every change** (Run page,
  under the buttons) are the user's choices for every project on the computer and start off. The first follows the listed speakers of
  the model: moved, turned, given another type, deleted, and back again after Undo. New speakers are still added with *Pick* or
  *Add all on this floor*. The rows stay in place, so an edit going on and the plan's zoom are not disturbed. The second runs the
  shown area in Full quality after a quiet moment whenever its results no longer match its inputs. It never asks and never
  blocks: a new change, another area or the user's own action ends it, and one the user cancels does not start again until
  something changes. Its messages don't take an Undo away. Logic: `MainViewModel.Automatic.cs`, `Domain/AutomaticRuns.cs`,
  `ModelSync.SameSpeakers` (unit tested), `Revit/ModelWatcher.cs`.
- A field that waits for the end of typing is written when it loses the focus, on Enter, and when the window is left for Revit.
- The **Speakers** page asks one thing of each type: *Which speaker is it?* The table shows the type, how many there are,
  where its data comes from (*Not chosen yet* with a warning, the speaker's name, or *Own data*) and its level. The card
  under it has *Choose…* (the library), the power, how it is mounted (*Ceiling*, *Wall*, *All directions*; the tilt shows
  for a wall only) and a fold *Enter the data yourself*: sensitivity, level, cone angle, directivity CSV, response (dB) and
  the datasheet's horizontal and vertical opening angle (°) per band, one field per band. The vertical fields show the
  horizontal angle as a placeholder until one is typed; *Vertical as horizontal* clears them again. How a speaker is mounted
  is not data about it: a type stays *Not chosen yet* until it has some (`SpeakerProfileMapping.HasData`). The table shows about
  six rows and scrolls when there are more. A type that uses the GLL profile keeps it, with a warning. Under Details are the
  library and *Where speakers are in the model*: the category, with Revit's names (*Data Devices*, …), and the parameter
  that holds the A/B line.
- The **Room** page says first what decides the result: what the floor and the ceiling are made of. Open are the reverberation (*Automatic* estimates it for each room
  from its size and surfaces, *Own values* opens the octave bands), the background noise as a named curve, floor, ceiling and
  people, and the **ceilings**: how many heights and materials are known, what counts for the rest and *Read from model*. The
  ceiling chosen for the area counts only where the model does not tell, and its hint says for how many rooms. Folded are the
  *Ceilings in the model* (one row per type name with what it counts as, unknown ones first; opens by itself when there are any),
  the ceiling and noise room by room (the selected room's material is chosen under the table, where there is room to say where
  it came from), the values per octave band, the listening points and the air humidity. A field that is out
  of range opens its fold. A new area starts with *Automatic* (`AnalysisSettings.ForNewArea`); an area that exists keeps
  what it has. The texts at the folds' right ends are `Domain/PageSummaries.cs` (unit tested).
- **Speaker library** (its own window; *Open…* on the Speakers page to look, *Choose…* on a type to pick one for it):
  the list with a search and filters by kind, IP class, maker and EN 54-24 on the left, the chosen speaker's data sheet on the right:
  its picture (a place of fixed size, so that nothing jumps when it arrives; on `Picture.Background`), octave table,
  polar diagram (`Curve.*` colours; 500 Hz is `Text.Secondary`; where bands coincide they take turns along the line; a
  speaker with two different planes has the horizontal one in the left half and the vertical one in the right),
  facts (EN 54-24 with its certificate and what it holds only with, or *Not stated*), and in `Status.Warning` what the calculation assumes where the sheet is silent. The source is always named.
  Built-in products can't be changed; *Make your own version…* copies one, and the copy takes its place in the list.
  The form for one's own replaces the data sheet and fills itself from pasted text. Saving, deleting and importing
  offer Undo in a row above the list. *Use this speaker* is the one primary button, and is only there for a type or a layout.
  The octave table shows only the rows the sheet has, and is gone when it has none.
  The first row is where the library is kept: until the user has chosen, it asks (*Choose folder…* is primary, *Only this
  computer* beside it); later it shows the folder and, in `Status.Warning`, why it can't be read. *Find on Google* searches for
  the speaker's name alone; it is beside the data sheet link, and in the empty list for what was typed.
- The Run page asks **Ready to calculate?**: the floor and speakers the run will use, and warnings when they
  do not belong together (speakers outside the walls, on another level, or picked in another project; walls
  from another project). Each line that needs something has the button that fixes it: *Choose speaker*, *Read from model* for
  missing ceiling heights (without leaving the page; once read, what the model lacks is typed on the Room page), or *Go to …*.
  Why it matters is in the line's tooltip. A speaker type nobody has given data is one of them
  (*1 speaker type has no data*): it is calculated as a general 90 dB speaker, so its button opens the library for it.
  Blockers (no walls, no speakers, invalid fields) are red and disable *Calculate*. The progress bar and *Stop* are there only
  while something runs. The checks are `Domain/RunPreflight.cs` (unit tested).
  *Suggest a speaker layout* lists the model's types and the user's own speakers; *Library…* beside the list opens the library
  for the hundreds of products, and one chosen there joins the list.
- **Folds** (`Fold`) keep a page to about one screen: what everyone needs is open, what only some need is folded. At most one
  level. The row says what is inside, and at its right end the present value or what can be done there, so nobody has to
  open it to know. Nothing is taken away by folding, and what needs attention is never only inside a fold.
- The speaker line filter (All / A line / B line) is a segmented control in a fold of the Run page, which opens when the chosen
  line has no speakers.
- Empty states say what to do: *No walls yet*, *No speakers yet*, *No results yet* (with *Go to Run* and
  *Import latest*).
- The Results page answers one question first: **Does it work?** A large glyph and a headline (*1 of 3 rooms needs work*), the
  requirements in one line, then the rooms: a failed one says in red what is wrong and how much is missing (*Too quiet: 58
  dBA, 65 dBA needed.*), then in one grey line the values that are fine. Rooms that fail come first; rooms that were not
  judged are folded (*10 rooms without speakers*). *Requirements…* opens the report dialog at them. The texts are
  `Report/RoomResultList.cs` (unit tested); the list and the PDF use the same `Report/CriteriaEvaluator.cs`, so they always
  agree. A failed value that would round to its limit gets another decimal. When a room's reverberation alone keeps its STI
  below the requirement, it says that more speakers will not help, and one row under the headline opens the Room page.
- When something changed since the run, a row above the answer says so and has *Calculate again*.
- Under it **Show on the plan** (the quantity, with one line on how to read it, and the level below which areas are hidden; the plan has its own legend and its own
  tools for the display, so the page repeats neither) and **Use the result** (*Draw in Revit*, *Create PDF report…*) with
  the rest folded: more about drawing in Revit, comparing layouts, all figures (ranges for SPL, dBA and STI).
- **Compare with another layout** (a fold that opens by itself when there is something to compare): *Compare with* lists the
  project's other calculated areas (a duplicated area starts with the one it was copied from), and with nothing to compare
  it says how to get there. The headline counts the rooms that got better or worse; under it are the rooms that meet the
  requirements in each layout, what was changed (*2 speakers moved, 1 removed*), the change of the quantity on the plan, and
  warnings when more than the speakers differs. Rooms that changed are listed with both values (*Variation 6.0 → 3.8 dB
  better*), worse ones first; the others share one line. Everything reads from the other layout to this one. A change below
  0.03 STI or 1 dB is *no real change*, and a level or signal to noise that already meets its target is not better for being
  higher. Logic: `Report/AreaComparison.cs`.
- The plan shows *This area*, *Side by side* or *Difference* (segmented). Side by side has one colour range and one legend
  for both; the plans pan, zoom and show pinned points together, and are placed beside or above each other, whichever makes
  them larger. The difference map is teal for higher and orange for lower with a grey middle, never the heatmap's
  red to green: higher is not always better. It has steps and isolines like the other pictures (`PlanPicture.OfDifference`). Hollow rings with a dashed line show where moved or removed speakers stood. A
  caption at the bottom right names the layout.
- **Share with colleagues** (Model page, folded): *Store in model* (secondary) writes a copy of every area and
  the report settings to a DataStorage element in one transaction; *Load from model* (plain) replaces the areas with
  that copy, with Undo. Results are not stored (they stay in each computer's job files).
- **Models to read** (Model page, folded under the floor) has a row per model (the open one and every link)
  with a tick box, all ticked from the start. It opens when none is ticked, and its row says when an IFC file is missing. After a detection each row says what the model gave (*46 walls, 12 columns;
  31 also in another model, counted once*), or why nothing (*No walls on this floor*, *Not loaded in Revit*). Models with
  walls come first and unloaded links last; only a loaded IFC row with walls can take the original `.ifc`. **Draw the walls with lines instead** is the fallback, with *Select lines* as a secondary button.
- The linked models are listed when a project opens and again whenever the window comes to the front; *Refresh the list*
  is only needed when a link changes while the window has the focus. *No linked models* appears after the model has been
  read, not before.
- *Refresh* in the floor's row reads the same floor again, whatever view is open, and keeps the wall types. If it
  finds no walls, the old ones stay.
- Old job files are deleted when a project opens (`IO/JobCleanup.cs`, unit tested): runs older than 30 days that no
  project file and no areas stored in a model use, and that are not their area's newest result.
- The Run page offers *All areas* (secondary) when the project has more than one area; the line under the
  buttons shows *Area 2 of 5* while it runs.
- **Suggest a speaker layout** (Run page, folded) edits the project's requirements in place: a second set of targets would let the
  suggestion and the Results page disagree. Its button is secondary, *Calculate* stays the page's one primary action.
  The result is always a new area, so nothing has to be confirmed or undone; Results says under each room what was
  suggested and what is in the way of the targets, and once above the rooms that these speakers are not in the model.
- **Place in Revit** (Results, beside that line; secondary, *Draw in Revit* stays the page's primary action) makes real
  speakers of the suggested ones. The same type is chosen by itself, so usually one click is enough; *How they are
  placed* (folded, its caption says what will happen) holds the family type, *In the middle of ceiling tiles* with
  *Show a tile…*, and *Delete the speakers that are there now*, which is never ticked by itself. What is missing opens
  the fold and says so. Afterwards a green line says what was placed and what did not go as asked, the area is
  calculated again from where the speakers really stand, and *Remove them* in the status line takes them out of the
  model again. When old speakers were deleted, only Revit's own Undo can bring them back, and the line says so.
  Undoing the placing in Revit brings the suggestion back in the window too, unless the speaker list was changed after it.
- **Report dialog** (Results → *Create PDF report…*, a window of its own with the same palette and styles): areas and
  their rooms on the left as a checklist (an area's glyph and caption say whether its results are current; areas
  without results cannot be ticked; each room shows its area, mean STI and pass/fail in the status colours), with
  *Calculate N areas* for the ones that are not current. The middle column holds grouped cards: project details
  (cover and header fields, logo, description), contents (one checkbox per section, and *Small rooms in one table* with the
  largest area that counts as small), quantities (a small grid: SPL, dBA, STI, C80 and octave bands against *Tables, CSV* /
  *Plans* / *Value charts*), requirements (each with its checkbox and value; share of points; rooms without speakers) and
  page (language, paper as segmented controls). The right column is the preview: the pages exactly as the PDF prints them, on the
  viewer canvas colour with a soft page shadow, *Updating…* while it rebuilds (half a second after the last edit),
  page arrows, Page Up/Down and the wheel to page. The footer has *Also save CSV tables*, the result of the last save
  with *Open*, and *Close* / *Save PDF…* (primary). Everything chosen is stored with the project.
- **Report pages** (the PDF): white A4/A3 portrait pages, Segoe UI, a 10 pt accent band on the cover, section
  headings with a short accent rule, the project and section in the header, title, revision, date and page numbers
  in the footer, contents with links, tables with a light header band and hairlines, pass/fail cells in the status
  colours, plans drawn as in the viewer, room outlines, walls, speakers (blue, labelled S1…), a legend and a scale bar.
- **Small rooms share a table** (`Report/SmallRoomTable.cs`): a room of up to 20 m² (the user's limit) and any room that is not
  judged because it has no speakers gets a row in one table per area instead of about two pages: size, ceiling, noise,
  reverberation, the averages, the value of each requirement (red where it is missed, grey where the room is not judged)
  and the result. An area of one room keeps that room's pages. The summary still lists every room. Requirements and
  calculation method share a page.
- **The picture of a result** (`Visualization/PlanPicture.cs`, drawn by `PlanPainter`) is the same in the viewer, the Revit
  view and the report, so a colour means one thing everywhere:
  - Colours are flat and change in steps at round values, red (low) over yellow to green (high): STI always every 0.05 with the
    IEC 60268-16 category limits as strong lines, levels and C80 at the smallest of 1, 2, 3, 5, 10… dB that needs at most nine
    colours for the area. An isoline lies exactly where a colour changes and carries its value; an even room gets finer ones.
  - Edges are lines, not pixels, so they are sharp at any zoom. The picture must not promise more than was calculated: between
    points the values follow a curve that never leaves the two it runs between, they jump at a wall instead of blending
    through it, nothing is drawn more than two grid steps from a point, the legend says how far apart the points are, and
    closer up the points show as dots.
  - Four displays: *Colours* (with isolines), *Isolines* (on pale paper, for a drawing), *Values* (the numbers at the points
    over pale colours, as many as fit, lowest and highest of a room ringed) and *Requirements* (each room pale green, pale red or
    grey with a mark, a word and what it misses; strong red where points are below a limit). Rooms carry their name and
    range or verdict when they fit.
  - In Revit the plan and its legend are two pictures. *Draw in a view of its own* copies the active plan into a view only for the
    result, without a view template, because templates often hide pictures; the same view is used the next time. The copy
    takes along what was placed in that plan only (tags, text, a DWG of the building): without it nobody could tell the rooms.
    Suggested speakers are drawn as blue dots, because the model has no symbols for them.
- The plan viewer follows the appearance (canvas, walls, legend and text colours come from the `Viewer.*` keys).
  Its tools (Fit, Values at a point, Remove pinned points, and after a separator the four displays) are icon buttons on one floating bar, top
  left, clear of the legend; the pin tool and the chosen display show the accent fill. *Fit* leaves room for the legend.
- **Plan viewer motion**: dragging tracks the pointer 1:1 at any display scaling (mouse DIPs are converted to the
  Skia surface's pixels) and a flick glides on and slows down; the wheel zoom settles smoothly around the cursor
  in steps proportional to the wheel delta (precision touchpads zoom finely); *Fit* and new content animate to
  the fitted view (0.32 s ease-out, zoom in log space). Any new input stops a motion where it is. With reduced
  motion the view jumps and does not glide. Hovering an aimable speaker shows a halo and *Drag to aim*; while
  dragging, the live angle.
- **Wall info**: clicking a wall line (within 6 DIP, a click rather than a drag; speakers win) opens a floating card
  beside the point with the group's name, wall type, sound insulation (STC, or Rw of entered values), surface, height, the clicked segment's length and
  thickness, and the group's segment count and total length. The group is drawn in the accent colour, the clicked
  segment stronger. The card follows the plan while it pans or zooms; Esc, its close button or a click on empty
  plan closes it.

## Keyboard shortcuts

`UI/Shortcuts/ShortcutMap.cs` (unit tested) holds every action, its standard keys and the rules for allowed keys. The settings
window, the main window's key handling and the tooltips read it. The ids are stored in `ui.json`, so never rename one. A button
that does what a shortcut does takes `ui:ShortcutTip.Action` and `ui:ShortcutTip.Text` instead of `ToolTip`, which puts the
current keys in brackets at the end.

## Language

The window is in English or Estonian (Settings; the PDF report has its own choice, which the pictures drawn in Revit follow
too). Until the user chooses, it is Estonian on a computer set to Estonian and English on any other (`UiText.Chosen`). All
code, messages and stored data stay in English, and texts are translated only where they are shown, by
`UI/Language/UiText.cs` from `EstonianTexts.cs` (the window) and `EstonianCatalogueTexts.cs` (the built-in speakers' descriptions
and notes): English text → Estonian, `{0}` for what changes. The report's own words (`ReportText`) are found too, so they need
no second entry. The other way round, the Estonian report takes the program's own names (wall types, surfaces, responses, data
sheets) from the same two files with `ReportText.Name`, so both call a thing the same. The report of a new project begins in the
window's language. A text without a translation shows in English.

- XAML: `Text="{t:T 'Read rooms'}"`. The markup compiler refuses an apostrophe inside it, so write `’`; `TExtension` turns
  it back. Bindings of messages: `Converter={StaticResource Tr}`; bindings of room names: `TrRoom`.
  A wall's name is shown with `WallLineGroup.ShownName` ("Door SU" is "Uks SU"); `LineStyleName` is stored and compared.
- C#: messages stay plain English when a binding with `Tr` shows them; otherwise `UiText.T("…")`.
- What stands in quotes ('…' or “…”) is a name the user gave and is never translated. For a name without quotes write `{0:n}`
  in the translation.
- One English word can need two Estonian ones (*Floor*: korrus or põrand; *Area*: ala or pindala): then use two English texts
  (*Floor* and *Floor finish*, *Area* and *Size*).
- Estonian is often longer: look at the page in a picture after adding a text to a button, a table header or a narrow list.
- After adding a text run `python3 scripts/textcheck.py`: it names every text without Estonian. `--wrap` puts `{t:T}`
  round new XAML texts.
- Changing the language closes the window and opens it again (`MainViewModel.ReopenWindow`); it is refused during a calculation.
- Room numbers and the names of new areas follow the language (*Ruum 3*, *Ala 2*); a stored area keeps the name it has.

## Verification

`scripts/selftest.sh` runs `scripts/xamlcheck.py` (XAML keys, styles, handlers, bindings, icon names), `scripts/textcheck.py`
(texts without Estonian) and the compile
check for net48 and net8.0-windows. On Windows the window can also be rendered offscreen without Revit (every page,
dark and light, error and undo states) by a small WPF host that loads the Release DLL with stand-in `RevitAPI` /
`RevitAPIUI` assemblies; that was used to check the checklist, inline errors, band editor and undo. The plan viewer's
pointer motion (glide, smooth zoom, animated fit) has not been exercised inside Revit.
