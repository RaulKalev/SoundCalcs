using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Revit;
using SoundCalcs.UI.Language;

namespace SoundCalcs.UI.ViewModels
{
    // "Place in Revit" on the Results page: the suggested speakers become real ones of the model.
    public partial class MainViewModel
    {
        private PlaceOptionsViewModel _placeOptions;
        public PlaceOptionsViewModel PlaceOptions => _placeOptions ?? (_placeOptions = new PlaceOptionsViewModel(
#if NET48
            readsTiles: false));
#else
            readsTiles: true));
#endif

        // The area whose model data the options have
        private string _placeOptionsArea;
        private SoundCalcsProject _placeOptionsProject;
        private bool _placeOptionsRead;
        private bool _placing;

        private string _placedText = "";
        /// <summary>What was placed last in the shown area and what did not go as asked; empty = nothing.</summary>
        public string PlacedText
        {
            get => _placedText;
            private set { _placedText = value; OnPropertyChanged(nameof(PlacedText)); }
        }

        private void RefreshPlaceOptions()
        {
            if (_loading) return;
            string area = _project?.ActiveArea?.Id;
            if (_placeOptionsArea != area)
            {
                PlaceOptions.ForgetModel(anotherProject: _placeOptionsProject != _project);
                _placeOptionsArea = area;
                _placeOptionsProject = _project;
                _placeOptionsRead = false;
                PlacedText = "";
            }
            PlaceOptions.Update(SpeakerGroups.Select(g => g.GetGroup()), RoomRows.Select(r => r.Room), SpeakerLibraryEntries, SpeakerCategoryLabel);
            if (_placeOptionsRead || !PlaceOptions.HasSuggested) return;
            _placeOptionsRead = true;
            ReadPlaceOptions();
        }

        /// <summary>Reads which speaker types the model has and which speakers stand where the suggested ones go.</summary>
        public void ReadPlaceOptions()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null || _placing || !PlaceOptions.HasSuggested || !FromCurrentProject(_layoutProjectKey, _layoutProjectName, "floor", out _)) return;
            try
            {
                BuiltInCategory category = RevitDataCollector.ParseCategory(SpeakerCategoryName);
                var families = new HashSet<string>(SpeakerGroups.Select(g => g.FamilyName));
                List<SpeakerInstance> inModel = new RevitDataCollector(doc).FindSpeakers(category, families, AbLineParameterName, out _);
                PlaceOptions.SetModel(new SpeakerPlacer(doc, null).Types(category, families),
                    SpeakerPlacement.StandingThere(SpeakerGroups.Select(g => g.GetGroup()), RoomRows.Count > 0 ? RoomRows.Select(r => r.Room).ToList() : RoomsWithSettings(), inModel)
                        .Select(s => s.ElementId).ToList());
            }
            catch (Exception ex)
            {
                FileLogger.Log($"The model's speaker types could not be read: {ex}");
            }
        }

        /// <summary>
        /// Lets the user click two opposite corners of a ceiling tile in the plan, for one room after another until Esc.
        /// </summary>
        public void ShowTile(Action hideWindow, Action showWindow)
        {
            UIDocument uidoc = _uiApp.ActiveUIDocument;
            if (uidoc == null) { SayProblem(NoModel); return; }
            List<RoomPolygon> rooms = RoomsWithSettings();
            const ObjectSnapTypes snap = ObjectSnapTypes.Endpoints | ObjectSnapTypes.Intersections;
            Vec2 Pick(string prompt)
            {
                XYZ p = uidoc.Selection.PickPoint(snap, UiText.T(prompt));
                return new Vec2(UnitConversion.FtToM(p.X), UnitConversion.FtToM(p.Y));
            }

            int shown = 0;
            string problem = null;
            TileGrid last = null;
            hideWindow();
            try
            {
                while (problem == null)
                {
                    Vec2 a = Pick(shown == 0 ? "Click a corner of a ceiling tile. Press Esc to cancel." : "Click a corner of a tile in another room. Press Esc when done.");
                    Vec2 b = Pick("Click the opposite corner of the same tile.");
                    Vec2 middle = (a + b) * 0.5;
                    RoomPolygon room = rooms.FirstOrDefault(r => r.ContainsPoint(middle));
                    if (room == null) { problem = "That tile is in no room of this area."; break; }
                    TileGrid tiles = TileGrid.FromCorners(a, b, room, out problem);
                    if (tiles == null) break;
                    PlaceOptions.Show(last = tiles, room, middle);
                    shown++;
                    FileLogger.Log($"Tiles shown in '{room.Name}': {tiles.SizeText}, turned {tiles.TurnDeg:F1}°");
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
            catch (Exception ex)
            {
                problem = "Open the floor's plan or ceiling plan to click a tile in" + (ex is Autodesk.Revit.Exceptions.InvalidOperationException ? "." : $" ({ex.Message}).");
            }
            showWindow();
            if (problem != null) SayProblem(problem);
            else StatusMessage = shown == 0 ? "No tile was shown." : $"Tiles of {last.SizeText} shown in {PageSummaries.Count(shown, "room")}.";
        }

        /// <summary>Places the suggested speakers of the shown area in the model, as chosen in <see cref="PlaceOptions"/>.</summary>
        public void PlaceSuggested()
        {
            if (_project == null || !CanEditAreas) return;
            if (PlaceOptions.BlockedReason != null) ReadPlaceOptions();       // a family loaded a moment ago
            if (PlaceOptions.BlockedReason != null)
            {
                PlaceOptions.IsOpen = true;
                SayProblem(PlaceOptions.BlockedReason);
                return;
            }
            if (!FromCurrentProject(_layoutProjectKey, _layoutProjectName, "floor", out string why)) { SayProblem(why); return; }

            var request = new PlacementRequest
            {
                Groups = CurrentSpeakers(), Rooms = RoomsWithSettings(), TypeIds = PlaceOptions.TypeIds(),
                InTiles = PlaceOptions.InTiles, ShownTiles = PlaceOptions.ShownTiles.ToList(), Replaced = PlaceOptions.ToDelete, AbLineParameterName = AbLineParameterName
            };
            string areaId = _project.ActiveArea.Id;
            CurrentProject(out string projectKey, out _);
            SetPlacing(true);
            PlacedText = "";
            _placed = null;
            StatusMessage = "Placing the speakers in Revit...";
            _dispatcher.Enqueue(app =>
            {
                PlacementResult result = null;
                string problem = null;
                try
                {
                    Document doc = app.ActiveUIDocument?.Document;
                    CurrentProject(out string keyNow, out _);
                    if (doc == null || !string.Equals(keyNow, projectKey, StringComparison.OrdinalIgnoreCase)) problem = "Another project is open in Revit now. Nothing was placed.";
                    else
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        result = new SpeakerPlacer(doc, doc.ActiveView).Place(request);
                        if (_placedWatcher == null) _placedWatcher = new ModelWatcher(app.Application, PlacedInModel, PlacedChanged);
                        FileLogger.Log($"Placed {result.Placed.Count} speakers in {watch.Elapsed.TotalSeconds:F1} s as {string.Join(", ", result.PlacedAs.Values.Distinct())}: " +
                            $"{result.Plan.InTiles} in tiles, {result.Deleted.Count} old ones deleted. {result.Plan.Notes}");
                    }
                }
                catch (PlacingRefusedException ex) { problem = ex.Message; }
                catch (Exception ex)
                {
                    FileLogger.Log($"Placing the speakers failed: {ex}");
                    problem = $"The speakers could not be placed: {ex.Message}";
                }
                _uiDispatcher?.Invoke(() =>
                {
                    SetPlacing(false);
                    if (result == null) SayProblem(problem);
                    else if (_project?.Find(areaId) != null && SwitchArea(areaId)) TakePlaced(result);
                });
            });
        }

        private void SetPlacing(bool placing)
        {
            _placing = placing;
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(CanEditAreas));
            OnPropertyChanged(nameof(CanStartLongRun));
            OnPropertyChanged(nameof(CanDeleteArea));
        }

        /// <summary>The placed speakers take the place of the suggested ones in the list, and the area is calculated with them as they stand.</summary>
        private void TakePlaced(PlacementResult result)
        {
            var before = SpeakerGroups.ToList();
            var beforeIds = _pickedSpeakerIds.ToList();
            string key = _speakersProjectKey, name = _speakersProjectName;

            ApplySpeakerGroups(SpeakerPlacement.Swap(before.Select(g => g.GetGroup()), result.PlacedAs, result.Placed, result.Deleted));
            MarkSpeakersFromCurrentProject();
            SaveSettingsCore();
            RefreshPreflight();
            UpdateRoomRows();
            var ids = result.Placed.Select(s => s.ElementId).ToList();
            _placed = new PlacedLayout
            {
                AreaId = _project.ActiveArea.Id, Model = _projectDocument, Ids = ids, Deleted = result.Deleted, After = CurrentSpeakers(),
                Before = before, BeforeIds = beforeIds, ProjectKey = key, ProjectName = name
            };

            int placed = result.Placed.Count, inTiles = result.Plan.InTiles;
            string text = PageSummaries.Count(placed, "speaker") + " placed in Revit" +
                (inTiles == 0 ? "" : inTiles < placed ? $", {inTiles} of them in ceiling tiles" : placed == 1 ? ", in a ceiling tile" : ", all in ceiling tiles") + ".";
            if (result.Deleted.Count > 0) text += $" {PageSummaries.Count(result.Deleted.Count, "old one")} deleted.";
            if (result.Plan.Notes.Length > 0) text += " " + result.Plan.Notes;
            if (result.WithoutLine > 0) text += $" The line could not be written to {result.WithoutLine}: check the parameter on the Speakers page.";
            // What was deleted comes back only by Revit's own Undo, which takes the new ones away too
            if (result.Deleted.Count > 0) text += " One Undo in Revit takes everything back.";
            PlacedText = text;
            if (result.Deleted.Count > 0) StatusMessage = text;
            else OfferUndo(text, "Remove them", () => RemovePlaced(ids, before, beforeIds, key, name));
            CalculatePlaced();
        }

        private void RemovePlaced(List<int> ids, List<SpeakerGroupViewModel> before, List<int> beforeIds, string key, string name)
        {
            StatusMessage = "Removing the speakers from Revit...";
            string areaId = _project?.ActiveArea?.Id;
            _placed = null;
            CurrentProject(out string projectKey, out _);
            _dispatcher.Enqueue(app =>
            {
                string problem = null;
                int removed = 0;
                try
                {
                    CurrentProject(out string keyNow, out _);
                    if (!string.Equals(keyNow, projectKey, StringComparison.OrdinalIgnoreCase)) problem = "Another project is open in Revit now. Nothing was removed.";
                    else removed = new SpeakerPlacer(app.ActiveUIDocument.Document, null).Remove(ids);
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Removing the placed speakers failed: {ex}");
                    problem = ex is PlacingRefusedException ? ex.Message : $"The speakers could not be removed: {ex.Message}";
                }
                _uiDispatcher?.Invoke(() =>
                {
                    if (problem != null) { SayProblem(problem); return; }
                    if (_project?.ActiveArea?.Id != areaId) return;
                    PlacedText = "";
                    RestoreSpeakers(before, beforeIds, key, name);
                    StatusMessage = $"{PageSummaries.Count(removed, "speaker")} removed from Revit. The layout is a suggestion again.";
                    CalculatePlaced();
                });
            });
        }

        // ---- Undo in Revit ----

        /// <summary>What was placed last, and the speaker list before and after it.</summary>
        private class PlacedLayout
        {
            public string AreaId, ProjectKey, ProjectName;
            public Document Model;
            public List<int> Ids, Deleted, BeforeIds;
            public List<SpeakerTypeGroup> After;
            public List<SpeakerGroupViewModel> Before;
        }

        private PlacedLayout _placed;
        private ModelWatcher _placedWatcher;

        private ModelInterest PlacedInModel() => _closed || _placed == null ? null
            : new ModelInterest { Document = _placed.Model, ElementIds = new HashSet<int>(_placed.Ids), Category = RevitDataCollector.ParseCategory(SpeakerCategoryName) };

        /// <summary>Called by Revit when something changed near the placed speakers: taken back is when they are gone and the old ones are there.</summary>
        private void PlacedChanged()
        {
            PlacedLayout placed = _placed;
            bool Exists(int id) => placed.Model.GetElement(RevitCompat.ToElementId(id)) != null;
            if (placed == null || placed.Ids.Any(Exists) || !placed.Deleted.All(Exists)) return;
            _uiDispatcher?.BeginInvoke(new Action(() => TakeBack(placed)));
        }

        /// <summary>The user undid the placing in Revit: the list holds the suggestion again, unless it was changed after the placing.</summary>
        private void TakeBack(PlacedLayout placed)
        {
            if (_closed || _placed != placed) return;
            _placed = null;
            if (_project?.ActiveArea?.Id != placed.AreaId) return;
            PlacedText = "";
            if (!CanEditAreas || !ModelSync.SameSpeakers(placed.After, CurrentSpeakers())) return;
            RestoreSpeakers(placed.Before, placed.BeforeIds, placed.ProjectKey, placed.ProjectName);
            StatusMessage = "The placed speakers are gone from Revit. The layout is a suggestion again.";
            CalculatePlaced();
        }

        private List<SpeakerTypeGroup> CurrentSpeakers()
        {
            foreach (SpeakerGroupViewModel g in SpeakerGroups) g.GetMapping();   // stamps the type key on the mapping
            return SpeakerGroups.Select(g => g.GetGroup().Clone()).ToList();
        }

        /// <summary>The speakers stand a little elsewhere than the results were calculated for. Gives way to whatever the user does.</summary>
        private void CalculatePlaced()
        {
            if (!IsRunning && CanRun && !IsActiveAreaCurrent) StartJob(CalculationQuality.Full, automatic: true);
        }
    }
}
