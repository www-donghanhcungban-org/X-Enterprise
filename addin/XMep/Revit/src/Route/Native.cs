using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace XMEP.BoLenh {
internal partial class Drain {
 internal sealed class RoutePick : ISelectionFilter {
    readonly int op; readonly ElementId prior;
    public RoutePick(int id,ElementId exclude){op=id;prior=exclude;}
    public bool AllowElement(Element e){
      if(e==null||e.Id==prior||e.Pinned||e.GroupId!=ElementId.InvalidElementId)return false;
      if(op==4||op==6)return e is FamilyInstance && e.Category?.Id.Number64()==(long)BuiltInCategory.OST_PipeFitting;
      if(e is Pipe)return true;
      if(prior!=null||op<25||op>30||!(e is FamilyInstance fi))return false;
      var ports=fi.MEPModel?.ConnectorManager?.Connectors;
      return ports!=null&&ports.Cast<Connector>().Any(c=>c.Domain==Domain.DomainPiping&&c.ConnectorType==ConnectorType.End&&!c.IsConnected&&c.PipeSystemType==PipeSystemType.Sanitary&&c.Shape==ConnectorProfileType.Round&&c.Direction!=FlowDirectionType.In);
    }
    public bool AllowReference(Reference r,XYZ p)=>false;
 }
 internal void NativeRun(UIApplication app,int id,Action<string> notice){
    var ui=app.ActiveUIDocument;
    Reference Pick(string label,ElementId prior=null){notice(label);return ui.Selection.PickObject(ObjectType.Element,new RoutePick(id,prior),label+" · Esc để dừng");}
    while(true){
        bool incoming=WaterFlow.BranchFirst(id);
        var a=Pick(incoming?(id>=25&&id<=30?"① Chọn thiết bị hoặc đầu ống chờ":id==33||id==35?"① Chọn chân trục thoát":"① Chọn đầu nhánh chảy vào ống gom"):id==4||id==6?"Chọn cút 90°":id==7?"Chọn đoạn giữa hai cút 45°":
            id==36||id==37?"Chọn vị trí cửa thăm":id==2||id==5?"Chọn đầu ống thứ nhất":
            id>=17&&id<=18?"Chọn trục thoát":"Chọn ống chính tại phía thoát");
        Reference b=null;
        if(id!=4&&id!=6&&id!=7&&id<36)
            b=Pick(incoming?"② Chọn ống gom phía nước thoát":id>=11&&id<=18?"Chọn ống thông hơi":id==2||id==5?"② Chọn đầu ống thứ hai":"② Chọn đầu ống nhánh",a.ElementId);
        WaterFlow.Roles(incoming,a,b,out var mainHit,out var branchHit);
        Native(id,doc.GetElement(mainHit),mainHit.GlobalPoint,branchHit==null?null:doc.GetElement(branchHit),branchHit?.GlobalPoint);
        notice("Đã nối · Chọn tiếp hoặc Esc.");
    }
 }
 internal void Native(int id,Element first,XYZ x,Element second,XYZ y){
    Need(first!=null&&first.Id!=second?.Id,"Chọn hai đối tượng khác nhau.");
    foreach(var e in new[]{first,second}.Where(k=>k!=null))
        Need(!e.Pinned&&e.GroupId==ElementId.InvalidElementId,"Đối tượng đang ghim hoặc nằm trong nhóm.");
    if(id==4||id==6||id==7){Rebuild(first,id);return;}
    var main=first as Pipe;
    Need(main!=null,"Cần chọn đúng ống gom.");
    if(id==36||id==37){Cleanout(main,x,id==37);return;}
    var branch=second as Pipe;
    if(id>=25&&id<=30&&second is FamilyInstance fixture){
        var port=fixture.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
          .Where(c=>c.Domain==Domain.DomainPiping&&c.ConnectorType==ConnectorType.End&&!c.IsConnected&&
             c.PipeSystemType==PipeSystemType.Sanitary&&c.Shape==ConnectorProfileType.Round&&c.Direction!=FlowDirectionType.In)
          .OrderBy(c=>c.Origin.DistanceTo(y)).FirstOrDefault();
        Need(port!=null,"Thiết bị cần đầu thoát Sanitary trống hướng Out hoặc hai chiều.");
        var origin=port.Origin;var dir=port.CoordinateSystem.BasisZ;
        using(var tg=new TransactionGroup(doc,"X-MEP · Đấu thiết bị")){
            tg.Start();
            try{
                var end=origin+dir*Math.Max(6*port.Radius,.65);
                Tx(()=>{
                  branch=Segment(main,origin,end);
                  branch.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(port.Radius*2);
                  doc.Regenerate();Near(branch,origin).ConnectTo(port);
                });
                BranchRoute(id,main,x,branch,end);
                Need(port.IsConnected,"Mất đầu nối thiết bị.");
                tg.Assimilate();
            }catch{if(tg.GetStatus()==TransactionStatus.Started)tg.RollBack();throw;}
        }
        return;
    }
    Need(branch!=null,"Chọn thêm một ống.");
    if(id==2||id==5){Corner(main,branch,id==5,null);return;}
    if(id>=11&&id<=18){Vent(id,main,x,branch,y);return;}
    BranchRoute(id,main,x,branch,y);
 }
 static XYZ Far(Pipe p,XYZ pt){var near=Near(p,pt).Origin;return Ends(p).OrderByDescending(k=>k.Origin.DistanceTo(near)).First().Origin;}
 static XYZ Along(Pipe p,XYZ pt){
    var l=L(p);return l.GetEndPoint(0)+l.Direction*(pt-l.GetEndPoint(0)).DotProduct(l.Direction);
 }
 static XYZ Inside(Pipe p,XYZ pt){
    var pos=Along(p,pt);var l=L(p);
    Need((pos-l.GetEndPoint(0)).DotProduct(l.GetEndPoint(1)-pos)>0,"Điểm đấu nằm ngoài đoạn chính.");
    return pos;
 }
 static XYZ CrossPoint(Pipe a,Pipe b){
    var p=L(a).GetEndPoint(0);var q=L(b).GetEndPoint(0);
    var u=L(a).Direction;var v=L(b).Direction;var n=u.CrossProduct(v);
    Need(n.GetLength()>.01,"Hai ống song song.");
    return p+u*((q-p).CrossProduct(v).DotProduct(n)/n.DotProduct(n));
 }
 void Rebuild(Element item,int id){
    var removed=new List<Element>();
    if(id==7){
        var mid=item as Pipe;Need(mid!=null,"Chọn ống ngắn ở giữa.");
        removed.Add(mid);
        removed.AddRange(Ends(mid).Select(c=>Mate(c)?.Owner));
    }else removed.Add(item);
    foreach(var f in removed.Skip(id==7?1:0)){
        Need(f is FamilyInstance&&f.Category.Id.Number64()==(long)BuiltInCategory.OST_PipeFitting&&Ends(f).Length==2,"Cần cút ống.");
        var k=Ends(f);Need(Math.Abs(k[0].CoordinateSystem.BasisZ.DotProduct(k[1].CoordinateSystem.BasisZ)+(id==7?.70710678:0))<.04,"Sai góc cút.");
    }
    var ids=new HashSet<ElementId>(removed.Select(e=>e.Id));
    var outside=removed.SelectMany(Ends).Select(Mate).Where(k=>k!=null&&!ids.Contains(k.Owner.Id)).Select(k=>k.Owner).OfType<Pipe>().ToArray();
    Need(outside.Length==2&&outside[0].Id!=outside[1].Id,"Hai đầu phải nối với hai ống.");
    Corner(outside[0],outside[1],id!=4,removed);
 }
 void Corner(Pipe a,Pipe b,bool trap,List<Element> remove){
    if(trap&&Math.Abs(L(b).Direction.Z)>Math.Abs(L(a).Direction.Z)){var tmp=a;a=b;b=tmp;}
    Need(Sys(a)==Sys(b)&&Math.Abs(L(a).Direction.DotProduct(L(b).Direction))<.04,"Hai ống phải cùng hệ và vuông góc.");
    var c=CrossPoint(a,b);
    Need(Along(b,c).DistanceTo(c)<.001,"Tim hai ống không giao nhau.");
    var x=Near(a,c).Origin;var y=Near(b,c).Origin;
    var ax=Far(a,x);var by=Far(b,y);
    var u=(ax-c).Normalize();var v=(by-c).Normalize();
    var s=Math.Max(.5,Math.Max(D(a),D(b))*3.5);
    if(trap)Need(u.Z>.99,"Xi phông cần một ống đứng từ trên xuống.");
    var nodes=trap?new[]{c-u*s,c-u*s+v*s,c+v*s}:new[]{c+u*s,c+v*s};
    var made=new List<Element>{a,b};
    var ids=remove==null?new HashSet<ElementId>():new HashSet<ElementId>(remove.Select(t=>t.Id));
    var existing=new[]{Near(a,ax),Near(b,by)}.Select(t=>Mate(t)?.Owner.Id).ToArray();
    Guard(()=>{
        if(remove!=null){
            Need(remove.Concat(new Element[]{a,b}).All(t=>!t.Pinned&&t.GroupId==ElementId.InvalidElementId),"Có phần tử bị khóa.");
            Need(new[]{Near(a,x),Near(b,y)}.All(t=>Mate(t)!=null&&ids.Contains(Mate(t).Owner.Id)),"Không xác định được cút cần đổi.");
            var allowed=new HashSet<ElementId>(ids);
            foreach(var e in remove)foreach(var i in e.GetDependentElements(null)){
                var cat=doc.GetElement(i)?.Category?.Id.Number64();
                if(cat==(long)BuiltInCategory.OST_PipeFittingCenterLine||cat==(long)BuiltInCategory.OST_PipeCurvesCenterLine)allowed.Add(i);
            }
            Need(doc.Delete(ids).All(allowed.Contains),"Cụm có đối tượng phụ thuộc.");doc.Regenerate();
        }
        MoveEnd(a,x,nodes.First());MoveEnd(b,y,nodes.Last());doc.Regenerate();
        Chain(a,b,b,nodes,made);
    },()=>{
        Verify(made,new[]{ax,by});
        Need(existing.SequenceEqual(new[]{Near(a,ax),Near(b,by)}.Select(t=>Mate(t)?.Owner.Id)),"Mất kết nối ngoài.");
    });
 }
 void Chain(Pipe left,Pipe right,Pipe sample,XYZ[] pts,List<Element> parts){
    var prev=left;
    for(int i=0;i<pts.Length;i++){
        Pipe next=right;
        if(i+1<pts.Length){next=Segment(sample,pts[i],pts[i+1]);parts.Add(next);doc.Regenerate();}
        parts.Add(Bend(prev,next,pts[i]));prev=next;
    }
 }
 void Fork(Pipe main,Pipe arm,XYZ point,List<Element> parts){
    var p=Inside(main,point);
    Need(p.DistanceTo(point)<.001,"Lệch tim tại điểm rẽ.");
    var other=Break(main,p);
    parts.Add(other);
    var fitting=Junction(main,other,arm,p);
    doc.Regenerate();
    Need(fitting!=null,"Thiếu phụ kiện rẽ phù hợp với góc và đường kính.");
    parts.Add(fitting);
 }
 void Cleanout(Pipe p,XYZ pick,bool stack){
    var u=L(p).Direction;
    Need(stack?Math.Abs(u.Z)>.999:Math.Abs(u.Z)<.12,"Chọn đúng hướng ống.");
    var side=stack?Flat(doc.ActiveView?.RightDirection??XYZ.BasisX).Normalize():Z;
    if(stack?u.Z<0:u.Z<0||u.DotProduct(pick-L(p).Evaluate(.5,true))<0&&Math.Abs(u.Z)<.00001)u=-u;
    var start=Inside(p,pick);
    var end=start+(u+side).Normalize()*Math.Max(4*D(p),.8);
    PrepareWye(p,p,end-start);var outer=Ends(p).Select(t=>t.Origin).ToArray();var parts=new List<Element>{p};
    Guard(()=>{
        var arm=Segment(p,start,end);parts.Add(arm);doc.Regenerate();
        Fork(p,arm,start,parts);
        PlumbingUtils.PlaceCapOnOpenEnds(doc,arm.Id,ElementId.InvalidElementId);doc.Regenerate();
        var cap=Mate(Near(arm,end))?.Owner as FamilyInstance;
        Need(cap!=null&&Ends(cap).Length==1,"Cần nắp bịt phù hợp trong Routing Preferences.");parts.Add(cap);
    },()=>Verify(parts,outer),p);
 }
 void Vent(int id,Pipe lower,XYZ x,Pipe upper,XYZ y){
    var stack=id>=17;var doubleT=id>=14&&id!=18;
    var topLine=L(upper);
    int movingIndex=topLine.GetEndPoint(0).DistanceTo(y)<=topLine.GetEndPoint(1).DistanceTo(y)?0:1;
    var movingTop=topLine.GetEndPoint(movingIndex);
    var fixedTop=topLine.GetEndPoint(1-movingIndex);
    Need(stack?Math.Abs(L(lower).Direction.Z)>.999&&Math.Abs(L(upper).Direction.Z)>.999:
        Math.Abs(L(lower).Direction.Z)<.12&&Math.Abs(L(upper).Direction.Z)<.12,"Chọn đúng hướng hai ống.");
    var s=Math.Max(.6,3.5*Math.Max(D(lower),D(upper)));
    var a=Inside(lower,x);var b=Inside(upper,y);
    var pts=new List<XYZ>();
    if(stack){
        var gap=Flat(b-a).GetLength();
        Need(gap>.05,"Hai trục trùng tim.");
        if(id==18)a=Ends(lower).OrderByDescending(k=>k.Origin.Z).First().Origin;
        b=Inside(upper,a+gap*Z);
        doubleT=true;
    }else{
        var u=Flat(L(lower).Direction).Normalize();var v=Flat(L(upper).Direction).Normalize();
        if((fixedTop-y).DotProduct(v)<0)v=-v;
        if(id==11||id==14){
            if(Math.Abs(u.DotProduct(v))<.9999){
                var n=u.CrossProduct(v);
                a=Inside(lower,a+u*((b-a).CrossProduct(v).DotProduct(n)/n.DotProduct(n)));
            }

            b=InsideOrExtended(upper,a);
            Need(Flat(a-b).GetLength()<.001,"Hai tim cần giao nhau trên mặt bằng.");
        }else if(id==12||id==15){
            b=InsideOrExtended(upper,a);
            Need(Flat(b-a).GetLength()>s,"Cần thêm khoảng lệch ngang.");
            pts.Add(new XYZ(a.X,a.Y,b.Z));
        }else if(id==13){
            b=InsideOrExtended(upper,a);
            var horizontal=Flat(b-a);
            Need(horizontal.GetLength()>s,"Cần thêm khoảng lệch ngang.");
            pts.Add(new XYZ(a.X,a.Y,b.Z-horizontal.GetLength()));
        }else{
            b=Inside(upper,y);var span=Flat(b-a).GetLength();
            Need(span>.05&&b.Z-a.Z>span+.05,"Thiếu chiều cao cho cút 45°.");
            pts.Add(a+Z*(b.Z-a.Z-span));
        }
        Need(b.Z>a.Z+.05&&(pts.Count==0||pts[0].Z>a.Z+.05),"Ống thông hơi phải nằm trên nhánh.");
    }
    var lowerT=id!=18;
    var outside=new List<XYZ>();
    if(lowerT)outside.AddRange(Ends(lower).Select(t=>t.Origin));else outside.Add(Far(lower,a));
    if(doubleT)outside.AddRange(Ends(upper).Select(t=>t.Origin));else outside.Add(fixedTop);
    var parts=new List<Element>{lower,upper};
    pts.Insert(0,a);pts.Add(b);
    if(lowerT)PrepareWye(lower,upper,pts[1]-a);
    if(doubleT)PrepareWye(upper,upper,pts[pts.Count-2]-b);
    Guard(()=>{
        if(!doubleT)MoveEnd(upper,movingTop,b);
        var pipes=new List<Pipe>();
        for(int i=1;i<pts.Count;i++)pipes.Add(Segment(upper,pts[i-1],pts[i]));
        parts.AddRange(pipes);doc.Regenerate();
        if(lowerT)Fork(lower,pipes.First(),a,parts);else parts.Add(Bend(lower,pipes.First(),a));
        for(int i=1;i<pipes.Count;i++)parts.Add(Bend(pipes[i-1],pipes[i],pts[i]));
        if(doubleT)Fork(upper,pipes.Last(),b,parts);else parts.Add(Bend(upper,pipes.Last(),b));
    },()=>Verify(parts,outside.ToArray()),lower,upper);
 }
 static XYZ InsideOrExtended(Pipe p,XYZ q){
    var a=L(p).GetEndPoint(0);var v=L(p).Direction;
    return a+v*(Flat(q-a).DotProduct(Flat(v))/Flat(v).DotProduct(Flat(v)));
 }
 void BranchRoute(int id,Pipe main,XYZ pick,Pipe branch,XYZ endPick){
    Need(Math.Abs(L(main).Direction.Z)<.12,"Ống gom phải nằm ngang hoặc có độ dốc nhẹ.");
    Need(D(main)+.0001>=D(branch),"Nhánh lớn hơn ống gom.");
    Need(Sys(main)==Sys(branch),"Chọn cùng hệ thoát nước.");
    var near=Near(branch,endPick).Origin;var far=Far(branch,endPick);
    var u=Flat(L(main).Direction).Normalize();
    var proj=InsideOrExtended(main,near);
    u=WaterFlow.Upstream(L(main).Direction,pick,proj);
    var s=Math.Max(3.5*D(main),.8);
    XYZ joint;
    var pts=new List<XYZ>();
    if(id>=19&&id<=24){
        var v=Flat(far-near).Normalize();
        Need(Math.Abs(u.DotProduct(v))<.02&&Math.Abs(L(branch).Direction.Z)<.12,"Nhánh cần vuông góc với ống chính trên mặt bằng.");
        var center=InsideOrExtended(main,far);
        var h=Along(branch,center).Z-center.Z;
        Need(h>=-.001,"Nhánh nằm dưới ống gom, không thể thoát tự chảy.");
        var z=Z;
        var n=(id-19)/2+1;bool alt=id%2==0;
        var legs=new List<XYZ>();
        if(n==1){
            var run=alt?Math.Max(s*1.6,(near-center).DotProduct(v)):s;
            legs.Add((u+v)*run);
        }else{
            double sin=alt?1/Math.Sqrt(2):0,cos=Math.Sqrt(1-sin*sin);
            var first=(u+sin*v+cos*z).Normalize();
            if(n==2){
                var t=Math.Sqrt(.5);var k=1-sin*t;
                var dx=(k-cos*Math.Sqrt(Math.Max(0,.5*(1+cos*cos)-k*k)))/(1+cos*cos);
                var middle=dx*u+t*v+Math.Sqrt(.5-dx*dx)*z;
                var scale=Math.Abs(h)/(Math.Abs(first.Z)+Math.Abs(middle.Z));
                Need(scale>1.5*D(branch),"Thiếu cao độ cho hai cút 45°.");
                legs.Add(first*scale);legs.Add(middle*scale);
            }else{
                Need(Math.Abs(h)>1.5*D(branch),"Thiếu cao độ cho ba cút 45°.");
                legs.Add(first*(Math.Abs(h)/cos*Math.Sqrt(2)));legs.Add(u*s);legs.Add((u+v)*s);
            }
        }
        joint=Inside(main,center-u*legs.Sum(t=>t.DotProduct(u)));
        var pt=joint;
        foreach(var leg in legs){pt+=leg;pts.Add(pt);}
        var target=InsideOrExtended(branch,pt);
        Need(Math.Abs(target.Z-pt.Z)<Math.Max(.01,s*.07),"Cao độ hai nhánh không phù hợp với số cút đã chọn.");
        pts[pts.Count-1]=target;
    }else{
        var drop=Math.Abs(L(branch).Direction.Z)>.999;
        Need(drop||id>=25&&id<=27,"Chọn ống đứng đi xuống hoặc đầu thoát đứng.");
        var v=Flat(near-proj);double span=v.GetLength();
        int mode=id<=10?id-8:id<=30?(id-25)%3:id-33;
        Need(mode>=0&&mode<=2,"Kiểu nối không hợp lệ.");
        var dir=span>.001?v.Normalize():Z.CrossProduct(u);
        var length=Math.Max(3*s,span);
        if(span<.001){
            Need(mode!=0,"Đấu 45° cần khoảng lệch ngang đến tim ống gom.");
            joint=Inside(main,proj-u*(mode==2?2*s:s));
            pts.Add(proj+Z*s);
            if(mode==2){pts.Insert(0,joint+u*s+Z*s);pts[1]=new XYZ(proj.X,proj.Y,pts[0].Z);}
        }else{
            var dx=mode==0?span:Math.Min(s,span*.5);
            joint=Inside(main,proj-u*dx);
            var basePt=new XYZ(near.X,near.Y,joint.Z);
            if(mode==1)pts.Add(joint+(u+dir)*Math.Min(s,span*.5));
            if(mode==2){joint=Inside(main,proj-u*(span+length));pts.Add(joint+(u+dir)*span);}
            pts.Add(basePt);
        }
        if(!drop){

            var last=pts.Last();
            Need((Along(branch,last)-last).CrossProduct(Z).GetLength()<.001,"Đầu chờ phải nằm trên mặt phẳng đứng qua điểm đấu.");
            pts.Add(Along(branch,last));
        }else if(id<=10){
            var bottom=pts.Last();
            var approach=Flat(bottom-(pts.Count>1?pts[pts.Count-2]:joint)).Normalize();
            Need(approach.GetLength()>.99,"Thiếu hướng đặt xi phông.");
            pts[pts.Count-1]=bottom-approach*s;
            pts.Add(bottom-approach*s-Z*s);pts.Add(bottom-Z*s);
        }
    }
    var parts=new List<Element>{main,branch};
    PrepareWye(main,branch,pts[0]-joint);
    var outer=Ends(main).Select(t=>t.Origin).Append(far).ToArray();
    GuardCore(()=>{
        MoveEnd(branch,near,pts.Last());
        var leg=Segment(branch,joint,pts.First());parts.Add(leg);doc.Regenerate();
        Fork(main,leg,joint,parts);
        Chain(leg,branch,branch,pts.ToArray(),parts);
    },()=>Verify(parts,outer),id>=19&&id<=24?parts:null,main,branch);
 }
}}
