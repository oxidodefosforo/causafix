using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CausaFix.ViewRange.Model
{
    /// <summary>The four planes of a plan view's primary View Range (Revit's PlanViewPlane, without the underlay).</summary>
    public enum ViewRangePlane { Top = 0, Cut = 1, Bottom = 2, ViewDepth = 3 }

    /// <summary>
    /// What a plane's level reference is, as Revit stores it (PlanViewRange.GetLevelId): a real level, or one of the
    /// special ids PlanViewRange.Current (the view's associated level), LevelAbove, LevelBelow and Unlimited.
    /// </summary>
    public enum PlaneReferenceKind
    {
        /// <summary>The reference could not be read or does not match anything known.</summary>
        Unknown = 0,
        /// <summary>A specific level element.</summary>
        Level,
        /// <summary>PlanViewRange.Current: the view's associated level (shown in Revit as "Associated Level (…)").</summary>
        AssociatedLevel,
        /// <summary>PlanViewRange.LevelAbove.</summary>
        LevelAbove,
        /// <summary>PlanViewRange.LevelBelow.</summary>
        LevelBelow,
        /// <summary>PlanViewRange.Unlimited: no finite elevation.</summary>
        Unlimited
    }

    public static class PlaneNames
    {
        public static readonly ViewRangePlane[] All = { ViewRangePlane.Top, ViewRangePlane.Cut, ViewRangePlane.Bottom, ViewRangePlane.ViewDepth };

        public static string Label(ViewRangePlane p)
        {
            switch (p)
            {
                case ViewRangePlane.Top: return "Top";
                case ViewRangePlane.Cut: return "Cut";
                case ViewRangePlane.Bottom: return "Bottom";
                default: return "View Depth";
            }
        }
    }

    /// <summary>A level of the document (elevation in feet from the project internal origin: Level.ProjectElevation).</summary>
    public sealed class LevelInfo
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public double ElevationFt { get; set; }
        /// <summary>Level's "Building Story" flag (used to resolve Level Above / Level Below; see ViewRangeResolver).</summary>
        public bool IsBuildingStory { get; set; } = true;
    }

    /// <summary>One plane exactly as Revit returned it (no interpretation).</summary>
    public sealed class RawPlane
    {
        public ViewRangePlane Plane { get; set; }
        public PlaneReferenceKind Kind { get; set; }
        /// <summary>Level element id when <see cref="Kind"/> is Level (otherwise ignored).</summary>
        public long LevelId { get; set; } = -1;
        /// <summary>Offset in feet (PlanViewRange.GetOffset). Not meaningful for Unlimited.</summary>
        public double OffsetFt { get; set; }
        /// <summary>Reading error for this plane ("" when read).</summary>
        public string Error { get; set; } = string.Empty;
    }

    /// <summary>One plane resolved to an elevation (or to an explained condition when it has none).</summary>
    public sealed class PlaneReading
    {
        public ViewRangePlane Plane { get; set; }
        public PlaneReferenceKind Kind { get; set; }
        public long LevelId { get; set; } = -1;
        /// <summary>Level name as shown in the table ("" when there is none).</summary>
        public string LevelName { get; set; } = string.Empty;
        /// <summary>How the reference was resolved ("Associated Level", "Level Above", …; "" for a plain level).</summary>
        public string ReferenceNote { get; set; } = string.Empty;
        public double OffsetFt { get; set; }
        public double? LevelElevationFt { get; set; }
        /// <summary>Absolute elevation from the project internal origin in feet; null when it has no finite value.</summary>
        public double? ElevationFt { get; set; }
        /// <summary>Why there is no elevation ("Unlimited", "No level above …"); "" when resolved.</summary>
        public string Condition { get; set; } = string.Empty;
        /// <summary>Other planes at the same elevation (within <see cref="ViewRangeMath.CoincidenceToleranceFt"/>).</summary>
        public List<ViewRangePlane> CoincidentWith { get; } = new List<ViewRangePlane>();

        public bool IsResolved => ElevationFt.HasValue;
    }

    /// <summary>A point in model coordinates (feet).</summary>
    public struct XY
    {
        public XY(double x, double y) { X = x; Y = y; }
        public double X;
        public double Y;
        public override string ToString() => X.ToString("0.###", CultureInfo.InvariantCulture) + "," + Y.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Everything read from the source plan at one moment. Kept by the session until the next refresh.</summary>
    public sealed class PlanReading
    {
        public long PlanId { get; set; }
        public string PlanName { get; set; } = string.Empty;
        public string PlanTypeLabel { get; set; } = string.Empty;
        public string AssociatedLevelName { get; set; } = string.Empty;
        public List<PlaneReading> Planes { get; } = new List<PlaneReading>();
        /// <summary>Plan Regions owned by the plan: they have their own View Range, which is not shown.</summary>
        public int PlanRegionCount { get; set; }
        /// <summary>Horizontal extent: a convex quadrilateral in model XY (feet), counter-clockwise.</summary>
        public List<XY> Extent { get; } = new List<XY>();
        public string ExtentSource { get; set; } = string.Empty;
        /// <summary>Remarks about the reading (non-rectangular crop, unresolved planes …).</summary>
        public List<string> Notes { get; } = new List<string>();
        public DateTime ReadUtc { get; set; }

        public PlaneReading Get(ViewRangePlane p) => Planes.FirstOrDefault(x => x.Plane == p);
    }

    /// <summary>Colour, visibility per plane and the common transparency. Kept per document for the Revit session.</summary>
    public sealed class DisplaySettings
    {
        public const int DefaultTransparency = 55;
        public const int MaxTransparency = 90;

        public static string DefaultColor(ViewRangePlane p)
        {
            switch (p)
            {
                case ViewRangePlane.Top: return "#00E640";       // bright green
                case ViewRangePlane.Cut: return "#FF1A1A";       // vivid red
                case ViewRangePlane.Bottom: return "#0A6CFF";    // electric blue
                default: return "#FF8C00";                       // bright orange
            }
        }

        public string[] Colors { get; } = PlaneNames.All.Select(DefaultColor).ToArray();
        public bool[] Visible { get; } = { true, true, true, true };
        /// <summary>Face transparency in percent (0 = opaque … <see cref="MaxTransparency"/>). Edges are always opaque.</summary>
        public int Transparency { get; set; } = DefaultTransparency;

        public string ColorOf(ViewRangePlane p) => Colors[(int)p];
        public bool IsVisible(ViewRangePlane p) => Visible[(int)p];

        public DisplaySettings Clone()
        {
            var c = new DisplaySettings { Transparency = Transparency };
            Array.Copy(Colors, c.Colors, 4);
            Array.Copy(Visible, c.Visible, 4);
            return c;
        }

        public bool SameAs(DisplaySettings o) => o != null && o.Transparency == Transparency && Colors.SequenceEqual(o.Colors, StringComparer.OrdinalIgnoreCase) && Visible.SequenceEqual(o.Visible);

        /// <summary>Clamps values and replaces invalid colours with the defaults.</summary>
        public void Normalize()
        {
            Transparency = Math.Max(0, Math.Min(MaxTransparency, Transparency));
            for (int i = 0; i < 4; i++)
                if (!ColorHex.TryParse(Colors[i], out _, out _, out _)) Colors[i] = DefaultColor((ViewRangePlane)i);
                else Colors[i] = ColorHex.Normalize(Colors[i]);
        }
    }

    public static class ColorHex
    {
        public static bool TryParse(string hex, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string s = hex.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 3) s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            if (s.Length != 6) return false;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            r = (byte)((v >> 16) & 0xFF); g = (byte)((v >> 8) & 0xFF); b = (byte)(v & 0xFF);
            return true;
        }

        public static string Format(byte r, byte g, byte b) => "#" + r.ToString("X2") + g.ToString("X2") + b.ToString("X2");

        public static string Normalize(string hex) => TryParse(hex, out byte r, out byte g, out byte b) ? Format(r, g, b) : hex;
    }
}
