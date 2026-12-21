using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using CausaFix.Addin.Shared;
using CausaFix.Shortcuts.Actions;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    /// <summary>
    /// Native dialog navigation by Windows UI Automation, separated from everything else.
    ///
    /// Sequence (template actions): the command, in its Revit API context, resolves the template and POSTS the documented
    /// command PostableCommand.ManageViewTemplates, then starts this navigator and returns. Revit then opens its modal
    /// "View Templates" dialog. This worker thread (never the Revit API) waits for that dialog in the current process,
    /// selects the list item whose name is exactly the template's name (unique: checked before posting), and — for a
    /// target row — invokes the "Edit..." button on the same row as the caption ("V/G Overrides Model", …), then waits
    /// for the Visibility/Graphics (or View Range) dialog and selects the tab.
    ///
    /// Rules: bounded waits with cancellation; no coordinates, no keystrokes, no Tab counting, no reflection into Revit;
    /// only top-level windows of this process with the expected English titles; never presses OK/Apply/Cancel. When a
    /// step cannot be found it stops and reports the stage; whatever dialog is open stays open for the user.
    /// One run at a time; cancelled on document closing and shutdown.
    /// </summary>
    public static class NativeNavigator
    {
        private static int _running;
        private static CancellationTokenSource _cts;
        private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(10), StepTimeout = TimeSpan.FromSeconds(4);

        public const string TemplatesDialogTitle = "View Templates";
        public const string VgTitlePrefix = "Visibility/Graphic Overrides";
        public const string ViewRangeTitle = "View Range";

        public static bool Busy => Volatile.Read(ref _running) == 1;

        public static void CancelAll() { try { _cts?.Cancel(); } catch (Exception) { } }

        private static string Tab(TemplateTarget t)
        {
            switch (t)
            {
                case TemplateTarget.ModelCategories: return "Model Categories";
                case TemplateTarget.AnnotationCategories: return "Annotation Categories";
                case TemplateTarget.Filters: return "Filters";
                case TemplateTarget.ImportedCategories: return "Imported Categories";
                case TemplateTarget.RevitLinks: return "Revit Links";
                case TemplateTarget.Worksets: return "Worksets";
                default: return null;
            }
        }

        /// <summary>Starts the template navigation. <paramref name="report"/> is called once on the UI dispatcher: (message, success).</summary>
        public static bool StartTemplate(string templateName, ActionDefinition action, Action<string, bool> report)
            => Start(token => Template(templateName, action, token), report);

        /// <summary>Properties palette › View Range › Edit... of the active view (no command posted).</summary>
        public static bool StartPropertiesViewRange(IntPtr revitMainWindow, Action<string, bool> report)
            => Start(token => PropertiesViewRange(revitMainWindow, token), report);

        private static bool Start(Func<CancellationToken, (string, bool)> work, Action<string, bool> report)
        {
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return false;
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));   // hard upper bound for the whole run
            _cts = cts;
            Task.Run(() =>
            {
                (string msg, bool ok) r;
                try { r = work(cts.Token); }
                catch (OperationCanceledException) { r = ("Stopped: the navigation was cancelled (timeout, document closed or Revit closing).", false); }
                catch (Exception ex) { r = ("Stopped: " + ex.Message, false); Services.Log.Error("Smart Shortcuts navigation", ex); }
                finally { _cts = null; cts.Dispose(); Volatile.Write(ref _running, 0); }
                Services.Log.Info("Smart Shortcuts navigation: " + (r.ok ? "OK " : "STOP ") + r.msg);
                try { ui.BeginInvoke(new Action(() => report(r.msg, r.ok))); } catch (Exception) { }
            });
            return true;
        }

        // ------------------------------------------------------------------ template dialog

        private static (string, bool) Template(string templateName, ActionDefinition action, CancellationToken token)
        {
            int pid = Process.GetCurrentProcess().Id;
            var dialog = WaitForWindow(pid, w => w.Current.Name == TemplatesDialogTitle, DialogTimeout, token);
            if (dialog == null) return ("Stopped at stage 1: the '" + TemplatesDialogTitle + "' dialog did not open (Revit English UI is required; another dialog may have been open).", false);

            var item = FindTemplateItem(dialog, templateName, token);
            if (item == null) return ("Stopped at stage 2: '" + templateName + "' was not found in the View Templates list. The dialog is open: select it there.", false);
            if (!(item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object sp) && sp is SelectionItemPattern sel))
                return ("Stopped at stage 2: the list item of '" + templateName + "' cannot be selected by UI Automation. The dialog is open: select it there.", false);
            try { (item.TryGetCurrentPattern(ScrollItemPattern.Pattern, out object scp) ? scp as ScrollItemPattern : null)?.ScrollIntoView(); } catch (Exception) { }
            sel.Select();
            if (!WaitUntil(() => sel.Current.IsSelected, StepTimeout, token)) return ("Stopped at stage 2: '" + templateName + "' could not be selected.", false);
            if (action.Target == TemplateTarget.TemplateDialog) return ("View Templates opened with '" + templateName + "' selected. OK / Apply / Cancel are yours.", true);

            var edit = FindEditButtonOnRow(dialog, action.NativeRow, token);
            if (edit == null) return ("Stopped at stage 3: the '" + action.NativeRow + "' row (or its Edit... button) is not exposed to UI Automation. '" + templateName + "' is selected: press Edit... on that row.", false);
            if (!(edit.TryGetCurrentPattern(InvokePattern.Pattern, out object ip) && ip is InvokePattern invoke))
                return ("Stopped at stage 3: the Edit... button of '" + action.NativeRow + "' cannot be pressed by UI Automation.", false);
            invoke.Invoke();

            bool viewRange = action.Target == TemplateTarget.ViewRange;
            var editor = WaitForWindow(pid, w => viewRange ? w.Current.Name == ViewRangeTitle : w.Current.Name.StartsWith(VgTitlePrefix, StringComparison.Ordinal), DialogTimeout, token);
            if (editor == null) return ("Stopped at stage 4: the " + (viewRange ? "View Range" : "Visibility/Graphics") + " dialog did not open.", false);
            if (!viewRange && editor.Current.Name.IndexOf(templateName, StringComparison.Ordinal) < 0)
                return ("Stopped at stage 4: the Visibility/Graphics dialog that opened does not name '" + templateName + "' ('" + editor.Current.Name + "'). Check it before changing anything.", false);
            string tab = Tab(action.Target);
            if (tab != null)
            {
                var tabItem = editor.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem), new PropertyCondition(AutomationElement.NameProperty, tab)));
                if (tabItem == null || !(tabItem.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object tp) && tp is SelectionItemPattern tsel))
                    return ("Visibility/Graphics of '" + templateName + "' is open, but the '" + tab + "' tab could not be selected automatically.", false);
                tsel.Select();
                WaitUntil(() => tsel.Current.IsSelected, StepTimeout, token);
            }
            return ((viewRange ? "View Range" : tab) + " of template '" + templateName + "' is open (shared settings).", true);
        }

        private static AutomationElement FindTemplateItem(AutomationElement dialog, string name, CancellationToken token)
        {
            var cond = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem), new PropertyCondition(AutomationElement.NameProperty, name));
            AutomationElement found = null;
            WaitUntil(() => (found = Unique(dialog.FindAll(TreeScope.Descendants, cond))) != null, StepTimeout, token);
            if (found != null) return found;
            // the list may be filtered by view type: choose "<all>" in the filter combo box (UI state only, nothing in the model)
            foreach (AutomationElement combo in dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox)))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object ep)) ((ExpandCollapsePattern)ep).Expand();
                    var all = combo.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem), new PropertyCondition(AutomationElement.NameProperty, "<all>")));
                    if (all != null && all.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object ap)) ((SelectionItemPattern)ap).Select();
                    if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object ep2)) ((ExpandCollapsePattern)ep2).Collapse();
                    if (all != null && WaitUntil(() => (found = Unique(dialog.FindAll(TreeScope.Descendants, cond))) != null, StepTimeout, token)) return found;
                }
                catch (ElementNotAvailableException) { }
            }
            return null;
        }

        private static AutomationElement Unique(AutomationElementCollection c) => c != null && c.Count == 1 ? c[0] : null;

        /// <summary>
        /// The Edit... button on the same row as the caption: a button whose vertical extent overlaps the caption's
        /// (row relationship read from UIA bounding boxes; the button is pressed through InvokePattern, never clicked).
        /// </summary>
        private static AutomationElement FindEditButtonOnRow(AutomationElement root, string caption, CancellationToken token)
        {
            AutomationElement result = null;
            WaitUntil(() =>
            {
                var captions = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, caption));
                if (captions.Count == 0) return false;
                var buttons = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                                  .Cast<AutomationElement>().Where(b => b.Current.Name.StartsWith("Edit", StringComparison.Ordinal)).ToList();
                foreach (AutomationElement c in captions)
                {
                    Rect cr = c.Current.BoundingRectangle;
                    if (cr.IsEmpty) continue;
                    var onRow = buttons.Where(b => { var br = b.Current.BoundingRectangle; return !br.IsEmpty && br.Top < cr.Bottom && br.Bottom > cr.Top && br.Left > cr.Left; }).ToList();
                    if (onRow.Count == 1) { result = onRow[0]; return true; }
                }
                return false;
            }, StepTimeout, token);
            return result;
        }

        // ------------------------------------------------------------------ properties palette

        private static (string, bool) PropertiesViewRange(IntPtr mainWindow, CancellationToken token)
        {
            int pid = Process.GetCurrentProcess().Id;
            var main = AutomationElement.FromHandle(mainWindow);
            var palette = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Properties"))
                          ?? FindTopLevel(pid, w => w.Current.Name == "Properties");
            if (palette == null) return ("Stopped at stage 1: the Properties palette is not open (View tab › User Interface › Properties).", false);
            var edit = FindEditButtonOnRow(palette, "View Range", token);
            if (edit == null) return ("Stopped at stage 2: the View Range row (or its Edit... button) of the Properties palette is not exposed to UI Automation.", false);
            if (!edit.Current.IsEnabled) return ("The View Range of this view is controlled by its template (Edit... is disabled). Use 'CausaFixIt - Template View Range'.", false);
            if (!(edit.TryGetCurrentPattern(InvokePattern.Pattern, out object ip) && ip is InvokePattern invoke)) return ("Stopped at stage 2: Edit... cannot be pressed by UI Automation.", false);
            invoke.Invoke();
            var dlg = WaitForWindow(pid, w => w.Current.Name == ViewRangeTitle, DialogTimeout, token);
            return dlg == null ? ("Stopped at stage 3: the View Range dialog did not open.", false) : ("View Range of the current view is open.", true);
        }

        // ------------------------------------------------------------------ helpers (bounded, cancellable)

        private static AutomationElement FindTopLevel(int pid, Func<AutomationElement, bool> match)
        {
            foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, pid)))
            {
                try { if (match(w)) return w; } catch (ElementNotAvailableException) { }
            }
            return null;
        }

        private static AutomationElement WaitForWindow(int pid, Func<AutomationElement, bool> match, TimeSpan timeout, CancellationToken token)
        {
            AutomationElement found = null;
            WaitUntil(() => (found = FindTopLevel(pid, match)) != null, timeout, token);
            return found;
        }

        private static bool WaitUntil(Func<bool> condition, TimeSpan timeout, CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                token.ThrowIfCancellationRequested();
                try { if (condition()) return true; } catch (ElementNotAvailableException) { }
                if (token.WaitHandle.WaitOne(120)) token.ThrowIfCancellationRequested();
            }
            return false;
        }
    }
}
