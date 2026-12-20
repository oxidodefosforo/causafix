using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Conduits.Execution;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Model;
using CausaFix.Conduits.Routing;
using CausaFix.Core.Mvvm;

namespace CausaFix.Conduits.ViewModels
{
    /// <summary>A route choice with a tiny diagram (path data in a 40×24 box, start at the left).</summary>
    public sealed class RouteChoice
    {
        public SimpleRouteKind Kind { get; set; }
        public string Label => SimpleRoute.Label(Kind);
        public string Diagram { get; set; } = string.Empty;
        public string ToolTip { get; set; } = string.Empty;

        public static List<RouteChoice> All() => new List<RouteChoice>
        {
            new RouteChoice { Kind = SimpleRouteKind.Auto, Diagram = "M2,12 L14,12 M26,12 L38,12 M17,7 L23,12 L17,17", ToolTip = "Chooses Straight, Offset, Rolling Offset, 90° Elbow or Kick 90 from the ends. Saddles are never chosen automatically." },
            new RouteChoice { Kind = SimpleRouteKind.Straight, Diagram = "M2,12 L38,12", ToolTip = "Ends on one line, facing each other." },
            new RouteChoice { Kind = SimpleRouteKind.Elbow90, Diagram = "M2,20 L24,20 Q34,20 34,10 L34,2", ToolTip = "Perpendicular runs that meet: one 90° elbow." },
            new RouteChoice { Kind = SimpleRouteKind.Offset, Diagram = "M2,20 L12,20 L24,6 L38,6", ToolTip = "Parallel runs offset vertically or horizontally: two bends." },
            new RouteChoice { Kind = SimpleRouteKind.RollingOffset, Diagram = "M2,20 L12,20 L24,6 L38,6 M18,16 L22,20", ToolTip = "Parallel runs offset both vertically and horizontally: two bends in a rolled plane." },
            new RouteChoice { Kind = SimpleRouteKind.Kick90, Diagram = "M2,20 L14,20 L24,14 Q34,14 34,6 L34,2", ToolTip = "Perpendicular runs that do not meet: a kick and a 90°." },
            new RouteChoice { Kind = SimpleRouteKind.Saddle3, Diagram = "M2,20 L12,20 L20,8 L28,20 L38,20", ToolTip = "Around an obstruction: center bend and two half bends." },
            new RouteChoice { Kind = SimpleRouteKind.Saddle4, Diagram = "M2,20 L8,20 L14,8 L26,8 L32,20 L38,20", ToolTip = "Over a wider obstruction: four bends with a raised section." },
        };
    }

    /// <summary>
    /// The everyday conduit connection: Pick Start → Pick End → Choose Route → Connect. One pair, one transaction (one
    /// Undo step), the same planner and Revit execution as Batch Connect. The planned route is drawn in the Revit view
    /// and re-planned whenever the ends, the settings or the two conduits change.
    /// </summary>
    public sealed class ConnectConduitsViewModel : ObservableObject
    {
        private readonly IConnectGateway _gw;
        private readonly IConduitDialogs _dlg;
        private readonly Action<string> _log;
        private ConduitContext _ctx = new ConduitContext();
        private PickedEnd _start, _end;
        private SimpleRouteKind _route = SimpleRouteKind.Auto;
        private SimpleRouteKind? _used;
        private ConduitPair _plan;
        private readonly RouteSettings _s = new RouteSettings { AngleDeg = 45, BendRadiusFactor = 6 };
        private string _angle = "45", _depth = "300 mm", _width = "600 mm", _radius = "6", _minStraight = "50 mm";
        private string _status = "", _settingsError = "";
        private bool _busy;

        public ConnectConduitsViewModel(IConnectGateway gateway, IConduitDialogs dialogs, Action<string> log = null)
        {
            _gw = gateway; _dlg = dialogs; _log = log ?? (_ => { });
            Routes = RouteChoice.All();
            Action<Exception> err = ReportError;
            PickStartCommand = new AsyncCommand(() => PickAsync(true), () => !IsBusy && _ctx.HasDocument, err);
            PickEndCommand = new AsyncCommand(() => PickAsync(false), () => !IsBusy && _ctx.HasDocument, err);
            SwitchStartEndCommand = new RelayCommand(() => SwitchEnd(true), () => !IsBusy && _start?.Conduit?.OpenEnds.Count > 1);
            SwitchEndEndCommand = new RelayCommand(() => SwitchEnd(false), () => !IsBusy && _end?.Conduit?.OpenEnds.Count > 1);
            SwapCommand = new RelayCommand(Swap, () => !IsBusy && (_start != null || _end != null));
            FlipCommand = new RelayCommand(Flip, () => !IsBusy && CanFlip);
            ConnectCommand = new AsyncCommand(ConnectAsync, () => !IsBusy && _plan?.Status == RouteStatus.Valid, err);
            ClearCommand = new RelayCommand(Clear, () => !IsBusy);
            RollCommand = new RelayCommand(o => { if (double.TryParse(o as string, NumberStyles.Float, CultureInfo.InvariantCulture, out double r)) { _s.RollDeg = r; OnPropertyChanged(nameof(RollText)); Replan(); } });
            _gw.ModelChanged += OnModelChanged;
        }

        public List<RouteChoice> Routes { get; }
        public AsyncCommand PickStartCommand { get; }
        public AsyncCommand PickEndCommand { get; }
        public RelayCommand SwitchStartEndCommand { get; }
        public RelayCommand SwitchEndEndCommand { get; }
        public RelayCommand SwapCommand { get; }
        public RelayCommand FlipCommand { get; }
        public AsyncCommand ConnectCommand { get; }
        public RelayCommand ClearCommand { get; }
        public RelayCommand RollCommand { get; }

        public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) Refresh(); } }
        public string Status { get => _status; private set => Set(ref _status, value); }
        public string DocumentTitle => _ctx.HasDocument ? _ctx.DocumentTitle : "No project open";
        public ConduitEnd Start => _start?.End;
        public ConduitEnd End => _end?.End;
        public string StartText => Describe(_start, "Pick the conduit to start from.");
        public string EndText => Describe(_end, "Pick the conduit to connect to.");
        public ConduitPair Plan => _plan;

        public SimpleRouteKind Route
        {
            get => _route;
            set { if (Set(ref _route, value)) { OnPropertyChanged(nameof(SelectedRoute)); ShowFlags(); Replan(); } }
        }

        public RouteChoice SelectedRoute { get => Routes.First(r => r.Kind == _route); set { if (value != null) Route = value.Kind; } }

        private SimpleRouteKind Effective => _route == SimpleRouteKind.Auto ? _used ?? SimpleRouteKind.Auto : _route;
        public bool ShowAngle => Effective == SimpleRouteKind.Offset || Effective == SimpleRouteKind.RollingOffset || Effective == SimpleRouteKind.Kick90 || IsSaddle;
        public bool IsSaddle => Effective == SimpleRouteKind.Saddle3 || Effective == SimpleRouteKind.Saddle4;
        public bool IsSaddle4 => Effective == SimpleRouteKind.Saddle4;
        public bool IsKick => Effective == SimpleRouteKind.Kick90;
        public bool IsOffset => Effective == SimpleRouteKind.Offset || Effective == SimpleRouteKind.RollingOffset;
        public bool CanFlip => IsKick || IsSaddle;
        public string AngleMeaning => Effective == SimpleRouteKind.Saddle3 ? "center bend (sides = half)" : Effective == SimpleRouteKind.Kick90 ? "kick (the other bend is 90°)" : Effective == SimpleRouteKind.Saddle4 ? "each of the 4 bends" : "each of the 2 bends";
        public List<string> AnglePresets => RouteSettings.AnglePresets.Where(a => RouteSettings.AngleValidFor(SimpleRoute.ToMode(Effective == SimpleRouteKind.Auto ? SimpleRouteKind.Offset : Effective), a)).Select(a => a.ToString("0.##", CultureInfo.InvariantCulture)).ToList();
        public string KickSideText => _s.KickSide == KickSide.NinetyAtTarget ? "90° at the end, kick at the start" : "90° at the start, kick at the end";
        public string RollText => "Saddle toward " + RollName(_s.RollDeg) + " (looking from Start along the run)";
        /// <summary>The offset is given by the two ends (not typed): shown so its size and direction are clear.</summary>
        public string OffsetText
        {
            get
            {
                if (_start == null || _end == null || !IsOffset) return "";
                Vec3 d = _end.End.Origin - _start.End.Origin;
                Vec3 o = d.Reject(_start.End.Direction.Normalized());
                return "Offset from the ends: " + RoutePlanner.Mm(o.Length) + " (vertical " + RoutePlanner.Mm(Math.Abs(o.Z)) + ", horizontal " + RoutePlanner.Mm(Math.Sqrt(o.X * o.X + o.Y * o.Y)) + ").";
            }
        }

        public string AngleText { get => _angle; set { if (Set(ref _angle, value ?? "")) ParseAndReplan(); } }
        public string DepthText { get => _depth; set { if (Set(ref _depth, value ?? "")) ParseAndReplan(); } }
        public string WidthText { get => _width; set { if (Set(ref _width, value ?? "")) ParseAndReplan(); } }
        public string RadiusFactorText { get => _radius; set { if (Set(ref _radius, value ?? "")) ParseAndReplan(); } }
        public string MinStraightText { get => _minStraight; set { if (Set(ref _minStraight, value ?? "")) ParseAndReplan(); } }
        public string SettingsError { get => _settingsError; private set => Set(ref _settingsError, value); }

        public string RouteResult => _plan == null ? (_start == null || _end == null ? "Pick both ends." : "") :
            (_plan.Status == RouteStatus.Valid ? "Planned" + (_route == SimpleRouteKind.Auto && _used.HasValue ? " (Auto → " + SimpleRoute.Label(_used.Value) + ")" : "") + ": " + _plan.Message
                                               : "Cannot connect: " + _plan.Message);
        public bool RouteValid => _plan?.Status == RouteStatus.Valid;
        public List<string> Affected => SimpleRoute.Affected(_plan?.Status == RouteStatus.Valid ? _plan : null);

        public async Task InitializeAsync()
        {
            IsBusy = true;
            try
            {
                _ctx = await _gw.GetContext();
                OnPropertyChanged(nameof(DocumentTitle));
                if (_ctx.HasDocument && _ctx.PreselectedConduits > 0)
                {
                    var pre = await _gw.FromSelection();
                    if (pre.Count >= 1) _start = pre[0];
                    if (pre.Count == 2) _end = pre[1];
                    if (pre.Count > 0) Status = pre.Count == 2 ? "Start and end taken from the Revit selection (order not guaranteed: use Swap if needed)." : "Start taken from the Revit selection.";
                }
            }
            finally { IsBusy = false; }
            if (!_ctx.HasDocument) Status = _ctx.Unavailable;
            else if (Status.Length == 0) Status = "Pick Start, then Pick End. Click near the open end you want to use.";
            ParseAndReplan();
        }

        private static string Describe(PickedEnd p, string empty)
        {
            if (p?.End == null) return empty;
            var e = p.End;
            return "Conduit " + e.ElementId + " · " + RoutePlanner.Mm(e.Diameter) + (e.TypeName.Length > 0 ? " " + e.TypeName : "") + " · " + (e.EndIndex == 0 ? "first" : "second") + " end"
                 + (p.Conduit.OpenEnds.Count > 1 ? " (both ends open: Switch to use the other)" : "");
        }

        private static string RollName(double deg)
        {
            double r = RoutePlanner.Norm360(deg);
            if (Math.Abs(r) < 0.5 || Math.Abs(r - 360) < 0.5) return "Up";
            if (Math.Abs(r - 90) < 0.5) return "Right";
            if (Math.Abs(r - 180) < 0.5) return "Down";
            if (Math.Abs(r - 270) < 0.5) return "Left";
            return r.ToString("0.#", CultureInfo.InvariantCulture) + "°";
        }

        // ------------------------------------------------------------------ picks

        private async Task PickAsync(bool start)
        {
            PickedEnd p;
            IsBusy = true;
            Status = "Click the " + (start ? "START" : "END") + " conduit near its open end (Esc to cancel).";
            try { p = await _gw.PickOne(start ? "CausaFixIt: click the START conduit near the open end to connect" : "CausaFixIt: click the END conduit near the open end to connect"); }
            finally { IsBusy = false; }
            if (p.Cancelled) { Status = "Pick cancelled: nothing changed."; return; }
            if (p.End == null) { Status = p.Message.Length > 0 ? p.Message : "That conduit has no open end."; _dlg.Error("Connect Conduits", Status); return; }
            var other = start ? _end : _start;
            if (other?.End != null && other.End.ElementId == p.End.ElementId) { Status = "Start and end must be different conduits."; return; }
            if (start) _start = p; else _end = p;
            Status = (start ? "Start" : "End") + " set: conduit " + p.End.ElementId + ".";
            ParseAndReplan();
        }

        private void SwitchEnd(bool start)
        {
            var p = start ? _start : _end;
            if (p?.Conduit == null || p.Conduit.OpenEnds.Count < 2) return;
            p.End = p.Conduit.OpenEnds.First(e => e.EndIndex != p.End.EndIndex);
            Replan();
        }

        private void Swap() { var t = _start; _start = _end; _end = t; Replan(); Status = "Start and end swapped."; }

        private void Flip()
        {
            if (IsKick) _s.KickSide = _s.KickSide == KickSide.NinetyAtTarget ? KickSide.NinetyAtSource : KickSide.NinetyAtTarget;
            else if (IsSaddle) _s.RollDeg = RoutePlanner.Norm360(_s.RollDeg + 180);
            OnPropertyChanged(nameof(KickSideText)); OnPropertyChanged(nameof(RollText));
            Replan();
        }

        private void Clear()
        {
            _start = null; _end = null; _plan = null; _used = null;
            Replan();
            Status = "Cleared. Pick Start.";
        }

        // ------------------------------------------------------------------ planning

        private void ParseAndReplan()
        {
            var errs = new List<string>();
            if (!double.TryParse((_angle ?? "").Trim().TrimEnd('°').Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out double ang)) errs.Add("Angle: not a number.");
            else _s.AngleDeg = ang;
            if (!double.TryParse((_radius ?? "").Trim().Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out double rf) || rf <= 0) errs.Add("Bend radius: positive multiple of the diameter.");
            else _s.BendRadiusFactor = rf;
            void L(string t, string n, Action<double> set, bool zeroOk)
            {
                if (!LengthText.TryParse(t, _ctx.LengthUnit, out double v, out string e)) { errs.Add(n + ": " + e); return; }
                if (v < 0 || (!zeroOk && v == 0)) { errs.Add(n + ": must be " + (zeroOk ? "0 or more." : "greater than 0.")); return; }
                set(v);
            }
            L(_minStraight, "Minimum straight", v => _s.MinStraight = v, true);
            L(_depth, "Saddle depth", v => _s.SaddleDepth = v, false);
            L(_width, "Saddle width", v => _s.SaddleWidth = v, false);
            SettingsError = string.Join(" ", errs);
            Replan();
        }

        /// <summary>Plans again and refreshes the Revit preview. Called after every change of ends or settings.</summary>
        public void Replan()
        {
            _plan = null; _used = null;
            if (_start?.End != null && _end?.End != null)
            {
                if (SettingsError.Length > 0) _plan = new ConduitPair { Source = _start.End, Target = _end.End, Status = RouteStatus.Blocked, Message = SettingsError };
                else _plan = SimpleRoute.Plan(_start.End, _end.End, _route, _s, out _used);
            }
            ShowFlags();
            foreach (var n in new[] { nameof(StartText), nameof(EndText), nameof(RouteResult), nameof(RouteValid), nameof(Affected), nameof(Plan), nameof(OffsetText), nameof(KickSideText), nameof(RollText), nameof(Start), nameof(End) }) OnPropertyChanged(n);
            Refresh();
            _ = UpdatePreview();
        }

        private void ShowFlags()
        {
            foreach (var n in new[] { nameof(ShowAngle), nameof(IsSaddle), nameof(IsSaddle4), nameof(IsKick), nameof(IsOffset), nameof(CanFlip), nameof(AngleMeaning), nameof(AnglePresets) }) OnPropertyChanged(n);
        }

        private async Task UpdatePreview()
        {
            try
            {
                if (_plan?.Path == null) { await _gw.SetPreview(null); return; }
                var p = new RoutePreview { Radius = _plan.Path.OuterRadius, Blocked = _plan.Status != RouteStatus.Valid };
                p.Centerline.AddRange(_plan.Path.Centerline.Count > 1 ? _plan.Path.Centerline : _plan.Path.Polyline());
                await _gw.SetPreview(p);
            }
            catch (Exception ex) { _log("Connect preview: " + ex.Message); }
        }

        // ------------------------------------------------------------------ connect

        private async Task ConnectAsync()
        {
            if (_plan?.Status != RouteStatus.Valid) return;
            var req = new ApplyRequest { Description = "Connect Conduits (" + SimpleRoute.Label(_used ?? _route) + ")" };
            var r = new RouteRequest { Number = 1, SourceId = _plan.Source.ElementId, SourceEnd = _plan.Source.EndIndex, TargetId = _plan.Target.ElementId, TargetEnd = _plan.Target.EndIndex, SourceOrigin = _plan.Source.Origin, TargetOrigin = _plan.Target.Origin, Diameter = _plan.Source.Diameter, PlannedRadius = _plan.Path.Radius };
            r.Pis.AddRange(_plan.Path.Pis);
            req.Routes.Add(r);
            ApplyResult res;
            IsBusy = true;
            Status = "Connecting…";
            try { res = await _gw.Apply(req); }
            finally { IsBusy = false; }
            var o = res.Routes.FirstOrDefault();
            if (res.Committed && o != null && o.Created)
            {
                string done = "Connected: " + o.Conduits + " new conduit(s), " + (o.Elbows > 0 ? o.Elbows + " elbow(s)" : "union fitting(s)") + " (ids " + string.Join(", ", o.CreatedIds) + "). One Undo step.";
                _start = null; _end = null; _plan = null;
                Replan();
                Status = done + " Pick the next Start.";
            }
            else
            {
                string why = o?.Error.Length > 0 ? o.Error : string.Join(" ", res.Messages);
                Status = "Not connected (nothing was changed): " + why;
                _dlg.Error("Connect Conduits", Status);
                await UpdatePreview();
            }
        }

        private void OnModelChanged(object sender, ModelChangedEventArgs e)
        {
            if (e.DocumentClosing) { _start = null; _end = null; Replan(); Status = "The document is closing."; return; }
            var ids = new HashSet<long>(new[] { _start?.End?.ElementId ?? -1, _end?.End?.ElementId ?? -1 });
            if (!e.Changed.Concat(e.Deleted).Any(ids.Contains)) return;
            _ = RereadAsync(e.Deleted.Any(ids.Contains));
        }

        /// <summary>The picked conduits changed in the model: read them again and plan again (the preview is never stale).</summary>
        private async Task RereadAsync(bool deleted)
        {
            try
            {
                var ids = new List<long>();
                if (_start?.End != null) ids.Add(_start.End.ElementId);
                if (_end?.End != null) ids.Add(_end.End.ElementId);
                var r = await _gw.Reread(ids);
                PickedEnd Fresh(PickedEnd old)
                {
                    if (old?.End == null) return old;
                    var c = r.Conduits.FirstOrDefault(x => x.ElementId == old.End.ElementId);
                    var e = c?.OpenEnds.FirstOrDefault(x => x.EndIndex == old.End.EndIndex) ?? c?.OpenEnds.FirstOrDefault();
                    return e == null ? null : new PickedEnd { Conduit = c, End = e };
                }
                var s = Fresh(_start); var t = Fresh(_end);
                bool lost = (_start != null && s == null) || (_end != null && t == null);
                _start = s; _end = t;
                Replan();
                Status = lost ? "A picked conduit was " + (deleted ? "deleted" : "connected or changed") + " in the model: pick it again." : "The picked conduits changed in the model: the route was planned again.";
            }
            catch (Exception ex) { ReportError(ex); }
        }

        private void Refresh()
        {
            foreach (var c in new object[] { PickStartCommand, PickEndCommand, SwitchStartEndCommand, SwitchEndEndCommand, SwapCommand, FlipCommand, ConnectCommand, ClearCommand })
            {
                if (c is RelayCommand r) r.Refresh(); else if (c is AsyncCommand a) a.Refresh();
            }
        }

        public void ReportError(Exception ex)
        {
            _log("Connect Conduits: " + ex);
            Status = "Error: " + ex.Message;
            _dlg.Error("Connect Conduits", ex.Message);
        }

        /// <summary>Window closing: clear the Revit preview and stop listening.</summary>
        public async Task DetachAsync()
        {
            _gw.ModelChanged -= OnModelChanged;
            try { await _gw.SetPreview(null); } catch (Exception) { }
        }
    }
}
