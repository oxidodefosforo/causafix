using System;
using System.Windows;
using System.Windows.Input;
using CausaFix.Shortcuts.ViewModels;

namespace CausaFix.Addin.Modules.SmartShortcuts
{
    public partial class ShortcutManagerWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        public ShortcutManagerWindow() { InitializeComponent(); }
        public bool ForceClose { get; set; }

        private ShortcutManagerViewModel Vm => DataContext as ShortcutManagerViewModel;

        /// <summary>While recording, every key goes to the recorder (nothing runs, the window does not react to it).</summary>
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Vm == null || !Vm.IsRecording) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (e.IsRepeat) { e.Handled = true; return; }
            e.Handled = Vm.RecordKey(KeyInterop.VirtualKeyFromKey(key), true);
        }

        private void OnPreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (Vm == null || !Vm.IsRecording) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = Vm.RecordKey(KeyInterop.VirtualKeyFromKey(key), false);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!ForceClose && Vm != null && Vm.IsDirty)
            {
                var r = MessageBox.Show(this, "Save the changes to Smart Shortcuts?", "CausaFixIt", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) { e.Cancel = true; return; }
                if (r == MessageBoxResult.Yes) Vm.Save();
            }
            base.OnClosing(e);
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
