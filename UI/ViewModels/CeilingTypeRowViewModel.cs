using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>One kind of ceiling the model has above the rooms, and what it counts as.</summary>
    public class CeilingTypeRowViewModel : INotifyPropertyChanged
    {
        public const string NotKnown = "Not known", AsChosenAbove = "As chosen above";

        private readonly Action<string, WallAbsorptionPreset?, bool> _choose;

        /// <param name="choose">Told the type's name, the material (null = the area's) and whether that is a choice; false takes the choice back.</param>
        public CeilingTypeRowViewModel(CeilingTypeUse type, Action<string, WallAbsorptionPreset?, bool> choose)
        {
            Type = type;
            _choose = choose;
        }

        public CeilingTypeUse Type { get; private set; }

        public string Name => Type.Name.Length > 0 ? Type.Name : UiText.T("Without a name");
        public string AreaText => Type.AreaM2.ToString("F0", CultureInfo.InvariantCulture) + " m²";

        /// <summary>In the window's language already: the name is the model's own.</summary>
        public string NameTip => Name + "\n" + UiText.T($"In {Type.RoomCount} room{(Type.RoomCount == 1 ? "" : "s")}.") + " " + UiText.T(Type.Read != null ? "Its name and layers say: " + SurfaceMaterialCatalog.CeilingName(Type.Read.Value)
            : "Its name and layers do not say what it is made of");

        /// <summary>The materials; "Not known" only where the model does not tell, so what was chosen can be taken back.</summary>
        public List<string> Choices => (Type.Read == null ? new[] { NotKnown, AsChosenAbove } : new[] { AsChosenAbove })
            .Concat(SurfaceMaterialCatalog.CeilingOptions.Select(o => o.DisplayName)).ToList();

        public string Choice
        {
            get => Type.Surface != null ? SurfaceMaterialCatalog.CeilingName(Type.Surface.Value)
                : Type.Read == null && !Type.IsChosen ? NotKnown : AsChosenAbove;
            set
            {
                if (value == null || value == Choice) return;
                WallAbsorptionPreset? surface = SurfaceMaterialCatalog.CeilingOptions.FirstOrDefault(o => o.DisplayName == value)?.Preset;
                _choose(Type.Name, surface, value != NotKnown && (surface == null || surface != Type.Read));
            }
        }

        public void Update(CeilingTypeUse type)
        {
            bool sameChoices = (Type.Read == null) == (type.Read == null);
            Type = type;
            if (!sameChoices) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Choices)));
            foreach (string name in new[] { nameof(AreaText), nameof(NameTip), nameof(Choice) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
