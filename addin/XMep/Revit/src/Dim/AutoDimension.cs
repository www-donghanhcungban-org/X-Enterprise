using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace XMEP.DimMEP
{
    internal enum Profile { DuctLayout, DuctFabrication, Branch, SprinklerGrid, SprinklerRows, GravityPipe, PressurePipe }

    internal sealed class Template
    {
        internal Profile Profile;
        internal DimensionType Style;
        internal ElementId PipeType, SystemType;
        internal HashSet<ElementId> Unions = new HashSet<ElementId>();
        internal Dictionary<ElementId,string> BranchRefs = new Dictionary<ElementId,string>();
        internal double PaperGap;
        internal bool Flanges, ShowLongitudinal, PickShopStrip;
        internal Mark Grid;
    }

    internal sealed class Proposal
    {
        internal readonly Chain Chain;
        internal readonly XYZ Base;
        internal readonly string Label;
        internal int Row=1, Side=1;
        internal bool Approved;
        internal string Warning, Existing, Attention;
        private readonly double? stationMin, stationMax;
        private double? pickedStation, paperOffset;
        internal bool HasPaperOffset { get { return paperOffset.HasValue; } }
        internal bool HasPickedStation { get { return pickedStation.HasValue; } }
        internal Proposal(View view, Chain chain, string label)
            : this(view,chain,label,null,null)
        { }
        internal Proposal(View view, Chain chain, string label, double? min, double? max)
        {
            Chain=chain;
            Label=label;
            var across=chain.Across(view);
            var transverse=chain.Marks.Where(m=>!m.IsAnchor).Select(m=>m.Point.DotProduct(across)).ToArray();
            Base=chain.Marks[0].Point + across*((transverse.Min()+transverse.Max())*.5-transverse[0]);
            stationMin=min;
            stationMax=max;
        }
        internal XYZ Point(View view, Template template)
        {
            var across=Chain.Across(view);
            var station=Side>0?stationMax:stationMin;
            double origin=pickedStation ?? station ?? Base.DotProduct(across);
            return Base+across*(origin-Base.DotProduct(across)+Side*PaperDistance(view.Scale,OffsetOnPaper(template)));
        }
        internal Proposal Part(View view, Chain chain, string label)
        { return new Proposal(view,chain,label,stationMin,stationMax){pickedStation=this.pickedStation}; }
        internal void SetShopStrip(View view,XYZ point)
        { pickedStation=point.DotProduct(Chain.Across(view)); }

        internal double OffsetOnPaper(Template template)
        { return paperOffset ?? (HasPickedStation ? Row-1 : Row)*template.PaperGap; }

        internal void SetPaperOffset(double millimeters)
        {
            if(double.IsNaN(millimeters) || double.IsInfinity(millimeters) || millimeters<0)
                throw new ArgumentOutOfRangeException("millimeters");
            paperOffset=millimeters;
        }

        internal void PlaceOnView(View view,XYZ point)
        {
            SetShopStrip(view,point);
            Row=1;
            paperOffset=null;
        }

        internal Proposal EditMark(View view,int index,Mark replacement)
        {
            if(index < -1 || index>=Chain.Marks.Length || (index<0 && replacement==null))
                throw new ArgumentOutOfRangeException("index");
            var marks=Chain.Marks.ToList();
            if(index<0) marks.Add(replacement);
            else
            {
                if(marks[index].IsAnchor && (replacement==null || !replacement.IsAnchor))
                    throw new InvalidOperationException("Chuỗi đo từ Grid cần giữ mốc Grid.");
                if(replacement==null) marks.RemoveAt(index);
                else marks[index]=replacement;
            }
            var chain=new Chain(view,Chain.Mode,marks,false);
            if(Math.Abs(chain.Direction.DotProduct(Chain.Direction))<.999999999)
                throw new InvalidOperationException("Mốc mới khác phương chuỗi dim.");
            return new Proposal(view,chain,Label,stationMin,stationMax)
            {
                pickedStation=this.pickedStation, paperOffset=this.paperOffset,
                Row=this.Row, Side=this.Side, Attention=this.Attention
            };
        }
        internal static double PaperDistance(int viewScale,double gapMm) { return gapMm * viewScale / Chain.Mm; }
    }

    internal sealed class Plan
    {
        internal readonly List<Proposal> Rows=new List<Proposal>();
        internal readonly List<string> Notices=new List<string>();
    }

    internal static class AutoPlan
    {
        internal static Plan Generate(View view, IEnumerable<Element> selected, Template template)
        {
            var result=new Plan();
            var doc=view.Document;
            var items=selected.Distinct(new ElementComparer()).ToArray();
            switch(template.Profile)
            {
                case Profile.DuctLayout:
                    var runs=DuctRuns(items.OfType<Duct>(),template);
                    ShopAcross(view,runs,template.Grid,result);
                    if(!template.ShowLongitudinal) break;
                    foreach(var run in runs)
                    {
                        var duct=run[0];
                        Attempt(result,Marks.Describe(duct),()=>{
                            var axis=Marks.Axis(duct);
                            if(axis==null) throw new InvalidOperationException("Cần trục ống gió thẳng.");
                            var along=axis.Direction;
                            var ends=run.SelectMany(x=>new[]{new {Duct=x, End=0},new {Duct=x,End=1}})
                                .OrderBy(x=>Marks.Axis(x.Duct).GetEndPoint(x.End).DotProduct(along)).ToArray();
                            var marks=new List<Mark> { EndFace(view,ends.First().Duct,ends.First().End),EndFace(view,ends.Last().Duct,ends.Last().End) };
                            var before=result.Notices.Count;
                            marks.AddRange(BranchMarks(view,run.Cast<MEPCurve>(),along,template,result));
                            Add(view,result,Mode.FaceLength,"Mốc dọc tuyến ("+run.Count+" đốt)",marks,true);
                            if(result.Notices.Count>before) result.Rows.Last().Attention="Xem cảnh báo mốc lấy nhánh của tuyến này.";
                        });
                    }
                    break;
                case Profile.DuctFabrication:
                    if(template.Flanges && template.BranchRefs.Count==0)
                    {
                        result.Notices.Add("Nhập ID kiểu và tên mặt bích đã duyệt, hoặc dùng Dim nhanh chọn hai mặt bích cụ thể.");
                        break;
                    }
                    foreach(var run in DuctRuns(items.OfType<Duct>(),template))
                    {
                        var all=new List<Mark>();
                        foreach(var duct in run) Attempt(result,Marks.Describe(duct),()=>{
                            var a=template.Flanges?EndFlange(view,duct,0,template):EndFace(view,duct,0);
                            var b=template.Flanges?EndFlange(view,duct,1,template):EndFace(view,duct,1);
                            all.Add(a);
                            all.Add(b);
                        });
                        if(all.Count!=2*run.Count)
                        {
                            result.Notices.Add("Bỏ toàn bộ chuỗi gia công có đốt thiếu mặt đầu ["+run[0].Id+"].");
                            continue;
                        }
                        var faceType=template.Flanges?"Mặt bích":"Mặt đầu";
                        Attempt(result,faceType+" từng đốt ["+run[0].Id+"]",()=>
                            Add(view,result,Mode.FaceLength,faceType+" từng đốt | "+run.Count+" đốt",all,true));
                    }
                    result.Notices.Add("Chiều dài trong chuỗi là khoảng cách mặt đầu và khe hình học. Chiều dài cắt cần dữ liệu chừa mí hoặc quy tắc gia công đã duyệt.");
                    break;
                case Profile.Branch:
                    foreach(var curve in items.OfType<MEPCurve>())
                    {
                        Attempt(result,Marks.Describe(curve),()=>Add(view,result,Mode.GridCenter,"Tim nhánh",new[]{template.Grid,Marks.Center(doc,view,curve,null)},false));
                        var axis=Marks.Axis(curve);
                        if(axis==null) continue;
                        var fittings=Marks.EndConnectors(curve).SelectMany(Marks.Connections).Select(c=>c.Owner)
                            .OfType<FamilyInstance>().Where(IsBranchFitting).Distinct(new ElementComparer()).Cast<FamilyInstance>().ToArray();
                        foreach(var fitting in fittings)
                        {
                            var main=Marks.EndConnectors(fitting).SelectMany(Marks.Connections).Where(c=>c.Owner.Id!=curve.Id).Select(c=>c.Owner)
                                .OfType<MEPCurve>().Where(c=>Marks.Axis(c)!=null &&
                                    Math.Abs(Marks.Axis(c).Direction.DotProduct(axis.Direction))<.999999).ToArray();
                            if(main.Length==0) continue;
                            var primary=main.OrderByDescending(c=>Marks.Axis(c).Length).ThenBy(c=>Marks.SortId(c.Id)).First();
                            var primaryAxis=Marks.Axis(primary);
                            if(!main.All(x=>Collinear(primaryAxis,Marks.Axis(x))))
                            {
                                result.Notices.Add("Chưa xác định được ống chính tại "+Marks.Describe(fitting)+".");
                                continue;
                            }
                            Attempt(result,Marks.Describe(fitting),()=>{
                                string name;
                                if(!template.BranchRefs.TryGetValue(fitting.GetTypeId(),out name))
                                    throw new InvalidOperationException("Cần tên tham chiếu tâm lấy nhánh đã duyệt.");
                                var tap=NamedBranch(view, fitting, primaryAxis.Direction, primary, name);
                                var end=new[]{EndFace(view,primary,0),EndFace(view,primary,1)}
                                    .OrderByDescending(m=>Math.Abs((m.Point-tap.Point).DotProduct(primaryAxis.Direction))).First();
                                Add(view,result,Mode.FaceLength,"Mốc lấy nhánh dọc ống chính",new[]{end,tap},false);
                            });
                        }
                    }
                    break;
                case Profile.SprinklerGrid:
                    foreach(var head in items.OfType<FamilyInstance>().Where(IsSprinkler))
                        Attempt(result,Marks.Describe(head),()=>Add(view,result,Mode.GridCenter,"Tim đầu phun",new[]{template.Grid,HeadMark(view,head,template.Grid.Normal)},false));
                    break;
                case Profile.SprinklerRows:
                    SprinklerRows(view,items.OfType<FamilyInstance>().Where(IsSprinkler),result);
                    break;
                case Profile.GravityPipe:
                case Profile.PressurePipe:
                    var pvc=items.OfType<Pipe>().Where(p=>p.GetTypeId()==template.PipeType && SystemId(p)==template.SystemType).ToArray();
                    foreach(var pipe in pvc)
                    {
                        Attempt(result,Marks.Describe(pipe),()=>Add(view,result,Mode.GridCenter,"Tim uPVC",new[]{template.Grid,Marks.Center(doc,view,pipe,null)},false));
                        var axis=Marks.Axis(pipe);
                        if(axis==null || Math.Abs(axis.Direction.DotProduct(view.ViewDirection))>.999999)
                        {
                            result.Notices.Add("Ống đứng / cong ["+pipe.Id+"] cần mốc định vị đã xác minh.");
                            continue;
                        }
                        if(template.Profile==Profile.GravityPipe) Attempt(result,Marks.Describe(pipe),()=>result.Notices.Add(Invert(view,pipe)));
                    }
                    var fixtures=pvc.SelectMany(p=>Marks.EndConnectors(p)).SelectMany(Marks.Connections).Select(c=>c.Owner)
                        .OfType<FamilyInstance>().GroupBy(f=>f.Id).Select(g=>g.First()).ToArray();
                    foreach(var f in fixtures)
                    {
                        string names;
                        if(!template.BranchRefs.TryGetValue(f.GetTypeId(),out names))
                        {
                            result.Notices.Add("uPVC: mẫu chưa có mốc tim được duyệt cho "+Marks.Describe(f)+".");
                            continue;
                        }
                        Attempt(result,Marks.Describe(f),()=>{
                            var marks=NamedPlanes(view,f,names).Where(m=>Parallel(m.Normal,template.Grid.Normal)).ToArray();
                            if(marks.Length!=1) throw new InvalidOperationException("Cần đúng một mốc tim phụ kiện đúng phương Grid.");
                            Add(view,result,Mode.GridCenter,"Tim phụ kiện uPVC",new[]{template.Grid,marks[0]},false);
                        });
                    }
                    result.Notices.Add(template.Profile==Profile.GravityPipe
                        ? "Các cao độ hiện ở bảng duyệt. Cần family nhãn đọc tham số đầu thấp / đầu cao và mốc cao độ dự án trước khi ghi nhãn lên view."
                        : "Cần mẫu chọn cao độ tim hoặc đáy ngoài. Chiều dài cắt cần độ sâu lắp và quy tắc gia công đã duyệt.");
                    break;
            }
            if(result.Rows.Count==0) result.Notices.Add("Vùng chọn chưa có dòng dim đủ điều kiện theo mẫu này.");
            return result;
        }

        sealed class ShopRun
        {
            internal Mark Center;
            internal double First, Last;
        }

        static void ShopAcross(View view,List<List<Duct>> runs,Mark grid,Plan result)
        {
            var pending=new List<ShopRun>();
            var along=view.ViewDirection.CrossProduct(Chain.ViewDirection(view,grid.Normal)).Normalize();
            foreach(var run in runs)
            {
                var duct=run[0];
                Attempt(result,Marks.Describe(duct),()=>{
                    var mark=Marks.Center(view.Document,view,duct,null);
                    if(!Parallel(mark.Normal,grid.Normal))
                        throw new InvalidOperationException("Tuyến khác phương Grid. Chọn Grid song song cho cụm này.");
                    var limits=run.Select(Marks.Axis).Where(l=>l!=null)
                        .SelectMany(l=>new[]{l.GetEndPoint(0),l.GetEndPoint(1)})
                        .Select(p=>p.DotProduct(along)).ToArray();
                    pending.Add(new ShopRun {Center=mark,First=limits.Min(),Last=limits.Max()});
                });
            }
            pending=pending.OrderBy(x=>x.First).ThenBy(x=>x.Last).ThenBy(x=>Marks.SortId(x.Center.Owner)).ToList();
            while(pending.Count>0)
            {
                var first=pending[0];
                pending.RemoveAt(0);
                double min=first.First,max=first.Last;
                var marks=new List<Mark>{grid,first.Center};
                foreach(var x in pending.ToArray())
                {
                    double lo=Math.Max(min,x.First),hi=Math.Min(max,x.Last);
                    if(hi-lo<=Chain.Coincident) continue;
                    min=lo;max=hi;marks.Add(x.Center);pending.Remove(x);
                }
                var references=new List<Mark>{grid};
                foreach(var m in marks.Skip(1))
                {
                    if(references.Any(x=>Math.Abs((m.Point-x.Point).DotProduct(grid.Normal))<=Chain.Coincident))
                    {result.Notices.Add(m.Label+" trùng vị trí chiếu với mốc trong chuỗi, dùng chung đường dóng.");continue;}
                    references.Add(m);
                }
                if(references.Count<2) continue;
                Attempt(result,"Chuỗi dim shop",()=>{
                    var chain=new Chain(view,Mode.GridCenter,references,false);
                    result.Rows.Add(new Proposal(view,chain,"Định vị shop · "+(references.Count-1)+" tim tuyến",min,max));
                });
            }
        }


        internal static ElementId SystemId(Pipe p)
        {
            var parameter=p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            return parameter==null ? ElementId.InvalidElementId : parameter.AsElementId();
        }

        private static Mark HeadMark(View view,FamilyInstance head,XYZ axis)
        {
            var t=head.GetTransform();
            if(new[]{t.BasisX,t.BasisY}.Any(n=>Math.Abs(n.Normalize().DotProduct(axis))>.999999999))
                return Marks.Center(view.Document,view,head,axis);
            var location=head.Location as LocationPoint;
            if(!IsSprinkler(head)||location==null||(location.Point-t.Origin).CrossProduct(view.ViewDirection).GetLength()>Chain.Coincident||
               Math.Abs(axis.DotProduct(view.ViewDirection))>1e-7)
                throw new InvalidOperationException("Điểm đặt lệch tâm trên mặt bằng.");
            var ports=Marks.EndConnectors(head).Where(c=>c.ConnectorType==ConnectorType.End).ToArray();
            if(ports.Length!=1 || (ports[0].Origin-t.Origin).CrossProduct(view.ViewDirection).GetLength()>.1/Chain.Mm)
                throw new InvalidOperationException("Cần một đầu nối trùng tâm đầu phun trên mặt bằng.");
            return new Mark(head,t.Origin,axis);
        }
        private static void SprinklerRows(View view, IEnumerable<FamilyInstance> heads, Plan result)
        {
            var rows=new List<List<Mark>>();
            foreach(var head in heads.OrderBy(h=>Marks.SortId(h.Id)))
            {
                var transform=head.GetTransform();
                foreach(var normal in new[]{transform.BasisX.Normalize(),transform.BasisY.Normalize()})
                    Attempt(result,Marks.Describe(head),()=>{
                        var mark=Marks.Center(view.Document,view,head,normal);
                        if(Math.Abs(mark.Normal.DotProduct(view.ViewDirection))>0.000001)
                            throw new InvalidOperationException("Tim đầu phun nằm ngoài phương mặt bằng.");
                        var across=view.ViewDirection.CrossProduct(mark.Normal).Normalize();
                        var row=rows.FirstOrDefault(g=>Math.Abs(g[0].Normal.DotProduct(mark.Normal))>.999999999 &&
                            g.All(m=>Math.Abs((m.Point-mark.Point).DotProduct(across))<=Chain.Coincident));
                        if(row==null) rows.Add(new List<Mark>{mark});
                        else row.Add(mark);
                    });
            }
            if(!rows.Any(r=>r.Count>=2))
            {
                foreach(var normal in new[]{view.RightDirection,view.UpDirection})
                foreach(var group in heads.GroupBy(h=>Math.Round(h.GetTransform().Origin.DotProduct(view.ViewDirection.CrossProduct(normal))/Chain.Coincident)))
                {
                    if(group.Count()<2) continue;
                    Attempt(result,"Hàng theo mặt bằng",()=>{
                        var aligned=group.Select(h=>HeadMark(view,h,normal)).ToList();
                        if(aligned.Any(m=>m.IsViewCenter))rows.Add(aligned);
                    });
                }
            }
            foreach(var row in rows)
            {
                if(row.Count<2) continue;
                Attempt(result,"Hàng đầu phun",()=>Add(view,result,Mode.CenterCenter,"Tim đầu phun cùng hàng",row,false));
            }
        }

        internal static List<List<Duct>> DuctRuns(IEnumerable<Duct> ducts,Template template)
        {
            var all=ducts.ToDictionary(e=>e.Id);
            var seen=new HashSet<ElementId>();
            var runs=new List<List<Duct>>();
            foreach(var first in all.Values.OrderBy(e=>Marks.SortId(e.Id)))
            {
                if(!seen.Add(first.Id)) continue;
                var run=new List<Duct>();
                var next=new Queue<Duct>(); next.Enqueue(first);
                while(next.Count>0)
                {
                    var current=next.Dequeue();
                    run.Add(current);
                    foreach(var pair in Marks.EndConnectors(current).Where(c=>c.ConnectorType==ConnectorType.End).SelectMany(
                        a=>AcrossJoint(a,template).Select(b=>new { From=a, To=b })))
                    {
                        Duct other;
                        if (!all.TryGetValue(pair.To.Owner.Id,out other) || seen.Contains(other.Id)) continue;
                        if(!Collinear(Marks.Axis(first),Marks.Axis(other)) || !SameSection(pair.From,pair.To)) continue;
                        seen.Add(other.Id);
                        next.Enqueue(other);
                    }
                }
                runs.Add(run);
            }
            return runs;
        }

        private static IEnumerable<Connector> AcrossJoint(Connector a,Template template)
        {
            foreach(var b in Marks.Connections(a))
            {
                if(b.Owner is Duct && b.ConnectorType==ConnectorType.End)
                {
                    if((a.Origin-b.Origin).GetLength()<=Chain.Coincident) yield return b;
                    continue;
                }
                var joint=b.Owner as FamilyInstance;
                if(joint==null || !template.Unions.Contains(joint.GetTypeId())) continue;
                var ports=Marks.EndConnectors(joint).ToArray();
                if(ports.Length!=2 || ports.Any(p=>p.ConnectorType!=ConnectorType.End)) continue;
                var exit=ports.SingleOrDefault(p=>p.Id!=b.Id);
                if(exit==null || !SameSection(a,b) || !SameSection(b,exit) ||
                    Math.Abs(b.CoordinateSystem.BasisZ.DotProduct(exit.CoordinateSystem.BasisZ))<.999999999) continue;
                foreach(var c in Marks.Connections(exit).Where(c=>c.Owner is Duct && c.ConnectorType==ConnectorType.End))
                    if((c.Origin-exit.Origin).GetLength()<=Chain.Coincident && (a.Origin-b.Origin).GetLength()<=Chain.Coincident)
                        yield return c;
            }
        }

        private static bool Collinear(Line a,Line b)
        {
            if(a==null || b==null || Math.Abs(a.Direction.DotProduct(b.Direction))<.999999999) return false;
            return (b.GetEndPoint(0)-a.GetEndPoint(0)).CrossProduct(a.Direction).GetLength()<=Chain.Coincident &&
                (b.GetEndPoint(1)-a.GetEndPoint(0)).CrossProduct(a.Direction).GetLength()<=Chain.Coincident;
        }

        private static bool SameSection(Connector a,Connector b)
        {
            if(a.Shape!=b.Shape) return false;
            if(a.Shape==ConnectorProfileType.Round) return Math.Abs(a.Radius-b.Radius)<=Chain.Coincident;
            if(a.Shape!=ConnectorProfileType.Rectangular && a.Shape!=ConnectorProfileType.Oval) return false;
            return Math.Abs(a.Width-b.Width)<=Chain.Coincident && Math.Abs(a.Height-b.Height)<=Chain.Coincident &&
                Math.Abs(a.CoordinateSystem.BasisX.DotProduct(b.CoordinateSystem.BasisX))>.999999999;
        }

        internal static Mark EndFace(View view, MEPCurve curve,int end)
        {
            var axis=Marks.Axis(curve);
            if(axis==null) throw new InvalidOperationException("Chưa có trục đoạn thẳng.");
            var geometry=curve.get_Geometry(new Options{View=view,ComputeReferences=true});
            var point=axis.GetEndPoint(end);
            PlanarFace[] Ends(GeometryElement geo)=>geo==null ? new PlanarFace[0] : geo.OfType<Solid>()
                .SelectMany(s=>s.Faces.Cast<Face>().OfType<PlanarFace>())
                .Where(f=>f.Reference!=null && Math.Abs(f.FaceNormal.DotProduct(axis.Direction))>.999999999 &&
                    Math.Abs((f.Origin-point).DotProduct(axis.Direction))<=.05/Chain.Mm)
                .GroupBy(f=>f.Reference.ConvertToStableRepresentation(view.Document)).Select(g=>g.First()).ToArray();
            var faces=Ends(geometry);
            // A plan can represent an MEP curve by a single symbolic line.
            // Never resolve ambiguous references by silently taking the first one.
            if(faces.Length==0 && !curve.IsHidden(view) && !view.GetCategoryHidden(curve.Category.Id))
                faces=Ends(curve.get_Geometry(new Options{DetailLevel=ViewDetailLevel.Fine,ComputeReferences=true}));
            if(faces.Length!=1)
                throw new InvalidOperationException("Cần đúng một mặt đầu thật ở đầu "+(end+1)+" của "+Marks.Describe(curve)+".");
            return new Mark(view.Document,faces[0].Reference,faces[0].Origin,faces[0].FaceNormal,"Mặt đầu "+(end+1)+" "+Marks.Describe(curve));
        }

        private static Mark EndFlange(View view,Duct duct,int end,Template template)
        {
            var axis=Marks.Axis(duct);
            if(axis==null) throw new InvalidOperationException("Cần trục thẳng tại "+Marks.Describe(duct));
            var p=axis.GetEndPoint(end);
            var connected=Marks.EndConnectors(duct).Where(c=>c.ConnectorType==ConnectorType.End && (c.Origin-p).GetLength()<=.05/Chain.Mm)
                .SelectMany(Marks.Connections).Select(x=>x.Owner).OfType<FamilyInstance>().Where(f=>template.BranchRefs.ContainsKey(f.GetTypeId()))
                .GroupBy(f=>f.Id).Select(g=>g.First()).ToArray();
            if(connected.Length!=1) throw new InvalidOperationException("Chưa xác định được một mặt bích đã cấu hình ở đầu "+(end+1)+".");
            var part=connected[0];
            var marks=NamedPlanes(view,part,template.BranchRefs[part.GetTypeId()],false).Where(m=>Parallel(m.Normal,axis.Direction))
                .Select(m=>new {Mark=m,Distance=Math.Abs((m.Point-p).DotProduct(axis.Direction))}).OrderBy(x=>x.Distance).ToArray();
            if(marks.Length==0 || (marks.Length>1 && marks[1].Distance-marks[0].Distance<=Chain.Coincident))
                throw new InvalidOperationException("Mốc mặt bích thiếu hoặc có nhiều mặt cùng gần đầu ống. "+Marks.Describe(part));
            return marks[0].Mark;
        }

        private static bool Parallel(XYZ a,XYZ b) { return Math.Abs(a.Normalize().DotProduct(b.Normalize()))>.999999999; }

        private static IEnumerable<Mark> NamedPlanes(View view,FamilyInstance f,string names,bool centers=true)
        {
            var transform=f.GetTransform();
            foreach(var name in names.Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()))
            {
                var reference=f.GetReferenceByName(name);
                if(reference==null) continue;
                var type=f.GetReferenceType(reference);
                XYZ normal;
                if(centers && type==FamilyInstanceReferenceType.CenterLeftRight) normal=transform.BasisX;
                else if(centers && type==FamilyInstanceReferenceType.CenterFrontBack) normal=transform.BasisY;
                else
                {
                    var plane=f.GetGeometryObjectFromReference(reference) as PlanarFace;
                    if(plane==null) continue;
                    yield return new Mark(view.Document,reference,transform.OfPoint(plane.Origin),transform.OfVector(plane.FaceNormal),
                        "Mặt "+name+" "+Marks.Describe(f));
                    continue;
                }
                yield return new Mark(view.Document,reference,transform.Origin,normal,"Tim "+name+" "+Marks.Describe(f));
            }
        }

        private static IEnumerable<Mark> BranchMarks(View view, IEnumerable<MEPCurve> run,XYZ direction,Template template,Plan result)
        {
            var route=run.ToArray();
            var seen=new HashSet<ElementId>();
            foreach(var curve in route)
            foreach(var fitting in Marks.EndConnectors(curve).SelectMany(Marks.Connections).Select(c=>c.Owner).OfType<FamilyInstance>())
            {
                if(!IsBranchFitting(fitting) || !seen.Add(fitting.Id)) continue;
                var branchPorts=Marks.EndConnectors(fitting).Where(c=>c.ConnectorType==ConnectorType.End &&
                    Math.Abs(c.CoordinateSystem.BasisZ.DotProduct(direction))<.999999).ToArray();
                if(!branchPorts.Any(p=>Marks.Connections(p).Any(c=>route.All(e=>e.Id!=c.Owner.Id))))
                {
                    result.Notices.Add("Chưa nối nhánh tại "+Marks.Describe(fitting)+".");
                    continue;
                }
                string name;
                if(!template.BranchRefs.TryGetValue(fitting.GetTypeId(),out name))
                {
                    result.Notices.Add("Thiếu tham chiếu tâm cổ trích/tê đã duyệt tại "+Marks.Describe(fitting)+".");
                    continue;
                }
                Mark mark=null;
                Attempt(result,Marks.Describe(fitting),()=>mark=NamedBranch(view,fitting,direction,curve,name));
                if(mark!=null) yield return mark;
            }
        }

        private static bool IsBranchFitting(FamilyInstance fitting)
        {
            var model=fitting.MEPModel as MechanicalFitting;
            if(model==null) return false;
            var part=model.PartType;
            return part==PartType.TapPerpendicular || part==PartType.TapAdjustable || part==PartType.Tee ||
                part==PartType.SpudAdjustable || part==PartType.SpudPerpendicular;
        }

        private static Mark NamedBranch(View view,FamilyInstance fitting,XYZ along,MEPCurve main,string name)
        {
            var connection=Marks.EndConnectors(main).Where(c=>Marks.Connections(c).Any(r=>r.Owner.Id==fitting.Id)).ToArray();
            if(connection.Length!=1) throw new InvalidOperationException("Chưa xác định được một điểm lấy nhánh trên ống chính.");
            var lateral=Marks.EndConnectors(fitting).Where(c=>c.ConnectorType==ConnectorType.End && !Parallel(c.CoordinateSystem.BasisZ,along) &&
                Marks.Connections(c).Any()).ToArray();
            if(lateral.Length!=1) throw new InvalidOperationException("Chưa xác định được một cổng nhánh đã nối.");
            var branch=lateral[0];
            var n=along.CrossProduct(branch.CoordinateSystem.BasisZ);
            var mainPoint=Marks.Axis(main).GetEndPoint(0);
            var m=branch.CoordinateSystem.BasisZ.CrossProduct(n).Normalize();
            var station=mainPoint+along*((branch.Origin-mainPoint).DotProduct(m)/along.DotProduct(m));
            if(Math.Abs((branch.Origin-station).DotProduct(n.Normalize()))>.05/Chain.Mm)
                throw new InvalidOperationException("Tim cổng nhánh lệch khỏi tim ống chính.");
            var candidates=NamedPlanes(view,fitting,name).Where(x=>Parallel(x.Normal,along) &&
                Math.Abs((x.Point-station).DotProduct(along))<=.05/Chain.Mm).ToArray();
            if(candidates.Length!=1) throw new InvalidOperationException("Chưa xác minh duy nhất mốc tâm tại giao hai trục cho tham chiếu "+name+".");
            return candidates[0];
        }

        private static bool IsSprinkler(FamilyInstance e)
        { return e.Category!=null && e.Category.Id==new ElementId(BuiltInCategory.OST_Sprinklers); }

        internal static string Invert(View view,Pipe pipe)
        {
            var axis=Marks.Axis(pipe);
            if(axis==null) throw new InvalidOperationException("Chưa có hai đầu đoạn thẳng.");
            var p0=axis.GetEndPoint(0);
            var p1=axis.GetEndPoint(1);
            var delta=p1-p0;
            var run=Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y);
            if(run<Chain.Coincident || Math.Abs(delta.Z)<Chain.Coincident)
                throw new InvalidOperationException("Chưa có hướng dốc cho đoạn này.");
            var ends=string.Join(" | ",Marks.EndConnectors(pipe).Where(c=>c.ConnectorType==ConnectorType.End).Select(c=>
            {
                var direction=(c.Origin-p0).GetLength()<(c.Origin-p1).GetLength()?1:2;
                var joined=Marks.Connections(c).Select(x=>x.Owner.Id.ToString()).Distinct().ToArray();
                return "đầu "+direction+" "+(joined.Length==0?"Chưa nối":"đấu ["+string.Join(", ",joined)+"]");
            }));
            var level=pipe.ReferenceLevel;
            var highEnd=delta.Z>0?2:1;
            var lowEnd=3-highEnd;
#if REVIT2022
            var elevations="Revit 2022 chưa có tham số đáy trong riêng cho hai đầu";
#else
            var lo=pipe.get_Parameter(BuiltInParameter.MEP_PIPE_LOWER_INVERT_ELEVATION);
            var hi=pipe.get_Parameter(BuiltInParameter.MEP_PIPE_UPPER_INVERT_ELEVATION);
            if(lo==null || hi==null || !lo.HasValue || !hi.HasValue || lo.StorageType!=StorageType.Double || hi.StorageType!=StorageType.Double)
                throw new InvalidOperationException("Thiếu tham số cao độ đáy trong đúng từng đầu.");
            if(Math.Abs((hi.AsDouble()-lo.AsDouble())-Math.Abs(delta.Z))*Chain.Mm>.1)
                throw new InvalidOperationException("Chênh cao đáy trong chưa khớp hai đầu trục.");
            var elevations="đầu "+highEnd+" "+hi.AsValueString()+" → đầu "+lowEnd+" "+lo.AsValueString();
#endif
            return "uPVC ["+pipe.Id+"] | level tham chiếu "+(level==null?"chưa có":level.Name+" ["+level.Id+"]")+
                " | "+elevations+" | dốc từ đầu "+highEnd+" về đầu "+lowEnd+" "+
                (Math.Abs(delta.Z)/run*100).ToString("0.###")+"% | "+ends;
        }

        private static void Attempt(Plan plan,string target,Action action)
        {
            try {action();}
            catch (Exception ex) {plan.Notices.Add(target+" • "+ex.Message);}
        }

        private static void Add(View view,Plan plan,Mode mode,string label,IEnumerable<Mark> marks,bool coalesce)
        {
            var chain=new Chain(view,mode,marks,coalesce);
            plan.Rows.Add(new Proposal(view,chain,label));
        }

        private sealed class ElementComparer : IEqualityComparer<Element>
        {
            public bool Equals(Element a,Element b) { return a.Id==b.Id; }
            public int GetHashCode(Element e) { return e.Id.GetHashCode(); }
        }
    }
}
