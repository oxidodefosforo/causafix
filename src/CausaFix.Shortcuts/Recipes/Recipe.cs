using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using CausaFix.Shortcuts.Actions;

namespace CausaFix.Shortcuts.Recipes
{
    /// <summary>Typed steps a recipe can combine. Not a click recorder: each step is something CausaFixIt implements.</summary>
    public enum StepKind
    {
        ResolveCurrentView = 0,
        ResolveAssignedTemplate,
        /// <summary>Open the View Templates dialog with the resolved template selected (terminal unless followed by a navigation).</summary>
        OpenTemplateEditor,
        /// <summary>Press Edit... on one row of the open template editor (terminal). Argument: a <see cref="TemplateTarget"/>.</summary>
        NavigateTemplateRow,
        /// <summary>Open CausaFixIt's Model Categories editor for the resolved template (terminal).</summary>
        OpenModelCategoriesEditor,
        /// <summary>Press Edit... on the current view's View Range in the Properties palette (terminal).</summary>
        OpenCurrentViewRange,
        /// <summary>Run one built-in action (terminal). Argument: action id.</summary>
        RunAction
    }

    [DataContract]
    public sealed class RecipeStep
    {
        [DataMember(Order = 1)] public StepKind Kind { get; set; }
        [DataMember(Order = 2)] public string Argument { get; set; } = string.Empty;
        public RecipeStep Clone() => new RecipeStep { Kind = Kind, Argument = Argument };
        public string Text
        {
            get
            {
                switch (Kind)
                {
                    case StepKind.ResolveCurrentView: return "Resolve current view";
                    case StepKind.ResolveAssignedTemplate: return "Resolve assigned template";
                    case StepKind.OpenTemplateEditor: return "Open template editor";
                    case StepKind.NavigateTemplateRow: return "Navigate to " + RowLabel(Argument);
                    case StepKind.OpenModelCategoriesEditor: return "Open CausaFixIt Model Categories editor";
                    case StepKind.OpenCurrentViewRange: return "Open current view's View Range";
                    default: return "Run '" + (ActionCatalog.Get(Argument)?.KsName ?? Argument) + "'";
                }
            }
        }

        public static string RowLabel(string target)
            => Enum.TryParse(target, out TemplateTarget t) ? Recipe.TargetLabels[t] : target;
    }

    [DataContract]
    public sealed class Recipe
    {
        [DataMember(Order = 1)] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember(Order = 2)] public string Name { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string Description { get; set; } = string.Empty;
        [DataMember(Order = 4)] public List<RecipeStep> Steps { get; set; } = new List<RecipeStep>();

        public Recipe Clone() => new Recipe { Id = Id, Name = Name, Description = Description, Steps = (Steps ?? new List<RecipeStep>()).Select(s => s.Clone()).ToList() };

        public static readonly IReadOnlyDictionary<TemplateTarget, string> TargetLabels = new Dictionary<TemplateTarget, string>
        {
            [TemplateTarget.TemplateDialog] = "the template",
            [TemplateTarget.ModelCategories] = "Model Categories",
            [TemplateTarget.AnnotationCategories] = "Annotation Categories",
            [TemplateTarget.Filters] = "Filters",
            [TemplateTarget.ImportedCategories] = "Imported Categories",
            [TemplateTarget.RevitLinks] = "Revit Links",
            [TemplateTarget.Worksets] = "Worksets",
            [TemplateTarget.ViewRange] = "View Range",
        };
    }

    /// <summary>What a valid recipe resolves to: exactly one built-in action (the execution layer is shared with the commands).</summary>
    public static class RecipeValidator
    {
        public static List<string> Validate(Recipe r)
        {
            var e = new List<string>();
            if (r == null) { e.Add("No recipe."); return e; }
            if (string.IsNullOrWhiteSpace(r.Name)) e.Add("Give the recipe a name.");
            var s = r.Steps ?? new List<RecipeStep>();
            if (s.Count == 0) { e.Add("Add at least one step."); return e; }
            bool view = false, template = false, editor = false, terminal = false;
            for (int i = 0; i < s.Count; i++)
            {
                var st = s[i];
                string at = "Step " + (i + 1) + " (" + st.Text + "): ";
                if (terminal) { e.Add(at + "nothing can follow a step that opens a dialog or editor."); break; }
                switch (st.Kind)
                {
                    case StepKind.ResolveCurrentView:
                        if (view) e.Add(at + "the view is already resolved.");
                        view = true; break;
                    case StepKind.ResolveAssignedTemplate:
                        if (!view) e.Add(at + "resolve the current view first.");
                        if (template) e.Add(at + "the template is already resolved.");
                        template = true; break;
                    case StepKind.OpenTemplateEditor:
                        if (!template) e.Add(at + "resolve the assigned template first.");
                        editor = true; break;
                    case StepKind.NavigateTemplateRow:
                        if (!editor) e.Add(at + "open the template editor first.");
                        if (!Enum.TryParse(st.Argument, out TemplateTarget t) || t == TemplateTarget.TemplateDialog) e.Add(at + "choose a row (Model Categories, Filters, …).");
                        terminal = true; break;
                    case StepKind.OpenModelCategoriesEditor:
                        if (!template) e.Add(at + "resolve the assigned template first.");
                        if (editor) e.Add(at + "the native template dialog is already open; CausaFixIt's editor cannot run inside it.");
                        terminal = true; break;
                    case StepKind.OpenCurrentViewRange:
                        if (!view) e.Add(at + "resolve the current view first.");
                        if (template || editor) e.Add(at + "the current view's View Range is not a template step.");
                        terminal = true; break;
                    case StepKind.RunAction:
                        if (!ActionCatalog.Exists(st.Argument)) e.Add(at + "unknown action '" + st.Argument + "'.");
                        if (i != 0 || s.Count != 1) e.Add(at + "'Run action' must be the only step.");
                        terminal = true; break;
                    default:
                        e.Add(at + "unsupported step."); break;
                }
            }
            if (e.Count == 0 && !terminal && !editor) e.Add("The recipe resolves but opens nothing: end with a step that opens a dialog or editor.");
            return e;
        }

        /// <summary>The built-in action a valid recipe runs.</summary>
        public static string ActionOf(Recipe r)
        {
            if (Validate(r).Count > 0) return null;
            var last = r.Steps.Last();
            switch (last.Kind)
            {
                case StepKind.RunAction: return last.Argument;
                case StepKind.OpenTemplateEditor: return ActionCatalog.EditCurrentTemplate;
                case StepKind.OpenModelCategoriesEditor: return ActionCatalog.TemplateModelCategoriesEditor;
                case StepKind.OpenCurrentViewRange: return ActionCatalog.CurrentViewRange;
                case StepKind.NavigateTemplateRow:
                    var t = (TemplateTarget)Enum.Parse(typeof(TemplateTarget), last.Argument);
                    return ActionCatalog.All.First(a => a.Scope == TargetScope.AssignedTemplate && a.Route == Route.NativeAutomation && a.Target == t).Id;
            }
            return null;
        }

        /// <summary>The recipe that is the same as a built-in action (shown as an example and used by "New from action").</summary>
        public static Recipe ForAction(string actionId)
        {
            var a = ActionCatalog.Get(actionId) ?? throw new ArgumentException("Unknown action " + actionId);
            var r = new Recipe { Name = a.KsName.Replace("CausaFixIt - ", ""), Description = a.Description };
            r.Steps.Add(new RecipeStep { Kind = StepKind.ResolveCurrentView });
            if (a.Scope == TargetScope.CurrentView) { r.Steps.Add(new RecipeStep { Kind = StepKind.OpenCurrentViewRange }); return r; }
            r.Steps.Add(new RecipeStep { Kind = StepKind.ResolveAssignedTemplate });
            if (a.Route == Route.CustomEditor) { r.Steps.Add(new RecipeStep { Kind = StepKind.OpenModelCategoriesEditor }); return r; }
            r.Steps.Add(new RecipeStep { Kind = StepKind.OpenTemplateEditor });
            if (a.Target != TemplateTarget.TemplateDialog) r.Steps.Add(new RecipeStep { Kind = StepKind.NavigateTemplateRow, Argument = a.Target.ToString() });
            return r;
        }
    }
}
