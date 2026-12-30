using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace XMEP.Issue {
 internal sealed class Checklist {
  internal sealed class Finding {
   public string Source,Detail;public bool Stop,Notice;
   public string Short=>Stop?"Cần sửa":Notice?(Source=="Phạm vi xuất"?"Dự kiến":"Sẽ ghi"):"Cảnh báo";
   public override string ToString()=>Short+" · "+Source+" · "+Detail;
  }
  public List<Finding> Lines=new List<Finding>();
  public int Errors=>Lines.Count(q=>q.Stop);
  public void Error(string source,string detail)=>Lines.Add(new Finding{Stop=true,Source=source,Detail=detail});
  public void Info(string source,string detail)=>Lines.Add(new Finding{Source=source,Detail=detail,Notice=true});
  public void Warn(string source,string detail)=>Lines.Add(new Finding{Source=source,Detail=detail});
  public void Check(string source,Action action){try{action();}catch(Exception e){Error(source,e.GetBaseException().Message);}}
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
  static extern SafeFileHandle CreateFile(string file,uint rights,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
  internal void Rights(string dir,uint access){
   using(var handle=CreateFile(dir,access,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero))
    if(handle.IsInvalid)Error("Nơi lưu","Thiếu quyền ghi vào "+dir);
  }
  public void Folder(Job j){
   if(!j.PDF&&!j.DWG)return;
   bool ready=j.Prepare||j.Preview||(!string.IsNullOrWhiteSpace(j.Folder)&&Directory.Exists(j.Folder));
   if(!ready)Error("Nơi lưu","Chọn thư mục đích đã tồn tại.");
   string path=(j.Prepare||j.Preview)?Distribution.Home:ready?Path.GetFullPath(j.Folder):"";
   var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var g in j.Items.GroupBy(x=>x.Group)){
    var r=g.First();
    if(!new[]{r.Block,r.Floor,r.SystemName}.All(x=>!string.IsNullOrWhiteSpace(x)&&!x.Contains("?"))){
     Error(g.Key,"Thiếu khối, tầng hoặc hệ. Phân nhóm "+g.Count()+" Sheet trước khi xuất.");continue;
    }
    foreach(var ext in new[]{j.PDF?"PDF":null,j.DWG?"DWG":null}.Where(x=>x!=null)){
     foreach(var part in Distribution.Parts(g,ext,j.MergeDwg))Check(g.Key,()=>{
      var leaf=Distribution.Leaf(j.Items,part[0],ext,j.MergeDwg);
      if(!used.Add(leaf))Error(g.Key,"Trùng tên tệp "+leaf);
      var dest=Path.Combine(path,leaf);
      if(dest.Length>=235||Path.Combine(Distribution.Home,"QA_yyyyMMdd_HHmmss_fff_xxxxx","KetQua",leaf).Length>=245)
       Error(g.Key,"Đường dẫn quá dài. Rút ngắn nơi lưu hoặc tên nhóm.");
      if(!ready||j.Prepare||j.Preview)return;
      if(File.Exists(dest)||Directory.Exists(dest))Error(g.Key,"Đã có "+leaf+". Chọn nơi lưu khác để tránh ghi đè.");
      string current=path;
      foreach(var part in Path.GetDirectoryName(leaf).Split('\\')){
       var next=Path.Combine(current,part);
       if(File.Exists(next)){Error(g.Key,"Đường dẫn đã là tệp: "+next);return;}
       if(!Directory.Exists(next)){Rights(current,4);return;}
       if((File.GetAttributes(next)&FileAttributes.ReparsePoint)!=0){Error(g.Key,"Đường dẫn liên kết: "+next);return;}
       current=next;
      }
      Rights(current,2);
     });
    }
   }
  }
  public List<Finding> Summary(){
   return Lines.OrderByDescending(x=>x.Stop).GroupBy(x=>new{x.Stop,x.Notice,Key=x.Source=="Liên kết dự án"?x.Source:x.Detail.StartsWith("Tầng / zone của View khác Sheet · ")? "Khác tầng hoặc zone":x.Detail})
    .Select(g=>{
     var a=g.First();int n=g.Count();
     if(a.Source=="Liên kết dự án")return new Finding{Source=a.Source,Detail=n+" liên kết không tìm thấy trong toàn dự án. Kiểm tra các nền dùng trên Sheet đã chọn.",Stop=a.Stop};
     if(n==1)return a;
     var items=g.Select(x=>x.Source).Distinct().ToList();
     string source=items.Count==1?items[0]:items.Count+" mục · "+items[0].Split('-').Last()+" … "+items.Last().Split('-').Last();
     if(g.Key.Key=="Khác tầng hoặc zone")return new Finding{Source=string.Join(", ",items.Select(x=>x.Split('-').Last())),Detail="Tên View khác tầng hoặc zone ghi trên Sheet. Xem chi tiết để đối chiếu. X-MEP giữ nguyên tên.",Stop=false};
     return new Finding{Source=source,Detail=a.Detail,Stop=a.Stop,Notice=a.Notice};
    }).ToList();
  }
  public void Compare(string id,string date,string rev,string history,string expectedDate,string expectedRev){
   var fields=new List<string>();
   if(date!=expectedDate)fields.Add("Ngày "+(string.IsNullOrWhiteSpace(date)?"trống":date)+" ≠ "+expectedDate);
   if(rev!=expectedRev)fields.Add(string.IsNullOrWhiteSpace(rev)?"Chưa xác định được Rev trên khung":"Rev "+rev+" ≠ "+expectedRev);
   if(!string.IsNullOrEmpty(history))fields.Add(history);
   if(fields.Count>0)Warn(id,string.Join("  ·  ",fields));
  }
 }
 partial class Window {
  Form ReviewForm(Checklist list,Job plan,bool checkOnly){
   var summary=list.Summary();int blocked=summary.Count(x=>x.Stop),n=summary.Count(x=>!x.Stop&&!x.Notice);
   bool proceed=blocked==0&&(!checkOnly||plan.PDF||plan.DWG);
   bool choice=proceed&&plan.OfferFirst;
   var f=new Form{Text=plan.Update&&!plan.PDF&&!plan.DWG?"X-MEP · Kiểm tra khung tên":"X-MEP · Kiểm tra trước khi xuất",ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=true,Font=Font,StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.None,BackColor=Color.White};
   f.ClientSize=new Size(Math.Min(U(900),ClientSize.Width),Math.Min(U(510),ClientSize.Height));
   f.MinimumSize=new Size(U(690),U(385));
   var t=Grid(new[]{100},40,33,0,50,46);t.Padding=new Padding(U(12));f.Controls.Add(t);
   string status=blocked>0?blocked+" lỗi cần sửa":choice?"Chọn cách xử lý Rev 00":plan.Update&&!plan.PDF&&!plan.DWG?"Có thể ghi khung tên":"Kiểm tra đạt";
   var title=Head(plan.Items.Count+" Sheet     ·     "+status+(n==0?"":"     ·     "+n+" nhóm cảnh báo"));
   title.Font=new Font(Font.FontFamily,Font.Size+2,FontStyle.Bold);title.ForeColor=blocked>0?Color.Firebrick:n>0?Color.SaddleBrown:teal;Add(t,title,0,0);
   string action=plan.Prepare?(plan.Update?"Ghi và chuẩn bị · chưa giao tệp":"Chuẩn bị · chưa giao tệp"):plan.Preview?"Xem thử":plan.Update?(plan.PDF||plan.DWG?"Cập nhật và xuất":"Chỉ cập nhật"):"Chỉ xuất";
   string heading=choice?"Ngày trình "+plan.Date+"    /    Rev 00    /    Chỉ ghi khi chọn nút Ghi 00. Không tự lưu dự án.":plan.Update?action+"    /    "+plan.Date+"    /    "+plan.Caption+"    /    Ghi vào khung tên · Không tự lưu dự án":
    action+" · Giữ ngày và Rev cũ trên khung. Không ghi vào dự án.";
   var banner=L(heading);banner.ForeColor=plan.Update||choice?teal:Color.SaddleBrown;banner.Font=new Font(Font,FontStyle.Bold);Add(t,banner,0,1);
   var grid=new DataGridView{ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,GridColor=Color.FromArgb(223,230,236),AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,ColumnHeadersHeight=U(30),MultiSelect=false};
   grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersDefaultCellStyle.BackColor=Ink.Canvas;grid.ColumnHeadersDefaultCellStyle.ForeColor=nav;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;grid.DefaultCellStyle.SelectionBackColor=Ink.Mint;grid.DefaultCellStyle.SelectionForeColor=nav;
   grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;grid.DefaultCellStyle.Padding=new Padding(U(5));
   grid.Columns.Add("type","Mức độ");grid.Columns.Add("sheet","Sheet / Hạng mục");grid.Columns.Add("note","Nội dung kiểm tra");
   grid.Columns[0].Width=U(94);grid.Columns[1].Width=U(255);grid.Columns[2].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
   foreach(DataGridViewColumn col in grid.Columns)col.SortMode=DataGridViewColumnSortMode.NotSortable;
   bool detailed=false;
   void Display(){
    grid.Rows.Clear();
    var view=detailed?list.Lines.OrderByDescending(x=>x.Stop).ToList():summary;
    grid.SuspendLayout();
    grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
    foreach(var line in view){
    int index=grid.Rows.Add(line.Short,line.Source,line.Detail);
    var cell=grid.Rows[index].Cells[0];cell.Style.ForeColor=line.Stop?Color.Firebrick:line.Notice?teal:Color.SaddleBrown;cell.Style.BackColor=line.Stop?Color.MistyRose:line.Notice?Color.FromArgb(226,247,245):Color.FromArgb(255,244,221);
   }
   if(list.Lines.Count==0)grid.Rows.Add("Đạt","Trước khi xuất","Không phát hiện lỗi ở các mục đã kiểm tra.");
    grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells;
    grid.ResumeLayout();grid.ClearSelection();
   }
   Add(t,grid,0,2);Display();f.Shown+=(s,e)=>grid.ClearSelection();
   bool firstIssue=plan.Update&&plan.Items.Count>0&&plan.Items.All(r=>r.InitialWec&&plan.Revision(r)=="00");
   var info=L(blocked>0?"Chưa xuất hoặc ghi khung tên. Sửa các mục màu đỏ trước.":choice?"Ghi 00 cập nhật trường REV, ngày và dòng lịch sử đầu. Giữ khung cũ chỉ xuất theo dữ liệu đang có.":firstIssue?"Ngày và Rev sẽ hiện ở bảng lịch sử và chân bản vẽ. Giữ nguyên các Revision có sẵn trong Revit.":(plan.Update?plan.DateField+"  /  "+plan.RevField+(plan.RevField==Wec.Mode?"  ·  Tạo hoặc dùng lại khung theo Rev.":""):plan.Paper+(plan.Paper==PrintSpec.Native?"":plan.BlackLines?" · Nét đen":" · Giữ màu")+" · Số tệp dự kiến · "+plan.FileCount+""));Add(t,info,0,3);
   var bar=Grid(choice?new[]{25,17,28,30}:new[]{42,27,31},0);Add(t,bar,0,4);
   if(summary.Count<list.Lines.Count){
    Button detail=null;
    detail=B("Xem chi tiết ("+list.Lines.Count+")",()=>{detailed=!detailed;Display();detail.Text=detailed?"Thu gọn":"Xem chi tiết ("+list.Lines.Count+")";});
    Add(bar,detail,0,0);
   }
   var back=B("Quay lại",()=>f.DialogResult=DialogResult.Cancel);f.CancelButton=back;Add(bar,back,proceed?1:2,0);
   if(choice){
    Add(bar,B(plan.Prepare?"Giữ khung, chuẩn bị":"Chỉ xuất, giữ khung",()=>f.DialogResult=DialogResult.OK),2,0);
    Add(bar,B(plan.Prepare?"Ghi 00 và chuẩn bị":"Ghi 00 và xuất",()=>{
     plan.Update=true;plan.OfferFirst=false;
     f.DialogResult=DialogResult.OK;
    },true),3,0);
   }else if(proceed)Add(bar,B(plan.Prepare?(plan.Update?"Ghi và chuẩn bị":"Chuẩn bị trước"):plan.Update?(plan.PDF||plan.DWG?"Ghi khung tên và xuất":"Ghi khung tên"):plan.Preview?"Xem thử":"Xuất và giữ khung cũ",()=>f.DialogResult=DialogResult.OK,true),2,0);
   return f;
  }
 }
}
