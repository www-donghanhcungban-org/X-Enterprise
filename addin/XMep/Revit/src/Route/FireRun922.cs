using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
namespace XMEP.BoLenh {
public sealed partial class Command {
 internal static string FireRun(UIDocument ui,FireInput a){
 var d=ui.Document;
 bool Main(Element e)=>e is Pipe && Model.FireType(e);
 var main=(Pipe)d.GetElement(Pick(ui,Main,"Chọn ống chính PCCC").ElementId);
 var axis=Model.FireAxis(main);
 var targets=new List<Element>();
 if(a.Kind==3)targets.Add(d.GetElement(Pick(ui,e=>Main(e)&&e.Id!=main.Id,"Chọn ống nhánh PCCC").ElementId));
 else if(a.Kind>=4)targets.Add(d.GetElement(Pick(ui,e=>e is FamilyInstance fi&&System.Text.RegularExpressions.Regex.IsMatch(fi.Symbol.FamilyName+" "+fi.Name,@"(?i)cabinet|FHC|FHR|họng|tủ|tu chua|hose reel")&&Model.FirePorts(e).Any(),"Chọn tủ chữa cháy").ElementId));
 else if(a.Auto){
 foreach(var e in new FilteredElementCollector(d,d.ActiveView.Id).OfCategory(BuiltInCategory.OST_Sprinklers).WhereElementIsNotElementType()){
 var port=Model.FirePorts(e).FirstOrDefault(x=>!x.IsConnected&&Model.HeadDirection(x,a.Kind));
 if(port==null)continue;
 var p=port.Origin;var q=Model.FireFoot(axis,p);if(q==null&&(a.Code==0||a.Code==3||a.Code==4))q=axis.Project(p)?.XYZPoint;
 if(q!=null&&(a.Code!=3||(q-new XYZ(p.X,p.Y,q.Z)).GetLength()<.00033)&&(q-new XYZ(p.X,p.Y,q.Z)).GetLength()<=Model.Feet(a.Radius)&&Math.Abs(q.Z-p.Z)<=Model.Feet(a.Radius)&&(p.Z-q.Z)*(a.Kind==0?1:-1)>0)targets.Add(e);
 }}else targets.AddRange(Many(ui,e=>e.Category?.Id.Value==(long)BuiltInCategory.OST_Sprinklers,"Chọn đầu phun",false));
 if(targets.Count==0)throw new InvalidOperationException("Không có đầu phun trống đúng hướng trong phạm vi tìm.");
 if(targets.Count>100)throw new InvalidOperationException("Hơn 100 đầu phun. Giảm bán kính hoặc chọn thủ công.");
 ElementId flex=null;
 if(a.Kind==2){
 var ts=new FilteredElementCollector(d).OfClass(typeof(FlexPipeType)).Cast<FlexPipeType>().ToArray();
 if(ts.Length==0)throw new InvalidOperationException("Dự án chưa có kiểu ống mềm.");
 int i=ts.Length==1?0:Dialogs.Choose(ui.Application.MainWindowHandle,"Chọn ống mềm chữa cháy",ts.Select(x=>x.Name).ToArray());
 if(i<0||i>=ts.Length)throw new OperationCanceledException();flex=ts[i].Id;}
 int n=0;var errors=new List<string>();var hosts=new List<ElementId>{main.Id};
 using(var g=new TransactionGroup(d,"X-MEP · "+FirePanel.Labels[a.Kind])){
 g.Start();
 foreach(var target in targets){
 try{Model.FireOne(d,hosts,target,a,flex);n++;}
 catch(Exception ex){errors.Add(target.Id+" · "+ex.Message);}
 }
 if(n==0)g.RollBack();else if(g.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit đã hoàn tác nhóm nối.");
 }
 return "Đã nối "+n+"/"+targets.Count+(errors.Count>0?". Chưa nối "+string.Join(" · ",errors.Take(3)):"");
 }
}
internal static partial class Model {
 internal static IEnumerable<Connector> FirePorts(Element e)=>Ends(e).Where(c=>c.Domain==Domain.DomainPiping&&c.Shape==ConnectorProfileType.Round&&(c.PipeSystemType.ToString().StartsWith("Fire")||c.PipeSystemType==PipeSystemType.UndefinedSystemType));
 internal static bool HeadDirection(Connector c,int k)=>c.CoordinateSystem.BasisZ.Z*(k==0?-1:1)>.9999;
 internal static Line FireAxis(Pipe p){
 var l=(p.Location as LocationCurve)?.Curve as Line;
 if(l==null||Math.Abs(l.Direction.Z)>0.00003||!FireType(p))throw new InvalidOperationException("Cần đoạn ống PCCC thẳng nằm ngang.");
 return l;}
 internal static XYZ FireFoot(Line l,XYZ p){
 var x=l.GetEndPoint(0);double t=(p-x).DotProduct(l.Direction);
 return t>Feet(20)&&t<l.Length-Feet(20)?x+l.Direction*t:null;}
 internal static void FireOne(Document d,List<ElementId> ids,Element target,FireInput a,ElementId flex){
 var hosts=new List<ElementId>(ids);var created=new List<ElementId>();
 var main=(Pipe)d.GetElement(ids[0]);var dir=FireAxis(main).Direction;
 ElementId Sys(Pipe p)=>p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
 var sys=Sys(main);var typ=main.GetTypeId();var level=main.ReferenceLevel.Id;
 var fixedPorts=new List<(ElementId id,int port,XYZ pos)>();
 var check=new List<(ElementId id,int port,XYZ pos,ElementId other)>();
 foreach(var id in ids.Concat(new[]{target.Id})){
 foreach(var c in Physical(d.GetElement(id)))foreach(var m in Connected(c))check.Add((m.Owner.Id,m.Id,m.Origin,id));}
 bool Linked(Connector c,Connector m){
 if(m.Origin.DistanceTo(c.Origin)<PositionTolerance)return true;
 if(m.ConnectorType!=ConnectorType.Curve||!(m.Owner is Pipe host))return false;
 var delta=c.Origin-m.Origin;
 var outer=host.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble()??0;
 return outer>0&&Math.Abs(delta.DotProduct(FireAxis(host).Direction))<PositionTolerance&&Math.Abs(delta.GetLength()-outer/2)<PositionTolerance;
 }
 Action extra=()=>{};void Verify(){extra();
 foreach(var t in fixedPorts){
 var c=Ends(d.GetElement(t.id)).Single(x=>x.Id==t.port);
 if(c.Origin.DistanceTo(t.pos)>PositionTolerance||!Connected(c).Any())throw new InvalidOperationException("Đầu thiết bị dịch hoặc hở.");}
 foreach(var t in check){
 var c=Physical(d.GetElement(t.id)).Single(x=>x.Id==t.port);
 if(c.Origin.DistanceTo(t.pos)>PositionTolerance||!Connected(c).Any(x=>x.Owner.Id==t.other||hosts.Contains(x.Owner.Id)))throw new InvalidOperationException("Thay đổi nhánh hiện hữu.");}
 foreach(var id in created){
 var e=d.GetElement(id);
 if(e==null||Ends(e).Count()<2||Ends(e).Any(c=>!Connected(c).Any(m=>Linked(c,m))))throw new InvalidOperationException("Chưa nối kín tại "+id);
 if(e is Pipe&&e.GetTypeId()!=typ)throw new InvalidOperationException("Sai kiểu ống.");if(e is MEPCurve mc&&Math.Abs(mc.Diameter-Feet(a.Diameter))>PositionTolerance)throw new InvalidOperationException("Sai đường kính nhánh.");}
 }
 Pipe Segment(XYZ u,XYZ v){
 if(u.DistanceTo(v)<Feet(10))throw new InvalidOperationException("Không đủ chiều dài lắp phụ kiện.");
 var p=Pipe.Create(d,sys,typ,level,u,v);created.Add(p.Id);
 p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(Feet(a.Diameter));d.Regenerate();return p;}
 Connector At(Element p,XYZ q)=>Nearest(Ends(p),q,true);
 void Join(Pipe p,Pipe b,XYZ q){
 if(p.PipeType.RoutingPreferenceManager.PreferredJunctionType==PreferredJunctionType.Tap){
 var tap=d.Create.NewTakeoffFitting(At(b,q),p);created.Add(tap.Id);
 }else{
 var next=PlumbingUtils.BreakCurve(d,p.Id,q);d.Regenerate();
 if(!(d.GetElement(next) is Pipe half))throw new InvalidOperationException("Không thể tách ống để đặt tê.");
 hosts.Add(next);
 var tee=d.Create.NewTeeFitting(At(p,q),At(half,q),At(b,q));created.Add(tee.Id);}
 d.Regenerate();}
 int code=a.Code;
 if(code<0||code>=22||a.Variant<1||code>=FirePanel.Base[a.Kind+1])throw new InvalidOperationException("Kiểu không hợp lệ.");
 double A=Feet(a.Offset),B=Feet(a.B),C=Feet(a.C);var up=XYZ.BasisZ;
 void Need(bool ok,string error){if(!ok)throw new InvalidOperationException(error);}
 Pipe Host(XYZ pt)=>hosts.Select(id=>(Pipe)d.GetElement(id)).FirstOrDefault(x=>FireFoot(FireAxis(x),pt)!=null)??throw new InvalidOperationException("Điểm rẽ nằm ngoài đoạn hoặc sát phụ kiện.");
 void Bend(Pipe l,Pipe r,XYZ point){created.Add(d.Create.NewElbowFitting(At(l,point),At(r,point)).Id);d.Regenerate();}
 (Pipe first,Pipe last) Chain(params XYZ[] nodes){
 Pipe first=null,prev=null;for(int i=1;i<nodes.Length;i++){
 var s=Segment(nodes[i-1],nodes[i]);if(prev==null)first=s;else Bend(prev,s,nodes[i-1]);prev=s;}
 return (first,prev);}
 void Cabinet(Connector[] ports){
 var ordered=ports.OrderBy(c=>c.Origin.Z).ThenBy(c=>c.Origin.DotProduct(dir)).ToArray();
 var left=ordered[0];var right=ordered[1];
 XYZ u=left.Origin,w=right.Origin,z=left.CoordinateSystem.BasisZ,y=right.CoordinateSystem.BasisZ;
 var vertical=code==18||code==19;
 Need(vertical?z.Z>.9999&&y.Z>.9999:Math.Abs(z.Z)<.0001&&Math.Abs(y.Z)<.0001,"Sai hướng đầu nối tủ.");
 XYZ pivot;Pipe arm1,arm2;
 if(code==17){
 Need(z.DotProduct(y)>.9999&&w.Z-u.Z>Feet(50)&&((w-u).CrossProduct(up)).GetLength()<PositionTolerance,"Hai đầu cần cùng bên và thẳng đứng.");
 var lo=u+z*A;pivot=w+y*A;
 var path=Chain(u,lo,pivot);Attach(At(path.first,u),left);arm1=path.last;
 arm2=Segment(w,pivot);Attach(At(arm2,w),right);
 }else{
 Need(Math.Abs(w.Z-u.Z)<PositionTolerance,"Hai đầu tủ phải cùng cao độ.");
 if(!vertical)Need(z.DotProduct(y)<-.9999&&(w-u).Normalize().DotProduct(y)>.9999,"Hai đầu phải hướng ra hai bên.");
 XYZ l=u+z*A,r=w+y*A;
 XYZ ltop=vertical?l:l+up*B,rtop=vertical?r:r+up*B;
 bool middle=code==18||code==20;
 pivot=middle?(ltop+rtop)*.5:ltop;
 var a1=new List<XYZ>{u,l};var a2=new List<XYZ>{w,r};
 if(!vertical){a1.Add(ltop);a2.Add(rtop);}
 if(middle)a1.Add(pivot);a2.Add(pivot);
 var one=Chain(a1.ToArray());Attach(At(one.first,u),left);
 var two=Chain(a2.ToArray());Attach(At(two.first,w),right);
 arm1=one.last;arm2=two.last;
 }
 var host=Host(pivot);var pt=FireFoot(FireAxis(host),pivot);var above=new XYZ(pivot.X,pivot.Y,pt.Z);
 Need(pt.Z-pivot.Z>Feet(40),"Cao độ chia nhánh vượt ống chính.");
 var stem=pt.DistanceTo(above)<PositionTolerance?Chain(pt,pivot):Chain(pt,above,pivot);
 bool central=code==18||code==20;
 var switched=new List<Pipe>();
 if(main.PipeType.RoutingPreferenceManager.PreferredJunctionType==PreferredJunctionType.Tap){
 var tapName=main.Name;
 var teeName=System.Text.RegularExpressions.Regex.Replace(tapName,@"(?i)\btap\b","Tee");
 var matching=new FilteredElementCollector(d).OfClass(typeof(PipeType)).Cast<PipeType>().FirstOrDefault(t=>t.Name.Equals(teeName,StringComparison.OrdinalIgnoreCase)&&t.RoutingPreferenceManager.PreferredJunctionType==PreferredJunctionType.Tee);
 if(matching!=null){foreach(var seg in new[]{arm1,arm2,stem.last}){seg.ChangeTypeId(matching.Id);switched.Add(seg);}d.Regenerate();}
 }
 var tee=d.Create.NewTeeFitting(At(arm1,pivot),At(central?arm2:stem.last,pivot),At(central?stem.last:arm2,pivot));created.Add(tee.Id);d.Regenerate();
 foreach(var seg in switched)seg.ChangeTypeId(typ);d.Regenerate();Join(host,stem.first,pt);
 }
 bool Reuse(Connector nozzle){
 var pos=nozzle.Origin;var near=new List<Connector>();var visited=new HashSet<ElementId>(hosts);
 var todo=new Queue<Element>(hosts.Select(i=>d.GetElement(i)));
 while(todo.Count>0&&visited.Count<=96){
 var elem=todo.Dequeue();
 foreach(var port in Physical(elem)){
 if(port.Origin.DistanceTo(pos)>Feet(2200))continue;
 if(!port.IsConnected&&port.ConnectorType==ConnectorType.End&&port.Origin.DistanceTo(pos)<=Feet(20)&&elem is FamilyInstance&&elem.Category?.Id.Value==(long)BuiltInCategory.OST_PipeFitting&&port.Shape==ConnectorProfileType.Round)near.Add(port);
 foreach(var link in Connected(port)){
 var next=link.Owner;if(!(next is Pipe)&&next.Category?.Id.Value!=(long)BuiltInCategory.OST_PipeFitting)continue;
 if(next is Pipe pipe&&(!FireType(pipe)||(d.GetElement(Sys(pipe)) as PipingSystemType)?.SystemClassification!=(d.GetElement(sys) as PipingSystemType)?.SystemClassification))continue;
 if(visited.Add(next.Id))todo.Enqueue(next);
 }}}
 if(near.Count==0)return false;
 Need(near.Count==1,"Nhiều đầu chờ cùng vị trí.");
 var end=near[0];var shift=pos-end.Origin;var fit=end.Owner;
 Need(Math.Abs(end.Radius-nozzle.Radius)<PositionTolerance&&end.CoordinateSystem.BasisZ.DotProduct(nozzle.CoordinateSystem.BasisZ)<-.99999&&shift.CrossProduct(nozzle.CoordinateSystem.BasisZ).GetLength()<PositionTolerance,"Đầu chờ không khớp hướng hoặc DN.");
 var peers=Physical(fit).SelectMany(Connected).ToList();
 Need(peers.Count==1&&peers[0].Owner is Pipe,"Đầu chờ có nhiều liên kết.");
 var leg=(Pipe)peers[0].Owner;
 var legSystem=Sys(leg);var legDn=leg.Diameter;Need(shift.GetLength()<PositionTolerance||Math.Abs(legDn-Feet(a.Diameter))<PositionTolerance,"DN ống chờ không khớp.");
 var far=Ends(leg).Single(t=>t.Id!=peers[0].Id);
 var old=far.Origin;var farId=far.Id;var farMate=Connected(far).Single().Owner.Id;
 var fitId=fit.Id;var index=end.Id;
 if(shift.GetLength()>PositionTolerance){
 Need(!fit.Pinned&&!leg.Pinned&&!hosts.Contains(leg.Id)&&Physical(leg).Count()==2&&Math.Abs(((Line)((LocationCurve)leg.Location).Curve).Direction.DotProduct(nozzle.CoordinateSystem.BasisZ))>.99999,"Không thể hiệu chỉnh ống chờ.");
 ElementTransformUtils.MoveElement(d,fitId,shift);d.Regenerate();
 end=Ends(fit).Single(t=>t.Id==index);}
 Need(end.Origin.DistanceTo(pos)<PositionTolerance,"Không căn được đầu chờ.");
 end.ConnectTo(nozzle);d.Regenerate();
 extra=()=>{
 Need(Sys(leg)==legSystem&&Sys(main)==sys&&Math.Abs(leg.Diameter-legDn)<PositionTolerance,"Đổi hệ hoặc cỡ ống chờ.");var f=Ends(leg).Single(t=>t.Id==farId);
 Need(f.Origin.DistanceTo(old)<PositionTolerance&&Connected(f).Any(t=>t.Owner.Id==farMate)&&Physical(fit).Any(t=>Connected(t).Any(b=>b.Owner.Id==leg.Id))&&Ends(fit).Any(t=>t.Id==index&&t.Origin.DistanceTo(pos)<PositionTolerance&&Connected(t).Any(b=>b.Owner.Id==target.Id)),"Mất kết nối đầu chờ.");
 };
 return true;
 }
 bool OpenEnd(Connector nozzle){
 var p=nozzle.Origin;
 var free=hosts.Select(i=>(Pipe)d.GetElement(i)).SelectMany(Ends).Where(e=>!e.IsConnected).Select(e=>(port:e,x:(p-e.Origin).DotProduct(e.CoordinateSystem.BasisZ))).Where(t=>t.x>=0&&t.x<=Feet(100)).OrderBy(t=>t.port.Origin.DistanceTo(p)).FirstOrDefault();
 if(free.port==null)return false;
 var line=(Pipe)free.port.Owner;var corner=free.port.Origin+free.port.CoordinateSystem.BasisZ*free.x;var h=new XYZ(p.X,p.Y,corner.Z);
 Need(!line.Pinned&&Physical(line).Count()==2&&(h-p).DotProduct(nozzle.CoordinateSystem.BasisZ)>Feet(80)&&h.DistanceTo(corner)>Feet(150),"Không đủ chỗ lắp cút cuối ống.");
 var far=Ends(line).Single(c=>c.Id!=free.port.Id);var pt=far.Origin;var num=far.Id;
 var chain=Chain(corner,h,p);Attach(At(chain.last,p),nozzle);Bend(line,chain.first,corner);
 extra=()=>Need(Ends(line).Any(c=>c.Id==num&&c.Origin.DistanceTo(pt)<PositionTolerance)&&Ends(line).Any(c=>c.Id!=num&&c.IsConnected),"Đầu ống chính đã dịch.");
 return true;
 }
 void Make(){
 if(a.Kind==3){
 var branch=(Pipe)target;var l=FireAxis(branch);
 if(branch.Id==main.Id||Sys(branch)!=sys||Math.Abs(dir.DotProduct(l.Direction))>1e-5)throw new InvalidOperationException("Chọn hai ống PCCC cùng hệ, vuông góc và khác cao độ.");
 var v=l.GetEndPoint(0);var q=FireFoot(FireAxis(main),v);var r=q==null?null:FireFoot(l,q);
 if(r==null)throw new InvalidOperationException("Điểm giao nằm ngoài đoạn ống.");
 var bridge=Segment(q,r);Join(main,bridge,q);Join(branch,bridge,r);return;}
 var ports=FirePorts(target).ToArray();
 Need(ports.Length==(a.Kind==5?2:1)&&ports.All(c=>!c.IsConnected),"Số đầu nối không khớp hoặc thiết bị đã nối.");
 foreach(var c in ports)fixedPorts.Add((target.Id,c.Id,c.Origin));
 if(a.Kind>=4){
 if(code<=16)a.Diameter=(int)Math.Round(ports[0].Radius*609.6);
 Need(ports.All(c=>Math.Abs(2*c.Radius-Feet(a.Diameter))<PositionTolerance),"DN phải đúng với đầu nối tủ.");
 if(code>=17){Cabinet(ports);return;}
 }
 foreach(var c in ports){
 var p=c.Origin;var z=c.CoordinateSystem.BasisZ;
 if(a.Kind<3)Need(HeadDirection(c,a.Kind),"Sai hướng đầu phun.");
 else Need(a.Variant==1?z.Z>.9999:Math.Abs(z.Z)<.0001,"Kiểu 1 dùng đầu trên, kiểu 2 dùng đầu bên.");
 if((code==0||code==4||code==3)&&Reuse(c))return;
 if((code==0||code==4)&&!hosts.Any(i=>FireFoot(FireAxis((Pipe)d.GetElement(i)),p)!=null)&&OpenEnd(c))return;
 var start=p;
 if(a.Kind>=4&&a.Variant==2)start=p+z*A;
 if(code==1||code==6)start=p+dir*A;
 var host=Host(start);var q=FireFoot(FireAxis(host),start);
 var h=new XYZ(start.X,start.Y,q.Z);double span=h.DistanceTo(q);
 if(a.Kind<3)Need((p.Z-q.Z)*(a.Kind==0?1:-1)>0,"Sai phía cao độ đầu phun.");
 if(a.Kind>=4)Need(q.Z>p.Z,"Tủ phải thấp hơn ống chính.");
 var path=new List<XYZ>{q};
 if(a.Kind==2){
 Need(p.DistanceTo(h)>Feet(300)&&span>Feet(200),"Thiếu không gian cho ống mềm.");
 var across=(h-q).Normalize();
 var len=code==11?A:code==10?Feet(180):span*.35;
 Need(span-len>=Feet(100),"Đoạn cứng quá dài.");
 var u=q+across*len;var stub=Segment(q,u);
 var end=p+z*Feet(180);var tip=Segment(end,p);Attach(At(tip,p),c);
 var pts=new List<XYZ>{u,(u+h)*.5+up*(code==9?Math.Min(Feet(200),span*.2):0),end+z*Feet(100),end};
 var f=FlexPipe.Create(d,sys,flex,level,across,-z,pts);
 created.Add(f.Id);f.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(Feet(a.Diameter));d.Regenerate();
 At(f,u).ConnectTo(At(stub,u));d.Regenerate();At(f,end).ConnectTo(At(tip,end));d.Regenerate();Join(host,stub,q);continue;}
 if(code==3)Need(span<PositionTolerance,"Kiểu 4 cần đầu phun nằm trên tim ống.");
 else if(code==2||code==7||code==8){
 var rise=code==8?A:0;var leg=code==8?B:A;var drop=code==8?C:B;
 Need(span>leg+Feet(10)&&leg>0&&drop>0,"Không đủ chỗ để đi bậc.");
 var top=q+up*rise;if(rise>0)path.Add(top);
 var bend=top+(h-q).Normalize()*leg;path.Add(bend);path.Add(bend-up*drop);
 path.Add(h+up*(rise-drop));}
 else if(code==5||code==6){
 var lift=code==5?A:B;
 Need(span>Feet(10),"Cần đầu phun lệch tim ống.");
 path.Add(q+up*lift);path.Add(h+up*lift);
 if(code==6)path.Add(h+up*lift-dir*A);}
 else{
 if(span>PositionTolerance)path.Add(h);
 if(code==1)path.Add(h-dir*A);
 if(a.Kind>=4&&a.Variant==2)path.Add(start);}
 Need((path.Last()-p).DotProduct(z)>PositionTolerance,"Không đủ đoạn cuối theo hướng đầu nối.");
 path.Add(p);var chain=Chain(path.ToArray());Attach(At(chain.last,p),c);Join(host,chain.first,q);
 }}
 void Attach(Connector e,Connector c){
 if(Math.Abs(e.Radius-c.Radius)>PositionTolerance)created.Add(d.Create.NewTransitionFitting(e,c).Id);
 else e.ConnectTo(c);
 d.Regenerate();}
 using(var g=new TransactionGroup(d,"X-MEP · Nối PCCC")){
 g.Start();try{Change(d,"X-MEP · Nối PCCC",()=>{Make();d.Regenerate();Verify();});Verify();
 if(g.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không thể giữ kết quả nối.");
 ids.Clear();ids.AddRange(hosts);}
 catch{if(g.GetStatus()==TransactionStatus.Started)g.RollBack();throw;}}
 }
}}
