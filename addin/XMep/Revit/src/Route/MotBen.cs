using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
namespace XMEP.BoLenh {
internal static partial class Model {
 internal static void One(Document doc,MEPCurve seed,XYZ first,XYZ second,int angle,double mm){
 var g=seed is Duct?SystemGroup.Duct:seed is Pipe?(InGroup(seed,SystemGroup.Fire)?SystemGroup.Fire:SystemGroup.Pipe):SystemGroup.Tray;
 var l=Straight(seed);
 if(seed.Pinned||seed.GroupId!=ElementId.InvalidElementId||Math.Abs(l.Direction.Z)>1e-7||!Study.OffsetCore.Allowed(Study.OffsetCore.KindOf(seed),angle)||!(Math.Abs(mm)>=4&&Math.Abs(mm)<=10000))throw new InvalidOperationException("Chọn đoạn ngang không ghim, ngoài nhóm và góc phù hợp.");
 if(Physical(seed).Count()!=2)throw new InvalidOperationException("Chọn đoạn không có nhánh giữa tuyến.");
 var a=l.GetEndPoint(0);var b=l.GetEndPoint(1);var axis=l.Direction;
 var dir=(second-first).DotProduct(axis);
 if(Math.Abs(dir)<Feet(10))throw new InvalidOperationException("Chọn điểm thứ hai xa hơn về phía cần đổi cao độ.");
 bool reverse=dir<0;
 var stay=reverse?b:a;var move=reverse?a:b;
 if(reverse)axis=-axis;
 var t=(first-stay).DotProduct(axis);
 var p=stay+axis*t;
 var q=p+axis*(angle==45?Feet(Math.Abs(mm)):0)+XYZ.BasisZ*Feet(mm);
 var target=move+XYZ.BasisZ*Feet(mm);
 if(t<Feet(40)||(target-q).DotProduct(axis)<Feet(40))throw new InvalidOperationException("Điểm chuyển quá gần đầu ống. Hãy chừa thêm chỗ cho hai cút.");
 if(Nearest(Ends(seed),move,false).IsConnected)throw new InvalidOperationException("Phía cần dịch đang nối với phần tử khác. Hãy chọn phía có đầu trống.");
 var old=PhysicalState.Capture(new[]{seed});
 Change(doc,"X-MEP · "+(mm>0?"Nâng":"Hạ")+" một bên",()=>{
 ((LocationCurve)seed.Location).Curve=reverse?Line.CreateBound(p,stay):Line.CreateBound(stay,p);
 doc.Regenerate();
 Connector Near(MEPCurve c,XYZ at)=>Nearest(Ends(c),at,false);
 var leg=CreateRun(doc,Near(seed,p),g,p,q);
 var tail=CreateRun(doc,Near(seed,p),g,q,target);
 var firstFit=InsertElbow(doc,seed.Id,Near(seed,p).Id,leg.Id,Near(leg,p).Id);
 doc.Regenerate();
 var lastFit=InsertElbow(doc,leg.Id,Nearest(Ends(leg),q,true).Id,tail.Id,Near(tail,q).Id);
 doc.Regenerate();
 old.Verify(doc,true);
 var x=Near(seed,stay);var y=Near(tail,target);
 var slope=Straight(leg).Direction;
 if(x.Origin.DistanceTo(stay)>PositionTolerance||y.Origin.DistanceTo(target)>PositionTolerance||y.IsConnected||
 Math.Abs(Math.Abs(slope.Z)-Math.Sin(angle*Math.PI/180))>1e-5||
 Straight(tail).Direction.DotProduct(axis)<.99999||!SameSize(x,y)||
 !FittingPath(Nearest(Ends(seed).Where(c=>c.Id!=x.Id),p,false),Near(leg,p),firstFit.Id)||
 !FittingPath(Near(leg,q),Nearest(Ends(tail).Where(c=>c.Id!=y.Id),q,false),lastFit.Id))
 throw new InvalidOperationException("Không giữ được đầu cố định, cao độ hoặc kết nối. Đã hoàn tác.");
 });
 }
}}
