using System;
using AILaunch;

class TestVps
{
    static void Main()
    {
        foreach (var id in new [] { "dhcb", "vps-cu", "instabox" })
        {
            var plan = Vps.Plan(id);
            string expected = id == "instabox" ? "XAgent.ps1\" Shell" : "Connect-Vps.ps1\" " + id;
            if (!plan.Arguments.EndsWith(expected, StringComparison.Ordinal)) throw new Exception(id);
        }
        var request = new VpsRequest { id = "instabox", mode = "both" };
        var started = new System.Collections.Generic.List<System.Diagnostics.ProcessStartInfo>();
        foreach (string missing in new [] { ".env", "model.gguf", "XAgent.ps1", "ssh.exe" })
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
            !started[1].Arguments.EndsWith("XAgent.ps1\" Shell")) throw new Exception("Wrong pair");
        try { Vps.Open(request, path => true, started.Add); }
        catch (ArgumentException) { }
        if (started.Count != 2) throw new Exception("Double click");
        try { Vps.Plan("instabox Run"); }
        catch (ArgumentException) { Console.WriteLine("3 profiles OK, unknown action rejected"); return; }
        throw new Exception("Unexpected action accepted");
    }
}
