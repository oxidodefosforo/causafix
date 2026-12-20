using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Routing;

namespace CausaFix.Conduits.Model
{
    /// <summary>The open end of a host-model conduit as read from Revit (all lengths in feet).</summary>
    public sealed class ConduitEnd
    {
        public long ElementId { get; set; }
        /// <summary>Which end of the conduit (0 = location curve start, 1 = end).</summary>
        public int EndIndex { get; set; }
        /// <summary>Connector origin at this end.</summary>
        public Vec3 Origin { get; set; }
        /// <summary>Unit vector pointing out of the conduit at this end (the direction a continuation would go).</summary>
        public Vec3 Direction { get; set; }
        /// <summary>The other end of the same conduit (limits how far this end can be trimmed).</summary>
        public Vec3 FarEnd { get; set; }
        public double Diameter { get; set; }
        public double OuterDiameter { get; set; }
        public long TypeId { get; set; }
        public string TypeName { get; set; } = string.Empty;
        /// <summary>The type places elbow fittings (ConduitType.IsWithFitting).</summary>
        public bool TypeWithFittings { get; set; } = true;
        /// <summary>The type has an elbow family assigned (meaningful for types with fittings).</summary>
        public bool HasElbow { get; set; } = true;
        public long LevelId { get; set; } = -1;
        /// <summary>Both ends of this conduit are open: the chosen end may be flipped by the user.</summary>
        public bool BothEndsOpen { get; set; }
        /// <summary>Why this end cannot be modified (pinned, in a group, owned by another user …); "" when editable.</summary>
        public string Blocker { get; set; } = string.Empty;

        public double Length => Origin.DistanceTo(FarEnd);
        public double OuterRadius => (OuterDiameter > 0 ? OuterDiameter : Diameter) / 2;

        public override string ToString() => ElementId + (EndIndex == 0 ? " (start)" : " (end)");
    }

    public enum RouteMode
    {
        /// <summary>Two bends joining parallel runs at different positions (vertical, horizontal or rolling).</summary>
        Offset = 0,
        /// <summary>A 90° bend plus a kick, joining perpendicular runs (coplanar case: a single 90°).</summary>
        Kick90,
        /// <summary>Three bends (center + two halves) around an obstruction on an aligned run.</summary>
        Saddle3,
        /// <summary>Four bends with a raised middle section for wider obstructions.</summary>
        Saddle4,
        /// <summary>No bend: the ends are on one line, facing each other.</summary>
        Straight,
        /// <summary>A single 90° elbow: perpendicular runs that meet (coplanar).</summary>
        Elbow90,
        /// <summary>Two bends joining parallel runs offset both vertically and horizontally.</summary>
        RollingOffset
    }

    public enum KickSide
    {
        /// <summary>The 90° bend is next to the target; the kick leaves the source.</summary>
        NinetyAtTarget = 0,
        /// <summary>The 90° bend is next to the source; the kick reaches the target.</summary>
        NinetyAtSource
    }

    /// <summary>Route settings shared by the batch (lengths in feet, angles in degrees).</summary>
    public sealed class RouteSettings
    {
        public static readonly double[] AnglePresets = { 7.5, 11.25, 15, 22.5, 30, 45, 60, 90 };

        public RouteMode Mode { get; set; } = RouteMode.Offset;
        /// <summary>
        /// Offset: angle of each of the two bends. Kick 90: the kick angle. 3-point saddle: the CENTER bend angle (each
        /// side bend is half of it). 4-point saddle: the angle of each of the four bends.
        /// </summary>
        public double AngleDeg { get; set; } = 45;
        /// <summary>Bend radius as a multiple of the nominal diameter (used for planning and preview).</summary>
        public double BendRadiusFactor { get; set; } = 6;
        /// <summary>Minimum straight conduit between two bends or between a bend and a cut end.</summary>
        public double MinStraight { get; set; } = 50 / 304.8;
        public KickSide KickSide { get; set; } = KickSide.NinetyAtTarget;
        /// <summary>Saddles: centerline rise from the original run axis toward the roll direction.</summary>
        public double SaddleDepth { get; set; } = 300 / 304.8;
        /// <summary>4-point saddle: centerline distance between the intersection points of bends 2 and 3.</summary>
        public double SaddleWidth { get; set; } = 600 / 304.8;
        /// <summary>Saddles: roll around the run axis in degrees. 0 = up (+v), 90 = right (+u), 180 = down, 270 = left.</summary>
        public double RollDeg { get; set; }
        /// <summary>Saddles: distance from the source reference plane to the saddle center along the run.</summary>
        public double SaddleCenter { get; set; } = double.NaN;
        /// <summary>Extra clearance required between routes, outside the conduit/fitting envelope.</summary>
        public double Clearance { get; set; }
        /// <summary>Apply only the valid pairs (otherwise all-or-nothing).</summary>
        public bool ValidPairsOnly { get; set; }
        /// <summary>Offset mode accepts only a purely vertical or purely horizontal offset (combined → Rolling Offset).</summary>
        public bool PlanarOffsetOnly { get; set; }

        public RouteSettings Clone() => (RouteSettings)MemberwiseClone();

        /// <summary>Planned bend radius for a conduit of nominal diameter <paramref name="diameter"/>.</summary>
        public double BendRadius(double diameter) => Math.Max(diameter, 1e-6) * BendRadiusFactor;

        /// <summary>Why the angle cannot be used with this mode ("" when valid).</summary>
        public string AngleProblem()
        {
            double a = AngleDeg;
            if (Mode == RouteMode.Straight || Mode == RouteMode.Elbow90) return "";
            if (double.IsNaN(a) || a <= 0) return "The angle must be greater than 0°.";
            switch (Mode)
            {
                case RouteMode.Offset:
                case RouteMode.RollingOffset: return a >= 90 ? "An offset needs a bend angle below 90° (90° gives no forward run)." : "";
                case RouteMode.Straight:
                case RouteMode.Elbow90: return "";
                case RouteMode.Kick90: return a > 90 ? "The kick angle cannot exceed 90°." : "";
                case RouteMode.Saddle3: return a > 90 ? "The center bend of a 3-point saddle cannot exceed 90° (side bends ≤ 45°)." : "";
                case RouteMode.Saddle4: return a >= 90 ? "A 4-point saddle needs bends below 90°." : "";
            }
            return "";
        }

        public static bool AngleValidFor(RouteMode mode, double deg) => new RouteSettings { Mode = mode, AngleDeg = deg }.AngleProblem().Length == 0;
    }

    public enum PairState
    {
        /// <summary>Proposed by the matcher, not reviewed.</summary>
        Proposed = 0,
        /// <summary>Set by the user (seed or manual): kept when the rest is recalculated.</summary>
        Fixed,
        /// <summary>The matcher could not decide clearly: the user should confirm or change it.</summary>
        Ambiguous
    }

    public enum RouteStatus { NotPlanned = 0, Valid, Blocked }

    /// <summary>One planned connection between a source end and a target end.</summary>
    public sealed class ConduitPair
    {
        public int Number { get; set; }
        public ConduitEnd Source { get; set; }
        public ConduitEnd Target { get; set; }
        public PairState State { get; set; }
        public RouteStatus Status { get; set; }
        public string Message { get; set; } = string.Empty;
        public RoutePath Path { get; set; }
    }

    /// <summary>
    /// Length text: explicit units are always honoured (mm, cm, m, ft, in, feet-inches such as 1'-6 1/2" or 1' 6");
    /// a bare number uses the project's length unit. Values are returned in feet.
    /// </summary>
    public static class LengthText
    {
        public static bool TryParse(string text, ProjectLengthUnit unit, out double feet, out string error)
        {
            feet = double.NaN; error = string.Empty;
            string s = (text ?? string.Empty).Trim().ToLowerInvariant().Replace("′", "'").Replace("″", "\"").Replace(",", ".");
            if (s.Length == 0) { error = "Enter a length."; return false; }
            try
            {
                if (s.Contains("'") || s.EndsWith("\"", StringComparison.Ordinal) || s.EndsWith("in", StringComparison.Ordinal) || s.EndsWith("ft", StringComparison.Ordinal))
                {
                    if (TryFeetInches(s, out feet)) return Finite(ref feet, ref error);
                    error = "Not a valid feet-inches length (examples: 1'-6\", 1' 6 1/2\", 18\").";
                    return false;
                }
                foreach (var (suffix, toFeet) in new[] { ("mm", 1 / 304.8), ("cm", 10 / 304.8), ("m", 1000 / 304.8) })
                {
                    if (s.EndsWith(suffix, StringComparison.Ordinal))
                    {
                        if (!double.TryParse(s.Substring(0, s.Length - suffix.Length).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) { error = "Not a number."; return false; }
                        feet = v * toFeet;
                        return Finite(ref feet, ref error);
                    }
                }
                if (!TryNumber(s, out double n)) { error = "Not a number."; return false; }
                switch (unit)
                {
                    case ProjectLengthUnit.Millimeters: feet = n / 304.8; break;
                    case ProjectLengthUnit.Centimeters: feet = n / 30.48; break;
                    case ProjectLengthUnit.Meters: feet = n / 0.3048; break;
                    case ProjectLengthUnit.Inches: feet = n / 12; break;
                    default: feet = n; break;
                }
                return Finite(ref feet, ref error);
            }
            catch (Exception) { error = "Not a valid length."; return false; }
        }

        private static bool Finite(ref double feet, ref string error)
        {
            if (double.IsNaN(feet) || double.IsInfinity(feet)) { error = "Not a finite length."; return false; }
            return true;
        }

        private static bool TryNumber(string s, out double v)
        {
            s = s.Trim();
            int slash = s.IndexOf('/');
            if (slash > 0)
            {
                // "6 1/2" or "1/2"
                var parts = s.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
                double whole = 0;
                string frac = parts[parts.Length - 1];
                if (parts.Length == 2 && !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out whole)) { v = 0; return false; }
                if (parts.Length > 2) { v = 0; return false; }
                var f = frac.Split('/');
                if (f.Length != 2 || !double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) || !double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double b) || b == 0) { v = 0; return false; }
                v = whole + a / b;
                return true;
            }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private static bool TryFeetInches(string s, out double feet)
        {
            feet = 0;
            s = s.Replace("ft", "'").Replace("in", "\"").Trim();
            double ft = 0, inch = 0;
            int q = s.IndexOf('\'');
            string rest = s;
            if (q >= 0)
            {
                if (!TryNumber(s.Substring(0, q), out ft)) return false;
                rest = s.Substring(q + 1).Trim().TrimStart('-').Trim();
            }
            rest = rest.TrimEnd('"').Trim();
            if (rest.Length > 0 && !TryNumber(rest, out inch)) return false;
            if (q < 0 && !s.Contains("\"")) return false;
            feet = (ft < 0 ? -1 : 1) * (Math.Abs(ft) + inch / 12);
            return true;
        }

        public static string Format(double feet, ProjectLengthUnit unit)
        {
            if (double.IsNaN(feet)) return "—";
            switch (unit)
            {
                case ProjectLengthUnit.Millimeters: return (feet * 304.8).ToString("0.#", CultureInfo.InvariantCulture) + " mm";
                case ProjectLengthUnit.Centimeters: return (feet * 30.48).ToString("0.##", CultureInfo.InvariantCulture) + " cm";
                case ProjectLengthUnit.Meters: return (feet * 0.3048).ToString("0.###", CultureInfo.InvariantCulture) + " m";
                case ProjectLengthUnit.Inches: return (feet * 12).ToString("0.##", CultureInfo.InvariantCulture) + "\"";
                default:
                    {
                        double totalIn = Math.Round(Math.Abs(feet) * 12 * 16) / 16;
                        int f = (int)Math.Floor(totalIn / 12);
                        double i = totalIn - f * 12;
                        return (feet < 0 ? "-" : "") + f + "'-" + i.ToString("0.###", CultureInfo.InvariantCulture) + "\"";
                    }
            }
        }

        /// <summary>Both metric and imperial, so a value is never ambiguous.</summary>
        public static string Both(double feet) => double.IsNaN(feet) ? "—" : Format(feet, ProjectLengthUnit.Millimeters) + " / " + Format(feet, ProjectLengthUnit.FeetInches);
    }

    public enum ProjectLengthUnit { Millimeters = 0, Centimeters, Meters, FeetInches, Feet, Inches }
}
