using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
class Check {
 [STAThread] static int Main(string[] args){try{Run(args);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
 static void Run(string[] args){
  var dir=Path.GetFullPath(args[0]);
  AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{
   var leaf=new AssemblyName(e.Name).Name+".dll";
   var path=new[]{Path.Combine(dir,leaf),Path.Combine(args[1],leaf)}.FirstOrDefault(File.Exists);
   return path==null?null:Assembly.LoadFrom(path);
  };
  var modules=Directory.GetFiles(dir,"XMEP.Pro.*.dll").Select(Assembly.LoadFrom).ToList();
  if(modules.Count!=6)throw new Exception("six DLLs required");
  foreach(var module in modules){
   var resources=module.GetManifestResourceNames();
   if(resources.Any(n=>n.StartsWith("XMEP.PCCC.")))throw new Exception("legacy artwork");
   foreach(var dep in module.GetReferencedAssemblies().Where(r=>r.Name.StartsWith("XMEP.")))if(!modules.Any(m=>m.FullName==dep.FullName))throw new Exception(dep.Name);
   Console.WriteLine(module.GetName().Name+" resources "+resources.Length);
  }
  var route=modules.Single(m=>m.GetName().Name=="XMEP.Pro.Route");
  var t=route.GetType("XMEP.BoLenh.FirePanel",true);
  var render=t.GetMethod("ArtFor",BindingFlags.Static|BindingFlags.NonPublic);
  var set=new HashSet<string>();var src=(int[])t.GetField("Base",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
  for(int i=-1;i<6;i++)for(int j=1;j<=(i<0?1:src[i+1]-src[i]);j++){
   var b=(BitmapSource)render.Invoke(null,new object[]{i,j});
   int step=b.PixelWidth*4;
   var data=new byte[step*b.PixelHeight];b.CopyPixels(data,step,0);
   if(data.Count(c=>c!=0)<300||!set.Add(Convert.ToBase64String(SHA256.Create().ComputeHash(data))))throw new Exception("empty or duplicate diagram");
  }
  if(set.Count!=23)throw new Exception("PCCC count");
  Console.WriteLine("PASS 22 unique X-MEP diagrams + 1 tab icon");
 }
}
