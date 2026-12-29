using Autodesk.Revit.DB.Mechanical;using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
namespace XMEP.BoLenh {
internal partial class Drain:IFailuresPreprocessor {
 internal static XYZ Z=XYZ.BasisZ;
 internal Document doc;
internal bool pipeReversed; string failure;internal bool condensate;internal int custom;
 internal Drain(Document d){doc=d;}
 public FailureProcessingResult PreprocessFailures(FailuresAccessor a){
 if(condensate)foreach(var w in a.GetFailureMessages().ToList())if(w.GetSeverity()==FailureSeverity.Warning&&w.GetFailureDefinitionId()==BuiltInFailures.FamilyFailures.CustomFittingCreated){custom++;a.DeleteWarning(w);}
 foreach(var m in a.GetFailureMessages()){if(m.GetDescriptionText().Contains("DSC_uPVC_Cap")){failure=m.GetDescriptionText();return FailureProcessingResult.ProceedWithRollBack;}}var errors=a.GetFailureMessages().Where(x=>x.GetSeverity()!=FailureSeverity.Warning).ToArray();
 if(errors.Length==0)return FailureProcessingResult.Continue;
 pipeReversed=errors.All(x=>x.GetFailureDefinitionId()==BuiltInFailures.PipingFailures.DuctPipeModified);failure=errors[0].GetDescriptionText();return FailureProcessingResult.ProceedWithRollBack;}
 internal void Tx(Action op){
 using(var t=new Transaction(doc,"X-MEP · Ống nước")){
 t.Start();failure=null;pipeReversed=false;t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetClearAfterRollback(true).SetFailuresPreprocessor(this));
 try{op();doc.Regenerate();if(t.Commit()!=TransactionStatus.Committed)throw new Exception(failure??"Revit không chấp nhận kết nối.");}
 catch{if(t.GetStatus()==TransactionStatus.Started)t.RollBack();throw;}}}
 internal static Line L(Pipe p)=>((LocationCurve)p.Location).Curve as Line??throw new Exception("Chọn đoạn ống thẳng.");
 internal static Connector[] Ends(Element e)=>(e is Pipe p?p.ConnectorManager:((FamilyInstance)e).MEPModel.ConnectorManager).Connectors.Cast<Connector>().Where(c=>c.ConnectorType==ConnectorType.End).ToArray();
 internal static Connector Near(Element e,XYZ x)=>Ends(e).OrderBy(c=>c.Origin.DistanceTo(x)).First();
 static void Need(bool ok,string msg){if(!ok)throw new Exception(msg);}
 internal static XYZ Flat(XYZ x)=>new XYZ(x.X,x.Y,0);
 internal static double D(Pipe p)=>p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble();
 internal Pipe Segment(Pipe p,XYZ x,XYZ y){
 var q=Pipe.Create(doc,p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId(),p.GetTypeId(),p.ReferenceLevel.Id,x,y);
 q.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(D(p));return q;}
 internal Pipe Break(Pipe p,XYZ x){var q=doc.GetElement(PlumbingUtils.BreakCurve(doc,p.Id,x)) as Pipe;Need(q!=null,"Không tách được ống.");doc.Regenerate();return q;}
 internal FamilyInstance Bend(Pipe a,Pipe b,XYZ x){var f=doc.Create.NewElbowFitting(Near(a,x),Near(b,x));doc.Regenerate();return f;}
 internal static Connector Mate(Connector c)=>c.AllRefs.Cast<Connector>().FirstOrDefault(r=>r.Owner.Id!=c.Owner.Id&&r.ConnectorType==ConnectorType.End&&c.IsConnectedTo(r));
 internal static void Verify(IEnumerable<Element> parts,XYZ[] outer){
 var ends=parts.SelectMany(Ends).ToList();
 foreach(var pt in outer){var c=ends.FirstOrDefault(k=>k.Origin.DistanceTo(pt)<.001);Need(c!=null,"Đầu ngoài đã dịch chuyển.");ends.Remove(c);}
 foreach(var c in ends){var r=Mate(c);Need(r!=null&&r.Origin.DistanceTo(c.Origin)<.001&&r.CoordinateSystem.BasisZ.DotProduct(c.CoordinateSystem.BasisZ)<-.999,"Mối nối hở hoặc ngược chiều.");}}
 internal void Guard(Action change,Action check,params Pipe[] keep)=>GuardCore(change,check,null,keep);
 internal void GuardCore(Action change,Action check,List<Element> route,params Pipe[] keep){
 var outside=keep.SelectMany(Ends).Select(p=>new {p,c=Mate(p)}).Where(x=>x.c!=null).Select(x=>new {id=x.c.Owner.Id,pt=x.c.Origin,port=x.c.Id,pipeId=x.p.Owner.Id,pipePort=x.p.Id,pipePt=useSlopeParts||ventCheck||route!=null?x.p.Origin:x.c.Origin}).ToList();
 using(var g=new TransactionGroup(doc,"X-MEP · Nối ống")){
 g.Start();try{Tx(change);check();foreach(var r in outside){var e=doc.GetElement(r.id);Need(e!=null,"Mất phụ kiện đầu ngoài.");var c=route==null?Near(e,r.pt):Ends(e).SingleOrDefault(k=>k.Id==r.port);
 Need(c!=null,"Mất cổng kết nối đầu ngoài.");
 var mate=Mate(c);
 if(route!=null){
 Need(mate!=null&&mate.Owner is Pipe&&route.Any(k=>k.IsValidObject&&k.Id==mate.Owner.Id)&&c.IsConnectedTo(mate)&&mate.IsConnectedTo(c)&&mate.Origin.DistanceTo(r.pipePt)<.001&&
 (c.Origin.DistanceTo(r.pt)<.001||c.Origin.DistanceTo(r.pipePt)<.001)&&mate.Origin.DistanceTo(c.Origin)<=r.pt.DistanceTo(r.pipePt)+.00001,"Mất kết nối đầu ngoài tại "+r.id+".");
 continue;}
 if(useSlopeParts){
 // Both ends can have a pre-existing socket engagement. Preserve each port independently.
 Need(mate!=null&&mate.Owner.Id==r.pipeId&&mate.Id==r.pipePort&&mate.IsConnectedTo(c)&&c.IsConnectedTo(mate)
 &&c.Origin.DistanceTo(r.pt)<AxisTol&&mate.Origin.DistanceTo(r.pipePt)<AxisTol
 &&mate.Origin.DistanceTo(c.Origin)<=r.pt.DistanceTo(r.pipePt)+.00001,"Mất kết nối đầu ngoài.");
 continue;
 }
 Need(mate!=null&&(c.Origin.DistanceTo(r.pt)<.001||ventCheck&&c.Origin.DistanceTo(r.pipePt)<.001)&&mate.Origin.DistanceTo(r.pipePt)<.001&&(!ventCheck||mate.Origin.DistanceTo(c.Origin)<=r.pt.DistanceTo(r.pipePt)+.00001),"Mất kết nối đầu ngoài.");}g.Assimilate();}catch{if(g.GetStatus()==TransactionStatus.Started)g.RollBack();throw;}}}
 internal static void MoveEnd(Pipe p,XYZ from,XYZ to){
 var l=L(p);int i=l.GetEndPoint(0).DistanceTo(from)<l.GetEndPoint(1).DistanceTo(from)?0:1;
 Need(!Near(p,from).IsConnected,"Đầu cần nối đã có phụ kiện.");
 var fixedPt=l.GetEndPoint(1-i);Need((from-fixedPt).Normalize().DotProduct(to-fixedPt)>.05,"Không đủ chiều dài, thao tác sẽ đảo ống.");
 ((LocationCurve)p.Location).Curve=i==0?Line.CreateBound(to,fixedPt):Line.CreateBound(fixedPt,to);}
 internal void Slow(Pipe p,XYZ pick,XYZ offset){
 var l=L(p);Need(Math.Abs(l.Direction.Z)>.9999999,"Chọn trục đứng.");
 var a=l.GetEndPoint(0);var b=l.GetEndPoint(1);if(a.Z<b.Z){var z=a;a=b;b=z;}
 var s=Math.Max(D(p)*2.8,.8);var u=Flat(offset).Normalize();Need(u.GetLength()>.9,"Thiếu hướng lệch.");
 var m=l.Project(pick).XYZPoint;var x=m+Z*(1.55*s);var y=m-Z*(1.55*s);
 Need(a.Z-x.Z>s&&y.Z-b.Z>s,"Chọn gần giữa trục hoặc chọn đoạn dài hơn.");
 var h=x+(u-Z)*s;var k=y+(u+Z)*s;
 var list=new List<Element>();
 Guard(()=>{
 var other=Break(p,x);var top=L(p).Distance(a)<.001?p:other;var bot=top==p?other:p;
 MoveEnd(bot,x,y);var t=Segment(p,x,h);var mid=Segment(p,h,k);var low=Segment(p,k,y);doc.Regenerate();
 list.AddRange(new Element[]{top,bot,t,mid,low,Bend(top,t,x),Bend(t,mid,h),Bend(mid,low,k),Bend(low,bot,y)});
 },()=>Verify(list,new[]{a,b}),p);}
 internal void Join(int id,Pipe vert,Pipe horiz,XYZ side){
 if(Math.Abs(L(horiz).Direction.Z)>.9999999){var sw=vert;vert=horiz;horiz=sw;}
 var vl=L(vert);var hl=L(horiz);Need(Math.Abs(vl.Direction.Z)>.9999999&&Math.Abs(hl.Direction.Z)<.12,"Chọn một trục đứng và một ống ngang hoặc dốc nhẹ.");
 Need(vert.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId()==horiz.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId(),"Hai ống khác hệ thống.");
 bool collector=id==34;var main=collector?horiz:vert;var branch=collector?vert:horiz;
 var a=L(main).GetEndPoint(0);var b=L(main).GetEndPoint(1);var v=vl.GetEndPoint(0);
 var dir=hl.Direction;var axis=Flat(dir).Normalize();var h=hl.GetEndPoint(0);
 var center=h+dir*(Flat(v-h).DotProduct(axis)/Flat(dir).GetLength());
 Need(Flat(center-v).GetLength()<.001,"Tim nhánh và trục lệch trên mặt bằng. Căn tim trước khi nối.");
 Need(D(branch)<=D(main)+.0001,"Đường kính nhánh lớn hơn ống chính.");var near=Ends(branch).OrderBy(c=>c.Origin.DistanceTo(center)).First().Origin;
 var far=Ends(branch).OrderByDescending(c=>c.Origin.DistanceTo(center)).First().Origin;
 if(collector){Need(far.Z>center.Z,"Trục phải ở trên ống gom.");if(dir.DotProduct(WaterFlow.Upstream(dir,side,center))>0)dir=-dir;}
 else if((far-center).DotProduct(dir)<0)dir=-dir;
 Need(collector||dir.Z>=-1e-6,"Nhánh đang dốc ngược chiều về trục. Kiểm tra lại cao độ.");var s=Math.Max(3.5*D(main),.94);
 if(id==32)s=Math.Max(s,(near-center).DotProduct(dir));
 var joint=collector?center+s*dir:center-Z*(s*(Flat(dir).GetLength()-dir.Z));
 var knee=collector?center+Z*(s/(Flat(dir).GetLength()-dir.Z)):center+s*dir;
 Need((a-joint).DotProduct(b-joint)<0&&Math.Min(a.DistanceTo(joint),b.DistanceTo(joint))>D(main)*1.8,"Điểm đặt Y nằm ngoài ống hoặc quá gần đầu. Kéo dài ống chính qua điểm giao.");
 var list=new List<Element>();
 PrepareWye(main,branch,knee-joint);
 Guard(()=>{
 var q=Break(main,joint);MoveEnd(branch,near,knee);var link=Segment(branch,joint,knee);doc.Regenerate();
 var w=Junction(main,q,link,joint);
 list.AddRange(new Element[]{main,q,branch,link,w,Bend(link,branch,knee)});
 },()=>Verify(list,new[]{a,b,far}),main,branch);}
FamilyInstance Junction(Pipe main,Pipe q,Pipe link,XYZ joint){
 var delta=(Far(link,joint)-joint).Normalize();
 var ang=AngleBetween(L(main).Direction,delta);
 if(ang>Math.PI*.49){
 var result=doc.Create.NewTeeFitting(Near(main,joint),Near(q,joint),Near(link,joint));doc.Regenerate();
 Need(result!=null,"Thiếu tê phù hợp.");return result;
 }
 var choices=ProjectYs(main).ToList();
 string error=null;
 foreach(var candidate in new FamilySymbol[]{null}.Concat(choices)){
 using(var trial=new SubTransaction(doc)){
 trial.Start();
 try{
 var fit=candidate==null?doc.Create.NewTeeFitting(Near(main,joint),Near(q,joint),Near(link,joint)):PlaceY(main,q,link,joint,delta,ang,candidate);
 doc.Regenerate();
 Need(fit!=null&&!IsGenerated(fit.Symbol),"Sai loại phụ kiện Y.");
 CheckY(fit,main,q,link);
 trial.Commit();return fit;
 }catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
 catch(Exception ex){
 if(trial.GetStatus()==TransactionStatus.Started)trial.RollBack();
 if(error==null||candidate==choices.FirstOrDefault())error=(candidate?.FamilyName??"Routing")+": "+ex.Message;
 }
 }}
 Need(choices.Count==0,"Không đặt được phụ kiện dự án. "+error);
 var generated=PlaceY(main,q,link,joint,delta,ang,null);
 CheckY(generated,main,q,link);return generated;
 }
 static bool IsGenerated(FamilySymbol s)=>s.FamilyName.StartsWith("XMEP - Y ",StringComparison.OrdinalIgnoreCase);
 IEnumerable<FamilySymbol> ProjectYs(Pipe main){
 var rp=((PipeType)doc.GetElement(main.GetTypeId())).RoutingPreferenceManager;
 var rg=RoutingPreferenceRuleGroupType.Junctions;
 var seen=new HashSet<ElementId>();
 for(int i=0;i<rp.GetNumberOfRules(rg);i++){
 var rule=rp.GetRule(rg,i);
 var s=doc.GetElement(rule.MEPPartId) as FamilySymbol;
 if(s==null||IsGenerated(s))continue;
 bool ok=true;
 for(int j=0;j<rule.NumberOfCriteria;j++)if(rule.GetCriterion(j) is PrimarySizeCriterion size&&(D(main)<size.MinimumSize-1e-6||D(main)>size.MaximumSize+1e-6))ok=false;
 if(ok&&seen.Add(s.Id))yield return s;
 }
 if(seen.Count!=0)yield break;
 foreach(var s in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_PipeFitting).Cast<FamilySymbol>()){
 var part=s.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger();
 if(IsGenerated(s)||!(part==(int)PartType.Tee||part==(int)PartType.Wye))continue;
 var match=new[]{"PVC","PPR","HDPE","COPPER","STEEL","PEX","INOX"}.Any(k=>main.Name.IndexOf(k,StringComparison.OrdinalIgnoreCase)>=0&&(s.FamilyName+" "+s.Name).IndexOf(k,StringComparison.OrdinalIgnoreCase)>=0);
 if(match&&seen.Add(s.Id))yield return s;
 }
 }
 static void CheckY(FamilyInstance f,params Pipe[] pipes){
 var ports=Ends(f);Need(ports.Length==3,"Y phải có ba đầu.");
 foreach(var p in pipes){
 var port=ports.SingleOrDefault(c=>Mate(c)?.Owner.Id==p.Id);
 Need(port!=null&&Math.Abs(2*port.Radius-D(p))<.0001&&port.Origin.DistanceTo(Mate(port).Origin)<.001&&port.CoordinateSystem.BasisZ.DotProduct(Mate(port).CoordinateSystem.BasisZ)<-.9999,"Sai kích thước hoặc hở đầu Y.");
 }}
 FamilyInstance PlaceY(Pipe main,Pipe q,Pipe link,XYZ joint,XYZ delta,double ang,FamilySymbol project){
 var name=WyeName(D(main),D(link),ang);
 var sym=project??WyeSymbol(name);
 if(sym==null){
 Need(doc.LoadFamily(WyeFile(name),out Family loaded),"Không nạp được Y.");
 sym=(FamilySymbol)doc.GetElement(loaded.GetFamilySymbolIds().First());} if(!sym.IsActive)sym.Activate();
 var w=doc.Create.NewFamilyInstance(joint,sym,Autodesk.Revit.DB.Structure.StructuralType.NonStructural);

 doc.Regenerate();
 if(project!=null){
 bool three=w.Parameters.Cast<Parameter>().Any(k=>!k.IsReadOnly&&k.Definition.Name.ToUpperInvariant().Replace(" ","").Replace("_","").EndsWith("DIAMETER3"));
 foreach(var p in w.Parameters.Cast<Parameter>().Where(k=>!k.IsReadOnly&&k.StorageType==StorageType.Double)){
 var key=p.Definition.Name.ToUpperInvariant().Replace(" ","").Replace("_","").Replace("NOMINAL","");
 var suffix=System.Text.RegularExpressions.Regex.Match(p.Definition.Name,@"(?:^|[_ .-])(?:NOMINAL[ _-]*)?(DIAMETER|RADIUS)[ _-]*([123])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 if(suffix.Success)key=suffix.Groups[1].Value.ToUpperInvariant()+suffix.Groups[2].Value;
 if(key=="ANGLE"||key=="GÓC")p.Set(ang);
 if(key=="RADIUS1"||key=="RADIUS2")p.Set(D(main)/2);
 if(key=="RADIUS3")p.Set(D(link)/2);
 if(key=="DIAMETER1")p.Set(D(main));
 if(key=="DIAMETER2")p.Set(three?D(main):D(link));
 if(key=="DIAMETER3")p.Set(D(link));
 }
 doc.Regenerate();
 }
 Func<Connector,XYZ> vec=r=>r.CoordinateSystem.BasisZ;
 Func<Connector> third=()=>Ends(w).Single(r=>!Ends(w).Any(o=>vec(o).DotProduct(vec(r))<-.999));
 Func<Connector> first=()=>Ends(w).OrderBy(r=>vec(r).DotProduct(vec(third()))).First();
 Action<XYZ,XYZ> rotate=(src,dest)=>{var normal=src.CrossProduct(dest);var angle=src.AngleTo(dest);if(angle<1e-7)return;
 if(normal.GetLength()<1e-8)normal=src.CrossProduct(Math.Abs(src.Z)<.7?Z:XYZ.BasisX);
 ElementTransformUtils.RotateElement(doc,w.Id,Line.CreateUnbound(joint,normal),angle);doc.Regenerate();};
 var forward=L(main).Direction;if(forward.DotProduct(delta)>0)forward=-forward;
 rotate(vec(first()),forward);
 var fromNormal=forward.CrossProduct(vec(third())).Normalize();
 var toNormal=forward.CrossProduct(delta).Normalize();
 var roll=Math.Atan2(forward.DotProduct(fromNormal.CrossProduct(toNormal)),fromNormal.DotProduct(toNormal));
 if(Math.Abs(roll)>1e-8){ElementTransformUtils.RotateElement(doc,w.Id,Line.CreateUnbound(joint,forward),roll);doc.Regenerate();}
 var p0=first().Origin;var p1=third().Origin;
 var intersection=p1-vec(third())*(forward.CrossProduct(p1-p0).GetLength()/forward.CrossProduct(vec(third())).GetLength());
 ElementTransformUtils.MoveElement(doc,w.Id,joint-intersection);doc.Regenerate();
 foreach(var seg in new[]{main,q,link}){
 var con=Near(seg,joint);var port=Ends(w).OrderBy(r=>vec(r).DotProduct(vec(con))).First();
 Need(vec(con).DotProduct(vec(port))<-.9999,"Góc đầu Y không khớp "+vec(port)+" "+vec(con));
 Need(Math.Abs(2*port.Radius-D(seg))<.0001,"Sai đường kính cổng Y.");var pt=port.Origin;MoveEnd(seg,joint,pt);doc.Regenerate();Near(seg,pt).ConnectTo(Near(w,pt));doc.Regenerate();}
return w;
 }
 internal void Slope(Pipe p,XYZ pick,double percent){
 var l=L(p);var low=Near(p,pick).Origin;var high=Ends(p).OrderByDescending(c=>c.Origin.DistanceTo(low)).First().Origin;
 var len=Flat(high-low).GetLength();Need(len>.1&&Math.Abs(l.Direction.Z)<.2,"Chọn ống ngang hoặc dốc nhẹ.");
 Need(percent>0&&percent<=20,"Nhập độ dốc trên 0 và tối đa 20%.");
 var target=high+Z*(low.Z+len*percent/100-high.Z);
 Guard(()=>MoveEnd(p,high,target),()=>Verify(new[]{p},new[]{low,target}),p);}
 internal void ConvertPair(Element first){
 Func<Element,bool> bend=e=>{if(!(e is FamilyInstance f)||f.Category.Id.Number64()!=(long)BuiltInCategory.OST_PipeFitting)return false;var ports=Ends(f);return ports.Length==2&&Math.Abs(ports[0].CoordinateSystem.BasisZ.DotProduct(ports[1].CoordinateSystem.BasisZ)+.7071)<.035;};
 Func<Element,Element[]> adj=e=>Ends(e).Select(c=>Mate(c)?.Owner).Where(x=>x!=null).ToArray();
 Pipe mid=first as Pipe;
 if(mid==null&&bend(first)){var options=adj(first).OfType<Pipe>().Where(p=>adj(p).Count(bend)==2).ToList();Need(options.Count==1,"Chọn ống ngắn giữa hai cút 45°.");mid=options[0];}
 Need(mid!=null&&adj(mid).Count(bend)==2,"Cần hai cút 45° đã nối với nhau qua một đoạn ống ngắn. Chọn đoạn đó hoặc một cút.");
 var elbows=adj(mid);var pipes=elbows.SelectMany(adj).OfType<Pipe>().Where(p=>p.Id!=mid.Id).ToArray();
 Need(pipes.Length==2&&pipes[0].Id!=pipes[1].Id,"Cần có ống ở hai đầu cụm cút.");
 var a=pipes[0];var b=pipes[1];var u=L(a).Direction;var v=L(b).Direction;
 Need(Math.Abs(u.DotProduct(v))<.04,"Hai ống ngoài phải vuông góc.");
 var x=Near(a,L(mid).Evaluate(.5,true)).Origin;var y=Near(b,L(mid).Evaluate(.5,true)).Origin;
 Need(Mate(Near(a,x))?.Owner.Id==elbows[0].Id&&Mate(Near(b,y))?.Owner.Id==elbows[1].Id,"Không xác định được hai đầu nối.");
 var n=u.CrossProduct(v);var corner=x+u*((y-x).CrossProduct(v).DotProduct(n)/n.DotProduct(n));
 Need((corner-y).CrossProduct(v).GetLength()<.001,"Hai ống lệch mặt phẳng.");
 var far=new[]{Ends(a).Single(c=>c.Origin.DistanceTo(x)>.001).Origin,Ends(b).Single(c=>c.Origin.DistanceTo(y)>.001).Origin};
 FamilyInstance result=null;
 Guard(()=>{var ids=new[]{mid.Id,elbows[0].Id,elbows[1].Id};
 var allowed=new HashSet<ElementId>(ids);
 foreach(var key in ids)foreach(var child in doc.GetElement(key).GetDependentElements(null)){
 var cat=doc.GetElement(child)?.Category?.Id.Number64();
 if(cat==(long)BuiltInCategory.OST_PipeFittingCenterLine||cat==(long)BuiltInCategory.OST_PipeCurvesCenterLine)allowed.Add(child);}
 Need(doc.Delete(ids).All(i=>allowed.Contains(i)),"Cụm có đối tượng phụ thuộc. Đã hủy để tránh xóa nhầm.");doc.Regenerate();
 MoveEnd(a,x,corner);MoveEnd(b,y,corner);doc.Regenerate();result=Bend(a,b,corner);},()=>Verify(new Element[]{a,b,result},far));}
internal static bool Handles(int id)=>id==1||id==3||id==31||id==32||id==34||id==38;
 internal static string Hint(int id){
 switch(id){
 case 1:return "Đặt độ dốc theo view, tuyến hoặc các ống thoát được chọn.";
 case 3:return "Chọn ống ngắn nằm giữa hai cút 45° hoặc chọn một cút trong cặp đã nối.";
 case 31:return "Chọn nhánh và trục thẳng hàng trên mặt bằng. X-MEP đặt Y gần trục.";
 case 32:return "Chọn nhánh và trục. Giữ khoảng lùi theo đầu nhánh khi đủ chỗ đặt Y.";
 case 34:return "Chọn trục và ống gom đi qua chân trục. Với ống gom ngang, bấm về phía thoát.";
 default:return "Chọn gần giữa trục đứng. X-MEP dùng bốn cút 45° và lệch theo bên phải hình chiếu.";}
 }
 class Filter:Autodesk.Revit.UI.Selection.ISelectionFilter{
 public int id;
 public bool AllowElement(Element e)=>e is Pipe||id==3&&e is FamilyInstance&&e.Category?.Id.Number64()==(long)BuiltInCategory.OST_PipeFitting;
 public bool AllowReference(Reference r,XYZ p)=>false;}
 internal void Run(Autodesk.Revit.UI.UIApplication app,int id){
 var ui=app.ActiveUIDocument;double percent=1;
 Func<string,Reference> pick=msg=>ui.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element,new Filter{id=id},msg+" · Esc để dừng");
 while(true){
 var r=pick(id==34?"① Chọn chân trục thoát":id==31||id==32?"① Chọn nhánh thoát về trục":Hint(id));var a=doc.GetElement(r);
 if(id==3)ConvertPair(a);
 else if(id==1)Slope((Pipe)a,r.GlobalPoint,percent);
 else if(id==38)Slow((Pipe)a,r.GlobalPoint,doc.ActiveView.RightDirection);
 else {var s=pick(id==34?"② Chọn ống gom phía nước thoát":"② Chọn trục đứng nhận nước");Join(id,(Pipe)a,(Pipe)doc.GetElement(s),Math.Abs(L((Pipe)a).Direction.Z)<.2?r.GlobalPoint:s.GlobalPoint);}
 }}
internal static long Sys(Pipe p)=>p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId().Number64();
internal static bool Eligible(Pipe p)=>p!=null&&p.Location is LocationCurve lc&&lc.Curve is Line l&&Math.Abs(l.Direction.Z)<.21&&(p.Document.GetElement(RevitCompat.Id(Sys(p))) as PipingSystemType)?.SystemClassification==MEPSystemClassification.Sanitary;
internal static IEnumerable<Pipe> Next(Connector start){
 var stack=new Stack<Connector>();var seen=new HashSet<long>{start.Owner.Id.Number64()};stack.Push(start);
 while(stack.Count>0){
 var to=Mate(stack.Pop());if(to==null||!seen.Add(to.Owner.Id.Number64()))continue;
 if(to.Owner is Pipe p){yield return p;continue;}
 if(to.Owner.Category?.Id.Number64()==(long)BuiltInCategory.OST_PipeFitting)foreach(var e in Ends(to.Owner))stack.Push(e);
 }}
internal static List<Pipe> Network(Pipe seed,HashSet<long> limit=null){
 var pipes=new List<Pipe>{seed};var seen=new HashSet<long>{seed.Id.Number64()};
 for(int i=0;i<pipes.Count;i++)foreach(var p in Ends(pipes[i]).SelectMany(Next))
 if(seen.Add(p.Id.Number64())&&(limit==null||limit.Contains(p.Id.Number64()))&&Eligible(p)&&Sys(p)==Sys(seed))pipes.Add(p);
 return pipes;}
internal static List<List<Pipe>> Groups(IEnumerable<Pipe> pipes){
 var all=pipes.Where(Eligible).ToList();var left=new HashSet<long>(all.Select(p=>p.Id.Number64()));var result=new List<List<Pipe>>();
 foreach(var p in all)if(left.Contains(p.Id.Number64())){var g=Network(p,left);result.Add(g);left.ExceptWith(g.Select(q=>q.Id.Number64()));}return result;}
internal static List<Pipe> ViewPipes(Document d)=>new FilteredElementCollector(d,d.ActiveView.Id).OfClass(typeof(Pipe)).Cast<Pipe>().Where(Eligible).ToList();
internal void Grade(List<Pipe> pipes,double pct,XYZ pick=null){
 Need(pipes.Count>0&&pct>0&&pct<=20,"Độ dốc hoặc tuyến không hợp lệ.");
 var ids=new HashSet<long>(pipes.Select(p=>p.Id.Number64()));
 var ends=pipes.SelectMany(Ends).ToList();
 var points=pipes.ToDictionary(p=>p.Id.Number64(),p=>new[]{L(p).GetEndPoint(0),L(p).GetEndPoint(1)});
 var existing=ends.Select(c=>new {id=c.Owner.Id.Number64(),point=c.Origin,mate=Mate(c)?.Owner.Id.Number64()}).ToList();
 var anchors=ends.Where(c=>c.IsConnected&&!Next(c).Any(q=>ids.Contains(q.Id.Number64()))).ToList();
 var free=ends.Where(c=>!c.IsConnected).ToList();
 var root=(anchors.Any()?anchors:free.Any()?free:ends).OrderBy(c=>Math.Round(c.Origin.Z,5)).ThenBy(c=>pick==null?0:c.Origin.DistanceTo(pick)).First();
 Need(anchors.Any()||free.Any(),"Không thể xác định đầu ra của vòng kín.");var fixedPt=root.Origin;var rootPipe=(Pipe)root.Owner;
 var todo=new List<Tuple<Pipe,XYZ>>{Tuple.Create(rootPipe,fixedPt)};var used=new HashSet<long>{rootPipe.Id.Number64()};
 for(int i=0;i<todo.Count;i++){
 var step=todo[i];foreach(var c in Ends(step.Item1))foreach(var q in Next(c)){
 if(ids.Contains(q.Id.Number64())&&used.Add(q.Id.Number64()))todo.Add(Tuple.Create(q,Near(q,c.Origin).Origin));}}
 Need(todo.Count==pipes.Count,"Không xác định đủ các đoạn nối.");
 var boundary=ends.SelectMany(Next).Where(p=>!ids.Contains(p.Id.Number64())&&Eligible(p)).Distinct().ToDictionary(p=>p,p=>L(p).Direction);
 var targets=new Dictionary<long,double>();
 foreach(var step in todo){
 var p=step.Item1;var pair=points[p.Id.Number64()];var dz=pair[1].Z-pair[0].Z;
 var sign=Math.Abs(dz)>.0001?Math.Sign(dz):(pair[0].DistanceTo(step.Item2)<.001?1:-1);
 targets[p.Id.Number64()]=sign*pct/100;
 Need(!p.Pinned&&p.GroupId==ElementId.InvalidElementId,"Tuyến chứa ống bị khóa hoặc thuộc nhóm.");}
 Func<Pipe,double> residual=p=>{var l=L(p);var diff=l.GetEndPoint(1)-l.GetEndPoint(0);return targets[p.Id.Number64()]*Flat(diff).GetLength()-diff.Z;};
 Guard(()=>{
 foreach(var step in todo){
 var p=step.Item1;var err=residual(p);if(Math.Abs(err)<.000001)continue;
 var l=L(p);var a=l.GetEndPoint(0);var b=l.GetEndPoint(1);
 if(points[p.Id.Number64()][0].DistanceTo(step.Item2)<.001)b+=Z*err;else a-=Z*err;
 ((LocationCurve)p.Location).Curve=Line.CreateBound(a,b);doc.Regenerate();}
 },()=>{
 foreach(var kv in boundary)Need(kv.Value.IsAlmostEqualTo(L(kv.Key).Direction,1e-5),"Ống ngoài phạm vi bị đổi dốc.");foreach(var p in pipes)Need(Math.Abs(residual(p))<.00005,"Revit không giữ được độ dốc đồng bộ. Đã hoàn tác tuyến.");
 Need(Near(rootPipe,fixedPt).Origin.DistanceTo(fixedPt)<.002,"Cao độ đầu giữ thay đổi.");
 foreach(var r in existing){
 var p=(Pipe)doc.GetElement(RevitCompat.Id(r.id));var c=Ends(p).OrderBy(k=>Flat(k.Origin-r.point).GetLength()).First();var other=Mate(c);
 Need(other?.Owner.Id.Number64()==r.mate&&(other==null||other.Origin.DistanceTo(c.Origin)<.001),"Phát hiện mất kết nối.");}
 });}
class SanitaryFilter:Autodesk.Revit.UI.Selection.ISelectionFilter{
 public bool AllowElement(Element e)=>Eligible(e as Pipe);
 public bool AllowReference(Reference r,XYZ pt)=>false;}
internal void SlopeTool(Autodesk.Revit.UI.UIApplication app,Action<string> notify){
 var ui=app.ActiveUIDocument;
 var dialog=new System.Windows.Window{Title="X-MEP · Đặt độ dốc",Width=395,SizeToContent=System.Windows.SizeToContent.Height,ResizeMode=System.Windows.ResizeMode.NoResize,WindowStartupLocation=System.Windows.WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.White};
 new System.Windows.Interop.WindowInteropHelper(dialog){Owner=app.MainWindowHandle};
 var panel=new System.Windows.Controls.StackPanel{Margin=new System.Windows.Thickness(16)};dialog.Content=panel;
 var blue=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0,103,185));
 var light=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(235,247,255));
 var field=new System.Windows.Controls.Grid();
 var input=new System.Windows.Controls.TextBox{Text="1",FontSize=32,FontWeight=System.Windows.FontWeights.SemiBold,Foreground=blue,Background=light,BorderBrush=blue,BorderThickness=new System.Windows.Thickness(2),TextAlignment=System.Windows.TextAlignment.Center,Padding=new System.Windows.Thickness(6)};
 field.Children.Add(input);field.Children.Add(new System.Windows.Controls.TextBlock{Text="%",FontSize=23,Foreground=blue,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,VerticalAlignment=System.Windows.VerticalAlignment.Center,Margin=new System.Windows.Thickness(0,0,20,0),IsHitTestVisible=false});
 panel.Children.Add(field);
 var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new System.Windows.Thickness(-3,12,-3,0)};panel.Children.Add(grid);
 int mode=-1;double pct=0;
 foreach(string text in new[]{"Cả view","Chọn tuyến","Tùy chọn"}){
 int key=grid.Children.Count;
 var btn=new System.Windows.Controls.Button{Content=text,FontSize=14,Height=40,Margin=new System.Windows.Thickness(3),IsDefault=key==1,Background=key==1?blue:light,Foreground=key==1?System.Windows.Media.Brushes.White:blue,BorderBrush=blue};
 btn.Click+=(o,e)=>{if(!double.TryParse(input.Text.Trim().TrimEnd('%').Replace(',','.'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out pct)||!(pct>0&&pct<=20)){input.BorderBrush=System.Windows.Media.Brushes.Red;input.ToolTip="Nhập trên 0 đến 20%";input.Focus();input.SelectAll();return;}mode=key;dialog.DialogResult=true;};
 grid.Children.Add(btn);}
 dialog.PreviewKeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.Escape)dialog.Close();};
 dialog.Loaded+=(o,e)=>{input.Focus();input.SelectAll();};if(dialog.ShowDialog()!=true)return;
 var filter=new SanitaryFilter();int count=0,failed=0;string last="";
 while(true){
 List<List<Pipe>> batches;XYZ pick=null;
 if(mode==0){var all=ViewPipes(doc);Need(all.Count>0,"View không có ống thoát ngang hoặc dốc nhẹ.");
 var confirm=new Autodesk.Revit.UI.TaskDialog("X-MEP · Cả view"){MainInstruction="Đặt "+pct+"% cho "+all.Count+" ống thoát trong view?",MainContent=string.Join(Environment.NewLine,all.GroupBy(Sys).Select(g=>doc.GetElement(RevitCompat.Id(g.Key)).Name+" · "+g.Count()+" ống")),CommonButtons=Autodesk.Revit.UI.TaskDialogCommonButtons.Yes|Autodesk.Revit.UI.TaskDialogCommonButtons.Cancel,DefaultButton=Autodesk.Revit.UI.TaskDialogResult.Cancel};
 if(confirm.Show()!=Autodesk.Revit.UI.TaskDialogResult.Yes)return;
 batches=Groups(all);}
 else if(mode==1){var r=ui.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element,filter,"Chọn một ống trên tuyến thoát · Esc để dừng");pick=r.GlobalPoint;batches=new List<List<Pipe>>{Network((Pipe)doc.GetElement(r))};}
 else{var sel=ui.Selection.PickObjects(Autodesk.Revit.UI.Selection.ObjectType.Element,filter,"Quét hoặc chọn từng ống · Finish để áp dụng · Esc để dừng");
 batches=Groups(sel.Select(r=>(Pipe)doc.GetElement(r)).GroupBy(p=>p.Id.Number64()).Select(g=>g.First()));}
 using(var group=new TransactionGroup(doc,"X-MEP · Độ dốc "+pct+"%")){
 group.Start();int good=0;try{
 foreach(var batch in batches){try{Grade(batch,pct,pick);good+=batch.Count;}
 catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
 catch(Exception ex){failed+=batch.Count;last=ex.Message;}}
 if(good>0)group.Assimilate();else group.RollBack();count+=good;
 }catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}}
 notify("Đã đặt "+pct+"% cho "+count+" ống."+(failed>0?" Bỏ qua "+failed+" ống. "+last:""));
 if(mode==0)return;
 }}
bool ventCheck; internal Pipe TrapOutlet; internal double UsedB;
internal void Condense(int id,Pipe src,XYZ pick,double[] sizes,Connector unit=null,ElementId pipeType=null,ElementId sys=null,ElementId lv=null,XYZ referenceEnd=null,XYZ waitingAxis=null){
 condensate=true;custom=0;var vent=id==39;ventCheck=vent;var z=Z;double mm=1/304.8;
 var d=sizes[0]*mm;double A=sizes[1]*mm,B=sizes[2]*mm,C=sizes[3]*mm,H=sizes[4]*mm,grade=sizes[5]*.01;
 if(vent){d=D(src);A=d<=27.01*mm?100*mm:Math.Max(100*mm,5*d);}var parts=new List<Element>();var outer=new List<XYZ>();
 var port=unit??Near(src,pick);
 var inlet=port.Radius*2;if(!vent&&referenceEnd==null)d=inlet;if(!vent)Need(!port.IsConnected,"Chọn đầu ống trống.");
 var u=Flat(vent?L(src).Direction:port.CoordinateSystem.BasisZ).Normalize();
 Need(u.GetLength()>.99,"Cần đầu nối nằm ngang.");
 if(unit!=null)Need(Math.Abs(2*port.Radius-inlet)<.001,"Đường kính phải khớp với đầu chờ của thiết bị.");
 else if(!vent)Need(Math.Abs(D(src)-inlet)<.001,"Đường kính phải khớp ống được chọn.");
 var origin=port.Origin;
 Guard(()=>{
 var rpm=((PipeType)doc.GetElement(unit==null?src.GetTypeId():pipeType)).RoutingPreferenceManager;
 var gg=RoutingPreferenceRuleGroupType.Elbows;
 int count=rpm.GetNumberOfRules(gg);
 bool patch=Math.Abs(d*304.8-27)<.0001&&count==2&&
 (doc.GetElement(rpm.GetRule(gg,0).MEPPartId) as FamilySymbol)?.FamilyName=="PF_Bend uPVC DN20-25 Sch 40"&&
 (rpm.GetRule(gg,0).GetCriterion(0) as PrimarySizeCriterion)?.MaximumSize<d&&
 (rpm.GetRule(gg,1).GetCriterion(0) as PrimarySizeCriterion)?.MinimumSize>d;
 if(patch){var rule=new RoutingPreferenceRule(rpm.GetRule(gg,0).MEPPartId,"X-MEP temp");rule.AddCriterion(new PrimarySizeCriterion(d,d));rpm.AddRule(gg,rule,0);}
 Func<XYZ,XYZ,Pipe> make=(p,q)=>{var r=Segment(src,p,q);r.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(d);parts.Add(r);return r;};
 Func<Pipe,Pipe,Pipe,XYZ,FamilyInstance> tee=(a,b,c,p)=>{var f=doc.Create.NewTeeFitting(Near(a,p),Near(b,p),Near(c,p));doc.Regenerate();parts.Add(f);return f;};
 if(vent){
 var line=L(src);var x=line.Project(pick).XYZPoint;Need(Math.Abs(line.Direction.Z)<.12&&D(src)>=d-.0001,"Chọn ống ngang có đường kính đủ lớn.");
 outer.Add(line.GetEndPoint(0));outer.Add(line.GetEndPoint(1));var other=Break(src,x);parts.Add(src);parts.Add(other);
 var y=x+A*z;var t=y+u*Math.Max(4*d,.32);var tip=t-z*Math.Min(.6*A,Math.Max(.24,d*3));
 var up=make(x,y);var over=make(y,t);var down=make(t,tip);doc.Regenerate();tee(src,other,up,x);parts.Add(Bend(up,over,y));parts.Add(Bend(over,down,t));outer.Add(tip);
 }else{
 var rise=id==40?1:-1;
 var p1=origin+A*(u-grade*z);var p2=p1+rise*B*z;var p3=p2+C*(u-grade*z);var p4=p3-rise*H*z;var outPt=p4+Math.Max(.35,A)*(u-grade*z);
 if(unit==null){var l=L(src);outer.Add(Ends(src).OrderByDescending(c=>c.Origin.DistanceTo(origin)).First().Origin);p1=origin+A*l.Direction*Math.Sign(l.Direction.DotProduct(u));
 var diff=p1-(origin+A*(u-grade*z));p2+=diff;p3+=diff;p4+=diff;outPt+=diff;MoveEnd(src,origin,p1);}
 else{src=Pipe.Create(doc,sys,pipeType,lv,origin,p1);src.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(inlet);doc.Regenerate();Near(src,origin).ConnectTo(unit);}
 if(referenceEnd!=null){
  if(waitingAxis!=null){
    // Fit the bridge between the two vertical legs to the waiting pipe axis.
    var discharge=-Flat(waitingAxis).Normalize();
    Need(discharge.DotProduct(u)>.01,"Đầu chờ quay ngược hướng xả.");
    var along=Flat(referenceEnd-p2).DotProduct(discharge);
    var lateral=Flat(referenceEnd-p2)-discharge*along;
    var bridge=discharge*C+lateral;
    var runLength=bridge.GetLength();
    var oldRise=p4.Z-p3.Z;
    p3=p2+bridge-Z*(grade*runLength);
    p4=p3+Z*oldRise;
    outPt=p4+(discharge-Z*grade)*Math.Max(.35,A);
 }
 var lift=referenceEnd.Z-outPt.Z;
 if(waitingAxis!=null){
    var dir=waitingAxis.Normalize();
    lift+=dir.Z*Flat(outPt-referenceEnd).DotProduct(Flat(dir))/Flat(dir).DotProduct(Flat(dir));
 }

 // Keep the outlet above the trap bottom with room for both fittings.
 if(id!=40){
   var extra=Math.Max(0,2.8*d-(p4.Z+lift-p3.Z));
   B+=extra;p2-=extra*z;p3-=extra*z;
 }
 if(id==40 && B+lift<2.8*d){var add=2.8*d-B-lift;p2+=add*z;p3+=add*z;B+=add;}
 if(id!=40){p4+=lift*z;outPt+=lift*z;lift=0;}
 B+=rise*lift;p2+=lift*z;p3+=lift*z;p4+=lift*z;outPt+=lift*z;
 }
 if(Math.Abs(inlet-d)>.0001){
 var join=origin+(p1-origin)*.44;
 MoveEnd(src,p1,join);
 parts.Add(src);var next=Segment(src,join,p1);
 next.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(d);doc.Regenerate();
 var reducer=doc.Create.NewTransitionFitting(Near(src,join),Near(next,join));doc.Regenerate();
 Need(reducer!=null&&Ends(reducer).Length==2&&Ends(reducer).All(k=>Mate(k)!=null),"Không nối được côn thu.");
 parts.Add(reducer);src=next;
 }
 UsedB=B*304.8;
 parts.Add(src);var leg=make(p1,p2);var run=make(p2,p3);var tail=make(p3,p4);var outlet=make(p4,outPt);TrapOutlet=outlet;outer.Add(outPt);doc.Regenerate();
 parts.Add(TrapBend(src,leg,p1));
 if(id==40){parts.Add(TrapBend(leg,run,p2));parts.Add(TrapBend(run,tail,p3));}
 else{
 var loc=id==41?p2:p3;var end=loc+(id==41?-1:1)*(p3-p2).Normalize()*Math.Max(.28,d*3);
 var stub=make(loc,end);doc.Regenerate();tee(run,stub,id==41?leg:tail,loc);
 if(id==41)parts.Add(TrapBend(run,tail,p3));else parts.Add(TrapBend(leg,run,p2));
 var capType=ElementId.InvalidElementId;
 var dn=(int)Math.Round(d*304.8);
 if((dn==21||dn==27||dn==34)&&Math.Abs(d*304.8-dn)<.05&&((PipeType)doc.GetElement(src.GetTypeId())).Name.IndexOf("uPVC",StringComparison.OrdinalIgnoreCase)>=0){
 string fam="XMEP_NapXa_DN"+dn;
 var symbol=new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_PipeFitting).Cast<FamilySymbol>().FirstOrDefault(k=>k.FamilyName==fam);
 if(symbol==null){
 Family loaded;
 var path=RevitCompat.CapPath(dn);
 Need(doc.LoadFamily(path,out loaded),"Không nạp được nắp xả XMEP.");
 symbol=(FamilySymbol)doc.GetElement(loaded.GetFamilySymbolIds().First());}
 if(!symbol.IsActive)symbol.Activate();doc.Regenerate();capType=symbol.Id;}
 if(capType==ElementId.InvalidElementId)PlumbingUtils.PlaceCapOnOpenEnds(doc,stub.Id,capType);
 else{
 var stubEnd=Near(stub,end);var at=stubEnd.Origin;var axis=-stubEnd.CoordinateSystem.BasisZ;
 var inst=doc.Create.NewFamilyInstance(at,(FamilySymbol)doc.GetElement(capType),Autodesk.Revit.DB.Structure.StructuralType.NonStructural);doc.Regenerate();
 var initial=Ends(inst).Single().CoordinateSystem.BasisZ;var rot=initial.CrossProduct(axis);var angle=initial.AngleTo(axis);
 if(angle>1e-7)ElementTransformUtils.RotateElement(doc,inst.Id,Line.CreateUnbound(at,rot.GetLength()<1e-7?Z:rot.Normalize()),angle);
 doc.Regenerate();var delta=at-Ends(inst).Single().Origin;
 if(delta.GetLength()>1e-7)ElementTransformUtils.MoveElement(doc,inst.Id,delta);
 doc.Regenerate();Ends(inst).Single().ConnectTo(Near(stub,at));}
 doc.Regenerate();
 if(capType!=ElementId.InvalidElementId){
 var cap=Mate(Near(stub,end))?.Owner as FamilyInstance;
 Need(cap!=null&&cap.GetTypeId()==capType,"Sai loại nắp xả.");
 Need(cap.get_Geometry(new Options{DetailLevel=ViewDetailLevel.Fine}).Cast<GeometryObject>().SelectMany(o=>o is GeometryInstance gi?gi.GetInstanceGeometry().Cast<GeometryObject>():new[]{o}).OfType<Solid>().Any(o=>o.Volume>1e-9),"Nắp xả thiếu hình khối.");
 parts.Add(cap);}
 Need(Mate(Near(stub,end))!=null,"Loại ống chưa có nắp bịt phù hợp.");
 }
 parts.Add(TrapBend(tail,outlet,p4));}
 if(patch){rpm.RemoveRule(gg,0);Need(rpm.GetNumberOfRules(gg)==count,"Quy tắc co thay đổi.");} },()=>{Verify(parts,outer.ToArray());foreach(var p in parts.OfType<Pipe>())foreach(var c in Ends(p)){var mate=Mate(c);if(mate!=null)Need(Math.Abs(c.Radius-mate.Radius)<.0001,"Đường kính đầu nối không khớp.");}},src==null?new Pipe[0]:new[]{src});}
internal class Slide{
 internal Pipe pipe,anchor;internal XYZ start,axis,at,far;internal Element fitting;
 internal List<Element> group=new List<Element>();
 internal void Shift(Document doc,XYZ delta){
 if(delta.GetLength()<1e-7)return;
 if(anchor!=null){var c=Near(anchor,at);c.DisconnectFrom(Mate(c));}
 ElementTransformUtils.MoveElements(doc,group.Select(k=>k.Id).ToList(),delta);doc.Regenerate();
 if(anchor!=null){
 MoveEnd(anchor,at,at+delta);doc.Regenerate();
 Near(anchor,at+delta).ConnectTo(Near(fitting,at+delta));doc.Regenerate();}
 }
}
Slide Path(Pipe p,Connector c,XYZ u){
 var s=new Slide{pipe=p,start=c.Origin};s.group.Add(p);
 var next=Mate(Ends(p).Single(k=>k.Id!=c.Id));
 if(next==null)return s;
 for(int n=0;n<2;n++){
 var f=next.Owner as FamilyInstance;Need(f!=null&&f.MEPModel is MechanicalFitting mf&&mf.PartType==PartType.Elbow&&Ends(f).Length==2,"Đầu xa cần cút hoặc đầu tự do.");
 s.group.Add(f);var other=Mate(Ends(f).Single(k=>k.Id!=next.Id));
 Need(other!=null&&other.Owner is Pipe,"Thiếu đoạn ống sau cút.");
 var q=(Pipe)other.Owner;var v=L(q).Direction;
 if(Math.Abs(v.Z)>.999||Math.Abs(Flat(v).Normalize().DotProduct(u))<.002){
 s.axis=v;s.at=other.Origin;s.far=Ends(q).Single(k=>k.Id!=other.Id).Origin;s.anchor=q;s.fitting=f;return s;}
 s.group.Add(q);next=Mate(Ends(q).Single(k=>k.Id!=other.Id));Need(next!=null,"Thiếu cút thứ hai.");}
 throw new Exception("Không có đoạn đứng hoặc đoạn ngang vuông góc để bù lệch.");
}
internal void ConnectTrap(Pipe waiting,XYZ target){
 var temp=TrapOutlet;
 var exit=Ends(temp).Single(k=>k.IsConnected);
 var fitting=Mate(exit)?.Owner as FamilyInstance;
 Need(fitting!=null,"Thiếu cút ra của bẫy.");
 var at=exit.Origin;var far=Far(waiting,target);
 var dir=L(waiting).Direction;var outside=Mate(Near(waiting,far))?.Owner.Id;
 Need(Sys(waiting)==Sys(temp)&&Math.Abs(D(waiting)-D(temp))<.0001,"Khác hệ hoặc đường kính ống chờ.");
 Need((at-target).CrossProduct(dir).GetLength()<.0001,"Cút ra lệch tim ống chờ.");
 var tempId=temp.Id;
 Guard(()=>{
   exit.DisconnectFrom(Mate(exit));
   doc.Delete(tempId);doc.Regenerate();
   MoveEnd(waiting,target,at);doc.Regenerate();
   var end=Near(waiting,at);var port=Near(fitting,at);
   if(!end.IsConnectedTo(port))end.ConnectTo(port);
   doc.Regenerate();
 },()=>{
   var end=Near(waiting,at);var port=Near(fitting,at);
   Need(doc.GetElement(tempId)==null&&end.IsConnectedTo(port)&&end.Origin.DistanceTo(port.Origin)<.0001,"Ống chờ chưa nối trực tiếp với cút.");
   Need(Near(waiting,far).Origin.DistanceTo(far)<.0001&&Mate(Near(waiting,far))?.Owner.Id==outside&&dir.DotProduct(L(waiting).Direction)>.99999999,"Đầu xa hoặc độ dốc thay đổi.");
 },waiting);
 TrapOutlet=waiting;
}
internal void JoinEnds(Pipe a,XYZ pa,Pipe b,XYZ pb){
 Need(a.Id!=b.Id&&Sys(a)==Sys(b)&&Math.Abs(D(a)-D(b))<.0001,"Chọn hai ống khác nhau cùng hệ và đường kính.");
 var ca=Cold.Free(a,pa);var cb=Cold.Free(b,pb);
 var u=ca.CoordinateSystem.BasisZ.Normalize();var v=cb.CoordinateSystem.BasisZ.Normalize();
 Need(u.DotProduct(v)<-.999999&&Math.Abs(u.Z)<.21,"Hai đầu phải hướng vào nhau và cùng độ dốc.");
 var p=ca.Origin;var q=cb.Origin;var diff=q-p;
 var da=XYZ.Zero;var db=XYZ.Zero;Slide sa=null,sb=null;
 if(diff.CrossProduct(u).GetLength()>.00001){
 if(!Ends(b).Any(k=>k.IsConnected)){sb=Path(b,cb,u);db=-diff;}
 else if(!Ends(a).Any(k=>k.IsConnected)){sa=Path(a,ca,u);da=diff;}
 else{
 sa=Path(a,ca,Flat(u).Normalize());sb=Path(b,cb,Flat(u).Normalize());
 var x=sa.axis;var y=sb.axis;double det=x.DotProduct(y.CrossProduct(u));
 Need(Math.Abs(det)>.01,"Không đủ hướng bù lệch để giữ độ dốc.");
 da=x*(diff.DotProduct(y.CrossProduct(u))/det);db=-y*(x.DotProduct(diff.CrossProduct(u))/det);
 Need(!sa.group.Concat(new[]{sa.anchor}).Intersect(sb.group.Concat(new[]{sb.anchor})).Any(),"Hai đầu đã chung một cụm.");
 }}
 var groups=new[]{sa,sb}.Where(t=>t!=null).ToArray();
 var parts=groups.SelectMany(t=>t.group).Concat(new Element[]{a,b}).GroupBy(k=>k.Id.Number64()).Select(k=>k.First()).ToList();
 var anchors=groups.Where(t=>t.anchor!=null).ToArray();
 var dirs=parts.OfType<Pipe>().Concat(anchors.Select(t=>t.anchor)).ToDictionary(k=>k,k=>L(k).Direction);
 var outer=new[]{a,b}.SelectMany(Ends).Where(k=>!k.IsConnected&&k.Origin.DistanceTo(p)>.0001&&k.Origin.DistanceTo(q)>.0001).Select(k=>k.Origin+(k.Owner.Id==a.Id?da:db)).ToList();
 var join=q+db;
  if(L(a).Length+(join-p-da).DotProduct(u)<.08){
 var start=p+da-u*L(a).Length;var finish=q+db+u*L(b).Length;
 Need((finish-start).DotProduct(u)>.11,"Thiếu khoảng nối sau co: "+((finish-start).DotProduct(u)*304.8).ToString("0.#")+" mm.");
 join=(start+finish)*.5;}
 Guard(()=>{
 sa?.Shift(doc,da);sb?.Shift(doc,db);
 if((p+da).DistanceTo(join)>.000001)MoveEnd(a,p+da,join);
 if((q+db).DistanceTo(join)>.000001)MoveEnd(b,q+db,join);
 doc.Regenerate();var ac=Near(a,join);var bc=Near(b,join);
 Need(ac.Origin.DistanceTo(bc.Origin)<.0001,"Chưa trùng tim.");
 if(!ac.IsConnectedTo(bc))ac.ConnectTo(bc);doc.Regenerate();
 },()=>{
 var ac=Near(a,join);var bc=Near(b,join);
 Need(ac.IsConnectedTo(bc)&&ac.Origin.DistanceTo(bc.Origin)<.0001,"Hai đầu chưa nối vật lý.");
 foreach(var pair in dirs)Need(pair.Value.DotProduct(L(pair.Key).Direction)>.99999999,"Đã đổi độ dốc.");
 foreach(var t in anchors)Need(Near(t.anchor,t.far).Origin.DistanceTo(t.far)<.0001&&Mate(Near(t.anchor,t.at+(t==sa?da:db)))?.Owner.Id==t.fitting.Id,"Mất liên kết đầu xa.");
 Verify(parts,outer.ToArray());
 });}
}}
