using Autodesk.AutoCAD.DatabaseServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace Xmcp;

internal static class FlatBlocks
{
    private static readonly Regex Pattern = new(@"(?:^|[^A-Z0-9])(?:MEP|HVAC|PCCC|FIRE|FP|ELV|ELEC|PLUMBING|DUCT|PIPE|SPRINKLER|SEAD|TEAD|FAD|RAD|SAD|EAD|CHWS|CHWR|FCU|AHU|CẤP NƯỚC|THOÁT NƯỚC|ĐIỆN)(?:$|[^A-Z0-9])|^(?:[0-9]+F[_-])?(?:VHT[_-])?(?:[MEP][_-]|(?:OG|NN|OD)[_-](?:PK|ONG)[_-])",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static bool Mep(string value) => Pattern.IsMatch(value.Trim().ToUpperInvariant().Split(" - ")[0]);
    internal static bool External(BlockTableRecord def) =>
        def.IsFromExternalReference || def.IsFromOverlayReference || def.IsDependent;
    internal static IEnumerable<JsonNode> Inspect(Database db, Transaction tr, ObjectId? target=null)
    {
        var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
        var marked=new HashSet<ObjectId>();
        var edges=new List<(BlockTableRecord Parent, BlockTableRecord Child,string Handle)>();
        IEnumerable<ObjectId> ids=target.HasValue ? new[]{target.Value} : table.Cast<ObjectId>();
        foreach(var id in ids)
        {
            var def=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
            if(External(def)) continue;
            if(target.HasValue || Mep(def.Name)) marked.Add(id);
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
                if(Mep(child.Layer) || Mep(sub.Name)) marked.Add(sub.ObjectId);
                if(child.IsDynamicBlock)
                {
                    var original=(BlockTableRecord)tr.GetObject(child.DynamicBlockTableRecord,OpenMode.ForRead);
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
    internal static bool InvalidImport(Database source,ObjectId id)
    {
        using var tx=source.TransactionManager.StartOpenCloseTransaction();
        return Inspect(source,tx,id).Any();
    }
}
