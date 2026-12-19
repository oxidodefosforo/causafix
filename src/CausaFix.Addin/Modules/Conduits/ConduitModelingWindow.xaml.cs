using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.ViewModels;

namespace CausaFix.Addin.Modules.Conduits
{
    public partial class ConduitModelingWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        private readonly Viewport3D _viewport = new Viewport3D();
        private readonly PerspectiveCamera _camera = new PerspectiveCamera { FieldOfView = 40, NearPlaneDistance = 0.05, FarPlaneDistance = 100000 };
        private readonly ModelVisual3D _scene = new ModelVisual3D();
        private Vec3 _center = Vec3.Zero;
        private Point3D _target = new Point3D(0, 0, 0);
        private double _yaw = -135, _pitch = 30, _distance = 50, _sceneRadius = 10;
        private Point _last;
        private bool _orbit, _pan;
        private ConduitLoomViewModel _vm;

        public ConduitModelingWindow()
        {
            InitializeComponent();
            _viewport.Camera = _camera;
            _viewport.Children.Add(new ModelVisual3D { Content = new Model3DGroup { Children = { new AmbientLight(Color.FromRgb(90, 90, 90)), new DirectionalLight(Colors.White, new Vector3D(-1, -2, -3)), new DirectionalLight(Color.FromRgb(120, 120, 120), new Vector3D(1, 2, 1)) } } });
            _viewport.Children.Add(_scene);
            ViewportHost.Child = _viewport;
            ViewportHost.MouseDown += OnViewportDown;
            ViewportHost.MouseUp += (s, e) => { _orbit = _pan = false; ViewportHost.ReleaseMouseCapture(); };
            ViewportHost.MouseMove += OnViewportMove;
            ViewportHost.MouseWheel += (s, e) => { _distance *= e.Delta > 0 ? 0.85 : 1.18; _distance = Math.Max(0.5, Math.Min(_distance, 1e5)); UpdateCamera(); };
            ProfileCanvas.SizeChanged += (s, e) => DrawProfile();
            DataContextChanged += OnDataContextChanged;
            UpdateCamera();
        }

        public bool ForceClose { get; set; }

        public async void Initialize()
        {
            if (_vm == null) return;
            try { await _vm.InitializeAsync(); }
            catch (Exception ex) { _vm.ReportError(ex); }
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_vm != null)
            {
                _vm.PreviewChanged -= OnPreviewChanged;
                _vm.Markers.CollectionChanged -= OnDiagramChanged;
                _vm.PropertyChanged -= OnVmProperty;
            }
            _vm = DataContext as ConduitLoomViewModel;
            if (_vm == null) return;
            _vm.PreviewChanged += OnPreviewChanged;
            _vm.Markers.CollectionChanged += OnDiagramChanged;
            _vm.PropertyChanged += OnVmProperty;
            DrawProfile(); BuildScene(true); DrawRoll();
        }

        private void OnVmProperty(object sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ConduitLoomViewModel.RollText) || e.PropertyName == nameof(ConduitLoomViewModel.SettingsEcho)) DrawRoll(); }
        private void OnDiagramChanged(object sender, NotifyCollectionChangedEventArgs e) => Dispatcher.BeginInvoke(new Action(DrawProfile), System.Windows.Threading.DispatcherPriority.Render);
        private bool _fitPending = true;
        private void OnPreviewChanged(object sender, EventArgs e) => BuildScene(_fitPending);

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        // ------------------------------------------------------------------ profile diagram

        private void DrawProfile()
        {
            ProfileCanvas.Children.Clear();
            if (_vm == null) return;
            double w = ProfileCanvas.ActualWidth, h = ProfileCanvas.ActualHeight;
            if (w < 10 || h < 10) return;
            AddText("SOURCE", 8, 4, true);
            AddText("TARGET", w * 0.55 + 4, 4, true);
            ProfileCanvas.Children.Add(new Line { X1 = w * 0.5, X2 = w * 0.5, Y1 = 0, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(0xE3, 0xE7, 0xEA)), StrokeThickness = 1 });
            foreach (var l in _vm.Lines)
            {
                var line = new Line
                {
                    X1 = l.X1 * w, Y1 = l.Y1 * h, X2 = l.X2 * w, Y2 = l.Y2 * h, IsHitTestVisible = false,
                    Stroke = l.Selected ? new SolidColorBrush(Color.FromRgb(0xE8, 0x7A, 0x00)) : l.Blocked ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E)) : new SolidColorBrush(Color.FromRgb(0x0E, 0x7C, 0x86)),
                    StrokeThickness = l.Selected ? 3 : 1.2, Opacity = l.Selected ? 1 : 0.6
                };
                if (l.Ambiguous || l.Blocked) line.StrokeDashArray = new DoubleCollection { 4, 3 };
                ProfileCanvas.Children.Add(line);
            }
            foreach (var m in _vm.Markers)
            {
                const double size = 26;
                var marker = new Border
                {
                    Width = size, Height = size, CornerRadius = m.IsSource ? new CornerRadius(size / 2) : new CornerRadius(3),
                    Background = m.Unmatched ? Brushes.White : m.IsSource ? new SolidColorBrush(Color.FromRgb(0xD9, 0xEE, 0xF0)) : new SolidColorBrush(Color.FromRgb(0xFB, 0xE7, 0xD3)),
                    BorderBrush = m.Selected || m.Pending ? new SolidColorBrush(Color.FromRgb(0xE8, 0x7A, 0x00)) : new SolidColorBrush(Color.FromRgb(0x23, 0x39, 0x4D)),
                    BorderThickness = new Thickness(m.Selected || m.Pending ? 3 : m.Fixed ? 2.5 : 1.2),
                    Cursor = Cursors.Hand, ToolTip = m.ToolTip,
                    Child = new TextBlock { Text = m.Label + (m.Ambiguous ? "!" : ""), FontWeight = m.Fixed ? FontWeights.Bold : FontWeights.Normal, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
                AutomationProperties.SetName(marker, (m.IsSource ? "Source end " : "Target end ") + m.End.ElementId);
                var end = m.End; bool src = m.IsSource;
                marker.MouseLeftButtonUp += (s, e) => { _vm.ClickEnd(end, src); e.Handled = true; };
                Canvas.SetLeft(marker, m.X * w - size / 2);
                Canvas.SetTop(marker, m.Y * h - size / 2);
                ProfileCanvas.Children.Add(marker);
            }
            if (_vm.Markers.Count == 0) AddText("Pick the source and target conduits.", 8, h / 2 - 8, false);
        }

        private void AddText(string text, double x, double y, bool bold)
        {
            var t = new TextBlock { Text = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x6B, 0x78)), IsHitTestVisible = false };
            Canvas.SetLeft(t, x); Canvas.SetTop(t, y);
            ProfileCanvas.Children.Add(t);
        }

        private void DrawRoll()
        {
            RollIndicator.Children.Clear();
            if (_vm == null) return;
            double deg = _vm.Settings.RollDeg;
            var circle = new Ellipse { Width = 30, Height = 30, Stroke = Brushes.Gray, StrokeThickness = 1 };
            Canvas.SetLeft(circle, 2); Canvas.SetTop(circle, 2);
            RollIndicator.Children.Add(circle);
            double a = deg * Math.PI / 180;   // 0 = up, 90 = right (looking along the run)
            RollIndicator.Children.Add(new Line { X1 = 17, Y1 = 17, X2 = 17 + 13 * Math.Sin(a), Y2 = 17 - 13 * Math.Cos(a), Stroke = new SolidColorBrush(Color.FromRgb(0xE8, 0x7A, 0x00)), StrokeThickness = 2.5 });
        }

        private void OnRoll(object sender, RoutedEventArgs e)
        {
            if (_vm != null && sender is Button b) _vm.RollText = (string)b.Tag;
        }

        // ------------------------------------------------------------------ 3D preview

        private void BuildScene(bool fit)
        {
            if (_vm == null) return;
            var items = _vm.Preview;
            var all = items.SelectMany(i => i.Mesh.Positions).ToList();
            if (all.Count > 0 && fit)
            {
                var min = new Vec3(all.Min(p => p.X), all.Min(p => p.Y), all.Min(p => p.Z));
                var max = new Vec3(all.Max(p => p.X), all.Max(p => p.Y), all.Max(p => p.Z));
                _center = (min + max) / 2;      // coordinates are centred to keep GPU precision with large model coordinates
                _sceneRadius = Math.Max((max - min).Length / 2, 0.5);
                _target = new Point3D(0, 0, 0);
                _distance = _sceneRadius * 2.6;
                _fitPending = false;
            }
            var group = new Model3DGroup();
            foreach (var it in items)
            {
                if (it.Mesh.Positions.Count == 0) continue;
                var mesh = new MeshGeometry3D();
                foreach (var p in it.Mesh.Positions) mesh.Positions.Add(new Point3D(p.X - _center.X, p.Y - _center.Y, p.Z - _center.Z));
                foreach (int i in it.Mesh.Indices) mesh.TriangleIndices.Add(i);
                mesh.Freeze();
                Color c;
                switch (it.Kind)
                {
                    case PreviewKind.SourceConduit: c = Color.FromRgb(150, 160, 170); break;
                    case PreviewKind.TargetConduit: c = Color.FromRgb(120, 140, 175); break;
                    case PreviewKind.Route: c = Color.FromRgb(20, 170, 180); break;
                    case PreviewKind.BlockedRoute: c = Color.FromRgb(210, 60, 50); break;
                    case PreviewKind.SelectedRoute: c = Color.FromRgb(240, 140, 20); break;
                    default: c = Color.FromRgb(240, 240, 240); break;
                }
                var mat = new DiffuseMaterial(new SolidColorBrush(c));
                mat.Freeze();
                group.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat });
            }
            _scene.Content = group;
            UpdateCamera();
        }

        private void UpdateCamera()
        {
            double y = _yaw * Math.PI / 180, p = _pitch * Math.PI / 180;
            var dir = new Vector3D(Math.Cos(p) * Math.Cos(y), Math.Cos(p) * Math.Sin(y), Math.Sin(p));
            _camera.Position = _target + dir * _distance;
            _camera.LookDirection = -dir * _distance;
            _camera.UpDirection = Math.Abs(_pitch) > 89 ? new Vector3D(Math.Sin(y) * -1, Math.Cos(y), 0) : new Vector3D(0, 0, 1);
        }

        private void OnViewportDown(object sender, MouseButtonEventArgs e)
        {
            _last = e.GetPosition(ViewportHost);
            _orbit = e.ChangedButton == MouseButton.Left;
            _pan = e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle;
            ViewportHost.CaptureMouse();
        }

        private void OnViewportMove(object sender, MouseEventArgs e)
        {
            if (!_orbit && !_pan) return;
            var pt = e.GetPosition(ViewportHost);
            double dx = pt.X - _last.X, dy = pt.Y - _last.Y;
            _last = pt;
            if (_orbit)
            {
                _yaw -= dx * 0.4;
                _pitch = Math.Max(-89.9, Math.Min(89.9, _pitch + dy * 0.4));
            }
            else
            {
                var look = _camera.LookDirection; look.Normalize();
                var right = Vector3D.CrossProduct(look, _camera.UpDirection); right.Normalize();
                var up = Vector3D.CrossProduct(right, look); up.Normalize();
                double k = _distance / Math.Max(ViewportHost.ActualHeight, 1);
                _target += (-right * dx + up * dy) * k;
            }
            UpdateCamera();
        }

        private void SetView(double yaw, double pitch) { _yaw = yaw; _pitch = pitch; _target = new Point3D(0, 0, 0); _distance = _sceneRadius * 2.6; UpdateCamera(); }
        private void OnViewTop(object sender, RoutedEventArgs e) => SetView(-90, 89.9);
        private void OnViewFront(object sender, RoutedEventArgs e) => SetView(-90, 0);
        private void OnViewRight(object sender, RoutedEventArgs e) => SetView(0, 0);
        private void OnViewIso(object sender, RoutedEventArgs e) => SetView(-135, 30);
        private void OnFit(object sender, RoutedEventArgs e) { _fitPending = true; BuildScene(true); }
    }
}
