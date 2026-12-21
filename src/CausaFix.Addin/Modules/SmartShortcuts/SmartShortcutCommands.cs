using System;
using System.Linq;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.Revit;
using CausaFix.Shortcuts.Actions;
using CausaFix.Shortcuts.Input;
using CausaFix.Shortcuts.ViewModels;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    /// <summary>
    /// Stable command classes. Revit's Keyboard Shortcuts dialog binds keys to these classes (by ribbon item), so they
    /// are never renamed, removed or reused. Each opens its target directly (never the manager).
    /// </summary>
    public abstract class ActionCommandBase : IExternalCommand
    {
        protected abstract string ActionId { get; }
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try { ShortcutRuntime.Run(data.Application, new BindingTarget(false, ActionId), "command"); }
            catch (Exception ex) { Services.Log.Error("Smart Shortcuts " + ActionId, ex); Notifier.Show("Error: " + ex.Message, false); }
            return Result.Succeeded;
        }
    }
    [Transaction(TransactionMode.Manual)] public sealed class EditCurrentViewTemplateCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.EditCurrentTemplate; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateModelCategoriesCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateModelCategories; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateModelCategoriesEditorCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateModelCategoriesEditor; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateAnnotationCategoriesCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateAnnotationCategories; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateFiltersCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateFilters; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateImportedCategoriesCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateImportedCategories; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateRevitLinksCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateRevitLinks; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateWorksetsCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateWorksets; }
    [Transaction(TransactionMode.Manual)] public sealed class TemplateViewRangeCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.TemplateViewRange; }
    [Transaction(TransactionMode.Manual)] public sealed class CurrentViewRangeCommand : ActionCommandBase { protected override string ActionId => ActionCatalog.CurrentViewRange; }

    /// <summary>Recipe slots 01–10: fixed commands, each running the recipe currently mapped to it.</summary>
    public abstract class RecipeSlotCommandBase : IExternalCommand
    {
        protected abstract int Slot { get; }
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try { ShortcutRuntime.RunSlot(data.Application, Slot); }
            catch (Exception ex) { Services.Log.Error("Recipe slot " + Slot, ex); Notifier.Show("Error: " + ex.Message, false); }
            return Result.Succeeded;
        }
    }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot01Command : RecipeSlotCommandBase { protected override int Slot => 1; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot02Command : RecipeSlotCommandBase { protected override int Slot => 2; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot03Command : RecipeSlotCommandBase { protected override int Slot => 3; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot04Command : RecipeSlotCommandBase { protected override int Slot => 4; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot05Command : RecipeSlotCommandBase { protected override int Slot => 5; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot06Command : RecipeSlotCommandBase { protected override int Slot => 6; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot07Command : RecipeSlotCommandBase { protected override int Slot => 7; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot08Command : RecipeSlotCommandBase { protected override int Slot => 8; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot09Command : RecipeSlotCommandBase { protected override int Slot => 9; }
    [Transaction(TransactionMode.Manual)] public sealed class RecipeSlot10Command : RecipeSlotCommandBase { protected override int Slot => 10; }

    [Transaction(TransactionMode.Manual)]
    public sealed class ShortcutManagerCommand : IExternalCommand
    {
        private static ShortcutManagerWindow _window;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if (_window != null) { if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal; _window.Activate(); return Result.Succeeded; }
            RevitDispatcher dispatcher = null;
            var r = ToolLauncher.Open("Shortcut Manager", data, ref message, step =>
            {
                dispatcher = new RevitDispatcher();
                var w = new ShortcutManagerWindow();
                w.DataContext = new ShortcutManagerViewModel(ShortcutRuntime.Store, new ShortcutRuntime.ManagerHost(dispatcher), new WpfDialogs(w));
                Diagnostics.RegisterWindow(w, "CausaFix.Addin.Modules.SmartShortcuts", "CausaFix.Shortcuts.");
                var d = dispatcher;
                w.Closed += (s, e) => { d.Dispose(); _window = null; };
                _window = w;
                return w;
            }, w => { });
            if (r != Result.Succeeded) { _window = null; dispatcher?.Dispose(); }
            return r;
        }
    }

    /// <summary>"CausaFixIt - Pause Held-Key Combinations": toggles the held-key engine (native shortcuts are unaffected).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PauseHeldKeysCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if (!ShortcutRuntime.Settings.HeldKeysEnabled) { Notifier.Show("Held-key combinations are off. Enable them in Shortcut Manager › Held-Key Combinations.", false); return Result.Succeeded; }
            ShortcutRuntime.Paused = !ShortcutRuntime.Paused;
            Notifier.Show(ShortcutRuntime.Paused ? "Held-key combinations paused: every key goes to Revit." : "Held-key combinations resumed. " + ShortcutRuntime.EngineStatus, !ShortcutRuntime.Paused);
            return Result.Succeeded;
        }
    }
}
