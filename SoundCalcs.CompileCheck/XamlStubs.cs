// XAML-generated members (InitializeComponent + x:Name fields), stubbed so the plugin
// C# compiles on Linux where the WPF markup compiler is unavailable. Keep in sync with
// the x:Name attributes in UI/*.xaml that code-behind references.
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;

namespace SoundCalcs.UI
{
    public partial class AcousticViewerControl
    {
        internal SkiaSharp.Views.WPF.SKElement SkCanvas = null;
        internal Button ClearPinsBtn = null, ProbeBtn = null, FitBtn = null, WallCardCloseBtn = null, ColoursBtn = null, IsolinesBtn = null, ValuesBtn = null, CriteriaBtn = null;
        internal System.Windows.Controls.Border WallCard = null;
        internal TextBlock WallCardTitle = null, WallCardSubtitle = null, WallCardType = null, WallCardStc = null,
            WallCardSurface = null, WallCardHeight = null, WallCardSegment = null, WallCardGroup = null;
        public void InitializeComponent() { }
    }
    public partial class MainWindow
    {
        internal AcousticViewerControl AcousticViewer = null;
        internal ComboBox CategoryCombo = null, AreaCombo = null;
        internal TextBox AreaNameBox = null;
        internal Grid RootGrid = null;
        internal ColumnDefinition SidebarColumn = null, PageColumn = null;
        internal TextBlock DocumentTitleText = null, PageTitleText = null, PageSubtitleText = null, NextText = null, BusyText = null, BusyHint = null;
        internal PackIcon MaximizeIcon = null;
        internal Button MaximizeButton = null, NextButton = null;
        internal RadioButton NavModel = null, NavSpeakers = null, NavRoom = null, NavRun = null, NavResults = null;
        internal ScrollViewer ModelPage = null, SpeakersPage = null, RoomPage = null, RunPage = null, ResultsPage = null;
        internal Border ViewerFrame = null, SidebarBorder = null, AreaBar = null, ProblemBar = null, NextBar = null, BusyCover = null;
        internal DockPanel TitleArea = null, StatusLine = null;
        internal DataGrid WallTable = null;
        public void InitializeComponent() { }
    }
    public partial class SettingsWindow
    {
        internal ComboBox LanguageCombo = null, ThemeCombo = null;
        internal TextBlock LanguageHint = null, ShortcutHint = null, PageTitleText = null;
        internal RadioButton NavGeneral = null, NavKeys = null;
        internal ScrollViewer GeneralPage = null, KeysPage = null;
        internal Border SidebarBorder = null;
        internal Grid ContentGrid = null;
        internal Button ResetAllButton = null;
        internal StackPanel ShortcutRows = null;
        public void InitializeComponent() { }
    }
    public partial class ReportWindow
    {
        internal SkiaSharp.Views.WPF.SKElement PreviewCanvas = null;
        internal CheckBox CsvCheck = null;
        internal Button OpenButton = null;
        internal TextBlock ExportStatus = null, CriteriaTitle = null;
        internal ScrollViewer OptionsScroll = null;
        public void InitializeComponent() { }
    }
    public partial class SpeakerLibraryWindow
    {
        internal SkiaSharp.Views.WPF.SKElement PolarCanvas = null;
        internal DataGrid SpeakerList = null;
        internal TextBox SearchBox = null, DraftNameBox = null;
        internal ScrollViewer SheetScroll = null;
        public void InitializeComponent() { }
    }
}
