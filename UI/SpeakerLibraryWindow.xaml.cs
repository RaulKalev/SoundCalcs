using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SoundCalcs.Report.Pdf;
using SoundCalcs.UI.Language;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.UI
{
    /// <summary>
    /// The speaker library: a list to search, the data sheet of the chosen speaker and the form for one's own. The content is
    /// in <see cref="SpeakerLibraryViewModel"/>; here are the dialogs, the clipboard and the drawing of the polar diagram.
    /// </summary>
    public partial class SpeakerLibraryWindow : Window
    {
        /// <summary>Drawing units (points) to window units, so that the diagram's labels are readable on screen.</summary>
        private const float PolarScale = 1.6f;
        /// <summary>The diagram is no wider than this, or it would push the values out of sight.</summary>
        private const double PolarWidth = 300;

        private static readonly SKTypeface Font = PlanFonts.Regular;

        private readonly SpeakerLibraryViewModel _vm;

        /// <param name="target">The speaker type that gets the chosen speaker, or null.</param>
        /// <param name="layout">The suggested layout that gets it, or null. Without either the window is only to look.</param>
        public SpeakerLibraryWindow(MainViewModel main, SpeakerGroupViewModel target, LayoutOptionsViewModel layout = null)
        {
            InitializeComponent();
            DialogFrame.Apply(this);
            new ThemeManager(this).ApplyTheme();
            DataContext = _vm = new SpeakerLibraryViewModel(main, target, layout);
            _vm.PropertyChanged += OnChanged;
            PreviewKeyDown += OnPreviewKeyDown;
            Loaded += (s, e) =>
            {
                if (_vm.Selected != null) SpeakerList.ScrollIntoView(_vm.Selected);
                SearchBox.Focus();
            };
        }

        private void OnChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SpeakerLibraryViewModel.Polar)) { PolarCanvas.InvalidateVisual(); SheetScroll.ScrollToTop(); }
            else if (e.PropertyName == nameof(SpeakerLibraryViewModel.Selected) && _vm.Selected != null) SpeakerList.ScrollIntoView(_vm.Selected);
            else if (e.PropertyName == nameof(SpeakerLibraryViewModel.IsEditing) && _vm.IsEditing)
                Dispatcher.BeginInvoke(new Action(() => DraftNameBox.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        /// <summary>Esc leaves the form first, then the window; Enter uses the chosen speaker.</summary>
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // An open list takes the keys itself
            if (e.OriginalSource is ComboBox combo && combo.IsDropDownOpen || e.OriginalSource is ComboBoxItem) return;
            if (e.Key == Key.Escape)
            {
                if (_vm.IsEditing) _vm.CancelEdit();
                else Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && _vm.CanUse && !(e.OriginalSource is Button))
            {
                Use_Click(sender, e);
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ the shared folder, pictures

        private void ChooseFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = UiText.T("Folder your team shares for the speaker library"), ShowNewFolderButton = true })
            {
                if (_vm.IsShared && Directory.Exists(_vm.Folder)) dialog.SelectedPath = _vm.Folder;
                if (dialog.ShowDialog(new DialogOwner(this)) == System.Windows.Forms.DialogResult.OK) _vm.SetFolder(dialog.SelectedPath);
            }
        }

        private sealed class DialogOwner : System.Windows.Forms.IWin32Window
        {
            public DialogOwner(Window window) { Handle = new WindowInteropHelper(window).Handle; }
            public IntPtr Handle { get; }
        }

        private void ThisComputer_Click(object sender, RoutedEventArgs e) => _vm.SetFolder("");

        private void Picture_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = UiText.T("Picture of {0}", _vm.Selected?.Name), Filter = UiText.T(IO.SpeakerPictures.DialogFilter), CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) _vm.SetPicture(dialog.FileName);
        }

        private void ShowAll_Click(object sender, RoutedEventArgs e) => _vm.ShowAll();

        // ------------------------------------------------------------------ files, web

        private const string LibraryFilter = "SoundCalcs speaker library (*.json)|*.json";

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = UiText.T("Import speakers"), Filter = UiText.T(LibraryFilter), CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) _vm.Import(dialog.FileName);
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Title = UiText.T("Export your speakers"), Filter = UiText.T(LibraryFilter), FileName = "SoundCalcs speakers.json" };
            if (dialog.ShowDialog(this) == true) _vm.Export(dialog.FileName);
        }

        private void FindOnWeb_Click(object sender, RoutedEventArgs e) => Open(_vm.SearchPage());

        private void OpenSource_Click(object sender, RoutedEventArgs e) => Open(_vm.Selected?.SourceUrl);

        /// <summary>Opens a web address in the browser; anything else is not opened (addresses come from imported files too).</summary>
        private static void Open(string page)
        {
            if (string.IsNullOrEmpty(page) || !(page.StartsWith("https://", StringComparison.Ordinal) || page.StartsWith("http://", StringComparison.Ordinal))) return;
            try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }); }
            catch (Win32Exception ex) { IO.FileLogger.Log("Speaker library: the browser could not be opened: " + ex.Message); }
        }

        // ------------------------------------------------------------------ one's own speakers

        private void New_Click(object sender, RoutedEventArgs e) => _vm.New();

        private void Edit_Click(object sender, RoutedEventArgs e) => _vm.EditSelected();

        private void Delete_Click(object sender, RoutedEventArgs e) => _vm.DeleteSelected();

        private void Save_Click(object sender, RoutedEventArgs e) => _vm.SaveDraft();

        private void CancelEdit_Click(object sender, RoutedEventArgs e) => _vm.CancelEdit();

        private void Paste_Click(object sender, RoutedEventArgs e)
        {
            string text = "";
            try { text = Clipboard.GetText(); }
            catch (System.Runtime.InteropServices.ExternalException ex) { IO.FileLogger.Log("Speaker library: the clipboard is in use: " + ex.Message); }
            _vm.Draft?.Paste(text);
        }

        private void BrowseFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = UiText.T("Directivity file (polar table)"), Filter = UiText.T("CSV files (*.csv;*.txt)|*.csv;*.txt|All files (*.*)|*.*"), CheckFileExists = true
            };
            if (_vm.Draft != null && dialog.ShowDialog(this) == true) _vm.Draft.DirectivityFilePath = dialog.FileName;
        }

        private void ClearFile_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.Draft != null) _vm.Draft.DirectivityFilePath = "";
        }

        private void NewsAction_Click(object sender, RoutedEventArgs e) => _vm.DoNewsAction();

        private void CloseNews_Click(object sender, RoutedEventArgs e) => _vm.CloseNews();

        // ------------------------------------------------------------------ choosing

        private void Use_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.CanUse) return;
            _vm.Use();
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void SpeakerList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Only on a row: a double click on a column header or the scroll bar chooses nothing
            for (var d = e.OriginalSource as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is DataGridRow) { Use_Click(sender, e); return; }
        }

        // ------------------------------------------------------------------ polar diagram

        private float DiagramWidth => (float)(Math.Min(PolarCanvas.ActualWidth, PolarWidth) / PolarScale);

        private void PolarCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (PolarCanvas.ActualWidth > 0) PolarCanvas.Height = Math.Ceiling(SpeakerPolarPainter.HeightFor(DiagramWidth) * PolarScale);
        }

        private void PolarCanvas_PaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            SKCanvas canvas = e.Surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            if (_vm?.Polar == null || !(PolarCanvas.ActualWidth > 0)) return;
            canvas.Scale((float)(e.Info.Width / PolarCanvas.ActualWidth) * PolarScale);
            float width = (float)PolarCanvas.ActualWidth / PolarScale;
            SpeakerPolarPainter.Paint(canvas, _vm.Polar, SKRect.Create((width - DiagramWidth) / 2, 0, DiagramWidth, SpeakerPolarPainter.HeightFor(DiagramWidth)), new SpeakerPolarColours
            {
                Grid = Palette("Control.Stroke"), Text = Palette("Text.Secondary"), Behind = Palette("Surface.Raised"), Legend = Palette("Text.Primary"),
                Low = Palette("Text.Secondary"), High = new[] { Palette("Curve.1k"), Palette("Curve.2k"), Palette("Curve.4k"), Palette("Curve.8k") }
            }, Font);
        }

        private SKColor Palette(string key)
        {
            object found = TryFindResource(key);
            Color c = found is SolidColorBrush b ? b.Color : found is Color colour ? colour : Colors.Gray;
            return new SKColor(c.R, c.G, c.B, c.A);
        }
    }
}
