using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.UI;
using CausaFix.Addin.Shared;

namespace CausaFix.Addin.Bootstrap
{
    /// <summary>Revit entry point (registered in CausaFix.addin). Builds the CausaFix ribbon tab from the module registry.</summary>
    public sealed class App : IExternalApplication
    {
        /// <summary>Raised when a document is about to close (title). Open tool windows bound to it react.</summary>
        public static event Action<string> DocumentClosing;

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                Services.Log.Info("CausaFixIt " + Services.Build + " starting in Revit " + app.ControlledApplication.VersionNumber);
                // Environment report and the single UI-thread guard for every tool (never throws).
                Diagnostics.Install(app);
                BuildRibbon(app);
                Services.Log.Info("Ribbon created");
                CausaFix.Addin.Modules.SmartShortcuts.ShortcutRuntime.Startup(app);
                app.ControlledApplication.DocumentClosing += (s, e) =>
                {
                    try { DocumentClosing?.Invoke(e.Document?.Title ?? string.Empty); }
                    catch (Exception ex) { Services.Log.Error("DocumentClosing handler", ex); }
                };
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Services.Log.Error("Startup failed", ex);
                TaskDialog.Show("CausaFixIt", "CausaFixIt could not start: " + ex.Message + "\n\nDetails were written to the log:\n" + Services.Log.CurrentFile);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            Services.Log.Info("CausaFixIt shutting down");
            CausaFix.Addin.Modules.SmartShortcuts.ShortcutRuntime.Shutdown();
            return Result.Succeeded;
        }

        private static void BuildRibbon(UIControlledApplication app)
        {
            try { app.CreateRibbonTab(ModuleRegistry.TabName); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { /* tab already exists (another CausaFix load) */ }

            string assemblyPath = Assembly.GetExecutingAssembly().Location;
            var panels = new Dictionary<string, RibbonPanel>(StringComparer.Ordinal);
            foreach (var existing in app.GetRibbonPanels(ModuleRegistry.TabName)) panels[existing.Name] = existing;

            foreach (var module in ModuleRegistry.Modules)
            {
                if (!panels.TryGetValue(module.Panel, out RibbonPanel panel))
                {
                    panel = app.CreateRibbonPanel(ModuleRegistry.TabName, module.Panel);
                    panels[module.Panel] = panel;
                }
                var small = new List<PushButtonData>();
                foreach (var spec in module.Commands)
                {
                    if (spec.Items != null && spec.Items.Count > 0)
                    {
                        PulldownButtonData pd = spec.Split ? new SplitButtonData(spec.Name, spec.Text) : new PulldownButtonData(spec.Name, spec.Text);
                        pd.ToolTip = spec.Tooltip;
                        pd.LongDescription = spec.LongDescription;
                        pd.LargeImage = Icons.For(spec.IconImage, spec.IconGlyph, spec.IconColor, 32);
                        pd.Image = Icons.For(spec.IconImage, spec.IconGlyph, spec.IconColor, 16);
                        var pulldown = (PulldownButton)panel.AddItem(pd);
                        if (pulldown is SplitButton split) split.IsSynchronizedWithCurrentItem = false;
                        foreach (var item in spec.Items)
                        {
                            var child = new PushButtonData(item.Name, item.Text, assemblyPath, item.CommandType.FullName)
                            {
                                ToolTip = item.Tooltip,
                                LongDescription = item.LongDescription,
                                LargeImage = Icons.For(item.IconImage, item.IconGlyph ?? spec.IconGlyph, item.IconColor ?? spec.IconColor, 32),
                                Image = Icons.For(item.IconImage, item.IconGlyph ?? spec.IconGlyph, item.IconColor ?? spec.IconColor, 16)
                            };
                            if (item.AvailabilityType != null) child.AvailabilityClassName = item.AvailabilityType.FullName;
                            pulldown.AddPushButton(child);
                        }
                        continue;
                    }
                    var data = new PushButtonData(spec.Name, spec.Text, assemblyPath, spec.CommandType.FullName)
                    {
                        ToolTip = spec.Tooltip,
                        LongDescription = spec.LongDescription,
                        LargeImage = (spec.BrandLogo ? Icons.Logo(32) : null) ?? Icons.For(spec.IconImage, spec.IconGlyph, spec.IconColor, 32),
                        Image = (spec.BrandLogo ? Icons.Logo(16) : null) ?? Icons.For(spec.IconImage, spec.IconGlyph, spec.IconColor, 16)
                    };
                    if (spec.AvailabilityType != null) data.AvailabilityClassName = spec.AvailabilityType.FullName;
                    if (spec.Large) panel.AddItem(data);
                    else small.Add(data);
                }
                // Small buttons are stacked in groups of up to three, balanced (4 → 2 + 2, 5 → 3 + 2) so none is left alone.
                int groups = (small.Count + 2) / 3;
                for (int g = 0, i = 0; g < groups; g++)
                {
                    int size = (small.Count - i + (groups - g) - 1) / (groups - g);
                    var group = small.Skip(i).Take(size).ToList();
                    i += size;
                    if (group.Count == 1) panel.AddItem(group[0]);
                    else if (group.Count == 2) panel.AddStackedItems(group[0], group[1]);
                    else panel.AddStackedItems(group[0], group[1], group[2]);
                }
            }
        }
    }

    /// <summary>Commands are available only with a project document open.</summary>
    public sealed class ProjectDocumentAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication app, Autodesk.Revit.DB.CategorySet selectedCategories)
        {
            var doc = app?.ActiveUIDocument?.Document;
            return doc != null && !doc.IsFamilyDocument;
        }
    }

    /// <summary>Always available (Settings, About).</summary>
    public sealed class AlwaysAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication app, Autodesk.Revit.DB.CategorySet selectedCategories) => true;
    }
}
