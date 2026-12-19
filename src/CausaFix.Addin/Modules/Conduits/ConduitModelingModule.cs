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
    /// <summary>Sixth tool: Conduit Modeling panel. Every command opens the same window and engine with a preset route mode.</summary>
    public sealed class ConduitModelingModule : ICausaFixModule
    {
        public string Id => "CausaFix.Conduits";
        public string Panel => "Conduit Modeling";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.ConduitBatchConnect", Text = "Batch\nConnect",
                Tooltip = "Connect two groups of open conduit ends (racks, banks, stubs) in one operation.",
                LongDescription = "Select the source and target conduits, set the first pair, review the predicted pairs, the profile and the 3D preview, then create native conduits and elbows in one Undo step. Modes: offset, Kick 90, 3-point and 4-point saddle.",
                CommandType = typeof(ConduitBatchConnectCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconGlyph = "BC", IconColor = "#B5541B"
            },
            new CommandSpec { Name = "CausaFix.ConduitOffset", Text = "Offset", Tooltip = "Join parallel conduit runs with two bends (vertical, horizontal or rolling offset).", CommandType = typeof(ConduitOffsetCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconGlyph = "OF", IconColor = "#B5541B", Large = false },
            new CommandSpec { Name = "CausaFix.ConduitKick90", Text = "Kick 90", Tooltip = "Join perpendicular runs with a 90° bend and a kick (a single 90° when they are coplanar).", CommandType = typeof(ConduitKick90Command), AvailabilityType = typeof(ProjectDocumentAvailability), IconGlyph = "K9", IconColor = "#B5541B", Large = false },
            new CommandSpec { Name = "CausaFix.ConduitSaddle3", Text = "3-Point Saddle", Tooltip = "Pass around an obstruction with a center bend and two half bends.", CommandType = typeof(ConduitSaddle3Command), AvailabilityType = typeof(ProjectDocumentAvailability), IconGlyph = "S3", IconColor = "#B5541B", Large = false },
            new CommandSpec { Name = "CausaFix.ConduitSaddle4", Text = "4-Point Saddle", Tooltip = "Pass a wider obstruction with four bends and a raised middle section.", CommandType = typeof(ConduitSaddle4Command), AvailabilityType = typeof(ProjectDocumentAvailability), IconGlyph = "S4", IconColor = "#B5541B", Large = false },
        };
    }

    [Transaction(TransactionMode.Manual)] public sealed class ConduitBatchConnectCommand : IExternalCommand { public Result Execute(ExternalCommandData d, ref string m, ElementSet e) => ConduitWindowLauncher.Open(d, ref m, RouteMode.Offset, "Batch Connect"); }
    [Transaction(TransactionMode.Manual)] public sealed class ConduitOffsetCommand : IExternalCommand { public Result Execute(ExternalCommandData d, ref string m, ElementSet e) => ConduitWindowLauncher.Open(d, ref m, RouteMode.Offset, "Offset"); }
    [Transaction(TransactionMode.Manual)] public sealed class ConduitKick90Command : IExternalCommand { public Result Execute(ExternalCommandData d, ref string m, ElementSet e) => ConduitWindowLauncher.Open(d, ref m, RouteMode.Kick90, "Kick 90"); }
    [Transaction(TransactionMode.Manual)] public sealed class ConduitSaddle3Command : IExternalCommand { public Result Execute(ExternalCommandData d, ref string m, ElementSet e) => ConduitWindowLauncher.Open(d, ref m, RouteMode.Saddle3, "3-Point Saddle"); }
    [Transaction(TransactionMode.Manual)] public sealed class ConduitSaddle4Command : IExternalCommand { public Result Execute(ExternalCommandData d, ref string m, ElementSet e) => ConduitWindowLauncher.Open(d, ref m, RouteMode.Saddle4, "4-Point Saddle"); }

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
