using Autodesk.AutoCAD.DatabaseServices;
using System.Text.Json.Nodes;
namespace Xmcp;

internal static class FlatBlocks
{
    private static bool Mep(string value) => Pure.IsMep(value);
    internal static bool External(BlockTableRecord def) =>
        def.IsFromExternalReference || def.IsFromOverlayReference || def.IsDependent;
    internal static IEnumerable<JsonNode> Inspect(Database db, Transaction tr, ObjectId? target=null, string? layer=null)
    {
        var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
        var marked=new HashSet<ObjectId>();
        var edges=new List<(BlockTableRecord Parent, BlockTableRecord Child,string Handle)>();
        var ids = target.HasValue ? new Queue<ObjectId>([target.Value]) : new Queue<ObjectId>(table.Cast<ObjectId>());
        var seen = new HashSet<ObjectId>();
        while (ids.TryDequeue(out var id))
        {
            if (!seen.Add(id)) continue;
            var def=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
            if(External(def)) continue;
            if(Mep(def.Name) || (id == target && layer != null && Mep(layer))) marked.Add(id);
            foreach(ObjectId childId in def)
            {
                var obj=tr.GetObject(childId,OpenMode.ForRead);
                if(obj is ProxyEntity)
                {
                    yield return new JsonObject {["reason"]="UNVERIFIED_PROXY",["parent"]=def.Name,["handle"]=obj.Handle.ToString()};
                    continue;
                }
                if(obj is not BlockReference child)
                {
                    if(!def.IsLayout && obj is Entity e && Mep(e.Layer)) marked.Add(id);
                    continue;
                }
                var sub=(BlockTableRecord)tr.GetObject(child.BlockTableRecord,OpenMode.ForRead);
                if(External(sub)) continue;
                if (target.HasValue) ids.Enqueue(sub.ObjectId);
                if(Mep(child.Layer) || Mep(sub.Name)) marked.Add(sub.ObjectId);
                if(child.IsDynamicBlock)
                {
                    var original=(BlockTableRecord)tr.GetObject(child.DynamicBlockTableRecord,OpenMode.ForRead);
                    if (target.HasValue) ids.Enqueue(original.ObjectId);
                    if(Mep(original.Name) || Mep(child.Layer))
                    {
                        marked.Add(original.ObjectId);
                        marked.Add(sub.ObjectId);
                    }
                }
                if(!def.IsLayout) edges.Add((def,sub,child.Handle.ToString()));
            }
        }
        foreach(var edge in edges)
            if(marked.Contains(edge.Parent.ObjectId) || marked.Contains(edge.Child.ObjectId))
                yield return new JsonObject {["reason"]="MEP_NESTED",["parent"]=edge.Parent.Name,
                    ["child"]=edge.Child.Name,["handle"]=edge.Handle};
    }
    internal static bool Blocked(Database db,Transaction tr) => Inspect(db,tr).Any();
    internal static bool InvalidImport(Database source,ObjectId id,string layer)
    {
        using var tx=source.TransactionManager.StartOpenCloseTransaction();
        return Inspect(source,tx,id,layer).Any();
    }
}
