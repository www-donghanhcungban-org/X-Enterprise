using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace XMEP.BoLenh {
// Sơ đồ thao tác XMEP. Tọa độ minh họa, không phải kích thước lắp đặt.
internal static class FireArt {
 static readonly BitmapSource[] cache=new BitmapSource[23];
 static readonly string[] branches={
 "M20,67 V41 H98 V21","M20,67 L43,45 H83 L108,23 V16",
 "M20,67 L43,42 H61 V54 H110 V18","M70,67 V19",
 "M20,23 V42 H98 V66","M20,23 V10 H98 V66",
 "M20,23 L38,9 H77 L106,32 V66","M20,23 H56 V42 H98 V66",
 "M20,23 V10 H59 V42 H98 V66",
 "M20,23 V38 Q56,1 98,53 V66","M20,23 V35 C20,62 98,34 98,66","M20,23 V36 H67 Q98,36 98,66",
 "M66,18 V73 M21,52 H115",
 "M68,12 V41","M31,12 V58 H46",
 "M56,12 V41 M82,12 V41","M26,12 V55 H46 M112,12 V55 H92",
 "M27,12 V68 H46 M27,49 H46","M69,12 V28 M56,41 V28 H82 V41",
 "M56,12 V41 M56,27 H82 V41","M69,12 V28 M46,57 H25 V28 H113 V57 H92",
 "M25,12 V57 H46 M25,28 H113 V57 H92"
 };
 internal static BitmapSource For(int group,int variant){
  int n=group<0?22:FirePanel.Base[group]+Math.Max(1,variant)-1;
  if(cache[n]!=null)return cache[n];
  var shape=new DrawingVisual();
  var blue=new SolidColorBrush(Color.FromRgb(20,82,126));
  var red=new SolidColorBrush(Color.FromRgb(220,54,36));
  var stroke=new Pen(red,5){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
  using(var d=shape.RenderOpen()){
   if(n==22){
    d.DrawGeometry(red,null,Geometry.Parse("M32,2 C34,23 6,26 11,44 C15,69 52,68 55,42 Q57,29 42,17 L41,29 Q39,9 32,2 Z"));
    d.DrawGeometry(Brushes.Orange,null,Geometry.Parse("M33,31 Q13,57 33,59 Q50,54 33,31 Z"));
   }else{
    int y=n<4?67:n<12?23:12;
    d.DrawLine(new Pen(blue,7),new Point(7,y),new Point(129,y));
    if(n>=13){
     d.DrawRoundedRectangle(Brushes.AliceBlue,new Pen(blue,3),new Rect(46,41,46,36),3,3);
     d.DrawEllipse(null,new Pen(red,3),new Point(67,59),11,11);
     d.DrawLine(new Pen(blue,2),new Point(67,59),new Point(83,67));
    }
    if(n==12)d.DrawLine(new Pen(blue,5),new Point(8,73),new Point(129,73));
    d.DrawGeometry(null,stroke,Geometry.Parse(branches[n]));
    if(n<12){
     var end=Geometry.Parse(branches[n]).GetFlattenedPathGeometry();
     Point p,t;end.GetPointAtFractionLength(1,out p,out t);
     int dir=n<4?-1:1;
     d.DrawLine(new Pen(blue,4),new Point(p.X-10,p.Y+dir*6),new Point(p.X+10,p.Y+dir*6));
     d.DrawEllipse(Brushes.OrangeRed,new Pen(blue,2),p,4,4);
    }
   }
  }
  int w=n==22?64:136,h=n==22?64:86;
  var bmp=new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);
  bmp.Render(shape);bmp.Freeze();return cache[n]=bmp;
 }
}
}
