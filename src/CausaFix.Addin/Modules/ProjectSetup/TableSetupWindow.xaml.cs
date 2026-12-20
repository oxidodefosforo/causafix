using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CausaFix.ProjectSetup.Table;

namespace CausaFix.Addin.Modules.ProjectSetup
{
    public partial class TableSetupWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        private static readonly string[] Core = { "ViewName", "ViewTemplate", "ScopeBox", "SheetName", "SheetNumber" };

        public TableSetupWindow()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                if (e.NewValue is TableSetupViewModel vm)
                    vm.PropertyChanged += (o, a) =>
                    {
                        // after a validation, show the preview (or the remaps when something is missing)
                        if (a.PropertyName == nameof(TableSetupViewModel.Plan) && vm.Plan != null)
                            Dispatcher.BeginInvoke(new Action(() => Tabs.SelectedItem = vm.Remaps.Count > 0 ? RemapTab : PreviewTab), DispatcherPriority.Background);
                    };
            };
        }

        public bool ForceClose { get; set; }

        public async void Initialize()
        {
            if (!(DataContext is TableSetupViewModel vm)) return;
            try { await vm.InitializeAsync(); }
            catch (Exception ex) { vm.ReportError(ex); }
        }

        private void OnOptional(object sender, RoutedEventArgs e)
        {
            bool show = OptionalCheck.IsChecked == true;
            foreach (var c in RowsGrid.Columns.Where(c => !Core.Contains(c.Header as string)))
                c.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnCellEdited(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction == DataGridEditAction.Commit && DataContext is TableSetupViewModel vm)
                Dispatcher.BeginInvoke(new Action(vm.RowEdited), DispatcherPriority.Background);
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
