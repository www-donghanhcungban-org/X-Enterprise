using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
 public static class DwgPack{
  public const string Cad=@"C:\Program Files\Autodesk\AutoCAD 2026\accoreconsole.exe";
  public static readonly string Plugin=Path.Combine(Path.GetDirectoryName(typeof(DwgPack).Assembly.Location),"XEnterprise.Mep.Layout.dll");
  // Khổ của bản vẽ đầu ra chỉ lấy từ khung tên của chính Sheet.
  internal static string Paper(Row r){
   Require(r.Blocks.Count==1,r.Sheet.SheetNumber+" · Cần đúng một khung tên để xác định khổ DWG.");
   var b=r.Blocks[0];
   double w=(b.get_Parameter(Autodesk.Revit.DB.BuiltInParameter.SHEET_WIDTH)?.AsDouble()??0)*304.8;
   double h=(b.get_Parameter(Autodesk.Revit.DB.BuiltInParameter.SHEET_HEIGHT)?.AsDouble()??0)*304.8;
   int[] dims={1189,841,594,420,297,210,148};
   for(int i=0;i<dims.Length-1;i++){
    int x=w>=h?dims[i]:dims[i+1],y=w>=h?dims[i+1]:dims[i];
    if(Math.Abs(w-x)<=1.0&&Math.Abs(h-y)<=1.0)return "A"+i+"|"+x+"|"+y;
   }
   throw new InvalidOperationException(r.Sheet.SheetNumber+" · Chưa ghép được khổ DWG "+w.ToString("0.##")+" × "+h.ToString("0.##")+" mm với giấy ISO. Kiểm tra khung tên.");
  }
  internal static readonly string RevitPid=Pid();
  // Báo dừng trong tiến trình, vì ghi Abort.txt có thể hỏng (đĩa đầy, tệp bị giữ).
  internal static volatile bool DaBoXuat;
  static string Pid(){using(var p=Process.GetCurrentProcess())return p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);}
  static void Folder(string path){
   if(Directory.Exists(path))return;
   Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"00_DOC_TRUOC.txt"),"X-MEP · Dữ liệu hỗ trợ bản vẽ DWG",Encoding.UTF8);
  }
  static void CopyAsset(string path,string target){
   Folder(target);
   var file=Path.Combine(target,Path.GetFileName(path));
   if(File.Exists(file))Require(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(file)),"Hai hình khác nhau cùng tên: "+file);
   else File.Copy(path,file);
  }
  internal static void PrepareImages(string tmp,string dest){
   var assets=Directory.GetFiles(tmp).Where(x=>new[]{".jpg",".jpeg",".png",".bmp",".tif",".tiff"}.Contains(Path.GetExtension(x).ToLowerInvariant())).ToArray();
   foreach(var img in assets)CopyAsset(img,Path.Combine(dest,"Images"));
  }
  public static void Merge(string tmp,string file,string[] names,string date,string rev){
   Require(names.Length>0&&names.Distinct().Count()==names.Length,"Danh sách bản vẽ trùng hoặc rỗng.");
   File.WriteAllLines(Path.Combine(tmp,"Sheets.txt"),names,Encoding.UTF8);
   File.WriteAllLines(Path.Combine(tmp,"ExpectedRev.txt"),new[]{date,rev},Encoding.UTF8);
   void RunCore(bool finish,bool paper=false){
   var script=Path.Combine(tmp,paper?"Paper.scr":finish?"Finish.scr":"Merge.scr");string key=Guid.NewGuid().ToString("N").Substring(0,8);
   Require(Plugin.All(c=>c<128),"Đường dẫn bộ gộp cần ký tự không dấu.");
   File.WriteAllText(script,"_.NETLOAD\n\""+Plugin.Replace('\\','/')+"\"\n"+(paper?"XMEPPAPER929":finish?"XMEPFINISH929":"XMEPMERGE929")+"\n_.QUIT\n_Yes\n",Encoding.ASCII);
   var profile=Path.Combine(tmp,"CAD_"+key);Folder(profile);
   var si=new ProcessStartInfo(Cad,"/i \""+Path.Combine(tmp,paper?"Base.dwg":finish?"Result.dwg":"001.dwg")+"\" /s \""+script+"\" /isolate XMEP_"+key+" \""+profile+"\""){
    RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,WorkingDirectory=tmp,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
   si.EnvironmentVariables[ChoRevit.Bien]=RevitPid;si.EnvironmentVariables["TEMP"]=tmp;si.EnvironmentVariables["TMP"]=tmp;
   using(var proc=Process.Start(si)){
    proc.StandardInput.Close();using(var logs=File.Create(Path.Combine(tmp,"CAD_"+key+".log")))using(var errs=File.Create(Path.Combine(tmp,"CAD_"+key+".err"))){var oa=proc.StandardOutput.BaseStream.CopyToAsync(logs);var ea=proc.StandardError.BaseStream.CopyToAsync(errs);
    try{proc.PriorityClass=ProcessPriorityClass.Idle;}catch(InvalidOperationException){}
    var han=new HanTienDo(TimeSpan.FromMinutes(8));var luc=Stopwatch.StartNew();
    bool stream=!finish&&!paper&&File.Exists(Path.Combine(tmp,"Streaming.txt"));long nhip=0;
    while(!proc.WaitForExit(750)){
     int count=Directory.GetFiles(tmp,"*.ready").Length;
     // Còn chờ Revit xuất Sheet thì chưa tính hạn. Revit đã báo dừng thì AutoCAD phải tự thoát trong hạn.
     bool dangCho=HanTienDo.ChoSheet(stream,count,names.Length,DaBoXuat||File.Exists(Path.Combine(tmp,"Abort.txt")));
     if(han.QuaHan(dangCho?-(++nhip):count,luc.Elapsed)){proc.Kill();throw new TimeoutException("AutoCAD không phản hồi");}
    }
    oa.Wait();ea.Wait();}
    if(paper){
     var reportPath=Path.Combine(tmp,"PaperCheck.txt");
     Require(proc.ExitCode==0&&File.Exists(reportPath)&&File.ReadAllLines(reportPath).LastOrDefault()=="SUCCESS"&&File.Exists(Path.Combine(tmp,"PaperResult.dwg")),"Cần gộp lại Layout.");
     return;
    }
    if(finish){
     var log=Path.Combine(tmp,"Finish.txt");
     var lines=File.Exists(log)?File.ReadAllLines(log):new string[0];
     Require(proc.ExitCode==0&&lines.LastOrDefault()=="SUCCESS"&&File.Exists(Path.Combine(tmp,"CheckedResult.dwg")),
        lines.FirstOrDefault(z=>z.StartsWith("FAIL "))??"Chưa xác minh khổ giấy, ảnh và các khung nhìn.");
     return;
    }
    var status=Path.Combine(tmp,"Status.txt");
    Require(File.Exists(status),"AutoCAD chưa xác minh kết quả gộp");
    var report=File.ReadAllText(status);
    Require(proc.ExitCode==0&&report=="OK "+names.Length,"Gộp Layout · "+(report.Contains("eInvalidInput")?"Tên hoặc dữ liệu AutoCAD không hợp lệ":report.Split('\r','\n')[0]));
   }
   }
   if(File.Exists(Path.Combine(tmp,"PaperOnly.txt"))){
    try{RunCore(false,true);File.Move(Path.Combine(tmp,"PaperResult.dwg"),file);return;}
    catch(InvalidOperationException){if(File.Exists(Path.Combine(tmp,"Abort.txt")))throw;}
   }
   RunCore(false);
   RunCore(true);
   File.Move(Path.Combine(tmp,"CheckedResult.dwg"),file);
  }
 }
}
