using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
namespace XMEP.BoLenh {
internal static class RevitCompat {
#if R22
 const string Year="2022";
 public static long Number64(this ElementId id)=>id.IntegerValue;
 public static ElementId Id(long n)=>new ElementId(checked((int)n));
#else
 const string Year="2024";
 public static long Number64(this ElementId id)=>id.Value;
 public static ElementId Id(long n)=>new ElementId(n);
#endif
 static readonly string Data=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

 internal static string Template(Document doc){
 foreach(var root in new[]{doc.Application.FamilyTemplatePath,Path.Combine(Data,"Autodesk","RVT "+Year,"Family Templates","English")}){
 if(string.IsNullOrEmpty(root))continue;
 var file=Path.Combine(root,"Metric Generic Model.rft");
 if(File.Exists(file))return file;}
 throw new FileNotFoundException("Thiếu Metric Generic Model.rft của Revit "+Year);
 }
 internal static string CapPath(int dn)=>ProfessionalPaths.Family("XMEP_NapXa_DN"+dn+".rfa",false);
 internal static void EnsureCap(Document doc,Pipe pipe,double size){
 int dn=(int)Math.Round(size);
 if((dn!=21&&dn!=27&&dn!=34)||Math.Abs(size-dn)>=.05||File.Exists(CapPath(dn)))return;
 if(doc.GetElement(pipe.GetTypeId()).Name.IndexOf("uPVC",StringComparison.OrdinalIgnoreCase)<0)return;
 var fd=doc.Application.NewFamilyDocument(Template(doc));
 try{using(var tx=new Transaction(fd,"X-MEP cap")){
tx.Start();var family=fd.OwnerFamily;family.FamilyCategory=Category.GetCategory(fd,BuiltInCategory.OST_PipeFitting);
var part=family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);part.Set((int)PartType.Cap);
var plane=SketchPlane.Create(fd,Plane.CreateByNormalAndOrigin(XYZ.BasisX,XYZ.Zero));
double r=dn/609.6;
Func<double,CurveArray> circle=rad=>{var ar=new CurveArray();for(int j=0;j<2;j++)ar.Append(Arc.Create(XYZ.Zero,rad,j*Math.PI,(j+1)*Math.PI,XYZ.BasisY,XYZ.BasisZ));return ar;};
var body=new CurveArrArray();body.Append(circle(r*1.28));var disk=fd.FamilyCreate.NewExtrusion(true,body,plane,.55*r);
fd.Regenerate();var opt=new Options{ComputeReferences=true};
var face=disk.get_Geometry(opt).OfType<Solid>().SelectMany(k=>k.Faces.Cast<Face>()).OfType<PlanarFace>().First(k=>k.FaceNormal.X<-.99);
var co=ConnectorElement.CreatePipeConnector(fd,PipeSystemType.Fitting,face.Reference);
co.get_Parameter(BuiltInParameter.CONNECTOR_RADIUS).Set(r);
var ring=new CurveArrArray();ring.Append(circle(r*1.28));ring.Append(circle(r*1.01));
var sk=SketchPlane.Create(fd,Plane.CreateByNormalAndOrigin(-XYZ.BasisX,XYZ.Zero));fd.FamilyCreate.NewExtrusion(true,ring,sk,1.24*r);
fd.FamilyManager.NewType("DN"+dn);
if(tx.Commit()!=TransactionStatus.Committed)throw new Exception("family");
}fd.SaveAs(CapPath(dn));}finally{fd.Close(false);} } } }
