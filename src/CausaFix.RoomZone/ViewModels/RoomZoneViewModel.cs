using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Core.Mvvm;
using CausaFix.Core.Profiles;
using CausaFix.RoomZone.Execution;
using CausaFix.RoomZone.Model;
using CausaFix.RoomZone.Planning;

namespace CausaFix.RoomZone.ViewModels
{
    /// <summary>A row of the mapping table (wraps the rule; the categories are edited in the side checklist).</summary>
    public sealed class MappingRowViewModel : ObservableObject
    {
        private readonly Func<string, string> _categoryName;
        public MappingRowViewModel(MappingRule rule, Func<string, string> categoryName) { Rule = rule; _categoryName = categoryName; }
        public MappingRule Rule { get; }
        public event EventHandler Changed;
        private void Touch() { Changed?.Invoke(this, EventArgs.Empty); }

        public bool Enabled { get => Rule.Enabled; set { if (Rule.Enabled == value) return; Rule.Enabled = value; OnPropertyChanged(); Touch(); } }
        public bool IsZone { get => Rule.Kind == SourceKind.MepZone; set { var k = value ? SourceKind.MepZone : SourceKind.RoomOrSpaceParameter; if (Rule.Kind == k) return; Rule.Kind = k; if (value) Rule.Source = SourceNames.ZoneName; OnPropertyChanged(); OnPropertyChanged(nameof(Source)); Touch(); } }
        public string Source { get => Rule.Source; set { if (Rule.Source == value) return; Rule.Source = value ?? ""; if (value == SourceNames.ZoneName) { Rule.Kind = SourceKind.MepZone; OnPropertyChanged(nameof(IsZone)); } OnPropertyChanged(); Touch(); } }
        public string Destination { get => Rule.Destination; set { if (Rule.Destination == value) return; Rule.Destination = value ?? ""; Rule.DestinationGuid = ""; OnPropertyChanged(); Touch(); } }
        public bool Overwrite { get => Rule.Policy == WritePolicy.Overwrite; set { var p = value ? WritePolicy.Overwrite : WritePolicy.FillEmptyOnly; if (Rule.Policy == p) return; Rule.Policy = p; OnPropertyChanged(); OnPropertyChanged(nameof(PolicyText)); Touch(); } }
        public string PolicyText { get => Overwrite ? "Overwrite" : "Fill empty only"; set => Overwrite = value == "Overwrite"; }
        public string CategoriesText => Rule.Categories.Count == 0 ? "(choose categories)" : string.Join(", ", Rule.Categories.Select(_categoryName));
        public void CategoriesChanged() { OnPropertyChanged(nameof(CategoriesText)); Touch(); }
        public void DestinationChanged() { OnPropertyChanged(nameof(Destination)); Touch(); }
    }

    /// <summary>Tag type chosen for one category.</summary>
    public sealed class TagCategoryRow : ObservableObject
    {
        private string _tagType;
        public string Category { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public string TagType { get => _tagType; set => Set(ref _tagType, value); }
    }

    /// <summary>
    /// Room &amp; Zone Data. Data Mapping: Room/Space (host or links) parameters and MEP Zones → element parameters, with a
    /// preview (current / proposed / status) before Apply. Tags: native tags showing the written parameters. Schedules:
    /// native (multi-)category schedules grouped by room/zone. Settings travel as RoomZoneData profiles.
    /// </summary>
    public sealed class RoomZoneViewModel : ObservableObject
    {
        private readonly IRoomZoneGateway _gw;
        private readonly IRoomZoneDialogs _dlg;
        private readonly ToolProfileStore<RoomZoneProfile> _store;
        private RoomZoneProfile _profile = Defaults();
        private RoomZoneContext _ctx = new RoomZoneContext();
        private CollectResult _collected;
        private readonly Dictionary<string, string> _chosen = new Dictionary<string, string>();
        private List<PreviewRow> _rows = new List<PreviewRow>();
        private MappingRowViewModel _selectedMapping;
        private PreviewRow _selectedRow;
        private string _status = "", _busyText = "", _profileName = "", _filter = "All", _selectedProfile;
        private bool _busy, _stale = true;

        public RoomZoneViewModel(IRoomZoneGateway gateway, IRoomZoneDialogs dialogs, string profileFolder)
        {
            _gw = gateway; _dlg = dialogs;
            _store = new ToolProfileStore<RoomZoneProfile>(profileFolder, RoomZoneProfile.ProfileKind, RoomZoneProfile.CurrentFormat);
            Action<Exception> err = ReportError;
            Func<bool> idle = () => !IsBusy;
            RefreshCommand = new AsyncCommand(RefreshContextAsync, idle, err);
            AddMappingCommand = new RelayCommand(AddMapping, idle);
            RemoveMappingCommand = new RelayCommand(RemoveMapping, () => !IsBusy && SelectedMapping != null);
            PreviewCommand = new AsyncCommand(PreviewAsync, idle, err);
            ApplyCommand = new AsyncCommand(ApplyAsync, () => !IsBusy && !_stale && _rows.Any(r => r.Writes), err);
            SelectInRevitCommand = new AsyncCommand(() => _gw.Select(VisibleRows.Select(r => r.Target.Uid).Distinct().ToList()), () => !IsBusy && VisibleRows.Count > 0, err);
            ShowInRevitCommand = new AsyncCommand(() => _gw.Show(SelectedRow.Target.Uid), () => !IsBusy && SelectedRow != null, err);
            ChooseCandidateCommand = new RelayCommand(o => Choose(o as SpatialHit), o => SelectedRow != null && o is SpatialHit);
            CreateParameterCommand = new AsyncCommand(CreateParameterAsync, () => !IsBusy && SelectedMapping != null, err);
            LoadTagFamilyCommand = new AsyncCommand(LoadTagFamilyAsync, idle, err);
            PlaceTagsCommand = new AsyncCommand(PlaceTagsAsync, () => !IsBusy && _ctx.ActiveViewCanTag && TagRows.Any(t => !string.IsNullOrWhiteSpace(t.TagType)), err);
            AddFieldCommand = new RelayCommand(o => { if (o is string f && f.Length > 0 && !ScheduleFields.Contains(f)) ScheduleFields.Add(f); }, o => o is string);
            RemoveFieldCommand = new RelayCommand(o => { if (o is string f) { ScheduleFields.Remove(f); GroupFields.Remove(f); } }, o => o is string);
            MoveFieldUpCommand = new RelayCommand(o => Move(o as string, -1), o => o is string);
            MoveFieldDownCommand = new RelayCommand(o => Move(o as string, 1), o => o is string);
            AddGroupCommand = new RelayCommand(o => { if (o is string f && f.Length > 0 && !GroupFields.Contains(f)) { GroupFields.Add(f); if (!ScheduleFields.Contains(f)) ScheduleFields.Insert(0, f); } }, o => o is string);
            RemoveGroupCommand = new RelayCommand(o => { if (o is string f) GroupFields.Remove(f); }, o => o is string);
            CreateScheduleCommand = new AsyncCommand(CreateScheduleAsync, () => !IsBusy && ScheduleCategories.Any(c => c.IsChecked) && ScheduleFields.Count > 0, err);
            NewProfileCommand = new RelayCommand(() => { LoadProfile(Defaults()); ProfileName = ""; Status = "New settings."; }, idle);
            LoadProfileCommand = new RelayCommand(LoadSelected, () => !IsBusy && !string.IsNullOrEmpty(SelectedProfile));
            SaveProfileCommand = new RelayCommand(() => SaveProfile(false), idle);
            SaveProfileAsCommand = new RelayCommand(() => SaveProfile(true), idle);
            DuplicateProfileCommand = new RelayCommand(() => ProfileOp("Duplicate", n => _store.Duplicate(SelectedProfile, n, p => p.Clone())), () => !string.IsNullOrEmpty(SelectedProfile));
            RenameProfileCommand = new RelayCommand(() => ProfileOp("Rename", n => { _store.Rename(SelectedProfile, n); if (ProfileName == SelectedProfile) ProfileName = n; }), () => !string.IsNullOrEmpty(SelectedProfile));
            DeleteProfileCommand = new RelayCommand(DeleteProfile, () => !string.IsNullOrEmpty(SelectedProfile));
            ImportProfileCommand = new RelayCommand(ImportProfile, idle);
            ExportProfileCommand = new RelayCommand(ExportProfile, idle);
            ScheduleFields.CollectionChanged += (s, e) => CreateScheduleCommand.Refresh();
            RefreshProfiles();
            LoadProfile(_profile);
        }

        public static RoomZoneProfile Defaults()
        {
            var p = new RoomZoneProfile { Name = "" };
            p.Schedule.Fields.AddRange(new[] { "Family and Type", ScheduleSettings.CountField });
            return p;
        }

        // ------------------------------------------------------------------ commands and collections

        public AsyncCommand RefreshCommand { get; }
        public RelayCommand AddMappingCommand { get; }
        public RelayCommand RemoveMappingCommand { get; }
        public AsyncCommand PreviewCommand { get; }
        public AsyncCommand ApplyCommand { get; }
        public AsyncCommand SelectInRevitCommand { get; }
        public AsyncCommand ShowInRevitCommand { get; }
        public RelayCommand ChooseCandidateCommand { get; }
        public AsyncCommand CreateParameterCommand { get; }
        public AsyncCommand LoadTagFamilyCommand { get; }
        public AsyncCommand PlaceTagsCommand { get; }
        public RelayCommand AddFieldCommand { get; }
        public RelayCommand RemoveFieldCommand { get; }
        public RelayCommand MoveFieldUpCommand { get; }
        public RelayCommand MoveFieldDownCommand { get; }
        public RelayCommand AddGroupCommand { get; }
        public RelayCommand RemoveGroupCommand { get; }
        public AsyncCommand CreateScheduleCommand { get; }
        public RelayCommand NewProfileCommand { get; }
        public RelayCommand LoadProfileCommand { get; }
        public RelayCommand SaveProfileCommand { get; }
        public RelayCommand SaveProfileAsCommand { get; }
        public RelayCommand DuplicateProfileCommand { get; }
        public RelayCommand RenameProfileCommand { get; }
        public RelayCommand DeleteProfileCommand { get; }
        public RelayCommand ImportProfileCommand { get; }
        public RelayCommand ExportProfileCommand { get; }

        public ObservableCollection<MappingRowViewModel> Mappings { get; } = new ObservableCollection<MappingRowViewModel>();
        /// <summary>Categories checklist of the selected mapping.</summary>
        public ObservableCollection<Selectable<CategoryInfo>> MappingCategories { get; } = new ObservableCollection<Selectable<CategoryInfo>>();
        public ObservableCollection<Selectable<LinkInfo>> Links { get; } = new ObservableCollection<Selectable<LinkInfo>>();
        public ObservableCollection<PreviewRow> VisibleRows { get; } = new ObservableCollection<PreviewRow>();
        public ObservableCollection<TagCategoryRow> TagRows { get; } = new ObservableCollection<TagCategoryRow>();
        public ObservableCollection<Selectable<CategoryInfo>> ScheduleCategories { get; } = new ObservableCollection<Selectable<CategoryInfo>>();
        public ObservableCollection<string> ScheduleFields { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> GroupFields { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> Profiles { get; } = new ObservableCollection<string>();
        public List<PreviewRow> AllRows => _rows;
        public RoomZoneContext Context => _ctx;
        public RoomZoneProfile Profile => Current();

        public List<string> SourceChoices
        {
            get
            {
                var l = new List<string> { SourceNames.Number, SourceNames.Name, SourceNames.Level, SourceNames.ZoneName, SourceNames.LinkName };
                var src = Settings.Source == SpatialSource.Rooms ? _ctx.RoomParameters : Settings.Source == SpatialSource.Spaces ? _ctx.SpaceParameters : _ctx.RoomParameters.Union(_ctx.SpaceParameters, StringComparer.OrdinalIgnoreCase);
                l.AddRange(src.Where(x => !l.Contains(x, StringComparer.OrdinalIgnoreCase)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                return l;
            }
        }

        /// <summary>Destination candidates: instance parameters of the selected mapping's categories (all when none chosen).</summary>
        public List<string> DestinationChoices
        {
            get
            {
                var cats = SelectedMapping?.Rule.Categories ?? new List<string>();
                return _ctx.TargetParameters.Where(p => cats.Count == 0 || cats.Any(c => p.Categories.Contains(c, StringComparer.OrdinalIgnoreCase)))
                    .Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public List<string> FieldChoices
        {
            get
            {
                var l = new List<string> { "Family and Type", "Family", "Type", "Level", "Mark", "Comments", ScheduleSettings.CountField };
                foreach (var m in _profile.Mappings) if (m.Destination.Length > 0 && !l.Contains(m.Destination, StringComparer.OrdinalIgnoreCase)) l.Insert(0, m.Destination);
                return l;
            }
        }

        public List<string> PhaseChoices => new[] { "" }.Concat(_ctx.Phases).ToList();
        public List<string> TagTypeChoices => new[] { "" }.Concat(_ctx.TagTypes.Select(t => t.Name)).ToList();
        public List<string> FilterChoices => new[] { "All", "Changes", "Problems" }.Concat(Enum.GetValues(typeof(PreviewStatus)).Cast<PreviewStatus>().Select(PreviewRow.Text)).ToList();
        public List<string> PolicyChoices => new List<string> { "Fill empty only", "Overwrite" };

        // ------------------------------------------------------------------ settings (bound)

        public MatchSettings Settings => _profile.Settings;
        public int SourceIndex { get => (int)Settings.Source; set { Settings.Source = (SpatialSource)value; Changed(); OnPropertyChanged(nameof(SourceChoices)); } }
        public int ScopeIndex { get => (int)Settings.Scope; set { Settings.Scope = (TargetScope)value; Changed(); } }
        public bool SearchHost { get => Settings.SearchHost; set { Settings.SearchHost = value; Changed(); } }
        public string Phase { get => Settings.Phase; set { Settings.Phase = value ?? ""; Changed(); } }
        public double ToleranceMm { get => Settings.ToleranceMm; set { Settings.ToleranceMm = Math.Max(0, value); Changed(); } }
        public double VerticalOffsetMm { get => Settings.VerticalOffsetMm; set { Settings.VerticalOffsetMm = Math.Max(0, value); Changed(); } }
        public bool SameLevelOnly { get => Settings.SameLevelOnly; set { Settings.SameLevelOnly = value; Changed(); } }
        public int UnmatchedIndex { get => (int)Settings.Unmatched; set { Settings.Unmatched = (UnmatchedPolicy)value; Changed(); } }
        public string FallbackValue { get => Settings.FallbackValue; set { Settings.FallbackValue = value ?? ""; Changed(); } }

        public TagSettings Tags => _profile.Tags;
        public bool TagLeader { get => Tags.Leader; set { Tags.Leader = value; OnPropertyChanged(); } }
        public bool TagVertical { get => Tags.Orientation == TagOrientationKind.Vertical; set { Tags.Orientation = value ? TagOrientationKind.Vertical : TagOrientationKind.Horizontal; OnPropertyChanged(); } }
        public double TagOffsetXmm { get => Tags.OffsetXmm; set { Tags.OffsetXmm = value; OnPropertyChanged(); } }
        public double TagOffsetYmm { get => Tags.OffsetYmm; set { Tags.OffsetYmm = value; OnPropertyChanged(); } }
        public bool TagSkipTagged { get => Tags.SkipTagged; set { Tags.SkipTagged = value; OnPropertyChanged(); } }
        public bool TagOnlyWithValue { get => Tags.OnlyWithValue; set { Tags.OnlyWithValue = value; OnPropertyChanged(); } }

        public ScheduleSettings Schedule => _profile.Schedule;
        public string ScheduleName { get => Schedule.Name; set { Schedule.Name = value ?? ""; OnPropertyChanged(); } }
        public bool ScheduleItemize { get => Schedule.Itemize; set { Schedule.Itemize = value; OnPropertyChanged(); } }
        public bool ScheduleTotals { get => Schedule.GrandTotals; set { Schedule.GrandTotals = value; OnPropertyChanged(); } }
        public bool ScheduleUpdate { get => Schedule.UpdateExisting; set { Schedule.UpdateExisting = value; OnPropertyChanged(); } }

        public MappingRowViewModel SelectedMapping
        {
            get => _selectedMapping;
            set { if (Set(ref _selectedMapping, value)) { BuildMappingCategories(); OnPropertyChanged(nameof(DestinationChoices)); RemoveMappingCommand.Refresh(); CreateParameterCommand.Refresh(); } }
        }

        public PreviewRow SelectedRow
        {
            get => _selectedRow;
            set { if (Set(ref _selectedRow, value)) { OnPropertyChanged(nameof(Candidates)); OnPropertyChanged(nameof(HasCandidates)); ShowInRevitCommand.Refresh(); ChooseCandidateCommand.Refresh(); } }
        }

        /// <summary>Rooms/spaces of the selected ambiguous row, to choose from.</summary>
        public List<SpatialHit> Candidates => SelectedRow == null ? new List<SpatialHit>() : SelectedRow.Target.Hits.GroupBy(h => h.Key).Select(g => g.First()).ToList();

        public bool HasCandidates => Candidates.Count > 1;

        public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "All")) ApplyFilter(); } }
        public string Status { get => _status; private set => Set(ref _status, value); }
        public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
        public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) RefreshCommands(); } }
        public string ProfileName { get => _profileName; private set => Set(ref _profileName, value); }
        public string SelectedProfile { get => _selectedProfile; set { if (Set(ref _selectedProfile, value)) RefreshCommands(); } }
        public string Summary => _stale ? (_rows.Count > 0 ? "Settings changed: press Preview again." : "Press Preview to read the model.")
            : _rows.Count(r => r.Writes) + " value(s) to write · " + _rows.Count(r => r.Status == PreviewStatus.Unchanged) + " unchanged · " + _rows.Count(r => r.Status == PreviewStatus.KeptNotEmpty) + " kept · " +
              _rows.Count(r => r.Status == PreviewStatus.Unmatched) + " without room/space · " + _rows.Count(r => r.Status == PreviewStatus.Ambiguous) + " ambiguous · " +
              _rows.Count(r => r.Status == PreviewStatus.MissingParameter || r.Status == PreviewStatus.Locked || r.Status == PreviewStatus.NoSourceValue) + " problem(s)";
        public string ScopeText => "Selection (" + _ctx.SelectedCount + ") / Active view (" + _ctx.ActiveViewName + ") / Entire project";
        public string TagViewText => _ctx.ActiveViewCanTag ? "Tags are placed in the active view: " + _ctx.ActiveViewName : "The active view (" + _ctx.ActiveViewName + ") cannot hold tags: open a plan, section or elevation.";

        // ------------------------------------------------------------------ init / context

        public async Task InitializeAsync() => await RefreshContextAsync();

        private async Task RefreshContextAsync()
        {
            IsBusy = true; BusyText = "Reading categories, parameters, rooms, spaces, links and tag types";
            try { _ctx = await _gw.ReadContext(); }
            finally { IsBusy = false; BusyText = ""; }
            Links.Clear();
            foreach (var l in _ctx.Links)
            {
                var s = new Selectable<LinkInfo>(l) { IsChecked = Settings.Links.Contains(l.Name, StringComparer.OrdinalIgnoreCase) };
                s.CheckedChanged += (o, e) => { Settings.Links = Links.Where(x => x.IsChecked).Select(x => x.Item.Name).ToList(); Changed(); };
                Links.Add(s);
            }
            var missingLinks = Settings.Links.Where(n => !_ctx.Links.Any(l => string.Equals(l.Name, n, StringComparison.OrdinalIgnoreCase))).ToList();
            BuildMappingCategories(); BuildTagRows(); BuildScheduleCategories();
            foreach (var n in new[] { nameof(Context), nameof(SourceChoices), nameof(DestinationChoices), nameof(PhaseChoices), nameof(TagTypeChoices), nameof(FieldChoices), nameof(ScopeText), nameof(TagViewText) }) OnPropertyChanged(n);
            foreach (var m in Mappings) m.CategoriesChanged();
            Status = _ctx.Categories.Count + " categories, " + _ctx.Links.Count + " link(s), " + _ctx.Phases.Count + " phase(s)." + (missingLinks.Count > 0 ? " Links of the profile not in this model: " + string.Join(", ", missingLinks) + "." : "");
            RefreshCommands();
        }

        private string CategoryName(string key) => _ctx.Categories.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))?.Name ?? key;

        // ------------------------------------------------------------------ mappings

        private void LoadProfile(RoomZoneProfile p)
        {
            _profile = p.Normalized();
            Mappings.Clear();
            foreach (var m in _profile.Mappings) Mappings.Add(Wrap(m));
            SelectedMapping = Mappings.FirstOrDefault();
            foreach (var l in Links) l.SetCheckedSilently(Settings.Links.Contains(l.Item.Name, StringComparer.OrdinalIgnoreCase));
            ScheduleFields.Clear(); foreach (var f in _profile.Schedule.Fields) ScheduleFields.Add(f);
            GroupFields.Clear(); foreach (var f in _profile.Schedule.GroupBy) GroupFields.Add(f);
            BuildTagRows(); BuildScheduleCategories();
            foreach (var n in new[] { nameof(SourceIndex), nameof(ScopeIndex), nameof(SearchHost), nameof(Phase), nameof(ToleranceMm), nameof(VerticalOffsetMm), nameof(SameLevelOnly), nameof(UnmatchedIndex), nameof(FallbackValue),
                nameof(TagLeader), nameof(TagVertical), nameof(TagOffsetXmm), nameof(TagOffsetYmm), nameof(TagSkipTagged), nameof(TagOnlyWithValue), nameof(ScheduleName), nameof(ScheduleItemize), nameof(ScheduleTotals), nameof(ScheduleUpdate), nameof(SourceChoices), nameof(FieldChoices) })
                OnPropertyChanged(n);
            Changed();
        }

        private MappingRowViewModel Wrap(MappingRule m)
        {
            var vm = new MappingRowViewModel(m, CategoryName);
            vm.Changed += (s, e) => { Changed(); OnPropertyChanged(nameof(FieldChoices)); };
            return vm;
        }

        private void AddMapping()
        {
            var rule = new MappingRule { Source = SourceNames.Number };
            if (SelectedMapping != null) rule.Categories.AddRange(SelectedMapping.Rule.Categories);
            _profile.Mappings.Add(rule);
            var vm = Wrap(rule);
            Mappings.Add(vm);
            SelectedMapping = vm;
            Changed();
        }

        private void RemoveMapping()
        {
            var m = SelectedMapping;
            _profile.Mappings.Remove(m.Rule);
            Mappings.Remove(m);
            SelectedMapping = Mappings.FirstOrDefault();
            Changed();
        }

        private void BuildMappingCategories()
        {
            MappingCategories.Clear();
            var m = SelectedMapping;
            if (m == null) return;
            var known = _ctx.Categories.ToList();
            foreach (var k in m.Rule.Categories.Where(k => !known.Any(c => string.Equals(c.Key, k, StringComparison.OrdinalIgnoreCase))))
                known.Add(new CategoryInfo { Key = k, Name = k + " (not in this model)" });
            foreach (var c in known)
            {
                var s = new Selectable<CategoryInfo>(c) { IsChecked = m.Rule.Categories.Contains(c.Key, StringComparer.OrdinalIgnoreCase) };
                s.CheckedChanged += (o, e) =>
                {
                    if (s.IsChecked) { if (!m.Rule.Categories.Contains(c.Key, StringComparer.OrdinalIgnoreCase)) m.Rule.Categories.Add(c.Key); }
                    else m.Rule.Categories.RemoveAll(x => string.Equals(x, c.Key, StringComparison.OrdinalIgnoreCase));
                    m.CategoriesChanged();
                    OnPropertyChanged(nameof(DestinationChoices));
                    BuildTagRows();
                };
                MappingCategories.Add(s);
            }
        }

        /// <summary>Any setting or mapping changed: the preview no longer matches.</summary>
        private void Changed()
        {
            _stale = true;
            OnPropertyChanged(nameof(Summary));
            ApplyCommand?.Refresh();
        }

        // ------------------------------------------------------------------ preview / apply

        private async Task PreviewAsync()
        {
            var problems = RoomZonePlanner.Validate(Current());
            if (problems.Count > 0) { _dlg.Error("Preview", string.Join(Environment.NewLine, problems)); return; }
            var p = Current();
            var maps = p.Mappings.Where(m => m.Enabled).ToList();
            var cats = maps.SelectMany(m => m.Categories).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var dests = maps.Select(m => m.Destination.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var sources = maps.Where(m => m.Kind == SourceKind.RoomOrSpaceParameter).Select(m => m.Source).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            IsBusy = true; BusyText = "Finding the room/space of every element (" + p.Settings.Scope + ")";
            try { _collected = await _gw.Collect(p.Settings, cats, dests, sources); }
            finally { IsBusy = false; BusyText = ""; }
            _chosen.Clear();
            Replan();
            Status = _collected.Targets.Count + " element(s) read." + (_collected.Warnings.Count > 0 ? " " + string.Join(" ", _collected.Warnings.Take(4)) : "");
        }

        private void Replan()
        {
            _rows = RoomZonePlanner.Plan(Current(), _collected ?? new CollectResult(), _chosen);
            _stale = false;
            ApplyFilter();
            OnPropertyChanged(nameof(Summary)); OnPropertyChanged(nameof(AllRows));
            RefreshCommands();
        }

        private void ApplyFilter()
        {
            VisibleRows.Clear();
            foreach (var r in _rows.Where(Matches)) VisibleRows.Add(r);
            SelectInRevitCommand?.Refresh();
        }

        private bool Matches(PreviewRow r)
        {
            switch (_filter)
            {
                case "All": return true;
                case "Changes": return r.Writes;
                case "Problems": return r.Status == PreviewStatus.Ambiguous || r.Status == PreviewStatus.MissingParameter || r.Status == PreviewStatus.Locked || r.Status == PreviewStatus.NoSourceValue || r.Status == PreviewStatus.Unmatched;
                default: return r.StatusText == _filter;
            }
        }

        /// <summary>Resolves an ambiguous element: the chosen room/space is used for all of its mappings.</summary>
        private void Choose(SpatialHit hit)
        {
            if (SelectedRow == null || hit == null) return;
            string uid = SelectedRow.Target.Uid;
            _chosen[uid] = hit.Key;
            Replan();
            SelectedRow = _rows.FirstOrDefault(r => r.Target.Uid == uid);
            Status = "Element " + SelectedRow?.Id + " uses " + hit.Label + ".";
        }

        private async Task ApplyAsync()
        {
            var writes = RoomZonePlanner.Writes(_rows);
            int amb = _rows.Count(r => r.Status == PreviewStatus.Ambiguous);
            if (!_dlg.Confirm("Apply", writes.Count + " value(s) on " + writes.Select(w => w.Uid).Distinct().Count() + " element(s) will be written in one Undo step." +
                                       (amb > 0 ? "\n\n" + amb + " ambiguous value(s) are not written: choose their room/space in the preview first if you want them." : ""))) return;
            WriteResult res;
            IsBusy = true; BusyText = "Writing " + writes.Count + " value(s)";
            try { res = await _gw.Apply(writes); }
            finally { IsBusy = false; BusyText = ""; }
            _dlg.Info("Room & Zone Data", res.Written + " value(s) written, " + res.Skipped + " skipped." + (res.Messages.Count > 0 ? Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, res.Messages.Take(30)) : ""));
            await PreviewAsync();   // the preview always shows the model as it is now
            Status = res.Written + " value(s) written, " + res.Skipped + " skipped. Preview refreshed.";
        }

        private async Task CreateParameterAsync()
        {
            var m = SelectedMapping;
            if (m.Rule.Categories.Count == 0) { _dlg.Error("Create shared parameter", "Choose the target categories of this mapping first: the parameter is bound to them."); return; }
            string suggested = m.Destination.Length > 0 ? m.Destination : (m.IsZone ? "CFX_Zone" : "CFX_Room " + m.Source);
            string name = _dlg.Prompt("Create shared parameter", "Name of the text instance parameter (bound to: " + m.CategoriesText + ")", suggested);
            if (string.IsNullOrWhiteSpace(name)) return;
            SharedParameterResult res;
            IsBusy = true; BusyText = "Creating the shared parameter";
            try { res = await _gw.CreateSharedParameter(new SharedParameterRequest { Name = name.Trim(), Categories = m.Rule.Categories.ToList() }); }
            finally { IsBusy = false; BusyText = ""; }
            string text = string.Join(Environment.NewLine, res.Messages);
            if (!res.Ok) { _dlg.Error("Create shared parameter", text); return; }
            m.Rule.Destination = name.Trim();
            m.Rule.DestinationGuid = res.Guid;
            m.DestinationChanged();
            _dlg.Info("Create shared parameter", text + Environment.NewLine + Environment.NewLine + "GUID " + res.Guid + Environment.NewLine + "Shared parameter file: " + res.File +
                                                  Environment.NewLine + "Tag families must use this same shared parameter (same GUID) to show the value.");
            await RefreshContextAsync();
        }

        // ------------------------------------------------------------------ tags

        private void BuildTagRows()
        {
            var previous = TagRows.ToDictionary(t => t.Category, t => t.TagType, StringComparer.OrdinalIgnoreCase);
            foreach (var t in _profile.Tags.Categories) if (!previous.ContainsKey(t.Category)) previous[t.Category] = t.TagType;
            TagRows.Clear();
            foreach (var key in _profile.Mappings.SelectMany(m => m.Categories).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var row = new TagCategoryRow { Category = key, CategoryName = CategoryName(key), TagType = previous.TryGetValue(key, out string t) ? t : "" };
                row.PropertyChanged += (s, e) => PlaceTagsCommand?.Refresh();
                TagRows.Add(row);
            }
            PlaceTagsCommand?.Refresh();
        }

        private async Task LoadTagFamilyAsync()
        {
            string path = _dlg.PickOpen("Load a tag family", "Revit family (*.rfa)|*.rfa");
            if (path == null) return;
            string name;
            IsBusy = true; BusyText = "Loading " + Path.GetFileName(path);
            try { name = await _gw.LoadFamily(path); }
            finally { IsBusy = false; BusyText = ""; }
            await RefreshContextAsync();
            Status = "Loaded '" + name + "'. Choose its type for the category to tag.";
        }

        private async Task PlaceTagsAsync()
        {
            SyncTags();
            var req = new TagRequest { Settings = _profile.Tags.Clone(), Parameters = _profile.Mappings.Where(m => m.Enabled).Select(m => m.Destination).Distinct().ToList() };
            TagResult res;
            IsBusy = true; BusyText = "Placing tags in " + _ctx.ActiveViewName;
            try { res = await _gw.PlaceTags(req); }
            finally { IsBusy = false; BusyText = ""; }
            string msg = res.Created + " tag(s) placed, " + res.SkippedTagged + " already tagged, " + res.Failed + " failed." +
                         (res.EmptyText > 0 ? " " + res.EmptyText + " tag(s) show no text: the tag family's label probably does not use the shared parameter (same GUID) written by the mapping." : "");
            _dlg.Info("Tags", msg + (res.Messages.Count > 0 ? Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, res.Messages.Take(20)) : ""));
            Status = msg;
        }

        private void SyncTags() => _profile.Tags.Categories = TagRows.Where(t => !string.IsNullOrWhiteSpace(t.TagType)).Select(t => new TagCategorySetting { Category = t.Category, TagType = t.TagType }).ToList();

        // ------------------------------------------------------------------ schedules

        private void BuildScheduleCategories()
        {
            ScheduleCategories.Clear();
            var keys = _profile.Mappings.SelectMany(m => m.Categories).Concat(_profile.Schedule.Categories).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var c in _ctx.Categories.Where(c => keys.Contains(c.Key, StringComparer.OrdinalIgnoreCase)).Concat(_ctx.Categories.Where(c => !keys.Contains(c.Key, StringComparer.OrdinalIgnoreCase))))
            {
                var s = new Selectable<CategoryInfo>(c) { IsChecked = _profile.Schedule.Categories.Contains(c.Key, StringComparer.OrdinalIgnoreCase) };
                s.CheckedChanged += (o, e) => { _profile.Schedule.Categories = ScheduleCategories.Where(x => x.IsChecked).Select(x => x.Item.Key).ToList(); CreateScheduleCommand?.Refresh(); };
                ScheduleCategories.Add(s);
            }
            CreateScheduleCommand?.Refresh();
        }

        private void Move(string f, int d)
        {
            int i = ScheduleFields.IndexOf(f), j = i + d;
            if (i < 0 || j < 0 || j >= ScheduleFields.Count) return;
            ScheduleFields.Move(i, j);
        }

        private void SyncSchedule()
        {
            _profile.Schedule.Fields = ScheduleFields.ToList();
            _profile.Schedule.GroupBy = GroupFields.ToList();
            _profile.Schedule.Categories = ScheduleCategories.Where(x => x.IsChecked).Select(x => x.Item.Key).ToList();
        }

        private async Task CreateScheduleAsync()
        {
            SyncSchedule();
            var s = _profile.Schedule.Clone();
            if (string.IsNullOrWhiteSpace(s.Name)) { _dlg.Error("Schedule", "Give the schedule a name."); return; }
            bool exists = _ctx.Schedules.Contains(s.Name, StringComparer.OrdinalIgnoreCase);
            if (exists && !s.UpdateExisting) { _dlg.Error("Schedule", "A schedule named '" + s.Name + "' exists. Tick 'Update it when it exists' or choose another name."); return; }
            if (exists && !_dlg.Confirm("Schedule", "Update the existing schedule '" + s.Name + "'? Its fields, grouping and sorting are replaced; its formatting and filters are kept.")) return;
            ScheduleResult res;
            IsBusy = true; BusyText = (exists ? "Updating" : "Creating") + " the schedule";
            try { res = await _gw.CreateSchedule(s); }
            finally { IsBusy = false; BusyText = ""; }
            string text = string.Join(Environment.NewLine, res.Messages);
            if (!res.Ok) { _dlg.Error("Schedule", text); return; }
            _dlg.Info("Schedule", (res.Created ? "Schedule created: " : "Schedule updated: ") + s.Name + (text.Length > 0 ? Environment.NewLine + Environment.NewLine + text : ""));
            await RefreshContextAsync();
            Status = (res.Created ? "Created " : "Updated ") + "'" + s.Name + "'.";
        }

        // ------------------------------------------------------------------ profiles

        private RoomZoneProfile Current()
        {
            SyncTags();
            SyncSchedule();
            _profile.Mappings = Mappings.Select(m => m.Rule).ToList();
            return _profile;
        }

        public void RefreshProfiles()
        {
            Profiles.Clear();
            foreach (var n in _store.Names(new List<string>())) Profiles.Add(n);
        }

        private void LoadSelected()
        {
            try
            {
                LoadProfile(_store.Load(SelectedProfile));
                ProfileName = SelectedProfile;
                BuildMappingCategories();
                foreach (var m in Mappings) m.CategoriesChanged();
                Status = "Profile '" + SelectedProfile + "' loaded. Press Preview.";
            }
            catch (Exception ex) { _dlg.Error("Load profile", ex.Message); }
        }

        private void SaveProfile(bool asNew)
        {
            string name = ProfileName;
            if (asNew || name.Length == 0)
            {
                name = _dlg.Prompt("Save profile", "Profile name", name.Length > 0 ? _store.FreeName(name) : "Room & Zone Data");
                if (string.IsNullOrWhiteSpace(name)) return;
                name = name.Trim();
                if (_store.Exists(name) && !_dlg.Confirm("Save profile", "Replace the profile '" + name + "'?")) return;
            }
            var p = Current().Clone();
            p.Name = name;
            try { _store.Save(p, true); }
            catch (Exception ex) { _dlg.Error("Save profile", ex.Message); return; }
            ProfileName = name;
            RefreshProfiles();
            SelectedProfile = name;
            Status = "Profile '" + name + "' saved in " + _store.Folder + ".";
        }

        private void ProfileOp(string verb, Action<string> op)
        {
            string n = _dlg.Prompt(verb + " profile", "New name", verb == "Rename" ? SelectedProfile : _store.FreeName(SelectedProfile + " copy"));
            if (string.IsNullOrWhiteSpace(n)) return;
            try { op(n.Trim()); RefreshProfiles(); SelectedProfile = n.Trim(); Status = verb + "d: '" + n.Trim() + "'."; }
            catch (Exception ex) { _dlg.Error(verb + " profile", ex.Message); }
        }

        private void DeleteProfile()
        {
            if (!_dlg.Confirm("Delete profile", "Delete the profile '" + SelectedProfile + "'?")) return;
            _store.Delete(SelectedProfile);
            if (ProfileName == SelectedProfile) ProfileName = "";
            RefreshProfiles();
        }

        private void ImportProfile()
        {
            string f = _dlg.PickOpen("Import a Room & Zone Data profile", "CausaFixIt profile (*.json)|*.json");
            if (f == null) return;
            try
            {
                var p = _store.ReadFile(f).Normalized();
                if (_store.Exists(p.Name)) p.Name = _store.FreeName(p.Name);
                _store.Save(p, false);
                RefreshProfiles();
                SelectedProfile = p.Name;
                LoadSelected();
            }
            catch (Exception ex) { _dlg.Error("Import profile", ex.Message); }
        }

        private void ExportProfile()
        {
            var p = Current().Clone();
            if (string.IsNullOrWhiteSpace(p.Name)) p.Name = ProfileName.Length > 0 ? ProfileName : "Room & Zone Data";
            p.ModifiedUtc = DateTime.UtcNow;
            string f = _dlg.PickSave("Export profile", "CausaFixIt profile (*.json)|*.json", ToolProfileStore<RoomZoneProfile>.SafeFileName(p.Name) + ".json");
            if (f == null) return;
            _store.Export(p, f);
            Status = "Exported to " + f + ".";
        }

        // ------------------------------------------------------------------ misc

        private void RefreshCommands()
        {
            foreach (var c in new object[] { RefreshCommand, AddMappingCommand, RemoveMappingCommand, PreviewCommand, ApplyCommand, SelectInRevitCommand, ShowInRevitCommand, ChooseCandidateCommand, CreateParameterCommand, LoadTagFamilyCommand, PlaceTagsCommand, CreateScheduleCommand, NewProfileCommand, LoadProfileCommand, SaveProfileCommand, SaveProfileAsCommand, DuplicateProfileCommand, RenameProfileCommand, DeleteProfileCommand, ImportProfileCommand, ExportProfileCommand })
            {
                if (c is RelayCommand r) r.Refresh(); else if (c is AsyncCommand a) a.Refresh();
            }
        }

        public void ReportError(Exception ex)
        {
            Status = "Error: " + ex.Message;
            _dlg.Error("Room & Zone Data", ex.Message);
        }
    }
}
