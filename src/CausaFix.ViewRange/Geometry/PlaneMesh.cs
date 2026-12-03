using System;
using System.Collections.Generic;
using System.Linq;
using CausaFix.ViewRange.Model;

namespace CausaFix.ViewRange.Geometry
{
    /// <summary>A vertex in model coordinates (feet) with its colour; Transparency is 0 (opaque) … 255 (invisible) as in Revit's ColorWithTransparency.</summary>
    public struct MeshVertex
    {
        public double X, Y, Z;
        public byte R, G, B, Transparency;
    }

    /// <summary>Triangles (faces) and line segments (edges) ready to be copied into DirectContext3D buffers.</summary>
    public sealed class PlaneMesh
    {
        public List<MeshVertex> FaceVertices { get; } = new List<MeshVertex>();
        /// <summary>Triangle list (3 indices per triangle) into <see cref="FaceVertices"/>.</summary>
        public List<int> FaceIndices { get; } = new List<int>();
        public List<MeshVertex> EdgeVertices { get; } = new List<MeshVertex>();
        /// <summary>Line list (2 indices per segment) into <see cref="EdgeVertices"/>.</summary>
        public List<int> EdgeIndices { get; } = new List<int>();
        public bool FacesTransparent { get; set; }
        public double MinX = double.MaxValue, MinY = double.MaxValue, MinZ = double.MaxValue;
        public double MaxX = double.MinValue, MaxY = double.MinValue, MaxZ = double.MinValue;
        /// <summary>Planes drawn (for diagnostics and tests).</summary>
        public List<ViewRangePlane> Drawn { get; } = new List<ViewRangePlane>();
        /// <summary>Groups of planes drawn as interleaved bands because they are (nearly) coincident.</summary>
        public List<List<ViewRangePlane>> BandGroups { get; } = new List<List<ViewRangePlane>>();

        public bool IsEmpty => FaceIndices.Count == 0 && EdgeIndices.Count == 0;
        public int TriangleCount => FaceIndices.Count / 3;
        public int LineCount => EdgeIndices.Count / 2;

        internal void Grow(double x, double y, double z)
        {
            MinX = Math.Min(MinX, x); MinY = Math.Min(MinY, y); MinZ = Math.Min(MinZ, z);
            MaxX = Math.Max(MaxX, x); MaxY = Math.Max(MaxY, y); MaxZ = Math.Max(MaxZ, z);
        }
    }

    /// <summary>
    /// Builds the render mesh of the visible, resolved planes over the stored extent.
    ///
    /// Coincident planes keep their real elevations. Planes closer than <see cref="ViewRangeMath.RenderGroupToleranceFt"/>
    /// would overlap on screen and flicker (z-fighting), so such a group is drawn as interleaved bands: the extent is
    /// split into strips along its first edge and each strip belongs to one plane of the group, drawn at that plane's
    /// own elevation. Strips never overlap in plan, so no two surfaces compete for the same pixels whatever the
    /// distance between the planes, and every colour stays visible. Edges are drawn per strip, opaque.
    /// Faces are emitted with both windings so they are visible from above and from below.
    /// </summary>
    public static class PlaneMeshBuilder
    {
        public const int BandsPerPlane = 6;

        public static PlaneMesh Build(PlanReading reading, DisplaySettings settings)
        {
            var mesh = new PlaneMesh();
            if (reading == null || settings == null || reading.Extent.Count != 4) return mesh;
            var quad = reading.Extent;
            if (quad.Any(p => !ViewRangeResolver.IsFinite(p.X) || !ViewRangeResolver.IsFinite(p.Y))) return mesh;

            byte transparency = (byte)Math.Round(Math.Max(0, Math.Min(DisplaySettings.MaxTransparency, settings.Transparency)) * 255.0 / 100.0);
            mesh.FacesTransparent = transparency > 0;

            var planes = reading.Planes
                .Where(p => p.ElevationFt.HasValue && settings.IsVisible(p.Plane))
                .OrderBy(p => p.ElevationFt.Value).ThenBy(p => p.Plane)
                .ToList();

            // Groups of planes that are within the render tolerance of their neighbour (chained).
            var groups = new List<List<PlaneReading>>();
            foreach (var p in planes)
            {
                var last = groups.LastOrDefault();
                if (last != null && p.ElevationFt.Value - last[last.Count - 1].ElevationFt.Value <= ViewRangeMath.RenderGroupToleranceFt) last.Add(p);
                else groups.Add(new List<PlaneReading> { p });
            }

            foreach (var g in groups)
            {
                var ordered = g.OrderBy(p => p.Plane).ToList();   // stable band order: Top, Cut, Bottom, View Depth
                if (ordered.Count == 1)
                {
                    AddStrip(mesh, quad, 0, 1, ordered[0], settings, transparency);
                }
                else
                {
                    mesh.BandGroups.Add(ordered.Select(p => p.Plane).ToList());
                    int strips = ordered.Count * BandsPerPlane;
                    for (int i = 0; i < strips; i++)
                        AddStrip(mesh, quad, (double)i / strips, (double)(i + 1) / strips, ordered[i % ordered.Count], settings, transparency);
                }
                mesh.Drawn.AddRange(ordered.Select(p => p.Plane));
            }
            mesh.Drawn.Sort();
            return mesh;
        }

        /// <summary>The part of the quad between parameters t0..t1 along edges 0→1 and 3→2, at the plane's elevation.</summary>
        private static void AddStrip(PlaneMesh mesh, IList<XY> q, double t0, double t1, PlaneReading plane, DisplaySettings s, byte transparency)
        {
            ColorHex.TryParse(s.ColorOf(plane.Plane), out byte r, out byte g, out byte b);
            double z = plane.ElevationFt.Value;
            XY L(XY a, XY c, double t) => new XY(a.X + (c.X - a.X) * t, a.Y + (c.Y - a.Y) * t);
            var corners = new[] { L(q[0], q[1], t0), L(q[0], q[1], t1), L(q[3], q[2], t1), L(q[3], q[2], t0) };

            int f = mesh.FaceVertices.Count;
            foreach (var c in corners)
            {
                mesh.FaceVertices.Add(new MeshVertex { X = c.X, Y = c.Y, Z = z, R = r, G = g, B = b, Transparency = transparency });
                mesh.Grow(c.X, c.Y, z);
            }
            // Two triangles, then the same two with the opposite winding (visible from below).
            mesh.FaceIndices.AddRange(new[] { f, f + 1, f + 2, f, f + 2, f + 3 });
            mesh.FaceIndices.AddRange(new[] { f, f + 2, f + 1, f, f + 3, f + 2 });

            int e = mesh.EdgeVertices.Count;
            foreach (var c in corners) mesh.EdgeVertices.Add(new MeshVertex { X = c.X, Y = c.Y, Z = z, R = r, G = g, B = b, Transparency = 0 });
            mesh.EdgeIndices.AddRange(new[] { e, e + 1, e + 1, e + 2, e + 2, e + 3, e + 3, e });
        }
    }
}
