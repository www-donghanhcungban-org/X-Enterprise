using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
namespace XMEP.BoLenh {
internal static class Plumbing {internal static bool Handles(int id)=>Drain.Handles(id);
 internal static string Hint(int id){
 switch(id){
 case 1:return "Chọn toàn view, cả tuyến hoặc quét chọn ống thoát.";
 case 3:return "Chọn ống ngắn nằm giữa hai cút 45° hoặc chọn một cút trong cặp đã nối.";
 case 31:return "Chọn nhánh và trục thẳng hàng trên mặt bằng. X-MEP đặt Y gần trục.";
 case 32:return "Chọn nhánh và trục. Giữ khoảng lùi theo đầu nhánh khi đủ chỗ đặt Y.";
 case 34:return "Chọn trục và ống gom đi qua chân trục. Với ống gom ngang, bấm về phía thoát.";
 default:return "Chọn gần giữa trục đứng. X-MEP dùng bốn cút 45° và lệch theo bên phải hình chiếu.";}
 }

 internal static readonly string[][] Rows=Read();
 static string[][] Read(){
 using(var s=new StreamReader(typeof(Plumbing).Assembly.GetManifestResourceStream("Nuoc100.txt")))
 return s.ReadToEnd().Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(t=>t.Trim().Split('|')).ToArray();}
 internal static bool Is(Operation op)=>(int)op>=1001&&(int)op<=1044;
 internal static string[] Row(Operation op)=>Rows[(int)op-1001];
 internal static Option[] Options(Option[] existing)=>Rows.Where(r=>r[0]!="44").Select(r=>new Option((Operation)(1000+int.Parse(r[0])),r[1])).Concat(existing).ToArray();
 internal static ImageSource Image(Operation op){
 using(var stream=typeof(Plumbing).Assembly.GetManifestResourceStream(((int)op>1038?"Extra":"Water")+Row(op)[0]+".png")){
 var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.DecodePixelWidth=264;b.StreamSource=stream;b.EndInit();b.Freeze();return PipeDiagram.Mark(b,Row(op)[0]);}}
 internal static FrameworkElement Panel(ScrollViewer scroll){
 var all=(System.Windows.Controls.Primitives.UniformGrid)scroll.Content;
 var children=all.Children.Cast<UIElement>().ToArray();all.Children.Clear();
 var sets=new[]{
 new[]{53,54,43,59,57,58,60,61,62,63,1,55,56},
 new[]{45,52,2,46,47,3,48,49,4,50,51},
 new[]{19,21,23,20,22,24},
 new[]{31,32,38,33,34,35,36,37},
 new[]{25,26,27,28,29,30},
 new[]{5,6,7,8,9,10},
 new[]{11,12,13,14,15,16},
 new[]{17,18},
 new[]{40,41,42,39}};
 foreach(var group in sets)for(int j=0;j<group.Length;j++)if(group[j]>44)group[j]--;var order=sets.SelectMany(x=>x).ToArray();
 if(!order.OrderBy(x=>x).SequenceEqual(Enumerable.Range(1,children.Length)))throw new InvalidOperationException("Thiếu nút ống nước.");
 return Grouped(sets.Select(group=>group.Select(k=>children[k-1]).ToArray()).ToArray());
 }
  sealed class PipeRows:System.Windows.Controls.Primitives.UniformGrid{
   protected override Size MeasureOverride(Size constraint){
     double cell=constraint.Width/2, width=0,height=0;
     for(int i=0;i<Children.Count;i+=2){
       double row=0;
       for(int j=i;j<Math.Min(i+2,Children.Count);j++){
         var item=Children[j];item.Measure(new Size(cell,double.PositiveInfinity));
         width=Math.Max(width,item.DesiredSize.Width);row=Math.Max(row,item.DesiredSize.Height);
       }
       height+=row;
     }
     return new Size(width*2,height);
   }
   protected override Size ArrangeOverride(Size size){
     double y=0,w=size.Width/2;
     for(int i=0;i<Children.Count;i+=2){
       double h=Children[i].DesiredSize.Height;
       if(i+1<Children.Count)h=Math.Max(h,Children[i+1].DesiredSize.Height);
       Children[i].Arrange(new Rect(0,y,w,h));
       if(i+1<Children.Count)Children[i+1].Arrange(new Rect(w,y,w,h));
       y+=h;
     }
     return size;
   }
 } internal static ScrollViewer Grouped(UIElement[][] groups){
 var labels=new[]{"Căn, nối, xoay và chỉnh hệ","Dựng ống và đổi cút","Nối nhánh Y","Trục đứng, ống gom và cửa thăm","Thiết bị và thoát sàn","Xi phông","Thông hơi nhánh","Thông hơi trục","Thoát nước ngưng điều hòa"};
 if(groups.Length!=labels.Length)throw new InvalidOperationException("Sai số nhóm ống nước.");
 var body=new StackPanel{Margin=new Thickness(2,0,2,6)};
 for(int i=0;i<groups.Length;i++){
   var label=new TextBlock{Text=labels[i],FontSize=13,FontWeight=FontWeights.SemiBold,
      Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
   body.Children.Add(new Border{Child=label,Background=new SolidColorBrush(Color.FromRgb(30,84,111)),
      Padding=new Thickness(9,5,6,5),CornerRadius=new CornerRadius(4),Margin=new Thickness(2,i==0?3:10,2,4)});
   var grid=new PipeRows{Columns=2};
   foreach(var item in groups[i])grid.Children.Add(item);
   body.Children.Add(grid);
 }
 return new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,CanContentScroll=false,
    Background=new SolidColorBrush(Color.FromRgb(231,238,243))};
 }
}}
