using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Conduits.Execution;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Matching;
using CausaFix.Conduits.Model;
using CausaFix.Conduits.Routing;
using CausaFix.Core.Mvvm;

namespace CausaFix.Conduits.ViewModels
{
    /// <summary>A row of the pair table.</summary>
    public sealed class PairRow : ObservableObject
    {
        private bool _selected;
        public PairRow(ConduitPair p) { Pair = p; }
        public ConduitPair Pair { get; }
        public int Number => Pair.Number;
        public string SourceId => Pair.Source?.ElementId.ToString(CultureInfo.InvariantCulture) + (Pair.Source?.BothEndsOpen == true ? (Pair.Source.EndIndex == 0 ? " ·start" : " ·end") : "");
        public string TargetId => Pair.Target?.ElementId.ToString(CultureInfo.InvariantCulture) + (Pair.Target?.BothEndsOpen == true ? (Pair.Target.EndIndex == 0 ? " ·start" : " ·end") : "");
        public string Type => Pair.Source?.TypeName ?? "";
        public string Diameter => Pair.Source == null ? "" : RoutePlanner.Mm(Pair.Source.Diameter) + (Pair.Target != null && Math.Abs(Pair.Target.Diameter - Pair.Source.Diameter) > 1e-6 ? " → " + RoutePlanner.Mm(Pair.Target.Diameter) : "");
        public string Pairing => Pair.State == PairState.Fixed ? "Set by you" : Pair.State == PairState.Ambiguous ? "Ambiguous: check" : "Proposed";
        public string Status => Pair.Status == RouteStatus.Valid ? "Planned route OK" : Pair.Status == RouteStatus.Blocked ? "Blocked" : "Not planned";
        public string Message => Pair.Message;
        public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
        public void Refresh() { foreach (var n in new[] { nameof(SourceId), nameof(TargetId), nameof(Type), nameof(Diameter), nameof(Pairing), nameof(Status), nameof(Message) }) OnPropertyChanged(n); }
    }

    /// <summary>An endpoint marker in the profile diagram, in normalized coordinates (0..1) of the whole diagram.</summary>
    public sealed class ProfileMarker
    {
        public ConduitEnd End { get; set; }
        public bool IsSource { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        /// <summary>Pair number, "?" for unmatched, "·" for the end waiting for its target.</summary>
        public string Label { get; set; } = string.Empty;
        public bool Unmatched { get; set; }
        public bool Ambiguous { get; set; }
        public bool Fixed { get; set; }
        public bool Pending { get; set; }
        public bool Selected { get; set; }
        public string ToolTip { get; set; } = string.Empty;
    }

    public sealed class PairLine
    {
        public int Number { get; set; }
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public bool Selected { get; set; }
        public bool Blocked { get; set; }
        public bool Ambiguous { get; set; }
    }

    public enum PreviewKind { SourceConduit = 0, TargetConduit, Route, BlockedRoute, SelectedRoute, Marker }

    public sealed class PreviewItem
    {
        public PreviewKind Kind { get; set; }
        public int PairNumber { get; set; }
        public Mesh Mesh { get; set; }
    }

    /// <summary>
    /// Conduit Modeling window logic (batch connect and the single modes share it): selection of two clusters, pairing
    /// from a seed with manual overrides, route planning, preview, apply, review and revise. The planned routes are
    /// labelled as planned until Apply; nothing touches the model before Apply.
    /// </summary>
    public sealed class ConduitLoomViewModel : ObservableObject
    {
        private readonly IConduitGateway _gw;
        private readonly IConduitDialogs _dlg;
        private readonly Action<string> _log;
        private ConduitContext _ctx = new ConduitContext();
        private readonly List<ConduitCandidate> _sourceCands = new List<ConduitCandidate>(), _targetCands = new List<ConduitCandidate>();
        private readonly Dictionary<long, int> _chosenEnd = new Dictionary<long, int>();
        private readonly HashSet<long> _excluded = new HashSet<long>();
        private List<ConduitEnd> _sources = new List<ConduitEnd>(), _targets = new List<ConduitEnd>();
        private ClusterProfile _sp = new ClusterProfile(), _tp = new ClusterProfile();
        private List<(long s, int se, long t, int te)> _fixed = new List<(long, int, long, int)>();
        private readonly Stack<List<(long, int, long, int)>> _undo = new Stack<List<(long, int, long, int)>>();
        private GridOrientation? _forced;
        private MatchResult _match = new MatchResult();
        private ConduitEnd _pendingSource;
        private PairRow _selectedRow;
        private bool _busy, _planned, _stale;
        private string _status = "", _busyText = "";
        private ApplyRecord _last;
        private ApplyResult _lastResult;
        private readonly RouteSettings _settings = new RouteSettings();
        private string _angleText = "45", _radiusText = "6", _minStraightText = "50 mm", _depthText = "300 mm", _widthText = "600 mm", _rollText = "0", _centerText = "", _clearanceText = "0 mm";
        private string _settingsError = "";

        public ConduitLoomViewModel(IConduitGateway gateway, IConduitDialogs dialogs, RouteMode mode = RouteMode.Offset, Action<string> log = null)
        {
            _gw = gateway; _dlg = dialogs; _log = log ?? (_ => { });
            _settings.Mode = mode;
            Action<Exception> err = ReportError;
            Func<bool> idle = () => !IsBusy && _ctx.HasDocument;
            PickSourcesCommand = new AsyncCommand(() => PickAsync(true, false), idle, err);
            PickTargetsCommand = new AsyncCommand(() => PickAsync(false, false), idle, err);
            UseSelectionSourcesCommand = new AsyncCommand(() => PickAsync(true, true), idle, err);
            UseSelectionTargetsCommand = new AsyncCommand(() => PickAsync(false, true), idle, err);
            ClearSourcesCommand = new RelayCommand(() => ClearCluster(true), () => !IsBusy && _sourceCands.Count > 0);
            ClearTargetsCommand = new RelayCommand(() => ClearCluster(false), () => !IsBusy && _targetCands.Count > 0);
            SwapClustersCommand = new RelayCommand(SwapClusters, () => !IsBusy && (_sourceCands.Count > 0 || _targetCands.Count > 0));
            AutoMatchCommand = new RelayCommand(() => Rematch(true), () => !IsBusy && _fixed.Count > 0);
            ClearPairsCommand = new RelayCommand(ClearPairs, () => !IsBusy && (_fixed.Count > 0 || _match.Pairs.Count > 0));
            UndoPairingCommand = new RelayCommand(UndoPairing, () => !IsBusy && _undo.Count > 0);
            MirrorCommand = new RelayCommand(() => ForceOrientation(true), () => !IsBusy && _fixed.Count > 0);
            RotateCommand = new RelayCommand(() => ForceOrientation(false), () => !IsBusy && _fixed.Count > 0);
            AutoOrientationCommand = new RelayCommand(() => { _forced = null; Rematch(true); }, () => !IsBusy && _forced.HasValue);
            FlipEndCommand = new RelayCommand(FlipSelectedEnds, () => !IsBusy && SelectedRow != null && (SelectedRow.Pair.Source?.BothEndsOpen == true || SelectedRow.Pair.Target?.BothEndsOpen == true));
            ExcludeCommand = new RelayCommand(ExcludeSelected, () => !IsBusy && SelectedRow != null);
            SwapKickCommand = new RelayCommand(() => { _settings.KickSide = _settings.KickSide == KickSide.NinetyAtTarget ? KickSide.NinetyAtSource : KickSide.NinetyAtTarget; OnPropertyChanged(nameof(KickSideText)); Plan(); }, () => !IsBusy && Mode == RouteMode.Kick90);
            PreviewCommand = new RelayCommand(() => Plan(true), () => !IsBusy && _match.Pairs.Count > 0);
            // After an Apply, the next change to these pairs is a Revise (replaces the attempt): never a second, stacked Apply.
            ApplyCommand = new AsyncCommand(ApplyAsync, () => !IsBusy && _planned && !_stale && ValidCount > 0 && _last == null, err);
            ReviseCommand = new AsyncCommand(ReviseAsync, () => !IsBusy && _last != null && _planned && !_stale && ValidCount > 0, err);
            RevertLastCommand = new AsyncCommand(RevertLastAsync, () => !IsBusy && _last != null, err);
            NewBatchCommand = new RelayCommand(NewBatch, () => !IsBusy);
            RereadCommand = new AsyncCommand(RereadAsync, () => !IsBusy && _stale, err);
            _gw.ModelChanged += OnModelChanged;
        }

        // ------------------------------------------------------------------ commands

        public AsyncCommand PickSourcesCommand { get; }
        public AsyncCommand PickTargetsCommand { get; }
        public AsyncCommand UseSelectionSourcesCommand { get; }
        public AsyncCommand UseSelectionTargetsCommand { get; }
        public RelayCommand ClearSourcesCommand { get; }
        public RelayCommand ClearTargetsCommand { get; }
        public RelayCommand SwapClustersCommand { get; }
        public RelayCommand AutoMatchCommand { get; }
        public RelayCommand ClearPairsCommand { get; }
        public RelayCommand UndoPairingCommand { get; }
        public RelayCommand MirrorCommand { get; }
        public RelayCommand RotateCommand { get; }
        public RelayCommand AutoOrientationCommand { get; }
        public RelayCommand FlipEndCommand { get; }
        public RelayCommand ExcludeCommand { get; }
        public RelayCommand SwapKickCommand { get; }
        public RelayCommand PreviewCommand { get; }
        public AsyncCommand ApplyCommand { get; }
        public AsyncCommand ReviseCommand { get; }
        public AsyncCommand RevertLastCommand { get; }
        public RelayCommand NewBatchCommand { get; }
        public AsyncCommand RereadCommand { get; }

        // ------------------------------------------------------------------ state

        public ObservableCollection<PairRow> Rows { get; } = new ObservableCollection<PairRow>();
        public ObservableCollection<ProfileMarker> Markers { get; } = new ObservableCollection<ProfileMarker>();
        public ObservableCollection<PairLine> Lines { get; } = new ObservableCollection<PairLine>();
        public List<PreviewItem> Preview { get; private set; } = new List<PreviewItem>();
        /// <summary>The preview changed (the 3D view rebuilds its scene).</summary>
        public event EventHandler PreviewChanged;

        public RouteSettings Settings => _settings;
        public IReadOnlyList<ConduitEnd> Sources => _sources;
        public IReadOnlyList<ConduitEnd> Targets => _targets;
        public MatchResult Match => _match;
        public ApplyResult LastResult => _lastResult;
        public ApplyRecord LastRecord => _last;

        public string DocumentTitle => _ctx.HasDocument ? _ctx.DocumentTitle : "No project open";
        public string ContextNote => !_ctx.HasDocument ? _ctx.Unavailable : _ctx.ViewProblem.Length > 0 ? _ctx.ViewProblem : "Active view: " + _ctx.ActiveViewName;
        public string SourceSummary => Summary(_sourceCands, _sources, _sp);
        public string TargetSummary => Summary(_targetCands, _targets, _tp);

        public bool IsBusy
        {
            get => _busy;
            private set { if (Set(ref _busy, value)) RefreshCommands(); }
        }

        public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
        public string Status { get => _status; private set => Set(ref _status, value); }
        public bool IsStale => _stale;
        public string StaleText => _stale ? "The model changed since these conduits were read: press Re-read before Apply." : "";

        public PairRow SelectedRow
        {
            get => _selectedRow;
            set
            {
                if (ReferenceEquals(_selectedRow, value)) return;
                if (_selectedRow != null) _selectedRow.IsSelected = false;
                _selectedRow = value;
                if (value != null) value.IsSelected = true;
                OnPropertyChanged();
                BuildDiagram();
                BuildPreview();
                RefreshCommands();
                if (value?.Pair.Source != null && value.Pair.Target != null && !IsBusy)
                    _ = SafeHighlight(new[] { value.Pair.Source.ElementId, value.Pair.Target.ElementId });
            }
        }

        public RouteMode Mode
        {
            get => _settings.Mode;
            set { if (_settings.Mode == value) return; _settings.Mode = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsSaddle)); OnPropertyChanged(nameof(IsSaddle4)); OnPropertyChanged(nameof(IsKick)); OnPropertyChanged(nameof(AngleMeaning)); OnPropertyChanged(nameof(ValidPresets)); ApplySettingsText(); }
        }

        public bool IsSaddle => Mode == RouteMode.Saddle3 || Mode == RouteMode.Saddle4;
        public bool IsSaddle4 => Mode == RouteMode.Saddle4;
        public bool IsKick => Mode == RouteMode.Kick90;
        public string KickSideText => _settings.KickSide == KickSide.NinetyAtTarget ? "90° at the target, kick at the source" : "90° at the source, kick at the target";

        public string AngleMeaning
        {
            get
            {
                switch (Mode)
                {
                    case RouteMode.Offset: return "Angle of each of the two bends.";
                    case RouteMode.Kick90: return "Angle of the kick (the other bend is 90°).";
                    case RouteMode.Saddle3: return "CENTER bend angle; each side bend is half (e.g. 45° center = 22.5° sides).";
                    default: return "Angle of each of the four bends.";
                }
            }
        }

        /// <summary>Presets valid for the current mode (others are not offered).</summary>
        public List<string> ValidPresets => RouteSettings.AnglePresets.Where(a => RouteSettings.AngleValidFor(Mode, a)).Select(a => a.ToString("0.##", CultureInfo.InvariantCulture)).ToList();

        public string AngleText { get => _angleText; set { if (Set(ref _angleText, value ?? "")) ApplySettingsText(); } }
        public string RadiusFactorText { get => _radiusText; set { if (Set(ref _radiusText, value ?? "")) ApplySettingsText(); } }
        public string MinStraightText { get => _minStraightText; set { if (Set(ref _minStraightText, value ?? "")) ApplySettingsText(); } }
        public string DepthText { get => _depthText; set { if (Set(ref _depthText, value ?? "")) ApplySettingsText(); } }
        public string WidthText { get => _widthText; set { if (Set(ref _widthText, value ?? "")) ApplySettingsText(); } }
        public string RollText { get => _rollText; set { if (Set(ref _rollText, value ?? "")) ApplySettingsText(); } }
        /// <summary>Saddle center distance from the source reference plane (empty = middle of the gap).</summary>
        public string CenterText { get => _centerText; set { if (Set(ref _centerText, value ?? "")) ApplySettingsText(); } }
        public string ClearanceText { get => _clearanceText; set { if (Set(ref _clearanceText, value ?? "")) ApplySettingsText(); } }
        public bool ValidPairsOnly { get => _settings.ValidPairsOnly; set { if (_settings.ValidPairsOnly != value) { _settings.ValidPairsOnly = value; OnPropertyChanged(); OnPropertyChanged(nameof(ApplyNote)); } } }
        public string SettingsError { get => _settingsError; private set => Set(ref _settingsError, value); }
        /// <summary>The parsed values in both unit systems, so nothing is ambiguous.</summary>
        public string SettingsEcho => "Depth " + LengthText.Both(_settings.SaddleDepth) + (IsSaddle4 ? " · width " + LengthText.Both(_settings.SaddleWidth) : "") + " · min straight " + LengthText.Both(_settings.MinStraight);
        public string RollConvention => "Roll looking along the run from the source: 0° up, 90° right, 180° down, 270° left.";

        public int MatchedCount => _match.Pairs.Count;
        public int UnmatchedCount => _match.UnmatchedSources.Count + _match.UnmatchedTargets.Count;
        public int ValidCount => _planned ? _match.Pairs.Count(p => p.Status == RouteStatus.Valid) : 0;
        public int BlockedCount => _planned ? _match.Pairs.Count(p => p.Status == RouteStatus.Blocked) : 0;
        public int AmbiguousCount => _match.Pairs.Count(p => p.State == PairState.Ambiguous);
        public string SummaryText => !_planned
            ? MatchedCount + " planned match(es), " + UnmatchedCount + " unmatched end(s)" + (AmbiguousCount > 0 ? ", " + AmbiguousCount + " ambiguous" : "") + ". Routes not planned yet (press Preview)."
            : MatchedCount + " planned match(es): " + ValidCount + " valid route(s), " + BlockedCount + " blocked; " + UnmatchedCount + " unmatched end(s)" + (AmbiguousCount > 0 ? ", " + AmbiguousCount + " ambiguous" : "") + ". Nothing exists in Revit until Apply.";
        public string ApplyNote => ValidPairsOnly ? "Apply creates only the valid routes and lists the skipped pairs." : "Apply is all-or-nothing: one blocked or failing route cancels the whole batch.";
        public string MatchNotes => string.Join(Environment.NewLine, _match.Notes.Concat(_sp.Notes.Select(n => "Source: " + n)).Concat(_tp.Notes.Select(n => "Target: " + n)));
        public string OrientationText => _fixed.Count == 0 ? "" : "Mapping: " + _match.Orientation + (_forced.HasValue ? " (set by you)" : " (automatic)");
        public string ResultText { get; private set; } = string.Empty;

        // ------------------------------------------------------------------ start

        public async Task InitializeAsync()
        {
            IsBusy = true;
            try { _ctx = await _gw.GetContext(); }
            finally { IsBusy = false; }
            ApplySettingsText();
            foreach (var n in new[] { nameof(DocumentTitle), nameof(ContextNote) }) OnPropertyChanged(n);
            Status = !_ctx.HasDocument ? _ctx.Unavailable
                : _ctx.PreselectedConduits > 0 ? _ctx.PreselectedConduits + " conduit(s) are selected in Revit: use them as sources or targets, or pick." : "Pick the source conduits, then the target conduits.";
        }

        // ------------------------------------------------------------------ selection

        private async Task PickAsync(bool source, bool useSelection)
        {
            PickResult r;
            IsBusy = true; BusyText = "Select " + (source ? "source" : "target") + " conduits in Revit (Finish to end, Esc to cancel)";
            try { r = await _gw.Pick(source, useSelection); }
            finally { IsBusy = false; BusyText = ""; }
            if (r.Cancelled) { Status = "Selection cancelled: nothing changed."; return; }
            var list = source ? _sourceCands : _targetCands;
            var other = source ? _targetCands : _sourceCands;
            var otherIds = new HashSet<long>(other.Select(c => c.ElementId));
            list.Clear();
            int skipped = 0;
            foreach (var c in r.Conduits)
            {
                if (otherIds.Contains(c.ElementId)) { skipped++; continue; }
                list.Add(c);
            }
            foreach (var c in list) _chosenEnd.Remove(c.ElementId);
            _fixed.Clear(); _undo.Clear(); _forced = null; _pendingSource = null;
            Status = (source ? "Sources: " : "Targets: ") + list.Count + " conduit(s)." + (skipped > 0 ? " " + skipped + " already in the other cluster were ignored." : "") + (r.Messages.Count > 0 ? " " + string.Join(" ", r.Messages) : "")
                   + (_sourceCands.Count > 0 && _targetCands.Count > 0 ? " Now click a source end and its target in the profile to set the first pair." : "");
            Rebuild();
        }

        private void ClearCluster(bool source)
        {
            (source ? _sourceCands : _targetCands).Clear();
            _fixed.Clear(); _undo.Clear(); _forced = null; _pendingSource = null;
            Rebuild();
            Status = (source ? "Sources" : "Targets") + " cleared.";
        }

        private void SwapClusters()
        {
            var s = _sourceCands.ToList();
            _sourceCands.Clear(); _sourceCands.AddRange(_targetCands);
            _targetCands.Clear(); _targetCands.AddRange(s);
            _fixed = _fixed.Select(f => (f.t, f.te, f.s, f.se)).ToList();
            _undo.Clear(); _forced = null; _pendingSource = null;
            Rebuild();
            Status = "Source and target clusters swapped.";
        }

        /// <summary>Chosen end of each conduit: the explicit choice, else the open end nearest the other cluster.</summary>
        private List<ConduitEnd> Ends(List<ConduitCandidate> cands, List<ConduitCandidate> other)
        {
            var otherPts = other.SelectMany(c => c.OpenEnds).Select(e => e.Origin).ToList();
            Vec3 center = otherPts.Count > 0 ? otherPts.Aggregate(Vec3.Zero, (a, b) => a + b) / otherPts.Count : Vec3.Zero;
            var list = new List<ConduitEnd>();
            foreach (var c in cands)
            {
                if (c.Problem.Length > 0 || c.OpenEnds.Count == 0 || _excluded.Contains(c.ElementId)) continue;
                ConduitEnd e;
                if (_chosenEnd.TryGetValue(c.ElementId, out int idx) && c.OpenEnds.Any(x => x.EndIndex == idx)) e = c.OpenEnds.First(x => x.EndIndex == idx);
                else e = otherPts.Count > 0 ? c.OpenEnds.OrderBy(x => x.Origin.DistanceTo(center)).First() : c.OpenEnds[0];
                e.BothEndsOpen = c.OpenEnds.Count > 1;
                list.Add(e);
            }
            return list;
        }

        private void Rebuild()
        {
            _sources = Ends(_sourceCands, _targetCands);
            _targets = Ends(_targetCands, _sourceCands);
            _sp = ClusterProfile.Build(_sources, false);
            _tp = ClusterProfile.Build(_targets, true);
            _gw.Watch(_sources.Concat(_targets).Select(e => e.ElementId));
            _stale = false;
            Rematch(false);
            OnPropertyChanged(nameof(SourceSummary)); OnPropertyChanged(nameof(TargetSummary)); OnPropertyChanged(nameof(StaleText)); OnPropertyChanged(nameof(IsStale));
        }

        private static string Summary(List<ConduitCandidate> cands, List<ConduitEnd> ends, ClusterProfile p)
        {
            if (cands.Count == 0) return "None selected.";
            int bad = cands.Count(c => c.Problem.Length > 0 || c.OpenEnds.Count == 0);
            int both = ends.Count(e => e.BothEndsOpen);
            return cands.Count + " conduit(s), " + ends.Count + " open end(s) used" + (p.Rows > 0 ? " · " + p.Rows + " row(s) × " + p.Columns + " column(s)" : "")
                 + (both > 0 ? " · " + both + " with both ends open (flip if needed)" : "") + (bad > 0 ? " · " + bad + " not usable (connected at both ends or not editable)" : "");
        }

        // ------------------------------------------------------------------ pairing

        private ConduitEnd Find(List<ConduitEnd> l, long id, int end) => l.FirstOrDefault(e => e.ElementId == id && e.EndIndex == end) ?? l.FirstOrDefault(e => e.ElementId == id);

        private void Rematch(bool announce)
        {
            var fixedPairs = new List<ConduitPair>();
            foreach (var f in _fixed)
            {
                var s = Find(_sources, f.s, f.se); var t = Find(_targets, f.t, f.te);
                if (s != null && t != null) fixedPairs.Add(new ConduitPair { Source = s, Target = t, State = PairState.Fixed });
            }
            _match = Matcher.Match(_sp, _tp, fixedPairs, _forced);
            _planned = false;
            Plan(false);
            if (announce) Status = "Matched " + _match.Pairs.Count + " pair(s) from your " + _fixed.Count + " pair(s) (" + _match.Orientation + ").";
        }

        /// <summary>Profile click: a source end first, then its target. Clicking a paired end selects that pair.</summary>
        public void ClickEnd(ConduitEnd end, bool isSource)
        {
            if (end == null || IsBusy) return;
            if (isSource)
            {
                _pendingSource = ReferenceEquals(_pendingSource, end) ? null : end;
                var row = Rows.FirstOrDefault(r => ReferenceEquals(r.Pair.Source, end));
                if (row != null && _pendingSource == null) SelectedRow = row;
                Status = _pendingSource == null ? "" : "Source " + end.ElementId + " chosen: now click its target end.";
                BuildDiagram();
                return;
            }
            if (_pendingSource == null)
            {
                var row = Rows.FirstOrDefault(r => ReferenceEquals(r.Pair.Target, end));
                if (row != null) SelectedRow = row;
                else Status = "Click a source end first, then this target.";
                return;
            }
            SetPair(_pendingSource, end);
            _pendingSource = null;
        }

        public void SetPair(ConduitEnd s, ConduitEnd t)
        {
            _undo.Push(_fixed.ToList());
            _fixed.RemoveAll(f => f.s == s.ElementId || f.t == t.ElementId);
            _fixed.Add((s.ElementId, s.EndIndex, t.ElementId, t.EndIndex));
            Rematch(false);
            Status = "Pair set: " + s.ElementId + " → " + t.ElementId + ". The other pairs were predicted again; your pairs are kept.";
            SelectedRow = Rows.FirstOrDefault(r => ReferenceEquals(r.Pair.Source, s));
        }

        private void UndoPairing()
        {
            if (_undo.Count == 0) return;
            _fixed = _undo.Pop();
            Rematch(false);
            Status = "Last pairing change undone.";
        }

        private void ClearPairs()
        {
            _undo.Push(_fixed.ToList());
            _fixed.Clear(); _forced = null; _pendingSource = null;
            Rematch(false);
            Status = "Pairs cleared. Click a source end and its target to start again.";
        }

        private void ForceOrientation(bool mirror)
        {
            var o = _forced ?? _match.Orientation;
            _forced = mirror ? o.Mirrored() : o.Rotated();
            Rematch(true);
        }

        private void FlipSelectedEnds()
        {
            var p = SelectedRow?.Pair;
            if (p == null) return;
            foreach (var (e, cands) in new[] { (p.Source, _sourceCands), (p.Target, _targetCands) })
            {
                if (e == null || !e.BothEndsOpen) continue;
                var c = cands.First(x => x.ElementId == e.ElementId);
                _chosenEnd[e.ElementId] = c.OpenEnds.First(x => x.EndIndex != e.EndIndex).EndIndex;
            }
            var keep = _fixed.ToList();
            _fixed = keep.Select(f => (f.s, _chosenEnd.TryGetValue(f.s, out int a) ? a : f.se, f.t, _chosenEnd.TryGetValue(f.t, out int b) ? b : f.te)).ToList();
            Rebuild();
            Status = "End flipped for the selected pair's conduit(s).";
        }

        private void ExcludeSelected()
        {
            var p = SelectedRow?.Pair;
            if (p == null) return;
            if (p.Source != null) _excluded.Add(p.Source.ElementId);
            if (p.Target != null) _excluded.Add(p.Target.ElementId);
            _fixed.RemoveAll(f => f.s == p.Source?.ElementId || f.t == p.Target?.ElementId);
            Rebuild();
            Status = "Pair #" + p.Number + " excluded from this batch.";
        }

        // ------------------------------------------------------------------ settings and planning

        private void ApplySettingsText()
        {
            var errs = new List<string>();
            var u = _ctx.LengthUnit;
            if (!TryNum(_angleText, out double ang)) errs.Add("Angle: not a number.");
            else _settings.AngleDeg = ang;
            if (!TryNum(_radiusText, out double rf) || rf <= 0) errs.Add("Bend radius: enter a positive multiple of the diameter.");
            else _settings.BendRadiusFactor = rf;
            if (!TryNum(_rollText, out double roll)) errs.Add("Roll: not a number of degrees.");
            else _settings.RollDeg = roll;
            Len(_minStraightText, "Minimum straight", v => _settings.MinStraight = v, errs, true);
            Len(_clearanceText, "Clearance", v => _settings.Clearance = v, errs, true);
            if (IsSaddle) Len(_depthText, "Saddle depth", v => _settings.SaddleDepth = v, errs, false);
            if (IsSaddle4) Len(_widthText, "Saddle width", v => _settings.SaddleWidth = v, errs, false);
            if (IsSaddle)
            {
                if (string.IsNullOrWhiteSpace(_centerText)) _settings.SaddleCenter = double.NaN;
                else Len(_centerText, "Saddle position", v => _settings.SaddleCenter = v, errs, true);
            }
            string ap = _settings.AngleProblem();
            if (ap.Length > 0 && errs.Count == 0) errs.Add(ap);
            SettingsError = string.Join(" ", errs);
            OnPropertyChanged(nameof(SettingsEcho));
            _planned = false;
            Plan(false);
        }

        private void Len(string text, string name, Action<double> set, List<string> errs, bool allowZero)
        {
            if (!LengthText.TryParse(text, _ctx.LengthUnit, out double v, out string e)) { errs.Add(name + ": " + e); return; }
            if (v < 0 || (!allowZero && v == 0)) { errs.Add(name + ": must be " + (allowZero ? "0 or more" : "greater than 0") + "."); return; }
            set(v);
        }

        private static bool TryNum(string s, out double v) => double.TryParse((s ?? "").Trim().Replace(",", ".").TrimEnd('°'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        /// <summary>Plans every pair (no model access). With <paramref name="show"/> the result is announced.</summary>
        public void Plan(bool show = true)
        {
            if (SettingsError.Length > 0 || _match.Pairs.Count == 0 || _sources.Count == 0)
            {
                foreach (var p in _match.Pairs) { p.Status = RouteStatus.NotPlanned; p.Path = null; p.Message = p.State == PairState.Ambiguous ? "Ambiguous pairing: confirm it or set it by clicking." : ""; }
                _planned = false;
                if (show && SettingsError.Length > 0) Status = "Fix the route settings first: " + SettingsError;
            }
            else
            {
                RoutePlanner.PlanAll(_match.Pairs, _settings, _sp.Forward, _sp.Centroid);
                foreach (var p in _match.Pairs.Where(p => p.State == PairState.Ambiguous && p.Status == RouteStatus.Valid)) p.Message = "Ambiguous pairing (check it). " + p.Message;
                _planned = true;
                if (show) Status = "Preview updated: " + ValidCount + " valid planned route(s), " + BlockedCount + " blocked.";
            }
            RebuildRows();
            BuildDiagram();
            BuildPreview();
            foreach (var n in new[] { nameof(MatchedCount), nameof(UnmatchedCount), nameof(ValidCount), nameof(BlockedCount), nameof(AmbiguousCount), nameof(SummaryText), nameof(MatchNotes), nameof(OrientationText), nameof(KickSideText) }) OnPropertyChanged(n);
            RefreshCommands();
        }

        private void RebuildRows()
        {
            int? keep = _selectedRow?.Number;
            var sel = _selectedRow?.Pair.Source;
            _selectedRow = null;
            Rows.Clear();
            foreach (var p in _match.Pairs) Rows.Add(new PairRow(p));
            var again = Rows.FirstOrDefault(r => ReferenceEquals(r.Pair.Source, sel));
            if (again != null) { _selectedRow = again; again.IsSelected = true; }
            OnPropertyChanged(nameof(SelectedRow));
        }

        // ------------------------------------------------------------------ diagram and preview

        private void BuildDiagram()
        {
            Markers.Clear(); Lines.Clear();
            var pos = new Dictionary<ConduitEnd, (double x, double y)>();
            void Place(ClusterProfile p, bool src, double x0, double x1)
            {
                if (p.Points.Count == 0) return;
                double minU = p.Points.Min(q => q.U), maxU = p.Points.Max(q => q.U), minV = p.Points.Min(q => q.V), maxV = p.Points.Max(q => q.V);
                double span = Math.Max(Math.Max(maxU - minU, maxV - minV), 1e-6);
                foreach (var q in p.Points)
                {
                    double nx = p.Points.Count == 1 ? 0.5 : (q.U - minU) / span + (1 - (maxU - minU) / span) / 2;
                    double ny = p.Points.Count == 1 ? 0.5 : 1 - ((q.V - minV) / span + (1 - (maxV - minV) / span) / 2);
                    pos[q.End] = (x0 + 0.08 * (x1 - x0) + nx * 0.84 * (x1 - x0), 0.08 + ny * 0.84);
                }
            }
            Place(_sp, true, 0, 0.45);
            Place(_tp, false, 0.55, 1);
            var byS = _match.Pairs.Where(p => p.Source != null).ToDictionary(p => p.Source);
            var byT = _match.Pairs.Where(p => p.Target != null).ToDictionary(p => p.Target);
            foreach (var kv in pos)
            {
                bool src = _sources.Contains(kv.Key);
                var pair = src ? (byS.TryGetValue(kv.Key, out var a) ? a : null) : (byT.TryGetValue(kv.Key, out var b) ? b : null);
                Markers.Add(new ProfileMarker
                {
                    End = kv.Key, IsSource = src, X = kv.Value.x, Y = kv.Value.y,
                    Label = ReferenceEquals(kv.Key, _pendingSource) ? "•" : pair != null ? pair.Number.ToString(CultureInfo.InvariantCulture) : "?",
                    Unmatched = pair == null, Ambiguous = pair?.State == PairState.Ambiguous, Fixed = pair?.State == PairState.Fixed,
                    Pending = ReferenceEquals(kv.Key, _pendingSource), Selected = pair != null && ReferenceEquals(pair, _selectedRow?.Pair),
                    ToolTip = (src ? "Source " : "Target ") + kv.Key.ElementId + " · " + RoutePlanner.Mm(kv.Key.Diameter) + " · " + kv.Key.TypeName + (pair != null ? " · pair #" + pair.Number : " · unmatched")
                });
            }
            foreach (var p in _match.Pairs)
            {
                if (p.Source == null || p.Target == null || !pos.ContainsKey(p.Source) || !pos.ContainsKey(p.Target)) continue;
                var (x1, y1) = pos[p.Source]; var (x2, y2) = pos[p.Target];
                Lines.Add(new PairLine { Number = p.Number, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Selected = ReferenceEquals(p, _selectedRow?.Pair), Blocked = p.Status == RouteStatus.Blocked, Ambiguous = p.State == PairState.Ambiguous });
            }
        }

        private void BuildPreview()
        {
            var items = new List<PreviewItem>();
            foreach (var e in _sources) items.Add(new PreviewItem { Kind = PreviewKind.SourceConduit, Mesh = TubeMesh.Tube(new[] { e.FarEnd, e.Origin }, e.OuterRadius, 10) });
            foreach (var e in _targets) items.Add(new PreviewItem { Kind = PreviewKind.TargetConduit, Mesh = TubeMesh.Tube(new[] { e.FarEnd, e.Origin }, e.OuterRadius, 10) });
            foreach (var p in _match.Pairs)
            {
                if (p.Source == null || p.Target == null) continue;
                bool sel = ReferenceEquals(p, _selectedRow?.Pair);
                if (p.Path != null)
                    items.Add(new PreviewItem { Kind = sel ? PreviewKind.SelectedRoute : p.Status == RouteStatus.Valid ? PreviewKind.Route : PreviewKind.BlockedRoute, PairNumber = p.Number, Mesh = TubeMesh.Tube(p.Path.Centerline, p.Path.OuterRadius, 12) });
                else
                    items.Add(new PreviewItem { Kind = sel ? PreviewKind.SelectedRoute : PreviewKind.BlockedRoute, PairNumber = p.Number, Mesh = TubeMesh.Tube(new[] { p.Source.Origin, p.Target.Origin }, Math.Max(p.Source.OuterRadius * 0.25, 2 / 304.8), 6) });
            }
            foreach (var e in _sources.Concat(_targets)) items.Add(new PreviewItem { Kind = PreviewKind.Marker, Mesh = TubeMesh.Marker(e.Origin, Math.Max(e.OuterRadius * 0.8, 10 / 304.8)) });
            Preview = items;
            PreviewChanged?.Invoke(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ apply / revise

        private ApplyRequest Request(ApplyRecord replace)
        {
            var req = new ApplyRequest { ValidPairsOnly = _settings.ValidPairsOnly, Replace = replace, Description = ModeName(Mode) };
            foreach (var p in _match.Pairs.Where(p => p.Status == RouteStatus.Valid))
            {
                var r = new RouteRequest { Number = p.Number, SourceId = p.Source.ElementId, SourceEnd = p.Source.EndIndex, TargetId = p.Target.ElementId, TargetEnd = p.Target.EndIndex, SourceOrigin = p.Source.Origin, TargetOrigin = p.Target.Origin, Diameter = p.Source.Diameter, PlannedRadius = p.Path.Radius };
                r.Pis.AddRange(p.Path.Pis);
                req.Routes.Add(r);
            }
            return req;
        }

        public static string ModeName(RouteMode m) => m == RouteMode.Offset ? "Offset" : m == RouteMode.Kick90 ? "Kick 90" : m == RouteMode.Saddle3 ? "3-Point Saddle" : "4-Point Saddle";

        private bool CheckBeforeApply()
        {
            Plan(false);
            if (_stale) { _dlg.Error("Apply", "The model changed since the conduits were read. Press Re-read, check the preview, then Apply."); return false; }
            if (ValidCount == 0) { _dlg.Error("Apply", "There is no valid planned route."); return false; }
            var blocked = _match.Pairs.Where(p => p.Status != RouteStatus.Valid).Select(p => "#" + p.Number + ": " + p.Message).ToList();
            int unmatched = UnmatchedCount;
            if (!_settings.ValidPairsOnly && (blocked.Count > 0 || AmbiguousCount > 0))
            {
                var lines = blocked.Concat(_match.Pairs.Where(p => p.State == PairState.Ambiguous).Select(p => "#" + p.Number + ": ambiguous pairing")).ToList();
                _dlg.Review("Apply", "All-or-nothing mode: resolve these pairs, exclude them, or turn on \"Create valid routes only\". Nothing was changed.", lines, "OK");
                return false;
            }
            if (blocked.Count > 0 && !_dlg.Review("Apply valid routes only", ValidCount + " route(s) will be created. These pairs will be SKIPPED:", blocked, "Apply " + ValidCount + " route(s)")) return false;
            if (unmatched > 0 && !_dlg.Confirm("Apply", unmatched + " end(s) are unmatched and will stay open. Continue?")) return false;
            return true;
        }

        private async Task ApplyAsync()
        {
            if (!CheckBeforeApply()) return;
            await Run(Request(null), "Creating " + ValidCount + " route(s)");
        }

        private async Task ReviseAsync()
        {
            if (!CheckBeforeApply()) return;
            if (!_dlg.Confirm("Revise", "The previous attempt (" + _last.CreatedIds.Count + " element(s)) will be removed and its conduit ends restored, then the routes are created again with the current settings, in one Undo step. Continue?")) return;
            await Run(Request(_last), "Replacing the previous attempt");
        }

        private async Task Run(ApplyRequest req, string text)
        {
            ApplyResult r;
            IsBusy = true; BusyText = text;
            try { r = await _gw.Apply(req); }
            finally { IsBusy = false; BusyText = ""; }
            _lastResult = r;
            var lines = new List<string>();
            foreach (var o in r.Routes.OrderBy(x => x.Number))
                lines.Add("#" + o.Number + ": " + (o.Created ? "created (" + o.Conduits + " conduit(s), " + o.Elbows + " fitting(s)) · new ids " + string.Join(", ", o.CreatedIds) + (o.ModifiedIds.Count > 0 ? " · modified " + string.Join(", ", o.ModifiedIds) : "") : "NOT created: " + o.Error));
            lines.AddRange(r.Messages);
            if (r.Committed)
            {
                if (req.Replace != null) _last = null;
                _last = r.Record;   // the reading of the ends stays valid for Revise: Revise restores them first
                ResultText = "Applied: " + r.Routes.Count(x => x.Created) + " route(s) created" + (r.Routes.Any(x => !x.Created) ? ", " + r.Routes.Count(x => !x.Created) + " skipped" : "") + ". One Undo step in Revit (" + ModeName(Mode) + ").";
                Status = ResultText + " Review the result: Revise (replace this attempt), New batch, or close.";
                _dlg.Review("Result", ResultText, lines, "OK");
            }
            else
            {
                ResultText = "Nothing was changed in the model (the operation was rolled back).";
                Status = ResultText;
                _dlg.Review("Apply failed", ResultText, lines, "OK");
            }
            foreach (var n in new[] { nameof(ResultText), nameof(StaleText), nameof(IsStale), nameof(LastRecord) }) OnPropertyChanged(n);
            RefreshCommands();
        }

        private async Task RevertLastAsync()
        {
            if (_last == null) return;
            if (!_dlg.Confirm("Remove last attempt", "Remove the " + _last.CreatedIds.Count + " element(s) created by the last CausaFixIt attempt and restore the conduit ends it moved? Later changes by you are not undone: if those elements changed since, nothing is removed.")) return;
            ApplyResult r;
            IsBusy = true; BusyText = "Removing the last attempt";
            try { r = await _gw.Revert(_last); }
            finally { IsBusy = false; BusyText = ""; }
            if (r.Committed) { _last = null; Status = "The last attempt was removed and the conduit ends restored: the same pairs can be applied again."; }
            else { Status = "The last attempt was not removed: " + string.Join(" ", r.Messages); _dlg.Error("Remove last attempt", Status); }
            foreach (var n in new[] { nameof(StaleText), nameof(IsStale), nameof(LastRecord) }) OnPropertyChanged(n);
            RefreshCommands();
        }

        private void NewBatch()
        {
            _sourceCands.Clear(); _targetCands.Clear(); _chosenEnd.Clear(); _excluded.Clear();
            _fixed.Clear(); _undo.Clear(); _forced = null; _pendingSource = null; _last = null; _lastResult = null;
            ResultText = "";
            Rebuild();
            OnPropertyChanged(nameof(ResultText)); OnPropertyChanged(nameof(LastRecord));
            Status = "New batch: pick the source conduits.";
        }

        // ------------------------------------------------------------------ model changes

        private void OnModelChanged(object sender, ModelChangedEventArgs e)
        {
            if (e.DocumentClosing) { _stale = true; Status = "The document is closing: this window can no longer apply anything."; }
            else
            {
                var mine = new HashSet<long>(_sources.Concat(_targets).Select(x => x.ElementId));
                if (!e.Changed.Concat(e.Deleted).Any(mine.Contains)) return;
                _stale = true;
                Status = (e.Deleted.Any(mine.Contains) ? "Some selected conduits were deleted" : "Selected conduits changed") + " in the model: press Re-read before Apply.";
            }
            OnPropertyChanged(nameof(StaleText)); OnPropertyChanged(nameof(IsStale));
            RefreshCommands();
        }

        private async Task RereadAsync()
        {
            var ids = _sourceCands.Concat(_targetCands).Select(c => c.ElementId).ToList();
            PickResult r;
            IsBusy = true; BusyText = "Reading the conduits again";
            try { r = await _gw.Reread(ids); }
            finally { IsBusy = false; BusyText = ""; }
            var byId = r.Conduits.ToDictionary(c => c.ElementId);
            int gone = 0;
            foreach (var list in new[] { _sourceCands, _targetCands })
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (byId.TryGetValue(list[i].ElementId, out var fresh)) list[i] = fresh;
                    else { list.RemoveAt(i); gone++; }
                }
            }
            Rebuild();
            Status = "Re-read " + byId.Count + " conduit(s)" + (gone > 0 ? "; " + gone + " no longer exist" : "") + ". Check the preview.";
        }

        // ------------------------------------------------------------------ misc

        private async Task SafeHighlight(IList<long> ids)
        {
            try { await _gw.Highlight(ids); } catch (Exception ex) { _log("Conduits: highlight " + ex.Message); }
        }

        private void RefreshCommands()
        {
            foreach (var c in new object[] { PickSourcesCommand, PickTargetsCommand, UseSelectionSourcesCommand, UseSelectionTargetsCommand, ClearSourcesCommand, ClearTargetsCommand, SwapClustersCommand, AutoMatchCommand, ClearPairsCommand, UndoPairingCommand, MirrorCommand, RotateCommand, AutoOrientationCommand, FlipEndCommand, ExcludeCommand, SwapKickCommand, PreviewCommand, ApplyCommand, ReviseCommand, RevertLastCommand, NewBatchCommand, RereadCommand })
            {
                if (c is RelayCommand r) r.Refresh();
                else if (c is AsyncCommand a) a.Refresh();
            }
        }

        public void ReportError(Exception ex)
        {
            _log("Conduits: " + ex);
            Status = "Error: " + ex.Message;
            _dlg.Error("Conduit Modeling", ex.Message);
        }

        public void Detach() => _gw.ModelChanged -= OnModelChanged;
    }
}
