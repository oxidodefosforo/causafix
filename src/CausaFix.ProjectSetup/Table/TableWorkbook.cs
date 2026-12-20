using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CausaFix.Core.Xlsx;
using CausaFix.ProjectSetup.Model;

namespace CausaFix.ProjectSetup.Table
{
    /// <summary>Names of the project's resources, written to the workbook as dropdown lists ("Export Project Lists").</summary>
    public sealed class ProjectLists
    {
        public List<string> ViewTypes { get; } = new List<string>();
        public List<string> Levels { get; } = new List<string>();
        public List<string> Templates { get; } = new List<string>();
        public List<string> ScopeBoxes { get; } = new List<string>();
        public List<string> TitleBlocks { get; } = new List<string>();
        public List<string> ViewportTypes { get; } = new List<string>();
        public List<string> Views { get; } = new List<string>();

        public static ProjectLists From(SetupCatalog c)
        {
            var l = new ProjectLists();
            l.ViewTypes.AddRange(new[] { "FloorPlan", "CeilingPlan", "StructuralPlan" });
            l.ViewTypes.AddRange(c.ViewFamilyTypes.Select(t => t.Name).Distinct().OrderBy(n => n));
            l.Levels.AddRange(c.Levels.OrderBy(x => x.Elevation).Select(x => x.Name));
            l.Templates.AddRange(c.Templates.Select(t => t.Name).OrderBy(n => n));
            l.ScopeBoxes.AddRange(c.ScopeBoxes.Select(t => t.Name).OrderBy(n => n));
            l.TitleBlocks.AddRange(c.TitleBlocks.Select(t => t.FamilyName + " : " + t.TypeName).OrderBy(n => n));
            l.ViewportTypes.AddRange(c.ViewportTypes.Select(t => t.Name).OrderBy(n => n));
            l.Views.AddRange(c.Views.Select(v => v.Name).Distinct().OrderBy(n => n));
            return l;
        }
    }

    public sealed class WorkbookReadResult
    {
        public SetupTable Table { get; set; }
        public List<string> Warnings { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// The Excel side of "Project Setup › From Excel…": the template (with dropdowns from the project's resources) and
    /// the reader. Sheet "Setup" holds the rows: the five core columns first, then the optional ones. Sheet "Defaults"
    /// holds the window defaults. No Excel installation is needed (own XLSX reader/writer).
    /// </summary>
    public static class TableWorkbook
    {
        public const string SetupSheet = "Setup", DefaultsSheet = "Defaults", ListsSheet = "Lists", HelpSheet = "Help";
        public static readonly string[] CoreColumns = { "ViewName", "ViewTemplate", "ScopeBox", "SheetName", "SheetNumber" };
        public static readonly string[] OptionalColumns = { "ViewType", "Level", "TitleBlock", "SourceView", "CreationMode", "ViewportType", "DetailNumber", "ViewportX_mm", "ViewportY_mm", "RowId" };
        public const int MaxRows = 2000;

        private static readonly XStyle Head = new XStyle { Bold = true, FillRgb = "FF23394D", FontRgb = "FFFFFFFF", ThinBorder = true };
        private static readonly XStyle OptHead = new XStyle { Bold = true, FillRgb = "FF5A6B78", FontRgb = "FFFFFFFF", ThinBorder = true };
        private static readonly XStyle TextCell = new XStyle { NumFmtId = 49, ThinBorder = true, Locked = false };   // "@": text, keeps leading zeros

        public static XWorkbook Template(ProjectLists lists, SetupTable sample = null)
        {
            lists = lists ?? new ProjectLists();
            var wb = new XWorkbook();
            var setup = new XSheet(SetupSheet) { FrozenRows = 1, TabColorRgb = "FF0E7C86" };
            var cols = CoreColumns.Concat(OptionalColumns).ToArray();
            for (int c = 0; c < cols.Length; c++)
            {
                setup.Set(1, c + 1, XCell.Str(cols[c], c < CoreColumns.Length ? Head : OptHead));
                setup.ColumnWidths[c + 1] = c < CoreColumns.Length ? 26 : 18;
                for (int r = 2; r <= 200; r++) setup.Set(r, c + 1, XCell.Empty(TextCell));
            }
            var rows = sample?.Rows ?? new List<SetupRow>
            {
                new SetupRow { ViewName = "E-GF-LIGHTING", ViewTemplate = "E-LIGHTING", ScopeBox = "BUILDING-A", SheetName = "GROUND FLOOR LIGHTING", SheetNumber = "E-0G-01" },
                new SetupRow { ViewName = "E-GF-POWER", ViewTemplate = "E-POWER", ScopeBox = "BUILDING-A", SheetName = "GROUND FLOOR POWER", SheetNumber = "E-0G-02" },
            };
            int row = 2;
            foreach (var r in rows) { WriteRow(setup, row++, r); }
            setup.AutoFilterRange = "A1:" + CellRef.ColumnName(cols.Length) + "1";
            wb.Sheets.Add(setup);

            var defaults = new XSheet(DefaultsSheet) { TabColorRgb = "FF5B4B8A" };
            defaults.Set(1, 1, XCell.Str("Setting", Head)); defaults.Set(1, 2, XCell.Str("Value", Head)); defaults.Set(1, 3, XCell.Str("Used when", Head));
            var d = sample?.Defaults ?? new SetupDefaults { Level = lists.Levels.FirstOrDefault() ?? "", TitleBlock = lists.TitleBlocks.FirstOrDefault() ?? "" };
            var defRows = new[]
            {
                ("ViewType", d.ViewType, "creating a view: FloorPlan, CeilingPlan, StructuralPlan or a view type name"),
                ("Level", d.Level, "creating a plan view"),
                ("TitleBlock", d.TitleBlock, "creating a sheet (Family : Type)"),
                ("CreationMode", d.CreationMode, "Auto = reuse the view if it exists, else create; Create; Reuse; Duplicate; DuplicateWithDetailing; DuplicateAsDependent"),
                ("ViewportType", d.ViewportType, "placing a view (blank = Revit default)"),
            };
            for (int i = 0; i < defRows.Length; i++)
            {
                defaults.Set(i + 2, 1, XCell.Str(defRows[i].Item1));
                defaults.Set(i + 2, 2, XCell.Str(defRows[i].Item2 ?? "", TextCell));
                defaults.Set(i + 2, 3, XCell.Str(defRows[i].Item3));
            }
            defaults.ColumnWidths[1] = 16; defaults.ColumnWidths[2] = 40; defaults.ColumnWidths[3] = 90;
            wb.Sheets.Add(defaults);

            var listSheet = new XSheet(ListsSheet) { State = XSheetState.Hidden };
            var lists7 = new[] { ("ViewTypes", lists.ViewTypes), ("Levels", lists.Levels), ("Templates", lists.Templates), ("ScopeBoxes", lists.ScopeBoxes), ("TitleBlocks", lists.TitleBlocks), ("ViewportTypes", lists.ViewportTypes), ("Views", lists.Views), ("CreationModes", CreationModes.All.ToList()) };
            var rangeOf = new Dictionary<string, string>();
            for (int c = 0; c < lists7.Length; c++)
            {
                listSheet.Set(1, c + 1, XCell.Str(lists7[c].Item1, Head));
                var items = lists7[c].Item2;
                for (int i = 0; i < items.Count; i++) listSheet.Set(i + 2, c + 1, XCell.Str(items[i]));
                string col = CellRef.ColumnName(c + 1);
                if (items.Count > 0) rangeOf[lists7[c].Item1] = ListsSheet + "!$" + col + "$2:$" + col + "$" + (items.Count + 1);
            }
            wb.Sheets.Add(listSheet);

            void Drop(int colIndex, string list, string prompt, XSheet sh = null, string range = null)
            {
                if (!rangeOf.TryGetValue(list, out string f)) return;
                string colName = CellRef.ColumnName(colIndex);
                (sh ?? setup).Validations.Add(new XDataValidationList { Range = range ?? colName + "2:" + colName + MaxRows, Formula = f, Strict = false, Prompt = prompt });
            }
            int Col(string name) => Array.IndexOf(cols, name) + 1;
            Drop(Col("ViewTemplate"), "Templates", "View template of this project (or " + SetupTable.ClearToken + ")");
            Drop(Col("ScopeBox"), "ScopeBoxes", "Scope Box of this project (or " + SetupTable.ClearToken + ")");
            Drop(Col("ViewType"), "ViewTypes", "Blank = default");
            Drop(Col("Level"), "Levels", "Blank = default");
            Drop(Col("TitleBlock"), "TitleBlocks", "Blank = default");
            Drop(Col("SourceView"), "Views", "View to duplicate");
            Drop(Col("CreationMode"), "CreationModes", "Blank = default (Auto)");
            Drop(Col("ViewportType"), "ViewportTypes", "Blank = default");
            Drop(2, "ViewTypes", "", defaults, "B2:B2");
            Drop(2, "Levels", "", defaults, "B3:B3");
            Drop(2, "TitleBlocks", "", defaults, "B4:B4");
            Drop(2, "CreationModes", "", defaults, "B5:B5");
            Drop(2, "ViewportTypes", "", defaults, "B6:B6");

            var help = new XSheet(HelpSheet);
            var lines = new[]
            {
                "CausaFixIt Project Setup — workbook",
                "",
                "Sheet 'Setup': one row per view. The five dark columns are the normal workflow; the grey ones are optional overrides.",
                "ViewName: view to create or configure. ViewTemplate / ScopeBox: names in this project. SheetName / SheetNumber: destination sheet (the number is text: leading zeros are kept).",
                "Several rows with the same SheetNumber place several views on one sheet (their SheetName and TitleBlock must agree).",
                "Blank cell = leave unchanged on an existing view or sheet. Type " + SetupTable.ClearToken + " to remove a template or scope box.",
                "ViewportX_mm / ViewportY_mm: viewport centre in sheet coordinates, millimetres from the sheet origin (0,0), which is the lower-left corner for standard title blocks. Blank = automatic layout.",
                "CreationMode: Auto (reuse the view if it exists, else create), Create, Reuse, Duplicate, DuplicateWithDetailing, DuplicateAsDependent (with SourceView).",
                "Sheet 'Defaults': used when a row leaves ViewType, Level, TitleBlock, CreationMode or ViewportType blank.",
                "Re-importing the same workbook does not duplicate views, sheets or viewports.",
            };
            for (int i = 0; i < lines.Length; i++) help.Set(i + 1, 1, XCell.Str(lines[i], i == 0 ? new XStyle { Bold = true, FontSize = 12 } : null));
            help.ColumnWidths[1] = 150;
            wb.Sheets.Add(help);
            return wb;
        }

        private static void WriteRow(XSheet sh, int row, SetupRow r)
        {
            var v = new[] { r.ViewName, r.ViewTemplate, r.ScopeBox, r.SheetName, r.SheetNumber, r.ViewType, r.Level, r.TitleBlock, r.SourceView, r.CreationMode, r.ViewportType, r.DetailNumber, r.ViewportX_mm, r.ViewportY_mm, r.RowId };
            for (int c = 0; c < v.Length; c++) sh.Set(row, c + 1, XCell.Str(v[c] ?? "", TextCell));
        }

        public static void Save(XWorkbook wb, string path)
        {
            string tmp = path + ".tmp";
            using (var fs = File.Create(tmp)) XlsxWriter.Write(wb, fs);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Reads the Setup and Defaults sheets. Columns are found by header name (any order, case-insensitive).</summary>
        public static WorkbookReadResult Read(XWorkbook wb)
        {
            var res = new WorkbookReadResult { Table = new SetupTable() };
            var sh = wb.Find(SetupSheet) ?? wb.Sheets.FirstOrDefault(s => s.State == XSheetState.Visible);
            if (sh == null) { res.Errors.Add("The workbook has no '" + SetupSheet + "' sheet."); return res; }
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = 1; c <= sh.MaxColumn; c++)
            {
                string h = sh.GetText(1, c).Trim();
                if (h.Length > 0 && !map.ContainsKey(h)) map[h] = c;
            }
            var missing = CoreColumns.Where(c => !map.ContainsKey(c)).ToList();
            if (missing.Count > 0) { res.Errors.Add("Sheet '" + sh.Name + "' is missing the column(s): " + string.Join(", ", missing) + ". Download the template to see the expected header row."); return res; }
            foreach (var unknown in map.Keys.Where(k => !CoreColumns.Contains(k, StringComparer.OrdinalIgnoreCase) && !OptionalColumns.Contains(k, StringComparer.OrdinalIgnoreCase)))
                res.Warnings.Add("Column '" + unknown + "' is not used.");

            string Text(int row, string col, bool numberWarning = false)
            {
                if (!map.TryGetValue(col, out int c)) return string.Empty;
                var cell = sh.Get(row, c);
                if (cell == null) return string.Empty;
                if (cell.Kind == XCellKind.Number)
                {
                    string t = cell.Number.ToString("0.##########", CultureInfo.InvariantCulture);
                    if (numberWarning) res.Warnings.Add("Row " + row + ": " + col + " '" + t + "' is stored as a number in Excel; leading zeros may have been lost. Format the column as Text.");
                    return t;
                }
                return (cell.AsText() ?? string.Empty).Trim();
            }
            for (int r = 2; r <= Math.Min(sh.MaxRow, MaxRows); r++)
            {
                var row = new SetupRow
                {
                    ViewName = Text(r, "ViewName"), ViewTemplate = Text(r, "ViewTemplate"), ScopeBox = Text(r, "ScopeBox"), SheetName = Text(r, "SheetName"),
                    SheetNumber = Text(r, "SheetNumber", true), ViewType = Text(r, "ViewType"), Level = Text(r, "Level"), TitleBlock = Text(r, "TitleBlock"),
                    SourceView = Text(r, "SourceView"), CreationMode = Text(r, "CreationMode"), ViewportType = Text(r, "ViewportType"), DetailNumber = Text(r, "DetailNumber", true),
                    ViewportX_mm = Text(r, "ViewportX_mm"), ViewportY_mm = Text(r, "ViewportY_mm"), RowId = Text(r, "RowId")
                };
                if (!row.IsEmpty) res.Table.Rows.Add(row);
            }
            if (sh.MaxRow > MaxRows) res.Warnings.Add("Only the first " + (MaxRows - 1) + " rows were read.");

            var def = wb.Find(DefaultsSheet);
            if (def != null)
            {
                for (int r = 2; r <= def.MaxRow; r++)
                {
                    string k = def.GetText(r, 1).Trim(), v = def.GetText(r, 2).Trim();
                    switch (k.ToLowerInvariant())
                    {
                        case "viewtype": res.Table.Defaults.ViewType = v; break;
                        case "level": res.Table.Defaults.Level = v; break;
                        case "titleblock": res.Table.Defaults.TitleBlock = v; break;
                        case "creationmode": res.Table.Defaults.CreationMode = v.Length > 0 ? v : "Auto"; break;
                        case "viewporttype": res.Table.Defaults.ViewportType = v; break;
                    }
                }
            }
            if (res.Table.Rows.Count == 0) res.Errors.Add("Sheet '" + sh.Name + "' has no rows.");
            return res;
        }
    }
}
