using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Core.Profiles;
using CausaFix.Core.Xlsx;
using CausaFix.ProjectSetup.Model;
using CausaFix.ProjectSetup.Table;

namespace CausaFix.Core.Tests
{
    internal static class TableData
    {
        public static SetupCatalog Catalog()
        {
            var c = SetupData.Catalog(3);
            c.ScopeBoxes.Add(new NamedRef { UniqueId = "sb-gf", Name = "SB-GF" });
            c.ScopeBoxes.Add(new NamedRef { UniqueId = "sb-l1", Name = "SB-L01" });
            c.Templates.Add(new TemplateInfo { UniqueId = "tpl-sb", Name = "E - Scoped", Family = PlanFamily.FloorPlan, ControlsScopeBox = true });
            c.ViewportTypes.Add(new NamedRef { UniqueId = "vpt-title", Name = "Title w Line" });
            return c;
        }

        public static SetupRow Row(string view, string sheetNo, string sheetName = "GROUND FLOOR LIGHTING", string tpl = "E - Lighting", string sb = "") =>
            new SetupRow { ViewName = view, ViewTemplate = tpl, ScopeBox = sb, SheetNumber = sheetNo, SheetName = sheetName };

        public static SetupTable Table(params SetupRow[] rows)
        {
            var t = new SetupTable { Name = "T" };
            t.Defaults.Level = "Ground Floor"; t.Defaults.TitleBlock = "TB : A1";
            t.Rows.AddRange(rows);
            return t;
        }
    }

    public static class ProjectSetupTableTests
    {
        [Test]
        public static void Table_NewRowsCreateViewSheetAndAutoPlacement()
        {
            var cat = TableData.Catalog();
            var plan = TablePlanner.Plan(TableData.Table(TableData.Row("E-GF-LIGHTING", "E-0101", sb: "SB-GF"), TableData.Row("E-GF-POWER", "E-0101", tpl: "E - Power")), cat);
            Assert.Equal(2, plan.Count(RowStatus.Create));
            var r = plan.Rows[0];
            Assert.True(r.View == ViewAction.Create && r.Sheet == SheetAction.Create && r.Place == PlaceAction.Place);
            Assert.Equal("vft-fp", r.ViewTypeUid); Assert.Equal("lvl-0", r.LevelUid); Assert.Equal("tpl-ltg", r.TemplateUid); Assert.Equal("sb-gf", r.ScopeBoxUid); Assert.Equal("tb-a1", r.TitleBlockUid);
            Assert.True(r.XMm.HasValue && plan.Rows[1].XMm.HasValue);
            Assert.True(r.XMm != plan.Rows[1].XMm || r.YMm != plan.Rows[1].YMm, "two views on one sheet get two cells");
            Assert.True(r.XMm > 25 && r.XMm < 841 - 15 - 180, "inside the usable area");
            Assert.Contains("on sheet E-0101 created by row 1", plan.Rows[1].Summary);
        }

        [Test]
        public static void Table_ReimportReusesWithoutDuplicates()
        {
            var cat = TableData.Catalog();
            var table = TableData.Table(TableData.Row("E-GF-LIGHTING", "E-0101"));
            // what the first run created
            cat.Views.Add(new ExistingViewInfo { UniqueId = "v1", Name = "E-GF-LIGHTING", Family = PlanFamily.FloorPlan, TemplateUniqueId = "tpl-ltg", PlacedOnSheet = "E-0101", SetupRowKey = "view:E-GF-LIGHTING" });
            cat.Sheets.Add(new ExistingSheetInfo { UniqueId = "s1", Number = "E-0101", Name = "GROUND FLOOR LIGHTING", TitleBlockTypeUniqueId = "tb-a1" });
            var plan = TablePlanner.Plan(table, cat);
            var r = plan.Rows.Single();
            Assert.Equal(RowStatus.Reuse, r.Status);
            Assert.True(r.View == ViewAction.Reuse && r.Sheet == SheetAction.Reuse && r.Place == PlaceAction.AlreadyPlaced);
            Assert.False(plan.CanApply);
        }

        [Test]
        public static void Table_RenamedViewFoundByStoredKeyIsUpdated()
        {
            var cat = TableData.Catalog();
            cat.Views.Add(new ExistingViewInfo { UniqueId = "v1", Name = "Old name", Family = PlanFamily.FloorPlan, TemplateUniqueId = "tpl-ltg", SetupRowKey = "row:7" });
            var row = TableData.Row("E-GF-LIGHTING", ""); row.RowId = "7";
            var plan = TablePlanner.Plan(TableData.Table(row), cat);
            Assert.Equal(RowStatus.Update, plan.Rows[0].Status);
            Assert.Equal("v1", plan.Rows[0].ExistingViewUid);
            Assert.Contains("rename view 'Old name'", plan.Rows[0].Summary);
        }

        [Test]
        public static void Table_SheetConflictsAndDuplicatesAreErrorsOtherRowsStay()
        {
            var cat = TableData.Catalog();
            var plan = TablePlanner.Plan(TableData.Table(
                TableData.Row("A", "E-01", "NAME ONE"),
                TableData.Row("B", "E-01", "NAME TWO"),
                TableData.Row("A", "E-02"),
                TableData.Row("C", "E-03")), cat);
            Assert.Equal(RowStatus.Error, plan.Rows[0].Status);
            Assert.Equal(RowStatus.Error, plan.Rows[1].Status);
            Assert.Contains("different names", plan.Rows[0].Summary);
            Assert.Contains("Same view as row 1", plan.Rows[2].Summary);
            Assert.Equal(RowStatus.Create, plan.Rows[3].Status);
            Assert.True(plan.CanApply);
        }

        [Test]
        public static void Table_TemplateControllingScopeBoxIsReported()
        {
            var plan = TablePlanner.Plan(TableData.Table(TableData.Row("A", "E-01", tpl: "E - Scoped", sb: "SB-GF")), TableData.Catalog());
            Assert.Equal(RowStatus.Error, plan.Rows[0].Status);
            Assert.Contains("controls the Scope Box", plan.Rows[0].Summary);
        }

        [Test]
        public static void Table_MissingResourcesCanBeRemapped()
        {
            var cat = TableData.Catalog();
            var t = TableData.Table(TableData.Row("A", "E-01", tpl: "ELEC LIGHTING"), TableData.Row("B", "E-02", tpl: "ELEC LIGHTING", sb: "Zone GF"));
            var plan = TablePlanner.Plan(t, cat);
            Assert.Equal(2, plan.Missing.Count);
            var tm = plan.Missing.First(m => m.Kind == ResourceKinds.Template);
            Assert.Equal(2, tm.Rows.Count);
            t.SetRemap(ResourceKinds.Template, "ELEC LIGHTING", "E - Lighting");
            t.SetRemap(ResourceKinds.ScopeBox, "Zone GF", "SB-GF");
            plan = TablePlanner.Plan(t, cat);
            Assert.Equal(0, plan.Missing.Count);
            Assert.Equal(2, plan.Count(RowStatus.Create));
            Assert.Equal("tpl-ltg", plan.Rows[1].TemplateUid);
            Assert.Equal("sb-gf", plan.Rows[1].ScopeBoxUid);
        }

        [Test]
        public static void Table_ViewOnOtherSheetAndBadCoordinatesAreErrors()
        {
            var cat = TableData.Catalog();
            cat.Views.Add(new ExistingViewInfo { UniqueId = "v1", Name = "A", Family = PlanFamily.FloorPlan, PlacedOnSheet = "X-99" });
            var b = TableData.Row("B", "E-02"); b.ViewportX_mm = "abc"; b.ViewportY_mm = "100";
            var c = TableData.Row("C", "E-03"); c.ViewportX_mm = "420,5"; c.ViewportY_mm = "300";
            var plan = TablePlanner.Plan(TableData.Table(TableData.Row("A", "E-01"), b, c), cat);
            Assert.Contains("already placed on sheet X-99", plan.Rows[0].Summary);
            Assert.Equal(RowStatus.Error, plan.Rows[1].Status);
            Assert.Near(420.5, plan.Rows[2].XMm.Value, 1e-9);
            Assert.False(plan.Rows[2].AutoPosition);
        }

        [Test]
        public static void Table_DuplicateModeNeedsSourceView()
        {
            var cat = TableData.Catalog();
            cat.Views.Add(new ExistingViewInfo { UniqueId = "src", Name = "Base GF", Family = PlanFamily.FloorPlan });
            var a = TableData.Row("A", ""); a.CreationMode = "duplicate as dependent"; a.SourceView = "Base GF"; a.ViewTemplate = "";
            var b = TableData.Row("B", ""); b.CreationMode = "Duplicate";
            var c = TableData.Row("C", ""); c.CreationMode = "Reuse";
            var plan = TablePlanner.Plan(TableData.Table(a, b, c), cat);
            Assert.Equal(ViewAction.Duplicate, plan.Rows[0].View);
            Assert.Equal(CreationModes.DuplicateAsDependent, plan.Rows[0].CreationMode);
            Assert.Equal("src", plan.Rows[0].SourceViewUid);
            Assert.Contains("SourceView", plan.Rows[1].Summary);
            Assert.Contains("does not exist", plan.Rows[2].Summary);
        }

        [Test]
        public static void Table_ExistingViewportBlocksAutoCell()
        {
            var cat = TableData.Catalog();
            cat.Sheets.Add(new ExistingSheetInfo { UniqueId = "s1", Number = "E-01", Name = "N", TitleBlockTypeUniqueId = "tb-a1" });
            cat.Viewports.Add(new ExistingViewportInfo { UniqueId = "vp", SheetUniqueId = "s1", ViewUniqueId = "x", BoxMm = new[] { 0.0, 0, 841, 594 } });
            var plan = TablePlanner.Plan(TableData.Table(TableData.Row("A", "E-01", "N")), cat);
            Assert.Equal(RowStatus.Error, plan.Rows[0].Status);
            Assert.Contains("No free space", plan.Rows[0].Summary);
        }

        [Test]
        public static void Table_SchedulesCanBeOnSeveralSheets()
        {
            var cat = TableData.Catalog();
            cat.Views.Add(new ExistingViewInfo { UniqueId = "sch", Name = "Lighting Fixture Schedule", ViewType = "Schedule", PlacedOnSheet = "E-90" });
            var a = TableData.Row("Lighting Fixture Schedule", "E-91", tpl: "");
            var b = TableData.Row("Lighting Fixture Schedule", "E-90", tpl: ""); b.RowId = "again";
            var plan = TablePlanner.Plan(TableData.Table(a, b), cat);
            Assert.Equal(PlaceAction.Place, plan.Rows[0].Place);
            Assert.True(plan.Rows[0].IsSchedule);
            Assert.Equal(PlaceAction.AlreadyPlaced, plan.Rows[1].Place);
        }

        [Test]
        public static void Workbook_TemplateRoundTripKeepsLeadingZerosAndDefaults()
        {
            var cat = TableData.Catalog();
            var t = TableData.Table(TableData.Row("E-GF-LIGHTING", "0101", sb: "SB-GF"));
            t.Rows[0].ViewportX_mm = "200";
            t.Defaults.ViewportType = "Title w Line";
            var wb = TableWorkbook.Template(ProjectLists.From(cat), t);
            var ms = new MemoryStream();
            XlsxWriter.Write(wb, ms);
            ms.Position = 0;
            var res = TableWorkbook.Read(XlsxReader.Load(ms));
            Assert.Equal(0, res.Errors.Count);
            var r = res.Table.Rows.Single();
            Assert.Equal("0101", r.SheetNumber);
            Assert.Equal("SB-GF", r.ScopeBox);
            Assert.Equal("200", r.ViewportX_mm);
            Assert.Equal("Ground Floor", res.Table.Defaults.Level);
            Assert.Equal("Title w Line", res.Table.Defaults.ViewportType);
            Assert.True(wb.Sheets.Any(s => s.Name == "Lists" && s.State != XSheetState.Visible));
        }

        [Test]
        public static void Workbook_EmptyTemplateHasExampleRowsAndValidations()
        {
            var wb = TableWorkbook.Template(ProjectLists.From(TableData.Catalog()), null);
            var res = TableWorkbook.Read(wb);
            Assert.Equal(0, res.Errors.Count);
            Assert.True(res.Table.Rows.Any(r => r.ViewName == "E-GF-LIGHTING"));
            Assert.True(wb.Sheets.First(s => s.Name == "Setup").Validations.Count > 0);
        }

        [Test]
        public static void Workbook_NumericSheetNumberWarns()
        {
            var wb = new XWorkbook();
            var s = new XSheet("Setup"); wb.Sheets.Add(s);
            string[] h = { "ViewName", "SheetNumber", "ViewTemplate", "ScopeBox", "SheetName" };
            for (int i = 0; i < h.Length; i++) s.Set(1, i + 1, XCell.Str(h[i]));
            s.Set(2, 1, XCell.Str("A")); s.Set(2, 2, XCell.Num(101));
            var res = TableWorkbook.Read(wb);
            Assert.Equal(0, res.Errors.Count);
            var bad = new XWorkbook(); var b = new XSheet("Setup"); bad.Sheets.Add(b); b.Set(1, 1, XCell.Str("ViewName"));
            Assert.Contains("missing the column", TableWorkbook.Read(bad).Errors.Single());
            Assert.Equal("101", res.Table.Rows[0].SheetNumber);
            Assert.True(res.Warnings.Any(w => w.Contains("leading zeros")));
        }

        [Test]
        public static void Profiles_SaveLoadRenameDuplicateImportExport()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cfx-tp-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ToolProfileStore<SetupTable>(dir, SetupTable.ProfileKind, SetupTable.CurrentFormat);
                var t = TableData.Table(TableData.Row("A", "0001")); t.Name = "Hospital";
                t.SetRemap(ResourceKinds.Template, "X", "E - Lighting");
                store.Save(t, false);
                Assert.True(store.Exists("Hospital"));
                var back = store.Load("Hospital");
                Assert.Equal("0001", back.Rows[0].SheetNumber);
                Assert.Equal(SetupTable.ProfileKind, back.Kind);
                Assert.Equal(1, back.Remaps.Count);
                store.Duplicate("Hospital", "Hospital copy", p => p.Clone());
                store.Rename("Hospital copy", "Clinic");
                Assert.True(store.Names(new List<string>()).SequenceEqual(new[] { "Clinic", "Hospital" }));
                string file = Path.Combine(dir, "export.json.txt");
                store.Export(back, file);
                Assert.Equal("Hospital", store.ReadFile(file).Name);
                bool threw = false;
                try { store.Save(t, false); } catch (Exception) { threw = true; }
                Assert.True(threw, "no silent overwrite");
                // a profile of another kind is refused
                File.WriteAllText(file, File.ReadAllText(file).Replace("\"ProjectSetup\"", "\"RoomZoneData\""));
                threw = false;
                try { store.ReadFile(file); } catch (Exception) { threw = true; }
                Assert.True(threw, "kind is checked");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Test]
        public static void TableVm_ValidateRemapApplyAndSaveProfile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cfx-tv-" + Guid.NewGuid().ToString("N"));
            try
            {
                var gw = new FakeTableGateway { Catalog = TableData.Catalog() };
                var dlg = new FakeTableDialogs { PromptAnswer = "Mine" };
                var vm = new TableSetupViewModel(gw, dlg, dir, SetupSource.Profile);
                vm.InitializeAsync().GetAwaiter().GetResult();
                vm.Rows.Add(TableData.Row("A", "E-01", tpl: "Unknown tpl"));
                vm.ValidateCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal(1, vm.Remaps.Count);
                Assert.False(vm.ApplyCommand.CanExecute(null));
                vm.Remaps[0].To = "E - Lighting";
                vm.ApplyRemapsCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal(0, vm.Remaps.Count);
                Assert.True(vm.ApplyCommand.CanExecute(null));
                vm.ApplyCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal(1, gw.Applied);
                vm.SaveProfileCommand.Execute(null);
                Assert.True(vm.Profiles.Contains("Mine"));
                var p = new ToolProfileStore<SetupTable>(dir, SetupTable.ProfileKind, SetupTable.CurrentFormat).Load("Mine");
                Assert.Equal("E - Lighting", p.Remaps.Single().To);
                // editing invalidates the plan
                vm.AddRowCommand.Execute(null);
                Assert.False(vm.ApplyCommand.CanExecute(null));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    internal sealed class FakeTableGateway : ITableSetupGateway
    {
        public SetupCatalog Catalog;
        public int Applied;
        public Task<SetupCatalog> ReadCatalog() => Task.FromResult(Catalog);
        public Task<TableApplyResult> Apply(TablePlan plan, SetupTable table)
        {
            Applied++;
            var res = new TableApplyResult { Committed = true };
            foreach (var r in plan.Rows.Where(x => x.Status == RowStatus.Create || x.Status == RowStatus.Update)) res.Rows.Add(new TableRowResult { Number = r.Number, Done = true, Message = "ok" });
            return Task.FromResult(res);
        }
        public Task Show(string uniqueId) => Task.CompletedTask;
    }

    internal sealed class FakeTableDialogs : ITableDialogs
    {
        public string PromptAnswer;
        public List<string> Messages = new List<string>();
        public bool Confirm(string title, string message) => true;
        public void Info(string title, string message) => Messages.Add(message);
        public void Error(string title, string message) => Messages.Add("ERROR " + message);
        public string Prompt(string title, string label, string defaultValue) => PromptAnswer ?? defaultValue;
        public string PickOpen(string title, string filter) => null;
        public string PickSave(string title, string filter, string suggestedName) => null;
        public int Choose(string title, string message, params string[] options) => 0;
    }
}
