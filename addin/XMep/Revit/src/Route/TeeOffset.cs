using Autodesk.Revit.DB.Mechanical;
using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
namespace XMEP.BoLenh {
internal static partial class Model {
 static void CheckFireLocks(Element part){
 var filter=new ElementClassFilter(typeof(Dimension));
 foreach(var id in part.GetDependentElements(filter)){
 var dim=part.Document.GetElement(id) as Dimension;
 if(dim==null)continue;
 bool locked=dim.NumberOfSegments>0
 ?dim.AreSegmentsEqual||dim.Segments.Cast<DimensionSegment>().Any(s=>s.IsLocked)
 :dim.IsLocked;
 if(locked)throw new InvalidOperationException($"Kích thước {id} đang khóa phần tử {part.Id}. Giữ nguyên tuyến.");
 }
 }
 static void CheckTravel(Pipe pipe,Connector near,Connector far,XYZ delta){
 CheckFireLocks(pipe);
 var span=near.Origin-far.Origin;
 var after=span+delta;
 if(Math.Abs(span.Normalize().Z)<.999999||after.CrossProduct(span.Normalize()).GetLength()>Feet(.01))
 throw new InvalidOperationException("Đoạn bù phải thẳng đứng để giữ nguyên đầu xa.");
 double available=span.GetLength()*304.8-20;
 double used=-delta.DotProduct(span.Normalize())*304.8;
 if(used>available+1e-6)
 throw new InvalidOperationException($"Đoạn đứng {pipe.Id} thiếu {used-available:F1} mm để bù. Hành trình tối đa {Math.Max(0,Math.Floor(available)):F0} mm khi giữ lại 20 mm ống. Giữ nguyên tuyến.");
 }
 static Action VerifyFixedBranch(Document doc,Pipe arm,Connector near,Connector far,XYZ delta){
 var id=arm.Id;var type=arm.GetTypeId();var size=arm.Diameter;
 var nearPt=near.Origin+delta;var farPt=far.Origin;
 var peer=Connected(far).Single();var fixedId=peer.Owner.Id;var fixedType=peer.Owner.GetTypeId();
 var ports=Physical(peer.Owner).Select(c=>new{index=c.Id,pt=c.Origin,mate=Connected(c).SingleOrDefault()?.Owner.Id}).ToList();
 return ()=>{
 var pipe=doc.GetElement(id) as Pipe;
 if(pipe==null||pipe.GetTypeId()!=type||Math.Abs(pipe.Diameter-size)>1e-6||
 doc.GetElement(fixedId)?.GetTypeId()!=fixedType||
 !Ends(pipe).Any(c=>c.IsConnected&&c.Origin.DistanceTo(nearPt)<Feet(.05))||
 !Ends(pipe).Any(c=>c.Origin.DistanceTo(farPt)<Feet(.05)&&Connected(c).Any(h=>h.Owner.Id==fixedId)))
 throw new InvalidOperationException("Đầu nhánh hoặc thiết bị bị dịch chuyển.");
 foreach(var p in ports){
 var c=Refresh(doc,fixedId,p.index);
 if(c.Origin.DistanceTo(p.pt)>Feet(.05)||Connected(c).SingleOrDefault()?.Owner.Id!=p.mate)
 throw new InvalidOperationException("Đầu xa thay đổi vị trí hoặc kết nối.");}
 };
 }
 static void TeeOffset(Document doc,Pipe first,Pipe last,XYZ clickA,XYZ clickB,int angle,double mm){
 void Guard(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
 Guard(first!=null&&last!=null&&InGroup(first,SystemGroup.Fire)&&InGroup(last,SystemGroup.Fire)&&
       (angle==45||angle==90)&&Math.Abs(mm)>=4&&Math.Abs(mm)<=10000,"Kiểm tra tuyến PCCC và độ chênh.");
 var line=Straight(first);var axis=line.Direction;
 if(axis.DotProduct(clickB-clickA)<0)axis=-axis;
 var origin=line.GetEndPoint(0);
 double X(XYZ pt)=>(pt-origin).DotProduct(axis);
 bool On(XYZ pt)=>pt.DistanceTo(origin+axis*X(pt))<Feet(.05);
 Connector Low(Pipe z)=>Ends(z).OrderBy(c=>X(c.Origin)).First();
 Connector High(Pipe z)=>Ends(z).OrderByDescending(c=>X(c.Origin)).First();
 var start=Low(first).Origin;var end=High(last).Origin;
 var up=XYZ.BasisZ*Feet(mm);double run=angle==45?Math.Abs(up.Z):0;
 var p=origin+axis*(X(clickA)-run);var s=origin+axis*(X(clickB)+run);
 var q=p+axis*run+up;var r=s-axis*run+up;
 Guard(Math.Abs(axis.Z)<1e-7&&X(p)>X(start)&&X(q)<X(High(first).Origin)&&X(r)>X(Low(last).Origin)&&X(s)<X(end)&&X(r)>X(q),"Chọn hai điểm trên đoạn ngang, cách xa tê và hai đầu.");
 var moving=new HashSet<ElementId>();var flanges=new Dictionary<ElementId,ElementId>();
 var links=new List<Tuple<ElementId,int,XYZ,ElementId>>();
 Element Follow(Connector startPort){
 var peer=Connected(startPort).SingleOrDefault();
 while(peer?.Owner is FamilyInstance fitting && fitting.MEPModel is MechanicalFitting mech && mech.PartType==PartType.PipeFlange){
 RequireMovable(fitting);flanges[fitting.Id]=fitting.GetTypeId();
 Guard(moving.Add(fitting.Id)&&Ends(fitting).Count()==2,"Mặt bích không hợp lệ.");
 var exit=Ends(fitting).Single(c=>c.Id!=peer.Id);
 Guard(exit.CoordinateSystem.BasisZ.DotProduct(startPort.CoordinateSystem.BasisZ)>.99999,"Mặt bích lệch trục.");
 peer=Connected(exit).SingleOrDefault();
 }
 return peer?.Owner;
 }
 var fixedChecks=new List<Action>();
 var current=first;
 while(true){
 RequireMovable(current);
 Guard(current.GetTypeId()==first.GetTypeId()&&Math.Abs(current.Diameter-first.Diameter)<1e-6&&Physical(current).Count()==2&&Ends(current).All(c=>On(c.Origin))&&moving.Add(current.Id),"Tuyến không thẳng, khác cỡ hoặc có nhánh phụ.");
 if(current.Id==last.Id)break;
 var tee=Follow(High(current)) as FamilyInstance;
 Guard(tee!=null&&tee.MEPModel is MechanicalFitting mf&&mf.PartType==PartType.Tee&&moving.Add(tee.Id),"Hai đoạn phải nối liên tục qua tê.");
 RequireMovable(tee);
 var ports=Ends(tee).ToArray();
 Guard(ports.Length==3&&ports.All(c=>c.IsConnected),"Tê có đầu hở.");
 var outlet=ports.SingleOrDefault(c=>c.CoordinateSystem.BasisZ.DotProduct(axis)>.99999);
 Guard(outlet!=null,"Tê không thẳng trục.");
 var next=Follow(outlet) as Pipe;
 Guard(next!=null&&X(Low(next).Origin)>X(High(current).Origin),"Đoạn kế tiếp không hợp lệ.");
 var branchPort=ports.Single(c=>Math.Abs(c.CoordinateSystem.BasisZ.DotProduct(axis))<.001);
 var arm=Follow(branchPort) as Pipe;
 Guard(arm!=null&&Physical(arm).Count()==2&&!moving.Contains(arm.Id),"Chân rẽ không độc lập.");
 RequireMovable(arm);
 var near=Nearest(Ends(arm),branchPort.Origin,false);
 var far=Ends(arm).Single(c=>c.Id!=near.Id);
 if(far.IsConnected&&Math.Abs(Straight(arm).Direction.Z)<.999999){
 Guard(moving.Add(arm.Id),"Nhánh nối vòng không có đoạn bù.");
 var bend=Follow(far) as FamilyInstance;
 Guard(bend!=null&&bend.MEPModel is MechanicalFitting elbow&&elbow.PartType==PartType.Elbow&&Ends(bend).Count()==2&&moving.Add(bend.Id),"Cần cút và đoạn đứng để giữ đầu xa.");
 RequireMovable(bend);
 var exit=Ends(bend).SingleOrDefault(c=>Math.Abs(c.CoordinateSystem.BasisZ.Z)>.999999);
 Guard(exit!=null,"Không có đường bù đứng sau cút.");
 arm=Follow(exit) as Pipe;
 Guard(arm!=null&&!moving.Contains(arm.Id)&&Physical(arm).Count()==2&&Math.Abs(Straight(arm).Direction.Z)>.999999,"Đoạn đứng sau cút không độc lập.");
 RequireMovable(arm);
 near=Nearest(Ends(arm),exit.Origin,false);
 far=Ends(arm).Single(c=>c.Id!=near.Id);
 }
 if(!far.IsConnected)moving.Add(arm.Id);
 else{
 CheckTravel(arm,near,far,up);
 fixedChecks.Add(VerifyFixedBranch(doc,arm,near,far,up));
 }
 current=next;
 }
 foreach(var id in moving)CheckFireLocks(doc.GetElement(id));
 var anchors=new[]{Low(first),High(last)}.Select(c=>new{pt=c.Origin,mate=Connected(c).SingleOrDefault()?.Owner.Id}).ToArray();
 var key=first.GetTypeId();double size=first.Diameter;
 using(var group=new TransactionGroup(doc,"X-MEP · Nâng hạ qua tê")){
 group.Start();
 try{
 var warnings=doc.GetWarnings().Select(w=>w.GetFailureDefinitionId().Guid).ToList();
 Stage(doc,()=>{
 Pipe Split(Pipe z,XYZ at,XYZ fixedEnd){
 moving.Remove(z.Id);
 var cut=PlumbingUtils.BreakCurve(doc,z.Id,at);doc.Regenerate();
 var pieces=new[]{z,doc.GetElement(cut) as Pipe};
 var outer=pieces.Single(x=>x!=null&&Straight(x).Distance(fixedEnd)<Feet(.01));
 moving.Add(pieces.Single(x=>x!=outer).Id);return outer;}
 var left=Split(first,p,start);var right=Split(last,s,end);
 var inner=moving.Select(id=>doc.GetElement(id)).OfType<Pipe>().ToList();
 var a=inner.Single(x=>Straight(x).Distance(p)<Feet(.01));var b=inner.Single(x=>Straight(x).Distance(s)<Feet(.01));
 foreach(var part in moving.Select(doc.GetElement))foreach(var c in Physical(part)){
 if(!c.IsConnected&&(part.Id==a.Id||part.Id==b.Id))continue;
 links.Add(Tuple.Create(part.Id,c.Id,c.Origin+up,Connected(c).SingleOrDefault()?.Owner.Id));}
 ElementTransformUtils.MoveElements(doc,moving.ToList(),up);doc.Regenerate();
 void Trim(Pipe z,XYZ from,XYZ to){
 var forward=Straight(z).Direction.DotProduct(axis)>0;
 ((LocationCurve)z.Location).Curve=forward?Line.CreateBound(from,to):Line.CreateBound(to,from);
 }
 Trim(a,q,High(a).Origin);
 Trim(b,Low(b).Origin,r);doc.Regenerate();
 var one=CreateRun(doc,High(left),SystemGroup.Fire,p,q);
 var two=CreateRun(doc,Low(right),SystemGroup.Fire,r,s);doc.Regenerate();
 RightAngle(doc,left,one,a,p,q);RightAngle(doc,b,two,right,r,s);
 doc.Regenerate();
 foreach(var z in new MEPCurve[]{left,right,a,b,one,two})
 Guard(z.GetTypeId()==key&&Ends(z).All(c=>Math.Abs(2*c.Radius-size)<1e-6),"Sai loại hoặc đường kính tuyến.");
 foreach(var anchor in anchors){
 var port=Nearest(Ends(anchor.pt.DistanceTo(start)<Feet(.01)?left:right),anchor.pt,false);
 Guard(port.Origin.DistanceTo(anchor.pt)<Feet(.01)&&Connected(port).SingleOrDefault()?.Owner.Id==anchor.mate,"Dịch đầu ngoài.");}
 });
 // Revit may recreate zero-length flanges when trimming a pipe.
 var replacements=new Dictionary<ElementId,ElementId>();
 foreach(var pair in flanges){
 var adjacent=links.Where(l=>l.Item4==pair.Key&&!flanges.ContainsKey(l.Item1)).ToList();
 var ids=adjacent.Select(l=>Connected(Refresh(doc,l.Item1,l.Item2)).Single().Owner.Id).Distinct().ToArray();
 Guard(adjacent.Count==2&&ids.Length==1&&doc.GetElement(ids[0]).GetTypeId()==pair.Value&&
       (ids[0]==pair.Key||doc.GetElement(pair.Key)==null)&&!replacements.ContainsValue(ids[0]),"Thay đổi mặt bích tại tê.");
 replacements.Add(pair.Key,ids[0]);}
 ElementId Map(ElementId id)=>id!=null&&replacements.TryGetValue(id,out var updated)?updated:id;
 foreach(var link in links){
 var c=Refresh(doc,Map(link.Item1),link.Item2);
 Guard(c.Origin.DistanceTo(link.Item3)<Feet(.05)&&Connected(c).SingleOrDefault()?.Owner.Id==Map(link.Item4),"Sai vị trí hoặc kết nối nhánh.");}
 foreach(var check in fixedChecks)check();
 Guard(!doc.GetWarnings().Select(w=>w.GetFailureDefinitionId().Guid).Except(warnings).Any(),"Có cảnh báo mới.");
 Guard(group.Assimilate()==TransactionStatus.Committed,"Không lưu được tuyến.");
 }catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
 }
 }
}}
