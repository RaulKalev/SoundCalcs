using System;
using System.ComponentModel;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>One model in the Model page's list: the open one or a link, and whether its walls are used.</summary>
    public class WallModelRowViewModel : INotifyPropertyChanged
    {
        private readonly Action<WallModelRowViewModel> _usedChanged;
        private bool _isUsed;
        private string _found = "";
        private string _ifcFile = "";
        private bool _ifcChosen;
        private bool? _ifcFileExists;

        /// <param name="link">The link, or null for the open model.</param>
        public WallModelRowViewModel(LinkSelection link, string openModelName, bool isUsed, Action<WallModelRowViewModel> usedChanged)
        {
            Link = link;
            Name = link == null ? UiText.T("This model") : link.LinkName;
            Path = link == null ? openModelName : link.FilePath;
            _isUsed = isUsed;
            _usedChanged = usedChanged;
        }

        public LinkSelection Link { get; }
        public int Id => Link?.LinkInstanceId ?? WallDetectionSettings.OpenModel;
        public string Name { get; }
        public string Path { get; }
        public bool IsIfc => Link != null && Link.IsIfc;
        /// <summary>"IFC" for IFC links (shown next to the name), else empty.</summary>
        public string KindLabel => Link?.KindLabel ?? "";

        public bool IsUsed
        {
            get => _isUsed;
            set
            {
                if (_isUsed == value) return;
                _isUsed = value;
                Raise(nameof(IsUsed));
                _usedChanged(this);
            }
        }

        /// <summary>What the last detection found in it ("212 walls, 40 doors and windows"), else where the model is.</summary>
        public string Caption => _found.Length > 0 ? _found : Link != null && !Link.IsLoaded ? "Not loaded in Revit" : Path;

        public void ShowFound(string found)
        {
            _found = found ?? "";
            Raise(nameof(Caption));
        }

        /// <summary>The original .ifc of an IFC link, and whether it is there (null = not looked yet).</summary>
        public void ShowIfcFile(string path, bool chosen, bool? exists)
        {
            _ifcFile = path ?? "";
            _ifcChosen = chosen;
            _ifcFileExists = exists;
            Raise(nameof(HasChosenIfcFile));
            Raise(nameof(IfcNote));
            Raise(nameof(IfcFileTip));
        }

        public bool HasChosenIfcFile => _ifcChosen;

        /// <summary>Whether its original .ifc is of use: it is a loaded IFC link with walls in it.</summary>
        public bool NeedsIfcFile => IsIfc && Link.IsLoaded && Link.HasWalls;

        /// <summary>The walls of a used link are less exact, because its original file is not there.</summary>
        public bool IsFileMissing => IsUsed && NeedsIfcFile && _ifcFileExists == false;

        /// <summary>Shown under the model when its original file is missing or was chosen by the user; else empty.</summary>
        public string IfcNote
        {
            get
            {
                if (!NeedsIfcFile && !_ifcChosen) return "";
                string name = FileName(_ifcFile);
                if (_ifcFileExists == false)
                    return _ifcChosen ? $"{name} was not found. Walls come from the link's shapes only."
                        : "The original .ifc is not next to the link. Walls come from its shapes only; choose the file for exact wall lines.";
                return _ifcChosen ? $"Exact wall lines from {name}" : "";
            }
        }

        public string IfcFileTip =>
            _ifcFileExists == true && !_ifcChosen
                ? $"Wall lines and thicknesses come from {FileName(_ifcFile)}. Choose another .ifc file"
                : "Choose the .ifc file this link was made from";

        private static string FileName(string path)
        {
            int cut = path.LastIndexOfAny(new[] { '\\', '/' });
            return cut >= 0 ? path.Substring(cut + 1) : path;
        }

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public event PropertyChangedEventHandler PropertyChanged;
    }
}
