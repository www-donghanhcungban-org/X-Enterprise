using System;
using System.Windows.Forms;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using DB=Autodesk.Revit.DB;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
partial class Window:Form {
 readonly Color teal=Ink.Accent,nav=Ink.Navy;
 readonly List<Row> rows;
 List<Row> chosen=new List<Row>();
 ComboBox seed=new ComboBox(),dateField=new ComboBox(),revField=new ComboBox(),dwgSet=new ComboBox(),pdfSet=new ComboBox();
 DateTimePicker date=new DateTimePicker();
 bool suggestingRev,customCommon;
 bool WecFields=>revField.SelectedItem as string==Wec.Mode;
 string CommonCode=>WecFields?Wec.Code(rev.Text):rev.Text.Trim();
 void SyncFields(){
  if(chosen.Count==0)return;
  bool allWec=chosen.All(r=>r.Blocks.Count==1&&Wec.Match(r.Blocks[0].Symbol.FamilyName));
  if(allWec){
   if(!revField.Items.Contains(Wec.Mode))revField.Items.Add(Wec.Mode);
   revField.SelectedItem=Wec.Mode;
   dateField.SelectedItem=Stamp.Issue;
  }
 }
 void SuggestRev(){
  if(customCommon||chosen.Count==0)return;
  string suggested=WecFields&&chosen.All(x=>x.InitialWec)?"00":"01";
  if(rev.Text==suggested)return;
  suggestingRev=true;try{rev.Text=suggested;}finally{suggestingRev=false;}
 }
 TextBox rev=new TextBox{Text="01"},project=new TextBox(),dest=new TextBox();
 CheckBox stamp=new CheckBox{Text="Cập nhật khung tên",Checked=false},pdf=new CheckBox{Text="PDF gộp",Checked=true},dwg=new CheckBox{Text="DWG",Checked=true};
 readonly ComboBox dwgMode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
 TreeView tree=new SheetTree{CheckBoxes=true,HideSelection=false,BorderStyle=BorderStyle.None};
 ListBox output=new ListBox{BorderStyle=BorderStyle.None,HorizontalScrollbar=false};
 Label hint=new Label{AutoEllipsis=true};
 TableLayoutPanel settings;
 bool busy;
 public Job Plan;bool noPdf,noDwg;
 TableLayoutPanel Grid(int[] cols,params int[] heights){
  var t=new PaperPanel{Dock=DockStyle.Fill,Margin=Padding.Empty,ColumnCount=cols.Length,RowCount=heights.Length};
  foreach(var c in cols)t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,c));
  foreach(var h in heights)t.RowStyles.Add(new RowStyle(h==0?SizeType.Percent:SizeType.Absolute,h==0?100:U(h)));
  return t;
 }
 void Add(TableLayoutPanel t,Control c,int x,int y,int span=1){
  c.Dock=DockStyle.Fill;c.Margin=new Padding(U(4),U(3),U(4),U(3));t.Controls.Add(c,x,y);t.SetColumnSpan(c,span);
  if(c is ComboBox b){
   b.DropDownStyle=ComboBoxStyle.DropDownList;b.DropDownWidth=U(440);
   b.DrawMode=DrawMode.OwnerDrawFixed;b.ItemHeight=U(19);
   b.DrawItem-=DrawChoice;b.DrawItem+=DrawChoice;
  }
 }
 void DrawChoice(object sender,DrawItemEventArgs e){
  var box=(ComboBox)sender;int index=e.Index<0?box.SelectedIndex:e.Index;
  var item=index>=0&&index<box.Items.Count?box.Items[index]:null;
  bool selected=(e.State&DrawItemState.Selected)!=0;
  bool passive=!box.Enabled||item==null;
  string value=item==null?"Chọn mẫu trong Revit":box.GetItemText(item);
  var area=e.Bounds;using(var brush=new SolidBrush(selected?Ink.Accent:box.Enabled?Color.White:Ink.Canvas))e.Graphics.FillRectangle(brush,area);
  area.Inflate(-U(4),0);
  using(var ink=new SolidBrush(selected?Color.White:passive?Ink.Muted:nav))
  using(var fmt=new StringFormat{LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter}){
   e.Graphics.DrawString(value,box.Font,ink,area,fmt);
  }
  e.DrawFocusRectangle();
 }
 Label L(string s)=>new Label{UseMnemonic=false,Text=s,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
 Button B(string s,Action f,bool primary=false){
  var b=new PaperButton(primary){Text=s};b.Click+=(o,e)=>{try{f();}catch(Exception ex){MessageBox.Show(this,ex.Message,"X-MEP · Kiểm tra",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};return b;
 }
 public Window(DB.Document d,List<Row> list,Row first){
  rows=list;
  Text="X-MEP   •   Phát hành bản vẽ   ·   "+Rules.ProductVersion+"   /   "+d.Title+"   /   Revit "+d.Application.VersionNumber;
  Font=new Font("Segoe UI",9.5f);BackColor=Color.FromArgb(239,245,249);ForeColor=nav;

  StartPosition=FormStartPosition.CenterScreen;
  project.Text=System.Text.RegularExpressions.Regex.Split(d.Title,@"[-_ .]")[0];
  date.Format=DateTimePickerFormat.Custom;date.CustomFormat="dd'/'MM'/'yyyy";
  seed.Items.AddRange(rows.ToArray());
  dest.Text="";
  foreach(var x in DB.ExportPDFSettings.ListNames(d))pdfSet.Items.Add(x);
  foreach(var x in DB.BaseExportOptions.GetPredefinedSetupNames(d))dwgSet.Items.Add(x);
  noPdf=pdfSet.Items.Count==0; noDwg=dwgSet.Items.Count==0;
  if(noPdf)pdfSet.Items.Add("Chưa có mẫu · mặc định Revit");
  if(noDwg)dwgSet.Items.Add("Chưa có mẫu · mặc định Revit");
  var active=DB.ExportPDFSettings.GetActivePredefinedSettings(d);
  pdfSet.SelectedIndex=active!=null&&pdfSet.Items.Contains(active.Name)?pdfSet.Items.IndexOf(active.Name):pdfSet.Items.Count==1?0:-1;
  dwgSet.SelectedIndex=dwgSet.Items.Count==1?0:-1;
  Setup(d.Title);  seed.SelectedIndexChanged+=(o,e)=>{if(seed.SelectedItem is Row r)Fill(r);};
  tree.AfterCheck+=OnSheetCheck;
  project.TextChanged+=(o,e)=>RefreshList();
  rev.TextChanged+=(o,e)=>{if(!suggestingRev){customCommon=true;ScheduleStamp();}};
  rev.Validated+=(o,e)=>{if(WecFields&&rev.Text.Trim()=="0")rev.Text="00";};
  date.ValueChanged+=(o,e)=>ScheduleStamp();pdf.CheckedChanged+=(o,e)=>RefreshList();dwg.CheckedChanged+=(o,e)=>RefreshList();dwgMode.SelectedIndexChanged+=(o,e)=>RefreshList();
  seed.SelectedItem=first;
 }
 void RestorePlan(){
  var plan=VerifiedSet.Recent(rows.First().Sheet.Document);
  if(plan==null)throw new InvalidOperationException("Chưa có bộ đã chuẩn bị trong phiên này.");
  var ordered=rows.Where(x=>plan.Ids.Contains(x.Sheet.UniqueId)).ToList();
  Require(ordered.Count==plan.Ids.Count,"Danh sách Sheet đã thay đổi. Chọn lại bộ.");
  seed.SelectedItem=ordered.First();
  SelectSet(x=>plan.Ids.Contains(x.Sheet.UniqueId));
  customCommon=true;project.Text=plan.Project;date.Value=plan.Date;rev.Text=plan.Rev;
  pdf.Checked=plan.Pdf;dwg.Checked=plan.Dwg;dwgMode.SelectedIndex=plan.MergeDwg?1:0;
  paper.SelectedItem=plan.Paper;
  inkMode.SelectedIndex=plan.BlackLines?0:1;
  pdfSet.SelectedIndex=noPdf?0:pdfSet.Items.IndexOf(plan.PdfSetup??"");
  dwgSet.SelectedIndex=noDwg?0:dwgSet.Items.IndexOf(plan.DwgSetup??"");
  if(dateField.Items.Contains(plan.DateField))dateField.SelectedItem=plan.DateField;
  if(revField.Items.Contains(plan.RevField))revField.SelectedItem=plan.RevField;
  groupRevs.Clear();foreach(var item in plan.Overrides)groupRevs.Add(item.Key,item.Value);
  stamp.Checked=plan.Update;
  if(string.IsNullOrWhiteSpace(dest.Text))dest.Text=plan.Folder;
  RefreshList();
 }
 void ScheduleStamp(){
  if(!stamp.Checked)stamp.Checked=true;
  else RefreshList();
 }
 void Fill(Row r){
  BuildTree(r,new HashSet<Row>(rows.Where(x=>x.Group==r.Group)));
  var choices=Stamp.Fields(r).Distinct().OrderBy(x=>x).ToArray();
  dateField.Items.Clear();revField.Items.Clear();dateField.Items.Add(Stamp.Issue);revField.Items.Add(Stamp.Native);
  dateField.Items.AddRange(choices);revField.Items.AddRange(choices);dateField.SelectedIndex=revField.SelectedIndex=0;if(r.Blocks.Count==1&&Wec.Match(r.Blocks[0].Symbol.FamilyName)){revField.Items.Add(Wec.Mode);revField.SelectedItem=Wec.Mode;}RefreshList();
 }
 void RefreshList(){
  tree.BeginUpdate();chosen.Clear();
  try{CollectSelection();SyncFields();PaintRevs();RefreshNames();}finally{tree.EndUpdate();}
 }
 void RefreshNames(){
  output.BeginUpdate();output.Items.Clear();fitted.Clear();
  try{
   if(chosen.Any(r=>!Mapped(r))){
    output.Items.Add("Có Sheet chưa xác định khối, tầng hoặc hệ.");
    output.Items.Add("Chọn nhóm màu cam rồi bấm Phân nhóm…");
    hint.Text="Cần phân nhóm trước khi xuất.";State(false);return;
   }
   Root(project.Text,date.Value,CommonCode);
   foreach(var k in new[]{pdf.Checked?"PDF":"",dwg.Checked?"DWG":""}.Where(x=>x!="")) foreach(var g in chosen.GroupBy(x=>x.Group)){
    foreach(var part in Distribution.Parts(g,k,dwgMode.SelectedIndex==1)){
     var path=Distribution.Leaf(chosen,part[0],k,dwgMode.SelectedIndex==1);
     output.Items.Add(path+(k=="PDF"?"    ·    "+part.Count+" trang":dwgMode.SelectedIndex==1?"    ·    "+part.Count+" Layout":""));
    }
   }
   State(true);
  }catch(Exception e){hint.Text=e.Message+" · Kiểm tra mã, Rev hoặc phân nhóm.";State(false);}
  finally{output.EndUpdate();output.Invalidate();}
 }
 bool Edit(string title,string[] labels,Control[] boxes){
  using(var f=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,Font=Font,ClientSize=new Size(U(590),U(55+boxes.Length*47)),AutoScaleMode=AutoScaleMode.None,MinimizeBox=false,MaximizeBox=false}){
   settings=Grid(new[]{32,68},Enumerable.Repeat(46,boxes.Length+1).ToArray());f.Controls.Add(settings);
   for(int i=0;i<boxes.Length;i++){Add(settings,L(labels[i]),0,i);Add(settings,boxes[i],1,i);}
   var cancel=B("Hủy",()=>f.DialogResult=DialogResult.Cancel);f.CancelButton=cancel;Add(settings,cancel,0,boxes.Length);
   Add(settings,B("Xác nhận",()=>f.DialogResult=DialogResult.OK,true),1,boxes.Length);
   bool ok=f.ShowDialog(this)==DialogResult.OK;foreach(var box in boxes)settings.Controls.Remove(box);return ok;
  }
 }
 void Fields(){
  int a=dateField.SelectedIndex,b=revField.SelectedIndex;
  if(!Edit("Ghi trực tiếp vào dự án",new[]{"Ngày trình","Rev"},new Control[]{dateField,revField})){dateField.SelectedIndex=a;revField.SelectedIndex=b;}RefreshList();
 }
 void Group(){
  var r=GroupTarget();if(r==null)return;
  var fields=new[]{new TextBox{Text=r.Block},new TextBox{Text=r.Floor},new TextBox{Text=r.SystemName}};
  if(Edit("Phân nhóm · "+GroupCaption(r),new[]{"Khối","Tầng","Hệ"},fields)){
   var a=fields.Select(c=>Token(c.Text)).ToArray();
   foreach(var x in rows.Where(x=>x.Group==r.Group)){x.Block=a[0];x.Floor=a[1];x.SystemName=a[2];}ResetFloors();BuildTree(r,new HashSet<Row>(chosen));
   RefreshList();
  }
 }
 void Submit(int mode){
  if(!revGrid.EndEdit())throw new InvalidOperationException("Xác nhận Rev riêng trước khi tiếp tục.");
  if(WecFields&&rev.Text.Trim()=="0")rev.Text="00";
  if(mode==1&&!stamp.Checked)stamp.Checked=true;
  bool update=mode==1||(mode==3||mode==4||mode==5)&&stamp.Checked;
  if(mode==0&&chosen.Count==0)throw new InvalidOperationException("Chọn Sheet để xem thử.");
  var items=mode==0?new List<Row>{chosen.Contains((Row)seed.SelectedItem)?(Row)seed.SelectedItem:chosen[0]}:chosen.ToList();
  Plan=new Job{BlackLines=inkMode.SelectedIndex==0,Paper=(string)paper.SelectedItem,OfferFirst=!update&&(mode==3||mode==4||mode==5),Items=items,Date=date.Value.ToString("dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture),Rev=CommonCode,Project=project.Text,Folder=dest.Text,DateField=(string)dateField.SelectedItem,RevField=(string)revField.SelectedItem,Update=update,PDF=mode!=1&&pdf.Checked,DWG=mode!=1&&dwg.Checked,MergeDwg=dwg.Checked&&dwgMode.SelectedIndex==1,Preview=mode==0,Prepare=mode==5,DwgSetup=dwgSet.Items.Count>0&&dwgSet.SelectedIndex>=0&&!noDwg?dwgSet.Text:null,PdfSetup=pdfSet.Items.Count>0&&pdfSet.SelectedIndex>=0&&!noPdf?pdfSet.Text:null,RootName=""};
  foreach(var row in items)if(groupRevs.TryGetValue(row.Group,out var own))Plan.Overrides[row.Group]=WecFields?Wec.Code(own):own;
  if(mode==1&&Plan.Rev==""&&items.Count>0&&items.All(r=>Plan.Overrides.ContainsKey(r.Group)))Plan.Rev=Plan.Revision(items[0]);
  var report=Inspect(Plan);PaintRevs();RefreshNames();
  Plan.Warnings=string.Join("\n",report.Lines.Where(x=>!x.Notice));
  if(report.Errors==0)Plan.RootName=Root(Plan.Project,date.Value,Plan.Rev);
  if(mode==4||mode==5||report.Lines.Count>0||update){
   using(var f=ReviewForm(report,Plan,mode==4)){
    if(f.ShowDialog(this)!=DialogResult.OK||report.Errors!=0)return;
   }
  }
  DialogResult=DialogResult.OK;
 }
}
}
