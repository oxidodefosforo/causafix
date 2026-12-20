using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CausaFix.ProjectSetup.Model;

namespace CausaFix.ProjectSetup.Table
{
    public enum RowStatus { Create = 0, Update, Reuse, Skip, Error }
    public enum ViewAction { None = 0, Create, Duplicate, Reuse, Error }
    public enum SheetAction { None = 0, Create, Reuse, Error }
    public enum PlaceAction { None = 0, Place, AlreadyPlaced, Error }

    /// <summary>A resource named in the input that this project does not have (or has more than once).</summary>
    public sealed class MissingResource
    {
        public string Kind { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool Ambiguous { get; set; }
        public List<int> Rows { get; } = new List<int>();
        public string Describe => (Ambiguous ? "Ambiguous " : "Missing ") + Kind + " '" + Name + "' (row" + (Rows.Count > 1 ? "s " : " ") + string.Join(", ", Rows) + ")";
    }

    /// <summary>What one row will do, resolved against the document (unique ids), for review before Apply.</summary>
    public sealed class RowPlan
    {
        public int Number { get; set; }
        public SetupRow Row { get; set; }
        public string Key { get; set; } = string.Empty;
        public RowStatus Status { get; set; }
        public ViewAction View { get; set; }
        public SheetAction Sheet { get; set; }
        public PlaceAction Place { get; set; }
        public string CreationMode { get; set; } = CreationModes.Auto;
        public string ExistingViewUid { get; set; } = string.Empty;
        public string ExistingSheetUid { get; set; } = string.Empty;
        public string ViewTypeUid { get; set; } = string.Empty;
        public PlanFamily? Family { get; set; }
        public string LevelUid { get; set; } = string.Empty;
        /// <summary>Template to assign: a unique id, "" = leave unchanged, <see cref="SetupTable.ClearToken"/> = remove.</summary>
        public string TemplateUid { get; set; } = string.Empty;
        public string ScopeBoxUid { get; set; } = string.Empty;
        public string TitleBlockUid { get; set; } = string.Empty;
        public string ViewportTypeUid { get; set; } = string.Empty;
        public string SourceViewUid { get; set; } = string.Empty;
        /// <summary>Planned viewport centre on the sheet (mm from the sheet origin).</summary>
        public double? XMm { get; set; }
        public double? YMm { get; set; }
        public bool AutoPosition { get; set; }
        /// <summary>The view is a schedule: placed with ScheduleSheetInstance, not a viewport.</summary>
        public bool IsSchedule { get; set; }
        public List<string> Changes { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
        public List<string> Notes { get; } = new List<string>();
        public string Summary => Errors.Count > 0 ? string.Join(" ", Errors) : string.Join("; ", Changes.Concat(Notes));
    }

    public sealed class TablePlan
    {
        public List<RowPlan> Rows { get; } = new List<RowPlan>();
        public List<MissingResource> Missing { get; } = new List<MissingResource>();
        public List<string> Warnings { get; } = new List<string>();
        public int Count(RowStatus s) => Rows.Count(r => r.Status == s);
        public bool CanApply => Rows.Any(r => r.Status == RowStatus.Create || r.Status == RowStatus.Update);
        public string SummaryText => Rows.Count + " row(s): " + Count(RowStatus.Create) + " create, " + Count(RowStatus.Update) + " update, " + Count(RowStatus.Reuse) + " reuse (nothing to do), " + Count(RowStatus.Skip) + " skip, " + Count(RowStatus.Error) + " error.";
    }

    /// <summary>
    /// Validates the table against the document and decides, row by row, what to create, update or reuse. Pure:
    /// works on the catalog read from Revit, never on Revit objects. Re-running the same input produces Reuse rows
    /// (no duplicate views, sheets or viewports): views are found by the row key CausaFixIt stored on them, then by
    /// name; sheets by number; placements by view and sheet.
    /// </summary>
    public static class TablePlanner
    {
        public static TablePlan Plan(SetupTable table, SetupCatalog cat)
        {
            table = table.Normalized();
            var plan = new TablePlan();
            var missing = new Dictionary<string, MissingResource>(StringComparer.OrdinalIgnoreCase);
            void Miss(string kind, string name, int row, bool ambiguous = false)
            {
                string k = kind + "|" + name;
                if (!missing.TryGetValue(k, out var m)) { missing[k] = m = new MissingResource { Kind = kind, Name = name, Ambiguous = ambiguous }; plan.Missing.Add(m); }
                if (!m.Rows.Contains(row)) m.Rows.Add(row);
            }
            var d = table.Defaults;
            var seenKeys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            int n = 0;
            foreach (var input in table.Rows)
            {
                n++;
                if (input.IsEmpty) continue;
                var r = input.Clone();
                var p = new RowPlan { Number = n, Row = r, Key = r.Key };
                plan.Rows.Add(p);
                string R(string kind, string v) => table.Remapped(kind, (v ?? "").Trim());

                if (string.IsNullOrWhiteSpace(r.ViewName)) { p.Errors.Add("ViewName is empty."); p.Status = RowStatus.Error; continue; }
                if (seenKeys.TryGetValue(p.Key, out int first)) { p.Errors.Add("Same view as row " + first + " (each view once; use the same SheetNumber on several rows to put several views on one sheet)."); p.Status = RowStatus.Error; continue; }
                seenKeys[p.Key] = n;

                string mode = CreationModes.Normalize(string.IsNullOrWhiteSpace(r.CreationMode) ? d.CreationMode : r.CreationMode);
                if (mode == null) { p.Errors.Add("Unknown CreationMode '" + r.CreationMode + "' (" + string.Join(", ", CreationModes.All) + ")."); mode = CreationModes.Auto; }
                p.CreationMode = mode;

                // ---- view
                var existing = cat.Views.FirstOrDefault(v => v.SetupRowKey == p.Key) ?? cat.Views.FirstOrDefault(v => v.Name == r.ViewName.Trim())
                               ?? cat.Views.FirstOrDefault(v => string.Equals(v.Name, r.ViewName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing != null) { p.ExistingViewUid = existing.UniqueId; p.Family = existing.Family; }
                bool dup = mode.StartsWith(CreationModes.Duplicate, StringComparison.Ordinal);
                if (existing != null && mode == CreationModes.Create) p.Errors.Add("View '" + r.ViewName + "' already exists: use CreationMode Auto or Reuse.");
                else if (existing == null && mode == CreationModes.Reuse) p.Errors.Add("View '" + r.ViewName + "' does not exist (CreationMode Reuse).");
                else if (existing != null)
                {
                    p.View = ViewAction.Reuse;
                    if (existing.Name != r.ViewName.Trim()) p.Changes.Add("rename view '" + existing.Name + "' → '" + r.ViewName.Trim() + "'");
                    if (dup) p.Notes.Add("already duplicated earlier (not duplicated again)");
                }
                else if (dup || (mode == CreationModes.Auto && !string.IsNullOrWhiteSpace(r.SourceView)))
                {
                    string src = R(ResourceKinds.SourceView, r.SourceView);
                    if (string.IsNullOrWhiteSpace(src)) p.Errors.Add("Duplicating needs a SourceView.");
                    else
                    {
                        var cands = cat.Views.Where(v => v.Name == src).ToList();
                        if (cands.Count == 1) { p.SourceViewUid = cands[0].UniqueId; p.Family = cands[0].Family; p.View = ViewAction.Duplicate; if (!dup) p.CreationMode = CreationModes.Duplicate; p.Changes.Add("duplicate '" + src + "' (" + (p.CreationMode == CreationModes.Auto ? CreationModes.Duplicate : p.CreationMode) + ")"); }
                        else { Miss(ResourceKinds.SourceView, src, n, cands.Count > 1); p.Errors.Add((cands.Count > 1 ? "Several views are named '" : "Source view not found: '") + src + "'."); }
                    }
                }
                else
                {
                    string vt = R(ResourceKinds.ViewType, string.IsNullOrWhiteSpace(r.ViewType) ? d.ViewType : r.ViewType);
                    var type = ResolveViewType(cat, vt, out bool ambiguousType);
                    if (type == null) { Miss(ResourceKinds.ViewType, vt, n, ambiguousType); p.Errors.Add((ambiguousType ? "Ambiguous" : "Unknown") + " view type '" + vt + "' (floor, ceiling and structural plans can be created)."); }
                    else { p.ViewTypeUid = type.UniqueId; p.Family = type.Family; }
                    string lv = R(ResourceKinds.Level, string.IsNullOrWhiteSpace(r.Level) ? d.Level : r.Level);
                    var levels = cat.Levels.Where(l => string.Equals(l.Name, lv, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (string.IsNullOrWhiteSpace(lv)) p.Errors.Add("Creating a view needs a Level (row or default).");
                    else if (levels.Count != 1) { Miss(ResourceKinds.Level, lv, n, levels.Count > 1); p.Errors.Add((levels.Count > 1 ? "Ambiguous level '" : "Level not found: '") + lv + "'."); }
                    else p.LevelUid = levels[0].UniqueId;
                    p.View = ViewAction.Create;
                    if (type != null) p.Changes.Add("create " + type.Family + " '" + r.ViewName.Trim() + "'" + (levels.Count == 1 ? " on " + levels[0].Name : ""));
                }

                // ---- template and scope box
                string tpl = R(ResourceKinds.Template, r.ViewTemplate);
                TemplateInfo template = null;
                if (tpl == SetupTable.ClearToken) { p.TemplateUid = SetupTable.ClearToken; p.Changes.Add("remove view template"); }
                else if (!string.IsNullOrWhiteSpace(tpl))
                {
                    var t = cat.Templates.Where(x => string.Equals(x.Name, tpl, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (t.Count != 1) { Miss(ResourceKinds.Template, tpl, n, t.Count > 1); p.Errors.Add((t.Count > 1 ? "Ambiguous view template '" : "View template not found: '") + tpl + "'."); }
                    else
                    {
                        template = t[0];
                        if (p.Family.HasValue && template.Family.HasValue && template.Family != p.Family) p.Errors.Add("Template '" + tpl + "' is for " + template.Family + " views, the view is a " + p.Family + ".");
                        else if (p.Family.HasValue && !template.Family.HasValue) p.Errors.Add("Template '" + tpl + "' is not a plan template.");
                        else
                        {
                            p.TemplateUid = template.UniqueId;
                            var ev = existing != null ? cat.View(existing.UniqueId) : null;
                            if (ev == null || ev.TemplateUniqueId != template.UniqueId) p.Changes.Add("template '" + template.Name + "'");
                        }
                    }
                }
                string sb = R(ResourceKinds.ScopeBox, r.ScopeBox);
                if (sb == SetupTable.ClearToken) { p.ScopeBoxUid = SetupTable.ClearToken; p.Changes.Add("remove scope box"); }
                else if (!string.IsNullOrWhiteSpace(sb))
                {
                    var s = cat.ScopeBoxes.Where(x => string.Equals(x.Name, sb, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (s.Count != 1) { Miss(ResourceKinds.ScopeBox, sb, n, s.Count > 1); p.Errors.Add((s.Count > 1 ? "Ambiguous scope box '" : "Scope box not found: '") + sb + "'."); }
                    else if (IsSchedule(cat.View(p.ExistingViewUid)) || IsSchedule(cat.View(p.SourceViewUid)))
                        p.Errors.Add("A schedule has no scope box: clear ScopeBox in this row.");
                    else if (template != null && template.ControlsScopeBox)
                        p.Errors.Add("Template '" + template.Name + "' controls the Scope Box, so the row's Scope Box '" + sb + "' would be ignored. Clear ScopeBox in this row, or use a template that does not control it (the shared template is not changed).");
                    else { p.ScopeBoxUid = s[0].UniqueId; p.Changes.Add("scope box '" + s[0].Name + "'"); }
                }
                if (p.CreationMode == CreationModes.DuplicateAsDependent && p.View == ViewAction.Duplicate) p.Notes.Add("dependent view: its template follows the parent view");

                // ---- viewport type
                string vpt = R(ResourceKinds.ViewportType, string.IsNullOrWhiteSpace(r.ViewportType) ? d.ViewportType : r.ViewportType);
                if (!string.IsNullOrWhiteSpace(vpt))
                {
                    var v = cat.ViewportTypes.Where(x => string.Equals(x.Name, vpt, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (v.Count != 1) { Miss(ResourceKinds.ViewportType, vpt, n, v.Count > 1); p.Errors.Add("Viewport type not found: '" + vpt + "'."); }
                    else p.ViewportTypeUid = v[0].UniqueId;
                }
            }

            // ---- sheets: one per number; rows that share a number must agree
            foreach (var g in plan.Rows.Where(r => !string.IsNullOrWhiteSpace(r.Row.SheetNumber)).GroupBy(r => r.Row.SheetNumber.Trim(), StringComparer.Ordinal))
            {
                var rows = g.ToList();
                var names = rows.Select(r => (r.Row.SheetName ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                var tbs = rows.Select(r => table.Remapped(ResourceKinds.TitleBlock, (string.IsNullOrWhiteSpace(r.Row.TitleBlock) ? d.TitleBlock : r.Row.TitleBlock).Trim())).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                string conflict = names.Count > 1 ? "Sheet " + g.Key + " has different names in rows " + string.Join(", ", rows.Select(r => r.Number)) + ": " + string.Join(" / ", names) + "."
                                : tbs.Count > 1 ? "Sheet " + g.Key + " has different title blocks in rows " + string.Join(", ", rows.Select(r => r.Number)) + "." : null;
                var sheet = cat.Sheets.FirstOrDefault(s => s.Number == g.Key);
                TitleBlockInfo tb = null;
                if (sheet == null && conflict == null)
                {
                    if (tbs.Count == 0) conflict = "Creating sheet " + g.Key + " needs a TitleBlock (row or default).";
                    else
                    {
                        tb = ResolveTitleBlock(cat, tbs[0], out bool amb);
                        if (tb == null) { foreach (var r in rows) Miss(ResourceKinds.TitleBlock, tbs[0], r.Number, amb); conflict = (amb ? "Ambiguous title block '" : "Title block not found: '") + tbs[0] + "'."; }
                    }
                }
                foreach (var r in rows)
                {
                    if (conflict != null) { r.Sheet = SheetAction.Error; r.Errors.Add(conflict); continue; }
                    if (sheet != null)
                    {
                        r.Sheet = SheetAction.Reuse; r.ExistingSheetUid = sheet.UniqueId;
                        if (names.Count == 1 && names[0] != sheet.Name && r == rows[0]) r.Changes.Add("rename sheet " + g.Key + " '" + sheet.Name + "' → '" + names[0] + "'");
                    }
                    else
                    {
                        r.Sheet = SheetAction.Create; r.TitleBlockUid = tb.UniqueId;
                        if (r == rows[0]) r.Changes.Add("create sheet " + g.Key + " '" + (names.FirstOrDefault() ?? "") + "'");
                        else r.Notes.Add("on sheet " + g.Key + " created by row " + rows[0].Number);
                    }
                }
            }

            // ---- placement
            foreach (var p in plan.Rows.Where(r => r.Errors.Count == 0))
            {
                string number = (p.Row.SheetNumber ?? "").Trim();
                if (number.Length == 0) { p.Place = PlaceAction.None; continue; }
                var ev = cat.View(p.ExistingViewUid);
                if (ev == null && IsSchedule(cat.View(p.SourceViewUid))) p.IsSchedule = true;   // a duplicated schedule is new and unplaced
                if (ev != null && IsSchedule(ev))
                {
                    // Schedules (not viewports) may appear on several sheets: only the same sheet counts as placed.
                    p.IsSchedule = true;
                    if (ev.PlacedOnSheet.Split(',').Select(x => x.Trim()).Contains(number)) { p.Place = PlaceAction.AlreadyPlaced; p.Notes.Add("schedule already on sheet " + number); continue; }
                }
                else if (ev != null && ev.PlacedOnSheet.Length > 0)
                {
                    if (ev.PlacedOnSheet == number) { p.Place = PlaceAction.AlreadyPlaced; p.Notes.Add("already on sheet " + number); }
                    else { p.Place = PlaceAction.Error; p.Errors.Add("View '" + ev.Name + "' is already placed on sheet " + ev.PlacedOnSheet + " (a view can be on one sheet only): remove it there, or set SheetNumber to " + ev.PlacedOnSheet + "."); }
                    continue;
                }
                p.Place = PlaceAction.Place;
                bool hasX = !string.IsNullOrWhiteSpace(p.Row.ViewportX_mm), hasY = !string.IsNullOrWhiteSpace(p.Row.ViewportY_mm);
                if (hasX || hasY)
                {
                    if (!Num(p.Row.ViewportX_mm, out double x) || !Num(p.Row.ViewportY_mm, out double y)) p.Errors.Add("ViewportX_mm and ViewportY_mm must both be numbers (millimetres).");
                    else { p.XMm = x; p.YMm = y; p.Changes.Add("place on " + number + " at " + x.ToString("0.#", CultureInfo.InvariantCulture) + ", " + y.ToString("0.#", CultureInfo.InvariantCulture) + " mm"); }
                }
                else p.AutoPosition = true;
            }
            Layout(plan, table, cat);

            foreach (var p in plan.Rows)
            {
                if (p.Errors.Count > 0) { p.Status = RowStatus.Error; continue; }
                bool creates = p.View == ViewAction.Create || p.View == ViewAction.Duplicate || p.Sheet == SheetAction.Create;
                p.Status = creates ? RowStatus.Create : p.Changes.Count > 0 ? RowStatus.Update : RowStatus.Reuse;
            }
            plan.Missing.Sort((a, b) => string.Compare(a.Kind + a.Name, b.Kind + b.Name, StringComparison.OrdinalIgnoreCase));
            return plan;
        }

        public static ViewFamilyTypeInfo ResolveViewType(SetupCatalog cat, string name, out bool ambiguous)
        {
            ambiguous = false;
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (Enum.TryParse(name.Replace(" ", ""), true, out PlanFamily fam) && Enum.IsDefined(typeof(PlanFamily), fam))
                return cat.ViewFamilyTypes.FirstOrDefault(t => t.Family == fam);
            if (name.Equals("ReflectedCeilingPlan", StringComparison.OrdinalIgnoreCase) || name.Equals("RCP", StringComparison.OrdinalIgnoreCase))
                return cat.ViewFamilyTypes.FirstOrDefault(t => t.Family == PlanFamily.CeilingPlan);
            var exact = cat.ViewFamilyTypes.Where(t => string.Equals(t.Display, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];
            var byName = cat.ViewFamilyTypes.Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            ambiguous = byName.Count > 1;
            return byName.Count == 1 ? byName[0] : null;
        }

        public static TitleBlockInfo ResolveTitleBlock(SetupCatalog cat, string text, out bool ambiguous)
        {
            ambiguous = false;
            var full = cat.TitleBlocks.Where(t => string.Equals(t.FamilyName + " : " + t.TypeName, text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (full.Count == 1) return full[0];
            var byType = cat.TitleBlocks.Where(t => string.Equals(t.TypeName, text, StringComparison.OrdinalIgnoreCase)).ToList();
            ambiguous = byType.Count > 1;
            return byType.Count == 1 ? byType[0] : null;
        }

        public static bool IsSchedule(ExistingViewInfo v) => v != null && string.Equals(v.ViewType, "Schedule", StringComparison.OrdinalIgnoreCase);

        private static bool Num(string s, out double v) => double.TryParse((s ?? "").Trim().Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        /// <summary>
        /// Automatic positions: a grid inside the title block's usable area (sheet size minus margins and the information
        /// strip), one cell per view without coordinates, skipping cells whose centre is inside a viewport already on the
        /// sheet. The real viewport size is only known after placement: Apply reports views larger than their cell.
        /// </summary>
        private static void Layout(TablePlan plan, SetupTable table, SetupCatalog cat)
        {
            var rules = table.Placement;
            foreach (var g in plan.Rows.Where(r => r.Errors.Count == 0 && r.Place == PlaceAction.Place && r.AutoPosition).GroupBy(r => r.Row.SheetNumber.Trim(), StringComparer.Ordinal))
            {
                var rows = g.ToList();
                var sheet = cat.Sheets.FirstOrDefault(s => s.Number == g.Key);
                var tb = sheet != null ? cat.TitleBlock(sheet.TitleBlockTypeUniqueId) : cat.TitleBlock(rows[0].TitleBlockUid);
                double w = tb != null && tb.WidthMm > 0 ? tb.WidthMm : 841, h = tb != null && tb.HeightMm > 0 ? tb.HeightMm : 594;
                if (tb == null || tb.WidthMm <= 0) plan.Warnings.Add("Sheet " + g.Key + ": the title block size is unknown; the layout assumes A1 (841 × 594 mm).");
                double x0 = rules.MarginLeftMm, x1 = w - rules.MarginRightMm - rules.TitleStripRightMm, y0 = rules.MarginBottomMm, y1 = h - rules.MarginTopMm;
                if (x1 - x0 < 50 || y1 - y0 < 50) { x0 = 10; x1 = w - 10; y0 = 10; y1 = h - 10; }
                var occupied = sheet == null ? new List<double[]>() : cat.Viewports.Where(v => v.SheetUniqueId == sheet.UniqueId && v.BoxMm != null).Select(v => v.BoxMm).ToList();
                int count = rows.Count;
                for (int extra = 0; extra < 20; extra++)
                {
                    int cells = count + extra;
                    int cols = (int)Math.Ceiling(Math.Sqrt(cells * (x1 - x0) / (y1 - y0)));
                    cols = Math.Max(1, cols);
                    int nrows = (int)Math.Ceiling((double)cells / cols);
                    double cw = (x1 - x0) / cols, ch = (y1 - y0) / nrows;
                    var free = new List<(double x, double y)>();
                    for (int r = 0; r < nrows; r++)
                        for (int c = 0; c < cols; c++)
                        {
                            double cx = x0 + cw * (c + 0.5), cy = y1 - ch * (r + 0.5);
                            if (!occupied.Any(b => cx >= b[0] && cx <= b[2] && cy >= b[1] && cy <= b[3])) free.Add((cx, cy));
                        }
                    if (free.Count < count) continue;
                    for (int i = 0; i < count; i++)
                    {
                        rows[i].XMm = free[i].x; rows[i].YMm = free[i].y;
                        rows[i].Changes.Add("place on " + g.Key + " (auto, cell " + (i + 1) + " of " + count + ", about " + cw.ToString("0") + " × " + ch.ToString("0") + " mm)");
                    }
                    break;
                }
                foreach (var r in rows.Where(r => !r.XMm.HasValue)) r.Errors.Add("No free space on sheet " + g.Key + " for an automatic position: give ViewportX_mm / ViewportY_mm.");
            }
        }
    }
}
