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
        public static object List()
        {
            var items = new List<object>();
            foreach (var id in new [] { "dhcb", "vps-cu", "instabox" })
            {
                string folder = id == "dhcb" ? "4CPUx24GB" : id == "vps-cu" ? "3CPUx3GB" : "INSTABOX.SH";
                bool available = File.Exists(id == "instabox" ? Instabox : Connector)
                    && File.Exists(Path.Combine(@"C:\VPS", folder, ".env")) && File.Exists(PowerShell) && File.Exists(Ssh);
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
            if (request == null || (request.mode != "both" && request.mode != "ssh"))
                throw new ArgumentException("Chọn SSH hoặc AI + SSH.");
            var ssh = Plan(request.id);
            lock (Gate)
            {
                if ((DateTime.UtcNow - last).TotalSeconds < 2) throw new ArgumentException("Đang mở phiên, vui lòng đợi.");
                if (request.mode == "both" && !Ready()) throw new ArgumentException("Chưa cài AI ngoại tuyến.");
                last = DateTime.UtcNow;
                if (request.mode == "both")
                    Process.Start(Terminal(Cli, "--offline -m model.gguf -c 4096", Ai));
                Process.Start(ssh);
                return new { ok = true };
            }
        }
    }
}
