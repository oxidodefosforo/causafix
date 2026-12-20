using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.ProjectSetup.Table;
using CausaFix.Revit;
using CausaFix.Revit.ProjectSetup;

namespace CausaFix.Addin.Modules.ProjectSetup
{
    /// <summary>Project Setup › From Excel...</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectSetupFromExcelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
            => TableSetupLauncher.Open(SetupSource.Excel, commandData, ref message);
    }

    /// <summary>Project Setup › From Profile...</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectSetupFromProfileCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
            => TableSetupLauncher.Open(SetupSource.Profile, commandData, ref message);
    }

    /// <summary>One modeless window per entry point; both edit the same table and apply through the same service.</summary>
    public static class TableSetupLauncher
    {
        private static readonly Dictionary<SetupSource, TableSetupWindow> OpenWindows = new Dictionary<SetupSource, TableSetupWindow>();

        /// <summary>Table profiles (kind "ProjectSetup", format 1). The rule-based profiles stay in ProjectSetup\Profiles.</summary>
        public static string ProfilesFolder => Path.Combine(Core.Settings.SettingsStore.DefaultRoot, "ProjectSetup", "TableProfiles");

        public static Result Open(SetupSource source, ExternalCommandData commandData, ref string message)
        {
            if (OpenWindows.TryGetValue(source, out var open))
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return Result.Succeeded;
            }
            TableSetupService service = null;
            RevitDispatcher dispatcher = null;
            string tool = source == SetupSource.Excel ? "Project Setup (Excel)" : "Project Setup (Profile)";
            var result = ToolLauncher.Open(tool, commandData, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new TableSetupService(dispatcher);
                step("building the window (XAML)");
                var window = new TableSetupWindow();
                var d = dispatcher;
                Action ruleBuilder = () =>
                {
                    d.InvokeAsync(app =>
                    {
                        string m = string.Empty;
                        if (ProjectSetupCommand.Open(app, ref m) != Result.Succeeded && m.Length > 0) Services.Log.Warn("Rule Builder: " + m);
                        return true;
                    });
                };
                var vm = new TableSetupViewModel(service, new WpfDialogs(window), ProfilesFolder, source, ruleBuilder);
                window.DataContext = vm;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.ProjectSetup", "CausaFix.ProjectSetup.Table");

                string title = commandData.Application.ActiveUIDocument?.Document?.Title ?? string.Empty;
                Action<string> onClosing = closing =>
                {
                    if (!string.Equals(closing, title, StringComparison.Ordinal)) return;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        window.ForceClose = true;
                        MessageBox.Show(window, "The model '" + closing + "' is closing. Project Setup will close; save a profile to keep the table.", "CausaFixIt Project Setup");
                        window.Close();
                    }));
                };
                App.DocumentClosing += onClosing;
                var svc = service;
                window.Closed += (s, e) =>
                {
                    App.DocumentClosing -= onClosing;
                    svc.Dispose();
                    OpenWindows.Remove(source);
                };
                OpenWindows[source] = window;
                return window;
            }, w =>
            {
                var win = (TableSetupWindow)w;
                // bind the active document, then read the catalog
                service.BindActiveDocument().ContinueWith(t => win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (t.IsFaulted) ((TableSetupViewModel)win.DataContext).ReportError(t.Exception.GetBaseException());
                    else win.Initialize();
                })));
            });
            if (result != Result.Succeeded)
            {
                OpenWindows.Remove(source);
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
