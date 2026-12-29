using System.Windows;
using System.Windows.Media;
using System.Globalization;
namespace XMEP.BoLenh {
 internal static class PipeDiagram{
 internal static ImageSource Mark(ImageSource img,string key){
 var g=new DrawingGroup();
 using(var c=g.Open()){
 c.DrawImage(img,new Rect(0,0,112,70));
 var ink=new SolidColorBrush(Color.FromRgb(22,52,80));
 void Tag(string s,double x=82,double y=2){
 c.DrawText(new FormattedText(s,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),11,ink,1),new Point(x,y));}
 void Arrow(double x,double y,double a){
 c.PushTransform(new TranslateTransform(x,y));c.PushTransform(new RotateTransform(a));
 c.DrawGeometry(ink,null,Geometry.Parse("M -22,-1.4 H -8 V -4.8 L 0,0 -8,4.8 V 1.4 H -22 Z"));
 c.Pop();c.Pop();}
 switch(key){
 case "Bloom":Arrow(91,19,7);break;

 case "Up":Arrow(65,8,-90);break;
 case "Down":Arrow(65,62,90);break;
 case "Up45":Arrow(61,8,-45);break;
 case "Down45":Arrow(61,62,45);break;
 case "Left":Arrow(45,25,204);break;
 case "Right":Arrow(95,23,36);break;
 case "2":Tag("2×45°",76);break;
 case "3":Tag("2×45°",76);Arrow(90,40,90);break;
 case "4":Tag("90°");Arrow(90,40,90);break;
 case "31":Tag("L1",98);break;
 case "32":Tag("L2",94);break;
 case "33":Tag("45°",86);break;
 case "34":Tag("90°",86);break;
 case "35":Tag("180°",84);break;
 case "36":case "37":Tag("CO",88);break;
 case "38":Arrow(24,32,90);Arrow(86,58,90);break;
 default:return img;
 }
 }
 var r=new DrawingImage(g);r.Freeze();return r;
 }
}}
