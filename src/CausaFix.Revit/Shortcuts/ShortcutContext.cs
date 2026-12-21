using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CausaFix.Shortcuts.Context;

namespace CausaFix.Revit.Shortcuts
{
    /// <summary>Reads the view/template context of Smart Shortcuts. Must run in a valid Revit API context.</summary>
    public static class ViewContextReader
    {
        /// <summary>Template property captions → built-in parameter names (resolved at run time; absent ones are skipped).</summary>
        private static readonly Dictionary<string, string> TemplateParameters = new Dictionary<string, string>
        {
            ["V/G Overrides Model"] = "VIS_GRAPHICS_MODEL",
            ["V/G Overrides Annotation"] = "VIS_GRAPHICS_ANNOTATION",
            ["V/G Overrides Filters"] = "VIS_GRAPHICS_FILTERS",
            ["V/G Overrides Import"] = "VIS_GRAPHICS_IMPORT",
            ["V/G Overrides RVT Links"] = "VIS_GRAPHICS_RVT_LINKS",
            ["V/G Overrides Worksets"] = "VIS_GRAPHICS_WORKSETS",
            ["View Range"] = "PLAN_VIEW_RANGE",
        };

        public static string DocumentKey(Document doc) => doc == null ? "" : (doc.PathName ?? "") + "|" + doc.Title + "|" + doc.GetHashCode();

        public static ViewContextInfo Read(UIApplication app)
        {
            var c = new ViewContextInfo();
            var uidoc = app?.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) return c;
            c.Document = doc.IsFamilyDocument ? DocumentKind.Family : DocumentKind.Project;
            c.DocumentKey = DocumentKey(doc);
            c.ReadOnly = doc.IsReadOnly;
            c.Workshared = doc.IsWorkshared;
            var active = uidoc.ActiveView;
            if (active == null) return c;
            c.ActiveViewId = RevitCompat.Value(active.Id);
            c.ActiveViewName = active.Name;
            c.ActiveViewType = active.ViewType.ToString();
            c.ActiveViewIsTemplate = active.IsTemplate;
            View view = active;
            if (active is ViewSheet sheet)
            {
                foreach (var id in uidoc.Selection.GetElementIds())
                {
                    if (doc.GetElement(id) is Viewport vp && vp.SheetId == sheet.Id && doc.GetElement(vp.ViewId) is View v)
                        c.SelectedViewports.Add((RevitCompat.Value(vp.Id), RevitCompat.Value(v.Id), v.Name, v.ViewType.ToString()));
                }
                view = c.SelectedViewports.Count == 1 ? doc.GetElement(RevitCompat.Id(c.SelectedViewports[0].viewId)) as View : null;
            }
            if (view == null) return c;
            c.ViewId = RevitCompat.Value(view.Id);
            c.ViewName = view.Name;
            c.ViewType = view.ViewType.ToString();
            try { c.IsDependent = RevitCompat.IsValid(view.GetPrimaryViewId()); } catch (Exception) { }
            try { c.TemporaryViewPropertiesActive = view.IsTemporaryViewPropertiesModeEnabled(); } catch (Exception) { }
            var tid = view.ViewTemplateId;
            if (!RevitCompat.IsValid(tid)) return c;
            c.TemplateId = RevitCompat.Value(tid);
            var template = doc.GetElement(tid) as View;
            c.TemplateElementValid = template != null && template.IsTemplate;
            if (!c.TemplateElementValid) return c;
            c.TemplateName = template.Name;
            c.TemplateViewType = template.ViewType.ToString();
            var all = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().ToList();
            c.TemplatesWithSameName = all.Count(v => v.IsTemplate && v.Id != template.Id && v.Name == template.Name);
            c.ViewsUsingTemplate = all.Count(v => !v.IsTemplate && v.ViewTemplateId == template.Id);
            try
            {
                var excluded = new HashSet<long>(template.GetNonControlledTemplateParameterIds().Select(RevitCompat.Value));
                foreach (var p in TemplateParameters)
                    if (Enum.TryParse(p.Value, out BuiltInParameter bip) && excluded.Contains((long)bip)) c.TemplateExcluded.Add(p.Key);
            }
            catch (Exception) { }
            return c;
        }
    }

    /// <summary>
    /// CausaFixIt Model Categories editor (API fallback): reads the template's model categories and writes only the fields
    /// the user changed, in one short transaction, after checking the document and template are still the same.
    /// </summary>
    public sealed class TemplateCategoriesService : ITemplateCategoriesGateway, IDisposable
    {
        private readonly RevitDispatcher _dispatcher;
        private readonly string _documentKey;
        private readonly long _templateId;
        private readonly string _sharedText;
        private readonly List<string> _notes;

        public TemplateCategoriesService(RevitDispatcher dispatcher, string documentKey, long templateId, string sharedText, IEnumerable<string> notes)
        { _dispatcher = dispatcher; _documentKey = documentKey; _templateId = templateId; _sharedText = sharedText; _notes = notes.ToList(); }

        private static Document Doc(UIApplication app, string key)
        {
            var doc = app.ActiveUIDocument?.Document;
            if (doc != null && ViewContextReader.DocumentKey(doc) == key) return doc;
            foreach (Document d in app.Application.Documents) if (ViewContextReader.DocumentKey(d) == key) return d;
            throw new InvalidOperationException("The model of this template is no longer open.");
        }

        private static View Template(Document doc, long id)
        {
            var t = doc.GetElement(RevitCompat.Id(id)) as View;
            if (t == null || !t.IsTemplate) throw new InvalidOperationException("The template no longer exists.");
            return t;
        }

        public Task<TemplateCategoriesData> Read() => _dispatcher.InvokeAsync(app =>
        {
            var doc = Doc(app, _documentKey);
            var t = Template(doc, _templateId);
            var data = new TemplateCategoriesData { DocumentKey = _documentKey, TemplateId = _templateId, TemplateName = t.Name, SharedText = _sharedText, Notes = _notes };
            foreach (Category cat in doc.Settings.Categories)
            {
                try
                {
                    if (cat.CategoryType != CategoryType.Model || cat.Parent != null) continue;
                    bool canHide = t.CanCategoryBeHidden(cat.Id);
                    var o = t.GetCategoryOverrides(cat.Id);
                    var row = new TemplateCategoryRow { CategoryId = RevitCompat.Value(cat.Id), Name = cat.Name, CanHide = canHide };
                    string lw = o.ProjectionLineWeight > 0 ? o.ProjectionLineWeight.ToString() : "";
                    var col = o.ProjectionLineColor;
                    string hex = col != null && col.IsValid ? "#" + col.Red.ToString("X2") + col.Green.ToString("X2") + col.Blue.ToString("X2") : "";
                    row.Load(!t.GetCategoryHidden(cat.Id), o.Halftone, lw, hex);
                    data.Rows.Add(row);
                }
                catch (Exception) { /* categories that cannot be controlled in this template are not listed */ }
            }
            return data;
        });

        public Task<TemplateApplyResult> Apply(string documentKey, long templateId, IReadOnlyList<TemplateCategoryRow> changed) => _dispatcher.InvokeAsync(app =>
        {
            var res = new TemplateApplyResult();
            Document doc;
            View t;
            try { doc = Doc(app, documentKey); t = Template(doc, templateId); }
            catch (Exception ex) { res.Messages.Add(ex.Message); return res; }
            if (doc.IsReadOnly) { res.Messages.Add("The document is read-only."); return res; }
            if (doc.IsModifiable) { res.Messages.Add("Another edit is in progress in Revit; finish it first."); return res; }
            if (doc.IsWorkshared)
            {
                try
                {
                    if (WorksharingUtils.GetCheckoutStatus(doc, t.Id) == CheckoutStatus.OwnedByOtherUser)
                    { res.Messages.Add("The template is borrowed by " + (WorksharingUtils.GetWorksharingTooltipInfo(doc, t.Id)?.Owner ?? "another user") + "."); return res; }
                }
                catch (Exception) { }
            }
            var failures = new FailureCollector { DismissWarnings = true };
            using (var tx = new Transaction(doc, "CausaFixIt: Model Categories of " + t.Name))
            {
                var o = tx.GetFailureHandlingOptions(); o.SetFailuresPreprocessor(failures); tx.SetFailureHandlingOptions(o);
                tx.Start();
                try
                {
                    foreach (var r in changed)
                    {
                        var id = RevitCompat.Id(r.CategoryId);
                        if (r.VisibilityChanged) t.SetCategoryHidden(id, !r.Visible);
                        if (r.HalftoneChanged || r.LineWeightChanged || r.LineColorChanged)
                        {
                            var ogs = t.GetCategoryOverrides(id);   // start from the stored overrides: untouched fields are preserved
                            if (r.HalftoneChanged) ogs.SetHalftone(r.Halftone);
                            if (r.LineWeightChanged) ogs.SetProjectionLineWeight(r.LineWeight.Length == 0 ? OverrideGraphicSettings.InvalidPenNumber : int.Parse(r.LineWeight));
                            if (r.LineColorChanged)
                            {
                                if (r.LineColor.Length == 0) ogs.SetProjectionLineColor(Color.InvalidColorValue);
                                else { TemplateCategoryRow.TryColor(r.LineColor, out byte cr, out byte cg, out byte cb); ogs.SetProjectionLineColor(new Color(cr, cg, cb)); }
                            }
                            t.SetCategoryOverrides(id, ogs);
                        }
                        res.Changed++;
                    }
                }
                catch (Exception ex)
                {
                    tx.RollBack();
                    res.Changed = 0;
                    res.Messages.Add("Revit refused the change (" + ex.Message + "); the template was not modified.");
                    return res;
                }
                var status = tx.Commit();
                if (status != TransactionStatus.Committed || failures.HadErrors)
                {
                    res.Changed = 0;
                    res.Messages.Add("Revit rolled the change back: " + string.Join(" ", failures.Messages.Take(3)));
                    return res;
                }
            }
            res.Ok = true;
            return res;
        });

        public void Dispose() => _dispatcher.Dispose();
    }
}
