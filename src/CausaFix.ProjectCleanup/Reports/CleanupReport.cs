using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CausaFix.ProjectCleanup.Execution;
using CausaFix.ProjectCleanup.Model;
using CausaFix.ProjectCleanup.Planning;

namespace CausaFix.ProjectCleanup.Reports
{
    /// <summary>Local CSV report of a cleanup (UTF-8 with BOM, opens in Excel). Same folder and style as the Excel Link reports.</summary>
    public static class CleanupReport
    {
        public static string Write(string folder, CleanupPlan plan, CleanupResult result)
        {
            Directory.CreateDirectory(folder);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string title = plan?.Catalog?.DocumentTitle ?? result?.DocumentTitle ?? "model";
            string safe = new string(title.Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c).ToArray());
            string path = Path.Combine(folder, "CausaFixIt-ProjectCleanup-" + safe + "-" + stamp + ".csv");
            File.WriteAllText(path, Build(plan, result), new UTF8Encoding(true));
            return path;
        }

        public static string KindLabel(DocKind k)
        {
            switch (k)
            {
                case DocKind.Sheet: return "Sheet";
                case DocKind.Schedule: return "Schedule";
                case DocKind.Legend: return "Legend";
                case DocKind.PanelSchedule: return "Panel schedule";
                case DocKind.CadLink: return "Linked CAD";
                case DocKind.CadImport: return "Imported CAD";
                case DocKind.RevitLink: return "Revit link";
                case DocKind.Image: return "Image";
                default: return "View";
            }
        }

        public static string OutcomeLabel(ItemOutcome o)
        {
            switch (o)
            {
                case ItemOutcome.Deleted: return "Deleted";
                case ItemOutcome.DeletedWithParent: return "Deleted with its primary/parent";
                case ItemOutcome.Failed: return "Error";
                case ItemOutcome.RolledBack: return "Rolled back (not deleted)";
                case ItemOutcome.Preserved: return "Kept";
                default: return "Not attempted";
            }
        }

        public static string Build(CleanupPlan plan, CleanupResult r)
        {
            var sb = new StringBuilder();
            void Row(params string[] cols) => sb.AppendLine(string.Join(",", cols.Select(Csv)));
            Row("CausaFixIt Project Cleanup – report");
            Row("Project", r.DocumentTitle);
            Row("Kept view", r.KeptView);
            Row("Revit", r.RevitVersion, "Add-in", r.AddinBuild);
            Row("Inicio (UTC)", r.StartedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            Row("Result", r.Committed ? "Applied (a single Undo in Revit)" : "NOT applied: nothing was deleted", "Transaction", r.TransactionStatus, "Group", r.GroupStatus);
            if (!string.IsNullOrEmpty(r.Failure)) Row("Error", r.Failure);
            Row("Summary", r.Summary);
            sb.AppendLine();
            Row("Deleted", "Views", r.Deleted(DocKind.View).ToString(CultureInfo.InvariantCulture), "Sheets", r.Deleted(DocKind.Sheet).ToString(CultureInfo.InvariantCulture),
                "Schedules", r.Deleted(DocKind.Schedule).ToString(CultureInfo.InvariantCulture), "Legends", r.Deleted(DocKind.Legend).ToString(CultureInfo.InvariantCulture),
                "Panel schedules", r.Deleted(DocKind.PanelSchedule).ToString(CultureInfo.InvariantCulture),
                "CAD", (r.Deleted(DocKind.CadLink) + r.Deleted(DocKind.CadImport)).ToString(CultureInfo.InvariantCulture),
                "Revit links", r.Deleted(DocKind.RevitLink).ToString(CultureInfo.InvariantCulture), "Images", r.Deleted(DocKind.Image).ToString(CultureInfo.InvariantCulture));
            if (plan != null) Row("Options", "CAD " + (plan.Options.DeleteCad ? "yes" : "no"), "Revit links " + (plan.Options.DeleteRevitLinks ? "yes" : "no"), "Images " + (plan.Options.DeleteImages ? "yes" : "no"));
            foreach (var d in r.Dependents.OrderByDescending(x => x.Value)) Row("Deleted dependent", d.Key, d.Value.ToString(CultureInfo.InvariantCulture));
            foreach (var c in r.ClosedViews) Row("Closed window", c);
            sb.AppendLine();
            Row("Result", "Class", "Type", "Number", "Name", "Reason / message");
            foreach (var i in r.Items.OrderBy(i => i.Outcome == ItemOutcome.Preserved ? 0 : 1))
                Row(OutcomeLabel(i.Outcome), KindLabel(i.Kind), i.TypeLabel, i.SheetNumber, i.Name, i.Message);
            if (plan != null)
            {
                if (plan.Catalog.Excluded.Count > 0)
                {
                    sb.AppendLine();
                    Row("Not deletable documentation (not touched)");
                    foreach (var x in plan.Catalog.Excluded) Row(x.TypeLabel, x.Name, x.Reason);
                }
                if (plan.Consequences.Count > 0 || plan.Notes.Count > 0)
                {
                    sb.AppendLine();
                    Row("Analysis");
                    foreach (var c in plan.Consequences) Row("Consequence", c);
                    foreach (var n in plan.Notes) Row("Note", n);
                }
            }
            if (r.RevitMessages.Count > 0)
            {
                sb.AppendLine();
                Row("Revit messages");
                foreach (var m in r.RevitMessages) Row(m);
            }
            return sb.ToString();
        }

        private static string Csv(string s)
        {
            s = s ?? string.Empty;
            bool negativeNumber = s.Length > 1 && s[0] == '-' && (char.IsDigit(s[1]) || s[1] == '.');
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '@' || (s[0] == '-' && !negativeNumber))) s = "'" + s;
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) s = "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
