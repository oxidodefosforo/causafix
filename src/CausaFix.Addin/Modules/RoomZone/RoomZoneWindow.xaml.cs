using System;
using System.Windows;
using CausaFix.RoomZone.ViewModels;

namespace CausaFix.Addin.Modules.RoomZone
{
    public partial class RoomZoneWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        public RoomZoneWindow() { InitializeComponent(); }

        public bool ForceClose { get; set; }

        public async void Initialize()
        {
            if (!(DataContext is RoomZoneViewModel vm)) return;
            try { await vm.InitializeAsync(); }
            catch (Exception ex) { vm.ReportError(ex); }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
