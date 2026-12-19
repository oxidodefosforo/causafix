using System;
using System.Collections.Generic;

namespace CausaFix.Conduits.Geometry
{
    /// <summary>Triangle mesh (positions + indices) for the 3D preview; built here so it can be tested without WPF.</summary>
    public sealed class Mesh
    {
        public List<Vec3> Positions { get; } = new List<Vec3>();
        public List<int> Indices { get; } = new List<int>();
        public int Triangles => Indices.Count / 3;
    }

    public static class TubeMesh
    {
        /// <summary>A tube of <paramref name="radius"/> along the polyline <paramref name="path"/> (rings with parallel-transported frames).</summary>
        public static Mesh Tube(IList<Vec3> path, double radius, int sides = 12)
        {
            var m = new Mesh();
            if (path == null || path.Count < 2 || !(radius > 0)) return m;
            var pts = new List<Vec3> { path[0] };
            for (int i = 1; i < path.Count; i++) if (path[i].DistanceTo(pts[pts.Count - 1]) > 1e-9) pts.Add(path[i]);
            if (pts.Count < 2) return m;
            Vec3 t0 = (pts[1] - pts[0]).Normalized();
            Vec3 n = Vec3.AnyPerpendicular(t0);
            for (int i = 0; i < pts.Count; i++)
            {
                Vec3 t = i == 0 ? t0 : i == pts.Count - 1 ? (pts[i] - pts[i - 1]).Normalized() : ((pts[i] - pts[i - 1]).Normalized() + (pts[i + 1] - pts[i]).Normalized()).Normalized();
                if (t.Length < 1e-9) t = (pts[i] - pts[i - 1]).Normalized();
                n = n.Reject(t).Normalized();
                if (n.Length < 1e-9) n = Vec3.AnyPerpendicular(t);
                Vec3 bn = t.Cross(n).Normalized();
                for (int k = 0; k < sides; k++)
                {
                    double a = 2 * Math.PI * k / sides;
                    m.Positions.Add(pts[i] + (n * Math.Cos(a) + bn * Math.Sin(a)) * radius);
                }
                if (i == 0) continue;
                int r0 = (i - 1) * sides, r1 = i * sides;
                for (int k = 0; k < sides; k++)
                {
                    int k1 = (k + 1) % sides;
                    m.Indices.AddRange(new[] { r0 + k, r1 + k, r1 + k1, r0 + k, r1 + k1, r0 + k1 });
                }
            }
            return m;
        }

        /// <summary>A small octahedron marking an end point.</summary>
        public static Mesh Marker(Vec3 c, double size)
        {
            var m = new Mesh();
            var v = new[] { c + Vec3.UnitX * size, c - Vec3.UnitX * size, c + Vec3.UnitY * size, c - Vec3.UnitY * size, c + Vec3.UnitZ * size, c - Vec3.UnitZ * size };
            m.Positions.AddRange(v);
            int[] f = { 0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5 };
            m.Indices.AddRange(f);
            return m;
        }
    }
}
