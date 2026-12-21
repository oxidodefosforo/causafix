using System;
using System.Collections.Generic;
using System.Linq;

namespace CausaFix.Shortcuts.Actions
{
    /// <summary>Whose settings an action opens.</summary>
    public enum TargetScope { AssignedTemplate = 0, CurrentView }

    /// <summary>The template / view setting an action reaches.</summary>
    public enum TemplateTarget
    {
        TemplateDialog = 0,      // the template itself (dialog with that template selected)
        ModelCategories,
        AnnotationCategories,
        Filters,
        ImportedCategories,
        RevitLinks,
        Worksets,
        ViewRange
    }

    /// <summary>How an action is carried out.</summary>
    public enum Route
    {
        /// <summary>Native Revit dialog reached by posting a documented command and UI Automation.</summary>
        NativeAutomation = 0,
        /// <summary>CausaFixIt's own editor through the public API (explicitly labelled fallback).</summary>
        CustomEditor,
        /// <summary>Not available: the reason is shown.</summary>
        Unavailable
    }

    /// <summary>How sure we are that the route works, shown in the manager with text and an icon.</summary>
    public enum SupportStatus
    {
        /// <summary>Compiled against the Revit API and covered by automated tests (no Revit run needed).</summary>
        Verified = 0,
        /// <summary>Implemented; needs confirmation inside Revit (UI Automation of native dialogs).</summary>
        NeedsRevitCheck,
        Unavailable
    }

    public sealed class ActionDefinition
    {
        public string Id { get; set; } = string.Empty;
        /// <summary>Text of the ribbon item = the name searched in Revit's Keyboard Shortcuts dialog.</summary>
        public string KsName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public TargetScope Scope { get; set; }
        public TemplateTarget Target { get; set; }
        public Route Route { get; set; }
        public SupportStatus Status { get; set; }
        /// <summary>The template property that controls this target (for the "not included in the template" notice).</summary>
        public string TemplateParameter { get; set; } = string.Empty;
        /// <summary>English caption of the row in the View Templates dialog whose Edit... button is pressed (blank: none).</summary>
        public string NativeRow { get; set; } = string.Empty;
        public string Limitation { get; set; } = string.Empty;
        /// <summary>Command class name (stable: never renamed, so shortcuts assigned in Revit keep working).</summary>
        public string CommandClass { get; set; } = string.Empty;

        public string StatusText => Status == SupportStatus.Verified ? "✔ Verified (API)" : Status == SupportStatus.NeedsRevitCheck ? "◐ Needs Revit check" : "✖ Unavailable";
        public string ScopeText => Scope == TargetScope.AssignedTemplate ? "Assigned template (shared)" : "Current view";
        public string RouteText => Route == Route.NativeAutomation ? "Native dialog (UI Automation)" : Route == Route.CustomEditor ? "CausaFixIt editor (API fallback)" : "Not available";
    }

    /// <summary>
    /// The built-in actions. Ids and command classes are stable: a shortcut assigned in Revit's Keyboard Shortcuts
    /// dialog is bound to the command, so they are never renamed or reused.
    /// </summary>
    public static class ActionCatalog
    {
        public const string EditCurrentTemplate = "template.open";
        public const string TemplateModelCategories = "template.vg.model";
        public const string TemplateModelCategoriesEditor = "template.vg.model.editor";
        public const string TemplateAnnotationCategories = "template.vg.annotation";
        public const string TemplateFilters = "template.vg.filters";
        public const string TemplateImportedCategories = "template.vg.imported";
        public const string TemplateRevitLinks = "template.vg.links";
        public const string TemplateWorksets = "template.vg.worksets";
        public const string TemplateViewRange = "template.viewrange";
        public const string CurrentViewRange = "view.viewrange";

        private const string NativeLimit = "Opens Revit's own View Templates dialog (View tab › View Templates › Manage View Templates) and, by UI Automation, selects the template assigned to the view and presses Edit... on the row. Revit English UI only. If any step cannot be found, it stops and says where; it never presses OK.";

        public static readonly IReadOnlyList<ActionDefinition> All = new List<ActionDefinition>
        {
            new ActionDefinition { Id = EditCurrentTemplate, KsName = "CausaFixIt - Edit Current View Template", CommandClass = "EditCurrentViewTemplateCommand",
                Description = "Opens the View Templates dialog with the template assigned to this view selected.", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.TemplateDialog,
                Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit },
            new ActionDefinition { Id = TemplateModelCategories, KsName = "CausaFixIt - Template Model Categories", CommandClass = "TemplateModelCategoriesCommand",
                Description = "Visibility/Graphics of the template assigned to this view, Model Categories tab (V/G Overrides Model › Edit).", Scope = TargetScope.AssignedTemplate,
                Target = TemplateTarget.ModelCategories, TemplateParameter = "V/G Overrides Model", NativeRow = "V/G Overrides Model", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit },
            new ActionDefinition { Id = TemplateModelCategoriesEditor, KsName = "CausaFixIt - Template Model Categories (Editor)", CommandClass = "TemplateModelCategoriesEditorCommand",
                Description = "CausaFixIt's own editor for the Model Categories of the assigned template: visibility, halftone, projection line weight and colour. Fallback through the public API.", Scope = TargetScope.AssignedTemplate,
                Target = TemplateTarget.ModelCategories, TemplateParameter = "V/G Overrides Model", Route = Route.CustomEditor, Status = SupportStatus.Verified,
                Limitation = "Edits a subset only (visible, halftone, projection line weight and colour). Everything else (patterns, cut, transparency, subcategories, detail level) is kept as it is. Not the native dialog." },
            new ActionDefinition { Id = TemplateAnnotationCategories, KsName = "CausaFixIt - Template Annotation Categories", CommandClass = "TemplateAnnotationCategoriesCommand",
                Description = "Visibility/Graphics of the assigned template, Annotation Categories tab.", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.AnnotationCategories,
                TemplateParameter = "V/G Overrides Annotation", NativeRow = "V/G Overrides Annotation", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit },
            new ActionDefinition { Id = TemplateFilters, KsName = "CausaFixIt - Template Filters", CommandClass = "TemplateFiltersCommand",
                Description = "Visibility/Graphics of the assigned template, Filters tab.", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.Filters,
                TemplateParameter = "V/G Overrides Filters", NativeRow = "V/G Overrides Filters", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit },
            new ActionDefinition { Id = TemplateImportedCategories, KsName = "CausaFixIt - Template Imported Categories", CommandClass = "TemplateImportedCategoriesCommand",
                Description = "Visibility/Graphics of the assigned template, Imported Categories tab.", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.ImportedCategories,
                TemplateParameter = "V/G Overrides Import", NativeRow = "V/G Overrides Import", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit },
            new ActionDefinition { Id = TemplateRevitLinks, KsName = "CausaFixIt - Template Revit Links", CommandClass = "TemplateRevitLinksCommand",
                Description = "Visibility/Graphics of the assigned template, Revit Links tab.", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.RevitLinks,
                TemplateParameter = "V/G Overrides RVT Links", NativeRow = "V/G Overrides RVT Links", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit },
            new ActionDefinition { Id = TemplateWorksets, KsName = "CausaFixIt - Template Worksets", CommandClass = "TemplateWorksetsCommand",
                Description = "Visibility/Graphics of the assigned template, Worksets tab (workshared models only).", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.Worksets,
                TemplateParameter = "V/G Overrides Worksets", NativeRow = "V/G Overrides Worksets", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck,
                Limitation = NativeLimit + " Only in workshared models (the row does not exist otherwise)." },
            new ActionDefinition { Id = TemplateViewRange, KsName = "CausaFixIt - Template View Range", CommandClass = "TemplateViewRangeCommand",
                Description = "View Range of the assigned template (plan templates only).", Scope = TargetScope.AssignedTemplate, Target = TemplateTarget.ViewRange,
                TemplateParameter = "View Range", NativeRow = "View Range", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck, Limitation = NativeLimit + " Plan templates only." },
            new ActionDefinition { Id = CurrentViewRange, KsName = "CausaFixIt - Current View Range", CommandClass = "CurrentViewRangeCommand",
                Description = "View Range of the current plan view itself (not its template), from the Properties palette's View Range › Edit....", Scope = TargetScope.CurrentView, Target = TemplateTarget.ViewRange,
                TemplateParameter = "View Range", NativeRow = "View Range", Route = Route.NativeAutomation, Status = SupportStatus.NeedsRevitCheck,
                Limitation = "Presses Edit... on the View Range row of the Properties palette by UI Automation (palette must be open; Revit English UI). If the View Range is controlled by the template the row is read-only: the action says so and offers Template View Range." },
        };

        public static ActionDefinition Get(string id) => All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));
        public static bool Exists(string id) => Get(id) != null;

        /// <summary>Recipe slots: a finite, stable pool of commands, each running the recipe mapped to it.</summary>
        public const int SlotCount = 10;
        public static string SlotKsName(int slot) => "CausaFixIt - Recipe Slot " + slot.ToString("00");
        public static string SlotCommandClass(int slot) => "RecipeSlot" + slot.ToString("00") + "Command";
    }
}
