using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
namespace XMEP.BoLenh {
internal partial class Drain {
 static double AngleBetween(XYZ a,XYZ b)=>Math.Acos(Math.Min(1,Math.Abs(a.Normalize().DotProduct(b.Normalize()))));
 static string WyeName(double d,double branch,double radians){
    string Num(double value)=>value.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
    return "XMEP - Y DN"+Num(d*304.8)+"x"+Num(branch*304.8)+" - "+Num(radians*180/Math.PI)+"deg";
 }
 static string WyeFile(string name)=>ProfessionalPaths.Family(name+".rfa",true);
 FamilySymbol WyeSymbol(string name)=>new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_PipeFitting).Cast<FamilySymbol>().FirstOrDefault(k=>k.FamilyName==name);
 void PrepareWye(Pipe main,Pipe leg,XYZ direction){
    double angle=AngleBetween(L(main).Direction,direction);
    if(angle>Math.PI*.49||ProjectYs(main).Any())return;
    Need(angle>.3,"Góc nhánh quá nhỏ.");
    double d=D(main),side=D(leg);
    string name=WyeName(d,side,angle),file=WyeFile(name);
    if(File.Exists(file)||WyeSymbol(name)!=null)return;
    var f=doc.Application.NewFamilyDocument(RevitCompat.Template(doc));
    try{
        using(var t=new Transaction(f,"X-MEP · Y")){
            t.Start();
            var family=f.OwnerFamily;
            family.FamilyCategory=Category.GetCategory(f,BuiltInCategory.OST_PipeFitting);
            f.Regenerate();
            family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE).Set((int)PartType.Wye);
            ConnectorElement Arm(XYZ origin,XYZ axis,double length,double diameter,bool both){
                var sk=SketchPlane.Create(f,Plane.CreateByNormalAndOrigin(axis,origin));
                var curves=new CurveArray();
                var right=Z.CrossProduct(axis).Normalize();
                for(int k=0;k<2;k++)curves.Append(Arc.Create(origin,diameter*.56,k*Math.PI,(k+1)*Math.PI,right,Z));
                var shape=new CurveArrArray();shape.Append(curves);
                var body=f.FamilyCreate.NewExtrusion(true,shape,sk,length);
                f.Regenerate();
                var faces=body.get_Geometry(new Options{ComputeReferences=true}).OfType<Solid>()
                    .SelectMany(o=>o.Faces.Cast<Face>()).OfType<PlanarFace>().ToList();
                ConnectorElement Connect(XYZ dir){
                    var face=faces.First(o=>o.FaceNormal.DotProduct(dir)>.999);
                    var c=ConnectorElement.CreatePipeConnector(f,PipeSystemType.Fitting,face.Reference);
                    c.get_Parameter(BuiltInParameter.CONNECTOR_RADIUS).Set(diameter/2);
                    return c;
                }
                var front=Connect(axis);
                if(both)front.SetLinkedConnectorElement(Connect(-axis));
                return front;
            }
            Arm(-XYZ.BasisX*d,XYZ.BasisX,d*2.6,d,true);
            Arm(XYZ.Zero,new XYZ(Math.Cos(angle),Math.Sin(angle),0),Math.Max(1.9*d,(d+side)*.62/Math.Sin(angle)),side,false);
            f.FamilyManager.NewType(name);
            if(t.Commit()!=TransactionStatus.Committed)throw new Exception("Không tạo được Y.");
        }
        f.SaveAs(file);
    }finally{f.Close(false);}
 }
}}
