using System;
using System.Windows;
using System.Windows.Media;
using System.Globalization;
namespace XMEP.BoLenh {
 internal static class PickBadges {
 internal static ImageSource Shared(ImageSource img,string key){
 var g=new DrawingGroup();
 using(var c=g.Open()){
  c.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,134,118));
  for(int i=0;i<2;i++){
   c.DrawImage(Apply(img,key,i==1),new Rect(39,i*60,94,58));
   var label=new FormattedText(i==0?"Cấp":"Thoát",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),11.5,new SolidColorBrush(Color.FromRgb(19,65,94)),1);
   c.DrawText(label,new Point(19-label.Width/2,20+i*60));
  }
  c.DrawLine(new Pen(Brushes.LightSteelBlue,.8),new Point(4,59),new Point(130,59));
 }
 var r=new DrawingImage(g);r.Freeze();return r;
 }
 internal static ImageSource Apply(ImageSource img,string key,bool reverse=false){
 if(int.TryParse(key,out var id))reverse=WaterFlow.ReverseBadges(id);
 int[] pts;
 switch(key){
 case "Bloom":pts=new[]{98,47};break;
 case "Flip":case "Sum":case "Section":case "Divide":case "Delete":pts=new[]{19,34};break;
 case "Tap":case "Branch":pts=new[]{22,12,44,58};break;
 case "BranchExtend":pts=new[]{90,47,44,10};break;
 case "Align":pts=new[]{49,13,66,55};break;
 case "MoveConnect":case "FabMove":case "Disconnect":pts=new[]{41,47,73,27};break;
 case "MoveAlignConnect":case "FabMoveAlign":pts=new[]{40,26,76,56};break;
 case "Rotate":pts=new[]{43,20};break;
 case "Rotate180":pts=new[]{55,31};break;
 case "Up":case "Up45":pts=new[]{51,48};break;
 case "Down":case "Down45":pts=new[]{53,20};break;
 case "Left":pts=new[]{34,43};break;
 case "Right":pts=new[]{33,32};break;
 case "CopyParameter":pts=new[]{20,26,91,46};break;
 case "Mode0":case "Mode1":pts=new[]{13,35,99,35};break;
 case "Mode2":case "Mode3":pts=new[]{34,35,94,35};break;
 case "2":pts=new[]{21,12,94,58};break;
 case "3":pts=new[]{39,40};break;
 case "4":pts=new[]{32,34};break;
 case "5":pts=new[]{46,13,102,43};break;
 case "6":case "7":pts=new[]{17,20};break;
 case "8":case "9":case "10":pts=new[]{88,45,19,14};break;
 case "11":case "12":case "13":pts=new[]{17,45,94,24};break;
 case "14":case "15":case "16":pts=new[]{19,45,91,23};break;
 case "17":pts=new[]{26,15,87,52};break;
 case "18":pts=new[]{28,54,84,20};break;
 case "19":pts=new[]{19,22,99,16};break;
 case "20":pts=new[]{18,47,43,11};break;
 case "21":pts=new[]{21,48,51,11};break;
 case "22":pts=new[]{14,35,98,17};break;
 case "23":pts=new[]{13,52,99,13};break;
 case "24":pts=new[]{14,20,100,29};break;
 case "25":case "26":case "27":pts=new[]{16,51,42,11};break;
 case "28":case "29":case "30":pts=new[]{88,49,57,24};break;
 case "31":pts=new[]{14,21,88,55};break;
 case "32":pts=new[]{27,17,83,55};break;
 case "33":case "34":case "35":pts=new[]{20,49,68,13};break;
 case "36":pts=new[]{35,47};break;
 case "37":pts=new[]{68,47};break;
 case "38":pts=new[]{67,34};break;
 case "39":pts=new[]{53,51};break;
 case "40":case "41":case "42":pts=new[]{62,20,12,50};break;
 case "43":pts=new[]{41,53,68,14};break;
 default:return img;
 }
 var g=new DrawingGroup();
 using(var c=g.Open()){
 double scale=Math.Min(112/img.Width,70/img.Height);
 double w=img.Width*scale,h=img.Height*scale;
 c.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,112,70));
 c.DrawImage(img,new Rect((112-w)/2,(70-h)/2,w,h));
 for(int k=0;k<pts.Length;k+=2){
 var p=new Point(pts[k],pts[k+1]);
 int step=reverse&&pts.Length==4?2-k/2:1+k/2;
 var brush=new SolidColorBrush(step==1?Color.FromRgb(12,54,100):Color.FromRgb(174,57,9));
 c.DrawEllipse(brush,new Pen(Brushes.White,1.35),p,8.1,8.1);
 var text=new FormattedText(step.ToString(),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),12,Brushes.White,1);
 c.DrawText(text,new Point(p.X-text.Width/2,p.Y-text.Height/2-.25));
 }
 }
 var r=new DrawingImage(g);r.Freeze();return r;
 }
 }
}
