using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
namespace XMEP.BoLenh {
internal partial class Drain {
 internal sealed class SlopePart:Exception{
  internal double diameter,angle;
  internal SlopePart(double size,double turn,Exception err):base("Cút theo độ dốc",err){diameter=size;angle=turn;}
 }
 static string SlopeName(double diameter,double angle)=>string.Format(System.Globalization.CultureInfo.InvariantCulture,
  "XMEP - Cut doc DN{0:0.###} - {1:0.#####}deg",diameter*304.8,angle*180/Math.PI);
 internal void BuildSlopePart(SlopePart spec){
   var name=SlopeName(spec.diameter,spec.angle);
   var path=WyeFile(name);
   if(File.Exists(path))return;
   var fd=doc.Application.NewFamilyDocument(RevitCompat.Template(doc));
   try{
    using(var tx=new Transaction(fd,name)){
      tx.Start();
      var family=fd.OwnerFamily;
      family.FamilyCategory=Category.GetCategory(fd,BuiltInCategory.OST_PipeFitting);
      fd.Regenerate();
      family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE).Set((int)PartType.Elbow);
      var z=XYZ.BasisZ;var x=XYZ.BasisX;var y=XYZ.BasisY;
      double r=spec.diameter*1.15,turn=spec.angle;
      var profile=new CurveArrArray();var ring=new CurveArray();
      for(int k=0;k<2;k++)ring.Append(Arc.Create(XYZ.Zero,spec.diameter*.56,k*Math.PI,(k+1)*Math.PI,x,y));
      profile.Append(ring);
      var arc=Arc.Create(y*r,r,0,turn,-y,x);
      var route=new CurveArray();route.Append(arc);
      var plane=SketchPlane.Create(fd,Plane.CreateByNormalAndOrigin(z,XYZ.Zero));
      var sweep=fd.FamilyCreate.NewSweep(true,route,plane,fd.Application.Create.NewCurveLoopsProfile(profile),0,ProfilePlaneLocation.Start);
      fd.Regenerate();
      var ports=sweep.get_Geometry(new Options{ComputeReferences=true}).OfType<Solid>().SelectMany(s=>s.Faces.Cast<Face>()).OfType<PlanarFace>()
        .Select(f=>f.Reference).ToArray();
      Need(ports.Length==2,"Không xác định được mặt cút.");
      ConnectorElement Port(Reference f){
        var k=ConnectorElement.CreatePipeConnector(fd,PipeSystemType.Fitting,f);
        k.get_Parameter(BuiltInParameter.CONNECTOR_RADIUS).Set(spec.diameter/2);return k;
      }
      var first=Port(ports[0]);first.SetLinkedConnectorElement(Port(ports[1]));
      fd.FamilyManager.NewType(name);
      Need(tx.Commit()==TransactionStatus.Committed,"Không tạo được cút theo độ dốc.");
    }
    fd.SaveAs(path);
   }finally{fd.Close(false);}
 }
 internal bool useSlopeParts;
 FamilyInstance TrapBend(Pipe a,Pipe b,XYZ point){
    var u=(point-Far(a,point)).Normalize();var v=(Far(b,point)-point).Normalize();
    var angle=u.AngleTo(v);var size=D(a);
    if(!useSlopeParts||Math.Abs(angle-Math.PI/2)<.00001||Math.Abs(angle-Math.PI/2)>.08||Math.Abs(D(b)-size)>.00001)
      return Bend(a,b,point);
    var name=SlopeName(size,angle);
    var path=WyeFile(name);var symbol=WyeSymbol(name);
    {
       using(var st=new SubTransaction(doc)){
        st.Start();
        try{var normal=Bend(a,b,point);st.Commit();return normal;}
        catch(Exception err){if(st.GetStatus()==TransactionStatus.Started)st.RollBack();if(symbol==null&&!File.Exists(path))throw new SlopePart(size,angle,err);}
       }
    }
    if(symbol==null){
       Need(doc.LoadFamily(path,out Family fam),"Không nạp được "+name);
       symbol=(FamilySymbol)doc.GetElement(fam.GetFamilySymbolIds().First());
    }
    if(!symbol.IsActive)symbol.Activate();
    var setback=1.15*size*Math.Tan(angle*.5);
    var start=point-u*setback;var finish=point+v*setback;
    var fit=doc.Create.NewFamilyInstance(start,symbol,Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
    doc.Regenerate();
    void Turn(XYZ from,XYZ to){
       var axis=from.CrossProduct(to);var rot=from.AngleTo(to);
       if(rot<1e-8)return;
       if(axis.GetLength()<1e-9)axis=Math.Abs(from.DotProduct(u))>.999?Z:u;
       ElementTransformUtils.RotateElement(doc,fit.Id,Line.CreateUnbound(start,axis.Normalize()),rot);doc.Regenerate();
    }
    Turn(XYZ.BasisX,u);
    var tangent=Ends(fit).OrderByDescending(k=>k.Origin.DistanceTo(start)).First().CoordinateSystem.BasisZ;
    Turn(u.CrossProduct(tangent),u.CrossProduct(v));
    foreach(var pair in new[]{(a,start),(b,finish)}){
       var pipe=pair.Item1;var at=pair.Item2;var k=Near(fit,at);
       Need(k.Origin.DistanceTo(at)<.00001,"Lệch tâm cút dốc.");
       MoveEnd(pipe,point,k.Origin);doc.Regenerate();
       Near(pipe,at).ConnectTo(Near(fit,at));doc.Regenerate();
    }
    return fit;
 }
}}
