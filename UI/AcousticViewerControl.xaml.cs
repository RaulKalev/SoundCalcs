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
    /// Renders boundary walls, speaker symbols and a SPL/STI heatmap onto a
    /// SkiaSharp surface that WPF GPU-composites via DirectX.
    ///
    /// LOD progression: when new results arrive the heatmap is first drawn at
    /// 4× block size (coarse, instant), then sharpened to 2× after ~350 ms,
    /// and to native grid resolution after ~700 ms — giving a "focus-in" feel.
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
        // ── Heatmap colours: red (low/quiet) → green (high/loud) ──
        // Gradient stops and interpolation live in HeatmapMath so the headless
        // harness renders exactly the same colours.

        static readonly SKColor SpeakerFill    = new SKColor(0x40, 0x90, 0xFF);
        static readonly SKColor SpeakerRing    = new SKColor(0x80, 0xB8, 0xFF);
        static readonly SKColor DirColor       = new SKColor(0xFF, 0xFF, 0x60, 200);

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

        // ── LOD state ──────────────────────────────────────────────────────
        // lodStep = 4 → sample every 4th receiver, draw 4× blocks (coarse)
        // lodStep = 2 → every 2nd receiver, 2× blocks
        // lodStep = 1 → all receivers, exact grid spacing (full HD)
        int             _lodStep = 1;
        DispatcherTimer _lodTimer;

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

        // ── Heatmap cache ──────────────────────────────────────────────────
        /// <summary>A coloured grid and, once they are asked for, its contour lines.</summary>
        class HeatLayer : IDisposable
        {
            public SKBitmap Bitmap;
            public SKRect WorldRect;
            public HeatmapGrid Grid;
            public AcousticJobOutput Output;   // whose points the grid holds (for the rooms contour lines stay in)
            public List<FigureIsoline> Contours;
            public void Dispose() => Bitmap?.Dispose();
        }

        HeatLayer         _heat;             // this area, or the difference
        HeatLayer         _otherHeat;        // the other layout, side by side only
        AcousticJobOutput _heatSource;
        AreaComparison    _heatComparison;
        PlanView          _heatView;
        VisualizationMode _heatMode;
        double            _heatMinVal, _heatMaxVal;
        double            _diffStep;         // legend step of the difference map
        double[]          _diffVals;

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
                    c.StartLodProgression();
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

        public static readonly DependencyProperty ModeProperty =
            DependencyProperty.Register(nameof(Mode), typeof(VisualizationMode),
                typeof(AcousticViewerControl),
                new PropertyMetadata(VisualizationMode.SPL,
                    (d, _) => ((AcousticViewerControl)d).Refresh()));

        public static readonly DependencyProperty GridSpacingProperty =
            DependencyProperty.Register(nameof(GridSpacing), typeof(double),
                typeof(AcousticViewerControl),
                new PropertyMetadata(1.0,
                    (d, _) => ((AcousticViewerControl)d).Refresh()));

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
        public VisualizationMode Mode
        {
            get => (VisualizationMode)GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }
        public double GridSpacing
        {
            get => (double)GetValue(GridSpacingProperty);
            set => SetValue(GridSpacingProperty, value);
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
            Refresh();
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

        // Profile changes (e.g. Conical → Wall Mounted) change which speakers can be aimed
        void OnSpeakerGroupPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SpeakerGroupViewModel.ProfileSource)) return;
            RebuildGeometry();
            Refresh();
        }

        // ── LOD progression ────────────────────────────────────────────────
        void StartLodProgression()
        {
            _lodTimer?.Stop();
            _lodStep = 4;
            Refresh();

            int phase = 0;
            _lodTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _lodTimer.Tick += (_, __) =>
            {
                phase++;
                if (phase == 1)
                {
                    _lodStep = 2;
                    Refresh();
                }
                else
                {
                    _lodStep = 1;
                    Refresh();
                    _lodTimer.Stop();
                }
            };
            _lodTimer.Start();
        }

        void Refresh() => SkCanvas.InvalidateVisual();

        // ── Fit-to-content ─────────────────────────────────────────────────
        void FitView(float canvasW, float canvasH)
        {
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

        // Centres the world point (cx, cy) at the given zoom.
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
            if (_split)
            {
                // Half the room, and the legend must not hide a part of one plan that the other shows
                var fit = HeatmapMath.FitClearOfLegend(bw, bh, canvasW, canvasH, 32, LegendWidth, LegendHeight(HeatmapMath.ViewerLegendColors().Length));
                zoom = Math.Max((float)fit.Scale, 1f);
                cx += (canvasW * 0.5f - (float)fit.X) / zoom;
                cy -= (canvasH * 0.5f - (float)fit.Y) / zoom;
                return true;
            }
            const float pad = 64f;
            zoom = Math.Min((canvasW - 2f * pad) / bw, (canvasH - 2f * pad) / bh);
            zoom = Math.Max(zoom, 1f);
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

        // Divides the surface for the view on screen. When that changes, the same place stays in the middle.
        void LayoutPanes(float w, float h)
        {
            _surfaceW = w;
            bool split = ActiveView == PlanView.SideBySide;
            bool changed = split != _split;
            float cx = 0f, cy = 0f;
            if (changed && _canvasW > 0) CurrentCenter(out cx, out cy);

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
            bool keep = changed && _canvasW > 0;
            _canvasW = paneW;
            _canvasH = paneH;
            if (keep) SetView(cx, cy, _zoom);
        }

        // ── SKElement PaintSurface ─────────────────────────────────────────
        void OnPaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            SKCanvas canvas = e.Surface.Canvas;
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
            UpdateHeat();

            if (_split)
            {
                DrawPane(canvas, _otherPane, true);
                using var divider = new SKPaint { Color = TextDim, Style = SKPaintStyle.Fill };
                if (_thisPane.X > 0) canvas.DrawRect(w, 0f, PaneGap, h, divider);
                else canvas.DrawRect(0f, h, w, PaneGap, divider);
            }
            DrawPane(canvas, _thisPane, false);

            DrawLegend(canvas, e.Info.Width);
            DrawLodBadge(canvas, e.Info.Height);
            DrawScaleBar(canvas, e.Info.Height);
            PositionWallCard();
        }

        // One plan: this area's (or the difference), or the other layout's.
        void DrawPane(SKCanvas canvas, SKPoint origin, bool other)
        {
            HeatLayer heat = other ? _otherHeat : _heat;
            canvas.Save();
            canvas.ClipRect(new SKRect(origin.X, origin.Y, origin.X + _canvasW, origin.Y + _canvasH));
            canvas.Translate(origin.X, origin.Y);

            // ── World-space layer ─────────────────────────────────────────
            // Transform: screenX = worldX * _zoom + _panX
            //            screenY = -worldY * _zoom + _panY   (Y axis flipped)
            canvas.Save();
            canvas.Translate(_panX, _panY);
            canvas.Scale(_zoom, -_zoom);

            DrawHeatmap(canvas, heat);
            DrawContours(canvas, heat);
            if (other) DrawOtherWalls(canvas); else DrawWalls(canvas);
            if (ActiveView == PlanView.Difference) DrawFormerSpeakers(canvas);
            DrawSpeakers(canvas, other);
            DrawPinMarkers(canvas);

            canvas.Restore();

            // ── Screen-space overlays ─────────────────────────────────────
            DrawContourLabels(canvas, heat);
            DrawPinLabels(canvas, _canvasW, _canvasH, other);
            if (!other) DrawAimHint(canvas);
            DrawCaption(canvas, other);
            canvas.Restore();
        }

        // ── Heatmap ────────────────────────────────────────────────────────

        // Colours the grids again when the results, the quantity or the view changed.
        void UpdateHeat()
        {
            PlanView view = ActiveView;
            AreaComparison comparison = view == PlanView.ThisArea ? null : Comparison;
            if (ReferenceEquals(_heatSource, JobOutput) && ReferenceEquals(_heatComparison, comparison) && _heatView == view && _heatMode == Mode)
                return;
            _heat?.Dispose();
            _otherHeat?.Dispose();
            _heat = _otherHeat = null;
            _heatSource = JobOutput;
            _heatComparison = comparison;
            _heatView = view;
            _heatMode = Mode;
            if (JobOutput == null || JobOutput.Results.Count == 0) return;

            if (view == PlanView.Difference)
            {
                _diffVals = comparison.Differences(Mode);
                _diffStep = HeatmapMath.DifferenceStep(_diffVals, Mode);
                _heat = BuildLayer(JobOutput, _diffVals, v => HeatmapMath.DifferenceColor(v, _diffStep));
                return;
            }

            double[] vals = ValuesOf(JobOutput), others = comparison == null ? new double[0] : ValuesOf(comparison.OtherOutput);
            double[] known = vals.Where(v => !double.IsNaN(v)).ToArray(), knownOthers = others.Where(v => !double.IsNaN(v)).ToArray();
            if (known.Length + knownOthers.Length == 0) return;
            (_heatMinVal, _heatMaxVal) = HeatmapMath.ComputeSharedRange(known, knownOthers, Mode);
            double min = _heatMinVal, range = _heatMaxVal - _heatMinVal;
            _heat = BuildLayer(JobOutput, vals, v => HeatmapMath.SampleGradient((v - min) / range));
            if (comparison != null) _otherHeat = BuildLayer(comparison.OtherOutput, others, v => HeatmapMath.SampleGradient((v - min) / range));
        }

        double[] ValuesOf(AcousticJobOutput output) => output.Results.Select(r => AreaComparison.ValueOf(r, Mode)).ToArray();

        static HeatLayer BuildLayer(AcousticJobOutput output, double[] vals, Func<double, Rgba> color)
        {
            // Spacing comes from the results themselves, not the live Grid Spacing field,
            // so editing that field after a run can't scramble the bitmap.
            HeatmapGrid grid = HeatmapMath.BuildViewerGrid(output.Results, vals, color, HeatmapMath.ViewerGridSpacing(output.Results));
            if (grid == null) return null;
            return new HeatLayer
            {
                Grid = grid, Output = output, Bitmap = ToBitmap(grid),
                WorldRect = new SKRect((float)grid.WorldLeft, (float)grid.WorldBottom, (float)grid.WorldRight, (float)grid.WorldTop)
            };
        }

        static void DrawHeatmap(SKCanvas canvas, HeatLayer heat)
        {
            if (heat == null) return;

            // Bilinear filtering gives smooth zoom-independent interpolation
            // between grid cells — no blur needed, no zoom-dependent artefacts.
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium };
            canvas.DrawBitmap(heat.Bitmap, heat.WorldRect, paint);
        }

        static SKBitmap ToBitmap(HeatmapGrid grid)
        {
            var bmp = new SKBitmap(grid.Cols, grid.Rows, SKColorType.Bgra8888, SKAlphaType.Premul);
            bmp.Erase(SKColors.Transparent);

            for (int row = 0; row < grid.Rows; row++)
            {
                for (int col = 0; col < grid.Cols; col++)
                {
                    int idx = row * grid.Cols + col;
                    if (!grid.Filled[idx]) continue;
                    Rgba c = grid.Pixels[idx];
                    bmp.SetPixel(col, row, new SKColor(c.R, c.G, c.B, c.A));
                }
            }
            return bmp;
        }

        // ── Walls ──────────────────────────────────────────────────────────

        // Constant 2 screen-pixels regardless of zoom
        SKPaint WallPaint() => new SKPaint
        {
            Color       = WallColor,
            StrokeWidth = 2f / _zoom,
            Style       = SKPaintStyle.Stroke,
            IsAntialias = true,
            StrokeCap   = SKStrokeCap.Round,
        };

        // The other layout's walls, as its calculation had them
        void DrawOtherWalls(SKCanvas canvas)
        {
            using SKPaint paint = WallPaint();
            foreach (ComputeWall w in Comparison.OtherInput.Walls)
                canvas.DrawLine((float)w.Start.X, (float)w.Start.Y, (float)w.End.X, (float)w.End.Y, paint);
        }

        void DrawWalls(SKCanvas canvas)
        {
            if (_walls.Count == 0) return;

            using SKPaint paint = WallPaint();

            foreach (var w in _walls)
                canvas.DrawLine(
                    (float)w.Start.X, (float)w.Start.Y,
                    (float)w.End.X,   (float)w.End.Y,
                    paint);

            // Wall shown in the info card: its whole group in the accent colour, the clicked segment stronger
            if (_selWall == null) return;
            paint.Color       = AccentColor.WithAlpha(0xB0);
            paint.StrokeWidth = 3f * PixelScale / _zoom;
            for (int i = 0; i < _walls.Count; i++)
            {
                if (_wallOwners[i] != _selWall) continue;
                var w = _walls[i];
                canvas.DrawLine((float)w.Start.X, (float)w.Start.Y, (float)w.End.X, (float)w.End.Y, paint);
            }
            if (_selSeg != null)
            {
                paint.Color       = AccentColor;
                paint.StrokeWidth = 5f * PixelScale / _zoom;
                canvas.DrawLine((float)_selSeg.Start.X, (float)_selSeg.Start.Y,
                                (float)_selSeg.End.X,   (float)_selSeg.End.Y, paint);
            }
        }

        // ── Speaker symbols ────────────────────────────────────────────────

        // Radius: 8 screen-pixels, minimum 0.25 m in world space
        float SpeakerRadius => Math.Max(0.25f, 8f / _zoom);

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

        // On the difference map: a hollow ring where a speaker stood in the other layout, joined to where it is now.
        void DrawFormerSpeakers(SKCanvas canvas)
        {
            float radius = SpeakerRadius;
            using var ring = new SKPaint { Color = TextBright, StrokeWidth = 1.5f * PixelScale / _zoom, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var path = ring.Clone();
            path.PathEffect = SKPathEffect.CreateDash(new[] { 4f * PixelScale / _zoom, 3f * PixelScale / _zoom }, 0f);
            JobDifference changes = Comparison.Changes;
            foreach (SpeakerMove m in changes.Moved)
            {
                float x0 = (float)m.From.X, y0 = (float)m.From.Y, x1 = (float)m.To.X, y1 = (float)m.To.Y;
                float len = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                canvas.DrawCircle(x0, y0, radius, ring);
                if (len > 2f * radius)
                    canvas.DrawLine(x0 + (x1 - x0) * radius / len, y0 + (y1 - y0) * radius / len,
                                    x1 - (x1 - x0) * radius / len, y1 - (y1 - y0) * radius / len, path);
            }
            foreach (Vec3 p in changes.Removed)
                canvas.DrawCircle((float)p.X, (float)p.Y, radius, ring);
        }

        void DrawSpeakers(SKCanvas canvas, bool other)
        {
            float radius = SpeakerRadius;
            float sw     = 1.5f / _zoom;

            using var fill   = new SKPaint { Color = SpeakerFill.WithAlpha(200), Style = SKPaintStyle.Fill, IsAntialias = true };
            using var ring   = new SKPaint { Color = SpeakerRing,   StrokeWidth = sw, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var dir    = new SKPaint { Color = DirColor,       StrokeWidth = sw, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round };

            foreach (var s in SpeakersOf(other))
            {
                float sx = (float)s.Position.X;
                float sy = (float)s.Position.Y;

                // Project FacingDirection to XY plane for direction indicator
                float dx = (float)s.Facing.X;
                float dy = (float)s.Facing.Y;
                float hLen = (float)Math.Sqrt(dx * dx + dy * dy);

                if (hLen > 0.15f && s.Aimable)
                {
                    // Scale the indicator to 2.5× the symbol radius
                    float scale = radius * 2.5f / hLen;
                    canvas.DrawLine(sx, sy, sx + dx * scale, sy + dy * scale, dir);
                }

                canvas.DrawCircle(sx, sy, radius, fill);
                canvas.DrawCircle(sx, sy, radius, ring);

                // Aimable speaker under the cursor or being dragged: a halo says it can be grabbed
                if (s.Live != null && (s.Live == _hoverSpk || s.Live == _rotatingSpk))
                {
                    using var halo = new SKPaint { Color = DirColor, StrokeWidth = 2f * sw, Style = SKPaintStyle.Stroke, IsAntialias = true };
                    canvas.DrawCircle(sx, sy, radius * 1.7f, halo);
                }

                // Draw A/B line label centered on the speaker icon
                if (!string.IsNullOrEmpty(s.Line))
                {
                    canvas.Save();
                    canvas.Translate(sx, sy);
                    // Undo the world-space zoom and Y-flip so text renders upright at screen-pixel size
                    canvas.Scale(1f / _zoom, -1f / _zoom);
                    float fontSize = 9f;
                    using var labelPaint = new SKPaint
                    {
                        Color       = SKColors.White,
                        TextSize    = fontSize,
                        IsAntialias = true,
                        TextAlign   = SKTextAlign.Center,
                        Typeface    = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default,
                        FakeBoldText = true
                    };
                    canvas.DrawText(s.Line, 0f, fontSize * 0.35f, labelPaint);
                    canvas.Restore();
                }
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
            float r  = Math.Max(0.25f * _zoom, 8f) * 1.7f;

            using var tf = new SKPaint
            {
                Color       = TextBright,
                TextSize    = 11f * PixelScale,
                IsAntialias = true,
                Typeface    = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default,
            };
            using var bg = new SKPaint { Color = LegendBg, Style = SKPaintStyle.Fill, IsAntialias = true };
            float tw = tf.MeasureText(text);
            float padX = 6f * PixelScale, h = 18f * PixelScale;
            float bx = sx + r + 4f * PixelScale;
            float by = sy - h * 0.5f;
            canvas.DrawRoundRect(bx, by, tw + 2 * padX, h, h * 0.5f, h * 0.5f, bg);
            canvas.DrawText(text, bx + padX, by + h * 0.5f + tf.TextSize * 0.35f, tf);
        }

        // ── Colour legend (screen-space) ───────────────────────────────────
        // One for the whole surface: side by side both plans use the same colours.
        const float LegendPanelW = 108f, LegendPad = 8f, LegendTop = 10f, LegendTitleH = 14f, LegendRowH = 20f;
        const float LegendWidth = LegendPanelW + LegendPad + 6f;   // from the view's right edge
        static float LegendHeight(int rows) => LegendTop + LegendTitleH + rows * LegendRowH + LegendPad;

        void DrawLegend(SKCanvas canvas, float cw)
        {
            if (_heat == null && _otherHeat == null) return;  // nothing rendered yet

            // Bands from high (top) to low (bottom), in the range the heatmap was coloured with
            bool difference = _heatView == PlanView.Difference;
            List<(Rgba Color, string Label)> rows;
            if (difference) rows = HeatmapMath.DifferenceLegend(_diffStep, _heatMode);
            else
            {
                Rgba[] colors = HeatmapMath.ViewerLegendColors();
                double band = (_heatMaxVal - _heatMinVal) / colors.Length;
                rows = Enumerable.Range(0, colors.Length).Reverse().Select(i =>
                    (colors[i], HeatmapMath.ViewerLegendLabel(_heatMinVal + band * i, _heatMinVal + band * (i + 1), _heatMode))).ToList();
            }

            const float swW  = 16f;
            const float swH  = LegendRowH - 2f;
            const float txtX = swW + 6f;
            float ox      = cw - LegendPanelW - 6f;
            float oy      = LegendTop;

            using var bg = new SKPaint { Color = LegendBg, Style = SKPaintStyle.Fill };
            canvas.DrawRoundRect(ox - LegendPad, oy - LegendPad, LegendPanelW + LegendPad * 2f,
                LegendHeight(rows.Count) - (oy - LegendPad), 4f, 4f, bg);

            using var swatch = new SKPaint { Style = SKPaintStyle.Fill };
            using var tf = new SKPaint
            {
                Color      = TextBright,
                TextSize   = 10f,
                IsAntialias = true,
                Typeface   = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default,
            };
            using var header = tf.Clone();
            header.TextSize = 10f;
            header.Color    = TextMid;

            string modeLabel = _heatMode == VisualizationMode.SPL_A ? "dBA" : HeatmapMath.QuantityName(_heatMode);
            canvas.DrawText(difference ? "Change, " + modeLabel : modeLabel, ox, oy + 1f, header);

            float rowStart = oy + LegendTitleH;
            for (int row = 0; row < rows.Count; row++)
            {
                float sy = rowStart + row * LegendRowH;
                Rgba c = rows[row].Color;
                swatch.Color = new SKColor(c.R, c.G, c.B, c.A);
                canvas.DrawRect(ox, sy, swW, swH, swatch);
                canvas.DrawText(rows[row].Label, ox + txtX, sy + swH - 4f, tf);
            }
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
                Typeface    = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default,
            };
            using var bg = new SKPaint { Color = LegendBg, Style = SKPaintStyle.Fill, IsAntialias = true };
            float padX = 10f * scale, h = 24f * scale, margin = 10f * scale;
            float room = _canvasW - 2f * (margin + padX) - (other || !_split ? 120f : 0f);   // the scale bar lies bottom left
            while (text.Length > 4 && tf.MeasureText(text) > room) text = text.Substring(0, text.Length - 2) + "…";
            float tw = tf.MeasureText(text);
            float x = _canvasW - margin - tw - 2f * padX, y = _canvasH - margin - h;
            canvas.DrawRoundRect(x, y, tw + 2f * padX, h, 6f * scale, 6f * scale, bg);
            canvas.DrawText(text, x + padX, y + h * 0.5f + tf.TextSize * 0.35f, tf);
        }

        // ── LOD quality badge ──────────────────────────────────────────────
        void DrawLodBadge(SKCanvas canvas, float ch)
        {
            if (JobOutput == null || JobOutput.Results.Count == 0) return;

            string label = _lodStep == 1 ? "HD" : _lodStep == 2 ? "▲HD" : "...";
            var color = _lodStep == 1
                ? new SKColor(0x40, 0xCC, 0x60)
                : new SKColor(0xFF, 0xA0, 0x40);

            using var paint = new SKPaint
            {
                Color      = color,
                TextSize   = 10f,
                IsAntialias = true,
                Typeface   = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default,
            };
            canvas.DrawText(label, 10f, ch - 8f, paint);
        }

        // ── Scale bar ──────────────────────────────────────────────────────
        void DrawScaleBar(SKCanvas canvas, float ch)
        {
            // Target bar: roughly 80 px wide → find nearest nice world distance
            float targetPx = 80f;
            float worldDist = targetPx / _zoom;

            // Round to a nice number
            float[] nice = { 0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f, 20f, 50f, 100f };
            float barWorld = nice.OrderBy(n => Math.Abs(n - worldDist)).First();
            float barPx    = barWorld * _zoom;

            float bx = 10f;
            float by = ch - 22f;

            using var linePaint = new SKPaint
            {
                Color = TextMid,
                StrokeWidth = 1.5f,
                Style = SKPaintStyle.Stroke,
                IsAntialias = true,
            };
            using var textPaint = new SKPaint
            {
                Color      = TextMid,
                TextSize   = 9f,
                IsAntialias = true,
                Typeface   = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default,
            };

            // Horizontal line with end ticks
            canvas.DrawLine(bx, by, bx + barPx, by, linePaint);
            canvas.DrawLine(bx, by - 3f, bx, by + 3f, linePaint);
            canvas.DrawLine(bx + barPx, by - 3f, bx + barPx, by + 3f, linePaint);

            string label = barWorld >= 1f ? $"{barWorld:F0} m" : $"{barWorld * 100f:F0} cm";
            canvas.DrawText(label, bx + barPx * 0.5f - 12f, by - 5f, textPaint);
        }

        // ── Empty state message ────────────────────────────────────────────
        void DrawEmptyMessage(SKCanvas canvas, float cw, float ch)
        {
            using var primary = new SKPaint
            {
                Color      = TextMid,
                TextSize   = 13f,
                IsAntialias = true,
                Typeface   = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default,
                TextAlign  = SKTextAlign.Center,
            };
            using var hint = primary.Clone();
            hint.TextSize = 10f;
            hint.Color    = TextDim;

            canvas.DrawText("Select boundary lines or pick speakers",     cw * 0.5f, ch * 0.5f - 12f, primary);
            canvas.DrawText("to see the 2D scene, then run analysis.",    cw * 0.5f, ch * 0.5f + 6f,  primary);
            canvas.DrawText("Pan: left-drag  ·  Zoom: scroll wheel",      cw * 0.5f, ch * 0.5f + 26f, hint);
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
            float slop = ClickSlopDip * PixelScale;
            float mdx = up.X - _pressPos.X, mdy = up.Y - _pressPos.Y;
            if (mdx * mdx + mdy * mdy <= slop * slop)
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

        // ── Probe button ───────────────────────────────────────────────────
        // ── Contour lines ──────────────────────────────────────────────────
        bool _showContours;

        void ContoursBtn_Click(object sender, RoutedEventArgs e)
        {
            _showContours = !_showContours;
            if (TryFindResource(_showContours ? "ViewerTool.Active" : "ViewerTool") is Style style)
                ContoursBtn.Style = style;
            ContoursBtn.ToolTip = _showContours
                ? "Contour lines are on. Click to hide them."
                : "Contour lines: show lines of equal level on the heatmap";
            Refresh();
        }

        /// <summary>
        /// The same contour lines as the report's plans (per room, round levels of the colour range); on the difference
        /// map lines of equal change.
        /// </summary>
        void DrawContours(SKCanvas canvas, HeatLayer heat)
        {
            if (!_showContours || heat == null) return;
            bool difference = _heatView == PlanView.Difference;
            if (heat.Contours == null)
                heat.Contours = difference
                    ? PlanFigureBuilder.DifferenceIsolines(heat.Grid, heat.Output, _heatMode, HeatmapMath.DifferenceLevels(_diffVals, _diffStep))
                    : PlanFigureBuilder.Isolines(heat.Grid, heat.Output, _heatMode, _heatMinVal, _heatMaxVal);
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.2f * PixelScale / _zoom,
                // The difference map is pale where little changed, so its lines need the canvas's text colour
                Color = difference ? TextBright.WithAlpha(150) : new SKColor(0, 0, 0, 160),
                IsAntialias = true
            };
            foreach (var iso in heat.Contours)
                foreach (var line in iso.Lines)
                {
                    if (line.Count < 2) continue;
                    using var path = new SKPath();
                    path.MoveTo((float)line[0].X, (float)line[0].Y);
                    for (int i = 1; i < line.Count; i++) path.LineTo((float)line[i].X, (float)line[i].Y);
                    canvas.DrawPath(path, paint);
                }
        }

        /// <summary>Each level's value at the middle of its longest line, in screen space.</summary>
        void DrawContourLabels(SKCanvas canvas, HeatLayer heat)
        {
            if (!_showContours || heat?.Contours == null) return;
            using var text = new SKPaint
            {
                Color = new SKColor(0x10, 0x10, 0x10),
                TextSize = 11f * PixelScale,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default
            };
            using var halo = text.Clone();
            halo.Color = new SKColor(0xFF, 0xFF, 0xFF, 220);
            halo.Style = SKPaintStyle.Stroke;
            halo.StrokeWidth = 3f * PixelScale;
            foreach (var iso in heat.Contours)
            {
                List<Vec2> longest = null;
                double best = 0;
                foreach (var line in iso.Lines)
                {
                    double len = 0;
                    for (int i = 1; i < line.Count; i++) len += Vec2.Distance(line[i - 1], line[i]);
                    if (len > best) { best = len; longest = line; }
                }
                if (longest == null || best * _zoom < 60 * PixelScale) continue;
                Vec2 mid = longest[longest.Count / 2];
                float sx = (float)mid.X * _zoom + _panX, sy = -(float)mid.Y * _zoom + _panY;
                float tw = text.MeasureText(iso.Label);
                canvas.DrawText(iso.Label, sx - tw / 2, sy + 4f * PixelScale, halo);
                canvas.DrawText(iso.Label, sx - tw / 2, sy + 4f * PixelScale, text);
            }
        }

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
            WallCardSubtitle.Text = g.UserEdited == false ? "Wall group · type estimated" : "Wall group";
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
            float r  = 5f / _zoom;
            float sw = 1.5f / _zoom;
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
            using var typeface = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
            using var bgPaint   = new SKPaint { Color = new SKColor(0x12, 0x12, 0x12, 0xEE), Style = SKPaintStyle.Fill };
            using var brdPaint  = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40, 0xB0), StrokeWidth = 1f, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var stemPaint = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40, 0x80), StrokeWidth = 1f, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var hdrPaint  = new SKPaint { Color = new SKColor(0xFF, 0xE0, 0x40), TextSize = 10f, Typeface = typeface, IsAntialias = true };
            using var valPaint  = new SKPaint { Color = new SKColor(0xCC, 0xCC, 0xCC), TextSize = 9.5f, Typeface = typeface, IsAntialias = true };

            const float lineH = 13f;
            const float padX  = 6f;
            const float padY  = 4f;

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

                float bx = sx + 10f;
                float by = sy - boxH - 10f;
                if (bx + boxW > cw - 4f) bx = sx - boxW - 10f;
                if (by < 4f)              by = sy + 10f;

                canvas.DrawLine(sx, sy, bx + boxW * 0.5f, by + boxH, stemPaint);
                canvas.DrawRoundRect(bx, by, boxW, boxH, 3f, 3f, bgPaint);
                canvas.DrawRoundRect(bx, by, boxW, boxH, 3f, 3f, brdPaint);
                canvas.DrawText(header, bx + padX, by + padY + lineH,        hdrPaint);
                canvas.DrawText(l1,     bx + padX, by + padY + lineH * 2f,   valPaint);
                canvas.DrawText(l2,     bx + padX, by + padY + lineH * 3f,   valPaint);
            }
        }
    }
}
