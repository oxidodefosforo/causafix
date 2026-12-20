using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Autodesk.Revit.UI;

namespace CausaFix.Addin.Shared
{
    /// <summary>A CausaFixIt tool window that the UI-thread guard can close after an unexpected error.</summary>
    public interface ICausaFixToolWindow
    {
        /// <summary>Close without asking about pending edits.</summary>
        bool ForceClose { get; set; }
    }

    /// <summary>
    /// Diagnostics shared by every tool: an environment report (CausaFixIt build, Revit build, runtime, process
    /// architecture, the CausaFixIt assemblies on disk and in memory, CausaFixIt manifests), step-by-step logging of
    /// command start-up and a single guard for exceptions raised on Revit's UI thread by CausaFixIt code.
    /// <para>
    /// The log is written line by line (each write is flushed to disk), so the last step before a crash is kept.
    /// Logging never throws. No model data is written to the log beyond document titles.
    /// </para>
    /// <para>
    /// The UI guard only takes exceptions whose stack contains CausaFixIt code: it logs them, closes the tool window(s)
    /// concerned (their state is no longer trusted) and tells the user where the log is. Exceptions from Revit or other
    /// add-ins are logged and left to Revit. Native crashes and corrupted state cannot be caught by managed code: for
    /// those the log shows the last step reached, and the Revit journal is needed.
    /// </para>
    /// </summary>
    public static class Diagnostics
    {
        private static readonly object Gate = new object();
        private static readonly List<KeyValuePair<Window, string[]>> ToolWindows = new List<KeyValuePair<Window, string[]>>();
        private static bool _installed;
        private static string _revitVersion = string.Empty, _revitBuild = string.Empty, _revitSub = string.Empty;

        public static string LogFile => Services.Log.CurrentFile;

        /// <summary>Called once from App.OnStartup (Revit's UI thread).</summary>
        public static void Install(UIControlledApplication app)
        {
            if (_installed) return;
            _installed = true;
            try
            {
                var c = app.ControlledApplication;
                _revitVersion = Safe(() => c.VersionNumber);
                _revitBuild = Safe(() => c.VersionBuild);
                _revitSub = Safe(() => c.GetType().GetProperty("SubVersionNumber")?.GetValue(c) as string);
            }
            catch (Exception) { }
            try { AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandled; } catch (Exception) { }
            try { TaskScheduler.UnobservedTaskException += OnUnobservedTask; } catch (Exception) { }
            try { Dispatcher.CurrentDispatcher.UnhandledException += OnDispatcherUnhandled; } catch (Exception) { }
            Services.Log.Info("Environment at startup:" + Environment.NewLine + EnvironmentReport(true));
        }

        /// <summary>Revit "2025.4" style text with build, as reported by Revit itself.</summary>
        public static string RevitText => "Revit " + _revitVersion + (string.IsNullOrEmpty(_revitSub) ? "" : " (" + _revitSub + ")") + (string.IsNullOrEmpty(_revitBuild) ? "" : ", build " + _revitBuild);

        public static string RuntimeText
        {
            get
            {
                string fw = Safe(() => RuntimeInformation.FrameworkDescription);
                return fw + " (CLR " + Environment.Version + "), " + Safe(() => RuntimeInformation.ProcessArchitecture.ToString()) + " process" +
                       (Environment.Is64BitProcess ? "" : " (32-bit)") + ", " + Safe(() => RuntimeInformation.OSDescription);
            }
        }

        /// <summary>One line per step of a tool's start-up, flushed to disk.</summary>
        public static void Step(string tool, string step) => Services.Log.Info(tool + ": " + step);

        /// <summary>The environment report (full: assemblies on disk and in memory, manifests).</summary>
        public static string EnvironmentReport(bool full)
        {
            var sb = new StringBuilder();
            void Line(string s) => sb.Append("    ").AppendLine(s);
            Line("CausaFixIt " + Safe(() => Services.Build) + " — " + Safe(() => typeof(Diagnostics).Assembly.Location));
            Line(RevitText);
            Line("Runtime: " + RuntimeText);
            Line("Culture: " + Safe(() => CultureInfo.CurrentCulture.Name) + " / UI " + Safe(() => CultureInfo.CurrentUICulture.Name));
            Line("Logs: " + Safe(() => Services.Paths.LogsFolder));
            if (!full) return sb.ToString().TrimEnd();
            foreach (var w in AssemblyWarnings()) Line("WARNING: " + w);
            foreach (var s in InstalledAssemblies()) Line("On disk: " + s);
            foreach (var s in LoadedAssemblies()) Line("Loaded: " + s);
            foreach (var s in Manifests()) Line("Manifest: " + s);
            return sb.ToString().TrimEnd();
        }

        private static string Describe(Assembly a)
        {
            string info = Safe(() => ((AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(a, typeof(AssemblyInformationalVersionAttribute)))?.InformationalVersion);
            string ctx = string.Empty;
#if NETCOREAPP
            ctx = Safe(() => " [load context: " + System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a)?.Name + "]");
#endif
            return a.GetName().Name + " " + a.GetName().Version + (string.IsNullOrEmpty(info) ? "" : " (" + info + ")") + " — " + Safe(() => a.Location) + ctx;
        }

        private static IEnumerable<string> LoadedAssemblies()
        {
            Assembly[] all;
            try { all = AppDomain.CurrentDomain.GetAssemblies(); } catch (Exception) { yield break; }
            foreach (var a in all.Where(a => Safe(() => a.GetName().Name).StartsWith("CausaFix", StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.GetName().Name))
                yield return Describe(a);
            // The Revit API the add-in is bound to (version only; Autodesk files are never shipped with CausaFixIt).
            foreach (var a in all.Where(a => { string n = Safe(() => a.GetName().Name); return n == "RevitAPI" || n == "RevitAPIUI"; }))
                yield return a.GetName().Name + " " + a.GetName().Version + " — " + Safe(() => a.Location);
        }

        private static IEnumerable<string> InstalledAssemblies()
        {
            string folder = Safe(() => Services.InstallFolder);
            string[] files;
            try { files = Directory.GetFiles(folder, "*.dll"); } catch (Exception) { yield break; }
            foreach (var f in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string line = Path.GetFileName(f);
                try
                {
                    var fi = new FileInfo(f);
                    var vi = FileVersionInfo.GetVersionInfo(f);
                    line += " " + vi.ProductVersion + ", " + fi.Length + " bytes, " + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                }
                catch (Exception ex) { line += " (unreadable: " + ex.Message + ")"; }
                yield return line;
            }
        }

        /// <summary>Signs of a mixed or duplicated installation: other builds next to this one, or CausaFixIt loaded from two folders.</summary>
        public static List<string> AssemblyWarnings()
        {
            var list = new List<string>();
            try
            {
                string folder = Services.InstallFolder;
                string mine = Services.Build;
                foreach (var f in Directory.GetFiles(folder, "CausaFix*.dll"))
                {
                    string pv = Safe(() => FileVersionInfo.GetVersionInfo(f).ProductVersion);
                    string head = (pv ?? "").Split('+')[0];
                    if (!string.IsNullOrEmpty(pv) && !mine.StartsWith(head, StringComparison.Ordinal))
                        list.Add(Path.GetFileName(f) + " is version " + pv + " but CausaFix.Addin is " + mine + ": the install folder mixes builds. Reinstall CausaFixIt with Revit closed.");
                }
                var loaded = AppDomain.CurrentDomain.GetAssemblies().Where(a => Safe(() => a.GetName().Name).StartsWith("CausaFix", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var g in loaded.GroupBy(a => a.GetName().Name).Where(g => g.Count() > 1))
                    list.Add(g.Key + " is loaded " + g.Count() + " times (" + string.Join(" | ", g.Select(a => Safe(() => a.Location))) + ").");
                foreach (var a in loaded)
                {
                    string loc = Safe(() => a.Location);
                    if (!string.IsNullOrEmpty(loc) && !string.Equals(Path.GetDirectoryName(loc), folder, StringComparison.OrdinalIgnoreCase))
                        list.Add(a.GetName().Name + " is loaded from another folder: " + loc + ".");
                }
                int manifests = Manifests().Count();
                if (manifests > 1) list.Add(manifests + " manifests load CausaFixIt for this Revit version: Revit may load two installations.");
            }
            catch (Exception ex) { list.Add("Assembly check failed: " + ex.Message); }
            return list;
        }

        /// <summary>CausaFixIt manifests for this Revit version (per-user and all-users folders).</summary>
        public static IEnumerable<string> Manifests()
        {
            var result = new List<string>();
            string year = _revitVersion;
            if (string.IsNullOrEmpty(year)) return result;
            foreach (var root in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData })
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(root), "Autodesk", "Revit", "Addins", year);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var f in Directory.GetFiles(dir, "*.addin"))
                    {
                        string text = File.ReadAllText(f);
                        if (text.IndexOf("CausaFix.Addin.dll", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        int a = text.IndexOf("<Assembly>", StringComparison.OrdinalIgnoreCase), b = text.IndexOf("</Assembly>", StringComparison.OrdinalIgnoreCase);
                        result.Add(f + (a >= 0 && b > a ? " -> " + text.Substring(a + 10, b - a - 10).Trim() : ""));
                    }
                }
                catch (Exception) { }
            }
            return result;
        }

        // ------------------------------------------------------------------ tool windows

        /// <summary>Registers an open tool window with the code namespaces that belong to it (for the UI guard).</summary>
        public static void RegisterWindow(Window w, params string[] namespaces)
        {
            FitToScreen(w);
            lock (Gate) ToolWindows.Add(new KeyValuePair<Window, string[]>(w, namespaces));
            w.Closed += (s, e) => { lock (Gate) ToolWindows.RemoveAll(p => ReferenceEquals(p.Key, w)); };
        }

        /// <summary>
        /// Shrinks a tool window (and its minimum size) to the screen's work area, so it opens whole on small screens
        /// (e.g. 1024 × 768 or a laptop at 150 %) instead of with its buttons off-screen.
        /// </summary>
        public static void FitToScreen(Window w)
        {
            try
            {
                Rect a = SystemParameters.WorkArea;
                if (a.Width < 100 || a.Height < 100) return;
                if (w.MinWidth > a.Width) w.MinWidth = a.Width;
                if (w.MinHeight > a.Height) w.MinHeight = a.Height;
                if (!double.IsNaN(w.Width) && w.Width > a.Width) w.Width = a.Width;
                if (!double.IsNaN(w.Height) && w.Height > a.Height) w.Height = a.Height;
            }
            catch (Exception ex) { Services.Log.Info("FitToScreen: " + ex.Message); }
        }

        private static string AllText(Exception ex)
        {
            var sb = new StringBuilder();
            for (var e = ex; e != null; e = e.InnerException)
            {
                sb.AppendLine(e.GetType().FullName + ": " + e.Message).AppendLine(e.StackTrace);
                if (e is AggregateException ae) foreach (var i in ae.InnerExceptions) sb.AppendLine(AllText(i));
            }
            return sb.ToString();
        }

        private static void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                string text = AllText(e.Exception);
                bool ours = text.IndexOf("CausaFix.", StringComparison.Ordinal) >= 0;
                Services.Log.Error((ours ? "Unhandled UI exception in CausaFixIt code" : "Unhandled UI exception outside CausaFixIt (left to Revit)") +
                                   " — " + RevitText + ", " + RuntimeText, e.Exception);
                if (!ours || e.Handled) return;

                // Ours: the tool window(s) concerned are closed (their state is not trusted any more); Revit keeps running.
                List<Window> affected;
                lock (Gate)
                {
                    affected = ToolWindows.Where(p => p.Value.Any(ns => text.IndexOf(ns, StringComparison.Ordinal) >= 0)).Select(p => p.Key).ToList();
                    if (affected.Count == 0) affected = ToolWindows.Select(p => p.Key).ToList();
                }
                e.Handled = true;
                string tools = affected.Count == 0 ? "CausaFixIt" : string.Join(", ", affected.Select(w => (w.Title ?? "").Split('—')[0].Replace("CausaFixIt · ", "").Trim()));
                Services.Log.Error("Closing " + tools + " after the unexpected error.");
                var d = Dispatcher.CurrentDispatcher;
                d.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    foreach (var w in affected)
                    {
                        try
                        {
                            if (w is ICausaFixToolWindow t) t.ForceClose = true;
                            w.Close();
                        }
                        catch (Exception ex) { Services.Log.Error("Could not close " + w.Title, ex); }
                    }
                    try
                    {
                        MessageBox.Show(tools + " stopped because of an unexpected error and was closed. Revit is still running.\n\n" +
                                        "Error: " + e.Exception.Message + "\n\nDetails were written to the log:\n" + LogFile,
                                        "CausaFixIt", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    catch (Exception) { }
                }));
            }
            catch (Exception) { /* the guard itself must never throw */ }
        }

        private static void OnDomainUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            // Cannot be prevented (the process is terminating when IsTerminating is true): leave the evidence on disk.
            try
            {
                Services.Log.Error("FATAL unhandled exception (terminating: " + e.IsTerminating + ", thread " + Thread.CurrentThread.ManagedThreadId +
                                   ") — " + RevitText + ", " + RuntimeText, e.ExceptionObject as Exception);
            }
            catch (Exception) { }
        }

        private static void OnUnobservedTask(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try
            {
                string text = AllText(e.Exception);
                if (text.IndexOf("CausaFix.", StringComparison.Ordinal) >= 0) Services.Log.Warn("Unobserved task exception in CausaFixIt code:" + Environment.NewLine + e.Exception);
            }
            catch (Exception) { }
        }

        private static string Safe(Func<string> f)
        {
            try { return f() ?? string.Empty; } catch (Exception ex) { return "(" + ex.GetType().Name + ")"; }
        }
    }

    /// <summary>
    /// Common start-up of the modeless tool windows: logs every step, starts the window's initialisation from the
    /// window's own dispatcher (so awaited work always resumes on the UI thread, whatever synchronisation context the
    /// command was invoked with), and turns a failure into an English message with the log location.
    /// </summary>
    public static class ToolLauncher
    {
        public static Result Open(string tool, ExternalCommandData data, ref string message, Func<Action<string>, Window> create, Action<Window> initialize)
            => Open(tool, data.Application, ref message, create, initialize);

        /// <summary>Same, from an API callback that has a UIApplication but no command data (a tool opening another one).</summary>
        public static Result Open(string tool, UIApplication uiApp, ref string message, Func<Action<string>, Window> create, Action<Window> initialize)
        {
            Window window = null;
            string step = "command entry";
            Action<string> mark = s => { step = s; Diagnostics.Step(tool, s); };
            try
            {
                mark("command entry — " + Diagnostics.RevitText + ", " + Diagnostics.RuntimeText + ", synchronization context: " +
                     (SynchronizationContext.Current?.GetType().FullName ?? "none") + ", " + Services.LoadedBuild);
                foreach (var w in Diagnostics.AssemblyWarnings()) Services.Log.Warn(tool + ": " + w);
                window = create(mark);
                mark("showing the window");
                Services.SetOwner(window, uiApp);
                window.Show();
                mark("window shown; loading data from the model");
                var w2 = window;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    try { initialize(w2); Diagnostics.Step(tool, "initialisation started"); }
                    catch (Exception ex) { Services.Log.Error(tool + ": initialisation failed", ex); }
                }));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Services.Log.Error(tool + " could not open (step: " + step + ") — " + Diagnostics.RevitText + ", " + Diagnostics.RuntimeText, ex);
                try
                {
                    if (window != null)
                    {
                        if (window is ICausaFixToolWindow t) t.ForceClose = true;
                        if (window.IsVisible) window.Close();
                    }
                }
                catch (Exception) { }
                message = tool + " could not open (" + ex.GetType().Name + ": " + ex.Message + ").\nDetails were written to the log:\n" + Diagnostics.LogFile;
                return Result.Failed;
            }
        }
    }
}
