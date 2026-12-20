using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using System.Text.Json;
using static Xmcp.MepPlan;

namespace Xmcp;

public static class Clean
{
    private static Database Open(string path)
    {
        var db = new Database(false, true);
        db.ReadDwgFile(path, FileOpenMode.OpenForReadAndReadShare, false, "");
        db.CloseInput(true);
        return db;
    }

    private static Dictionary<string, Item> Read(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var result = new Dictionary<string, Item>();
        foreach (ObjectId id in table)
        {
            var def = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (def.IsFromExternalReference || def.IsFromOverlayReference)
                throw new InvalidDataException("Xref chưa bind");
            if (def.IsDependent) continue;
            foreach (ObjectId item in def)
            {
                if (tr.GetObject(item, OpenMode.ForRead) is not Entity e) continue;
                var name = e is BlockReference br ? ((BlockTableRecord)tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead)).Name : "";
                var actual = e is BlockReference reference ? ((BlockTableRecord)tr.GetObject(reference.BlockTableRecord, OpenMode.ForRead)).Name : "";
                var row = new Item(def.Name, e.Layer, name, e.GetType().Name, e.Handle.ToString(), actual);
                result.Add(row.Handle, row);
            }
        }
        return result;
    }

    [CommandMethod("XMCPCLEANMEP")]
    public static void Run()
    {
        var output = Environment.GetEnvironmentVariable("XMCP_OUTPUT")!;
        try
        {
            using var db = Open(Environment.GetEnvironmentVariable("XMCP_SOURCE")!);
            var before = Read(db);
            Geometry.Export(db, output, "before.json");
            var remove = MepPlan.Select(before.Values);
            using (var report = File.Open(Path.Combine(output, "audit.json"), FileMode.CreateNew))
                JsonSerializer.Serialize(report, remove);
            if (remove.Count == 0 || Environment.GetEnvironmentVariable("XMCP_AUDIT_ONLY") == "1") return;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var row in remove)
                {
                    var id = db.GetObjectId(false, new Handle(Convert.ToInt64(row.Handle, 16)), 0);
                    tr.GetObject(id, OpenMode.ForWrite, false, true).Erase();
                    before.Remove(row.Handle);
                }
                tr.Commit();
            }
            // Only references containing an edited definition can change derived extents.
            var affected = remove.Select(r => r.Owner).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool added;
            do
            {
                added = false;
                foreach (var r in before.Values)
                    if (r.Definition.Length > 0 && affected.Contains(r.Definition))
                        added |= affected.Add(r.Owner);
            } while (added);
            var parents = before.Values.Where(r => affected.Contains(r.Definition))
                .Select(r => r.Handle).ToArray();
            File.WriteAllText(Path.Combine(output, "parents.json"), JsonSerializer.Serialize(parents));
            var candidate = Path.Combine(output, "candidate.dwg");
            if (File.Exists(candidate)) throw new IOException();
            db.SaveAs(candidate, DwgVersion.Current);
            using var check = Open(candidate);
            var after = Read(check);
            Geometry.Export(check, output, "after.json");
            var delta = before.Values.Except(after.Values).Concat(after.Values.Except(before.Values)).ToList();
            File.WriteAllText(Path.Combine(output, "delta.json"), JsonSerializer.Serialize(delta));
            if (delta.Count == 0 && MepPlan.Select(after.Values).Count == 0)
                File.WriteAllText(Path.Combine(output, "verified.txt"), $"{before.Count + remove.Count} - {remove.Count} = {after.Count}");
        }
        catch (System.Exception ex)
        {
            File.WriteAllText(Path.Combine(output, "error.txt"), ex.ToString());
        }
    }
}
