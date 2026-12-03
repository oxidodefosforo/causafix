using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CausaFix.ViewRange.Execution;
using CausaFix.ViewRange.Model;

namespace CausaFix.Addin.Modules.ViewRange
{
    /// <summary>Small modal dialogs of the View Range Visualizer (built in code; English only).</summary>
    public sealed class ViewRangeDialogs : IViewRangeDialogs
    {
        private readonly Window _owner;

        public ViewRangeDialogs(Window owner) { _owner = owner; }

        /// <summary>Vivid colours offered by the picker (any #RRGGBB can also be typed).</summary>
        public static readonly string[] Palette =
        {
            "#00E640", "#7CFC00", "#00C896", "#00FFFF", "#0A6CFF", "#3D3DFF", "#8A2BE2", "#FF00FF",
            "#FF1A1A", "#FF4D88", "#FF8C00", "#FFD000", "#FFFF33", "#A0522D", "#FFFFFF", "#202020"
        };

        public TargetChoice ChooseTarget(string activeViewName, IList<View3DItem> views3D)
        {
            var panel = new StackPanel { Margin = new Thickness(16), Width = 440 };
            panel.Children.Add(new TextBlock
            {
                Text = "The active view '" + activeViewName + "' is not a 3D view. Where should the View Range be shown?",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            var rbExisting = new RadioButton { Content = "Open an existing 3D view (the view is not modified)", GroupName = "t", Margin = new Thickness(0, 3, 0, 3) };
            var list = new ListBox { Height = 150, Margin = new Thickness(20, 2, 0, 8), DisplayMemberPath = nameof(View3DItem.Display) };
            foreach (var v in views3D ?? new List<View3DItem>()) list.Items.Add(v);
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            var rbWorking = new RadioButton { Content = "Open the working 3D view '" + CausaFix.Revit.ViewRange.ViewRangeController.WorkingViewName + "'", GroupName = "t", Margin = new Thickness(0, 3, 0, 0) };
            var workingHint = new TextBlock
            {
                Text = "Created once if it does not exist (one Undo step); existing views are not changed.",
                Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 0, 0, 6)
            };
            var rbStay = new RadioButton { Content = "Stay in this view (the planes appear when a 3D view is opened)", GroupName = "t", Margin = new Thickness(0, 3, 0, 3) };

            if (list.Items.Count > 0) rbExisting.IsChecked = true; else { rbExisting.IsEnabled = false; list.IsEnabled = false; rbWorking.IsChecked = true; }
            list.SelectionChanged += (s, e) => { if (list.SelectedItem != null) rbExisting.IsChecked = true; };

            panel.Children.Add(rbExisting);
            panel.Children.Add(list);
            panel.Children.Add(rbWorking);
            panel.Children.Add(workingHint);
            panel.Children.Add(rbStay);

            var ok = new Button { Content = "Show", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 12, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 12, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);

            var w = NewDialog("Show the View Range in 3D", panel);
            ok.Click += (s, e) =>
            {
                if (rbExisting.IsChecked == true && !(list.SelectedItem is View3DItem))
                {
                    MessageBox.Show(w, "Select a 3D view in the list.", "View Range Visualizer", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                w.DialogResult = true;
            };
            list.MouseDoubleClick += (s, e) => { if (list.SelectedItem is View3DItem) { rbExisting.IsChecked = true; w.DialogResult = true; } };
            if (w.ShowDialog() != true) return null;
            if (rbExisting.IsChecked == true) return new TargetChoice { Kind = TargetKind.Existing, ViewId = ((View3DItem)list.SelectedItem).Id };
            if (rbWorking.IsChecked == true) return new TargetChoice { Kind = TargetKind.WorkingView };
            return new TargetChoice { Kind = TargetKind.StayHere };
        }

        public string PickColor(string title, string currentHex)
        {
            string chosen = ColorHex.Normalize(currentHex ?? "#FF0000");
            var preview = new Border { Width = 48, Height = 24, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(8, 0, 0, 0) };
            var hex = new TextBox { Text = chosen, Width = 90, VerticalContentAlignment = VerticalAlignment.Center };
            void Sync()
            {
                bool ok = ColorHex.TryParse(hex.Text, out byte r, out byte g, out byte b);
                preview.Background = ok ? new SolidColorBrush(Color.FromRgb(r, g, b)) : Brushes.Transparent;
                hex.BorderBrush = ok ? SystemColors.ControlDarkBrush : Brushes.Red;
            }
            hex.TextChanged += (s, e) => Sync();

            var grid = new WrapPanel { Width = 8 * 34, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var c in Palette)
            {
                ColorHex.TryParse(c, out byte r, out byte g, out byte b);
                var swatch = new Button
                {
                    Width = 30, Height = 30, Margin = new Thickness(2), Padding = new Thickness(0),
                    Background = new SolidColorBrush(Color.FromRgb(r, g, b)), ToolTip = c, Tag = c
                };
                System.Windows.Automation.AutomationProperties.SetName(swatch, "Colour " + c);
                swatch.Click += (s, e) => { hex.Text = (string)((Button)s).Tag; };
                grid.Children.Add(swatch);
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = "Hex", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(hex);
            row.Children.Add(preview);

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(grid);
            panel.Children.Add(row);
            var okBtn = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 12, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 12, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(okBtn);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);

            var w = NewDialog(title, panel);
            okBtn.Click += (s, e) =>
            {
                if (!ColorHex.TryParse(hex.Text, out _, out _, out _)) { hex.Focus(); hex.SelectAll(); return; }
                w.DialogResult = true;
            };
            Sync();
            return w.ShowDialog() == true ? ColorHex.Normalize(hex.Text) : null;
        }

        public void Error(string title, string message)
        {
            if (_owner != null && _owner.IsVisible) MessageBox.Show(_owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            else MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private Window NewDialog(string title, UIElement content)
        {
            var w = new Window
            {
                Title = title,
                Content = content,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = _owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
                UseLayoutRounding = true,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12
            };
            if (_owner != null && _owner.IsVisible) w.Owner = _owner;
            return w;
        }
    }
}
