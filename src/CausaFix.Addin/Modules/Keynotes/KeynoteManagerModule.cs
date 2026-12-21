using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.Core.Settings;
using CausaFix.Keynotes.Files;
using CausaFix.Keynotes.ViewModels;
using CausaFix.Revit;
using CausaFix.Revit.Keynotes;

namespace CausaFix.Addin.Modules.Keynotes
{
    /// <summary>Fourth tool: Keynote Manager, in the "Documentation" panel after Project Cleanup.</summary>
    public sealed class KeynoteManagerModule : ICausaFixModule
    {
        public string Id => "CausaFix.Keynotes";
        public string Panel => "Documentation";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.KeynoteManager",
                Text = "Keynote\nManager",
                Tooltip = "Create and edit Revit keynotes: groups, subgroups, keynotes and their text; save and reload.",
                LongDescription = "Editor for the model's keynote file (Revit's native TXT format): groups and subgroups, new keynotes, text edits, key changes that update model references, import and export, search and filters, and usage in the project. Saves the file safely (backup and detection of external changes) and reloads the table in Revit, verifying what was loaded. It does not save or sync the model.",
                CommandType = typeof(KeynoteManagerCommand),
                AvailabilityType = typeof(ProjectDocumentAvailability),
                IconImage = "KeynoteManager",
                IconGlyph = "KN",
                IconColor = "#6A4C93"
            }
        };
    }

    /// <summary>Opens the modeless Keynote Manager window (one per session), bound to the document it was opened for.</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class KeynoteManagerCommand : IExternalCommand
    {
        private static KeynoteManagerWindow _window;

        public static KeynoteFileStore CreateStore()
        {
            string local = Path.Combine(SettingsStore.DefaultLocalRoot, "Keynotes");
            return new KeynoteFileStore(Path.Combine(local, "Backups"), Path.Combine(local, "Drafts"),
                Path.Combine(SettingsStore.DefaultRoot, "Keynotes", "templates.json"), m => Services.Log.Info(m));
        }

        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            if (_window != null)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                return Result.Succeeded;
            }
            KeynoteService service = null;
            RevitDispatcher dispatcher = null;
            var result = ToolLauncher.Open("Keynote Manager", commandData, ref message, step =>
            {
                step("creating the API dispatcher (ExternalEvent)");
                dispatcher = new RevitDispatcher();
                service = new KeynoteService(dispatcher) { Trace = m => Services.Log.Info(m) };
                step("building the window (XAML)");
                var window = new KeynoteManagerWindow();
                var vm = new KeynoteManagerViewModel(service, new KeynoteDialogs(window), CreateStore(), m => Services.Log.Info(m));
                window.DataContext = vm;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.Keynotes", "CausaFix.Keynotes.", "CausaFix.Revit.Keynotes");

                string title = commandData.Application.ActiveUIDocument?.Document?.Title ?? string.Empty;
                window.Title = "CausaFixIt · Keynote Manager — " + title;
                Action<string> onClosing = null;
                onClosing = closing =>
                {
                    if (!string.Equals(closing, title, StringComparison.Ordinal)) return;
                    // The document goes away: close without asking; pending edits stay in the local draft and are offered next time.
                    window.Dispatcher.BeginInvoke(new Action(() => { window.ForceClose = true; window.Close(); }));
                };
                App.DocumentClosing += onClosing;
                var svc = service;
                window.Closed += (s, e) =>
                {
                    App.DocumentClosing -= onClosing;
                    vm.Detach();
                    svc.Dispose();
                    _window = null;
                };
                _window = window;
                return window;
            }, w => ((KeynoteManagerWindow)w).Initialize());
            if (result != Result.Succeeded)
            {
                _window = null;
                try { service?.Dispose(); if (service == null) dispatcher?.Dispose(); } catch (Exception) { }
            }
            return result;
        }
    }
}
