using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using XMEP.BoLenh;
namespace Study{
public static class OffsetCore{
 public static bool MatchPipe(Element e,bool fire)=>Model.InGroup(e,fire?SystemGroup.Fire:SystemGroup.Pipe);public static string KindOf(Element e)=>e is Pipe?"Pipe":e is Duct?"Duct":e is CableTray?"CableTray":e is Conduit?"Conduit":null;

 public static bool Allowed(string k,int a)=>a==45||a==90;public static void Route(Document d,MEPCurve c,XYZ a,XYZ b,int angle,double mm,bool side)=>Model.Route(d,c,a,b,angle,mm,side);
 public static void One(Document doc,MEPCurve seed,XYZ first,XYZ second,int angle,double mm)=>Model.One(doc,seed,first,second,angle,mm);
}}
