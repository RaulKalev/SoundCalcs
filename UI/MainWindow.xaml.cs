using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.Revit.UI;
using SoundCalcs.UI.Language;
using SoundCalcs.UI.Shortcuts;
using SoundCalcs.UI.ViewModels;
using TextBox = System.Windows.Controls.TextBox;

namespace SoundCalcs.UI
{
    /// <summary>The window's pages, in sidebar order.</summary>
    public enum SoundCalcsPage { Model, Speakers, Room, Run, Results }

    /// <summary>
    /// Modeless SoundCalcs window. Code-behind handles chrome only: theme, pages, compact sidebar, caption buttons
    /// and keyboard shortcuts. Behaviour lives in <see cref="MainViewModel"/>.
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>Below this width the sidebar shows icons only (labels stay available as tooltips / names).</summary>
        public const double CompactWidth = 1240;

        public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
            nameof(IsCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

        private readonly MainViewModel _vm;
        private readonly ThemeManager _theme;
        private readonly ShortcutMap _shortcuts;
        private SoundCalcsPage _page = SoundCalcsPage.Model;

        public MainWindow(UIApplication uiApp)
        {
            _theme = new ThemeManager(this);
            var prefs = _theme.Preferences;
            // Before the XAML is read, which asks for its texts
            UiText.Language = UiText.Chosen(prefs.Language, CultureInfo.CurrentCulture, CultureInfo.InstalledUICulture);
            _shortcuts = new ShortcutMap(prefs.Shortcuts);
            ShortcutTip.Map = _shortcuts;                        // the XAML's tooltips show the keys
            InitializeComponent();
            _theme.ApplyTheme();
            _theme.ThemeChanged += (s, e) => AcousticViewer.ApplyAppearance();

            Width = Math.Max(MinWidth, prefs.WindowWidth);
            Height = Math.Max(MinHeight, prefs.WindowHeight);
            Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width, prefs.WindowLeft));
            Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height, prefs.WindowTop));
            PageColumn.Width = new GridLength(Math.Max(PageColumn.MinWidth, prefs.PanelWidth));

            _vm = new MainViewModel(uiApp);
            DataContext = _vm;

            UpdateDocumentTitle();
            _vm.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.ProjectName)) UpdateDocumentTitle();
            };
            _vm.LayoutSuggested += () => ShowPage(SoundCalcsPage.Results);
            // Who waits for the run on its page wants the results; who went on to another page is not taken away from it
            _vm.RunFinished += () => { if (_page == SoundCalcsPage.Run) ShowPage(SoundCalcsPage.Results); };
            // Revit may have another document active when the window comes back: open that project's areas. Links may
            // have been added or removed meanwhile.
            Activated += (s, e) =>
            {
                _vm.CheckActiveDocument();
                _vm.UpdateLinks();
                _vm.ReadPlaceOptions();     // a family loaded or speakers deleted meanwhile
            };

            // Wire speaker rotation: viewer drag → ViewModel → Revit ExtensibleStorage
            AcousticViewer.OnWallClicked = _vm.ShowWall;
            AcousticViewer.OnSpeakerRotated = (elementId, angleDeg) =>
                _vm.SetSpeakerAimAngle(elementId, angleDeg);

            ApplyTextScale();

            SoundCalcsPage page;
            if (Enum.TryParse(prefs.LastPage, out page)) ShowPage(page);

            SizeChanged += (s, e) => UpdateLayoutMode();
            StateChanged += (s, e) => UpdateMaximizedState();
            PreviewKeyDown += OnPreviewKeyDown;
            Deactivated += (s, e) => CommitField();
            Closing += OnClosing;
            Closed += (s, e) => _vm.Close();
        }

        private void UpdateDocumentTitle()
        {
            string title = _vm.ProjectName;
            if (string.IsNullOrEmpty(title)) return;
            DocumentTitleText.Text = title;
            DocumentTitleText.ToolTip = title;
        }

        public bool IsCompact
        {
            get => (bool)GetValue(IsCompactProperty);
            private set => SetValue(IsCompactProperty, value);
        }

        // ------------------------------------------------------------------ pages

        private void ShowPage(SoundCalcsPage page)
        {
            // The new page slides in from the direction of travel in the sidebar: moving down the list it rises
            // from below, moving up it comes down from above (Motion falls back to a fade with reduced motion).
            // It starts at its top: what is asked or answered first is there.
            if (page != _page)
            {
                Motion.SetFromY(PageElement(page), page > _page ? 8.0 : -8.0);
                PageElement(page).ScrollToTop();
            }
            if (page == SoundCalcsPage.Run) _vm?.RefreshPreflight();
            if (page == SoundCalcsPage.Model) _vm?.RefreshWallRows();

            _page = page;
            ModelPage.Visibility = page == SoundCalcsPage.Model ? Visibility.Visible : Visibility.Collapsed;
            SpeakersPage.Visibility = page == SoundCalcsPage.Speakers ? Visibility.Visible : Visibility.Collapsed;
            RoomPage.Visibility = page == SoundCalcsPage.Room ? Visibility.Visible : Visibility.Collapsed;
            RunPage.Visibility = page == SoundCalcsPage.Run ? Visibility.Visible : Visibility.Collapsed;
            ResultsPage.Visibility = page == SoundCalcsPage.Results ? Visibility.Visible : Visibility.Collapsed;

            NavButton(page).IsChecked = true;
            PageTitleText.Text = UiText.T(page.ToString());
            PageSubtitleText.Text = UiText.T(PageSubtitle(page));
            AcousticViewer.ShowsListedWall = page == SoundCalcsPage.Model;
            ShowNextStep();
        }

        /// <summary>"Continue to …" on the set-up pages. It is the page's primary button once the step's own work is done.</summary>
        private void ShowNextStep()
        {
            NextBar.Visibility = _page < SoundCalcsPage.Run ? Visibility.Visible : Visibility.Collapsed;
            if (_page >= SoundCalcsPage.Run) return;
            NextText.Text = UiText.T("Continue to {0}", (_page + 1).ToString());
            NextButton.SetBinding(TagProperty, $"{_page}Step.{nameof(SoundCalcs.Domain.StepStatus.IsReady)}");
        }

        private static string PageSubtitle(SoundCalcsPage page)
        {
            switch (page)
            {
                case SoundCalcsPage.Model: return "The floor and what its walls are";
                case SoundCalcsPage.Speakers: return "Where they are and which ones they are";
                case SoundCalcsPage.Room: return "How the rooms sound";
                case SoundCalcsPage.Run: return "Is everything ready? Then calculate";
                default: return "Does it work, and what to change";
            }
        }

        private ScrollViewer PageElement(SoundCalcsPage page)
        {
            switch (page)
            {
                case SoundCalcsPage.Model: return ModelPage;
                case SoundCalcsPage.Speakers: return SpeakersPage;
                case SoundCalcsPage.Room: return RoomPage;
                case SoundCalcsPage.Run: return RunPage;
                default: return ResultsPage;
            }
        }

        private RadioButton NavButton(SoundCalcsPage page)
        {
            switch (page)
            {
                case SoundCalcsPage.Model: return NavModel;
                case SoundCalcsPage.Speakers: return NavSpeakers;
                case SoundCalcsPage.Room: return NavRoom;
                case SoundCalcsPage.Run: return NavRun;
                default: return NavResults;
            }
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            // Checked fires while InitializeComponent is still creating the pages (NavModel starts checked).
            if (ResultsPage == null) return;
            if (sender == NavModel) ShowPage(SoundCalcsPage.Model);
            else if (sender == NavSpeakers) ShowPage(SoundCalcsPage.Speakers);
            else if (sender == NavRoom) ShowPage(SoundCalcsPage.Room);
            else if (sender == NavRun) ShowPage(SoundCalcsPage.Run);
            else if (sender == NavResults) ShowPage(SoundCalcsPage.Results);
        }

        private void GoToRun_Click(object sender, RoutedEventArgs e) => ShowPage(SoundCalcsPage.Run);

        private void GoToRoom_Click(object sender, RoutedEventArgs e) => ShowPage(SoundCalcsPage.Room);

        private void Next_Click(object sender, RoutedEventArgs e) => ShowPage(_page + 1);

        // A checklist item's button: reads the ceiling heights, or goes to the page that fixes it and for a speaker type without data on to the library.
        private void PreflightFix_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is SoundCalcs.Domain.PreflightItem item) Fix(item);
        }

        private void Fix(SoundCalcs.Domain.PreflightItem item)
        {
            if (!Enum.TryParse(item.FixPage, out SoundCalcsPage page)) return;
            if (item.ReadsCeilings) { ReadCeilings(); return; }   // no need to leave the page for it
            ShowPage(page);
            if (item.SpeakerTypeKey != null && _vm.SelectSpeakerType(item.SpeakerTypeKey) is SpeakerGroupViewModel type) OpenLibrary(type);
        }

        /// <summary>
        /// The button of a step on the plan. It does what the page's own button does and opens that page, so the user sees where
        /// it is done.
        /// </summary>
        private void Step_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is SoundCalcs.Domain.FirstStep step)) return;
            _vm.FollowsSteps = true;
            switch (step.Action)
            {
                case SoundCalcs.Domain.FirstStepAction.DetectWalls:
                    ShowPage(SoundCalcsPage.Model);
                    AutoDetectWalls_Click(sender, e);
                    break;
                case SoundCalcs.Domain.FirstStepAction.AddSpeakers:
                    ShowPage(SoundCalcsPage.Speakers);
                    AddSpeakersInBoundary_Click(sender, e);
                    break;
                case SoundCalcs.Domain.FirstStepAction.Calculate:
                    ShowPage(SoundCalcsPage.Run);
                    StartFull_Click(sender, e);
                    break;
                default:
                    Fix(step.Item);
                    break;
            }
        }

        private void CloseSteps_Click(object sender, RoutedEventArgs e) => _vm.FollowsSteps = false;

        private void CloseProblem_Click(object sender, RoutedEventArgs e) => _vm.CloseProblem();

        // ------------------------------------------------------------------ layout

        private void UpdateLayoutMode()
        {
            IsCompact = ActualWidth < CompactWidth;
            SidebarColumn.Width = new GridLength((IsCompact ? 60 : 212) * _textScale);
            PageSubtitleText.Visibility = ActualWidth < 1100 ? Visibility.Collapsed : Visibility.Visible;
        }

        private double _textScale = 1.0;

        /// <summary>
        /// Follows Windows' "Text size" (Accessibility): the sidebar, title, pages and status line scale with it,
        /// layout included, so larger text never clips. The plan viewer keeps its own zoom.
        /// </summary>
        private void ApplyTextScale()
        {
            _textScale = ThemeManager.TextScaleFactor;
            if (_textScale <= 1.01) return;
            var scale = new System.Windows.Media.ScaleTransform(_textScale, _textScale);
            foreach (FrameworkElement el in new FrameworkElement[] { SidebarBorder, TitleArea, AreaBar, ProblemBar, NextBar, ModelPage, SpeakersPage, RoomPage, RunPage, ResultsPage, StatusLine })
                el.LayoutTransform = scale;
            PageColumn.MinWidth *= _textScale;
            UpdateLayoutMode();
        }

        private void UpdateMaximizedState()
        {
            // A maximized WindowChrome window extends past the work area by the resize frame; pad the content back in.
            bool maximized = WindowState == WindowState.Maximized;
            Thickness frame = SystemParameters.WindowResizeBorderThickness;
            RootGrid.Margin = maximized ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4) : new Thickness(0);
            MaximizeIcon.Kind = maximized ? MaterialDesignThemes.Wpf.PackIconKind.WindowRestore : MaterialDesignThemes.Wpf.PackIconKind.WindowMaximize;
            string name = UiText.T(maximized ? "Restore down" : "Maximize");
            MaximizeButton.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, name);
        }

        private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
            => _theme.Preferences.PanelWidth = PageColumn.ActualWidth;

        // ------------------------------------------------------------------ settings

        private void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();

        /// <summary>
        /// Writes the field being edited. Most fields write when they lose the focus, which neither Enter nor going over to Revit
        /// causes, and "Calculate again after every change" would wait for a value that is already typed. A table writes its own cells.
        /// </summary>
        private void CommitField()
        {
            if (!(FocusManager.GetFocusedElement(this) is TextBox box) || box.TemplatedParent != null) return;
            for (DependencyObject parent = box; parent != null; parent = System.Windows.Media.VisualTreeHelper.GetParent(parent))
                if (parent is DataGridCell) return;
            System.Windows.Data.BindingExpression binding = box.GetBindingExpression(TextBox.TextProperty);
            if (binding?.IsDirty == true) binding.UpdateSource();      // an untouched field may show a rounded value
        }

        internal void ShowSettings() => new SettingsWindow(_theme, _shortcuts, ChangeLanguage) { Owner = this }.ShowDialog();

        /// <summary>Closes the window and opens it again, from Revit's API context; the command that opens it gives the way.</summary>
        internal Action Reopen { get; set; }

        /// <summary>The texts are read as the window is made, so another language needs a new window. Returns why not, or null.</summary>
        private string ChangeLanguage(UiLanguage language)
        {
            if (!_vm.CanEditAreas || Reopen == null) return "A calculation is running. The language can be changed when it has ended.";
            CommitField();
            _theme.Preferences.Language = UiText.Code(language);
            _theme.Save();
            _vm.ReopenWindow(Reopen);
            return null;
        }

        // ------------------------------------------------------------------ keyboard

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) CommitField();
            string action = _shortcuts.ActionOn(ShortcutKeys.Of(e));
            if (action == null) return;
            if (action.StartsWith("Page", StringComparison.Ordinal))
            {
                ShowPage((SoundCalcsPage)Enum.Parse(typeof(SoundCalcsPage), action.Substring("Page".Length)));
                e.Handled = true;
                return;
            }
            switch (action)
            {
                // Text fields keep their own Ctrl+Z (typing undo).
                case "Undo" when _vm.CanUndo && !(Keyboard.FocusedElement is TextBoxBase): _vm.Undo(); break;
                case "Save": _vm.SaveSettings(); break;
                case "Settings": e.Handled = true; ShowSettings(); return;
                default: return;
            }
            e.Handled = true;
        }

        // ------------------------------------------------------------------ chrome

        private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

        private void OnClosing(object sender, CancelEventArgs e)
        {
            try
            {
                CommitField();
                _vm.FlushPendingSave();
                _theme.CaptureWindowPlacement();
                _theme.Preferences.LastPage = _page.ToString();
                _theme.Preferences.PanelWidth = PageColumn.ActualWidth;
                _theme.Save();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("SoundCalcs: saving window preferences failed: " + ex);
            }
        }

        // ============ Model page ============

        private void RefreshLinks_Click(object sender, RoutedEventArgs e)
        {
            _vm.RefreshLinks();
        }

        private void BrowseIfc_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = UiText.T("Original IFC file of the linked model"),
                Filter = UiText.T("IFC files (*.ifc)|*.ifc"),
                CheckFileExists = true
            };
            var row = (sender as FrameworkElement)?.DataContext as WallModelRowViewModel;
            if (row?.Link == null) return;
            string current = row.Link.IfcFilePath;
            if (!string.IsNullOrEmpty(current))
            {
                string dir = System.IO.Path.GetDirectoryName(current);
                if (System.IO.Directory.Exists(dir)) dialog.InitialDirectory = dir;
            }
            if (dialog.ShowDialog(this) == true) _vm.ChooseIfcFile(row, dialog.FileName);
        }

        private void ClearIfcFile_Click(object sender, RoutedEventArgs e) =>
            _vm.ChooseIfcFile((sender as FrameworkElement)?.DataContext as WallModelRowViewModel, "");

        private void SelectBoundary_Click(object sender, RoutedEventArgs e)
        {
            _vm.SelectBoundary(
                hideWindow: () => this.Hide(),
                showWindow: () => { this.Show(); this.Activate(); });
        }

        private void PickCalculationRoom_Click(object sender, RoutedEventArgs e)
        {
            _vm.PickCalculationRoom(
                hideWindow: () => this.Hide(),
                showWindow: () => { this.Show(); this.Activate(); });
        }

        private void CalculateWholeBoundary_Click(object sender, RoutedEventArgs e)
        {
            _vm.CalculateWholeBoundary();
        }

        private void AutoDetectWalls_Click(object sender, RoutedEventArgs e)
        {
            WhileBusy("Reading the walls from the model", "The first time can take a minute. Revit waits meanwhile.", _vm.AutoDetectWalls);
        }

        private void ClearWalls_Click(object sender, RoutedEventArgs e)
        {
            _vm.ClearWalls();
        }

        private void RefreshLayout_Click(object sender, RoutedEventArgs e)
        {
            WhileBusy("Reading the walls again", "The first time can take a minute. Revit waits meanwhile.", _vm.RefreshLayoutFromModel);
        }

        /// <summary>
        /// Work in the model that can take long. It runs on the thread that draws this window, so what is going on is said
        /// and drawn before it starts.
        /// </summary>
        private void WhileBusy(string what, string hint, Action work)
        {
            if (_busy) return;   // the wait below lets keys through
            _busy = true;
            BusyText.Text = UiText.T(what);
            BusyHint.Text = UiText.T(hint);
            BusyCover.Visibility = Visibility.Visible;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                WaitUntilDrawn();
                work();
            }
            finally
            {
                BusyCover.Visibility = Visibility.Collapsed;
                Mouse.OverrideCursor = null;
                _busy = false;
            }
        }

        private bool _busy;

        /// <summary>
        /// Returns once what was just changed is on the screen. An empty Dispatcher.Invoke is not enough: while something
        /// is animated, such as the button under the mouse, WPF puts the next frame off and the invoke comes back first.
        /// </summary>
        private static void WaitUntilDrawn()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var limit = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send)
                { Interval = TimeSpan.FromMilliseconds(300) };
            limit.Tick += (s, e) => frame.Continue = false;
            TimeSpan last = TimeSpan.MinValue;
            int frames = 0;
            EventHandler rendering = (s, e) =>
            {
                TimeSpan time = ((RenderingEventArgs)e).RenderingTime;   // can be raised more than once for a frame
                if (time != last && ++frames > 2) frame.Continue = false;
                last = time;
            };
            CompositionTarget.Rendering += rendering;
            limit.Start();
            try
            {
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            finally
            {
                limit.Stop();
                CompositionTarget.Rendering -= rendering;
            }
        }

        private void StoreAreasInModel_Click(object sender, RoutedEventArgs e) => _vm.StoreAreasInModel();

        private void LoadAreasFromModel_Click(object sender, RoutedEventArgs e) => _vm.LoadAreasFromModel();

        // ============ Speakers page ============

        private void PickSpeaker_Click(object sender, RoutedEventArgs e)
        {
            _vm.PickSpeaker(
                hideWindow: () => this.Hide(),
                showWindow: () => { this.Show(); this.Activate(); });
        }

        private void ClearPickedSpeakers_Click(object sender, RoutedEventArgs e)
        {
            _vm.ClearPickedSpeakers();
        }

        private void RefreshSpeakers_Click(object sender, RoutedEventArgs e)
        {
            _vm.RefreshSpeakersFromModel();
        }

        private void AddSpeakersInBoundary_Click(object sender, RoutedEventArgs e) => _vm.AddSpeakersInBoundary();

        private void SpeakerLibrary_Click(object sender, RoutedEventArgs e) => OpenLibrary(null);

        private void ChooseFromLibrary_Click(object sender, RoutedEventArgs e) => OpenLibrary(_vm.SelectedSpeakerGroup);

        private void ChooseLayoutSpeaker_Click(object sender, RoutedEventArgs e) =>
            new SpeakerLibraryWindow(_vm, null, _vm.LayoutOptions) { Owner = this }.ShowDialog();

        private void SaveToLibrary_Click(object sender, RoutedEventArgs e) => _vm.SaveToLibrary();

        /// <param name="target">The speaker type that gets the chosen speaker; null to only look.</param>
        private void OpenLibrary(SpeakerGroupViewModel target) => new SpeakerLibraryWindow(_vm, target) { Owner = this }.ShowDialog();

        private void BrowseDirectivity_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = UiText.T("Directivity data (polar table)"),
                Filter = UiText.T("CSV files (*.csv)|*.csv|All files (*.*)|*.*"),
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == true) _vm.SetDirectivityFile(dialog.FileName);
        }

        private void ClearDirectivity_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.SelectedSpeakerGroup != null) _vm.SelectedSpeakerGroup.DirectivityFilePath = "";
        }

        private void UseConeAngle_Click(object sender, RoutedEventArgs e)
        {
            _vm.SelectedSpeakerGroup?.ClearCoverage();
        }

        private void SameVertical_Click(object sender, RoutedEventArgs e)
        {
            _vm.SelectedSpeakerGroup?.ClearVertical();
        }

        // ============ Status line ============

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            _vm.Undo();
        }

        // ============ Room page ============

        private void EstimateRT60_Click(object sender, RoutedEventArgs e)
        {
            _vm.EstimateRT60();
        }

        private void ConfirmWallTypes_Click(object sender, RoutedEventArgs e) => _vm.ConfirmWallTypes();

        // A row chosen from the plan may be out of sight
        private void WallTable_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // The lists in the rows say so too, whenever a row comes into view: the table would jump back to the selected walls
            if (e.OriginalSource == WallTable && WallTable.SelectedItem != null) WallTable.ScrollIntoView(WallTable.SelectedItem);
        }

        private void PasteWallInsulation_Click(object sender, RoutedEventArgs e)
        {
            string text = "";
            try { text = Clipboard.GetText(); }
            catch (System.Runtime.InteropServices.ExternalException) { }   // another program holds the clipboard: reads as empty
            _vm.PasteWallInsulation(text);
        }

        private void ResetWallInsulation_Click(object sender, RoutedEventArgs e)
        {
            _vm.ResetWallInsulation();
        }

        private void ReadRooms_Click(object sender, RoutedEventArgs e)
        {
            ReadCeilings();
        }

        private void ReadCeilings() => WhileBusy("Reading the ceilings", "Revit waits meanwhile.", () => _vm.ReadRoomsFromModel());

        // ============ Run page ============

        private void StartDraft_Click(object sender, RoutedEventArgs e)
        {
            _vm.StartJob(SoundCalcs.Domain.CalculationQuality.Draft);
        }

        private void StartFull_Click(object sender, RoutedEventArgs e)
        {
            _vm.StartJob(SoundCalcs.Domain.CalculationQuality.Full);
        }

        private void CancelJob_Click(object sender, RoutedEventArgs e)
        {
            _vm.CancelJob();
        }

        private void SuggestLayout_Click(object sender, RoutedEventArgs e) => _vm.SuggestLayout();

        private void TickAllRooms_Click(object sender, RoutedEventArgs e) => _vm.LayoutOptions.TickAll(true);

        private void TickNoRooms_Click(object sender, RoutedEventArgs e) => _vm.LayoutOptions.TickAll(false);

        // ============ Results page ============

        private void PlaceSuggested_Click(object sender, RoutedEventArgs e) => _vm.PlaceSuggested();

        private void ShowTile_Click(object sender, RoutedEventArgs e)
        {
            _vm.ShowTile(
                hideWindow: () => this.Hide(),
                showWindow: () => { this.Show(); this.Activate(); });
        }

        private void Visualize_Click(object sender, RoutedEventArgs e)
        {
            _vm.VisualizeResults();
        }

        private void VisualizeInOwnView_Click(object sender, RoutedEventArgs e)
        {
            _vm.VisualizeResults(inOwnView: true);
        }

        private void ClearVisualization_Click(object sender, RoutedEventArgs e)
        {
            _vm.ClearVisualization();
        }

        private void ImportResults_Click(object sender, RoutedEventArgs e)
        {
            _vm.ImportLatestResults();
        }

        private void RunAllAreas_Click(object sender, RoutedEventArgs e)
        {
            _vm.RunAllAreas(SoundCalcs.Domain.CalculationQuality.Full);
        }

        private void CreateReport_Click(object sender, RoutedEventArgs e) => OpenReport(false);

        private void EditCriteria_Click(object sender, RoutedEventArgs e) => OpenReport(true);

        /// <summary>The report dialog also holds the criteria, so the rooms are judged again when it closes.</summary>
        private void OpenReport(bool showCriteria)
        {
            new ReportWindow(_vm, showCriteria) { Owner = this }.ShowDialog();
            _vm.RefreshRoomResults();
            _vm.RefreshPreflight();   // the layout targets on the Run page are the same criteria
        }

        // ============ Areas ============

        private void AddArea_Click(object sender, RoutedEventArgs e) => _vm.AddArea();

        private void DuplicateArea_Click(object sender, RoutedEventArgs e) => _vm.DuplicateArea();

        private void DeleteArea_Click(object sender, RoutedEventArgs e) => _vm.DeleteArea();

        /// <summary>Swaps the area list for a text field with the name; Enter or leaving it renames, Esc cancels.</summary>
        private void RenameArea_Click(object sender, RoutedEventArgs e)
        {
            AreaNameBox.Text = _vm.ActiveAreaName;
            AreaCombo.Visibility = Visibility.Collapsed;
            AreaNameBox.Visibility = Visibility.Visible;
            AreaNameBox.Focus();
            AreaNameBox.SelectAll();
        }

        private void EndRename(bool commit)
        {
            if (AreaNameBox.Visibility != Visibility.Visible) return;
            if (commit) _vm.ActiveAreaName = AreaNameBox.Text;
            AreaNameBox.Visibility = Visibility.Collapsed;
            AreaCombo.Visibility = Visibility.Visible;
        }

        private void AreaNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { EndRename(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { EndRename(false); e.Handled = true; }
        }

        private void AreaNameBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => EndRename(true);
    }
}
