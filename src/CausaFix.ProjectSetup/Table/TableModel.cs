using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using CausaFix.Core.Profiles;

namespace CausaFix.ProjectSetup.Table
{
    /// <summary>
    /// One row of the views-and-sheets table. All values are text exactly as typed (sheet numbers keep leading zeros).
    /// A blank means "leave unchanged" for an existing view or sheet; <see cref="SetupTable.ClearToken"/> clears.
    /// </summary>
    [DataContract]
    public sealed class SetupRow
    {
        [DataMember(Order = 1)] public string ViewName { get; set; } = string.Empty;
        [DataMember(Order = 2)] public string ViewTemplate { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string ScopeBox { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string SheetName { get; set; } = string.Empty;
        [DataMember(Order = 5)] public string SheetNumber { get; set; } = string.Empty;
        // Optional per-row overrides (blank = window/workbook default).
        [DataMember(Order = 6)] public string ViewType { get; set; } = string.Empty;
        [DataMember(Order = 7)] public string Level { get; set; } = string.Empty;
        [DataMember(Order = 8)] public string TitleBlock { get; set; } = string.Empty;
        [DataMember(Order = 9)] public string SourceView { get; set; } = string.Empty;
        [DataMember(Order = 10)] public string CreationMode { get; set; } = string.Empty;
        [DataMember(Order = 11)] public string ViewportType { get; set; } = string.Empty;
        [DataMember(Order = 12)] public string DetailNumber { get; set; } = string.Empty;
        [DataMember(Order = 13)] public string ViewportX_mm { get; set; } = string.Empty;
        [DataMember(Order = 14)] public string ViewportY_mm { get; set; } = string.Empty;
        /// <summary>Optional stable id of the row (blank = derived from ViewName). Used to find the view it created before.</summary>
        [DataMember(Order = 15)] public string RowId { get; set; } = string.Empty;

        public SetupRow Clone() => (SetupRow)MemberwiseClone();
        public string Key => (RowId ?? "").Trim().Length > 0 ? "row:" + RowId.Trim() : "view:" + (ViewName ?? "").Trim();
        public bool IsEmpty => new[] { ViewName, ViewTemplate, ScopeBox, SheetName, SheetNumber, ViewType, Level, TitleBlock, SourceView, CreationMode, ViewportType, DetailNumber, ViewportX_mm, ViewportY_mm, RowId }.All(string.IsNullOrWhiteSpace);
    }

    [DataContract]
    public sealed class SetupDefaults
    {
        /// <summary>FloorPlan, CeilingPlan, StructuralPlan, or a view family type name.</summary>
        [DataMember(Order = 1)] public string ViewType { get; set; } = "FloorPlan";
        [DataMember(Order = 2)] public string Level { get; set; } = string.Empty;
        /// <summary>"Family : Type" of a loaded title block.</summary>
        [DataMember(Order = 3)] public string TitleBlock { get; set; } = string.Empty;
        /// <summary>Auto (reuse if the view exists, else create), Create, Reuse, Duplicate, DuplicateWithDetailing, DuplicateAsDependent.</summary>
        [DataMember(Order = 4)] public string CreationMode { get; set; } = "Auto";
        [DataMember(Order = 5)] public string ViewportType { get; set; } = string.Empty;
        public SetupDefaults Clone() => (SetupDefaults)MemberwiseClone();
    }

    /// <summary>Automatic viewport layout inside the title block when a row has no coordinates (mm).</summary>
    [DataContract]
    public sealed class PlacementRules
    {
        [DataMember(Order = 1)] public double MarginLeftMm { get; set; } = 25;
        [DataMember(Order = 2)] public double MarginRightMm { get; set; } = 15;
        [DataMember(Order = 3)] public double MarginTopMm { get; set; } = 15;
        [DataMember(Order = 4)] public double MarginBottomMm { get; set; } = 15;
        /// <summary>Strip reserved for the title block's information panel, on the right edge (mm).</summary>
        [DataMember(Order = 5)] public double TitleStripRightMm { get; set; } = 180;
        public PlacementRules Clone() => (PlacementRules)MemberwiseClone();
    }

    /// <summary>A resource name mapped to another one in the receiving project (kind = Template, ScopeBox, Level …).</summary>
    [DataContract]
    public sealed class ResourceRemap
    {
        [DataMember(Order = 1)] public string Kind { get; set; } = string.Empty;
        [DataMember(Order = 2)] public string From { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string To { get; set; } = string.Empty;
    }

    /// <summary>
    /// The whole input of one setup: defaults, rows, remaps and placement rules. It is also the portable "ProjectSetup"
    /// profile (JSON, versioned): resources are stored by name (and title blocks as "Family : Type"), never by ElementId,
    /// and are resolved and remapped in the receiving project. Which elements a run created is tracked in the document
    /// itself (Extensible Storage), not in the profile.
    /// </summary>
    [DataContract]
    public sealed class SetupTable : IToolProfile
    {
        public const string ProfileKind = "ProjectSetup";
        public const int CurrentFormat = 1;
        /// <summary>Typed in a cell to clear the property (template, scope box) instead of leaving it unchanged.</summary>
        public const string ClearToken = "<clear>";

        [DataMember(Order = 1)] public int Format { get; set; } = CurrentFormat;
        [DataMember(Order = 2)] public string Kind { get; set; } = ProfileKind;
        [DataMember(Order = 3)] public string Name { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string Description { get; set; } = string.Empty;
        [DataMember(Order = 5)] public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
        [DataMember(Order = 6)] public SetupDefaults Defaults { get; set; } = new SetupDefaults();
        [DataMember(Order = 7)] public List<SetupRow> Rows { get; set; } = new List<SetupRow>();
        [DataMember(Order = 8)] public List<ResourceRemap> Remaps { get; set; } = new List<ResourceRemap>();
        [DataMember(Order = 9)] public PlacementRules Placement { get; set; } = new PlacementRules();

        public SetupTable Clone()
        {
            var c = (SetupTable)MemberwiseClone();
            c.Defaults = (Defaults ?? new SetupDefaults()).Clone();
            c.Rows = (Rows ?? new List<SetupRow>()).Select(r => r.Clone()).ToList();
            c.Remaps = (Remaps ?? new List<ResourceRemap>()).Select(r => new ResourceRemap { Kind = r.Kind, From = r.From, To = r.To }).ToList();
            c.Placement = (Placement ?? new PlacementRules()).Clone();
            return c;
        }

        /// <summary>After deserialization: no null collections.</summary>
        public SetupTable Normalized()
        {
            Defaults = Defaults ?? new SetupDefaults();
            Rows = Rows ?? new List<SetupRow>();
            Remaps = Remaps ?? new List<ResourceRemap>();
            Placement = Placement ?? new PlacementRules();
            return this;
        }

        public string Remapped(string kind, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return name;
            var r = Remaps.FirstOrDefault(x => x.Kind == kind && string.Equals(x.From, name.Trim(), StringComparison.OrdinalIgnoreCase));
            return r != null && !string.IsNullOrWhiteSpace(r.To) ? r.To : name;
        }

        public void SetRemap(string kind, string from, string to)
        {
            Remaps.RemoveAll(x => x.Kind == kind && string.Equals(x.From, from, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(to)) Remaps.Add(new ResourceRemap { Kind = kind, From = from, To = to });
        }
    }

    public static class ResourceKinds
    {
        public const string ViewType = "ViewType", Level = "Level", Template = "ViewTemplate", ScopeBox = "ScopeBox", TitleBlock = "TitleBlock", ViewportType = "ViewportType", SourceView = "SourceView";
    }

    public static class CreationModes
    {
        public const string Auto = "Auto", Create = "Create", Reuse = "Reuse", Duplicate = "Duplicate", DuplicateWithDetailing = "DuplicateWithDetailing", DuplicateAsDependent = "DuplicateAsDependent";
        public static readonly string[] All = { Auto, Create, Reuse, Duplicate, DuplicateWithDetailing, DuplicateAsDependent };

        public static string Normalize(string s)
        {
            string t = (s ?? "").Replace(" ", "").Trim();
            return All.FirstOrDefault(a => string.Equals(a, t, StringComparison.OrdinalIgnoreCase));
        }
    }
}
