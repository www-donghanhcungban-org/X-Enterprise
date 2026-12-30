using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
 internal static class Distribution {
  internal static string Home=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"X-Enterprise","MEP","Publish");
  internal static string FileStem(IEnumerable<Row> set){
   var rows=set.ToArray();
   var codes=rows.Select(t=>Regex.Replace(t.Sheet.SheetNumber.Trim(),@"\.[0-9]+$","")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
   Require(codes.Count==1,"Khác mã bộ trong cùng nhóm. Chọn các Sheet cùng mã trước dấu chấm.");
   string code=Token(codes[0]);
   var row=rows[0];
   string system=row.SystemName.Replace('_',' ').Trim();
   string floor=int.TryParse(row.Floor,out var n)?n.ToString():Token(row.Floor);
   var titles=new List<string>();
   foreach(var r in rows){
    var m=Regex.Match(Regex.Replace(r.Sheet.Name.Trim(),@"\s+"," "),@"(?i)^MẶT BẰNG\s+(?:CHIA ZONE\s+)?(?<sys>.+?)\s+TẦNG\s+0*"+Regex.Escape(floor)+@"\b");
    if(!m.Success)continue;
    var part=m.Groups["sys"].Value.Trim();
    if(part.StartsWith("TỔNG",StringComparison.OrdinalIgnoreCase))continue;
    titles.Add(part);
   }
   var pick=titles.GroupBy(x=>x,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key.Length).FirstOrDefault();
   if(pick!=null)system=pick.Key;
   else if(system.Equals("DUCT",StringComparison.OrdinalIgnoreCase))system="ỐNG GIÓ";
   system=string.Join(" ",system.Split(Path.GetInvalidFileNameChars(),StringSplitOptions.RemoveEmptyEntries)).Trim();
   Require(system.Length>0,"Thiếu tên hệ trong nhóm Sheet.");
   return code+" - "+Regex.Replace(system,@"\s+"," ")+" TẦNG "+floor;
  }
  internal static string SheetStem(Row row){
   string Part(string text)=>Regex.Replace(string.Join(" ",(text??"").Split(Path.GetInvalidFileNameChars(),StringSplitOptions.RemoveEmptyEntries)),@"\s+"," ").Trim().TrimEnd('.', ' ');
   var code=Part(row.Sheet.SheetNumber);var label=Part(row.Sheet.Name);
   Require(code.Length>0&&label.Length>0,"Thiếu mã hoặc tên Sheet hợp lệ.");
   var name=code+" - "+label;
   Require(!Regex.IsMatch(name,@"(?i)^(CON|AUX|PRN|NUL|LPT\d|COM\d)\."),"Tên Sheet trùng tên dành riêng của Windows.");
   return name;
  }
  internal static IEnumerable<List<Row>> Parts(IEnumerable<Row> group,string kind,bool merge){
   if(kind=="DWG"&&!merge){foreach(var row in group)yield return new List<Row>{row};}
   else yield return group.ToList();
  }
  internal static string Leaf(IEnumerable<Row> selection,Row r,string kind,bool merge){
   Require(kind=="PDF"||kind=="DWG","Định dạng không hợp lệ.");
   var file=(kind=="DWG"&&!merge?SheetStem(r):FileStem(selection.Where(x=>x.Group==r.Group)))+"."+kind.ToLowerInvariant();
   return selection.Any(x=>!string.Equals(x.FloorKey,r.FloorKey,StringComparison.OrdinalIgnoreCase))?
    Path.Combine(kind,Token(r.Block),"TANG_"+Token(r.Floor),file):Path.Combine(kind,file);
  }
  internal static bool Asset(string path)=>new[]{".jpg",".jpeg",".png",".bmp",".tif",".tiff"}.Contains(Path.GetExtension(path).ToLowerInvariant());
  internal static void SafePath(string root,string leaf){
   var prefix=Path.GetFullPath(root).TrimEnd('\\')+"\\";
   Require(!Path.IsPathRooted(leaf)&&Path.GetFullPath(Path.Combine(root,leaf)).StartsWith(prefix,StringComparison.OrdinalIgnoreCase),"Đường dẫn nằm ngoài thư mục chọn.");
   string current=root;
   foreach(var part in leaf.Split('\\')){
    Require(part!="."&&part!=".."&&part.Length>0,"Đường dẫn không hợp lệ.");
    current=Path.Combine(current,part);
    if(File.Exists(current)||Directory.Exists(current))Require((File.GetAttributes(current)&FileAttributes.ReparsePoint)==0,"Đường dẫn liên kết: "+current);
   }
  }
  internal static List<string> Inputs(string stage,IEnumerable<string> names){
   var files=names.ToList();
   Require(files.Distinct(StringComparer.OrdinalIgnoreCase).Count()==files.Count,"Trùng tên tệp phát hành.");
   Require(files.All(leaf=>leaf.EndsWith(".dwg",StringComparison.OrdinalIgnoreCase)||leaf.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)),"Danh sách phát hành chỉ nhận DWG và PDF.");
   return files;
  }
  internal static void VerifyDelivery(string stage,string target,IEnumerable<string> names){
   foreach(var leaf in Inputs(stage,names)){
    SafePath(target,leaf);
    var path=Path.Combine(target,leaf);
    Require(File.Exists(path)&&new FileInfo(path).Length>0,"Thiếu tệp "+leaf);
    if(stage!=target)Require(VerifiedSet.Hash(path)==VerifiedSet.Hash(Path.Combine(stage,leaf)),"Nội dung đích khác bản xuất "+leaf);
   }
  }
  public static void Deliver(string stage,string target,IEnumerable<string> names,DeliveryControl control=null,Action verify=null){
   control=control??new DeliveryControl();
   var inputs=Inputs(stage,names);
   Require(inputs.Count>0&&Directory.Exists(target),"Thư mục đích không còn tồn tại.");
   var pending=new List<string>();
   foreach(var leaf in inputs){
    SafePath(stage,leaf);SafePath(target,leaf);
    var src=Path.Combine(stage,leaf);var dst=Path.Combine(target,leaf);
    Require(File.Exists(src)&&new FileInfo(src).Length>0,"Thiếu hoặc rỗng: "+leaf);
    Require(!Directory.Exists(dst),"Trùng thư mục: "+leaf);
    Require(!File.Exists(dst),"Đã có tệp cùng tên "+leaf);
    pending.Add(leaf);
   }
   DeliveryBatch.Copy(stage,target,pending,control.Check,()=>{
    VerifyDelivery(stage,target,pending);
    verify?.Invoke();
   },control.Commit);
  }
 }
}
