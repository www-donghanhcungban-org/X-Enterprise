using System.Diagnostics;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;

namespace Xmcp;

/// <summary>Tab ribbon "X-MCP" (trạng thái bridge/hub, mở log hub) và lệnh XMCPSTATUS. Không đổi bản vẽ.</summary>
public static class XmcpUi
{
    private const string TabId = "XMCP_TAB";
    private const int HubPort = 8930;

    /// <summary>Địa chỉ bridge do Plugin gán sau khi Start thành công; rỗng nếu bridge chưa chạy.</summary>
    internal static string BridgePrefix { get; set; } = "";

    public static void Install()
    {
        if (ComponentManager.Ribbon != null)
        {
            AddTab();
        }
        else
        {
            ComponentManager.ItemInitialized += OnItemInitialized;
        }
        Application.SystemVariableChanged += OnSystemVariableChanged;
    }

    public static void Uninstall()
    {
        ComponentManager.ItemInitialized -= OnItemInitialized;
        Application.SystemVariableChanged -= OnSystemVariableChanged;
    }

    private static void OnItemInitialized(object? sender, RibbonItemEventArgs e)
    {
        if (ComponentManager.Ribbon == null)
        {
            return;
        }
        ComponentManager.ItemInitialized -= OnItemInitialized;
        AddTab();
    }

    // Đổi workspace làm ribbon dựng lại: thêm tab lại nếu mất.
    private static void OnSystemVariableChanged(object? sender, SystemVariableChangedEventArgs e)
    {
        if (string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase) && ComponentManager.Ribbon != null)
        {
            AddTab();
        }
    }

    private static void AddTab()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null || ribbon.FindTab(TabId) != null)
        {
            return;
        }
        var source = new RibbonPanelSource { Title = "X-MCP" };
        source.Items.Add(MakeButton("Trạng thái", "Xem bridge và hub X-MCP", "XMCPSTATUS"));
        source.Items.Add(MakeButton("Log hub", "Mở file log của hub X-MCP", "XMCPLOG"));
        var tab = new RibbonTab { Title = "X-MCP", Id = TabId };
        tab.Panels.Add(new RibbonPanel { Source = source });
        ribbon.Tabs.Add(tab);
    }

    private static RibbonButton MakeButton(string text, string tip, string command) => new()
    {
        Text = text,
        ShowText = true,
        Size = RibbonItemSize.Large,
        Orientation = System.Windows.Controls.Orientation.Vertical,
        ToolTip = tip,
        CommandHandler = new RunCommand(command),
    };

    private sealed class RunCommand(string command) : ICommand
    {
#pragma warning disable CS0067 // sự kiện bắt buộc của ICommand, nút luôn dùng được
        public event EventHandler? CanExecuteChanged;
#pragma warning restore CS0067

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) =>
            Application.DocumentManager.MdiActiveDocument?.SendStringToExecute(command + " ", true, false, false);
    }

    /// <summary>Hub trả lời bất cứ mã HTTP nào (401 vì thiếu token cũng là đang sống).</summary>
    internal static bool HubAlive()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var reply = http.GetAsync($"http://127.0.0.1:{HubPort}/mcp").GetAwaiter().GetResult();
            return true;
        }
        catch (System.Exception)
        {
            return false;
        }
    }

    internal static string HubLogPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "xmcp", "hub.log");

    [CommandMethod("XMCPSTATUS")]
    public static void Status()
    {
        var bridge = BridgePrefix.Length > 0 ? "đang nghe tại " + BridgePrefix : "chưa chạy (xem dòng lệnh lúc khởi động)";
        var hub = HubAlive() ? $"đang chạy (127.0.0.1:{HubPort})" : $"không trả lời (127.0.0.1:{HubPort})";
        var text = $"Bridge add-in {BridgeServer.Version}: {bridge}\nHub X-MCP: {hub}";
        Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n[XMCP] " + text.Replace("\n", "\n[XMCP] ") + "\n");
        Application.ShowAlertDialog(text);
    }

    [CommandMethod("XMCPLOG")]
    public static void OpenLog()
    {
        var path = HubLogPath();
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        else
        {
            Application.ShowAlertDialog("Chưa có log hub: " + path);
        }
    }
}
