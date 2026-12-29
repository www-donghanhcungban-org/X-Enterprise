using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using System;
using System.Linq;
using System.Collections.Generic;
namespace XMEP.BoLenh {
internal partial class Drain {
 internal void AttachPipe(Pipe main,XYZ outlet,Pipe branch,XYZ pick){
    Need(main!=null&&branch!=null&&main.Id!=branch.Id,"Cần hai ống riêng.");
    Need(!main.Pinned&&!branch.Pinned&&main.GroupId==ElementId.InvalidElementId&&branch.GroupId==ElementId.InvalidElementId,"Ống đang ghim hoặc thuộc nhóm.");
    Need(Sys(main)==Sys(branch)&&D(branch)<=D(main)+.00001,"Chọn hai ống cùng hệ và nhánh không lớn hơn ống chính.");
    var mid=main.Id;var bid=branch.Id;
    var end=Cold.Free(branch,pick).Origin;
    var manager=((PipeType)doc.GetElement(main.GetTypeId())).RoutingPreferenceManager;
    if(manager.PreferredJunctionType==PreferredJunctionType.Tap){
      Model.Change(doc,"X-MEP · Chân rẽ",()=>Model.Tap(doc,main,Near(branch,end)));return;
    }
    var far=Far(branch,end);
    var cross=CrossPoint(main,branch);
    var joint=Inside(main,cross);
    Need(joint.DistanceTo(Along(branch,joint))<.001,"Hai tim ống lệch cao độ. Căn cao độ nhánh trước khi đấu.");
    Need((end-far).DotProduct(joint-far)>0,"Đầu nhánh được chọn quay ra xa ống chính.");
    var outer=Ends(main).Select(t=>t.Origin).Append(far).ToArray();
    var parts=new List<Element>{main,branch};
    try{
      Guard(()=>{
         if(end.DistanceTo(joint)>.00001)MoveEnd(branch,end,joint);
         doc.Regenerate();Fork(main,branch,joint,parts);
      },()=>Verify(parts,outer),main,branch);
    }catch(Exception teeError){
      main=doc.GetElement(mid) as Pipe;branch=doc.GetElement(bid) as Pipe;
      if(!WaterFlow.Discharge(main)||Math.Abs(L(main).Direction.Z)>.12||Math.Abs(L(branch).Direction.Z)>.12||Math.Abs(L(main).Direction.DotProduct(L(branch).Direction))>.02)throw;
      try{BranchRoute(19,main,outlet,branch,end);}
      catch(Exception ex){throw new InvalidOperationException("Tê: "+teeError.Message+" · Y: "+ex.Message,ex);}
    }
 }
}}
