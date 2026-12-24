using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Report;
using SoundCalcs.Visualization;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>
    /// The results as they are shown: the list of rooms (whether each one meets the project's criteria), the picture on the plan
    /// and its legend, and drawing it in Revit.
    /// </summary>
    public partial class MainViewModel
    {
        // The job the results shown came from (its speakers and noise are needed to judge the rooms), and the running one
        private AcousticJobInput _lastInput, _runningInput;

        private RoomResultList _roomResults;
        /// <summary>The rooms of the results shown; null when there are none or their inputs are gone.</summary>
        public RoomResultList RoomResults
        {
            get => _roomResults;
            private set
            {
                _roomResults = value;
                OnPropertyChanged(nameof(RoomResults));
                OnPropertyChanged(nameof(HasRoomResults));
            }
        }

        public bool HasRoomResults => _roomResults != null;

        /// <summary>Shows a job's results on the plan and the Results page (null, null = no results).</summary>
        private void ShowResults(AcousticJobInput input, AcousticJobOutput output)
        {
            _lastInput = output == null ? null : input;
            LastOutput = output;
            RefreshRoomResults();
        }

        /// <summary>Judges the rooms again: new results, or the criteria were changed in the report dialog.</summary>
        public void RefreshRoomResults()
        {
            try
            {
                RoomResults = RoomResultList.Build(_lastInput, _lastOutput, _project?.Criteria);
            }
            catch (Exception ex)
            {
                FileLogger.Log($"The rooms could not be judged: {ex}");
                RoomResults = null;
            }
            ShowPicture();
        }

        // ------------------------------------------------------------------ the picture

        private PlanPicture _picture;
        private bool _pictureIsCurrent;

        /// <summary>What the plan shows of the results; null without results. Made when it is asked for.</summary>
        public PlanPicture Picture
        {
            get
            {
                if (_pictureIsCurrent) return _picture;
                try
                {
                    _picture = HasResults ? MakePicture(EnglishTexts) : null;
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"The plan's picture could not be made: {ex}");
                    _picture = null;
                }
                _pictureIsCurrent = true;
                return _picture;
            }
        }

        private static readonly ReportText EnglishTexts = new ReportText(ReportLanguage.English);

        private PlanPicture MakePicture(ReportText text) => ShowsCriteria
            ? PlanPicture.OfCriteria(_lastInput, _lastOutput, _roomResults.Assessments, _project?.Criteria, text)
            : PlanPicture.Of(_lastInput, _lastOutput, _selectedVisualizationMode, null, UseMinSplThreshold ? MinSplThreshold : (double?)null, text);

        private bool ShowsCriteria => _selectedDisplay == PlanDisplay.Criteria && HasRoomResults;

        /// <summary>The results, the quantity or the criteria are others: the plan and its legend follow.</summary>
        private void ShowPicture()
        {
            _pictureIsCurrent = false;
            OnPropertyChanged(nameof(Picture));
            OnPropertyChanged(nameof(LegendItems));
            OnPropertyChanged(nameof(VisualizationModeTitle));
            OnPropertyChanged(nameof(VisualizationModeDescription));
        }

        private PlanDisplay _selectedDisplay = PlanDisplay.Colours;
        /// <summary>How the plan and the Revit view show the results.</summary>
        public PlanDisplay SelectedDisplay
        {
            get => _selectedDisplay;
            set
            {
                if (_selectedDisplay == value) return;
                bool criteria = ShowsCriteria;
                _selectedDisplay = value;
                OnPropertyChanged(nameof(SelectedDisplay));
                if (criteria || ShowsCriteria) ShowPicture();
                else OnPropertyChanged(nameof(LegendItems));
            }
        }

        public KeyValuePair<PlanDisplay, string>[] AvailableDisplays { get; } =
        {
            new KeyValuePair<PlanDisplay, string>(PlanDisplay.Colours, "Colours with isolines"),
            new KeyValuePair<PlanDisplay, string>(PlanDisplay.Isolines, "Isolines"),
            new KeyValuePair<PlanDisplay, string>(PlanDisplay.Values, "Values"),
            new KeyValuePair<PlanDisplay, string>(PlanDisplay.Criteria, "Criteria")
        };

        /// <summary>The colours on the plan, highest value first; empty for isolines, which carry their values.</summary>
        public List<LegendItem> LegendItems => _selectedDisplay == PlanDisplay.Isolines || Picture == null ? new List<LegendItem>()
            : Picture.Legend.Select(e => new LegendItem
            {
                ColorValue = System.Windows.Media.Color.FromRgb(e.Color.R, e.Color.G, e.Color.B),
                Label = e.Note.Length > 0 ? e.Label + "  " + e.Note : e.Label
            }).ToList();

        // ------------------------------------------------------------------ in Revit

        /// <summary>
        /// Draws what the plan shows in the active Revit plan view, or (<paramref name="inOwnView"/>) in a copy of it that is only
        /// for this result. Texts are in the report's language, since the view goes on a sheet.
        /// </summary>
        public void VisualizeResults(bool inOwnView = false)
        {
            if (!HasResults || Picture == null)
            {
                StatusMessage = "No results to draw.";
                return;
            }
            var text = new ReportText(_project?.ReportOptions?.Language ?? ReportLanguage.English);
            string area = _project?.ActiveArea?.Name ?? "";
            string what = ShowsCriteria ? text.CriteriaPicture : ReportText.ModeShort(_selectedVisualizationMode);
            var drawing = new PlanDrawing
            {
                Picture = MakePicture(text), Display = _selectedDisplay, Title = what,
                Notes = new List<string> { area, string.Format(text.PointsEvery, Picture.Spacing) },
                Speakers = SpeakerGroups.SelectMany(g => g.GetGroup().Instances).Select(s => new Vec2(s.Position.X, s.Position.Y)).ToList(),
                Output = _lastOutput, Mode = _selectedVisualizationMode, MinSplThreshold = UseMinSplThreshold ? MinSplThreshold : (double?)null
            };
            StatusMessage = "Drawing in Revit...";

            _dispatcher.Enqueue(uiApp =>
            {
                try
                {
                    var uiDoc = uiApp.ActiveUIDocument;
                    Document doc = uiDoc?.Document;
                    View view = doc?.ActiveView;
                    if (view == null)
                    {
                        SetStatusFromRevitThread("No active view found.");
                        return;
                    }
                    string note = inOwnView
                        ? _renderer.RenderInOwnView(doc, view, $"SoundCalcs – {area} – {what}", drawing, out view)
                        : _renderer.Render(doc, view, drawing);
                    if (inOwnView) uiDoc.ActiveView = view;
                    SetStatusFromRevitThread($"{what} drawn in '{view.Name}'" + (note == null ? "" : ". " + note));
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Drawing in Revit failed: {ex}");
                    SetStatusFromRevitThread(ex is InvalidOperationException ? ex.Message : $"Drawing in Revit failed: {ex.Message}");
                }
            });
        }
    }
}
