using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
public static class Output {
 internal const string DefaultDwg="ISO 13567 · Gộp View";
 internal static DWGExportOptions DwgOptions(Document doc,string setup){
  if(setup!=null)return DWGExportOptions.GetPredefinedOptions(doc,setup);
  return new DWGExportOptions{MergedViews=true,LayerMapping="ISO13567"};
 }
 // Revit resolves built-in mappings at export. A saved setup must supply its own table.
 internal static bool HasLayers(string setup,DWGExportOptions options,int count){
  return setup==null?options.LayerMapping=="ISO13567":count>0;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct MemInfo {public uint length,load;public ulong total,free,commit,available,totalVirtual,freeVirtual,extended;}
 [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemInfo data);
 static bool CanOverlap(){
  var info=new MemInfo{length=(uint)Marshal.SizeOf(typeof(MemInfo))};
  return Environment.ProcessorCount>=4&&GlobalMemoryStatusEx(ref info)&&info.free>=2750UL*1024*1024&&info.available>=6144UL*1024*1024;
 }
 static string Dir(string path){
  if(!Directory.Exists(path)){
   if(!Directory.Exists(Path.GetDirectoryName(path)))Dir(Path.GetDirectoryName(path));
   Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"00_DOC_TRUOC.txt"),"X-MEP · Hồ sơ phát hành. Chỉ dùng bộ hồ sơ đã kiểm tra thành công.",Encoding.UTF8);
  }
  return path;
 }
 // Only prepared DWGs with no external image dependencies enter the delivery set.
 static void SingleDwg(Document d,Row row,Job j,string work,string path,string leaf,DWGExportOptions opt,Action<string> log,Pack76 pack){
  var uid=row.Sheet.UniqueId;
  if(j.Changes!=null&&!j.Changes.Needs(row)){
   File.Copy(Path.Combine(j.Changes.Stage,leaf),path);
   Require(VerifiedSet.Hash(path)==j.Changes.Hashes[leaf],"DWG đã chuẩn bị bị thay đổi.");
   j.Sources.Add(uid,j.Changes.Raw[uid]);log("DWG REUSE "+row.Sheet.SheetNumber);return;
  }
  bool wec=row.Blocks.Count==1&&Wec.Match(row.Blocks[0].Symbol.FamilyName);
  log("DWG NATIVE "+row.Sheet.SheetNumber);
  var raw=Path.Combine(work,"Sheet.dwg");
  Require(d.Export(work,"Sheet",new List<ElementId>{row.Sheet.Id},opt)&&File.Exists(raw),"Revit không xuất được "+row.Sheet.SheetNumber);
  Require(Directory.GetFiles(work,"*.dwg").Length==1,"Mẫu tạo thêm DWG tham chiếu cho "+row.Sheet.SheetNumber);
  using(var reader=new BinaryReader(File.OpenRead(raw))){
   Require(reader.BaseStream.Length>4096&&System.Text.RegularExpressions.Regex.IsMatch(Encoding.ASCII.GetString(reader.ReadBytes(6)),@"^AC10\d\d$"),"Tệp DWG không hợp lệ "+row.Sheet.SheetNumber);
  }
  var images=Directory.GetFiles(work).Where(Distribution.Asset).ToArray();
  Require(!wec||images.Length>0,row.Sheet.SheetNumber+" · Thiếu ảnh khung tên.");
  if(!j.Preview)j.Sources.Add(uid,new VerifiedSet.Source(raw,work));
  pack.Enqueue(raw,work,path,images.Length);
  log("DWG SOURCE "+row.Sheet.SheetNumber+" · "+images.Length+" ảnh");
 }
 static Task Dwg(Document d,List<Row> rows,Job j,string tmp,string file,string name,Action<string> log,IssueProgress progress,Pack76 pack){
  var ordered=rows.Select(x=>x.Sheet.SheetNumber).ToArray();
  File.WriteAllLines(Path.Combine(tmp,"Sizes.txt"),rows.Select(DwgPack.Paper),Encoding.UTF8);
  string date=j.Update?j.Date:"",rev=j.Update?j.Revision(rows.First()):"";
  var title=Path.GetFileNameWithoutExtension(file);
  bool overlap=CanOverlap(),stream=overlap&&ordered.Length>1;
  // The incremental title writer requires the original 1:1 Layout, not a fitted plot window.
  if(j.Paper==PrintSpec.Native&&j.Changes!=null&&j.Changes.PaperOnly&&rows.Any(j.Changes.Needs)&&rows.All(r=>Wec.Match(r.Blocks[0].Symbol.FamilyName))){
   var basis=Path.Combine(j.Changes.Stage,name);
   var copy=Path.Combine(tmp,"Base.dwg");
   File.Copy(basis,copy);
   Require(VerifiedSet.Hash(copy)==j.Changes.Hashes[name],"Bản đã chuẩn bị thay đổi.");
   // Base already contains the title graphics as native blocks.
   File.WriteAllLines(Path.Combine(tmp,"PaperOnly.txt"),rows.Select((r,i)=>j.Changes.Needs(r)?(i+1).ToString():null).Where(x=>x!=null));
   if(j.Changes.LayerWarning)File.WriteAllText(Path.Combine(tmp,"LayerWarnings.txt"),"Giữ Layer theo bộ đã kiểm tra "+basis);
  }
  // Only immutable strings and completed local DWG files cross to AutoCAD.
  void Merge(){
   string candidate=Path.Combine(tmp,"Checked.dwg");
   log("Gộp và kiểm tra "+ordered.Length+" Layout");
   DwgPack.Merge(tmp,candidate,ordered,date,rev);
   if(File.Exists(Path.Combine(tmp,"PaperCheck.txt")))log("PAPER "+File.ReadAllLines(Path.Combine(tmp,"PaperCheck.txt")).LastOrDefault()?.Split('\r','\n')[0]);
   var assets=Path.Combine(tmp,"Images");
   bool paperOnly=File.Exists(Path.Combine(tmp,"PaperCheck.txt"))&&File.ReadAllLines(Path.Combine(tmp,"PaperCheck.txt")).LastOrDefault()=="SUCCESS";
   if(!paperOnly&&Directory.Exists(assets)&&Directory.GetFiles(assets).Any(Distribution.Asset))pack.Enqueue(candidate,assets,file,1);
   else if(j.Paper!=PrintSpec.Native)pack.Enqueue(candidate,tmp,file,0);
   else File.Move(candidate,file);
   log("Đã kiểm tra DWG "+Path.GetFileName(file));
  }
  Task worker=null;
  if(stream)File.WriteAllText(Path.Combine(tmp,"Streaming.txt"),"R7");
  try{
  using(var opt=DwgOptions(d,j.DwgSetup)){
   using(var table=opt.GetExportLayerTable()){
   File.WriteAllText(Path.Combine(tmp,"Preset.txt"),(j.DwgSetup??DefaultDwg)+" | "+opt.PropOverrides+" | "+opt.LayerMapping+" | "+table.Count+" | "+opt.Colors+" | MergedViews="+opt.MergedViews);
   Require(opt.MergedViews,"Mẫu tách Xref không dùng được cho DWG nhiều Layout.");
   Require(HasLayers(j.DwgSetup,opt,table.Count),"Bảng Layer rỗng.");
   }
   int i=0;
   foreach(var r in rows){
    progress.Delivery.Check();
    string key=(++i).ToString("D3");
    progress.Stage("Xuất DWG   ·   "+i+"/"+ordered.Length,r.Sheet.SheetNumber);

    // Mỗi Sheet có thể ghi lại cùng tên ảnh. AutoCAD không đọc thư mục Revit đang ghi.
    string source=null,single=null;
    bool wec=r.Blocks.Count==1&&Wec.Match(r.Blocks[0].Symbol.FamilyName);
    bool reuse=j.Changes!=null&&!j.Changes.Needs(r);
    log((reuse?"DWG REUSE ":"DWG NATIVE ")+key+" "+r.Sheet.SheetNumber);
    if(reuse){
     source=Dir(Path.Combine(tmp,"S"+key));
     single=Path.Combine(source,key+".dwg");
     j.Changes.Raw[r.Sheet.UniqueId].CopyTo(source,single);
    }
    else for(int attempt=0;attempt<2;attempt++){
     source=Dir(Path.Combine(tmp,"S"+key+(attempt==0?"":"_retry")));
     single=Path.Combine(source,key+".dwg");
     bool ok=d.Export(source,key,new List<ElementId>{r.Sheet.Id},opt)&&File.Exists(single)&&new FileInfo(single).Length>4096;
     // A missing title block on these WEC families also omits the shared key plan and logos.
     if(ok&&(!wec||Directory.EnumerateFiles(source).Any(Distribution.Asset)))break;
     Require(attempt==0,r+" · Thiếu DWG hoặc ảnh khung tên sau hai lần xuất.");
     log("RETRY "+key+" · thiếu dữ liệu khung tên");
     progress.Stage("Xuất lại Sheet   ·   "+i+"/"+ordered.Length,r.Sheet.SheetNumber);
    }
    DwgPack.PrepareImages(source,tmp);
    var local=Path.Combine(tmp,key+".dwg");
    File.Move(single,local);
    if(!j.Preview)j.Sources.Add(r.Sheet.UniqueId,new VerifiedSet.Source(local,source));
    log("DWG OK "+key);progress.Step();
    if(stream){
     File.WriteAllText(Path.Combine(tmp,key+".ready"),"OK");
     if(i==1){
      log("R7 · Gộp nền từ DWG đầu tiên");
      DwgPack.DaBoXuat=false;
      worker=Task.Run((Action)Merge);
     }
     if(worker.IsFaulted)worker.GetAwaiter().GetResult();
    }
   }
  }
  progress.Stage("Gộp và kiểm tra "+ordered.Length+" Layout",title);
  if(worker!=null)return worker;
  if(overlap&&j.PDF)return Task.Run((Action)Merge);
  Merge();return Task.CompletedTask;
  }catch{
   if(worker!=null&&!worker.IsCompleted){
    DwgPack.DaBoXuat=true;
    try{File.WriteAllText(Path.Combine(tmp,"Abort.txt"),"STOP");}catch(IOException){}
    try{worker.GetAwaiter().GetResult();}catch(Exception ex){log("AutoCAD · "+ex.Message);}
   }
   throw;
  }
 }
 static void PdfSmart(Document d,List<Row> rows,Job j,string tmp,string file,string name,Action<string> log){
  if(j.Changes!=null){
   var changed=rows.Where(j.Changes.Needs).ToList();
   var baseline=Path.Combine(j.Changes.Stage,name);
   if(changed.Count==0){File.Copy(baseline,file);Pdf.Verify(file,rows.Count,j.Paper);log("PDF REUSE ALL "+name);return;}
  }
  log("PDF NATIVE "+rows.Count);
  PdfFile(d,rows,j,tmp,file);
 }
 internal static void ConfigurePdf(PDFExportOptions opt,string paper,bool black){
  if(paper==PrintSpec.Native)return;
  PrintSpec.Size(paper);
  opt.PaperFormat=(ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat),"ISO_"+paper);
  opt.PaperOrientation=PageOrientationType.Auto;
  opt.PaperPlacement=PaperPlacementType.Center;
  opt.ZoomType=ZoomType.FitToPage;
  opt.AlwaysUseRaster=false;
  opt.ColorDepth=black?ColorDepthType.BlackLine:ColorDepthType.Color;
  opt.RasterQuality=RasterQualityType.Presentation;
  opt.HideCropBoundaries=true;opt.HideScopeBoxes=true;opt.HideReferencePlane=true;
  opt.ViewLinksInBlue=false;opt.ReplaceHalftoneWithThinLines=false;
 }
 static void PdfFile(Document d,List<Row> rows,Job j,string tmp,string file){
  using(var opt=j.PdfSetup==null?new PDFExportOptions():ExportPDFSettings.FindByName(d,j.PdfSetup).GetOptions()){
   ConfigurePdf(opt,j.Paper,j.BlackLines);
   File.WriteAllText(Path.Combine(tmp,"Preset.txt"),(j.PdfSetup??"Revit default")+" | "+opt.ColorDepth+" | "+opt.ZoomType+" | "+opt.ZoomPercentage+" | "+opt.PaperFormat+" | "+opt.RasterQuality);
   if(opt.ZoomType.ToString()=="FitToPage"||opt.ZoomPercentage!=100)File.WriteAllText(Path.Combine(Path.GetDirectoryName(tmp),"TyLe.txt"),"PDF · "+opt.PaperFormat+" · "+opt.ZoomType+" · kiểm tra tỷ lệ trước khi in.",Encoding.UTF8);
   opt.Combine=true;opt.FileName="Result";opt.StopOnError=true;


   Require(d.Export(tmp,rows.Select(r=>r.Sheet.Id).ToList(),opt),"Revit không xuất được PDF");
  }
  string result=Path.Combine(tmp,"Result.pdf");
  Pdf.Verify(result,rows.Count,j.Paper);File.Move(result,file);
 }
 // Record actual parameter values, distinct from the user's requested date and Rev in the header.
 static void TraceFrames(Job j,string step,Action<string> log){
  if(j.RevField!=Wec.Mode)return;
  foreach(var r in j.Items){
   try{
    string Field(string name){
     var pars=r.Sheet.GetParameters(name);
     return pars.Count!=1?"?":(pars[0].AsString()??"").Replace("\r"," ").Replace("\n"," ");
    }
    string Day(Element e)=>e?.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE)?.AsString()??"";
    var b=r.Blocks.Count==1?r.Blocks[0]:null;
    var history=string.Join(" ",Enumerable.Range(1,4).Select(i=>"row"+i+"=["+Field("Rev0"+i)+"|"+Field("Data "+i)+"]"));
    log("FRAME "+step+" "+r.Sheet.SheetNumber+" id="+r.Sheet.Id.Value+" REV=["+Field("REV")+"] sheetDate=["+Day(r.Sheet)+"] frameDate=["+Day(b)+"] "+history+" family="+b?.Symbol.FamilyName);
   }catch(Exception e){log("FRAME READ ERROR "+r.Sheet.SheetNumber+" "+e.Message);}
  }
 }
 public static string Process(Document d,Job j)=>ProcessWithProgress(d,j,new IssueProgress(j));
 internal static string ProcessWithProgress(Document d,Job j,IssueProgress progress){
  var elapsed=Stopwatch.StartNew();
  j.Changes=null;j.Sources=new Dictionary<string,VerifiedSet.Source>();
  progress.Stage("Kiểm tra trước khi chạy",j.Items.Count+" Sheet");
  var batch=DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,5);
  Require(!j.Preview||!j.Update,"Xem thử không được ghi khung tên.");
  Require(j.Update||j.PDF||j.DWG,"Chưa chọn thao tác.");
  var pre=new Checklist();
  pre.Folder(j);
  Require(pre.Errors==0,string.Join("\n",pre.Lines));
  var outputFolder=(j.Preview||j.Prepare||!j.PDF&&!j.DWG)?"":Path.GetFullPath(j.Folder);
  Require(j.RootName==Root(j.Project,DateTime.ParseExact(j.Date,"dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture),j.Rev),"Sai tên bộ hồ sơ.");
  string tmp=Dir(Path.Combine(Distribution.Home,"QA_"+batch)),logfile=Path.Combine(tmp,"Log.txt");
  object sync=new object();Action<string> log=s=>{lock(sync)File.AppendAllText(logfile,DateTime.Now.ToString("HH:mm:ss")+" "+s+Environment.NewLine,Encoding.UTF8);};
  bool written=false;
  try{
   progress.Report=log;log("X-MEP Publish · "+typeof(Output).Module.ModuleVersionId);
   int daDon=DonQA.Chay(Distribution.Home,DateTime.Now);
   if(daDon>0)log("CLEAN "+daDon+" thư mục QA cũ hơn "+DonQA.SoNgayGiu+" ngày");
   log(d.Title+" | "+j.Date+" | "+j.Caption+" | "+j.PdfSetup+" | "+j.DwgSetup);
   log("MODE "+(j.Update?"WRITE_AND_VERIFY":"KEEP_EXISTING")+" count="+j.Items.Count+" PDF="+j.PDF+" DWG="+j.DWG+" prepare="+j.Prepare+" preview="+j.Preview);
   TraceFrames(j,"BEFORE",log);
   if(!j.Update)log("STAMP SKIPPED · Giữ nguyên khung tên. Không ghi vào Revit.");
   if(!string.IsNullOrEmpty(j.Warnings))log(j.Warnings);var jobs=new Dictionary<string,List<Row>>(StringComparer.OrdinalIgnoreCase);
   var export=j.PDF||j.DWG;
   string target="",stage="";
   Require(j.Items.Count>0&&j.Items.Select(r=>r.Sheet.Id).Distinct().Count()==j.Items.Count,"Danh sách rỗng hoặc trùng Sheet.");
   if(export){
    Require(j.Preview||j.Prepare||Directory.Exists(j.Folder),"Chọn thư mục đích có sẵn.");
    if(j.DWG){
     Pack76.Check();
     if(j.MergeDwg){
      foreach(var r in j.Items)DwgPack.Paper(r);
     Require(File.Exists(DwgPack.Cad)&&File.Exists(DwgPack.Plugin),"Thiếu AutoCAD Core Console hoặc XEnterprise.Mep.Layout.");
     Require(DwgPack.Plugin.All(c=>c<128),"Thư mục bộ gộp DWG cần ký tự không dấu.");
     }
     using(var opt=DwgOptions(d,j.DwgSetup))
     using(var table=opt.GetExportLayerTable())Require(opt.MergedViews&&HasLayers(j.DwgSetup,opt,table.Count),"Mẫu DWG tách Xref hoặc thiếu Layer. Giữ nguyên thiết lập Revit.");
    }
    if(j.PDF&&j.PdfSetup!=null)Require(ExportPDFSettings.ListNames(d).Contains(j.PdfSetup),"Không tìm thấy mẫu PDF.");
    target=j.Preview?Path.Combine(tmp,"XEM_THU"):j.Prepare?Path.Combine(tmp,"KetQua"):outputFolder;
    foreach(var g in j.Items.GroupBy(x=>x.Group)){
     var r=g.First();
     foreach(var kind in new[]{j.PDF?"PDF":"",j.DWG?"DWG":""}.Where(k=>k!="")){
      foreach(var part in Distribution.Parts(g,kind,j.MergeDwg)){
      var relative=Distribution.Leaf(j.Items,part[0],kind,j.MergeDwg);
      Require(!jobs.ContainsKey(relative),"Trùng đường dẫn "+relative);
      Require(Path.Combine(target,relative).Length<235,"Đường dẫn quá dài.");
      jobs.Add(relative,part);
      log(relative+"\n"+string.Join("\n",part.Select((row,i)=>(i+1)+" | "+row)));
      }
     }
    }
    Require(jobs.Count==j.FileCount,"Số tệp không khớp danh sách.");
    foreach(var r in j.Items)Require(r.Sheet.CanBePrinted&&r.Blocks.Count>0,r+" · Thiếu khung tên hoặc không thể in.");

    Require(tmp.Length<190,"Thư mục làm việc quá dài. Chọn đường dẫn ngắn hơn.");
    stage=Dir(j.Preview?target:Path.Combine(tmp,"KetQua"));
   }
   j.Work=tmp;
   progress.Step();
   if(export&&!j.Preview){
    progress.Stage("Kiểm tra thông tin bộ bản vẽ",j.Items.Count+" Sheet");
    if(VerifiedSet.TryStage(d,j,jobs,stage,log,out var notes)){
     if(j.Update){Stamp.Verify(j);TraceFrames(j,"VERIFIED_REUSE",log);log("STAMP VERIFIED REUSE "+j.Items.Count+"/"+j.Items.Count);}
     progress.Reused=true;
     progress.ReuseChecked();
     progress.Stage("Chuyển bộ đã kiểm tra",target);
     if(!j.Prepare)Distribution.Deliver(stage,target,jobs.Keys,progress.Delivery,()=>VerifiedSet.VerifyCopies(target));
     else progress.Delivery.Commit();
     log("TIME "+elapsed.Elapsed.TotalMilliseconds.ToString("F0")+" ms "+(elapsed.Elapsed.TotalSeconds<=20?"<=20s":">20s"));
     log((j.Prepare?"PREPARED ":"PUBLISHED ")+target+" "+elapsed.Elapsed);progress.Success();
     if(j.Prepare)return "Đã chuẩn bị sẵn · không thay đổi. Chưa xuất tệp."+notes;
     return (notes.Length>0||!string.IsNullOrEmpty(j.Warnings)?"Đã xuất kèm cảnh báo":"Đã xuất")+" · "+jobs.Count+" tệp\n"+target+
       "\nĐã đối chiếu bộ không đổi. "+(j.Update?"Ngày và Rev đã khớp.":"Không sửa dự án.")+notes;
    }
   }
   if(j.Update&&j.Changes==null){
    progress.Delivery.Check();
    log("STAMP START");
    progress.Stage("Ghi ngày và Rev vào khung tên",j.Date+"   ·   "+j.Caption);
    Stamp.Apply(d,j,log);written=true;log("COMMIT OK");Stamp.Verify(j);TraceFrames(j,"VERIFIED",log);
    log("STAMP VERIFIED "+j.Items.Count+"/"+j.Items.Count);progress.Step();
   }
   if(j.Update&&j.Changes!=null){Stamp.Verify(j);TraceFrames(j,"VERIFIED_UNCHANGED",log);log("STAMP UNCHANGED "+j.Items.Count+"/"+j.Items.Count);progress.Step();}
   string note=written?"Đã ghi và đọc lại "+j.Items.Count+" Sheet. Chưa lưu hoặc đồng bộ.":"Không sửa dự án.";
   if(export&&j.Paper!=PrintSpec.Native)note+="\n"+j.Paper+" · In vừa trang, không đo tỷ lệ trên bản in.";
   if(!export){progress.Delivery.Commit();progress.Success();return note+"\n"+logfile;}
   var failures=new List<string>();int count=0;
   Task active=null;string activeName=null;
   int dwgIndex=0;
   using var pack=new Pack76(tmp,log,j.Paper,j.BlackLines);
   log("PAPER "+j.Paper+(j.Paper==PrintSpec.Native?"":j.BlackLines?" BLACK":" COLOR"));
   using(var native=j.DWG&&!j.MergeDwg?DwgOptions(d,j.DwgSetup):null){
   void Fail(string name,Exception ex){
    log("FAIL "+name+" "+ex);failures.Add(Path.GetFileName(name)+" · "+ex.Message.Split('\r','\n')[0]);
   }
   void Finish(){
    if(active==null)return;
    if(!active.IsCompleted)progress.Stage("Kiểm tra Layout DWG",Path.GetFileName(activeName));
    try{active.GetAwaiter().GetResult();}catch(Exception ex){Fail(activeName,ex);}
    finally{active=null;}
   }
   try{
    // Group the two formats together so the separate CAD process can overlap PDF generation.
    foreach(var pair in jobs.OrderBy(p=>p.Key.EndsWith(".dwg")?0:1).GroupBy(p=>p.Value[0].Group).SelectMany(g=>g)){
     if(failures.Count>0)break;
     progress.Delivery.Check();
     bool isPdf=pair.Key.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase);
     if(!isPdf)Finish();
     string name=pair.Key;
     try{
      var path=Path.Combine(stage,name);Dir(Path.GetDirectoryName(path));
      var work=Dir(Path.Combine(tmp,"Run"+(++count)));
      var timer=Stopwatch.StartNew();
      log("START "+name);
      void Done(){
       if(isPdf)Require(new FileInfo(path).Length>0,"Tệp rỗng");
       progress.Step();log((isPdf?"OK ":"STAGED ")+name+" "+timer.Elapsed.TotalSeconds.ToString("F1")+" s");
      }
      if(isPdf){
       progress.Stage("Xuất PDF   ·   "+pair.Value.Count+" trang",Path.GetFileName(path));
       PdfSmart(d,pair.Value,j,work,path,name,log);Done();
      }
      else if(!j.MergeDwg){
       var row=pair.Value.Single();
       progress.Stage("Xuất DWG   ·   "+(++dwgIndex)+"/"+j.Items.Count,row.Sheet.SheetNumber);
       SingleDwg(d,row,j,work,path,name,native,log,pack);Done();
      }else{
       var merge=Dwg(d,pair.Value,j,work,path,name,log,progress,pack);
       if(!merge.IsCompleted){
        activeName=name;
        active=merge.ContinueWith(task=>{task.GetAwaiter().GetResult();Done();},TaskScheduler.Default);
       }else {merge.GetAwaiter().GetResult();Done();}
      }
     }catch(OperationCanceledException){throw;}
     catch(Exception ex){Fail(name,ex);}
    }
   }finally{Finish();}
   }
   if(failures.Count>0)return "Chưa phát hành · "+failures.Count+"/"+jobs.Count+" tệp lỗi.\n"+string.Join("\n",failures.Take(6))+"\n"+note+"\nTệp đã tạo và nhật ký nằm tại "+tmp;
   progress.Delivery.Check();
   pack.Complete(progress);
   foreach(var item in jobs.Keys.Where(x=>x.EndsWith(".dwg",StringComparison.OrdinalIgnoreCase))){
    var output=Path.Combine(stage,item);
    Require(File.Exists(output)&&new FileInfo(output).Length>4096,"DWG chưa hoàn tất "+item);
   }
   progress.Stage("Đối chiếu kết quả",jobs.Count+" tệp");
   if(j.Update)Stamp.Verify(j);
   var reports=Directory.GetDirectories(tmp,"Run*").Select(p=>Path.Combine(p,"LayerWarnings.txt")).Where(File.Exists).ToArray();
   if(reports.Length>0)note+="\nCó cảnh báo Layer khi kiểm tra bản gộp. Xem LayerWarnings.txt trong thư mục chạy tại "+tmp;
   if(j.PDF&&(j.Changes?.ScaleWarning==true||Directory.EnumerateFiles(tmp,"TyLe.txt",SearchOption.AllDirectories).Any())){
    if(!File.Exists(Path.Combine(tmp,"TyLe.txt")))File.WriteAllText(Path.Combine(tmp,"TyLe.txt"),"Kiểm tra tỷ lệ mẫu PDF.");
    note+="\nMẫu PDF chưa bảo đảm in đúng tỷ lệ. Xem cảnh báo trước khi phát hành.";
   }
   progress.Step();progress.Stage(j.Prepare?"Kiểm tra bộ đã chuẩn bị":j.Preview?"Hoàn tất bản xem thử":"Chuyển tệp vào thư mục xuất",target);
   if(!j.Preview&&!j.Prepare)Distribution.Deliver(stage,target,jobs.Keys,progress.Delivery);
   else{
    progress.Stage("Đối chiếu tệp phát hành",jobs.Count+" tệp bản vẽ");
    Distribution.VerifyDelivery(stage,target,jobs.Keys);
    progress.Delivery.Commit();
   }
   if(!j.Preview)VerifiedSet.Remember(d,j,stage,jobs.Keys,reports.Length>0,j.PDF&&File.Exists(Path.Combine(tmp,"TyLe.txt")),log);
   if(j.Prepare)Require(VerifiedSet.Matches(d,j,jobs.Keys),"Bộ này chưa đủ điều kiện chuẩn bị. Kiểm tra nhật ký.");
   log("TIME "+elapsed.Elapsed.TotalMilliseconds.ToString("F0")+" ms "+(elapsed.Elapsed.TotalSeconds<=20?"<=20s":">20s"));
   log((j.Prepare?"PREPARED ":"PUBLISHED ")+target+" "+elapsed.Elapsed);progress.Success();
   if(j.Prepare)return "Đã chuẩn bị "+jobs.Count+" tệp. Mở Phát hành và chọn lại bộ đã chuẩn bị. Chưa xuất tệp.\n"+note;
   return (j.Preview?"Xem thử theo khung tên hiện tại":reports.Length>0||!string.IsNullOrEmpty(j.Warnings)?"Đã xuất kèm cảnh báo":"Đã xuất")+" · "+jobs.Count+" tệp\n"+target+"\n"+note;
  }catch(Exception e){log(e.ToString());throw new Exception((written?"Đã ghi khung tên. Chưa phát hành.\n":"")+e.Message+"\n"+logfile);}
 }
}
}
