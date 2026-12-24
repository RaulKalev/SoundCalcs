using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using SoundCalcs.Domain;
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

        float  _canvasW, _canvasH;           // last painted size, device pixels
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

        PlanPainter _painter;              // draws Picture; null without one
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

        struct ProbePin
        {
            public float  WorldX, WorldY;
            public double SplDb, Sti;
            public double[] SplDbByBand;
            public int    Index;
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
                    c._painter = e.NewValue is PlanPicture p && p.Surfaces.Count > 0 ? new PlanPainter(p) : null;
                    c.Refresh();
                }));

        public static readonly DependencyProperty DisplayProperty =
            DependencyProperty.Register(nameof(Display), typeof(PlanDisplay),
                typeof(AcousticViewerControl),
                new FrameworkPropertyMetadata(PlanDisplay.Colours, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    (d, _) => ((AcousticViewerControl)d).DisplayChanged()));

        public static readonly DependencyProperty CanShowCriteriaProperty =
            DependencyProperty.Register(nameof(CanShowCriteria), typeof(bool),
                typeof(AcousticViewerControl),
                new PropertyMetadata(false, (d, _) => ((AcousticViewerControl)d).DisplayChanged()));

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
        /// <summary>The result as it is drawn; made by the view model, which also draws it in Revit.</summary>
        public PlanPicture Picture
        {
            get => (PlanPicture)GetValue(PictureProperty);
            set => SetValue(PictureProperty, value);
        }
        public PlanDisplay Display
        {
            get => (PlanDisplay)GetValue(DisplayProperty);
            set => SetValue(DisplayProperty, value);
        }
        /// <summary>False when the rooms could not be judged.</summary>
        public bool CanShowCriteria
        {
            get => (bool)GetValue(CanShowCriteriaProperty);
            set => SetValue(CanShowCriteriaProperty, value);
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

        // Profile changes (e.g. Conical → Wall Mounted) change which speakers can be aimed
        void OnSpeakerGroupPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SpeakerGroupViewModel.ProfileSource)) return;
            RebuildGeometry();
            Refresh();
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
            var pts = new List<(float x, float y)>();

            foreach (var w in _walls)
            {
                pts.Add(((float)w.Start.X, (float)w.Start.Y));
                pts.Add(((float)w.End.X,   (float)w.End.Y));
            }
            foreach (var sp in _speakers)
                pts.Add(((float)sp.Position.X, (float)sp.Position.Y));

            if (JobOutput != null)
                foreach (var r in JobOutput.Results)
                    pts.Add(((float)r.Position.X, (float)r.Position.Y));

            if (pts.Count == 0) return false;

            float xMin = pts.Min(p => p.x), xMax = pts.Max(p => p.x);
            float yMin = pts.Min(p => p.y), yMax = pts.Max(p => p.y);
            float bw = Math.Max(xMax - xMin, 0.1f);
            float bh = Math.Max(yMax - yMin, 0.1f);

            // Below the tools, above the scale bar, and beside or below the legend, whichever leaves more
            float s = PixelScale, left = 28f * s, top = 60f * s, right = left, bottom = 44f * s;
            float Zoom(float r, float t) => Math.Min((canvasW - left - r) / bw, (canvasH - t - bottom) / bh);
            float beside = right + _legendSize.Width, below = Math.Max(top, _legendSize.Height + 20f * s);
            if (Zoom(beside, top) >= Zoom(right, below)) right = beside; else top = below;
            zoom = Math.Max(Zoom(right, top), 1f);

            cx = (xMin + xMax) * 0.5f + (right - left) * 0.5f / zoom;
            cy = (yMin + yMax) * 0.5f + (top - bottom) * 0.5f / zoom;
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

        // Mouse position (DIPs) → canvas device pixels.
        SKPoint ToCanvas(System.Windows.Point p)
        {
            float s = PixelScale;
            return new SKPoint((float)p.X * s, (float)p.Y * s);
        }

        // Device pixels per DIP, as the Skia surface was last sized (1 at 100 % display scaling).
        float PixelScale => SkCanvas.ActualWidth > 0 && _canvasW > 0 ? (float)(_canvasW / SkCanvas.ActualWidth) : 1f;

        // ── SKElement PaintSurface ─────────────────────────────────────────
        void OnPaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            SKCanvas canvas = e.Surface.Canvas;
            float w = e.Info.Width;
            float h = e.Info.Height;
            _canvasW = w;
            _canvasH = h;
            LegendPainter legend = _painter == null ? null : new LegendPainter(Picture, Display, null, new[] { string.Format(LegendTexts.PointsEvery, Picture.Spacing) })
                { Panel = LegendBg.WithAlpha(Math.Max(LegendBg.Alpha, (byte)0xF2)), Text = TextBright, Dim = TextMid };
            _legendSize = legend == null ? SKSize.Empty : legend.Measure(PixelScale);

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

            // screenX = worldX * _zoom + _panX, screenY = -worldY * _zoom + _panY (Y axis flipped)
            var view = new PlanOnCanvas(_zoom, _panX, _panY);
            _painter?.DrawSurfaces(canvas, view, Display, PixelScale);
            if (_painter == null) DrawWalls(canvas, WallColor);
            else _painter.OnAndBeside(canvas, view, WallColor, ink => DrawWalls(canvas, ink));
            DrawSelectedWall(canvas);
            DrawSpeakers(canvas);
            // Values and names keep their places while the zoom changes, and find new ones when it settles
            _painter?.DrawTexts(canvas, view, Display, PixelScale, _speakers.Select(sp => new KeepClear
                { At = new Vec2(sp.Position.X, sp.Position.Y), HalfWidth = SpeakerRadius + PixelScale, HalfHeight = SpeakerRadius + PixelScale }), _zoomAnimating || _fitAnimating);
            InWorld(canvas, () => DrawPinMarkers(canvas));

            legend?.Draw(canvas, w - _legendSize.Width - 10f * PixelScale, 10f * PixelScale, PixelScale);
            DrawScaleBar(canvas, w, h);
            DrawPinLabels(canvas, w, h);
            DrawAimHint(canvas);
            PositionWallCard();
        }

        static readonly Report.ReportText LegendTexts = new Report.ReportText(Report.ReportLanguage.English);

        void InWorld(SKCanvas canvas, Action draw)
        {
            canvas.Save();
            canvas.Translate(_panX, _panY);
            canvas.Scale(_zoom, -_zoom);
            draw();
            canvas.Restore();
        }

        // ── Walls ──────────────────────────────────────────────────────────
        void DrawWalls(SKCanvas canvas, SKColor ink)
        {
            using var paint = WallPen(ink, 2f);
            InWorld(canvas, () => { foreach (var w in _walls) DrawWall(canvas, w, paint); });
        }

        // Wall shown in the info card: its whole group in the accent colour, the clicked segment stronger
        void DrawSelectedWall(SKCanvas canvas)
        {
            if (_selWall == null) return;
            using var group = WallPen(AccentColor.WithAlpha(0xB0), 3f);
            using var segment = WallPen(AccentColor, 5f);
            InWorld(canvas, () =>
            {
                for (int i = 0; i < _walls.Count; i++)
                    if (_wallOwners[i] == _selWall) DrawWall(canvas, _walls[i], group);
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

        void DrawSpeakers(SKCanvas canvas)
        {
            if (_speakers.Count == 0) return;
            float radius = SpeakerRadius, s = PixelScale;

            using var fill   = new SKPaint { Color = SpeakerFill, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var ring   = new SKPaint { Color = SpeakerRing, StrokeWidth = 1.5f * s, Style = SKPaintStyle.Stroke, IsAntialias = true };
            using var aim    = new SKPaint { Color = SpeakerFill, StrokeWidth = 2f * s, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            using var casing = new SKPaint { Color = SpeakerRing.WithAlpha(200), StrokeWidth = 4.5f * s, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            using var label  = new SKPaint { Color = SKColors.White, TextSize = 9f * s, IsAntialias = true, TextAlign = SKTextAlign.Center, Typeface = PlanFonts.Bold };

            foreach (var sp in _speakers)
            {
                float x = (float)sp.Position.X * _zoom + _panX, y = -(float)sp.Position.Y * _zoom + _panY;
                float dx = (float)sp.FacingDirection.X, dy = (float)sp.FacingDirection.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len > 0.15f && _aimableSpeakers.Contains(sp))
                {
                    float k = radius * 2.5f / len;
                    canvas.DrawLine(x, y, x + dx * k, y - dy * k, casing);
                    canvas.DrawLine(x, y, x + dx * k, y - dy * k, aim);
                }
                canvas.DrawCircle(x, y, radius, fill);
                canvas.DrawCircle(x, y, radius, ring);

                // Aimable speaker under the cursor or being dragged: a halo says it can be grabbed
                if (sp == _hoverSpk || sp == _rotatingSpk)
                {
                    canvas.DrawCircle(x, y, radius * 1.7f, casing);
                    canvas.DrawCircle(x, y, radius * 1.7f, aim);
                }
                if (!string.IsNullOrEmpty(sp.AbLine)) canvas.DrawText(sp.AbLine, x, y + label.TextSize * 0.35f, label);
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

        // ── Scale bar ──────────────────────────────────────────────────────
        void DrawScaleBar(SKCanvas canvas, float cw, float ch)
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

            canvas.DrawText("Select boundary lines or pick speakers",     cw * 0.5f, ch * 0.5f - 12f * s, primary);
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

        // ── Colours, isolines, values or criteria ──────────────────────────
        void DisplayBtn_Click(object sender, RoutedEventArgs e) =>
            SetCurrentValue(DisplayProperty, sender == IsolinesBtn ? PlanDisplay.Isolines : sender == ValuesBtn ? PlanDisplay.Values
                : sender == CriteriaBtn ? PlanDisplay.Criteria : PlanDisplay.Colours);

        void DisplayChanged()
        {
            CriteriaBtn.IsEnabled = CanShowCriteria;
            foreach (var (button, display) in new[] { (ColoursBtn, PlanDisplay.Colours), (IsolinesBtn, PlanDisplay.Isolines), (ValuesBtn, PlanDisplay.Values), (CriteriaBtn, PlanDisplay.Criteria) })
                if (TryFindResource(Display == display ? "ViewerTool.Active" : "ViewerTool") is Style style) button.Style = style;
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
            var r = FindNearestResult(wx, wy);
            if (r == null) return;
            _probePins.Add(new ProbePin
            {
                WorldX      = (float)r.Position.X,
                WorldY      = (float)r.Position.Y,
                SplDb       = r.SplDb,
                Sti         = r.Sti,
                SplDbByBand = r.SplDbByBand,
                Index       = _probePins.Count + 1,
            });
            UpdateClearPinsBtn();
            Refresh();
        }

        // Hit-test: returns the speaker within 8 screen pixels of (screenX, screenY), or null.
        SpeakerInstance HitTestSpeaker(float screenX, float screenY)
        {
            if (_speakers.Count == 0) return null;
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
            if (!IsOnSpeaker(screenX, screenY))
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
            double ax = ( _selWx * _zoom + _panX) / scale;
            double ay = (-_selWy * _zoom + _panY) / scale;
            double vw = ActualWidth, vh = ActualHeight;

            bool onScreen = ax >= 0 && ay >= 0 && ax <= vw && ay <= vh;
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

        ReceiverResult FindNearestResult(float wx, float wy)
        {
            if (JobOutput == null) return null;
            ReceiverResult best  = null;
            double         bestD = double.MaxValue;
            foreach (var r in JobOutput.Results)
            {
                double dx = r.Position.X - wx;
                double dy = r.Position.Y - wy;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD) { bestD = d2; best = r; }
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
                var r   = FindNearestResult(pin.WorldX, pin.WorldY);
                if (r == null) continue;
                pin.SplDb       = r.SplDb;
                pin.Sti         = r.Sti;
                pin.SplDbByBand = r.SplDbByBand;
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
        void DrawPinLabels(SKCanvas canvas, float cw, float ch)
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
                string l1     = $"SPL  {p.SplDb:F1} dB";
                string l2     = $"STI  {p.Sti:F2}";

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
