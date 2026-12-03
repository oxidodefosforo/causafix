using System;
using System.ComponentModel;
using System.Windows;
using CausaFix.ProjectCleanup.ViewModels;

namespace CausaFix.Addin.Modules.ProjectCleanup
{
    public partial class ProjectCleanupWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        public ProjectCleanupWindow()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                if (e.OldValue is ProjectCleanupViewModel o) o.CloseRequested -= OnCloseRequested;
                if (e.NewValue is ProjectCleanupViewModel n) n.CloseRequested += OnCloseRequested;
            };
            // Unexpected UI-thread exceptions are handled once for every tool by Shared.Diagnostics.
        }

        public bool ForceClose { get; set; }
        private ProjectCleanupViewModel Vm => DataContext as ProjectCleanupViewModel;

        private void OnCloseRequested(object sender, EventArgs e) => Close();

        public async void Initialize()
        {
            try { await Vm.InitializeAsync(); }
            catch (Exception ex) { Vm.ReportError(ex); }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (ForceClose || Vm == null) return;
            if (Vm.IsBusy)
            {
                MessageBox.Show(this, "Project Cleanup is working. Wait until it finishes.", "CausaFixIt Project Cleanup");
                e.Cancel = true;
            }
        }
    }
}
