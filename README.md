# SoundCalcs

A Revit plugin for room acoustics analysis. Calculates per-receiver SPL and Speech Transmission Index (STI) from speaker layouts and renders interactive heatmaps directly in the active plan view.

## Features

- **SPL heatmap** — broadband Sound Pressure Level, red (quiet) → dark green (loud)
- **Per-octave-band heatmaps** — individual SPL maps at 125 / 250 / 500 / 1k / 2k / 4k / 8k Hz
- **STI heatmap** — IEC 60268-16:2020 Speech Transmission Index (indirect method: MTF of the computed impulse response incl. arrival times, male-speech α/β weighting, auditory masking and reception threshold) with IEC intelligibility categories (Bad < 0.30 … Excellent ≥ 0.75)
- **Walls from the models** — **Detect walls** reads the walls, doors, windows, glass walls, columns and wall openings of the open plan's floor from the open model and every ticked link together (architectural, structural, interior; Revit models and IFC). A wall, or a part of one, that several models hold counts once; walls standing side by side both count. Each model shows what it gave, demolished walls and secondary design options are left out, and an opening without a door lets sound through. A part of the storey half a floor up (known by its doors) gets the walls that stand on it, and its listeners its own floor. Low walls get a row of their own where the same type also has full-height ones
- **Wall types** — each wall type of the models (or line style, when the walls are drawn as detail lines) is assigned a wall type with its sound insulation R per octave band (typical values for the type, or your own typed or pasted from a datasheet; 5 dB is taken off for flanking, and each wall in a path adds its own loss) and a surface material (concrete, brick, drywall, glass, wood, curtain, open) used for reflections and the RT60 estimate. The Model page shows first the types that had to be guessed, longest first, and draws the selected one on the plan 
- **Floor & ceiling finishes** — chosen on the Room page (hard floor, wood, carpet; plasterboard plain or perforated, concrete, acoustic tiles, class A tiles, acoustic panels, wood wool boards, wood, wood slats, glass), used for floor/ceiling reflections and the RT60 estimate. Each room's ceiling is read from the model where its name, layers or description say what it is made of (see below)
- **Reflections** — image-source method: first-order wall reflections (plus second-order and floor/ceiling in Full quality), 3D path lengths, transmission loss on every leg
- **Reverberant field** — Barron's revised theory per octave band (RT60 configurable): the Sabine diffuse level decaying with distance, minus the energy the explicit reflections already carry; included in SPL and as the reverberant tail for STI, C80 and D50. The power feeding it follows each band's directivity (a cone is nearly omni at 125 Hz and beams at 4 kHz)
- **Sound between rooms** — besides the direct path through a partition, a room's reverberant sound passes through the walls it shares with neighbouring rooms and fills them (EN ISO 12354-1: L2 = L1 − R + 10·log S/A2)
- **Room-shape-aware reverberation** — in Full quality, rooms that are (near-)rectangular (≥ 90 % of their fitted box) use a shoebox image-source lattice instead of the diffuse model: the specular reflections of all six surfaces up to 150 ms, with each wall side's own material (uncovered parts count as open), calibrated so the room still decays at its RT60, plus 20 % scattering per reflection into a diffuse field that starts with the direct sound. In flat rooms and corridors the level therefore follows the room's shape (reflective walls, channelling along a corridor) instead of a single diffuse level; L-shaped and irregular rooms, the open remainder and Draft quality keep Barron's model
- **Clarity** — C80 (80 ms split) and D50 (50 ms split) over the 500 Hz / 1 kHz bands
- **Speaker frequency response** — per-type preset (flat, typical ceiling / column / horn) or custom per-band values; normalised so the SPL column stays the broadband level
- **STI test signal** — IEC 60268-16:2020 standard male speech spectrum (the 2020 edition removed female speech) played through each speaker's response
- **RT60 estimate** — Eyring from the actual boundary perimeter, wall lines (internal partitions count both faces, open boundary absorbs fully), floor/ceiling/wall materials, occupancy and air absorption
- **Air absorption** — frequency-dependent attenuation per IEC
- **Speaker directivity** — cone angle, datasheet coverage angles per octave band, or a measured polar table CSV (see `docs/examples/polar_table_example.csv`); omnidirectional. Column speakers have a horizontal and a vertical angle of their own: a wall-mounted type is calculated with both, standing upright and tilting with the speaker; on a ceiling the mean of the two counts. The speaker is one point, so within a few metres of a long column the levels come out too high, and a polar table is the same all around the axis. GLL files can't be read
- **Speaker level** — typed, or calculated from the datasheet sensitivity and the tap power (dB 1 W/1 m + 10·log W). Wall speakers can be tilted down or up per type
- **Data from Revit families** — sensitivity, power, coverage angle, manufacturer and model are read from the family's parameters by Estonian or English names (*Tundlikkus* / *Sensitivity*, *Võimsus* / *Tap power*, *Katvusnurk* / *Coverage angle*, *Tootja*, *Mudel*). A value you change yourself is kept when the speakers are refreshed
- **Speaker library** — a window with speakers and their acoustic data, for every project: a search, filters by kind (recessed, surface-mounted, pendant …), IP class, maker and EN 54-24 certificate (voice alarm), the octave table, polar diagram, picture and data sheet link of the chosen speaker (*Find on Google* when a link has gone), and *Use this speaker* for a type of the model. 541 speakers of Bosch, TOA, AMC, Biamp, Axis, Crestron and Ecler come with the plugin, each with the data sheet or the maker's page its values were copied from. Most makers print one level and one opening angle instead of octave bands: the card says so, and what is assumed. *EN 54-24* shows only speakers whose data sheet or product page calls them certified; the card gives the certificate's number and what it holds only with (a fire dome, a back box, equaliser settings), and *Not stated* means that the maker does not say it, not that there is no certificate. Check the certificate with the maker before ordering. Add your own by hand or paste the table from a data sheet, or save a type's data. A new type whose family names a product of the library gets its data by itself. Your own speakers are kept on the computer (`%AppData%\RK Tools\SoundCalcs\speaker-library.json`) or in a folder the team shares, such as one in Dropbox: the window asks for it the first time, and everyone who chooses the same folder has the same speakers and pictures. A picture is a JPG or PNG in the folder's `pictures`, named after the product (*Bosch LBC3086-41.jpg*)
- **Automatic updates** — tick *Follow changes in Revit* on the Speakers page and the listed speakers follow the Revit model when they are moved, turned, changed or deleted. Tick *Calculate again after every change* on the Run page and the shown area is calculated again whenever something its results depend on changes. Both start off
- **Add all on this floor** — adds every speaker inside the walls of the floor without picking; data sockets and other devices of the category are left out
- **Wall height & diffraction** — per line style height (screens, low partitions); thin-screen diffraction (Kurze–Anderson / Maekawa) around free wall ends and over partial walls, with no hard shadow edges
- **Rooms** — the boundary (the walls' own outline when they close, with openings in the outer walls bridged, so L-shaped buildings stay L-shaped) is split into the rooms its walls form, in any direction, with free-standing rooms as holes, plus the open remainder, which has only the walls it lies along; each has its own volume and reverberant field, with its own RT60 estimated from its size and surfaces, or one typed for all of them (*Reverberation: Automatic* or *Own values* on the Room page; new areas start with Automatic)
- **Ceiling and noise per room**: the Room page says how many ceiling heights and materials are known and lists every room under *Ceiling and noise room by room*. Its ceiling height is read from the model when the boundary or walls are (rays up to the ceiling, floor or roof above, in the host and all links), or typed. Without either it comes from the highest ceiling speaker, else 3 m is assumed and the Run checklist says so. A room can have its own background noise, typed per band or from an NC / NR curve
- **Ceiling material from the model**: what the rays meet also tells the material, from the type's name, layers, description and the visible face, in Estonian or English ("kipsripplagi", "Ecophon", "TEP-plaat", "puitliist", "αw 0,95"), or from the Revit room's *Ceiling Finish*. A room under several kinds counts each by its share. A name that says nothing ("L-9.1") is listed under *Ceilings in the model*: choose once what it is, and every room and later floor of the project uses it. Until then the ceiling chosen for the area counts. The absorption of the ceilings is from makers' measurements, named in `Domain/OctaveBands.cs`
- **Linked IFC support** — **Detect walls** rebuilds the walls of a linked IFC from its shapes (Revit links IFC walls as plain geometry, without wall lines or widths) and, when the original `.ifc` is next to the link or chosen in the Model page, uses its exact wall axes, layer thicknesses and `Pset_WallCommon.AcousticRating`
- **Configurable environment** — temperature, per-band RT60, per-band background noise
- **One picture everywhere** — the plan in the window, the Revit view and the report show a result with the same colours, which change at round values, with labelled isolines on the edges and room names with their range. Four displays: colours, isolines, values at the points, and *Requirements*, which shows at a glance which rooms meet the project's criteria and where they do not. Values never blend through a wall
- **In the Revit view** — the plan and its legend are placed over the active plan, or in a view of its own made from it when its template hides pictures
- **Areas** — a project holds several areas (rooms, floors, zones), each with its own boundary, walls, speakers, Room settings and results, like the rooms of a lighting calculation. Areas are saved per Revit document, can be duplicated, run one by one or all together, and show whether their results still match their inputs
- **Comparing two layouts** — duplicate an area, move the speakers in the copy and calculate it: Results shows which rooms got better or worse against the project's requirements, what was changed, and the two layouts side by side in the same colours or as a map of the difference (teal = higher, orange = lower)
- **In Estonian or English** — the window, its hints and messages and the speaker library; choose the language in Settings. The report has its own choice
- **PDF reports** — tick the areas and rooms to include and get a vector PDF (A4 or A3, English or Estonian): cover with project number, revision and checked by, contents, a summary of every room with pass/fail, per-area plans (dBA, STI, …) with contour lines, inputs, walls, speakers and their positions, per-room statistics (mean, min, max, spread, P10/P90), the STI distribution, a criteria check, value charts (the number at every grid point, min and max marked), each speaker's contribution at the room centre, one table for small rooms and rooms without speakers instead of two pages each, the criteria and the calculation method. Criteria (STI min/mean, SPL variation, dBA min, signal to noise, share of points) are set per project. You choose which quantities (SPL, dBA, STI, C80, octave bands) go in the tables and CSV, which get plans and which get value charts. The room summary and every grid value can be saved as CSV too
- **Areas in the model** — a project's areas can be stored in the Revit model, so a colleague opening it can load them
- **Speaker layout suggestions** — for a target level (dBA), STI and the other requirements of the project, finds the fewest speakers of a chosen type that each room needs and where they go: a grid at the ceiling, or a row on one or both long walls. Rooms are cut into rectangles first, places on a wall are moved off it, and every layout is tried with the full calculation. When the targets cannot be met it says why (how many dB louder the speakers have to be and at which tap, too much reverberation, corners that stay behind). The result is a new area next to the original one, with the positions in the PDF report's speaker table and, as blue dots, in the drawing in a Revit view
- **Suggested speakers into the model** — *Place in Revit* on the Results page places a suggested layout as real speaker families: at the ceiling or on the wall found in the model (also a linked one), on the right level, and if wanted in the middle of the ceiling's tiles, clear of luminaires and air terminals. The tiles are read from the model's ceilings (Revit 2025.3 and newer) or from one tile shown by clicking two of its corners (IFC ceilings, Revit 2024). The area is then calculated again with the speakers as they stand. One Undo in Revit takes everything back

## Revit Compatibility

| Target | Framework | Revit version |
|--------|-----------|---------------|
| net48  | .NET 4.8  | Revit 2024    |
| net8.0-windows | .NET 8 | Revit 2026 |

The output DLL is signed with a code-signing certificate.

## How It Works

The empty plan shows the first three steps, each with its button: read the walls, add the speakers, calculate. In more detail:

1. **Detect the walls**: open the floor's plan view and press *Detect walls* on the Model page. The table then shows only the wall types that had to be guessed: choose what each is counted as (e.g. *200 mm Concrete — STC 55*), or press *These are right*. Which models are read is under *Models to read*, and the selected walls' sound insulation per octave band under *Height and sound insulation*. Only when no model has the walls: draw them as detail lines, one line style per wall type, and use *Select lines*.
2. **Place speaker families** in the model. The plugin picks up their positions and facing directions. To have a layout suggested before placing any, use Run → *Suggest a speaker layout*: choose the speaker (a type from the model, or any of the library with *Library…*), the targets and the rooms. It opens as a new area, "Area 1 (suggested)", with its results, and *Place in Revit* on the Results page puts its speakers into the model.
3. **Add the speakers and look at the room** — *Add all on this floor* on the Speakers page, then *Choose…* which speaker each type is. The Room page starts from good values: change the noise, the surfaces or the ceiling heights you know. How close the listening points are is under *Details*.
4. **Calculate** — the Run page says whether everything is ready and has a button for each thing that is not. The plugin then computes SPL and STI at every grid point on a background thread with a live progress bar.
5. **Switch visualization modes** — choose broadband SPL, any octave band, or STI. The heatmap updates in-place without re-running the analysis.
6. **Read the plan** — each colour covers the dB (or STI) range in the legend. Choose *Requirements* above the plan to see which rooms pass and why the others do not.
7. **Add areas** — the Area bar above the pages adds, duplicates, renames and deletes areas; every page edits the area chosen there. *All areas* on the Run page calculates them in turn.
8. **Check the rooms** — Results says first whether it works: how many rooms need work and, for each of them, what is wrong and how much is missing. *Requirements…* changes the limits.
9. **Compare two layouts** — duplicate the area, change its speakers and run it. Results → *Compare with another layout* then says whether the change helped, room by room; choose *Side by side* or *Difference* for the plan.
10. **Create the report** — Results → *Create PDF report…*: tick areas and rooms, choose contents, requirements and project details, check the pages in the preview and save the PDF.

## Project Structure

```
Commands/          Revit IExternalCommand entry point
Compute/           Pure-C# acoustic math (SPLCalculator, STICalculator, JobRunner)
Domain/            Data models (AcousticJobInput/Output, ComputeWall, ReceiverPoint, AnalysisArea, …)
IO/                JSON job serialisation, file logger, settings store, project files (areas)
Report/            Report content (room statistics, criteria, plan figures, EN/ET text) — Revit- and Skia-free
Report/Pdf/        SkiaSharp painter: pages for the PDF, the dialog preview and the harness PNGs
Revit/             Revit API helpers (data collector, dispatcher, compat shims)
UI/                WPF panel (MainWindow, MainViewModel, converters, themes)
Visualization/     The picture of a result and its painters, shared by the viewer, Revit and the report; FilledRegionRenderer places it in a view
Assets/            Ribbon icons (black for the light Revit theme, white for the dark one)
Properties/        AssemblyInfo, application settings
```

## Building

Requirements:
- Visual Studio 2022 or `dotnet` SDK 8+
- Revit 2024 installed at `E:\Autodesk\Revit 2024\` (for net48 references)
- Revit 2026 installed at `E:\Revit 2026\` (for net8.0-windows references)

```powershell
dotnet build SoundCalcs.csproj -c Release
```

Output lands in `C:\Users\<you>\OneDrive\Desktop\DevDlls\SoundCalcs\`.  
Copy `SoundCalcs.dll` (net48 build) to your Revit add-ins folder and register it with a `.addin` manifest.

## Testing

The calculations and both heatmap renderers can be tested headless, without Revit:

```bash
scripts/selftest.sh   # unit tests + plugin compile check + scenario harness with PNG heatmaps
```

See [TESTING.md](TESTING.md) for the scenario harness, custom scene specs and replaying saved jobs.

## Dependencies

| Package | Purpose |
|---------|---------|
| Costura.Fody | Merges all NuGet DLLs into the single output assembly |
| MaterialDesignThemes | WPF UI styling |
| Newtonsoft.Json | Job serialisation |
| ricaun.Revit.UI | Ribbon registration helper |
