using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CausaFix.ViewRange.Model;
using CausaFix.ViewRange.ViewModels;

namespace CausaFix.Addin.Modules.ViewRange
{
    public partial class ViewRangeVisualizerWindow : Window, CausaFix.Addin.Shared.ICausaFixToolWindow
    {
        public ViewRangeVisualizerWindow()
        {
            InitializeComponent();
            // Unexpected UI-thread exceptions are handled once for every tool by Shared.Diagnostics.
        }

        public bool ForceClose { get; set; }
        private ViewRangeVisualizerViewModel Vm => DataContext as ViewRangeVisualizerViewModel;

        /// <summary>Loads (or reloads) the session of the active document. Never resets anything.</summary>
        public async void Initialize()
        {
            var vm = Vm;
            if (vm == null) return;
            try { await vm.InitializeAsync(); }
            catch (Exception ex) { vm.ReportError(ex); }
        }

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
    }

    /// <summary>"#RRGGBB" → brush for the colour swatches.</summary>
    public sealed class HexToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string s && ColorHex.TryParse(s, out byte r, out byte g, out byte b))
            {
                var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
                brush.Freeze();
                return brush;
            }
            return Brushes.Transparent;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
