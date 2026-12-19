using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CausaFix.Conduits.Execution;

namespace CausaFix.Addin.Modules.Conduits
{
    public sealed class ConduitDialogs : IConduitDialogs
    {
        private readonly Window _owner;
        public ConduitDialogs(Window owner) { _owner = owner; }

        public bool Confirm(string title, string message) => Show(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        public void Info(string title, string message) => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        public void Error(string title, string message) => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

        private MessageBoxResult Show(string message, string title, MessageBoxButton b, MessageBoxImage i)
            => _owner != null && _owner.IsVisible ? MessageBox.Show(_owner, message, title, b, i) : MessageBox.Show(message, title, b, i);

        public bool Review(string title, string intro, IList<string> lines, string okText)
        {
            var panel = new DockPanel { Margin = new Thickness(14) };
            var head = new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 640 };
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            var ok = new Button { Content = okText, IsDefault = true, MinWidth = 90, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 3, 10, 3) };
            buttons.Children.Add(ok);
            if (okText != "OK") buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            var list = new ListBox { MinHeight = 120, MaxHeight = 420, Width = 640, FontFamily = new FontFamily("Consolas, Segoe UI") };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            foreach (var l in lines) list.Items.Add(new TextBlock { Text = l, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(list);
            var w = new Window
            {
                Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = _owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, UseLayoutRounding = true
            };
            if (_owner != null && _owner.IsVisible) w.Owner = _owner;
            ok.Click += (s, e) => w.DialogResult = true;
            return w.ShowDialog() == true;
        }
    }
}
