using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Autodesk.Revit.UI;
using CausaFix.Addin.Shared;
using CausaFix.Revit;
using CausaFix.Revit.Shortcuts;
using CausaFix.Shortcuts.Actions;
using CausaFix.Shortcuts.Context;
using CausaFix.Shortcuts.Input;
using CausaFix.Shortcuts.Recipes;
using CausaFix.Shortcuts.Settings;
using CausaFix.Shortcuts.ViewModels;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    /// <summary>
    /// Smart Shortcuts runtime: settings, the held-key hook and its ExternalEvent dispatcher, and the shared execution
    /// layer used by the ribbon/KS commands, the recipe slots, the held-key combinations and the manager's Run button.
    /// </summary>
    public static class ShortcutRuntime
    {
        private static IntPtr _mainWindow;
        private static HeldKeyHook _hook;
        private static ExternalEvent _dispatchEvent;
        private static readonly HeldKeyDispatcher Dispatch = new HeldKeyDispatcher();
        private static string _hookError = string.Empty;

        public static ShortcutSettingsStore Store { get; } = new ShortcutSettingsStore(Path.Combine(Core.Settings.SettingsStore.DefaultRoot, "Shortcuts"));
        public static ShortcutSettings Settings { get; private set; } = new ShortcutSettings().Normalized();
        public static IntPtr MainWindow => _mainWindow;
        public static event Action StatusChanged;

        /// <summary>Called from App.OnStartup (API context): loads settings, installs the hook only when enabled.</summary>
        public static void Startup(UIControlledApplication app)
        {
            try
            {
                _mainWindow = app.MainWindowHandle;
                var load = Store.Load();
                Settings = load.Settings;
                foreach (var m in load.Messages) Services.Log.Warn("Smart Shortcuts: " + m);
                _dispatchEvent = ExternalEvent.Create(Dispatch);
                ApplySettings(Settings);
                app.ControlledApplication.DocumentClosing += (s, e) => { _hook?.Engine.Reset(); NativeNavigator.CancelAll(); };
                app.ViewActivated += (s, e) => _hook?.Engine.Reset();
            }
            catch (Exception ex) { _hookError = ex.Message; Services.Log.Error("Smart Shortcuts startup", ex); }
        }

        public static void Shutdown()
        {
            NativeNavigator.CancelAll();
            try { _hook?.Uninstall(); } catch (Exception) { }
            _hook = null;
            try { _dispatchEvent?.Dispose(); } catch (Exception) { }
        }

        /// <summary>Reconfigures (or removes) the held-key engine. Must run on the Revit UI thread.</summary>
        public static void ApplySettings(ShortcutSettings s)
        {
            Settings = s;
            _hookError = string.Empty;
            try
            {
                if (!s.HeldKeysEnabled)
                {
                    _hook?.Uninstall();
                    _hook = null;
                }
                else
                {
                    if (_hook == null)
                    {
                        _hook = new HeldKeyHook(_mainWindow);
                        _hook.Fired += r => { Dispatch.Enqueue(r); _dispatchEvent?.Raise(); };
                        _hook.Notice += m => Notifier.Show(m, false);
                    }
                    _hook.Engine.Configure(BindingValidator.Compile(s.ActiveProfile, s));
                    _hook.Install();
                }
            }
            catch (Exception ex) { _hookError = ex.Message; Services.Log.Error("Held-key hook", ex); try { _hook?.Uninstall(); } catch (Exception) { } _hook = null; }
            StatusChanged?.Invoke();
        }

        public static bool Paused
        {
            get => _hook?.Paused ?? false;
            set { if (_hook == null) return; _hook.Paused = value; _hook.Engine.Reset(); StatusChanged?.Invoke(); }
        }

        public static string EngineStatus
        {
            get
            {
                if (_hookError.Length > 0) return "✖ Not available: " + _hookError;
                if (!Settings.HeldKeysEnabled || _hook == null) return "○ Off (native Revit shortcuts only)";
                if (_hook.Paused) return "⏸ Paused";
                var p = Settings.ActiveProfile;
                int n = BindingValidator.Compile(p, Settings).Combos.Count + BindingValidator.Compile(p, Settings).Singles.Count;
                return "▶ Active — profile '" + p.Name + "', " + n + " binding(s), " + (p.Mode == KeyGroupMode.ManagedKeyGroup ? "managed keys " + string.Join(", ", p.ManagedKeys.Select(KeyNames.Display)) : "native singles preserved");
            }
        }

        // ------------------------------------------------------------------ shared execution layer

        /// <summary>Runs an action or recipe in a valid API context (command Execute, ExternalEvent handler).</summary>
        public static void Run(UIApplication app, BindingTarget target, string source)
        {
            string actionId = target.Id;
            if (target.IsRecipe)
            {
                var recipe = Settings.Recipe(target.Id);
                if (recipe == null) { Notifier.Show("The recipe of this shortcut no longer exists. Map the slot again in Shortcut Manager.", false); return; }
                var errors = RecipeValidator.Validate(recipe);
                if (errors.Count > 0) { Notifier.Show("Recipe '" + recipe.Name + "' is not valid: " + errors[0], false); return; }
                actionId = RecipeValidator.ActionOf(recipe);
            }
            var action = ActionCatalog.Get(actionId);
            if (action == null) { Notifier.Show("Unknown action '" + actionId + "'.", false); return; }
            var pref = Settings.Actions.FirstOrDefault(a => a.Id == action.Id);
            if (pref != null && !pref.Enabled) { Notifier.Show("'" + action.KsName + "' is disabled in Shortcut Manager.", false); return; }
            if (NativeNavigator.Busy) { Notifier.Show("A previous shortcut is still navigating a Revit dialog.", false); return; }

            ViewContextInfo info;
            try { info = ViewContextReader.Read(app); }
            catch (Exception ex) { Notifier.Show("The view could not be read: " + ex.Message, false); return; }
            var ctx = ContextRules.Resolve(info, action);
            Services.Log.Info("Smart Shortcuts: " + action.Id + " from " + source + " → " + (ctx.Ok ? "template " + ctx.TemplateId : ctx.Message));
            if (!ctx.Ok) { Notifier.Show(ctx.Message, false); return; }
            string head = action.Scope == TargetScope.AssignedTemplate ? "Template '" + ctx.TemplateName + "' · " + ctx.SharedText : "View '" + ctx.ViewName + "'";
            if (ctx.Notes.Count > 0) Notifier.Show(head + "\n" + string.Join("\n", ctx.Notes), false);

            switch (action.Route)
            {
                case Route.CustomEditor:
                    TemplateCategoriesLauncher.Open(app, ctx, info.DocumentKey);
                    return;
                case Route.NativeAutomation:
                    if (action.Scope == TargetScope.CurrentView)
                    {
                        if (!NativeNavigator.StartPropertiesViewRange(_mainWindow, (m, ok) => Notifier.Show(m, ok))) Notifier.Show("A navigation is already running.", false);
                        return;
                    }
                    var id = RevitCommandId.LookupPostableCommandId(PostableCommand.ManageViewTemplates);
                    if (id == null || !app.CanPostCommand(id)) { Notifier.Show("Revit cannot open View Templates right now (another command or dialog is active).", false); return; }
                    if (!NativeNavigator.StartTemplate(ctx.TemplateName, action, (m, ok) => Notifier.Show((ok ? "" : head + "\n") + m, ok))) { Notifier.Show("A navigation is already running.", false); return; }
                    app.PostCommand(id);   // runs after this API context ends; the navigator waits for its dialog
                    if (ctx.Notes.Count == 0) Notifier.Show(head, true);
                    return;
                default:
                    Notifier.Show(action.KsName + " is not available: " + action.Limitation, false);
                    return;
            }
        }

        /// <summary>Recipe slot command: runs the recipe mapped to the slot.</summary>
        public static void RunSlot(UIApplication app, int slot)
        {
            var m = Settings.Slots.FirstOrDefault(s => s.Slot == slot);
            if (m == null || string.IsNullOrEmpty(m.RecipeId)) { Notifier.Show(ActionCatalog.SlotKsName(slot) + " has no recipe. Map one in Shortcut Manager › Recipes.", false); return; }
            Run(app, new BindingTarget(true, m.RecipeId), "slot " + slot);
        }

        /// <summary>Held-key requests: dispatched in the ExternalEvent context after re-checking focus and age.</summary>
        private sealed class HeldKeyDispatcher : IExternalEventHandler
        {
            private readonly object _lock = new object();
            private HeldKeyRequest _pending;

            public void Enqueue(HeldKeyRequest r) { lock (_lock) _pending = r; }   // at most one: a newer gesture replaces an undelivered one

            public void Execute(UIApplication app)
            {
                HeldKeyRequest r;
                lock (_lock) { r = _pending; _pending = null; }
                if (r == null) return;
                try
                {
                    if ((DateTime.UtcNow - r.At).TotalSeconds > 2) { Services.Log.Info("Held-key request dropped (stale): " + r.Keys); return; }
                    if (_hook == null || _hook.Paused) return;
                    if (_hook.CurrentViewWindow() != r.ViewWindow) { Notifier.Show(r.Keys + " was not run: the view or focus changed before Revit was ready.", false); return; }
                    Run(app, r.Target, "held keys " + r.Keys);
                }
                catch (Exception ex) { Services.Log.Error("Held-key dispatch", ex); _hook?.Engine.Reset(); }
            }

            public string GetName() => "CausaFixIt held-key dispatch";
        }

        // ------------------------------------------------------------------ manager host

        public sealed class ManagerHost : IShortcutHost
        {
            private readonly RevitDispatcher _dispatcher;
            public ManagerHost(RevitDispatcher d) { _dispatcher = d; }
            public void Run(BindingTarget target) => _dispatcher.InvokeAsync(app => { ShortcutRuntime.Run(app, target, "Shortcut Manager"); return true; });
            public void SettingsChanged(ShortcutSettings settings) => ApplySettings(settings);
            public bool Paused { get => ShortcutRuntime.Paused; set => ShortcutRuntime.Paused = value; }
            public string EngineStatus => ShortcutRuntime.EngineStatus;
            public void Copy(string text) { try { Clipboard.SetText(text); } catch (Exception) { } }
        }
    }

    /// <summary>Small non-activating notice near the bottom-right of Revit (never takes the keyboard focus).</summary>
    public static class Notifier
    {
        private static Window _current;
        private static DispatcherTimer _timer;

        public static void Show(string message, bool ok)
        {
            try
            {
                _current?.Close();
                var text = new TextBlock { Text = (ok ? "✔ " : "ⓘ ") + message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
                var w = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false, Focusable = false,
                    SizeToContent = SizeToContent.WidthAndHeight, Background = new SolidColorBrush(ok ? Color.FromRgb(0x1F, 0x5F, 0x4A) : Color.FromRgb(0x3A, 0x41, 0x48)),
                    Content = new Border { Padding = new Thickness(12, 8, 12, 8), Child = text }, Title = "CausaFixIt Smart Shortcuts"
                };
                AutomationPropertiesSet(w, message);
                if (ShortcutRuntime.MainWindow != IntPtr.Zero) new WindowInteropHelper(w).Owner = ShortcutRuntime.MainWindow;
                w.Loaded += (s, e) =>
                {
                    var wa = SystemParameters.WorkArea;
                    w.Left = wa.Right - w.ActualWidth - 24; w.Top = wa.Bottom - w.ActualHeight - 48;
                };
                w.MouseLeftButtonUp += (s, e) => w.Close();
                w.Show();
                _current = w;
                _timer?.Stop();
                _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(ok ? 4 : 7) };
                _timer.Tick += (s, e) => { _timer.Stop(); try { w.Close(); } catch (Exception) { } };
                _timer.Start();
            }
            catch (Exception ex) { Services.Log.Error("Smart Shortcuts notice", ex); }
        }

        private static void AutomationPropertiesSet(Window w, string message) => System.Windows.Automation.AutomationProperties.SetName(w, "CausaFixIt: " + message);
    }
}
