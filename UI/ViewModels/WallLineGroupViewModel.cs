using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;

namespace SoundCalcs.UI.ViewModels
{
    public class WallLineGroupViewModel : INotifyPropertyChanged
    {
        private readonly WallLineGroup _group;

        public WallLineGroupViewModel(WallLineGroup group)
        {
            _group = group;
            Insulation = new BandFields(() => _group.EffectiveInsulation, SetInsulation,
                WallInsulation.MinDb, WallInsulation.MaxDb, "dB", () => _group.EffectiveInsulation);
        }

        public string LineStyleName => _group.LineStyleName;

        /// <summary>The name in the window's language; the model's own part of it stays.</summary>
        public string ShownName => _group.ShownName(UiText.T);

        /// <summary>The full name, and the models the walls were found in.</summary>
        public string SourceTip => ShownName + (_group.SegmentCount == 1 ? "\n1 piece" : $"\n{_group.SegmentCount} pieces") +
            (_group.Models == null || _group.Models.Count == 0 ? "" : $", from {string.Join(", ", _group.Models)}");

        /// <summary>The metres of wall, for sorting too.</summary>
        public double LengthM => _group.TotalLengthM;
        public string LengthText => (LengthM < 10 ? FormattableString.Invariant($"{LengthM:F1}") : $"{LengthM:F0}") + " m";

        /// <summary>The wall type is a guess the user has not looked at.</summary>
        public bool NeedsCheck => _group.NeedsCheck;

        /// <summary>The height and insulation in short, for the folded row.</summary>
        public string Summary => PageSummaries.SelectedWall(_group);

        /// <summary>The user says the guessed type is right, or takes that back.</summary>
        public void Confirm(bool right)
        {
            _group.TypeGuessed = !right;
            if (right) _group.UserEdited = true;   // detecting the walls again keeps it
            RaiseInsulation();
        }

        /// <summary>Available wall types for the ComboBox.</summary>
        public List<WallTypeInfo> AvailableWallTypes => WallTypeCatalog.All;

        public WallTypeInfo WallType
        {
            get => _group.WallType;
            set
            {
                if (_group.WallType != value)
                {
                    _group.WallType = value;
                    _group.InsulationByBand = null;   // choosing a type means its values, not the ones entered before
                    _group.UserEdited = true;
                    _group.TypeGuessed = false;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WallType)));
                    RaiseInsulation();
                }
            }
        }

        /// <summary>Laboratory R per band: the wall type's until one is typed, then the walls' own.</summary>
        public BandFields Insulation { get; }

        /// <summary>"STC 55" of the wall type, or "Rw 48" of the values entered.</summary>
        public string RatingText => _group.RatingText;

        public bool HasOwnInsulation => _group.HasOwnInsulation;

        /// <summary>An opening insulates nothing, so it has no values to edit.</summary>
        public bool CanEditInsulation => !JobInputBuilder.IsOpening(_group.WallType);

        public string InsulationNote =>
            !CanEditInsulation ? "An opening lets all sound through."
            : HasOwnInsulation ? $"Your values, {RatingText}. The wall type only sets the surface."
            : $"Typical values for the wall type, {RatingText}. Type a value, or paste them from a datasheet, to give these walls their own.";

        /// <summary>Gives the walls their own values; null (or the type's own values) goes back to the wall type's.</summary>
        public void SetInsulation(double[] bands)
        {
            bool typeValues = bands != null && _group.WallType != null && bands.SequenceEqual(_group.WallType.InsulationByBand);
            _group.InsulationByBand = typeValues ? null : (double[])bands?.Clone();
            _group.UserEdited = true;
            _group.TypeGuessed = false;
            RaiseInsulation();
        }

        private void RaiseInsulation()
        {
            Insulation.Refresh();
            foreach (string name in new[] { nameof(RatingText), nameof(HasOwnInsulation), nameof(CanEditInsulation), nameof(InsulationNote), nameof(NeedsCheck), nameof(Summary) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>Wall height in metres, 0 = full height (floor to ceiling).</summary>
        public double HeightM
        {
            get => _group.HeightM;
            set
            {
                double v = Math.Max(0, value);
                if (Math.Abs(_group.HeightM - v) > 1e-9)
                {
                    _group.TypeGuessed = _group.NeedsCheck;   // the height says nothing about the type
                    _group.HeightM = v;
                    _group.UserEdited = true;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeightM)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
                }
            }
        }

        public WallLineGroup GetGroup() => _group;

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
