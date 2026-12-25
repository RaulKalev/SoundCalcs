# SoundCalcs — notes for Claude

Revit plugin (net48 + net8.0-windows, WPF). Acoustic math is Revit-free in `Compute/` and `Domain/`. A result looks the same in the viewer, the Revit view and the report: `Visualization/PlanPicture.cs` makes the picture (`ColourBands.cs` the colours, `PlanRefiner.cs` the values between points), `PlanPainter.cs` / `LegendPainter.cs` / `PlanSheet.cs` draw it with SkiaSharp; `Visualization/HeatmapMath.cs` has the grid, contour and range math. Report content is Revit- and Skia-free in `Report/`; `Report/Pdf/` paints it with SkiaSharp (PDF, dialog preview, harness PNGs). A project's areas live in `%AppData%\RK Tools\SoundCalcs\projects\` (`IO/ProjectStore.cs`); `MainViewModel` shows one area at a time (`ApplyArea` / `CaptureArea`). Walls come from the models: `Revit/ModelWallReader.cs` only reads each model (`WallSource`); what is a wall, and what several models hold in common, is decided Revit-free in `Domain/ModelWallBuilder.cs` and `Domain/WallMerge.cs`, and at which height each wall is cut (part of a storey can lie half a floor up) in `Domain/FloorCut.cs`, so new rules go there with a test (`WallModelsTests`) and are seen in the `wall_models` scenario.

## Verifying changes (no Revit / Windows needed)

Run `scripts/selftest.sh`. See TESTING.md for details.

- `dotnet test SoundCalcs.Tests` runs the unit tests.
- `python3 scripts/xamlcheck.py` checks the XAML (keys, styles, handlers, bindings, icons). Run it after editing any `.xaml`, before the compile check.
- `dotnet build SoundCalcs.CompileCheck -p:EnableWindowsTargeting=true` compiles all plugin C# for both targets. Run it after touching anything under `UI/`, `Revit/`, `Visualization/` or `Commands/`. If you add an `x:Name` that code-behind uses, add it to `SoundCalcs.CompileCheck/XamlStubs.cs`.
- `dotnet run -c Release --project SoundCalcs.Harness -- --out harness-output --report` runs the scenario checks and writes `report.md`, PNGs and each scenario's PDF report with one PNG per page. **Look at the PNGs** (Read tool) after changing calculations, rendering or the report, because some bugs only show up visually (streaks, blocky patches, wrong orientation, overlapping labels, clipped tables).

Before changing a calculation, run the harness first to get a baseline. If you fix a known FAIL/WARN, check that it turns green and that nothing else regresses.

## Conventions

- Plugin code must stay C# compatible with net48 (no records/init-only setters).
- The main `SoundCalcs.csproj` globs `**/*.cs`. New side projects must be excluded there, as `SoundCalcs.Tests`, `SoundCalcs.Harness` and `SoundCalcs.CompileCheck` are.
- UI follows the Sentinel design language (docs/design.md): colours only as `DynamicResource` palette keys from `UI/Themes/DarkTheme.xaml` / `LightTheme.xaml` (add new keys to both and to `ThemeManager.BuildHighContrast`), sizes and type from `Tokens.xaml`, control styles from `SoundCalcsStyles.xaml`. `AcousticViewerControl` must use `DynamicResource` (it loads before it joins the window).
- Keep new job-building logic in `Domain/JobInputBuilder.cs` and rendering decisions in `HeatmapMath` or `PlanPicture` so the harness exercises them. Report content decisions go in `Report/` (builder, figures, criteria), not in the painter or the dialog.
- The picture must not show detail that was not calculated: no value between points outside of theirs, no blending through walls, nothing far from a point (`PlanPictureTests`).
- The products in `Domain/SpeakerCatalogue.cs` are copied from the makers' data sheets: never add or change one without the sheet's version, date and address, and leave a value out rather than guess it.
- The library's own speakers (`IO/SpeakerLibraryStore.cs`) can lie in a folder several people use at once: one file per speaker, and `Save` writes only what differs between before and after. Never write the whole list back, never write when the folder can't be read, and keep paths inside the folder relative. Nobody's folder goes into the code. Product pictures (`IO/SpeakerPictures.cs`) lie in the same folder, not in the repository. `SpeakerKind` is stored as a number: append only.
- What the window does by itself (following the model's speakers, calculating again) is in `UI/ViewModels/MainViewModel.Automatic.cs`; both choices are the user's and start off. An automatic run must always give way to the user: use `CanEditAreas` / `IsUserRun` for what only a run the user started should block, `IsRunning` for what any run blocks, and `SayByItself` for messages nobody asked for (they must not take an Undo away).
- A speaker's opening angles are per plane: `SpeakerProfileMapping.VerticalAngleByBandDeg` is null while both are alike. Only wall-mounted types are calculated with both (`Compute/TwoPlaneProvider.cs`); where one angle is needed use `MeanCoverageDeg()`, never the horizontal one alone.
- New per-area state must be written in `CaptureArea` and read in `ApplyArea` (and hashed in `AreaFingerprint` if it changes results).
