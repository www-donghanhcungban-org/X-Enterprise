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
        try { Vps.Plan("instabox Run"); }
        catch (ArgumentException) { Console.WriteLine("3 profiles OK, unknown action rejected"); return; }
        throw new Exception("Unexpected action accepted");
    }
}
