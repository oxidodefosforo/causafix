using System;
using System.Collections.Generic;
using System.Linq;
using CausaFix.RoomZone.Model;

namespace CausaFix.RoomZone.Planning
{
    public enum PreviewStatus
    {
        /// <summary>The value will be written.</summary>
        Write = 0,
        /// <summary>No room/space: the value will be cleared (Unmatched = Clear).</summary>
        Clear,
        /// <summary>No room/space: the fallback value will be written.</summary>
        Fallback,
        /// <summary>Already has the proposed value.</summary>
        Unchanged,
        /// <summary>Has another value and the mapping only fills empty values.</summary>
        KeptNotEmpty,
        /// <summary>In no room/space; nothing changes (Unmatched = Keep).</summary>
        Unmatched,
        /// <summary>In several rooms/spaces with different values: choose one.</summary>
        Ambiguous,
        /// <summary>The room/space has no such parameter (or it is empty).</summary>
        NoSourceValue,
        /// <summary>The element has no destination parameter.</summary>
        MissingParameter,
        /// <summary>The destination is read-only, of another type or owned by another user.</summary>
        Locked
    }

    public sealed class PreviewRow
    {
        public TargetElement Target { get; set; }
        public MappingRule Mapping { get; set; }
        public SpatialHit Hit { get; set; }
        public PreviewStatus Status { get; set; }
        public string Current { get; set; } = string.Empty;
        /// <summary>null = clear.</summary>
        public string Proposed { get; set; }
        public string Detail { get; set; } = string.Empty;

        public string Id => Target.Id.ToString();
        public string Category => Target.CategoryName;
        public string Element => Target.Description;
        public string RoomOrSpace => Hit != null ? Hit.Label : Status == PreviewStatus.Ambiguous ? Target.Hits.Count + " candidates" : "—";
        public string Zone => Hit?.Zone ?? "";
        public string Parameter => Mapping.Destination;
        public string ProposedText => Proposed ?? "(clear)";
        public string StatusText => Text(Status);
        public bool Writes => Status == PreviewStatus.Write || Status == PreviewStatus.Clear || Status == PreviewStatus.Fallback;

        public static string Text(PreviewStatus s)
        {
            switch (s)
            {
                case PreviewStatus.Write: return "Write";
                case PreviewStatus.Clear: return "Clear";
                case PreviewStatus.Fallback: return "Fallback";
                case PreviewStatus.Unchanged: return "Unchanged";
                case PreviewStatus.KeptNotEmpty: return "Kept (not empty)";
                case PreviewStatus.Unmatched: return "No room/space";
                case PreviewStatus.Ambiguous: return "Ambiguous";
                case PreviewStatus.NoSourceValue: return "No source value";
                case PreviewStatus.MissingParameter: return "Missing parameter";
                default: return "Locked";
            }
        }
    }

    /// <summary>
    /// Turns what Revit found (each element with the rooms/spaces around it) and the mapping table into a per-element,
    /// per-parameter preview. Pure and deterministic. Ambiguity is per value: an element on the boundary of two rooms
    /// with the same Zone is not ambiguous for the Zone mapping, only for the Number mapping.
    /// </summary>
    public static class RoomZonePlanner
    {
        public static List<PreviewRow> Plan(RoomZoneProfile profile, CollectResult collected, IReadOnlyDictionary<string, string> chosen = null)
        {
            var p = profile.Normalized();
            var rows = new List<PreviewRow>();
            var maps = p.Mappings.Where(m => m.Enabled && m.Destination.Trim().Length > 0 && (m.Kind == SourceKind.MepZone || m.Source.Trim().Length > 0)).ToList();
            foreach (var t in collected.Targets)
            {
                foreach (var m in maps.Where(m => m.Categories.Count == 0 || m.Categories.Contains(t.Category, StringComparer.OrdinalIgnoreCase)))
                {
                    var row = new PreviewRow { Target = t, Mapping = m };
                    rows.Add(row);
                    string dest = m.Destination.Trim();
                    if (!t.Current.TryGetValue(dest, out string current)) { row.Status = PreviewStatus.MissingParameter; row.Detail = "The element has no instance parameter '" + dest + "'. Create it (shared parameter) or bind it to this category."; continue; }
                    row.Current = current ?? "";
                    if (t.Locked.TryGetValue(dest, out string why)) { row.Status = PreviewStatus.Locked; row.Detail = why; continue; }

                    var hits = t.Hits.GroupBy(h => h.Key).Select(g => g.First()).ToList();
                    SpatialHit hit = null;
                    if (chosen != null && chosen.TryGetValue(t.Uid, out string key)) hit = hits.FirstOrDefault(h => h.Key == key);
                    if (hit == null && hits.Count == 1) hit = hits[0];
                    if (hit == null && hits.Count > 1)
                    {
                        var values = hits.Select(h => h.Get(m) ?? "").Distinct(StringComparer.Ordinal).ToList();
                        if (values.Count == 1) { hit = hits[0]; row.Detail = "On the boundary of " + hits.Count + " rooms/spaces with the same value. "; }
                        else
                        {
                            row.Status = PreviewStatus.Ambiguous;
                            row.Detail = "In " + hits.Count + " rooms/spaces: " + string.Join(", ", hits.Select(h => h.Label + " (" + h.How + ")")) + ". Choose one.";
                            continue;
                        }
                    }
                    if (hit == null)
                    {
                        switch (p.Settings.Unmatched)
                        {
                            case UnmatchedPolicy.Clear:
                                row.Proposed = null;
                                row.Status = row.Current.Length == 0 ? PreviewStatus.Unchanged : PreviewStatus.Clear;
                                row.Detail = "In no room/space" + (t.Note.Length > 0 ? " (" + t.Note + ")" : "") + ".";
                                continue;
                            case UnmatchedPolicy.Fallback:
                                row.Proposed = p.Settings.FallbackValue ?? "";
                                row.Detail = "In no room/space: fallback value.";
                                row.Status = Decide(row.Current, row.Proposed, m.Policy, PreviewStatus.Fallback);
                                continue;
                            default:
                                row.Status = PreviewStatus.Unmatched;
                                row.Detail = "In no room/space" + (t.Note.Length > 0 ? " (" + t.Note + ")" : "") + "; the value is kept.";
                                continue;
                        }
                    }
                    row.Hit = hit;
                    string v = hit.Get(m);
                    if (v == null) { row.Status = PreviewStatus.NoSourceValue; row.Detail += "The " + hit.Kind.ToString().ToLowerInvariant() + " has no parameter '" + m.Source + "'."; continue; }
                    row.Proposed = v;
                    if (hit.How.Length > 0 && hit.How != "inside") row.Detail += "Found " + hit.How + ". ";
                    row.Status = Decide(row.Current, v, m.Policy, PreviewStatus.Write);
                    if (row.Status == PreviewStatus.KeptNotEmpty) row.Detail += "Has '" + row.Current + "' (Fill empty only).";
                }
            }
            return rows;
        }

        private static PreviewStatus Decide(string current, string proposed, WritePolicy policy, PreviewStatus write)
        {
            if (string.Equals(current ?? "", proposed ?? "", StringComparison.Ordinal)) return PreviewStatus.Unchanged;
            if (policy == WritePolicy.FillEmptyOnly && !string.IsNullOrEmpty(current)) return PreviewStatus.KeptNotEmpty;
            return write;
        }

        public static List<ParameterWrite> Writes(IEnumerable<PreviewRow> rows)
            => rows.Where(r => r.Writes).Select(r => new ParameterWrite { Uid = r.Target.Uid, Parameter = r.Mapping.Destination.Trim(), Guid = r.Mapping.DestinationGuid ?? "", Value = r.Proposed, Expected = r.Current }).ToList();

        /// <summary>Problems of the mapping table itself (before anything is read).</summary>
        public static List<string> Validate(RoomZoneProfile profile)
        {
            var p = profile.Normalized();
            var errors = new List<string>();
            int i = 0;
            foreach (var m in p.Mappings)
            {
                i++;
                if (!m.Enabled) continue;
                if (m.Destination.Trim().Length == 0) errors.Add("Mapping " + i + ": choose a destination parameter.");
                if (m.Kind == SourceKind.RoomOrSpaceParameter && m.Source.Trim().Length == 0) errors.Add("Mapping " + i + ": choose a source parameter.");
                if (m.Categories.Count == 0) errors.Add("Mapping " + i + ": choose at least one target category.");
                if (m.Kind == SourceKind.MepZone && p.Settings.Source == SpatialSource.Rooms) errors.Add("Mapping " + i + ": MEP Zones come from Spaces; set 'Find' to Spaces (or Rooms then Spaces).");
            }
            foreach (var g in p.Mappings.Where(m => m.Enabled).SelectMany(m => m.Categories.Select(c => new { c, d = m.Destination.Trim() })).GroupBy(x => x.c + "|" + x.d, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add("Two mappings write '" + g.First().d + "' on the same category (" + g.First().c + ").");
            if (!p.Settings.SearchHost && p.Settings.Links.Count == 0) errors.Add("Search the host model, a link, or both.");
            if (p.Settings.ToleranceMm < 0 || p.Settings.VerticalOffsetMm < 0) errors.Add("Tolerance and offset must be zero or positive.");
            return errors;
        }
    }
}
