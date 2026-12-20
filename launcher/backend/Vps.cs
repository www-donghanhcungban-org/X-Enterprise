using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace AILaunch
{
    public sealed class VpsRequest
    {
        public string id { get; set; }
        public string mode { get; set; }
    }

    internal static class Vps
    {
        const string Connector = @"C:\VPS\Connect-Vps.ps1";
        const string Instabox = @"C:\VPS\INSTABOX.SH\XAgent.ps1";
        static readonly string Ai = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"XMCP\offline-ai");
        static readonly string Cli = Path.Combine(Ai, "llama-cli.exe");
        static readonly string Model = Path.Combine(Ai, "model.gguf");
        static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        static readonly string Ssh = Path.Combine(Environment.SystemDirectory, @"OpenSSH\ssh.exe");
        static readonly object Gate = new object();
        static DateTime last;

        static IEnumerable<string> Aliases()
        {
            string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".ssh\config");
            if (!File.Exists(config)) yield break;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "dhcb", "vps-cu", "instabox" };
            foreach (string line in File.ReadLines(config))
            {
                var m = Regex.Match(line, @"^\s*Host\s+([a-zA-Z0-9][a-zA-Z0-9._-]{0,79})\s*(?:#.*)?$", RegexOptions.IgnoreCase);
                if (m.Success && seen.Add(m.Groups[1].Value)) yield return m.Groups[1].Value;
            }
        }

        static bool Ready() { return File.Exists(Cli) && File.Exists(Model); }
        static string Folder(string id)
        {
            return id == "dhcb" ? "4CPUx24GB" : id == "vps-cu" ? "3CPUx3GB" : "INSTABOX.SH";
        }

        static bool Available(string id, Func<string, bool> exists)
        {
            if (!exists(Ssh)) return false;
            if (id.StartsWith("ssh:", StringComparison.Ordinal)) return true;
            return exists(id == "instabox" ? Instabox : Connector) && exists(PowerShell)
                && exists(Path.Combine(@"C:\VPS", Folder(id), ".env"));
        }
        public static object List()
        {
            var items = new List<object>();
            foreach (var id in new [] { "dhcb", "vps-cu", "instabox" })
            {
                string folder = Folder(id);
                bool available = Available(id, File.Exists);
                items.Add(new { id, name = id == "instabox" ? "Instabox" : id == "dhcb" ? "DHCB" : "VPS cũ",
                    detail = id == "instabox" ? "X-Agents · Shell" : folder, available });
            }
            foreach (var alias in Aliases())
                items.Add(new { id = "ssh:" + alias, name = alias, detail = "Bí danh OpenSSH", available = File.Exists(Ssh) });
            return new { items, ai = Ready() };
        }

        static ProcessStartInfo Terminal(string file, string args, string cwd)
        {
            return new ProcessStartInfo(file, args) { WorkingDirectory = cwd, UseShellExecute = true };
        }

        public static ProcessStartInfo Plan(string id)
        {
            if (id == "dhcb" || id == "vps-cu" || id == "instabox")
            {
                string file = id == "instabox" ? Instabox : Connector;
                return Terminal(PowerShell, "-NoProfile -NoExit -File \"" + file + "\" " +
                    (id == "instabox" ? "Shell" : id), Path.GetDirectoryName(file));
            }
            foreach (var alias in Aliases())
                if (id == "ssh:" + alias)
                    return Terminal(Ssh, "-o ForwardAgent=no -o ClearAllForwardings=yes " + alias, Environment.SystemDirectory);
            throw new ArgumentException("Hồ sơ VPS không hợp lệ.");
        }

        public static object Open(VpsRequest request)
        {
            return Open(request, File.Exists, info => Process.Start(info));
        }

        internal static object Open(VpsRequest request, Func<string, bool> exists, Action<ProcessStartInfo> start)
        {
            if (request == null || (request.mode != "both" && request.mode != "ssh"))
                throw new ArgumentException("Chọn SSH hoặc AI + SSH.");
            var ssh = Plan(request.id);
            lock (Gate)
            {
                if ((DateTime.UtcNow - last).TotalSeconds < 2) throw new ArgumentException("Đang mở phiên, vui lòng đợi.");
                if (!Available(request.id, exists)) throw new ArgumentException("Thiếu tệp kết nối. Hãy đọc lại hồ sơ VPS.");
                if (request.mode == "both" && (!exists(Cli) || !exists(Model)))
                    throw new ArgumentException("Chưa cài AI ngoại tuyến.");
                last = DateTime.UtcNow;
                bool opened = false;
                try
                {
                    if (request.mode == "both")
                    {
                        start(Terminal(Cli, "--offline -m model.gguf -c 4096", Ai));
                        opened = true;
                    }
                    start(ssh);
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    throw new ArgumentException(opened
                        ? "Đã mở AI nhưng chưa mở được SSH. Thử lại bằng nút SSH."
                        : "Không mở được terminal. Kiểm tra quyền chạy ứng dụng trên máy.");
                }
                return new { ok = true };
            }
        }
    }
}
