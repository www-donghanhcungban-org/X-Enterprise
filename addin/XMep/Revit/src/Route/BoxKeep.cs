using System;using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Markup;
using System.Globalization;
namespace XMEP.BoLenh{
internal sealed class OffsetBox{
  Window panel;
 bool active,closing;
 IntPtr host;
 int mode=-1,revision;
 internal int Revision=>revision;
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr key,IntPtr data);
 void StopPick(){
 if(!active||closing)return;
 closing=true;
 // Forward only an explicit user cancellation to the Revit window owning this selection.
 if(host!=IntPtr.Zero)PostMessage(host,0x100,new IntPtr(27),new IntPtr(1));
 }
 internal void Finish(){
 active=false;closing=true;
 if(panel!=null){var w=panel;panel=null;w.Close();}
 }
 internal void Notice(string s){if(panel!=null)((TextBlock)panel.FindName("Error")).Text=s;}
 internal bool Read(){
 if(closing||panel==null)throw new OperationCanceledException();
 var field=(TextBox)panel.FindName("Value");
 if(mode<0||!double.TryParse(field.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var val)||!(val>=4&&val<=10000)){
 Notice("Nhập độ chênh từ 4 đến 10.000 mm trước khi chọn.");return false;}
 Mm=mode%2==0?val:-val;Side=mode>=2;
 Angle=((RadioButton)panel.FindName("A90")).IsChecked==true?90:45;
 Notice("");return true;
 }internal bool Side;internal double Mm;internal int Angle;
 static readonly DrawingImage[] cache=new DrawingImage[8];static Window Build(bool both,string system,OffsetBox result){
 var w=(Window)XamlReader.Parse(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Title='X-MEP  ·  Nâng hạ tuyến' WindowStartupLocation='CenterOwner' ResizeMode='NoResize' SizeToContent='WidthAndHeight' Background='#F4F7FB' FontFamily='Segoe UI' FontSize='14' Foreground='#142F47' UseLayoutRounding='True'>
<Window.Resources>
<Style TargetType='RadioButton'>
<Setter Property='Cursor' Value='Hand'/><Setter Property='FontWeight' Value='SemiBold'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
<Border Name='Box' Background='White' BorderBrush='#CDD9E5' BorderThickness='1.5' CornerRadius='8' Padding='6'>
<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers>
<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='BorderBrush' Value='#48A2D6'/></Trigger>
<Trigger Property='IsChecked' Value='True'><Setter TargetName='Box' Property='BorderBrush' Value='#0275C7'/><Setter TargetName='Box' Property='Background' Value='#E0F2FF'/><Setter Property='Foreground' Value='#005BA3'/></Trigger>
<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Box' Property='BorderBrush' Value='#143952'/></Trigger>
</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='Button'><Setter Property='Cursor' Value='Hand'/><Setter Property='Height' Value='39'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border Name='Btn' Background='{TemplateBinding Background}' CornerRadius='7'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Btn' Property='Opacity' Value='.82'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='Btn' Property='Opacity' Value='.44'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
</Window.Resources>
<StackPanel Width='460' Margin='22,18,22,20'>
<DockPanel><Border DockPanel.Dock='Right' Background='#DDEBF6' CornerRadius='12' Padding='12,4'><TextBlock Name='Sys' FontSize='13' Foreground='#185278' FontWeight='SemiBold'/></Border><TextBlock Text='Chọn cách nâng hạ' FontSize='20' FontWeight='SemiBold'/></DockPanel>
<UniformGrid Name='Modes' Rows='2' Columns='2' Margin='-5,10,-5,6'/>
<Border Background='#E6EFF8' CornerRadius='7' Padding='12,9'><TextBlock Name='Hint' TextWrapping='Wrap' Foreground='#294F6A' FontSize='13' MinHeight='36' VerticalAlignment='Center'/></Border>
<Grid Margin='0,15,0,0'><Grid.ColumnDefinitions><ColumnDefinition Width='230'/><ColumnDefinition/></Grid.ColumnDefinitions>
<StackPanel><TextBlock Text='Độ chênh cao' FontWeight='SemiBold'/><Border Background='White' CornerRadius='7' BorderThickness='1' BorderBrush='#B9CAD9' Height='40' Margin='0,6,16,0' Padding='10,0'><DockPanel><TextBlock DockPanel.Dock='Right' Text='mm' Foreground='#46627A' VerticalAlignment='Center'/><TextBox Name='Value' Text='600' FontSize='17' VerticalContentAlignment='Center' BorderThickness='0'/></DockPanel></Border></StackPanel>
<StackPanel Grid.Column='1'><TextBlock Text='Góc cút' FontWeight='SemiBold'/><UniformGrid Rows='1' Height='40' Margin='-3,6,-3,0'><RadioButton Name='A45' Margin='3,0' Content='45°' IsChecked='True'/><RadioButton Name='A90' Margin='3,0' Content='90°'/></UniformGrid></StackPanel></Grid>
<TextBlock Margin='0,9,0,0' FontSize='12' Foreground='#275B7D' Text='Ống hộp ưu tiên cút đứng 90° khi đủ chỗ. Lệch nhỏ dùng Z.'/><TextBlock Name='Error' TextWrapping='Wrap' MaxHeight='58' Foreground='#B73524' FontSize='13' Margin='0,4,0,0'/>
<DockPanel Margin='0,4,0,0'><Button Name='Go' DockPanel.Dock='Right' Width='145' Background='#096BAF' Foreground='White' IsDefault='True' Content='Chọn tuyến'/><Button DockPanel.Dock='Right' Name='Cancel' Width='76' Background='#DFE8F0' Foreground='#294560' Margin='0,0,9,0' Content='Hủy'/><TextBlock Text='Esc để dừng chọn liên tiếp' VerticalAlignment='Center' FontSize='12' Foreground='#526D82'/></DockPanel>
</StackPanel></Window>");
 T Find<T>(string n) where T:class=>w.FindName(n) as T;
 Find<TextBlock>("Sys").Text=system=="Combine"?"Combine":system=="Duct"?"Ống gió":system=="Fire"?"PCCC":system=="Pipe"?"Ống nước":"Máng cáp";
 var grid=Find<Panel>("Modes");var input=Find<TextBox>("Value");var go=Find<Button>("Go");var hint=Find<TextBlock>("Hint");var a90=Find<RadioButton>("A90");
 if(!both){a90.IsEnabled=false;a90.Opacity=.35;a90.Content="90°  —";}
  result.panel=w;
 go.IsEnabled=false;
 var cancel=Find<Button>("Cancel");
 cancel.Click+=(s,e)=>w.Close();
 w.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;w.Close();}};
 w.Closing+=(s,e)=>{if(result.active){e.Cancel=true;result.StopPick();}};
 input.TextChanged+=(s,e)=>{result.revision++;result.Notice("");};
 a90.Checked+=(s,e)=>result.revision++;
 a90.Unchecked+=(s,e)=>result.revision++;
 hint.Text="Chọn một trong bốn hình phía trên để bật nút Chọn tuyến.";
 for(int i=0;i<4;i++){
 int index=i;var stack=new StackPanel();
 var card=new RadioButton{GroupName="Mode",Content=stack,Margin=new Thickness(5),Height=93};
 var pic=new Image{Width=160,Height=48};
 void Draw(){
 int key=index+(a90.IsChecked==true?4:0);if(cache[key]!=null){pic.Source=cache[key];return;}var art=new DrawingGroup();using(var dc=art.Open()){
 bool side=index>=2,up=index%2==0;int y=up?37:11,z=48-y;
 var r=a90.IsChecked==true?0:26;
 dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,160,48));
 void S(string path,string color,double size,bool ghost=false){
 var pen=new Pen((Brush)new BrushConverter().ConvertFromString("#"+color),size){LineJoin=PenLineJoin.Round};
 if(ghost)pen.DashStyle=DashStyles.Dash;
 dc.DrawGeometry(null,pen,Geometry.Parse(path));}
  string route=side?$"M44,{y} H54 L{54+r},{z} H150":$"M27,{y} H37 L{37+r},{z} H{123-r} L123,{y} H133";
 S($"M8,{y} H152","9DB3C6",1.5,true);
 string fixedPart=$"M6,{y} H{(side?44:27)}"+(side?"":$" M133,{y} H153");
 void Face(string path,bool blue){
 var geo=Geometry.Parse(path);
 void Layer(string c,double size,double dx,double dy){
 dc.PushTransform(new TranslateTransform(dx,dy));
 dc.DrawGeometry(null,new Pen((Brush)new BrushConverter().ConvertFromString("#"+c),size){LineJoin=PenLineJoin.Miter},geo);
 dc.Pop();}
 Layer(blue?"08497E":"334960",12,0,0);
 Layer(blue?"0066BA":"91A5B5",10,0,0);
 Layer(blue?"168BF2":"C1D0DC",7,0,-1);
 Layer(blue?"73D7FF":"F3F8FD",3,0,-3.5);}
 Face(fixedPart,false);Face(route,true);
 S($"M{(side?44:27)},{y-5} v10"+(side?"":$" M133,{y-5} v10"),"164669",1.3);double x=side?114:80;
 dc.PushTransform(new TranslateTransform(x,up?19:29));if(!up)dc.PushTransform(new ScaleTransform(1,-1));
 dc.DrawGeometry(Brushes.MidnightBlue,null,Geometry.Parse("M0 0 L7 8 H2 V20 H-2 V8 H-7 Z"));if(!up)dc.Pop();dc.Pop();
 }art.Freeze();var img=new DrawingImage(art);img.Freeze();pic.Source=cache[key]=img;}
 Draw();a90.Checked+=(s,e)=>Draw();a90.Unchecked+=(s,e)=>Draw();
 stack.Children.Add(pic);stack.Children.Add(new TextBlock{Text=new[]{"Nâng đoạn giữa","Hạ đoạn giữa","Nâng một bên","Hạ một bên"}[i],TextAlignment=TextAlignment.Center,Margin=new Thickness(0,4,0,0)});
 card.Checked+=(s,e)=>{result.mode=index;result.revision++;result.Notice("");go.IsEnabled=true;hint.Text=index<2?"Chọn hai điểm trên cùng đoạn ngang. Hai đầu tuyến giữ nguyên cao độ.":"Chọn điểm chuyển cao độ, rồi bấm về phía đầu trống cần "+(index==2?"nâng":"hạ")+". Đầu bên kia giữ nguyên.";};
 grid.Children.Add(card);}
 go.Click+=(s,e)=>{
 if(!result.Read()){input.Focus();input.SelectAll();return;}
 w.Hide();};
 return w;
 }
 internal static OffsetBox Ask(IntPtr owner,bool both,string system){
 var v=new OffsetBox{host=owner};
 var w=Build(both,system,v);new WindowInteropHelper(w).Owner=owner;
 w.ShowDialog();
 if(v.Mm==0)throw new OperationCanceledException();
 try{
 var go=(Button)w.FindName("Go");go.Visibility=Visibility.Collapsed;
 ((Button)w.FindName("Cancel")).Content="Dừng";
 ((TextBlock)w.FindName("Sys")).Text="Đang chọn";
 w.ShowActivated=false;
 w.WindowStartupLocation=WindowStartupLocation.Manual;
 w.Show();v.active=true;
 return v;
 }catch{v.Finish();throw;}
 }
}}
