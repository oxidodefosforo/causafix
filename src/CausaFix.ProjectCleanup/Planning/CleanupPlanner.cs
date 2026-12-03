using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CausaFix.ProjectCleanup.Model;

namespace CausaFix.ProjectCleanup.Planning
{
    public enum PlanAction
    {
        /// <summary>Deleted by the cleanup.</summary>
        Delete = 0,
        /// <summary>Kept to preserve the active view (the view itself, its primary, the content of the active sheet…).</summary>
        Protected,
        /// <summary>Kept because Revit or worksharing does not allow deleting it, or a kept view depends on it.</summary>
        Kept
    }

    public sealed class PlanEntry
    {
        public DocItem Item { get; set; }
        public PlanAction Action { get; set; }
        public string Reason { get; set; } = string.Empty;
        /// <summary>Position in the delete order (Delete entries only; 0 otherwise).</summary>
        public int Order { get; set; }
    }

    /// <summary>Result of the analysis: what is deleted, what stays and why, and the expected consequences.</summary>
    public sealed class CleanupPlan
    {
        public CleanupCatalog Catalog { get; set; }
        public CleanupOptions Options { get; set; } = new CleanupOptions();
        public List<PlanEntry> Entries { get; } = new List<PlanEntry>();
        public List<string> Consequences { get; } = new List<string>();
        public List<string> Notes { get; } = new List<string>();
        /// <summary>The analysis cannot be executed (read-only document, family document…).</summary>
        public string BlockedReason { get; set; } = string.Empty;
        /// <summary>Identity of exactly this review (document, active view, every action). Execution requires the same one.</summary>
        public string Signature { get; set; } = string.Empty;

        public IEnumerable<PlanEntry> ToDelete => Entries.Where(e => e.Action == PlanAction.Delete).OrderBy(e => e.Order);
        public IEnumerable<PlanEntry> Preserved => Entries.Where(e => e.Action != PlanAction.Delete);
        public int Count(DocKind k) => Entries.Count(e => e.Action == PlanAction.Delete && e.Item.Kind == k);
        public int DeleteCount => Entries.Count(e => e.Action == PlanAction.Delete);
        public bool NothingToDelete => DeleteCount == 0;
        public bool CanRun => string.IsNullOrEmpty(BlockedReason) && !NothingToDelete;
        public HashSet<long> ProtectedIds => new HashSet<long>(Entries.Where(e => e.Action != PlanAction.Delete).Select(e => e.Item.Id)) { Catalog.ActiveViewId };
    }

    /// <summary>
    /// Builds the cleanup plan from the catalog. Rules:
    ///  - The active view is always protected (also when it is not a listed documentation item).
    ///  - A protected or kept view keeps its primary view (deleting a primary deletes its dependents), recursively.
    ///  - Active sheet: the sheet, every view/legend placed on it, its schedules and panel schedules are protected,
    ///    and with them the primaries of placed dependent views.
    ///  - A view Revit cannot delete, or owned by another user, is kept with its reason; anything whose deletion
    ///    would take a kept or protected element with it is kept too.
    ///  - Delete order: sheets (their viewports and schedule placements go with them), then dependent views before
    ///    their primaries, then the other views, legends, schedules and panel schedules.
    /// </summary>
    public static class CleanupPlanner
    {
        public const string SingleViewTip = "To end with a single user view, run the tool from an independent view (for example, a 3D view).";

        public static CleanupPlan Build(CleanupCatalog cat, CleanupOptions options = null)
        {
            options = options ?? new CleanupOptions();
            var plan = new CleanupPlan { Catalog = cat, Options = options };
            if (cat.IsFamilyDocument) plan.BlockedReason = "Project Cleanup works on project documents, not on families.";
            else if (cat.IsReadOnly) plan.BlockedReason = "The document is read-only: nothing can be deleted.";

            // CAD, links and images take part only when their option is on (otherwise they are not touched at all).
            var items = cat.Items.Where(i => options.Includes(i.Kind)).ToList();
            var byId = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
            var reasons = new Dictionary<long, (PlanAction action, string reason)>();
            void Mark(long id, PlanAction a, string why)
            {
                if (!byId.ContainsKey(id) && id != cat.ActiveViewId) return;
                if (reasons.TryGetValue(id, out var cur) && (cur.action == PlanAction.Protected || a == PlanAction.Kept)) return; // keep the first protection reason
                reasons[id] = (a, why);
            }

            // 1. Active view (and, for a sheet, what is placed on it).
            Mark(cat.ActiveViewId, PlanAction.Protected, "Active view: kept.");
            byId.TryGetValue(cat.ActiveViewId, out DocItem active);
            if (active != null && active.Kind == DocKind.Sheet)
            {
                foreach (long v in active.PlacedViewIds) Mark(v, PlanAction.Protected, "Placed on the active sheet " + active.Display + ".");
                foreach (long s in active.PlacedScheduleIds) Mark(s, PlanAction.Protected, "Schedule placed on the active sheet " + active.Display + ".");
                foreach (long s in active.PlacedPanelScheduleIds) Mark(s, PlanAction.Protected, "Panel schedule placed on the active sheet " + active.Display + ".");
            }

            // 2. Elements Revit or worksharing does not let us delete.
            foreach (var i in items)
            {
                if (reasons.ContainsKey(i.Id)) continue;
                if (!string.IsNullOrEmpty(i.LockReason)) Mark(i.Id, PlanAction.Kept, "Worksharing: " + i.LockReason);
                else if (!i.CanDelete) Mark(i.Id, PlanAction.Kept, "Revit does not allow deleting it" + (string.IsNullOrEmpty(i.CannotDeleteReason) ? "." : ": " + i.CannotDeleteReason));
            }

            // A sheet that cannot be edited (worksharing) keeps what is placed on it: deleting a placed view or schedule
            // would remove its viewport/placement from that sheet, which needs the sheet to be editable.
            foreach (var s in items.Where(i => i.Kind == DocKind.Sheet && !string.IsNullOrEmpty(i.LockReason)).ToList())
                foreach (long v in s.PlacedViewIds.Concat(s.PlacedScheduleIds).Concat(s.PlacedPanelScheduleIds))
                    if (!reasons.ContainsKey(v)) Mark(v, PlanAction.Kept, "Placed on sheet " + s.Display + ", which cannot be edited (worksharing).");

            // 3. Closure: a preserved view keeps its primary (deleting the primary would delete it too).
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var kv in reasons.ToList())
                {
                    if (!byId.TryGetValue(kv.Key, out var item) || item.PrimaryViewId == 0) continue;
                    if (reasons.ContainsKey(item.PrimaryViewId)) continue;
                    if (!byId.ContainsKey(item.PrimaryViewId)) continue;
                    string why = kv.Key == cat.ActiveViewId
                        ? "Primary view of the active (dependent) view: deleting it would also delete the active view."
                        : "Primary view of '" + item.Display + "', which is kept: deleting it would delete that view too.";
                    reasons[item.PrimaryViewId] = (kv.Value.action == PlanAction.Kept ? PlanAction.Kept : PlanAction.Protected, why);
                    changed = true;
                }
            }

            // CAD / images placed in a preserved view (view-specific instance) stay: the preserved view keeps its content.
            var preservedViews = new HashSet<long>(reasons.Keys) { cat.ActiveViewId };
            foreach (var i in items.Where(i => CleanupOptions.IsExternal(i.Kind)))
            {
                if (reasons.ContainsKey(i.Id)) continue;
                long owner = i.InstanceOwnerViewIds.FirstOrDefault(preservedViews.Contains);
                if (owner != 0)
                    Mark(i.Id, PlanAction.Protected, "Has an instance placed in " + (owner == cat.ActiveViewId ? "the active view" : "'" + (byId.TryGetValue(owner, out var ov) ? ov.Display : owner.ToString(CultureInfo.InvariantCulture)) + "', which is kept") + ".");
            }

            // 4. Entries and delete order (CAD, links and images last: view-specific ones may already be gone with their views).
            int order = 0;
            int Rank(DocItem i) => i.Kind == DocKind.Sheet ? 0 : i.Kind == DocKind.View && i.PrimaryViewId != 0 ? 1 : i.Kind == DocKind.View ? 2 : i.Kind == DocKind.Legend ? 3 : i.Kind == DocKind.Schedule ? 4
                                 : i.Kind == DocKind.PanelSchedule ? 5 : i.Kind == DocKind.Image ? 6 : i.Kind == DocKind.CadImport ? 7 : i.Kind == DocKind.CadLink ? 8 : 9;
            foreach (var i in items.OrderBy(Rank).ThenBy(i => i.Kind == DocKind.Sheet ? i.SheetNumber : i.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Id))
            {
                if (reasons.TryGetValue(i.Id, out var r)) plan.Entries.Add(new PlanEntry { Item = i, Action = r.action, Reason = r.reason });
                else plan.Entries.Add(new PlanEntry { Item = i, Action = PlanAction.Delete, Reason = DeleteReason(i), Order = ++order });
            }

            Consequences(plan, byId);
            Notes(plan, active);
            plan.Signature = Sign(plan);
            return plan;
        }

        private static string DeleteReason(DocItem i)
        {
            switch (i.Kind)
            {
                case DocKind.Sheet: return "The sheet is deleted" + (i.ViewportCount + i.ScheduleInstanceCount > 0 ? " with its placements (" + (i.ViewportCount + i.ScheduleInstanceCount) + "); placed views are handled separately." : ".");
                case DocKind.Schedule: return "The schedule and all its placements on sheets are deleted.";
                case DocKind.PanelSchedule: return "The panel schedule (documentation) is deleted; the panel and its circuits are not touched.";
                case DocKind.CadLink: return "The linked CAD and its " + i.InstanceIds.Count + " instance(s) are removed; the source file is not touched.";
                case DocKind.CadImport: return "The imported CAD and its " + i.InstanceIds.Count + " instance(s) are deleted.";
                case DocKind.RevitLink: return "The Revit link and its " + i.InstanceIds.Count + " instance(s) (and nested links) are removed; the .rvt file is not touched.";
                case DocKind.Image: return "The image and its " + i.InstanceIds.Count + " instance(s) are deleted.";
                default: return i.PrimaryViewId != 0 ? "Deleted (dependent view)." : "Deleted.";
            }
        }

        private static void Consequences(CleanupPlan plan, Dictionary<long, DocItem> byId)
        {
            var del = new HashSet<long>(plan.ToDelete.Select(e => e.Item.Id));
            var deleted = plan.ToDelete.Select(e => e.Item).ToList();
            int viewports = deleted.Where(i => i.Kind == DocKind.Sheet).Sum(i => i.ViewportCount);
            int schedInst = deleted.Where(i => i.Kind == DocKind.Sheet).Sum(i => i.ScheduleInstanceCount);
            int owned = deleted.Sum(i => i.OwnedElementCount);
            int areas = deleted.Sum(i => i.AreaCount);
            if (viewports > 0) plan.Consequences.Add(viewports + " viewport(s) on the deleted sheets.");
            if (schedInst > 0) plan.Consequences.Add(schedInst + " schedule placement(s) on the deleted sheets (the schedules themselves are handled separately).");
            if (owned > 0) plan.Consequences.Add(owned + " element(s) owned by the deleted views (annotations, details, sheet title blocks…).");
            if (areas > 0) plan.Consequences.Add(areas + " area(s) in the deleted area plans: Revit deletes them with their plan.");

            // Placements on sheets that stay but show something that is deleted.
            foreach (var s in plan.Preserved.Select(e => e.Item).Where(i => i.Kind == DocKind.Sheet))
            {
                int v = s.PlacedViewIds.Count(del.Contains);
                int sc = s.PlacedScheduleIds.Concat(s.PlacedPanelScheduleIds).Count(del.Contains);
                if (v + sc > 0) plan.Consequences.Add("The kept sheet " + s.Display + " loses " + (v + sc) + " placement(s) of views or schedules that are deleted.");
            }
            int dependentsWithPrimary = deleted.Count(i => i.PrimaryViewId != 0 && del.Contains(i.PrimaryViewId));
            if (dependentsWithPrimary > 0) plan.Consequences.Add(dependentsWithPrimary + " dependent view(s) are deleted together with their primary view (never deleted twice).");
            if (deleted.Any(i => i.IsOpen)) plan.Consequences.Add(deleted.Count(i => i.IsOpen) + " view(s) open in Revit will be closed before they are deleted (the active view stays open).");
            if (deleted.Any(i => i.IsStartingView)) plan.Consequences.Add("The project's Starting View is deleted: Revit will use its default.");
            var ext = deleted.Where(i => CleanupOptions.IsExternal(i.Kind)).ToList();
            if (ext.Count > 0) plan.Consequences.Add(ext.Sum(i => i.InstanceIds.Count) + " instance(s) of CAD, links or images are deleted with their types. External files are not touched.");
            if (deleted.Any(i => i.Kind == DocKind.RevitLink))
                plan.Consequences.Add("Removing a Revit link removes its Copy/Monitor relationships and the annotations and dimensions that reference it; Revit may ask for confirmation if dependent elements exist.");
            plan.Consequences.Add("Section, elevation and callout markers and references to the deleted views may disappear; levels, grids, model elements, families, panels and circuits are not deleted" +
                                  (plan.Options.DeleteRevitLinks || plan.Options.DeleteCad ? "." : ", nor CAD, links or images (options turned off)."));
        }

        private static void Notes(CleanupPlan plan, DocItem active)
        {
            var cat = plan.Catalog;
            if (cat.TemplateCount > 0) plan.Notes.Add(cat.TemplateCount + " view template(s): not touched.");
            if (cat.PanelScheduleTemplateCount > 0) plan.Notes.Add(cat.PanelScheduleTemplateCount + " panel schedule template(s): not touched.");
            foreach (var g in cat.Items.Where(i => CleanupOptions.IsExternal(i.Kind) && !plan.Options.Includes(i.Kind)).GroupBy(i => i.Kind))
                plan.Notes.Add(g.Count() + " " + (g.Key == DocKind.RevitLink ? "Revit link(s)" : g.Key == DocKind.Image ? "image(s)" : g.Key == DocKind.CadLink ? "linked CAD file(s)" : "imported CAD file(s)") +
                               " not touched: turn on the matching option to delete them.");
            if (cat.Excluded.Count > 0) plan.Notes.Add(cat.Excluded.Count + " internal or system view(s) are not deletable documentation: they are listed and not touched.");
            bool extraProtected = plan.Entries.Any(e => e.Action == PlanAction.Protected && e.Item.Id != cat.ActiveViewId);
            if (active != null && active.PrimaryViewId != 0) plan.Notes.Add("The active view is dependent: its primary view is kept too. " + SingleViewTip);
            else if (active != null && active.Kind == DocKind.Sheet && extraProtected) plan.Notes.Add("The active view is a sheet: the sheet and its placed content are kept.");
            if (plan.NothingToDelete && string.IsNullOrEmpty(plan.BlockedReason)) plan.Notes.Add("There is no documentation to delete: only the active view and what is kept remain.");
        }

        public static string Sign(CleanupPlan plan)
        {
            var sb = new StringBuilder();
            sb.Append(plan.Catalog.DocumentKey).Append('|').Append(plan.Catalog.ActiveUniqueId).Append('|').Append(plan.Catalog.ActiveViewId.ToString(CultureInfo.InvariantCulture))
              .Append('|').Append(plan.Options?.Key ?? "---");
            foreach (var e in plan.Entries.OrderBy(e => e.Item.UniqueId, StringComparer.Ordinal))
                sb.Append('|').Append(e.Item.UniqueId).Append(':').Append((int)e.Action);
            // Short, stable fingerprint (FNV-1a 64) of the review.
            ulong h = 1469598103934665603UL;
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16", CultureInfo.InvariantCulture) + "-" + plan.Entries.Count.ToString(CultureInfo.InvariantCulture);
        }
    }
}
