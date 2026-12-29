using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;
namespace XMEP.BoLenh {
internal static partial class Model {
 static void RightAngle(Document doc,MEPCurve first,MEPCurve leg,MEPCurve last,XYZ a,XYZ b,FamilySymbol shorter=null){
 ElementId family=null;
 FamilyInstance Fit(FamilyInstance fit){
 if(shorter==null)return fit;
 doc.Regenerate();
 if(fit.Symbol.Family.Id!=shorter.Family.Id)throw new InvalidOperationException("Khác family.");
 var id=fit.ChangeTypeId(shorter.Id);
 doc.Regenerate();
 if(id!=ElementId.InvalidElementId)fit=(FamilyInstance)doc.GetElement(id);
 if(fit.GetTypeId()!=shorter.Id)throw new InvalidOperationException("Sai loại cút.");
 return fit;
 }
 var tray=leg is CableTray;var type=doc.GetElement(first.GetTypeId());
 var ids=new[]{BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOWUP_PARAM,BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOWDOWN_PARAM}.Select(bp=>type.get_Parameter(bp)?.AsElementId()).Where(x=>x!=null&&x!=ElementId.InvalidElementId).ToArray();
 string detail="";
 var dir=(b-a).Normalize();
 var along=Straight(first).Direction;
 double bend=Math.Acos(Math.Min(1,Math.Abs(dir.DotProduct(along))))*180/Math.PI;
 var normal=XYZ.BasisZ.CrossProduct(along).Normalize();
 var frame=Nearest(Ends(leg),a,false).CoordinateSystem.BasisX;
 int start=Math.Abs(frame.DotProduct(normal))<.5?1:0;
 foreach(int rot in (tray||leg is Duct?new[]{start,start+2,1-start,3-start}:new[]{0})){
 using(var trial=new SubTransaction(doc)){
 trial.Start();
 try{
 if(rot!=0){ElementTransformUtils.RotateElement(doc,leg.Id,Line.CreateUnbound(a,dir),rot*Math.PI/2);doc.Regenerate();}
 Connector Near(MEPCurve c,XYZ p)=>Nearest(Ends(c),p,true);
 var f=Fit(InsertElbow(doc,first.Id,Near(first,a).Id,leg.Id,Near(leg,a).Id));doc.Regenerate();
 var t=Fit(InsertElbow(doc,leg.Id,Near(leg,b).Id,last.Id,Near(last,b).Id));doc.Regenerate();
 if(tray&&ids.Length!=0&&(!ids.Contains(f.Symbol.Id)||!ids.Contains(t.Symbol.Id)))throw new InvalidOperationException("Sai loại cút đứng.");
 var ln=Straight(leg);
 if(ln.Direction.DotProduct(dir)<0){
 if(shorter==null && leg is Autodesk.Revit.DB.Plumbing.Pipe && InGroup(first,SystemGroup.Fire) && f.Symbol.Id==t.Symbol.Id)family=f.Symbol.Family.Id;
 double gap=(b-a).GetLength()*304.8;
 double overlap=ln.Length*304.8;
 if(leg is Autodesk.Revit.DB.Plumbing.Pipe && Math.Abs(along.Z)<1e-6 && Math.Abs(dir.Z)>.01){

 double proposed=Math.Ceiling((gap+overlap+Math.Max(5.0,doc.Application.ShortCurveTolerance*304.8))*Math.Abs(dir.Z)/10)*10;
 throw new InvalidOperationException($"Thử độ chênh {proposed:F0} mm. Cút {f.Symbol.FamilyName} chồng {overlap:F1} mm dọc trục. Hai cút cần {((gap+overlap)*Math.Abs(dir.Z)):F1} mm theo chiều cao, chưa kể ống nối.");}
 throw new InvalidOperationException($"Hai cút {f.Symbol.FamilyName} chồng nhau {overlap:F1} mm. Dọc trục có {gap:F1} mm, hai cút chiếm {gap+overlap:F1} mm.");}
 if(ln.Direction.DotProduct(dir)<.99999)throw new InvalidOperationException("Đoạn giữa hai cút lệch hướng.");
 if(Ends(leg).Any(c=>!c.IsConnected))throw new InvalidOperationException("Đoạn giữa hai cút còn đầu hở.");
 var firstEnd=Nearest(Ends(first),a,false);var lastEnd=Nearest(Ends(last),b,false);
 if(!FittingPath(firstEnd,Nearest(Ends(leg),a,false),f.Id)||!FittingPath(Nearest(Ends(leg),b,false),lastEnd,t.Id))throw new InvalidOperationException("Cút chưa nối đủ.");
 if(shorter!=null){
 foreach(var elbow in new[]{f,t}){
 var ports=Ends(elbow).ToList();
 if(elbow.GetTypeId()!=shorter.Id||ports.Count!=2||ports.Any(c=>!c.IsConnected||Math.Abs(c.Radius-firstEnd.Radius)>1e-6))throw new InvalidOperationException("Sai cỡ cút ngắn hoặc hở đầu nối.");
 }}
 trial.Commit();return;
 }catch(Exception ex){detail+=(tray||leg is Duct?rot+" ":"")+ex.Message+" ";trial.RollBack();}
 }}
 if(family!=null){
 foreach(var candidate in ((Family)doc.GetElement(family)).GetFamilySymbolIds().Select(i=>(FamilySymbol)doc.GetElement(i)).Where(x=>System.Text.RegularExpressions.Regex.IsMatch(x.Name,@"^(short[ _-]*radius|sr|bán kính ngắn)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToArray()){
 try{RightAngle(doc,first,leg,last,a,b,candidate);return;}
 catch(InvalidOperationException e){detail+=" Cút ngắn: "+e.Message;}
 }}
 if(family!=null)throw new FireClearance($"Không lắp được hai cút {bend:0.##}°. "+detail);
 throw new InvalidOperationException($"Không lắp được hai cút {bend:0.##}°. "+detail);
 }
}
}
