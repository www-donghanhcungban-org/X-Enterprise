using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Drawing=System.Drawing;
using Img=System.Drawing.Imaging;
using C=Autodesk.AutoCAD.Colors.Color;
using Ex=System.InvalidOperationException;
public class Frame76 {
 const string Prefix="XMEP_PH76_";
 static void Need(bool condition,string msg){if(!condition)throw new Ex(msg);}
 static Database Read(string f){
  var db=new Database(false,true);
  try{db.ReadDwgFile(f,FileOpenMode.OpenForReadAndAllShare,false,null);db.CloseInput(true);return db;}
  catch{db.Dispose();throw;}
 }
 static string Safe(string dir,string leaf){
  Need(leaf.Length>0&&leaf==Path.GetFileName(leaf)&&leaf!="."&&leaf!="..","Tên không hợp lệ.");
  return Path.Combine(dir,leaf);
 }
 // A block is drawn once per definition, not once per sheet. Work in the unit square.
 // Coalesce constant-colour horizontal spans and join identical spans vertically.
 readonly record struct Run(int Left,int Right,int Rgb);
 static int Build(BlockTableRecord b,Transaction t,string file,int w,int h,bool alpha){
  using var src=new Drawing.Bitmap(file);
  using var bm=new Drawing.Bitmap(w,h,Img.PixelFormat.Format32bppArgb);
  using(var g=Drawing.Graphics.FromImage(bm)){
   g.Clear(alpha?Drawing.Color.Transparent:Drawing.Color.White);
   g.InterpolationMode=Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
   g.PixelOffsetMode=Drawing.Drawing2D.PixelOffsetMode.Half;
   using var attr=new Img.ImageAttributes();attr.SetWrapMode(Drawing.Drawing2D.WrapMode.TileFlipXY);
   g.DrawImage(src,new Drawing.Rectangle(0,0,w,h),0,0,src.Width,src.Height,Drawing.GraphicsUnit.Pixel,attr);
  }
  var data=bm.LockBits(new Drawing.Rectangle(0,0,w,h),Img.ImageLockMode.ReadOnly,Img.PixelFormat.Format32bppArgb);
  var pixels=new int[w*h];
  try{for(int y=0;y<h;y++)System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),pixels,y*w,w);}
  finally{bm.UnlockBits(data);}
  int n=0;
  void Rect(int x1,int x2,int y1,int y2,int rgb){
   if(++n>90000)throw new Ex("Ảnh quá phức tạp để chuyển sang khối CAD an toàn.");
   double l=(double)x1/w,r=(double)x2/w,a=1.0-(double)y2/h,z=1.0-(double)y1/h;
   var solid=new Solid(new Point3d(l,a,0),new Point3d(r,a,0),new Point3d(l,z,0),new Point3d(r,z,0));
   b.AppendEntity(solid);t.AddNewlyCreatedDBObject(solid,true);
   solid.Layer="0";
   using var c=C.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);solid.Color=c;
  }
  const int white=0xfefefe;
  if(!alpha)Rect(0,w,0,h,white);
  int Channel(int v,int a){
   int k=((v&255)*a+255*(255-a)+127)/255;
   return k>246?254:k<8?1:((k+8)/16)*16;
  }
  int Pixel(int i){
   int p=pixels[i],a=(int)((uint)p>>24);
   if(a==0)return -1;
   int rgb=(Channel(p>>16,a)<<16)|(Channel(p>>8,a)<<8)|Channel(p,a);
   return !alpha&&rgb==white?-1:rgb;
  }
  var previous=new Dictionary<Run,int>();
  for(int y=0;y<=h;y++){
   var current=new Dictionary<Run,int>();
   if(y<h)for(int x=0;x<w;){
    int left=x,rgb=Pixel(y*w+x++);
    while(x<w&&Pixel(y*w+x)==rgb)x++;
    if(rgb<0)continue;
    var key=new Run(left,x,rgb);
    current[key]=previous.Remove(key,out int top)?top:y;
   }
   foreach(var p in previous)Rect(p.Key.Left,p.Key.Right,p.Value,y,p.Key.Rgb);
   previous=current;
  }
  Need(n>0,"Ảnh trống.");return n;
 }
 static void FullClip(RasterImage x){
  if(!x.IsClipped)return;
  var pts=x.GetClipBoundary().Cast<Point2d>().ToArray();
  double w=x.ImageWidth,h=x.ImageHeight;
  Need(pts.Length>=4&&pts.Length<=5&&pts.All(p=>Math.Abs(p.X+.5)<.001||Math.Abs(p.X+.5-w)<.001)
   &&pts.All(p=>Math.Abs(p.Y+.5)<.001||Math.Abs(p.Y+.5-h)<.001)
   &&pts.Select(p=>(p.X>0,p.Y>0)).Distinct().Count()==4,"Ảnh có biên cắt riêng. Cần kiểm tra "+x.Name);
 }
 static string[] Layouts(Database db,Transaction t){
  var dict=(DBDictionary)t.GetObject(db.LayoutDictionaryId,OpenMode.ForRead);
  return dict.Cast<System.Collections.DictionaryEntry>().Select(p=>(Layout)t.GetObject((ObjectId)p.Value,OpenMode.ForRead))
    .OrderBy(p=>p.TabOrder).Select(p=>p.TabOrder+"|"+p.LayoutName+"|"+p.PlotPaperSize+"|"+p.CanonicalMediaName+"|"+p.PlotRotation+"|"+p.PlotType+"|"+p.GetViewports().Count).ToArray();
 }
 static string Describe(string parent,string block,CoordinateSystem3d o) => parent+"|"+block+"|"+string.Join(",",new double[]{o.Origin.X,o.Origin.Y,o.Origin.Z,o.Xaxis.X,o.Xaxis.Y,o.Xaxis.Z,o.Yaxis.X,o.Yaxis.Y,o.Yaxis.Z}.Select(x=>x.ToString("F5",System.Globalization.CultureInfo.InvariantCulture).Replace("-0.00000","0.00000")));
 static void PrintLayouts(Database db,Transaction t,string paper,bool black,bool apply,StreamWriter log){
  if(paper==PrintSpec.Native)return;
  var size=PrintSpec.Size(paper);
  var dict=(DBDictionary)t.GetObject(db.LayoutDictionaryId,OpenMode.ForRead);
  int count=0;
  foreach(System.Collections.DictionaryEntry pair in dict){
   var page=(Layout)t.GetObject((ObjectId)pair.Value,OpenMode.ForRead);
   if(page.ModelType)continue;
   var space=(BlockTableRecord)t.GetObject(page.BlockTableRecordId,OpenMode.ForRead);
   var bounds=new Extents3d();
   bool content=false;
   foreach(ObjectId id in space){
    if(t.GetObject(id,OpenMode.ForRead) is not Entity entity||entity is Viewport {Number:1})continue;
    if(entity.Bounds is not Extents3d box)continue;
    if(!content)bounds=box;else bounds.AddExtents(box);
    content=true;
   }
   if(!content)continue;
   count++;
   var delta=bounds.MaxPoint-bounds.MinPoint;
   bool landscape=delta.X>=delta.Y;
   int w=landscape?size.width:size.height,h=landscape?size.height:size.width;
   var media="ISO_full_bleed_"+paper+"_("+w+".00_x_"+h+".00_MM)";
   if(apply){
    page.UpgradeOpen();
    var ps=PlotSettingsValidator.Current;
    ps.SetPlotConfigurationName(page,"DWG To PDF.pc3",null);
    ps.RefreshLists(page);
    Need(ps.GetCanonicalMediaNameList(page).Contains(media),"Thiếu khổ "+media);
    ps.SetCanonicalMediaName(page,media);
    ps.SetPlotRotation(page,PlotRotation.Degrees000);
    ps.SetPlotPaperUnits(page,PlotPaperUnit.Millimeters);
    // Add a 5 mm paper margin at fit scale, without moving entities or viewports.
    double pad=5*Math.Max(delta.X/(w-10),delta.Y/(h-10));
    Need(double.IsFinite(pad)&&pad>0,"Không xác định được vùng in "+page.LayoutName);
    ps.SetPlotWindowArea(page,new Extents2d(bounds.MinPoint.X-pad,bounds.MinPoint.Y-pad,bounds.MaxPoint.X+pad,bounds.MaxPoint.Y+pad));
    ps.SetPlotType(page,Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
    ps.SetPlotCentered(page,true);
    ps.SetUseStandardScale(page,true);
    ps.SetStdScaleType(page,StdScaleType.ScaleToFit);
    if(black){
     Need(db.PlotStyleMode,"DWG dùng STB. Chọn Giữ màu hoặc Theo mẫu.");
     ps.SetCurrentStyleSheet(page,"monochrome.ctb");
    }
    page.PlotPlotStyles=black;
    page.PrintLineweights=true;
    page.ScaleLineweights=false;
   }
   Need(page.CanonicalMediaName==media&&Math.Abs(page.PlotPaperSize.X-w)<1&&Math.Abs(page.PlotPaperSize.Y-h)<1
    &&page.PlotCentered&&page.PlotType==Autodesk.AutoCAD.DatabaseServices.PlotType.Window
    &&page.UseStandardScale&&page.StdScaleType==StdScaleType.ScaleToFit
    &&page.PrintLineweights&&!page.ScaleLineweights&&page.PlotPlotStyles==black
    &&(!black||string.Equals(page.CurrentStyleSheet,"monochrome.ctb",StringComparison.OrdinalIgnoreCase)),"Sai khổ hoặc nét in "+page.LayoutName);
   if(!apply)log.WriteLine("PRINT "+page.LayoutName+" "+media+" fit centered lineweights=1:1 "+(black?"monochrome.ctb":"color"));
  }
  Need(count>0,"Không có Layout chứa nội dung để in.");
 }
 static void ConvertDrawing(string input,string dir,string dst,int expected,string paper,bool black,StreamWriter log){
  Need(!File.Exists(dst)&&File.Exists(input)&&Directory.Exists(dir),"Tệp đầu vào hoặc đích không hợp lệ.");
  var names=new Dictionary<string,int>();var refs=new List<string>();
  string[] layouts;
  Dictionary<string,string> layers;
  using(var db=Read(input)){
   using(var t=db.TransactionManager.StartTransaction()){
    layers=LayoutBatch.Snapshot(db,t);
    PrintLayouts(db,t,paper,black,true,log);
    layouts=Layouts(db,t);var table=(BlockTable)t.GetObject(db.BlockTableId,OpenMode.ForRead);
    var blocks=new Dictionary<(ObjectId,bool),ObjectId>();
    var dictionary=RasterImageDef.GetImageDictionary(db);
    foreach(var id in table.Cast<ObjectId>().ToArray()){
     var parent=(BlockTableRecord)t.GetObject(id,OpenMode.ForRead);
     var items=parent.Cast<ObjectId>().Where(e=>e.ObjectClass.DxfName=="IMAGE").ToArray();
     if(items.Length==0)continue;
     Need(!parent.IsFromExternalReference,"Ảnh nằm trong Xref.");
     parent.UpgradeOpen();
     foreach(var eid in items){
      var image=(RasterImage)t.GetObject(eid,OpenMode.ForWrite);
      var def=(RasterImageDef)t.GetObject(image.ImageDefId,OpenMode.ForRead);
      var file=Safe(dir,Path.GetFileName(def.SourceFileName));
      Need(File.Exists(file),"Thiếu ảnh gốc "+Path.GetFileName(file));
      FullClip(image);
      Need(image.ShowImage&&image.Fade==0&&image.Brightness==50&&image.Contrast==50,"Ảnh đang có thiết lập hiển thị riêng "+image.Name);
      var o=image.Orientation;
      Need(o.Xaxis.Length>1e-6&&o.Yaxis.Length>1e-6&&Math.Abs(o.Xaxis.GetNormal().DotProduct(o.Yaxis.GetNormal()))<1e-7,"Hướng ảnh không hợp lệ.");
      var k=(image.ImageDefId,image.ImageTransparency);
      if(!blocks.TryGetValue(k,out var block)){
       string key=Prefix+(blocks.Count+1).ToString("D3");
       Need(!table.Has(key),"Trùng tên khối "+key);
       if(!table.IsWriteEnabled)table.UpgradeOpen();
       var rec=new BlockTableRecord{Name=key,Origin=Point3d.Origin};block=table.Add(rec);t.AddNewlyCreatedDBObject(rec,true);blocks[k]=block;
       int w=(int)image.ImageWidth,h=(int)image.ImageHeight;
       Need(w>0&&h>0,"Ảnh không có kích thước.");
       double factor=Math.Min(1,Math.Min(760.0/Math.Max(w,h),Math.Max(200.0/w,Math.Max(o.Xaxis.Length/w,o.Yaxis.Length/h)*360/25.4)));
       int nx=Math.Max(1,(int)Math.Round(w*factor)),ny=Math.Max(1,(int)Math.Round(h*factor));
       int count=Build(rec,t,file,nx,ny,image.ImageTransparency);
       names.Add(key,count);log.WriteLine("BLOCK "+key+" "+Path.GetFileName(file)+" "+nx+"x"+ny+" solids="+count);
      }
      var insert=new BlockReference(Point3d.Origin,block);
      parent.AppendEntity(insert);t.AddNewlyCreatedDBObject(insert,true);
      insert.SetPropertiesFrom(image);
      var x=o.Xaxis.GetNormal();var y=o.Yaxis.GetNormal();var z=x.CrossProduct(y).GetNormal();
      insert.BlockTransform=Matrix3d.AlignCoordinateSystem(Point3d.Origin,Vector3d.XAxis,Vector3d.YAxis,Vector3d.ZAxis,o.Origin,x,y,z);
      insert.ScaleFactors=new Scale3d(o.Xaxis.Length,o.Yaxis.Length,1);
      refs.Add(Describe(parent.Name,insert.Name,o));
      var order=parent.DrawOrderTableId;
      if(!order.IsNull)((DrawOrderTable)t.GetObject(order,OpenMode.ForWrite)).SwapOrder(eid,insert.ObjectId);
      image.Erase();
     }
    }
    Need(expected>=0&&refs.Count>=expected,"Thiếu ảnh trên khung tên.");
    Need(expected!=0||refs.Count==0,"DWG có ảnh ngoài danh sách xuất.");
    if(expected>0&&!dictionary.IsNull){
     var dict=(DBDictionary)t.GetObject(dictionary,OpenMode.ForWrite);
     foreach(var entry in dict.Cast<System.Collections.DictionaryEntry>().ToArray()){
      var rid=(ObjectId)entry.Value;
      if(rid.IsErased)continue;
      if(t.GetObject(rid,OpenMode.ForWrite) is RasterImageDef def)def.Erase();
     }
    }
    t.Commit();
   }
   if(expected>0||paper!=PrintSpec.Native)db.SaveAs(dst,db.OriginalFileVersion);
  }
  // Preserve every byte of a native, image-free export. Reopen the copy below.
  if(expected==0&&paper==PrintSpec.Native)File.Copy(input,dst);
  using var check=Read(dst);
  using var tx=check.TransactionManager.StartTransaction();
  var saved=LayoutBatch.Snapshot(check,tx);
  LayerPolicy.Check(layers,saved,Path.GetFileName(dst),true);
  log.WriteLine("CHECK layers="+saved.Count+" xref=0");
  Need(Layouts(check,tx).SequenceEqual(layouts),"Layout hoặc khổ giấy thay đổi.");
  PrintLayouts(check,tx,paper,black,false,log);
  var rd=RasterImageDef.GetImageDictionary(check);
  if(!rd.IsNull)Need(((DBDictionary)tx.GetObject(rd,OpenMode.ForRead)).Count==0,"Vẫn còn tệp ảnh ngoài.");
  var actual=new List<string>();
  foreach(ObjectId id in (BlockTable)tx.GetObject(check.BlockTableId,OpenMode.ForRead)){
   var b=(BlockTableRecord)tx.GetObject(id,OpenMode.ForRead);
   if(names.TryGetValue(b.Name,out var count)){
    Need(b.Cast<ObjectId>().Count()==count,"Khối ảnh không đủ hình.");continue;
   }
   foreach(ObjectId eid in b){
    Need(eid.ObjectClass.DxfName!="IMAGE","Vẫn còn ảnh tham chiếu.");
    if(eid.ObjectClass.DxfName!="INSERT")continue;
    var r=(BlockReference)tx.GetObject(eid,OpenMode.ForRead);
    if(names.ContainsKey(r.Name))actual.Add(Describe(b.Name,r.Name,r.BlockTransform.CoordinateSystem3d));
   }
  }
  Need(refs.OrderBy(k=>k).SequenceEqual(actual.OrderBy(k=>k)),"Sai vị trí hoặc tỷ lệ logo.");
  log.WriteLine("CHECK references="+actual.Count+" blocks="+names.Count+" external=0 layouts="+(layouts.Length-1));
 }
 [CommandMethod("XMEPPACK76",CommandFlags.Modal)]
 public void ProcessFrames(){
  var file=Application.DocumentManager.MdiActiveDocument.Name;string root=Path.GetDirectoryName(file);
  if(Path.GetFileName(file)!="Start.dwg"||!File.Exists(Path.Combine(root,"Queue76.txt")))return;
  using var log=new StreamWriter(Path.Combine(root,"Pack76.log")){AutoFlush=true};
  try{
   var timer=System.Diagnostics.Stopwatch.StartNew();
   using var revit=new XMEP.Issue.ChoRevit(Environment.GetEnvironmentVariable(XMEP.Issue.ChoRevit.Bien));
   int count=0;
   for(;;){
    string path=Path.Combine(root,(count+1)+".job");
    if(File.Exists(Path.Combine(root,"Abort76.txt")))throw new Ex("Đã dừng xuất.");
    if(!File.Exists(path)){
     if(File.Exists(Path.Combine(root,"End76.txt"))&&File.ReadAllText(Path.Combine(root,"End76.txt")).Trim()==count.ToString())break;
     if(revit.Thoi(timer.Elapsed))throw new Ex("Revit đã dừng trước khi gửi đủ Sheet.");
     System.Threading.Thread.Sleep(110);continue;
    }
    var fields=File.ReadAllLines(path);
    Need(fields.Length==6,"Thiếu thông tin tệp hoặc khổ in.");
    string Local(string p){
     string f=Path.GetFullPath(p);Need(f.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Ngoài thư mục tạm.");return f;
    }
    var sw=System.Diagnostics.Stopwatch.StartNew();
    log.WriteLine("START "+fields[0]);
    ConvertDrawing(Local(fields[0]),Local(fields[1]),Local(fields[2]),int.Parse(fields[3]),fields[4],bool.Parse(fields[5]),log);
    count++;
    log.WriteLine("OK "+count+" "+sw.ElapsedMilliseconds+" ms");
    timer.Restart();
   }
   log.WriteLine("SUCCESS "+count);
  }catch(System.Exception ex){log.WriteLine("FAIL "+ex);}
 }
}
