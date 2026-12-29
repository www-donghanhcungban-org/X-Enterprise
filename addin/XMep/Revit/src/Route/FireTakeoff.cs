using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
namespace XMEP.BoLenh {
internal static partial class Model {
 static bool IsPipeTap(FamilySymbol s){
    var part=s?.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
    if(part==null||part.StorageType!=StorageType.Integer)return false;
    var kind=(PartType)part.AsInteger();
    return kind==PartType.SpudAdjustable||kind==PartType.SpudPerpendicular||
           kind==PartType.TapAdjustable||kind==PartType.TapPerpendicular;
 }
 internal static void FireTakeoff(Document doc,Pipe main,Connector outlet,Func<string[],int> select){
    var hostId=main.Id;
    var branchId=outlet.Owner.Id;
    var portId=outlet.Id;
    var original=main.GetTypeId();
    if(!(outlet.Owner is Pipe branch)||branch.Id==main.Id||outlet.IsConnected)throw new InvalidOperationException("Chọn đầu trống trên một ống nhánh khác.");
    var type=branch.PipeType;
    var rpm=type.RoutingPreferenceManager;
    var group=RoutingPreferenceRuleGroupType.Junctions;
    var count=rpm.GetNumberOfRules(group);
    for(int i=0;i<count;i++){
       if(!IsPipeTap(doc.GetElement(rpm.GetRule(group,i).MEPPartId) as FamilySymbol))continue;
       Change(doc,"X-MEP · Đặt chân rẽ",()=>Tap(doc,main,outlet));
       return;
    }
    var choices=new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol))
        .OfCategory(BuiltInCategory.OST_PipeFitting).Cast<FamilySymbol>().Where(IsPipeTap)
        .OrderBy(x=>x.FamilyName).ThenBy(x=>x.Name).ToArray();
    if(choices.Length==0)throw new InvalidOperationException("Kiểu ống "+type.Name+" chưa có quy tắc Tap và dự án chưa có family Tap.");
    var choice=select(choices.Select(x=>x.FamilyName+" · "+x.Name).ToArray());
    if(choice<0||choice>=choices.Length)throw new OperationCanceledException();
    var symbol=choices[choice];
    var branchType=branch.GetTypeId();
    var state=PhysicalState.Capture(new[]{main,branch});
    using(var batch=new TransactionGroup(doc,"X-MEP · Đặt chân rẽ PCCC")){
    batch.Start();
    try{
    ElementId fitId=null,tempId=null;
    System.Collections.Generic.HashSet<ElementId> created=null;
    Connector Tip()=>Ends(doc.GetElement(branchId)).Single(c=>c.Id==portId);
    Change(doc,"X-MEP · Đặt chân rẽ theo phụ kiện đã chọn",()=>{
       // Use an isolated pipe type only for creation. Never edit the project's existing rules.
       var prior=new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementIsElementTypeFilter(),new ElementIsElementTypeFilter(true))).ToElementIds().ToHashSet();
       var trial=(PipeType)branch.PipeType.Duplicate("XMEP_Tap_"+Guid.NewGuid().ToString("N"));
       tempId=trial.Id;
       trial.RoutingPreferenceManager.AddRule(group,new RoutingPreferenceRule(symbol.Id,"X-MEP"),0);
       trial.RoutingPreferenceManager.PreferredJunctionType=PreferredJunctionType.Tap;
       doc.Regenerate();
       created=trial.GetDependentElements(null).Where(i=>!prior.Contains(i)).ToHashSet();
       var far=Ends(branch).Single(c=>c.Id!=portId).Origin;
       var start=Tip().Origin;
       var stub=CreateRun(doc,Tip(),SystemGroup.Fire,start,far,tempId);
       doc.Regenerate();
       created.UnionWith(stub.GetDependentElements(null).Where(i=>!prior.Contains(i)));var fit=doc.Create.NewTakeoffFitting(Nearest(Ends(stub),start,true),main);
       doc.Regenerate();
       fitId=fit.Id;
       var k=Ends(stub).Single(c=>c.IsConnected);
       var mate=Connected(k).Single(c=>c.Owner.Id==fitId);
       var where=mate.Origin;
       k.DisconnectFrom(mate);
       var stubId=stub.Id;if(doc.Delete(stubId).Any(i=>i!=stubId&&!created.Contains(i)))throw new InvalidOperationException("Ống thử còn liên kết.");
       var line=Straight(branch);
       if((where-far).DotProduct(start-far)<=0||(where-far).CrossProduct((start-far).Normalize()).GetLength()>PositionTolerance)throw new InvalidOperationException("Ống nhánh quá ngắn.");
       ((LocationCurve)branch.Location).Curve=line.GetEndPoint(0).DistanceTo(start)<PositionTolerance?
          Line.CreateBound(where,far):Line.CreateBound(far,where);
       doc.Regenerate();
       Tip().ConnectTo(Nearest(Physical(fit),where,true));
       doc.Regenerate();
       if(doc.Delete(tempId).Any(i=>i!=tempId&&!created.Contains(i)))throw new InvalidOperationException("Kiểu tạm còn phần tử liên kết.");
       });
       var result=doc.GetElement(fitId) as FamilyInstance;
       if(result==null||result.GetTypeId()!=symbol.Id||doc.GetElement(hostId)?.GetTypeId()!=original||branch.GetTypeId()!=branchType||
          !Connected(Tip()).Any(c=>c.Owner.Id==fitId)||
          !Physical(result).SelectMany(Connected).Select(c=>c.Owner.Id).ToHashSet().SetEquals(new[]{hostId,branchId}))
          throw new InvalidOperationException("Phụ kiện đã chọn không giữ được kết nối với kiểu ống ban đầu.");
       state.Verify(doc,true);
       if(batch.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được chân rẽ.");
    }catch{if(batch.GetStatus()==TransactionStatus.Started)batch.RollBack();throw;}
    }
 }
}}
