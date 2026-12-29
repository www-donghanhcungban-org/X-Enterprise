using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Ex=System.InvalidOperationException;
public class LayoutBatch {
 static Database Open(string file){
  var db=new Database(false,true);
  db.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,false,null);
  db.CloseInput(true);return db;
 }
 static Layout[] Paper(Database db,Transaction t){
  var dict=(DBDictionary)t.GetObject(db.LayoutDictionaryId,OpenMode.ForRead);
  return dict.Cast<System.Collections.DictionaryEntry>().Select(x=>(Layout)t.GetObject((ObjectId)x.Value,OpenMode.ForRead)).Where(x=>!x.ModelType).OrderBy(x=>x.TabOrder).ToArray();
 }
 static BlockTableRecord Space(Transaction t,ObjectId id)=>(BlockTableRecord)t.GetObject(id,OpenMode.ForRead);
 static void Validate(Database db,Transaction t){
  foreach(ObjectId id in (BlockTable)t.GetObject(db.BlockTableId,OpenMode.ForRead)){
   var b=Space(t,id);if(b.IsFromExternalReference||b.IsFromOverlayReference)throw new Ex("Xref: "+b.Name);
  }
 }
 static ObjectId Model(Database db,Transaction t)=>((BlockTable)t.GetObject(db.BlockTableId,OpenMode.ForRead))[BlockTableRecord.ModelSpace];
 static ObjectIdCollection Copy(Database db,ObjectId[] from,ObjectId destination){
  var ids=new ObjectIdCollection();if(from.Length==0)return ids;
  using var m=new IdMapping();
  db.WblockCloneObjects(new ObjectIdCollection(from),destination,m,DuplicateRecordCloning.Ignore,false);
  foreach(var id in from)if(m[id].IsCloned)ids.Add(m[id].Value);else throw new Ex("Clone failed");
  return ids;
 }
 static ObjectId Overall(Layout lay,Transaction tr){
  var ids=lay.GetViewports();
  if(ids.Count>0)return ids[0];
  var available=Space(tr,lay.BlockTableRecordId).Cast<ObjectId>().Where(id=>tr.GetObject(id,OpenMode.ForRead) is Viewport).ToArray();
  if(available.Length==0)return ObjectId.Null;
  if(available.Length==1)return available[0];
  var main=available.Where(id=>((Viewport)tr.GetObject(id,OpenMode.ForRead)).Number==1).ToArray();
  if(main.Length==1)return main[0];
  return available.Single(id=>{var v=(Viewport)tr.GetObject(id,OpenMode.ForRead);return v.Width==12&&v.Height==9&&v.ViewCenter==new Point2d(6,4.5);});
 }
 static string Name(int i)=>"X-MEP-"+(i+1).ToString("D3");
 static void Layers(Database db,Transaction tx,System.Collections.Generic.Dictionary<string,string> records){
  foreach(ObjectId id in (LayerTable)tx.GetObject(db.LayerTableId,OpenMode.ForRead)){
   var l=(LayerTableRecord)tx.GetObject(id,OpenMode.ForRead);
   var line=(LinetypeTableRecord)tx.GetObject(l.LinetypeObjectId,OpenMode.ForRead);
   string signature=l.Color.ColorMethod+"|"+l.Color.ColorIndex+"|"+l.Color.Red+","+l.Color.Green+","+l.Color.Blue+"|"+l.LineWeight+"|"+line.Name+"|"+l.IsPlottable;
   if(records.ContainsKey(l.Name))continue;
   records[l.Name]=signature;
  }
 }
 static void AwaitSheet(string dir,int n){
  if(!File.Exists(Path.Combine(dir,"Streaming.txt")))return;
  string ready=Path.Combine(dir,n.ToString("D3")+".ready");
  var time=System.Diagnostics.Stopwatch.StartNew();
  while(!File.Exists(ready)){
   if(File.Exists(Path.Combine(dir,"Abort.txt")))throw new Ex("Revit dừng xuất trước Sheet "+n);
   if(time.Elapsed.TotalMinutes>7)throw new Ex("Quá thời gian chờ Sheet "+n);
   System.Threading.Thread.Sleep(140);
  }
 }

 static (string iso,int w,int h)[] Sizes(string dir,int count){
  var rows=File.ReadAllLines(Path.Combine(dir,"Sizes.txt"));
  if(rows.Length!=count)throw new Ex("Số khổ giấy không khớp với số Sheet.");
  return rows.Select(x=>x.Split('|')).Select(a=>(a[0],int.Parse(a[1]),int.Parse(a[2]))).ToArray();
 }
 static Point2d Corner(Layout layout,Transaction t,int w,int h){
  var candidates=new List<Point2d>();
  foreach(ObjectId id in Space(t,layout.BlockTableRecordId)){
   if(t.GetObject(id,OpenMode.ForRead) is not BlockReference b)continue;
   var range=b.GeometricExtents;
   var low=range.MinPoint;var high=range.MaxPoint;
   if(Math.Abs(high.X-low.X-w)<1.1&&Math.Abs(high.Y-low.Y-h)<1.1)candidates.Add(new Point2d(low.X,low.Y));
   var lines=Space(t,b.BlockTableRecord).Cast<ObjectId>().Where(q=>q.ObjectClass.DxfName=="LINE").Select(x=>(Line)t.GetObject(x,OpenMode.ForRead))
    .Select(x=>(a:x.StartPoint.TransformBy(b.BlockTransform),z:x.EndPoint.TransformBy(b.BlockTransform))).ToArray();
   var hz=lines.Where(x=>Math.Abs(x.a.Y-x.z.Y)<.01&&Math.Abs(Math.Abs(x.a.X-x.z.X)-w)<.05).ToArray();
   var vt=lines.Where(x=>Math.Abs(x.a.X-x.z.X)<.01&&Math.Abs(Math.Abs(x.a.Y-x.z.Y)-h)<.05).ToArray();
   foreach(var bottom in hz){
    var x0=Math.Min(bottom.a.X,bottom.z.X);var y0=bottom.a.Y;
    if(hz.Any(p=>Math.Abs(p.a.Y-y0-h)<.05&&Math.Abs(Math.Min(p.a.X,p.z.X)-x0)<.05)
       &&new[]{x0,x0+w}.All(v=>vt.Any(p=>Math.Abs(p.a.X-v)<.05&&Math.Abs(Math.Min(p.a.Y,p.z.Y)-y0)<.05)))return new Point2d(x0,y0);
   }
  }
  if(candidates.Count==1)return candidates.Single();
  throw new Ex(layout.LayoutName+" · Không nhận diện được viền khung "+w+" × "+h+" mm.");
 }
 static string Media((string iso,int w,int h) a)=>"ISO_full_bleed_"+a.iso+"_("+a.w+".00_x_"+a.h+".00_MM)";
 static void FitWecText(Transaction t,Layout layout){
  var all=Space(t,layout.BlockTableRecordId).Cast<ObjectId>().Select(id=>t.GetObject(id,OpenMode.ForRead)).ToArray();
  var frames=all.OfType<BlockReference>().Where(b=>b.Name.Contains("A3 TH1B_MVAC")||b.Name.Contains("A3 MG2")).ToArray();
  if(frames.Length!=1)return;
  var block=frames[0];
  var area=block.GeometricExtents;
  var minX=area.MaxPoint.X-55.0;
  foreach(var m in all.OfType<MText>().Where(x=>x.Location.X>=minX&&x.Location.X<=area.MaxPoint.X&&x.Location.Y>=area.MinPoint.Y&&x.Location.Y<=area.MaxPoint.Y)){
   if(m.Width<1||m.ActualWidth<=m.Width||!System.Text.RegularExpressions.Regex.IsMatch(m.Text.Trim(),@"^\d\d/\d\d/\d{4}$"))continue;
   // Match the label width used by the family. Do not change text, style or layer.
   var factor=Math.Min(1,m.Width*.965/m.ActualWidth);
   if(factor<.60)throw new Ex(layout.LayoutName+" · Ô ngày không đủ rộng.");
   var value=m.Text;
   if(!m.IsWriteEnabled)m.UpgradeOpen();
   m.Contents=@"{\W"+factor.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+";"+m.Contents+"}";
   if(m.Text!=value)throw new Ex(layout.LayoutName+" · Nội dung ô ngày không khớp.");
  }
  foreach(ObjectId id in Space(t,block.BlockTableRecord)){
   if(t.GetObject(id,OpenMode.ForRead) is not MText m)continue;
   if(m.Location.TransformBy(block.BlockTransform).X<minX||m.Attachment!=AttachmentPoint.TopLeft||m.Width<=0||m.Width>25||
       m.ActualHeight<1.8*m.TextHeight||m.Contents.Contains(@"\P")||m.Contents.Contains(@"\pxt")==false)continue;
   // Keep explicit paragraph breaks. Avoid accidental wraps into an adjacent title cell.
   if(!m.IsWriteEnabled)m.UpgradeOpen();
   var max=Math.Min(m.Width*1.42,area.MaxPoint.X-m.Location.TransformBy(block.BlockTransform).X-1.5);
   if(max>m.Width)m.Width=max;
  }
 }
 static void Align(Layout l,Transaction t,(string iso,int w,int h) a){
  int w=a.w,h=a.h;
  var origin=Corner(l,t,w,h);
  FitWecText(t,l);
  var delta=new Vector3d(-origin.X,-origin.Y,0);
  if(!l.IsWriteEnabled)l.UpgradeOpen();
  var ps=PlotSettingsValidator.Current;
  ps.RefreshLists(l);
  ps.SetPlotConfigurationName(l,"DWG To PDF.pc3",null);
  ps.RefreshLists(l);
  string media=Media(a);
  if(!ps.GetCanonicalMediaNameList(l).Contains(media))throw new Ex(l.LayoutName+" · Thiếu khổ "+media);
  ps.SetCanonicalMediaName(l,media);
  ps.SetPlotPaperUnits(l,PlotPaperUnit.Millimeters);
  ps.SetPlotRotation(l,PlotRotation.Degrees000);
  if(l.PlotCentered)ps.SetPlotCentered(l,false);
  ps.SetPlotType(l,Autodesk.AutoCAD.DatabaseServices.PlotType.Layout);
  ps.SetPlotOrigin(l,Point2d.Origin);
  ps.SetUseStandardScale(l,true);
  ps.SetStdScaleType(l,StdScaleType.StdScale1To1);
  var main=Overall(l,t);
  foreach(ObjectId id in Space(t,l.BlockTableRecordId)){
   if(t.GetObject(id,OpenMode.ForRead) is not Entity e)continue;
   if(!e.IsWriteEnabled)e.UpgradeOpen();
   if(e is Viewport vp){
    bool locked=vp.Locked;vp.Locked=false;
    if(id==main){
     vp.ViewCenter=new Point2d(w*.5,h*.5);
     vp.ViewHeight=h*1.15;
    }else{
     double scale=vp.CustomScale;
     vp.CenterPoint=vp.CenterPoint+delta;
     if(Math.Abs(vp.CustomScale-scale)>1e-9)throw new Ex("Thay đổi tỷ lệ Viewport "+l.LayoutName);
    }
    if(!vp.On)vp.On=true;
    vp.Locked=locked;
   }else if(delta.Length>1e-7)e.TransformBy(Matrix3d.Displacement(delta));
  }
 }
 static void CheckPage(Layout l,Transaction t,(string iso,int w,int h) a,TextWriter log){
  var corner=Corner(l,t,a.w,a.h);
  var ratio=l.CustomPrintScale;
  var size=l.PlotPaperSize;
  log.WriteLine("SHEET "+l.LayoutName+" "+l.CanonicalMediaName+" "+size+" "+corner+" "+l.PlotType+" "+ratio.Numerator+"/"+ratio.Denominator+" "+l.PlotOrigin);
  if(l.PlotPaperUnits!=PlotPaperUnit.Millimeters||l.PlotRotation!=PlotRotation.Degrees000||l.CanonicalMediaName!=Media(a)||
     Math.Abs(a.w-size.X)>.01||Math.Abs(a.h-size.Y)>.01||corner.GetDistanceTo(Point2d.Origin)>.05||
     l.PlotOrigin.GetDistanceTo(Point2d.Origin)>.01||l.PlotType!=Autodesk.AutoCAD.DatabaseServices.PlotType.Layout||
     Math.Abs(ratio.Numerator/ratio.Denominator-1)>.000001)throw new Ex(l.LayoutName+" · Khổ giấy hoặc khung tên sai tỷ lệ.");
 }

 static void Activate(Database db,Transaction t,Layout l,TextWriter report){
  LayoutManager.Current.CurrentLayout=l.LayoutName;
  foreach(ObjectId id in Space(t,l.BlockTableRecordId)){
   if(t.GetObject(id,OpenMode.ForRead) is not Viewport v)continue;
   if(!v.IsWriteEnabled)v.UpgradeOpen();
   v.On=true;
   report.WriteLine(l.LayoutName+" "+v.Number+" on="+v.On+" scale="+v.CustomScale);
  }
  report.Flush();
 }

 static string[] ViewScales(Layout l,Transaction t){
  var main=Overall(l,t);
  string N(double v)=>v.ToString("0.00000000",System.Globalization.CultureInfo.InvariantCulture);
  return Space(t,l.BlockTableRecordId).Cast<ObjectId>().Where(i=>i!=main)
   .Select(i=>t.GetObject(i,OpenMode.ForRead)).OfType<Viewport>()
   .Select(v=>N(v.Width)+"|"+N(v.Height)+"|"+N(v.CustomScale)+"|"+N(v.ViewCenter.X)+"|"+N(v.ViewCenter.Y))
   .OrderBy(s=>s,StringComparer.Ordinal).ToArray();
 }
 static void ValidateScale(string dir,Layout l,Transaction t){
  if(!ViewScales(l,t).SequenceEqual(File.ReadAllLines(Path.Combine(dir,l.LayoutName+".vp"))))
   throw new Ex(l.LayoutName+" · Số lượng, kích thước hoặc tỷ lệ khung nhìn không khớp Sheet gốc.");
 }
 static void Merge(string dir,int size){
  var sizes=Sizes(dir,size);
  var sourceLayers=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  string file=Path.Combine(dir,"Result.dwg");
  using(var dst=Open(Path.Combine(dir,"001.dwg"))){
   var previous=HostApplicationServices.WorkingDatabase;
   try{
    HostApplicationServices.WorkingDatabase=dst;
    using(var t=dst.TransactionManager.StartTransaction()){
     Validate(dst,t);Layers(dst,t,sourceLayers);
     foreach(var empty in Paper(dst,t).Where(x=>!Space(t,x.BlockTableRecordId).Cast<ObjectId>().Any()).ToArray())LayoutManager.Current.DeleteLayout(empty.LayoutName);var first=Paper(dst,t).Single();
     LayoutManager.Current.RenameLayout(first.LayoutName,Name(0));
     File.WriteAllLines(Path.Combine(dir,Name(0)+".vp"),ViewScales(first,t));
     var model=Model(dst,t);var btr=Space(t,model);
     double edge=dst.Extmax.X;
     if(!double.IsFinite(edge)||Math.Abs(edge)>1e13)throw new Ex("Model extents");
     for(int i=1;i<size;i++){
      AwaitSheet(dir,i+1);
      using var src=Open(Path.Combine(dir,(i+1).ToString("D3")+".dwg"));
      using var st=src.TransactionManager.StartTransaction();
      Validate(src,st);
      var local=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
      Layers(src,st,local);
      var different=local.Where(x=>sourceLayers.TryGetValue(x.Key,out var first)&&first!=x.Value).ToArray();
      if(different.Length>0){
       File.AppendAllLines(Path.Combine(dir,"LayerWarnings.txt"),different.Select(pair=>Name(i)+" | "+pair.Key+" | "+sourceLayers[pair.Key]+" / "+pair.Value));
       // Report only. Do not change lineweight, color, linetype or any layer or entity.
      }
      foreach(var pair in local)sourceLayers.TryAdd(pair.Key,pair.Value);
      // Isolate sheet-specific block definitions only. Preserve Revit layer names.
      foreach(ObjectId def in (BlockTable)st.GetObject(src.BlockTableId,OpenMode.ForRead)){
       var rec=Space(st,def);
       if(rec.IsLayout||rec.IsAnonymous||rec.Name.StartsWith("*"))continue;
       var originalName=rec.Name;
       var tag="XMEP_"+(i+1)+"_"+rec.Handle;
       // Truncating a long Revit symbol at whitespace yields an invalid AutoCAD name.
       var shortName=originalName.Substring(0,Math.Min(210,originalName.Length)).TrimEnd();
       if(shortName.Length>0&&char.IsHighSurrogate(shortName[shortName.Length-1]))shortName=shortName.Substring(0,shortName.Length-1).TrimEnd();
       rec.UpgradeOpen();
       try{rec.Name=shortName.Length==0?tag:tag+"_"+shortName;}
       catch(Autodesk.AutoCAD.Runtime.Exception ex) when(ex.ErrorStatus==ErrorStatus.InvalidInput){
        try{rec.Name=tag;}catch(System.Exception fallback){throw new Ex(Name(i)+" · Không thể đặt tên block "+rec.Handle+" · "+fallback.Message);}
       }
      }
      if(src.Insunits!=dst.Insunits)throw new Ex("Units");
      var sheet=Paper(src,st).SingleOrDefault(x=>Space(st,x.BlockTableRecordId).Cast<ObjectId>().Any());
      if(sheet==null)throw new Ex(Name(i)+" · DWG của Sheet thiếu Layout.");
      File.WriteAllLines(Path.Combine(dir,Name(i)+".vp"),ViewScales(sheet,st));
      var source=Space(st,Model(src,st)).Cast<ObjectId>().ToArray();
      var min=src.Extmin.X;var max=src.Extmax.X;
      if(!double.IsFinite(min)||!double.IsFinite(max)||max<min||Math.Abs(min)>1e13||Math.Abs(max)>1e13)throw new Ex("Bounds");
      var delta=new Vector3d(edge-min+Math.Max(10000,max-min),0,0);edge=max+delta.X;
      if(source.Length>0){
       using var block=new BlockTableRecord{Name="XMEP_SHEET_"+(i+1)};
       var bt=(BlockTable)t.GetObject(dst.BlockTableId,OpenMode.ForWrite);bt.Add(block);t.AddNewlyCreatedDBObject(block,true);
       Copy(src,source,block.ObjectId);
       using var br=new BlockReference(Point3d.Origin+delta,block.ObjectId);
       if(!btr.IsWriteEnabled)btr.UpgradeOpen();btr.AppendEntity(br);t.AddNewlyCreatedDBObject(br,true);
      }
      var layout=(Layout)t.GetObject(LayoutManager.Current.CreateLayout(Name(i)),OpenMode.ForWrite);
      using(var plot=new PlotSettings(false)){plot.CopyFrom(sheet);layout.CopyFrom(plot);}
      layout.TabOrder=i+1;
      var space=Space(t,layout.BlockTableRecordId);
      var keep=Overall(layout,t); foreach(ObjectId id in space.Cast<ObjectId>().ToArray()){
       if(id==keep)continue;
       t.GetObject(id,OpenMode.ForWrite).Erase();
      }
      var all=Space(st,sheet.BlockTableRecordId).Cast<ObjectId>().ToArray();var overall=Overall(sheet,st);var paper=all.Where(id=>id!=overall).ToArray();if(keep.IsNull)layout.Initialize();
      if(paper.Length==0)throw new Ex("Empty layout "+Name(i));
      foreach(ObjectId id in Copy(src,paper,space.ObjectId)){
       if(t.GetObject(id,OpenMode.ForRead) is Viewport v){
        v.UpgradeOpen();bool locked=v.Locked;v.Locked=false;v.ViewTarget=v.ViewTarget+delta;v.Locked=locked;
       }
      }
      st.Commit();
      File.AppendAllText(Path.Combine(dir,"Merged.txt"),(i+1)+Environment.NewLine);
     }
     foreach(var page in Paper(dst,t))Align(page,t,sizes[page.TabOrder-1]);
     var images=RasterImageDef.GetImageDictionary(dst);
     if(!images.IsNull){
      var dict=(DBDictionary)t.GetObject(images,OpenMode.ForRead);
      foreach(System.Collections.DictionaryEntry link in dict){
       if(t.GetObject((ObjectId)link.Value,OpenMode.ForRead) is RasterImageDef img){
        var name=Path.GetFileName(img.SourceFileName);
        if(!File.Exists(Path.Combine(dir,"Images",name)))throw new Ex("Missing image: "+name);
        img.UpgradeOpen();img.SourceFileName=@".\Images\"+name;
        if(!img.IsLoaded)img.Load();
        if(!img.IsLoaded)throw new Ex("Không nạp được ảnh "+name);
       }
      }
     }
     using var report=new StreamWriter(Path.Combine(dir,"On.txt")){AutoFlush=true};
     foreach(var l in Paper(dst,t).Reverse())Activate(dst,t,l,report);
     t.Commit();
    }
    dst.SaveAs(file,dst.OriginalFileVersion);
   }finally{HostApplicationServices.WorkingDatabase=previous;}
  }
  File.WriteAllLines(Path.Combine(dir,"InputLayers.txt"),sourceLayers.Select(p=>Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(p.Key))+"|"+p.Value));
 }
 static void VerifyOutput(string dir, Database check,int size,(string iso,int w,int h)[] sizes){
  var sourceLayers=File.ReadAllLines(Path.Combine(dir,"InputLayers.txt")).Select(s=>s.Split(new[]{'|'},2)).ToDictionary(p=>System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(p[0])),p=>p[1],StringComparer.OrdinalIgnoreCase);
  using var read=check.TransactionManager.StartTransaction();
  var resultLayers=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  Layers(check,read,resultLayers);
  foreach(var pair in resultLayers){
   if(sourceLayers.TryGetValue(pair.Key,out var original)&&pair.Value==original)continue;
   File.AppendAllText(Path.Combine(dir,"LayerWarnings.txt"),"Gộp | "+pair.Key+" | "+(original??"(không có)")+" / "+pair.Value+Environment.NewLine);
   // AutoCAD can regenerate Defpoints. Only tolerate display changes when the layer remains nonprinting.
   if(pair.Key.Equals("Defpoints",StringComparison.OrdinalIgnoreCase)&&pair.Value.EndsWith("|False")&&
    (original==null||original.EndsWith("|False")))continue;
   throw new Ex("Sai Layer DWG: "+pair.Key);
  }
  File.WriteAllLines(Path.Combine(dir,"Layers.txt"),resultLayers.OrderBy(x=>x.Key).Select(x=>x.Key+"|"+x.Value));
  var layouts=Paper(check,read);
  if(layouts.Length==size-1){
   var missing=Enumerable.Range(0,size).Where(i=>!layouts.Any(l=>l.LayoutName==Name(i))).ToArray();
   if(missing.Length==1)throw new Ex("Thiếu Layout "+(missing[0]+1).ToString("00"));
  }
  if(layouts.Length!=size)throw new Ex("Layout "+layouts.Length+"/"+size);
  var expected=File.ReadAllLines(Path.Combine(dir,"Sheets.txt"));var stamp=File.ReadAllLines(Path.Combine(dir,"ExpectedRev.txt"));
  using var trace=new StreamWriter(Path.Combine(dir,"Verification.txt"));
  var rid=RasterImageDef.GetImageDictionary(check);
  if(!rid.IsNull){
   var dict=(DBDictionary)read.GetObject(rid,OpenMode.ForRead);
   foreach(System.Collections.DictionaryEntry link in dict){
    if(read.GetObject((ObjectId)link.Value,OpenMode.ForRead) is RasterImageDef img)
      trace.WriteLine("IMAGE "+img.SourceFileName);
   }
  }
  for(int i=0;i<size;i++){
   var layout=layouts[i];var items=Space(read,layout.BlockTableRecordId).Cast<ObjectId>().Select(id=>read.GetObject(id,OpenMode.ForRead)).ToArray();
   CheckPage(layout,read,sizes[i],trace);
   var text=items.OfType<MText>().Select(a=>a.Text.Trim()).Concat(items.OfType<DBText>().Select(a=>a.TextString.Trim())).ToArray();
   trace.WriteLine(layout.LayoutName+" "+layout.TabOrder+" "+expected[i]+" "+string.Join("|",text.Where(x=>x.Length<=34)));
   foreach(var block in items.OfType<BlockReference>()){
    var data=Space(read,block.BlockTableRecord).Cast<ObjectId>().Select(id=>read.GetObject(id,OpenMode.ForRead)).ToArray();
    if((block.Name.Contains("A3 TH1B_MVAC")||block.Name.Contains("A3 MG2"))&&stamp.Length==2&&stamp[1].Length>0){
      var labels=data.OfType<MText>().Select(x=>(text:x.Text.Trim(),pos:x.Location)).Concat(data.OfType<DBText>().Select(x=>(text:x.TextString.Trim(),pos:x.Position))).ToArray();
      var anchors=labels.Where(x=>x.text.Equals("REVISION",StringComparison.OrdinalIgnoreCase)).ToArray();
      if(anchors.Length!=1)throw new Ex("Không xác minh được ô REVISION "+expected[i]);
      var refPt=anchors[0].pos;
      var values=labels.Where(x=>Math.Abs(x.pos.X-refPt.X)<7.5&&refPt.Y-x.pos.Y>1&&refPt.Y-x.pos.Y<4).ToArray();
      if(values.Length!=1||values[0].text!=stamp[1]||!text.Contains(stamp[0]))throw new Ex("Sai Rev hoặc ngày: "+expected[i]);
      trace.WriteLine("STAMP "+values[0].text+" "+stamp[0]);
    }
    trace.WriteLine("TITLE "+block.Name+" "+string.Join("|",data.OfType<MText>().Select(x=>x.Text.Trim()).Concat(data.OfType<DBText>().Select(x=>x.TextString.Trim())).Where(x=>x.Length<=5)));
   }
   var main=Overall(layout,read);
   foreach(var v in items.OfType<Viewport>())trace.WriteLine("VP "+(v.Id==main?"paper":"view")+" "+v.Width+" "+v.Height+" "+v.ViewTarget+" "+v.ViewCenter);
   if(expected[i].StartsWith("KCS-")&&expected[i].Contains("-WEC-")&&!text.Contains(expected[i]))throw new Ex("Wrong sheet "+expected[i]);
   if(layout.TabOrder!=i+1||layout.LayoutName!=Name(i)||!Space(read,layout.BlockTableRecordId).Cast<ObjectId>().Any(id=>!(read.GetObject(id,OpenMode.ForRead) is Viewport v&&v.Number==1)))throw new Ex("Layout "+Name(i));
  }
  read.Commit();
 }
 [CommandMethod("XMEPMERGE929",CommandFlags.Session)]
 public void Run(){
  var input=Application.DocumentManager.MdiActiveDocument.Name;
  if(Path.GetFileName(input)!="001.dwg")return;
  var dir=Path.GetDirectoryName(input);
  var list=Path.Combine(dir,"Sheets.txt");
  if(!File.Exists(list))return;
  string result;
  try{var n=File.ReadAllLines(list).Length;Merge(dir,n);result="OK "+n;}
  catch(System.Exception e){result=e.ToString();}
  File.WriteAllText(Path.Combine(dir,"Status.txt"),result);
 }

 // Only used after an event containing plain, leaderless TextNotes owned by a Sheet.
 // Never clone ModelSpace, title block references, images or viewports on this path.
 [CommandMethod("XMEPPAPER929",CommandFlags.Modal)]
 public void UpdatePaper(){
  var input=Application.DocumentManager.MdiActiveDocument.Name;
  if(Path.GetFileName(input)!="Base.dwg")return;
  var dir=Path.GetDirectoryName(input);
  var source=input;
  if(!File.Exists(source)||!File.Exists(Path.Combine(dir,"PaperOnly.txt")))return;
  using var report=new StreamWriter(Path.Combine(dir,"PaperCheck.txt")){AutoFlush=true};
  try{
   var count=File.ReadAllLines(Path.Combine(dir,"Sheets.txt")).Length;
   var sizes=Sizes(dir,count);
   var dirty=File.ReadAllLines(Path.Combine(dir,"PaperOnly.txt")).Select(int.Parse).ToHashSet();
   var layers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   var path=Path.Combine(dir,"PaperResult.dwg");
   {
    var db=Application.DocumentManager.MdiActiveDocument.Database;
    using(var tx=db.TransactionManager.StartTransaction()){
     Validate(db,tx);Layers(db,tx,layers);
     var pages=Paper(db,tx);if(pages.Length!=count)throw new Ex("Số Layout thay đổi.");
     for(int i=0;i<count;i++){
      var page=pages[i];int n=i+1;
      if(page.LayoutName!=Name(i)||page.TabOrder!=n)throw new Ex("Sai Layout");
      var geom=ViewScales(page,tx);
      File.WriteAllLines(Path.Combine(dir,Name(i)+".vp"),geom);
      if(!dirty.Contains(n))continue;
      AwaitSheet(dir,n);
      using var src=Open(Path.Combine(dir,n.ToString("D3")+".dwg"));
      using var st=src.TransactionManager.StartTransaction();
      Validate(src,st);
      var raw=Paper(src,st).Single(x=>Space(st,x.BlockTableRecordId).Cast<ObjectId>().Any());
      if(src.Insunits!=db.Insunits||!geom.SequenceEqual(ViewScales(raw,st)))throw new Ex("Khung nhìn thay đổi.");
      var origin=Corner(raw,st,sizes[i].w,sizes[i].h);
      var offset=new Vector3d(-origin.X,-origin.Y,0);
      // Fit the label using the resolved text style in the destination drawing.
      bool IsText(ObjectId id)=>id.ObjectClass.DxfName=="TEXT"||id.ObjectClass.DxfName=="MTEXT";
      var copy=Space(st,raw.BlockTableRecordId).Cast<ObjectId>().Where(IsText).ToArray();
      if(copy.Length==0)throw new Ex("Thiếu nhãn khung tên.");
      var old=Space(tx,page.BlockTableRecordId).Cast<ObjectId>().Where(IsText).ToArray();
      foreach(var id in old)tx.GetObject(id,OpenMode.ForWrite).Erase();
      var ids=Copy(src,copy,page.BlockTableRecordId);
      foreach(ObjectId id in ids){
       var entity=(Entity)tx.GetObject(id,OpenMode.ForWrite);
       if(offset.Length>1e-7)entity.TransformBy(Matrix3d.Displacement(offset));
      }
      if(ids.Count!=copy.Length)throw new Ex("Thiếu chữ trong Layout.");
      FitWecText(tx,page);
      report.WriteLine("PATCH "+page.LayoutName+" "+old.Length+" to "+ids.Count);
      st.Commit();
     }
     tx.Commit();
    }
    foreach(int i in Enumerable.Range(0,count).Reverse()){
     LayoutManager.Current.CurrentLayout=Name(i);
     using var tr=db.TransactionManager.StartTransaction();
     var lay=(Layout)tr.GetObject(LayoutManager.Current.GetLayoutId(Name(i)),OpenMode.ForRead);
     foreach(ObjectId id in Space(tr,lay.BlockTableRecordId)){
      if(tr.GetObject(id,OpenMode.ForRead) is Viewport v&&!v.On)throw new Ex("Viewport is off in "+Name(i));
     }
     tr.Commit();
    }
    db.SaveAs(path,db.OriginalFileVersion);
   }
   AwaitSheet(dir,count);
   File.WriteAllLines(Path.Combine(dir,"InputLayers.txt"),layers.Select(p=>Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(p.Key))+"|"+p.Value));
   using var check=Open(path);
   VerifyOutput(dir,check,count,sizes);
   using var read=check.TransactionManager.StartTransaction();
   foreach(var page in Paper(check,read)){
    ValidateScale(dir,page,read);
    report.WriteLine("VIEW OK "+page.LayoutName);
   }
   var images=RasterImageDef.GetImageDictionary(check);
   if(!images.IsNull)foreach(System.Collections.DictionaryEntry pair in (DBDictionary)read.GetObject(images,OpenMode.ForRead)){
    var img=(RasterImageDef)read.GetObject((ObjectId)pair.Value,OpenMode.ForRead);
    var p=img.SourceFileName;
    if(!p.Equals(@".\Images\"+Path.GetFileName(p),StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(dir,p)))throw new Ex("Ảnh không đúng "+p);
    report.WriteLine("RELATIVE "+p);
   }
   report.WriteLine("SUCCESS");
  }catch(System.Exception e){report.WriteLine("FAIL "+e);}
 }
 [CommandMethod("XMEPFINISH929",CommandFlags.Modal)]
 public void Finish(){
  var doc=Application.DocumentManager.MdiActiveDocument;
  var input=doc.Name;
  var dir=Path.GetDirectoryName(input);
  if(Path.GetFileName(input)!="Result.dwg"||!File.Exists(Path.Combine(dir,"Sheets.txt")))return;
  var db=doc.Database;
  using var report=new StreamWriter(Path.Combine(dir,"Finish.txt")){AutoFlush=true};
  string file=Path.Combine(dir,"CheckedResult.dwg");
  try{
   var count=File.ReadAllLines(Path.Combine(dir,"Sheets.txt")).Length;
   var sizes=Sizes(dir,count);
   var lm=LayoutManager.Current;
   foreach(int i in Enumerable.Range(0,count).Reverse()){
    var name=Name(i);lm.CurrentLayout=name;
    using(var tx=db.TransactionManager.StartTransaction()){
     var l=(Layout)tx.GetObject(lm.GetLayoutId(name),OpenMode.ForWrite);
     if(i==count-1){
      var rid=RasterImageDef.GetImageDictionary(db);
      if(!rid.IsNull){
       var dict=(DBDictionary)tx.GetObject(rid,OpenMode.ForRead);
       foreach(System.Collections.DictionaryEntry pair in dict){
        var img=(RasterImageDef)tx.GetObject((ObjectId)pair.Value,OpenMode.ForWrite);
        if(!img.IsLoaded)img.Load();
        report.WriteLine("Loaded "+img.IsLoaded+" "+img.SourceFileName);
        if(!img.IsLoaded)throw new Ex("Không nạp được ảnh "+img.SourceFileName);
       }
      }
     }
     var ps=PlotSettingsValidator.Current;
     ps.SetPlotType(l,Autodesk.AutoCAD.DatabaseServices.PlotType.Layout);
     ps.SetPlotOrigin(l,Point2d.Origin);
     ps.SetUseStandardScale(l,true);ps.SetStdScaleType(l,StdScaleType.StdScale1To1);
     var main=Overall(l,tx);
     foreach(ObjectId id in Space(tx,l.BlockTableRecordId)){
      if(tx.GetObject(id,OpenMode.ForWrite) is Viewport v){
       v.On=true;
       // The original layout can retain number -1 while the first viewport is pending activation.
       // Only cloned layouts require a new viewport number at this stage.
       if(!v.On||(i>0&&v.Number<=0))throw new Ex(name+" · Không bật được khung nhìn.");
       report.WriteLine(name+" vp "+v.On+" "+v.Number+" "+v.CustomScale);
      }
     }
     tx.Commit();
    }
   }
   db.SaveAs(file,db.OriginalFileVersion);
   using var test=Open(file);
   // Validate the saved delivery file, including layers, title text, marks, scales and image paths.
   VerifyOutput(dir,test,count,sizes);
   using var r=test.TransactionManager.StartTransaction();
   foreach(var page in Paper(test,r)){
    ValidateScale(dir,page,r);
    report.WriteLine("VIEW OK "+page.LayoutName);
   }
   var imgs=RasterImageDef.GetImageDictionary(test);
   if(!imgs.IsNull){
    foreach(System.Collections.DictionaryEntry link in (DBDictionary)r.GetObject(imgs,OpenMode.ForRead)){
     var img=(RasterImageDef)r.GetObject((ObjectId)link.Value,OpenMode.ForRead);
     var path=img.SourceFileName;
     if(!path.Equals(@".\Images\"+Path.GetFileName(path),StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(dir,path)))throw new Ex("Liên kết ảnh không hợp lệ: "+path);
     report.WriteLine("RELATIVE "+path);
    }
   }
   report.WriteLine("SUCCESS");
  }catch(System.Exception e){report.WriteLine("FAIL "+e.ToString());}
 }
}
