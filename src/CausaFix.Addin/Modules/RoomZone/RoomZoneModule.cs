using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.Revit;
using CausaFix.Revit.RoomZone;
using CausaFix.RoomZone.ViewModels;

namespace CausaFix.Addin.Modules.RoomZone
{
    /// <summary>Room &amp; Zone Data, in the "Data" panel next to Excel Link.</summary>
    public sealed class RoomZoneModule : ICausaFixModule
    {
        public string Id => "CausaFix.RoomZone";
        public string Panel => "Data";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.RoomZoneData", Text = "Room & Zone\nData",
                Tooltip = "Write Room / Space numbers, names, any of their parameters and MEP Zones into the elements inside them (host model and links), then tag and schedule them.",
                LongDescription = "Data Mapping: source parameter → target categories → destination parameter, Fill empty only or Overwrite, preview before Apply. Tags: native tags of the written parameters. Schedules: native schedules grouped by room or zone. Settings are saved as RoomZoneData profiles.",
                CommandType = typeof(RoomZoneCommand), AvailabilityType = typeof(ProjectDocumentAvailability), IconImage = "RoomZone", IconGlyph = "RZ", IconColor = "#2E7D5B"
            }
        };
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class RoomZoneCommand : IExternalCommand
    {
        private static RoomZoneWindow _window;

        public static string ProfilesFolder => Path.Combine(Core.Settings.SettingsStore.DefaultRoot, "RoomZoneData", "Profiles");

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (_window != null)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                return Result.Succeeded;
            }
            RoomZoneService service = null;
            RevitDispatcher dispatcher = null;
            var result = ToolLauncher.Open("Room & Zone Data", commandData, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new RoomZoneService(dispatcher);
                step("building the window (XAML)");
                var window = new RoomZoneWindow();
                window.DataContext = new RoomZoneViewModel(service, new WpfDialogs(window), ProfilesFolder);
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.RoomZone", "CausaFix.RoomZone.");
                string title = commandData.Application.ActiveUIDocument?.Document?.Title ?? string.Empty;
                Action<string> onClosing = closing =>
                {
                    if (!string.Equals(closing, title, StringComparison.Ordinal)) return;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        window.ForceClose = true;
                        MessageBox.Show(window, "The model '" + closing + "' is closing. Room & Zone Data will close; save a profile to keep the settings.", "CausaFixIt Room & Zone Data");
                        window.Close();
                    }));
                };
                App.DocumentClosing += onClosing;
                var svc = service;
                window.Closed += (s, e) => { App.DocumentClosing -= onClosing; svc.Dispose(); _window = null; };
                _window = window;
                return window;
            }, w =>
            {
                var win = (RoomZoneWindow)w;
                service.BindActiveDocument().ContinueWith(t => win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (t.IsFaulted) ((RoomZoneViewModel)win.DataContext).ReportError(t.Exception.GetBaseException());
                    else win.Initialize();
                })));
            });
            if (result != Result.Succeeded)
            {
                _window = null;
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
