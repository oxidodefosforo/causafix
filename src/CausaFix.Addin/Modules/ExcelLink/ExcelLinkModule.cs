using System;
using System.Collections.Generic;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.ExcelLink;
using CausaFix.Revit;

namespace CausaFix.Addin.Modules.ExcelLink
{
    /// <summary>Registers the Excel Link button in the "Data" panel.</summary>
    public sealed class ExcelLinkModule : ICausaFixModule
    {
        public string Id => "CausaFix.ExcelLink";
        public string Panel => "Data";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.ExcelLink",
                Text = "Excel\nLink",
                Tooltip = "Exchange parameters of categories, elements, schedules and spatial elements with Excel (.xlsx), or edit them in a table.",
                LongDescription = "Select data, export to Excel, edit, import and review every change (original / current / proposed) before anything is written to the model.",
                CommandType = typeof(ExcelLinkCommand),
                AvailabilityType = typeof(ProjectDocumentAvailability),
                IconGlyph = "XL"
            }
        };
    }

    /// <summary>
    /// Opens the modeless Excel Link window (one per Revit session). The ExternalEvent dispatcher is created
    /// here because ExternalEvent.Create requires a valid API context.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ExcelLinkCommand : IExternalCommand
    {
        private static ExcelLinkWindow _window;

        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            if (_window != null)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                return Result.Succeeded;
            }
            RevitDispatcher dispatcher = null;
            ExcelLinkService service = null;
            var result = ToolLauncher.Open("Excel Link", commandData, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new ExcelLinkService(dispatcher);
                step("building the window (XAML)");
                var window = new ExcelLinkWindow();
                step("reading settings and profiles");
                var vm = new ExcelLinkViewModel(service, new WpfDialogs(window), Services.Paths);
                step("binding the window");
                window.Attach(vm, new WpfClipboard());
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.ExcelLink", "CausaFix.ExcelLink.");

                Action<string> onClosing = null;
                onClosing = title =>
                {
                    if (!string.Equals(title, vm.DocumentTitle, StringComparison.Ordinal)) return;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        window.ForceClose = true;
                        MessageBox.Show(window, "The model '" + title + "' is closing. Excel Link will close; pending edits that were not applied are discarded.", "CausaFixIt Excel Link");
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
                    Diagnostics.Step("Excel Link", "window closed");
                };
                _window = window;
                return window;
            }, w => ((ExcelLinkWindow)w).Initialize());
            if (result != Result.Succeeded)
            {
                _window = null;
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
