using System;
using System.Collections.Generic;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using CausaFix.Addin.Bootstrap;
using CausaFix.Addin.Shared;
using CausaFix.Revit.ViewRange;
using CausaFix.ViewRange.ViewModels;

namespace CausaFix.Addin.Modules.ViewRange
{
    /// <summary>Fifth tool: View Range Visualizer, in its own "Views" panel.</summary>
    public sealed class ViewRangeVisualizerModule : ICausaFixModule
    {
        public string Id => "CausaFix.ViewRange";
        public string Panel => "Views";

        public IEnumerable<CommandSpec> Commands => new[]
        {
            new CommandSpec
            {
                Name = "CausaFix.ViewRangeVisualizer",
                Text = "View Range\nVisualizer",
                Tooltip = "Show a plan's View Range planes (Top, Cut, Bottom, View Depth) in 3D.",
                LongDescription = "Reads the View Range of a floor, ceiling, structural or area plan and draws its four planes as coloured, transparent surfaces in the 3D views of the model. The display is temporary: no elements are added to the model and nothing is saved in the RVT. It stays for the Revit session while you switch views or close the window, until Reset. It never changes the View Range.",
                CommandType = typeof(ViewRangeVisualizerCommand),
                AvailabilityType = typeof(ProjectDocumentAvailability),
                IconImage = "ViewRange",
                IconGlyph = "VR",
                IconColor = "#1F7A3A"
            }
        };
    }

    /// <summary>
    /// Opens the modeless window (one at a time). The window is only a view of the session controller, which lives for the
    /// whole Revit session: closing the window never removes the graphics or the state.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ViewRangeVisualizerCommand : IExternalCommand
    {
        private static ViewRangeVisualizerWindow _window;

        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            if (_window != null)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                var open = _window;
                open.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(open.Initialize));
                return Result.Succeeded;
            }
            ViewRangeVisualizerViewModel created = null;
            var result = ToolLauncher.Open("View Range Visualizer", commandData, ref message, step =>
            {
                step("getting the session controller (ExternalEvent, display server)");
                var controller = ViewRangeController.GetOrCreate(m => Services.Log.Info(m));
                step("building the window (XAML)");
                var window = new ViewRangeVisualizerWindow();
                var vm = new ViewRangeVisualizerViewModel(controller, new ViewRangeDialogs(window), m => Services.Log.Info(m));
                window.DataContext = vm;
                created = vm;
                Diagnostics.RegisterWindow(window, "CausaFix.Addin.Modules.ViewRange", "CausaFix.ViewRange.", "CausaFix.Revit.ViewRange");
                window.Closed += (s, e) =>
                {
                    vm.Detach();
                    _window = null;
                };
                _window = window;
                return window;
            }, w => ((ViewRangeVisualizerWindow)w).Initialize());
            if (result != Result.Succeeded)
            {
                _window = null;
                created?.Detach();   // the session stays; only this window's subscription goes
            }
            return result;
        }
    }
}
