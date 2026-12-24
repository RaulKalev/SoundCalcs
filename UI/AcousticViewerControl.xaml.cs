using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.UI
{
    /// <summary>
    /// Real-time 2D acoustic results viewer.
    ///
    /// Draws the result (<see cref="Picture"/>, with the <see cref="PlanPainter"/> that also draws the Revit view and the report),
    /// the walls and the speakers onto a SkiaSharp surface.
    ///
    /// Pan: left-drag (glides on after a flick)   Zoom: scroll wheel (smoothed, anchored at the cursor)
    /// Fit: Fit button (animates to the fitted view). Every motion starts from the current view and stops the
    /// moment new input arrives; with reduced motion the view jumps instead.
    ///
    /// Skia draws in device pixels while WPF reports the mouse in DIPs: <see cref="ToCanvas"/> converts, so the
    /// plan stays under the cursor at any display scaling.
    ///
    /// Comparing two layouts (<see cref="Comparison"/>, <see cref="CompareView"/>): side by side, the same scene is
    /// painted twice into two panes that share one view, so both plans pan and zoom together. Everything below works in
    /// the coordinates of a pane; without a comparison there is one pane, the whole surface.
    /// </summary>
    public partial class AcousticViewerControl : System.Windows.Controls.UserControl
    {
        // ── Speakers: seen on every colour of the result and on both canvases ──
        static readonly SKColor SpeakerFill    = new SKColor(0x1F, 0x6F, 0xE5);
        static readonly SKColor SpeakerRing    = SKColors.White;

        // ── Canvas colours: follow the window's appearance (Viewer.* keys in the palettes) ──
        SKColor BgColor      = new SKColor(0x1A, 0x1A, 0x1C);
        SKColor WallColor    = new SKColor(0xAE, 0xB9, 0xC6);
        SKColor LegendBg     = new SKColor(0x24, 0x24, 0x27, 0xE0);
        SKColor TextBright   = new SKColor(0xF2, 0xF2, 0xF5);
        SKColor TextMid      = new SKColor(0xA8, 0xA8, 0xB0);
        SKColor TextDim      = new SKColor(0x6A, 0x6A, 0x72);
        SKColor AccentColor  = new SKColor(0x0A, 0x84, 0xFF);

        // ── View transform ─────────────────────────────────────────────────
        float _panX, _panY;
        float _zoom = 50f;          // pixels per world-metre
        bool  _fitPending = true;   // set whenever geometry/results change
        bool  _fitted;              // the view is the fitted one (the user has not moved or zoomed it): it follows the window's size

        // ── Pan input ──────────────────────────────────────────────────────
        bool              _isPanning;
        SKPoint           _lastMouse;   // device pixels
        // Recent pointer samples (time s, x, y) for the release velocity
        readonly List<(double T, float X, float Y)> _panHistory = new List<(double, float, float)>();

        // ── Motion: animated fit, smoothed zoom, glide ─────────────────────
        static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        static double Now => Clock.Elapsed.TotalSeconds;

        const double FitDuration   = 0.32;   // s, ease-out
        const float  ZoomTau       = 0.06f;  // s, time constant of the zoom smoothing
        const double GlideDecel    = 0.995;  // velocity kept per millisecond (Apple's scroll projection uses 0.998)
        const float  MinGlideSpeed = 150f;   // px/s at release to start a glide
        const float  StopSpeed     = 20f;    // px/s where a glide ends

        float  _surfaceW;                    // last painted width of the whole surface, device pixels
        float  _canvasW, _canvasH;           // last painted size of a pane, device pixels
        bool   _hasView;                      // content has been shown (later fits animate)
        bool   _animateNextFit;
        bool   _ticking;
        double _lastFrame;

        bool   _fitAnimating;
        double _fitT0;
        float  _fromCx, _fromCy, _fromZoom, _toCx, _toCy, _toZoom;

        bool    _zoomAnimating;
        float   _zoomTarget;
        SKPoint _zoomAnchor;                  // screen point that keeps its world point during a zoom
        float   _anchorWx, _anchorWy;

        bool  _gliding;
        float _velX, _velY;                   // px/s

        // Runs while the window is being resized: labels find new places when it settles
        readonly DispatcherTimer _resizing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };

        SpeakerInstance _hoverSpk;            // aimable speaker under the cursor

        // ── Probe ──────────────────────────────────────────────────────────
        bool                    _probeMode;
        readonly List<ProbePin> _probePins = new List<ProbePin>();

        // ── Speaker rotation drag ──────────────────────────────────────────
        SpeakerInstance _rotatingSpk;

        // ── Wall info card ─────────────────────────────────────────────────
        // A click (press and release without moving) on a wall line opens the card; it stays anchored to the
        // clicked world point while the plan pans and zooms. Esc, the close button or a click elsewhere close it.
        const float ClickSlopDip = 4f;     // pointer travel (DIP) that still counts as a click, not a pan
        const float WallHitDip   = 6f;     // pick tolerance around a wall line (DIP)
        WallLineGroupViewModel _selWall;   // group shown in the card (null = closed)
        WallSegment2D          _selSeg;    // clicked segment
        float                  _selWx, _selWy;   // clicked point, world metres
        SKPoint                _pressPos;  // where the current pan started, device pixels
        readonly TranslateTransform _wallCardShift = new TranslateTransform();

        /// <summary>
        /// Called when the user finishes dragging a speaker's aim direction.
        /// Arguments: (ElementId, newAngleDegrees).
        /// </summary>
        public Action<int, double> OnSpeakerRotated { get; set; }

        PlanPainter _painter, _otherPainter;   // draw Picture and OtherPicture; null without one
        SKSize _legendSize;                 // of the panel at the top right, device pixels

        // ── Flattened geometry caches ──────────────────────────────────────
        readonly List<WallSegment2D>   _walls    = new List<WallSegment2D>();
        // Group of each entry in _walls (same index), for the wall info card
        readonly List<WallLineGroupViewModel> _wallOwners = new List<WallLineGroupViewModel>();
        readonly List<SpeakerInstance> _speakers = new List<SpeakerInstance>();

        // Speakers whose horizontal aim affects the calculation (wall-mounted only):
        // only these show an aim line and can be rotated by dragging.
        readonly HashSet<SpeakerInstance> _aimableSpeakers = new HashSet<SpeakerInstance>();
        readonly List<SpeakerGroupViewModel> _speakerGroupSubscriptions = new List<SpeakerGroupViewModel>();

        // ── Panes ──────────────────────────────────────────────────────────
        // Side by side: the other layout left (or on top), this one right (or below).
        const float PaneGap = 2f;
        bool    _split;
        SKPoint _thisPane, _otherPane;       // their top left corners on the surface
        bool    _mouseInOther;               // pane of the last mouse position; kept while the mouse is captured

        struct ProbePin
        {
            public float          WorldX, WorldY;
            public ReceiverResult Result;
            public int            ResultIndex;   // in JobOutput, to find the other layout's value
            public int            Index;
        }

        // ── Dependency Properties ──────────────────────────────────────────

        public static readonly DependencyProperty JobOutputProperty =
            DependencyProperty.Register(nameof(JobOutput), typeof(AcousticJobOutput),
                typeof(AcousticViewerControl),
                new PropertyMetadata(null, (d, _) =>
                {
                    var c = (AcousticViewerControl)d;
                    c._fitPending = true;
                    c._animateNextFit = true;
                    c.RefreshPinValues();
                    c.Refresh();
                }));

        public static readonly DependencyProperty WallGroupsSourceProperty =
            DependencyProperty.Register(nameof(WallGroupsSource), typeof(IEnumerable),
                typeof(AcousticViewerControl),
                new PropertyMetadata(null, (d, e) =>
                {
                    var c = (AcousticViewerControl)d;
                    if (e.OldValue is INotifyCollectionChanged oldCol)
                        oldCol.CollectionChanged -= c.OnSourceCollectionChanged;
                    if (e.NewValue is INotifyCollectionChanged newCol)
                        newCol.CollectionChanged += c.OnSourceCollectionChanged;
                    c.RebuildGeometry();
                    c._fitPending = true;
                    c.Refresh();
                }));

        public static readonly DependencyProperty ListedWallProperty =
            DependencyProperty.Register(nameof(ListedWall), typeof(WallLineGroupViewModel),
                typeof(AcousticViewerControl), new PropertyMetadata(null, (d, _) => ((AcousticViewerControl)d).Refresh()));

        /// <summary>The walls selected in the Model page's table, highlighted so it is seen where they are.</summary>
        public WallLineGroupViewModel ListedWall
        {
            get => (WallLineGroupViewModel)GetValue(ListedWallProperty);
            set => SetValue(ListedWallProperty, value);
        }

        bool _showsListedWall = true;

        /// <summary>Whether <see cref="ListedWall"/> is highlighted: only while its table is shown.</summary>
        public bool ShowsListedWall
        {
            get => _showsListedWall;
            set { if (_showsListedWall == value) return; _showsListedWall = value; Refresh(); }
        }

        /// <summary>Called when the user clicks a wall on the plan.</summary>
        public Action<WallLineGroupViewModel> OnWallClicked { get; set; }

        public static readonly DependencyProperty SpeakerGroupsSourceProperty =
            DependencyProperty.Register(nameof(SpeakerGroupsSource), typeof(IEnumerable),
                typeof(AcousticViewerControl),
                new PropertyMetadata(null, (d, e) =>
                {
                    var c = (AcousticViewerControl)d;
                    if (e.OldValue is INotifyCollectionChanged oldCol)
                        oldCol.CollectionChanged -= c.OnSourceCollectionChanged;
                    if (e.NewValue is INotifyCollectionChanged newCol)
                        newCol.CollectionChanged += c.OnSourceCollectionChanged;
                    c.RebuildGeometry();
                    c._fitPending = true;
                    c.Refresh();
                }));

        public static readonly DependencyProperty PictureProperty =
            DependencyProperty.Register(nameof(Picture), typeof(PlanPicture),
                typeof(AcousticViewerControl),
                new PropertyMetadata(null, (d, e) =>
                {
                    var c = (AcousticViewerControl)d;
                    c._painter?.Dispose();
                    c._painter = PainterOf(e.NewValue);
                    c.DisplayChanged();
                }));

        public static readonly DependencyProperty OtherPictureProperty =
            DependencyProperty.Register(nameof(OtherPicture), typeof(PlanPicture),
                typeof(AcousticViewerControl),
                new PropertyMetadata(null, (d, e) =>
                {
                    var c = (AcousticViewerControl)d;
                    c._otherPainter?.Dispose();
                    c._otherPainter = PainterOf(e.NewValue);
                    c.Refresh();
                }));

        static PlanPainter PainterOf(object picture) => picture is PlanPicture p && p.Surfaces.Count > 0 ? new PlanPainter(p) : null;

        public static readonly DependencyProperty DisplayProperty =
            DependencyProperty.Register(nameof(Display), typeof(PlanDisplay),
                typeof(AcousticViewerControl),
                new FrameworkPropertyMetadata(PlanDisplay.Colours, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    (d, _) => ((AcousticViewerControl)d).DisplayChanged()));

        public static readonly DependencyProperty CanShowCriteriaProperty =
            DependencyProperty.Register(nameof(CanShowCriteria), typeof(bool),
                typeof(AcousticViewerControl),
                new PropertyMetadata(false, (d, _) => ((AcousticViewerControl)d).DisplayChanged()));

        public static readonly DependencyProperty ComparisonProperty =
            DependencyProperty.Register(nameof(Comparison), typeof(AreaComparison),
                typeof(AcousticViewerControl),
                new PropertyMetadata(null, (d, _) => ((AcousticViewerControl)d).OnCompareViewChanged()));

        public static readonly DependencyProperty CompareViewProperty =
            DependencyProperty.Register(nameof(CompareView), typeof(PlanView),
                typeof(AcousticViewerControl),
                new PropertyMetadata(PlanView.ThisArea, (d, _) => ((AcousticViewerControl)d).OnCompareViewChanged()));

        // CLR wrappers
        public AcousticJobOutput JobOutput
        {
            get => (AcousticJobOutput)GetValue(JobOutputProperty);
            set => SetValue(JobOutputProperty, value);
        }
        public IEnumerable WallGroupsSource
        {
            get => (IEnumerable)GetValue(WallGroupsSourceProperty);
            set => SetValue(WallGroupsSourceProperty, value);
        }
        public IEnumerable SpeakerGroupsSource
        {
            get => (IEnumerable)GetValue(SpeakerGroupsSourceProperty);
            set => SetValue(SpeakerGroupsSourceProperty, value);
        }
        /// <summary>The result, or the difference, as it is drawn; made by the view model, which also draws results in Revit.</summary>
        public PlanPicture Picture
        {
            get => (PlanPicture)GetValue(PictureProperty);
            set => SetValue(PictureProperty, value);
        }
        /// <summary>The other layout's result, side by side only.</summary>
        public PlanPicture OtherPicture
        {
            get => (PlanPicture)GetValue(OtherPictureProperty);
            set => SetValue(OtherPictureProperty, value);
        }
        public PlanDisplay Display
        {
            get => (PlanDisplay)GetValue(DisplayProperty);
            set => SetValue(DisplayProperty, value);
        }
        /// <summary>The display on screen: a picture that is not of the criteria (a difference) shows its colours instead.</summary>
        PlanDisplay Shown => Display == PlanDisplay.Criteria && Picture != null && !Picture.IsCriteria ? PlanDisplay.Colours : Display;

        /// <summary>False when the rooms could not be judged, and for a difference.</summary>
        public bool CanShowCriteria
        {
            get => (bool)GetValue(CanShowCriteriaProperty);
            set => SetValue(CanShowCriteriaProperty, value);
        }

        /// <summary>This area's results against another area's; null = nothing to compare with.</summary>
        public AreaComparison Comparison
        {
            get => (AreaComparison)GetValue(ComparisonProperty);
            set => SetValue(ComparisonProperty, value);
        }
        public PlanView CompareView
        {
            get => (PlanView)GetValue(CompareViewProperty);
            set => SetValue(CompareViewProperty, value);
        }

        /// <summary>
        /// What is on screen: <see cref="CompareView"/>, as far as the comparison allows it. One that belongs to other
        /// results (a run has just replaced them) does not count.
        /// </summary>
        PlanView ActiveView =>
            Comparison == null || JobOutput == null || !ReferenceEquals(Comparison.Output, JobOutput) ? PlanView.ThisArea
            : CompareView == PlanView.Difference && !Comparison.HasCommonPoints ? PlanView.ThisArea
            : CompareView;

        // The two plans need another scale than one; the difference map lies exactly where the heatmap was
        void OnCompareViewChanged()
        {
            bool split = ActiveView == PlanView.SideBySide;
            if (split || split != _split)
            {
                _fitPending = true;
                _animateNextFit = true;
            }
            Refresh();
        }

        // ── Constructor ────────────────────────────────────────────────────
        public AcousticViewerControl()
        {
            InitializeComponent();
            SkCanvas.LostMouseCapture += Canvas_LostMouseCapture;
            // The card moves with a render transform, so following the plan never re-runs layout
            WallCard.RenderTransform = _wallCardShift;
            WallCard.SizeChanged += (s, e) => PositionWallCard();
            Loaded += (s, e) => ApplyAppearance();
            Unloaded += (s, e) => StopMotion();
            _resizing.Tick += (s, e) =>
            {
                _resizing.Stop();
                Refresh();
            };
        }

        /// <summary>
        /// Re-reads the canvas colours from the active palette (dark, light or high contrast) and redraws.
        /// Call after the window's theme changes; the WPF parts follow on their own through DynamicResource.
        /// </summary>
        public void ApplyAppearance()
        {
            BgColor    = ResourceColor("Viewer.Canvas", BgColor);
            WallColor  = ResourceColor("Viewer.Wall", WallColor);
            LegendBg   = ResourceColor("Viewer.Panel", LegendBg);
            TextBright = ResourceColor("Viewer.Text", TextBright);
            TextMid    = ResourceColor("Viewer.TextSecondary", TextMid);
            TextDim    = ResourceColor("Viewer.TextTertiary", TextDim);
            AccentColor = ResourceColor("Accent", AccentColor);
            UpdateProbeBtn();
            DisplayChanged();
        }

        SKColor ResourceColor(string key, SKColor fallback)
        {
            object res = TryFindResource(key);
            if (res is Color c) return new SKColor(c.R, c.G, c.B, c.A);
            if (res is SolidColorBrush b) return new SKColor(b.Color.R, b.Color.G, b.Color.B, b.Color.A);
            return fallback;
        }
        // ── Collection change handler ──────────────────────────────────
        void OnSourceCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            RebuildGeometry();
            _fitPending = true;
            _animateNextFit = true;   // show where the new content is
            Refresh();
        }
        // ── Geometry cache ─────────────────────────────────────────────────
        void RebuildGeometry()
        {
            _walls.Clear();
            _wallOwners.Clear();
            _speakers.Clear();
            _aimableSpeakers.Clear();
            foreach (var svm in _speakerGroupSubscriptions)
                svm.PropertyChanged -= OnSpeakerGroupPropertyChanged;
            _speakerGroupSubscriptions.Clear();

            if (WallGroupsSource != null)
                foreach (WallLineGroupViewModel wvm in WallGroupsSource.OfType<WallLineGroupViewModel>())
                    foreach (var seg in wvm.GetGroup().Segments)
                    {
                        _walls.Add(seg);
                        _wallOwners.Add(wvm);
                    }

            if (SpeakerGroupsSource != null)
                foreach (SpeakerGroupViewModel svm in SpeakerGroupsSource.OfType<SpeakerGroupViewModel>())
                {
                    _speakers.AddRange(svm.GetGroup().Instances);
                    if (JobInputBuilder.IsAimAdjustable(svm.ProfileSource))
                        foreach (var inst in svm.GetGroup().Instances)
                            _aimableSpeakers.Add(inst);
                    svm.PropertyChanged += OnSpeakerGroupPropertyChanged;
                    _speakerGroupSubscriptions.Add(svm);
                }

            // The wall shown in the card may have gone (walls detected again, group removed)
            if (_selWall != null)
            {
                if (!_wallOwners.Contains(_selWall)) CloseWallCard();
                else
                {
                    if (!_selWall.GetGroup().Segments.Contains(_selSeg)) _selSeg = null;
                    UpdateWallCardText();
                }
            }
        }

        // Profile changes (e.g. Conical → Wall Mounted) change which speakers can be aimed; speakers moved in the model are drawn
        // at their new places without fitting the view again
        void OnSpeakerGroupPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SpeakerGroupViewModel.ProfileSource) && e.PropertyName != nameof(SpeakerGroupViewModel.Instances)) return;
            RebuildGeometry();
            Refresh();
        }

        void Refresh() => SkCanvas.InvalidateVisual();

        // ── Fit-to-content ─────────────────────────────────────────────────
        void FitView(float canvasW, float canvasH)
        {
            _fitted = true;
            if (!ComputeFit(canvasW, canvasH, out float cx, out float cy, out float zoom))
            {
                _zoom = 50f;
                _panX = canvasW / 2f;
                _panY = canvasH / 2f;
                _fitPending = false;
                return;
            }
            SetView(cx, cy, zoom);
            _fitPending = false;
        }

        // Animates from the current view to the fitted one (the user sees where the content went).
        void StartFitAnimation(float canvasW, float canvasH)
        {
            _fitPending = false;
            _fitted = true;
            if (!ComputeFit(canvasW, canvasH, out _toCx, out _toCy, out _toZoom)) return;
            _gliding = false;
            _zoomAnimating = false;
            CurrentCenter(out _fromCx, out _fromCy);
            _fromZoom = _zoom;
            _fitT0 = Now;
            _fitAnimating = true;
            EnsureTicking();
        }

        // World point at the canvas centre.
        void CurrentCenter(out float cx, out float cy)
        {
            cx = (_canvasW * 0.5f - _panX) / _zoom;
            cy = (_panY - _canvasH * 0.5f) / _zoom;
        }

        // Centres the world point (cx, cy) at the given zoom. (ComputeFit moves the point so the plan is clear of the legend.)
        void SetView(float cx, float cy, float zoom)
        {
            _zoom = zoom;
            _panX = _canvasW * 0.5f - cx * zoom;
            _panY = _canvasH * 0.5f + cy * zoom;   // Y flipped: screen↓ = world↑
        }

        bool ComputeFit(float canvasW, float canvasH, out float cx, out float cy, out float zoom)
        {
            cx = cy = 0f;
            zoom = 50f;
            if (!ContentBounds(out SKRect box)) return false;
            float bw = Math.Max(box.Width, 0.1f);
            float bh = Math.Max(box.Height, 0.1f);

            cx = box.MidX;
            cy = box.MidY;
            // Below the tools, above the scale bar, and beside or below the legend, which must not hide a part of one plan
            // that the other shows
            float s = PixelScale;
            var fit = HeatmapMath.FitClearOfLegend(bw, bh, canvasW, canvasH, 28f * s, 60f * s, 44f * s, _legendSize.Width + 10f * s, _legendSize.Height + 10f * s);
            zoom = Math.Max((float)fit.Scale, 1f);
            cx += (canvasW * 0.5f - (float)fit.X) / zoom;
            cy -= (canvasH * 0.5f - (float)fit.Y) / zoom;
            return true;
        }

        // World rectangle of everything on screen, of both layouts side by side. False when there is nothing.
        bool ContentBounds(out SKRect box)
        {
            var pts = new List<(float x, float y)>();

            foreach (var w in _walls)
            {
                pts.Add(((float)w.Start.X, (float)w.Start.Y));
                pts.Add(((float)w.End.X,   (float)w.End.Y));
            }
            foreach (var s in _speakers)
                pts.Add(((float)s.Position.X, (float)s.Position.Y));

            if (JobOutput != null)
                foreach (var r in JobOutput.Results)
                    pts.Add(((float)r.Position.X, (float)r.Position.Y));

            if (ActiveView == PlanView.SideBySide)
            {
                foreach (ComputeWall w in Comparison.OtherInput.Walls)
                {
                    pts.Add(((float)w.Start.X, (float)w.Start.Y));
                    pts.Add(((float)w.End.X,   (float)w.End.Y));
                }
                foreach (ComputeSource s in Comparison.OtherInput.Sources)
                    pts.Add(((float)s.Position.X, (float)s.Position.Y));
                foreach (ReceiverResult r in Comparison.OtherOutput.Results)
                    pts.Add(((float)r.Position.X, (float)r.Position.Y));
            }

            box = SKRect.Empty;
            if (pts.Count == 0) return false;
            box = new SKRect(pts.Min(p => p.x), pts.Min(p => p.y), pts.Max(p => p.x), pts.Max(p => p.y));
            return true;
        }

        // ── Motion loop: runs only while something moves ──────────────────
        void EnsureTicking()
        {
            if (_ticking) return;
            _ticking = true;
            _lastFrame = Now;
            CompositionTarget.Rendering += OnFrame;
        }

        void StopTickingIfIdle()
        {
            if (!_ticking || _fitAnimating || _zoomAnimating || _gliding) return;
            CompositionTarget.Rendering -= OnFrame;
            _ticking = false;
        }

        /// <summary>Stops every motion where it is (new input takes over from the current view).</summary>
        void StopMotion()
        {
            _fitAnimating = _zoomAnimating = _gliding = false;
            StopTickingIfIdle();
        }

        void OnFrame(object sender, EventArgs e)
        {
            double now = Now;
            float dt = (float)Math.Min(0.05, Math.Max(0, now - _lastFrame));
            _lastFrame = now;

            if (_fitAnimating)
            {
                double p = Math.Min(1.0, (now - _fitT0) / FitDuration);
                float k = (float)(1 - Math.Pow(1 - p, 3));                    // ease-out: fast start, gentle landing
                float z = (float)Math.Exp(Lerp((float)Math.Log(_fromZoom), (float)Math.Log(_toZoom), k)); // zoom in log space
                SetView(Lerp(_fromCx, _toCx, k), Lerp(_fromCy, _toCy, k), z);
                if (p >= 1.0) _fitAnimating = false;
            }

            if (_zoomAnimating)
            {
                float a = 1f - (float)Math.Exp(-dt / ZoomTau);
                float lz = (float)Math.Log(_zoom);
                float lt = (float)Math.Log(_zoomTarget);
                if (Math.Abs(lt - lz) < 0.002f) { _zoom = _zoomTarget; _zoomAnimating = false; }
                else _zoom = (float)Math.Exp(lz + (lt - lz) * a);
                _panX = _zoomAnchor.X - _anchorWx * _zoom;
                _panY = _zoomAnchor.Y + _anchorWy * _zoom;
            }

            if (_gliding)
            {
                _panX += _velX * dt;
                _panY += _velY * dt;
                float keep = (float)Math.Pow(GlideDecel, dt * 1000.0);
                _velX *= keep;
                _velY *= keep;
                if (Math.Sqrt(_velX * _velX + _velY * _velY) < StopSpeed) _gliding = false;
            }

            Refresh();
            StopTickingIfIdle();
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        // Mouse position (DIPs) → device pixels in the pane under the mouse. A drag stays in the pane it began in.
        SKPoint ToCanvas(System.Windows.Point p)
        {
            float s = PixelScale;
            float x = (float)p.X * s, y = (float)p.Y * s;
            if (!_split) _mouseInOther = false;
            else if (!SkCanvas.IsMouseCaptured) _mouseInOther = x < _thisPane.X || y < _thisPane.Y;
            SKPoint pane = _mouseInOther ? _otherPane : _thisPane;
            return new SKPoint(x - pane.X, y - pane.Y);
        }

        // Device pixels per DIP, as the Skia surface was last sized (1 at 100 % display scaling).
        float PixelScale => SkCanvas.ActualWidth > 0 && _surfaceW > 0 ? (float)(_surfaceW / SkCanvas.ActualWidth) : 1f;

        // Divides the surface for the view on screen. When its size changes, a fitted plan is fitted again; in a view the
        // user has moved or zoomed, the same place stays in the middle.
        void LayoutPanes(float w, float h)
        {
            _surfaceW = w;
            bool split = ActiveView == PlanView.SideBySide;
            float cx = 0f, cy = 0f;
            if (_canvasW > 0) CurrentCenter(out cx, out cy);

            _split = split;
            _thisPane = _otherPane = SKPoint.Empty;
            float paneW = w, paneH = h;
            if (split && ContentBounds(out SKRect box))
            {
                if (HeatmapMath.SplitSideBySide(box.Width, box.Height, w, h, PaneGap))
                {
                    paneW = Math.Max(1f, (w - PaneGap) / 2f);
                    _thisPane = new SKPoint(paneW + PaneGap, 0f);
                }
                else
                {
                    paneH = Math.Max(1f, (h - PaneGap) / 2f);
                    _thisPane = new SKPoint(0f, paneH + PaneGap);
                }
            }
            bool resized = _canvasW > 0 && (paneW != _canvasW || paneH != _canvasH);
            _canvasW = paneW;
            _canvasH = paneH;
            if (!resized) return;

            _resizing.Stop();
            _resizing.Start();
            SetView(cx, cy, _zoom);
            if (!_fitted || _fitPending) return;
            if (_fitAnimating) ComputeFit(paneW, paneH, out _toCx, out _toCy, out _toZoom);   // on its way: to the new place
            else FitView(paneW, paneH);
        }

        // ── SKElement PaintSurface ─────────────────────────────────────────
        void OnPaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            SKCanvas canvas = e.Surface.Canvas;
            LegendPainter legend = _painter == null ? null : new LegendPainter(Picture, Shown, null, new[] { string.Format(LegendTexts.PointsEvery, Picture.Spacing) })
                { Panel = LegendBg.WithAlpha(Math.Max(LegendBg.Alpha, (byte)0xF2)), Text = TextBright, Dim = TextMid };
            _legendSize = legend == null ? SKSize.Empty : legend.Measure(PixelScale);
            LayoutPanes(e.Info.Width, e.Info.Height);
            float w = _canvasW, h = _canvasH;

            bool hasContent = _walls.Count > 0 || _speakers.Count > 0 ||
                              (JobOutput != null && JobOutput.Results.Count > 0);

            if (_fitPending && w > 0 && h > 0)
            {
                // The first view appears in place; later fits move there so the change is easy to follow.
                if (_animateNextFit && _hasView && hasContent && !ThemeManager.ReducedMotion) StartFitAnimation(w, h);
                else FitView(w, h);
                _animateNextFit = false;
            }

            canvas.Clear(BgColor);

            if (!hasContent)
            {
                DrawEmptyMessage(canvas, w, h);
                return;
            }
            _hasView = true;

            if (_split)
            {
                DrawPane(canvas, _otherPane, true);
                using var divider = new SKPaint { Color = TextDim, Style = SKPaintStyle.Fill };
                if (_thisPane.X > 0) canvas.DrawRect(w, 0f, PaneGap, h, divider);
                else canvas.DrawRect(0f, h, w, PaneGap, divider);
            }
            DrawPane(canvas, _thisPane, false);

            // One for the whole surface: side by side both plans use the same colours
            legend?.Draw(canvas, e.Info.Width - _legendSize.Width - 10f * PixelScale, 10f * PixelScale, PixelScale);
            DrawScaleBar(canvas, e.Info.Height);
            PositionWallCard();
        }

        // One plan: this area's (or the difference), or the other layout's.
        void DrawPane(SKCanvas canvas, SKPoint origin, bool other)
        {
            PlanPainter painter = other ? _otherPainter : _painter;
            canvas.Save();
            canvas.ClipRect(new SKRect(origin.X, origin.Y, origin.X + _canvasW, origin.Y + _canvasH));
            canvas.Translate(origin.X, origin.Y);

            // screenX = worldX * _zoom + _panX, screenY = -worldY * _zoom + _panY (Y axis flipped)
            var view = new PlanOnCanvas(_zoom, _panX, _panY);
            PlanDisplay display = Shown;
            painter?.DrawSurfaces(canvas, view, display, PixelScale);
            if (painter == null) DrawWalls(canvas, WallColor, other);
            else painter.OnAndBeside(canvas, view, WallColor, ink => DrawWalls(canvas, ink, other));
            if (!other) DrawSelectedWall(canvas);
            if (ActiveView == PlanView.Difference) DrawFormerSpeakers(canvas);
            DrawSpeakers(canvas, other);
            // Values and names keep their places while the zoom changes, and find new ones when it settles
            float clear = SpeakerRadius + PixelScale;
            painter?.DrawTexts(canvas, view, display, PixelScale, SpeakersOf(other).Select(sp => sp.Position)
                .Concat(ActiveView == PlanView.Difference ? Comparison.Changes.Moved.Select(m => m.From).Concat(Comparison.Changes.Removed) : Enumerable.Empty<Vec3>())
                .Select(p => new KeepClear { At = new Vec2(p.X, p.Y), HalfWidth = clear, HalfHeight = clear }), _zoomAnimating || _fitAnimating || _resizing.IsEnabled);
            InWorld(canvas, () => DrawPinMarkers(canvas));
            DrawPinLabels(canvas, _canvasW, _canvasH, other);
            if (!other) DrawAimHint(canvas);
            DrawCaption(canvas, other);
            canvas.Restore();
        }

        static readonly ReportText LegendTexts = new ReportText(ReportLanguage.English);

        void InWorld(SKCanvas canvas, Action draw)
        {
            canvas.Save();
            canvas.Translate(_panX, _panY);
            canvas.Scale(_zoom, -_zoom);
            draw();
            canvas.Restore();
        }

        // ── Walls ──────────────────────────────────────────────────────────
        // The other layout's walls are drawn as its calculation had them
        void DrawWalls(SKCanvas canvas, SKColor ink, bool other)
        {
            using var paint = WallPen(ink, 2f);
            IEnumerable<(Vec2 Start, Vec2 End)> walls = other ? Comparison.OtherInput.Walls.Select(w => (w.Start, w.End)) : _walls.Select(w => (w.Start, w.End));
            InWorld(canvas, () => { foreach (var w in walls) canvas.DrawLine((float)w.Start.X, (float)w.Start.Y, (float)w.End.X, (float)w.End.Y, paint); });
        }

        // Wall shown in the info card, else the one selected in the table: its whole group in the accent colour, the clicked segment stronger
        void DrawSelectedWall(SKCanvas canvas)
        {
            WallLineGroupViewModel wall = _selWall ?? (_showsListedWall ? ListedWall : null);
            if (wall == null) return;
            using var group = WallPen(AccentColor.WithAlpha(0xB0), 3f);
            using var segment = WallPen(AccentColor, 5f);
            InWorld(canvas, () =>
            {
                for (int i = 0; i < _walls.Count; i++)
                    if (_wallOwners[i] == wall) DrawWall(canvas, _walls[i], group);
                if (_selSeg != null) DrawWall(canvas, _selSeg, segment);
            });
        }

        // As thick at every zoom
        SKPaint WallPen(SKColor colour, float width) => new SKPaint
        {
            Color = colour, StrokeWidth = width * PixelScale / _zoom, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round
        };

        static void DrawWall(SKCanvas canvas, WallSegment2D w, SKPaint paint) =>
            canvas.DrawLine((float)w.Start.X, (float)w.Start.Y, (float)w.End.X, (float)w.End.Y, paint);

        // ── Speaker symbols ────────────────────────────────────────────────
        /// <summary>Device pixels: 7 on the screen, at least 0.25 m on the plan.</summary>
        float SpeakerRadius => Math.Max(0.25f * _zoom, 7f * PixelScale);

        // The speakers of a pane: this area's as they are now, or those the other layout was calculated with.
        IEnumerable<(SpeakerInstance Live, Vec3 Position, Vec3 Facing, bool Aimable, string Line)> SpeakersOf(bool other)
        {
            if (!other)
                return _speakers.Select(s => (s, s.Position, s.FacingDirection, _aimableSpeakers.Contains(s), s.AbLine));
            // The calculation does not keep the A/B line; the same element here knows it
            ILookup<int, string> lines = _speakers.ToLookup(s => s.ElementId, s => s.AbLine);
            return Comparison.OtherInput.Sources.Select(s => ((SpeakerInstance)null, s.Position, s.FacingDirection,
                s.Profile != null && JobInputBuilder.IsAimAdjustable(s.Profile.ProfileSource), lines[s.ElementId].FirstOrDefault()));
        }

        SKPoint OnPane(Vec3 p) => new SKPoint((float)p.X * _zoom + _panX, -(float)p.Y * _zoom + _panY);

        // On the difference map: a hollow ring where a speaker stood in the other layout, joined to where it is now.
        void DrawFormerSpeakers(SKCanvas canvas)
        {
            float radius = SpeakerRadius, s = PixelScale;
            JobDifference changes = Comparison.Changes;
            // Light under dark, so it shows on every colour and beside the rooms
            foreach (var (colour, width) in new[] { (SpeakerRing.WithAlpha(200), 4.5f * s), (SpeakerFill, 2f * s) })
            {
                using var ring = new SKPaint { Color = colour, StrokeWidth = width, Style = SKPaintStyle.Stroke, IsAntialias = true };
                using var path = ring.Clone();
                if (width < 4f * s) path.PathEffect = SKPathEffect.CreateDash(new[] { 5f * s, 3f * s }, 0f);
                foreach (SpeakerMove m in changes.Moved)
                {
                    SKPoint a = OnPane(m.From), b = OnPane(m.To);
                    float len = SKPoint.Distance(a, b);
                    canvas.DrawCircle(a, radius, ring);
                    if (len <= 2f * radius) continue;
                    float dx = (b.X - a.X) * radius / len, dy = (b.Y - a.Y) * radius / len;
                    canvas.DrawLine(a.X + dx, a.Y + dy, b.X - dx, b.Y - dy, path);
                }
                foreach (Vec3 p in changes.Removed) canvas.DrawCircle(OnPane(p), radius, ring);
            }
        }

        void DrawSpeakers(SKCanvas canvas, bool other)
        {
            float radius = SpeakerRadius, s = PixelScale;

            using var fill   = new SKPaint { Color = SpeakerFill, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var ring   = new SKPaint { Color = SpeakerRing, StrokeWidth = 1.5f * s, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var aim    = new SKPaint { Color = SpeakerFill, StrokeWidth = 2f * s, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            using var casing = new SKPaint { Color = SpeakerRing.WithAlpha(200), StrokeWidth = 4.5f * s, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            using var label  = new SKPaint { Color = SKColors.White, TextSize = 9f * s, IsAntialias = true, TextAlign = SKTextAlign.Center, Typeface = PlanFonts.Bold };

            foreach (var sp in SpeakersOf(other))
            {
                SKPoint at = OnPane(sp.Position);
                float x = at.X, y = at.Y;
                float dx = (float)sp.Facing.X, dy = (float)sp.Facing.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len > 0.15f && sp.Aimable)
                {
                    float k = radius * 2.5f / len;
                    canvas.DrawLine(x, y, x + dx * k, y - dy * k, casing);
                    canvas.DrawLine(x, y, x + dx * k, y - dy * k, aim);
                }
                canvas.DrawCircle(x, y, radius, fill);
                canvas.DrawCircle(x, y, radius, ring);

                // Aimable speaker under the cursor or being dragged: a halo says it can be grabbed
                if (sp.Live != null && (sp.Live == _hoverSpk || sp.Live == _rotatingSpk))
                {
                    canvas.DrawCircle(x, y, radius * 1.7f, casing);
                    canvas.DrawCircle(x, y, radius * 1.7f, aim);
                }
                if (!string.IsNullOrEmpty(sp.Line)) canvas.DrawText(sp.Line, x, y + label.TextSize * 0.35f, label);
            }
        }

        // ── Aim hint (screen-space): "Drag to aim" on hover, the live angle while dragging ──
        void DrawAimHint(SKCanvas canvas)
        {
            SpeakerInstance s = _rotatingSpk ?? _hoverSpk;
            if (s == null) return;

            string text = _rotatingSpk != null
                ? $"{(Math.Atan2(s.FacingDirection.Y, s.FacingDirection.X) * 180.0 / Math.PI + 360.0) % 360.0:F0}°"
                : "Drag to aim";
            float sx =  (float)s.Position.X * _zoom + _panX;
            float sy = -(float)s.Position.Y * _zoom + _panY;
            float r  = SpeakerRadius * 1.7f;

            using var tf = new SKPaint
            {
                Color       = TextBright,
                TextSize    = 11f * PixelScale,
                IsAntialias = true,
                Typeface    = PlanFonts.Regular,
            };
            using var bg = new SKPaint { Color = LegendBg, Style = SKPaintStyle.Fill, IsAntialias = true };
            float tw = tf.MeasureText(text);
            float padX = 6f * PixelScale, h = 18f * PixelScale;
            float bx = sx + r + 4f * PixelScale;
            float by = sy - h * 0.5f;
            canvas.DrawRoundRect(bx, by, tw + 2 * padX, h, h * 0.5f, h * 0.5f, bg);
            canvas.DrawText(text, bx + padX, by + h * 0.5f + tf.TextSize * 0.35f, tf);
        }

        // ── Which layout a pane shows (screen-space, bottom right) ─────────
        void DrawCaption(SKCanvas canvas, bool other)
        {
            PlanView view = ActiveView;
            if (view == PlanView.ThisArea) return;
            string text = view == PlanView.Difference ? $"Change from {Comparison.OtherName} to {Comparison.Name}"
                : other ? Comparison.OtherName : Comparison.Name;

            float scale = PixelScale;
            using var tf = new SKPaint
            {
                Color       = TextBright,
                TextSize    = 12f * scale,
                IsAntialias = true,
                Typeface    = PlanFonts.Bold,
            };
            using var bg = new SKPaint { Color = LegendBg, Style = SKPaintStyle.Fill, IsAntialias = true };
            float padX = 10f * scale, h = 24f * scale, margin = 10f * scale;
            float room = _canvasW - 2f * (margin + padX) - (other || !_split ? 120f * scale : 0f);   // the scale bar lies bottom left
            while (text.Length > 4 && tf.MeasureText(text) > room) text = text.Substring(0, text.Length - 2) + "…";
            float tw = tf.MeasureText(text);
            float x = _canvasW - margin - tw - 2f * padX, y = _canvasH - margin - h;
            canvas.DrawRoundRect(x, y, tw + 2f * padX, h, 6f * scale, 6f * scale, bg);
            canvas.DrawText(text, x + padX, y + h * 0.5f + tf.TextSize * 0.35f, tf);
        }

        // ── Scale bar ──────────────────────────────────────────────────────
        void DrawScaleBar(SKCanvas canvas, float ch)
        {
            // Target bar: roughly 80 px wide → find nearest nice world distance
            float s = PixelScale, targetPx = 80f * s;
            float worldDist = targetPx / _zoom;

            // Round to a nice number
            float[] nice = { 0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f, 20f, 50f, 100f };
            float barWorld = nice.OrderBy(n => Math.Abs(n - worldDist)).First();
            float barPx    = barWorld * _zoom;

            float bx = 14f * s;
            float by = ch - 14f * s;

            using var linePaint = new SKPaint
            {
                Color = TextMid,
                StrokeWidth = 1.5f * s,
                Style = SKPaintStyle.Stroke,
                IsAntialias = true,
            };
            using var textPaint = new SKPaint
            {
                Color      = TextMid,
                TextSize   = 11f * s,
                IsAntialias = true,
                Typeface   = PlanFonts.Regular,
            };

            // Readable where the plan lies under it
            string label = barWorld >= 1f ? $"{barWorld:F0} m" : $"{barWorld * 100f:F0} cm";
            using (var bg = new SKPaint { Color = LegendBg, Style = SKPaintStyle.Fill, IsAntialias = true })
                canvas.DrawRoundRect(new SKRect(bx - 6f * s, by - 20f * s, bx + Math.Max(barPx, textPaint.MeasureText(label)) + 6f * s, by + 8f * s), 6f * s, 6f * s, bg);

            // Horizontal line with end ticks
            canvas.DrawLine(bx, by, bx + barPx, by, linePaint);
            canvas.DrawLine(bx, by - 3f * s, bx, by + 3f * s, linePaint);
            canvas.DrawLine(bx + barPx, by - 3f * s, bx + barPx, by + 3f * s, linePaint);

            canvas.DrawText(label, bx + barPx * 0.5f - textPaint.MeasureText(label) * 0.5f, by - 6f * s, textPaint);
        }

        // ── Empty state message ────────────────────────────────────────────
        void DrawEmptyMessage(SKCanvas canvas, float cw, float ch)
        {
            float s = PixelScale;
            using var primary = new SKPaint
            {
                Color      = TextMid,
                TextSize   = 13f * s,
                IsAntialias = true,
                Typeface   = PlanFonts.Regular,
                TextAlign  = SKTextAlign.Center,
            };
            using var hint = primary.Clone();
            hint.TextSize = 11f * s;
            hint.Color    = TextDim;

            canvas.DrawText("Detect the walls or pick speakers",     cw * 0.5f, ch * 0.5f - 12f * s, primary);
            canvas.DrawText("to see the 2D scene, then run analysis.",    cw * 0.5f, ch * 0.5f + 6f * s,  primary);
            canvas.DrawText("Pan: left-drag  ·  Zoom: scroll wheel",      cw * 0.5f, ch * 0.5f + 28f * s, hint);
        }

        // ── Input: mouse ───────────────────────────────────────────────────
        void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                // Grabbing the plan stops any glide or animated fit exactly where it is.
                StopMotion();
                var mpos = ToCanvas(e.GetPosition(SkCanvas));

                if (_probeMode)
                {
                    PlaceProbePin(mpos.X, mpos.Y);
                    e.Handled = true;
                    return;
                }

                // Start speaker-rotation drag when clicking near a speaker symbol
                var spk  = HitTestSpeaker(mpos.X, mpos.Y);
                if (spk != null)
                {
                    _rotatingSpk = spk;
                    _rotateStartFacing = spk.FacingDirection;
                    SkCanvas.CaptureMouse();
                    Refresh();
                    e.Handled = true;
                    return;
                }

                _isPanning  = true;
                _lastMouse  = mpos;
                _pressPos   = mpos;
                _panHistory.Clear();
                _panHistory.Add((Now, mpos.X, mpos.Y));
                SkCanvas.CaptureMouse();
            }
        }

        void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            var cur = ToCanvas(e.GetPosition(SkCanvas));

            if (_rotatingSpk != null)
            {
                float wx = (cur.X - _panX) / _zoom;
                float wy = -(cur.Y - _panY) / _zoom;
                double dx   = wx - _rotatingSpk.Position.X;
                double dy   = wy - _rotatingSpk.Position.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist > 0.05)   // ignore jitter when cursor is right on top
                {
                    double fz   = _rotatingSpk.FacingDirection.Z;
                    double hLen = Math.Sqrt(Math.Max(0.0, 1.0 - fz * fz));
                    if (hLen < 1e-6) hLen = 1.0;
                    _rotatingSpk.FacingDirection = new Vec3(
                        dx / dist * hLen, dy / dist * hLen, fz);
                }
                Refresh();
                return;
            }

            if (_isPanning)
            {
                // 1:1 with the pointer: the point grabbed stays under it
                _panX += cur.X - _lastMouse.X;
                _panY += cur.Y - _lastMouse.Y;
                if (!IsClick(cur)) _fitted = false;
                _lastMouse = cur;
                double now = Now;
                _panHistory.Add((now, cur.X, cur.Y));
                _panHistory.RemoveAll(s => now - s.T > 0.1);
                Refresh();
                return;
            }

            // Hover: highlight an aimable speaker and label it ("Drag to aim"); the canvas keeps its pan cursor.
            if (!_probeMode)
            {
                var spk = HitTestSpeaker(cur.X, cur.Y);
                if (spk != _hoverSpk)
                {
                    _hoverSpk = spk;
                    Refresh();
                }
            }
        }

        void Canvas_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_hoverSpk == null || _rotatingSpk != null) return;
            _hoverSpk = null;
            Refresh();
        }

        // Facing of the speaker being aimed when the drag started
        Vec3 _rotateStartFacing;

        // Capture lost mid-drag (a Revit dialog, Alt+Tab): end the drag without committing it, so the plan
        // doesn't keep panning or aiming on hover
        void Canvas_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_rotatingSpk != null)
            {
                _rotatingSpk.FacingDirection = _rotateStartFacing;
                _rotatingSpk = null;
                Refresh();
            }
            _isPanning = false;
        }

        // Whether the pointer is still (about) where it was pressed
        bool IsClick(SKPoint now)
        {
            float slop = ClickSlopDip * PixelScale;
            float dx = now.X - _pressPos.X, dy = now.Y - _pressPos.Y;
            return dx * dx + dy * dy <= slop * slop;
        }

        void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_rotatingSpk != null)
            {
                double angleDeg = Math.Atan2(
                    _rotatingSpk.FacingDirection.Y,
                    _rotatingSpk.FacingDirection.X) * 180.0 / Math.PI;
                double startDeg = Math.Atan2(_rotateStartFacing.Y, _rotateStartFacing.X) * 180.0 / Math.PI;
                double turned = Math.Abs(Math.IEEERemainder(angleDeg - startDeg, 360));
                // A click without a drag aims nothing (no model change, no undo entry)
                if (turned > 0.5) OnSpeakerRotated?.Invoke(_rotatingSpk.ElementId, angleDeg);
                else _rotatingSpk.FacingDirection = _rotateStartFacing;
                _rotatingSpk = null;
                SkCanvas.ReleaseMouseCapture();
                Refresh();
                return;
            }

            if (!_isPanning) return;
            _isPanning = false;
            SkCanvas.ReleaseMouseCapture();

            // Press and release in (about) the same place: a click, which picks a wall or closes the card
            var up = ToCanvas(e.GetPosition(SkCanvas));
            if (IsClick(up))
            {
                SelectWallAt(up.X, up.Y);
                return;
            }
            StartGlide();
        }

        // Continues a flick at the release velocity and lets it slow down (no glide after a pause).
        void StartGlide()
        {
            if (ThemeManager.ReducedMotion || _panHistory.Count < 2) return;
            var first = _panHistory[0];
            var last = _panHistory[_panHistory.Count - 1];
            double span = last.T - first.T;
            if (span < 0.01 || Now - last.T > 0.05) return;

            _velX = (float)((last.X - first.X) / span);
            _velY = (float)((last.Y - first.Y) / span);
            float speed = (float)Math.Sqrt(_velX * _velX + _velY * _velY);
            if (speed < MinGlideSpeed) return;
            const float maxSpeed = 6000f;
            if (speed > maxSpeed)
            {
                _velX *= maxSpeed / speed;
                _velY *= maxSpeed / speed;
            }
            _gliding = true;
            EnsureTicking();
        }

        void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            var pos = ToCanvas(e.GetPosition(SkCanvas));
            _fitAnimating = false;
            _gliding = false;
            _fitted = false;

            // World point under the cursor now; it stays under the cursor while the zoom settles.
            _zoomAnchor = pos;
            _anchorWx =  (pos.X - _panX) / _zoom;
            _anchorWy = -(pos.Y - _panY) / _zoom;

            // Proportional to the wheel delta, so precision touchpads zoom in small steps
            float factor = (float)Math.Pow(1.15, e.Delta / 120.0);
            float from = _zoomAnimating ? _zoomTarget : _zoom;
            _zoomTarget = Math.Min(Math.Max(from * factor, 2f), 8000f);

            if (ThemeManager.ReducedMotion)
            {
                _zoom = _zoomTarget;
                _panX = pos.X - _anchorWx * _zoom;
                _panY = pos.Y + _anchorWy * _zoom;
                Refresh();
                return;
            }
            _zoomAnimating = true;
            EnsureTicking();
        }

        // ── Fit button ─────────────────────────────────────────────────────
        void FitBtn_Click(object sender, RoutedEventArgs e)
        {
            _fitPending = true;
            _animateNextFit = true;
            Refresh();
        }

        // ── Colours, isolines, values or criteria ──────────────────────────
        void DisplayBtn_Click(object sender, RoutedEventArgs e) =>
            SetCurrentValue(DisplayProperty, sender == IsolinesBtn ? PlanDisplay.Isolines : sender == ValuesBtn ? PlanDisplay.Values
                : sender == CriteriaBtn ? PlanDisplay.Criteria : PlanDisplay.Colours);

        void DisplayChanged()
        {
            CriteriaBtn.IsEnabled = CanShowCriteria;
            PlanDisplay shown = Shown;
            foreach (var (button, display) in new[] { (ColoursBtn, PlanDisplay.Colours), (IsolinesBtn, PlanDisplay.Isolines), (ValuesBtn, PlanDisplay.Values), (CriteriaBtn, PlanDisplay.Criteria) })
                if (TryFindResource(shown == display ? "ViewerTool.Active" : "ViewerTool") is Style style) button.Style = style;
            Refresh();
        }

        // ── Probe button ───────────────────────────────────────────────────
        void ProbeBtn_Click(object sender, RoutedEventArgs e)
        {
            _probeMode = !_probeMode;
            UpdateProbeBtn();
            SkCanvas.Cursor = _probeMode ? Cursors.Cross : Cursors.Hand;
        }

        // The active tool gets the accent fill, like a selected toolbar item.
        void UpdateProbeBtn()
        {
            if (TryFindResource(_probeMode ? "ViewerTool.Active" : "ViewerTool") is Style style)
                ProbeBtn.Style = style;
            ProbeBtn.ToolTip = _probeMode
                ? "Probe is on: click the plan to pin a reading. Click here to turn it off."
                : "Probe: click the plan to pin a reading";
        }

        void ClearPinsBtn_Click(object sender, RoutedEventArgs e)
        {
            _probePins.Clear();
            UpdateClearPinsBtn();
            Refresh();
        }

        void UpdateClearPinsBtn()
            => ClearPinsBtn.Visibility = _probePins.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // ── Probe placement ────────────────────────────────────────────────
        void PlaceProbePin(float screenX, float screenY)
        {
            if (JobOutput == null || JobOutput.Results.Count == 0) return;
            float wx =  (screenX - _panX) / _zoom;
            float wy = -(screenY - _panY) / _zoom;
            int i = FindNearestResult(wx, wy);
            if (i < 0) return;
            ReceiverResult r = JobOutput.Results[i];
            _probePins.Add(new ProbePin
            {
                WorldX      = (float)r.Position.X,
                WorldY      = (float)r.Position.Y,
                Result      = r,
                ResultIndex = i,
                Index       = _probePins.Count + 1,
            });
            UpdateClearPinsBtn();
            Refresh();
        }

        // Hit-test: returns the speaker within 8 screen pixels of (screenX, screenY), or null.
        // The other layout's speakers can't be aimed: they belong to another area.
        SpeakerInstance HitTestSpeaker(float screenX, float screenY)
        {
            if (_speakers.Count == 0 || _mouseInOther) return null;
            float wx   = (screenX - _panX) / _zoom;
            float wy   = -(screenY - _panY) / _zoom;
            float hitR = 10f * PixelScale / _zoom;  // 10 DIP hit radius
            SpeakerInstance best  = null;
            double          bestD = hitR;
            foreach (var s in _aimableSpeakers)
            {
                double dx = s.Position.X - wx;
                double dy = s.Position.Y - wy;
                double d  = Math.Sqrt(dx * dx + dy * dy);
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        // True when (screenX, screenY) is on any speaker symbol (aimable or not): speakers win over walls.
        bool IsOnSpeaker(float screenX, float screenY)
        {
            if (_speakers.Count == 0) return false;
            float wx   = (screenX - _panX) / _zoom;
            float wy   = -(screenY - _panY) / _zoom;
            float hitR = Math.Max(0.25f, 10f * PixelScale / _zoom);   // the drawn symbol, at least 10 DIP
            foreach (var s in _speakers)
            {
                double dx = s.Position.X - wx;
                double dy = s.Position.Y - wy;
                if (dx * dx + dy * dy <= hitR * hitR) return true;
            }
            return false;
        }

        // ── Wall info card ─────────────────────────────────────────────────

        // Click on the plan (not a pan): opens the card for the wall line under the pointer, or closes it.
        void SelectWallAt(float screenX, float screenY)
        {
            int idx = -1;
            float wx = (screenX - _panX) / _zoom;
            float wy = -(screenY - _panY) / _zoom;
            if (!_mouseInOther && !IsOnSpeaker(screenX, screenY))
                idx = HeatmapMath.NearestWallSegment(_walls, wx, wy, WallHitDip * PixelScale / _zoom);

            if (idx < 0)
            {
                CloseWallCard();
                return;
            }

            var group = _wallOwners[idx];
            if (group != _selWall)
            {
                if (_selWall != null) _selWall.PropertyChanged -= OnSelectedWallChanged;
                _selWall = group;
                _selWall.PropertyChanged += OnSelectedWallChanged;
            }
            _selSeg = _walls[idx];
            _selWx = wx;
            _selWy = wy;
            UpdateWallCardText();
            WallCard.Visibility = Visibility.Visible;
            OnWallClicked?.Invoke(group);
            SkCanvas.Focus();   // so Esc reaches Viewer_KeyDown
            Refresh();          // highlight + position the card
        }

        void CloseWallCard()
        {
            if (_selWall == null && WallCard.Visibility != Visibility.Visible) return;
            if (_selWall != null) _selWall.PropertyChanged -= OnSelectedWallChanged;
            _selWall = null;
            _selSeg = null;
            WallCard.Visibility = Visibility.Collapsed;
            Refresh();
        }

        // Wall type or height edited on the Model page while the card is open
        void OnSelectedWallChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateWallCardText();

        void UpdateWallCardText()
        {
            if (_selWall == null) return;
            WallLineGroup g = _selWall.GetGroup();
            WallTypeInfo type = g.WallType ?? WallTypeCatalog.Default;

            WallCardTitle.Text = string.IsNullOrWhiteSpace(g.LineStyleName) ? "Wall" : g.LineStyleName;
            WallCardTitle.ToolTip = WallCardTitle.Text;
            WallCardSubtitle.Text = g.NeedsCheck ? "Wall type guessed" : "Wall type";
            WallCardType.Text = type.DisplayName;
            WallCardStc.Text = g.RatingText + (g.HasOwnInsulation ? " (your values)" : "");
            WallCardSurface.Text = HeatmapMath.WallSurfaceLabel(type.Surface);
            WallCardHeight.Text = g.HeightM > 0 ? $"{g.HeightM:F2} m (low wall)" : "Full height";

            if (_selSeg != null)
            {
                string thick = _selSeg.ThicknessM > 0 ? $"{_selSeg.ThicknessM * 1000.0:F0} mm thick" : "thickness not set";
                WallCardSegment.Text = $"{_selSeg.Length:F2} m long · {thick}";
            }
            else WallCardSegment.Text = "—";

            int count = g.Segments.Count > 0 ? g.Segments.Count : g.SegmentCount;
            double total = g.TotalLengthM > 0 ? g.TotalLengthM : g.Segments.Sum(s => s.Length);
            WallCardGroup.Text = $"{count} segment{(count == 1 ? "" : "s")} · {total:F1} m";
        }

        // Keeps the card beside the clicked point (flipped to stay inside the viewer); hidden while that point is
        // off screen. Called after every paint, so it follows panning, zooming, glides and animated fits.
        void PositionWallCard()
        {
            if (_selWall == null || WallCard.Visibility != Visibility.Visible) return;
            float scale = PixelScale;
            double ax = ( _selWx * _zoom + _panX + _thisPane.X) / scale;
            double ay = (-_selWy * _zoom + _panY + _thisPane.Y) / scale;
            double vw = ActualWidth, vh = ActualHeight;

            bool onScreen = ax >= _thisPane.X / scale && ay >= _thisPane.Y / scale && ax <= vw && ay <= vh;
            WallCard.Opacity = onScreen ? 1.0 : 0.0;
            WallCard.IsHitTestVisible = onScreen;
            if (!onScreen) return;

            double cw = WallCard.ActualWidth > 0 ? WallCard.ActualWidth : WallCard.Width;
            double ch = WallCard.ActualHeight > 0 ? WallCard.ActualHeight : 180;
            const double gap = 14, edge = 8;
            double x = ax + gap, y = ay + gap;
            if (x + cw > vw - edge) x = ax - gap - cw;
            if (y + ch > vh - edge) y = ay - gap - ch;
            _wallCardShift.X = Math.Max(edge, Math.Min(x, vw - edge - cw));
            _wallCardShift.Y = Math.Max(edge, Math.Min(y, vh - edge - ch));
        }

        void WallCardCloseBtn_Click(object sender, RoutedEventArgs e) => CloseWallCard();

        void Viewer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || _selWall == null) return;
            CloseWallCard();
            e.Handled = true;
        }

        // Index into JobOutput.Results, -1 without results
        int FindNearestResult(float wx, float wy)
        {
            int    best  = -1;
            double bestD = double.MaxValue;
            for (int i = 0; i < (JobOutput?.Results.Count ?? 0); i++)
            {
                double dx = JobOutput.Results[i].Position.X - wx;
                double dy = JobOutput.Results[i].Position.Y - wy;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD) { bestD = d2; best = i; }
            }
            return best;
        }

        // Re-sample all placed pins against the current JobOutput results.
        // Called whenever a new analysis result arrives.
        void RefreshPinValues()
        {
            if (JobOutput == null || JobOutput.Results.Count == 0 || _probePins.Count == 0) return;
            for (int i = 0; i < _probePins.Count; i++)
            {
                var pin = _probePins[i];
                pin.ResultIndex = FindNearestResult(pin.WorldX, pin.WorldY);
                pin.Result      = JobOutput.Results[pin.ResultIndex];
                _probePins[i]   = pin;
            }
        }

        // ── Pin markers (world-space) ──────────────────────────────────────
        void DrawPinMarkers(SKCanvas canvas)
        {
            if (_probePins.Count == 0) return;
            float r  = 5f * PixelScale / _zoom;
            float sw = 1.5f * PixelScale / _zoom;
            using var fill = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40, 230), Style = SKPaintStyle.Fill, IsAntialias = true };
            using var ring = new SKPaint { Color = new SKColor(0x22, 0x22, 0x22, 220), StrokeWidth = sw, Style = SKPaintStyle.Stroke, IsAntialias = true };
            foreach (var p in _probePins)
            {
                canvas.DrawCircle(p.WorldX, p.WorldY, r, fill);
                canvas.DrawCircle(p.WorldX, p.WorldY, r, ring);
            }
        }

        // ── Pin callout labels (screen-space) ──────────────────────────────
        // A pin stands in both plans. Each reads its own layout, the difference map both: "SPL 71.2 → 74.0 dB".
        void DrawPinLabels(SKCanvas canvas, float cw, float ch, bool otherPane)
        {
            if (_probePins.Count == 0) return;
            float s = PixelScale;
            using var bgPaint   = new SKPaint { Color = new SKColor(0x12, 0x12, 0x12, 0xEE), Style = SKPaintStyle.Fill };
            using var brdPaint  = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40, 0xB0), StrokeWidth = 1f * s, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var stemPaint = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40, 0x80), StrokeWidth = 1f * s, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var hdrPaint  = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40), TextSize = 11f * s, Typeface = PlanFonts.Regular, IsAntialias = true };
            using var valPaint  = new SKPaint { Color = new SKColor(0xCC, 0xCC, 0xCC), TextSize = 11f * s, Typeface = PlanFonts.Regular, IsAntialias = true };

            float lineH = 14f * s;
            float padX  = 6f * s;
            float padY  = 4f * s;

            foreach (var p in _probePins)
            {
                float sx =  p.WorldX * _zoom + _panX;
                float sy = -p.WorldY * _zoom + _panY;

                string header = $"Pin {p.Index}";
                ReceiverResult here = p.Result, there = ActiveView == PlanView.ThisArea ? null : Comparison.OtherAt[p.ResultIndex];
                string l1, l2;
                if (otherPane && there == null)
                {
                    l1 = "No value here";
                    l2 = "";
                }
                else if (ActiveView == PlanView.Difference && there != null)
                {
                    l1 = $"SPL  {there.SplDb:F1} → {here.SplDb:F1} dB";
                    l2 = $"STI  {there.Sti:F2} → {here.Sti:F2}";
                }
                else
                {
                    ReceiverResult shown = otherPane ? there : here;
                    l1 = $"SPL  {shown.SplDb:F1} dB";
                    l2 = $"STI  {shown.Sti:F2}";
                }

                float tw   = Math.Max(hdrPaint.MeasureText(header),
                             Math.Max(valPaint.MeasureText(l1), valPaint.MeasureText(l2)));
                float boxW = tw + 2f * padX;
                float boxH = 3f * lineH + 2f * padY;

                float bx = sx + 10f * s;
                float by = sy - boxH - 10f * s;
                if (bx + boxW > cw - 4f * s) bx = sx - boxW - 10f * s;
                if (by < 4f * s)              by = sy + 10f * s;

                canvas.DrawLine(sx, sy, bx + boxW * 0.5f, by + boxH, stemPaint);
                canvas.DrawRoundRect(bx, by, boxW, boxH, 3f * s, 3f * s, bgPaint);
                canvas.DrawRoundRect(bx, by, boxW, boxH, 3f * s, 3f * s, brdPaint);
                canvas.DrawText(header, bx + padX, by + padY + lineH,        hdrPaint);
                canvas.DrawText(l1,     bx + padX, by + padY + lineH * 2f,   valPaint);
                canvas.DrawText(l2,     bx + padX, by + padY + lineH * 3f,   valPaint);
            }
        }
    }
}
