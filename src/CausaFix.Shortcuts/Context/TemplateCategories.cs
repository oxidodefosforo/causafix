using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Core.Mvvm;

namespace CausaFix.Shortcuts.Context
{
    /// <summary>One model category of a view template, as read (and later compared) — the supported subset only.</summary>
    public sealed class TemplateCategoryRow : ObservableObject
    {
        private bool _visible, _halftone;
        private string _lineWeight = "", _lineColor = "";

        public long CategoryId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Discipline { get; set; } = string.Empty;
        /// <summary>Revit allows hiding the category in this template.</summary>
        public bool CanHide { get; set; } = true;
        public bool Visible { get => _visible; set { if (Set(ref _visible, value)) Touched(); } }
        public bool Halftone { get => _halftone; set { if (Set(ref _halftone, value)) Touched(); } }
        /// <summary>Projection line weight override 1–16, blank = no override.</summary>
        public string LineWeight { get => _lineWeight; set { if (Set(ref _lineWeight, (value ?? "").Trim())) Touched(); } }
        /// <summary>Projection line colour override "#RRGGBB", blank = no override.</summary>
        public string LineColor { get => _lineColor; set { if (Set(ref _lineColor, (value ?? "").Trim().ToUpperInvariant())) Touched(); } }

        public bool OrigVisible { get; set; }
        public bool OrigHalftone { get; set; }
        public string OrigLineWeight { get; set; } = string.Empty;
        public string OrigLineColor { get; set; } = string.Empty;

        public void Load(bool visible, bool halftone, string lw, string color)
        {
            OrigVisible = _visible = visible; OrigHalftone = _halftone = halftone; OrigLineWeight = _lineWeight = lw ?? ""; OrigLineColor = _lineColor = (color ?? "").ToUpperInvariant();
        }

        public bool VisibilityChanged => Visible != OrigVisible;
        public bool HalftoneChanged => Halftone != OrigHalftone;
        public bool LineWeightChanged => LineWeight != OrigLineWeight;
        public bool LineColorChanged => LineColor != OrigLineColor;
        public bool Changed => VisibilityChanged || HalftoneChanged || LineWeightChanged || LineColorChanged;
        public string ChangeMark => Changed ? "✎" : "";
        public event EventHandler Edited;
        private void Touched() { OnPropertyChanged(nameof(Changed)); OnPropertyChanged(nameof(ChangeMark)); Edited?.Invoke(this, EventArgs.Empty); }

        public string Validate()
        {
            if (!CanHide && !Visible) return Name + ": Revit does not allow hiding this category.";
            if (LineWeight.Length > 0 && (!int.TryParse(LineWeight, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) || w < 1 || w > 16)) return Name + ": line weight must be 1–16 or blank.";
            if (LineColor.Length > 0 && !TryColor(LineColor, out _, out _, out _)) return Name + ": colour must be #RRGGBB or blank.";
            return null;
        }

        public static bool TryColor(string s, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            s = (s ?? "").Trim().TrimStart('#');
            if (s.Length != 6) return false;
            return byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, null, out r) && byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, null, out g) && byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, null, out b);
        }
    }

    public sealed class TemplateCategoriesData
    {
        public string DocumentKey { get; set; } = string.Empty;
        public long TemplateId { get; set; }
        public string TemplateName { get; set; } = string.Empty;
        public string SharedText { get; set; } = string.Empty;
        public List<string> Notes { get; set; } = new List<string>();
        public List<TemplateCategoryRow> Rows { get; set; } = new List<TemplateCategoryRow>();
    }

    public sealed class TemplateApplyResult
    {
        public bool Ok { get; set; }
        public int Changed { get; set; }
        public List<string> Messages { get; set; } = new List<string>();
    }

    /// <summary>Revit side of CausaFixIt's Model Categories editor (CausaFix.Revit/Shortcuts/TemplateCategoriesService).</summary>
    public interface ITemplateCategoriesGateway
    {
        Task<TemplateCategoriesData> Read();
        /// <summary>One transaction; only the changed fields of the changed rows are written; everything else is preserved.</summary>
        Task<TemplateApplyResult> Apply(string documentKey, long templateId, IReadOnlyList<TemplateCategoryRow> changed);
    }

    /// <summary>
    /// CausaFixIt Model Categories editor for the template assigned to the view — the explicitly labelled API fallback
    /// (not the native dialog). Supported subset: visibility, halftone, projection line weight and colour. OK = Apply +
    /// close; Cancel changes nothing.
    /// </summary>
    public sealed class TemplateCategoriesViewModel : ObservableObject
    {
        private readonly ITemplateCategoriesGateway _gw;
        private TemplateCategoriesData _data = new TemplateCategoriesData();
        private string _filter = "", _status = "";
        private bool _busy;

        public TemplateCategoriesViewModel(ITemplateCategoriesGateway gw)
        {
            _gw = gw;
            Action<Exception> err = ex => Status = "Error: " + ex.Message;
            ApplyCommand = new AsyncCommand(() => ApplyAsync(false), () => !_busy && Rows.Any(r => r.Changed), err);
            OkCommand = new AsyncCommand(() => ApplyAsync(true), () => !_busy, err);
            ResetCommand = new RelayCommand(() => { foreach (var r in Rows) r.Load(r.OrigVisible, r.OrigHalftone, r.OrigLineWeight, r.OrigLineColor); Refresh(); });
        }

        public AsyncCommand ApplyCommand { get; }
        public AsyncCommand OkCommand { get; }
        public RelayCommand ResetCommand { get; }
        public ObservableCollection<TemplateCategoryRow> Rows { get; } = new ObservableCollection<TemplateCategoryRow>();
        public ObservableCollection<TemplateCategoryRow> VisibleRows { get; } = new ObservableCollection<TemplateCategoryRow>();
        public string Title => "Model Categories — template '" + _data.TemplateName + "' (CausaFixIt editor)";
        public string SharedText => _data.SharedText;
        public string NotesText => string.Join(" ", _data.Notes);
        public string Status { get => _status; private set => Set(ref _status, value); }
        public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "")) BuildVisible(); } }
        public int ChangedCount => Rows.Count(r => r.Changed);
        public bool CloseRequested { get; private set; }
        public event EventHandler RequestClose;

        public async Task LoadAsync()
        {
            _busy = true;
            try { _data = await _gw.Read(); }
            finally { _busy = false; }
            Rows.Clear();
            foreach (var r in _data.Rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)) { r.Edited += (s, e) => Refresh(); Rows.Add(r); }
            BuildVisible();
            Status = Rows.Count + " model categories. Only visibility, halftone, projection line weight and colour are edited here; everything else is kept.";
            OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(SharedText)); OnPropertyChanged(nameof(NotesText));
            Refresh();
        }

        private void BuildVisible()
        {
            VisibleRows.Clear();
            foreach (var r in Rows.Where(r => _filter.Length == 0 || r.Name.IndexOf(_filter, StringComparison.CurrentCultureIgnoreCase) >= 0)) VisibleRows.Add(r);
        }

        private void Refresh() { OnPropertyChanged(nameof(ChangedCount)); ApplyCommand.Refresh(); OkCommand.Refresh(); }

        private async Task ApplyAsync(bool close)
        {
            var changed = Rows.Where(r => r.Changed).ToList();
            var errors = changed.Select(r => r.Validate()).Where(e => e != null).ToList();
            if (errors.Count > 0) { Status = string.Join(" ", errors); return; }
            if (changed.Count > 0)
            {
                TemplateApplyResult res;
                _busy = true; Refresh();
                try { res = await _gw.Apply(_data.DocumentKey, _data.TemplateId, changed); }
                finally { _busy = false; }
                if (!res.Ok) { Status = "Nothing was changed: " + string.Join(" ", res.Messages); Refresh(); return; }
                foreach (var r in changed) r.Load(r.Visible, r.Halftone, r.LineWeight, r.LineColor);
                Status = res.Changed + " categor" + (res.Changed == 1 ? "y" : "ies") + " written to template '" + _data.TemplateName + "' (one Undo step)." + (res.Messages.Count > 0 ? " " + string.Join(" ", res.Messages) : "");
                Refresh();
            }
            if (close) { CloseRequested = true; RequestClose?.Invoke(this, EventArgs.Empty); }
        }
    }
}
