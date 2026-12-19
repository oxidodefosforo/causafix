using System;
using System.Globalization;

namespace CausaFix.Conduits.Geometry
{
    /// <summary>A 3D vector or point in feet (Revit internal units, model coordinates).</summary>
    public struct Vec3 : IEquatable<Vec3>
    {
        public readonly double X, Y, Z;

        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 UnitX = new Vec3(1, 0, 0);
        public static readonly Vec3 UnitY = new Vec3(0, 1, 0);
        public static readonly Vec3 UnitZ = new Vec3(0, 0, 1);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, double k) => new Vec3(a.X * k, a.Y * k, a.Z * k);
        public static Vec3 operator *(double k, Vec3 a) => a * k;
        public static Vec3 operator /(Vec3 a, double k) => new Vec3(a.X / k, a.Y / k, a.Z / k);

        public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public Vec3 Cross(Vec3 b) => new Vec3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public bool IsFinite => !(double.IsNaN(X) || double.IsNaN(Y) || double.IsNaN(Z) || double.IsInfinity(X) || double.IsInfinity(Y) || double.IsInfinity(Z));

        public Vec3 Normalized()
        {
            double l = Length;
            return l < 1e-12 ? Zero : this / l;
        }

        /// <summary>Component perpendicular to the unit vector <paramref name="axis"/>.</summary>
        public Vec3 Reject(Vec3 axis) => this - axis * Dot(axis);

        public double DistanceTo(Vec3 b) => (this - b).Length;

        /// <summary>Angle between two vectors in radians (0..π).</summary>
        public static double Angle(Vec3 a, Vec3 b)
        {
            double la = a.Length, lb = b.Length;
            if (la < 1e-12 || lb < 1e-12) return 0;
            double c = Math.Max(-1, Math.Min(1, a.Dot(b) / (la * lb)));
            return Math.Acos(c);
        }

        /// <summary>Rotates <paramref name="v"/> around the unit <paramref name="axis"/> by <paramref name="radians"/> (right hand).</summary>
        public static Vec3 Rotate(Vec3 v, Vec3 axis, double radians)
        {
            double c = Math.Cos(radians), s = Math.Sin(radians);
            return v * c + axis.Cross(v) * s + axis * (axis.Dot(v) * (1 - c));
        }

        /// <summary>A unit vector perpendicular to <paramref name="v"/>, horizontal when possible.</summary>
        public static Vec3 AnyPerpendicular(Vec3 v)
        {
            var h = UnitZ.Cross(v);
            if (h.Length < 1e-6) h = UnitX.Cross(v);
            return h.Normalized();
        }

        public bool Equals(Vec3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is Vec3 v && Equals(v);
        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() * 397) ^ (Z.GetHashCode() * 7919);

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.####}, {1:0.####}, {2:0.####})", X, Y, Z);
    }

    /// <summary>Distances between segments, used by the clearance checks.</summary>
    public static class Segments
    {
        /// <summary>Smallest distance between segments p1-q1 and p2-q2 (closest points of two segments).</summary>
        public static double Distance(Vec3 p1, Vec3 q1, Vec3 p2, Vec3 q2)
        {
            Vec3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            double a = d1.Dot(d1), e = d2.Dot(d2), f = d2.Dot(r);
            double s, t;
            const double eps = 1e-12;
            if (a <= eps && e <= eps) return r.Length;
            if (a <= eps) { s = 0; t = Clamp(f / e); }
            else
            {
                double c = d1.Dot(r);
                if (e <= eps) { t = 0; s = Clamp(-c / a); }
                else
                {
                    double b = d1.Dot(d2), denom = a * e - b * b;
                    s = denom > eps ? Clamp((b * f - c * e) / denom) : 0;
                    t = (b * s + f) / e;
                    if (t < 0) { t = 0; s = Clamp(-c / a); }
                    else if (t > 1) { t = 1; s = Clamp((b - c) / a); }
                }
            }
            return ((p1 + d1 * s) - (p2 + d2 * t)).Length;
        }

        private static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
