using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.IO;
using System.Runtime.InteropServices;
using DB=Autodesk.Revit.DB;
namespace XMEP.Issue {
 // Contains no live Revit objects. One unit per DWG Sheet, combined file and validation stage.
 internal sealed class IssueProgress {
  readonly object gate=new object();
  readonly Stopwatch watch=Stopwatch.StartNew();
  readonly int total,files,sheets;
  readonly bool preview,update,prepare;
  readonly string frameResult;
  string stage="Chuẩn bị",item="",details="";
  int done;
  Point? lastPlace;
  double lastLevel,lastPhase;
  volatile bool ended;
  internal bool Published,Reused;
  internal readonly DeliveryControl Delivery=new DeliveryControl();
  volatile bool ready,retire;
  IntPtr host;
  int obscured,restored,shown;
  internal Action<string> Report;
  void ReportVisibility(){
   try{
    Report?.Invoke("PROGRESS X-MEP "+Rules.ProductVersion+" covered="+Volatile.Read(ref obscured)+" restored="+Volatile.Read(ref restored)+" reshown="+Volatile.Read(ref shown)+" worker="+(viewError?.Message??"OK"));
   }catch(IOException){}catch(UnauthorizedAccessException){}
  }
  volatile Exception viewError;
  internal IssueProgress(Job j){
   sheets=j.Items.Count;
   files=j.FileCount;
   frameResult=j.Update?(j.Overrides.Count==0?"Đã kiểm Rev "+j.Rev+" · "+j.Date:"Đã kiểm ngày và Rev riêng"):"Giữ nguyên ngày và Rev trên khung tên";
   prepare=j.Prepare;preview=j.Preview;update=j.Update;
   total=1+(update?1:0)+(j.DWG&&j.MergeDwg?sheets:0)+files+(files>0?2:0);
  }
  internal void Stage(string name,string value){lock(gate){stage=name;item=value;}}
  internal void Step(){lock(gate){done++;}}
  internal void ReuseChecked(){lock(gate){done=total-1;}}
  internal void Success(){lock(gate){done=total;Published=true;}}
  internal void Finish(string message){
   lock(gate){
    watch.Stop();ended=true;details=message;
    if(Published){
     stage=prepare?"Đã chuẩn bị xong":files==0?"Đã cập nhật xong":preview?"Đã tạo bản xem thử":"Đã xuất xong";
     item=(Reused?"Đã dùng lại bộ đã kiểm tra.  ":"")+frameResult+(update?" · Chưa lưu dự án":"");
    }else{
     stage=prepare?"Chưa chuẩn bị xong":files==0?"Chưa cập nhật":"Chưa xuất xong";
     item=message.Split('\r','\n').FirstOrDefault()??"Kiểm tra lại dữ liệu";
    }
   }
  }
  // The Revit export temporarily hides owned windows. Paint on an independent STA,
  // then keep the same surface on screen until the final modal view has painted.
  internal static bool Execute(DB.Document d,Job j,IntPtr owner){
   var state=new IssueProgress(j){host=owner};
   var area=Screen.FromHandle(owner).WorkingArea;
   var thread=new Thread(()=>{
    try{using(var view=new ProgressView(state,area,false))Application.Run(view);}
    catch(Exception ex){state.viewError=ex;}
   }){IsBackground=true,Name="X-MEP · Tiến trình xuất"};
   thread.SetApartmentState(ApartmentState.STA);thread.Start();
   try{
    while(!state.ready&&state.viewError==null&&thread.IsAlive&&state.watch.Elapsed.TotalSeconds<8)Thread.Sleep(10);
    if(!state.ready)throw new InvalidOperationException("Không mở được tiến trình. Chưa chạy. "+state.viewError?.Message);
    string result;
    try{result=Output.ProcessWithProgress(d,j,state);}
    catch(Exception ex){result=ex.Message;}
    state.Finish(result);state.ReportVisibility();
    using(var view=new ProgressView(state,area,true)){
     view.ShowDialog(new Host(owner));
    }
    return state.Published;
   }finally{state.retire=true;thread.Join(650);}
  }
  sealed class ProgressView:Form {
   readonly IssueProgress state;
   readonly bool final;
   [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
   [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
   [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
   [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int WindowStyle(IntPtr h,int field);
   [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
   [DllImport("user32.dll")] static extern IntPtr GhostWindowFromHungWindow(IntPtr h);
   const uint Prev=3,NoActivateOrMove=0x0001|0x0002|0x0010|0x0200,ShowOnly=0x0040|0x0004;
   const int ExStyle=-20,ExTopMost=8;
   long nextCheck;
   bool canDetectGhost=true;
   // A native export can reorder the same main window repeatedly without any
   // foreground change. Compare the actual stacking order, not the focus history.
   static bool CoveredBy(IntPtr view,IntPtr host){
    var cursor=view;
    for(int count=0;count<1024;count++){
     var prev=GetWindow(cursor,Prev);
     if(prev==IntPtr.Zero||prev==view||prev==cursor)return false;
     if(prev==host)return true;
     cursor=prev;
    }
    return false;
   }
   void KeepVisible(){
    if(final||state.retire||state.ended||!IsHandleCreated||IsDisposed||Disposing)return;
    long ms=clock.ElapsedMilliseconds;
    if(ms<nextCheck)return;
    nextCheck=ms+110;
    var host=state.host;
    if(host==IntPtr.Zero||IsIconic(host))return;
    if(!IsWindowVisible(host)){
     if(!canDetectGhost)return;
     try{host=GhostWindowFromHungWindow(host);}
     catch(EntryPointNotFoundException){canDetectGhost=false;return;}
     if(host==IntPtr.Zero||!IsWindowVisible(host)||IsIconic(host))return;
    }
    var view=Handle;
    if(IsIconic(view))return;
    if(!IsWindowVisible(view)){
     if(SetWindowPos(view,IntPtr.Zero,0,0,0,0,NoActivateOrMove|ShowOnly))Interlocked.Increment(ref state.shown);
    }
    if(!CoveredBy(view,host))return;
    Interlocked.Increment(ref state.obscured);
    // Put only our own progress window immediately above Revit. Leave dialogs
    // and other apps already above Revit alone. Never join the topmost band.
    var above=GetWindow(host,Prev);
    if(above==view||state.retire||state.ended)return;
    if(above!=IntPtr.Zero&&(WindowStyle(above,ExStyle)&ExTopMost)!=0)above=IntPtr.Zero;
    if(SetWindowPos(view,above,0,0,0,0,NoActivateOrMove)&&!CoveredBy(view,host))
     Interlocked.Increment(ref state.restored);
   }

   const int W=568,H=254;
   static readonly Color Bg=Color.FromArgb(13,29,48),Txt=Color.FromArgb(239,248,255),Dim=Color.FromArgb(171,197,217),Ice=Color.FromArgb(86,235,203),Coral=Color.FromArgb(255,144,133);
   readonly System.Windows.Forms.Timer refresh=new System.Windows.Forms.Timer{Interval=24};
   readonly Button ok=new ActionButton(true),more=new ActionButton(false);
   readonly TextBox note=new TextBox();
   readonly ToolTip help=new ToolTip{AutoPopDelay=15000};
   readonly Font heading=new Font("Segoe UI Semibold",10.5f),big=new Font("Segoe UI Semibold",15.5f),num=new Font("Segoe UI Semibold",22f),caption=new Font("Segoe UI Semibold",9.25f),mini=new Font("Segoe UI",9.5f);
   readonly float scale;
   readonly bool animate=Ink.Motion;
   readonly Stopwatch clock=Stopwatch.StartNew();
   readonly string context,summary;
   bool complete,ack,good;
   string line="",sub="",tag="",duration="",step="",oldSub="";
   double now,startValue,value,lastChange,shift,epoch,finishStart,angle;
   int target=-1,number;
   Bitmap art;
   int U(int n)=>(int)Math.Round(n*scale);
   Rectangle Box(int x,int y,int w,int h)=>new Rectangle(U(x),U(y),U(w),U(h));
   static double Limit(double n)=>Math.Max(0,Math.Min(1,n));
   static double Ease(double n){n=Limit(n);return n*n*(3-2*n);}
   static float Wave(double n)=>(float)(.5-.5*Math.Cos(n*2*Math.PI));
   protected override bool ShowWithoutActivation=>true;
   sealed class ActionButton:Button {
    readonly bool active;bool hot,down;
    internal ActionButton(bool main){
     active=main;DoubleBuffered=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;BackColor=Bg;ForeColor=main?Bg:Txt;
     SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=down=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=true;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
     var g=e.Graphics;g.Clear(Bg);
     Color fill=active?(down?Color.FromArgb(46,192,174):hot?Color.FromArgb(143,247,221):Ice):hot?Color.FromArgb(39,71,94):Color.FromArgb(28,50,72);
     Ink.Tile(g,new Rectangle(0,0,Width-1,Height-1),Height*.22f,fill,Focused&&ShowFocusCues?Color.White:fill);
     Ink.Text(g,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.HorizontalCenter);
    }
   }
   public ProgressView(IssueProgress data,Rectangle screen,bool terminal){
    state=data;final=terminal;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
    Font=mini;scale=Math.Max(1f,Font.Height/17f);
    Text="X-MEP  ·  Phát hành bản vẽ";FormBorderStyle=FormBorderStyle.None;
    ControlBox=false;ShowInTaskbar=!final;StartPosition=FormStartPosition.Manual;
    ClientSize=new Size(U(W),U(H));BackColor=Bg;ForeColor=Txt;
    Location=new Point(screen.Left+(screen.Width-Width)/2,screen.Top+(screen.Height-Height)/2);
    lock(state.gate){
     if(final&&state.lastPlace.HasValue&&screen.IntersectsWith(new Rectangle(state.lastPlace.Value,Size)))Location=state.lastPlace.Value;
     startValue=value=state.lastLevel;angle=state.lastPhase;
    }
    context=state.prepare?"Chuẩn bị bản vẽ":state.preview?"Xem thử bản vẽ":state.files==0?"Cập nhật khung tên":"Phát hành bản vẽ";
    summary=state.sheets+" Sheet"+(state.files>0?"   ·   "+state.files+" tệp":"");
    more.Text="Chi tiết";ok.Text="OK";more.Font=ok.Font=caption;
    more.Bounds=Box(325,205,100,34);ok.Bounds=Box(435,205,109,34);
    more.Visible=false;
    ok.Visible=!final&&state.files>0;
    if(!final){ok.Text="Hủy xuất";CancelButton=ok;}
    ok.Click+=(o,e)=>{
     if(final&&complete){ack=true;Close();}
     else if(!final)RequestCancel();
    };
    note.Multiline=true;note.ReadOnly=true;note.BackColor=Color.FromArgb(21,42,62);note.ForeColor=Txt;
    note.ScrollBars=ScrollBars.Vertical;note.BorderStyle=BorderStyle.None;note.Visible=false;note.Bounds=Box(24,257,520,133);
    Controls.AddRange(new Control[]{more,ok,note});
    more.Click+=(o,e)=>{
     bool open=!note.Visible;
     ClientSize=new Size(U(W),U(open?408:H));
     note.Visible=open;more.Text=open?"Thu gọn":"Chi tiết";
     if(Bottom>screen.Bottom)Top=Math.Max(screen.Top,screen.Bottom-Height-U(8));
     Invalidate();
    };
    refresh.Interval=animate?24:150;
    refresh.Tick+=(o,e)=>Render();
    Shown+=(o,e)=>{
     Render();Refresh();
     if(final){state.retire=true;AcceptButton=ok;if(animate)refresh.Start();}
     else{state.ready=true;refresh.Start();}
    };
    FormClosing+=(o,e)=>{
     if(e.CloseReason==CloseReason.UserClosing&&(final?!ack:!state.retire)){
      e.Cancel=true;
      if(!final&&state.files>0)RequestCancel();
     }
    };
    LocationChanged+=(o,e)=>{if(!final)lock(state.gate)state.lastPlace=Location;};
    Render();
   }
   // The user can drag the top strip, including during an export.
   protected override void WndProc(ref Message m){
    base.WndProc(ref m);
    if(m.Msg==0x84 && m.Result==(IntPtr)1 && scale>0){
     var pt=PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
     if(pt.Y>=0&&pt.Y<U(48))m.Result=(IntPtr)2;
    }
   }
   protected override void Dispose(bool disposing){
    if(disposing){refresh.Stop();refresh.Dispose();help.Dispose();art?.Dispose();}
    base.Dispose(disposing);
    if(disposing){heading.Dispose();big.Dispose();num.Dispose();caption.Dispose();mini.Dispose();}
   }
   void RequestCancel(){
    ok.Enabled=false;
    ok.Text=state.Delivery.Cancel()?"Đang hủy":"Đã chốt";
   }
   void Render(){
    if(!final){
     if(state.retire){refresh.Stop();Close();return;}
     if(state.ended)return;
     KeepVisible();
    }
    double ms=clock.Elapsed.TotalMilliseconds;
    string main,detail,extra;int n,newTarget;TimeSpan elapsed;
    lock(state.gate){
     if(!final&&state.ended)return;
     good=final&&state.ended&&state.Published;n=Math.Min(state.done,state.total-1);
     newTarget=good?100:Math.Min(99,(int)(100L*state.done/Math.Max(1,state.total)));
     main=state.stage;detail=state.item;extra=state.details;elapsed=state.watch.Elapsed;
    }
    bool first=target<0;
    if(first||newTarget!=target){
     startValue=value;target=newTarget;lastChange=ms;
     if(first){epoch=ms;finishStart=ms;}
     step=n+" / "+state.total+" bước";
    }
    if(first||sub!=detail||main!=raw){
     shift=ms;oldSub=first?"":sub;sub=detail??"";raw=main;
     int sep=main.IndexOf('·');line=(sep<0?main:main.Substring(0,sep)).Trim();
     tag=sep<0?"":main.Substring(sep+1).Trim();
     if(tag.Contains("/")&&line.Contains("DWG"))tag="Sheet "+tag.Replace("/"," / ");
     if(line=="Xuất DWG"||line=="Xuất PDF")line="Đang "+char.ToLowerInvariant(line[0])+line.Substring(1);
     help.SetToolTip(this,main+Environment.NewLine+sub);
     AccessibleDescription=main+" "+sub;
    }
    now=ms;
    value=!animate||final&&!good?target:startValue+(target-startValue)*Ease((ms-lastChange)/420);
    number=good&&value<100?(int)Math.Floor(value):(int)Math.Round(value);
    if(!good)number=Math.Min(number,99);
    duration=elapsed.TotalHours>=1?elapsed.ToString(@"hh\:mm\:ss"):elapsed.ToString(final?@"mm\:ss\.ff":@"mm\:ss");
    if(!final){
     lock(state.gate){state.lastLevel=value;state.lastPhase=angle+ms;}
    }else if(!complete){
     complete=true;note.Text=extra.Replace("\r\n","\n").Replace("\n","\r\n");
     more.Visible=!string.IsNullOrWhiteSpace(extra);
    }
    if(final&&(!good||number==100)&&!ok.Visible)ok.Visible=true;
    if(final&&(!animate||ms-finishStart>=920))refresh.Stop();
    if(first||final)Invalidate();else Invalidate(Box(8,51,552,197));
   }
   string raw="";
   void Label(Graphics g,string text,Font f,Color c,int x,int y,int w,int h,bool right=false){
    Ink.Text(g,text,f,Box(x,y,w,h),c,right?TextFormatFlags.Right:TextFormatFlags.Left);
   }
   protected override void OnPaint(PaintEventArgs e){
    var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
    using(var pen=new Pen(Color.FromArgb(48,78,99))){
     g.DrawRectangle(pen,0,0,Width-1,Height-1);
     g.DrawLine(pen,U(23),U(50),U(W-23),U(50));
    }
    if(e.ClipRectangle.Top<U(51)){
     Ink.Mark(g,U(23),U(13),U(24));
     Label(g,"X-MEP",heading,Ice,56,0,36,50);
     Label(g,context,heading,Txt,101,0,258,50);
     Label(g,summary,mini,Dim,357,0,187,50,true);
    }
    double sec=animate?(angle+now)/1000d:0;
    double end=final?(animate?Limit((now-finishStart)/850):1):0;
    Color tone=final&&!good?Coral:Ice;
    DrawStack(g,sec,end);
    int tagWidth=tag.Length==0?0:Math.Min(U(111),TextRenderer.MeasureText(tag,caption).Width+U(17));
    if(tagWidth>0){
     var r=new Rectangle(U(544)-tagWidth,U(73),tagWidth,U(25));
     Ink.Tile(g,r,U(8),Color.FromArgb(24,60,76),Color.Transparent);
     Ink.Text(g,tag,caption,r,Ice,TextFormatFlags.HorizontalCenter);
    }
    string display=line;
    Font header=TextRenderer.MeasureText(display,big).Width>U(340)-tagWidth?heading:big;
    Label(g,display,header,final?tone:Txt,201,64,343-(int)Math.Ceiling(tagWidth/scale),40);
    double reveal=!animate||oldSub.Length==0?1:Ease((now-shift)/240);
    if(reveal<.5)Label(g,oldSub,mini,Ink.Mix(Dim,Bg,2*reveal),201,105-(int)(reveal*10),343,23);
    else Label(g,sub,mini,Ink.Mix(Bg,Dim,2*reveal-1),201,105+(int)((1-reveal)*10),343,23);
    Label(g,number+"%",num,tone,201,133,113,46);
    if(!final)Label(g,step,mini,Dim,339,138,205,38,true);
    DrawTrack(g,tone,sec);
    var save=g.Save();g.ScaleTransform(scale,scale);
    using(var pen=new Pen(Dim,1.35f){LineJoin=LineJoin.Round,EndCap=LineCap.Round}){
     g.DrawEllipse(pen,25,215,14,14);g.DrawLines(pen,new Point[]{new Point(32,218),new Point(32,222),new Point(35,224)});
    }
    if(!final&&!ok.Visible)for(int i=0;i<3;i++){
     float v=animate?Wave(sec/1.45-i*.147):1;
     using(var brush=new SolidBrush(Ink.Mix(Color.FromArgb(38,83,97),Ice,v)))g.FillEllipse(brush,512+i*13,220-v*3,6,6);
    }
    g.Restore(save);
    Label(g,(final?"Thời gian    ":"Đã chạy    ")+duration,mini,Dim,48,204,255,36);
   }
   void DrawTrack(Graphics g,Color tone,double sec){
    var r=Box(24,184,520,7);
    Ink.Tile(g,r,U(4),Color.FromArgb(38,61,82),Color.Transparent);
    float w=r.Width*(float)value/100;
    if(w<1)return;
    using(var path=Ink.Round(new RectangleF(r.X,r.Y,w,r.Height),r.Height/2f))
    using(var paint=new LinearGradientBrush(new PointF(r.X,0),new PointF(r.X+w,0),final&&!good?Color.FromArgb(218,77,85):Color.FromArgb(53,143,247),tone))g.FillPath(paint,path);
    if(!final&&w>U(12)){
     float x=r.X+w-r.Height/2f,y=r.Y+r.Height/2f;
     float radius=(6+3*Wave(sec/1.5))*scale;
     using(var bg=new SolidBrush(Color.FromArgb(42,tone)))g.FillEllipse(bg,x-radius,y-radius,radius*2,radius*2);
     using(var head=new SolidBrush(Color.FromArgb(226,255,249)))g.FillEllipse(head,x-3*scale,y-3*scale,6*scale,6*scale);
    }
   }
   // Immutable paper artwork, generated once per view at the display scale.
   static readonly PointF[] corners={new PointF(89,65),new PointF(177,109),new PointF(111,142),new PointF(23,98)};
   Bitmap Paper(){
    var bmp=new Bitmap(U(166),U(87),System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
    using(var g=Graphics.FromImage(bmp)){
     g.SmoothingMode=SmoothingMode.AntiAlias;
     using(var transform=new Matrix(.8f*scale,.4f*scale,-.8f*scale,.4f*scale,72*scale,5*scale))g.Transform=transform;
     using(var bg=new LinearGradientBrush(new PointF(0,0),new PointF(105,88),Color.FromArgb(47,131,204),Color.FromArgb(17,68,124)))g.FillRectangle(bg,0,0,110,82.5f);
     using(var grid=new Pen(Color.FromArgb(48,175,239,255),.6f)){
      for(int i=5;i<110;i+=5)g.DrawLine(grid,i,0,i,82);
      for(int i=5;i<83;i+=5)g.DrawLine(grid,0,i,110,i);
     }
     using(var p=new Pen(Color.FromArgb(187,223,249,255),.9f)){
      g.DrawRectangle(p,4,4,102,74);g.DrawLine(p,4,69,106,69);g.DrawLine(p,80,69,80,78);
      g.DrawLine(p,94,69,94,78);g.DrawLine(p,86,73,106,73);
      g.DrawLine(p,9,73,29,73);g.DrawLine(p,9,75,20,75);
      g.DrawRectangle(p,16,16,14,8);g.DrawRectangle(p,16,24,14,3);
      g.DrawRectangle(p,67,19,13,6);g.DrawRectangle(p,67,25,13,3);
      for(int y=45;y<=57;y+=3)g.DrawLine(p,17,y,28,y);
      g.DrawRectangle(p,17,44,11,15);
      g.DrawLine(p,43,30,52,30);g.DrawArc(p,34,21,18,18,0,90);
      g.DrawLine(p,66,36,66,27);g.DrawArc(p,57,27,18,18,270,90);
      g.DrawLine(p,57,62,57,52);g.DrawArc(p,47,52,20,20,180,90);
      p.Width=2.2f;p.Color=Color.FromArgb(235,243,252,255);p.LineJoin=LineJoin.Miter;
      g.DrawLines(p,new Point[]{new Point(47,62),new Point(12,62),new Point(12,12),new Point(97,12),new Point(97,62),new Point(57,62)});
      g.DrawLine(p,43,12,43,30);g.DrawLine(p,43,39,43,62);g.DrawLine(p,12,40,43,40);
      g.DrawLine(p,66,12,66,27);g.DrawLine(p,66,36,66,62);g.DrawLine(p,66,39,97,39);
      p.Width=1.4f;p.Color=Ice;
      g.DrawLines(p,new Point[]{new Point(20,33),new Point(54,33),new Point(54,45),new Point(89,45)});
      g.DrawLine(p,54,33,54,20);g.DrawLine(p,84,45,84,55);
      foreach(var pt in new[]{new Point(20,33),new Point(54,20),new Point(84,55)})g.DrawRectangle(p,pt.X-3,pt.Y-3,6,6);
      p.Width=1.5f;p.Color=Color.FromArgb(197,235,255);g.DrawRectangle(p,0,0,110,82.5f);
     }
    }
    return bmp;
   }
   void DrawStack(Graphics g,double sec,double end){
    if(art==null)art=Paper();
    var saved=g.Save();g.ScaleTransform(scale,scale);
    float lift=animate&&!final?Wave(sec/3.6f)*4f:0f;
    float open=animate&&!final?(float)Ease((now-epoch)/480):1;
    float separation=(8f+lift*.5f)*open*(float)(1-.68*Ease(end*2));
    float rise=(float)(1-Ease((now-shift)/470))*(animate&&!final?3f:0);
    float baseY=19-separation*2+rise;
    using(var pad=new GraphicsPath()){
     pad.AddEllipse(6,67,192,117);
     using(var glow=new PathGradientBrush(pad){CenterColor=Color.FromArgb(88,good?Ice:Color.FromArgb(27,128,204)),SurroundColors=new[]{Color.Transparent}})g.FillPath(glow,pad);
    }
    using(var pen=new Pen(Color.FromArgb(80,116,203,237),1)){
     foreach(var pt in new[]{new Point(28,79),new Point(157,74),new Point(43,154),new Point(168,141)}){
      g.DrawLine(pen,pt.X-3,pt.Y,pt.X+3,pt.Y);g.DrawLine(pen,pt.X,pt.Y-3,pt.X,pt.Y+3);
     }
    }
    for(int i=2;i>=1;i--){
     var layer=g.Save();g.TranslateTransform(0,baseY+i*separation);
     using(var fill=new SolidBrush(i==1?Color.FromArgb(22,89,131):Color.FromArgb(18,55,89)))
     using(var edge=new Pen(i==1?Color.FromArgb(92,208,251):Color.FromArgb(51,132,202),1.4f){LineJoin=LineJoin.Round}){
      g.FillPolygon(fill,corners);g.DrawPolygon(edge,corners);
     }
     g.Restore(layer);
    }
    g.TranslateTransform(0,baseY);
    g.DrawImage(art,new RectangleF(17,60,166,87));
    if(!final&&animate){
     double z=(sec%2.65)/2.65;
     float u=(float)(Ease(z)*112-1);
     float x=89+.8f*u,y=65+.4f*u;
     float a=(float)(Ease(z*6)*Ease((1-z)*6));
     using(var clip=new GraphicsPath()){
      clip.AddPolygon(corners);g.SetClip(clip,CombineMode.Intersect);
      using(var glow=new LinearGradientBrush(new PointF(x-16,y-32),new PointF(x,y),Color.FromArgb(0,Ice),Color.FromArgb((int)(123*a),Ice))){
       g.FillPolygon(glow,new PointF[]{new PointF(x,y),new PointF(x-66,y+33),new PointF(x-82,y+1),new PointF(x-16,y-32)});
      }
      for(int k=5;k>=1;k-=2)using(var lit=new Pen(Color.FromArgb((int)((k==1?252:39)*a),Color.FromArgb(178,255,248)),k*1.5f))g.DrawLine(lit,x,y,x-66,y+33);
     }
     g.Restore(saved);saved=g.Save();g.ScaleTransform(scale,scale);g.TranslateTransform(0,baseY);
     using(var dot=new SolidBrush(Color.FromArgb((int)(a*255),Color.White))){
      g.FillEllipse(dot,x-2,y-2,4,4);g.FillEllipse(dot,x-68,y+31,4,4);
     }
    }
    g.Restore(saved);
    if(!final)return;
    saved=g.Save();g.ScaleTransform(scale,scale);g.TranslateTransform(131,139);
    float pop=(float)Ease((end-.08)*2.9);
    if(pop>0){
     Color color=good?Ice:Coral;
     if(end<1){
      float r=18+19*(float)end;
      using(var halo=new Pen(Color.FromArgb((int)(148*pop*(1-end)),color),2))g.DrawEllipse(halo,-r,-r,2*r,2*r);
     }
     g.ScaleTransform(pop,pop);
     using(var edge=new SolidBrush(Bg))g.FillEllipse(edge,-24,-24,48,48);
     using(var disc=new SolidBrush(color))g.FillEllipse(disc,-20,-20,40,40);
     using(var stroke=new Pen(Bg,3.6f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
      float t=(float)Ease((end-.31)/.52);
      if(good){
       if(t>0)g.DrawLine(stroke,-9,0,-9+6*Math.Min(1,t*3),6*Math.Min(1,t*3));
       if(t>1f/3)g.DrawLine(stroke,-3,6,-3+13*(t*1.5f-.5f),6-13*(t*1.5f-.5f));
      }else{g.DrawLine(stroke,0,-9,0,2);g.DrawLine(stroke,0,9,0,9.3f);}
     }
    }
    g.Restore(saved);
   }
  }
 }
}
