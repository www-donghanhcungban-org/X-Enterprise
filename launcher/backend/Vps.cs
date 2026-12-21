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
        internal static readonly bool Nine = File.Exists(Path.Combine(Ai, "lmstudio-9b.enabled"));
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly string Local = Path.Combine(Home, "LocalAI9B");
        static readonly string Script = Path.Combine(Local, "AI.ps1");
        static readonly string Pwsh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\pwsh.exe");
        static readonly string NineModel = Path.Combine(Home, @".lmstudio\models\unsloth\Qwen3.5-9B-GGUF\Qwen3.5-9B-Q5_K_M.gguf");
        const string ModelFile = "qwen3.5-4b.gguf";
        static readonly string Model = Path.Combine(Ai, ModelFile);
        static readonly string DeviceFile = Path.Combine(Ai, "device.txt");
        static readonly string Device = File.Exists(DeviceFile) ? File.ReadAllText(DeviceFile).Trim() : "";
        static readonly string Cli = Path.Combine(Ai, Device == "" ? "" : "vulkan", "llama-cli.exe");

        internal static ProcessStartInfo Chat(bool nine)
        {
            if (nine) return Terminal(Pwsh, "-NoProfile -File \"" + Script + "\" Max -Interactive", Local);
            string args = "--offline -c 4096 -b 512 --reasoning off --no-warmup -m ";
            if (Device == "") return Terminal(Cli, args + ModelFile, Ai);
            if (!Regex.IsMatch(Device, @"^Vulkan[0-9]+$")) throw new ArgumentException("GPU không hợp lệ.");
            return Terminal(Cli, args + @"..\" + ModelFile + " -dev " + Device +
                " -sm none -ngl all --fit off -ot token_embd.weight=" + Device, Path.GetDirectoryName(Cli));
        }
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

        internal static bool Ready(Func<string, bool> exists, bool nine)
        {
            return nine ? exists(Pwsh) && exists(Script) && exists(NineModel) && exists(Path.Combine(Local, "chat.py"))
                        : exists(Cli) && exists(Model);
        }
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
            return new { items, ai = Ready(File.Exists, Nine), model = Nine ? "Qwen3.5 9B" : "Qwen3.5 4B" };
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

        static DateTime lastChat;

        internal static object OpenChat(Func<string, bool> exists, Action<ProcessStartInfo> start)
        {
            lock (Gate)
            {
                if (!Ready(exists, Nine))
                    throw new ArgumentException(Nine ? "Kiểm tra LocalAI9B và model Q5_K_M trong LM Studio."
                        : "Thiếu Qwen3.5 4B hoặc llama.cpp. Chạy python launcher/setup_ai.py --vulkan.");
                if ((DateTime.UtcNow - lastChat).TotalSeconds < 2)
                    throw new ArgumentException("Đang mở Qwen, vui lòng đợi.");
                try { start(Chat(Nine)); }
                catch (System.ComponentModel.Win32Exception)
                {
                    throw new ArgumentException("Không mở được Qwen. Kiểm tra quyền chạy ứng dụng trên máy.");
                }
                lastChat = DateTime.UtcNow;
                return new { ok = true };
            }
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
                if (request.mode == "both" && !Ready(exists, Nine))
                    throw new ArgumentException("Chưa cài AI ngoại tuyến.");
                last = DateTime.UtcNow;
                bool opened = false;
                try
                {
                    if (request.mode == "both")
                    {
                        start(Chat(Nine));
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
