using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.ProjectSetup.ViewModels;
using CausaFix.Revit;
using CausaFix.Revit.ProjectSetup;

namespace CausaFix.Addin.Modules.ProjectSetup
{
    /// <summary>Registers the Project Setup button in the "Documentation" panel.</summary>
    public sealed class ProjectSetupModule : ICausaFixModule
    {
        public string Id => "CausaFix.ProjectSetup";
        public string Panel => "Documentation";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.ProjectSetup.Menu",
                Text = "Project\nSetup",
                Tooltip = "Create or update views and sheets from a table: from an Excel workbook or from a saved profile. Both open the same review window.",
                LongDescription = "From Excel…: download the template (with this project's lists), fill it, validate, preview and apply. From Profile…: the same table saved as a reusable JSON profile. Rows are Create / Update / Reuse / Skip / Error; missing templates, scope boxes, levels or title blocks can be remapped before applying. Re-importing never duplicates views or sheets.",
                IconImage = "ProjectSetup",
                IconGlyph = "PS",
                IconColor = "#5B4B8A",
                Items = new List<CommandSpec>
                {
                    new CommandSpec
                    {
                        Name = "CausaFix.ProjectSetup.FromExcel", Text = "From Excel...",
                        Tooltip = "Views and sheets from an Excel workbook: Download Template, Export Project Lists, Browse, Validate, Preview, Apply.",
                        CommandType = typeof(ProjectSetupFromExcelCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconGlyph = "XL", IconColor = "#217346"
                    },
                    new CommandSpec
                    {
                        Name = "CausaFix.ProjectSetup.FromProfile", Text = "From Profile...",
                        Tooltip = "Views and sheets from a saved profile: create, edit, duplicate, rename, import or export profiles, remap resources, preview and apply.",
                        CommandType = typeof(ProjectSetupFromProfileCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconImage = "FromProfile", IconGlyph = "PR", IconColor = "#5B4B8A"
                    }
                }
            }
        };
    }

    /// <summary>Opens the modeless Project Setup window (one per session). ExternalEvent is created in API context here.</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectSetupCommand : IExternalCommand
    {
        private static ProjectSetupWindow _window;

        public static string ProfilesFolder => Path.Combine(Core.Settings.SettingsStore.DefaultRoot, "ProjectSetup", "Profiles");

        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
            => Open(commandData.Application, ref message);

        /// <summary>Opens (or brings forward) the rule-based Project Setup; also called from the table window's "Open Rule Builder…".</summary>
        public static Result Open(UIApplication uiApp, ref string message)
        {
            if (_window != null)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                return Result.Succeeded;
            }
            ProjectSetupService service = null;
            RevitDispatcher dispatcher = null;
            var result = ToolLauncher.Open("Project Setup", uiApp, ref message, step =>
            {
                SetupCatalogReader.Trace = m => Services.Log.Info("Project Setup " + m);
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new ProjectSetupService(dispatcher);
                step("building the window (XAML)");
                var window = new ProjectSetupWindow();
                step("reading profiles");
                var vm = new ProjectSetupViewModel(service, new WpfDialogs(window), ProfilesFolder, Services.Paths.LogsFolder);
                window.DataContext = vm;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.ProjectSetup", "CausaFix.ProjectSetup.");

                string title = uiApp.ActiveUIDocument?.Document?.Title ?? string.Empty;
                Action<string> onClosing = null;
                onClosing = closing =>
                {
                    if (!string.Equals(closing, title, StringComparison.Ordinal)) return;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        window.ForceClose = true;
                        MessageBox.Show(window, "The model '" + closing + "' is closing. Project Setup will close; the unsaved configuration is discarded (save a profile to keep it).", "CausaFixIt Project Setup");
                        window.Close();
                    }));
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
            }, w => ((ProjectSetupWindow)w).Initialize());
            if (result != Result.Succeeded)
            {
                _window = null;
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
