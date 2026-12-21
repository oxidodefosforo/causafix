using System;
using System.Collections.Generic;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.ProjectCleanup.ViewModels;
using CausaFix.Revit;
using CausaFix.Revit.ProjectCleanup;

namespace CausaFix.Addin.Modules.ProjectCleanup
{
    /// <summary>Third tool: Project Cleanup, in the "Documentation" panel after Project Setup.</summary>
    public sealed class ProjectCleanupModule : ICausaFixModule
    {
        public string Id => "CausaFix.ProjectCleanup";
        public string Panel => "Documentation";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.ProjectCleanup",
                Text = "Project\nCleanup",
                Tooltip = "Delete documentation, keeping the active view.",
                LongDescription = "Analyzes the views, sheets, schedules, legends and panel schedules of the active document, protects the active view and what it needs (primary view, content of the active sheet), shows a review and deletes the rest in a single operation (one Undo). Templates, levels, grids, model elements, families, links, panels and circuits are not touched, and the model is not saved.",
                CommandType = typeof(ProjectCleanupCommand),
                AvailabilityType = typeof(ProjectDocumentAvailability),
                IconImage = "ProjectCleanup",
                IconGlyph = "PC",
                IconColor = "#B03A2E"
            }
        };
    }

    /// <summary>Opens the modeless Project Cleanup window (one per session). ExternalEvent is created in API context here.</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectCleanupCommand : IExternalCommand
    {
        private static ProjectCleanupWindow _window;

        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            if (_window != null)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                // The active view may have changed: the open review is rebuilt for the current one.
                var open = _window;
                open.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(open.Initialize));
                return Result.Succeeded;
            }
            ProjectCleanupService service = null;
            RevitDispatcher dispatcher = null;
            var result = ToolLauncher.Open("Project Cleanup", commandData, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new ProjectCleanupService(dispatcher) { Trace = m => Services.Log.Info(m) };
                step("building the window (XAML)");
                var window = new ProjectCleanupWindow();
                var vm = new ProjectCleanupViewModel(service, new WpfDialogs(window), Services.Paths.ReportsFolder, m => Services.Log.Info(m));
                window.DataContext = vm;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.ProjectCleanup", "CausaFix.ProjectCleanup.");

                string title = commandData.Application.ActiveUIDocument?.Document?.Title ?? string.Empty;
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
                    svc.Dispose();
                    _window = null;
                };
                _window = window;
                return window;
            }, w => ((ProjectCleanupWindow)w).Initialize());
            if (result != Result.Succeeded)
            {
                _window = null;
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
