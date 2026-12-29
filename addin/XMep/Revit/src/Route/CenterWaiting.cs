using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
namespace XMEP.BoLenh {
internal partial class Drain {
 const double AxisTol=.05/304.8;
 internal Pipe OffsetAtFixedConnection(Pipe pipe, XYZ target, XYZ origin, XYZ axis){
   var far=Far(pipe,target);var run=(far-target).Normalize();
   var side=Z.CrossProduct(Flat(run).Normalize());
   var shift=side*(origin-target).DotProduct(side);
   var connected=Mate(Near(pipe,far));
   if(shift.GetLength()<.000001 || connected==null||!(connected.Owner is FamilyInstance fitting)||
       !(fitting.MEPModel is MechanicalFitting mf))return pipe;
   var ports=Ends(fitting);
   if(ports.Length==2 && mf.PartType==PartType.Elbow){
     // Use the original elbow first. When the two grades cannot intersect,
     // keep the entire far assembly fixed and offset in the straight run.
     var other=Mate(ports.Single(t=>t.Id!=connected.Id));
     if(!(other?.Owner is Pipe adj))return pipe;
     var v=(Far(adj,other.Origin)-other.Origin).Normalize();
     var k=v.DotProduct(side);
     if(Math.Abs(k)>.01){
       var advance=shift.DotProduct(side)/k;
       var rise=run.Z*Flat(v*advance).DotProduct(Flat(run).Normalize())/Flat(run).GetLength();
       if(Math.Abs(rise-v.Z*advance)<AxisTol)return pipe;
     }
   }else if(ports.Length!=3)return pipe;
   Need(!pipe.Pinned&&pipe.GroupId==ElementId.InvalidElementId&&pipe.ConnectorManager.Connectors.Cast<Connector>().All(c=>c.ConnectorType==ConnectorType.End||c.ConnectorType==ConnectorType.Logical),"Không thể dịch ngang ống chờ bị khóa hoặc có rẽ giữa.");
   Need(Flat(run).Normalize().DotProduct(Flat(axis).Normalize())>.99999999,"Ống chờ cần song song với đầu máy.");
   var len=shift.GetLength();
   var spare=Math.Max(.2,D(pipe)*3);
   var travel=(far-target).GetLength()-spare-len;
   Need(len>1.2*D(pipe)&&travel>spare,"Đầu xa cố định, không đủ chỗ cho hai cút bù ngang.");
   var a=target+shift;var b=a+run*travel;var c=far-spare*run;
   Pipe branch=null;
   var parts=new System.Collections.Generic.List<Element>{pipe};
   Guard(()=>{
      MoveEnd(pipe,target,c);
      branch=Segment(pipe,a,b);var link=Segment(pipe,b,c);
      parts.Add(branch);parts.Add(link);doc.Regenerate();
      parts.Add(Bend(branch,link,b));parts.Add(Bend(link,pipe,c));
   },()=>{
      Verify(parts,new[]{a,far});
      Need(Mate(Near(pipe,far))?.Owner.Id==fitting.Id&&Near(branch,a).Origin.DistanceTo(a)<AxisTol,"Đã mất kết nối tại tê.");
   },pipe);
   return branch;
 }
 internal XYZ CenterWaiting(Pipe waiting, XYZ target, XYZ origin, XYZ outletAxis){
   var line=L(waiting);
   var oldDir=line.Direction;
   var far=Far(waiting,target);
   var run=(far-target).Normalize();
   var along=Flat(run).Normalize();
   var side=Z.CrossProduct(along);
   var shift=side*(origin-target).DotProduct(side);
   Need(along.DotProduct(Flat(outletAxis).Normalize())>.99999999,"Ống chờ cần song song và hướng về đầu xả máy.");
   if(shift.GetLength()<.000001)return target;
   Need(!waiting.Pinned&&waiting.GroupId==ElementId.InvalidElementId&&waiting.ConnectorManager.Connectors.Cast<Connector>().All(c=>c.ConnectorType==ConnectorType.End||c.ConnectorType==ConnectorType.Logical),"Không thể dịch ngang ống chờ đang ghim, thuộc nhóm hoặc có rẽ giữa.");
   var connected=Mate(Near(waiting,far));
   var goal=target+shift;
   if(connected==null){
      Tx(()=>ElementTransformUtils.MoveElement(doc,waiting.Id,shift));
      Need(Near(waiting,far+shift).Origin.DistanceTo(far+shift)<AxisTol,"Đầu xa dịch sai hướng.");
   }else{
      var elbow=connected.Owner as FamilyInstance;
      Need(elbow!=null&&elbow.MEPModel is MechanicalFitting mf&&mf.PartType==PartType.Elbow&&Ends(elbow).Length==2,"Đầu xa cố định, không thể dịch ngang bằng cút.");
      var next=Mate(Ends(elbow).Single(t=>t.Id!=connected.Id));
      var anchor=next?.Owner as Pipe;
      Need(anchor!=null&&!anchor.Pinned&&!elbow.Pinned&&anchor.GroupId==ElementId.InvalidElementId&&elbow.GroupId==ElementId.InvalidElementId,"Không thể chỉnh đoạn sau cút.");
      var joint=next.Origin;var fixedEnd=Far(anchor,joint);
      var outside=Mate(Near(anchor,fixedEnd))?.Owner.Id;
      var vec=(fixedEnd-joint).Normalize();
      var scale=vec.DotProduct(side);
      Need(Math.Abs(scale)>.01,"Đoạn sau cút không có hướng bù ngang.");
      var travel=shift.DotProduct(side)/scale;
      // Only extend/trim along the existing 3D grade. No vertical translation of the branch.
      var dist=Flat(vec*travel).DotProduct(along)/Flat(run).GetLength();
      var slide=shift+run*dist;
      Need(Math.Abs(slide.Z-vec.Z*travel)<AxisTol,"Không thể bù ngang tại cút mà vẫn giữ cao độ tuyến.");
      var newFar=far+slide;
      var newJoint=joint+slide;
      var startIndex=line.GetEndPoint(0).DistanceTo(target)<AxisTol;
      Need((newFar-goal).DotProduct(run)>.08&&fixedEnd.DistanceTo(joint)-travel>.08,"Không đủ chiều dài bù lệch tại cút.");
      Tx(()=>{
        var end=Near(waiting,far);end.DisconnectFrom(Mate(end));
        var adj=Near(anchor,joint);adj.DisconnectFrom(Mate(adj));
        ElementTransformUtils.MoveElement(doc,elbow.Id,slide);
        ((LocationCurve)waiting.Location).Curve=startIndex?Line.CreateBound(goal,newFar):Line.CreateBound(newFar,goal);
        MoveEnd(anchor,joint,newJoint);doc.Regenerate();
        Near(waiting,newFar).ConnectTo(Near(elbow,newFar));
        Near(anchor,newJoint).ConnectTo(Near(elbow,newJoint));
      });
      Need(Near(anchor,fixedEnd).Origin.DistanceTo(fixedEnd)<AxisTol&&Mate(Near(anchor,fixedEnd))?.Owner.Id==outside,"Mất kết nối sau cút.");
      Need(Near(waiting,newFar).IsConnectedTo(Near(elbow,newFar))&&Near(anchor,newJoint).IsConnectedTo(Near(elbow,newJoint)),"Cút chưa nối đủ hai đầu.");
      var actualJoint=Near(anchor,newJoint).Origin;
      var actual=Near(anchor,fixedEnd).Origin-actualJoint;
      var expectedRise=Flat(actual).GetLength()*vec.Z/Flat(vec).GetLength();
      // Check rise in model units as well as angular error on short pieces.
      Need(actualJoint.DistanceTo(newJoint)<AxisTol &&
           Math.Abs(actual.Z-expectedRise)<AxisTol &&
           Math.Abs(actual.Normalize().Z-vec.Z)<.0005 &&
           (Math.Abs(vec.Z)<1e-8 ? Math.Abs(actual.Z)<1e-8 : actual.Z*vec.Z>0),
           "Không thể giữ chiều dốc đoạn sau cút trong sai số 0,05 mm.");
   }
   Need(Near(waiting,goal).Origin.DistanceTo(goal)<AxisTol&&L(waiting).Direction.DistanceTo(oldDir)<.000001,"Ống chờ đã đổi cao độ hoặc độ dốc.");
   return goal;
 }
 internal static void CheckWaiting(Pipe waiting,XYZ origin,XYZ axis,XYZ before,XYZ direction){
   var side=Z.CrossProduct(Flat(axis).Normalize());
   foreach(var c in Ends(waiting)){
     Need(Math.Abs((c.Origin-origin).DotProduct(side))<AxisTol,"Ống chờ chưa trùng tim máy trên mặt bằng.");
     var along=Flat(c.Origin-before).DotProduct(Flat(direction))/Flat(direction).DotProduct(Flat(direction));
     Need(Math.Abs(c.Origin.Z-before.Z-along*direction.Z)<AxisTol,"Cao độ không còn nằm trên đường dốc ban đầu.");
   }
 }
}
}
