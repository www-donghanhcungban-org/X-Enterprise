using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace XMEP.Issue {
 partial class Window {
  readonly DataGridView revGrid=new DataGridView();
  readonly Dictionary<string,string> groupRevs=new Dictionary<string,string>();
  bool fillingRev;
  string Wanted(Row row)=>groupRevs.TryGetValue(row.Group,out var v)?(WecFields?Wec.Code(v):v):CommonCode;
  partial void LoadRevPreview(Row row);
  static bool NeedsSeparate(IEnumerable<Row> set,IEnumerable<Row> total,string common){
   if(set.All(r=>r.InitialWec)&&(common=="00"||set.All(r=>string.IsNullOrWhiteSpace(r.HistoryRev))))return false;
   var values=set.Select(r=>r.CurrentRev??"").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
   return values.Count>1||set.Any(x=>x.RevConflict)||values.Count==1&&values[0]!=""&&
     !string.Equals(values[0],common,StringComparison.OrdinalIgnoreCase)&&
     total.Any(x=>!string.IsNullOrWhiteSpace(x.CurrentRev)&&!string.Equals(values[0],x.CurrentRev,StringComparison.OrdinalIgnoreCase));
  }
  void RevMessage(){
   if(!stamp.Checked)return;
   var damaged=chosen.FirstOrDefault(x=>x.RevProblem!=null);
   int need=chosen.GroupBy(r=>r.Group).Count(g=>!groupRevs.ContainsKey(g.Key)&&NeedsSeparate(g,chosen,CommonCode));
   if(damaged!=null){
    hint.ForeColor=Color.Firebrick;
    hint.Text=damaged.Block+" · "+damaged.Sheet.SheetNumber.Split('-').Last()+" · "+damaged.RevProblem+" · Chưa thể ghi";
   }else if(need>0){
    hint.ForeColor=Color.Firebrick;
    hint.Text=need+" bộ có Rev khác nhau. Nhập mã cần ghi ở cột Rev riêng.";
   }else if(chosen.Count>0&&chosen.All(x=>x.InitialWec)&&chosen.All(x=>Wanted(x)=="00")){
    hint.ForeColor=teal;hint.Text="Rev 00 · Ghi dòng đầu, không thêm dòng trùng.";
   }
  }
  void ConfigureRevGrid(){
   revGrid.AllowUserToAddRows=revGrid.AllowUserToDeleteRows=revGrid.AllowUserToResizeRows=revGrid.RowHeadersVisible=false;
   revGrid.AllowUserToOrderColumns=false;revGrid.MultiSelect=false;revGrid.BackgroundColor=Color.White;
   revGrid.BorderStyle=BorderStyle.None;revGrid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;revGrid.DefaultCellStyle.SelectionBackColor=Ink.Accent;revGrid.DefaultCellStyle.SelectionForeColor=Color.White;revGrid.GridColor=Color.FromArgb(211,224,233);
   revGrid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
   revGrid.SelectionMode=DataGridViewSelectionMode.CellSelect;revGrid.EditMode=DataGridViewEditMode.EditOnEnter;
   revGrid.ColumnHeadersHeight=U(25);revGrid.RowTemplate.Height=U(26);revGrid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
   revGrid.DefaultCellStyle.Padding=new Padding(U(3),0,U(3),0);
   revGrid.EnableHeadersVisualStyles=false;revGrid.ColumnHeadersDefaultCellStyle.BackColor=Ink.Canvas;
   revGrid.ColumnHeadersDefaultCellStyle.ForeColor=Ink.Muted;revGrid.ColumnHeadersDefaultCellStyle.Padding=new Padding(U(3),0,0,0);
   revGrid.Columns.Add("bundle","Bộ bản vẽ");revGrid.Columns.Add("existing","Rev hiện tại");revGrid.Columns.Add("custom","Rev riêng");
   for(int i=0;i<3;i++){
    var col=revGrid.Columns[i];col.ReadOnly=i==0;col.SortMode=DataGridViewColumnSortMode.NotSortable;
    col.FillWeight=new float[]{36,42,22}[i];col.MinimumWidth=U(i==2?76:91);
   }
   ((DataGridViewTextBoxColumn)revGrid.Columns[1]).MaxInputLength=24;
   ((DataGridViewTextBoxColumn)revGrid.Columns[2]).MaxInputLength=24;
   revGrid.CellBeginEdit+=(o,e)=>{
    if(fillingRev||e.ColumnIndex==0||e.ColumnIndex==1&&revGrid.Rows[e.RowIndex].Cells[1].ReadOnly)e.Cancel=true;
   };
   revGrid.CellFormatting+=(o,e)=>{
    if(e.RowIndex<0||e.ColumnIndex<1||revGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].ReadOnly)return;
    var value=Convert.ToString(e.Value);
    if(WecFields)value=Wec.Code(value);
    if(string.IsNullOrWhiteSpace(value))e.Value=e.CellStyle.NullValue;
    else e.Value=e.ColumnIndex==1?(stamp.Checked?"Chờ ghi ":"Đã nhập ")+value:value;
    e.FormattingApplied=true;
   };
   revGrid.Columns[2].DefaultCellStyle.BackColor=Color.FromArgb(226,247,245);
   revGrid.Columns[2].DefaultCellStyle.ForeColor=teal;
   revGrid.Columns[2].ToolTipText="Gõ Rev cho bộ này. Xóa nội dung để dùng Rev chung.";
   revGrid.EditingControlShowing+=(o,e)=>{
    var cell=revGrid.CurrentCell;
    if(cell!=null&&(cell.ColumnIndex==1||cell.ColumnIndex==2)&&e.Control is TextBox box){
     box.Text=Convert.ToString(cell.Value)??"";box.SelectAll();
    }
   };
   revGrid.CellValueChanged+=(o,e)=>{
    if(fillingRev||(e.ColumnIndex!=2&&e.ColumnIndex!=1)||e.RowIndex<0||e.RowIndex>=revGrid.RowCount)return;
    var line=revGrid.Rows[e.RowIndex];var name=line.Tag as string;if(name==null)return;
    if(line.Cells[e.ColumnIndex].ReadOnly)return;
    var val=(Convert.ToString(line.Cells[e.ColumnIndex].Value)??"").Trim();
    if(WecFields)val=Wec.Code(val);
    if(val=="")groupRevs.Remove(name);else groupRevs[name]=val;
    if(val.Length>0&&!stamp.Checked){stamp.Checked=true;return;}
    PaintRevs();RefreshNames();
   };
  }
  void PaintRevs(){
   if(fillingRev)return;
   fillingRev=true;
   try{
    foreach(var row in chosen)LoadRevPreview(row);
    SuggestRev();
    var groups=chosen.GroupBy(x=>x.Group).ToList();
    bool reset=!groups.Select(g=>g.Key).SequenceEqual(revGrid.Rows.Cast<DataGridViewRow>().Select(row=>row.Tag as string));
    if(reset){revGrid.Rows.Clear();foreach(var g in groups){int n=revGrid.Rows.Add();revGrid.Rows[n].Tag=g.Key;}}
    for(int i=0;i<groups.Count;i++){
     var set=groups[i];var r=set.First();var cells=revGrid.Rows[i].Cells;
     var values=set.Select(x=>x.CurrentRev??"").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
     var history=set.Any(x=>!string.IsNullOrWhiteSpace(x.HistoryRev)&&x.HistoryRev!=x.CurrentRev);
     bool mixed=values.Length>1,unknown=values.Any(string.IsNullOrWhiteSpace);
     var current=string.Join(" / ",values.Select(x=>string.IsNullOrWhiteSpace(x)?"?":x));
     var trouble=set.FirstOrDefault(x=>x.RevProblem!=null);
     bool needs=NeedsSeparate(set,chosen,CommonCode);
     var alert=trouble!=null||needs||history||(!unknown&&values[0]!=Wanted(r));
     cells[0].Value=Mapped(r)?r.Block+" · T"+r.Floor+" · "+r.SystemName:"Chưa phân nhóm";
     cells[0].ToolTipText=set.Key+" · "+set.Count()+" Sheet";
     var issue=trouble==null?"":trouble.RevProblem.Contains("thiếu ngày")?" · thiếu ngày":" · lỗi lịch sử";
     // No inferred default is written into the actual revision. Both editors share one pending value per group.
     bool first=set.All(x=>x.InitialWec);
     int blank=set.Count(x=>string.IsNullOrWhiteSpace(x.HistoryRev));
     bool direct=first||(unknown&&!mixed&&trouble==null&&set.All(x=>x.ReadField!=null&&!x.RevConflict&&string.IsNullOrWhiteSpace(x.HistoryRev)&&x.Blocks.Count==1));
     groupRevs.TryGetValue(set.Key,out var own);
     cells[1].ReadOnly=!direct;
     cells[1].Style.NullValue=first?(blank==set.Count()?"Nhập Rev đầu":blank==0?"Rev 00":(set.Count()-blank)+" Rev 00 · "+blank+" trống"):direct?"Nhập Rev":"";
     if(!cells[1].IsInEditMode)cells[1].Value=direct?own:(alert?"⚠ ":"")+(unknown&&!mixed?"Chưa rõ":"Rev "+current)+issue;
     cells[1].ToolTipText=string.Join("\n",set.Select(x=>x.Sheet.SheetNumber+"   ·   "+(string.IsNullOrWhiteSpace(x.CurrentRev)?"Chưa rõ":"Rev "+x.CurrentRev)+(string.IsNullOrWhiteSpace(x.HistoryRev)?"":"   ·   Lịch sử "+x.HistoryRev)+(x.RevProblem==null?"":"   ·   "+x.RevProblem)+"   ·   "+x.RevSource));
     if(direct)cells[1].ToolTipText=(first?"Gõ 0 hoặc 00 cho lần trình đầu. ":"")+"Nhập Rev cho "+set.Count()+" Sheet đã chọn. Bấm Chỉ cập nhật để ghi ngày và Rev sau khi xác nhận.\n"+cells[1].ToolTipText;
     cells[1].Style.BackColor=direct?Color.FromArgb(226,247,245):alert?Color.FromArgb(255,239,210):Color.White;
     cells[1].Style.ForeColor=direct?teal:alert?Color.SaddleBrown:unknown?Color.DimGray:nav;
     bool required=stamp.Checked&&needs&&own==null;
     cells[2].Style.NullValue=required?"Cần nhập":"Chung "+CommonCode;
     cells[2].Style.BackColor=required?Color.MistyRose:Color.FromArgb(226,247,245);
     cells[2].Style.ForeColor=required?Color.Firebrick:teal;
     if(!cells[2].IsInEditMode)cells[2].Value=own;
    }
    if(reset){revGrid.CurrentCell=null;revGrid.ClearSelection();}
   }finally{fillingRev=false;}
  }
 }
}
