using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace XMEP.BoLenh
{
    internal static class Dialogs
    {
        static readonly string[] Groups = { "Ống gió", "Ống nước", "PCCC", "Máng cáp", "Fabrication", "Combine" };

        static Option O(Operation operation, string name) => new Option(operation, name);
        static readonly Option[] Routing =
        {
            O(Operation.Bloom, "Kéo tuyến từ đầu nối trống"),
            O(Operation.Up, "Cút lên 90°"), O(Operation.Down, "Cút xuống 90°"),
            O(Operation.Up45, "Cút lên 45°"), O(Operation.Down45, "Cút xuống 45°"),
            O(Operation.Left, "Cút trái 90°"), O(Operation.Right, "Cút phải 90°"),
            O(Operation.MoveConnect, "Dời và nối"), O(Operation.MoveAlignConnect, "Dời, căn và nối"),
            O(Operation.Align, "Căn đầu nối trong 3D"), O(Operation.Disconnect, "Ngắt cặp đầu nối"),
            O(Operation.Rotate, "Xoay phụ kiện theo góc"), O(Operation.Rotate180, "Xoay phụ kiện 180°"),
            O(Operation.Flip, "Lật nhiều family")
        };
        static readonly Option[] Fluid =
        {
            O(Operation.Tap, "Đặt chân rẽ"), O(Operation.Branch, "Căn cao độ nhánh"),
            O(Operation.BranchExtend, "Căn nhánh vuông góc theo độ dốc ống chủ"),
            O(Operation.Divide, "Chia hệ có nhiều mạng rời"), O(Operation.Delete, "Xóa hệ logic")
        };
        static readonly Option[] Fabrication =
        {
            O(Operation.FabMove, "Dời và nối Fabrication"), O(Operation.FabMoveAlign, "Dời, căn và nối Fabrication")
        };
        static readonly Option[] Common =
        {
            O(Operation.Offset, "Nâng hạ tuyến"), O(Operation.Section, "Tạo mặt cắt"), O(Operation.Sum, "Cộng tham số"),
            O(Operation.CopyParameter, "Chép tham số")
        };

        internal static Option[] Options(SystemGroup group)
        {
            switch (group)
            {
                case SystemGroup.Fabrication: return Fabrication;
                case SystemGroup.Common: return Common;
                case SystemGroup.Duct:
                case SystemGroup.Fire:
                case SystemGroup.Pipe:
                    var list = new System.Collections.Generic.List<Option>(Routing);
                    list.InsertRange(7, Fluid);
                    return group==SystemGroup.Pipe?Plumbing.Options(list.ToArray()):list.ToArray();
                default: return Routing;
            }
        }

        internal static FrameworkElement BuildCommandForm(Action<SystemGroup, Operation> run)
        {
            var tabs = new TabControl
            {
                Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Color.FromRgb(242, 246, 249))
            };
            tabs.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='TabControl'>
    <Grid KeyboardNavigation.TabNavigation='Local'>
        <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/></Grid.RowDefinitions>
        <UniformGrid Columns='3' Grid.Row='0' IsItemsHost='True'/>
        <ContentPresenter Grid.Row='1' ContentSource='SelectedContent'/>
    </Grid>
</ControlTemplate>");
            var style = (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TabItem'>
    <Setter Property='Foreground' Value='#263E4C'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='MinHeight' Value='34'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='TabItem'>
                <Border x:Name='HeaderSurface' Background='#E4EBEF' CornerRadius='5,5,0,0'
                        Margin='0,0,3,0' Padding='4,6' BorderThickness='1,1,1,0' BorderBrush='#B7C8D3'>
                    <ContentPresenter ContentSource='Header' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property='IsSelected' Value='True'>
                        <Setter TargetName='HeaderSurface' Property='Background' Value='#1F5975'/>
                        <Setter TargetName='HeaderSurface' Property='BorderBrush' Value='#1F5975'/>
                        <Setter Property='Foreground' Value='White'/>
                    </Trigger>
                    <MultiTrigger>
                        <MultiTrigger.Conditions>
                            <Condition Property='IsSelected' Value='False'/>
                            <Condition Property='IsMouseOver' Value='True'/>
                        </MultiTrigger.Conditions>
                        <Setter TargetName='HeaderSurface' Property='Background' Value='#D5E3EC'/>
                    </MultiTrigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>");
            for (int i = 0; i < Groups.Length; i++)
            {
                var group = (SystemGroup)((i+5)%6);
                var tiles = CommandTiles.Create(group, Options(group), run);
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new Image { Source=group==SystemGroup.Fire?(FirePanel.ArtFor(-1)??CommandGlyph.Tab(group)):CommandGlyph.Tab(group), Width=23, Height=20, Margin=new Thickness(0,0,2,0) });
                head.Children.Add(new TextBlock { Text=Groups[(int)group], VerticalAlignment=VerticalAlignment.Center, FontSize=11.5 });
                tabs.Items.Add(new TabItem { Header = head, Content = group==SystemGroup.Pipe ? Plumbing.Panel(tiles) : tiles, Style = style });
            }
            tabs.SelectedIndex = 0;
            return new Border { Padding = new Thickness(5), Child = tabs };
        }

        internal static int Choose(IntPtr owner, string title, string[] values)
        {
            if (values.Length == 0) throw new InvalidOperationException("Không có mục phù hợp với các phần tử đã chọn.");
            var list = new ListBox { ItemsSource = values, MinHeight = 38, MaxHeight = 280, SelectedIndex = 0 };
            var window = Form(owner, title, list, "Chọn", () => list.SelectedIndex >= 0);
            if (window.ShowDialog() != true) throw new OperationCanceledException();
            return list.SelectedIndex;
        }

        internal static double ReadNumber(IntPtr owner, string title, string label, double initial, double min, double max)
        {
            var panel = new StackPanel();
            Label(panel, label);
            var field = new TextBox { Text = initial.ToString(CultureInfo.CurrentCulture), Height = 29 };
            var hint = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(field);
            panel.Children.Add(hint);
            double parsed = initial;
            bool Read()
            {
                bool valid = double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed)
                    || double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed);
                if (valid && parsed >= min && parsed <= max) return true;
                hint.Text = $"Nhập số trong khoảng {min:g} đến {max:g}.";
                return false;
            }
            var window = Form(owner, title, panel, "Tiếp tục", Read);
            window.ContentRendered += (s, e) => { field.Focus(); field.SelectAll(); };
            if (window.ShowDialog() != true) throw new OperationCanceledException();
            return parsed;
        }

        internal static void ShowTotals(IntPtr owner, string[] totals, int count)
        {
            var content = new StackPanel();
            Label(content, "Số phần tử: " + count);
            if (totals.Length == 0) Label(content, "Không có tham số số chung.");
            else content.Children.Add(new ListBox { ItemsSource = totals, MaxHeight = 290, MinHeight = 60 });
            Form(owner, "X-MEP · Cộng tham số", content, "Xong", () => true).ShowDialog();
        }

        internal static ImageSource RibbonIcon(int size)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(CommandGlyph.Create(SystemGroup.Duct, Operation.Tap),new Rect(0,size*0.125,size,size*0.75));
            }
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        static void Label(Panel panel, string label)
        {
            panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 9, 0, 5) });
        }

        static Window CreateWindow(IntPtr owner, string title)
        {
            var window = new Window
            {
                Title = title, Width = 365, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false, FontSize = 13, Background = new SolidColorBrush(Color.FromRgb(242, 246, 249))
            };
            if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
            return window;
        }

        static Window Form(IntPtr owner, string title, UIElement body, string buttonText, Func<bool> confirm)
        {
            var window = CreateWindow(owner, title);
            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(body);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var accept = new Button { Content = buttonText, IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(Color.FromRgb(31, 89, 117)), Foreground = Brushes.White };
            accept.Click += (s, e) => { if (confirm()) window.DialogResult = true; };
            bar.Children.Add(accept);
            bar.Children.Add(new Button { Content = "Hủy", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) });
            root.Children.Add(bar);
            window.Content = root;
            return window;
        }
    }
}
