using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("X-Launch")]
[assembly: AssemblyProduct("X-Launch")]
[assembly: AssemblyVersion("2.0.0.0")]

/// <summary>X-Launch nay là một trang của ứng dụng desktop. Tệp này chỉ để lối tắt đã tạo và đã ghim còn chạy.</summary>
static class Forward
{
    [STAThread]
    static int Main(string[] args)
    {
        string here = AppDomain.CurrentDomain.BaseDirectory;
        string app = Path.GetFullPath(Path.Combine(here, @"..\desktop\X-Enterprise.exe"));
        try
        {
            bool legacyDesktop = Path.GetFileName(Application.ExecutablePath).Equals("X-Explorer.exe", StringComparison.OrdinalIgnoreCase);
            string arguments = args.Length != 0 ? Tail(Environment.CommandLine) : legacyDesktop ? "" : "--page launch";
            var start = new ProcessStartInfo(app, arguments);
            start.UseShellExecute = false;
            start.WorkingDirectory = Path.GetDirectoryName(app);
            using (Process.Start(start)) return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show("Chưa mở được X-Launch.\n\n" + app + "\n" + e.Message + "\n\nCài lại X-Enterprise để có đủ tệp.", "X-Launch", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>Phần sau tên chương trình, giữ nguyên từng ký tự để không phải đặt lại dấu ngoặc kép.</summary>
    static string Tail(string line)
    {
        int end = line.StartsWith("\"") ? line.IndexOf('"', 1) + 1 : line.IndexOfAny(new[] { ' ', '\t' });
        return line.Substring(end).Trim();
    }
}
