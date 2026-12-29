using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
namespace XMEP.Issue {
 internal static class Ink {
  internal static readonly Color Navy=Color.FromArgb(20,44,66),Accent=Color.FromArgb(0,112,112),
   Muted=Color.FromArgb(72,96,116),Line=Color.FromArgb(211,223,232),Canvas=Color.FromArgb(240,245,248),
   Mint=Color.FromArgb(222,246,241),Aqua=Color.FromArgb(102,231,207),Red=Color.FromArgb(180,54,47);
  internal static bool Motion=>!SystemInformation.HighContrast&&SystemInformation.IsMenuAnimationEnabled&&!SystemInformation.TerminalServerSession;
  internal static Color Mix(Color a,Color b,double t)=>Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));
  internal static GraphicsPath Round(RectangleF r,float radius){
   var p=new GraphicsPath();float d=Math.Min(Math.Min(r.Height,r.Width),radius*2);
   if(d<1){p.AddRectangle(r);return p;}
   p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
   p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
  }
  internal static void Tile(Graphics g,RectangleF r,float radius,Color bg,Color edge){
   if(r.Width<=0||r.Height<=0)return;
   var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
   using(var p=Round(r,radius))using(var brush=new SolidBrush(bg))using(var pen=new Pen(edge)){
    g.FillPath(brush,p);if(edge.A>0)g.DrawPath(pen,p);
   }g.SmoothingMode=old;
  }
  internal static void Text(Graphics g,string text,Font font,Rectangle rect,Color color,TextFormatFlags align=TextFormatFlags.Left){
   if(rect.Width<=0||rect.Height<=0)return;
   TextRenderer.DrawText(g,text,font,rect,color,align|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping);
  }
  internal static string Fit(string text,Font f,int width){
   if(string.IsNullOrEmpty(text)||width<40)return text;
   int Size(string a)=>TextRenderer.MeasureText(a,f,System.Drawing.Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width;
   if(Size(text)<=width)return text;
   int tail=text.LastIndexOf("ZONE ",StringComparison.OrdinalIgnoreCase);
   if(tail<0||tail+5>=text.Length||!char.IsDigit(text[tail+5]))
    tail=text.LastIndexOf("TẦNG ",StringComparison.OrdinalIgnoreCase);
   if(tail<0||Size(text.Substring(tail))>width*0.6){
    var cut=text.LastIndexOf(" · ",StringComparison.Ordinal);
    if(cut<0)cut=text.LastIndexOf('.');
    if(cut<0||text.Length-cut>24)return text;
    tail=cut;
   }
   string suffix=text.Substring(tail);
   int left=0,right=tail;
   while(left<right){
    int i=(left+right+1)/2;
    if(Size(text.Substring(0,i)+"… "+suffix)<=width-3)left=i;else right=i-1;
   }
   int space=text.LastIndexOf(' ',Math.Max(0,left-1));
   if(space>left-8&&space>12)left=space;
   return text.Substring(0,left).TrimEnd(' ',',')+"… "+suffix;
  }
  internal static void Mark(Graphics g,int x,int y,int size){
   var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;g.TranslateTransform(x,y);g.ScaleTransform(size/40f,size/40f);
   using(var p=new Pen(Aqua,2.1f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}){
    g.DrawLines(p,new Point[]{new Point(2,27),new Point(20,37),new Point(38,27)});
    g.DrawLines(p,new Point[]{new Point(2,20),new Point(20,30),new Point(38,20)});
    p.Color=Color.White;g.DrawPolygon(p,new Point[]{new Point(2,13),new Point(20,3),new Point(38,13),new Point(20,23)});
    p.Color=Aqua;g.DrawLine(p,14,13,20,10);g.DrawLine(p,20,10,26,13);
   }g.Restore(state);
  }
  internal static void Banner(Graphics g,Rectangle r,int u){
   if(r.Width<2||r.Height<2)return;
   using(var bg=new LinearGradientBrush(r,Color.FromArgb(17,40,64),Color.FromArgb(15,68,82),0f))g.FillRectangle(bg,r);
   var state=g.Save();g.SetClip(r,CombineMode.Intersect);g.SmoothingMode=SmoothingMode.AntiAlias;g.TranslateTransform(r.Right,u*-5);g.ScaleTransform(u,u);
   using(var p=new Pen(Color.FromArgb(24,Aqua),1)){
    for(int i=0;i<5;i++)g.DrawLines(p,new Point[]{new Point(-425,88+i*9),new Point(-275,5+i*9),new Point(-172,5+i*9),new Point(-26,86+i*9),new Point(52,86+i*9)});
    g.DrawLine(p,-335,0,-190,82);g.DrawLine(p,-190,82,-16,-8);
   }g.Restore(state);
  }
 }
 internal sealed class PaperButton:Button {
  readonly bool primary; readonly Timer timer=new Timer{Interval=24};
  readonly Stopwatch clock=new Stopwatch();
  bool hot,held;double from,hover;
  internal PaperButton(bool main=false){
   primary=main;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
   BackColor=Color.White;ForeColor=main?Color.White:Ink.Navy;
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
   timer.Tick+=(s,e)=>{double t=Math.Min(1,clock.Elapsed.TotalMilliseconds/135d);
    hover=from+((hot?1:0)-from)*(1-(1-t)*(1-t));if(t>=1)timer.Stop();Invalidate();};
  }
  void HoverTo(bool on){
   hot=on;from=hover;
   if(Ink.Motion&&Visible&&Enabled){clock.Restart();timer.Start();}
   else {hover=on?1:0;Invalidate();}
  }
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);HoverTo(true);}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);held=false;HoverTo(false);}
  protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);held=true;Invalidate();}
  protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);held=false;Invalidate();}
  protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(!Enabled){held=hot=false;hover=0;timer?.Stop();}}
  protected override void Dispose(bool disposing){if(disposing)timer?.Dispose();base.Dispose(disposing);}
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;g.Clear(Parent?.BackColor??Color.White);
   var fill=primary?Ink.Mix(Ink.Accent,Color.FromArgb(0,135,124),hover):Ink.Mix(Color.White,Ink.Mint,hover);
   if(held)fill=primary?Color.FromArgb(0,87,89):Color.FromArgb(206,239,236);
   if(!Enabled)fill=Color.FromArgb(236,241,244);
   var edge=primary||!Enabled?fill:Focused?Ink.Accent:Ink.Mix(Ink.Line,Ink.Accent,hover);
   Ink.Tile(g,new Rectangle(0,0,Width-1,Height-1),Font.Height*.34f,fill,edge);
   var box=ClientRectangle;box.Inflate(-3,0);if(held)box.Y++;
   Ink.Text(g,Text,Font,box,Enabled?ForeColor:Color.FromArgb(112,132,146),TextFormatFlags.HorizontalCenter);
   if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),ForeColor,fill);
  }
 }
 internal sealed class SheetTree:TreeView {
  protected override CreateParams CreateParams {
   get {var data=base.CreateParams;data.Style|=0x8000;return data;} // TVS_NOHSCROLL
  }
 }
 internal sealed class PaperPanel:TableLayoutPanel {
  public PaperPanel(){DoubleBuffered=true;ResizeRedraw=true;}
 }
 internal sealed class Mast:Control {
  readonly string project;readonly float scale;
  string[] numbers={"0","0","0"};
  readonly Font title,num,normal;
  int U(int k)=>(int)Math.Round(k*scale);
  internal Mast(string name,float s,Font f){
   project=name;scale=s;DoubleBuffered=ResizeRedraw=true;
   title=new Font("Segoe UI Semibold",13.5f);num=new Font("Segoe UI Semibold",14f);normal=new Font(f.FontFamily,9f);
   AccessibleName="Phát hành bản vẽ";
  }
  internal void Counts(int sheets,int sets,int files,bool pending){
   numbers=new[]{sheets.ToString(),sets.ToString(),pending?"—":files.ToString()};
   AccessibleDescription=sheets+" Sheet, "+sets+" bộ, "+numbers[2]+" tệp";Invalidate();
  }
  protected override void Dispose(bool disposing){if(disposing){title.Dispose();normal.Dispose();num.Dispose();}base.Dispose(disposing);}
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;Ink.Banner(g,ClientRectangle,Math.Max(1,U(1)));Ink.Mark(g,U(20),(Height-U(35))/2,U(35));
   int x=U(69),end=Width-U(316);
   Ink.Text(g,"Phát hành bản vẽ",title,new Rectangle(x,U(5),end-x,U(28)),Color.White);
   Ink.Text(g,project+"    /    Revit 2024    /    X-MEP "+Rules.ProductVersion,normal,new Rectangle(x,U(32),end-x,U(23)),Color.FromArgb(188,214,225));
   int i=0;
   foreach(var label in new[]{"Sheet","Bộ bản vẽ","Tệp xuất"}){
    int left=end+i*U(99);
    using(var p=new Pen(Color.FromArgb(50,Color.White)))g.DrawLine(p,left,U(12),left,Height-U(12));
    Ink.Text(g,numbers[i],num,new Rectangle(left,U(5),U(99),U(28)),Ink.Aqua,TextFormatFlags.HorizontalCenter);
    Ink.Text(g,label,normal,new Rectangle(left,U(32),U(99),U(23)),Color.White,TextFormatFlags.HorizontalCenter);i++;
   }
  }
 }
}
