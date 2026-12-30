using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
namespace XMEP.Issue {
partial class Window {
 readonly ComboBox floor=new ComboBox();
 readonly ComboBox paper=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Khổ in PDF và DWG"};
 readonly ComboBox inkMode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Nét in PDF và DWG"};
 Button prepareBtn,updateBtn, exportBtn, submitBtn, previewBtn, fieldsBtn;
 bool fillingFloor;
 int unit;
 int U(int n)=>n*unit/100;
 Mast banner;
 TableLayoutPanel actions,details;
 readonly ToolTip help=new ToolTip{InitialDelay=380,AutoPopDelay=14000,ReshowDelay=180,ShowAlways=true};
 int hovered=-1;
 Label Head(string text){
  var l=L(text);l.Font=new Font("Segoe UI",10.2f,FontStyle.Bold);l.ForeColor=nav;return l;
 }
 void Section(TableLayoutPanel parent,int line,string id,string text,Control tail=null){
  var row=Grid(new[]{8,52,40},0);Add(parent,row,0,line);row.Margin=Padding.Empty;
  var number=L(id);number.TextAlign=ContentAlignment.MiddleCenter;number.BackColor=Ink.Mint;number.ForeColor=Ink.Accent;
  number.Font=new Font("Segoe UI Semibold",9);Add(row,number,0,0);number.Margin=new Padding(U(4),U(6),U(4),U(6));
  Add(row,Head(text),1,0,tail==null?2:1);
  if(tail!=null)Add(row,tail,2,0);
 }
 readonly Dictionary<int,string> fitted=new Dictionary<int,string>();
 int lastSpan;
 void FileLine(object sender,DrawItemEventArgs e){
  if(e.Index<0||e.Index>=output.Items.Count)return;
  var g=e.Graphics;var rect=e.Bounds;string text=output.Items[e.Index].ToString();
  bool isPdf=text.StartsWith("PDF\\"),isDwg=text.StartsWith("DWG\\");
  bool selected=(e.State&DrawItemState.Selected)!=0;
  using(var bg=new SolidBrush(selected?Ink.Mint:e.Index%2==0?Color.FromArgb(247,250,252):Color.White))g.FillRectangle(bg,rect);
  var color=isPdf?Color.FromArgb(177,53,63):Color.FromArgb(30,94,168);
  if(isDwg||isPdf){
   var tag=new Rectangle(rect.X+U(4),rect.Y+U(3),U(44),rect.Height-2*U(3));
   Ink.Tile(g,tag,U(4),isPdf?Color.FromArgb(255,232,232):Color.FromArgb(225,238,255),Color.Transparent);
   Ink.Text(g,isPdf?"PDF":"DWG",smallBold,tag,color,TextFormatFlags.HorizontalCenter);
   text=text.Substring(4);
   rect.X+=U(56);rect.Width-=U(60);
  }
  if(lastSpan!=rect.Width){lastSpan=rect.Width;fitted.Clear();}
  if(!fitted.TryGetValue(e.Index,out var display))fitted[e.Index]=display=Ink.Fit(text,Font,rect.Width);
  Ink.Text(g,display,Font,rect,isDwg||isPdf?nav:Color.SaddleBrown);
  e.DrawFocusRectangle();
 }
 void Setup(string title){
  AutoScaleMode=AutoScaleMode.None;unit=(int)Math.Ceiling(Math.Max(100,Font.Height*100d/17));
  SuspendLayout();DoubleBuffered=true;BackColor=Ink.Canvas;ForeColor=nav;
  MaximizeBox=true;MinimizeBox=false;ShowInTaskbar=false;
  var area=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
  MinimumSize=new Size(Math.Min(U(945),area.Width-20),Math.Min(U(656),area.Height-24));
  ClientSize=new Size(Math.Min(U(1120),area.Width-56),Math.Min(U(748),area.Height-76));
  AutoScroll=true;
  var shell=Grid(new[]{48,52},60,0,29,50);
  shell.MinimumSize=new Size(U(914),U(595));Controls.Add(shell);
  banner=new Mast(title,unit/100f,Font);Add(shell,banner,0,0,2);banner.Margin=Padding.Empty;
  var a=Grid(new[]{100},37,34,35,0,39);
  var b=details=Grid(new[]{100},37,53,34,64,37,34,34,35,0,36);
  foreach(var panel in new[]{a,b}){panel.BackColor=Color.White;panel.Padding=new Padding(U(10),U(4),U(10),U(7));}
  Add(shell,a,0,1);Add(shell,b,1,1);
  a.Margin=new Padding(U(10),U(10),U(5),0);b.Margin=new Padding(U(5),U(10),U(10),0);
  Section(a,0,"01","Chọn bản vẽ",missingLink);
  missingLink.LinkClicked+=(o,e)=>LocateMissing();
  var scope=Grid(new[]{22,78},0);Add(a,scope,0,1);scope.Margin=Padding.Empty;
  Add(scope,L("Khối / tầng"),0,0);Add(scope,floor,1,0);
  var sample=Grid(new[]{22,78},0);Add(a,sample,0,2);sample.Margin=Padding.Empty;
  Add(sample,L("Sheet mẫu"),0,0);Add(sample,seed,1,0);seed.DropDownWidth=U(700);
  tree.ShowNodeToolTips=true;tree.BorderStyle=BorderStyle.None;
  ConfigureBrowser();Add(a,tree,0,3);tree.Margin=new Padding(U(4),U(6),U(4),U(4));
  var bar=Grid(new[]{34,30,36},0);Add(a,bar,0,4);bar.Margin=Padding.Empty;
  Add(bar,B("Chọn tất cả",()=>SelectSet(x=>true)),0,0);
  Add(bar,B("Bỏ chọn",()=>SelectSet(x=>false)),1,0);
  Add(bar,B("Phân nhóm…",Group),2,0);
  Section(b,0,"02","Thông tin phát hành");
  var meta=Grid(new[]{35,40,25},21,0);Add(b,meta,0,1);meta.Margin=Padding.Empty;
  int k=0;
  foreach(var text in new[]{"Mã dự án","Ngày trình","Rev chung"}){
   var l=L(text);l.ForeColor=Ink.Muted;Add(meta,l,k++,0);l.Margin=new Padding(U(4),0,0,0);
  }
  Add(meta,project,0,1);Add(meta,date,1,1);Add(meta,rev,2,1);
  var change=Grid(new[]{68,32},0);Add(b,change,0,2);change.Margin=Padding.Empty;
  stamp.Text="Ghi ngày và Rev vào khung tên";Add(change,stamp,0,0);
  fieldsBtn=B("Chọn trường…",Fields);Add(change,fieldsBtn,1,0);
  help.SetToolTip(rev,"Lần trình đầu có thể nhập 0 hoặc 00. Thay ngày hoặc Rev sẽ bật ghi khung tên.");
  help.SetToolTip(stamp,"Chỉ ghi vào dự án sau khi xác nhận. Không tự lưu hoặc đồng bộ.");
  ConfigureRevGrid();Add(b,revGrid,0,3);
  paper.Items.AddRange(PrintSpec.Names);paper.SelectedIndex=0;
  inkMode.Items.AddRange(new object[]{"Nét đen","Giữ màu"});inkMode.SelectedIndex=0;
  help.SetToolTip(inkMode,"Nét đen dùng BlackLine cho PDF và monochrome.ctb cho DWG. Ảnh và TrueColor có thể vẫn có màu.");
  paper.SelectedIndexChanged+=(s,e)=>inkMode.Enabled=paper.Text!=PrintSpec.Native;
  help.SetToolTip(paper,"A3 mặc định. A0–A4 in vừa trang, không dùng để đo tỷ lệ. Theo mẫu giữ thiết lập gốc.");
  var print=Grid(new[]{37,63},0);print.Margin=Padding.Empty;
  Add(print,L("Khổ in"),0,0);Add(print,paper,1,0);
  Section(b,4,"03","Định dạng và mẫu xuất",print);
  int line=5;
  dwgMode.Items.AddRange(new object[]{"1 tệp / Sheet","Gộp Layout"});dwgMode.SelectedIndex=0;
  foreach(var box in new[]{pdf,dwg}){
   var preset=Grid(new[]{22,49,29},0);Add(b,preset,0,line++);preset.Margin=Padding.Empty;
   Add(preset,box,0,0);Add(preset,box==pdf?pdfSet:dwgSet,1,0);
   if(box==dwg){Add(preset,dwgMode,2,0);dwgSet.DropDownWidth=U(350);dwgMode.DropDownWidth=U(145);}
   else {Add(preset,inkMode,2,0);pdfSet.DropDownWidth=U(350);}
  }
  var files=Grid(new[]{58,42},0);Add(b,files,0,7);files.Margin=Padding.Empty;
  Add(files,Head("Tệp sẽ xuất"),0,0);
  if(VerifiedSet.Recent(rows.First().Sheet.Document)!=null)Add(files,B("Chọn lại bộ đã chuẩn bị",RestorePlan),1,0);
  output.BorderStyle=BorderStyle.None;output.IntegralHeight=false;output.DrawMode=DrawMode.OwnerDrawFixed;
  output.ItemHeight=U(26);output.DrawItem+=FileLine;Add(b,output,0,8);
  output.MouseMove+=(o,e)=>{var i=output.IndexFromPoint(e.Location);if(i==hovered)return;hovered=i;help.SetToolTip(output,i>=0&&i<output.Items.Count?output.Items[i].ToString():"");};
  output.MouseLeave+=(o,e)=>{hovered=-1;};
  var path=Grid(new[]{18,59,23},0);Add(b,path,0,9);path.Margin=Padding.Empty;Add(path,L("Nơi lưu"),0,0);Add(path,dest,1,0);
  Add(path,B("Chọn…",()=>{var pathName=FolderPicker.Select(Handle,dest.Text.Trim());if(pathName!=null){dest.Text=pathName;dest.SelectionStart=dest.TextLength;dest.ScrollToCaret();}}),2,0);
  dest.TextChanged+=(o,e)=>help.SetToolTip(dest,dest.Text);
  hint.UseMnemonic=false;hint.TextAlign=ContentAlignment.MiddleLeft;Add(shell,hint,0,2,2);hint.Margin=new Padding(U(15),0,U(15),0);
  hint.TextChanged+=(o,e)=>help.SetToolTip(hint,hint.Text);
  actions=Grid(new[]{8,14,14,14,14,16,20},0);Add(shell,actions,0,3,2);actions.Margin=new Padding(U(7),0,U(7),U(7));
  var close=B("Hủy",()=>DialogResult=DialogResult.Cancel);CancelButton=close;
  previewBtn=B("Xem thử 1 Sheet",()=>Submit(0));
  updateBtn=B("Chỉ cập nhật",()=>Submit(1));
  exportBtn=B("Chỉ xuất",()=>Submit(2));help.SetToolTip(exportBtn,"Xuất với khung tên cũ, bỏ qua thay đổi ngày và Rev.");
  prepareBtn=B("Chuẩn bị trước",()=>Submit(5));help.SetToolTip(prepareBtn,"Tạo trước tệp để xuất nhanh khi bản vẽ không đổi.");
  submitBtn=B("Xuất bản vẽ",()=>Submit(3),true);submitBtn.Font=new Font("Segoe UI Semibold",10f);
  Add(actions,close,0,0);Add(actions,previewBtn,1,0);Add(actions,B("Kiểm tra trước",()=>Submit(4)),2,0);Add(actions,updateBtn,3,0);Add(actions,exportBtn,4,0);Add(actions,prepareBtn,5,0);Add(actions,submitBtn,6,0);
  stamp.CheckedChanged+=(o,e)=>RefreshList();
  floor.SelectedIndexChanged+=(o,e)=>{
   if(fillingFloor||floor.SelectedIndex<1)return;
   var key=(string)floor.SelectedItem;
   var first=rows.First(r=>Mapped(r)&&r.FloorKey==key);
   if(seed.SelectedItem!=first)seed.SelectedItem=first;
   SelectSet(r=>Mapped(r)&&r.FloorKey==key);
  };
  b.SizeChanged+=(o,e)=>AdjustHeight();
  Disposed+=(o,e)=>help.Dispose();
  ResetFloors();ResumeLayout(true);
 }
 void ResetFloors(){
  fillingFloor=true;
  UpdateMissing();floor.Items.Clear();floor.Items.Add("Theo Sheet mẫu hoặc lựa chọn bên dưới");
  floor.Items.AddRange(rows.Where(Mapped).Select(r=>r.FloorKey).Distinct().OrderBy(x=>Rules.Key(x)).ToArray());
  floor.SelectedIndex=0;fillingFloor=false;
 }
 void SelectSet(Func<Row,bool> include){
  busy=true;tree.BeginUpdate();
  try{
   foreach(TreeNode section in tree.Nodes){
    foreach(TreeNode family in section.Nodes){
     foreach(TreeNode sheet in family.Nodes)sheet.Checked=include((Row)sheet.Tag);
    }
    if(section.Nodes.Cast<TreeNode>().Any(n=>n.Nodes.Cast<TreeNode>().Any(c=>c.Checked)))section.Expand();
    else section.Collapse();
   }
   var top=tree.Nodes.Cast<TreeNode>().FirstOrDefault(p=>p.IsExpanded);if(top!=null)tree.TopNode=top;
  }finally{tree.EndUpdate();busy=false;}
  RefreshList();
 }
 void AdjustHeight(){
  var maxRows=details.Height<U(475)?1:details.Height<U(510)?2:3;
  int height=U(36+27*Math.Max(1,Math.Min(revGrid.RowCount,maxRows)));
  if(details.RowStyles[3].Height!=height)details.RowStyles[3].Height=height;
 }
 void State(bool valid){
  var groups=chosen.GroupBy(r=>r.Group).Count();
  var formats=(pdf.Checked?1:0)+(dwg.Checked?1:0);
  banner.Counts(chosen.Count,groups,(pdf.Checked?groups:0)+(dwg.Checked?(dwgMode.SelectedIndex==1?groups:chosen.Count):0),chosen.Any(x=>!Mapped(x)));
  AdjustHeight();
  hovered=-1;
  if(actions.ColumnStyles[4].Width!=(stamp.Checked?14:0))actions.ColumnStyles[4].Width=stamp.Checked?14:0;
  fieldsBtn.Enabled=stamp.Checked;
  updateBtn.Visible=true;exportBtn.Visible=stamp.Checked;
  updateBtn.Enabled=chosen.Count>0;
  bool pending=!stamp.Checked&&WecFields&&chosen.Count>0&&chosen.All(x=>x.InitialWec&&Wanted(x)=="00")&&chosen.Any(x=>x.PendingZero);
  submitBtn.Text=stamp.Checked?"Cập nhật và xuất":pending?"Xuất bản vẽ…":"Xuất bản vẽ";
  prepareBtn.Text=stamp.Checked?"Ghi và chuẩn bị":"Chuẩn bị trước";
  prepareBtn.Enabled=submitBtn.Enabled=previewBtn.Enabled=exportBtn.Enabled=valid&&chosen.Count>0&&formats>0;
  pdfSet.Enabled=pdf.Checked;dwgSet.Enabled=dwgMode.Enabled=dwg.Checked;
  if(valid)hint.Text=stamp.Checked?"Sẽ ghi ngày và Rev vào dự án sau khi xác nhận   ·   "+revField.Text:"Giữ nguyên ngày và Rev trên khung tên.";
  hint.ForeColor=valid?Ink.Muted:Color.Firebrick;
  if(valid)RevMessage();
  if(valid&&pending){
   hint.ForeColor=Color.SaddleBrown;
   hint.Text=chosen.Count(x=>x.PendingZero)+" Sheet chưa đủ dữ liệu Rev 00. Chọn cách ghi khi xuất.";
  }
  var keys=chosen.Select(r=>r.FloorKey).Distinct().ToArray();
  fillingFloor=true;
  floor.SelectedIndex=keys.Length==1&&rows.Count(r=>Mapped(r)&&r.FloorKey==keys[0])==chosen.Count?Math.Max(0,floor.Items.IndexOf(keys[0])):0;
  fillingFloor=false;
 }
}
}
