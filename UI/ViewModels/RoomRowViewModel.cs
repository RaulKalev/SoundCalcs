using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>One room of the area in the Room page's table: its ceiling height and material and background noise.</summary>
    public class RoomRowViewModel : INotifyPropertyChanged
    {
        public const string SameAsArea = "As area";
        public const string CustomNoise = "Custom";
        public const double MinHeightM = 1.5, MaxHeightM = 60;

        /// <summary>The noise choices of a room: the area's, typed values, or a standard curve.</summary>
        public static readonly List<string> AllNoiseChoices =
            new[] { SameAsArea, CustomNoise }.Concat(NoisePresets.All.Select(p => p.Name)).ToList();

        private readonly Action _changed;
        private string _shown;

        /// <param name="areaNoise">The area's noise, the starting point for typed values.</param>
        /// <param name="changed">Called after an edit, so the heights are worked out again and the area is saved.</param>
        public RoomRowViewModel(RoomSettings settings, RoomPolygon room, Func<double[]> areaNoise, double minNoise, double maxNoise, Action changed)
        {
            Settings = settings;
            Room = room;
            _changed = changed;
            _areaNoise = areaNoise;
            RoomNoise = new BandFields(() => Settings.BackgroundNoiseByBand, v => SetNoise(v), minNoise, maxNoise, "dB", areaNoise);
            _shown = Shown();
        }

        private readonly Func<double[]> _areaNoise;

        public RoomSettings Settings { get; }

        /// <summary>The room as the calculation sees it, with its height worked out.</summary>
        public RoomPolygon Room { get; private set; }

        public string RoomName => Report.PlanFigureBuilder.RoomDisplayName(Room.Name, UiText.ReportWords);
        public string FloorAreaText => Room.EffectiveAreaM2.ToString("F0", CultureInfo.InvariantCulture) + " m²";

        /// <summary>The height the calculation uses; typing one replaces it, clearing the cell goes back to automatic.</summary>
        public string CeilingText
        {
            get => (Room.CeilingHeightM > 0.5 ? Room.CeilingHeightM : Compute.SPLCalculator.DefaultCeilingHeightM)
                .ToString("0.0#", CultureInfo.InvariantCulture);
            set
            {
                string text = (value ?? "").Trim().Replace(',', '.');
                if (text == CeilingText) return;   // the cell was opened and left again
                double? entered = null;
                if (text.Length > 0)
                {
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        throw new ArgumentException("Enter a number, or clear the cell for the automatic height.");
                    if (!(v >= MinHeightM && v <= MaxHeightM))
                        throw new ArgumentException("Enter a height from 1.5 to 60 m, or clear the cell for the automatic height.");
                    entered = v;
                }
                Settings.CeilingHeightM = entered;
                _changed();
            }
        }

        /// <summary>Where the height came from, as the cell's tooltip.</summary>
        public string CeilingSourceTip
        {
            get
            {
                switch (Room.CeilingSource)
                {
                    case CeilingHeightSource.Entered: return "The height you typed. Clear the cell for the automatic height.";
                    case CeilingHeightSource.ModelCeiling: return "The ceiling above the room in the model";
                    case CeilingHeightSource.ModelSlab: return "The floor or roof above the room in the model";
                    case CeilingHeightSource.RevitRoom: return "The upper limit of the Revit room";
                    case CeilingHeightSource.Speakers:
                        // The model has something higher: a missing suspended ceiling, or speakers hanging in a tall room
                        return Settings.ModelHeightM > Room.CeilingHeightM + 0.3 && Settings.ModelHeightSource == CeilingHeightSource.ModelSlab
                            ? "The highest ceiling speaker. The floor or roof above is at " + Settings.ModelHeightM.Value.ToString("0.0#", CultureInfo.InvariantCulture) + " m."
                            : "The highest ceiling speaker";
                    default: return "Not found in the model and no ceiling speaker: 3 m is assumed";
                }
            }
        }

        /// <summary>A height nobody gave, which the results depend on.</summary>
        public bool IsHeightAssumed => Room.CeilingSource == CeilingHeightSource.Assumed;

        // ---- Material ----

        public const string AutomaticMaterial = "Automatic";
        private const string AsAbove = "as chosen above";

        /// <summary>
        /// The automatic material, by its name while it counts, then every material there is. The first goes back to automatic.
        /// </summary>
        public List<string> MaterialChoices =>
            new[] { Settings.CeilingSurface.HasValue ? AutomaticMaterial : AutomaticText }
                .Concat(SurfaceMaterialCatalog.CeilingOptions.Select(o => o.DisplayName)).ToList();

        private string AutomaticText => Room.CeilingParts == null ? "As chosen above"
            : SurfaceMaterialCatalog.CeilingText(Room.CeilingParts, AsAbove) + " (model)";

        /// <summary>What the room's ceiling is made of: read from the model or the area's, unless chosen here.</summary>
        public string MaterialChoice
        {
            get => Settings.CeilingSurface.HasValue ? SurfaceMaterialCatalog.CeilingName(Settings.CeilingSurface.Value) : AutomaticText;
            set
            {
                if (value == null || value == MaterialChoice) return;   // null while the list is being replaced
                Settings.CeilingSurface = SurfaceMaterialCatalog.CeilingOptions.FirstOrDefault(o => o.DisplayName == value)?.Preset;
                _changed();
            }
        }

        /// <summary>Where the selected room's height and material come from, under the table.</summary>
        public string CeilingDetail
        {
            get
            {
                string height = "Height: " + SurfaceMaterialCatalog.InSentence(CeilingSourceTip);
                string material;
                if (Settings.CeilingSurface.HasValue) material = UiText.T("chosen for this room");
                else if (Room.CeilingParts != null)
                    material = (Room.CeilingSurfaceSource == CeilingSurfaceSource.RoomFinish ? UiText.T("the Revit room's ceiling finish") + ", " : "") +
                        string.Join(", ", Room.CeilingParts.Select(p => (string.IsNullOrEmpty(p.Name) ? UiText.T("without a name") : p.Name) + ": " +
                            UiText.T(p.Surface.HasValue ? SurfaceMaterialCatalog.InSentence(SurfaceMaterialCatalog.CeilingName(p.Surface.Value)) : AsAbove) +
                            (Room.CeilingParts.Count > 1 ? " (" + (100 * p.Share).ToString("F0", CultureInfo.InvariantCulture) + " %)" : "")));
                else if (Settings.ModelCeiling == null) material = UiText.T("not found in the model, so it is as chosen above");
                else if (!Settings.ModelCeilingCounts(Room.CeilingHeightM))
                    material = UiText.T("the model has no ceiling at this height, only the floor or roof above it, so it is as chosen above");
                else material = string.Join(", ", Settings.ModelCeiling.Select(p => string.IsNullOrEmpty(p.Name) ? UiText.T("without a name") : p.Name)) + ", " + UiText.T(AsAbove);
                return height.TrimEnd('.') + ".\nMaterial: " + material + ".";
            }
        }

        public List<string> NoiseChoices => AllNoiseChoices;

        public string NoiseChoice
        {
            get => Settings.BackgroundNoiseByBand == null ? SameAsArea
                : NoisePresets.Match(Settings.BackgroundNoiseByBand)?.Name ?? CustomNoise;
            set
            {
                if (value == null || value == NoiseChoice) return;
                SetNoise(value == SameAsArea ? null
                    : NoisePresets.Find(value)?.Bands ?? Settings.BackgroundNoiseByBand ?? _areaNoise());
                RoomNoise.Refresh();
            }
        }

        /// <summary>The room's own noise per band; empty while it follows the area.</summary>
        public BandFields RoomNoise { get; }

        private void SetNoise(double[] bands)
        {
            Settings.BackgroundNoiseByBand = (double[])bands?.Clone();
            Raise(nameof(NoiseChoice));
            _changed();
        }

        /// <summary>Takes the room as found again and updates the cells whose text changed (an open cell stays as typed).</summary>
        public void Update(RoomPolygon room)
        {
            Room = room;
            string now = Shown();
            if (now == _shown) return;
            _shown = now;
            Raise(nameof(RoomName));
            Raise(nameof(FloorAreaText));
            Raise(nameof(CeilingText));
            Raise(nameof(CeilingSourceTip));
            Raise(nameof(IsHeightAssumed));
            Raise(nameof(MaterialChoices));
            Raise(nameof(MaterialChoice));
            Raise(nameof(CeilingDetail));
        }

        private string Shown() => string.Join("|", RoomName, FloorAreaText, CeilingText, CeilingSourceTip, MaterialChoice, CeilingDetail);

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
