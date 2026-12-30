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
using System.Windows.Automation;
class Check {
 static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject {
  foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()){
   if(child is T)yield return (T)child;
   foreach(var nested in Descendants<T>(child))yield return nested;
  }
 }
 static readonly List<string> calls=new List<string>();
 static void Receive<T,U>(T group,U command){calls.Add(group+"/"+command);}
 static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
 static void CheckRoutes(Assembly route,string samples){
  const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
  var build=route.GetType("XMEP.BoLenh.Dialogs",true).GetMethod("BuildCommandForm",flags);
  var callback=build.GetParameters()[0].ParameterType;
  var receive=typeof(Check).GetMethod("Receive",flags).MakeGenericMethod(callback.GetGenericArguments());
  var panel=(Border)build.Invoke(null,new object[]{Delegate.CreateDelegate(callback,receive)});
  var tabs=(TabControl)panel.Child;
  string[] groups={"Common","Duct","Pipe","Fire","Tray","Fabrication"};
  int[] counts={7,19,63,41,14,2};
  if(tabs.Items.Count!=groups.Length)throw new Exception("Route tabs");
  int fire=2000,manual=0,invalid=0;
  var report=new List<string>();
  string[] pipeNames;
  using(var source=new StreamReader(route.GetManifestResourceStream("Nuoc100.txt")))
   pipeNames=source.ReadToEnd().Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries)
    .Select(line=>line.Split('|')[1]).ToArray();
  if(pipeNames.Length!=44 || pipeNames[43]!="Cài bẫy ngưng")throw new Exception("Plumbing catalog");
  for(int i=0;i<groups.Length;i++){
   var tab=(TabItem)tabs.Items[i];
   tabs.SelectedItem=tab;
   var body=(DependencyObject)tab.Content;
   var title=Descendants<TextBlock>((DependencyObject)tab.Header).First().Text;
   calls.Clear();
   foreach(var b in Descendants<Button>(body).ToArray()){
    var name=AutomationProperties.GetName(b);
    if(string.IsNullOrEmpty(name))continue;
    if(!Descendants<Image>(b).Any() || Descendants<Image>(b).Any(im=>im.Source==null))
     throw new Exception("Missing image "+name);
    int before=calls.Count;
    Click(b);
    if(groups[i]=="Fire" && calls.Count==before){
     var choices=Descendants<Button>(body).Where(x=>AutomationProperties.GetName(x).StartsWith(name+" ",StringComparison.Ordinal)).ToArray();
     var go=Descendants<Button>(body).Single(x=>Convert.ToString(x.Content)=="Chạy");
     foreach(var v in choices.Length==0?new[]{b}:choices){
      Click(v);
      int n=calls.Count;
      Click(go);
      if(calls.Count!=n+1||calls[n]!="Fire/"+fire)throw new Exception("PCCC "+fire);
      report.Add(title+"\t"+AutomationProperties.GetName(v)+"\t"+calls[n]);
      foreach(var field in Descendants<TextBox>(body).ToArray()){
       var old=field.Text;
       foreach(var value in new[]{"","0","-1","x","100001"}){
        field.Text=value;
        Click(go);
        if(calls.Count!=n+1)throw new Exception("PCCC accepted "+value);
        invalid++;
       }
       field.Text=old;
      }
      if(fire<2012){
       var radios=Descendants<RadioButton>(body).ToArray();
       radios[1].IsChecked=true;
       Click(go);
       if(calls.Count!=n+2||calls[n+1]!=calls[n])throw new Exception("Manual PCCC "+fire);
       calls.RemoveAt(n+1);
       radios[0].IsChecked=true;
       manual++;
      }
      fire++;
     }
     continue;
    }
    if(groups[i]=="Common" && calls.Count==before)
     Click(Descendants<Button>(body).Single(x=>Convert.ToString(x.Content)=="Chạy"));
    if(calls.Count!=before+1 || !calls[before].StartsWith(groups[i]+"/",StringComparison.Ordinal))
     throw new Exception("Wrong callback "+name);
    int pipeId;
    if(groups[i]=="Pipe" && int.TryParse(calls[before].Substring(5),out pipeId)
       && (pipeId<1001 || pipeId>1044 || pipeNames[pipeId-1001]!=name))
     throw new Exception("Wrong plumbing label "+name);
    report.Add(title+"\t"+name.Replace("\n"," ")+"\t"+calls[before]);
   }
   if(calls.Count!=counts[i] || calls.Distinct().Count()!=(i==0?4:counts[i]))
    throw new Exception(groups[i]+" routes: "+calls.Count+" expected "+counts[i]);
   if(groups[i]=="Pipe" && !Enumerable.Range(1001,44).All(n=>calls.Contains("Pipe/"+n)))
    throw new Exception("Missing plumbing command");
  }
  if(fire!=2022 || manual!=12 || invalid<255)throw new Exception("Incomplete PCCC cases");
  if(samples!=null){
   Directory.CreateDirectory(samples);
   using(var file=new StreamWriter(new FileStream(Path.Combine(samples,"Routes.tsv"),FileMode.CreateNew)))
    foreach(var row in report)file.WriteLine(row);
  }
  Console.WriteLine("PASS "+counts.Sum()+" route choices, "+manual+" manual, "+invalid+" invalid inputs rejected");
 }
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
  CheckRoutes(route,args.Length>2?args[2]:null);
  WindowTest.Run(route,modules.Single(m=>m.GetName().Name=="XMEP.Pro.Dim"),
   modules.Single(m=>m.GetName().Name=="XMEP.Pro.Level"));
  Console.WriteLine("PASS 22 unique X-MEP diagrams + 1 tab icon");
  ExportTest.Run(modules.Single(m=>m.GetName().Name=="XMEP.Pro.Main"),
   Assembly.LoadFrom(Path.Combine(dir,"XMEP.Issue.R79.2024.dll")),args.Length>2?args[2]:null);
 }
}
