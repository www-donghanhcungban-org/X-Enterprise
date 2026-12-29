using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Lenh
{
    internal sealed class ChuCadRevit : IExportContext2D
    {
        internal sealed class Nhan
        {
            public string Chu;
            public XYZ ViTri, Huong;
            public double Rong;
        }

        readonly ElementId _link;
        readonly Transform _viTriLink;
        bool _trongLink;
        readonly List<Nhan> _chu = new List<Nhan>();

        ChuCadRevit(ImportInstance link)
        {
            _link = link.Id;
            _viTriLink = link.GetTotalTransform();
        }

        internal static IReadOnlyList<Nhan> Doc(ImportInstance link, View view)
        {
            if (view.IsTemplate || !(view is ViewPlan)) return Array.Empty<Nhan>();
            var context = new ChuCadRevit(link);
            using (var exporter = new CustomExporter(link.Document, context))
            {
                exporter.Export2DIncludingAnnotationObjects = true;
                exporter.ShouldStopOnError = false;
                exporter.Export(view);
            }
            return context._chu;
        }

        public void OnText(TextNode node)
        {
            if (_trongLink && !string.IsNullOrWhiteSpace(node.Text))
                _chu.Add(new Nhan { Chu = node.Text.Trim(), ViTri = _viTriLink.OfPoint(node.Position),
                    Huong = _viTriLink.OfVector(node.BaseDirection), Rong = node.Width });
        }

        public RenderNodeAction OnElementBegin2D(ElementNode node)
        {
            _trongLink = node.ElementId == _link;
            return _trongLink ? RenderNodeAction.Proceed : RenderNodeAction.Skip;
        }

        public void OnElementEnd2D(ElementNode node) { _trongLink = false; }
        public bool Start() => true;
        public void Finish() { }
        public bool IsCanceled() => false;
        public RenderNodeAction OnViewBegin(ViewNode node) => RenderNodeAction.Proceed;
        public void OnViewEnd(ElementId id) { }
        public RenderNodeAction OnElementBegin(ElementId id) => RenderNodeAction.Proceed;
        public void OnElementEnd(ElementId id) { }
        public RenderNodeAction OnInstanceBegin(InstanceNode node) => RenderNodeAction.Proceed;
        public void OnInstanceEnd(InstanceNode node) { }
        public RenderNodeAction OnLinkBegin(LinkNode node) => RenderNodeAction.Skip;
        public void OnLinkEnd(LinkNode node) { }
        public RenderNodeAction OnFaceBegin(FaceNode node) => RenderNodeAction.Skip;
        public void OnFaceEnd(FaceNode node) { }
        public RenderNodeAction OnFaceEdge2D(FaceEdgeNode node) => RenderNodeAction.Skip;
        public RenderNodeAction OnFaceSilhouette2D(FaceSilhouetteNode node) => RenderNodeAction.Skip;
        public RenderNodeAction OnCurve(CurveNode node) => RenderNodeAction.Skip;
        public RenderNodeAction OnPolyline(PolylineNode node) => RenderNodeAction.Skip;
        public void OnPolylineSegments(PolylineSegments node) { }
        public void OnLineSegment(LineSegment node) { }
        public void OnRPC(RPCNode node) { }
        public void OnLight(LightNode node) { }
        public void OnMaterial(MaterialNode node) { }
        public void OnPolymesh(PolymeshTopology node) { }
    }
}
