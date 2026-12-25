using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>One room of the area in the Room page's table: its ceiling height and background noise.</summary>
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

        /// <summary>Where the height came from.</summary>
        public string CeilingSourceText
        {
            get
            {
                switch (Room.CeilingSource)
                {
                    case CeilingHeightSource.Entered: return "Typed";
                    case CeilingHeightSource.ModelCeiling: return "Ceiling";
                    case CeilingHeightSource.ModelSlab: return "Slab above";
                    case CeilingHeightSource.RevitRoom: return "Revit room";
                    case CeilingHeightSource.Speakers: return "Speakers";
                    default: return "Assumed";
                }
            }
        }

        /// <summary>The same in full, as the cell's tooltip.</summary>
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
            Raise(nameof(CeilingSourceText));
            Raise(nameof(CeilingSourceTip));
        }

        private string Shown() => string.Join("|", RoomName, FloorAreaText, CeilingText, CeilingSourceText, CeilingSourceTip);

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
