using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using System;
namespace XMEP.BoLenh {
 internal static class WaterFlow {
   internal static bool Discharge(Element e){
     var p=e as Pipe;
     if(p==null)return false;
     var sys=p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId();
     var type=sys==null?null:p.Document.GetElement(sys) as PipingSystemType;
     return type?.SystemClassification==MEPSystemClassification.Sanitary;
   }
   internal static bool BranchFirst(int id)=>id>=8&&id<=10||id>=19&&id<=30||id==33||id==35;
   internal static bool ReverseBadges(int id)=>BranchFirst(id)||id==34||id==43;
   internal static bool Shared(Operation op)=>op==Operation.Tap||op==Operation.Branch||op==Operation.BranchExtend;
   internal static XYZ Upstream(XYZ direction,XYZ outlet,XYZ origin){
      var axis=new XYZ(direction.X,direction.Y,0).Normalize();
      if(Math.Abs(direction.Z)>1e-7)return direction.Z>0?axis:-axis;
      double side=axis.DotProduct(outlet-origin);
      if(Math.Abs(side)<1e-5)throw new InvalidOperationException("Ống ngang. Chọn lệch về phía nước thoát để xác định hướng Y.");
      return side>0?-axis:axis;
   }
   internal static void Roles<T>(bool branchFirst,T first,T second,out T main,out T branch){
      main=branchFirst?second:first;branch=branchFirst?first:second;
   }
 }
}
