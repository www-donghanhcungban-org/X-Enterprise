using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Xmcp;
using System.Security.Cryptography;
using System.Text;

[assembly: CommandClass(typeof(Probe))]
public sealed class Probe
{
    static readonly string root = Path.GetDirectoryName(typeof(Probe).Assembly.Location)!;
    static string Snapshot(Document doc)
    {
        using var tx = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var table = (BlockTable)tx.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        List<string> entries = [];
        int layouts = 0;
        foreach (ObjectId id in table)
        {
            var block = (BlockTableRecord)tx.GetObject(id, OpenMode.ForRead);
            if (!block.IsLayout) continue;
            layouts++;
            entries.Add("layout=" + block.Name);
            foreach (ObjectId entity in block) entries.Add(block.Name + ":" + entity.Handle);
        }
        entries.Sort(StringComparer.Ordinal);
        return $"{layouts} layouts, {entries.Count-layouts} entities, {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",entries))))}";
    }
    [CommandMethod("XEIDLE119", CommandFlags.Session)]
    public void Run()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (Environment.GetEnvironmentVariable("XE_IDLE119_ROOT") != root || doc == null || !string.Equals(doc.Name,Path.Combine(root,"sample119.dwg"),StringComparison.OrdinalIgnoreCase)) return;
        var log = Path.Combine(root,"result.txt");
        using var locked = doc.LockDocument();
        string before = Snapshot(doc);
        var queue = new MainThread();
        int calls = 0;
        var pending = queue.Run(() => ++calls,TimeSpan.FromMilliseconds(200));
        bool rejected = false;
        try { pending.WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult(); }
        catch (NotStartedException) { rejected = true; }
        // Second callback proves the real Idle event drained the same queue.
        _ = queue.Run(() =>
        {
            try
            {
                if (Application.DocumentManager.MdiActiveDocument != doc) return false;
                using var guard = doc.LockDocument();
                string after = Snapshot(doc);
                bool ok = rejected && calls == 0 && before == after;
                File.WriteAllLines(log, [before,after,$"rejected={rejected} calls={calls} Idle=True pass={ok}"]);
                if (Application.DocumentManager.Count == 1 && Convert.ToInt16(Application.GetSystemVariable("DBMOD")) == 0)
                    doc.SendStringToExecute("_.QUIT\n",true,false,false);
                return ok;
            }
            catch (System.Exception e) { File.WriteAllText(log,e.Message); return false; }
            finally { queue.Dispose(); }
        },TimeSpan.FromSeconds(45));
    }
}
