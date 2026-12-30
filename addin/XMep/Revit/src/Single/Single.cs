using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
namespace XMEP {
 public sealed class Professional:IExternalApplication {
  readonly Stack<IExternalApplication> active=new Stack<IExternalApplication>();
  public Result OnStartup(UIControlledApplication ui){
   try{
    foreach(var child in new IExternalApplication[]{new XMEP.Revit.App(),new XMEP.DoiLevel.App(),new XMEP.DimMEP.App(),new XMEP.BoLenh.App()}){
     if(child.OnStartup(ui)!=Result.Succeeded)throw new InvalidOperationException(child.GetType().FullName);
     active.Push(child);
    }
    bridge = LocalBridge.TryStart();
    return Result.Succeeded;
   }catch{OnShutdown(ui);throw;}
  }
  LocalBridge bridge;
  public Result OnShutdown(UIControlledApplication ui){
   bridge?.Dispose();
   bridge=null;
   Result result=Result.Succeeded;
   while(active.Count>0)try{if(active.Pop().OnShutdown(ui)!=Result.Succeeded)result=Result.Failed;}catch(Exception e){System.Diagnostics.Trace.WriteLine(e);result=Result.Failed;}
   return result;
  }
 }
}
