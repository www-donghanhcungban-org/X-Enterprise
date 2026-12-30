using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DB=Autodesk.Revit.DB;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
 partial class Window {
  static readonly Regex levelZone=new Regex(@"\b(TẦNG|ZONE)\s*0*(\d+)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  static string Value(DB.Element owner,string name){
   var a=owner.GetParameters(name);
   if(a.Count!=1)return "";
   return (a[0].AsString()??"").Trim();
  }
  readonly Dictionary<DB.ElementId,string> revByFamily=new Dictionary<DB.ElementId,string>();
  public void InvalidateIssuedInfo(){
   revByFamily.Clear();
   foreach(var row in rows){row.ReadField=null;row.InitialWec=false;row.CurrentRev=null;row.HistoryRev=null;row.RevConflict=false;row.RevProblem=null;}
   RefreshList();
  }
  string ReadTitle(DB.Family f){
   if(!revByFamily.TryGetValue(f.Id,out var value))revByFamily[f.Id]=value=Wec.Read(f);
   return value;
  }
  partial void LoadRevPreview(Row row){
   string field=revField.SelectedItem as string;
   if(field==null||dateField.SelectedItem==null||row.ReadField==field)return;
   row.ReadField=field;
   try{CompareTitle(null,new Job{DateField=(string)dateField.SelectedItem,RevField=field},row);}
   catch(Exception e){row.CurrentRev=null;row.ReadField=null;row.RevSource="Chưa đọc được thông tin Sheet · "+e.GetBaseException().Message;}
  }
  void CompareTitle(Checklist list,Job plan,Row r){
   bool preview=list==null;
   r.ReadField=plan.RevField;r.InitialWec=false;r.RevProblem=null;r.RevConflict=false;r.HistoryRev=null;
   r.RevSource="Thông số Sheet";
   var sh=r.Sheet;
   var date=string.Join(" / ",Stamp.Get(r,plan.DateField).Select(p=>p?.AsString()?.Trim()).Distinct());
   string rev="";
   if(plan.RevField==Stamp.Native){
    var id=sh.GetCurrentRevision();
    if(id!=null&&id!=DB.ElementId.InvalidElementId)rev=sh.GetRevisionNumberOnSheet(id);
    if(string.IsNullOrWhiteSpace(rev))rev=Value(sh,"REV");
   }else if(plan.RevField==Wec.Mode)rev=Wec.Code(Value(sh,"REV"));
   else rev=string.Join(" / ",Stamp.Get(r,plan.RevField).Select(p=>p?.AsString()?.Trim()).Distinct());
   var alerts=new List<string>();string lastRev="",lastDate="";
   bool gap=false;
   for(int i=1;i<=4;i++){
    var a=Value(sh,"Rev0"+i);if(plan.RevField==Wec.Mode)a=Wec.Code(a);var b=Value(sh,"Data "+i);
    if(a==""&&b==""){gap=true;continue;}
    if(gap||a==""||b==""){
     var msg=b==""?"Rev "+a+" thiếu ngày":a==""?"Thiếu Rev":"Lịch sử bị ngắt";
     alerts.Add("Lịch sử dòng "+i+" · "+msg);
     if(plan.RevField==Wec.Mode&&r.RevProblem==null)r.RevProblem=msg+" ở dòng "+i;
    }
    lastRev=a;lastDate=b;
   }
   if(lastRev==""&&sh.GetParameters("Rev01").Count>0)alerts.Add("Chưa có lịch sử Rev");
   if(lastRev!=""&&lastDate!=""&&(lastRev!=rev||lastDate!=date))alerts.Add("Lịch sử gần nhất "+lastRev+" · "+lastDate+" khác thông tin Sheet");
   // First issue can have a fixed printed 00, an empty Sheet field, and an existing Rev01=00.
   bool wec=plan.RevField==Wec.Mode&&r.Blocks.Count==1&&Wec.Match(r.Blocks[0].Symbol.FamilyName);
   var sheetCode=rev;
   r.SheetCode=wec?Value(sh,"REV"):null;r.FirstCode=wec?Value(sh,"Rev01"):null;
   r.FirstDate=wec?Value(sh,"Data 1"):null;r.SheetDate=date;
   if(wec&&rev==""&&lastRev!=""){
    rev=lastRev;r.RevSource="Lấy từ dòng lịch sử gần nhất";
   }
   if(r.Blocks.Count==1){
    var b=r.Blocks[0];var issued=b.get_Parameter(DB.BuiltInParameter.SHEET_ISSUE_DATE)?.AsString();
    if(plan.DateField==Stamp.Issue&&!string.IsNullOrWhiteSpace(issued)&&issued!=date)alerts.Add("Ngày trên khung "+issued);
    if(Wec.Match(b.Symbol.FamilyName)){
     var family=b.Symbol.Family;
     if(!preview||revByFamily.ContainsKey(family.Id)){
      string printed=ReadTitle(family);
      r.RevSource="Ô REVISION trên khung";
      if(rev!=""&&rev!=printed){
       r.RevConflict=true;
       alerts.Add("Rev của Sheet "+rev+" khác chữ trên khung "+printed);
       r.RevSource+=" · Sheet ghi Rev "+rev;
      }
      rev=printed;
     }else if(!wec||sheetCode!="")r.RevSource="Rev trên Sheet · Bấm Kiểm tra trước để đối chiếu khung";
    }
   }
   r.InitialWec=wec&&r.RevProblem==null&&!r.RevConflict&&
    (sheetCode==""||sheetCode=="00")&&(rev==""||rev=="00")&&(lastRev==""||lastRev=="00")
    &&Value(sh,"Rev02")==""&&Value(sh,"Rev03")==""&&Value(sh,"Rev04")=="";
   if(r.InitialWec&&lastRev==""&&sheetCode==""){
    rev="";r.RevSource="Chưa ghi lịch sử. Có thể nhập 00 cho lần đầu.";
   }
   r.CurrentRev=rev;r.HistoryRev=lastRev;
   r.RevConflict|=plan.RevField==Wec.Mode&&lastRev!=""&&lastRev!=rev;
   if(preview||r.InitialWec&&plan.Revision(r)=="00")return;
   list.Compare(sh.SheetNumber,date,rev,string.Join(" · ",alerts),plan.Date,plan.Revision(r));
  }
  internal Checklist Inspect(Job j){
   var list=new Checklist();
   if(j.Items.Count==0){list.Error("Phạm vi","Chọn ít nhất một Sheet.");return list;}
   var doc=j.Items[0].Sheet.Document;
   bool export=j.PDF||j.DWG;
   if(!j.Update&&!export)list.Error("Thao tác","Chọn PDF hoặc DWG.");
   list.Check("Mã dự án",()=>Token(j.Project));list.Check("Rev",()=>Token(j.Rev));
   if(j.Items.Select(r=>r.Sheet.Id).Distinct().Count()!=j.Items.Count)list.Error("Phạm vi","Trùng Sheet trong danh sách.");
   list.Check("Nơi lưu",()=>list.Folder(j));
   list.Check("Thư mục làm việc",()=>{
    string dir=Distribution.Home;
    if(dir.Length+30>=190)list.Error("Thư mục làm việc","Đường dẫn tạm của X-MEP Publish quá dài.");
    if(j.DWG&&j.MergeDwg&&dir.Any(c=>c>127))list.Error("Thư mục làm việc","AutoCAD cần đường dẫn chạy không dấu.");
    while(!Directory.Exists(dir)&&!string.IsNullOrEmpty(dir)){
     if(File.Exists(dir)){list.Error("Thư mục làm việc","Đang có tệp trùng tên thư mục "+dir);return;}
     dir=Path.GetDirectoryName(dir);
    }
    if(string.IsNullOrEmpty(dir))list.Error("Thư mục làm việc","Không truy cập được thư mục X-MEP Publish.");
    else list.Rights(dir,4);
   });
   if(export&&j.Paper!=PrintSpec.Native)
    list.Warn("Khổ in · "+j.Paper,"Căn giữa, vừa trang. Không đo tỷ lệ trên bản thu phóng. Muốn in theo tỷ lệ gốc, chọn Theo mẫu và kiểm tra khổ, tỷ lệ 100%.");
   if(j.DWG&&j.Paper!=PrintSpec.Native&&j.BlackLines)
    list.Warn("Nét in DWG","Cần monochrome.ctb khi in. Ảnh và TrueColor có thể giữ màu. Kiểm tra vùng ngoài khung và mật độ nét trên bản in thử.");
   if(j.PDF){
    if(pdfSet.SelectedIndex<0)list.Error("PDF","Chọn mẫu PDF trong Revit.");
    else list.Check("PDF",()=>{
     if(j.PdfSetup==null)list.Warn("PDF","Chưa có mẫu lưu sẵn. Sẽ dùng mặc định Revit.");
     using(var o=j.PdfSetup==null?new DB.PDFExportOptions():DB.ExportPDFSettings.FindByName(doc,j.PdfSetup).GetOptions()){
      Output.ConfigurePdf(o,j.Paper,j.BlackLines);
      var tag=o.PaperFormat.ToString();
      if(j.Paper==PrintSpec.Native&&(o.ZoomType==DB.ZoomType.FitToPage||o.ZoomPercentage!=100))
       list.Warn("PDF · "+tag,"Mẫu đang thu phóng. Kiểm tra tỷ lệ in.");
      var sizes=new Dictionary<string,int[]>{{"ISO_A0",new[]{1189,841}},{"ISO_A1",new[]{841,594}},{"ISO_A2",new[]{594,420}},{"ISO_A3",new[]{420,297}},{"ISO_A4",new[]{297,210}}};
      if(sizes.TryGetValue(tag,out var size))foreach(var r in j.Items.Where(r=>r.Blocks.Count==1)){
       list.Check(r.Sheet.SheetNumber,()=>{
        var b=r.Blocks[0];
        double w=(b.get_Parameter(DB.BuiltInParameter.SHEET_WIDTH)?.AsDouble()??0)*304.8,h=(b.get_Parameter(DB.BuiltInParameter.SHEET_HEIGHT)?.AsDouble()??0)*304.8;
        if(w<=0||h<=0)list.Warn(r.Sheet.SheetNumber,"Chưa đọc được khổ khung tên.");
        else if(Math.Abs(Math.Max(w,h)-size[0])>1||Math.Abs(Math.Min(w,h)-size[1])>1)
          list.Warn(r.Sheet.SheetNumber,"Khung "+w.ToString("0.#")+" × "+h.ToString("0.#")+" mm khác khổ "+tag);
       });
      }
     }
    });
   }
   if(j.DWG){
    if(j.MergeDwg){
     foreach(var r in j.Items)list.Check(r.Sheet.SheetNumber,()=>DwgPack.Paper(r));

    }
    list.Check("DWG",Pack76.Check);
    if(dwgSet.SelectedIndex<0)list.Error("DWG","Chọn mẫu DWG trong Revit.");
    else list.Check("DWG",()=>{
     if(j.DwgSetup==null)list.Warn("DWG","Chưa có mẫu lưu sẵn. Sẽ dùng mặc định Revit.");
     using(var o=j.DwgSetup==null?new DB.DWGExportOptions():DB.DWGExportOptions.GetPredefinedOptions(doc,j.DwgSetup))
     using(var t=o.GetExportLayerTable()){
      if(!o.MergedViews)list.Error("DWG","Mẫu tách Xref sẽ sinh thêm tệp phụ. Chọn mẫu gộp các View trong từng Sheet.");
      if(t.Count==0)list.Error("DWG","Mẫu không có bảng Layer.");
     }
     if(j.MergeDwg&&j.Items.GroupBy(r=>r.Group).Any(g=>g.Count()>1))list.Warn("DWG · Layout","Các Layout dùng chung Layer. Khi gộp, chương trình sẽ dừng nếu Layer cùng tên khác thuộc tính. Hãy dùng cùng mẫu DWG hoặc xuất riêng từng Sheet.");
    });
   }
   foreach(var r in j.Items){
    if(r.Blocks.Count!=1)continue;
    try{
     var compare=j.Update?new Checklist():list;
     CompareTitle(compare,j,r);
     if(j.Update&&!r.InitialWec&&r.RevProblem==null)list.Lines.AddRange(compare.Lines);
    }catch(Exception e){
     r.CurrentRev=null;r.ReadField=null;r.InitialWec=false;
     if(j.Update)list.Error(r.Sheet.SheetNumber,e.GetBaseException().Message);
     else list.Warn(r.Sheet.SheetNumber,"Chưa xác minh ngày và Rev. "+e.GetBaseException().Message);
    }
   }
   // An export with suggested 00 is read-only until the user chooses the write action in review.
   j.OfferFirst=j.OfferFirst&&export&&!j.Preview&&!j.Update&&j.DateField==Stamp.Issue&&j.RevField==Wec.Mode&&list.Errors==0&&
    j.Items.All(r=>r.InitialWec&&j.Revision(r)=="00")&&j.Items.Any(r=>r.PendingZero);
   if(j.OfferFirst){
    try{Stamp.Validate(doc,j);}catch(Exception ex){
     j.OfferFirst=false;list.Warn("Khung tên","Chỉ có thể xuất giữ nguyên dữ liệu. "+ex.GetBaseException().Message);
    }
   }
   foreach(var g in j.Items.GroupBy(r=>r.Group)){
    var issue=j.Revision(g.First());
    list.Check(g.Key,()=>Token(issue));
    var values=g.Select(r=>r.CurrentRev??"").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    if(j.Update&&values.Length==1&&NeedsSeparate(g,j.Items,j.Rev)&&!j.Overrides.ContainsKey(g.Key)&&!g.Any(r=>r.RevProblem!=null))
     list.Error(g.Key,"Đang là Rev "+values[0]+". Nhập Rev riêng để xác nhận bộ này trước khi ghi.");
    bool first=g.All(r=>r.InitialWec)&&issue=="00";
    if(first){
     var empty=g.Where(r=>string.IsNullOrWhiteSpace(r.SheetCode)).ToList();
     var oldDates=g.Where(r=>r.SheetDate!=j.Date||!string.IsNullOrEmpty(r.FirstDate)&&r.FirstDate!=j.Date).ToList();
     if(oldDates.Count>0){
      string names=string.Join(", ",oldDates.Select(r=>r.Sheet.SheetNumber.Split('-').Last()));
      list.Warn(g.Key,"Ngày hiện có khác "+j.Date+" trên "+names+". "+(j.Update||j.OfferFirst?"Nếu ghi, ngày phát hành và dòng 00 sẽ cùng đổi.":"Giữ ngày đang có."));
     }
     if(!j.Update&&g.Any(r=>r.PendingZero)){
      var noHistory=g.Where(r=>string.IsNullOrEmpty(r.HistoryRev)).Select(r=>r.Sheet.SheetNumber.Split('-').Last()).ToList();
      var facts=new List<string>();
      if(empty.Count>0)facts.Add(empty.Count+" Sheet trống trường REV");
      if(noHistory.Count>0)facts.Add((noHistory.Count==g.Count()?"Cả bộ":string.Join(", ",noHistory))+" chưa có lịch sử");
      if(g.Any(r=>r.SheetCode=="0"||r.FirstCode=="0"))facts.Add("Có mã 0 chưa chuẩn hóa thành 00");
      if(facts.Count==0)facts.Add("Dữ liệu Rev 00 chưa đầy đủ");
      list.Warn(g.Key,string.Join(". ",facts)+". "+(j.OfferFirst?"Chọn ghi để bổ sung dữ liệu còn thiếu.":"Giữ nguyên dữ liệu trong Revit."));
     }
    }
    if(first&&j.Update){
     int blank=g.Count(r=>string.IsNullOrEmpty(r.HistoryRev));
     var missing=g.Where(r=>string.IsNullOrEmpty(r.HistoryRev)).Select(r=>r.Sheet.SheetNumber.Split('-').Last()).ToList();
     string explain=blank==g.Count()?"Ghi Rev 00 và ngày "+j.Date+" vào dòng đầu của "+blank+" Sheet.":
       blank==0?"Cập nhật Rev 00 ở dòng đầu của "+g.Count()+" Sheet. Không thêm dòng.":
       "Bổ sung Rev 00 cho "+string.Join(", ",missing)+". "+(g.Count()-blank)+" Sheet đã có 00 sẽ dùng lại dòng đầu.";
     int missingRev=g.Count(r=>string.IsNullOrWhiteSpace(r.SheetCode));
     list.Info(g.Key,(missingRev==0?"":"Ghi trường REV cho "+missingRev+" Sheet. ")+explain);
    }
    if(values.Length>1&&!first&&!g.Any(x=>x.RevProblem!=null)){
     var details=string.Join("   /   ",g.GroupBy(x=>x.CurrentRev).Select(gr=>(string.IsNullOrWhiteSpace(gr.Key)?"Chưa rõ":"Rev "+gr.Key)+" · "+string.Join(", ",gr.Select(x=>x.Sheet.SheetNumber.Split('-').Last()))));
     if(j.Update&&(!j.Overrides.ContainsKey(g.Key)||string.IsNullOrWhiteSpace(j.Overrides[g.Key])))list.Error(g.Key,"Khác Rev trong bộ. Nhập Rev riêng trước khi ghi. "+details);
     else list.Warn(g.Key,"Các Sheet khác Rev. "+details+(j.Update?" → Rev "+issue:" · Giữ nguyên khung tên."));
    }
    if(j.Overrides.ContainsKey(g.Key)&&!(j.Update&&first))list.Warn(g.Key,(j.Update?"Ghi khung tên":"Giữ nguyên khung tên, không ghi")+" theo Rev riêng "+issue+".");
   }
   if(j.Update){
    if(j.Items.Any(r=>r.Blocks.Any(b=>Wec.Match(b.Symbol.FamilyName)))&&(j.RevField!=Wec.Mode||j.DateField!=Stamp.Issue)){
     list.Error("Khung tên","Bộ chọn có nhiều loại khung. Chọn riêng nhóm khung WEC để ghi ngày và Rev.");
     return list;
    }
    if(j.RevField==Wec.Mode)foreach(var family in j.Items.SelectMany(r=>r.Blocks).Select(b=>b.Symbol.Family).GroupBy(x=>x.Id).Select(x=>x.First()).Where(f=>Wec.Match(f.Name))){
     list.Check(family.Name,()=>ReadTitle(family));
    }
    try{Stamp.Validate(doc,j);}catch(Exception first){
     int before=list.Errors;
     foreach(var row in j.Items){
      var single=new Job{Date=j.Date,Rev=j.Revision(row),DateField=j.DateField,RevField=j.RevField,Items=new List<Row>{row}};
      try{Stamp.Validate(doc,single);}catch(Exception ex){
       string text=ex.GetBaseException().Message,prefix=row+" · ";
       list.Error(row.Sheet.SheetNumber,text.StartsWith(prefix,StringComparison.Ordinal)?text.Substring(prefix.Length):text);
      }
     }
     if(before==list.Errors)list.Error("Ghi khung tên",first.GetBaseException().Message);
    }
   }
   foreach(var r in j.Items){
    var id=r.Sheet.SheetNumber;
    if(r.Blocks.Count==0)list.Error(id,"Thiếu khung tên.");
    if(r.Blocks.Count>1)list.Warn(id,"Có "+r.Blocks.Count+" khung tên. Kiểm tra vùng in.");
    if(export&&!r.Sheet.CanBePrinted)list.Error(id,"Revit không cho phép in Sheet.");

    list.Check(id,()=>{
     var sheet=levelZone.Matches(r.Sheet.Name).Cast<Match>().ToList();
     if(sheet.Any(a=>a.Groups[1].Value.Equals("TẦNG",StringComparison.OrdinalIgnoreCase)&&int.TryParse(r.Floor,out var f)&&int.Parse(a.Groups[2].Value)!=f))list.Warn(id,"Tên Sheet khác tầng "+r.Floor+" trong nhóm.");
     foreach(var view in r.Sheet.GetAllPlacedViews()){
      if(!(doc.GetElement(view) is DB.ViewPlan v))continue;
      var tokens=levelZone.Matches(v.Name).Cast<Match>();
      if(sheet.Any(a=>tokens.Any(b=>string.Equals(a.Groups[1].Value,b.Groups[1].Value,StringComparison.OrdinalIgnoreCase)&&a.Groups[2].Value!=b.Groups[2].Value)))list.Warn(id,"Tầng / zone của View khác Sheet · "+v.Name);
     }
    });
   }
   if(export)list.Check("Liên kết",()=>{
    foreach(var id in DB.ExternalFileUtils.GetAllExternalFileReferences(doc)){
     var link=doc.GetElement(id);
     if(link.GetExternalFileReference().GetLinkedFileStatus()==DB.LinkedFileStatus.NotFound)list.Warn("Liên kết dự án","Không tìm thấy "+link.Name+". Kiểm tra nền bản vẽ.");
    }
   });
   if(export&&!j.Preview&&list.Errors==0){
    try{list.Lines.Insert(0,new Checklist.Finding{Notice=true,Source="Phạm vi xuất",Detail=VerifiedSet.Estimate(doc,j)});}
    catch{list.Info("Phạm vi xuất","Kiểm tra lại tệp khi xuất.");}
   }
   return list;
  }
 }
}
