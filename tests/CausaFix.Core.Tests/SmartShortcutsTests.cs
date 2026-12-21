using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CausaFix.Shortcuts.Actions;
using CausaFix.Shortcuts.Context;
using CausaFix.Shortcuts.Input;
using CausaFix.Shortcuts.Recipes;
using CausaFix.Shortcuts.Settings;
using CausaFix.Shortcuts.ViewModels;

namespace CausaFix.Core.Tests
{
    /// <summary>Drives the engine with key events and records what ran and what Revit would have received.</summary>
    internal sealed class KeyRig
    {
        public readonly HeldKeyEngine Engine = new HeldKeyEngine();
        public readonly List<string> Ran = new List<string>();
        public readonly List<string> ToRevit = new List<string>();
        public readonly List<string> Notices = new List<string>();
        public bool Eligible = true;

        public KeyRig(KeyGroupMode mode, params (string keys, string action)[] bindings)
        {
            var p = new HeldKeyProfile { Mode = mode, ManagedKeys = new List<string> { "1", "2", "3", "4" } };
            foreach (var (k, a) in bindings) p.Bindings.Add(new KeyBinding { Keys = KeyNames.Parse(k), TargetId = a, Enabled = true });
            Engine.Configure(BindingValidator.Compile(p, new ShortcutSettings().Normalized()));
        }

        public KeyRig Down(string k, bool repeat = false) { Apply(Engine.KeyDown(k, repeat, Eligible), k + "↓"); return this; }
        public KeyRig Up(string k) { Apply(Engine.KeyUp(k, Eligible), k + "↑"); return this; }
        public KeyRig Tap(string k) => Down(k).Up(k);

        private void Apply(InputDecision d, string ev)
        {
            if (!d.Suppress) ToRevit.Add(ev);
            if (d.Fire != null) Ran.Add(d.Fire.Id);
            if (d.Indication != null) Notices.Add(d.Indication);
        }
    }

    public static class SmartShortcutsTests
    {
        private const string A1 = "a.single1", A2 = "a.single2", MC = ActionCatalog.TemplateModelCategories, FI = ActionCatalog.TemplateFilters, AN = ActionCatalog.TemplateAnnotationCategories;

        // The actions must exist for validation; singles use real ids too.
        private static KeyRig Managed() => new KeyRig(KeyGroupMode.ManagedKeyGroup,
            ("1", ActionCatalog.EditCurrentTemplate), ("2", ActionCatalog.CurrentViewRange),
            ("1 + 2", MC), ("1 + 3", FI), ("1 + 4", AN));

        [Test]
        public static void HeldKeys_TapRunsSingleOnceOnRelease_HoldDoesNotRepeat()
        {
            var r = Managed();
            r.Down("1");
            Assert.Equal(0, r.Ran.Count);              // nothing on keydown
            r.Down("1", true).Down("1", true).Down("1", true);
            Assert.Equal(0, r.Ran.Count);              // autorepeat never runs anything
            r.Up("1");
            Assert.Equal(ActionCatalog.EditCurrentTemplate, r.Ran.Single());
            Assert.Equal(0, r.ToRevit.Count);          // managed key never reached Revit (down, repeats and up)
        }

        [Test]
        public static void HeldKeys_CombinationRunsOnlyTheCombinationOnce_BothOrders()
        {
            foreach (var order in new[] { new[] { "1", "2" }, new[] { "2", "1" } })
            {
                var r = Managed();
                r.Down(order[0]).Down(order[1]).Down(order[1], true).Down(order[0], true).Up(order[0]).Up(order[1]);
                Assert.Equal(MC, r.Ran.Single());
                Assert.Equal(0, r.ToRevit.Count);
            }
        }

        [Test]
        public static void HeldKeys_OtherCombinationsDispatchTheirOwnAction_ReleaseInAnyOrder()
        {
            var r = Managed();
            r.Down("1").Down("3").Up("3").Up("1");
            r.Down("1").Down("4").Up("1").Up("4");
            Assert.True(r.Ran.SequenceEqual(new[] { FI, AN }), string.Join(",", r.Ran));
        }

        [Test]
        public static void HeldKeys_NoRetriggerUntilFullRelease_ExtraKeysAndRepress()
        {
            var r = Managed();
            r.Down("1").Down("2");                     // fires 1+2
            r.Up("2").Down("2");                      // partial re-press while 1 still held
            r.Down("3");                              // extra key
            r.Up("3").Up("2").Up("1");
            Assert.Equal(MC, r.Ran.Single());
            r.Tap("1");                               // fully released: rearmed
            Assert.True(r.Ran.SequenceEqual(new[] { MC, ActionCatalog.EditCurrentTemplate }));
            Assert.Equal(0, r.ToRevit.Count);
        }

        [Test]
        public static void HeldKeys_SequentialTapsAreTwoSingles()
        {
            var r = Managed();
            r.Tap("1").Tap("2");
            Assert.True(r.Ran.SequenceEqual(new[] { ActionCatalog.EditCurrentTemplate, ActionCatalog.CurrentViewRange }));
        }

        [Test]
        public static void HeldKeys_UnrecognizedOverlapRunsNothingAndNotifies()
        {
            var r = Managed();
            r.Down("2").Down("3").Up("2").Up("3");
            Assert.Equal(0, r.Ran.Count);
            Assert.Equal(1, r.Notices.Count);
            r.Tap("2");
            Assert.Equal(ActionCatalog.CurrentViewRange, r.Ran.Single());
        }

        [Test]
        public static void HeldKeys_UnrelatedKeyPassesAndCancelsPendingSingle()
        {
            var r = Managed();
            r.Down("1").Down("A").Up("A").Up("1");
            Assert.Equal(0, r.Ran.Count);
            Assert.True(r.ToRevit.SequenceEqual(new[] { "A↓", "A↑" }));
        }

        [Test]
        public static void HeldKeys_IneligibleContextPassesDigitsButKeepsSwallowedKeysBalanced()
        {
            var r = Managed();
            r.Down("1").Down("2");                     // combination fires (opens a dialog)
            r.Eligible = false;                       // the dialog has focus now
            r.Down("2", true).Down("1", true);        // auto-repeat must not type digits into the dialog
            r.Up("1").Up("2");                        // key-ups balanced: swallowed like their downs
            Assert.Equal(0, r.ToRevit.Count);
            r.Tap("3");                               // a fresh digit in the dialog reaches it
            Assert.True(r.ToRevit.SequenceEqual(new[] { "3↓", "3↑" }));
            Assert.Equal(MC, r.Ran.Single());
            r.Eligible = true;
            r.Tap("1");
            Assert.Equal(2, r.Ran.Count);
        }

        [Test]
        public static void HeldKeys_ResetMidGestureNeverRunsOrSticks()
        {
            var r = Managed();
            r.Down("1");
            r.Engine.Reset();                         // focus lost (Alt-Tab)
            r.Up("1");                                // key-up still swallowed (its down was)
            Assert.Equal(0, r.Ran.Count);
            Assert.Equal(0, r.ToRevit.Count);
            Assert.Equal(0, r.Engine.Swallowed.Count);
            // key-up seen by another application: the next fresh press is a normal press
            r.Down("2");
            r.Engine.Reset();
            r.Down("2").Up("2");
            Assert.Equal(ActionCatalog.CurrentViewRange, r.Ran.Single());
        }

        [Test]
        public static void HeldKeys_PreserveNativeModeFirstKeyReachesRevit()
        {
            var r = new KeyRig(KeyGroupMode.PreserveNativeSingles, ("1 + 2", MC));
            r.Down("1").Down("2").Up("2").Up("1");
            Assert.Equal(MC, r.Ran.Single());
            Assert.True(r.ToRevit.SequenceEqual(new[] { "1↓", "1↑" }));   // 1 is native; only 2 was captured
            r.Tap("1").Tap("2");
            Assert.Equal(1, r.Ran.Count);              // sequential taps: native, nothing from CausaFixIt
        }

        [Test]
        public static void HeldKeys_ModifierCombination()
        {
            var r = new KeyRig(KeyGroupMode.PreserveNativeSingles, ("Ctrl + 1", MC));
            r.Down("Ctrl").Down("1").Up("1").Up("Ctrl");
            Assert.Equal(MC, r.Ran.Single());
            Assert.True(r.ToRevit.SequenceEqual(new[] { "Ctrl↓", "Ctrl↑" }));
        }

        [Test]
        public static void Bindings_ValidationRejectsDuplicatesSubsetsAndNativeSingles()
        {
            var s = new ShortcutSettings().Normalized();
            var p = new HeldKeyProfile { Mode = KeyGroupMode.PreserveNativeSingles, ManagedKeys = new List<string> { "1", "2" } };
            KeyBinding B(string k, string a = MC) { var b = new KeyBinding { Keys = KeyNames.Parse(k) ?? new List<string> { "?" + k }, TargetId = a, Enabled = true }; p.Bindings.Add(b); return b; }
            var ok = B("1 + 2");
            var dup = B("2 + 1");
            var three = B("1 + 2 + 3");
            var single = B("1");
            var mods = B("Ctrl + Shift");
            var bad = B("1 + 2", "no.such.action");
            var c = BindingValidator.Check(p, s).ToDictionary(x => x.Binding);
            Assert.Equal(BindingState.Warning, c[ok].State);           // preserve mode: honest warning
            Assert.Equal(BindingState.Invalid, c[dup].State);
            Assert.Contains("Three or more", c[three].Message);
            Assert.Contains("belongs to Revit", c[single].Message);
            Assert.Equal(BindingState.Invalid, c[mods].State);
            Assert.Contains("Unknown action", c[bad].Message);
            p.Mode = KeyGroupMode.ManagedKeyGroup;
            c = BindingValidator.Check(p, s).ToDictionary(x => x.Binding);
            Assert.Equal(BindingState.Warning, c[single].State);        // allowed: managed single runs on release
            Assert.Equal(1, BindingValidator.Compile(p, s).Combos.Count);
        }

        [Test]
        public static void Keys_TopRowAndKeypadAreDifferentAndProfilesAreLayoutIndependent()
        {
            Assert.Equal("1", KeyNames.FromVirtualKey(0x31));
            Assert.Equal("Num1", KeyNames.FromVirtualKey(0x61));
            Assert.Equal("Ctrl", KeyNames.FromVirtualKey(0xA3));
            Assert.Equal("1 + Num 1", KeyNames.Format(KeyNames.Parse("1 + numpad1")));
            Assert.Equal("Ctrl + 2", KeyNames.Format(KeyNames.Parse("2+control")));
            Assert.True(KeyNames.Parse("1 + é") == null);
        }

        [Test]
        public static void Recipes_ValidationAndActionMapping()
        {
            var r = RecipeValidator.ForAction(MC);
            Assert.Equal(0, RecipeValidator.Validate(r).Count);
            Assert.Equal(MC, RecipeValidator.ActionOf(r));
            Assert.Equal(4, r.Steps.Count);
            var bad = new Recipe { Name = "x", Steps = { new RecipeStep { Kind = StepKind.ResolveAssignedTemplate }, new RecipeStep { Kind = StepKind.NavigateTemplateRow, Argument = "Filters" } } };
            var e = RecipeValidator.Validate(bad);
            Assert.True(e.Any(m => m.Contains("resolve the current view first")));
            Assert.True(e.Any(m => m.Contains("open the template editor first")));
            var after = RecipeValidator.ForAction(MC); after.Steps.Add(new RecipeStep { Kind = StepKind.ResolveCurrentView });
            Assert.True(RecipeValidator.Validate(after).Any(m => m.Contains("nothing can follow")));
            var editor = RecipeValidator.ForAction(ActionCatalog.TemplateModelCategoriesEditor);
            Assert.Equal(ActionCatalog.TemplateModelCategoriesEditor, RecipeValidator.ActionOf(editor));
            foreach (var a in ActionCatalog.All) Assert.Equal(a.Id, RecipeValidator.ActionOf(RecipeValidator.ForAction(a.Id)));
            Assert.Equal(ActionCatalog.All.Count, ActionCatalog.All.Select(a => a.CommandClass).Distinct().Count());
        }

        private static ViewContextInfo Plan(long template = 50, string tname = "E - Lighting")
            => new ViewContextInfo
            {
                Document = DocumentKind.Project, ActiveViewId = 10, ActiveViewName = "E-GF", ActiveViewType = "FloorPlan",
                ViewId = 10, ViewName = "E-GF", ViewType = "FloorPlan", TemplateId = template, TemplateElementValid = template >= 0, TemplateName = tname, TemplateViewType = "FloorPlan", ViewsUsingTemplate = 12
            };

        [Test]
        public static void Context_ResolvesAssignedTemplateNeverGuesses()
        {
            var mc = ActionCatalog.Get(MC);
            var ok = ContextRules.Resolve(Plan(), mc);
            Assert.True(ok.Ok, ok.Message);
            Assert.Equal(50L, ok.TemplateId);
            Assert.Contains("12 views", ok.SharedText);
            Assert.Contains("no view template", ContextRules.Resolve(Plan(-1), mc).Message);
            var deleted = Plan(); deleted.TemplateElementValid = false;
            Assert.Contains("no longer exists", ContextRules.Resolve(deleted, mc).Message);
            var dupName = Plan(); dupName.TemplatesWithSameName = 1;
            Assert.False(ContextRules.Resolve(dupName, mc).Ok);
            Assert.True(ContextRules.Resolve(dupName, ActionCatalog.Get(ActionCatalog.TemplateModelCategoriesEditor)).Ok);   // the API editor uses the id
            var excluded = Plan(); excluded.TemplateExcluded.Add("V/G Overrides Model");
            var r = ContextRules.Resolve(excluded, mc);
            Assert.True(r.Ok && r.Notes.Any(n => n.Contains("not included")));
            var sec = Plan(); sec.TemplateViewType = "Section";
            Assert.Contains("not a plan template", ContextRules.Resolve(sec, ActionCatalog.Get(ActionCatalog.TemplateViewRange)).Message);
            var ws = Plan();
            Assert.Contains("not workshared", ContextRules.Resolve(ws, ActionCatalog.Get(ActionCatalog.TemplateWorksets)).Message);
        }

        [Test]
        public static void Context_SheetsSchedulesFamiliesAndCurrentViewRange()
        {
            var mc = ActionCatalog.Get(MC);
            var sheet = Plan(); sheet.ActiveViewType = "DrawingSheet";
            Assert.Contains("Select one viewport", ContextRules.Resolve(sheet, mc).Message);
            sheet.SelectedViewports.Add((1, 10, "E-GF", "FloorPlan"));
            Assert.True(ContextRules.Resolve(sheet, mc).Ok);
            sheet.SelectedViewports.Add((2, 11, "E-L1", "FloorPlan"));
            Assert.Contains("2 viewports", ContextRules.Resolve(sheet, mc).Message);
            var sch = Plan(); sch.ActiveViewType = "Schedule";
            Assert.Contains("schedule", ContextRules.Resolve(sch, mc).Message);
            var fam = Plan(); fam.Document = DocumentKind.Family;
            Assert.Contains("Family Editor", ContextRules.Resolve(fam, mc).Message);
            var vr = ActionCatalog.Get(ActionCatalog.CurrentViewRange);
            Assert.Contains("controlled by its template", ContextRules.Resolve(Plan(), vr).Message);
            var own = Plan(); own.TemplateExcluded.Add("View Range");
            Assert.True(ContextRules.Resolve(own, vr).Ok);
            Assert.True(ContextRules.Resolve(Plan(-1), vr).Ok);
        }

        [Test]
        public static void Settings_RecoverMigrateNewerAndMerge()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cfx-ss-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ShortcutSettingsStore(dir);
                var first = store.Load();
                Assert.Equal(ActionCatalog.All.Count, first.Settings.Actions.Count);
                Assert.Equal(ActionCatalog.SlotCount, first.Settings.Slots.Count);
                Assert.True(first.Settings.ActiveProfile.Bindings.All(b => !b.Enabled), "examples are never enabled silently");
                Assert.False(first.Settings.HeldKeysEnabled);
                var s = first.Settings;
                var rec = RecipeValidator.ForAction(FI); s.Recipes.Add(rec);
                s.Slots[0].RecipeId = rec.Id;
                store.Save(s);
                Assert.Equal(rec.Id, store.Load().Settings.Slots[0].RecipeId);

                File.WriteAllText(store.FilePath, "{ not json");
                var broken = store.Load();
                Assert.Contains("damaged", broken.Messages.Single());
                Assert.True(Directory.GetFiles(dir, "shortcuts.corrupt-*.json").Length == 1);

                store.Save(s);
                File.WriteAllText(store.FilePath, File.ReadAllText(store.FilePath).Replace("\"Format\":1", "\"Format\":0").Replace("\"Format\": 1", "\"Format\": 0"));
                var migrated = store.Load();
                Assert.Contains("migrated", migrated.Messages.Single());
                Assert.True(File.Exists(Path.Combine(dir, "shortcuts.v0.bak.json")));

                File.WriteAllText(store.FilePath, ShortcutSettingsStore.ToJson(s).Replace("\"Format\":1", "\"Format\":9").Replace("\"Format\": 1", "\"Format\": 9"));
                Assert.True(store.Load().ReadOnly);

                // merge: same recipe id with different content gets a new id; occupied slot is kept
                var other = new ShortcutSettings().Normalized();
                var clash = rec.Clone(); clash.Name = "Other"; clash.Steps.RemoveAt(3);
                clash.Steps.Add(new RecipeStep { Kind = StepKind.NavigateTemplateRow, Argument = "RevitLinks" });
                other.Recipes.Add(clash); other.Slots[0].RecipeId = clash.Id; other.Slots[1].RecipeId = clash.Id;
                var log = ShortcutSettingsStore.Merge(s, other);
                Assert.Equal(2, s.Recipes.Count);
                Assert.True(s.Recipes[1].Id != rec.Id);
                Assert.Equal(rec.Id, s.Slots[0].RecipeId);
                Assert.Equal(s.Recipes[1].Id, s.Slots[1].RecipeId);
                Assert.True(log.Any(l => l.Contains("already mapped")));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Test]
        public static void ManagerVm_RecordTestSaveAndSlots()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cfx-sm-" + Guid.NewGuid().ToString("N"));
            try
            {
                var host = new FakeShortcutHost();
                var vm = new ShortcutManagerViewModel(new ShortcutSettingsStore(dir), host, new FakeShortcutDialogs());
                Assert.Equal(ActionCatalog.All.Count, vm.Actions.Count);
                vm.Search = "filters";
                Assert.Equal(1, vm.VisibleActions.Count);
                vm.SelectedAction = vm.VisibleActions[0];
                vm.RunActionCommand.Execute(null);
                Assert.Equal(FI, host.Ran.Single().Id);
                vm.CopyKsNameCommand.Execute(null);
                Assert.Equal("CausaFixIt - Template Filters", host.Copied);

                vm.HeldKeysEnabled = true;
                vm.AddBindingCommand.Execute(null);
                vm.RecordCommand.Execute(null);
                Assert.True(vm.RecordKey(0x31, true) && vm.RecordKey(0x33, true));
                vm.RecordKey(0x31, false); vm.RecordKey(0x33, false);
                Assert.Equal("1 + 3", vm.SelectedBinding.KeysText);
                Assert.Equal(1, host.Ran.Count);               // recording ran nothing (only the earlier Run)
                vm.SelectedBinding.TargetKey = "action:" + AN;
                vm.SelectedBinding.Enabled = true;
                vm.TestBindingCommand.Execute(null);
                Assert.Contains("Annotation Categories", vm.RecordText);
                Assert.Contains("nothing ran", vm.RecordText);

                vm.NewRecipeFromActionCommand.Execute(null);
                vm.Slots[2].RecipeId = vm.SelectedRecipe.Id;
                vm.SaveCommand.Execute(null);
                Assert.Equal(1, host.Applied);
                var back = new ShortcutSettingsStore(dir).Load().Settings;
                Assert.True(back.HeldKeysEnabled);
                Assert.Equal(vm.SelectedRecipe.Id, back.Slots[2].RecipeId);
                Assert.True(back.ActiveProfile.Bindings.Any(b => b.Enabled && b.KeysText == "1 + 3" && b.TargetId == AN));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    public static class TemplateEditorTests
    {
        [Test]
        public static void TemplateEditor_WritesOnlyChangedRowsAndValidates()
        {
            var gw = new FakeTemplateGateway();
            var vm = new TemplateCategoriesViewModel(gw);
            vm.LoadAsync().GetAwaiter().GetResult();
            Assert.Equal(3, vm.Rows.Count);
            Assert.Contains("E - Lighting", vm.Title);
            Assert.False(vm.ApplyCommand.CanExecute(null));
            var walls = vm.Rows.First(r => r.Name == "Walls");
            walls.Visible = false;
            vm.Rows.First(r => r.Name == "Doors").LineWeight = "20";
            vm.ApplyCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            Assert.Equal(0, gw.Applied.Count);                       // validation stopped it: nothing written
            Assert.Contains("1–16", vm.Status);
            vm.Rows.First(r => r.Name == "Doors").LineWeight = "5";
            vm.OkCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            Assert.Equal(2, gw.Applied.Count);
            Assert.True(vm.CloseRequested);
            Assert.Equal(0, vm.ChangedCount);                         // reloaded as the new original
            var fixtures = vm.Rows.First(r => r.Name == "Lighting Fixtures");
            Assert.False(gw.Applied.Contains(fixtures), "untouched categories are not written");
        }

        [Test]
        public static void TemplateEditor_FailedApplyKeepsEdits()
        {
            var gw = new FakeTemplateGateway { Fail = true };
            var vm = new TemplateCategoriesViewModel(gw);
            vm.LoadAsync().GetAwaiter().GetResult();
            vm.Rows[0].Halftone = true;
            vm.OkCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            Assert.False(vm.CloseRequested);
            Assert.Equal(1, vm.ChangedCount);
            Assert.Contains("Nothing was changed", vm.Status);
        }
    }

    internal sealed class FakeTemplateGateway : ITemplateCategoriesGateway
    {
        public bool Fail;
        public List<TemplateCategoryRow> Applied = new List<TemplateCategoryRow>();
        public System.Threading.Tasks.Task<TemplateCategoriesData> Read()
        {
            var d = new TemplateCategoriesData { DocumentKey = "doc", TemplateId = 50, TemplateName = "E - Lighting", SharedText = "Shared template: 12 views" };
            foreach (var n in new[] { "Walls", "Doors", "Lighting Fixtures" }) { var r = new TemplateCategoryRow { Name = n, CategoryId = n.Length }; r.Load(true, false, "", ""); d.Rows.Add(r); }
            return System.Threading.Tasks.Task.FromResult(d);
        }
        public System.Threading.Tasks.Task<TemplateApplyResult> Apply(string documentKey, long templateId, IReadOnlyList<TemplateCategoryRow> changed)
        {
            if (Fail) return System.Threading.Tasks.Task.FromResult(new TemplateApplyResult { Messages = { "The template is borrowed by Ana." } });
            Applied.AddRange(changed);
            return System.Threading.Tasks.Task.FromResult(new TemplateApplyResult { Ok = true, Changed = changed.Count });
        }
    }

    internal sealed class FakeShortcutHost : IShortcutHost
    {
        public List<BindingTarget> Ran = new List<BindingTarget>();
        public int Applied; public string Copied;
        public void Run(BindingTarget target) => Ran.Add(target);
        public void SettingsChanged(ShortcutSettings settings) => Applied++;
        public bool Paused { get; set; }
        public string EngineStatus => Paused ? "Paused" : "Off (test)";
        public void Copy(string text) => Copied = text;
    }

    internal sealed class FakeShortcutDialogs : IShortcutDialogs
    {
        public bool Confirm(string title, string message) => true;
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string Prompt(string title, string label, string defaultValue) => defaultValue;
        public string PickOpen(string title, string filter) => null;
        public string PickSave(string title, string filter, string suggestedName) => null;
    }
}
