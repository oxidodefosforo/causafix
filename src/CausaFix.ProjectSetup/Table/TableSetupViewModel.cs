using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Core.Mvvm;
using CausaFix.Core.Profiles;
using CausaFix.Core.Xlsx;
using CausaFix.ProjectSetup.Model;

namespace CausaFix.ProjectSetup.Table
{
    public sealed class TableRowResult
    {
        public int Number { get; set; }
        public bool Done { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<string> ElementUids { get; } = new List<string>();
    }

    public sealed class TableApplyResult
    {
        public bool Committed { get; set; }
        public List<TableRowResult> Rows { get; } = new List<TableRowResult>();
        public List<string> Messages { get; } = new List<string>();
    }

    /// <summary>Revit side of the table setup (CausaFix.Revit/ProjectSetup/TableSetupService).</summary>
    public interface ITableSetupGateway
    {
        Task<SetupCatalog> ReadCatalog();
        /// <summary>Executes the reviewed plan (rows without errors). One Undo step; rows that fail are rolled back individually.</summary>
        Task<TableApplyResult> Apply(TablePlan plan, SetupTable table);
        Task Show(string uniqueId);
    }

    public interface ITableDialogs
    {
        bool Confirm(string title, string message);
        void Info(string title, string message);
        void Error(string title, string message);
        string Prompt(string title, string label, string defaultValue);
        string PickOpen(string title, string filter);
        string PickSave(string title, string filter, string suggestedName);
        /// <summary>Returns the chosen option's index, or -1 when cancelled.</summary>
        int Choose(string title, string message, params string[] options);
    }

    public enum SetupSource { Excel = 0, Profile }

    /// <summary>A row of the review grid.</summary>
    public sealed class PlanRowItem
    {
        public RowPlan Plan { get; set; }
        public int Number => Plan.Number;
        public string ViewName => Plan.Row.ViewName;
        public string Sheet => (Plan.Row.SheetNumber + " " + Plan.Row.SheetName).Trim();
        public string Status => Plan.Status.ToString();
        public string StatusIcon => Plan.Status == RowStatus.Error ? "✖ Error" : Plan.Status == RowStatus.Create ? "＋ Create" : Plan.Status == RowStatus.Update ? "✎ Update" : Plan.Status == RowStatus.Skip ? "– Skip" : "= Reuse";
        public string Details => Plan.Summary;
    }

    /// <summary>A missing or ambiguous resource with the project resource chosen to replace it.</summary>
    public sealed class RemapItem : ObservableObject
    {
        private string _to;
        public MissingResource Missing { get; set; }
        public List<string> Choices { get; set; } = new List<string>();
        public string Label => Missing.Describe;
        public string To { get => _to; set => Set(ref _to, value); }
    }

    /// <summary>
    /// "Project Setup › From Excel…" and "From Profile…": both edit the same table (defaults + rows), validate it against
    /// the document, show the per-row plan (Create / Update / Reuse / Skip / Error) with remapping of missing resources,
    /// and apply it through the same service.
    /// </summary>
    public sealed class TableSetupViewModel : ObservableObject
    {
        private readonly ITableSetupGateway _gw;
        private readonly ITableDialogs _dlg;
        private readonly ToolProfileStore<SetupTable> _store;
        private readonly Action _openRuleBuilder;
        private SetupCatalog _cat = new SetupCatalog();
        private SetupTable _table = new SetupTable();
        private TablePlan _plan;
        private string _status = "", _workbookPath = "", _profileName = "", _busyText = "";
        private bool _busy, _dirty, _showOptional;

        public TableSetupViewModel(ITableSetupGateway gateway, ITableDialogs dialogs, string profileFolder, SetupSource source, Action openRuleBuilder = null)
        {
            _gw = gateway; _dlg = dialogs; Source = source; _openRuleBuilder = openRuleBuilder;
            _store = new ToolProfileStore<SetupTable>(profileFolder, SetupTable.ProfileKind, SetupTable.CurrentFormat);
            Action<Exception> err = ReportError;
            Func<bool> idle = () => !IsBusy;
            DownloadTemplateCommand = new RelayCommand(() => SaveWorkbook(false), idle);
            ExportListsCommand = new RelayCommand(() => SaveWorkbook(true), idle);
            BrowseCommand = new RelayCommand(Browse, idle);
            ReloadWorkbookCommand = new RelayCommand(() => LoadWorkbook(_workbookPath), () => !IsBusy && File.Exists(_workbookPath));
            ValidateCommand = new AsyncCommand(ValidateAsync, idle, err);
            ApplyCommand = new AsyncCommand(ApplyAsync, () => !IsBusy && _plan != null && _plan.CanApply && !_dirty, err);
            AddRowCommand = new RelayCommand(() => { Rows.Add(new SetupRow()); Touch(); }, idle);
            RemoveRowCommand = new RelayCommand(o => { if (o is SetupRow r) { Rows.Remove(r); Touch(); } }, o => !IsBusy && o is SetupRow);
            ApplyRemapsCommand = new AsyncCommand(ApplyRemapsAsync, () => !IsBusy && Remaps.Any(r => !string.IsNullOrWhiteSpace(r.To)), err);
            NewProfileCommand = new RelayCommand(NewProfile, idle);
            LoadProfileCommand = new RelayCommand(LoadSelectedProfile, () => !IsBusy && !string.IsNullOrEmpty(SelectedProfile));
            SaveProfileCommand = new RelayCommand(() => SaveProfile(false), idle);
            SaveProfileAsCommand = new RelayCommand(() => SaveProfile(true), idle);
            DuplicateProfileCommand = new RelayCommand(DuplicateProfile, () => !IsBusy && !string.IsNullOrEmpty(SelectedProfile));
            RenameProfileCommand = new RelayCommand(RenameProfile, () => !IsBusy && !string.IsNullOrEmpty(SelectedProfile));
            DeleteProfileCommand = new RelayCommand(DeleteProfile, () => !IsBusy && !string.IsNullOrEmpty(SelectedProfile));
            ImportProfileCommand = new RelayCommand(ImportProfile, idle);
            ExportProfileCommand = new RelayCommand(ExportProfile, idle);
            OpenRuleBuilderCommand = new RelayCommand(() => _openRuleBuilder?.Invoke(), () => _openRuleBuilder != null);
            ShowInRevitCommand = new AsyncCommand(async () => { var p = SelectedPlanRow?.Plan; string uid = p?.ExistingViewUid.Length > 0 ? p.ExistingViewUid : p?.ExistingSheetUid; if (!string.IsNullOrEmpty(uid)) await _gw.Show(uid); }, () => SelectedPlanRow != null, err);
            Rows.CollectionChanged += (s, e) => Touch();
            RefreshProfiles();
        }

        public SetupSource Source { get; }
        public bool IsExcel => Source == SetupSource.Excel;
        public bool IsProfile => Source == SetupSource.Profile;
        public string Title => IsExcel ? "Project Setup — From Excel" : "Project Setup — From Profile";

        public RelayCommand DownloadTemplateCommand { get; }
        public RelayCommand ExportListsCommand { get; }
        public RelayCommand BrowseCommand { get; }
        public RelayCommand ReloadWorkbookCommand { get; }
        public AsyncCommand ValidateCommand { get; }
        public AsyncCommand ApplyCommand { get; }
        public RelayCommand AddRowCommand { get; }
        public RelayCommand RemoveRowCommand { get; }
        public AsyncCommand ApplyRemapsCommand { get; }
        public RelayCommand NewProfileCommand { get; }
        public RelayCommand LoadProfileCommand { get; }
        public RelayCommand SaveProfileCommand { get; }
        public RelayCommand SaveProfileAsCommand { get; }
        public RelayCommand DuplicateProfileCommand { get; }
        public RelayCommand RenameProfileCommand { get; }
        public RelayCommand DeleteProfileCommand { get; }
        public RelayCommand ImportProfileCommand { get; }
        public RelayCommand ExportProfileCommand { get; }
        public RelayCommand OpenRuleBuilderCommand { get; }
        public AsyncCommand ShowInRevitCommand { get; }

        public ObservableCollection<SetupRow> Rows { get; } = new ObservableCollection<SetupRow>();
        public ObservableCollection<PlanRowItem> PlanRows { get; } = new ObservableCollection<PlanRowItem>();
        public ObservableCollection<RemapItem> Remaps { get; } = new ObservableCollection<RemapItem>();
        public ObservableCollection<string> Profiles { get; } = new ObservableCollection<string>();
        public List<string> ProfileErrors { get; } = new List<string>();
        private PlanRowItem _selectedPlanRow;
        public PlanRowItem SelectedPlanRow { get => _selectedPlanRow; set { if (Set(ref _selectedPlanRow, value)) ShowInRevitCommand.Refresh(); } }

        private string _selectedProfile;
        public string SelectedProfile { get => _selectedProfile; set { if (Set(ref _selectedProfile, value)) RefreshCommands(); } }

        public SetupDefaults Defaults => _table.Defaults;
        public string DefaultViewType { get => _table.Defaults.ViewType; set { _table.Defaults.ViewType = value ?? ""; Touch(); OnPropertyChanged(); } }
        public string DefaultLevel { get => _table.Defaults.Level; set { _table.Defaults.Level = value ?? ""; Touch(); OnPropertyChanged(); } }
        public string DefaultTitleBlock { get => _table.Defaults.TitleBlock; set { _table.Defaults.TitleBlock = value ?? ""; Touch(); OnPropertyChanged(); } }
        public string DefaultCreationMode { get => _table.Defaults.CreationMode; set { _table.Defaults.CreationMode = value ?? "Auto"; Touch(); OnPropertyChanged(); } }
        public string DefaultViewportType { get => _table.Defaults.ViewportType; set { _table.Defaults.ViewportType = value ?? ""; Touch(); OnPropertyChanged(); } }
        public List<string> CreationModeChoices => CreationModes.All.ToList();
        public ProjectLists Lists { get; private set; } = new ProjectLists();

        public bool ShowOptional { get => _showOptional; set => Set(ref _showOptional, value); }
        public string WorkbookPath { get => _workbookPath; private set => Set(ref _workbookPath, value); }
        public string ProfileName { get => _profileName; private set { if (Set(ref _profileName, value)) OnPropertyChanged(nameof(EditingText)); } }
        public string EditingText => IsProfile ? (_profileName.Length > 0 ? "Profile: " + _profileName + (_dirty ? " (edited, not saved)" : "") : "New profile (not saved)") : (WorkbookPath.Length > 0 ? "Workbook: " + WorkbookPath : "No workbook loaded");
        public string Status { get => _status; private set => Set(ref _status, value); }
        public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
        public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) RefreshCommands(); } }
        public string PlanSummary => _plan == null ? "Not validated yet." : (_dirty ? "The table changed: validate again. " : "") + _plan.SummaryText;
        public string Warnings => _plan == null ? "" : string.Join(Environment.NewLine, _plan.Warnings);
        public SetupTable Table => _table;
        public TablePlan Plan => _plan;

        public async Task InitializeAsync()
        {
            IsBusy = true; BusyText = "Reading the project's levels, view types, templates, scope boxes and title blocks";
            try { _cat = await _gw.ReadCatalog(); Lists = ProjectLists.From(_cat); OnPropertyChanged(nameof(Lists)); }
            finally { IsBusy = false; BusyText = ""; }
            if (string.IsNullOrWhiteSpace(_table.Defaults.Level)) _table.Defaults.Level = Lists.Levels.FirstOrDefault() ?? "";
            if (string.IsNullOrWhiteSpace(_table.Defaults.TitleBlock)) _table.Defaults.TitleBlock = Lists.TitleBlocks.FirstOrDefault() ?? "";
            NotifyDefaults();
            Status = IsExcel ? "Download the template (or Export Project Lists), fill it in Excel, then Browse and Validate."
                             : "Choose a profile and Load it, or create one. Edit the rows here, Validate, then Apply.";
        }

        // ------------------------------------------------------------------ table editing

        private void Touch()
        {
            _dirty = true;
            OnPropertyChanged(nameof(PlanSummary)); OnPropertyChanged(nameof(EditingText));
            RefreshCommands();
        }

        private void LoadTable(SetupTable t)
        {
            _table = t.Clone().Normalized();
            Rows.Clear();
            foreach (var r in _table.Rows) Rows.Add(r);
            _plan = null; PlanRows.Clear(); Remaps.Clear();
            NotifyDefaults();
            _dirty = true;
            OnPropertyChanged(nameof(PlanSummary)); OnPropertyChanged(nameof(Warnings)); OnPropertyChanged(nameof(EditingText));
        }

        private void NotifyDefaults()
        {
            foreach (var n in new[] { nameof(DefaultViewType), nameof(DefaultLevel), nameof(DefaultTitleBlock), nameof(DefaultCreationMode), nameof(DefaultViewportType), nameof(Defaults) }) OnPropertyChanged(n);
        }

        private SetupTable Current()
        {
            _table.Rows = Rows.ToList();
            return _table;
        }

        // ------------------------------------------------------------------ Excel

        private void SaveWorkbook(bool withCurrentRows)
        {
            string path = _dlg.PickSave(withCurrentRows ? "Export Project Lists" : "Download Excel Template", "Excel workbook (*.xlsx)|*.xlsx", withCurrentRows ? "CausaFixIt Project Setup - " + _cat.DocumentTitle + ".xlsx" : "CausaFixIt Project Setup Template.xlsx");
            if (path == null) return;
            var wb = TableWorkbook.Template(Lists, withCurrentRows && Rows.Count > 0 ? Current() : null);
            TableWorkbook.Save(wb, path);
            Status = (withCurrentRows ? "Workbook with this project's lists" : "Template") + " saved: " + path + ". Its dropdowns list this project's templates, scope boxes, levels, view types and title blocks.";
        }

        private void Browse()
        {
            string path = _dlg.PickOpen("Open the Project Setup workbook", "Excel workbook (*.xlsx)|*.xlsx");
            if (path != null) LoadWorkbook(path);
        }

        public void LoadWorkbook(string path)
        {
            XWorkbook wb;
            try { wb = XlsxReader.Load(path); }
            catch (Exception ex) { _dlg.Error("Browse", "The workbook could not be read: " + ex.Message + (ex is IOException ? " (is it open in Excel?)" : "")); return; }
            var res = TableWorkbook.Read(wb);
            if (res.Errors.Count > 0) { _dlg.Error("Browse", string.Join(Environment.NewLine, res.Errors)); return; }
            var t = res.Table;
            t.Remaps = _table.Remaps;   // remaps made in this session stay
            LoadTable(t);
            WorkbookPath = path;
            Status = Rows.Count + " row(s) read from " + Path.GetFileName(path) + "." + (res.Warnings.Count > 0 ? " " + res.Warnings.Count + " warning(s): " + string.Join(" ", res.Warnings.Take(3)) : "") + " Press Validate.";
            RefreshCommands();
        }

        // ------------------------------------------------------------------ validate / remap / apply

        private async Task ValidateAsync()
        {
            IsBusy = true; BusyText = "Reading the project";
            try { _cat = await _gw.ReadCatalog(); Lists = ProjectLists.From(_cat); OnPropertyChanged(nameof(Lists)); }
            finally { IsBusy = false; BusyText = ""; }
            Validate();
        }

        public void Validate()
        {
            _plan = TablePlanner.Plan(Current(), _cat);
            _dirty = false;
            PlanRows.Clear();
            foreach (var r in _plan.Rows) PlanRows.Add(new PlanRowItem { Plan = r });
            Remaps.Clear();
            foreach (var m in _plan.Missing)
            {
                var item = new RemapItem { Missing = m, Choices = ChoicesFor(m.Kind), To = _table.Remaps.FirstOrDefault(x => x.Kind == m.Kind && string.Equals(x.From, m.Name, StringComparison.OrdinalIgnoreCase))?.To };
                item.PropertyChanged += (s, e) => ApplyRemapsCommand.Refresh();
                Remaps.Add(item);
            }
            Status = _plan.SummaryText + (Remaps.Count > 0 ? " " + Remaps.Count + " resource(s) to remap." : "");
            foreach (var n in new[] { nameof(PlanSummary), nameof(Warnings), nameof(EditingText), nameof(Plan) }) OnPropertyChanged(n);
            RefreshCommands();
        }

        private List<string> ChoicesFor(string kind)
        {
            switch (kind)
            {
                case ResourceKinds.Template: return Lists.Templates;
                case ResourceKinds.ScopeBox: return Lists.ScopeBoxes;
                case ResourceKinds.Level: return Lists.Levels;
                case ResourceKinds.ViewType: return Lists.ViewTypes;
                case ResourceKinds.TitleBlock: return Lists.TitleBlocks;
                case ResourceKinds.ViewportType: return Lists.ViewportTypes;
                case ResourceKinds.SourceView: return Lists.Views;
                default: return new List<string>();
            }
        }

        /// <summary>Stores the chosen replacements (they travel with a saved profile) and validates again.</summary>
        private async Task ApplyRemapsAsync()
        {
            foreach (var r in Remaps.Where(r => !string.IsNullOrWhiteSpace(r.To))) _table.SetRemap(r.Missing.Kind, r.Missing.Name, r.To);
            Touch();
            await ValidateAsync();
        }

        private async Task ApplyAsync()
        {
            if (_plan == null || _dirty) { Status = "Validate first."; return; }
            var errors = _plan.Rows.Where(r => r.Status == RowStatus.Error).ToList();
            int todo = _plan.Count(RowStatus.Create) + _plan.Count(RowStatus.Update);
            if (!_dlg.Confirm("Apply", todo + " row(s) will be applied in one Undo step." + (errors.Count > 0 ? "\n\n" + errors.Count + " row(s) with errors are SKIPPED (rows " + string.Join(", ", errors.Select(e => e.Number)) + ")." : "") + "\n\nRows that fail in Revit are rolled back individually and reported.")) return;
            TableApplyResult res;
            IsBusy = true; BusyText = "Applying " + todo + " row(s)";
            try { res = await _gw.Apply(_plan, Current()); }
            finally { IsBusy = false; BusyText = ""; }
            int ok = res.Rows.Count(r => r.Done), failed = res.Rows.Count(r => !r.Done);
            string msg = res.Committed ? ok + " row(s) applied" + (failed > 0 ? ", " + failed + " failed (rolled back)" : "") + "." : "Nothing was changed: " + string.Join(" ", res.Messages);
            var lines = res.Rows.OrderBy(r => r.Number).Select(r => "Row " + r.Number + ": " + (r.Done ? "done. " : "FAILED: ") + r.Message).Concat(res.Messages).ToList();
            _dlg.Info("Project Setup", msg + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, lines.Take(40)) + (lines.Count > 40 ? Environment.NewLine + "…" : ""));
            await ValidateAsync();
            Status = msg + " The table was validated again against the model.";
        }

        // ------------------------------------------------------------------ profiles

        public void RefreshProfiles()
        {
            ProfileErrors.Clear();
            var names = _store.Names(ProfileErrors);
            Profiles.Clear();
            foreach (var n in names) Profiles.Add(n);
        }

        private void NewProfile()
        {
            if (_dirty && Rows.Count > 0 && !_dlg.Confirm("New profile", "Discard the current table?")) return;
            var t = new SetupTable();
            t.Defaults.Level = Lists.Levels.FirstOrDefault() ?? ""; t.Defaults.TitleBlock = Lists.TitleBlocks.FirstOrDefault() ?? "";
            LoadTable(t);
            ProfileName = "";
            Status = "New profile: add rows, then Save profile.";
        }

        private void LoadSelectedProfile()
        {
            try
            {
                LoadTable(_store.Load(SelectedProfile));
                ProfileName = SelectedProfile;
                _dirty = true;
                Status = "Profile '" + SelectedProfile + "' loaded (" + Rows.Count + " rows). Press Validate: missing resources can be remapped for this project.";
            }
            catch (Exception ex) { _dlg.Error("Load profile", ex.Message); }
        }

        /// <summary>Saves the table (also the one read from Excel) as a profile; Save As asks for a new name.</summary>
        private void SaveProfile(bool asNew)
        {
            string name = ProfileName;
            if (asNew || name.Length == 0)
            {
                name = _dlg.Prompt("Save profile", "Profile name", name.Length > 0 ? _store.FreeName(name) : (IsExcel && WorkbookPath.Length > 0 ? Path.GetFileNameWithoutExtension(WorkbookPath) : "Project Setup"));
                if (string.IsNullOrWhiteSpace(name)) return;
                if (_store.Exists(name))
                {
                    int c = _dlg.Choose("Save profile", "A profile named '" + name + "' already exists.", "Overwrite it", "Save as '" + _store.FreeName(name) + "'");
                    if (c < 0) return;
                    if (c == 1) name = _store.FreeName(name);
                    else if (!_dlg.Confirm("Overwrite", "Replace the profile '" + name + "'?")) return;
                }
            }
            var t = Current().Clone();
            t.Name = name.Trim();
            try { _store.Save(t, true); }
            catch (Exception ex) { _dlg.Error("Save profile", ex.Message); return; }
            ProfileName = t.Name;
            RefreshProfiles();
            SelectedProfile = t.Name;
            Status = "Profile '" + t.Name + "' saved (" + t.Rows.Count + " rows, " + t.Remaps.Count + " remaps) in " + _store.Folder + ".";
            OnPropertyChanged(nameof(EditingText));
        }

        private void DuplicateProfile()
        {
            string n = _dlg.Prompt("Duplicate profile", "Name of the copy", _store.FreeName(SelectedProfile + " copy"));
            if (string.IsNullOrWhiteSpace(n)) return;
            try { _store.Duplicate(SelectedProfile, n.Trim(), p => p.Clone()); RefreshProfiles(); SelectedProfile = n.Trim(); Status = "Duplicated as '" + n.Trim() + "'."; }
            catch (Exception ex) { _dlg.Error("Duplicate profile", ex.Message); }
        }

        private void RenameProfile()
        {
            string n = _dlg.Prompt("Rename profile", "New name", SelectedProfile);
            if (string.IsNullOrWhiteSpace(n) || n.Trim() == SelectedProfile) return;
            try
            {
                string old = SelectedProfile;
                _store.Rename(old, n.Trim());
                if (ProfileName == old) ProfileName = n.Trim();
                RefreshProfiles(); SelectedProfile = n.Trim(); Status = "Renamed to '" + n.Trim() + "'.";
            }
            catch (Exception ex) { _dlg.Error("Rename profile", ex.Message); }
        }

        private void DeleteProfile()
        {
            if (!_dlg.Confirm("Delete profile", "Delete the profile '" + SelectedProfile + "'? This cannot be undone.")) return;
            _store.Delete(SelectedProfile);
            if (ProfileName == SelectedProfile) ProfileName = "";
            RefreshProfiles();
            Status = "Profile deleted.";
        }

        private void ImportProfile()
        {
            string file = _dlg.PickOpen("Import a Project Setup profile", "CausaFixIt profile (*.json)|*.json");
            if (file == null) return;
            SetupTable p;
            try { p = _store.ReadFile(file).Normalized(); }
            catch (Exception ex) { _dlg.Error("Import profile", ex.Message); return; }
            if (_store.Exists(p.Name))
            {
                int c = _dlg.Choose("Import profile", "A profile named '" + p.Name + "' already exists here.", "Import as '" + _store.FreeName(p.Name) + "'", "Replace the existing one");
                if (c < 0) return;
                if (c == 0) p.Name = _store.FreeName(p.Name);
            }
            try { _store.Save(p, true); }
            catch (Exception ex) { _dlg.Error("Import profile", ex.Message); return; }
            RefreshProfiles(); SelectedProfile = p.Name;
            LoadSelectedProfile();
            Status = "Imported '" + p.Name + "'. Validate to see which resources must be remapped in this project.";
        }

        private void ExportProfile()
        {
            var t = Current().Clone();
            if (string.IsNullOrWhiteSpace(t.Name)) t.Name = ProfileName.Length > 0 ? ProfileName : "Project Setup";
            string file = _dlg.PickSave("Export profile", "CausaFixIt profile (*.json)|*.json", ToolProfileStore<SetupTable>.SafeFileName(t.Name) + ".json");
            if (file == null) return;
            t.Kind = SetupTable.ProfileKind; t.Format = SetupTable.CurrentFormat; t.ModifiedUtc = DateTime.UtcNow;
            _store.Export(t, file);
            Status = "Exported to " + file + ".";
        }

        // ------------------------------------------------------------------ misc

        private void RefreshCommands()
        {
            foreach (var c in new object[] { DownloadTemplateCommand, ExportListsCommand, BrowseCommand, ReloadWorkbookCommand, ValidateCommand, ApplyCommand, AddRowCommand, RemoveRowCommand, ApplyRemapsCommand, NewProfileCommand, LoadProfileCommand, SaveProfileCommand, SaveProfileAsCommand, DuplicateProfileCommand, RenameProfileCommand, DeleteProfileCommand, ImportProfileCommand, ExportProfileCommand, ShowInRevitCommand })
            {
                if (c is RelayCommand r) r.Refresh(); else if (c is AsyncCommand a) a.Refresh();
            }
        }

        public void ReportError(Exception ex)
        {
            Status = "Error: " + ex.Message;
            _dlg.Error("Project Setup", ex.Message);
        }

        /// <summary>A cell was edited in the grid.</summary>
        public void RowEdited() => Touch();
    }
}
