using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CausaFix.ProjectSetup.Model;
using CausaFix.ProjectSetup.Table;

namespace CausaFix.Revit.ProjectSetup
{
    /// <summary>Gateway of "Project Setup › From Excel / From Profile": every Revit access through the dispatcher.</summary>
    public sealed class TableSetupService : ITableSetupGateway, IDisposable
    {
        private readonly RevitDispatcher _dispatcher;
        private readonly RevitSession _session = new RevitSession();

        public TableSetupService(RevitDispatcher dispatcher) { _dispatcher = dispatcher; }

        public string AddinVersion => typeof(TableSetupService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        private Task<T> Run<T>(Func<UIApplication, Document, T> f) => _dispatcher.InvokeAsync(app => f(app, _session.Require(app)));

        public Task<string> BindActiveDocument() => _dispatcher.InvokeAsync(app =>
        {
            Document doc = app.ActiveUIDocument?.Document;
            if (doc == null) throw new InvalidOperationException("No document is open in Revit.");
            if (doc.IsFamilyDocument) throw new InvalidOperationException("Project Setup works on project documents, not families.");
            _session.Bind(doc);
            return doc.Title;
        });

        public Task<SetupCatalog> ReadCatalog() => Run((app, doc) => TableCatalog.Read(doc));

        public Task<TableApplyResult> Apply(TablePlan plan, SetupTable table) => Run((app, doc) => new TableExecutor(doc, AddinVersion).Run(plan));

        public Task Show(string uniqueId) => Run((app, doc) =>
        {
            var e = doc.GetElement(uniqueId);
            if (e == null) return false;
            if (e is View v && !v.IsTemplate) app.ActiveUIDocument.RequestViewChange(v);
            else app.ActiveUIDocument.ShowElements(e.Id);
            return true;
        });

        public void Dispose() => _dispatcher.Dispose();
    }

    /// <summary>The Project Setup catalog plus every other placeable view (sections, elevations, drafting, legends, 3D, schedules).</summary>
    public static class TableCatalog
    {
        private static readonly HashSet<ViewType> NotPlaceable = new HashSet<ViewType>
        { ViewType.Undefined, ViewType.DrawingSheet, ViewType.ProjectBrowser, ViewType.SystemBrowser, ViewType.Internal, ViewType.Report, ViewType.CostReport, ViewType.LoadsReport, ViewType.PresureLossReport };

        public static SetupCatalog Read(Document doc)
        {
            var cat = SetupCatalogReader.Read(doc);
            var known = new HashSet<string>(cat.Views.Select(v => v.UniqueId));
            var sheetNumberByUid = cat.Sheets.ToDictionary(s => s.UniqueId, s => s.Number);
            var placed = new Dictionary<string, string>();
            foreach (var vp in cat.Viewports) if (sheetNumberByUid.TryGetValue(vp.SheetUniqueId, out string n)) placed[vp.ViewUniqueId] = n;

            var scheduleSheets = new Dictionary<long, List<string>>();
            foreach (var si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                try
                {
                    if (si.IsTitleblockRevisionSchedule) continue;
                    var sheet = doc.GetElement(si.OwnerViewId) as ViewSheet;
                    if (sheet == null) continue;
                    long id = RevitCompat.Value(si.ScheduleId);
                    if (!scheduleSheets.TryGetValue(id, out var l)) scheduleSheets[id] = l = new List<string>();
                    if (!l.Contains(sheet.SheetNumber)) l.Add(sheet.SheetNumber);
                }
                catch (Exception) { }
            }

            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                try
                {
                    if (v.IsTemplate || known.Contains(v.UniqueId) || NotPlaceable.Contains(v.ViewType) || v is ViewSheet) continue;
                    bool schedule = v is ViewSchedule;
                    if (schedule)
                    {
                        var vs = (ViewSchedule)v;
                        if (vs.IsTitleblockRevisionSchedule || vs.IsInternalKeynoteSchedule) continue;
                    }
                    var info = new ExistingViewInfo
                    {
                        UniqueId = v.UniqueId, Id = RevitCompat.Value(v.Id), Name = v.Name, Family = null,
                        ViewType = schedule ? "Schedule" : v.ViewType.ToString(),
                        TemplateUniqueId = RevitCompat.IsValid(v.ViewTemplateId) ? doc.GetElement(v.ViewTemplateId)?.UniqueId ?? "" : "",
                        Scale = SetupCatalogReader.SafeScale(v),
                        SetupRowKey = SetupStorage.ReadRowKey(v),
                    };
                    if (schedule) info.PlacedOnSheet = scheduleSheets.TryGetValue(RevitCompat.Value(v.Id), out var l) ? string.Join(",", l) : "";
                    else info.PlacedOnSheet = placed.TryGetValue(v.UniqueId, out string n) ? n : "";
                    cat.Views.Add(info);
                }
                catch (Exception) { }
            }
            return cat;
        }
    }

    /// <summary>
    /// Applies a reviewed table plan. One TransactionGroup (one Undo step), one transaction per row: a row that fails in
    /// Revit is rolled back alone and reported, the valid rows are kept. Everything is re-checked against the live model
    /// (sheet numbers, view names, placement). Created views and sheets are tagged with the row key (Extensible Storage)
    /// so a re-import finds them again and never duplicates them. The model is never saved.
    /// </summary>
    public sealed class TableExecutor
    {
        private readonly Document _doc;
        private readonly string _version;

        public TableExecutor(Document doc, string version) { _doc = doc; _version = version; }

        private sealed class Failures : IFailuresPreprocessor
        {
            public readonly List<string> Messages = new List<string>();
            public bool HadErrors;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
            {
                foreach (FailureMessageAccessor m in a.GetFailureMessages())
                {
                    Messages.Add(m.GetDescriptionText());
                    if (m.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(m);
                    else HadErrors = true;
                }
                return HadErrors ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
            }
        }

        private sealed class RowFailed : Exception { public RowFailed(string m) : base(m) { } }

        public TableApplyResult Run(TablePlan plan)
        {
            var result = new TableApplyResult();
            if (_doc.IsReadOnly) throw new InvalidOperationException("The document is read-only.");
            if (_doc.IsModifiable) throw new InvalidOperationException("Another transaction is open in Revit; finish it first.");
            var rows = plan.Rows.Where(r => r.Status == RowStatus.Create || r.Status == RowStatus.Update).ToList();
            if (rows.Count == 0) { result.Messages.Add("Nothing to apply."); return result; }
            using (var group = new TransactionGroup(_doc, "CausaFixIt Project Setup (" + rows.Count + " rows)"))
            {
                group.Start();
                foreach (var r in rows) result.Rows.Add(RunRow(r));
                if (result.Rows.Any(x => x.Done)) { group.Assimilate(); result.Committed = true; }
                else group.RollBack();
            }
            return result;
        }

        private TableRowResult RunRow(RowPlan r)
        {
            var res = new TableRowResult { Number = r.Number };
            var msgs = new List<string>();
            var failures = new Failures();
            using (var t = new Transaction(_doc, "CausaFixIt Setup: row " + r.Number))
            {
                var o = t.GetFailureHandlingOptions();
                o.SetFailuresPreprocessor(failures);
                o.SetClearAfterRollback(true);
                t.SetFailureHandlingOptions(o);
                t.Start();
                try
                {
                    var view = DoView(r, msgs);
                    var sheet = DoSheet(r, msgs);
                    if (view != null && sheet != null) Place(r, view, sheet, msgs);
                    if (view != null) res.ElementUids.Add(view.UniqueId);
                    if (sheet != null) res.ElementUids.Add(sheet.UniqueId);
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    res.Message = (ex is RowFailed ? "" : "Revit error: ") + ex.Message + " Nothing of this row was kept.";
                    return res;
                }
                var status = t.Commit();
                if (status != TransactionStatus.Committed || failures.HadErrors)
                {
                    res.Message = "Revit rolled the row back: " + string.Join(" ", failures.Messages.Take(3));
                    return res;
                }
            }
            res.Done = true;
            res.Message = string.Join(" ", msgs) + (failures.Messages.Count > 0 ? " Revit warnings: " + string.Join(" ", failures.Messages.Distinct().Take(3)) : "");
            return res;
        }

        private T Get<T>(string uid) where T : Element => string.IsNullOrEmpty(uid) ? null : _doc.GetElement(uid) as T;

        private static void Fail(string m) => throw new RowFailed(m);

        // ------------------------------------------------------------------ view

        private View DoView(RowPlan r, List<string> msgs)
        {
            string name = r.Row.ViewName.Trim();
            View view;
            switch (r.View)
            {
                case ViewAction.Create:
                    {
                        var level = Get<Level>(r.LevelUid);
                        var vft = Get<ViewFamilyType>(r.ViewTypeUid);
                        if (level == null || vft == null) Fail("The level or view type no longer exists: validate again.");
                        if (NameTaken(name, null)) Fail("A view named '" + name + "' exists now (created after the validation): validate again.");
                        view = ViewPlan.Create(_doc, vft.Id, level.Id);
                        msgs.Add("View created.");
                        break;
                    }
                case ViewAction.Duplicate:
                    {
                        var src = Get<View>(r.SourceViewUid);
                        if (src == null) Fail("The source view no longer exists.");
                        var opt = r.CreationMode == CreationModes.DuplicateAsDependent ? ViewDuplicateOption.AsDependent
                                : r.CreationMode == CreationModes.DuplicateWithDetailing ? ViewDuplicateOption.WithDetailing : ViewDuplicateOption.Duplicate;
                        if (!src.CanViewBeDuplicated(opt)) Fail("Revit cannot duplicate '" + src.Name + "' with the option " + opt + ".");
                        if (NameTaken(name, null)) Fail("A view named '" + name + "' exists now: validate again.");
                        view = _doc.GetElement(src.Duplicate(opt)) as View;
                        msgs.Add("View duplicated from '" + src.Name + "' (" + opt + ").");
                        break;
                    }
                case ViewAction.Reuse:
                    view = Get<View>(r.ExistingViewUid);
                    if (view == null) Fail("The view no longer exists: validate again.");
                    break;
                default:
                    return null;
            }
            if (view == null) Fail("Revit did not create the view.");
            if (view.Name != name)
            {
                if (NameTaken(name, view)) Fail("Another view is named '" + name + "'.");
                try { view.Name = name; }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex) { Fail("Revit refused the view name '" + name + "': " + ex.Message); }
                if (r.View == ViewAction.Reuse) msgs.Add("View renamed.");
            }
            if (r.TemplateUid == SetupTable.ClearToken)
            {
                if (RevitCompat.IsValid(view.ViewTemplateId)) { view.ViewTemplateId = ElementId.InvalidElementId; msgs.Add("Template removed."); }
            }
            else if (!string.IsNullOrEmpty(r.TemplateUid))
            {
                var tpl = Get<View>(r.TemplateUid);
                if (tpl == null || !tpl.IsTemplate) Fail("The view template no longer exists.");
                if (!view.IsValidViewTemplate(tpl.Id)) Fail("Template '" + tpl.Name + "' is not valid for '" + view.Name + "' (Revit IsValidViewTemplate = false).");
                if (view.ViewTemplateId != tpl.Id) { view.ViewTemplateId = tpl.Id; msgs.Add("Template '" + tpl.Name + "' applied."); }
            }
            if (!string.IsNullOrEmpty(r.ScopeBoxUid))
            {
                var p = view.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP);
                if (p == null) Fail("This view has no Scope Box parameter.");
                if (p.IsReadOnly) Fail("The Scope Box of '" + view.Name + "' is controlled by its view template; the template was not changed.");
                if (r.ScopeBoxUid == SetupTable.ClearToken) { if (RevitCompat.IsValid(p.AsElementId())) { p.Set(ElementId.InvalidElementId); msgs.Add("Scope box removed."); } }
                else
                {
                    var sb = _doc.GetElement(r.ScopeBoxUid);
                    if (sb == null) Fail("The scope box no longer exists.");
                    if (p.AsElementId() != sb.Id) { p.Set(sb.Id); msgs.Add("Scope box '" + sb.Name + "'."); }
                }
            }
            if (SetupStorage.ReadRowKey(view) != r.Key) SetupStorage.Write(view, r.Key, SetupStorage.KindView, _version);
            return view;
        }

        private bool NameTaken(string name, View except)
            => new FilteredElementCollector(_doc).OfClass(typeof(View)).Cast<View>().Any(v => !(v is ViewSheet) && v.Name == name && (except == null || v.Id != except.Id) && !v.IsTemplate);

        // ------------------------------------------------------------------ sheet

        private ViewSheet DoSheet(RowPlan r, List<string> msgs)
        {
            string number = (r.Row.SheetNumber ?? "").Trim();
            if (number.Length == 0 || r.Sheet == SheetAction.None) return null;
            string name = (r.Row.SheetName ?? "").Trim();
            // Live lookup: an earlier row of this run may have created it.
            var sheet = new FilteredElementCollector(_doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == number);
            if (sheet == null)
            {
                var tb = Get<FamilySymbol>(r.TitleBlockUid);
                if (tb == null)
                {
                    // the row that was to create it failed: use this row's title block or the default
                    Fail("Sheet " + number + " does not exist and this row has no title block to create it.");
                }
                if (!tb.IsActive) tb.Activate();
                sheet = ViewSheet.Create(_doc, tb.Id);
                try { sheet.SheetNumber = number; }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex) { Fail("Revit refused the sheet number '" + number + "': " + ex.Message); }
                if (name.Length > 0) sheet.Name = name;
                SetupStorage.Write(sheet, "sheet:" + number, SetupStorage.KindSheet, _version);
                msgs.Add("Sheet " + number + " created.");
            }
            else if (name.Length > 0 && sheet.Name != name)
            {
                sheet.Name = name;
                msgs.Add("Sheet " + number + " renamed.");
            }
            return sheet;
        }

        // ------------------------------------------------------------------ placement

        private void Place(RowPlan r, View view, ViewSheet sheet, List<string> msgs)
        {
            if (r.Place == PlaceAction.None) return;
            var frame = Frame(sheet);
            if (view is ViewSchedule)
            {
                bool there = new FilteredElementCollector(_doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Any(s => s.ScheduleId == view.Id);
                if (there) { msgs.Add("Schedule already on " + sheet.SheetNumber + "."); return; }
                var pt = Point(r, frame);
                var inst = ScheduleSheetInstance.Create(_doc, sheet.Id, view.Id, pt);
                if (inst == null) Fail("Revit did not place the schedule.");
                msgs.Add("Schedule placed on " + sheet.SheetNumber + ".");
                return;
            }
            var vp = new FilteredElementCollector(_doc, sheet.Id).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == view.Id);
            if (vp == null)
            {
                if (!Viewport.CanAddViewToSheet(_doc, sheet.Id, view.Id))
                    Fail("Revit cannot place '" + view.Name + "' on " + sheet.SheetNumber + " (already on another sheet, or the view is empty or not placeable).");
                vp = Viewport.Create(_doc, sheet.Id, view.Id, Point(r, frame));
                if (vp == null) Fail("Revit did not create the viewport.");
                msgs.Add("Placed on " + sheet.SheetNumber + ".");
            }
            if (!string.IsNullOrEmpty(r.ViewportTypeUid))
            {
                var t = _doc.GetElement(r.ViewportTypeUid);
                if (t != null && vp.GetTypeId() != t.Id) vp.ChangeTypeId(t.Id);
            }
            string detail = (r.Row.DetailNumber ?? "").Trim();
            if (detail.Length > 0)
            {
                var p = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                if (p != null && !p.IsReadOnly && p.AsString() != detail)
                {
                    bool taken = new FilteredElementCollector(_doc, sheet.Id).OfClass(typeof(Viewport)).Cast<Viewport>()
                        .Any(x => x.Id != vp.Id && x.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString() == detail);
                    if (taken) msgs.Add("Detail number " + detail + " is already used on " + sheet.SheetNumber + "; kept Revit's number.");
                    else p.Set(detail);
                }
            }
            _doc.Regenerate();
            Report(vp, sheet, frame, msgs);
        }

        /// <summary>The title block's extents on the sheet (feet). Coordinates in the table are mm from its lower-left corner.</summary>
        private (XYZ min, XYZ max)? Frame(ViewSheet sheet)
        {
            var tbs = SetupCatalogReader.TitleBlocksOn(_doc, sheet);
            if (tbs.Count == 0) return null;
            var bb = tbs[0].get_BoundingBox(sheet);
            return bb == null ? ((XYZ, XYZ)?)null : (bb.Min, bb.Max);
        }

        private static XYZ Point(RowPlan r, (XYZ min, XYZ max)? frame)
        {
            double x = (r.XMm ?? 420) / 304.8, y = (r.YMm ?? 297) / 304.8;
            if (frame.HasValue) { x += frame.Value.min.X; y += frame.Value.min.Y; }
            return new XYZ(x, y, 0);
        }

        /// <summary>Reports (does not fix) a viewport that overlaps another one or leaves the title block.</summary>
        private void Report(Viewport vp, ViewSheet sheet, (XYZ min, XYZ max)? frame, List<string> msgs)
        {
            Outline box;
            try { box = vp.GetBoxOutline(); } catch (Exception) { return; }
            var a = box.MinimumPoint; var b = box.MaximumPoint;
            if (frame.HasValue)
            {
                var f = frame.Value;
                const double tol = 1.0 / 304.8;
                if (a.X < f.min.X - tol || a.Y < f.min.Y - tol || b.X > f.max.X + tol || b.Y > f.max.Y + tol)
                    msgs.Add("WARNING: the view extends beyond the title block on " + sheet.SheetNumber + " (" + Math.Round((b.X - a.X) * 304.8) + " × " + Math.Round((b.Y - a.Y) * 304.8) + " mm): change its scale, crop or position.");
            }
            foreach (var other in new FilteredElementCollector(_doc, sheet.Id).OfClass(typeof(Viewport)).Cast<Viewport>())
            {
                if (other.Id == vp.Id) continue;
                Outline o;
                try { o = other.GetBoxOutline(); } catch (Exception) { continue; }
                bool overlap = a.X < o.MaximumPoint.X && b.X > o.MinimumPoint.X && a.Y < o.MaximumPoint.Y && b.Y > o.MinimumPoint.Y;
                if (overlap) { msgs.Add("WARNING: overlaps the viewport of '" + (_doc.GetElement(other.ViewId)?.Name ?? "?") + "' on " + sheet.SheetNumber + "."); break; }
            }
        }
    }
}
