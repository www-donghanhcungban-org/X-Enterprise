using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
namespace XMEP.Issue {
partial class Window {
 readonly LinkLabel missingLink=new LinkLabel{TextAlign=ContentAlignment.MiddleRight,LinkColor=Color.FromArgb(153,77,6),LinkBehavior=LinkBehavior.HoverUnderline,AutoEllipsis=true};
 Font emphasis,smallBold;
 sealed class GroupLine {
  public string Title,Code;
  public Color Ink,Fill;
  public int Total,Count;
  public Row First;
  public bool IsFloor;
 }
 sealed class SheetLine{
  public string Number,Title,Full,Display;public int Span;
 }
 readonly Dictionary<Row,SheetLine> sheetInfo=new Dictionary<Row,SheetLine>();
 static bool Known(string s)=>!string.IsNullOrWhiteSpace(s)&&!s.Contains("?");
 static bool Mapped(Row r)=>Known(r.Block)&&Known(r.Floor)&&Known(r.SystemName);
 static string FloorLabel(string s){
  var parts=s.Split(new[]{" / "},StringSplitOptions.None);
  return parts.Length==2?"Khối "+parts[0]+"    /    Tầng "+parts[1]:s;
 }
 static string GroupCaption(Row r){
  if(Mapped(r))return FloorLabel(r.FloorKey)+"    /    "+r.SystemName;
  var words=r.Group.Split(new[]{" / "},StringSplitOptions.RemoveEmptyEntries)
   .Where(Known).Select(x=>Regex.Replace(x,@"^(?:[A-Z]|\d+)\.\s+","")).ToArray();
  return words.Length==0?"Chưa rõ khối, tầng và hệ":string.Join("  ·  ",words);
 }
 static GroupLine Describe(Row r,IEnumerable<Row> list){
  var a=new GroupLine{First=r,Code="",Title=GroupCaption(r),Ink=Color.FromArgb(142,68,0),Fill=Color.FromArgb(255,243,218)};
  if(!Mapped(r)){a.Code="Thiếu";return a;}
  var code=Regex.Split(r.SystemName.ToUpperInvariant(),@"[\s_-]+")[0];
  a.Code=code;
  switch(code){
   case "DUCT":a.Title="Ống gió";a.Ink=Color.FromArgb(19,82,157);a.Fill=Color.FromArgb(225,239,255);break;
   case "PIPE":a.Title=list.Any(x=>Regex.IsMatch(x.Sheet.Name,@"ỐNG ĐỒNG\s*[,/]\s*NƯỚC NGƯNG",RegexOptions.IgnoreCase))?"Ống đồng và nước ngưng":"Đường ống";a.Ink=Color.FromArgb(0,104,84);a.Fill=Color.FromArgb(216,246,237);break;
   case "RCP":a.Title="Mặt bằng trần";a.Ink=Color.FromArgb(100,59,161);a.Fill=Color.FromArgb(240,233,255);break;
   default:a.Code="Hệ";a.Title=r.SystemName.Replace('_',' ');a.Ink=Color.FromArgb(42,73,96);a.Fill=Color.FromArgb(231,239,245);break;
  }
  if(code=="DUCT"||code=="PIPE"||code=="RCP"){
   var suffix=r.SystemName.Substring(code.Length).Trim(' ','_','-');
   if(suffix.Length>0&&!string.Equals(suffix,r.Floor.TrimStart('0')+"F",StringComparison.OrdinalIgnoreCase))a.Title+=" · "+suffix.Replace('_',' ');
  }
  return a;
 }
 void ConfigureBrowser(){
  tree.ItemHeight=U(28);tree.Indent=U(17);
  tree.FullRowSelect=true;tree.ShowLines=false;tree.ShowRootLines=true;tree.Scrollable=true;
  emphasis=new Font(Font,FontStyle.Bold);smallBold=new Font(Font.FontFamily,Font.Size*0.91f,FontStyle.Bold);
  tree.DrawMode=TreeViewDrawMode.OwnerDrawText;tree.DrawNode+=PaintLine;
  tree.Resize+=(o,e)=>tree.Invalidate();
  tree.Disposed+=(o,e)=>{emphasis.Dispose();smallBold.Dispose();};
  floor.FormattingEnabled=true;floor.Format+=(s,e)=>{if(e.ListItem is string k)e.Value=FloorLabel(k);};
  tree.AccessibleName="Bản vẽ theo khối, tầng và hệ";
  foreach(var row in rows){
   string code=row.Sheet.SheetNumber;
   var match=Regex.Match(code,@"(?:^|-)(\d{2,}[.]\d+)$");
   var title=row.Sheet.Name;
   sheetInfo.Add(row,new SheetLine{Number=match.Success?match.Groups[1].Value:code,Title=title,Full=code+"  "+title});
  }
 }
 void UpdateMissing(){
  int n=rows.Count(x=>!Mapped(x));
  missingLink.Visible=n!=0;missingLink.Text="Chưa phân nhóm ("+n+")";
 }
 void LocateMissing(){
  var section=tree.Nodes.Cast<TreeNode>().FirstOrDefault(n=>!Mapped(((GroupLine)n.Tag).First));
  if(section==null)return;
  section.Expand();var group=section.Nodes[0];tree.SelectedNode=group;group.EnsureVisible();tree.TopNode=section;tree.Focus();
 }
 Row GroupTarget(){
  var node=tree.SelectedNode;
  if(node==null)node=tree.Nodes.Cast<TreeNode>().SelectMany(t=>t.Nodes.Cast<TreeNode>()).FirstOrDefault(g=>((GroupLine)g.Tag).Count>0);
  if(node==null)return null;
  if(node.Tag is Row r)return r;
  var data=(GroupLine)node.Tag;
  if(!data.IsFloor||node.Nodes.Count==1)return data.First;
  node.Expand();tree.Focus();node.Nodes[0].EnsureVisible();
  MessageBox.Show(this,"Chọn dòng hệ hoặc một Sheet trong nhóm cần đổi.","Phân nhóm",MessageBoxButtons.OK,MessageBoxIcon.Information);
  return null;
 }
 void BuildTree(Row focus,HashSet<Row> selected){
  busy=true;tree.BeginUpdate();
  try{
   tree.Nodes.Clear();
   var floors=rows.GroupBy(x=>Mapped(x)?x.FloorKey:"")
    .OrderBy(g=>g.Contains(focus)?0:g.Key==""?1:g.First().Block==focus.Block?2:3)
    .ThenBy(g=>Rules.Key(g.Key));
   TreeNode current=null;
   foreach(var level in floors){
    bool unknown=level.Key=="";
    var floorLine=new GroupLine{IsFloor=true,First=level.First(),Title=unknown?"Chưa phân nhóm":FloorLabel(level.Key),
     Ink=unknown?Color.FromArgb(142,68,0):nav,Fill=unknown?Color.FromArgb(255,245,225):Color.FromArgb(237,243,248)};
    var parent=new TreeNode(floorLine.Title){Tag=floorLine};
    tree.Nodes.Add(parent);
    foreach(var g in level.GroupBy(x=>x.Group).OrderBy(g=>g.Key==focus.Group?0:g.Key.Contains("?")?1:2).ThenBy(g=>Rules.Key(g.Key))){
     var info=Describe(g.First(),g);
     var label=info.Title+" ("+info.Code+")";
     var group=new TreeNode(label){Tag=info,ToolTipText=(g.Key.Contains("?")?"Chưa khai báo trong Project Browser":g.Key)+"\n"+g.Count()+" Sheet"};
     parent.Nodes.Add(group);
     var repeats=new HashSet<string>(g.GroupBy(x=>sheetInfo[x].Number).Where(x=>x.Count()>1).Select(x=>x.Key));
     foreach(var x in g){
      var line=sheetInfo[x];
      if(repeats.Contains(line.Number))line.Number=x.Sheet.SheetNumber;
      group.Nodes.Add(new TreeNode(line.Number+"   "+line.Title){Tag=x,Checked=selected.Contains(x),ToolTipText=line.Full});
     }
     if(g.Key==focus.Group){current=group;group.Expand();}
    }
    if(level.Contains(focus)||level.Any(selected.Contains))parent.Expand();
   }
   if(current!=null){tree.SelectedNode=current;tree.TopNode=current.Parent;}
  }finally{tree.EndUpdate();busy=false;}
 }
 void OnSheetCheck(object sender,TreeViewEventArgs e){
  if(busy)return;
  busy=true;tree.BeginUpdate();
  try{
   ApplyBelow(e.Node,e.Node.Checked);
   tree.SelectedNode=e.Node;
  }finally{tree.EndUpdate();busy=false;}
  RefreshList();
 }
 void ApplyBelow(TreeNode parent,bool on){
  foreach(TreeNode child in parent.Nodes){child.Checked=on;ApplyBelow(child,on);}
 }
 void CollectSelection(){
  busy=true;
  try{
   var set=new HashSet<Row>();
   foreach(TreeNode section in tree.Nodes){
    var level=(GroupLine)section.Tag;level.Count=level.Total=0;
    foreach(TreeNode group in section.Nodes){
     var item=(GroupLine)group.Tag;item.Count=0;item.Total=group.Nodes.Count;
     foreach(TreeNode sheet in group.Nodes)if(sheet.Checked){item.Count++;set.Add((Row)sheet.Tag);}
     bool full=item.Count==item.Total;if(group.Checked!=full)group.Checked=full;
     level.Total+=item.Total;level.Count+=item.Count;
    }
    bool all=level.Count==level.Total;if(section.Checked!=all)section.Checked=all;
   }
   // Never use the visual hierarchy to determine the order of sheets in output.
   chosen.AddRange(rows.Where(set.Contains));tree.Invalidate();
  }finally{busy=false;}
 }
 void PaintLine(object sender,DrawTreeNodeEventArgs e){
  var n=e.Node;if(n==null||n.Bounds.Height==0)return;
  int h=n.Bounds.Height, x=n.Bounds.Left, y=n.Bounds.Top, right=tree.ClientSize.Width-U(4);
  if(right<=x)return;
  bool focus=n.IsSelected&&tree.Focused;
  var g=e.Graphics;
  void Box(Color c,int start,int w,int dy=0){
   if(w<1)return;using(var brush=new SolidBrush(c))g.FillRectangle(brush,start,y+dy,w,h-2*dy);
  }
  void Draw(string text,int from,int to,Font f,Color col,TextFormatFlags extra=TextFormatFlags.Left){
   if(to<=from)return;
   TextRenderer.DrawText(g,text,f,new Rectangle(from,y,to-from,h),col,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.PreserveGraphicsClipping|extra);
  }
  Color dim=Color.FromArgb(78,94,112);
  if(n.Tag is GroupLine a){
   bool any=a.Count>0;
   Box(a.IsFloor?a.Fill:focus?Color.FromArgb(232,244,250):any?Color.FromArgb(242,250,250):Color.White,x,right-x);
   var total=a.Count+" / "+a.Total;int end=right-U(9);
   int tx=end-Math.Max(U(50),TextRenderer.MeasureText(total,smallBold).Width);
   Draw(total,tx,end,smallBold,any?teal:dim,TextFormatFlags.Right);
   if(a.IsFloor){
    Draw(a.Title,x+U(7),tx-U(7),emphasis,a.Ink);
   }else{
    var w=U(55);int p=x+U(5);
    Ink.Tile(g,new Rectangle(p,y+U(3),w,h-U(6)),U(5),a.Fill,Color.Transparent);Draw(a.Code,p,p+w,smallBold,a.Ink,TextFormatFlags.HorizontalCenter);
    Draw(a.Title,p+w+U(9),tx-U(5),emphasis,a.Ink);
   }
  }else if(n.Tag is Row row){
   var data=sheetInfo[row];int w=Math.Min(U(150),Math.Max(U(63),TextRenderer.MeasureText(data.Number,Font).Width+U(5)));
   Box(focus?Ink.Mint:n.Index%2==0?Color.White:Color.FromArgb(249,251,252),x,right-x);
   Draw(data.Number,x+U(4),x+w-U(2),Font,dim);
   int available=right-U(3)-x-w;
   if(data.Span!=available||data.Display==null){data.Span=available;data.Display=Ink.Fit(data.Title,Font,available);}
   Draw(data.Display,x+w,right-U(3),Font,nav);
  }
  if(focus)ControlPaint.DrawFocusRectangle(g,new Rectangle(x,y,right-x,h));
 }
}
}
