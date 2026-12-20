using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Model;

namespace CausaFix.Conduits.Routing
{
    /// <summary>
    /// A planned route as a polyline of intersection points (PIs): the source end S, the bend PIs and the target end E.
    /// In Revit the source conduit's open end moves to the first PI, the target's to the last PI, new conduits join
    /// consecutive PIs and an elbow is placed at every PI. A route without PIs is a straight join.
    /// </summary>
    public sealed class RoutePath
    {
        public Vec3 Start { get; set; }
        public Vec3 End { get; set; }
        public List<Vec3> Pis { get; } = new List<Vec3>();
        /// <summary>Deflection of each bend in degrees (0 = straight).</summary>
        public List<double> BendDeg { get; } = new List<double>();
        /// <summary>Planned bend radius (centerline).</summary>
        public double Radius { get; set; }
        public double OuterRadius { get; set; }
        /// <summary>Sampled centerline including the bend arcs (for preview and clearance checks).</summary>
        public List<Vec3> Centerline { get; } = new List<Vec3>();
        public string Summary { get; set; } = string.Empty;

        public bool IsStraight => Pis.Count == 0;
        public double Tangent(int i) => Radius * Math.Tan(BendDeg[i] * Math.PI / 360);

        /// <summary>All points in order: S, PIs…, E.</summary>
        public List<Vec3> Polyline() { var l = new List<Vec3> { Start }; l.AddRange(Pis); l.Add(End); return l; }

        /// <summary>New conduits between consecutive PIs (the first and last legs are the existing conduits).</summary>
        public IEnumerable<(Vec3 a, Vec3 b)> NewSegments()
        {
            if (Pis.Count == 0) { if (Start.DistanceTo(End) > 1e-6) yield return (Start, End); yield break; }
            for (int i = 0; i + 1 < Pis.Count; i++) yield return (Pis[i], Pis[i + 1]);
        }
    }

    /// <summary>Plans routes for every pair with the batch settings and checks them. Pure geometry: no Revit.</summary>
    public static class RoutePlanner
    {
        public const double ParallelToleranceDeg = 3;
        public const double AlignTolerance = 2 / 304.8;
        private const double Deg = Math.PI / 180;

        /// <summary>
        /// Plans all pairs. <paramref name="forward"/> and <paramref name="reference"/> come from the source profile: bends
        /// of every lane are placed on common planes perpendicular to <paramref name="forward"/> so the rack keeps its
        /// spacing and order through the bends. Each pair gets Status, Message and Path. Mapping is never changed here.
        /// </summary>
        public static void PlanAll(IList<ConduitPair> pairs, RouteSettings s, Vec3 forward, Vec3 reference)
        {
            string angleProblem = s.AngleProblem();
            foreach (var p in pairs)
            {
                p.Path = null; p.Status = RouteStatus.NotPlanned; p.Message = string.Empty;
                string pre = PairProblem(p);
                if (pre.Length > 0) { Block(p, pre); continue; }
                if (angleProblem.Length > 0) { Block(p, angleProblem); continue; }
                try
                {
                    string err;
                    p.Path = PlanOne(p, s, forward, reference, pairs, out err);
                    if (p.Path == null) { Block(p, err); continue; }
                    err = Validate(p.Path, p.Source, p.Target, s);
                    if (err.Length > 0) { Block(p, err); continue; }
                    p.Status = RouteStatus.Valid;
                    p.Message = p.Path.Summary;
                }
                catch (Exception ex) { Block(p, "Could not plan: " + ex.Message); }
            }
            CheckClearances(pairs, s);
        }

        private static void Block(ConduitPair p, string msg) { p.Status = RouteStatus.Blocked; p.Message = msg; }

        /// <summary>Problems of the pair itself, independent of the route.</summary>
        public static string PairProblem(ConduitPair p)
        {
            if (p.Source == null || p.Target == null) return "Unmatched.";
            if (p.Source.ElementId == p.Target.ElementId) return "Source and target are the same conduit.";
            if (p.Source.Blocker.Length > 0) return "Source " + p.Source.ElementId + ": " + p.Source.Blocker;
            if (p.Target.Blocker.Length > 0) return "Target " + p.Target.ElementId + ": " + p.Target.Blocker;
            if (Math.Abs(p.Source.Diameter - p.Target.Diameter) > 1e-6)
                return "Different diameters (" + Mm(p.Source.Diameter) + " → " + Mm(p.Target.Diameter) + "): a transition would be needed, and CausaFixIt does not place transitions.";
            if (p.Source.TypeWithFittings && !p.Source.HasElbow) return "Conduit type '" + p.Source.TypeName + "' has no elbow family assigned.";
            return string.Empty;
        }

        public static RoutePath PlanOne(ConduitPair p, RouteSettings s, Vec3 forward, Vec3 reference, IList<ConduitPair> batch, out string error)
        {
            error = string.Empty;
            var S = p.Source; var T = p.Target;
            Vec3 a = S.Direction.Normalized(), b = T.Direction.Normalized();
            double R = s.BendRadius(S.Diameter);
            var path = new RoutePath { Start = S.Origin, End = T.Origin, Radius = R, OuterRadius = S.OuterRadius };
            double theta = s.AngleDeg * Deg;
            switch (s.Mode)
            {
                case RouteMode.Straight:
                    {
                        if (Vec3.Angle(a, -b) > ParallelToleranceDeg * Deg) { error = "The ends do not face each other (" + Math.Round(Vec3.Angle(a, -b) / Deg) + "° apart): a straight join needs ends on one line."; return null; }
                        Vec3 d = T.Origin - S.Origin;
                        if (d.Dot(a) < -1e-6) { error = "The end is behind the start along the run."; return null; }
                        double lat = d.Reject(a).Length;
                        if (lat > AlignTolerance) { error = "The ends are not on one line (" + Mm(lat) + " apart across the run): use Offset or Rolling Offset."; return null; }
                        path.Summary = "Straight join (" + Mm(d.Dot(a)) + ").";
                        break;
                    }
                case RouteMode.Offset:
                case RouteMode.RollingOffset:
                    {
                        if (Vec3.Angle(a, -b) > ParallelToleranceDeg * Deg) { error = "The runs are not parallel (" + Math.Round(Vec3.Angle(a, -b) / Deg) + "°): use Kick 90."; return null; }
                        Vec3 d = T.Origin - S.Origin;
                        double along = d.Dot(a);
                        Vec3 o = d.Reject(a);
                        double off = o.Length;
                        if (along <= 0) { error = "The target end is behind the source end along the run."; return null; }
                        if (off < AlignTolerance) { path.Summary = "Straight join (" + Mm(along) + ")."; break; }
                        Vec3 n = o / off;
                        if (s.Mode == RouteMode.Offset && s.PlanarOffsetOnly)
                        {
                            // Planar offset: vertical, or horizontal, relative to the run (a vertical run has no vertical offset).
                            bool runVertical = Math.Abs(a.Z) > 0.95;
                            bool vertical = !runVertical && Math.Abs(n.Z) > Math.Cos(1 * Deg);
                            bool horizontal = runVertical || Math.Abs(n.Z) < Math.Sin(1 * Deg);
                            if (!vertical && !horizontal) { error = "The offset is both vertical (" + Mm(Math.Abs(o.Z)) + ") and horizontal (" + Mm(Math.Sqrt(o.X * o.X + o.Y * o.Y)) + "): choose Rolling Offset."; return null; }
                        }
                        double tan = Math.Tan(theta), sin = Math.Sin(theta);
                        double adv = off / tan, diag = off / sin, Tg = R * Math.Tan(theta / 2);
                        if (along < adv) { error = "Not enough run length for a " + s.AngleDeg + "° offset: needs " + Mm(adv) + " along the run, there is " + Mm(along) + ". Use a steeper angle."; return null; }
                        // Common bend plane: just ahead of the front-most source end of the batch (no trimming needed).
                        double front = batch.Where(q => q.Source != null).Max(q => (q.Source.Origin - reference).Dot(forward));
                        double plane = front + Tg + s.MinStraight;
                        double x1 = plane - (S.Origin - reference).Dot(forward);
                        double x1Max = along - adv - Tg - s.MinStraight;
                        string note = "";
                        if (x1 > x1Max) { x1 = Math.Max(Tg + s.MinStraight, (along - adv) / 2); note = " Bend position not aligned with the rest of the rack (not enough room)."; }
                        var p1 = S.Origin + a * x1;
                        var p2 = p1 + (a * Math.Cos(theta) + n * Math.Sin(theta)) * diag;
                        path.Pis.Add(p1); path.Pis.Add(p2);
                        path.BendDeg.Add(s.AngleDeg); path.BendDeg.Add(s.AngleDeg);
                        path.Summary = "Offset " + Mm(off) + " with two " + Fmt(s.AngleDeg) + "° bends (" + Direction(n) + ")." + note;
                        break;
                    }
                case RouteMode.Kick90:
                case RouteMode.Elbow90:
                    {
                        double perp = Vec3.Angle(a, -b) / Deg;
                        if (Math.Abs(perp - 90) > 10) { error = "The runs are not perpendicular (" + Math.Round(perp) + "°): use Offset."; return null; }
                        bool ninetyAtTarget = s.KickSide == KickSide.NinetyAtTarget;
                        // Line of the source: S + a·x; line of the target: E + b·y (y ≥ 0 extends the target back toward us).
                        Vec3 E = T.Origin;
                        Vec3 pin, other; Vec3 pinDir, otherDir;
                        if (ninetyAtTarget) { other = S.Origin; otherDir = a; pinDir = b; pin = E; }
                        else { other = E; otherDir = b; pinDir = a; pin = S.Origin; }
                        // The 90 PI lies on the "pin" line where the leg is perpendicular to the pin direction.
                        // The leg from the kick to the 90 must be perpendicular to the pin run: (pin + pinDir·y − Q)·pinDir = 0 for Q on
                        // the other run; as the runs are perpendicular, y = (other − pin)·pinDir.
                        double y = (other - pin).Dot(pinDir);
                        Vec3 pi90 = pin + pinDir * y;
                        Vec3 q = pi90 - other;
                        double qPar = q.Dot(otherDir);
                        double qPerp = q.Reject(otherDir).Length;
                        if (qPar <= 0) { error = "The other end is behind this end: the runs do not meet ahead of the ends."; return null; }
                        if (qPerp < AlignTolerance)
                        {
                            path.Pis.Add(pi90); path.BendDeg.Add(90);
                            path.Summary = "Coplanar 90° bend.";
                            break;
                        }
                        if (s.Mode == RouteMode.Elbow90) { error = "The runs do not meet (" + Mm(qPerp) + " out of plane): a single 90° elbow cannot join them; use Kick 90."; return null; }
                        double kickTheta = theta;
                        if (kickTheta >= 90 * Deg - 1e-9) { error = "The runs are not coplanar (" + Mm(qPerp) + " apart): a kick angle below 90° is needed."; return null; }
                        double sKick = qPar - qPerp / Math.Tan(kickTheta);
                        Vec3 piKick = other + otherDir * sKick;
                        double ang90 = Vec3.Angle(pi90 - piKick, -pinDir) / Deg;
                        if (ninetyAtTarget) { path.Pis.Add(piKick); path.Pis.Add(pi90); path.BendDeg.Add(Fmt2(Vec3.Angle(a, pi90 - piKick) / Deg)); path.BendDeg.Add(Fmt2(Vec3.Angle(pi90 - piKick, -b) / Deg)); }
                        else { path.Pis.Add(pi90); path.Pis.Add(piKick); path.BendDeg.Add(Fmt2(Vec3.Angle(a, piKick - pi90) / Deg)); path.BendDeg.Add(Fmt2(Vec3.Angle(piKick - pi90, -b) / Deg)); }
                        path.Summary = "Kick 90: 90° at the " + (ninetyAtTarget ? "target" : "source") + ", " + Fmt(s.AngleDeg) + "° kick at the " + (ninetyAtTarget ? "source" : "target") + " (runs " + Mm(qPerp) + " out of plane).";
                        if (Math.Abs(ang90 - 90) > 0.5) path.Summary += " Check: 90 bend is " + Fmt(ang90) + "°.";
                        break;
                    }
                case RouteMode.Saddle3:
                case RouteMode.Saddle4:
                    {
                        if (Vec3.Angle(a, -b) > ParallelToleranceDeg * Deg) { error = "The ends are not on parallel runs: a saddle needs aligned ends."; return null; }
                        Vec3 d = T.Origin - S.Origin;
                        double along = d.Dot(a);
                        double lateral = d.Reject(a).Length;
                        if (along <= 0) { error = "The target end is behind the source end along the run."; return null; }
                        if (lateral > AlignTolerance) { error = "The ends are not aligned (" + Mm(lateral) + " apart across the run): use Offset, or a saddle on aligned ends."; return null; }
                        double h = s.SaddleDepth;
                        if (!(h > 0)) { error = "The saddle depth must be greater than 0."; return null; }
                        Vec3 roll = RollVector(a, s.RollDeg);
                        // Center plane, common to the batch: SaddleCenter from the reference plane, or the middle of the gap.
                        double center = double.IsNaN(s.SaddleCenter)
                            ? batch.Where(q => q.Source != null && q.Target != null).Average(q => ((q.Source.Origin - reference).Dot(forward) + (q.Target.Origin - reference).Dot(forward)) / 2)
                            : s.SaddleCenter;
                        Vec3 M = S.Origin + a * (center - (S.Origin - reference).Dot(forward));
                        if (s.Mode == RouteMode.Saddle3)
                        {
                            double side = theta / 2;
                            double run = h / Math.Tan(side);
                            path.Pis.Add(M - a * run); path.Pis.Add(M + roll * h); path.Pis.Add(M + a * run);
                            path.BendDeg.Add(s.AngleDeg / 2); path.BendDeg.Add(s.AngleDeg); path.BendDeg.Add(s.AngleDeg / 2);
                            path.Summary = "3-point saddle: center " + Fmt(s.AngleDeg) + "°, sides " + Fmt(s.AngleDeg / 2) + "°, rise " + Mm(h) + " toward " + Fmt(Norm360(s.RollDeg)) + "°.";
                        }
                        else
                        {
                            double W = s.SaddleWidth;
                            if (!(W > 0)) { error = "The saddle width must be greater than 0."; return null; }
                            double run = h / Math.Tan(theta);
                            path.Pis.Add(M - a * (W / 2 + run)); path.Pis.Add(M - a * (W / 2) + roll * h); path.Pis.Add(M + a * (W / 2) + roll * h); path.Pis.Add(M + a * (W / 2 + run));
                            for (int i = 0; i < 4; i++) path.BendDeg.Add(s.AngleDeg);
                            path.Summary = "4-point saddle: four " + Fmt(s.AngleDeg) + "° bends, rise " + Mm(h) + ", top span " + Mm(W) + " toward " + Fmt(Norm360(s.RollDeg)) + "°.";
                        }
                        break;
                    }
            }
            path.Centerline.AddRange(Sample(path));
            return path;
        }

        /// <summary>
        /// Roll convention: looking along the run, 0° = up (vertical, or plan +Y for vertical runs), 90° = right,
        /// 180° = down, 270° = left. Intermediate values are allowed.
        /// </summary>
        public static Vec3 RollVector(Vec3 runDir, double rollDeg)
        {
            Vec3 f = runDir.Normalized();
            Vec3 up = Math.Abs(f.Dot(Vec3.UnitZ)) < 0.95 ? Vec3.UnitZ.Reject(f).Normalized() : Vec3.UnitY.Reject(f).Normalized();
            // Right = f × up; a right-hand rotation of up by +roll around f moves it toward right.
            return Vec3.Rotate(up, f, rollDeg * Deg).Normalized();
        }

        /// <summary>
        /// Geometric feasibility: bends between 0 and 90°, room for each bend's tangent length plus the minimum straight
        /// on every new conduit, and the existing conduits are not trimmed past their far ends (their far-end
        /// connections are kept).
        /// </summary>
        public static string Validate(RoutePath path, ConduitEnd S, ConduitEnd T, RouteSettings s)
        {
            int n = path.Pis.Count;
            if (path.Polyline().Any(p => !p.IsFinite)) return "The route has invalid coordinates.";
            for (int i = 0; i < n; i++)
            {
                double deg = path.BendDeg[i];
                if (deg < 0.5) return "Bend " + (i + 1) + " is almost straight (" + Fmt(deg) + "°).";
                if (deg > 90.5) return "Bend " + (i + 1) + " would be " + Fmt(deg) + "° (more than 90°).";
            }
            if (n == 0) return string.Empty;
            // Source leg: the existing conduit, from its far end to PI 1.
            double srcLeg = (path.Pis[0] - S.FarEnd).Dot(S.Direction);
            if (srcLeg < path.Tangent(0) + s.MinStraight)
                return "Not enough length on the source conduit for bend 1: needs " + Mm(path.Tangent(0) + s.MinStraight) + ", has " + Mm(srcLeg) + ".";
            if ((path.Pis[0] - S.Origin).Reject(S.Direction).Length > 1e-4) return "Bend 1 is not on the source run.";
            for (int i = 0; i + 1 < n; i++)
            {
                double len = path.Pis[i].DistanceTo(path.Pis[i + 1]);
                double need = path.Tangent(i) + path.Tangent(i + 1) + s.MinStraight;
                if (len < need) return "Not enough room between bends " + (i + 1) + " and " + (i + 2) + ": needs " + Mm(need) + " (bend radius " + Mm(path.Radius) + "), has " + Mm(len) + ".";
            }
            double tgtLeg = (path.Pis[n - 1] - T.FarEnd).Dot(T.Direction);
            if (tgtLeg < path.Tangent(n - 1) + s.MinStraight)
                return "Not enough length on the target conduit for the last bend: needs " + Mm(path.Tangent(n - 1) + s.MinStraight) + ", has " + Mm(tgtLeg) + ".";
            if ((path.Pis[n - 1] - T.Origin).Reject(T.Direction).Length > 1e-4) return "The last bend is not on the target run.";
            return string.Empty;
        }

        /// <summary>Centerline with each bend drawn as a smooth curve between its tangent points.</summary>
        public static List<Vec3> Sample(RoutePath path, int perBend = 8)
        {
            var pts = path.Polyline();
            var outPts = new List<Vec3> { pts[0] };
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                Vec3 pi = pts[i], din = (pi - pts[i - 1]).Normalized(), dout = (pts[i + 1] - pi).Normalized();
                double t = path.Tangent(i - 1);
                Vec3 t0 = pi - din * t, t1 = pi + dout * t;
                // Quadratic curve with the PI as control point: tangent to both legs (close to the circular arc).
                for (int k = 0; k <= perBend; k++)
                {
                    double u = (double)k / perBend;
                    outPts.Add(t0 * ((1 - u) * (1 - u)) + pi * (2 * u * (1 - u)) + t1 * (u * u));
                }
            }
            outPts.Add(pts[pts.Count - 1]);
            return outPts;
        }

        /// <summary>
        /// Route-to-route clearance using outside diameters (and the extra clearance): a pair whose route comes closer than
        /// that to another pair's route, or to another pair's existing conduits, is blocked and both are named. Only the
        /// routes of this batch and its selected conduits are checked, not the rest of the model.
        /// </summary>
        public static void CheckClearances(IList<ConduitPair> pairs, RouteSettings s)
        {
            var valid = pairs.Where(p => p.Status == RouteStatus.Valid && p.Path != null).ToList();
            for (int i = 0; i < valid.Count; i++)
                for (int j = i + 1; j < valid.Count; j++)
                {
                    var A = valid[i]; var B = valid[j];
                    double need = A.Path.OuterRadius + B.Path.OuterRadius + s.Clearance - 1e-4;
                    double gap = MinDistance(Body(A), Body(B));
                    if (gap < need)
                    {
                        string msg = "Collision with pair #{0}: centerlines " + Mm(gap) + " apart, needs " + Mm(need + 1e-4) + " (outside diameters" + (s.Clearance > 0 ? " + clearance" : "") + ").";
                        foreach (var (x, y) in new[] { (A, B), (B, A) })
                        {
                            if (x.Status == RouteStatus.Valid) { x.Status = RouteStatus.Blocked; x.Message = string.Format(CultureInfo.InvariantCulture, msg, y.Number); }
                            else if (!x.Message.Contains("#" + y.Number)) x.Message += " Also with #" + y.Number + ".";
                        }
                    }
                }
        }

        /// <summary>The route centerline plus the two existing conduits it extends (from their far ends).</summary>
        private static List<Vec3> Body(ConduitPair p)
        {
            var l = new List<Vec3> { p.Source.FarEnd };
            l.AddRange(p.Path.Centerline);
            l.Add(p.Target.FarEnd);
            return l;
        }

        public static double MinDistance(IList<Vec3> a, IList<Vec3> b)
        {
            double best = double.MaxValue;
            for (int i = 0; i + 1 < a.Count; i++)
                for (int j = 0; j + 1 < b.Count; j++)
                    best = Math.Min(best, Segments.Distance(a[i], a[i + 1], b[j], b[j + 1]));
            return best;
        }

        public static double Norm360(double deg) { deg %= 360; return deg < 0 ? deg + 360 : deg; }
        public static string Mm(double feet) => (feet * 304.8).ToString("0.#", CultureInfo.InvariantCulture) + " mm";
        private static string Fmt(double deg) => deg.ToString("0.##", CultureInfo.InvariantCulture);
        private static double Fmt2(double deg) => Math.Round(deg, 4);
        private static string Direction(Vec3 n) => Math.Abs(n.Z) > 0.9 ? (n.Z > 0 ? "up" : "down") : Math.Abs(n.Z) < 0.1 ? "horizontal" : "rolling";
    }
}
