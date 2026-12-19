using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Xmcp;

[assembly: ExtensionApplication(typeof(Plugin))]

namespace Xmcp;

/// <summary>Điểm vào: AutoCAD nạp qua bundle (ApplicationPlugins) và gọi Initialize trên luồng chính.</summary>
public sealed class Plugin : IExtensionApplication
{
    private BridgeServer? _server;
    private MainThread? _main;

    public void Initialize()
    {
        _main = new MainThread();
        _server = new BridgeServer(_main);
        try
        {
            _server.Start();
            XmcpUi.BridgePrefix = _server.Prefix;
            Log($"bridge nghe tại {_server.Prefix}");
        }
        catch (System.Exception ex)
        {
            // Không để lỗi cổng bận làm AutoCAD khởi động lỗi; chỉ ghi ra dòng lệnh.
            Log("không khởi động được bridge: " + ex.Message);
        }
        try
        {
            XmcpUi.Install();
        }
        catch (System.Exception ex)
        {
            Log("không dựng được tab ribbon: " + ex.Message);
        }
    }

    public void Terminate()
    {
        XmcpUi.Uninstall();
        _server?.Dispose();
        _main?.Dispose();
    }

    private static void Log(string message)
    {
        try
        {
            Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n[XMCP] " + message + "\n");
        }
        catch (System.Exception)
        {
            // Chưa có tài liệu: bỏ qua.
        }
    }
}
