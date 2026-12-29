using System;
using System.Windows;
using System.Windows.Media;
namespace XMEP.BoLenh {
internal sealed class CommandGlyph {
 DrawingContext d;
 SystemGroup g;
 const string ink="304252",blue="243C50",red="D72833",white="FFFFFF";
 string baseColor;
 static Color C(string s)=> (Color)ColorConverter.ConvertFromString("#"+s);
 static Brush B(string s)=>new SolidColorBrush(C(s));
 void P(string path,string fill=null,string edge=ink,double w=1.3){
 d.DrawGeometry(fill==null?null:B(fill),edge==null?null:new Pen(B(edge),w){LineJoin=PenLineJoin.Round},Geometry.Parse(path));}
 void line(string path,string color,double w)=>P(path,null,color,w);
 void ghost(string path){d.DrawGeometry(null,new Pen(B("7893A6"),2){DashStyle=DashStyles.Dash},Geometry.Parse(path));}
 void arrow(double x,double y,double a,double len=16,string color=blue){
 d.PushTransform(new TranslateTransform(x,y));d.PushTransform(new RotateTransform(a));
 P($"M{-len},-2 H-8 V-6 L1,0 -8,6 V2 H{-len}Z",color,white,1);
 d.Pop();d.Pop();}
 void dot(int x,int y,string c){d.DrawEllipse(B(c),new Pen(B(white),1.6),new Point(x,y),4,4);}
 void run(string path,bool hot=false,bool vertical=false){
 var geo=Geometry.Parse(path);
 double w=(g==SystemGroup.Fire||g==SystemGroup.Pipe)?12:15;
 void S(Brush b,double n){d.DrawGeometry(null,new Pen(b,n){LineJoin=PenLineJoin.Round},geo);}
 S(B(ink),w+2);
 string hi=hot?"8ED7FF":g==SystemGroup.Duct?"F7F9FA":"FAFCFE", mid=hot?"2186E5":baseColor,lo=hot?"07559F":"697A88";
 if(g==SystemGroup.Pipe||g==SystemGroup.Fire){
 var grad=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=vertical?new Point(1,0):new Point(0,1),MappingMode=BrushMappingMode.RelativeToBoundingBox};
 grad.GradientStops.Add(new GradientStop(C(mid),0));grad.GradientStops.Add(new GradientStop(C(hi),.24));grad.GradientStops.Add(new GradientStop(C(mid),.5));grad.GradientStops.Add(new GradientStop(C(lo),1));
 S(grad,w);return;}
 S(B(lo),w);
 d.PushTransform(new TranslateTransform(1.8,-2.1));S(B(mid),w-4.5);
 d.PushTransform(new TranslateTransform(.9,-2.3));S(B(hi),w-10);
 d.Pop();d.Pop();
 if(g==SystemGroup.Tray){S(B(ink),9);d.DrawGeometry(null,new Pen(B(hot?"60BFFF":"DCE5EA"),6){DashStyle=new DashStyle(new double[]{.35,.86},0)},geo);}
 }
 void end(int x,int y,bool hot=false,bool up=false){
 d.PushTransform(new TranslateTransform(x,y));if(up)d.PushTransform(new RotateTransform(90));
 string rim=hot?"358FEB":"E1E7EB";
 if(g==SystemGroup.Duct||g==SystemGroup.Fabrication){
 P("M-4,-4 L4,-9 V4 L-4,9Z",rim);P("M-2,-3 L2,-5 V3 L-2,5Z",ink,null);}
 else if(g==SystemGroup.Tray)P("M-4,-4 V8 L4,3 V-9",null,ink,2);
 else{double h=6;d.DrawEllipse(B(rim),new Pen(B(ink),1.3),new Point(),3.6,h+1);d.DrawEllipse(B(ink),null,new Point(),1.9,h-1);}
 if(up)d.Pop();d.Pop();}
 internal static ImageSource Create(SystemGroup group,Operation op){ if(group==SystemGroup.Pipe&&Plumbing.Is(op))return Plumbing.Image(op);
 if(group==SystemGroup.Duct||group==SystemGroup.Common||group==SystemGroup.Pipe){
 string key=group+"."+op+".png";
 using(var stream=typeof(CommandGlyph).Assembly.GetManifestResourceStream(key)){
 if(stream==null)throw new System.IO.InvalidDataException(key);
 var bitmap=new System.Windows.Media.Imaging.BitmapImage();
 bitmap.BeginInit();
 bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
 bitmap.DecodePixelWidth=264;
 bitmap.StreamSource=stream;
 bitmap.EndInit();
 bitmap.Freeze();return group==SystemGroup.Pipe?PipeDiagram.Mark(bitmap,op.ToString()):bitmap;}}
 var z=new DrawingGroup();
 using(var dc=z.Open()){
 dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,group==SystemGroup.Duct?80:64,group==SystemGroup.Duct?52:48));
 new CommandGlyph{d=dc,g=group,baseColor=new[]{"BEC7CF","B7C4CD","BCC6D1","ACB9C4","8498AB","BEC7CF"}[(int)group]}.Draw(op);}
 z.Freeze();var img=new DrawingImage(z);img.Freeze();return img;}
 internal static ImageSource Tab(SystemGroup group){
 if(group==SystemGroup.Fire){
 var mark=new DrawingGroup();using(var dc=mark.Open()){
 var h=new CommandGlyph{d=dc,g=group};
 h.P("M19 1 C20 9 9 11 12 18 Q7 16 7 11 C-4 28 12 35 22 31 C34 26 31 14 25 10 Q26 15 22 16 Q25 8 19 1Z","E53729","A3261C",1);
 h.P("M16 31 Q9 27 15 20 L16 24 Q20 21 19 17 Q29 28 16 31Z","FFF2C7",null);
 }mark.Freeze();return new DrawingImage(mark);}
 var z=new DrawingGroup();
 using(var dc=z.Open()){
 dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,32,32));
 var h=new CommandGlyph{d=dc,g=group};
 void stroke(string path,string color,double size){
 var pen=new Pen(B(color),size){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
 dc.DrawGeometry(null,pen,Geometry.Parse(path));}
 switch(group){
 case SystemGroup.Duct:
 stroke("M3 11 H14 C21 11 18 1 12 5","00B9AC",4.2);
 stroke("M6 17 H25 C32 17 30 7 24 10","009D9B",4.2);
 stroke("M3 23 H16 C22 23 21 31 15 29","00B9AC",4.2);break;
 case SystemGroup.Pipe:
 h.P("M16 1 C14 6 4 14 4 20 A12 11 0 0 0 28 20 C28 14 19 6 16 1Z","1388F5","0462BE",1);
 h.P("M16 3 Q23 19 8 25 Q2 19 16 3Z","4DBEFF",null);
 stroke("M10 18 Q8 22 13 25","FFFFFF",3);break;
 case SystemGroup.Tray:
 stroke("M3 13 L29 7 M3 26 L29 20","79501D",4);
 stroke("M6 13 V24 M14 11 V22 M22 9 V20 M28 8 V19","ED9A14",3);
 h.P("M19 1 H27 L19 13 H26 L11 31 L15 18 H8Z","FFCC25","995300",1.4);break;
 case SystemGroup.Fabrication:
 for(int i=0;i<8;i++){dc.PushTransform(new RotateTransform(i*45,16,16));dc.DrawRoundedRectangle(B("8254CD"),null,new Rect(13,1,6,9),1,1);dc.Pop();}
 dc.DrawEllipse(B("8254CD"),null,new Point(16,16),12,12);
 dc.DrawEllipse(B("F6F3FF"),null,new Point(16,16),7,7);
 h.P("M16 11 L20 13 V19 L16 21 L12 19 V13Z","6940AF",null);break;
 case SystemGroup.Common:
 stroke("M6 6 L25 25","364F67",4);
 stroke("M19 19 L28 28","EB7325",7);
 h.P("M2 2 L8 4 L10 8 L7 11 L3 8Z","607D96","314D63",1);
 h.P("M30 7 Q32 17 21 15 L9 29 A4 4 0 0 1 3 23 L17 11 Q15 1 25 2 L20 7 L25 12Z","5892B4","233F58",1.5);
 dc.DrawEllipse(Brushes.White,null,new Point(6,26),1.7,1.7);break;
 }}
 z.Freeze();return new DrawingImage(z);}
 void panel(string s,int tone=0,double angle=90){
 string[] a={"FDFEFF","FFFFFF","A5B5C5","50C9FF","A3E8FF","1283E9","1D3042"};
 string[] b={"ABB9C7","D5DEE7","677E94","0060D8","199AFF","003C99","586D83"};
 var q=new LinearGradientBrush(C(a[tone]),C(b[tone]),angle);
 d.DrawGeometry(q,new Pen(B(tone>=3&&tone<=5?"064794":"354B60"),1.15){LineJoin=PenLineJoin.Round},Geometry.Parse(s));
 }
 void vent(int x,int y,int length,bool hot=false,bool open=true){
 d.PushTransform(new TranslateTransform(x,y));
 panel($"M0,0 L11,-7 H{length+11} L{length},0Z",hot?4:1);
 panel($"M0,0 H{length} V14 H0Z",hot?3:0);
 if(open){
 panel($"M{length},0 l11,-7 v14 l-11,7Z",hot?5:2);
 P($"M{length+2},1 l7,-4.5 v9.5 l-7,4.5Z","25394D",null);}
 d.Pop();}
 void pointer(int x,int y,int a,int length=23){
 d.PushTransform(new TranslateTransform(x,y));d.PushTransform(new RotateTransform(a));
 P($"M{-length},-2.6 H-10 V-7.2 L0,0 -10,7.2 V2.6 H{-length}Z","152E46",white,1);
 d.Pop();d.Pop();}
 // Rectangular shoe. The back edge stays straight, only the near cheek flares.
 void Shoe(){
 panel("M2,33 L30,2 44,10 16,41Z",1);
 panel("M16,41 L44,10 V17 L16,48Z",2);
 panel("M2,33 L16,41 V48 L2,40Z",0);
 panel("M21,35.46 L37,32.79 V39.79 L21,42.46Z",5);
 panel("M37,32.79 L40,34.49 V41.49 L37,39.79Z",3);
 panel("M21,35.46 L40,14.43 52,21.21 40,34.49 37,32.79Z",4,35);
 panel("M40,34.49 L52,21.21 70,31.38 58,44.66Z",1);
 panel("M40,34.49 L58,44.66 V51.66 L40,41.49Z",2);
 panel("M58,44.66 L70,31.38 V38.38 L58,51.66Z",0);
 }
 void TakeoffView(bool place){
 if(place){Shoe();return;}
 Point V(double x,double y,double z)=>new Point(15+x+.82*y,33-.26*x+.49*y-z);
 Point H(double x,double y,double z)=>V(x,y,z*.75);
 string Q(Point p)=>p.ToString(System.Globalization.CultureInfo.InvariantCulture);
 string Face(params Point[] v)=>"M"+string.Join(" L",Array.ConvertAll(v,Q))+"Z";
 void Host(){
 panel(Face(H(0,-16,8),H(49,-16,8),H(49,0,8),H(0,0,8)),1);
 panel(Face(H(0,0,8),H(49,0,8),H(49,0,-8),H(0,0,-8)),0);
 panel(Face(H(0,-16,8),H(0,0,8),H(0,0,-8),H(0,-16,-8)),2);
 panel(Face(H(0,-13,5),H(0,-3,5),H(0,-3,-5),H(0,-13,-5)),6);
 }
 void Branch(double start,double finish,double level,bool bluePart,bool mouth,bool previous=false){
 Point A(double y)=>V(6,y,level+5);
 Point Bp(double y)=>V(28,y,level+5);
 Point Cc(double y)=>V(6,y,level-5);
 Point D(double y)=>V(28,y,level-5);
 if(previous){
 var outline=Geometry.Parse(Face(A(start),Bp(start),Bp(finish),D(finish),Cc(finish),Cc(start)));
 d.DrawGeometry(new SolidColorBrush(Color.FromArgb(222,249,252,255)),new Pen(B("536D83"),1.65){DashStyle=new DashStyle(new double[]{2,1.3},0)},outline);
 line("M"+Q(A(start))+" L"+Q(A(finish))+" L"+Q(Bp(finish))+" M"+Q(A(finish))+" L"+Q(Cc(finish)),"879BAC",1);
 return;}
 panel(Face(A(start),Bp(start),Bp(finish),A(finish)),bluePart?4:1);
 panel(Face(A(start),A(finish),Cc(finish),Cc(start)),bluePart?3:2);
 if(mouth){
 panel(Face(A(finish),Bp(finish),D(finish),Cc(finish)),bluePart?3:0);
 panel(Face(V(8,finish,3),V(26,finish,3),V(26,finish,-3),V(8,finish,-3)),6);
 }}
 Host();
 Branch(20,30,0,true,true);
 Branch(20,30,26,false,true,true);
 pointer(73,43,90,30);
 }
 bool Detail(Operation op){
 switch(op){
 case Operation.Down:case Operation.Up:case Operation.Up45:case Operation.Down45:
 bool up=op==Operation.Up||op==Operation.Up45;
 if(up){d.PushTransform(new TranslateTransform(0,52));d.PushTransform(new ScaleTransform(1,-1));}
 vent(6,10,23,false,false);
 if(op==Operation.Down45||op==Operation.Up45){
 panel("M29,10 L40,3 Q52,3 59,11 L48,18 Q41,10 29,10Z",4,45);
 panel("M29,10 Q41,10 48,18 L38,28 Q35,24 29,24Z",3,30);
 panel("M48,18 L59,11 76,28 65,35Z",1);
 panel("M38,28 L48,18 65,35 55,45Z");
 panel("M55,45 L65,35 76,28 66,38Z",2);
 pointer(33,49,45,25);if(up){d.Pop();d.Pop();}return true;}
 panel("M41,36 H55 V50 H41Z");
 panel("M55,36 L66,29 V43 L55,50Z",2);
 panel("M29,10 L40,3 A26,26 0 0 1 66,29 L55,36 A26,26 0 0 0 29,10Z",4,10);
 panel("M29,10 A26,26 0 0 1 55,36 H41 A12,12 0 0 0 29,24Z",3,45);
 line("M31,12 A24,24 0 0 1 53,34","79D7FF",1.15);
 pointer(20,51,90,24);
 if(up){d.Pop();d.Pop();}return true;
 case Operation.Left:case Operation.Right:
 if(op==Operation.Left){d.PushTransform(new TranslateTransform(80,0));d.PushTransform(new ScaleTransform(-1,1));}
 panel("M3,27 L21,16 34,24 16,35Z",1);
 panel("M3,27 L16,35 V49 L3,41Z",2);
 panel("M16,35 L34,24 V38 L16,49Z");
 panel("M21,16 Q34,6 48,14 L61,21 48,31 37,25 Q35,23 34,24Z",4,35);
 panel("M34,24 Q35,23 37,25 L48,31 V45 L37,39 Q35,37 34,38Z",3,0);
 panel("M48,31 L61,21 77,30 64,39Z",1);
 panel("M48,31 L64,39 V52 L48,45Z");
 panel("M64,39 L77,30 V43 L64,52Z",2);
 P("M66,40 L75,34 V42 L66,48Z","182F45",null); pointer(78,18,29,31);
 if(op==Operation.Left){d.Pop();d.Pop();}return true;
 case Operation.Tap: TakeoffView(true);return true;
 case Operation.Bloom:
 vent(3,31,25,false,false);vent(28,31,38,true);pointer(71,11,0,40);return true;
 case Operation.Disconnect:
 vent(2,31,17);vent(48,31,18);line("M44,21 L34,49",red,4);pointer(3,10,180);pointer(77,10,0);return true;
 case Operation.MoveConnect:case Operation.MoveAlignConnect:
 vent(4,34,30,true,false);vent(34,34,30);
 if(op==Operation.MoveConnect)pointer(57,13,0,36);
 else{ghost("M6,4 L32,14 29,23 3,13Z");line("M38,6 Q56,5 57,17",ink,4);pointer(57,26,90,12);}return true;
 case Operation.Align:
 vent(2,35,18,false);vent(49,10,17,true);ghost("M20,10 H39 V40 H68");pointer(39,39,90,26);pointer(73,40,0,23);return true;
 case Operation.BranchExtend:
 d.PushTransform(new RotateTransform(-12,40,35));
 vent(5,33,58);
 panel("M29,33 V7 H44 V33Z",3);panel("M44,7 L54,1 V27 L44,33Z",5);panel("M29,7 L39,1 H54 L44,7Z",4);
 line("M54,18 H64 V28",ink,3);d.Pop();pointer(21,11,-28,20);return true;
 case Operation.Divide:
 vent(2,10,19);vent(47,36,19,true);line("M24,49 L56,3",ink,3);return true;
 case Operation.Rotate:
 d.PushTransform(new TranslateTransform(8,54));d.PushTransform(new ScaleTransform(.84,-.78));
 vent(3,10,26,false,false);
 panel("M29,10 L40,3 A26,26 0 0 1 66,29 L55,36 A26,26 0 0 0 29,10Z",4,10);
 panel("M29,10 A26,26 0 0 1 55,36 H41 A12,12 0 0 0 29,24Z",3,45);
 panel("M41,36 H55 L66,29 H52Z",2);
 d.Pop();d.Pop();line("M12,30 Q19,0 49,9",ink,3.6);pointer(58,14,32,13);return true;
 case Operation.Rotate180:
 vent(7,25,21,false,false);vent(28,25,21,true,false);vent(49,25,13);
 panel("M31,25 V16 H46 V25Z",3);panel("M46,16 L56,10 V19 L46,25Z",5);panel("M31,16 L41,10 H56 L46,16Z",4);
 line("M16,15 Q29,-3 53,7 M59,42 Q45,56 24,45",ink,3);pointer(61,12,30,12);pointer(17,41,210,12);return true;
 case Operation.Branch:
 TakeoffView(false);return true;
 default:return false;
 }}

  void tube(string path,bool hot=false,double w=12){
 var geometry=Geometry.Parse(path);
 void stroke(string color,double width,double x,double y){
 d.PushTransform(new TranslateTransform(x,y));
 d.DrawGeometry(null,new Pen(B(color),width){LineJoin=PenLineJoin.Round},geometry);d.Pop();}
 stroke(hot?"064C94":"273D51",w+2,0,0);
 stroke(hot?"075AB3":"7D92A3",w,0,0);
 stroke(hot?"008DF6":"C6D3DD",w*.74,-.7,-.9);
 stroke(hot?"62CAFF":"F5F9FC",w*.39,-1.35,-2.1);
 stroke(hot?"BCEBFF":"FFFFFF",1,-1.6,-2.8);
 }
 bool PipeArt(Operation op){
 switch(op){
 case Operation.Up:case Operation.Down:
 if(op==Operation.Up){d.PushTransform(new TranslateTransform(0,48));d.PushTransform(new ScaleTransform(1,-1));}
 tube("M5,10 H26");end(5,10);
 tube("M46,30 V42");end(46,42,false,true);
 tube("M25,10 H28 A18,18 0 0 1 46,28 V31",true);
 arrow(20,45,90,23);
 if(op==Operation.Up){d.Pop();d.Pop();}return true;
 case Operation.Up45:case Operation.Down45:
 if(op==Operation.Up45){d.PushTransform(new TranslateTransform(0,48));d.PushTransform(new ScaleTransform(1,-1));}
 tube("M5,10 H23");end(5,10);
 tube("M40,20 L58,38");
 d.PushTransform(new RotateTransform(45,58,38));end(58,38);d.Pop();
 tube("M22,10 Q30,10 36,16 L41,21",true);
 arrow(33,43,45,24);
 if(op==Operation.Up45){d.Pop();d.Pop();}return true;
 case Operation.Left:case Operation.Right:
 if(op==Operation.Left){d.PushTransform(new TranslateTransform(64,0));d.PushTransform(new ScaleTransform(-1,1));}
 tube("M6,39 L21,29");tube("M43,29 L58,39");
 tube("M20,30 Q32,20 44,30",true);
 d.PushTransform(new RotateTransform(32,58,39));end(58,39);d.Pop();
 arrow(57,18,29,26);
 if(op==Operation.Left){d.Pop();d.Pop();}return true;
 case Operation.Offset:
 tube("M1,37 H14");tube("M50,37 H63");
 tube("M11,37 Q14,37 16,33 L24,17 Q26,13 30,13 H34 Q38,13 40,17 L48,33 Q50,37 53,37",true,10);
 arrow(7,3,-90,19);arrow(57,23,90,19);return true;
 case Operation.Tap:
 tube("M5,36 H59");end(5,36);tube("M32,6 V24");end(32,6,false,true);
 tube("M21,36 H43",true,14);tube("M32,34 V21",true);
 arrow(54,24,90,19);return true;
 case Operation.Bloom:
 tube("M5,32 H25");end(5,32);tube("M25,32 H58",true);end(58,32,true);arrow(59,11,0,32);return true;
 case Operation.BranchExtend:
 tube("M5,40 L59,31");tube("M32,34 L27,7",true);end(27,7,true,true);
 P("M39,26 L37,16 47,14 49,24",null,blue,3);arrow(18,10,-40,16);return true;
 case Operation.Rotate:
 tube("M6,39 H22");end(6,39);tube("M21,39 H26 A18,18 0 0 0 44,21 V17",true);end(44,17,true,true);
 line("M8,25 Q18,-2 44,8",blue,3.5);arrow(50,12,33,10);return true;
 case Operation.MoveConnect:case Operation.MoveAlignConnect:
 tube("M5,34 H31",true);end(5,34,true);tube("M33,34 H59");end(59,34);
 P("M28,26 H36 V42 H28Z","BCE6FF","0D589C");line("M32,27 V41","2086D5",3);
 if(op==Operation.MoveAlignConnect){ghost("M5,10 L24,21 M10,2 L29,13");line("M29,6 Q48,3 48,17",blue,3);arrow(48,24,90,10);}
 else arrow(45,12,0,36);return true;
 default:return false;}
 }
 void Combine(){
 const string edge="324A61",navy="034588";
 void Plane(string path,string hi,string lo,string outline){
 var brush=new LinearGradientBrush(C(hi),C(lo),90);
 d.DrawGeometry(brush,new Pen(B(outline),1.25){LineJoin=PenLineJoin.Round},Geometry.Parse(path));}
 void Metal(string top,string front){
 Plane(top,"FFFFFF","DBE6EF",edge);
 Plane(front,"E2EDF6","8AA2B7",edge);}
 void Sky(string path)=>Plane(path,"A3E6FF","3CABFF",navy);
 void Deep(string path)=>Plane(path,"239DFC","0055B1",navy);
 void Vertical(int x,bool down){
 d.PushTransform(new TranslateTransform(x,down?23:1));
 if(down)d.PushTransform(new ScaleTransform(1,-1));
 P("M0 0 L8 9 H3 V22 H-3 V9 H-8 Z","132F4B",null);
 if(down)d.Pop();d.Pop();}
 // Separate crossing pipe under the raised straight segment.
 d.PushTransform(new RotateTransform(-31,50,38));
 var steel=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
 steel.GradientStops.Add(new GradientStop(C("8799AC"),0));
 steel.GradientStops.Add(new GradientStop(C("F4F8FB"),.24));
 steel.GradientStops.Add(new GradientStop(C("B4C3D0"),.55));
 steel.GradientStops.Add(new GradientStop(C("677F93"),1));
 var pen=new Pen(B("394F65"),1.25);
 d.DrawGeometry(steel,pen,Geometry.Parse("M33 34 H61 A2.5 5 0 0 1 61 44 H33Z"));
 d.DrawEllipse(B("E4EDF4"),pen,new Point(33,39),3,5);
 d.DrawEllipse(B("31495E"),null,new Point(33,39),1.55,3.4);
 d.Pop();
 // Parallel projection. Longitudinal slope 1:6, depth (10,-6).
 Metal("M2 31 L12 25 L25 27.2 L15 33.2Z","M2 31 L15 33.2 V44.2 L2 42Z");
 Plane("M15 44.2 C25 46 28 37 33 28 Q36 21.5 39 22 L49 16 Q46 15.5 43 22 C38 31 35 40 25 38.2Z","0753A4","093469",navy);
 Sky("M15 33.2 L25 27.2 C33 28.5 35 18 40 10 Q43 4 49 5 L39 11 Q33 10 30 16 C25 24 23 34.5 15 33.2Z");
 Deep("M15 33.2 C23 34.5 25 24 30 16 Q33 10 39 11 V22 Q36 21.5 33 28 C28 37 25 46 15 44.2Z");
 line("M16 34.3 C24 35 26 24 31 16.5 Q34 11 38.5 12","83D9FF",1.25);
 Metal("M39 11 L49 5 L68 8.2 L58 14.2Z","M39 11 L58 14.2 V25.2 L39 22Z");
 Sky("M58 14.2 L68 8.2 C78 10 78 34 86 35 L76 41 C68 40 68 16 58 14.2Z");
 Deep("M58 14.2 C68 16 68 40 76 41 V52 C64 50 65 26.4 58 25.2Z");
 line("M59 15.6 C67 18 67 40 75 42","81CDFF",1.3);
 Metal("M76 41 L86 35 L98 37 L88 43Z","M76 41 L88 43 V54 L76 52Z");
 Plane("M88 43 L98 37 V48 L88 54Z","95A8BC","4B637B",edge);
 P("M90 44 L96 40.4 V47 L90 50.6Z","243E54",null);
 Vertical(12,false);Vertical(88,true);} void Draw(Operation op){
 if((g==SystemGroup.Fire||g==SystemGroup.Pipe)&&PipeArt(op))return;
 if(op==Operation.Offset){bool scaled=g==SystemGroup.Common;if(scaled){g=SystemGroup.Duct;d.PushTransform(new ScaleTransform(.8,.9));}
 if(g==SystemGroup.Duct){
 panel("M1,34 H14 V45 H1Z");panel("M1,34 L8,29 H21 L14,34Z");
 panel("M65,34 H72 L79,29 V40 L72,45 H65Z",2);panel("M65,34 H72 V45 H65Z");
 panel("M58,29 H79 L72,34 H65Z");
 panel("M14,34 L28,13 H51 L65,34 V45 L51,24 H28 L14,45Z",5);
 panel("M14,34 L21,29 L35,8 L28,13Z",3);
 panel("M28,13 L35,8 H58 L51,13Z",3);
 panel("M51,13 L58,8 L72,29 L65,34Z",4);
 }else{run("M1,35 H13");run("M51,35 H63");run("M12,35 L24,15 H40 L52,35",true);}
 arrow(9,3,-90,19);arrow(g==SystemGroup.Duct?72:56,22,90,19);if(scaled)d.Pop();return;}
 if(g==SystemGroup.Duct){ if(Detail(op))return; d.PushTransform(new TranslateTransform(8,2));  }
 switch(op){
 case Operation.Bloom:
 run("M6,31 H25");run("M25,31 H57",true);end(6,31);end(57,31,true);arrow(58,11,0,32);break;
 case Operation.Up:case Operation.Down:
 bool u=op==Operation.Up;
 run(u?"M6,36 H25":"M6,12 H25");end(6,u?36:12);
 run(u?"M24,36 Q44,36 44,19 V6":"M24,12 Q44,12 44,29 V42",true,true);
 end(44,u?6:42,true,true);arrow(21,u?3:45,u?-90:90,21);break;
 case Operation.Up45:
 d.PushTransform(new TranslateTransform(0,48));d.PushTransform(new ScaleTransform(1,-1));
 goto case Operation.Down45;
 case Operation.Down45:
 run("M6,11 H24");end(6,11);run("M23,11 Q30,11 35,16 L57,38",true);end(56,38,true);arrow(32,42,45,22);if(op==Operation.Up45){d.Pop();d.Pop();}break;
 case Operation.Left:case Operation.Right:
 bool l=op==Operation.Left;
 if(l){d.PushTransform(new TranslateTransform(64,0));d.PushTransform(new ScaleTransform(-1,1));}
 run("M10,37 L23,24");end(10,37);
 run("M22,25 Q30,13 41,16 L57,21",true);end(57,21,true);arrow(60,42,17,24);
 if(l){d.Pop();d.Pop();}break;
 case Operation.Tap:
 run("M6,35 H58");end(6,35);
 run("M30,29 V7",true,true);
 P("M16,34 L23,22 37,20 44,29 35,35Z","2086E5");P("M16,34 L23,22 29,23 25,34Z","83CEFF",null);
 end(30,7,true,true);arrow(51,25,90,20);break;
 case Operation.Branch:
 ghost("M6,8 H37 V18 H6Z");run("M35,33 H58");run("M6,33 H34",true);end(34,33,true);arrow(48,23,90,21);break;
 case Operation.BranchExtend:
 ghost("M20,5 L32,30");run("M6,39 L58,29");run("M32,33 L27,6",true,true);end(27,6,true,true);
 P("M39,27 L37,17 47,15 49,25",null,blue,3);arrow(19,11,-40,17);break;
 case Operation.Divide:
 run("M6,13 H25");run("M39,35 H58",true);line("M18,42 L46,6",blue,3);dot(14,13,blue);dot(50,35,"07559F");break;
 case Operation.Delete:
 ghost("M9,31 L24,10 48,20 9,31");dot(9,31,ink);dot(24,10,ink);dot(48,20,ink);
 line("M33,23 L54,44 M54,23 L33,44",white,10);line("M33,23 L54,44 M54,23 L33,44",red,6);break;
 case Operation.Disconnect:
 run("M5,30 H21");run("M43,30 H59");end(21,30,true);end(43,30,true);line("M36,19 L28,42",red,4);arrow(5,10,180);arrow(59,10,0);break;
 case Operation.Rotate:case Operation.Rotate180:
 bool half=op==Operation.Rotate180;
 run(half?"M9,27 H55":"M9,36 H27 Q43,36 43,21 V17",true);end(9,half?27:36);
 if(half){run("M32,25 V14",true,true);line("M51,35 Q32,53 13,35",blue,3);arrow(11,33,220,9);}
 else end(43,17,true,true);
 line("M9,24 Q20,-6 48,10",blue,3.5);arrow(53,14,37,11);break;
 case Operation.Flip:
 ghost("M32,2 V46");P("M5,36 V15 L24,7 V29Z","BCC7D0");P("M5,15 L11,9 25,4 24,9Z","F4F7FA");P("M59,36 V15 L40,7 V29Z","2186E5");P("M59,15 L53,9 39,4 40,9Z","8BD7FF");arrow(10,41,180);arrow(54,41,0);break;
 case Operation.Align:
 run("M5,34 H22");run("M42,12 H59",true);end(22,34,true);end(42,12,true);
 ghost("M21,12 H32 V34 H57");arrow(32,32,90,23);arrow(56,34,0,17);break;
 case Operation.MoveConnect:case Operation.FabMove:
 case Operation.MoveAlignConnect:case Operation.FabMoveAlign:
 bool align=op==Operation.MoveAlignConnect||op==Operation.FabMoveAlign;
 run("M5,34 H32",true);run("M32,34 H59");end(32,34,true);
 if(g==SystemGroup.Fabrication){end(22,34);end(42,34);}
 if(align){ghost("M5,10 L24,21 M10,2 L29,13");line("M29,6 Q48,3 48,17",blue,3);arrow(48,24,90,10);}
 else arrow(45,12,0,36);break;
 case Operation.Section:
 run("M6,31 H58");end(6,31);
 P("M24,43 V11 L39,4 V36Z","248AE8");P("M27,37 V14 L36,10 V33Z",ink);arrow(59,12,0,16);break;
 case Operation.Sum:case Operation.CopyParameter:
 P("M6,5 H34 V39 H6Z","C5F0FF");line("M11,13 H28 M11,20 H28 M11,27 H22",ink,2.5);
 if(op==Operation.Sum)P("M24,11 H55 V19 H37 L47,27 37,36 H55 V44 H24 V37 L36,27 24,18Z","248AE8");
 else{P("M33,17 H59 V44 H33Z","60BFFF");line("M39,26 H54 M39,33 H54",ink,2);arrow(51,10,0,26);}break;
 default:throw new ArgumentException();
 }
 if(g==SystemGroup.Duct)d.Pop();
 }
}}
