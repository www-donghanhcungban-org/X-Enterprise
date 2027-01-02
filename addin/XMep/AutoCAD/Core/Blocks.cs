using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Block ký hiệu do X-MEP tự vẽ bằng code (không dùng thư viện DWG ngoài).
    /// Quy ước: vẽ ký hiệu theo kích thước GIẤY (mm), tâm tại gốc (0,0); khi chèn nhân Settings.SymbolScale.
    /// Tên block bắt đầu bằng "XE_".
    /// </summary>
    public static class Blocks
    {
        /// <summary>Tạo block nếu chưa có. build(btr, tr) thêm hình bằng Blocks.Put(...).</summary>
        public static ObjectId Ensure(Transaction tr, Database db, string name, Action<BlockTableRecord, Transaction> build)
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(name)) return bt[name];
            bt.UpgradeOpen();
            var btr = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
            var id = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);
            build(btr, tr);
            return id;
        }

        /// <summary>Thêm hình vào định nghĩa block: layer 0, màu/nét/độ dày ByBlock (ăn theo layer khi chèn).</summary>
        public static void Put(Transaction tr, BlockTableRecord btr, Entity e)
        {
            // Thêm vào block TRƯỚC rồi mới đặt thuộc tính (đối tượng đã thuộc bản vẽ nên tra được tên linetype).
            // (Bản cũ gán LinetypeId = ObjectId.Null -> AutoCAD ném eNullObjectId.)
            btr.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
            e.Layer = "0";
            e.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
            try { e.Linetype = "BYBLOCK"; } catch { }
            e.LineWeight = LineWeight.ByBlock;
        }

        /// <summary>Thêm thuộc tính (attribute) vào định nghĩa block.</summary>
        public static void PutAttribute(Transaction tr, Database db, BlockTableRecord btr, string tag, string prompt, string defValue, Point3d pos, double height,
            TextHorizontalMode hm = TextHorizontalMode.TextCenter, TextVerticalMode vm = TextVerticalMode.TextVerticalMid, bool invisible = false)
        {
            var ad = new AttributeDefinition();
            ad.SetDatabaseDefaults(db);
            ad.Tag = tag;
            ad.Prompt = prompt;
            ad.TextString = defValue ?? "";
            ad.TextStyleId = Draw.EnsureTextStyle(tr, db);
            ad.Height = height;
            ad.Position = pos;
            ad.Invisible = invisible;
            if (hm != TextHorizontalMode.TextLeft || vm != TextVerticalMode.TextBase)
            {
                ad.HorizontalMode = hm;
                ad.VerticalMode = vm;
                ad.AlignmentPoint = pos;
            }
            Put(tr, btr, ad);
            try { ad.AdjustAlignment(db); } catch { }
        }

        /// <summary>Chèn block. attrs: TAG -> giá trị (không có thì lấy mặc định).</summary>
        public static BlockReference Insert(Transaction tr, Database db, BlockTableRecord space, ObjectId blockId, Point3d pos, double scale, double rotation, string layer,
            IDictionary<string, string> attrs = null)
        {
            var br = new BlockReference(pos, blockId);
            br.SetDatabaseDefaults(db);
            br.ScaleFactors = new Scale3d(scale);
            br.Rotation = rotation;
            br.Layer = layer;
            space.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);

            var btr = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);
            if (btr.HasAttributeDefinitions)
            {
                foreach (ObjectId id in btr)
                {
                    var ad = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                    if (ad == null || ad.Constant) continue;
                    var ar = new AttributeReference();
                    ar.SetAttributeFromBlock(ad, br.BlockTransform);
                    string v;
                    if (attrs != null && attrs.TryGetValue(ad.Tag, out v)) ar.TextString = v ?? "";
                    br.AttributeCollection.AppendAttribute(ar);
                    tr.AddNewlyCreatedDBObject(ar, true);
                    if (ar.HorizontalMode != TextHorizontalMode.TextLeft || ar.VerticalMode != TextVerticalMode.TextBase)
                    {
                        try { ar.AdjustAlignment(db); } catch { }
                    }
                }
            }
            return br;
        }

        /// <summary>Tên thật của block (kể cả block động).</summary>
        public static string EffectiveName(Transaction tr, BlockReference br)
        {
            var id = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
            return ((BlockTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name;
        }

        /// <summary>Số block một tham chiếu đại diện: MINSERT = hàng × cột, còn lại 1.</summary>
        public static int SoLuong(BlockReference br)
        {
            var mi = br as MInsertBlock;
            return mi == null ? 1 : Math.Max(1, (int)mi.Rows) * Math.Max(1, (int)mi.Columns);
        }

        /// <summary>Đọc thuộc tính của block reference: TAG -> giá trị.</summary>
        public static Dictionary<string, string> ReadAttributes(Transaction tr, BlockReference br)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId id in br.AttributeCollection)
            {
                var ar = tr.GetObject(id, OpenMode.ForRead) as AttributeReference;
                if (ar != null) d[ar.Tag] = ar.TextString;
            }
            return d;
        }
    }
}
