using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Storage;
namespace XMEP.Issue {
public static class Pdf {
 static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op){for(int i=0;op.Status==Windows.Foundation.AsyncStatus.Started;i++){if(i>3000) throw new TimeoutException();System.Threading.Thread.Sleep(10);}return op.GetResults();}
 public static void Verify(string path,int expected,string paper=PrintSpec.Native){
   Task.Run(()=>{
    var file=Wait(StorageFile.GetFileFromPathAsync(path));
    var doc=Wait(PdfDocument.LoadFromFileAsync(file));
    Rules.Require(doc.PageCount==expected&&expected>0,"Sai số trang PDF: "+doc.PageCount+"/"+expected);
    for(uint i=0;i<doc.PageCount;i++)using(var page=doc.GetPage(i)){
      Rules.Require(page.Size.Width>0&&page.Size.Height>0,"Trang lỗi "+(i+1));
      if(paper!=PrintSpec.Native)
       Rules.Require(PrintSpec.Matches(paper,page.Size.Width*25.4/96,page.Size.Height*25.4/96),"Trang "+(i+1)+" sai khổ "+paper);
    }
   }).GetAwaiter().GetResult();
 }
}
}
