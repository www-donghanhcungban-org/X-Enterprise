using Autodesk.AutoCAD.DatabaseServices;
using System.Text.Json.Nodes;
namespace Xmcp;

internal static class FlatBlocks
{
    private static bool Mep(string value) => Pure.IsMep(value);
    internal static bool External(BlockTableRecord def) =>
        def.IsFromExternalReference || def.IsFromOverlayReference || def.IsDependent;
    /// <param name="draft">Block sắp tạo (chưa có trong bảng block), xét như một định nghĩa chứa các phần tử này.</param>
    internal static IEnumerable<JsonNode> Inspect(Database db, Transaction tr, ObjectId? target=null, string? layer=null,
        (string Name, IReadOnlyList<ObjectId> Members)? draft=null)
    {
        var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
        var marked=new HashSet<ObjectId>();
        var edges=new List<(ObjectId Parent, string ParentName, BlockTableRecord Child,string Handle)>();
        var ids = target.HasValue ? new Queue<ObjectId>([target.Value]) : new Queue<ObjectId>(table.Cast<ObjectId>());
        if (draft.HasValue) ids.Enqueue(ObjectId.Null);
        var seen = new HashSet<ObjectId>();
        while (ids.TryDequeue(out var id))
        {
            if (!seen.Add(id)) continue;
            var def=id.IsNull ? null : (BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
            if(def is not null && External(def)) continue;
            var name=def?.Name ?? draft!.Value.Name;
            var isLayout=def is { IsLayout: true };
            if(Mep(name) || (id == target && layer != null && Mep(layer))) marked.Add(id);
            foreach(var childId in def?.Cast<ObjectId>() ?? draft!.Value.Members)
            {
                var obj=tr.GetObject(childId,OpenMode.ForRead);
                if(obj is ProxyEntity)
                {
                    yield return new JsonObject {["reason"]="UNVERIFIED_PROXY",["parent"]=name,["handle"]=obj.Handle.ToString()};
                    continue;
                }
                if(obj is not BlockReference child)
                {
                    if(!isLayout && obj is Entity e && Mep(e.Layer)) marked.Add(id);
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
                if(!isLayout) edges.Add((id,name,sub,child.Handle.ToString()));
            }
        }
        foreach(var edge in edges)
            if(marked.Contains(edge.Parent) || marked.Contains(edge.Child.ObjectId))
                yield return new JsonObject {["reason"]="MEP_NESTED",["parent"]=edge.ParentName,
                    ["child"]=edge.Child.Name,["handle"]=edge.Handle};
    }
    internal static bool Blocked(Database db,Transaction tr) => Inspect(db,tr).Any();
    /// <summary>
    /// Vi phạm nằm trong block <paramref name="name"/> gồm các phần tử này, kể cả ở block con mọi cấp. Xét cùng cả bản vẽ vì một block con
    /// thành block MEP khi có bản chèn khác nằm trên layer MEP; bỏ qua vi phạm có sẵn ở chỗ khác. Chưa tạo block thì created = false.
    /// </summary>
    internal static List<JsonNode> Around(Database db,Transaction tr,string name,IReadOnlyList<ObjectId> members,bool created)
    {
        var names=NestedNames(tr,members).Append(name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Inspect(db,tr,draft: created ? null : (name,members)).Where(v=>names.Contains(v["parent"]!.GetValue<string>())).ToList();
    }
    /// <summary>Tên mọi block mà các phần tử này chèn, kể cả lồng ở mọi cấp.</summary>
    internal static List<string> NestedNames(Transaction tr,IEnumerable<ObjectId> members)
    {
        var names=new List<string>();
        var seen=new HashSet<ObjectId>();
        var ids=new Queue<ObjectId>(members);
        void Visit(ObjectId id)
        {
            if(id.IsNull || !seen.Add(id)) return;
            var def=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
            names.Add(def.Name);
            foreach(ObjectId childId in def) ids.Enqueue(childId);
        }
        while(ids.TryDequeue(out var id))
        {
            switch(tr.GetObject(id,OpenMode.ForRead))
            {
                case BlockReference child:
                    Visit(child.BlockTableRecord);
                    if(child.IsDynamicBlock) Visit(child.DynamicBlockTableRecord);
                    break;
                case MLeader { ContentType: ContentType.BlockContent } leader:
                    Visit(leader.BlockContentId);
                    break;
            }
        }
        return names;
    }
    internal static bool InvalidImport(Database source,ObjectId id,string layer)
    {
        using var tx=source.TransactionManager.StartOpenCloseTransaction();
        return Inspect(source,tx,id,layer).Any();
    }
}
