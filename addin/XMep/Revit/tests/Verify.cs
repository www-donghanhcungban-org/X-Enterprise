using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
class Check {
 static void CheckPanel(Type t,MethodInfo render){
  const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
  var scroll=new ScrollViewer();
  t.GetMethod("Attach",flags).Invoke(null,new object[]{scroll,new UniformGrid(),null,null});
  var root=(StackPanel)scroll.Content;
  var groups=((UniformGrid)root.Children[0]).Children.Cast<Button>().ToArray();
  var form=(StackPanel)((Border)root.Children[1]).Child;
  var variants=(WrapPanel)form.Children[0];
  var detail=(TextBlock)form.Children[1];
  var titles=(string[])t.GetField("Titles",flags).GetValue(null);
  int[] counts={4,5,3,1,2,7};
  if(groups.Length!=counts.Length)throw new Exception("PCCC groups");
  int code=0;
  for(int i=0;i<groups.Length;i++){
   groups[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(variants.Children.Count!=(i==3?0:counts[i]))throw new Exception("PCCC variants "+i);
   for(int j=0;j<counts[i];j++){
    var button=i==3?groups[i]:(Button)variants.Children[j];
    if(i!=3)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    var image=(Image)((StackPanel)button.Content).Children[0];
    if(image.Source!=render.Invoke(null,new object[]{i,j+1}) || !detail.Text.StartsWith(titles[code],StringComparison.Ordinal))
     throw new Exception("PCCC selection "+code);
    code++;
   }
  }
  Console.WriteLine("PASS 6 PCCC groups and 22 WPF selections");
 }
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
   if(i==3){
    // Between the two pipes a horizontal scan must cross exactly one central riser.
    for(int y=b.PixelHeight*46/96;y<=b.PixelHeight*51/96;y++){
     int runs=0;
     bool inside=false;
     for(int x=0;x<b.PixelWidth;x++){
      bool ink=data[y*step+x*4+3]>128;
      if(ink&&!inside)runs++;
      inside=ink;
     }
     if(runs!=1||data[y*step+b.PixelWidth/2*4+3]<128)throw new Exception("PCCC branch requires one riser");
    }
   }
   if(data.Count(c=>c!=0)<300||!set.Add(Convert.ToBase64String(SHA256.Create().ComputeHash(data))))throw new Exception("empty or duplicate diagram");
  }
  if(set.Count!=23)throw new Exception("PCCC count");
  CheckPanel(t,render);
  Console.WriteLine("PASS 22 unique X-MEP diagrams + 1 tab icon");
 }
}
