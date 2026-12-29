using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace XMEP.BoLenh {
internal sealed class FireInput {
 internal int Kind,Diameter,Radius,Offset,B,C,Variant;
 internal int Code=>FirePanel.Base[Kind]+Variant-1;
 internal bool Auto;
}
internal static class FirePanel {
 internal static readonly string[] Labels={"Phun lên","Phun xuống","Ống mềm","Nối nhánh","Tủ 1 đầu","Tủ 2 đầu"};
 internal static BitmapSource ArtFor(int k,int v=0)=>FireArt.For(k,v);
 internal static readonly int[] Base={0,4,9,12,13,15,22};
 internal static readonly string[] Titles={
 "Rẽ ngang rồi lên","Lệch dọc tuyến","Hạ bậc rồi lên","Lên thẳng từ ống",
 "Rẽ ngang rồi xuống","Vượt lên rồi xuống","Vượt lên và lệch dọc","Hạ bậc rồi xuống","Vượt lên và hạ bậc",
 "Ống mềm uốn vồng","Ống mềm trực tiếp","Ống cứng nối mềm","Nối hai tuyến giao nhau",
 "Nối thẳng từ trên","Nối từ cạnh tủ","Hai đường độc lập từ trên","Hai đường độc lập bên hông",
 "Chung ống đứng bên hông","Chia giữa đỉnh tủ","Chia lệch đỉnh tủ","Chia giữa hai bên","Chia lệch hai bên"};
 internal static readonly string[] Params={"DR","DRA","DRAB","DR","DR","DRA","DRAB","DRAB","DRABC","DR","DR","DRA","D","","A","","A","DA","DA","DA","DAB","DAB"};
 internal static void Attach(ScrollViewer scroll,UniformGrid old,Style style,Action<SystemGroup,Operation> run){
 scroll.Content=null;
 var root=new StackPanel{Margin=new Thickness(4)};scroll.Content=root;
 var cards=new UniformGrid{Columns=3};root.Children.Add(cards);
 var form=new StackPanel();
 var box=new Border{Background=Brushes.White,BorderBrush=Brushes.SkyBlue,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Margin=new Thickness(2,4,2,6),Padding=new Thickness(7),Child=form,Visibility=Visibility.Collapsed};
 root.Children.Add(box);
 root.Children.Add(new Expander{Header="Thao tác ống PCCC",Content=old,IsExpanded=false,Margin=new Thickness(2,3,2,3),Foreground=Brushes.DarkSlateGray});
 var sub=new WrapPanel();form.Children.Add(sub);
 var detail=new TextBlock{FontWeight=FontWeights.SemiBold,Foreground=Brushes.DarkSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,5,0,3)};form.Children.Add(detail);
 var fields=new UniformGrid{Columns=3};form.Children.Add(fields);
 var modes=new UniformGrid{Columns=2,Margin=new Thickness(2,5,0,6)};form.Children.Add(modes);
 var auto=new RadioButton{Content="Tự động",IsChecked=true};var hand=new RadioButton{Content="Chọn thủ công"};modes.Children.Add(auto);modes.Children.Add(hand);
 var info=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Brushes.SlateGray,Margin=new Thickness(2,3,0,0)};form.Children.Add(info);
 var buttons=new Button[6];int selected=-1,v=1;var last=new[]{1,1,1,1,1,1};
 var edits=new TextBox[22,5];var opts=new System.Collections.Generic.List<Button>();
 void Paint(Button b,bool on){
 if(on){b.Background=new SolidColorBrush(Color.FromRgb(226,244,254));b.BorderBrush=Brushes.DodgerBlue;}
 else{b.ClearValue(Control.BackgroundProperty);b.ClearValue(Control.BorderBrushProperty);}}
 var go=new Button{Content="Chạy",Height=32,VerticalAlignment=VerticalAlignment.Bottom,Foreground=Brushes.White,Background=new SolidColorBrush(Color.FromRgb(18,102,135)),BorderThickness=new Thickness(0),FontWeight=FontWeights.SemiBold,Margin=new Thickness(2,4,2,1)};
 void Render(){
 if(selected<0)return;
 int code=Base[selected]+v-1;
 detail.Text=Titles[code]+(Params[code]==""?"":"  ·  mm");
 for(int i=0;i<opts.Count;i++)Paint(opts[i],i==v-1);
 fields.Children.Clear();modes.Visibility=selected<3?Visibility.Visible:Visibility.Collapsed;
 string keys=Params[code];if(hand.IsChecked==true)keys=keys.Replace("R","");
 fields.Columns=keys.Length<2?keys.Length+1:keys.Length==3?2:3;
 foreach(char key in keys){
 int x="DRABC".IndexOf(key);var field=new StackPanel{Margin=new Thickness(2,2,2,1)};
 var title=new[]{"DN","Bán kính",code==11?"A · Cứng":code==5||code==8||code==18||code==19?"A · Nâng":code==1||code==6?"A · Lệch":"A · Ngang",code==6||code>=20?"B · Nâng":code==8?"B · Ngang":"B · Hạ","C · Hạ"}[x];field.Children.Add(new TextBlock{Text=title,FontSize=11,Foreground=Brushes.DarkSlateGray});
 var t=edits[code,x]??(edits[code,x]=new TextBox{Text=new[]{selected>=4?"65":"25","2000","300","300","300"}[x],Height=32,Padding=new Thickness(4,0,0,0),VerticalContentAlignment=VerticalAlignment.Center,FontSize=14});
 if(t.Parent is StackPanel prev)prev.Children.Remove(t);field.Children.Add(t);fields.Children.Add(field);
 t.ToolTip=x==0?"Đường kính danh nghĩa ống nhánh":x==1?"Bán kính tìm đầu phun quanh ống chính":x==4?"Đoạn hạ":x==3?(code==6||code>=20?"Đoạn nâng":code==8?"Đoạn ngang":"Đoạn hạ"):code==11?"Chiều dài ống cứng":code==1||code==6?"Khoảng lệch dọc ống chính":code==5||code==8||code==18||code==19?"Đoạn nâng":"Đoạn ngang";}
 fields.Children.Add(go);info.Foreground=Brushes.SlateGray;
 info.Text=selected<3?(hand.IsChecked==true?"Chọn ống chính rồi chọn đầu phun.":"Chọn ống chính để tìm đầu phun trong khung nhìn."):selected==3?"Chọn hai ống vuông góc khác cao độ.":"Chọn ống chính rồi chọn tủ chữa cháy.";
 }
 auto.Checked+=(s,e)=>Render();hand.Checked+=(s,e)=>Render();
 for(int i=0;i<6;i++){
 int k=i;var content=new StackPanel();var art=ArtFor(k);
 if(art!=null)content.Children.Add(new Image{Source=art,Height=44,Stretch=Stretch.Uniform});
 content.Children.Add(new TextBlock{Text=Labels[k],TextAlignment=TextAlignment.Center,FontSize=11.5,FontWeight=FontWeights.Normal,Margin=new Thickness(0,3,0,0)});
 var btn=buttons[k]=new Button{Style=style,Content=content,Height=74,ToolTip=Labels[k]};
 System.Windows.Automation.AutomationProperties.SetName(btn,Labels[k]);cards.Children.Add(btn);
 btn.Click+=(s,e)=>{
 if(selected>=0)Paint(buttons[selected],false);
 selected=k;v=last[k];Paint(btn,true);sub.Children.Clear();opts.Clear();box.Visibility=Visibility.Visible;
 if(k!=3)for(int j=1;j<=Base[k+1]-Base[k];j++){
 int choice=j;var img=ArtFor(k,j)??ArtFor(-1);
 var stack=new StackPanel();if(img!=null)stack.Children.Add(new Image{Source=img,Height=j==1&&k>=4?20:36,Stretch=Stretch.Uniform});
 stack.Children.Add(new TextBlock{Text="Kiểu "+j,FontSize=11,TextAlignment=TextAlignment.Center});
 var b=new Button{Style=style,Content=stack,Width=70,Height=60};
 var tip=new StackPanel();if(img!=null)tip.Children.Add(new Image{Source=img,Width=285,MaxHeight=200,Stretch=Stretch.Uniform});
 tip.Children.Add(new TextBlock{Text=Titles[Base[k]+j-1],Margin=new Thickness(3)});b.ToolTip=tip;
 System.Windows.Automation.AutomationProperties.SetName(b,Labels[k]+" "+j);
 b.Click+=(ss,ee)=>{last[k]=v=choice;Render();};opts.Add(b);sub.Children.Add(b);}
 Render();box.BringIntoView();};}
 go.Click+=(s,e)=>{
 if(selected<0)return;
 var a=new FireInput{Kind=selected,Variant=v,Auto=selected<3&&auto.IsChecked==true};
 int[] vals=new int[5];
 foreach(var key in Params[a.Code]){
 if(key=='R'&&!a.Auto)continue;
 int x="DRABC".IndexOf(key);
 if(!int.TryParse(edits[a.Code,x].Text,out vals[x])||vals[x]<=0||vals[x]>(x==0?1000:100000)){
 info.Foreground=Brushes.Firebrick;info.Text="Nhập số nguyên dương hợp lệ (mm).";return;}}
 a.Diameter=vals[0];a.Radius=vals[1];a.Offset=vals[2];a.B=vals[3];a.C=vals[4];
 Pending=a;run(SystemGroup.Fire,(Operation)(2000+a.Code));};
 }
 [ThreadStatic] internal static FireInput Pending;
}}
