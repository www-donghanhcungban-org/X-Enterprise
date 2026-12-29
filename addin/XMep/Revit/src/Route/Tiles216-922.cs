using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;

namespace XMEP.BoLenh
{
    internal static class CommandTiles
    {
         internal static int SelectedMode,SelectedAngle;
 internal static double SelectedHeight;
 static void Modes(ScrollViewer scroll,UniformGrid extras,Style style,Action<SystemGroup,Operation> run){
 extras.Children.RemoveAt(0);
 scroll.Content=null;
 var root=new StackPanel{Margin=new Thickness(4)};
 var cards=new UniformGrid{Columns=3};var modes=new Button[4];
 root.Children.Add(cards);
 var bar=(Border)XamlReader.Parse(@"<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' CornerRadius='7' BorderBrush='#81BBD7' BorderThickness='1' Background='White' Margin='2,4' Padding='8' Visibility='Collapsed'>
 <StackPanel><Grid><Grid.ColumnDefinitions><ColumnDefinition Width='1.25*'/><ColumnDefinition Width='1.15*'/><ColumnDefinition Width='.75*'/></Grid.ColumnDefinitions>
 <StackPanel Margin='0,0,8,0'><TextBlock Text='Chênh cao (mm)' FontSize='12' Foreground='#244660' Margin='0,0,0,4'/>
 <TextBox Name='Value' Text='300' Height='32' FontWeight='SemiBold' FontSize='16' Padding='6,0' VerticalContentAlignment='Center' BorderBrush='#1486C7'/></StackPanel>
 <StackPanel Grid.Column='1'><TextBlock Text='Góc cút' Foreground='#244660' FontSize='12' Margin='2,0,0,4'/><UniformGrid Columns='2' Height='32'>
 <RadioButton Name='Angle45' Content='45°' IsChecked='True' Style='{StaticResource {x:Type ToggleButton}}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Margin='1,0'/>
 <RadioButton Name='Angle90' Content='90°' Style='{StaticResource {x:Type ToggleButton}}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Margin='1,0'/></UniformGrid></StackPanel>
 <Button Name='Go' Content='Chạy' VerticalAlignment='Bottom' Grid.Column='2' Foreground='White' Background='#126687' BorderThickness='0' FontWeight='SemiBold' Height='32' Margin='8,0,0,0'/>
 </Grid><TextBlock Name='Error' Foreground='Firebrick' Visibility='Collapsed'/></StackPanel></Border>");
 root.Children.Add(bar);scroll.Content=root;
 var val=(TextBox)bar.FindName("Value");var go=(Button)bar.FindName("Go");var error=(TextBlock)bar.FindName("Error");
 var a90=(RadioButton)bar.FindName("Angle90");var a45=(RadioButton)bar.FindName("Angle45");
 int selected=-1;
 void Choose(int k){
 selected=k;activeBar=bar;Mark(modes[k]);bar.Visibility=Visibility.Visible;bar.UpdateLayout();bar.BringIntoView();val.Focus();val.SelectAll();}
 for(int i=0;i<4;i++){
 int k=i;string name=new[]{"Nâng đoạn giữa","Hạ đoạn giữa","Nâng một bên","Hạ một bên"}[i];
 var img=new System.Windows.Media.Imaging.BitmapImage();
 using(var stream=typeof(CommandTiles).Assembly.GetManifestResourceStream("Mode"+k+".png")){
 img.BeginInit();img.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;img.StreamSource=stream;img.EndInit();img.Freeze();}
 var pic=new Image{Source=PickBadges.Apply(img,"Mode"+k),Height=49,MaxWidth=104,Stretch=Stretch.Uniform};
 RenderOptions.SetBitmapScalingMode(pic,BitmapScalingMode.HighQuality);
 var body=new StackPanel();body.Children.Add(pic);body.Children.Add(new TextBlock{Text=name,FontSize=12,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center});
 var card=new Button{Content=body,Style=style};AutomationProperties.SetName(card,name);card.Click+=(s,e)=>Choose(k);modes[k]=card;cards.Children.Add(card);}
 void Start(){
 if(selected<0)return;
 if(!double.TryParse(val.Text.Trim().Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var h)||!(h>=4&&h<=10000)){
 error.Text="Nhập từ 4 đến 10.000 mm";error.Visibility=Visibility.Visible;return;}
 error.Visibility=Visibility.Collapsed;SelectedHeight=h;SelectedAngle=a90.IsChecked==true?90:45;SelectedMode=selected;
 Mark(modes[selected]);run?.Invoke(SystemGroup.Common,Operation.Offset);}
 go.Click+=(s,e)=>Start();val.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Start();}};
 foreach(Button extra in extras.Children)extra.Click+=(s,e)=>{bar.Visibility=Visibility.Collapsed;selected=-1;};
 for(int j=0;j<3;j++){var item=(Button)extras.Children[0];extras.Children.RemoveAt(0);cards.Children.Insert(j==0?2:cards.Children.Count,item);}
 foreach(Button item in cards.Children){item.Height=78;var image=(Image)((StackPanel)item.Content).Children[0];image.Height=50;image.MaxWidth=104;}
 } static Button active; static Border activeBar;
        internal static void Mark(Button next)
        {
            if(active!=null){
                active.ClearValue(Control.BackgroundProperty);
                active.ClearValue(Control.BorderBrushProperty);
                active.ClearValue(Control.ForegroundProperty);
            }
            active=next;
            if(next==null){if(activeBar!=null)activeBar.Visibility=Visibility.Collapsed;activeBar=null;return;}
            next.Background=new SolidColorBrush(Color.FromRgb(176,231,255));
            next.BorderBrush=new SolidColorBrush(Color.FromRgb(0,107,187));
            next.Foreground=new SolidColorBrush(Color.FromRgb(0,54,107));
        }
        internal static ScrollViewer Create(SystemGroup group, Option[] options, Action<SystemGroup, Operation> run)
        {
            var grid = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5) };
            var style = (Style)XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
    <Setter Property='Background' Value='White'/>
    <Setter Property='Foreground' Value='#213746'/>
    <Setter Property='BorderBrush' Value='#C4D3DC'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='1,1'/>
    <Setter Property='Margin' Value='2'/>
    <Setter Property='Height' Value='92'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='Button'>
                <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                        BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='7'
                        Padding='{TemplateBinding Padding}'>
                    <ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/>
                </Border>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
    <Style.Triggers>
        <Trigger Property='IsMouseOver' Value='True'>
            <Setter Property='Background' Value='#E9F5FA'/>
            <Setter Property='BorderBrush' Value='#3482A6'/>
        </Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'>
            <Setter Property='BorderBrush' Value='#246D90'/>
        </Trigger>
        <Trigger Property='IsPressed' Value='True'>
            <Setter Property='Background' Value='#D0EAF5'/>
        </Trigger>
    </Style.Triggers>
</Style>");
            foreach (var option in options)
            {
                var content = new StackPanel { IsHitTestVisible = false };
                content.Children.Add(new Image
                {
                    Source = group==SystemGroup.Pipe&&WaterFlow.Shared(option.Operation)?PickBadges.Shared(CommandGlyph.Create(group,option.Operation),option.Operation.ToString()):PickBadges.Apply(CommandGlyph.Create(group, option.Operation),Plumbing.Is(option.Operation)?Plumbing.Row(option.Operation)[0]:option.Operation.ToString()),
                    MaxWidth = group==SystemGroup.Pipe && !Plumbing.Is(option.Operation)?96:112, Height = group==SystemGroup.Pipe?65:69, Stretch = Stretch.Uniform, Margin = new Thickness(0)
                });
                if(group==SystemGroup.Pipe||group==SystemGroup.Duct || group==SystemGroup.Common) System.Windows.Media.RenderOptions.SetBitmapScalingMode(content.Children[0], System.Windows.Media.BitmapScalingMode.HighQuality);
                content.Children.Add(new TextBlock
                {
                    Text = Caption(option), TextAlignment = TextAlignment.Center,
                    FontWeight = FontWeights.SemiBold, FontSize = 12, TextWrapping = TextWrapping.Wrap
                });
                var button = new Button { Content=content,Style=style,FocusVisualStyle=null };
                AutomationProperties.SetName(button, option.Name);
                button.Click += (s, e) => {Mark(button);try{run(group,option.Operation);}catch{Mark(null);throw;}};
                if(group==SystemGroup.Pipe){
 if(WaterFlow.Shared(option.Operation)){var dual=(Image)content.Children[0];dual.MaxWidth=130;dual.Height=115;button.Height=142;}
 Fit(button);}grid.Children.Add(button);
            }

            var scrolling = new ScrollViewer
            {
                Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(231, 238, 243))
            };
            if(group==SystemGroup.Fire)FirePanel.Attach(scrolling,grid,style,run);if(group==SystemGroup.Common)Modes(scrolling,grid,style,run);return scrolling;
        }

         internal static void Fit(Button button){
   var stack=button.Content as StackPanel;
   if(stack==null||stack.Children.Count<2||!(stack.Children[0] is Image pic))return;
   double w=pic.MaxWidth,h=pic.Height;
   void Update(){
     if(button.ActualWidth<1)return;
     double scale=Math.Max(.8,Math.Min(1.4,button.ActualWidth/143));
     pic.MaxWidth=w*scale;pic.Height=h*scale;
     button.Height=Math.Ceiling(27+h*scale);
   }
   button.SizeChanged+=(s,e)=>{if(e.WidthChanged)Update();};
   Update();
 } static string Caption(Option option)
        {
            switch (option.Operation)
            {
                case Operation.Bloom: return "Kéo tuyến";
                case Operation.BranchExtend: return "Căn vuông góc";
                case Operation.Divide: return "Chia hệ";
                case Operation.Align: return "Căn đầu nối 3D";
                case Operation.Rotate: return "Xoay phụ kiện";
                case Operation.Rotate180: return "Xoay 180°";
                case Operation.FabMove: return "Dời và nối";
                case Operation.FabMoveAlign: return "Dời, căn và nối";
                default: return option.Name;
            }
        }
    }
}
