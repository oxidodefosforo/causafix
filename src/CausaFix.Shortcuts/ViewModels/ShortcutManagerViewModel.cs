using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CausaFix.Core.Mvvm;
using CausaFix.Shortcuts.Actions;
using CausaFix.Shortcuts.Input;
using CausaFix.Shortcuts.Recipes;
using CausaFix.Shortcuts.Settings;

namespace CausaFix.Shortcuts.ViewModels
{
    /// <summary>What the manager needs from the add-in (implemented in CausaFix.Addin; faked in tests).</summary>
    public interface IShortcutHost
    {
        /// <summary>Runs an action or recipe through the same execution layer as the ribbon commands.</summary>
        void Run(BindingTarget target);
        /// <summary>Settings were saved: reconfigure the held-key engine (install / remove its hook).</summary>
        void SettingsChanged(ShortcutSettings settings);
        bool Paused { get; set; }
        /// <summary>"Active", "Paused", "Off", "Not available: …".</summary>
        string EngineStatus { get; }
        void Copy(string text);
    }

    public interface IShortcutDialogs
    {
        bool Confirm(string title, string message);
        void Info(string title, string message);
        void Error(string title, string message);
        string Prompt(string title, string label, string defaultValue);
        string PickOpen(string title, string filter);
        string PickSave(string title, string filter, string suggestedName);
    }

    public sealed class ActionRow : ObservableObject
    {
        public ActionRow(ActionDefinition d, ActionPreference p) { Definition = d; Pref = p; }
        public ActionDefinition Definition { get; }
        public ActionPreference Pref { get; }
        public string KsName => Definition.KsName;
        public string Label { get => Pref.Label; set { Pref.Label = value ?? ""; OnPropertyChanged(); Changed?.Invoke(); } }
        public bool Enabled { get => Pref.Enabled; set { Pref.Enabled = value; OnPropertyChanged(); Changed?.Invoke(); } }
        public string Description => Definition.Description;
        public string StatusText => Definition.StatusText;
        public string ScopeText => Definition.ScopeText;
        public string RouteText => Definition.RouteText;
        public string Limitation => Definition.Limitation;
        public string KsHelp => "Revit: View tab › User Interface › Keyboard Shortcuts (KS). Search: " + Definition.KsName.Replace("CausaFixIt - ", "") + " — then Press new keys and Assign.";
        public Action Changed;
    }

    public sealed class SlotRow : ObservableObject
    {
        private string _recipeId;
        public int Slot { get; set; }
        public string KsName => ActionCatalog.SlotKsName(Slot);
        public string RecipeId { get => _recipeId; set { if (Set(ref _recipeId, value ?? "")) Changed?.Invoke(this); } }
        public Action<SlotRow> Changed;
    }

    public sealed class Choice
    {
        public string Id { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public bool IsRecipe { get; set; }
        public override string ToString() => Text;
    }

    public sealed class BindingRow : ObservableObject
    {
        private string _state = "";
        public BindingRow(KeyBinding b) { Binding = b; }
        public KeyBinding Binding { get; }
        public string KeysText => Binding.KeysText;
        public string TargetKey
        {
            get => (Binding.TargetIsRecipe ? "recipe:" : "action:") + Binding.TargetId;
            set
            {
                if (string.IsNullOrEmpty(value)) return;
                Binding.TargetIsRecipe = value.StartsWith("recipe:", StringComparison.Ordinal);
                Binding.TargetId = value.Substring(value.IndexOf(':') + 1);
                OnPropertyChanged(); Changed?.Invoke();
            }
        }
        public bool Enabled { get => Binding.Enabled; set { Binding.Enabled = value; if (value) Binding.DisabledReason = ""; OnPropertyChanged(); Changed?.Invoke(); } }
        public string StateText { get => _state; set => Set(ref _state, value); }
        public void Refresh() { OnPropertyChanged(nameof(KeysText)); OnPropertyChanged(nameof(TargetKey)); OnPropertyChanged(nameof(Enabled)); }
        public Action Changed;
    }

    /// <summary>
    /// Shortcut Manager: built-in actions (KS names, status, Run), recipes and their stable command slots, and the
    /// held-key combinations (profiles, recording, assignment, test, pause). Settings are saved per user, outside the model.
    /// </summary>
    public sealed class ShortcutManagerViewModel : ObservableObject
    {
        private readonly ShortcutSettingsStore _store;
        private readonly IShortcutHost _host;
        private readonly IShortcutDialogs _dlg;
        private ShortcutSettings _s;
        private bool _readOnly, _dirty;
        private string _status = "", _search = "", _recordText = "";
        private ActionRow _selectedAction;
        private Recipe _selectedRecipe;
        private RecipeStep _selectedStep;
        private BindingRow _selectedBinding;
        private bool _recording;
        private readonly HashSet<string> _recDown = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _recChord = new HashSet<string>(StringComparer.Ordinal);

        public ShortcutManagerViewModel(ShortcutSettingsStore store, IShortcutHost host, IShortcutDialogs dialogs)
        {
            _store = store; _host = host; _dlg = dialogs;
            var load = store.Load();
            _s = load.Settings; _readOnly = load.ReadOnly;
            if (load.Messages.Count > 0) Status = string.Join(" ", load.Messages);

            SaveCommand = new RelayCommand(Save, () => _dirty && !_readOnly);
            RunActionCommand = new RelayCommand(() => _host.Run(new BindingTarget(false, SelectedAction.Definition.Id)), () => SelectedAction != null && SelectedAction.Enabled && SelectedAction.Definition.Status != SupportStatus.Unavailable);
            CopyKsNameCommand = new RelayCommand(() => { _host.Copy(SelectedAction.KsName); Status = "Copied: " + SelectedAction.KsName; }, () => SelectedAction != null);
            MoveActionUpCommand = new RelayCommand(() => MoveAction(-1), () => SelectedAction != null);
            MoveActionDownCommand = new RelayCommand(() => MoveAction(1), () => SelectedAction != null);

            NewRecipeCommand = new RelayCommand(NewRecipe);
            NewRecipeFromActionCommand = new RelayCommand(() => AddRecipe(RecipeValidator.ForAction(SelectedAction?.Definition.Id ?? ActionCatalog.TemplateModelCategories)));
            DuplicateRecipeCommand = new RelayCommand(() => { var c = SelectedRecipe.Clone(); c.Id = Guid.NewGuid().ToString("N"); c.Name += " copy"; AddRecipe(c); }, () => SelectedRecipe != null);
            DeleteRecipeCommand = new RelayCommand(DeleteRecipe, () => SelectedRecipe != null);
            RunRecipeCommand = new RelayCommand(() => _host.Run(new BindingTarget(true, SelectedRecipe.Id)), () => SelectedRecipe != null && RecipeValidator.Validate(SelectedRecipe).Count == 0 && !_dirty);
            AddStepCommand = new RelayCommand(AddStep, () => SelectedRecipe != null && NewStepKind != null);
            RemoveStepCommand = new RelayCommand(() => { SelectedRecipe.Steps.Remove(SelectedStep); RecipeChanged(); }, () => SelectedRecipe != null && SelectedStep != null);
            MoveStepUpCommand = new RelayCommand(() => MoveStep(-1), () => SelectedStep != null);
            MoveStepDownCommand = new RelayCommand(() => MoveStep(1), () => SelectedStep != null);
            ImportCommand = new RelayCommand(Import, () => !_readOnly);
            ExportCommand = new RelayCommand(Export);

            AddBindingCommand = new RelayCommand(AddBinding);
            RemoveBindingCommand = new RelayCommand(() => { Profile.Bindings.Remove(SelectedBinding.Binding); BuildBindings(); Touch(); }, () => SelectedBinding != null);
            DuplicateBindingCommand = new RelayCommand(() => { var c = SelectedBinding.Binding.Clone(); c.Id = Guid.NewGuid().ToString("N"); c.Enabled = false; Profile.Bindings.Add(c); BuildBindings(); Touch(); }, () => SelectedBinding != null);
            RecordCommand = new RelayCommand(StartRecording, () => SelectedBinding != null && !_recording);
            TestBindingCommand = new RelayCommand(TestBinding, () => SelectedBinding != null);
            RestoreDefaultsCommand = new RelayCommand(RestoreDefaults);
            NewProfileCommand = new RelayCommand(() => NewProfile(false));
            DuplicateProfileCommand = new RelayCommand(() => NewProfile(true));
            DeleteProfileCommand = new RelayCommand(DeleteProfile, () => _s.HeldKeyProfiles.Count > 1);
            TogglePauseCommand = new RelayCommand(() => { _host.Paused = !_host.Paused; OnPropertyChanged(nameof(EngineStatus)); OnPropertyChanged(nameof(PauseText)); });

            Build();
        }

        // ------------------------------------------------------------------ bindable state

        public RelayCommand SaveCommand { get; }
        public RelayCommand RunActionCommand { get; }
        public RelayCommand CopyKsNameCommand { get; }
        public RelayCommand MoveActionUpCommand { get; }
        public RelayCommand MoveActionDownCommand { get; }
        public RelayCommand NewRecipeCommand { get; }
        public RelayCommand NewRecipeFromActionCommand { get; }
        public RelayCommand DuplicateRecipeCommand { get; }
        public RelayCommand DeleteRecipeCommand { get; }
        public RelayCommand RunRecipeCommand { get; }
        public RelayCommand AddStepCommand { get; }
        public RelayCommand RemoveStepCommand { get; }
        public RelayCommand MoveStepUpCommand { get; }
        public RelayCommand MoveStepDownCommand { get; }
        public RelayCommand ImportCommand { get; }
        public RelayCommand ExportCommand { get; }
        public RelayCommand AddBindingCommand { get; }
        public RelayCommand RemoveBindingCommand { get; }
        public RelayCommand DuplicateBindingCommand { get; }
        public RelayCommand RecordCommand { get; }
        public RelayCommand TestBindingCommand { get; }
        public RelayCommand RestoreDefaultsCommand { get; }
        public RelayCommand NewProfileCommand { get; }
        public RelayCommand DuplicateProfileCommand { get; }
        public RelayCommand DeleteProfileCommand { get; }
        public RelayCommand TogglePauseCommand { get; }

        public ShortcutSettings Settings => _s;
        public ObservableCollection<ActionRow> Actions { get; } = new ObservableCollection<ActionRow>();
        public ObservableCollection<ActionRow> VisibleActions { get; } = new ObservableCollection<ActionRow>();
        public ObservableCollection<Recipe> Recipes { get; } = new ObservableCollection<Recipe>();
        public ObservableCollection<RecipeStep> Steps { get; } = new ObservableCollection<RecipeStep>();
        public ObservableCollection<SlotRow> Slots { get; } = new ObservableCollection<SlotRow>();
        public ObservableCollection<BindingRow> Bindings { get; } = new ObservableCollection<BindingRow>();
        public ObservableCollection<string> ProfileNames { get; } = new ObservableCollection<string>();

        public string Status { get => _status; private set => Set(ref _status, value); }
        public bool IsDirty => _dirty;
        public bool IsReadOnly => _readOnly;
        public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Filter(); } }

        public ActionRow SelectedAction { get => _selectedAction; set { if (Set(ref _selectedAction, value)) Refresh(); } }

        public Recipe SelectedRecipe
        {
            get => _selectedRecipe;
            set { if (Set(ref _selectedRecipe, value)) { BuildSteps(); OnPropertyChanged(nameof(RecipeName)); OnPropertyChanged(nameof(RecipeDescription)); OnPropertyChanged(nameof(RecipeValidation)); Refresh(); } }
        }
        public string RecipeName { get => SelectedRecipe?.Name ?? ""; set { if (SelectedRecipe == null) return; SelectedRecipe.Name = value ?? ""; RecipeChanged(); } }
        public string RecipeDescription { get => SelectedRecipe?.Description ?? ""; set { if (SelectedRecipe == null) return; SelectedRecipe.Description = value ?? ""; Touch(); } }
        public RecipeStep SelectedStep { get => _selectedStep; set { if (Set(ref _selectedStep, value)) Refresh(); } }
        public string RecipeValidation
        {
            get
            {
                if (SelectedRecipe == null) return "";
                var e = RecipeValidator.Validate(SelectedRecipe);
                return e.Count == 0 ? "✔ Valid: runs '" + ActionCatalog.Get(RecipeValidator.ActionOf(SelectedRecipe))?.KsName + "'." : "✖ " + string.Join(" ", e);
            }
        }

        public List<StepKind?> StepKinds => Enum.GetValues(typeof(StepKind)).Cast<StepKind>().Select(k => (StepKind?)k).ToList();
        private StepKind? _newStepKind = StepKind.ResolveCurrentView;
        public StepKind? NewStepKind { get => _newStepKind; set { if (Set(ref _newStepKind, value)) { OnPropertyChanged(nameof(StepArguments)); NewStepArgument = StepArguments.FirstOrDefault()?.Id; Refresh(); } } }
        public List<Choice> StepArguments
        {
            get
            {
                if (NewStepKind == StepKind.NavigateTemplateRow)
                    return Recipe.TargetLabels.Where(p => p.Key != TemplateTarget.TemplateDialog).Select(p => new Choice { Id = p.Key.ToString(), Text = p.Value }).ToList();
                if (NewStepKind == StepKind.RunAction) return ActionCatalog.All.Select(a => new Choice { Id = a.Id, Text = a.KsName }).ToList();
                return new List<Choice>();
            }
        }
        private string _newStepArgument;
        public string NewStepArgument { get => _newStepArgument; set => Set(ref _newStepArgument, value); }

        public List<Choice> RecipeChoices => new[] { new Choice { Id = "", Text = "(empty: the slot does nothing)" } }.Concat(_s.Recipes.Select(r => new Choice { Id = r.Id, Text = r.Name, IsRecipe = true })).ToList();
        public List<Choice> TargetChoices => ActionCatalog.All.Select(a => new Choice { Id = "action:" + a.Id, Text = a.KsName.Replace("CausaFixIt - ", "") })
            .Concat(_s.Recipes.Select(r => new Choice { Id = "recipe:" + r.Id, Text = "Recipe: " + r.Name, IsRecipe = true })).ToList();

        // ---- held keys
        public HeldKeyProfile Profile => _s.ActiveProfile;
        public bool HeldKeysEnabled { get => _s.HeldKeysEnabled; set { _s.HeldKeysEnabled = value; Touch(); OnPropertyChanged(); OnPropertyChanged(nameof(EngineStatus)); } }
        public bool ManagedMode
        {
            get => Profile.Mode == KeyGroupMode.ManagedKeyGroup;
            set
            {
                var m = value ? KeyGroupMode.ManagedKeyGroup : KeyGroupMode.PreserveNativeSingles;
                if (Profile.Mode == m) return;
                Profile.Mode = m; Touch(); Validate(); OnPropertyChanged(); OnPropertyChanged(nameof(PreserveMode)); OnPropertyChanged(nameof(ModeHelp));
            }
        }
        public bool PreserveMode { get => !ManagedMode; set => ManagedMode = !value; }
        public string ManagedKeysText
        {
            get => string.Join(", ", Profile.ManagedKeys.Select(KeyNames.Display));
            set
            {
                var keys = (value ?? "").Split(',', ' ', ';').Where(t => t.Length > 0).Select(KeyNames.Normalize).ToList();
                if (keys.Any(k => k == null || KeyNames.IsModifier(k))) { Status = "Managed keys: digits, Num digits, letters or F-keys separated by commas (no Ctrl/Shift/Alt)."; return; }
                Profile.ManagedKeys = keys.Distinct().ToList(); Touch(); Validate(); OnPropertyChanged();
            }
        }
        public string ActiveProfileName
        {
            get => _s.ActiveHeldKeyProfile;
            set { if (value == null || value == _s.ActiveHeldKeyProfile) return; _s.ActiveHeldKeyProfile = value; Touch(); BuildBindings(); OnPropertyChanged(); OnPropertyChanged(nameof(ManagedMode)); OnPropertyChanged(nameof(ManagedKeysText)); }
        }
        public BindingRow SelectedBinding { get => _selectedBinding; set { if (Set(ref _selectedBinding, value)) Refresh(); } }
        public bool IsRecording => _recording;
        public string RecordText { get => _recordText; private set => Set(ref _recordText, value); }
        public string EngineStatus => _host.EngineStatus;
        public string PauseText => _host.Paused ? "Resume held-key combinations" : "Pause held-key combinations";
        public string ModeHelp => ManagedMode
            ? "Managed key group: CausaFixIt captures the listed keys in the drawing area. Their single actions run on RELEASE (configure them here as single-key bindings); overlapping combinations take precedence and run once. Remove these keys from Revit's Keyboard Shortcuts or they are captured before Revit sees them."
            : "Preserve native singles: the first key still reaches Revit immediately (its native shortcut, if any, runs). Only the key that completes a combination is captured. CausaFixIt cannot undo an action Revit already ran: if these keys have native single-key shortcuts, remove them in KS or use the managed key group.";

        // ------------------------------------------------------------------ build

        private void Build()
        {
            Actions.Clear();
            foreach (var p in _s.Actions.OrderBy(p => p.Order))
            {
                var row = new ActionRow(ActionCatalog.Get(p.Id), p) { Changed = Touch };
                Actions.Add(row);
            }
            Filter();
            Recipes.Clear(); foreach (var r in _s.Recipes) Recipes.Add(r);
            SelectedRecipe = Recipes.FirstOrDefault();
            Slots.Clear();
            foreach (var m in _s.Slots) Slots.Add(new SlotRow { Slot = m.Slot, RecipeId = m.RecipeId, Changed = SlotChanged });
            ProfileNames.Clear(); foreach (var p in _s.HeldKeyProfiles) ProfileNames.Add(p.Name);
            BuildBindings();
            OnPropertyChanged(nameof(ActiveProfileName)); OnPropertyChanged(nameof(ManagedMode)); OnPropertyChanged(nameof(PreserveMode)); OnPropertyChanged(nameof(ManagedKeysText)); OnPropertyChanged(nameof(HeldKeysEnabled));
            OnPropertyChanged(nameof(RecipeChoices)); OnPropertyChanged(nameof(TargetChoices));
        }

        private void Filter()
        {
            VisibleActions.Clear();
            foreach (var a in Actions.Where(a => _search.Length == 0 || (a.KsName + " " + a.Label + " " + a.Description).IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)) VisibleActions.Add(a);
        }

        private void BuildSteps()
        {
            Steps.Clear();
            if (SelectedRecipe != null) foreach (var s in SelectedRecipe.Steps) Steps.Add(s);
        }

        private void BuildBindings()
        {
            Bindings.Clear();
            foreach (var b in Profile.Bindings) Bindings.Add(new BindingRow(b) { Changed = () => { Touch(); Validate(); } });
            Validate();
        }

        /// <summary>Validation status of every binding (text and icon; never colour only).</summary>
        public void Validate()
        {
            var checks = BindingValidator.Check(Profile, _s);
            foreach (var row in Bindings)
            {
                var c = checks.FirstOrDefault(x => x.Binding == row.Binding);
                row.StateText = !row.Binding.Enabled ? "○ Disabled" + (row.Binding.DisabledReason.Length > 0 ? ": " + row.Binding.DisabledReason : "") + (c != null && c.State == BindingState.Invalid ? " (" + c.Message + ")" : "")
                              : c?.StateText ?? "";
            }
        }

        private void Touch()
        {
            _dirty = true;
            OnPropertyChanged(nameof(IsDirty));
            Refresh();
        }

        private void Refresh()
        {
            foreach (var c in new[] { SaveCommand, RunActionCommand, CopyKsNameCommand, MoveActionUpCommand, MoveActionDownCommand, DuplicateRecipeCommand, DeleteRecipeCommand, RunRecipeCommand, AddStepCommand, RemoveStepCommand, MoveStepUpCommand, MoveStepDownCommand, RemoveBindingCommand, DuplicateBindingCommand, RecordCommand, TestBindingCommand, DeleteProfileCommand })
                c?.Refresh();
        }

        // ------------------------------------------------------------------ actions

        private void MoveAction(int d)
        {
            var list = Actions.ToList();
            int i = list.IndexOf(SelectedAction), j = i + d;
            if (i < 0 || j < 0 || j >= list.Count) return;
            Actions.Move(i, j);
            for (int k = 0; k < Actions.Count; k++) Actions[k].Pref.Order = k;
            Filter();
            Touch();
        }

        // ------------------------------------------------------------------ recipes

        private void NewRecipe()
        {
            var r = new Recipe { Name = FreeRecipeName("New recipe") };
            r.Steps.Add(new RecipeStep { Kind = StepKind.ResolveCurrentView });
            r.Steps.Add(new RecipeStep { Kind = StepKind.ResolveAssignedTemplate });
            AddRecipe(r);
        }

        private string FreeRecipeName(string n)
        {
            string name = n; int i = 2;
            while (_s.Recipes.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) name = n + " " + i++;
            return name;
        }

        private void AddRecipe(Recipe r)
        {
            r.Name = FreeRecipeName(r.Name);
            _s.Recipes.Add(r);
            Recipes.Add(r);
            SelectedRecipe = r;
            OnPropertyChanged(nameof(RecipeChoices)); OnPropertyChanged(nameof(TargetChoices));
            Touch();
        }

        private void DeleteRecipe()
        {
            var r = SelectedRecipe;
            var slots = _s.Slots.Where(s => s.RecipeId == r.Id).Select(s => s.Slot.ToString("00")).ToList();
            var bindings = _s.HeldKeyProfiles.SelectMany(p => p.Bindings).Where(b => b.TargetIsRecipe && b.TargetId == r.Id).ToList();
            string extra = (slots.Count > 0 ? "\nSlot(s) " + string.Join(", ", slots) + " become empty (their KS shortcuts will do nothing)." : "") +
                           (bindings.Count > 0 ? "\n" + bindings.Count + " held-key binding(s) are disabled." : "");
            if (!_dlg.Confirm("Delete recipe", "Delete '" + r.Name + "'?" + extra)) return;
            _s.Recipes.Remove(r); Recipes.Remove(r);
            foreach (var s in _s.Slots.Where(s => s.RecipeId == r.Id)) s.RecipeId = "";
            foreach (var row in Slots.Where(s => s.RecipeId == r.Id)) row.RecipeId = "";
            foreach (var b in bindings) { b.Enabled = false; b.DisabledReason = "Its recipe was deleted."; }
            SelectedRecipe = Recipes.FirstOrDefault();
            OnPropertyChanged(nameof(RecipeChoices)); OnPropertyChanged(nameof(TargetChoices));
            BuildBindings();
            Touch();
        }

        private void AddStep()
        {
            var kind = NewStepKind.Value;
            var step = new RecipeStep { Kind = kind, Argument = (kind == StepKind.NavigateTemplateRow || kind == StepKind.RunAction) ? NewStepArgument ?? "" : "" };
            int at = SelectedStep != null ? SelectedRecipe.Steps.IndexOf(SelectedStep) + 1 : SelectedRecipe.Steps.Count;
            SelectedRecipe.Steps.Insert(at, step);
            RecipeChanged();
            SelectedStep = step;
        }

        private void MoveStep(int d)
        {
            var l = SelectedRecipe.Steps; int i = l.IndexOf(SelectedStep), j = i + d;
            if (i < 0 || j < 0 || j >= l.Count) return;
            var s = l[i]; l.RemoveAt(i); l.Insert(j, s);
            RecipeChanged(); SelectedStep = s;
        }

        private void RecipeChanged()
        {
            BuildSteps();
            OnPropertyChanged(nameof(RecipeValidation)); OnPropertyChanged(nameof(RecipeChoices)); OnPropertyChanged(nameof(TargetChoices));
            Touch();
            Validate();
        }

        private void SlotChanged(SlotRow row)
        {
            var m = _s.Slots.First(s => s.Slot == row.Slot);
            if (m.RecipeId == row.RecipeId) return;
            if (row.RecipeId.Length > 0 && RecipeValidator.Validate(_s.Recipe(row.RecipeId) ?? new Recipe()).Count > 0)
            { Status = "Slot " + row.Slot.ToString("00") + ": that recipe is not valid yet; fix it first."; row.RecipeId = m.RecipeId; return; }
            m.RecipeId = row.RecipeId;
            Status = ActionCatalog.SlotKsName(row.Slot) + " now runs " + (row.RecipeId.Length == 0 ? "nothing" : "'" + _s.Recipe(row.RecipeId)?.Name + "'") + ". Its Revit shortcut keeps working (the command is the same).";
            Touch();
        }

        // ------------------------------------------------------------------ save / import / export

        /// <summary>Saves; invalid recipes are allowed (for editing) but are never mapped to a slot or binding.</summary>
        public void Save()
        {
            if (_readOnly) { _dlg.Error("Save", "These settings come from a newer CausaFixIt and are not overwritten."); return; }
            foreach (var p in _s.HeldKeyProfiles)
                foreach (var c in BindingValidator.Check(p, _s).Where(c => c.State == BindingState.Invalid && c.Binding.Enabled))
                { c.Binding.Enabled = false; c.Binding.DisabledReason = c.Message; }
            foreach (var m in _s.Slots.Where(m => m.RecipeId.Length > 0 && RecipeValidator.Validate(_s.Recipe(m.RecipeId) ?? new Recipe()).Count > 0)) { Status = "Slot " + m.Slot + " cleared: its recipe is invalid."; m.RecipeId = ""; }
            try { _store.Save(_s); }
            catch (Exception ex) { _dlg.Error("Save", "Settings could not be saved: " + ex.Message); return; }
            _dirty = false;
            OnPropertyChanged(nameof(IsDirty));
            BuildBindings();
            _host.SettingsChanged(_s);
            OnPropertyChanged(nameof(EngineStatus));
            Status = "Saved to " + _store.FilePath + ".";
            Refresh();
        }

        private void Import()
        {
            string f = _dlg.PickOpen("Import Smart Shortcuts", "CausaFixIt shortcuts (*.json)|*.json");
            if (f == null) return;
            ShortcutSettings from;
            try { from = ShortcutSettingsStore.FromJson(File.ReadAllText(f)); }
            catch (Exception ex) { _dlg.Error("Import", "Not a valid Smart Shortcuts file: " + ex.Message); return; }
            if (from.Format > ShortcutSettings.CurrentFormat) { _dlg.Error("Import", "The file is from a newer CausaFixIt (format " + from.Format + ")."); return; }
            var log = ShortcutSettingsStore.Merge(_s, from);
            Build();
            Touch();
            _dlg.Info("Import", log.Count == 0 ? "Imported. Nothing conflicted." : string.Join(Environment.NewLine, log));
            Status = "Imported " + Path.GetFileName(f) + ". Press Save to keep it.";
        }

        private void Export()
        {
            string f = _dlg.PickSave("Export Smart Shortcuts", "CausaFixIt shortcuts (*.json)|*.json", "CausaFixIt Smart Shortcuts.json");
            if (f == null) return;
            File.WriteAllText(f, ShortcutSettingsStore.ToJson(_s));
            Status = "Exported to " + f + " (recipes, slot mappings and held-key profiles; Revit's own keyboard shortcuts are not included).";
        }

        // ------------------------------------------------------------------ held-key bindings

        private void AddBinding()
        {
            var b = new KeyBinding { TargetId = ActionCatalog.TemplateModelCategories, Enabled = false };
            Profile.Bindings.Add(b);
            BuildBindings();
            SelectedBinding = Bindings.Last();
            Touch();
            Status = "New binding: press Record combination, then hold the keys together.";
        }

        private void StartRecording()
        {
            _recording = true; _recDown.Clear(); _recChord.Clear();
            RecordText = "Hold the keys together, then release them (Esc cancels)…";
            OnPropertyChanged(nameof(IsRecording)); Refresh();
        }

        /// <summary>From the window while recording. Returns true when the key was used by the recorder. Never runs anything.</summary>
        public bool RecordKey(int virtualKey, bool down)
        {
            if (!_recording) return false;
            if (down && virtualKey == 0x1B) { _recording = false; RecordText = "Recording cancelled."; OnPropertyChanged(nameof(IsRecording)); Refresh(); return true; }
            string k = KeyNames.FromVirtualKey(virtualKey);
            if (k == null) { RecordText = "That key cannot be used in a combination."; return true; }
            if (down) { _recDown.Add(k); _recChord.Add(k); RecordText = KeyNames.Format(_recChord) + " …"; return true; }
            _recDown.Remove(k);
            if (_recDown.Count > 0) return true;
            _recording = false;
            var keys = KeyNames.Sort(_recChord);
            SelectedBinding.Binding.Keys = keys;
            SelectedBinding.Refresh();
            RecordText = "Recorded: " + KeyNames.Format(keys) + (keys.Count > 2 ? " — three or more keys are not enabled." : "");
            OnPropertyChanged(nameof(IsRecording));
            Touch(); Validate();
            return true;
        }

        /// <summary>Plays the binding through a fresh engine (holding in both orders) and reports what would run — nothing is executed.</summary>
        private void TestBinding()
        {
            var b = SelectedBinding.Binding;
            var cfg = BindingValidator.Compile(Profile, _s);
            var check = BindingValidator.Check(Profile, _s).First(c => c.Binding == b);
            if (check.State == BindingState.Invalid) { RecordText = "✖ " + check.Message; return; }
            if (!b.Enabled) { RecordText = "○ The binding is disabled: enable it to test."; return; }
            var lines = new List<string>();
            foreach (var order in new[] { b.Keys, Enumerable.Reverse(b.Keys).ToList() }.Distinct())
            {
                var e = new HeldKeyEngine(); e.Configure(cfg);
                var fired = new List<string>();
                foreach (var k in order) { var d = e.KeyDown(k, false, true); if (d.Fire != null) fired.Add(Name(d.Fire)); }
                foreach (var k in order) { var d = e.KeyUp(k, true); if (d.Fire != null) fired.Add(Name(d.Fire)); }
                lines.Add(string.Join(" then ", order.Select(KeyNames.Display)) + " → " + (fired.Count == 0 ? "nothing" : string.Join(", ", fired)));
            }
            RecordText = "Test (simulated, nothing ran): " + string.Join("   |   ", lines);
        }

        public string Name(BindingTarget t)
            => t.IsRecipe ? "recipe '" + (_s.Recipe(t.Id)?.Name ?? t.Id) + "'" : (ActionCatalog.Get(t.Id)?.KsName.Replace("CausaFixIt - ", "") ?? t.Id);

        private void RestoreDefaults()
        {
            if (!_dlg.Confirm("Restore defaults", "Replace the bindings of profile '" + Profile.Name + "' with the examples (all disabled until you enable them)?")) return;
            var d = Defaults.HeldKeys();
            Profile.Bindings = d.Bindings; Profile.Mode = d.Mode; Profile.ManagedKeys = d.ManagedKeys;
            BuildBindings(); Touch();
            OnPropertyChanged(nameof(ManagedMode)); OnPropertyChanged(nameof(ManagedKeysText)); OnPropertyChanged(nameof(ModeHelp));
        }

        private void NewProfile(bool duplicate)
        {
            string n = _dlg.Prompt(duplicate ? "Duplicate profile" : "New profile", "Profile name", duplicate ? Profile.Name + " copy" : "Profile " + (_s.HeldKeyProfiles.Count + 1));
            if (string.IsNullOrWhiteSpace(n)) return;
            n = n.Trim();
            if (_s.HeldKeyProfiles.Any(p => p.Name == n)) { _dlg.Error("Profile", "A profile named '" + n + "' exists."); return; }
            var p2 = duplicate ? Profile.Clone() : new HeldKeyProfile();
            p2.Name = n;
            _s.HeldKeyProfiles.Add(p2);
            ProfileNames.Add(n);
            ActiveProfileName = n;
        }

        private void DeleteProfile()
        {
            if (!_dlg.Confirm("Delete profile", "Delete the held-key profile '" + Profile.Name + "'?")) return;
            string n = Profile.Name;
            _s.HeldKeyProfiles.Remove(Profile);
            ProfileNames.Remove(n);
            ActiveProfileName = _s.HeldKeyProfiles[0].Name;
        }
    }
}
