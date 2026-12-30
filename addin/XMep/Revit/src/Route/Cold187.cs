using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using W=System.Windows.Controls;
using System.Windows.Media.Imaging;
namespace XMEP.BoLenh{
internal class Cold{
 static TrapSettings settings = TrapSettings.Default;
internal static Connector Free(Pipe p,XYZ point){
 var ends=Drain.Ends(p).Where(k=>!k.IsConnected).ToArray();
 if(ends.Length==0)throw new Exception("Ống đã nối cả hai đầu. Chọn ống còn đầu trống.");
 return ends.Length==1?ends[0]:ends.OrderBy(k=>k.Origin.DistanceTo(point)).First();}
internal static void Place(Document doc,Drain service,int id,Element first,XYZ a,Element second,XYZ b){
 service.useSlopeParts=true;
 var firstId=first.Id;var secondId=second.Id;
 double drop=100; for(int attempt=0;;attempt++){
 service.pipeReversed=false;
 try{PlaceOnce(doc,service,id,doc.GetElement(firstId),a,doc.GetElement(secondId),b,drop);return;}
 catch(Drain.SlopePart spec) when(attempt<4){service.BuildSlopePart(spec);}
 catch(Exception) when(id==41&&service.pipeReversed&&drop==100&&attempt<4){drop=150;}
 }
 }
 static void PlaceOnce(Document doc,Drain service,int id,Element first,XYZ a,Element second,XYZ b,double drop){
 bool reverse=first is Pipe&&second is FamilyInstance;
 var el=reverse?second:first;var fpt=reverse?b:a;
 var waiting=(reverse?first:second) as Pipe;var wpt=reverse?a:b;
 if(waiting==null||waiting.Id==el.Id)throw new Exception("Chọn máy và ống chờ hoặc hai ống khác nhau.");
 if(!Drain.Eligible(waiting))throw new Exception("Chọn ống chờ thoát nước ngang thuộc hệ Sanitary.");
 var target=Free(waiting,wpt).Origin;
 var sizes=settings.Sizes();sizes[0]=Drain.D(waiting)*304.8;
  if(id==40)sizes[4]=150;
 if(id==41||id==42){sizes[2]=drop;RevitCompat.EnsureCap(doc,el as Pipe??waiting,sizes[0]);}
 var axis=Free(waiting,wpt).CoordinateSystem.BasisZ;
 sizes[5]=100*axis.Z/Drain.Flat(axis).GetLength();
 using(var group=new TransactionGroup(doc,"X-MEP · Bẫy và nối ống chờ")){
 group.Start();try{
 XYZ port=null,portAxis=null;var before=target;
 if(el is Pipe p)service.Condense(id,p,Free(p,fpt).Origin,sizes,referenceEnd:target,waitingAxis:axis); else{
 var unit=(FamilyInstance)el;var cons=unit.MEPModel?.ConnectorManager?.Connectors;
 var c=cons?.Cast<Connector>().Where(x=>x.Domain==Domain.DomainPiping&&x.ConnectorType==ConnectorType.End&&!x.IsConnected&&x.PipeSystemType==PipeSystemType.Sanitary&&Math.Abs(x.CoordinateSystem.BasisZ.Z)<.02).OrderBy(x=>x.Origin.DistanceTo(fpt)).FirstOrDefault();
 if(c==null)throw new Exception("Máy chưa có đầu thoát Sanitary ngang còn trống.");
 var level=unit.LevelId!=ElementId.InvalidElementId?unit.LevelId:new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l=>Math.Abs(l.ProjectElevation-c.Origin.Z)).First().Id;
 port=c.Origin;portAxis=c.CoordinateSystem.BasisZ;
 var centered=service.OffsetAtFixedConnection(waiting,target,port,portAxis);
 if(centered.Id!=waiting.Id){waiting=centered;target=Free(waiting,target).Origin;}
 target=service.CenterWaiting(waiting,target,port,portAxis);
 c=unit.MEPModel.ConnectorManager.Connectors.Cast<Connector>().First(x=>x.Domain==Domain.DomainPiping&&x.ConnectorType==ConnectorType.End&&x.PipeSystemType==PipeSystemType.Sanitary&&!x.IsConnected&&x.Origin.DistanceTo(port)<.0001);
 service.Condense(id,null,fpt,sizes,c,waiting.GetTypeId(),RevitCompat.Id(Drain.Sys(waiting)),level,target,axis);}
 service.ConnectTrap(waiting,target);
 if(port!=null)Drain.CheckWaiting(waiting,port,portAxis,before,axis);
 if(port!=null&&(!Drain.Near(el,port).IsConnected||Drain.Near(el,port).Origin.DistanceTo(port)>.0001))throw new Exception("Mất kết nối máy.");
 if(group.Assimilate()!=TransactionStatus.Committed)throw new Exception("Không lưu được kết nối.");
 }catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}}
}class Filter:Autodesk.Revit.UI.Selection.ISelectionFilter{
 internal bool machines;
 public bool AllowElement(Element e)=>e is Pipe||machines&&e is FamilyInstance&&e.Category?.Id.Number64()==(long)BuiltInCategory.OST_MechanicalEquipment;
 public bool AllowReference(Reference r,XYZ p)=>false;}
 internal static void Run(Autodesk.Revit.UI.UIApplication app,int id,Action<string> notice){
 if(id==44){
  var dialog=new TrapSettingsWindow(settings);
  new System.Windows.Interop.WindowInteropHelper(dialog).Owner=app.MainWindowHandle;
  if(dialog.ShowDialog()==true){
   settings=dialog.Result;
   notice($"Đã áp dụng cho các bẫy tiếp theo trong phiên này. A = {settings.Inlet} mm, C = {settings.Bridge} mm.");
  }
  return;
 }
 var ui=app.ActiveUIDocument;var doc=ui.Document;var service=new Drain(doc);
 var filter=new Filter{machines=id>=40&&id<=42};
 Func<string,Reference> pick=s=>ui.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element,filter,s+" · Esc để dừng");
 if(id==43){while(true){var branch=pick("① Chọn đầu nhánh theo chiều thoát");var main=pick("② Chọn ống chờ nhận nước");service.JoinEnds((Pipe)doc.GetElement(main),main.GlobalPoint,(Pipe)doc.GetElement(branch),branch.GlobalPoint);notice("Đã căn tim và nối. Chọn tiếp hoặc Esc.");}}
 while(true){
 try{
 if(id==39){var vent=pick("Chọn vị trí đặt thông hơi trên ống");service.Condense(id,(Pipe)doc.GetElement(vent),vent.GlobalPoint,TrapSettings.Default.Sizes());notice(service.custom>0?"Thông hơi có phụ kiện tùy chỉnh. Kiểm tra kích thước.":"Đã tạo thông hơi. Chọn tiếp hoặc Esc.");continue;}

 var hit=pick("① Chọn máy hoặc đầu ống từ máy");var el=doc.GetElement(hit);
 var other=pick(el is Pipe?"Chọn máy hoặc ống thứ hai để nối":"② Chọn ống chờ nhận nước");
 Place(doc,service,id,el,hit.GlobalPoint,doc.GetElement(other),other.GlobalPoint);
 notice("B = "+service.UsedB.ToString("0.##")+" mm · Đã tạo bẫy, căn tim và nối ống chờ."+(service.custom>0?" Có "+service.custom+" phụ kiện tùy chỉnh.":""));
 }catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
 catch(Exception ex){notice("Không tạo được · "+ex.Message);return;}
 }} }}
