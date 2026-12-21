using System.Collections.Generic;
using CausaFix.Shortcuts.Actions;

namespace CausaFix.Shortcuts.Context
{
    public enum DocumentKind { None = 0, Family, Project }

    /// <summary>Everything read from Revit (in a valid API context) to decide the target. Ids are document-scoped.</summary>
    public sealed class ViewContextInfo
    {
        public DocumentKind Document { get; set; }
        public string DocumentKey { get; set; } = string.Empty;
        public bool ReadOnly { get; set; }

        /// <summary>The active graphical view (a sheet when a sheet is active; the view of an activated viewport otherwise).</summary>
        public long ActiveViewId { get; set; }
        public string ActiveViewName { get; set; } = string.Empty;
        /// <summary>Revit ViewType name ("FloorPlan", "DrawingSheet", "Schedule", "ThreeD", …).</summary>
        public string ActiveViewType { get; set; } = string.Empty;
        public bool ActiveViewIsTemplate { get; set; }
        /// <summary>Viewports selected on the active sheet, with their view (only filled when a sheet is active).</summary>
        public List<(long viewportId, long viewId, string viewName, string viewType)> SelectedViewports { get; set; } = new List<(long, long, string, string)>();

        // The resolved view (active view, or the view of the single selected viewport) and its template, filled by the reader.
        public long ViewId { get; set; }
        public string ViewName { get; set; } = string.Empty;
        public string ViewType { get; set; } = string.Empty;
        public bool IsDependent { get; set; }
        public bool TemporaryViewPropertiesActive { get; set; }
        public long TemplateId { get; set; } = -1;
        public bool TemplateElementValid { get; set; }
        public string TemplateName { get; set; } = string.Empty;
        public string TemplateViewType { get; set; } = string.Empty;
        /// <summary>Other templates with exactly the same name (the native list is found by name).</summary>
        public int TemplatesWithSameName { get; set; }
        public int ViewsUsingTemplate { get; set; }
        /// <summary>Template properties NOT controlled by the template ("Include" unticked), by caption.</summary>
        public List<string> TemplateExcluded { get; set; } = new List<string>();
        public bool Workshared { get; set; }
    }

    public sealed class ContextResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; } = string.Empty;
        /// <summary>Not an error: shown with the action (e.g. the property is not included in the template).</summary>
        public List<string> Notes { get; } = new List<string>();
        public long ViewId { get; set; }
        public string ViewName { get; set; } = string.Empty;
        public long TemplateId { get; set; } = -1;
        public string TemplateName { get; set; } = string.Empty;
        public bool ViaViewport { get; set; }
        /// <summary>"Shared template: 12 views" — unobtrusive, shown with the template name.</summary>
        public string SharedText { get; set; } = string.Empty;
    }

    /// <summary>
    /// Decides the view and template an action applies to. Pure (tested): the Revit reader fills
    /// <see cref="ViewContextInfo"/>, this never guesses — no template by name, no first item, no cached choice.
    /// </summary>
    public static class ContextRules
    {
        private static readonly HashSet<string> NotGraphical = new HashSet<string> { "Schedule", "PanelSchedule", "ColumnSchedule", "Report", "CostReport", "LoadsReport", "PresureLossReport", "ProjectBrowser", "SystemBrowser", "Internal", "Undefined", "Walkthrough", "Rendering" };
        private static readonly HashSet<string> PlanTypes = new HashSet<string> { "FloorPlan", "CeilingPlan", "EngineeringPlan", "AreaPlan" };

        /// <summary>Step 1: which view. A sheet needs exactly one selected viewport (or an activated viewport, which makes its view the active view).</summary>
        public static ContextResult ResolveView(ViewContextInfo c)
        {
            var r = new ContextResult();
            if (c.Document == DocumentKind.None) return Fail(r, "No project is open.");
            if (c.Document == DocumentKind.Family) return Fail(r, "Smart Shortcuts work in project documents, not in the Family Editor.");
            if (c.ActiveViewId <= 0) return Fail(r, "There is no active view.");
            if (c.ActiveViewIsTemplate) return Fail(r, "The active view is a view template.");
            if (c.ActiveViewType == "DrawingSheet")
            {
                if (c.SelectedViewports.Count == 0) return Fail(r, "A sheet is active. Select one viewport (or activate it by double-clicking) to choose the view.");
                if (c.SelectedViewports.Count > 1) return Fail(r, c.SelectedViewports.Count + " viewports are selected. Select exactly one.");
                var vp = c.SelectedViewports[0];
                r.ViewId = vp.viewId; r.ViewName = vp.viewName; r.ViaViewport = true;
                if (NotGraphical.Contains(vp.viewType)) return Fail(r, "The selected viewport shows a " + vp.viewType + " view, which has no view template of this kind.");
            }
            else
            {
                if (NotGraphical.Contains(c.ActiveViewType)) return Fail(r, "The active view is a " + Readable(c.ActiveViewType) + "; open a graphical view (plan, section, elevation, 3D, drafting).");
                r.ViewId = c.ActiveViewId; r.ViewName = c.ActiveViewName;
            }
            r.Ok = true;
            return r;
        }

        /// <summary>Step 2 for template actions: the template really assigned to the resolved view (validated element).</summary>
        public static ContextResult ResolveTemplate(ViewContextInfo c, ActionDefinition action)
        {
            var r = ResolveView(c);
            if (!r.Ok) return r;
            if (c.ViewId != r.ViewId) return Fail(r, "The view changed while the shortcut was running. Run it again.");
            if (c.TemplateId < 0) return Fail(r, "'" + r.ViewName + "' has no view template assigned. Assign one in Properties › View Template (CausaFixIt does not assign one for you).");
            if (!c.TemplateElementValid) return Fail(r, "The template assigned to '" + r.ViewName + "' no longer exists (deleted or not loaded).");
            r.TemplateId = c.TemplateId; r.TemplateName = c.TemplateName;
            if (action.Route == Route.NativeAutomation && c.TemplatesWithSameName > 0)
                return Fail(r, "Another template has the same name as '" + c.TemplateName + "'; the native list cannot tell them apart. Rename one of them.");
            if (action.Target == TemplateTarget.ViewRange && !PlanTypes.Contains(c.TemplateViewType))
                return Fail(r, "The template '" + c.TemplateName + "' is not a plan template: it has no View Range.");
            if (action.Target == TemplateTarget.Worksets && !c.Workshared)
                return Fail(r, "This model is not workshared: templates have no Worksets setting here.");
            if (!string.IsNullOrEmpty(action.TemplateParameter) && c.TemplateExcluded.Contains(action.TemplateParameter))
                r.Notes.Add("'" + action.TemplateParameter + "' is not included in this template (Include unticked): editing it changes the template's stored value, but views keep their own setting. Include was not changed.");
            if (c.IsDependent) r.Notes.Add("'" + r.ViewName + "' is a dependent view; its template is shared with its parent.");
            if (c.TemporaryViewPropertiesActive) r.Notes.Add("Temporary View Properties are active in this view; what you see is not the template.");
            r.SharedText = "Shared template" + (c.ViewsUsingTemplate > 0 ? ": " + c.ViewsUsingTemplate + " view" + (c.ViewsUsingTemplate == 1 ? "" : "s") : "");
            if (c.ReadOnly) return Fail(r, "The document is read-only.");
            r.Ok = true;
            return r;
        }

        /// <summary>For the current view's own View Range: a plan view whose View Range is not controlled by its template.</summary>
        public static ContextResult ResolveCurrentViewRange(ViewContextInfo c)
        {
            var r = ResolveView(c);
            if (!r.Ok) return r;
            if (r.ViaViewport) return Fail(r, "Current View Range uses the Properties palette of the active view: activate the viewport (double-click) first.");
            if (!PlanTypes.Contains(c.ViewType)) return Fail(r, "'" + r.ViewName + "' is not a plan view: it has no View Range.");
            if (c.TemplateId >= 0 && c.TemplateElementValid && !c.TemplateExcluded.Contains("View Range"))
                return Fail(r, "The View Range of '" + r.ViewName + "' is controlled by its template '" + c.TemplateName + "'. Use 'CausaFixIt - Template View Range' to change it.");
            if (c.ReadOnly) return Fail(r, "The document is read-only.");
            r.Ok = true;
            return r;
        }

        public static ContextResult Resolve(ViewContextInfo c, ActionDefinition a)
            => a.Scope == TargetScope.CurrentView ? ResolveCurrentViewRange(c) : ResolveTemplate(c, a);

        private static ContextResult Fail(ContextResult r, string message) { r.Ok = false; r.Message = message; return r; }

        private static string Readable(string viewType)
        {
            switch (viewType)
            {
                case "Schedule": case "PanelSchedule": case "ColumnSchedule": return "schedule";
                case "ProjectBrowser": case "SystemBrowser": return "browser";
                default: return viewType;
            }
        }
    }
}
