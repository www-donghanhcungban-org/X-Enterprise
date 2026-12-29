using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace XMEP.DimMEP
{
    internal enum RouteAction { Route, Scan, Locate, SelectedMarks }

    internal sealed class RouteChoice
    {
        internal RouteAction Action;
        internal bool Preview, Cad, Inside;
        internal bool IncludeTotal;
        internal double OmitGapMm;
    }

    internal static class PlanRouteDim
    {
        static readonly BuiltInCategory[] Structure=
        {
            BuiltInCategory.OST_Walls, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns,
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Floors
        };

        internal static Result Run(UIDocument ui,View view,DimensionType type,RouteChoice choice,DimWorkspace workspace)
        {
            if(choice.Action==RouteAction.Scan)
            {
                var filter=new Filter(e=>e is MEPCurve && RouteDim.IsPlanCurve(view,(MEPCurve)e));
                var last=RunScanLoop(prompt=>ScanAndPlace(ui,view,type,choice,filter,prompt));
                if(last==null)return Result.Cancelled;
                ui.Selection.SetElementIds(new[]{last});
                return Result.Succeeded;
            }

            var doc=view.Document;
            var notices=new List<string>();
            Mark anchor;
            if(choice.Cad)
            {
                var pick=ui.Selection.PickObject(ObjectType.PointOnElement,
                    new Filter(e=>e is ImportInstance && ((ImportInstance)e).IsLinked),
                    "Chọn một cạnh thẳng của CAD link làm mốc định vị");
                anchor=CadMark(view,(ImportInstance)doc.GetElement(pick.ElementId),pick);
            }
            else
            {
                var pick=ui.Selection.PickObject(ObjectType.Face,new Filter(e=>IsStructure(e) || e is RevitLinkInstance),
                    "Chọn mặt tường hoặc kết cấu làm mốc định vị");
                anchor=StructureMark(view,pick);
            }
            var selected=ui.Selection.PickObjects(ObjectType.Element,
                new Filter(e=>e is MEPCurve && RouteDim.IsPlanCurve(view,(MEPCurve)e)),
                "Chọn các ống cần định vị rồi bấm Finish");
            var chain=Build(view,selected.Select(r=>doc.GetElement(r.ElementId)).OfType<MEPCurve>(),anchor.Normal,anchor,notices);
            var point=Commands.PickDimensionPoint(ui,view,"Bấm vị trí đặt đường dim trên mặt bằng");
            var id=NativeDimensions.Create(doc,view,chain,point,type,false);
            ui.Selection.SetElementIds(new[]{id});
            if(notices.Count>0)workspace.Message("Dim tuyến",string.Join(Environment.NewLine,notices));
            return Result.Succeeded;
        }

        internal static ElementId RunScanLoop(Func<string,ElementId> scanAndPlace)
        {
            const string instruction="Quét vùng tiếp theo hoặc bấm Esc để thoát.";
            string prompt="Quét vùng chứa các tuyến cần dim. Bấm Esc để thoát.";
            ElementId last=null;
            while(true)
            {
                try
                {
                    last=scanAndPlace(prompt);
                    prompt="Đã đặt chuỗi dim. "+instruction;
                }
                catch(Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    // A cancelled rectangle or point pick ends the session. Earlier dimensions are committed.
                    return last;
                }
                catch(InvalidOperationException error)
                {
                    prompt=error.Message+" "+instruction;
                }
                catch(Autodesk.Revit.Exceptions.ApplicationException error)
                {
                    prompt=error.Message+" "+instruction;
                }
            }
        }

        static ElementId ScanAndPlace(UIDocument ui,View view,DimensionType type,RouteChoice choice,
            ISelectionFilter filter,string prompt)
        {
            var curves=ui.Selection.PickElementsByRectangle(filter,prompt).OfType<MEPCurve>().Where(c=>Marks.Axis(c)!=null).ToArray();
            var candidates=ScanChains(view,curves)
                .Select(c=>RouteDim.DetailRow(view,c,choice.OmitGapMm)).Where(c=>c!=null).ToArray();
            if(candidates.Length==0)
                throw new InvalidOperationException("Các mốc vừa quét nằm trong ngưỡng gộp.");
            var placement=new ScanPlacement(view,curves,candidates);
            var point=Commands.PickDimensionPoint(ui,view,
                "Rê chuột và bấm đặt dim. Trên/dưới đo ngang, trái/phải đo dọc khi có đủ hai phương. Esc để thoát.",
                ()=>ScanPreview.Open(ui,view,type,placement));
            return NativeDimensions.Create(view.Document,view,placement.At(point),point,type,false);
        }
        internal static Chain[] ScanChains(View view,IEnumerable<MEPCurve> curves)
        {
            var items=curves.Where(c=>c!=null && Marks.Axis(c)!=null).ToArray();
            var result=new List<Chain>();
            foreach(var axis in new[]{view.RightDirection,view.UpDirection})
            {
                var aligned=items.Where(c=>Math.Abs(Marks.Axis(c).Direction.DotProduct(axis))>.999999999).ToArray();
                if(aligned.Length>0)result.Add(RouteDim.FromEnds(view,aligned));
            }
            if(result.Count==0)
                throw new InvalidOperationException("Quét ít nhất một đoạn ống thẳng chạy theo X hoặc Y trên mặt bằng.");
            return result.ToArray();
        }

        static bool IsStructure(Element e)
        { return e!=null && e.Category!=null && Structure.Any(c=>e.Category.Id==new ElementId(c)); }

        internal static Mark StructureMark(View view,Reference reference)
        {
            var doc=view.Document;
            var owner=doc.GetElement(reference.ElementId);
            var link=owner as RevitLinkInstance;
            if(link!=null)
            {
                var linked=link.GetLinkDocument();
                owner=linked==null?null:linked.GetElement(reference.LinkedElementId);
            }
            if(!IsStructure(owner))throw new InvalidOperationException("Chọn một mặt phẳng của tường hoặc kết cấu Revit.");
            var mark=Marks.Face(doc,reference,false,"Mốc tường/kết cấu",useFaceOrigin:true);
            return new Mark(doc,reference,mark.Point,mark.Normal,mark.Label,null,true);
        }

        internal static Chain Build(View view,IEnumerable<MEPCurve> selected,XYZ direction,Mark anchor,IList<string> notices)
        {
            var marks=new List<Mark>();
            if(anchor!=null)marks.Add(anchor);
            var axis=Chain.ViewDirection(view,direction);
            foreach(var curve in selected.GroupBy(x=>x.Id).Select(g=>g.First()))
            {
                if(!RouteDim.IsPlanCurve(view,curve))continue;
                var mark=Marks.Center(view.Document,view,curve,axis);
                if(Math.Abs(mark.Normal.DotProduct(axis))<.999999999)
                {
                    notices.Add("Bỏ tuyến khác phương đo ["+curve.Id+"].");
                    continue;
                }
                if(marks.Any(m=>Math.Abs((m.Point-mark.Point).DotProduct(axis))<=Chain.Coincident))
                {
                    notices.Add("Dùng chung đường dóng cho tuyến trùng vị trí chiếu ["+curve.Id+"].");
                    continue;
                }
                marks.Add(mark);
            }
            if(marks.Count<2)
                throw new InvalidOperationException(anchor==null?
                    "Cần ít nhất hai tim tuyến khác vị trí và đúng phương X/Y đã chọn.":
                    "Cần ít nhất một tim ống song song với mốc định vị và ở vị trí khác mốc.");
            return new Chain(view,anchor==null?Mode.CenterCenter:Mode.GridCenter,marks,false);
        }

        internal sealed class CadLine
        {
            internal Reference Reference;
            internal XYZ A,B;
        }

        internal static IEnumerable<CadLine> CadLines(GeometryElement geometry,Transform transform)
        {
            if(geometry==null)yield break;
            foreach(var item in geometry)
            {
                var instance=item as GeometryInstance;
                if(instance!=null)
                {
                    foreach(var part in CadLines(instance.GetSymbolGeometry(),transform.Multiply(instance.Transform)))
                        yield return part;
                    continue;
                }
                var line=item as Line;
                if(line!=null && line.IsBound && line.Reference!=null)
                    yield return new CadLine{Reference=line.Reference,A=transform.OfPoint(line.GetEndPoint(0)),
                        B=transform.OfPoint(line.GetEndPoint(1))};
            }
        }

        internal static Mark CadMark(View view,ImportInstance cad,Reference reference)
        {
            var doc=view.Document;
            var key=reference.ConvertToStableRepresentation(doc);
            var lines=CadLines(cad.get_Geometry(new Options{View=view,ComputeReferences=true}),Transform.Identity);
            var match=lines.FirstOrDefault(x=>x.Reference.ConvertToStableRepresentation(doc)==key);
            if(match==null)
                throw new InvalidOperationException("Revit chưa trả tham chiếu kích thước của cạnh CAD đã chọn. Chọn một LINE thẳng của link hoặc mặt tường Revit.");
            var vector=(match.B-match.A).Normalize();
            if(Math.Abs(vector.DotProduct(view.ViewDirection))>.000001)
                throw new InvalidOperationException("Cạnh CAD không nằm theo mặt phẳng view.");
            return new Mark(doc,reference,match.A,view.ViewDirection.CrossProduct(vector),"Cạnh CAD link ["+cad.Id+"]",null,true);
        }
    }
}
