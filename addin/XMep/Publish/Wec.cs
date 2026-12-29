using Autodesk.Revit.DB;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
public static class Wec {
 static readonly string[] Templates={"A3 TH1B_MVAC","A3 TH1B","A3 MG2_MVAC","A3 MG2"};
 const string Suffix="_XMEP_REV_";
 public const string Mode="WEC · REVISION + lịch sử";
 static string BaseName(string name)=>Templates.FirstOrDefault(k=>name==k||name.StartsWith(k+Suffix,StringComparison.Ordinal));
 public static bool Match(string name)=>BaseName(name)!=null;
 internal static string Code(string raw){
  var value=(raw??"").Trim();
  return value=="0"?"00":value;
 }
 internal static bool FixedFirst(Row r)=>r.Blocks.Count==1&&BaseName(r.Blocks[0].Symbol.FamilyName)=="A3 TH1B";
 static string Name(string stem,string rev)=>stem+Suffix+Token(rev);
 static void CheckRow(Row r){
  Require(r.Blocks.Count==1&&Match(r.Blocks.Single().Symbol.FamilyName),r+" · Cần đúng một khung WEC hỗ trợ REVISION.");
 }
 static Parameter Param(Row r,string name){
  var p=r.Sheet.GetParameters(name).SingleOrDefault();
  Require(p!=null&&p.StorageType==StorageType.String&&!p.IsReadOnly,r+" · Thiếu hoặc khóa "+name);return p;
 }
 static int Slot(Row r,Job j,bool write){
  int last=0,found=0;
  for(int i=1;i<=4;i++){
   string rev=Param(r,"Rev0"+i).AsString(),date=Param(r,"Data "+i).AsString();
   if(string.IsNullOrWhiteSpace(rev)&&string.IsNullOrWhiteSpace(date))continue;
   Require(!string.IsNullOrWhiteSpace(rev),r+" · Lịch sử dòng "+i+" thiếu Rev.");
   Require(!string.IsNullOrWhiteSpace(date),r+" · Lịch sử dòng "+i+" có Rev "+rev+" nhưng thiếu ngày. Giữ nguyên dòng này.");
   Require(last==i-1,r+" · Lịch sử bị ngắt trước dòng "+i+".");
   if(Code(rev)==j.Rev){Require(found==0,r+" · Trùng Rev");found=i;}last=i;
  }
  if(FixedFirst(r)&&last>0&&(last!=1||found!=1))
   throw new InvalidOperationException(r.Sheet.SheetNumber.Split('-').Last()+" dùng A3 TH1B chỉ in được một dòng. Giữ lịch sử cũ. Cần khung hỗ trợ nhiều lần trình để ghi Rev "+j.Rev+".");
  if(found!=0){Require(found==last,r+" · Không ghi đè lịch sử cũ.");return found;}
  Require(write,r+" · Không tìm thấy Rev đã ghi.");Require(last<4,r+" · Đã đủ 4 dòng lịch sử Rev. Không ghi đè.");return last+1;
 }
 public static void Verify(Job j){
  foreach(var r in j.Items){
   CheckRow(r);int i=Slot(r,j,false);
   Require((Templates.Contains(r.Blocks[0].Symbol.FamilyName)||r.Blocks[0].Symbol.FamilyName==Name(BaseName(r.Blocks[0].Symbol.FamilyName),j.Rev))&&Param(r,"REV").AsString()==j.Rev&&Param(r,"Rev0"+i).AsString()==j.Rev&&Param(r,"Data "+i).AsString()==j.Date&&r.Sheet.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE).AsString()==j.Date&&r.Blocks[0].get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE).AsString()==j.Date,r+" · Sai ngày hoặc Rev");
  }
 }
 static void Put(Parameter p,string value){
  if(p.AsString()!=value)Require(p.Set(value),"Không ghi được "+p.Definition.Name);
 }
 static TextNote FindNote(Document fd){
  var texts=new FilteredElementCollector(fd).OfClass(typeof(TextNote)).Cast<TextNote>().ToList();
  var labels=texts.Where(x=>string.Equals(x.Text.Trim(),"REVISION",StringComparison.OrdinalIgnoreCase)).ToArray();
  Require(labels.Length==1,"Không xác định được một nhãn REVISION duy nhất.");
  var anchor=labels[0].Coord;
  var hits=texts.Where(x=>System.Text.RegularExpressions.Regex.IsMatch(x.Text.Trim(),@"^[A-Za-z0-9]{1,3}$")&&Math.Abs(x.Coord.X-anchor.X)*304.8<0.5&&Math.Abs((anchor.Y-x.Coord.Y)*304.8-2.354)<0.5).ToArray();
  Require(hits.Length==1,"Không xác định được đúng một mã ngay dưới REVISION trên "+fd.Title+".");
  return hits[0];
 }
 // A3 TH1B has a fixed first-row number with its date bound to the issue date.
 static TextNote FirstNote(Document fd){
  var texts=new FilteredElementCollector(fd).OfClass(typeof(TextNote)).Cast<TextNote>().ToList();
  var labels=texts.Where(x=>string.Equals(x.Text.Trim(),"REV",StringComparison.OrdinalIgnoreCase)).ToArray();
  Require(labels.Length==1,"Không xác định được cột REV trên khung "+fd.Title+".");
  var p=labels[0].Coord;
  var hits=texts.Where(x=>System.Text.RegularExpressions.Regex.IsMatch(x.Text.Trim(),@"^[A-Za-z0-9]{1,3}$")&&Math.Abs(x.Coord.X-p.X)*304.8<0.5&&Math.Abs((p.Y-x.Coord.Y)*304.8-4.062)<0.5).ToArray();
  Require(hits.Length==1,"Không xác định được mã ở dòng đầu trên khung "+fd.Title+".");
  return hits[0];
 }
 internal static string Read(Family family){
  Require(family.IsEditable,"Không đọc được khung "+family.Name);
  var copy=family.Document.EditFamily(family);
  try{var text=FindNote(copy).Text.Trim();if(BaseName(family.Name)=="A3 TH1B")Require(FirstNote(copy).Text.Trim()==text,"Hai ô Rev trên khung "+family.Name+" khác nhau. Kiểm tra khung trước khi ghi.");return text;}finally{copy.Close(false);}
 }
 static void Assign(Document fd,TextNote note,string assign){
  using(var tx=new Transaction(fd,"X-MEP · Tạo bản khung riêng")){
   tx.Start();note.Text=assign;Require(tx.Commit()==TransactionStatus.Committed&&note.Text.Trim()==assign,"Không sửa được ô REVISION.");
  }
 }
 public static void Apply(Document d,Job j,Action<string> log,bool checkOnly=false){
  Require(!d.IsModifiable&&!d.IsReadOnly&&j.Items.Count>0,"Dự án bị khóa.");
  Require(System.Text.RegularExpressions.Regex.IsMatch(j.Rev,@"^[A-Za-z0-9]{1,3}$"),"Rev cần 1–3 ký tự chữ hoặc số.");
  foreach(var r in j.Items){
   CheckRow(r);Slot(r,j,true);Param(r,"REV");
   var p=r.Sheet.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE);
   Require(p!=null&&!p.IsReadOnly&&p.StorageType==StorageType.String,r+" · Không thể ghi ngày trình.");
  }
  var symbols=new FilteredElementCollector(d).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_TitleBlocks).Cast<FamilySymbol>().ToList();
  var targets=new Dictionary<string,FamilySymbol>();
  var paths=new Dictionary<string,string>();
  foreach(var entries in j.Items.GroupBy(r=>BaseName(r.Blocks[0].Symbol.FamilyName))){
   var stem=entries.Key;var tag=Name(stem,j.Rev);
   var candidates=symbols.Where(s=>s.FamilyName==tag).ToList();
   Require(candidates.Count<=1,"Trùng loại khung "+tag);
   var variant=candidates.SingleOrDefault();
   var seed=variant??symbols.SingleOrDefault(s=>s.FamilyName==stem)??entries.First().Blocks[0].Symbol;
   Require(seed.Family.GetFamilySymbolIds().Count==1&&seed.Family.IsEditable,"Khung cần kiểm tra thủ công "+seed.FamilyName);
   if(checkOnly)continue;
   var fd=d.EditFamily(seed.Family);
   try{
    var note=FindNote(fd);
    var top=stem=="A3 TH1B"?FirstNote(fd):null;
    if(note.Text.Trim()==j.Rev&&(top==null||top.Text.Trim()==j.Rev))targets.Add(stem,seed);
    else{
     Require(variant==null,"Khung "+tag+" đã tồn tại nhưng ô REVISION khác "+j.Rev+".");
     Assign(fd,note,j.Rev);
     if(top!=null){Assign(fd,top,j.Rev);Require(FirstNote(fd).Text.Trim()==j.Rev,"Sai Rev trên dòng đầu của khung.");}
     var dir=Path.Combine(j.Work??Path.GetDirectoryName(typeof(Wec).Assembly.Location),"Frame_"+Guid.NewGuid().ToString("N").Substring(0,9));
     Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"00_DOC_TRUOC.txt"),"X-MEP · Khung riêng theo Rev. Giữ nguyên family nguồn.");
     var path=Path.Combine(dir,tag+".rfa");fd.SaveAs(path);paths.Add(stem,path);
    }
    log("Khung "+stem+" · "+entries.Count()+" Sheet · REVISION "+j.Rev+" · "+j.Date);
   }finally{fd.Close(false);}
  }
  if(checkOnly)return;
  using(var group=new TransactionGroup(d,"X-MEP · Khung WEC")){
   group.Start();
   using(var tr=new Transaction(d,"Cập nhật ngày và Rev")){
    tr.Start();
    foreach(var pair in paths){
     Family f=null;
     var expected=Name(pair.Key,j.Rev);
     for(int attempt=0;attempt<2;attempt++){
      using(var probe=new SubTransaction(d)){
       Require(probe.Start()==TransactionStatus.Started,"Không mở được bước kiểm tra khung tên.");
       bool loaded=d.LoadFamily(pair.Value,out f);
       if(loaded&&f!=null&&f.Name==expected&&f.GetFamilySymbolIds().Count==1){
        Require(probe.Commit()==TransactionStatus.Committed,"Không xác nhận được khung "+expected);
        break;
       }
       log("Không nhận được đúng khung "+expected+" · lần "+(attempt+1)+" · LoadFamily="+loaded+" · "+(f?.Name??"trống"));
       Require(probe.RollBack()==TransactionStatus.RolledBack,"Không hoàn tác được lần thử nạp khung.");
       f=null;
      }
      if(attempt==0)d.Regenerate();
     }
     Require(f!=null,"Không nạp được "+expected+" sau hai lần. Chưa ghi ngày hoặc Rev.");
     targets.Add(pair.Key,(FamilySymbol)d.GetElement(f.GetFamilySymbolIds().Single()));
    }
    foreach(var symbol in targets.Values)if(!symbol.IsActive)symbol.Activate();
    foreach(var r in j.Items){
     int slot=Slot(r,j,true);var b=r.Blocks[0];var symbol=targets[BaseName(b.Symbol.FamilyName)];
     if(b.Symbol.Id!=symbol.Id)b.Symbol=symbol;
     Put(r.Sheet.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE),j.Date);
     Put(Param(r,"REV"),j.Rev);Put(Param(r,"Rev0"+slot),j.Rev);Put(Param(r,"Data "+slot),j.Date);
    }
    Require(tr.Commit()==TransactionStatus.Committed,"Ghi không thành công.");
   }
   foreach(var r in j.Items){
    var b=r.Blocks[0];Require(b.Symbol.Id==targets[BaseName(b.Symbol.FamilyName)].Id,r+" · Khung không đúng loại.");
   }
   Verify(j);Require(group.Assimilate()==TransactionStatus.Committed,"Không xác nhận được giao dịch.");
  }
 }
}
}
