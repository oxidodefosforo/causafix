using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CausaFix.ViewRange.Model
{
    /// <summary>Resolution of the raw View Range (level references + offsets) into elevations. Pure: tested without Revit.</summary>
    public static class ViewRangeResolver
    {
        /// <summary>
        /// Resolves every plane. Nothing is assumed: a plane without a finite elevation (Unlimited, a missing level,
        /// no level above/below) keeps a condition and a null elevation, never an invented number.
        /// Level Above / Level Below: the nearest level strictly above / below the associated level, by elevation,
        /// among the levels flagged "Building Story" (all levels when none is flagged). This mirrors how Revit lists
        /// "Level Above" in the View Range dialog; it must be confirmed in Revit (docs/VIEW_RANGE_VISUALIZER.md §6).
        /// </summary>
        public static List<PlaneReading> Resolve(IEnumerable<RawPlane> raw, IList<LevelInfo> levels, long associatedLevelId)
        {
            levels = levels ?? new List<LevelInfo>();
            var byId = new Dictionary<long, LevelInfo>();
            foreach (var l in levels) byId[l.Id] = l;
            byId.TryGetValue(associatedLevelId, out LevelInfo associated);

            var list = new List<PlaneReading>();
            foreach (var r in raw.OrderBy(x => x.Plane))
            {
                var p = new PlaneReading { Plane = r.Plane, Kind = r.Kind, OffsetFt = r.OffsetFt };
                LevelInfo level = null;
                if (!string.IsNullOrEmpty(r.Error))
                {
                    p.Condition = "Not readable: " + r.Error;
                }
                else switch (r.Kind)
                {
                    case PlaneReferenceKind.Unlimited:
                        p.Condition = "Unlimited";
                        p.ReferenceNote = "Unlimited";
                        break;
                    case PlaneReferenceKind.Level:
                        if (!byId.TryGetValue(r.LevelId, out level)) p.Condition = "Referenced level not found (id " + r.LevelId + ")";
                        break;
                    case PlaneReferenceKind.AssociatedLevel:
                        p.ReferenceNote = "Associated Level";
                        level = associated;
                        if (level == null) p.Condition = "The plan has no associated level";
                        break;
                    case PlaneReferenceKind.LevelAbove:
                    case PlaneReferenceKind.LevelBelow:
                        bool above = r.Kind == PlaneReferenceKind.LevelAbove;
                        p.ReferenceNote = above ? "Level Above" : "Level Below";
                        if (associated == null) { p.Condition = "The plan has no associated level to find the " + (above ? "level above" : "level below"); break; }
                        level = Adjacent(levels, associated, above);
                        if (level == null) p.Condition = "No " + (above ? "level above" : "level below") + " '" + associated.Name + "'";
                        break;
                    default:
                        p.Condition = "Unknown level reference";
                        break;
                }
                if (level != null && string.IsNullOrEmpty(p.Condition))
                {
                    p.LevelId = level.Id;
                    p.LevelName = level.Name;
                    if (IsFinite(level.ElevationFt) && IsFinite(r.OffsetFt))
                    {
                        p.LevelElevationFt = level.ElevationFt;
                        p.ElevationFt = level.ElevationFt + r.OffsetFt;
                    }
                    else p.Condition = "Not a finite elevation";
                }
                list.Add(p);
            }
            MarkCoincident(list);
            return list;
        }

        public static LevelInfo Adjacent(IList<LevelInfo> levels, LevelInfo from, bool above)
        {
            var pool = levels.Where(l => l.Id != from.Id && IsFinite(l.ElevationFt)).ToList();
            var stories = pool.Where(l => l.IsBuildingStory).ToList();
            if (stories.Count > 0) pool = stories;
            var tol = ViewRangeMath.CoincidenceToleranceFt;
            return above
                ? pool.Where(l => l.ElevationFt > from.ElevationFt + tol).OrderBy(l => l.ElevationFt).ThenBy(l => l.Id).FirstOrDefault()
                : pool.Where(l => l.ElevationFt < from.ElevationFt - tol).OrderByDescending(l => l.ElevationFt).ThenBy(l => l.Id).FirstOrDefault();
        }

        public static void MarkCoincident(IList<PlaneReading> planes)
        {
            foreach (var p in planes) p.CoincidentWith.Clear();
            foreach (var a in planes)
                foreach (var b in planes)
                    if (a != b && a.ElevationFt.HasValue && b.ElevationFt.HasValue && Math.Abs(a.ElevationFt.Value - b.ElevationFt.Value) <= ViewRangeMath.CoincidenceToleranceFt)
                        a.CoincidentWith.Add(b.Plane);
        }

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    public static class ViewRangeMath
    {
        public const double FeetToMm = 304.8;
        /// <summary>Planes closer than this are reported as coincident (0.5 mm).</summary>
        public const double CoincidenceToleranceFt = 0.5 / FeetToMm;
        /// <summary>
        /// Planes closer than this would z-fight on screen, so they are drawn as interleaved bands (each band at its own
        /// real elevation) instead of overlapping surfaces (25 mm).
        /// </summary>
        public const double RenderGroupToleranceFt = 25.0 / FeetToMm;

        public static string Mm(double feet)
        {
            double mm = Math.Round(feet * FeetToMm, 1);
            if (Math.Abs(mm) < 0.05) mm = 0;
            return mm.ToString(Math.Abs(mm - Math.Round(mm)) < 0.05 ? "#,0" : "#,0.0", CultureInfo.InvariantCulture);
        }

        public static string SignedMm(double feet)
        {
            string s = Mm(feet);
            return feet * FeetToMm >= 0.05 ? "+" + s : s;
        }
    }

    /// <summary>A rectangle in a local 2D frame (the plan's crop frame), mapped back to model XY.</summary>
    public sealed class Frame2D
    {
        public double Ox, Oy;          // origin (model)
        public double Xx = 1, Xy;      // unit X axis of the frame (model)
        public double Yx, Yy = 1;      // unit Y axis of the frame (model)

        public static Frame2D World => new Frame2D();

        public XY ToModel(double u, double v) => new XY(Ox + Xx * u + Yx * v, Oy + Xy * u + Yy * v);

        public void ToLocal(double x, double y, out double u, out double v)
        {
            double dx = x - Ox, dy = y - Oy;
            // Axes are orthonormal for a crop box transform; dot products give the local coordinates.
            u = dx * Xx + dy * Xy;
            v = dx * Yx + dy * Yy;
        }

        public bool IsValid()
        {
            double lx = Math.Sqrt(Xx * Xx + Xy * Xy), ly = Math.Sqrt(Yx * Yx + Yy * Yy);
            return ViewRangeResolver.IsFinite(Ox) && ViewRangeResolver.IsFinite(Oy) && Math.Abs(lx - 1) < 1e-6 && Math.Abs(ly - 1) < 1e-6 && Math.Abs(Xx * Yx + Xy * Yy) < 1e-6;
        }
    }

    /// <summary>An axis-aligned box in model XY (feet), e.g. an element's bounding box.</summary>
    public struct Box2D
    {
        public Box2D(double minX, double minY, double maxX, double maxY) { MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY; }
        public double MinX, MinY, MaxX, MaxY;
    }

    /// <summary>
    /// Horizontal extent of the drawn planes. Computed once when the plan is read (Show / Update or a model change to the
    /// plan), so it stays stable while the user navigates; never infinite.
    /// </summary>
    public static class ViewRangeExtents
    {
        /// <summary>Largest side accepted for any extent (3 km).</summary>
        public const double MaxSideFt = 3000.0 / 0.3048;
        /// <summary>Smallest side accepted (10 cm): anything smaller is treated as invalid.</summary>
        public const double MinSideFt = 0.1 / 0.3048;
        public const double DefaultSideFt = 30.0 / 0.3048;

        /// <summary>The crop rectangle (local min/max of the crop box) mapped to model XY through its frame.</summary>
        public static List<XY> FromCrop(Frame2D frame, double minU, double minV, double maxU, double maxV)
        {
            if (frame == null || !frame.IsValid()) return null;
            if (!new[] { minU, minV, maxU, maxV }.All(ViewRangeResolver.IsFinite)) return null;
            double w = maxU - minU, h = maxV - minV;
            if (w < MinSideFt || h < MinSideFt || w > MaxSideFt || h > MaxSideFt) return null;
            return Rect(frame, minU, minV, maxU, maxV);
        }

        /// <summary>
        /// Model extent when the crop region is off: the union of the element boxes in the plan's frame, ignoring
        /// boxes that are not finite or larger than <see cref="MaxSideFt"/> and trimming the farthest 2 % on each side
        /// (stray elements far away), plus a 5 % margin (at least 1 m). Null when nothing usable remains.
        /// </summary>
        public static List<XY> FromBoxes(Frame2D frame, IEnumerable<Box2D> boxes)
        {
            frame = frame != null && frame.IsValid() ? frame : Frame2D.World;
            var minU = new List<double>(); var minV = new List<double>(); var maxU = new List<double>(); var maxV = new List<double>();
            foreach (var b in boxes ?? Enumerable.Empty<Box2D>())
            {
                if (!new[] { b.MinX, b.MinY, b.MaxX, b.MaxY }.All(ViewRangeResolver.IsFinite)) continue;
                if (b.MaxX < b.MinX || b.MaxY < b.MinY) continue;
                if (b.MaxX - b.MinX > MaxSideFt || b.MaxY - b.MinY > MaxSideFt) continue;
                double u0 = double.MaxValue, v0 = double.MaxValue, u1 = double.MinValue, v1 = double.MinValue;
                foreach (var c in new[] { new XY(b.MinX, b.MinY), new XY(b.MaxX, b.MinY), new XY(b.MaxX, b.MaxY), new XY(b.MinX, b.MaxY) })
                {
                    frame.ToLocal(c.X, c.Y, out double u, out double v);
                    u0 = Math.Min(u0, u); v0 = Math.Min(v0, v); u1 = Math.Max(u1, u); v1 = Math.Max(v1, v);
                }
                minU.Add(u0); minV.Add(v0); maxU.Add(u1); maxV.Add(v1);
            }
            if (minU.Count == 0) return null;
            int trim = minU.Count >= 50 ? (int)Math.Floor(minU.Count * 0.02) : 0;
            double lo(List<double> l) { l.Sort(); return l[trim]; }
            double hi(List<double> l) { l.Sort(); return l[l.Count - 1 - trim]; }
            double a = lo(minU), b2 = lo(minV), c2 = hi(maxU), d = hi(maxV);
            double mu = Math.Max(1 / 0.3048, (c2 - a) * 0.05), mv = Math.Max(1 / 0.3048, (d - b2) * 0.05);
            a -= mu; c2 += mu; b2 -= mv; d += mv;
            if (c2 - a > MaxSideFt || d - b2 > MaxSideFt) return null;
            return Rect(frame, a, b2, c2, d);
        }

        public static List<XY> Default(Frame2D frame, double centerX, double centerY)
        {
            double h = DefaultSideFt / 2;
            frame = frame != null && frame.IsValid() ? frame : Frame2D.World;
            frame.ToLocal(centerX, centerY, out double u, out double v);
            return Rect(frame, u - h, v - h, u + h, v + h);
        }

        private static List<XY> Rect(Frame2D f, double minU, double minV, double maxU, double maxV)
        {
            // Counter-clockwise in the frame (frames from Revit views are right-handed).
            return new List<XY> { f.ToModel(minU, minV), f.ToModel(maxU, minV), f.ToModel(maxU, maxV), f.ToModel(minU, maxV) };
        }
    }
}
