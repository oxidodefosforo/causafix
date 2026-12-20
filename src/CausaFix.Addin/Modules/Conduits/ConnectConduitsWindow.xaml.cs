using System;
using System.Windows;
using CausaFix.Conduits.ViewModels;

namespace CausaFix.Addin.Modules.Conduits
{
    public partial class ConnectConduitsWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        public ConnectConduitsWindow() { InitializeComponent(); }

        public bool ForceClose { get; set; }

        public async void Initialize()
        {
            if (!(DataContext is ConnectConduitsViewModel vm)) return;
            try { await vm.InitializeAsync(); }
            catch (Exception ex) { vm.ReportError(ex); }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
