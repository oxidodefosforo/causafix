using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using CausaFix.Addin.Shared;
using CausaFix.Shortcuts.Input;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    /// <summary>A key gesture recognized by the engine, queued for dispatch in a Revit API context.</summary>
    public sealed class HeldKeyRequest
    {
        public BindingTarget Target { get; set; }
        public string Keys { get; set; } = string.Empty;
        public DateTime At { get; set; }
        /// <summary>The view window (MDI child) that had focus: the action only runs if it still has focus.</summary>
        public IntPtr ViewWindow { get; set; }
    }

    /// <summary>
    /// Revit-scoped held-key input: a THREAD keyboard hook (WH_KEYBOARD) on Revit's UI thread only — not a global
    /// (low-level) hook, no other application is affected, no administrator rights. The callback only does bookkeeping
    /// in <see cref="HeldKeyEngine"/>, swallows events and queues requests; it never calls the Revit API or opens UI.
    ///
    /// Eligibility (otherwise input passes through untouched and pending gestures are cancelled):
    ///   - this Revit is the foreground application and its MAIN window is the foreground window (no dialog, no
    ///     floating palette) and is enabled (no modal dialog);
    ///   - the keyboard focus is inside the view area (a descendant of the MDIClient window) and is not an edit,
    ///     combo box, rich edit or a WPF host (text entry, in-canvas dimension input, Properties, browser search);
    ///   - no contextual ribbon tab is active ("Modify | Place …" while a tool runs, or a selection): read from
    ///     AdWindows by reflection; when it cannot be read the engine stays inactive.
    /// </summary>
    public sealed class HeldKeyHook : IDisposable
    {
        private const int WH_KEYBOARD = 2, HC_ACTION = 0;
        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetFocus();
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        private readonly HookProc _proc;   // kept alive: the hook holds a pointer to it
        private readonly IntPtr _mainWindow;
        private readonly uint _pid;
        private IntPtr _hook = IntPtr.Zero;
        private bool _wasEligible;

        public HeldKeyEngine Engine { get; } = new HeldKeyEngine();
        public bool Paused { get; set; }
        /// <summary>Raised on the UI thread inside the callback: must only queue.</summary>
        public event Action<HeldKeyRequest> Fired;
        public event Action<string> Notice;
        public string LastIneligibleReason { get; private set; } = string.Empty;
        public bool Installed => _hook != IntPtr.Zero;

        private readonly Func<IntPtr> _eligibility;

        /// <param name="eligibility">Tests only: replaces the Revit eligibility rule (returns the "view" handle, or zero when ineligible).</param>
        public HeldKeyHook(IntPtr revitMainWindow, Func<IntPtr> eligibility = null)
        {
            _mainWindow = revitMainWindow;
            _eligibility = eligibility;
            _pid = (uint)Process.GetCurrentProcess().Id;
            _proc = Callback;
        }

        /// <summary>Installs the hook on the calling (Revit UI) thread.</summary>
        public void Install()
        {
            if (_hook != IntPtr.Zero) return;
            _hook = SetWindowsHookEx(WH_KEYBOARD, _proc, IntPtr.Zero, GetCurrentThreadId());
            if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "The keyboard hook could not be installed.");
        }

        public void Uninstall()
        {
            Engine.Clear();
            if (_hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        public void Dispose() => Uninstall();

        private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code == HC_ACTION && !Paused)
                {
                    long lp = lParam.ToInt64();
                    bool up = (lp & 0x80000000L) != 0;
                    bool repeat = !up && (lp & 0x40000000L) != 0;
                    string key = KeyNames.FromVirtualKey(wParam.ToInt32());
                    if (key != null)
                    {
                        bool eligible = Eligible(out IntPtr view);
                        if (!eligible && _wasEligible) Engine.Reset();
                        _wasEligible = eligible;
                        var d = up ? Engine.KeyUp(key, eligible) : Engine.KeyDown(key, repeat, eligible);
                        if (d.Fire != null) Fired?.Invoke(new HeldKeyRequest { Target = d.Fire, Keys = d.FiredKeys ?? "", At = DateTime.UtcNow, ViewWindow = view });
                        if (d.Indication != null) Notice?.Invoke(d.Indication);
                        if (d.Suppress) return (IntPtr)1;
                    }
                }
            }
            catch (Exception ex)
            {
                // never let an exception leave the hook; a failure resets the engine (no stuck keys)
                try { Engine.Reset(); Services.Log.Error("Held-key hook", ex); } catch (Exception) { }
            }
            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        // ------------------------------------------------------------------ eligibility

        private static readonly string[] TextClasses = { "Edit", "RichEdit", "RICHEDIT", "ComboBox", "ComboLBox", "HwndWrapper", "SysTreeView32", "SysListView32", "msctls_" };

        private bool Eligible(out IntPtr viewWindow)
        {
            if (_eligibility != null) { viewWindow = _eligibility(); return viewWindow != IntPtr.Zero || Why("test rule"); }
            viewWindow = IntPtr.Zero;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return Why("no foreground window");
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid != _pid) return Why("another application");
            if (fg != _mainWindow) return Why("a dialog or floating window is in front");
            if (!IsWindowEnabled(_mainWindow)) return Why("a modal dialog is open");
            var focus = GetFocus();
            if (focus == IntPtr.Zero) return Why("no keyboard focus");
            string cls = ClassOf(focus);
            foreach (var t in TextClasses) if (cls.StartsWith(t, StringComparison.OrdinalIgnoreCase)) return Why("text entry (" + cls + ")");
            // the focus must be inside the view area (MDI client)
            IntPtr h = focus, child = IntPtr.Zero;
            while (h != IntPtr.Zero && h != _mainWindow)
            {
                var parent = GetParent(h);
                if (parent != IntPtr.Zero && ClassOf(parent) == "MDIClient") { child = h; break; }
                h = parent;
            }
            if (child == IntPtr.Zero) return Why("the focus is not in a view (" + cls + ")");
            switch (Ribbon.ContextualTabActive())
            {
                case true: return Why("a tool or selection is active (contextual ribbon tab)");
                case null: return Why("the ribbon state cannot be read in this Revit version");
            }
            viewWindow = child;
            LastIneligibleReason = string.Empty;
            return true;
        }

        private bool Why(string reason) { LastIneligibleReason = reason; return false; }

        private static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(128);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        /// <summary>Currently focused view window (for the dispatch re-check).</summary>
        public IntPtr CurrentViewWindow()
        {
            return Eligible(out IntPtr v) ? v : IntPtr.Zero;
        }

        /// <summary>Reads Autodesk.Windows.ComponentManager.Ribbon.ActiveTab.IsContextualTab by reflection (AdWindows ships with Revit).</summary>
        private static class Ribbon
        {
            private static bool _resolved;
            private static PropertyInfo _ribbon, _activeTab, _contextual;

            public static bool? ContextualTabActive()
            {
                try
                {
                    if (!_resolved)
                    {
                        _resolved = true;
                        var cm = Type.GetType("Autodesk.Windows.ComponentManager, AdWindows", false);
                        _ribbon = cm?.GetProperty("Ribbon", BindingFlags.Public | BindingFlags.Static);
                        var rc = _ribbon?.PropertyType;
                        _activeTab = rc?.GetProperty("ActiveTab");
                        _contextual = _activeTab?.PropertyType.GetProperty("IsContextualTab");
                    }
                    if (_ribbon == null || _activeTab == null || _contextual == null) return null;
                    var ribbon = _ribbon.GetValue(null);
                    var tab = ribbon == null ? null : _activeTab.GetValue(ribbon);
                    if (tab == null) return null;
                    return (bool)_contextual.GetValue(tab);
                }
                catch (Exception) { return null; }
            }
        }
    }
}
