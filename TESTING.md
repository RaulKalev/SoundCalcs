# Testing SoundCalcs without Revit

Everything here runs headless on Linux or Windows with only the .NET 8 SDK. No Revit, no WPF window, no clicks.

```bash
scripts/selftest.sh              # all four layers below; output in harness-output/
```

| Layer | Command | What it proves |
|---|---|---|
| Unit tests | `dotnet test SoundCalcs.Tests` | Calculator formulas, heatmap colour mapping and grid geometry, job-input helpers |
| XAML checks | `python3 scripts/xamlcheck.py` | The XAML is not compiled on Linux, so this checks what would otherwise fail inside Revit: resource keys (and StaticResource order), styles on the right element types, event handlers and `x:Name` fields, binding paths, both palettes plus high contrast defining every key. It writes the icon names to `SoundCalcs.CompileCheck/XamlIcons.g.cs`, which the compile check then builds against `PackIconKind` |
| Text checks | `python3 scripts/textcheck.py` | Every text the window can show, in the XAML and in the code, and every word of the built-in speakers has its Estonian (`UI/Language/`). It names the ones without; `--wrap` puts new XAML texts into `{t:T '…'}` |
| Compile check | `dotnet build SoundCalcs.CompileCheck -p:EnableWindowsTargeting=true` | All plugin C# (Revit + WPF code included) compiles for net48 **and** net8.0-windows, using NuGet reference assemblies; XAML-generated members are stubbed in `XamlStubs.cs` |
| Scenario harness | `dotnet run -c Release --project SoundCalcs.Harness -- --out harness-output --report` | Whole scenes go through the real pipeline: job built like `MainViewModel`, computed by `JobRunner.Compute`, drawn by the same `HeatmapMath` code as the viewer and the Revit renderer. Results are checked against physics and rendering invariants, and PNGs are written. With `--report`, each scenario's PDF report is built and painted by the plugin's own report code |

## The harness

`SoundCalcs.Harness` compiles the Revit-free plugin sources directly (`Domain/`, `Compute/`, and `Visualization/` except the two Revit renderers). Nothing is re-implemented, so a test result is a statement about plugin code.

For every scenario it writes, under `harness-output/`:

- `report.md` has a summary table plus per-scenario checks (✅ pass, ⚠️ warn, ❌ fail) and the images inline. `summary.json` has the same data in machine-readable form.
- `<scenario>/viewer_<MODE>.png` shows what the in-panel viewer draws, painted by the plugin's own `PlanPainter` and `LegendPainter`; `_isolines` and `_values` are the other displays (first mode only) and `viewer_criteria.png` the one of the criteria.
- `<scenario>/revit_<MODE>.png` and `revit_criteria.png` show the pictures `FilledRegionRenderer` places in a 1:100 plan view (`PlanSheet`): the plan and its legend.
- `compare_layouts/compare_side_by_side_<MODE>.png` and `compare_difference_<MODE>.png` show the viewer's two views of a comparison, painted by the same `PlanPainter` (with `before_input.json` and `before_output.json`).
- `speaker_library_<maker>.png` shows the polar diagram of every speaker of that maker in the library, as its window draws it.
- `<scenario>/input.json` and `output.json` hold the exact job input and results.
- `compute.log` is the calculator's diagnostic log. Normally it goes to `Documents\SoundCalcs_Debug.log`.
- With `--report` (or `--report-lang et` for Estonian, `--report-quantities SPL,STI` to limit the tables and CSV to those quantities; add `bands` for the octave bands): `<scenario>/report.pdf` and `<scenario>/report_pNN.png` (every page at 110 dpi, to look at), plus `report_all.pdf` and `report_all_summary.csv` with every scenario as an area of one project. `report.md` also lists every scenario's rooms (area, volume, points, speakers, SPL, dBA, STI, C80, RT60).

The exit code is 0 when there are no failures. Warnings are allowed.

### Checks

Generic checks run on every scenario, and on every one of the 11 visualization modes where relevant:

- One finite result per receiver, in order. STI and D50 are within [0, 1]. Broadband dB and dBA equal the energy sums of the bands.
- **Picture** (viewer, Revit view and report): every receiver is on a surface that has the value and the colour of its result there, no place has a value outside of the range calculated in its room, no other colour shows at a room's edge, colours change at round steps (STI: at the category limits too), and the legend lists every colour with its range.
- **Revit, where a view hides pictures:** filled-region strips tile every receiver cell exactly once (the total area equals N·spacing²), and each strip has the band of the receivers under it.

Built-in physics scenarios (`--list`):

| Scenario | Expectation |
|---|---|
| `free_field_omni` | SPL = 90 − 20·log r − air absorption at every receiver; 6 dB per doubling; loudest at the speaker; no late energy → D50 = 1 |
| `two_sources_sum` | Incoherent energy sum; +3.01 dB on the bisector |
| `wall_partition` | Source side untouched by walls; shadow side carries exactly one partition's per-band TL |
| `cone_ceiling` | 0 dB on axis, −6 dB at the rated half-angle, never below the off-axis floor, narrower beam at high frequencies |
| `wall_mounted_aim` | Aims along the drag line; ≈12 dB front/back at 1 kHz, nearly omni at 125 Hz; directivity continuous across 90° |
| `wall_speaker_tilt` | A wall speaker tilted 45° down is loudest-as-rated where its axis meets the listeners; louder near the wall and quieter far away than untilted |
| `speaker_rotation` | Rotating a wall-mounted speaker moves its coverage lobe; rotating a ceiling cone changes nothing; only ceiling speakers set the ceiling height |
| `wall_materials` | RT60 estimated per room from the materials. The line style → wall type mapping carries the surface material: concrete reflects more than curtains, "Open (No Wall)" lines neither block, reflect nor enclose, and carpet / acoustic tiles weaken floor / ceiling reflections, and the RT60 estimate follows wall, floor and ceiling materials |
| `reverberant_room` | Full ≥ Draft; longer RT60 raises SPL and lowers STI; noise lowers STI; C80 uses 80 ms (≥ C50); SPL never below the Barron reverberant level; STI between the pure-diffuse-field (−0.03: the lattice's diffuse part builds up after the direct sound) and burst+tail IEC bounds |
| `room_shape` | Shoebox lattice vs the diffuse model: flat 30×24×3 m office falls steadily with distance; without perimeter walls it matches the explicit floor/ceiling reflections (≤ 1.5 dB); a proportionate 10×8×3 m room agrees in mean SPL (±1.5 dB) and STI (±0.1); a 40 m corridor falls steadily (≥ 5 dB over 30 m); an L-shaped room is left to the diffuse model unchanged |
| `screen_diffraction` | Free-standing wall: frequency-dependent shadow via diffraction around its ends, no hard edges; a 1.5 m screen shields a talker but hardly a ceiling speaker |
| `two_rooms` | Boundary split into walled rooms (and merged by a door gap); per-room volume, Barron level and Eyring RT60; the room behind the partition gets the source room's reverberant sound through it (L1 − R + 10·log S/A2, computed independently) and follows both rooms' RT60; 1.2 m and 0.7 m door gaps merge the rooms; rotated 30° the same rooms and levels |
| `wall_insulation` | The `two_rooms` plan with R values per octave band typed in for the partition: they reach the calculation with their Rw (ISO 717-1), each band behind the partition follows them (L1 − R + 10·log S/A2, computed independently), 9 dB more in one band lowers only that band by 9 dB, and a light wall lets more bass through than a heavy one with the same rating |
| `selected_room` | The `two_rooms` plan with one room picked ("Pick room"): only that room's points are calculated (renumbered, named after the room), every room still in the calculation, and each point equals the whole-boundary run exactly; picking the other room or a Revit room outline (finish faces) limits the points the same way |
| `room_height_and_noise` | A bare 7 m concrete hall with wall speakers next to a noisy room: the typed (or model) ceiling height sets the hall's volume and RT60 (Eyring computed independently) and lowers STI against the assumed 3 m; a room's own noise changes STI in that room only |
| `ceiling_materials` | Four like classrooms whose ceilings in the model differ (plasterboard, class A tiles, bare hollow-core floor, a name that says nothing): each room's RT60 is the Eyring value of its own ceiling, its results are those of an area with that ceiling everywhere, and the unknown one counts as the area's until its type is given a material |
| `suggested_layout` | A layout is suggested for an L-shaped hall and a meeting room of a small floor: both meet every criterion in a calculation made anew from the area, no layout of the hall with fewer speakers does (each calculated), speakers stand clear of the walls at the known ceiling height, the other rooms and the original area are untouched. A speaker that is too weak is told how many dB it lacks, and passes at exactly that level; 4 s of reverberation is named as the reason. Also checks that `JobInputBuilder.BuildForArea`, which the plugin runs, makes the same job as the scenarios' step-by-step one |
| `placed_layout` | A layout suggested for a hall and an office on the third floor is placed in a made-up model (`SpeakerPlacement`): every speaker goes into the middle of a free tile, at most 1 m away, none into a luminaire's, under the real ceilings as low as the family sits elsewhere, tiles read from the ceiling in the hall and shown by the user in the office. The speaker list then holds the placed speakers with the suggestion's data, and both rooms still meet the criteria calculated from there. `placement.png` shows the tiles, where each was suggested and where it went |
| `open_outline` | An L-shaped building whose outer wall lines don't close (wall layers ending side by side, an undetected 3 m glass front, a short wing wall): the boundary still follows the building, no points in the notch outside it, no walls added |
| `wide_opening` | A U-shaped building with a 10 m and an 8 m glass front missing from its detected outer walls: the courtyard stays outside, the lobby behind the missing front stays inside, no walls added |
| `compare_layouts` | A floor calculated with two speaker layouts (`Scenario.Before` and the scenario itself): a copy has the same grid, the difference is the plain difference of the two runs and changes sign with the direction, it is positive where a speaker came to and negative where one left, the rooms read better / worse / no real change, what was changed is named, a layout compared with itself changes nothing, and a run on another grid step only costs a small interpolation error |
| `directivity_data` | Datasheet coverage angles (−6 dB at each half-angle, omni at 180°), polar-table CSV followed at every receiver, fallback when the file is unreadable |
| `library_speaker` | A ceiling speaker of the library at a 3 W tap: straight below it every octave band has the data sheet's level (±0.15 dB), and −6 dB at half the sheet's opening angle. A cabinet whose sheet gives no 125 Hz level is silent there, keeps the other levels and aims straight down unless its type hangs on a wall |
| `column_speaker` | A library column (LBC3210/00): in the open the data sheet's level in front of it in every octave (±0.1 dB), −6 dB at half the sheet's horizontal angle to the side and at half its vertical angle above the axis, all round at 250 Hz. Two of them in a reverberant hall: far out of the beams the level is the one that the Q factors printed by Bosch give (±2 dB, 1–8 kHz; Q is not among the plugin's data), where a cone of the mean angle, as columns were calculated before, puts over 3 dB too much of 4 and 8 kHz into the hall and lowers the STI at the back |
| `measurement_comparison` | The `--measured` tool: zero error for exact data, correct bias and tolerance handling for offset data, CSV parsing, off-grid (wrong unit) detection |
| `ifc_walls` | The `two_rooms` plan as linked-IFC wall shapes (walls run to the outer face, an L-shaped element, a partition cut at the faces): rebuilt wall lines lie on the true centerlines with the right thickness, corners and junctions close, the same two rooms result; the walls written as an IFC file in a rotated, moved frame are read and fitted back exactly, AcousticRating sets the rating, a wall whose file axis misses its shape keeps the shape's line |
| `wall_models` | One floor, its east end half a floor up, split over three discipline models (AR, EK, SA) that hold the same walls, parts of them a few centimetres off, and walls only one of them has: a path through any wall crosses one wall line, the doors and the shared column stand once, the same six rooms result, and SPL matches the same floor drawn in one model (±0.5 dB at every point). The higher part gets the walls that stand on it (none of the concrete under it), its listeners stand on its own floor, a speaker there is as loud under it as one on the main floor, and nobody listens inside the column. From AR alone the wall only EK has is missing, and the room behind it is far too loud |
| `sti_reference` | STICalculator end points (SNR ±15, 0 dB), exact agreement (±0.01) with an independent IEC 60268-16:2020 implementation (`IecReference.cs`) for noise, reverberation and both, and the reception threshold for quiet speech |

**Fail** means a broken invariant or a clear bug. **Warn** is available for deviations from a reference model that need an engineering decision rather than an automatic fix; all built-in checks currently pass without warnings.

`RoomDetectorTests.cs` covers room detection: any wall direction and project coordinates, corners that stop short or overshoot, door gaps, a free-standing closet (a hole in the room around it), shared walls drawn twice, double walls, L-shaped rooms and boundaries, the open area with the rooms cut out, the receiver offset from slanted edges.

`PhysicsRegressionTests.cs` in the unit tests pins each model bug the harness found (spurious wall blocking near walls, 2D reflection distances, missing / double-counted reverberant field, C80 split, directivity step behind speakers), and those found in review: walls behind a wall-mounted speaker not blocking distant listeners, reflected paths crossing a partition they also reflect off without its TL, one broadband Q for the reverberant field of every band, the contour applied once to the sum of several walls' ratings, a speaker on a partition line radiating through it, reflections bouncing inside a junction, wall pieces overlapping at joints, and the Barron remainder tail starting at the direct sound (C80/STI too optimistic).

`CalculationShortcutTests.cs` guards the speed-ups for large floors. The calculator skips reflections that cannot reach a receiver (`Compute/LitRegion.cs`) and walls that are nowhere near a path (`Compute/WallTree.cs`). Both may only leave out what the plain checks reject anyway: on turned and moved floors with doors, screens, columns and openings, the results must be the same numbers, unrounded, as with `SPLCalculator.CheckEverything`, which does every check. If you add a rule for when a wall blocks or reflects, keep it inside what those two let through, and add the case to that floor.

### Your own scenes

```bash
# write a template, edit walls/speakers/probes, run it
dotnet run --project SoundCalcs.Harness -- --example-spec my_room.json
dotnet run --project SoundCalcs.Harness -- --spec my_room.json --modes SPL,STI,SPL_A

# replay a job the plugin actually ran in Revit (saved automatically on every run)
dotnet run --project SoundCalcs.Harness -- --job "%AppData%\RK Tools\SoundCalcs\jobs\job_20260101_120000_input.json"
```

A spec describes what you set up in the plugin UI. Walls are detail lines with an STC value (`Stc`) or a wall type (`WallType`, with `Insulation` for its own R values per band), and if you leave out `Boundary` it is the walls' outline (openings bridged), or the convex hull of the wall endpoints when they stay open, as in the plugin. Speakers have a position, a height above the level, an aim and a profile. You also set grid spacing, receiver height, boundary offset, quality and the environment. `Probes` assert SPL/STI ranges at points.

### Comparing with measurements

Measure SPL, STI, C80 or octave bands at a few points in a finished room. Then replay the plugin's job for that room against your measurements:

```bash
dotnet run --project SoundCalcs.Harness -- --job "<id>_input.json" --measured measured.csv [--tol-spl 3 --tol-sti 0.05]
```

The file is a CSV with a header row:

```
name,x,y,spl,spla,sti,c80,spl125,spl250,spl500,spl1k,spl2k,spl4k,spl8k
```

Any subset of the metric columns works, and empty cells are skipped. A JSON array of `{Name, X, Y, Spl, SplA, Sti, C80, Bands[7]}` is also accepted. `x`/`y` are **metres in the model's coordinates** (the same as the job input). Points that land off the receiver grid are flagged, which usually means feet or a shifted origin.

The report gives, per metric: bias, RMS error, worst point, and how many points fall outside the tolerance. Error means predicted − measured. `<scenario>/measured_vs_predicted.csv` lists every point for a spreadsheet. A consistent bias usually points to a wrong input (speaker level, RT60, noise). A scatter usually points to geometry or directivity.

The `measurement_comparison` built-in scenario tests this tool itself. `docs/examples/measured_example.csv` shows the format.

### Report checks

With `--report`, every scenario also checks its report:

- each result carries its receiver's room, and the room statistics count every receiver once (these two run without `--report` too);
- the plan figures show the viewer's picture (the same colours and values);
- every room has pages of its own or a row in the table of small rooms, and that table marks every missed requirement;
- there is a value chart per quantity for each room with pages of its own, listing every point of the room with one min and one max;
- each speaker's contribution at a room's centre point, rerun on its own, adds up (in energy) to the job's level there (±0.5 dB): a check of the model's additivity over speakers as much as of the report;
- every heading is placed on a page, in order, and what it is about begins on the same page (`column_speaker` also moves its report's headings down the page in steps of about a point, so that every place at the foot is tried); the file is a PDF; and (when `pdftotext` is installed) its text holds every room name, so the text is real text.

`SimplerPagesTests.cs` covers the texts at the folds of the Model, Speakers and Room pages, which wall types are to be checked, what a new area starts with and when a speaker type counts as having data. `RunPreflightTests.cs` covers the Run checklist and the three first steps that follow from it. `RoomResultListTests.cs` covers the Results page's list of rooms (the same results as the report, failed rooms first, what a failed criterion needs, the headline). `AreaComparisonTests.cs` covers the comparison of two areas: reading the other layout at the same point or between its points but never through a wall, what counts as better, worse or no real change, what was changed in the inputs, the difference colours and legend, and how the plans share the view. `ReportBuilderTests.cs`, `RoomStatisticsTests.cs`, `HeatmapContourTests.cs` and `ProjectStoreTests.cs` cover the same code in unit tests: criteria with point coverage and rooms without speakers, area and room selection, sections and languages, CSV in the locale's separators, room layers and value charts, contour lines (straight, closed, stopping at grid gaps), project files (round trip, file names, migration of the old single layout, unreadable files), the area fingerprint and result status. `SettingsStoreTests.cs` pins the wall-type round trip.

`UiTextTests.cs` covers the window in Estonian: whole texts, texts with values, lists and sentences put together, names that must stay as they are, room and area names, and that no English is left in what the library shows of its 541 built-in speakers.

`PlanPictureTests.cs` covers the picture of a result: colours at round values, the legend, region type names, isolines at their value up to the walls, no highs or lows between points that were not calculated, jumps at walls, nothing drawn far from a point, and the picture of the criteria.

`SpeakerLayoutTests.cs` covers where suggested speakers can stand (half a spacing to the walls, L-shaped and turned rooms, columns, free-standing and slanted walls, wall speakers in front of the wall's face), `LayoutSuggesterTests.cs` the suggestion as a whole on two small rooms, and `LayoutOptionsTests.cs` the card on the Run page. `SpeakerPlacementTests.cs` covers how a suggested layout goes into the model (tiles from a ceiling's lines or two clicked corners, free tiles, heights, levels, walls, which family, the speaker list afterwards) and `PlaceOptionsTests.cs` its choices on the Results page. `Revit/SpeakerPlacer.cs`, which carries it out, is only compiled here: try it in Revit after changing it, in a project that is not saved.

Every scenario also runs a generic **"no isolated hot spots"** check: a receiver more than 3 dB louder than all four neighbours (away from speakers) is almost always a leak through a wall.

### Adding a built-in scenario

Add a method to `SoundCalcs.Harness/Scenarios.cs` that returns a `Scenario` with a `ScenarioSpec` and a `Checks` lambda, then list it in `BuiltInScenarios.All()`. Derive expectations independently of `SPLCalculator`, for example in closed form (see `Analytic`) or with a reference implementation. Otherwise the check only repeats the code under test.

## Shared code

The viewer (`UI/AcousticViewerControl.xaml.cs`), `Visualization/FilledRegionRenderer.cs` and the report's plan figures (`Report/PlanFigureBuilder.cs`) draw the same picture: `Visualization/PlanPicture.cs` makes it (colours in `ColourBands.cs`, the values between points in `PlanRefiner.cs`, grid and contour maths in `HeatmapMath.cs`), `PlanPainter.cs`, `LegendPainter.cs` and `PlanSheet.cs` draw it with SkiaSharp. The report dialog's preview, the PDF and the harness PNGs are painted by the same `Report/Pdf/SkiaReportPainter.cs`. `MainViewModel` builds jobs through `Domain/JobInputBuilder.cs`. Keep new rendering or job-building logic in those Revit-free classes so the harness keeps covering it.
