using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using CausaFix.ViewRange.Geometry;

namespace CausaFix.Revit.ViewRange
{
    /// <summary>
    /// GPU buffers of one document's planes, rebuilt only when the session revision changes. Pure display: nothing is
    /// added to the model, so there is nothing to clean up in the RVT and nothing survives the Revit session.
    /// </summary>
    internal sealed class PlaneBuffers : IDisposable
    {
        private VertexBuffer _faceVb, _edgeVb;
        private IndexBuffer _faceIb, _edgeIb;
        private VertexFormat _format;
        private EffectInstance _effect;
        private int _faceVertices, _faceIndexShorts, _triangles, _edgeVertices, _edgeIndexShorts, _lines;

        public int Revision { get; }
        public PlaneMesh Mesh { get; }

        public PlaneBuffers(int revision, PlaneMesh mesh)
        {
            Revision = revision;
            Mesh = mesh;
        }

        private bool Ready => _format != null && (_faceVb == null || _faceVb.IsValid()) && (_edgeVb == null || _edgeVb.IsValid());

        private void Build()
        {
            DisposeBuffers();
            _format = new VertexFormat(VertexFormatBits.PositionColored);
            _effect = new EffectInstance(VertexFormatBits.PositionColored);
            int floats = VertexPositionColored.GetSizeInFloats();

            if (Mesh.FaceIndices.Count > 0)
            {
                _faceVertices = Mesh.FaceVertices.Count;
                _faceVb = new VertexBuffer(_faceVertices * floats);
                _faceVb.Map(_faceVertices * floats);
                var vs = _faceVb.GetVertexStreamPositionColored();
                foreach (var v in Mesh.FaceVertices)
                    vs.AddVertex(new VertexPositionColored(new XYZ(v.X, v.Y, v.Z), new ColorWithTransparency(v.R, v.G, v.B, v.Transparency)));
                _faceVb.Unmap();

                _triangles = Mesh.FaceIndices.Count / 3;
                _faceIndexShorts = _triangles * IndexTriangle.GetSizeInShortInts();
                _faceIb = new IndexBuffer(_faceIndexShorts);
                _faceIb.Map(_faceIndexShorts);
                var ts = _faceIb.GetIndexStreamTriangle();
                for (int i = 0; i < Mesh.FaceIndices.Count; i += 3)
                    ts.AddTriangle(new IndexTriangle(Mesh.FaceIndices[i], Mesh.FaceIndices[i + 1], Mesh.FaceIndices[i + 2]));
                _faceIb.Unmap();
            }

            if (Mesh.EdgeIndices.Count > 0)
            {
                _edgeVertices = Mesh.EdgeVertices.Count;
                _edgeVb = new VertexBuffer(_edgeVertices * floats);
                _edgeVb.Map(_edgeVertices * floats);
                var vs = _edgeVb.GetVertexStreamPositionColored();
                foreach (var v in Mesh.EdgeVertices)
                    vs.AddVertex(new VertexPositionColored(new XYZ(v.X, v.Y, v.Z), new ColorWithTransparency(v.R, v.G, v.B, 0)));
                _edgeVb.Unmap();

                _lines = Mesh.EdgeIndices.Count / 2;
                _edgeIndexShorts = _lines * IndexLine.GetSizeInShortInts();
                _edgeIb = new IndexBuffer(_edgeIndexShorts);
                _edgeIb.Map(_edgeIndexShorts);
                var ls = _edgeIb.GetIndexStreamLine();
                for (int i = 0; i < Mesh.EdgeIndices.Count; i += 2)
                    ls.AddLine(new IndexLine(Mesh.EdgeIndices[i], Mesh.EdgeIndices[i + 1]));
                _edgeIb.Unmap();
            }
        }

        public void Draw(bool transparentPass)
        {
            if (!Ready) Build();
            bool facesNow = Mesh.FacesTransparent ? transparentPass : !transparentPass;
            if (facesNow && _faceVb != null)
                DrawContext.FlushBuffer(_faceVb, _faceVertices, _faceIb, _faceIndexShorts, _format, _effect, PrimitiveType.TriangleList, 0, _triangles);
            // Edges are opaque: drawn in the opaque pass.
            if (!transparentPass && _edgeVb != null)
                DrawContext.FlushBuffer(_edgeVb, _edgeVertices, _edgeIb, _edgeIndexShorts, _format, _effect, PrimitiveType.LineList, 0, _lines);
        }

        private void DisposeBuffers()
        {
            _faceVb?.Dispose(); _faceIb?.Dispose(); _edgeVb?.Dispose(); _edgeIb?.Dispose(); _format?.Dispose(); _effect?.Dispose();
            _faceVb = null; _faceIb = null; _edgeVb = null; _edgeIb = null; _format = null; _effect = null;
        }

        public void Dispose() => DisposeBuffers();
    }

    /// <summary>
    /// DirectContext3D server: Revit calls it while drawing any 3D view. It draws only in 3D views of a document whose
    /// session has a source plan; it reads the session through <see cref="ViewRangeController"/> and never touches
    /// the model.
    /// </summary>
    internal sealed class ViewRangeDrawServer : IDirectContext3DServer
    {
        public static readonly Guid ServerGuid = new Guid("3C2B9E51-7A0D-4F7C-9B8E-5D41C6A2F0B7");

        private readonly ViewRangeController _controller;
        private bool _renderErrorLogged;

        public ViewRangeDrawServer(ViewRangeController controller) { _controller = controller; }

        public Guid GetServerId() => ServerGuid;
        public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
        public string GetName() => "CausaFixIt View Range Visualizer";
        public string GetVendorId() => "CausaFix";
        public string GetDescription() => "Temporary display of a plan's View Range planes in 3D views (no model elements).";
        public string GetApplicationId() => string.Empty;
        public string GetSourceId() => string.Empty;
        public bool UsesHandles() => false;

        public bool CanExecute(View dBView)
        {
            try { return dBView is View3D && !dBView.IsTemplate && _controller.BuffersFor(dBView.Document) != null; }
            catch (Exception) { return false; }
        }

        public Outline GetBoundingBox(View dBView)
        {
            try
            {
                var b = _controller.BuffersFor(dBView.Document);
                if (b == null) return null;
                var m = b.Mesh;
                return new Outline(new XYZ(m.MinX, m.MinY, m.MinZ), new XYZ(m.MaxX, m.MaxY, m.MaxZ));
            }
            catch (Exception) { return null; }
        }

        public bool UseInTransparentPass(View dBView)
        {
            try { return _controller.BuffersFor(dBView.Document)?.Mesh.FacesTransparent == true; }
            catch (Exception) { return false; }
        }

        public void RenderScene(View dBView, DisplayStyle displayStyle)
        {
            try
            {
                var b = _controller.BuffersFor(dBView.Document);
                b?.Draw(DrawContext.IsTransparentPass());
            }
            catch (Exception ex)
            {
                // Never throw into Revit's drawing; log once per session to keep the log readable.
                if (_renderErrorLogged) return;
                _renderErrorLogged = true;
                _controller.Trace("View Range Visualizer: drawing failed: " + ex);
            }
        }
    }
}
