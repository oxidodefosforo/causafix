using System;
using System.Collections.Generic;
using System.Linq;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Model;

namespace CausaFix.Conduits.Matching
{
    /// <summary>One end in its cluster's cross-section: 2D position and grid (column/row) indices.</summary>
    public sealed class ProfilePoint
    {
        public ConduitEnd End { get; set; }
        /// <summary>Position in the cross-section plane (feet): U to the right, V up, looking along the travel direction.</summary>
        public double U { get; set; }
        public double V { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
    }

    /// <summary>
    /// The cross-section of a cluster of conduit ends (a rack, bank or row of stubs), in its own local frame:
    /// Forward = the direction conduits travel (out of the source ends; into the target ends), V = "up" in the
    /// cross-section (vertical projected, or plan Y for vertical runs), U = Forward × V… so U is "right" when looking
    /// along Forward. Rows and columns are found along the cross-section's principal directions, so a tilted or rotated
    /// rack is recognised. Pairing never relies on global X/Y order, selection order or element ids.
    /// </summary>
    public sealed class ClusterProfile
    {
        public Vec3 Forward { get; private set; }
        public Vec3 Up { get; private set; }
        public Vec3 Right { get; private set; }
        public Vec3 Centroid { get; private set; }
        /// <summary>Rotation of the grid axes in the cross-section (radians from Right).</summary>
        public double GridAngle { get; private set; }
        public List<ProfilePoint> Points { get; } = new List<ProfilePoint>();
        public int Columns { get; private set; }
        public int Rows { get; private set; }
        /// <summary>Largest angle between an end's travel direction and the cluster's (degrees).</summary>
        public double SpreadDeg { get; private set; }
        public List<string> Notes { get; } = new List<string>();

        /// <param name="isTarget">Target ends point back toward the source: their travel direction is the opposite of the connector's.</param>
        public static ClusterProfile Build(IList<ConduitEnd> ends, bool isTarget)
        {
            var p = new ClusterProfile();
            if (ends == null || ends.Count == 0) return p;
            Vec3 Travel(ConduitEnd e) => isTarget ? -e.Direction : e.Direction;
            var sum = Vec3.Zero;
            foreach (var e in ends) sum += Travel(e);
            p.Forward = sum.Length > 1e-9 ? sum.Normalized() : Travel(ends[0]).Normalized();
            p.SpreadDeg = ends.Max(e => Vec3.Angle(Travel(e), p.Forward)) * 180 / Math.PI;
            if (p.SpreadDeg > 10) p.Notes.Add("The ends are not parallel (up to " + Math.Round(p.SpreadDeg) + "° apart): the profile is approximate.");
            p.Up = Math.Abs(p.Forward.Dot(Vec3.UnitZ)) < 0.95 ? Vec3.UnitZ.Reject(p.Forward).Normalized() : Vec3.UnitY.Reject(p.Forward).Normalized();
            p.Right = p.Forward.Cross(p.Up).Normalized();
            var c = Vec3.Zero;
            foreach (var e in ends) c += e.Origin;
            p.Centroid = c / ends.Count;

            var raw = ends.Select(e => { var d = e.Origin - p.Centroid; return new { e, u = d.Dot(p.Right), v = d.Dot(p.Up) }; }).ToList();
            double tol = Math.Max(10 / 304.8, 0.45 * ends.Min(e => Math.Max(e.OuterDiameter, e.Diameter)));

            // Grid axes: the cross-section frame itself, or the principal direction of the points (tilted racks).
            var candidates = new List<double> { 0 };
            if (raw.Count >= 3)
            {
                double mu = raw.Average(r => r.u), mv = raw.Average(r => r.v);
                double suu = raw.Sum(r => (r.u - mu) * (r.u - mu)), svv = raw.Sum(r => (r.v - mv) * (r.v - mv)), suv = raw.Sum(r => (r.u - mu) * (r.v - mv));
                double ang = 0.5 * Math.Atan2(2 * suv, suu - svv);
                if (Math.Abs(ang) > 1e-3) candidates.Add(ang);
            }
            int best = int.MaxValue;
            foreach (double ang in candidates)
            {
                double cs = Math.Cos(ang), sn = Math.Sin(ang);
                var rot = raw.Select(r => (r.e, gu: r.u * cs + r.v * sn, gv: -r.u * sn + r.v * cs)).ToList();
                var cols = Cluster(rot.Select(x => x.gu).ToList(), tol);
                var rows = Cluster(rot.Select(x => x.gv).ToList(), tol);
                int score = cols.Count * rows.Count;   // a regular grid has the fewest cells
                if (score >= best) continue;
                best = score;
                p.GridAngle = ang;
                p.Columns = cols.Count; p.Rows = rows.Count;
                p.Points.Clear();
                for (int i = 0; i < rot.Count; i++)
                    p.Points.Add(new ProfilePoint { End = rot[i].e, U = raw[i].u, V = raw[i].v, Column = Index(cols, rot[i].gu, tol), Row = Index(rows, rot[i].gv, tol) });
            }
            if (Math.Abs(p.GridAngle) > 1e-3) p.Notes.Add("The rack is tilted " + Math.Round(p.GridAngle * 180 / Math.PI, 1) + "° in its cross-section: rows/columns follow it.");
            var dup = p.Points.GroupBy(x => (x.Column, x.Row)).Where(g => g.Count() > 1).ToList();
            if (dup.Count > 0) p.Notes.Add(dup.Count + " grid position(s) hold more than one end (irregular layout): pairing there may be ambiguous.");
            return p;
        }

        /// <summary>Sorted centers of 1D clusters (values closer than <paramref name="tol"/> to the previous belong together).</summary>
        private static List<double> Cluster(List<double> values, double tol)
        {
            var sorted = values.OrderBy(v => v).ToList();
            var centers = new List<double>();
            var current = new List<double>();
            foreach (var v in sorted)
            {
                if (current.Count > 0 && v - current[current.Count - 1] > tol) { centers.Add(current.Average()); current.Clear(); }
                current.Add(v);
            }
            if (current.Count > 0) centers.Add(current.Average());
            return centers;
        }

        private static int Index(List<double> centers, double v, double tol)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < centers.Count; i++) { double d = Math.Abs(centers[i] - v); if (d < bd) { bd = d; best = i; } }
            return best;
        }

        public ProfilePoint Of(ConduitEnd e) => Points.FirstOrDefault(p => ReferenceEquals(p.End, e));
    }
}
