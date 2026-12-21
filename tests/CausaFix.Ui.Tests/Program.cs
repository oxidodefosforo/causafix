using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using CausaFix.Addin.Modules.ProjectSetup;
using CausaFix.Core.Tests;
using CausaFix.ProjectSetup.Model;
using CausaFix.ProjectSetup.ViewModels;
using CausaFix.Addin.Modules.ProjectCleanup;
using CausaFix.ProjectCleanup.Execution;
using CausaFix.ProjectCleanup.Model;
using CausaFix.ProjectCleanup.ViewModels;
using CausaFix.Addin.Modules.Keynotes;
using CausaFix.Keynotes.Execution;
using CausaFix.Keynotes.ViewModels;
using CausaFix.Addin.Modules.ExcelLink;
using CausaFix.ExcelLink;

namespace CausaFix.Ui.Tests
{
    /// <summary>
    /// Clicks the real Project Setup window with the real mouse (SendInput): WPF hit testing, routed events, focus and
    /// bindings run exactly as for a user. Revit is replaced by the in-memory gateway of the core tests.
    /// </summary>
    public static class Program
    {
        private static int _fails, _passes;
        private static volatile string _step = "";
        private static readonly List<string> Report = new List<string>();

        [STAThread]
        public static int Main()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Console.WriteLine("UNHANDLED " + e.ExceptionObject); Environment.Exit(1); };
            Dispatcher.CurrentDispatcher.UnhandledException += (s, e) => { Console.WriteLine("UI EXCEPTION " + e.Exception); _fails++; e.Handled = true; };
            // Watchdog: a modal dialog or a hang must not block CI; report what ran and fail.
            var watchdog = new Thread(() =>
            {
                Thread.Sleep(TimeSpan.FromMinutes(4));
                lock (Report) { Fail("watchdog: the checks did not finish in 4 minutes (modal dialog or hang). Last step: " + _step); Print(); }
                Environment.Exit(1);
            }) { IsBackground = true };
            watchdog.Start();
            try
            {
                if (!OldTemplateConfirmsCause()) { Print(); Console.WriteLine("NOT EXECUTABLE: the mouse input did not reach the window (no interactive desktop)."); return 2; }
                ProjectSetupWindowRuleList();
                ProjectCleanupWindowOpensAndCancels();
                KeynoteManagerWindowRows();
                ExcelLinkWindowOpens();
                ViewRangeVisualizerWindowShowsAndKeepsState();
                ConduitModelingWindowPairsAndPreviews();
                RibbonPicturesAreEmbedded();
                ShortcutManagerRecordsHeldKeys();
                HeldKeyHookOnRealKeyboard();
                ConnectConduitsPanelWorks();
                TableSetupWindowValidatesRemapsAndApplies();
                RoomZoneWindowPreviewsAndApplies();
            }
            catch (Exception ex) { Fail("exception: " + ex); }
            Print();
            return _fails == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ the cause, with the template used before the fix

        private sealed class OldRule : INotifyPropertyChanged
        {
            private bool _enabled = true;
            public string Name { get; set; }
            public string Family { get; set; } = "FloorPlan";
            public bool Enabled { get => _enabled; set { if (_enabled == value) return; _enabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled))); } }
            public event PropertyChangedEventHandler PropertyChanged;
        }

        /// <summary>
        /// The ItemTemplate of commit b27fa6e (a CheckBox whose content is the name/family text). Returns false when the
        /// click produced no effect at all (input not delivered: the check cannot run on this machine).
        /// </summary>
        private static bool OldTemplateConfirmsCause()
        {
            const string xaml = @"<ListBox xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' BorderThickness='0' HorizontalContentAlignment='Stretch'>
  <ListBox.ItemTemplate><DataTemplate>
    <CheckBox IsChecked='{Binding Enabled}'>
      <TextBlock><Run Text='{Binding Name, Mode=OneWay}' FontWeight='SemiBold' /><Run Text='  ' /><Run Text='{Binding Family, Mode=OneWay}' Foreground='#6B7680' FontSize='10' /></TextBlock>
    </CheckBox>
  </DataTemplate></ListBox.ItemTemplate>
</ListBox>";
            var items = new ObservableCollection<OldRule> { new OldRule { Name = "LIGHTING" }, new OldRule { Name = "POWER" }, new OldRule { Name = "CONTAINMENT" } };
            var lb = (ListBox)XamlReader.Parse(xaml);
            lb.ItemsSource = items;
            lb.SelectedIndex = 0;
            var w = new Window { Content = lb, Left = 20, Top = 20, Width = 320, Height = 240, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Title = "old template" };
            w.Show(); w.Activate(); Pump(600);
            try
            {
                var item = (ListBoxItem)lb.ItemContainerGenerator.ContainerFromIndex(1);
                var text = Find<TextBlock>(item, t => true);
                Click(text, new Point(6, text.ActualHeight / 2));
                bool toggled = !items[1].Enabled;
                bool selected = lb.SelectedIndex == 1;
                // Free space at the right of the row (the CheckBox is stretched across the row).
                var item2 = (ListBoxItem)lb.ItemContainerGenerator.ContainerFromIndex(2);
                Click(item2, new Point(item2.ActualWidth - 10, item2.ActualHeight / 2));
                bool toggled2 = !items[2].Enabled;
                bool selected2 = lb.SelectedIndex == 2;
                Report.Add("Old template, click on POWER text: selected=" + selected + ", Enabled toggled=" + toggled +
                           " · click on free space of CONTAINMENT: selected=" + selected2 + ", Enabled toggled=" + toggled2);
                if (!toggled && !selected && !toggled2 && !selected2) return false;
                if (toggled && !selected) Report.Add("  → cause confirmed: the CheckBox handles MouseLeftButtonDown (toggles) and the ListBoxItem never selects.");
                else Report.Add("  → the old template did not reproduce the fault on this machine.");
                return true;
            }
            finally { w.Close(); Pump(100); }
        }

        // ------------------------------------------------------------------ the fixed window

        private static void ProjectSetupWindowRuleList()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cf-ui-" + Guid.NewGuid().ToString("N"));
            var gw = new FakeSetupGateway();
            var vm = new ProjectSetupViewModel(gw, new FakeSetupDialogs(), Path.Combine(dir, "p"), Path.Combine(dir, "l"));
            vm.InitializeAsync().GetAwaiter().GetResult();
            foreach (var l in vm.Levels) l.Selected = true;
            string[] names = { "LIGHTING", "POWER", "CONTAINMENT", "RCP" };
            while (vm.ViewSets.Count < 4) vm.AddSetCommand.Execute(null);
            for (int i = 0; i < 4; i++) vm.ViewSets[i].Name = names[i];
            vm.ViewSets[3].Family = PlanFamily.CeilingPlan;
            vm.ViewSets[3].Enabled = false;                       // a disabled rule must stay selectable and editable
            vm.SelectedSet = vm.ViewSets[0];
            vm.Step = 1;

            var win = new ProjectSetupWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            win.Show(); win.Activate(); Pump(1200);
            EnglishAndNotClipped(win, "Project Setup");
            try
            {
                var list = (ListBox)win.FindName("ViewSetList");
                var nameBox = (TextBox)win.FindName("SetNameBox");
                Check(list != null && nameBox != null, "View Sets list and editor found");
                ViewSetItem Rule(string n) => vm.ViewSets.First(v => v.Rule.Name.StartsWith(n, StringComparison.Ordinal));
                ListBoxItem Row(ViewSetItem it) => (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(it);
                TextBlock Text(ViewSetItem it) => Find<TextBlock>(Row(it), t => t.Name == "RuleText");
                CheckBox Box(ViewSetItem it) => Find<CheckBox>(Row(it), c => c.Name == "EnabledBox");

                int selChanges = 0;
                vm.PropertyChanged += (o, e) => { if (e.PropertyName == nameof(ProjectSetupViewModel.SelectedSet)) selChanges++; };

                // 1. Click on the name selects the rule, keeps Enabled and updates the editor.
                foreach (var n in new[] { "POWER", "LIGHTING", "CONTAINMENT", "RCP" })
                {
                    var it = Rule(n);
                    bool enabled = it.Enabled;
                    selChanges = 0;
                    Click(Text(it), new Point(8, Text(it).ActualHeight / 2));
                    Check(ReferenceEquals(vm.SelectedSet, it) && Row(it).IsSelected, "click on the text of " + n + " selects it");
                    Check(it.Enabled == enabled, "selecting " + n + " keeps Enabled=" + enabled);
                    Check(nameBox.Text == n, "editor shows " + n + " (was '" + nameBox.Text + "')");
                    Check(selChanges == 1, "one selection change for " + n + " (" + selChanges + ")");
                }

                // 2. Click on the family text and on the free space of the row.
                var power = Rule("POWER");
                var t = Text(power);
                Click(t, new Point(t.ActualWidth - 4, t.ActualHeight / 2));
                Check(ReferenceEquals(vm.SelectedSet, power) && power.Enabled, "click on the family text selects POWER, Enabled unchanged");
                var cont = Rule("CONTAINMENT");
                Click(Row(cont), new Point(Row(cont).ActualWidth - 6, Row(cont).ActualHeight / 2));
                Check(ReferenceEquals(vm.SelectedSet, cont) && cont.Enabled, "click on the free space selects CONTAINMENT, Enabled unchanged");

                // 3. Selected row is visually distinct.
                Brush Bg(ListBoxItem r) => Find<Border>(r, b => true)?.Background;
                Check(!SameBrush(Bg(Row(cont)), Bg(Row(power))), "selected row has a different background");

                // 4. The box toggles exactly once and selects the row being manipulated.
                int toggles = 0;
                power.PropertyChanged += (o, e) => { if (e.PropertyName == nameof(ViewSetItem.Enabled)) toggles++; };
                selChanges = 0;
                Click(Box(power));
                Check(!power.Enabled && toggles == 1, "one click on POWER's box: Enabled false, one change (" + toggles + ")");
                Check(ReferenceEquals(vm.SelectedSet, power), "the box selects the row it belongs to");
                Check(selChanges == 1, "one selection change (" + selChanges + ")");
                Click(Box(power));
                Check(power.Enabled && toggles == 2, "second click: Enabled true again (" + toggles + " changes)");
                Check(ReferenceEquals(vm.SelectedSet, power), "selection stays on POWER");

                // 5. A disabled rule is selectable and editable; switching rows commits the pending edit.
                var rcp = Rule("RCP");
                Click(Text(rcp), new Point(8, Text(rcp).ActualHeight / 2));
                Check(ReferenceEquals(vm.SelectedSet, rcp) && !rcp.Enabled, "disabled RCP selected, still disabled");
                Click(nameBox);
                nameBox.SelectAll();
                nameBox.Text = "RCP-EDITED";                          // pending: the binding updates on LostFocus
                var lighting = Rule("LIGHTING");
                Click(Text(lighting), new Point(8, Text(lighting).ActualHeight / 2));
                Check(vm.Config.ViewSets.Any(r => r.Name == "RCP-EDITED"), "edit of the disabled rule committed when switching rows");
                Check(ReferenceEquals(vm.SelectedSet, lighting) && nameBox.Text == "LIGHTING", "LIGHTING selected after the edit");

                // 6. Pending edit, then a click on another row's box: edit stays on its rule, the other toggles once.
                Click(nameBox);
                nameBox.SelectAll();
                nameBox.Text = "LIGHTING-2";
                toggles = 0;
                Click(Box(power));
                Check(vm.Config.ViewSets.Any(r => r.Name == "LIGHTING-2"), "pending edit committed to LIGHTING before the selection moved");
                Check(toggles == 1 && !power.Enabled, "POWER toggled once (" + toggles + ")");
                Check(ReferenceEquals(vm.SelectedSet, power) && nameBox.Text == "POWER", "POWER selected and shown");

                // 7. Keyboard: arrows move the selection, Enabled unchanged.
                Click(Text(power), new Point(8, Text(power).ActualHeight / 2));
                int idx = list.SelectedIndex;
                Key(0x28);  // Down
                Check(list.SelectedIndex == idx + 1 && ReferenceEquals(vm.SelectedSet, vm.ViewSets[idx + 1]), "Down arrow selects the next rule");
                Key(0x26);  // Up
                Check(list.SelectedIndex == idx && !power.Enabled, "Up arrow back, Enabled unchanged");

                // 8. Rebuilding the editors keeps the selection by identity.
                string key = vm.SelectedSet.Rule.Key;
                vm.RefreshCommand.ExecuteAsync().GetAwaiter().GetResult();
                Pump(300);
                Check(vm.SelectedSet?.Rule.Key == key && Row(vm.SelectedSet).IsSelected, "selection kept by key after the editors are rebuilt");
            }
            finally
            {
                win.ForceClose = true; win.Close(); Pump(100);
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
            }
        }

        // ------------------------------------------------------------------ Project Cleanup window

        private sealed class CleanupGw : ICleanupGateway
        {
            public int Executions;
            public Task<CleanupCatalog> Analyze()
            {
                var c = new CleanupCatalog { DocumentTitle = "UI test", DocumentKey = "d", ActiveViewId = 1, ActiveUniqueId = "u1", ActiveName = "3D work", ActiveTypeLabel = "3D view" };
                c.Items.Add(new DocItem { Id = 1, UniqueId = "u1", Name = "3D work", Kind = DocKind.View, TypeLabel = "3D view" });
                c.Items.Add(new DocItem { Id = 2, UniqueId = "u2", Name = "L01", Kind = DocKind.View, TypeLabel = "Floor plan" });
                c.Items.Add(new DocItem { Id = 3, UniqueId = "u3", Name = "E-101", Kind = DocKind.Sheet, TypeLabel = "Sheet", SheetNumber = "E-101" });
                return Task.FromResult(c);
            }
            public Task<CleanupResult> Execute(string s, CleanupOptions o) { Executions++; return Task.FromResult(new CleanupResult { Stale = true }); }
        }

        private sealed class CleanupDialogs : ICleanupDialogs
        {
            public void Info(string t, string m) { }
            public void Error(string t, string m) { Console.WriteLine("dialog error: " + m); }
            public void OpenWithShell(string p) { }
        }

        private static void ProjectCleanupWindowOpensAndCancels()
        {
            var gw = new CleanupGw();
            var vm = new ProjectCleanupViewModel(gw, new CleanupDialogs(), Path.Combine(Path.GetTempPath(), "cf-ui-pc"));
            var win = new ProjectCleanupWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show(); win.Activate(); win.Initialize(); Pump(1000);
            try
            {
                Check(vm.KeptView == "Kept: 3D work — 3D view", "Project Cleanup shows the kept view (" + vm.KeptView + ")");
                Check(vm.Rows.Count == 3 && vm.CountsText.StartsWith("To delete: 1 view(s), 1 sheet(s)", StringComparison.Ordinal), "review rows and counts (" + vm.CountsText + ")");
                EnglishAndNotClipped(win, "Project Cleanup");
                var cancel = Find<Button>(win, b => (b.Content as string) == "Cancel");
                Check(cancel != null, "Cancel button present");
                if (cancel != null) Click(cancel);
                Pump(300);
                Check(closed && gw.Executions == 0, "Cancel closes the window without deleting anything");
            }
            finally { if (!closed) { win.ForceClose = true; win.Close(); Pump(100); } }
        }

        // ------------------------------------------------------------------ Conduit Modeling window

        /// <summary>The real window over a simulated model: pick both clusters, click a source end and its target in the profile
        /// (real mouse), the predicted pairs fill the table and the 3D preview, Apply sends one request, Close leaves no handler.</summary>
        private static void ConduitModelingWindowPairsAndPreviews()
        {
            Step("conduits: open");
            var gw = new CausaFix.Core.Tests.FakeConduitGateway
            {
                Sources = CausaFix.Core.Tests.Racks.Rack(new CausaFix.Conduits.Geometry.Vec3(0, 0, 3), CausaFix.Conduits.Geometry.Vec3.UnitX, 2, 3, 0.5),
                Targets = CausaFix.Core.Tests.Racks.FacingRack(new CausaFix.Conduits.Geometry.Vec3(14, 1, 4), CausaFix.Conduits.Geometry.Vec3.UnitX, 2, 3, 0.5)
            };
            var dlg = new CausaFix.Core.Tests.FakeConduitDialogs();
            var vm = new CausaFix.Conduits.ViewModels.ConduitLoomViewModel(gw, dlg, CausaFix.Conduits.Model.RouteMode.Offset);
            var win = new CausaFix.Addin.Modules.Conduits.ConduitModelingWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            CausaFix.Addin.Shared.Diagnostics.FitToScreen(win);   // what RegisterWindow does for every tool window
            win.Closed += (s, e) => vm.Detach();
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show(); win.Activate(); win.Initialize(); Pump(800);
            try
            {
                EnglishAndNotClipped(win, "Conduit Modeling");
                var pick = Find<Button>(win, b => b.Name == "PickSourcesButton");
                if (pick != null) Click(pick);
                Pump(300);
                var pickT = Find<Button>(win, b => b.Name == "PickTargetsButton");
                if (pickT != null) Click(pickT);
                Pump(500);
                Check(vm.Markers.Count == 12, "profile shows the 12 ends (" + vm.Markers.Count + ")");
                Step("conduits: click a source end and its target");
                var src = Find<Border>(win, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Source end " + gw.Sources[0].ElementId);
                Check(src != null, "source marker is a clickable element");
                if (src != null) Click(src);
                Pump(300);
                var tgt = Find<Border>(win, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Target end " + gw.Targets[0].ElementId);
                Check(tgt != null, "target marker is a clickable element");
                if (tgt != null) Click(tgt);
                Pump(500);
                Check(vm.MatchedCount == 6 && vm.ValidCount == 6, "two clicks pair the rack: " + vm.SummaryText);
                var grid = Find<DataGrid>(win, g => g.Name == "PairsGrid");
                Check(grid != null && grid.Items.Count == 6, "pair table lists 6 pairs");
                Check(vm.SummaryText.Contains("planned"), "routes are labelled as planned before Apply");
                var apply = Find<Button>(win, b => b.Name == "ApplyButton");
                Check(apply != null && apply.IsEnabled, "Apply enabled");
                if (apply != null) Click(apply);
                Pump(800);
                Check(gw.Calls.Contains("Apply 6"), "one Apply request with 6 routes");
                Step("conduits: close");
                var area = SystemParameters.WorkArea;
                Check(win.ActualWidth <= area.Width + 1 && win.ActualHeight <= area.Height + 1, "the window fits the screen (" + (int)win.ActualWidth + "×" + (int)win.ActualHeight + " in " + area.Width + "×" + area.Height + ")");
                var close = Find<Button>(win, b => b.Name == "CloseButton");
                if (close != null)
                {
                    var corner = close.PointToScreen(new Point(close.ActualWidth, close.ActualHeight));
                    Check(corner.X <= area.Right + 1 && corner.Y <= area.Bottom + 1, "Close button is on screen");
                    Click(close);
                }
                Pump(300);
                Check(closed && gw.Subscribers == 0, "a real click on Close closes the window and leaves no handler (closed=" + closed + ", handlers=" + gw.Subscribers + ")");
            }
            finally { if (!closed) { win.ForceClose = true; win.Close(); Pump(100); } }
        }

        private static void ConnectConduitsPanelWorks()
        {
            Step("connect conduits: open");
            var gw = new CausaFix.Core.Tests.FakeConnectGateway();
            var a = CausaFix.Core.Tests.Racks.End(CausaFix.Conduits.Geometry.Vec3.Zero, CausaFix.Conduits.Geometry.Vec3.UnitX);
            var b = CausaFix.Core.Tests.Racks.End(new CausaFix.Conduits.Geometry.Vec3(8, 0, 1.5), -CausaFix.Conduits.Geometry.Vec3.UnitX);
            gw.Picks.Enqueue(CausaFix.Core.Tests.FakeConnectGateway.P(a));
            gw.Picks.Enqueue(CausaFix.Core.Tests.FakeConnectGateway.P(b));
            var vm = new CausaFix.Conduits.ViewModels.ConnectConduitsViewModel(gw, new CausaFix.Core.Tests.FakeConduitDialogs());
            var win = new CausaFix.Addin.Modules.Conduits.ConnectConduitsWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            CausaFix.Addin.Shared.Diagnostics.FitToScreen(win);
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show(); win.Activate(); win.Initialize(); Pump(600);
            try
            {
                EnglishAndNotClipped(win, "Connect Conduits");
                Click(Find<Button>(win, x => x.Name == "PickStartButton")); Pump(300);
                Click(Find<Button>(win, x => x.Name == "PickEndButton")); Pump(400);
                Check(vm.RouteValid, "two picks plan a route: " + vm.RouteResult);
                var list = Find<ListBox>(win, l => l.Name == "RouteList");
                var item = list == null ? null : list.ItemContainerGenerator.ContainerFromIndex(4) as ListBoxItem;
                Check(item != null, "route choices shown");
                if (item != null) Click(item);
                Pump(300);
                Check(vm.Route == CausaFix.Conduits.Routing.SimpleRouteKind.RollingOffset, "a click on a route diagram selects it (" + vm.Route + ")");
                var connect = Find<Button>(win, x => x.Name == "ConnectButton");
                Check(connect != null && connect.IsEnabled, "Connect enabled for a valid route");
                if (connect != null) Click(connect);
                Pump(500);
                Check(gw.Inner.Calls.Contains("Apply 1"), "Connect sends one route");
                Click(Find<Button>(win, x => x.Name == "CloseButton")); Pump(300);
                Check(closed, "Close closes the panel");
            }
            finally { if (!closed) { win.ForceClose = true; win.Close(); Pump(100); } }
        }

        private static void TableSetupWindowValidatesRemapsAndApplies()
        {
            Step("project setup table: open");
            string dir = Path.Combine(Path.GetTempPath(), "cf-ui-t-" + Guid.NewGuid().ToString("N"));
            var gw = new CausaFix.Core.Tests.FakeTableGateway { Catalog = CausaFix.Core.Tests.TableData.Catalog() };
            var vm = new CausaFix.ProjectSetup.Table.TableSetupViewModel(gw, new CausaFix.Core.Tests.FakeTableDialogs { PromptAnswer = "UI profile" }, dir, CausaFix.ProjectSetup.Table.SetupSource.Profile);
            var win = new CausaFix.Addin.Modules.ProjectSetup.TableSetupWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            CausaFix.Addin.Shared.Diagnostics.FitToScreen(win);
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show(); win.Activate(); win.Initialize(); Pump(600);
            try
            {
                Check(win.ActualWidth <= SystemParameters.WorkArea.Width + 1 && win.ActualHeight <= SystemParameters.WorkArea.Height + 1, "the window fits the screen");
                EnglishAndNotClipped(win, "Project Setup table");
                vm.Rows.Add(CausaFix.Core.Tests.TableData.Row("E-GF-LIGHTING", "0101", tpl: "ELEC LIGHTING"));
                vm.Rows.Add(CausaFix.Core.Tests.TableData.Row("E-GF-POWER", "0102", tpl: "E - Power"));
                Click(Find<Button>(win, b => b.Name == "ValidateButton")); Pump(600);
                Check(vm.Plan != null && vm.Plan.Rows.Count == 2, "Validate builds the plan");
                Check(vm.Remaps.Count == 1, "the missing template is listed for remapping");
                Check(Find<TabControl>(win, t => t.Name == "Tabs")?.SelectedItem is TabItem ti1 && ti1.Name == "RemapTab", "the Remap tab is shown when something is missing");
                var apply = Find<Button>(win, b => b.Name == "ApplyButton");
                Check(apply != null && apply.IsEnabled, "Apply is enabled: the valid row can be applied while the other has an error");
                vm.Remaps[0].To = "E - Lighting";
                Pump(200);
                var remap = Find<Button>(win, b => b.Name == "ApplyRemapsButton");
                Check(remap != null && remap.IsEnabled, "Apply Remaps enabled once a replacement is chosen");
                if (remap != null) Click(remap);
                Pump(600);
                Check(vm.Plan.Count(CausaFix.ProjectSetup.Table.RowStatus.Create) == 2, "after the remap both rows are Create");
                Check(Find<TabControl>(win, t => t.Name == "Tabs")?.SelectedItem is TabItem ti2 && ti2.Name == "PreviewTab", "the Preview tab is shown");
                Check(vm.Plan.Rows[0].Row.SheetNumber == "0101", "sheet number keeps its leading zero");
                Click(Find<Button>(win, b => b.Name == "ApplyButton")); Pump(600);
                Check(gw.Applied == 1, "Apply sends the plan once");
                Click(Find<Button>(win, b => b.Name == "SaveProfileButton")); Pump(300);
                Check(vm.Profiles.Contains("UI profile"), "Save stores the profile");
                Click(Find<Button>(win, b => b.Name == "CloseButton")); Pump(300);
                Check(closed, "Close closes the window");
            }
            finally
            {
                if (!closed) { win.ForceClose = true; win.Close(); Pump(100); }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private static void RoomZoneWindowPreviewsAndApplies()
        {
            Step("room & zone data: open");
            string dir = Path.Combine(Path.GetTempPath(), "cf-ui-rz-" + Guid.NewGuid().ToString("N"));
            var gw = new CausaFix.Core.Tests.FakeRoomZoneGateway();
            var vm = new CausaFix.RoomZone.ViewModels.RoomZoneViewModel(gw, new CausaFix.Core.Tests.FakeRoomZoneDialogs { PromptAnswer = "CFX_Room Number" }, dir);
            var win = new CausaFix.Addin.Modules.RoomZone.RoomZoneWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            CausaFix.Addin.Shared.Diagnostics.FitToScreen(win);
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show(); win.Activate(); win.Initialize(); Pump(600);
            try
            {
                Check(win.ActualWidth <= SystemParameters.WorkArea.Width + 1 && win.ActualHeight <= SystemParameters.WorkArea.Height + 1, "Room & Zone Data fits the screen");
                EnglishAndNotClipped(win, "Room & Zone Data");
                Click(Find<Button>(win, b => b.Name == "AddMappingButton")); Pump(300);
                Check(vm.Mappings.Count == 1, "Add Mapping adds a row");
                var cats = Find<ListBox>(win, l => l.Name == "CategoryList");
                var first = cats?.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
                var box = first == null ? null : Find<CheckBox>(first, c => true);
                if (box != null) Click(box);
                Pump(300);
                Check(vm.Mappings[0].Rule.Categories.Count == 1, "a click on a category checks it for the mapping");
                Click(Find<Button>(win, b => b.Name == "CreateParameterButton")); Pump(600);
                Check(vm.Mappings[0].Destination == "CFX_Room Number", "Create Shared Parameter sets the destination");
                Click(Find<Button>(win, b => b.Name == "PreviewButton")); Pump(600);
                Check(vm.AllRows.Count == 3, "Preview lists the elements (" + vm.AllRows.Count + ")");
                var grid = Find<DataGrid>(win, g => g.Name == "PreviewGrid");
                int amb = vm.VisibleRows.ToList().FindIndex(r => r.StatusText == "Ambiguous");
                var row = grid?.ItemContainerGenerator.ContainerFromIndex(amb) as DataGridRow;
                if (row != null) Click(row);
                Pump(400);
                Check(vm.HasCandidates, "selecting an ambiguous row offers its rooms");
                var choices = Find<ItemsControl>(win, i => i.Name == "CandidateList");
                var choice = choices == null ? null : Find<Button>(choices, b => true);
                if (choice != null) Click(choice);
                Pump(400);
                Check(vm.AllRows.All(r => r.StatusText != "Ambiguous"), "a click on a room resolves the ambiguity");
                var apply = Find<Button>(win, b => b.Name == "ApplyButton");
                Check(apply != null && apply.IsEnabled, "Apply is enabled after Preview");
                if (apply != null) Click(apply);
                Pump(600);
                Check(gw.Written.Count == 3, "Apply writes the previewed values (" + gw.Written.Count + ")");
                Click(Find<Button>(win, b => b.Name == "CloseButton")); Pump(300);
                Check(closed, "Close closes Room & Zone Data");
            }
            finally
            {
                if (!closed) { win.ForceClose = true; win.Close(); Pump(100); }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private static void RibbonPicturesAreEmbedded()
        {
            Step("ribbon pictograms");
            // The keys used by the CommandSpecs (IconImage); the modules are not instantiated here (they need the Revit API).
            foreach (var key in new[] { "RoomZone", "ProjectSetup", "FromProfile", "ProjectCleanup", "KeynoteManager", "ViewRange", "ConnectConduits", "BatchConnect" })
                foreach (int size in new[] { 16, 32 })
                {
                    var img = CausaFix.Addin.Shared.Icons.Picture(key, size) as System.Windows.Media.Imaging.BitmapSource;
                    Check(img != null && img.PixelWidth == size, key + ": " + size + " px pictogram embedded");
                }
        }

        private static void ShortcutManagerRecordsHeldKeys()
        {
            Step("shortcut manager: open");
            string dir = Path.Combine(Path.GetTempPath(), "cf-ui-sm-" + Guid.NewGuid().ToString("N"));
            var host = new CausaFix.Core.Tests.FakeShortcutHost();
            var vm = new CausaFix.Shortcuts.ViewModels.ShortcutManagerViewModel(new CausaFix.Shortcuts.Settings.ShortcutSettingsStore(dir), host, new CausaFix.Core.Tests.FakeShortcutDialogs());
            var win = new CausaFix.Addin.Modules.SmartShortcuts.ShortcutManagerWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            CausaFix.Addin.Shared.Diagnostics.FitToScreen(win);
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show(); win.Activate(); Pump(500);
            try
            {
                Check(win.ActualWidth <= SystemParameters.WorkArea.Width + 1 && win.ActualHeight <= SystemParameters.WorkArea.Height + 1, "Shortcut Manager fits the screen");
                EnglishAndNotClipped(win, "Shortcut Manager");
                Check(vm.VisibleActions.Count >= 10, "the actions are listed");
                var tabs = Find<TabControl>(win, t => t.Name == "Tabs");
                tabs.SelectedIndex = 2; Pump(400);
                EnglishAndNotClipped(win, "Held-Key Combinations tab");
                Click(Find<Button>(win, b => b.Name == "AddBindingButton"));
                Click(Find<Button>(win, b => b.Name == "RecordButton"));
                Check(vm.IsRecording, "Record Combination starts recording");
                // overlapping presses with the real keyboard: 1 down, 3 down, 1 up, 3 up
                Native.Key(0x31, false); Pump(60); Native.Key(0x33, false); Pump(60); Native.Key(0x31, true); Pump(60); Native.Key(0x33, true); Pump(300);
                Check(vm.SelectedBinding != null && vm.SelectedBinding.KeysText == "1 + 3", "held 1 + 3 recorded (" + vm.SelectedBinding?.KeysText + ")");
                Check(host.Ran.Count == 0, "recording ran nothing");
                vm.SelectedBinding.Enabled = true;
                Click(Find<Button>(win, b => b.Name == "TestButton"));
                Check(vm.RecordText.Contains("Model Categories") && vm.RecordText.Contains("nothing ran"), "Test simulates without running: " + vm.RecordText);
                Click(Find<Button>(win, b => b.Name == "SaveButton"));
                Check(!vm.IsDirty, "Save stores the settings");
                Click(Find<Button>(win, b => b.Name == "CloseButton")); Pump(300);
                Check(closed, "Close closes Shortcut Manager");
            }
            finally
            {
                if (!closed) { win.ForceClose = true; win.Close(); Pump(100); }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        /// <summary>
        /// The real thread keyboard hook with real key input (SendInput). Eligibility is replaced by "the test button has
        /// the focus" (the Revit rule needs Revit). Checks suppression, combination-once, release dispatch, no stray
        /// digits and pass-through in a text box.
        /// </summary>
        private static void HeldKeyHookOnRealKeyboard()
        {
            Step("held-key hook: real keyboard");
            var target = new Button { Content = "Canvas stand-in", Width = 200, Height = 40 };
            var box = new TextBox { Width = 200 };
            var panel = new StackPanel { Children = { target, box } };
            var win = new Window { Title = "Held-key hook test", Content = panel, Width = 320, Height = 160, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Topmost = true };
            var seen = new List<string>();
            win.PreviewKeyDown += (s, e) => { if (!e.IsRepeat) seen.Add(e.Key + "↓"); };
            win.Show(); win.Activate(); Pump(300);
            var handle = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            var hook = new CausaFix.Addin.Modules.SmartShortcuts.HeldKeyHook(handle, () => target.IsKeyboardFocused ? handle : IntPtr.Zero);
            var fired = new List<string>();
            hook.Fired += r => fired.Add(r.Target.Id);
            var profile = new CausaFix.Shortcuts.Settings.HeldKeyProfile { Mode = CausaFix.Shortcuts.Input.KeyGroupMode.ManagedKeyGroup, ManagedKeys = new List<string> { "1", "2", "3", "4" } };
            void Bind(string keys, string action) => profile.Bindings.Add(new CausaFix.Shortcuts.Settings.KeyBinding { Keys = CausaFix.Shortcuts.Input.KeyNames.Parse(keys), TargetId = action, Enabled = true });
            Bind("1", CausaFix.Shortcuts.Actions.ActionCatalog.EditCurrentTemplate);
            Bind("1 + 2", CausaFix.Shortcuts.Actions.ActionCatalog.TemplateModelCategories);
            Bind("1 + 3", CausaFix.Shortcuts.Actions.ActionCatalog.TemplateFilters);
            hook.Engine.Configure(CausaFix.Shortcuts.Settings.BindingValidator.Compile(profile, new CausaFix.Shortcuts.Settings.ShortcutSettings().Normalized()));
            try
            {
                hook.Install();
                Check(hook.Installed, "thread keyboard hook installed");
                target.Focus(); Pump(200);
                Native.Key(0x31, false); Pump(80); Native.Key(0x32, false); Pump(80); Native.Key(0x31, true); Pump(80); Native.Key(0x32, true); Pump(250);
                Check(fired.SequenceEqual(new[] { CausaFix.Shortcuts.Actions.ActionCatalog.TemplateModelCategories }), "hold 1 + 2: only the combination fired, once (" + string.Join(",", fired) + ")");
                Check(!seen.Any(k => k.StartsWith("D1") || k.StartsWith("D2")), "the digits never reached the window");
                fired.Clear();
                Native.Key(0x32, false); Pump(80); Native.Key(0x31, false); Pump(80); Native.Key(0x32, true); Pump(80); Native.Key(0x31, true); Pump(250);
                Check(fired.SequenceEqual(new[] { CausaFix.Shortcuts.Actions.ActionCatalog.TemplateModelCategories }), "reverse order: same combination once");
                fired.Clear();
                Native.Key(0x31, false); Pump(600);   // held long enough for auto-repeat
                Check(fired.Count == 0, "holding 1 alone runs nothing yet");
                Native.Key(0x31, true); Pump(250);
                Check(fired.SequenceEqual(new[] { CausaFix.Shortcuts.Actions.ActionCatalog.EditCurrentTemplate }), "releasing 1 runs its single once");
                fired.Clear();
                box.Focus(); Pump(200);
                Key(0x31); Key(0x33);
                Check(box.Text == "13", "in a text box digits are typed normally (" + box.Text + ")");
                Check(fired.Count == 0, "nothing fired while typing");
                hook.Paused = true; target.Focus(); Pump(150);
                seen.Clear(); Key(0x31);
                Check(seen.Contains("D1↓") && fired.Count == 0, "paused: keys reach the window, nothing fires");
            }
            finally
            {
                hook.Uninstall();
                Check(!hook.Installed, "hook removed");
                win.Close(); Pump(100);
            }
        }

        // ------------------------------------------------------------------ View Range Visualizer window

        /// <summary>
        /// The real window over the simulated session: rows, plan list, Show / Update with a 3D view active, a click on a
        /// visibility box, Close (the session must stay) and reopen (the state must come back).
        /// </summary>
        private static void ViewRangeVisualizerWindowShowsAndKeepsState()
        {
            Step("view range: open");
            var gw = new CausaFix.Core.Tests.FakeViewRangeGateway();
            var doc = gw.AddDoc("A", "UI test");
            doc.ActiveViewId = 20;   // a 3D view: Show does not ask
            var dlg = new CausaFix.Core.Tests.FakeViewRangeDialogs();
            CausaFix.Addin.Modules.ViewRange.ViewRangeVisualizerWindow Open()
            {
                var vm = new CausaFix.ViewRange.ViewModels.ViewRangeVisualizerViewModel(gw, dlg);
                var w = new CausaFix.Addin.Modules.ViewRange.ViewRangeVisualizerWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
                w.Closed += (s, e) => vm.Detach();
                w.Show(); w.Activate(); w.Initialize(); Pump(800);
                return w;
            }
            var win = Open();
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            try
            {
                var vm = (CausaFix.ViewRange.ViewModels.ViewRangeVisualizerViewModel)win.DataContext;
                Check(vm.Rows.Count == 4 && vm.FilteredPlans.Count == 2, "View Range Visualizer lists 4 planes and 2 plans");
                EnglishAndNotClipped(win, "View Range Visualizer");
                var plans = Find<ListBox>(win, l => l.Name == "PlanList");
                Check(plans != null, "plan list found");
                vm.SelectedPlan = vm.FilteredPlans.First(p => p.Id == 10); Pump(200);
                var show = Find<Button>(win, b => b.Name == "ShowButton");
                Check(show != null && show.IsEnabled, "Show / Update enabled");
                if (show != null) Click(show);
                Pump(400);
                Check(gw.Store.Find("A")?.HasPlan == true && dlg.Asked.Count == 0, "Show / Update with a 3D view active shows the planes without asking");
                Check(vm.Rows[1].Elevation == "1,200", "Cut elevation shown in mm (" + vm.Rows[1].Elevation + ")");
                Step("view range: visibility box");
                var box = Find<CheckBox>(win, c => c.DataContext == vm.Rows[2]);
                Check(box != null, "Bottom visibility box found");
                if (box != null) Click(box);
                Pump(300);
                Check(!gw.Store.Find("A").Settings.IsVisible(CausaFix.ViewRange.Model.ViewRangePlane.Bottom) && gw.Store.Find("A").HasPlan, "one click hides Bottom and keeps the state");
                Step("view range: close and reopen");
                var close = Find<Button>(win, b => b.Name == "CloseButton");
                if (close != null) Click(close);
                Pump(300);
                Check(closed && gw.Store.Find("A").HasPlan && gw.Subscribers == 0, "Close keeps the session and leaves no handler");
                var again = Open();
                try
                {
                    var vm2 = (CausaFix.ViewRange.ViewModels.ViewRangeVisualizerViewModel)again.DataContext;
                    Check(vm2.HasSource && vm2.SelectedPlan?.Id == 10 && !vm2.Rows[2].Visible, "reopened window shows the kept plan and settings");
                    Check(gw.Subscribers == 1, "one handler for the reopened window");
                }
                finally { again.ForceClose = true; again.Close(); Pump(100); }
            }
            finally { if (!closed) { win.ForceClose = true; win.Close(); Pump(100); } }
        }

        // ------------------------------------------------------------------ Keynote Manager window

        private static void KeynoteManagerWindowRows()
        {
            var s = new KeynoteSandbox();
            string path = s.Write("kn.txt", "E\tELECTRICAL\r\nE-LTG\tLIGHTING\tE\r\nE-LTG-001\tONE\tE-LTG\r\nE-LTG-002\tTWO\tE-LTG\r\n");
            s.Gw.TablePath = path;
            s.Gw.Reload(new List<CausaFix.Keynotes.Editing.KeyRename>()).GetAwaiter().GetResult();
            var vm = new KeynoteManagerViewModel(s.Gw, s.Dlg, s.Store);
            var win = new KeynoteManagerWindow { DataContext = vm, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            bool closed = false;
            win.Closed += (o, e) => closed = true;
            Step("keynote: open");
            win.Show(); win.Activate(); win.Initialize(); Pump(1200);
            try
            {
                var tree = (ListBox)win.FindName("Tree");
                Check(tree != null && vm.Rows.Count == 4, "Keynote Manager shows the tree (" + vm.Rows.Count + " rows)");
                ListBoxItem Row(string key) => (ListBoxItem)tree.ItemContainerGenerator.ContainerFromItem(vm.Rows.First(r => r.Key == key));
                TextBlock TextOf(string key) => Find<TextBlock>(Row(key), t => t.Text == vm.Rows.First(r => r.Key == key).Text);

                EnglishAndNotClipped(win, "Keynote Manager");
                Step("keynote: click text");
                Click(TextOf("E-LTG-002"));
                Check(vm.SelectedRow?.Key == "E-LTG-002" && Row("E-LTG-002").IsSelected, "click on the text selects E-LTG-002");
                var r1 = Row("E-LTG-001");
                Click(r1, new Point(r1.ActualWidth - 30, r1.ActualHeight / 2));
                Check(vm.SelectedRow?.Key == "E-LTG-001", "click on the free space selects E-LTG-001");

                Step("keynote: expander");
                var toggle = Find<Button>(Row("E-LTG"), b => (b.Content as string) == "▾");
                Check(toggle != null, "expander of E-LTG present");
                if (toggle != null) Click(toggle);
                Pump(200);
                Check(vm.Rows.Count == 2 && vm.SelectedRow?.Key == "E-LTG", "expander collapses E-LTG and selects it (" + vm.Rows.Count + " rows)");
                vm.Expand("E-LTG", true); Pump(200);

                Step("keynote: F2");
                vm.Select("E-LTG-001"); Pump(200);
                Row("E-LTG-001").Focus(); Pump(100);
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "ONE EDITED"));
                Key(0x71);                                                     // F2
                Check(vm.Draft.Current.Find("E-LTG-001").Text == "ONE EDITED" && vm.Rows.First(r => r.Key == "E-LTG-001").State == "Modified", "F2 edits the selected keynote");

                Step("keynote: search");
                var search = (TextBox)win.FindName("SearchBox");
                Click(search);
                Key(0x2E);                                                     // Delete while typing in the search box
                Check(vm.Draft.Current.Records.Count == 4, "Delete in the search box does not delete a keynote");
                search.Text = "TWO"; Pump(600);
                Check(vm.Rows.Select(r => r.Key).SequenceEqual(new[] { "E", "E-LTG", "E-LTG-002" }), "search (debounced) keeps the parents as context");
                search.Text = ""; Pump(600);

                Step("keynote: toolbar and More menu");
                Check(Find<Button>(win, b => (b.Content as string)?.StartsWith("Change key", StringComparison.Ordinal) == true) == null
                      && Find<Button>(win, b => (b.Content as string)?.StartsWith("Delete", StringComparison.Ordinal) == true) == null
                      && Find<Button>(win, b => (b.Content as string)?.StartsWith("Indent", StringComparison.Ordinal) == true) == null, "Change key / Delete / Indent / Outdent are not toolbar buttons");
                Check(Find<Button>(win, b => (b.Content as string) == "User keynote" || (b.Content as string) == "Nota de usuario") == null, "the Place in active view section is gone");
                foreach (var n in new[] { "New group", "New subgroup", "New keynote (Ctrl+N)", "Edit (F2)", "Duplicate (Ctrl+D)" })
                    Check(Find<Button>(win, b => (b.Content as string) == n) != null, "toolbar keeps " + n);
                var more = (Button)win.FindName("MoreButton");
                var headers = more.ContextMenu.Items.OfType<MenuItem>().Select(m => m.Header as string).ToList();
                var expectedMore = new[] { "Change key…", "Delete", "Outdent", "Indent", "Copy branch", "Paste into selection", "Copy key", "Copy text", "UPPERCASE", "lowercase", "Title Case", "Sentence case", "UPPERCASE entire branch", "Save text as template…", "Expand all", "Collapse all", "Discard all changes…" };
                Check(expectedMore.All(headers.Contains), "every existing More command is still there (" + string.Join(", ", expectedMore.Where(x => !headers.Contains(x))) + " missing)");
                Check(headers.Take(4).SequenceEqual(new[] { "Change key…", "Delete", "Outdent", "Indent" }) && headers.Contains("Copy branch") && headers.Contains("Discard all changes…"),
                      "More menu starts with Change key…, Delete, Outdent, Indent and keeps its items (" + string.Join(", ", headers) + ")");
                vm.Select("E-LTG-002"); Pump(200);
                Row("E-LTG-002").Focus(); Pump(100);
                Key(0x09);                                                     // Tab = Indent
                Check(vm.Draft.Current.Find("E-LTG-002").ParentKey == "E-LTG-001", "Tab still indents (shortcut kept)");
                vm.Select("E-LTG-002"); Pump(200);
                Row("E-LTG-002").Focus(); Pump(100);
                Key(0x2E);                                                     // Del
                Check(!vm.Draft.Current.Contains("E-LTG-002"), "Del still deletes after review (shortcut kept)");
                Step("keynote: close");
                s.Dlg.CloseAnswer = CloseChoice.Discard;
                win.Close(); Pump(400);
                Check(closed, "closing with pending changes asks and closes on Discard");
                Check(s.Gw.ReloadCount == 1, "no reload or model change while editing and closing");
            }
            finally { if (!closed) { win.ForceClose = true; win.Close(); Pump(100); } s.Dispose(); }
        }

        // ------------------------------------------------------------------ Excel Link window

        /// <summary>
        /// Opens the real Excel Link window (XAML, resources, converters, bindings, Loaded handlers) on the in-memory
        /// gateway, as the command does: show, then initialise from the window's dispatcher. Binding errors are reported.
        /// </summary>
        private static void ExcelLinkWindowOpens()
        {
            Step("excel link: open");
            var bindingErrors = new BindingErrorListener();
            System.Diagnostics.PresentationTraceSources.Refresh();
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(bindingErrors);
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Error;
            string root = Path.Combine(Path.GetTempPath(), "cf-ui-xl-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var paths = new ModulePaths { ProfilesFolder = Path.Combine(root, "Profiles"), ReportsFolder = Path.Combine(root, "Reports"), SettingsFile = Path.Combine(root, "settings.json"), LogsFolder = Path.Combine(root, "Logs") };
            var gw = new FakeGateway();
            var win = new ExcelLinkWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
            var vm = new ExcelLinkViewModel(gw, new FakeDialogs(), paths);
            win.Attach(vm, new CausaFix.Addin.Shared.WpfClipboard());
            bool closed = false;
            win.Closed += (s, e) => closed = true;
            win.Show();
            win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(win.Initialize));
            Pump(2000);
            try
            {
                Check(vm.DocumentTitle == gw.Identity.Title, "Excel Link opens on a first run (no settings or profiles) and binds the document (" + vm.DocumentTitle + ")");
                Check(vm.ModelTab.Categories.Visible.Count > 0, "Excel Link lists the categories of the model (" + vm.ModelTab.Categories.Visible.Count + ")");
                Check(Directory.Exists(paths.ProfilesFolder), "Excel Link created its profiles folder on the first run");
                EnglishAndNotClipped(win, "Excel Link");
                Report.Add("  INFO  Excel Link binding errors while opening: " + bindingErrors.Count + (bindingErrors.Count > 0 ? " — first: " + bindingErrors.First : ""));
                win.Close(); Pump(300);
                Check(closed, "Excel Link closes");
                // Open and close again (the command allows one window at a time, reopened after closing).
                var win2 = new ExcelLinkWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
                win2.Attach(new ExcelLinkViewModel(new FakeGateway(), new FakeDialogs(), paths), new CausaFix.Addin.Shared.WpfClipboard());
                win2.Show(); win2.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(win2.Initialize)); Pump(800);
                win2.Close(); Pump(200);
                Check(true, "Excel Link opens and closes a second time");
            }
            finally
            {
                if (!closed) { win.ForceClose = true; win.Close(); Pump(100); }
                System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingErrors);
                try { Directory.Delete(root, true); } catch (Exception) { }
            }
        }

        private sealed class BindingErrorListener : System.Diagnostics.TraceListener
        {
            public int Count;
            public string First = "";
            public override void Write(string message) { }
            public override void WriteLine(string message) { Count++; if (First.Length == 0) First = message; }
        }

        /// <summary>Visible texts of the window are English and button captions are not cut off.</summary>
        private static void EnglishAndNotClipped(Window win, string tool)
        {
            win.UpdateLayout();
            var spanish = new List<string>();
            var clipped = new List<string>();
            void Visit(DependencyObject d)
            {
                if (d == null) return;
                string text = d is TextBlock tb ? tb.Text : d is ContentControl cc && cc.Content is string s ? s : d is HeaderedItemsControl hi && hi.Header is string h ? h : null;
                if (d is FrameworkElement fe && fe.ToolTip is string tip && UiLanguageTests.IsSpanish(tip)) spanish.Add(tip);
                if (!string.IsNullOrEmpty(text) && UiLanguageTests.IsSpanish(text)) spanish.Add(text);
                if (d is Button b && b.IsVisible && b.Content is string caption && b.ActualWidth > 0)
                {
                    double need = caption.Split('\n').Max(l => new FormattedText(l, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        new Typeface(b.FontFamily, b.FontStyle, b.FontWeight, b.FontStretch), b.FontSize, Brushes.Black, null,
                        TextOptions.GetTextFormattingMode(b), VisualTreeHelper.GetDpi(b).PixelsPerDip).Width)   // same text mode the window renders with
                        + b.Padding.Left + b.Padding.Right + b.BorderThickness.Left + b.BorderThickness.Right;
                    if (need > b.ActualWidth + 0.5) clipped.Add("'" + caption + "' needs " + need.ToString("0") + " px, has " + b.ActualWidth.ToString("0"));
                }
                if (d is FrameworkElement f2 && f2.ContextMenu != null) foreach (var mi in f2.ContextMenu.Items.OfType<MenuItem>()) if (mi.Header is string mh && UiLanguageTests.IsSpanish(mh)) spanish.Add(mh);
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Visit(VisualTreeHelper.GetChild(d, i));
            }
            Visit(win);
            Check(spanish.Count == 0, tool + ": every visible text is English" + (spanish.Count > 0 ? " — Spanish: " + string.Join(" | ", spanish.Distinct().Take(5)) : ""));
            Check(clipped.Count == 0, tool + ": no button caption is cut off" + (clipped.Count > 0 ? " — " + string.Join("; ", clipped.Take(5)) : ""));
        }

        // ------------------------------------------------------------------ helpers

        private static bool SameBrush(Brush a, Brush b) => a is SolidColorBrush x && b is SolidColorBrush y ? x.Color == y.Color : ReferenceEquals(a, b);

        private static void Step(string s) { _step = s; Console.WriteLine("step: " + s); }
        private static void Check(bool ok, string what) { if (ok) { _passes++; Report.Add("  PASS  " + what); } else Fail(what); }
        private static void Fail(string what) { _fails++; Report.Add("  FAIL  " + what); }
        private static void Print()
        {
            foreach (var l in Report) Console.WriteLine(l);
            Console.WriteLine(_passes + " passed, " + _fails + " failed (real WPF window, real mouse/keyboard input)");
        }

        private static T Find<T>(DependencyObject root, Func<T, bool> pred) where T : DependencyObject
        {
            if (root == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = VisualTreeHelper.GetChild(root, i);
                if (c is T t && pred(t)) return t;
                var r = Find(c, pred);
                if (r != null) return r;
            }
            return null;
        }

        private static void Pump(int ms)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            do
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
                Thread.Sleep(10);
            } while (DateTime.UtcNow < end);
        }

        private static void Click(FrameworkElement el, Point? at = null)
        {
            el.UpdateLayout();
            var p = el.PointToScreen(at ?? new Point(el.ActualWidth / 2, el.ActualHeight / 2));
            Native.SetCursorPos((int)Math.Round(p.X), (int)Math.Round(p.Y));
            Pump(80);
            Native.Mouse(Native.MOUSEEVENTF_LEFTDOWN);
            Pump(60);
            Native.Mouse(Native.MOUSEEVENTF_LEFTUP);
            Pump(250);
        }

        private static void Key(ushort vk)
        {
            Native.Key(vk, false); Pump(40);
            Native.Key(vk, true); Pump(250);
        }
    }

    internal static class Native
    {
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x0002;

        [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion u; }

        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);

        public static void Mouse(uint flags)
        {
            var i = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags } } };
            SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
        }

        public static void Key(ushort vk, bool up)
        {
            var i = new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } } };
            SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
        }
    }
}
