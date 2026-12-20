using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using CausaFix.Core.Profiles;

namespace CausaFix.RoomZone.Model
{
    public enum SpatialKind { Room = 0, Space }

    /// <summary>Which spatial elements are searched.</summary>
    public enum SpatialSource { Rooms = 0, Spaces, RoomsThenSpaces, SpacesThenRooms }

    public enum TargetScope { Selection = 0, ActiveView, Project }

    public enum WritePolicy { FillEmptyOnly = 0, Overwrite }

    /// <summary>What happens to the destination of an element that is in no room/space.</summary>
    public enum UnmatchedPolicy { Keep = 0, Clear, Fallback }

    /// <summary>Where a mapped value comes from.</summary>
    public enum SourceKind { RoomOrSpaceParameter = 0, MepZone }

    /// <summary>Source parameter names that are read from properties rather than by name.</summary>
    public static class SourceNames
    {
        public const string Number = "Number";
        public const string Name = "Name";
        public const string ZoneName = "Zone (MEP Zone)";
        public const string Level = "Level";
        public const string LinkName = "Source Model";
    }

    /// <summary>One row of the mapping table.</summary>
    [DataContract]
    public sealed class MappingRule
    {
        [DataMember(Order = 1)] public bool Enabled { get; set; } = true;
        [DataMember(Order = 2)] public SourceKind Kind { get; set; }
        /// <summary>Room/Space parameter name (or one of <see cref="SourceNames"/>).</summary>
        [DataMember(Order = 3)] public string Source { get; set; } = SourceNames.Number;
        /// <summary>Category keys (BuiltInCategory names such as OST_LightingFixtures).</summary>
        [DataMember(Order = 4)] public List<string> Categories { get; set; } = new List<string>();
        [DataMember(Order = 5)] public string Destination { get; set; } = string.Empty;
        /// <summary>Shared parameter GUID of the destination, when known: portable and independent of the name.</summary>
        [DataMember(Order = 6)] public string DestinationGuid { get; set; } = string.Empty;
        [DataMember(Order = 7)] public WritePolicy Policy { get; set; }
        public MappingRule Clone() { var c = (MappingRule)MemberwiseClone(); c.Categories = new List<string>(Categories ?? new List<string>()); return c; }
        public string SourceLabel => Kind == SourceKind.MepZone ? SourceNames.ZoneName : Source;
    }

    [DataContract]
    public sealed class MatchSettings
    {
        [DataMember(Order = 1)] public SpatialSource Source { get; set; } = SpatialSource.Rooms;
        [DataMember(Order = 2)] public bool SearchHost { get; set; } = true;
        /// <summary>Linked models searched, by link file/type name (every instance of a selected link is used, each with its own transform).</summary>
        [DataMember(Order = 3)] public List<string> Links { get; set; } = new List<string>();
        [DataMember(Order = 4)] public TargetScope Scope { get; set; } = TargetScope.ActiveView;
        /// <summary>Phase name; blank = the last phase (each link: the phase with the same name, or its last phase).</summary>
        [DataMember(Order = 5)] public string Phase { get; set; } = string.Empty;
        /// <summary>Horizontal search radius around the element's point when it is in no room (mm).</summary>
        [DataMember(Order = 6)] public double ToleranceMm { get; set; } = 300;
        /// <summary>Vertical probe offset (mm): elements above the room's upper limit or below its floor are found by probing this far down/up.</summary>
        [DataMember(Order = 7)] public double VerticalOffsetMm { get; set; } = 1500;
        /// <summary>Only rooms/spaces on the element's level (by level name).</summary>
        [DataMember(Order = 8)] public bool SameLevelOnly { get; set; }
        [DataMember(Order = 9)] public UnmatchedPolicy Unmatched { get; set; } = UnmatchedPolicy.Keep;
        [DataMember(Order = 10)] public string FallbackValue { get; set; } = string.Empty;
        public MatchSettings Clone() { var c = (MatchSettings)MemberwiseClone(); c.Links = new List<string>(Links ?? new List<string>()); return c; }
    }

    public enum TagOrientationKind { Horizontal = 0, Vertical }

    [DataContract]
    public sealed class TagCategorySetting
    {
        [DataMember(Order = 1)] public string Category { get; set; } = string.Empty;
        /// <summary>"Family : Type" of the tag; blank = do not tag this category.</summary>
        [DataMember(Order = 2)] public string TagType { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class TagSettings
    {
        [DataMember(Order = 1)] public List<TagCategorySetting> Categories { get; set; } = new List<TagCategorySetting>();
        [DataMember(Order = 2)] public bool Leader { get; set; }
        [DataMember(Order = 3)] public TagOrientationKind Orientation { get; set; }
        /// <summary>Tag head offset from the element, in paper mm (scaled by the view scale).</summary>
        [DataMember(Order = 4)] public double OffsetXmm { get; set; }
        [DataMember(Order = 5)] public double OffsetYmm { get; set; } = 4;
        /// <summary>Skip elements that already have a tag of the same type in the view.</summary>
        [DataMember(Order = 6)] public bool SkipTagged { get; set; } = true;
        /// <summary>Only elements whose destination parameter has a value (written by Apply).</summary>
        [DataMember(Order = 7)] public bool OnlyWithValue { get; set; } = true;
        public TagSettings Clone()
        {
            var c = (TagSettings)MemberwiseClone();
            c.Categories = (Categories ?? new List<TagCategorySetting>()).Select(x => new TagCategorySetting { Category = x.Category, TagType = x.TagType }).ToList();
            return c;
        }
    }

    [DataContract]
    public sealed class ScheduleSettings
    {
        [DataMember(Order = 1)] public string Name { get; set; } = "Equipment by Room";
        /// <summary>One category = a regular schedule; several = a multi-category schedule.</summary>
        [DataMember(Order = 2)] public List<string> Categories { get; set; } = new List<string>();
        /// <summary>Field names in order (parameter names; "Count" for the count field).</summary>
        [DataMember(Order = 3)] public List<string> Fields { get; set; } = new List<string>();
        /// <summary>Fields grouped/sorted by, in order (with headers).</summary>
        [DataMember(Order = 4)] public List<string> GroupBy { get; set; } = new List<string>();
        [DataMember(Order = 5)] public bool Itemize { get; set; }
        [DataMember(Order = 6)] public bool GrandTotals { get; set; } = true;
        /// <summary>Update the schedule with this name when it exists (otherwise a name clash is an error).</summary>
        [DataMember(Order = 7)] public bool UpdateExisting { get; set; } = true;
        public ScheduleSettings Clone()
        {
            var c = (ScheduleSettings)MemberwiseClone();
            c.Categories = new List<string>(Categories ?? new List<string>()); c.Fields = new List<string>(Fields ?? new List<string>()); c.GroupBy = new List<string>(GroupBy ?? new List<string>());
            return c;
        }
        public const string CountField = "Count";
    }

    /// <summary>The "RoomZoneData" profile: settings, mappings, tags and schedule. Portable: categories by key, parameters by name and GUID.</summary>
    [DataContract]
    public sealed class RoomZoneProfile : IToolProfile
    {
        public const string ProfileKind = "RoomZoneData";
        public const int CurrentFormat = 1;
        [DataMember(Order = 1)] public int Format { get; set; } = CurrentFormat;
        [DataMember(Order = 2)] public string Kind { get; set; } = ProfileKind;
        [DataMember(Order = 3)] public string Name { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string Description { get; set; } = string.Empty;
        [DataMember(Order = 5)] public DateTime ModifiedUtc { get; set; }
        [DataMember(Order = 6)] public MatchSettings Settings { get; set; } = new MatchSettings();
        [DataMember(Order = 7)] public List<MappingRule> Mappings { get; set; } = new List<MappingRule>();
        [DataMember(Order = 8)] public TagSettings Tags { get; set; } = new TagSettings();
        [DataMember(Order = 9)] public ScheduleSettings Schedule { get; set; } = new ScheduleSettings();

        public RoomZoneProfile Clone() => new RoomZoneProfile
        {
            Format = Format, Kind = Kind, Name = Name, Description = Description, ModifiedUtc = ModifiedUtc,
            Settings = (Settings ?? new MatchSettings()).Clone(), Mappings = (Mappings ?? new List<MappingRule>()).Select(m => m.Clone()).ToList(),
            Tags = (Tags ?? new TagSettings()).Clone(), Schedule = (Schedule ?? new ScheduleSettings()).Clone()
        };

        public RoomZoneProfile Normalized()
        {
            var p = Clone();
            p.Settings = p.Settings ?? new MatchSettings();
            p.Mappings = p.Mappings ?? new List<MappingRule>();
            foreach (var m in p.Mappings) { m.Categories = m.Categories ?? new List<string>(); m.Source = m.Source ?? ""; m.Destination = m.Destination ?? ""; m.DestinationGuid = m.DestinationGuid ?? ""; }
            return p;
        }
    }

    // ---------------------------------------------------------------------- data read from Revit (DTOs)

    public sealed class CategoryInfo
    {
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int ElementCount { get; set; }
        public override string ToString() => Name;
    }

    public sealed class TargetParameterInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Guid { get; set; } = string.Empty;
        public bool IsShared => Guid.Length > 0;
        public bool IsText { get; set; } = true;
        /// <summary>Categories (keys) whose elements have this instance parameter.</summary>
        public List<string> Categories { get; set; } = new List<string>();
        public override string ToString() => Name + (IsShared ? "  (shared)" : "");
    }

    public sealed class LinkInfo
    {
        public string Name { get; set; } = string.Empty;
        public int Instances { get; set; }
        public bool Loaded { get; set; }
        /// <summary>A transform per instance, described ("moved 3.2 m, rotated 15°").</summary>
        public List<string> InstanceNotes { get; set; } = new List<string>();
    }

    public sealed class TagTypeInfo
    {
        public string Name { get; set; } = string.Empty;   // "Family : Type"
        public string CategoryName { get; set; } = string.Empty;
        public bool MultiCategory { get; set; }
        public override string ToString() => Name;
    }

    /// <summary>Everything the window needs to offer choices.</summary>
    public sealed class RoomZoneContext
    {
        public string DocumentTitle { get; set; } = string.Empty;
        public List<CategoryInfo> Categories { get; set; } = new List<CategoryInfo>();
        public List<TargetParameterInfo> TargetParameters { get; set; } = new List<TargetParameterInfo>();
        /// <summary>Parameter names found on rooms and spaces (host and links).</summary>
        public List<string> RoomParameters { get; set; } = new List<string>();
        public List<string> SpaceParameters { get; set; } = new List<string>();
        public List<LinkInfo> Links { get; set; } = new List<LinkInfo>();
        public List<string> Phases { get; set; } = new List<string>();
        public int SelectedCount { get; set; }
        public string ActiveViewName { get; set; } = string.Empty;
        public bool ActiveViewCanTag { get; set; }
        public List<TagTypeInfo> TagTypes { get; set; } = new List<TagTypeInfo>();
        public List<string> Schedules { get; set; } = new List<string>();
        public int ZoneCount { get; set; }
    }

    /// <summary>A room or space found for an element (in the host or a link instance).</summary>
    public sealed class SpatialHit
    {
        public string Uid { get; set; } = string.Empty;
        public SpatialKind Kind { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Level { get; set; } = string.Empty;
        public string Zone { get; set; } = string.Empty;
        /// <summary>"" = host model; otherwise the link name and instance.</summary>
        public string Source { get; set; } = string.Empty;
        /// <summary>How it was found: "inside", "below", "above", "within 300 mm".</summary>
        public string How { get; set; } = string.Empty;
        public Dictionary<string, string> Values { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Label => (Number + " " + Name).Trim() + (Source.Length > 0 ? " [" + Source + "]" : "");
        public string Key => Source + "|" + Uid;

        public string Get(MappingRule m)
        {
            if (m.Kind == SourceKind.MepZone) return Zone;
            switch (m.Source)
            {
                case SourceNames.Number: return Number;
                case SourceNames.Name: return Name;
                case SourceNames.Level: return Level;
                case SourceNames.ZoneName: return Zone;
                case SourceNames.LinkName: return Source.Length == 0 ? "Host" : Source;
            }
            return Values.TryGetValue(m.Source, out string v) ? v ?? "" : null;
        }
    }

    public sealed class TargetElement
    {
        public string Uid { get; set; } = string.Empty;
        public long Id { get; set; }
        public string Category { get; set; } = string.Empty;   // key
        public string CategoryName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty; // Family : Type
        public string Level { get; set; } = string.Empty;
        /// <summary>Current destination values by parameter name (null = the element has no such parameter).</summary>
        public Dictionary<string, string> Current { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Destination parameters that exist but cannot be written (read-only, wrong type, owned by another user …) with the reason.</summary>
        public Dictionary<string, string> Locked { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Rooms/spaces found for the element (0 = unmatched, more than 1 = ambiguous).</summary>
        public List<SpatialHit> Hits { get; set; } = new List<SpatialHit>();
        public string Note { get; set; } = string.Empty;
    }

    public sealed class CollectResult
    {
        public List<TargetElement> Targets { get; set; } = new List<TargetElement>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public sealed class ParameterWrite
    {
        public string Uid { get; set; } = string.Empty;
        public string Parameter { get; set; } = string.Empty;
        public string Guid { get; set; } = string.Empty;
        /// <summary>null clears the value.</summary>
        public string Value { get; set; }
        /// <summary>The value read when the preview was built: the write is skipped when it changed since.</summary>
        public string Expected { get; set; }
    }

    public sealed class WriteResult
    {
        public int Written { get; set; }
        public int Skipped { get; set; }
        public List<string> Messages { get; set; } = new List<string>();
    }

    public sealed class SharedParameterRequest
    {
        public string Name { get; set; } = string.Empty;
        public string GroupName { get; set; } = "CausaFixIt";
        public List<string> Categories { get; set; } = new List<string>();
        /// <summary>Properties-palette group: "Identity Data", "Data", "Text", "General".</summary>
        public string PropertiesGroup { get; set; } = "Identity Data";
    }

    public sealed class SharedParameterResult
    {
        public bool Ok { get; set; }
        public string Guid { get; set; } = string.Empty;
        public string File { get; set; } = string.Empty;
        public List<string> Messages { get; set; } = new List<string>();
    }

    public sealed class TagRequest
    {
        public TagSettings Settings { get; set; } = new TagSettings();
        /// <summary>Element unique ids to tag, by category key (already filtered by the plan).</summary>
        public Dictionary<string, List<string>> Elements { get; set; } = new Dictionary<string, List<string>>();
        /// <summary>The destination parameter the tags are expected to show (for the empty-text check).</summary>
        public List<string> Parameters { get; set; } = new List<string>();
    }

    public sealed class TagResult
    {
        public int Created { get; set; }
        public int SkippedTagged { get; set; }
        public int Failed { get; set; }
        public int EmptyText { get; set; }
        public List<string> Messages { get; set; } = new List<string>();
    }

    public sealed class ScheduleResult
    {
        public bool Ok { get; set; }
        public bool Created { get; set; }
        public string Uid { get; set; } = string.Empty;
        public List<string> Messages { get; set; } = new List<string>();
    }
}
