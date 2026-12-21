using System.Collections.Generic;
using System.Linq;
using CausaFix.Addin.Bootstrap;
using CausaFix.Shortcuts.Actions;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    /// <summary>
    /// Smart Shortcuts panel. Every item's text is its KS name ("CausaFixIt - …"), the name to search in Revit's
    /// Keyboard Shortcuts dialog. The split button keeps Template Model Categories as its face (not synchronized with
    /// the last item used), so the large button always does the same thing.
    /// </summary>
    public sealed class SmartShortcutsModule : ICausaFixModule
    {
        public string Id => "CausaFix.SmartShortcuts";
        public string Panel => "Smart Shortcuts";

        private static readonly string[] Order =
        {
            ActionCatalog.TemplateModelCategories, ActionCatalog.EditCurrentTemplate, ActionCatalog.TemplateAnnotationCategories, ActionCatalog.TemplateFilters,
            ActionCatalog.TemplateImportedCategories, ActionCatalog.TemplateRevitLinks, ActionCatalog.TemplateWorksets, ActionCatalog.TemplateViewRange,
            ActionCatalog.CurrentViewRange, ActionCatalog.TemplateModelCategoriesEditor
        };

        private static System.Type CommandType(ActionDefinition a) => typeof(SmartShortcutsModule).Assembly.GetType(typeof(SmartShortcutsModule).Namespace + "." + a.CommandClass, true);

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.SmartShortcuts.Template", Text = "Template Actions", Split = true,
                Tooltip = "Opens settings of the view template assigned to the active view (or to the selected viewport).",
                IconGlyph = "TM", IconColor = "#3E5C76",
                Items = Order.Select(ActionCatalog.Get).Select(a => new CommandSpec
                {
                    Name = "CausaFix.SmartShortcuts." + a.Id, Text = a.KsName, CommandType = CommandType(a), AvailabilityType = typeof(ProjectDocumentAvailability),
                    Tooltip = a.Description + (a.Status == SupportStatus.NeedsRevitCheck ? " Native dialog reached by UI Automation." : ""),
                    LongDescription = a.Limitation + " Assign keys in View › User Interface › Keyboard Shortcuts: search \"" + a.KsName + "\".",
                    IconGlyph = a.Scope == TargetScope.CurrentView ? "VR" : a.Route == Route.CustomEditor ? "ED" : "TM", IconColor = "#3E5C76"
                }).ToList()
            },
            new CommandSpec
            {
                Name = "CausaFix.SmartShortcuts.Slots", Text = "Recipe\nSlots",
                Tooltip = "Ten fixed commands for your recipes. Map recipes in Shortcut Manager; assign keys in Revit's Keyboard Shortcuts.",
                IconGlyph = "RS", IconColor = "#3E5C76",
                Items = Enumerable.Range(1, ActionCatalog.SlotCount).Select(i => new CommandSpec
                {
                    Name = "CausaFix.SmartShortcuts.Slot" + i.ToString("00"), Text = ActionCatalog.SlotKsName(i),
                    CommandType = typeof(SmartShortcutsModule).Assembly.GetType(typeof(SmartShortcutsModule).Namespace + "." + ActionCatalog.SlotCommandClass(i), true),
                    AvailabilityType = typeof(ProjectDocumentAvailability), Tooltip = "Runs the recipe mapped to slot " + i.ToString("00") + " in Shortcut Manager.",
                    IconGlyph = i.ToString("00"), IconColor = "#3E5C76"
                }).ToList()
            },
            new CommandSpec
            {
                Name = "CausaFix.SmartShortcuts.Manager", Text = "Shortcut\nManager", CommandType = typeof(ShortcutManagerCommand), AvailabilityType = typeof(AlwaysAvailable),
                Tooltip = "Actions and their Keyboard Shortcuts names, recipes and slots, held-key combinations (1 + 2 …).",
                IconGlyph = "SM", IconColor = "#3E5C76"
            },
            new CommandSpec
            {
                Name = "CausaFix.SmartShortcuts.Pause", Text = "CausaFixIt - Pause Held-Key Combinations", Large = false, CommandType = typeof(PauseHeldKeysCommand), AvailabilityType = typeof(AlwaysAvailable),
                Tooltip = "Pauses or resumes the held-key combinations. Native Revit shortcuts are never affected.",
                IconGlyph = "II", IconColor = "#3E5C76"
            }
        };
    }
}
