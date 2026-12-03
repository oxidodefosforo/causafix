using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Core.Mvvm;
using CausaFix.ViewRange.Execution;
using CausaFix.ViewRange.Geometry;
using CausaFix.ViewRange.Model;

namespace CausaFix.ViewRange.ViewModels
{
    /// <summary>One row of the planes table.</summary>
    public sealed class PlaneRowViewModel : ObservableObject
    {
        private readonly ViewRangeVisualizerViewModel _owner;
        private string _color;
        private bool _visible;
        private string _level = "—", _offset = "—", _elevation = "—", _coincident = string.Empty, _condition = string.Empty, _levelElevation = string.Empty;

        internal PlaneRowViewModel(ViewRangeVisualizerViewModel owner, ViewRangePlane plane)
        {
            _owner = owner;
            Plane = plane;
            _color = DisplaySettings.DefaultColor(plane);
            _visible = true;
        }

        public ViewRangePlane Plane { get; }
        public string Name => PlaneNames.Label(Plane);

        public string Color
        {
            get => _color;
            set { if (Set(ref _color, ColorHex.Normalize(value))) _owner.SettingsEdited(); }
        }

        public bool Visible
        {
            get => _visible;
            set { if (Set(ref _visible, value)) _owner.SettingsEdited(); }
        }

        /// <summary>Reference level ("Level 1", "Level 2 (Level Above)", "Unlimited").</summary>
        public string ReferenceLevel { get => _level; private set => Set(ref _level, value); }
        /// <summary>Offset from the reference level in mm (signed).</summary>
        public string Offset { get => _offset; private set => Set(ref _offset, value); }
        /// <summary>Absolute elevation in mm from the project internal origin, or the condition that prevents it.</summary>
        public string Elevation { get => _elevation; private set => Set(ref _elevation, value); }
        public string LevelElevation { get => _levelElevation; private set => Set(ref _levelElevation, value); }
        /// <summary>"Coincident with Cut" … ("" when not coincident).</summary>
        public string Coincident { get => _coincident; private set => Set(ref _coincident, value); }
        public string Condition { get => _condition; private set => Set(ref _condition, value); }

        internal void SetSilently(string color, bool visible)
        {
            if (_color != color) { _color = color; OnPropertyChanged(nameof(Color)); }
            if (_visible != visible) { _visible = visible; OnPropertyChanged(nameof(Visible)); }
        }

        internal void Load(PlaneReading p)
        {
            if (p == null)
            {
                ReferenceLevel = "—"; Offset = "—"; Elevation = "—"; LevelElevation = string.Empty; Coincident = string.Empty; Condition = string.Empty;
                return;
            }
            string level = p.LevelName.Length > 0 ? p.LevelName : "";
            if (p.ReferenceNote.Length > 0 && p.Kind != PlaneReferenceKind.Unlimited) level = level.Length > 0 ? level + " (" + p.ReferenceNote + ")" : p.ReferenceNote;
            if (p.Kind == PlaneReferenceKind.Unlimited) level = "Unlimited";
            ReferenceLevel = level.Length > 0 ? level : "—";
            Offset = p.Kind == PlaneReferenceKind.Unlimited ? "—" : ViewRangeMath.SignedMm(p.OffsetFt);
            Elevation = p.ElevationFt.HasValue ? ViewRangeMath.Mm(p.ElevationFt.Value) : (p.Kind == PlaneReferenceKind.Unlimited ? "Unlimited" : "Not available");
            LevelElevation = p.LevelElevationFt.HasValue ? "Level at " + ViewRangeMath.Mm(p.LevelElevationFt.Value) + " mm" : string.Empty;
            Coincident = p.CoincidentWith.Count > 0 ? "= " + string.Join(", ", p.CoincidentWith.Select(PlaneNames.Label)) : string.Empty;
            Condition = p.ElevationFt.HasValue ? string.Empty : p.Condition;
        }
    }

    /// <summary>
    /// View Range Visualizer window logic. The window is only a view of the per-document session kept by the gateway:
    /// opening, closing, switching views or documents never resets anything; only Reset (or picking another plan and
    /// pressing Show / Update) changes what is shown.
    /// </summary>
    public sealed class ViewRangeVisualizerViewModel : ObservableObject
    {
        private readonly IViewRangeGateway _gw;
        private readonly IViewRangeDialogs _dlg;
        private readonly Action<string> _log;
        private VisualizerSnapshot _snap = new VisualizerSnapshot();
        private string _search = string.Empty, _status = string.Empty, _documentTitle = string.Empty;
        private PlanItem _selectedPlan;
        private int _transparency = DisplaySettings.DefaultTransparency;
        private bool _busy, _loading, _applyPending, _applyRunning, _refreshPending;

        public ViewRangeVisualizerViewModel(IViewRangeGateway gateway, IViewRangeDialogs dialogs, Action<string> log = null)
        {
            _gw = gateway ?? throw new ArgumentNullException(nameof(gateway));
            _dlg = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            _log = log ?? (_ => { });
            Rows = new ObservableCollection<PlaneRowViewModel>(PlaneNames.All.Select(p => new PlaneRowViewModel(this, p)));
            ShowCommand = new AsyncCommand(ShowAsync, () => !IsBusy && SelectedPlan != null && _snap.HasDocument, ReportError);
            ResetCommand = new AsyncCommand(ResetAsync, () => !IsBusy && _snap.HasDocument, ReportError);
            UseActivePlanCommand = new RelayCommand(UseActivePlan, () => !IsBusy && _snap.ActivePlanId > 0);
            RefreshCommand = new AsyncCommand(RefreshAsync, () => !IsBusy, ReportError);
            // Always executable: WPF may evaluate CanExecute before CommandParameter is bound and not ask again.
            PickColorCommand = new RelayCommand(o => PickColor(o as PlaneRowViewModel));
            _gw.Changed += OnGatewayChanged;
        }

        public ObservableCollection<PlaneRowViewModel> Rows { get; }
        public ObservableCollection<PlanItem> FilteredPlans { get; } = new ObservableCollection<PlanItem>();

        public AsyncCommand ShowCommand { get; }
        public AsyncCommand ResetCommand { get; }
        public RelayCommand UseActivePlanCommand { get; }
        public AsyncCommand RefreshCommand { get; }
        public RelayCommand PickColorCommand { get; }

        public VisualizerSnapshot Snapshot => _snap;

        public string DocumentTitle { get => _documentTitle; private set => Set(ref _documentTitle, value); }

        public string SearchText
        {
            get => _search;
            set { if (Set(ref _search, value ?? string.Empty)) Filter(); }
        }

        public PlanItem SelectedPlan
        {
            get => _selectedPlan;
            set
            {
                if (Set(ref _selectedPlan, value))
                {
                    OnPropertyChanged(nameof(SelectionHint));
                    ShowCommand.Refresh();
                }
            }
        }

        public int Transparency
        {
            get => _transparency;
            set
            {
                int v = Math.Max(0, Math.Min(DisplaySettings.MaxTransparency, value));
                if (Set(ref _transparency, v)) { OnPropertyChanged(nameof(TransparencyText)); SettingsEdited(); }
            }
        }

        public string TransparencyText => _transparency + " %";
        public int MaxTransparency => DisplaySettings.MaxTransparency;

        public bool IsBusy
        {
            get => _busy;
            private set
            {
                if (!Set(ref _busy, value)) return;
                ShowCommand.Refresh(); ResetCommand.Refresh(); UseActivePlanCommand.Refresh(); RefreshCommand.Refresh();
            }
        }

        public bool HasSource => _snap.Reading != null;
        public string SourcePlan => _snap.Reading != null ? _snap.Reading.PlanName + "  (" + _snap.Reading.PlanTypeLabel + ")" : "None — pick a plan and press Show / Update";
        public string View3D => _snap.Reading == null ? "—" : _snap.Target3DName.Length > 0 ? _snap.Target3DName : "Not shown in a 3D view yet";
        public string AssociatedLevel => _snap.Reading != null && _snap.Reading.AssociatedLevelName.Length > 0 ? _snap.Reading.AssociatedLevelName : "—";
        public string ActiveView => _snap.HasDocument ? _snap.ActiveViewName + (_snap.ActiveIs3D ? "  (3D)" : "") : "—";

        /// <summary>Selected plan differs from the source plan.</summary>
        public string SelectionHint => _snap.Reading != null && SelectedPlan != null && SelectedPlan.Id != _snap.Reading.PlanId
            ? "Selected plan differs from the source plan. Press Show / Update to switch to it." : string.Empty;

        /// <summary>Plan regions, crop/extent, unresolved planes and display issues.</summary>
        public string Notes
        {
            get
            {
                var lines = new List<string>();
                if (!string.IsNullOrEmpty(_snap.Unavailable)) lines.Add(_snap.Unavailable);
                var r = _snap.Reading;
                if (r != null)
                {
                    if (r.PlanRegionCount > 0) lines.Add("This plan has " + r.PlanRegionCount + " Plan Region(s) with their own View Range. Only the main View Range is shown.");
                    if (r.ExtentSource.Length > 0) lines.Add("Extent: " + r.ExtentSource + ".");
                    lines.AddRange(r.Notes);
                }
                if (!string.IsNullOrEmpty(_snap.DisplayIssue)) lines.Add(_snap.DisplayIssue);
                return string.Join(Environment.NewLine, lines);
            }
        }

        public string Status { get => _status; private set => Set(ref _status, value); }

        public async Task InitializeAsync()
        {
            await RefreshAsync();
            // On (re)open: the source plan of the session is the selected one.
            if (_snap.Reading != null) SelectedPlan = _snap.Plans.FirstOrDefault(p => p.Id == _snap.Reading.PlanId) ?? SelectedPlan;
            else if (SelectedPlan == null && _snap.ActivePlanId > 0) SelectedPlan = _snap.Plans.FirstOrDefault(p => p.Id == _snap.ActivePlanId);
        }

        public async Task RefreshAsync()
        {
            IsBusy = true;
            try { Apply(await _gw.GetSnapshot()); }
            finally { IsBusy = false; }
        }

        private void OnGatewayChanged(object sender, EventArgs e)
        {
            if (IsBusy || _applyRunning) { _refreshPending = true; return; }
            _ = RefreshFromEventAsync();
        }

        private async Task RefreshFromEventAsync()
        {
            try { await RefreshAsync(); }
            catch (Exception ex) { _log("View Range Visualizer refresh: " + ex.Message); }
        }

        private void UseActivePlan()
        {
            var p = _snap.Plans.FirstOrDefault(x => x.Id == _snap.ActivePlanId);
            if (p == null) { Status = "The active view is not a plan with a View Range."; return; }
            if (!FilteredPlans.Contains(p)) SearchText = string.Empty;
            SelectedPlan = p;
            Status = "Selected the active plan '" + p.Name + "'. Press Show / Update.";
        }

        private async Task ShowAsync()
        {
            var plan = SelectedPlan;
            if (plan == null) { Status = "Select a plan first."; return; }
            TargetChoice target;
            if (_snap.ActiveIs3D) target = new TargetChoice { Kind = TargetKind.ActiveView, ViewId = _snap.ActiveViewId };
            else
            {
                target = _dlg.ChooseTarget(_snap.ActiveViewName, _snap.Views3D);
                if (target == null) { Status = "Cancelled: nothing was changed."; return; }
            }
            IsBusy = true;
            try
            {
                Apply(await _gw.Show(plan.Id, target, CurrentSettings()));
                Status = _snap.Message.Length > 0 ? _snap.Message : "Showing the View Range of '" + plan.Name + "'.";
            }
            finally { IsBusy = false; FlushPending(); }
        }

        private async Task ResetAsync()
        {
            IsBusy = true;
            try
            {
                Apply(await _gw.Reset());
                Status = _snap.Message.Length > 0 ? _snap.Message : "Reset done.";
            }
            finally { IsBusy = false; FlushPending(); }
        }

        private void PickColor(PlaneRowViewModel row)
        {
            if (row == null) return;
            string c = _dlg.PickColor(row.Name + " colour", row.Color);
            if (c != null && ColorHex.TryParse(c, out _, out _, out _)) row.Color = c;
        }

        public DisplaySettings CurrentSettings()
        {
            var s = new DisplaySettings { Transparency = Transparency };
            foreach (var r in Rows) { s.Colors[(int)r.Plane] = r.Color; s.Visible[(int)r.Plane] = r.Visible; }
            s.Normalize();
            return s;
        }

        /// <summary>A colour, checkbox or the transparency changed: applied right away (coalesced while one is running).</summary>
        internal void SettingsEdited()
        {
            if (_loading) return;
            _applyPending = true;
            if (!_applyRunning && !IsBusy) _ = ApplySettingsLoopAsync();
        }

        private async Task ApplySettingsLoopAsync()
        {
            _applyRunning = true;
            try
            {
                while (_applyPending)
                {
                    _applyPending = false;
                    var s = CurrentSettings();
                    var snap = await _gw.ApplySettings(s);
                    if (!_applyPending) Apply(snap);
                }
            }
            catch (Exception ex) { ReportError(ex); }
            finally { _applyRunning = false; FlushPending(); }
        }

        private void FlushPending()
        {
            if (_applyPending && !_applyRunning && !IsBusy) { _ = ApplySettingsLoopAsync(); return; }
            if (_refreshPending && !_applyRunning && !IsBusy) { _refreshPending = false; _ = RefreshFromEventAsync(); }
        }

        private void Apply(VisualizerSnapshot snap)
        {
            if (snap == null) return;
            bool docChanged = snap.DocumentKey != _snap.DocumentKey;
            _snap = snap;
            _loading = true;
            try
            {
                DocumentTitle = snap.HasDocument ? snap.DocumentTitle : "No project open";
                var settings = snap.Settings ?? new DisplaySettings();
                foreach (var row in Rows)
                {
                    row.SetSilently(settings.ColorOf(row.Plane), settings.IsVisible(row.Plane));
                    row.Load(snap.Reading?.Get(row.Plane));
                }
                if (_transparency != settings.Transparency) { _transparency = settings.Transparency; OnPropertyChanged(nameof(Transparency)); OnPropertyChanged(nameof(TransparencyText)); }

                var keep = SelectedPlan?.Id;
                Filter();
                if (docChanged)
                    SelectedPlan = snap.Reading != null ? snap.Plans.FirstOrDefault(p => p.Id == snap.Reading.PlanId) : snap.Plans.FirstOrDefault(p => p.Id == snap.ActivePlanId);
                else
                    SelectedPlan = keep.HasValue ? snap.Plans.FirstOrDefault(p => p.Id == keep.Value) : null;
            }
            finally { _loading = false; }

            foreach (var n in new[] { nameof(HasSource), nameof(SourcePlan), nameof(View3D), nameof(AssociatedLevel), nameof(ActiveView), nameof(Notes), nameof(SelectionHint), nameof(Snapshot) })
                OnPropertyChanged(n);
            if (snap.Message.Length > 0) Status = snap.Message;
            ShowCommand.Refresh(); ResetCommand.Refresh(); UseActivePlanCommand.Refresh();
        }

        private void Filter()
        {
            string q = (_search ?? string.Empty).Trim();
            var items = _snap.Plans.Where(p => q.Length == 0 || Matches(p, q)).ToList();
            var keep = SelectedPlan;
            FilteredPlans.Clear();   // a bound list box clears its selection here
            foreach (var p in items) FilteredPlans.Add(p);
            if (keep != null) SelectedPlan = items.FirstOrDefault(p => p.Id == keep.Id);
        }

        private static bool Matches(PlanItem p, string q)
        {
            foreach (var word in q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (p.Name.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0 && p.TypeLabel.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0 && p.LevelName.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            return true;
        }

        public void ReportError(Exception ex)
        {
            _log("View Range Visualizer: " + ex);
            Status = "Error: " + ex.Message;
            _dlg.Error("View Range Visualizer", ex.Message);
        }

        /// <summary>The window is closing: stop listening. The session (and the graphics) stay.</summary>
        public void Detach() => _gw.Changed -= OnGatewayChanged;

        /// <summary>For tests and diagnostics: the mesh the current snapshot would draw.</summary>
        public PlaneMesh PreviewMesh() => PlaneMeshBuilder.Build(_snap.Reading, _snap.Settings);
    }
}
