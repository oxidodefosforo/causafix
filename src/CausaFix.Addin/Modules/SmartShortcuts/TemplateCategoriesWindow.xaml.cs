using System;
using System.Linq;
using System.Windows;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.Revit;
using CausaFix.Revit.Shortcuts;
using CausaFix.Shortcuts.Context;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    public partial class TemplateCategoriesWindow : Window, ICausaFixToolWindow
    {
        public TemplateCategoriesWindow() { InitializeComponent(); }
        public bool ForceClose { get; set; }

        private void OnCancel(object sender, RoutedEventArgs e) => Close();

        public async void Initialize()
        {
            if (!(DataContext is TemplateCategoriesViewModel vm)) return;
            vm.RequestClose += (s, e) => Close();
            try { await vm.LoadAsync(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "CausaFixIt"); Close(); }
        }
    }

    /// <summary>Opens CausaFixIt's Model Categories editor for the resolved template (one window at a time).</summary>
    public static class TemplateCategoriesLauncher
    {
        private static TemplateCategoriesWindow _open;

        public static void Open(UIApplication app, ContextResult ctx, string documentKey)
        {
            if (_open != null) { _open.Close(); _open = null; }
            var dispatcher = new RevitDispatcher();
            var service = new TemplateCategoriesService(dispatcher, documentKey, ctx.TemplateId, ctx.SharedText, ctx.Notes);
            var w = new TemplateCategoriesWindow { DataContext = new TemplateCategoriesViewModel(service) };
            Services.SetOwner(w, app);
            Diagnostics.RegisterWindow(w, "CausaFix.Addin.Modules.SmartShortcuts", "CausaFix.Shortcuts.");
            string title = app.ActiveUIDocument?.Document?.Title ?? "";
            Action<string> closing = t => { if (t == title) w.Dispatcher.BeginInvoke(new Action(() => { w.ForceClose = true; w.Close(); })); };
            App.DocumentClosing += closing;
            w.Closed += (s, e) => { App.DocumentClosing -= closing; service.Dispose(); if (_open == w) _open = null; };
            _open = w;
            w.Show();
            w.Initialize();
        }
    }
}
