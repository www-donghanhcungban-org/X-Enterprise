using System;
using AILaunch;

class TestVps
{
    static void Main(string[] args)
    {
        foreach (var id in new [] { "dhcb", "vps-cu", "instabox" })
        {
            var plan = Vps.Plan(id);
            string expected = id == "instabox" ? "XAgent.ps1\" Shell" : "Connect-Vps.ps1\" " + id;
            if (!plan.Arguments.EndsWith(expected, StringComparison.Ordinal)) throw new Exception(id);
        }
        var request = new VpsRequest { id = "instabox", mode = "both" };
        var started = new System.Collections.Generic.List<System.Diagnostics.ProcessStartInfo>();
        foreach (string missing in new [] { "llama-cli.exe", "qwen3.5-4b.gguf" })
        {
            try
            {
                Vps.OpenChat(path => !path.EndsWith(missing), started.Add);
                throw new Exception("Missing chat prerequisite accepted");
            }
            catch (ArgumentException) { if (started.Count != 0) throw; }
        }
        Vps.OpenChat(path => path.EndsWith("llama-cli.exe") || path.EndsWith("qwen3.5-4b.gguf"), started.Add);
        try { Vps.OpenChat(path => true, started.Add); }
        catch (ArgumentException) { }
        if (started.Count != 1 || !started[0].FileName.EndsWith("llama-cli.exe") ||
            !started[0].Arguments.Contains("--offline") || !started[0].Arguments.Contains("qwen3.5-4b.gguf"))
            throw new Exception("Standalone chat must open Qwen only once");
        if (Array.IndexOf(args, "--live-chat") >= 0)
        {
            var chat = started[0];
            chat.UseShellExecute = false;
            chat.CreateNoWindow = true;
            chat.RedirectStandardOutput = true;
            chat.Arguments += " --simple-io -st -n 32 -p \"Return only the sum of 8 and 12.\"";
            using (var process = System.Diagnostics.Process.Start(chat))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(90000))
                {
                    process.Kill();
                    throw new Exception("Qwen timed out");
                }
                if (process.ExitCode != 0 || !System.Text.RegularExpressions.Regex.IsMatch(output.Result, @"(?m)^\s*20\.?\s*$"))
                    throw new Exception("Qwen did not answer 20");
                Console.WriteLine("Standalone Qwen answered 20");
            }
        }
        started.Clear();
        foreach (string missing in new [] { ".env", "qwen3.5-4b.gguf", "XAgent.ps1", "ssh.exe" })
        {
            try
            {
                Vps.Open(request, path => !path.EndsWith(missing), started.Add);
                throw new Exception("Missing prerequisite accepted");
            }
            catch (ArgumentException) { if (started.Count != 0) throw; }
        }
        Vps.Open(request, path => true, started.Add);
        if (started.Count != 2 || !started[0].Arguments.Contains("--offline") ||
            !started[0].Arguments.Contains("qwen3.5-4b.gguf") ||
            !started[0].Arguments.Contains("--reasoning off") ||
            !started[1].Arguments.EndsWith("XAgent.ps1\" Shell")) throw new Exception("Wrong pair");
        try { Vps.Open(request, path => true, started.Add); }
        catch (ArgumentException) { }
        if (started.Count != 2) throw new Exception("Double click");
        try { Vps.Plan("instabox Run"); }
        catch (ArgumentException) { Console.WriteLine("3 profiles OK, unknown action rejected"); return; }
        throw new Exception("Unexpected action accepted");
    }
}
