using System;
using System.Collections.Generic;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Model;

namespace CausaFix.Conduits.Routing
{
    /// <summary>The route choices of the Connect Conduits panel (Auto picks one of the others).</summary>
    public enum SimpleRouteKind { Auto = 0, Straight, Elbow90, Offset, RollingOffset, Kick90, Saddle3, Saddle4 }

    /// <summary>
    /// One start/end connection with the shared planner. Auto chooses among Straight, Offset, Rolling Offset, 90° Elbow and
    /// Kick 90 from the geometry of the two ends; saddles are never chosen automatically (they depend on an obstacle).
    /// </summary>
    public static class SimpleRoute
    {
        private const double Deg = Math.PI / 180;

        public static string Label(SimpleRouteKind k)
        {
            switch (k)
            {
                case SimpleRouteKind.Auto: return "Auto";
                case SimpleRouteKind.Straight: return "Straight";
                case SimpleRouteKind.Elbow90: return "90° Elbow";
                case SimpleRouteKind.Offset: return "Offset";
                case SimpleRouteKind.RollingOffset: return "Rolling Offset";
                case SimpleRouteKind.Kick90: return "Kick 90";
                case SimpleRouteKind.Saddle3: return "3-Point Saddle";
                default: return "4-Point Saddle";
            }
        }

        public static RouteMode ToMode(SimpleRouteKind k)
        {
            switch (k)
            {
                case SimpleRouteKind.Straight: return RouteMode.Straight;
                case SimpleRouteKind.Elbow90: return RouteMode.Elbow90;
                case SimpleRouteKind.RollingOffset: return RouteMode.RollingOffset;
                case SimpleRouteKind.Kick90: return RouteMode.Kick90;
                case SimpleRouteKind.Saddle3: return RouteMode.Saddle3;
                case SimpleRouteKind.Saddle4: return RouteMode.Saddle4;
                default: return RouteMode.Offset;
            }
        }

        /// <summary>The route Auto uses for these ends, or null with the reason when none of its patterns fits.</summary>
        public static SimpleRouteKind? Auto(ConduitEnd start, ConduitEnd end, out string reason)
        {
            reason = string.Empty;
            Vec3 a = start.Direction.Normalized(), b = end.Direction.Normalized();
            double ang = Vec3.Angle(a, -b) / Deg;
            Vec3 d = end.Origin - start.Origin;
            if (ang <= RoutePlanner.ParallelToleranceDeg)
            {
                if (d.Dot(a) <= 0) { reason = "The end is behind the start: the runs point away from each other."; return null; }
                Vec3 o = d.Reject(a);
                if (o.Length <= RoutePlanner.AlignTolerance) return SimpleRouteKind.Straight;
                Vec3 n = o.Normalized();
                bool runVertical = Math.Abs(a.Z) > 0.95;
                bool planar = runVertical || Math.Abs(n.Z) > Math.Cos(1 * Deg) || Math.Abs(n.Z) < Math.Sin(1 * Deg);
                return planar ? SimpleRouteKind.Offset : SimpleRouteKind.RollingOffset;
            }
            if (Math.Abs(ang - 90) <= 10)
            {
                // Coplanar when the two runs meet: the shortest distance between their lines is ~0.
                Vec3 nrm = a.Cross(b);
                double gap = nrm.Length < 1e-9 ? 0 : Math.Abs(d.Dot(nrm.Normalized()));
                return gap <= RoutePlanner.AlignTolerance ? SimpleRouteKind.Elbow90 : SimpleRouteKind.Kick90;
            }
            reason = "The runs are " + Math.Round(ang) + "° apart. Auto joins parallel runs (straight, offset, rolling offset) and perpendicular runs (90° elbow, kick 90); choose a route or align the ends.";
            return null;
        }

        /// <summary>Plans the connection. <paramref name="used"/> is the route actually planned (Auto resolved).</summary>
        public static ConduitPair Plan(ConduitEnd start, ConduitEnd end, SimpleRouteKind kind, RouteSettings settings, out SimpleRouteKind? used)
        {
            used = null;
            var pair = new ConduitPair { Number = 1, Source = start, Target = end, State = PairState.Fixed };
            SimpleRouteKind k = kind;
            if (kind == SimpleRouteKind.Auto)
            {
                var auto = Auto(start, end, out string reason);
                if (auto == null) { pair.Status = RouteStatus.Blocked; pair.Message = reason; return pair; }
                k = auto.Value;
            }
            used = k;
            var s = settings.Clone();
            s.Mode = ToMode(k);
            s.PlanarOffsetOnly = k == SimpleRouteKind.Offset;
            s.ValidPairsOnly = false;
            RoutePlanner.PlanAll(new List<ConduitPair> { pair }, s, start.Direction.Normalized(), start.Origin);
            return pair;
        }

        /// <summary>
        /// What the connection changes, for review before Connect: the two existing conduits (extended or trimmed at the
        /// picked ends only; their far ends stay connected) and the new conduits and elbows.
        /// </summary>
        public static List<string> Affected(ConduitPair p)
        {
            var l = new List<string>();
            if (p?.Path == null) return l;
            if (p.Path.IsStraight)
            {
                double gap = p.Source.Origin.DistanceTo(p.Target.Origin);
                l.Add(gap < 1e-3 ? "The ends touch: one union fitting joins them." : "1 new conduit of " + RoutePlanner.Mm(gap) + " between the ends, with a union at each joint.");
                return l;
            }
            void Leg(ConduitEnd e, Vec3 pi, string what)
            {
                double delta = (pi - e.Origin).Dot(e.Direction);
                l.Add(what + " conduit " + e.ElementId + ": its picked end " + (Math.Abs(delta) < 1e-4 ? "stays" : delta > 0 ? "is extended by " + RoutePlanner.Mm(delta) : "is trimmed by " + RoutePlanner.Mm(-delta)) + " (to the bend point; Revit then trims it for the elbow). Its other end is not touched.");
            }
            Leg(p.Source, p.Path.Pis[0], "Start");
            Leg(p.Target, p.Path.Pis[p.Path.Pis.Count - 1], "End");
            int segs = p.Path.Pis.Count - 1;
            if (segs > 0) l.Add(segs + " new conduit(s) of the start conduit's type and diameter.");
            l.Add(p.Path.Pis.Count + " new elbow(s): " + string.Join(", ", p.Path.BendDeg.ConvertAll(x => Math.Round(x, 2) + "°")) + ".");
            return l;
        }
    }
}
