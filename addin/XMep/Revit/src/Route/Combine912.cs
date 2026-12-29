using System;
using System.Linq;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
namespace XMEP.BoLenh {
internal static partial class Model{
 static string ZLibraryName(double w,double h,double dz,int angle,System.Collections.Generic.IEnumerable<string> names){
 string Num(double v)=>Math.Round(v*304.8,2).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
 string name="XMEP - Ống gió lệch Z - "+Num(w)+"x"+Num(h)+" mm - ΔH "+Num(dz)+" mm - "+angle+"°";
 string legacy="XMEP_Z_"+Num(w)+"x"+Num(h)+"_"+Num(dz)+"_"+angle+"_V1";
 bool found=false;
 foreach(var s in names){if(s==name)return name;if(s==legacy)found=true;}
 return found?legacy:name;
 }
 static FamilySymbol LoadZ(Document doc,string file){
 var name=Path.GetFileNameWithoutExtension(file);
 var sym=new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DuctFitting).Cast<FamilySymbol>().FirstOrDefault(o=>o.FamilyName==name);
 if(sym==null){
 if(!doc.LoadFamily(file,out Family fam))throw new InvalidOperationException("Không nạp được "+name);
 sym=(FamilySymbol)doc.GetElement(fam.GetFamilySymbolIds().First());
 }
 if(!sym.IsActive)sym.Activate();
 doc.Regenerate();
 return sym;
 }
 static string ZFile(Document doc,double w,double h,double dz,double length,int angle){
 string name=ZLibraryName(w,h,dz,angle,new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DuctFitting).Cast<FamilySymbol>().Select(s=>s.FamilyName));
 if(angle==45 && length<Math.Abs(dz)+2*(Feet(50)+h*.2071067812)-Feet(.01))name+=" - L"+(length*304.8).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
 string path=ProfessionalPaths.Family(name+".rfa",true);
 if(File.Exists(path))return path;
 var f=doc.Application.NewFamilyDocument(RevitCompat.Template(doc));
 try{
 using(var tx=new Transaction(f,"X-MEP Z")){
 tx.Start();
 f.OwnerFamily.FamilyCategory=f.Settings.Categories.get_Item(BuiltInCategory.OST_DuctFitting);
 f.Regenerate();
 var part=f.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
 if(part!=null&&!part.IsReadOnly)part.Set((int)PartType.Offset);
 var sk=SketchPlane.Create(f,Plane.CreateByNormalAndOrigin(XYZ.BasisY,new XYZ(0,-w/2,0)));
 double mid=length/2,run=angle==90?0:Math.Abs(dz),pad=(length-run)/2;
 double shear=angle==90?h/2:h/2*(Math.Sqrt(2)-1);
 XYZ V(double x,double z)=>new XYZ(x,-w/2,z);
 var points=new[]{V(0,-h/2),V(pad+shear,-h/2),V(length-pad+shear,dz-h/2),V(length,dz-h/2),V(length,dz+h/2),V(length-pad-shear,dz+h/2),V(pad-shear,h/2),V(0,h/2)};
 var curves=new CurveArray();for(int i=0;i<8;i++)curves.Append(Line.CreateBound(points[i],points[(i+1)%8]));
 var profile=new CurveArrArray();profile.Append(curves);
 var solid=f.FamilyCreate.NewExtrusion(true,profile,sk,w);
 f.Regenerate();
 var faces=solid.get_Geometry(new Options{ComputeReferences=true}).OfType<Solid>().SelectMany(s=>s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(t=>Math.Abs(t.FaceNormal.X)>.99999).OrderBy(t=>t.Origin.X).ToArray();
 ConnectorElement Port(PlanarFace face){
 var port=ConnectorElement.CreateDuctConnector(f,DuctSystemType.Fitting,ConnectorProfileType.Rectangular,face.Reference);
 port.get_Parameter(BuiltInParameter.CONNECTOR_WIDTH).Set(w);
 port.get_Parameter(BuiltInParameter.CONNECTOR_HEIGHT).Set(h);return port;}
 var left=Port(faces.First());var right=Port(faces.Last());left.SetLinkedConnectorElement(right);
 if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Không tạo được phụ kiện Z.");}
 f.SaveAs(path);return path;
 }finally{f.Close(false);}
 }
 static double BendSpace(Document doc,Duct seed,XYZ dir,int sign){
 double space=0;
 using(var tx=new Transaction(doc,"X-MEP · Đo cặp cút trong giao dịch tạm")){
 if(tx.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Không mở được giao dịch đo cút.");
 tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetClearAfterRollback(true));
 try{
 var t=Ends(seed).First();double span=Math.Max(Feet(10000),12*Math.Max(t.Height,t.Width));
 var p=Straight(seed).GetEndPoint(0)+XYZ.BasisZ*span*2;
 var q=p+sign*XYZ.BasisZ*span;
 MEPCurve Make(XYZ a,XYZ b)=>CreateRun(doc,t,SystemGroup.Duct,a,b);
 var from=Make(p-dir*span,p);var leg=Make(p,q);var to=Make(q,q+dir*span);
 RightAngle(doc,from,leg,to,p,q);
 var line=Straight(leg);
 space=span-line.Length;
 if(space<=0||space>=span)throw new InvalidOperationException("Không đo được kích thước cút đứng.");
 }finally{if(tx.GetStatus()==TransactionStatus.Started)tx.RollBack();}
 }
 return space;
 }
 sealed class FireClearance:InvalidOperationException{
 internal FireClearance(string message):base(message){}
 }
 internal static void RouteWithChoice(Document doc,MEPCurve seed,XYZ first,XYZ second,int angle,double mm,bool side,Func<bool> choose45){
 RouteBetween(doc,seed.Id,seed.Id,first,second,angle,mm,side,choose45);
 }
 internal static void RouteBetween(Document doc,ElementId id,ElementId other,XYZ first,XYZ second,int angle,double mm,bool side,Func<bool> choose45){
 void Apply(int degrees){
 if(id==other)Route(doc,(MEPCurve)doc.GetElement(id),first,second,degrees,mm,side);
 else if(!side)TeeOffset(doc,doc.GetElement(id) as Pipe,doc.GetElement(other) as Pipe,first,second,degrees,mm);
 else throw new InvalidOperationException("Chọn cùng đoạn khi nâng hạ một bên.");
 }
 try{Apply(angle);return;}
 catch(FireClearance) when(angle==90 && !side){
 bool ok=false;
 using(var probe=new TransactionGroup(doc,"X-MEP · Kiểm tra 45°")){
 probe.Start();
 try{Apply(45);ok=true;}
 catch(InvalidOperationException){ok=false;}
 finally{if(probe.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Không hoàn tác được lần kiểm tra 45°.");}
 }
 if(!ok)throw;
 if(!choose45())return;
 Apply(45);
 }
 }
 internal static void Route(Document doc,MEPCurve seed,XYZ first,XYZ second,int angle,double mm,bool side){
 if(seed is Pipe && InGroup(seed,SystemGroup.Fire))CheckFireLocks(seed);
 bool native=false,touch=false;
 if(angle==90&&seed is Duct duct&&Ends(duct).First().Shape==ConnectorProfileType.Rectangular){
 var id=seed.Id;
 var axis=Straight(seed).Direction;
 if(side&&(second-first).DotProduct(axis)<0)axis=-axis;
 double needed=BendSpace(doc,duct,axis,Math.Sign(mm));
 if(!side)needed=Math.Max(needed,BendSpace(doc,(Duct)doc.GetElement(id),axis,-Math.Sign(mm)));
  double gap=Feet(Math.Abs(mm))-needed;
 touch=Math.Abs(gap)<Feet(.01);
 native=touch||gap>Math.Max(doc.Application.ShortCurveTolerance,Feet(.8));
 if(native&&side){
 var seg=Straight((MEPCurve)doc.GetElement(id));
 double mark=(first-seg.GetEndPoint(axis.DotProduct(seg.Direction)>0?0:1)).DotProduct(axis);
 if(Math.Min(mark,seg.Length-mark)<needed*.5+Feet(1)){native=false;touch=false;}
 }
 seed=(MEPCurve)doc.GetElement(id);
 }
 RouteCore(doc,seed,first,second,angle,mm,side,native,touch);
 }  sealed class TapStage:IFailuresPreprocessor{
 internal string problem; internal bool strict; internal Func<ElementId,bool> verifiedTap;
 public FailureProcessingResult PreprocessFailures(FailuresAccessor a){
 foreach(var f in a.GetFailureMessages()){
 var code=f.GetFailureDefinitionId().Guid.ToString();
 if(verifiedTap!=null&&code=="37704b1c-de05-43bd-8500-01522bdf1c90"&&f.GetSeverity()==FailureSeverity.Warning&&f.GetFailingElementIds().Count>0&&f.GetFailingElementIds().All(verifiedTap)){
 a.DeleteWarning(f);continue;
 }
 if(!strict&&f.GetSeverity()==FailureSeverity.Warning&&(code=="f4307247-db46-43d8-9785-26e14c4f9930"||code=="9833e258-1f18-408d-a41f-9de241cf8ffe")){
 System.Diagnostics.Trace.WriteLine("X-MEP tap stage "+f.GetDescriptionText());
 a.DeleteWarning(f);continue;}
 problem=f.GetDescriptionText()+" "+string.Join(",",f.GetFailingElementIds());return FailureProcessingResult.ProceedWithRollBack;}
 return FailureProcessingResult.Continue;}
 }
 static void Stage(Document doc,Action work,bool strict=false,Func<ElementId,bool> verifiedTap=null){
 using(var t=new Transaction(doc,"X-MEP · Tách tuyến có chân rẽ")){
 t.Start();var check=new TapStage{strict=strict,verifiedTap=verifiedTap};t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetClearAfterRollback(true).SetFailuresPreprocessor(check));
 work();doc.Regenerate();if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException(check.problem??"Không tách được tuyến.");}}
 sealed class TapSpace:InvalidOperationException{
 internal readonly double Shift;
 internal TapSpace(double shift):base($"Cút 45° cần thêm {shift*304.8:F1} mm mỗi phía để tránh chân rẽ."){Shift=shift;}
 }
 static double TapReach(Element element,XYZ origin,XYZ direction){
 double reach=double.NegativeInfinity;
 void Visit(GeometryElement geometry){
 foreach(GeometryObject obj in geometry){
 if(obj is GeometryInstance instance)Visit(instance.GetInstanceGeometry());
 else if(obj is Solid solid&&solid.Faces.Size>0)
 foreach(Face face in solid.Faces)foreach(XYZ v in face.Triangulate().Vertices)
 reach=Math.Max(reach,(v-origin).DotProduct(direction));}}
 Visit(element.get_Geometry(new Options{DetailLevel=ViewDetailLevel.Fine}));
 if(double.IsInfinity(reach))throw new InvalidOperationException("Không đo được biên phụ kiện "+element.Id);
 return Math.Max(0,reach);
 }
 static void BranchOffset(Document doc,Pipe seed,XYZ first,XYZ second,int angle,double mm){
 var id=seed.Id;
 try{PlaceBranchOffset(doc,seed,first,second,angle,mm,0);}
 catch(TapSpace e){
 PlaceBranchOffset(doc,(Pipe)doc.GetElement(id),first,second,angle,mm,e.Shift);}
 }
 static void PlaceBranchOffset(Document doc,Pipe seed,XYZ first,XYZ second,int angle,double mm,double inset){
 var line=Straight(seed);var axis=line.Direction;var a=line.GetEndPoint(0);var b=line.GetEndPoint(1);
 double x=(first-a).DotProduct(axis),y=(second-a).DotProduct(axis);if(x>y){double temp=x;x=y;y=temp;}
 double dz=Feet(mm),run=angle==45?Math.Abs(dz):0,pad=Math.Max(Feet(70),Ends(seed).First().Radius*2);
 var move=XYZ.BasisZ*dz;var p=a+axis*Math.Max(pad,x-run);var s=a+axis*Math.Min(line.Length-pad,y+run);
 p+=axis*inset;s-=axis*inset;var q=p+axis*run+move;var r=s-axis*run+move;
 if((r-q).DotProduct(axis)<pad)throw new InvalidOperationException("Không đủ chỗ cho bốn cút.");
 var moved=new System.Collections.Generic.HashSet<ElementId>();var fixedChecks=new System.Collections.Generic.List<Action>();var fixedEnds=new System.Collections.Generic.List<Connector>();
 var previous=new System.Collections.Generic.List<Tuple<ElementId,int,ElementId,int>>();
 void Walk(Element el,ElementId prev,int depth){
 if(depth>24||el.Id==seed.Id||el.Pinned||el.GroupId!=ElementId.InvalidElementId)throw new InvalidOperationException("Nhánh bị khóa hoặc quay về tuyến chính.");
 if(!moved.Add(el.Id))return;
 if(el is Pipe pipe&&(depth>2||(depth==2&&InGroup(seed,SystemGroup.Fire)&&Physical(pipe).Count()==2&&Ends(pipe).All(c=>c.IsConnected)))&&Math.Abs(Straight(pipe).Direction.Z)>.9999){
 if(depth==2&&Math.Abs(Straight(pipe).Direction.Z)<.999999)throw new InvalidOperationException("Đoạn bù cao độ chưa thẳng đứng.");
 var near=Ends(pipe).Single(k=>Connected(k).Any(t=>t.Owner.Id==prev));var far=Ends(pipe).Single(k=>k.Id!=near.Id);
 if(InGroup(seed,SystemGroup.Fire))CheckTravel(pipe,near,far,move);
 else if((near.Origin+move-far.Origin).DotProduct((near.Origin-far.Origin).Normalize())<Feet(20))throw new InvalidOperationException("Đoạn đứng "+pipe.Id+" không đủ chiều dài bù.");
 if(far.IsConnected&&InGroup(seed,SystemGroup.Fire))fixedChecks.Add(VerifyFixedBranch(doc,pipe,near,far,move));
 fixedEnds.Add(far);moved.Remove(pipe.Id);return;}
 if(el is Pipe&&Physical(el).Count()!=2)throw new InvalidOperationException("Ống nhánh có rẽ phụ, cần kiểm tra riêng.");if(!(el is Pipe)&&el.Category.Id.Number64()!=(long)BuiltInCategory.OST_PipeFitting)throw new InvalidOperationException("Nhánh nối thiết bị cố định "+el.Id);
 foreach(var k in Physical(el))foreach(var t in Connected(k))if(t.Owner.Id!=prev){
 previous.Add(Tuple.Create(el.Id,k.Id,t.Owner.Id,t.Id));Walk(t.Owner,el.Id,depth+1);}
 }
 var marks=Physical(seed).SelectMany(k=>Connected(k).Select(t=>new{pt=k.Origin,id=t.Owner.Id,port=t.Id,orig=t.Origin,typ=t.Owner.GetTypeId(),links=Physical(t.Owner).SelectMany(Connected).Where(z=>z.Owner.Id!=seed.Id).Select(z=>z.Owner.Id).ToList(),mid=k.ConnectorType==ConnectorType.Curve})).ToArray();
 foreach(var m in marks.Where(o=>o.mid)){
 double u=(m.pt-p).DotProduct(axis),v=(s-m.pt).DotProduct(axis);
 if(u< -pad||v< -pad||(InGroup(seed,SystemGroup.Fire)&&Math.Min(u,v)< -Feet(1)))continue;
 if(Math.Min(u,v)<run+pad)throw new InvalidOperationException("Điểm chuyển sát chân rẽ "+m.id+". Chọn xa hơn.");
 Walk(doc.GetElement(m.id),seed.Id,1);}
 if(InGroup(seed,SystemGroup.Fire))foreach(var id in moved)CheckFireLocks(doc.GetElement(id));
 var limits=new System.Collections.Generic.List<Tuple<bool,XYZ,double>>();
 if(angle==45&&InGroup(seed,SystemGroup.Fire)&&moved.Count==0){
 foreach(bool start in new[]{true,false}){
 var dir=start?axis:-axis;
 var cut=start?p:s;
 var near=marks.Where(m=>m.mid&&(cut-m.pt).DotProduct(dir)>0).OrderBy(m=>(cut-m.pt).DotProduct(dir)).FirstOrDefault();
 if(near!=null)limits.Add(Tuple.Create(start,near.pt,TapReach(doc.GetElement(near.id),near.pt,dir)));
 }}
 var fixedPts=fixedEnds.Select(c=>new{id=c.Owner.Id,port=c.Id,pt=c.Origin,mate=Connected(c).FirstOrDefault()?.Owner.Id}).ToArray();
 var group=InGroup(seed,SystemGroup.Fire)?SystemGroup.Fire:SystemGroup.Pipe;
 using(var tg=new TransactionGroup(doc,"X-MEP · Nâng cả nhánh")){
 tg.Start();try{
 Pipe left=null,mid=null,right=null;
  string Key(FailureMessage w)=>w.GetFailureDefinitionId().Guid.ToString()+":"+string.Join(",",w.GetFailingElements().Select(i=>i.Number64()).OrderBy(i=>i));
 var beforeWarnings=doc.GetWarnings().Select(Key).ToList();

 var lengths=marks.Where(m=>group==SystemGroup.Fire&&m.mid).ToDictionary(m=>m.id,m=>doc.GetElement(m.id).Parameters.Cast<Parameter>().Where(z=>z.StorageType==StorageType.Double&&!z.IsReadOnly&&(z.Definition.Name=="Takeoff Length"||z.Definition.Name=="Takeoff Length Projection")).ToDictionary(z=>z.Id,z=>z.AsDouble()));
 void RestoreTap(Element el,ElementId key){
 if(el==null||!lengths.ContainsKey(key))return;
 foreach(Parameter z in el.Parameters)if(lengths[key].TryGetValue(z.Id,out var val)&&Math.Abs(val-z.AsDouble())>1e-7)z.Set(val);}
 var stored=marks.Where(m=>m.mid).Select(m=>m.id).Concat(moved).Distinct().Select(id=>new{id,type=doc.GetElement(id).GetTypeId(),ports=Physical(doc.GetElement(id)).Select(c=>new{pt=c.Origin+(moved.Contains(id)?move:XYZ.Zero),used=c.IsConnected,size=c.Radius}).ToArray()}).ToArray();
 // Isolate stationary branches so Revit cannot shorten them while replacing a tap.
 var isolated=marks.Where(m=>group==SystemGroup.Fire&&m.mid&&!moved.Contains(m.id)&&m.links.Count==1&&doc.GetElement(m.links[0]) is Pipe).Select(m=>{
 var tip=Ends(doc.GetElement(m.links[0])).Single(c=>Connected(c).Any(z=>z.Owner.Id==m.id));
 return new{m,point=tip.Origin,old=Connected(tip).Single(z=>z.Owner.Id==m.id).Origin,port=tip.Id};}).ToArray();
 if(isolated.Length>0)Stage(doc,()=>{foreach(var item in isolated){
 var tip=Ends(doc.GetElement(item.m.links[0])).Single(c=>c.Id==item.port);
 tip.DisconnectFrom(Connected(tip).Single(c=>c.Owner.Id==item.m.id));}},true);
 MEPCurve leg1=null,leg2=null;
 Stage(doc,()=>{
 var list=new System.Collections.Generic.List<Pipe>{seed};
 foreach(var pt in new[]{p,s}){
 var part=list.Single(z=>Straight(z).Distance(pt)<.0001);
 list.Add((Pipe)doc.GetElement(PlumbingUtils.BreakCurve(doc,part.Id,pt)));doc.Regenerate();}
 left=list.Single(z=>Straight(z).Distance(a)<.001);right=list.Single(z=>Straight(z).Distance(b)<.001);mid=list.Single(z=>z!=left&&z!=right);
 ElementTransformUtils.MoveElements(doc,moved.Concat(new[]{mid.Id}).ToList(),move);doc.Regenerate();
 ((LocationCurve)mid.Location).Curve=Line.CreateBound(q,r);doc.Regenerate();
 var one=leg1=CreateRun(doc,Nearest(Ends(left),p,false),group,p,q);var two=leg2=CreateRun(doc,Nearest(Ends(right),s,false),group,r,s);doc.Regenerate();
 RightAngle(doc,left,one,mid,p,q);RightAngle(doc,mid,two,right,r,s);doc.Regenerate();foreach(var key in lengths.Keys)RestoreTap(doc.GetElement(key),key);
 });
 if(group==SystemGroup.Fire){
 double need=0;
 foreach(var limit in limits){
 var dir=limit.Item1?axis:-axis;
 var end=Nearest(Ends(limit.Item1?left:right),limit.Item1?p:s,false);
 var elbow=Connected(end).Single().Owner;
 var space=(end.Origin-limit.Item2).DotProduct(dir)-limit.Item3-TapReach(elbow,end.Origin,-dir);
 need=Math.Max(need,Feet(5)-space);
 }
 if(need>1e-6)throw new TapSpace(need+Feet(1));
 if(inset>0&&((Straight(mid).GetEndPoint(1)-Straight(mid).GetEndPoint(0)).DotProduct(axis)<Feet(10)||limits.Count==0||moved.Count!=0))throw new InvalidOperationException("Không đủ đoạn thẳng giữa hai cút.");
 foreach(var m in marks.Where(o=>o.mid&&!moved.Contains(o.id))){
 var host=(m.pt-p).DotProduct(axis)<0?left:right;
 double missing=Straight(host).Distance(m.pt)*304.8;
 if(missing>0.3)throw new FireClearance($"Cút {angle}° lấn qua chân rẽ {m.id} khoảng {missing:F1} mm. Chọn hai điểm gần nhau hơn hoặc giảm độ nâng hạ.");}}
  foreach(var m in marks.Where(o=>o.mid&&o.links.Count==1&&doc.GetElement(o.id)==null)){
 var off=moved.Contains(m.id)?move:XYZ.Zero;
 var main=new[]{left,mid,right}.OrderBy(z=>Straight(z).Distance(m.pt+off)).First();
 if(Physical(main).Any(k=>k.Origin.DistanceTo(m.pt+off)<.001))continue;
 var branch=doc.GetElement(m.links.First()) as Pipe;if(branch==null)continue;
 var tip=Nearest(Ends(branch),m.orig+off,false);
 if(tip.IsConnected)throw new InvalidOperationException("Không thể phục hồi chân rẽ "+m.id);
  Stage(doc,()=>{
 var saved=isolated.FirstOrDefault(i=>i.m==m);
 MEPCurve temp=null;
 if(saved!=null){
 var dir=(saved.point-m.pt).Normalize();
 temp=CreateRun(doc,tip,group,saved.point,saved.point+dir*Feet(900),branch.GetTypeId());doc.Regenerate();
 tip=Nearest(Ends(temp),saved.point,false);}
 var fit=doc.Create.NewTakeoffFitting(tip,main);doc.Regenerate();if(fit.GetTypeId()!=m.typ)fit.ChangeTypeId(m.typ);doc.Regenerate();RestoreTap(fit,m.id);doc.Regenerate();if(temp!=null){var k=Ends(temp).Single(c=>c.IsConnected);k.DisconnectFrom(Connected(k).Single(c=>c.Owner.Id==fit.Id));var tempId=temp.Id;if(doc.Delete(tempId).Any(id=>id!=tempId))throw new InvalidOperationException("Ống tạm còn liên kết.");}},true);
 }
 if(isolated.Length>0)Stage(doc,()=>{foreach(var item in isolated){
 var m=item.m;
 var fit=doc.GetElement(m.id)??new[]{left,mid,right}.SelectMany(Physical).Where(k=>k.Origin.DistanceTo(m.pt)<.001).SelectMany(Connected).Select(k=>k.Owner).FirstOrDefault(z=>z.GetTypeId()==m.typ);
 if(fit==null)throw new InvalidOperationException("Mất chân rẽ "+m.id);
 RestoreTap(fit,m.id);doc.Regenerate();
 var tip=Ends(doc.GetElement(m.links[0])).Single(c=>c.Id==item.port);
 var port=Nearest(Physical(fit),item.point,false);
 if(port.Origin.DistanceTo(item.old)>.0001||tip.Origin.DistanceTo(item.point)>.0001)throw new InvalidOperationException("Lệch vị trí đầu nối "+m.id);
  tip.ConnectTo(port);}},true);
 foreach(var item in isolated){
 var tip=Ends(doc.GetElement(item.m.links[0])).Single(c=>c.Id==item.port);
 if(tip.Origin.DistanceTo(item.point)>.0001||!Connected(tip).Any(c=>c.Origin.DistanceTo(item.old)<.0001))throw new InvalidOperationException("Đổi đầu nhánh "+item.m.id);}
 var map=new System.Collections.Generic.Dictionary<ElementId,ElementId>();foreach(var m in marks){
 var offset=moved.Contains(m.id)?move:XYZ.Zero;
  var owner=doc.GetElement(m.id);
 if(owner==null&&m.mid){
 owner=new[]{left,mid,right}.SelectMany(Physical).Where(k=>k.Origin.DistanceTo(m.pt+offset)<.001).SelectMany(Connected).Select(k=>k.Owner).FirstOrDefault(z=>z.GetTypeId()==m.typ);
 if(owner!=null)map[m.id]=owner.Id;}
 if(owner!=null&&m.mid&&m.links.Any(i=>!Physical(owner).SelectMany(Connected).Any(z=>z.Owner.Id==i)))throw new InvalidOperationException("Mất nhánh "+m.id);if(owner==null)throw new InvalidOperationException("Mất phụ kiện "+m.id);
 var t=Physical(owner).FirstOrDefault(z=>z.Origin.DistanceTo(m.orig+offset)<.001&&Connected(z).Any(c=>c.Owner.Id==left.Id||c.Owner.Id==mid.Id||c.Owner.Id==right.Id));
 if(t==null)throw new InvalidOperationException("Sai phụ kiện "+m.id+" "+string.Join(",",Physical(owner).Select(z=>z.Origin.ToString()))+" expected "+(m.orig+offset));
 if(t.Origin.DistanceTo(m.orig+offset)>.001||!Connected(t).Any(c=>(c.Owner.Id==left.Id||c.Owner.Id==mid.Id||c.Owner.Id==right.Id)&&c.Origin.DistanceTo(m.pt+offset)<.001))throw new InvalidOperationException("Sai chân nối "+m.id);}
  var changes=lengths.SelectMany(pair=>doc.GetElement(map.ContainsKey(pair.Key)?map[pair.Key]:pair.Key).Parameters.Cast<Parameter>().Where(z=>pair.Value.ContainsKey(z.Id)&&Math.Abs(z.AsDouble()-pair.Value[z.Id])>1e-7).Select(z=>new{param=z,value=pair.Value[z.Id]})).ToList();
 if(changes.Count>0)Stage(doc,()=>{foreach(var c in changes)c.param.Set(c.value);doc.Regenerate();},true);
 foreach(var verify in fixedChecks)verify();
 foreach(var f in fixedPts){var t=Refresh(doc,f.id,f.port);if(t.Origin.DistanceTo(f.pt)>.001||Connected(t).FirstOrDefault()?.Owner.Id!=f.mate)throw new InvalidOperationException("Dịch đầu xa "+f.id);}
 foreach(var pair in previous)if(!Refresh(doc,map.ContainsKey(pair.Item1)?map[pair.Item1]:pair.Item1,pair.Item2).IsConnectedTo(Refresh(doc,pair.Item3,pair.Item4)))throw new InvalidOperationException("Hở nhánh "+pair.Item1);
 if(Ends(mid).Any(c=>!c.IsConnected||Math.Abs(c.Origin.Z-q.Z)>.001))throw new InvalidOperationException("Sai đoạn giữa.");
  var chunks=new[]{left,mid,right};
 if(chunks.SelectMany(Physical).Count(c=>c.ConnectorType==ConnectorType.Curve)!=marks.Count(m=>m.mid))throw new InvalidOperationException("Thay đổi số chân rẽ.");
 if(Nearest(Ends(left),a,false).Origin.DistanceTo(a)>.001||Nearest(Ends(right),b,false).Origin.DistanceTo(b)>.001)throw new InvalidOperationException("Hai đầu tuyến thay đổi.");
 foreach(var check in stored){
 var targetId=map.ContainsKey(check.id)?map[check.id]:check.id;
 var obj=doc.GetElement(targetId);
 if(obj==null||obj.GetTypeId()!=check.type)throw new InvalidOperationException("Đổi loại phụ kiện "+check.id);
 var remaining=Physical(obj).ToList();
 foreach(var port in check.ports){
 var z=remaining.FirstOrDefault(c=>c.Origin.DistanceTo(port.pt)<.001&&c.IsConnected==port.used&&Math.Abs(c.Radius-port.size)<.0001);
 if(z==null)throw new InvalidOperationException("Đầu nhánh thay đổi "+check.id);
 remaining.Remove(z);}
 if(remaining.Count!=0)throw new InvalidOperationException("Thừa đầu nối "+check.id);}
 foreach(var leg in new[]{leg1,leg2})if(Ends(leg).Any(c=>!c.IsConnected)||Math.Abs(Math.Abs(Straight(leg).Direction.DotProduct(axis))-Math.Cos(angle*Math.PI/180))>.0001)throw new InvalidOperationException("Sai góc hoặc mất nối cút.");
 if(doc.GetWarnings().Select(Key).Except(beforeWarnings).Any())throw new InvalidOperationException("Có cảnh báo mới sau khi nối nhánh."); if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được kết nối.");}catch{if(tg.GetStatus()==TransactionStatus.Started)tg.RollBack();throw;}}
 }
 static bool RaiseFlexBranch(Document doc,Duct seed,XYZ first,XYZ second,int angle,double mm,bool native,bool touch,XYZ move,XYZ stay){
 var start=Nearest(Ends(seed),move,false);
 var input=Connected(start).SingleOrDefault();
 if(input!=null && input.Owner is FamilyInstance tap && tap.MEPModel is MechanicalFitting take &&
 (take.PartType==PartType.TapAdjustable || take.PartType==PartType.TapPerpendicular))
 throw new InvalidOperationException("Phía đã chọn nối vào ống chính qua Tap. Chọn điểm 2 về phía nhánh cần nâng/hạ.");
 if(input==null||!(input.Owner is FamilyInstance fitting)||!(fitting.MEPModel is MechanicalFitting mf)||(mf.PartType!=PartType.Transition&&mf.PartType!=PartType.Elbow))return false;
 var ids=new System.Collections.Generic.List<ElementId>();
 var points=new System.Collections.Generic.List<(ElementId id,int port,XYZ xyz,ElementId mate,int other,XYZ offset)>();
 var dz=XYZ.BasisZ*Feet(mm);
 var axis=(move-stay).Normalize();
 var sid=seed.Id;var entry=input.Owner.Id;var entryPort=input.Id;
 var fixedEnd=Nearest(Ends(seed),stay,false);
 int fixedPortSeed=fixedEnd.Id;var fixedMate=Connected(fixedEnd).SingleOrDefault();
 var fixedId=fixedMate?.Owner.Id;int fixedPort=fixedMate?.Id??0;
 // Follow each takeoff away from the trunk. Only flex ends may absorb displacement.
 var pending=new System.Collections.Generic.Queue<Connector>();
 var seen=new System.Collections.Generic.HashSet<ElementId>{sid};
 pending.Enqueue(input);
 while(pending.Count>0){
 var incoming=pending.Dequeue();
 var e=incoming.Owner;
 if(!seen.Add(e.Id)||seen.Count>64||e.Pinned||e.GroupId!=ElementId.InvalidElementId)return false;
 if(e is FlexDuct flex){
 if(Physical(flex).Count()!=2)return false;
 var tip=Ends(flex).Single(k=>k.Id!=incoming.Id);var terminal=Connected(tip).SingleOrDefault();
 if(terminal==null||terminal.Owner.Category.Id!=new ElementId(BuiltInCategory.OST_DuctTerminal))return false;
 points.Add((flex.Id,tip.Id,tip.Origin,terminal.Owner.Id,terminal.Id,XYZ.Zero));
 continue;
 }
 bool isTap=e is FamilyInstance node && node.MEPModel is MechanicalFitting fittingNode &&
 (fittingNode.PartType==PartType.TapAdjustable||fittingNode.PartType==PartType.TapPerpendicular);
 // Some tap families expose unused HVAC connectors. Traverse only the connected pair on those taps.
 var ports=Physical(e).Where(k=>!isTap||k.IsConnected).ToArray();
 if(ports.Any(k=>k.Domain!=Domain.DomainHvac))return false;
 if(e is Duct){
 if(incoming.ConnectorType!=ConnectorType.End||Ends(e).Count()!=2)return false;
 }else if(!(e is FamilyInstance && (e.Category.Id==new ElementId(BuiltInCategory.OST_DuctFitting)||e.Category.Id==new ElementId(BuiltInCategory.OST_DuctAccessory)))||ports.Length!=2)return false;
 if(!isTap)ids.Add(e.Id);
 foreach(var exit in ports.Where(k=>k.Id!=incoming.Id)){
 if(Math.Abs(exit.Origin.Z-incoming.Origin.Z)>PositionTolerance)return false;
 var next=Connected(exit).SingleOrDefault();if(next==null)return false;
 if(exit.ConnectorType!=ConnectorType.Curve&&exit.Origin.DistanceTo(next.Origin)>PositionTolerance)return false;
 if(exit.ConnectorType==ConnectorType.Curve&&(!(next.Owner is FamilyInstance fi)||!(fi.MEPModel is MechanicalFitting tee)||(tee.PartType!=PartType.TapPerpendicular&&tee.PartType!=PartType.TapAdjustable)))return false;
 points.Add((e.Id,exit.Id,exit.Origin+dz,next.Owner.Id,next.Id,next.Origin-exit.Origin));
 pending.Enqueue(next);
 }
 }
 using(var group=new TransactionGroup(doc,"X-MEP · Đổi cao độ nhánh ống gió")){
 group.Start();
 try{
 Change(doc,"Tách nhánh và dịch tới ống mềm",()=>{
 start.DisconnectFrom(Refresh(doc,entry,entryPort));doc.Regenerate();
 ElementTransformUtils.MoveElements(doc,ids,dz);doc.Regenerate();
 });
 RouteCore(doc,(MEPCurve)doc.GetElement(sid),first,second,angle,mm,true,native,touch);
 Change(doc,"Nối lại nhánh ống gió",()=>{
 var pt=move+dz;
 var con=Refresh(doc,entry,entryPort);
 var candidates=new FilteredElementCollector(doc).OfClass(typeof(Duct)).WherePasses(new BoundingBoxIntersectsFilter(new Outline(pt-new XYZ(0.01,0.01,0.01),pt+new XYZ(0.01,0.01,0.01)))).Cast<Duct>().Where(c=>c.Id!=sid&&c.GetTypeId()==doc.GetElement(sid).GetTypeId()&&!ids.Contains(c.Id)).SelectMany(c=>Ends(c)).Where(k=>!k.IsConnected&&k.Origin.DistanceTo(pt)<PositionTolerance&&SameSize(k,con)&&k.CoordinateSystem.BasisZ.DotProduct(axis)>.99999).ToArray();
 if(candidates.Length!=1||con.Origin.DistanceTo(pt)>PositionTolerance)throw new InvalidOperationException("Không xác định được đầu nối của nhánh.");
 candidates[0].ConnectTo(con);points.Add((entry,entryPort,pt,candidates[0].Owner.Id,candidates[0].Id,XYZ.Zero));
 });
 if(fixedId!=null)points.Add((sid,fixedPortSeed,stay,fixedId,fixedPort,XYZ.Zero));
 foreach(var pair in points){
 var a=Refresh(doc,pair.id,pair.port);var b=Refresh(doc,pair.mate,pair.other);
 bool located=a.Origin.DistanceTo(pair.xyz)<=PositionTolerance;
 if(!located && a.ConnectorType==ConnectorType.Curve && a.Owner is Duct host && b.Owner is FamilyInstance outlet){
 // A regenerated virtual Curve connector can follow the eccentric port instead of the family origin.
 // The family origin must still project onto the original station and the virtual port onto the actual collar.
 var line=Straight(host);
 var station=line.Project(b.Origin);
 var reference=line.Project(outlet.GetTransform().Origin);
 located=station!=null&&reference!=null&&station.XYZPoint.DistanceTo(a.Origin)<=PositionTolerance
 &&reference.XYZPoint.DistanceTo(pair.xyz)<=PositionTolerance&&line.Distance(a.Origin)<=PositionTolerance;
 if(!located)throw new InvalidOperationException("Chân rẽ "+pair.mate+" lệch vị trí trên ống "+pair.id);
 }
 if(!a.IsConnectedTo(b)||!located||b.Origin.DistanceTo(pair.xyz+pair.offset)>PositionTolerance)
 throw new InvalidOperationException("Sai vị trí hoặc mất kết nối giữa "+pair.id+" và "+pair.mate);
 }
 if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được nhánh.");
 return true;
 }catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
 }
 }


 // Rectangular duct turning in plan: shift only the corner, returning to the
 // original level on the outgoing straight. Keep both external ends fixed.

 static double ShortZ906(double rise,double h)=>rise+2*(Feet(5)+h*.2071067812);
 sealed class NeedSquare:InvalidOperationException{
 internal readonly ElementId Bend;
 internal NeedSquare(ElementId id,string msg):base(msg){Bend=id;}
 }
 internal static void Route912(Document doc,ElementId id,ElementId other,XYZ first,XYZ second,int angle,double mm,bool side,Func<bool> choose45,Func<double,bool> extend,Func<string,bool> askSquare){
 void Normal()=>Route906(doc,id,other,first,second,angle,mm,side,choose45,extend);
 try{Normal();return;}catch(NeedSquare e){
 var bend=doc.GetElement(e.Bend) as FamilyInstance;
 if(bend==null||bend.Pinned||bend.GroupId!=ElementId.InvalidElementId||bend.Symbol.FamilyName!="00.REC Elbow")throw;
 var sq=new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DuctFitting).Cast<FamilySymbol>().SingleOrDefault(x=>x.FamilyName=="00.REC_Elbow Square"&&x.Name=="Standard");
 if(sq==null)throw;
 var ends=Ends(bend).ToArray();
 if(ends.Length!=2||Math.Abs(ends[0].CoordinateSystem.BasisZ.DotProduct(ends[1].CoordinateSystem.BasisZ))>1e-6)throw;
 var ducts=ends.Select(k=>Connected(k).Single().Owner as Duct).ToArray();
 if(ducts.Any(x=>x==null||x.Pinned||x.GroupId!=ElementId.InvalidElementId))throw;
 var guard=ducts.SelectMany(Physical).SelectMany(Connected).Select(k=>k.Owner).Where(x=>x.Id!=bend.Id).GroupBy(x=>x.Id).Select(g=>g.First()).ToArray();
 var locked=guard.Concat(guard.SelectMany(Physical).SelectMany(Connected).Select(k=>k.Owner).Where(x=>!ducts.Any(a=>a.Id==x.Id))).GroupBy(x=>x.Id).Select(g=>g.First()).SelectMany(Physical).Select(k=>(id:k.Owner.Id,port:k.Id,pos:k.Origin,links:Connected(k).Select(v=>(id:v.Owner.Id,port:v.Id)).ToArray())).ToArray();
 var sizes=ends.Select(k=>(k.Width,k.Height,k.CoordinateSystem.BasisZ)).ToArray();
 var center=bend.GetTransform().Origin;
 var bid=bend.Id;
 if(!askSquare(bid.ToString()))return;
 using(var tg=new TransactionGroup(doc,"X-MEP · Cút vuông và Z")){
 tg.Start();try{
 Change(doc,"X-MEP · Đổi riêng cút ngang",()=>{
 if(!sq.IsActive)sq.Activate();
 if(bend.ChangeTypeId(sq.Id)!=ElementId.InvalidElementId)throw new InvalidOperationException("Không giữ được ID cút.");
 doc.Regenerate();
 foreach(var key in new[]{"Straight In","Straight Out"}){
 var t=bend.LookupParameter(key);if(t==null||t.IsReadOnly||!t.Set(Feet(20)))throw new InvalidOperationException("Cút không hỗ trợ đầu 20 mm.");}
 doc.Regenerate();
 });
 void VerifySquare(double dz){
 var current=doc.GetElement(bid) as FamilyInstance;
 if(current==null||current.GetTypeId()!=sq.Id||current.GetTransform().Origin.DistanceTo(center+XYZ.BasisZ*dz)>PositionTolerance||sizes.Any(s=>!Ends(current).Any(k=>k.IsConnected&&Math.Abs(k.Width-s.Width)<PositionTolerance&&Math.Abs(k.Height-s.Height)<PositionTolerance&&k.CoordinateSystem.BasisZ.DotProduct(s.BasisZ)>.99999)))throw new InvalidOperationException("Sai vị trí hoặc tiết diện cút vuông.");
 foreach(var x in locked){
 var k=Refresh(doc,x.id,x.port);if(k.Origin.DistanceTo(x.pos)>PositionTolerance||Connected(k).Count()!=x.links.Length||x.links.Any(t=>!k.IsConnectedTo(Refresh(doc,t.id,t.port))))throw new InvalidOperationException("Nhánh thay đổi "+x.id);
 }}
 VerifySquare(0);Normal();VerifySquare(Feet(mm));
 if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được tuyến.");
 }catch{if(tg.GetStatus()==TransactionStatus.Started)tg.RollBack();throw;}
 }
 }}
 internal static void Route906(Document doc,ElementId id,ElementId other,XYZ first,XYZ second,int angle,double mm,bool side,Func<bool> choose45,Func<double,bool> extend){
 bool retry=id==other&&angle==45&&Math.Abs(mm)>300&&Math.Abs(mm)<=10000&&doc.GetElement(id) is Duct ds&&Physical(ds).Count()==2&&Ends(ds).First().Shape==ConnectorProfileType.Rectangular;
 if(retry){
 using(var attempt=new TransactionGroup(doc,"X-MEP · Thử cặp cút 45°")){
 attempt.Start();
 try{
 RouteBetween(doc,id,other,first,second,angle,mm,side,choose45);
 if(attempt.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Giao dịch chưa hoàn tất.");
 return;
 }catch(Exception err)when(err is InvalidOperationException||err is Autodesk.Revit.Exceptions.InvalidOperationException||err is Autodesk.Revit.Exceptions.ArgumentException){
 if(attempt.GetStatus()!=TransactionStatus.Started||attempt.RollBack()!=TransactionStatus.RolledBack)throw;
 }}}
 void Apply906(){if(retry)RouteCore(doc,(Duct)doc.GetElement(id),first,second,angle,mm,side,false,false,false,null,true);else RouteBetween(doc,id,other,first,second,angle,mm,side,choose45);}
 if(id==other&&angle==45&&side&&Math.Abs(mm)>=4&&Math.Abs(mm)<=10000&&doc.GetElement(id) is Duct part&&!part.Pinned&&part.GroupId==ElementId.InvalidElementId&&Physical(part).Count()==2){
 var l=Straight(part);var dir=l.Direction;var reverse=(second-first).DotProduct(dir)<0;
 var moving=l.GetEndPoint(reverse?0:1);var tip=Nearest(Ends(part),moving,false);
 if(!tip.IsConnected&&tip.Shape==ConnectorProfileType.Rectangular&&Math.Abs(dir.Z)<1e-7){
 double needed=ShortZ906(Feet(Math.Abs(mm)),tip.Height)+Feet(20);
 if(l.Length<needed){
 var extra=Math.Ceiling((needed-l.Length)*304.8+.01);
 if(!extend(extra))return;
 using(var tg=new TransactionGroup(doc,"X-MEP · Z đầu trống")){
 tg.Start();try{
 var end=moving+dir*Feet(reverse?-extra:extra);
 Change(doc,"X-MEP · Nối dài đầu trống",()=>{((LocationCurve)part.Location).Curve=reverse?Line.CreateBound(end,l.GetEndPoint(1)):Line.CreateBound(l.GetEndPoint(0),end);});
 Apply906();
 if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được Z.");
 return;
 }catch{if(tg.GetStatus()==TransactionStatus.Started)tg.RollBack();throw;}}
 }
 }}
 Apply906();
 }
 static bool OffsetPlanCorner(Document doc,Duct seed,XYZ first,XYZ second,int angle,double mm,bool native,bool touch,XYZ move,XYZ stay,bool forceZ,Action<ElementId,int,ElementId> returned){
 var inlet=Connected(Nearest(Ends(seed),move,false)).SingleOrDefault();
 if(!(inlet?.Owner is FamilyInstance bend)||!(bend.MEPModel is MechanicalFitting mf)||mf.PartType!=PartType.Elbow||Physical(bend).Count()!=2)return false;
 var exit=Ends(bend).Single(k=>k.Id!=inlet.Id);
 var remote=Connected(exit).SingleOrDefault();
 if(!(remote?.Owner is Duct next)||next.Id==seed.Id||Math.Abs(Straight(next).Direction.Z)>1e-7)return false;
 var p=exit.Origin;var q=Ends(next).Single(k=>k.Id!=remote.Id).Origin;
 var along=(q-p).Normalize();var axis=(move-stay).Normalize();
 if(Math.Abs(along.DotProduct(axis))>.9999||Math.Abs(p.Z-move.Z)>PositionTolerance)return false;
 if(bend.Pinned||next.Pinned||bend.GroupId!=ElementId.InvalidElementId||next.GroupId!=ElementId.InvalidElementId||
 remote.Shape!=ConnectorProfileType.Rectangular||!SameSize(inlet,remote))
 throw new InvalidOperationException("Cút ngang hoặc đoạn sau cút bị khóa, khác cỡ hay có nhánh. Giữ nguyên tuyến.");
 double run=angle==45?Feet(Math.Abs(mm))+((forceZ||Math.Abs(mm)<=300)?2*(Feet(50)+remote.Height*.2071067812):Math.Max(remote.Width,remote.Height)):remote.Height+Feet(100);
 var gap=Feet(50);
 bool smallZ=angle==45&&!native&&(forceZ||Math.Abs(mm)<=300);
 var protectedTaps=Physical(next).Where(k=>k.ConnectorType==ConnectorType.Curve).ToArray();
 bool hasTaps=protectedTaps.Length!=0;
 if(Physical(next).Count()!=2+protectedTaps.Length||hasTaps&&!smallZ)throw new InvalidOperationException("Đoạn sau cút có nhánh cần bù bằng Z 45°.");
 var faceRoom=q.DistanceTo(p);
 int remoteId=remote.Id;
 var anchors=new System.Collections.Generic.List<Element>();
 foreach(var k in protectedTaps){
 var link=Connected(k).SingleOrDefault();
 if(!(link?.Owner is FamilyInstance fit)||!(fit.MEPModel is MechanicalFitting tap)||(tap.PartType!=PartType.TapAdjustable&&tap.PartType!=PartType.TapPerpendicular))throw new InvalidOperationException("Không nhận diện được chân rẽ sau cút.");
 anchors.Add(fit);
 anchors.AddRange(Physical(fit).SelectMany(Connected).Select(t=>t.Owner).Where(e=>e.Id!=next.Id));
 faceRoom=Math.Min(faceRoom,Math.Min((k.Origin-p).DotProduct(along),q.DistanceTo(p)-TapReach(fit,q,-along))-Feet(50));}
 var frozen=anchors.GroupBy(e=>e.Id).SelectMany(gr=>Physical(gr.First())).Select(k=>(owner:k.Owner.Id,port:k.Id,pos:k.Origin,links:Connected(k).Select(v=>(owner:v.Owner.Id,port:v.Id)).ToArray())).ToArray();
 bool carry=smallZ&&!hasTaps&&!Nearest(Ends(next),q,false).IsConnected;
 if(smallZ){
 var available=carry?move.DistanceTo(stay):Math.Min(move.DistanceTo(stay),faceRoom);
 if(available<run+2*gap){gap=Feet(10);run=ShortZ906(Feet(Math.Abs(mm)),remote.Height);}
 }
 if(hasTaps&&smallZ&&faceRoom<run+2*gap&&move.DistanceTo(stay)>=run+2*gap&&bend.Symbol.FamilyName=="00.REC Elbow"&&faceRoom+(p-bend.GetTransform().Origin).DotProduct(along)-remote.Width/2-Feet(21)>=run+2*gap)throw new NeedSquare(bend.Id,"Cút cong thiếu chỗ đặt Z trước chân rẽ.");
 if((!carry&&faceRoom<run+2*gap)||move.DistanceTo(stay)<run+2*gap)
 throw new InvalidOperationException($"Khoảng trống trước và sau cút {move.DistanceTo(stay)*304.8:0} và {Math.Max(0,faceRoom)*304.8:0} mm. Cần {Math.Ceiling((run+2*gap)*304.8)} mm mỗi phía phải bù. Giữ nguyên đầu nối.");
 var offset=Math.Min(Math.Max((first-stay).DotProduct(axis),gap),move.DistanceTo(stay)-run-gap);
 var sid=seed.Id;var nid=next.Id;var bid=bend.Id;int ia=inlet.Id,ib=exit.Id;
 var dz=XYZ.BasisZ*Feet(mm);
 var external=new[]{(id:sid,pos:stay),(id:nid,pos:q)}.Select(x=>{
 var c=Nearest(Ends(doc.GetElement(x.id)),x.pos,false);
 return (x.id,x.pos,links:Connected(c).Select(k=>(id:k.Owner.Id,port:k.Id)).ToArray());}).ToArray();
 using(var group=new TransactionGroup(doc,"X-MEP · Bù cao độ qua cút ngang")){
 group.Start();
 try{
 Change(doc,"X-MEP · Tách cút ngang",()=>{
 inlet.DisconnectFrom(Nearest(Ends(seed),move,false));
 Refresh(doc,bid,ib).DisconnectFrom(Nearest(Ends(doc.GetElement(nid)),p,false));
 doc.Regenerate();
 ElementTransformUtils.MoveElement(doc,bid,dz);if(carry)ElementTransformUtils.MoveElement(doc,nid,dz);
 });
 ElementId ta=null,tb=null;
 RouteCore(doc,(Duct)doc.GetElement(sid),stay+axis*offset,move,angle,mm,true,native,touch,true,k=>ta=k,forceZ);
 if(carry)tb=nid;else RouteCore(doc,(Duct)doc.GetElement(nid),p+along*(run+gap),p,angle,mm,true,native,touch,true,k=>tb=k,forceZ,hasTaps);
 Change(doc,"X-MEP · Nối lại cút ngang",()=>{
 foreach(var port in new[]{(id:ia,pt:move+dz),(id:ib,pt:p+dz)}){
 var c=Refresh(doc,bid,port.id);
 if(c.Origin.DistanceTo(port.pt)>PositionTolerance||c.IsConnected)throw new InvalidOperationException("Cút không đúng vị trí.");
 var tips=Ends(doc.GetElement(port.id==ia?ta:tb))
 .Where(k=>!k.IsConnected&&k.Origin.DistanceTo(port.pt)<PositionTolerance&&SameSize(c,k)&&c.CoordinateSystem.BasisZ.DotProduct(k.CoordinateSystem.BasisZ)<-.99999).ToArray();
 if(tips.Length!=1)throw new InvalidOperationException("Không xác định duy nhất đầu nối của cút ngang.");
 c.ConnectTo(tips[0]);doc.Regenerate();
 }});
 foreach(var end0 in external){
 if(carry&&end0.id==nid){var openEnd=Nearest(Ends(doc.GetElement(nid)),q+dz,false);if(openEnd.IsConnected||openEnd.Origin.DistanceTo(q+dz)>PositionTolerance)throw new InvalidOperationException("Sai đầu tự do sau cút.");continue;}
 var c=Nearest(Ends(doc.GetElement(end0.id)),end0.pos,false);
 if(c.Origin.DistanceTo(end0.pos)>PositionTolerance||Connected(c).Count()!=end0.links.Length||end0.links.Any(v=>!c.IsConnectedTo(Refresh(doc,v.id,v.port))))throw new InvalidOperationException("Đầu cố định thay đổi.");
 }
 foreach(var v in new[]{(id:ia,pt:move+dz),(id:ib,pt:p+dz)}){
 var c=Refresh(doc,bid,v.id);
 if(c.Origin.DistanceTo(v.pt)>PositionTolerance||!Connected(c).Any(k=>k.Origin.DistanceTo(v.pt)<PositionTolerance))throw new InvalidOperationException("Sai cao độ cút ngang.");
 }
 if(hasTaps){
 foreach(var snap in frozen){
 var fixedPort=Refresh(doc,snap.owner,snap.port);
 if(fixedPort.Origin.DistanceTo(snap.pos)>PositionTolerance||Connected(fixedPort).Count()!=snap.links.Length||snap.links.Any(v=>!fixedPort.IsConnectedTo(Refresh(doc,v.owner,v.port))))throw new InvalidOperationException("Đầu nhánh thay đổi "+snap.owner);
 }
 var changed=Refresh(doc,nid,remoteId);
 var z=Connected(changed).Single().Owner as FamilyInstance;
 if(z==null||!(z.MEPModel is MechanicalFitting)||!Physical(z).SelectMany(Connected).Select(k=>k.Owner.Id).ToHashSet().SetEquals(new[]{nid,tb})||Math.Abs((changed.Origin-p).DotProduct(along))>faceRoom+PositionTolerance)throw new InvalidOperationException("Z sau cút không nằm đúng vùng trống. "+z?.Name+" dist "+(changed.Origin-p).DotProduct(along)*304.8+" free "+faceRoom*304.8);
 returned?.Invoke(nid,remoteId,z.Id);}
 if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được cút ngang.");
 return true;
 }catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
 }
 }
 static void LocalRise(Document doc,MEPCurve seed,XYZ first,XYZ second,int angle,double mm){
 bool pipe=seed is Pipe;var line=Straight(seed);var dir=line.Direction;if((second-first).DotProduct(dir)<0)dir=-dir;
 var start=Ends(seed).OrderBy(k=>k.Origin.DotProduct(dir)).First().Origin;
 var end=Ends(seed).OrderByDescending(k=>k.Origin.DotProduct(dir)).First();
 var chain=new System.Collections.Generic.List<ElementId>();
 var entry=Connected(end).Single();var z=XYZ.BasisZ;
 var oldAngle=45;
 for(int step=0;step<3;step++){
 var el=entry.Owner;
 if(el.Pinned||el.GroupId!=ElementId.InvalidElementId||Physical(el).Count()!=2||chain.Contains(el.Id))throw new InvalidOperationException("Cụm chuyển cao độ bị khóa hoặc có nhánh.");
 if(step==1){
 if(!(el is MEPCurve duct && duct.GetType()==seed.GetType())||Math.Abs(Straight(duct).Direction.Z)<.01)throw new InvalidOperationException("Đầu này không phải cụm chuyển cao độ.");
 oldAngle=Math.Abs(Straight(duct).Direction.Z)>.9999?90:45;
 if(pipe&&Math.Abs(Math.Abs(Straight(duct).Direction.Z)-Math.Sin(oldAngle*Math.PI/180))>1e-5)throw new InvalidOperationException("Cụm cút hiện hữu phải là 45° hoặc 90°.");
 }else if(!(el is FamilyInstance fi)||!(fi.MEPModel is MechanicalFitting mf)||mf.PartType!=PartType.Elbow)throw new InvalidOperationException("Cần hai cút và một đoạn xiên hoặc đứng.");
 chain.Add(el.Id);entry=Connected(Ends(el).Single(k=>k.Id!=entry.Id)).SingleOrDefault();
 if(entry==null)throw new InvalidOperationException("Cụm cút chưa nối đủ.");}
 if(!(entry.Owner is MEPCurve far && far.GetType()==seed.GetType())||far.Id==seed.Id||!SameSize(entry,end)||entry.CoordinateSystem.BasisZ.DotProduct(dir)>-.99999)throw new InvalidOperationException("Tuyến sau cút phải cùng hướng và kích thước.");
 var finish=entry.Origin;var delta=finish-start;var flat=delta.DotProduct(dir);
 if(flat<=0||Math.Abs(delta.DotProduct(z.CrossProduct(dir)))>.0001)throw new InvalidOperationException("Hai đoạn lệch tim ngang.");
 var remaining=delta.Z-Feet(mm);var h=pipe?0:end.Height;var w=pipe?0:end.Width;
 bool straight=Math.Abs(remaining)<Feet(.01);
 bool small=!pipe&&!straight&&(oldAngle==45?Math.Abs(remaining)<=Feet(300.01):Math.Abs(remaining)<h*2);
 double setback=((finish-end.Origin).DotProduct(dir)-(oldAngle==45?Math.Abs(delta.Z):0))*.5;
 if(pipe&&oldAngle==angle&&setback>0&&Feet(Math.Abs(mm))<=(2*setback+doc.Application.ShortCurveTolerance)*Math.Sin(angle*Math.PI/180))throw new InvalidOperationException("Không đủ chỗ cho hai cút "+angle+"°. Chọn độ chênh lớn hơn "+Math.Ceiling(2*setback*Math.Sin(angle*Math.PI/180)*304.8)+" mm.");
 double span=straight?0:small?(oldAngle==90?h+Feet(100):Math.Abs(remaining)+2*(Feet(50)+h*.2071067812)):Math.Abs(remaining)*(oldAngle==45?1:0)+2*setback;
 var stop=start+dir*(flat-span);
 var farId=far.Id;var seedId=seed.Id;
 var farPts=Ends(far).Select(c=>c.Origin).ToArray();var farState=PhysicalState.Capture(new[]{far},c=>c.Origin.DistanceTo(finish)>PositionTolerance);
 var old=PhysicalState.Capture(new[]{seed},c=>c.Origin.DistanceTo(start)<PositionTolerance);
 if(!straight&&!small&&Math.Sign(remaining)==Math.Sign(delta.Z)){
 var shift=z*Feet(mm)+dir*((oldAngle==45?1:0)*Math.Sign(delta.Z)*Feet(mm));
 var oldEnd=end.Origin;var newEnd=oldEnd+shift;
 var elb=entry.Owner;var nearId=chain[0];var legId=chain[1];var farElbow=chain[2];
 var leg=doc.GetElement(legId);var legEnds=Ends(leg).OrderBy(k=>k.Origin.DistanceTo(oldEnd)).Select(k=>k.Origin).ToArray();
 if(pipe&&(legEnds[1]-legEnds[0]-shift).DotProduct((legEnds[1]-legEnds[0]).Normalize())<=doc.Application.ShortCurveTolerance)throw new InvalidOperationException("Độ lệch còn lại không đủ chỗ cho hai cút ống.");var shortEnd=newEnd-z*Feet(mm);
 var lead=angle==45?Feet(Math.Abs(mm))+(!pipe&&Math.Abs(mm)<=300?Feet(100)+h*.414214:0):0;
 if((shortEnd-first).DotProduct(dir)<lead+Feet(60))throw new InvalidOperationException("Chọn điểm chuyển xa cút hơn.");
 using(var keep=new TransactionGroup(doc,"X-MEP · Chỉnh đoạn xiên")){
 keep.Start();try{
 Change(doc,"X-MEP · Trượt cút",()=>{
 var fitting=doc.GetElement(nearId);
 foreach(var k in Ends(fitting))foreach(var t in Connected(k).ToList())k.DisconnectFrom(t);
 doc.Regenerate();ElementTransformUtils.MoveElement(doc,nearId,shift);doc.Regenerate();
 var ll=Straight((MEPCurve)leg);var next=legEnds[0]+shift;
 ((LocationCurve)leg.Location).Curve=ll.GetEndPoint(0).DistanceTo(legEnds[0])<.001?Line.CreateBound(next,legEnds[1]):Line.CreateBound(legEnds[1],next);
 ((LocationCurve)seed.Location).Curve=line.Direction.DotProduct(dir)>0?Line.CreateBound(start,shortEnd):Line.CreateBound(shortEnd,start);doc.Regenerate();
 Nearest(Ends(leg),next,false).ConnectTo(Nearest(Ends(fitting),next,false));doc.Regenerate();});
 Route(doc,(MEPCurve)doc.GetElement(seedId),first,second,angle,mm,true);
 Element obj=doc.GetElement(seedId);var at=start;Connector tip=null;
 for(int n=0;n<6;n++){tip=Ends(obj).OrderByDescending(k=>k.Origin.DistanceTo(at)).First();var mate=Connected(tip).SingleOrDefault();if(mate==null)break;obj=mate.Owner;at=mate.Origin;}
 if(!(obj is MEPCurve)||tip.IsConnected||tip.Origin.DistanceTo(newEnd)>.0001)throw new InvalidOperationException("Mất đầu ra.");
 Change(doc,"X-MEP · Ghép cút",()=>tip.ConnectTo(Nearest(Ends(doc.GetElement(nearId)),newEnd,false)));
 old.Verify(doc,true);farState.Verify(doc,true);
 if(farPts.Any(pt=>Nearest(Ends(far),pt,false).Origin.DistanceTo(pt)>.0001)||chain.Any(i=>Ends(doc.GetElement(i)).Any(k=>!k.IsConnected))||!tip.IsConnected)throw new InvalidOperationException("Sai đầu nối sau cút.");
 if(keep.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được kết nối.");return;
 }catch{if(keep.GetStatus()==TransactionStatus.Started)keep.RollBack();throw;}}
 }
 var file=small?ZFile(doc,w,h,Math.Abs(remaining),span,oldAngle):null;
 var run=angle==45?Feet(Math.Abs(mm))+(!pipe&&Math.Abs(mm)<=300?Feet(100)+h*.414214:0):0;
 if((stop-first).DotProduct(dir)<run+Feet(60))throw new InvalidOperationException("Chọn điểm chuyển xa cụm cút hơn để đủ chỗ nối.");
 using(var tg=new TransactionGroup(doc,"X-MEP · Đổi cao độ đến cút gần nhất")){
 tg.Start();try{
 Change(doc,"X-MEP · Giữ tuyến sau",()=>{
 foreach(var id in chain){var el=doc.GetElement(id);if(el==null)continue;
 foreach(var c in Ends(el))foreach(var peer in Connected(c).ToList())if(!chain.Contains(peer.Owner.Id))c.DisconnectFrom(peer);}
 doc.Regenerate();
 var allowed=chain.SelectMany(i=>doc.GetElement(i).GetDependentElements(null)).Where(i=>{var obj=doc.GetElement(i);return !(obj is MEPCurve||obj is FamilyInstance||obj is IndependentTag||obj is Dimension||obj.ViewSpecific);}).Concat(chain).ToList();var removed=doc.Delete(chain);if(removed.Any(id=>!allowed.Contains(id)))throw new InvalidOperationException("Thay cút sẽ ảnh hưởng phần tử khác.");
 doc.Regenerate();((LocationCurve)seed.Location).Curve=line.Direction.DotProduct(dir)>0?Line.CreateBound(start,stop):Line.CreateBound(stop,start);doc.Regenerate();});
 Route(doc,(MEPCurve)doc.GetElement(seedId),first,second,angle,mm,true);
 var target=stop+z*Feet(mm);
 Element curr=doc.GetElement(seedId);var from=start;
 Connector tail=null;
 for(int i=0;i<6;i++){
 tail=Ends(curr).OrderByDescending(k=>k.Origin.DistanceTo(from)).First();
 var mate=Connected(tail).SingleOrDefault();if(mate==null)break;
 curr=mate.Owner;from=mate.Origin;}
 if(!(curr is MEPCurve outD)||tail.IsConnected||tail.Origin.DistanceTo(target)>.001)throw new InvalidOperationException("Sai vị trí đầu ra.");
 Change(doc,"X-MEP · Nối lại tuyến",()=>{
 var fc=Nearest(Ends(far),finish,true);
 if(straight)tail.ConnectTo(fc);
 else if(small){
 var sym=LoadZ(doc,file);var low=remaining>0?target:finish;var v=remaining>0?dir:-dir;
 var inst=doc.Create.NewFamilyInstance(low,sym,StructuralType.NonStructural);double rot=Math.Atan2(v.Y,v.X);
 if(Math.Abs(rot)>1e-7)ElementTransformUtils.RotateElement(doc,inst.Id,Line.CreateUnbound(low,z),rot);doc.Regenerate();
 foreach(var con in new[]{tail,fc}){var port=Nearest(Ends(inst),con.Origin,false);if(port.Origin.DistanceTo(con.Origin)>.001||!SameSize(port,con))throw new InvalidOperationException("Sai kích thước Z.");port.ConnectTo(con);doc.Regenerate();}
 }else{
 var u=target+dir*setback;var v=finish-dir*setback;
 var leg=CreateRun(doc,tail,pipe?(InGroup(seed,SystemGroup.Fire)?SystemGroup.Fire:SystemGroup.Pipe):SystemGroup.Duct,u,v);doc.Regenerate();
 if(pipe){InsertElbow(doc,outD.Id,tail.Id,leg.Id,Nearest(Ends(leg),u,true).Id);doc.Regenerate();InsertElbow(doc,leg.Id,Nearest(Ends(leg),v,true).Id,far.Id,fc.Id);doc.Regenerate();if(Ends(leg).Any(k=>!k.IsConnected))throw new InvalidOperationException("Hở cút ống.");}
 else RightAngle(doc,outD,leg,far,u,v);}
 doc.Regenerate();});
 old.Verify(doc,true);farState.Verify(doc,true);
 far=(MEPCurve)doc.GetElement(farId);
 if(farPts.Any(pt=>Nearest(Ends(far),pt,false).Origin.DistanceTo(pt)>.001)||!Nearest(Ends(far),finish,false).IsConnected||Ends(outD).Any(k=>!k.IsConnected||Math.Abs(k.Origin.Z-target.Z)>.001))throw new InvalidOperationException("Tuyến sau thay đổi hoặc đầu nối hở.");
 if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được kết nối.");
 }catch{if(tg.GetStatus()==TransactionStatus.Started)tg.RollBack();throw;}}
 }
 static void RouteCore(Document doc,MEPCurve seed,XYZ first,XYZ second,int angle,double mm,bool side,bool native,bool touch,bool fromCut=false,Action<ElementId> onTail=null,bool forceZ=false,bool guardedReturn=false,Action<ElementId,int,ElementId> returned=null){
 var group=seed is Duct?SystemGroup.Duct:seed is Pipe?(InGroup(seed,SystemGroup.Fire)?SystemGroup.Fire:SystemGroup.Pipe):SystemGroup.Tray;
 var l=Straight(seed);
 if(!side&&Math.Abs(mm)>=4&&Math.Abs(mm)<=10000&&(angle==45||angle==90)&&seed is Pipe main&&!seed.Pinned&&seed.GroupId==ElementId.InvalidElementId&&Math.Abs(l.Direction.Z)<1e-7&&Physical(seed).Any(k=>k.ConnectorType==ConnectorType.Curve)){BranchOffset(doc,main,first,second,angle,mm);return;} bool taps=seed is Duct&&Ends(seed).Count()==2&&Ends(seed).All(k=>k.Shape==ConnectorProfileType.Rectangular)&&Physical(seed).Any(k=>k.ConnectorType==ConnectorType.Curve);
 if(seed.Pinned||seed.GroupId!=ElementId.InvalidElementId||Math.Abs(l.Direction.Z)>1e-7||(!taps&&Physical(seed).Count()!=2)||!(Math.Abs(mm)>=4&&Math.Abs(mm)<=10000))throw new InvalidOperationException("Chọn đoạn ngang ngoài nhóm, không ghim và không có nhánh giữa.");
 var a=l.GetEndPoint(0);var b=l.GetEndPoint(1);var axis=l.Direction;
 double x=(first-a).DotProduct(axis),y=(second-a).DotProduct(axis);
 if(Math.Abs(y-x)<Feet(10))throw new InvalidOperationException("Chọn hai điểm cách nhau ít nhất 10 mm.");
 bool rev=(side||fromCut)&&y<x;
 if(taps&&!side){
 double minTap=Physical(seed).Where(k=>k.ConnectorType==ConnectorType.Curve).Min(k=>(k.Origin-a).DotProduct(axis));
 rev=minTap>Math.Max(x,y)||minTap>l.Length/2&&minTap>=Math.Min(x,y);
 }
 if(rev){var temp=a;a=b;b=temp;axis=-axis;x=l.Length-x;y=l.Length-y;if(!side&&y<x){double tempX=x;x=y;y=tempX;}}
 else if(y<x){double tmp=x;x=y;y=tmp;}
 var refPort=Ends(seed).First();
 bool rect=seed is Duct&&refPort.Shape==ConnectorProfileType.Rectangular;
 double h=rect?refPort.Height:0,w=rect?refPort.Width:0,delta=Feet(mm),rise=Math.Abs(delta);
 if(guardedReturn)taps=false;
 double keep=0, farCut=l.Length;
 if(taps){
 foreach(var port in Physical(seed).Where(k=>k.ConnectorType==ConnectorType.Curve)){
 var mate=Connected(port).SingleOrDefault();
 if(!(mate?.Owner is FamilyInstance tapNode)||!(tapNode.MEPModel is MechanicalFitting tapF)||(tapF.PartType!=PartType.TapAdjustable&&tapF.PartType!=PartType.TapPerpendicular))
 throw new InvalidOperationException("Không nhận diện được chân rẽ trên ống.");
 var box=tapNode.get_BoundingBox(null);
 if(box==null)throw new InvalidOperationException("Không đo được chân rẽ.");
 double edge=(box.Min-a).DotProduct(axis);
 for(int n=0;n<8;n++)edge=Math.Max(edge,(new XYZ((n&1)==0?box.Min.X:box.Max.X,(n&2)==0?box.Min.Y:box.Max.Y,(n&4)==0?box.Min.Z:box.Max.Z)-a).DotProduct(axis));
 if(rect&&angle==45&&rise<=Feet(300))edge=Math.Max((port.Origin-a).DotProduct(axis),TapReach(tapNode,a,axis)); if(!side&&(port.Origin-a).DotProduct(axis)>y){
 double back=TapReach(tapNode,b,-axis);
 farCut=Math.Min(farCut,l.Length-back-Feet(50));
 }else keep=Math.Max(keep,edge+Feet(50));
 }
 if(rect&&angle==45&&rise<=Feet(300)&&!fromCut){
 double zLength=rise+2*(Feet(50)+h*.2071067812);
 double free=Math.Max(0,farCut-keep);
 double required=side?zLength+Feet(110):2*zLength+Feet(150);
 if(free<Feet(1))throw new InvalidOperationException("Chân rẽ nằm sát cút. Không còn khoảng đặt Z phía đã chọn. Chọn đoạn thẳng dài hơn.");
 if(free+1e-7<required)throw new InvalidOperationException($"Vướng chân rẽ. Đoạn trống {free*304.8:F0} mm, cần ít nhất {Math.Ceiling(required*304.8)} mm cho {(side?"một Z":"hai Z")}. Chọn đoạn dài hơn, giữ nguyên các nhánh.");
 }
  double buffer=angle==45&&rise>Feet(300)?Math.Max(h,w)*.65:(native?Math.Max(w,h):Feet(60));
 x=Math.Max(x,keep+buffer);
 if(side){
 if(x>y-Feet(10))throw new InvalidOperationException("Điểm 2 chưa qua chân rẽ. Chọn xa hơn về phía cần đổi cao độ.");
 first=a+axis*x;
 }
 }
 if(taps){
 if(keep<=0||farCut-keep<Feet(150))throw new InvalidOperationException("Không có khoảng trống giữa các chân rẽ.");
 var cut=a+axis*keep;
 var farPt=a+axis*farCut;
 bool two=farCut<l.Length;
 var sid=seed.Id;
 var checks=Physical(seed).Where(k=>k.ConnectorType==ConnectorType.Curve).Select(k=>Connected(k).Single().Owner).ToArray();
 // Revit can also re-evaluate an existing takeoff on the next duct after an elbow or tap.
 var nearby=Physical(seed).SelectMany(Connected).Select(c=>c.Owner).OfType<FamilyInstance>()
 .SelectMany(Physical).SelectMany(Connected).Select(c=>c.Owner).OfType<Duct>().Where(t=>t.Id!=sid)
 .SelectMany(t=>Physical(t).Where(c=>c.ConnectorType==ConnectorType.Curve)).SelectMany(Connected)
 .Select(c=>c.Owner).OfType<FamilyInstance>().Where(t=>t.MEPModel is MechanicalFitting ft&&(ft.PartType==PartType.TapAdjustable||ft.PartType==PartType.TapPerpendicular))
 .Where(t=>Physical(t).Count(k=>k.IsConnected)==2).ToArray();
 var guardDucts=nearby.SelectMany(Physical).SelectMany(Connected).Where(k=>k.ConnectorType==ConnectorType.Curve&&k.Owner is Duct).Select(k=>k.Owner).GroupBy(t=>t.Id).Select(g=>g.First()).ToArray();
 var guardEnds=guardDucts.SelectMany(Physical).Select(k=>(owner:k.Owner.Id,port:k.Id,pt:k.Origin,links:Connected(k).Select(o=>(owner:o.Owner.Id,port:o.Id)).ToArray())).ToArray();
 ElementId changedOwner=null,changedZ=null;int changedPort=-1;
 bool NeighborsOk(){
 foreach(var snap in guardEnds){
 var k=Refresh(doc,snap.owner,snap.port);
 if(snap.owner==changedOwner&&snap.port==changedPort&&Connected(k).SingleOrDefault()?.Owner.Id==changedZ)continue;
 if(Connected(k).Count()!=snap.links.Length||snap.links.Any(t=>!k.IsConnectedTo(Refresh(doc,t.owner,t.port))))return false;
 if(k.Origin.DistanceTo(snap.pt)<=PositionTolerance)continue;
 if(k.ConnectorType!=ConnectorType.Curve||snap.links.Length!=1)throw new InvalidOperationException("Đầu nối dịch "+snap.owner+" "+k.Id+" "+k.Origin.DistanceTo(snap.pt)*304.8);
 var branchPort=Connected(k).Single();
 if(!(branchPort.Owner is FamilyInstance takeoff)||!nearby.Any(t=>t.Id==takeoff.Id))return false;
 var path=Straight((Duct)k.Owner);
 var origin=path.Project(takeoff.GetTransform().Origin);var collar=path.Project(branchPort.Origin);
  if(origin==null||collar==null)return false;
 bool SamePair(XYZ p1,XYZ p2)=>p1.DistanceTo(snap.pt)<=PositionTolerance&&p2.DistanceTo(k.Origin)<=PositionTolerance;
 if(snap.owner==changedOwner&&changedZ!=null){
 var v=path.Direction;var basePoint=path.GetEndPoint(0);var pos=(k.Origin-basePoint).DotProduct(v);
 if(pos>=path.Length-TapReach(takeoff,path.GetEndPoint(1),-v)-PositionTolerance&&pos<=TapReach(takeoff,basePoint,v)+PositionTolerance&&path.Distance(k.Origin)<PositionTolerance)continue;
 }
 if(!SamePair(origin.XYZPoint,collar.XYZPoint)&&!SamePair(collar.XYZPoint,origin.XYZPoint))throw new InvalidOperationException("Không khớp mốc chân rẽ "+snap.owner+" "+snap.pt+" "+k.Origin+" "+origin.XYZPoint+" "+collar.XYZPoint);
 }
 return true;
 }
 var watched=checks.Concat(nearby).GroupBy(t=>t.Id).Select(g=>g.First()).ToArray();
 var saved=watched.SelectMany(Physical).Select(k=>(id:k.Owner.Id,port:k.Id,pt:k.Origin,used:k.IsConnected,links:Connected(k).Select(o=>(owner:o.Owner.Id,port:o.Id)).ToArray())).ToList();
 using(var tg=new TransactionGroup(doc,"X-MEP · Giữ chân rẽ")){
 tg.Start();
 try{
 ElementId work=null,host=null,farHost=null;
 bool Attached(ElementId node){
 if(host==null||!watched.Any(t=>t.Id==node))return false;
 var snapshots=saved.Where(s0=>s0.id==node).ToArray();
 if(!snapshots.Any(s0=>s0.used))return false;
 foreach(var st in snapshots){
 var k=Refresh(doc,st.id,st.port);
 if(k.IsConnected!=st.used||k.Origin.DistanceTo(st.pt)>PositionTolerance)return false;
 foreach(var link in st.links){
 if(link.owner==sid){
 if(!Connected(k).Any(o=>(o.Owner.Id==host||o.Owner.Id==farHost)&&o.ConnectorType==ConnectorType.Curve&&o.IsConnectedTo(k)))return false;
 }else if(!k.IsConnectedTo(Refresh(doc,link.owner,link.port)))return false;
 }
 }
 return snapshots.Any(s0=>s0.links.Any(e0=>e0.owner==sid||doc.GetElement(e0.owner) is Duct&&Refresh(doc,e0.owner,e0.port).ConnectorType==ConnectorType.Curve));
 }
 Stage(doc,()=>{
 var split=MechanicalUtils.BreakCurve(doc,sid,cut);doc.Regenerate();
 var parts=new[]{doc.GetElement(sid) as Duct,doc.GetElement(split) as Duct};
 if(parts.Any(t=>t==null))throw new InvalidOperationException("Không tách được đoạn có chân rẽ.");
 host=parts.Single(t=>Ends(t).Any(k=>k.Origin.DistanceTo(a)<PositionTolerance)).Id;
 work=parts.Single(t=>t.Id!=host).Id;
 if(two){
 var rightSplit=MechanicalUtils.BreakCurve(doc,work,farPt);doc.Regenerate();
 var pair=new[]{doc.GetElement(work) as Duct,doc.GetElement(rightSplit) as Duct};
 if(pair.Any(t=>t==null))throw new InvalidOperationException("Không tách được phía cuối.");
 farHost=pair.Single(t=>Ends(t).Any(k=>k.Origin.DistanceTo(b)<PositionTolerance)).Id;
 work=pair.Single(t=>t.Id!=farHost).Id;
 Nearest(Ends(doc.GetElement(farHost)),farPt,true).ConnectTo(Nearest(Ends(doc.GetElement(work)),farPt,true));
 doc.Regenerate();
 }
 if(Physical(doc.GetElement(work)).Any(k=>k.ConnectorType==ConnectorType.Curve))throw new InvalidOperationException("Còn chân rẽ trong vùng đổi cao độ.");
 var c1=Nearest(Ends(doc.GetElement(host)),cut,true);var c2=Nearest(Ends(doc.GetElement(work)),cut,true);
 c1.ConnectTo(c2);
 doc.Regenerate();
 },true,node=>saved.Count(st=>st.id==node&&st.used)==2&&Attached(node));
 if(!NeighborsOk()||watched.Any(t=>!Attached(t.Id)))throw new InvalidOperationException("Chân rẽ không còn kết nối sau khi tách.");
 var pick=a+axis*(side?x:Math.Max(x,keep+(rise>Feet(300)?rise+Math.Max(w,h)*.65:Feet(60))));
 if(!side&&y-(pick-a).DotProduct(axis)<Feet(10))throw new InvalidOperationException("Phạm vi đã chọn vướng chân rẽ.");
 RouteCore(doc,(Duct)doc.GetElement(work),pick,a+axis*y,angle,mm,side,native,touch,true,null,forceZ,false,(oid,pid,zid)=>{changedOwner=oid;changedPort=pid;changedZ=zid;});
 if(two){
 var endJoint=Nearest(Ends(doc.GetElement(farHost)),farPt,false);
 if(endJoint.Origin.DistanceTo(farPt)>PositionTolerance||!Connected(endJoint).Any(k=>k.Owner is Duct&&k.Origin.DistanceTo(farPt)<PositionTolerance))throw new InvalidOperationException("Mất nối tại đầu cuối.");
 }
 var joint=Nearest(Ends(doc.GetElement(host)),cut,false);
 if(joint.Origin.DistanceTo(cut)>PositionTolerance||!Connected(joint).Any(k=>k.Owner.Id==work&&k.Origin.DistanceTo(cut)<PositionTolerance))throw new InvalidOperationException("Mất nối tại đoạn tách.");
 if(!NeighborsOk()||watched.Any(t=>!Attached(t.Id)))throw new InvalidOperationException("Chân rẽ thay đổi sau khi nối.");
 if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Không lưu được.");
 return;
 }catch{if(tg.GetStatus()==TransactionStatus.Started)tg.RollBack();throw;}
 }
 }
 if(side&&(rect||seed is Pipe)&&Nearest(Ends(seed),b,false).IsConnected){if(rect&&seed is Duct branch){
 if(RaiseFlexBranch(doc,branch,first,second,angle,mm,native,touch,b,a))return; if(OffsetPlanCorner(doc,branch,first,second,angle,mm,native,touch,b,a,forceZ,returned))return;
 var adj=Connected(Nearest(Ends(seed),b,false)).SingleOrDefault()?.Owner;
 if(adj is FamilyInstance fi0&&fi0.MEPModel is MechanicalFitting f0&&f0.PartType==PartType.Transition)throw new InvalidOperationException("Sau côn thu còn tuyến cố định. Chọn nâng hoặc hạ đoạn giữa để giữ các nhánh.");
 }
 LocalRise(doc,seed,first,second,angle,mm);return;} bool compact=!native&&rect&&((angle==45&&(forceZ||Math.Abs(mm)<=300))||angle==90);
 if(!compact&&side&&angle==45&&onTail==null){One(doc,seed,first,second,angle,mm);return;}
  if(!compact&&angle==45){
 double margin=Math.Max(Feet(50),seed is Pipe?refPort.Radius*2:rect?h*.5+Feet(50):Feet(50));
 if(x<0||y>l.Length||l.Length<2*rise+3*margin)throw new InvalidOperationException("Không đủ chiều dài cho 4 cút 45°. Giảm độ chênh hoặc chọn 90°.");
 double left=Math.Max(margin,x-rise),right=Math.Min(l.Length-margin,y+rise);
 if(right-left<2*rise+margin)throw new InvalidOperationException("Hai điểm quá gần đầu tuyến. Chọn xa nhau hơn hoặc dùng 90°.");

 x=left;y=right-rise;
 }
 double run=compact?(angle==90?h+Feet(100):rise+2*(Feet(50)+h*.2071067812)):(angle==45?rise:0);
 bool shortZ=compact&&rect&&angle==45&&(l.Length<(side?run:2*run+Feet(45))+Feet(90)||guardedReturn&&l.Length-x<run+Feet(45));
 if(shortZ)run=ShortZ906(rise,h);
 if(compact&&rect){
 double margin=Feet(shortZ?10:45),limit=l.Length-run-margin;
 double need=(side?run:2*run+margin)+2*margin;
 if(l.Length<need)throw new InvalidOperationException($"Không đủ chỗ đặt Z. Đoạn trống {l.Length*304.8:F0} mm, cần ít nhất {Math.Ceiling(need*304.8)} mm. Giữ nguyên tuyến.");
 if(side)x=Math.Max(margin,Math.Min(x,limit));
 else{
 // Fit the pair inside the selected span, allowing space for the return Z.
 y=Math.Min(y,limit);x=Math.Max(margin,x);
 if(y-x<run+margin)throw new InvalidOperationException($"Cần chọn hai điểm cách nhau ít nhất {Math.Ceiling((run+margin)*304.8)} mm trong đoạn trống.");
 }
 }
 var p=a+x*axis;var q=p+axis*run+XYZ.BasisZ*delta;
 var r=a+y*axis+XYZ.BasisZ*delta;var s=r+axis*run-XYZ.BasisZ*delta;
 var target=side?b+XYZ.BasisZ*delta:b;
 double minZ=Feet(shortZ?9.99:40);if(x<minZ||l.Length-(side?x:y)-run<minZ||(!side&&y-x-run<minZ))throw new InvalidOperationException("Không đủ chỗ cho phụ kiện. Chọn lại điểm chuyển xa hai đầu và cách nhau hơn "+Math.Ceiling(run*304.8+40)+" mm.");
 Connector Near(MEPCurve c,XYZ at)=>Nearest(Ends(c),at,false);
 if(side&&Near(seed,b).IsConnected)throw new InvalidOperationException("Chọn phía có đầu trống để giữ nguyên các kết nối.");
 var file=compact?ZFile(doc,w,h,rise,run,angle):null;
 Change(doc,"X-MEP · Combine",()=>{
 FamilySymbol sym=null;
 if(compact){
 sym=LoadZ(doc,file);}
 var old=PhysicalState.Capture(new[]{seed},c=>c.Origin.DistanceTo(a)<PositionTolerance||c.ConnectorType==ConnectorType.Curve);
 var end=Near(seed,b);var linked=Connected(end).SingleOrDefault();
 var other=linked?.Owner.Id;int port=linked?.Id??0;
 if(linked!=null)end.DisconnectFrom(linked);
 ((LocationCurve)seed.Location).Curve=rev?Line.CreateBound(p,a):Line.CreateBound(a,p);doc.Regenerate();
 MEPCurve Make(XYZ u,XYZ v)=>CreateRun(doc,Near(seed,p),group,u,v);
 var center=Make(q,side?target:r);var tail=side?center:Make(s,b);onTail?.Invoke(tail.Id);
 if(other!=null){Near(tail,b).ConnectTo(Refresh(doc,other,port));doc.Regenerate();}
 void Join(MEPCurve c,MEPCurve d,XYZ u,XYZ v){
 if(compact){
 bool up=v.Z>u.Z;var low=up?u:v;var vector=up?axis:-axis;
 var z=doc.Create.NewFamilyInstance(low,sym,StructuralType.NonStructural);
 double theta=Math.Atan2(vector.Y,vector.X);
 if(Math.Abs(theta)>1e-7)ElementTransformUtils.RotateElement(doc,z.Id,Line.CreateUnbound(low,XYZ.BasisZ),theta);
 doc.Regenerate();
 foreach(var pair in new[]{(c,u),(d,v)}){
 var t=Near(pair.Item1,pair.Item2);var f=Nearest(Ends(z),pair.Item2,false);
 if(f.Origin.DistanceTo(t.Origin)>PositionTolerance||!SameSize(f,t)||f.CoordinateSystem.BasisZ.DotProduct(t.CoordinateSystem.BasisZ)>-.999)throw new InvalidOperationException("Sai đầu nối Z "+f.Origin+" / "+t.Origin+" "+f.Width+"x"+f.Height);
 t.ConnectTo(f);doc.Regenerate();if(!t.IsConnectedTo(f))throw new InvalidOperationException("Z chưa nối đủ.");}
 }else{
 if(touch){
 var vz=(v-u).Normalize();
 var stubA=Make(u,u+vz*30);var stubB=Make(v,v-vz*30);
 void Orient(MEPCurve stub,XYZ pt){
 var width=XYZ.BasisZ.CrossProduct(axis).Normalize();
 var frame=Near(stub,pt).CoordinateSystem.BasisX;
 if(Math.Abs(frame.DotProduct(width))<.5){
 ElementTransformUtils.RotateElement(doc,stub.Id,Line.CreateUnbound(pt,vz),Math.PI/2);
 doc.Regenerate();}}
 Orient(stubA,u);Orient(stubB,v);
 Connector Fit(MEPCurve from,MEPCurve stub,XYZ at){
 var f=InsertElbow(doc,from.Id,Nearest(Ends(from),at,true).Id,stub.Id,Near(stub,at).Id);
 doc.Regenerate();
 var port=Ends(stub).Single(x0=>x0.IsConnected);
 var inner=Connected(port).Single(x0=>x0.Owner.Id==f.Id);
 int index=inner.Id;
 port.DisconnectFrom(inner);
 doc.Delete(stub.Id);doc.Regenerate();
 return Refresh(doc,f.Id,index);}
 var f1=Fit(c,stubA,u);var f2=Fit(d,stubB,v);
 if(f1.Origin.DistanceTo(f2.Origin)>Feet(.01)||!SameSize(f1,f2)||f1.CoordinateSystem.BasisZ.DotProduct(f2.CoordinateSystem.BasisZ)>-.99999)throw new InvalidOperationException("Hai cút không trùng đầu nối.");
 f1.ConnectTo(f2);doc.Regenerate();
 if(!f1.IsConnectedTo(f2)||!Near(c,u).IsConnected||!Near(d,v).IsConnected)throw new InvalidOperationException("Không nối được hai cút.");
 return;
 }
 var leg=Make(u,v);
 RightAngle(doc,c,leg,d,u,v);}} Join(seed,center,p,q);if(!side)Join(center,tail,r,s);
 doc.Regenerate();old.Verify(doc,true);
 if(Near(seed,a).Origin.DistanceTo(a)>PositionTolerance||Near(tail,target).Origin.DistanceTo(target)>PositionTolerance||
 (other!=null&&!Near(tail,b).IsConnectedTo(Refresh(doc,other,port)))||
 Ends(center).Any(c=>Math.Abs(c.Origin.Z-q.Z)>PositionTolerance||(!c.IsConnected&&c.Origin.DistanceTo(target)>PositionTolerance)))throw new InvalidOperationException("Sai cao độ hoặc kết nối. Đã hoàn tác.");
 });
 }
}}
