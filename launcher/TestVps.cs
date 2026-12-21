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
        var model = Vps.Nine ? "Qwen3.5-9B-Q5_K_M.gguf" : "qwen3.5-4b.gguf";
        var cli = Vps.Nine ? "pwsh.exe" : "llama-cli.exe";
        var nine = Vps.Chat(true);
        if (!nine.Arguments.EndsWith("AI.ps1\" Max -Interactive") || !nine.FileName.EndsWith("pwsh.exe"))
            throw new Exception("Wrong LM Studio profile");
        foreach (string missing in new [] { "pwsh.exe", "AI.ps1", "chat.py", "Qwen3.5-9B-Q5_K_M.gguf" })
            if (Vps.Ready(path => !path.EndsWith(missing), true)) throw new Exception("Incomplete 9B");
        foreach (string missing in new [] { cli, model })
        {
            try
            {
                Vps.OpenChat(path => !path.EndsWith(missing), started.Add);
                throw new Exception("Missing chat prerequisite accepted");
            }
            catch (ArgumentException) { if (started.Count != 0) throw; }
        }
        Vps.OpenChat(path => path.EndsWith(cli) || path.EndsWith(model) || path.EndsWith("AI.ps1") || path.EndsWith("chat.py"), started.Add);
        try { Vps.OpenChat(path => true, started.Add); }
        catch (ArgumentException) { }
        if (started.Count != 1 || !started[0].FileName.EndsWith(cli) ||
            (Vps.Nine ? started[0].Arguments != nine.Arguments :
            !started[0].Arguments.Contains("--offline") || !started[0].Arguments.Contains(model)))
            throw new Exception("Standalone chat must open Qwen only once");
        if (Array.IndexOf(args, "--live-chat") >= 0)
        {
            var chat = started[0];
            chat.UseShellExecute = false;
            chat.CreateNoWindow = true;
            chat.RedirectStandardOutput = true;
            chat.RedirectStandardInput = Vps.Nine;
            if (!Vps.Nine) chat.Arguments += " --simple-io -st -n 32 -p \"Return only the sum of 8 and 12.\"";
            using (var process = System.Diagnostics.Process.Start(chat))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (Vps.Nine) { process.StandardInput.WriteLine("Return only the sum of 8 and 12."); process.StandardInput.Close(); }
                if (!process.WaitForExit(90000))
                {
                    process.Kill();
                    throw new Exception("Qwen timed out");
                }
                if (process.ExitCode != 0 || !System.Text.RegularExpressions.Regex.IsMatch(output.Result, Vps.Nine ? @"(?m)>\s*20\.?\s*$" : @"(?m)^\s*20\.?\s*$"))
                    throw new Exception("Qwen did not answer 20");
                Console.WriteLine("Standalone Qwen answered 20");
            }
        }
        started.Clear();
        foreach (string missing in new [] { ".env", model, "XAgent.ps1", "ssh.exe" })
        {
            try
            {
                Vps.Open(request, path => !path.EndsWith(missing), started.Add);
                throw new Exception("Missing prerequisite accepted");
            }
            catch (ArgumentException) { if (started.Count != 0) throw; }
        }
        Vps.Open(request, path => true, started.Add);
        if (started.Count != 2 || (Vps.Nine ? started[0].Arguments != nine.Arguments : !started[0].Arguments.Contains("--offline") ||
            !started[0].Arguments.Contains("qwen3.5-4b.gguf") ||
            !started[0].Arguments.Contains("--reasoning off")) ||
            !started[1].Arguments.EndsWith("XAgent.ps1\" Shell")) throw new Exception("Wrong pair");
        try { Vps.Open(request, path => true, started.Add); }
        catch (ArgumentException) { }
        if (started.Count != 2) throw new Exception("Double click");
        try { Vps.Plan("instabox Run"); }
        catch (ArgumentException) { Console.WriteLine("3 profiles OK, unknown action rejected"); return; }
        throw new Exception("Unexpected action accepted");
    }
}
