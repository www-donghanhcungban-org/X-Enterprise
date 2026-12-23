using Avalonia.Controls;

namespace XEnterprise.Launch;

public sealed partial class ServerView : UserControl
{
    public ServerView() => InitializeComponent();

    /// <summary>Con trỏ vào nút SSH để nhấn Enter là mở. Thiếu tệp thì nút đó khoá, vào nút sửa cấu hình.</summary>
    public void FocusFirst()
    {
        if (!SshButton.Focus()) EditServersButton.Focus();
    }
}
