using System;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.IO;
using System.Threading.Tasks;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
 // One isolated AutoCAD process per export. No Revit API objects enter the queue.
 internal sealed class Pack76 : IDisposable {
  readonly string root;
  readonly Action<string> log;
  Process cad;
  Task<int> process;
  int count;
  bool final;
  string At(string name)=>Path.Combine(root,name);
  readonly string paper;
  readonly bool black;
  internal Pack76(string folder,Action<string> trace,string selected,bool blackLines){root=folder;log=trace;paper=selected;black=blackLines;}
  internal static void Check(){
   Require(File.Exists(DwgPack.Cad)&&File.Exists(DwgPack.Plugin)&&DwgPack.Plugin.All(c=>c<128),
     "Cần AutoCAD Core Console và XEnterprise.Mep.Layout.dll để tạo DWG có logo bên trong.");
  }
  void Start(string first){
   Check();
   File.Copy(first,At("Start.dwg"));
   var id=Guid.NewGuid().ToString("N").Substring(0,10);
   var profile=At("CAD_"+id);Directory.CreateDirectory(profile);
   File.WriteAllText(Path.Combine(profile,"00_DOC_TRUOC.txt"),"Dữ liệu phiên CAD riêng của lượt xuất.");
   File.WriteAllText(At("Queue76.txt"),"X-MEP");
   File.WriteAllText(At("Frame.scr"),"_.NETLOAD\n\""+DwgPack.Plugin.Replace('\\','/')+"\"\nXMEPPACK76\n_.QUIT\n_Yes\n",Encoding.ASCII);
   var si=new ProcessStartInfo(DwgPack.Cad,"/i \""+At("Start.dwg")+"\" /s \""+At("Frame.scr")+"\" /isolate XMEP_"+id+" \""+profile+"\""){
    RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
   si.EnvironmentVariables[ChoRevit.Bien]=DwgPack.RevitPid;
   si.EnvironmentVariables["TEMP"]=si.EnvironmentVariables["TMP"]=root;
   cad=Process.Start(si);
   try{cad.PriorityClass=ProcessPriorityClass.Idle;}catch(InvalidOperationException){}
   cad.StandardInput.Close();
   process=Task.Run(async ()=>{
    using(var a=File.Create(At("FrameCad.log")))
    using(var b=File.Create(At("FrameCad.err"))){
     await Task.WhenAll(cad.StandardOutput.BaseStream.CopyToAsync(a),cad.StandardError.BaseStream.CopyToAsync(b)).ConfigureAwait(false);
    }
    cad.WaitForExit();return cad.ExitCode;
   });
  }
  string Failure(){
   string msg="AutoCAD chưa xác minh được logo trong DWG.";
   try{if(File.Exists(At("Pack76.log")))msg=File.ReadLines(At("Pack76.log")).LastOrDefault(x=>x.StartsWith("FAIL "))??msg;}catch(IOException){}
   return msg;
  }
  internal void Enqueue(string raw,string folder,string destination,int min){
   if(cad==null)Start(raw);
   if(process.IsCompleted)throw new InvalidOperationException(Failure());
   string next=At((++count)+".job");
   File.WriteAllLines(next+".part",new[]{raw,folder,destination,min.ToString(),paper,black.ToString()},Encoding.UTF8);
   File.Move(next+".part",next);
   log("CAD QUEUE "+count+" "+Path.GetFileName(destination));
  }
  internal void Complete(IssueProgress progress){
   if(cad==null)return;
   progress.Stage("Kiểm tra logo trong DWG",count+" tệp");
   File.WriteAllText(At("End76.txt"),count.ToString());
   var trace=At("Pack76.log");
   // Nhật ký dài thêm ở mỗi bước của từng DWG. Hàng đợi dài vẫn được chờ, chỉ dừng khi một bước đứng yên.
   var han=new HanTienDo(TimeSpan.FromMinutes(8));var luc=Stopwatch.StartNew();
   while(!process.Wait(750)){
    long moc=-1;
    try{using(var f=new FileStream(trace,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))moc=f.Length;}catch(IOException){}
    if(han.QuaHan(moc,luc.Elapsed))throw new TimeoutException("AutoCAD không phản hồi khi kiểm tra DWG.");
   }
   if(process.Result!=0||!File.Exists(trace)||File.ReadLines(trace).LastOrDefault()!="SUCCESS "+count)
     throw new InvalidOperationException(Failure());
   final=true;
   log("CAD OK "+count+" DWG · không liên kết ảnh ngoài");
  }
  public void Dispose(){
   if(cad==null)return;
   try{
    if(!final&&!cad.HasExited){
     File.WriteAllText(At("Abort76.txt"),"STOP");
     if(!cad.WaitForExit(3500))cad.Kill();
    }
   }catch(InvalidOperationException){}finally{cad.Dispose();}
  }
 }
}
