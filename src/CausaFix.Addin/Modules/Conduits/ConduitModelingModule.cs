using System;
using System.Collections.Generic;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.Conduits.Model;
using CausaFix.Conduits.ViewModels;
using CausaFix.Revit;
using CausaFix.Revit.Conduits;

namespace CausaFix.Addin.Modules.Conduits
{
    /// <summary>Sixth tool: Conduit Modeling panel. Connect Conduits (everyday, one pair) and Batch Connect (advanced) share the planner and the Revit execution.</summary>
    public sealed class ConduitModelingModule : ICausaFixModule
    {
        public string Id => "CausaFix.Conduits";
        public string Panel => "Conduit Modeling";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.ConnectConduits", Text = "Connect\nConduits",
                Tooltip = "Pick Start → Pick End → choose a route → Connect. One conduit pair, native conduits and elbows, one Undo step.",
                LongDescription = "Routes: Auto, Straight, 90° Elbow, Offset, Rolling Offset, Kick 90, 3-Point Saddle and 4-Point Saddle. The planned route is drawn in the Revit view before you connect.",
                CommandType = typeof(ConnectConduitsCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconImage = "ConnectConduits", IconGlyph = "CC", IconColor = "#B5541B"
            },
            new CommandSpec
            {
                Name = "CausaFix.ConduitBatchConnect", Text = "Batch Connect\n(Advanced)",
                Tooltip = "Advanced: connect two whole groups of conduit ends (racks, banks) with pairing, profile and 3D preview.",
                LongDescription = "For racks and duct banks: select the source and target conduits, set the first pair, review the predicted pairs, then create all routes in one Undo step.",
                CommandType = typeof(ConduitBatchConnectCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconImage = "BatchConnect", IconGlyph = "BC", IconColor = "#7A4A2A"
            },
        };
    }

    [Transaction(TransactionMode.Manual)] public sealed class ConduitBatchConnectCommand : IExternalCommand { public Result Execute(ExternalCommandData d, ref string m, ElementSet e) => ConduitWindowLauncher.Open(d, ref m, RouteMode.Offset, "Batch Connect"); }

    /// <summary>The compact Connect Conduits panel (one at a time, bound to its document).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ConnectConduitsCommand : IExternalCommand
    {
        private static ConnectConduitsWindow _window;
        private static string _windowDoc;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = data.Application.ActiveUIDocument?.Document;
            string title = doc?.Title ?? string.Empty;
            if (_window != null)
            {
                if (string.Equals(_windowDoc, title, StringComparison.Ordinal)) { if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal; _window.Activate(); return Result.Succeeded; }
                _window.ForceClose = true; _window.Close();
            }
            ConduitService service = null;
            ConnectConduitsViewModel created = null;
            var result = ToolLauncher.Open("Connect Conduits", data, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                var dispatcher = new RevitDispatcher();
                service = new ConduitService(dispatcher, doc) { Trace = m => Services.Log.Info(m) };
                step("building the panel (XAML)");
                var window = new ConnectConduitsWindow();
                var vm = new ConnectConduitsViewModel(service, new ConduitDialogs(window), m => Services.Log.Info(m));
                created = vm;
                window.DataContext = vm;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.Conduits", "CausaFix.Conduits.", "CausaFix.Revit.Conduits");
                Action<string> onClosing = closing => { if (string.Equals(closing, title, StringComparison.Ordinal)) window.Dispatcher.BeginInvoke(new Action(() => { window.ForceClose = true; window.Close(); })); };
                App.DocumentClosing += onClosing;
                var svc = service;
                window.Closed += async (s, e) =>
                {
                    App.DocumentClosing -= onClosing;
                    if (ReferenceEquals(_window, window)) { _window = null; _windowDoc = null; }
                    try { await vm.DetachAsync(); } catch (Exception) { }
                    svc.Dispose();
                };
                _window = window; _windowDoc = title;
                return window;
            }, w => ((ConnectConduitsWindow)w).Initialize());
            if (result != Result.Succeeded) { _window = null; _windowDoc = null; try { service?.Dispose(); } catch (Exception) { } }
            return result;
        }
    }

    /// <summary>One modeless window at a time, bound to the document it was opened for.</summary>
    public static class ConduitWindowLauncher
    {
        private static ConduitModelingWindow _window;
        private static string _windowDoc;

        public static Result Open(ExternalCommandData data, ref string message, RouteMode mode, string commandName)
        {
            var doc = data.Application.ActiveUIDocument?.Document;
            string title = doc?.Title ?? string.Empty;
            if (_window != null)
            {
                if (string.Equals(_windowDoc, title, StringComparison.Ordinal))
                {
                    if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                    if (_window.DataContext is ConduitLoomViewModel open && !open.IsBusy && open.LastRecord == null) open.Mode = mode;
                    _window.Activate();
                    return Result.Succeeded;
                }
                _window.ForceClose = true;
                _window.Close();
            }
            ConduitService service = null;
            RevitDispatcher dispatcher = null;
            ConduitLoomViewModel created = null;
            var result = ToolLauncher.Open("Conduit Modeling (" + commandName + ")", data, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new ConduitService(dispatcher, doc) { Trace = m => Services.Log.Info(m) };
                step("building the window (XAML)");
                var window = new ConduitModelingWindow();
                var vm = new ConduitLoomViewModel(service, new ConduitDialogs(window), mode, m => Services.Log.Info(m));
                created = vm;
                window.DataContext = vm;
                window.Title = "CausaFixIt · Conduit Modeling — " + title;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.Conduits", "CausaFix.Conduits.", "CausaFix.Revit.Conduits");
                Action<string> onClosing = null;
                onClosing = closing =>
                {
                    if (!string.Equals(closing, title, StringComparison.Ordinal)) return;
                    window.Dispatcher.BeginInvoke(new Action(() => { window.ForceClose = true; window.Close(); }));
                };
                App.DocumentClosing += onClosing;
                var svc = service;
                window.Closed += (s, e) =>
                {
                    App.DocumentClosing -= onClosing;
                    vm.Detach();
                    svc.Dispose();
                    if (ReferenceEquals(_window, window)) { _window = null; _windowDoc = null; }
                };
                _window = window;
                _windowDoc = title;
                return window;
            }, w => ((ConduitModelingWindow)w).Initialize());
            if (result != Result.Succeeded)
            {
                _window = null; _windowDoc = null;
                created?.Detach();
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
