using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace XMEP.BoLenh
{
    internal sealed class TrapSettingsWindow : Window
    {
        internal TrapSettings Result { get; private set; }

        internal TrapSettingsWindow(TrapSettings current)
        {
            Result = current;
            Title = "X-MEP · Cài bẫy ngưng";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 416;
            var body = new StackPanel { Margin = new Thickness(20) };
            Content = body;
            body.Children.Add(new TextBlock {
                Text = "Áp dụng cho ba kiểu bẫy tạo mới trong phiên Revit này. Đường kính, độ dốc và cao độ tự căn theo ống chờ.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            });
            TextBox Field(string label, double value)
            {
                var input = new TextBox { Text = value.ToString(CultureInfo.CurrentCulture),
                    Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8) };
                AutomationProperties.SetName(input, label);
                body.Children.Add(new Label { Content = label, Target = input, Padding = new Thickness(0, 4, 0, 4) });
                body.Children.Add(input);
                return input;
            }
            var inlet = Field("A · Đoạn vào trước cút đầu (mm)", current.Inlet);
            var bridge = Field("C · Khoảng ngang giữa hai chân bẫy (mm)", current.Bridge);
            var error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
            body.Children.Add(error);
            var actions = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            body.Children.Add(actions);
            Button Add(string caption)
            {
                var button = new Button { Content = caption, Padding = new Thickness(12, 6, 12, 6),
                    Margin = new Thickness(6, 0, 0, 0) };
                actions.Children.Add(button);
                return button;
            }
            Add("Mặc định").Click += (sender, args) => {
                inlet.Text = TrapSettings.Default.Inlet.ToString(CultureInfo.CurrentCulture);
                bridge.Text = TrapSettings.Default.Bridge.ToString(CultureInfo.CurrentCulture);
                error.Text = "";
            };
            Add("Hủy").IsCancel = true;
            var apply = Add("Áp dụng");
            apply.IsDefault = true;
            apply.Click += (sender, args) => {
                if (!TrapSettings.TryRead(inlet.Text, bridge.Text, out var next))
                {
                    error.Text = "Nhập cả hai kích thước từ 4 đến 10 000 mm, không dùng dấu phân cách hàng nghìn.";
                    return;
                }
                Result = next;
                DialogResult = true;
            };
            Loaded += (sender, args) => { inlet.Focus(); inlet.SelectAll(); };
        }
    }
}
