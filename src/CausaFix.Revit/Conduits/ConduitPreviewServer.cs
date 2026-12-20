using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using CausaFix.Conduits.Execution;
using CausaFix.Conduits.Geometry;
using Mesh = CausaFix.Conduits.Geometry.Mesh;

namespace CausaFix.Revit.Conduits
{
    /// <summary>
    /// Draws the planned Connect Conduits route in the views of its document with DirectContext3D: a tube with the
    /// conduit's outside radius plus its centerline. Display only: nothing is added to the model, nothing is saved.
    /// One preview at a time for the whole session.
    /// </summary>
    internal sealed class ConduitPreviewServer : IDirectContext3DServer
    {
        public static readonly Guid ServerGuid = new Guid("8D4E5A12-3C77-4B0E-9E21-6F0B5C7A1D34");
        private static ConduitPreviewServer _instance;
        private static bool _registered;

        private Document _doc;
        private Mesh _mesh;
        private List<Vec3> _line = new List<Vec3>();
        private bool _blocked;
        private VertexBuffer _vb, _lvb;
        private IndexBuffer _ib, _lib;
        private VertexFormat _format;
        private EffectInstance _effect;
        private int _vCount, _iShorts, _tris, _lvCount, _liShorts, _lines;
        private bool _dirty = true;
        private Outline _box;

        public Guid GetServerId() => ServerGuid;
        public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
        public string GetName() => "CausaFixIt Connect Conduits preview";
        public string GetVendorId() => "CausaFix";
        public string GetDescription() => "Temporary display of a planned conduit route (no model elements).";
        public string GetApplicationId() => string.Empty;
        public string GetSourceId() => string.Empty;
        public bool UsesHandles() => false;

        /// <summary>Sets (or with null clears) the preview of <paramref name="doc"/>. Must run in a valid API context.</summary>
        public static void Set(Document doc, RoutePreview p)
        {
            if (_instance == null) _instance = new ConduitPreviewServer();
            if (!_registered)
            {
                var service = ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) as MultiServerService
                              ?? throw new InvalidOperationException("the DirectContext3D service is not available");
                if (!service.IsRegisteredServerId(ServerGuid)) service.AddServer(_instance);
                var active = service.GetActiveServerIds();
                if (!active.Contains(ServerGuid)) { active.Add(ServerGuid); service.SetActiveServers(active); }
                _registered = true;
            }
            var s = _instance;
            s.DisposeBuffers();
            if (p == null || p.Centerline.Count < 2) { s._doc = null; s._mesh = null; s._line.Clear(); return; }
            s._doc = doc;
            s._mesh = TubeMesh.Tube(p.Centerline, Math.Max(p.Radius, 0.01), 12);
            s._line = new List<Vec3>(p.Centerline);
            s._blocked = p.Blocked;
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var v in s._mesh.Positions) { x0 = Math.Min(x0, v.X); y0 = Math.Min(y0, v.Y); z0 = Math.Min(z0, v.Z); x1 = Math.Max(x1, v.X); y1 = Math.Max(y1, v.Y); z1 = Math.Max(z1, v.Z); }
            s._box = new Outline(new XYZ(x0, y0, z0), new XYZ(x1, y1, z1));
            s._dirty = true;
        }

        private bool Mine(View v)
        {
            try { return _mesh != null && _doc != null && v != null && !v.IsTemplate && v.Document.Equals(_doc); }
            catch (Exception) { return false; }
        }

        public bool CanExecute(View dBView) => Mine(dBView);
        public Outline GetBoundingBox(View dBView) => Mine(dBView) ? _box : null;
        public bool UseInTransparentPass(View dBView) => Mine(dBView);

        public void RenderScene(View dBView, DisplayStyle displayStyle)
        {
            try
            {
                if (!Mine(dBView)) return;
                if (_dirty || _vb == null || !_vb.IsValid()) Build();
                if (DrawContext.IsTransparentPass())
                    DrawContext.FlushBuffer(_vb, _vCount, _ib, _iShorts, _format, _effect, PrimitiveType.TriangleList, 0, _tris);
                else
                    DrawContext.FlushBuffer(_lvb, _lvCount, _lib, _liShorts, _format, _effect, PrimitiveType.LineList, 0, _lines);
            }
            catch (Exception) { /* never throw into Revit's drawing */ }
        }

        private void Build()
        {
            DisposeBuffers();
            _format = new VertexFormat(VertexFormatBits.PositionColored);
            _effect = new EffectInstance(VertexFormatBits.PositionColored);
            int f = VertexPositionColored.GetSizeInFloats();
            var face = _blocked ? new ColorWithTransparency(220, 40, 40, 110) : new ColorWithTransparency(255, 140, 0, 90);
            var edge = _blocked ? new ColorWithTransparency(160, 0, 0, 0) : new ColorWithTransparency(200, 90, 0, 0);

            _vCount = _mesh.Positions.Count;
            _vb = new VertexBuffer(_vCount * f); _vb.Map(_vCount * f);
            var vs = _vb.GetVertexStreamPositionColored();
            foreach (var p in _mesh.Positions) vs.AddVertex(new VertexPositionColored(new XYZ(p.X, p.Y, p.Z), face));
            _vb.Unmap();
            _tris = _mesh.Indices.Count / 3;
            _iShorts = _tris * IndexTriangle.GetSizeInShortInts();
            _ib = new IndexBuffer(_iShorts); _ib.Map(_iShorts);
            var ts = _ib.GetIndexStreamTriangle();
            for (int i = 0; i < _mesh.Indices.Count; i += 3) ts.AddTriangle(new IndexTriangle(_mesh.Indices[i], _mesh.Indices[i + 1], _mesh.Indices[i + 2]));
            _ib.Unmap();

            _lvCount = _line.Count;
            _lvb = new VertexBuffer(_lvCount * f); _lvb.Map(_lvCount * f);
            var ls = _lvb.GetVertexStreamPositionColored();
            foreach (var p in _line) ls.AddVertex(new VertexPositionColored(new XYZ(p.X, p.Y, p.Z), edge));
            _lvb.Unmap();
            _lines = _lvCount - 1;
            _liShorts = _lines * IndexLine.GetSizeInShortInts();
            _lib = new IndexBuffer(_liShorts); _lib.Map(_liShorts);
            var li = _lib.GetIndexStreamLine();
            for (int i = 0; i < _lines; i++) li.AddLine(new IndexLine(i, i + 1));
            _lib.Unmap();
            _dirty = false;
        }

        private void DisposeBuffers()
        {
            _vb?.Dispose(); _ib?.Dispose(); _lvb?.Dispose(); _lib?.Dispose(); _format?.Dispose(); _effect?.Dispose();
            _vb = null; _ib = null; _lvb = null; _lib = null; _format = null; _effect = null;
        }
    }
}
