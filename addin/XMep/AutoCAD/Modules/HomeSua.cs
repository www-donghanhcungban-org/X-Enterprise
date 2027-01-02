using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;
using WorldDraw = Autodesk.AutoCAD.GraphicsInterface.WorldDraw;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Panel X-MEP - nhóm SỬA NHANH: chép nội dung chữ, đổi block, chép/dời kèm xoay, dời theo trung điểm,
    /// nối Line/Arc/Polyline thành Polyline + đổi layer.
    /// </summary>
    public static class HomeSua
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        static Editor Ed => Cad.Ed;

        /// <summary>Số lần bấm trượt liên tiếp tối đa trước khi coi như huỷ (tránh lặp vô tận khi chạy script).</summary>
        const int MaxMiss = 30;

        // ================================================================== 710 CHÉP NỘI DUNG CHỮ

        [CommandMethod("XE_CHEPCHU", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 710, "Sua", "Chép nội dung chữ",
            Help = "Bấm chữ NGUỒN (Text, MText hoặc thuộc tính block), rồi bấm lần lượt từng chữ ĐÍCH (Text, MText, thuộc tính) để gán cùng nội dung; "
                 + "gõ C (Chon) để quét chọn nhiều chữ một lần, Enter = xong. MText → MText giữ nguyên định dạng, khác loại thì chép chữ thuần. "
                 + "Khi quét chọn, block nhận vào thuộc tính cùng TAG với thuộc tính nguồn (nguồn không phải thuộc tính: block chỉ có đúng 1 thuộc tính hiện); "
                 + "chữ trên layer khoá và chữ nằm trong định nghĩa block được bỏ qua.")]
        public static void ChepChu() => Cad.Run("XE_CHEPCHU", () =>
        {
            var src = PickSourceText();
            if (src == null) { Cad.Msg("Chưa chọn chữ nguồn."); return; }
            Cad.Msg("Nội dung nguồn: \"" + Brief(src.Plain) + "\"" + (src.IsMText ? " (MText)" : "") + (src.Tag != null ? " - thuộc tính " + src.Tag : ""));

            var st = new CopyStat();
            HighlightSafe(src.HighlightId, true);
            try
            {
                int miss = 0;
                while (true)
                {
                    var o = new PromptNestedEntityOptions("\nBấm chữ ĐÍCH (Enter = xong)") { AllowNone = true, AppendKeywordsToMessage = true };
                    o.Keywords.Add("Chon");
                    var r = Ed.GetNestedEntity(o);
                    if (r.Status == PromptStatus.None) break;
                    if (r.Status == PromptStatus.Cancel) throw new CancelException();
                    if (r.Status == PromptStatus.Keyword)
                    {
                        var ids = Ask.Select("Chọn các chữ đích (Text, MText, block có thuộc tính)", Ask.TypeFilter("TEXT,MTEXT,INSERT"));
                        if (ids.Length == 0) { Cad.Msg("Không chọn đối tượng nào."); continue; }
                        int before = st.Changed;
                        Cad.Tx((tr, db, space) => ApplyMany(tr, db, ids, src, st));
                        Cad.Msg("Đã gán " + (st.Changed - before) + " chữ trong " + ids.Length + " đối tượng đã chọn.");
                        continue;
                    }
                    if (r.Status != PromptStatus.OK)
                    {
                        if (++miss > MaxMiss) throw new CancelException();
                        Cad.Msg("Không trúng chữ nào - bấm lại.");
                        continue;
                    }
                    miss = 0;
                    var picked = r.ObjectId;
                    var containers = r.GetContainers() ?? new ObjectId[0];
                    string why = Cad.Tx((tr, db, space) => ApplyPicked(tr, db, picked, containers, src, st));
                    if (why != null) Cad.Msg(why);
                }
            }
            finally
            {
                HighlightSafe(src.HighlightId, false);
            }
            Cad.Msg(st.Summary());
        });

        /// <summary>Chữ nguồn đã đọc.</summary>
        sealed class SrcText
        {
            public ObjectId Id, HighlightId;
            /// <summary>Nguồn có định dạng MText (MText hoặc thuộc tính nhiều dòng).</summary>
            public bool IsMText;
            /// <summary>MText: Contents (giữ mã định dạng); Text/thuộc tính 1 dòng: TextString (giữ mã %%c...).</summary>
            public string Contents;
            /// <summary>Chữ thuần 1 dòng (gán cho Text / thuộc tính 1 dòng khi nguồn là MText).</summary>
            public string Plain;
            /// <summary>TAG nếu nguồn là thuộc tính.</summary>
            public string Tag;
        }

        sealed class CopyStat
        {
            public int Changed, Same, Locked, Failed, NoAtt;

            public void Count(int k)
            {
                if (k == 1) Changed++;
                else if (k == 0) Same++;
                else if (k == -1) Locked++;
                else Failed++;
            }

            public string Summary()
            {
                var s = "Đã đổi " + Changed + " chữ.";
                if (Same > 0) s += " Đã giống nguồn sẵn: " + Same + ".";
                if (Locked > 0) s += " Bỏ qua trên layer khoá: " + Locked + ".";
                if (NoAtt > 0) s += " Block không có thuộc tính phù hợp: " + NoAtt + ".";
                if (Failed > 0) s += " Không gán được: " + Failed + ".";
                return s;
            }
        }

        static SrcText PickSourceText()
        {
            int miss = 0;
            while (true)
            {
                var o = new PromptNestedEntityOptions("\nBấm chữ NGUỒN (Text / MText / thuộc tính block)") { AllowNone = true };
                var r = Ed.GetNestedEntity(o);
                if (r.Status == PromptStatus.None) return null;
                if (r.Status == PromptStatus.Cancel) throw new CancelException();
                if (r.Status != PromptStatus.OK)
                {
                    if (++miss > MaxMiss) throw new CancelException();
                    Cad.Msg("Không trúng chữ nào - bấm lại.");
                    continue;
                }
                SrcText s;
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    s = ReadSource(tr, r.ObjectId);
                    tr.Commit();
                }
                if (s == null) { Cad.Msg("Đối tượng này không phải chữ (Text / MText / thuộc tính) - bấm lại."); continue; }
                if (string.IsNullOrWhiteSpace(s.Plain)) { Cad.Msg("Chữ nguồn rỗng - bấm chữ khác."); continue; }
                return s;
            }
        }

        static SrcText ReadSource(Transaction tr, ObjectId id)
        {
            var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
            if (e == null) return null;
            var s = new SrcText { Id = id };
            if (e is MText m)
            {
                s.IsMText = true;
                s.Contents = m.Contents;
                s.Plain = OneLine(m.Text);
            }
            else if (e is AttributeReference ar)
            {
                s.Tag = ar.Tag;
                s.Contents = s.Plain = ar.TextString;
                if (ar.IsMTextAttribute)
                {
                    try
                    {
                        using (var mt = ar.MTextAttribute)
                        {
                            s.IsMText = true;
                            s.Contents = mt.Contents;
                            s.Plain = OneLine(mt.Text);
                        }
                    }
                    catch { s.IsMText = false; s.Contents = s.Plain = ar.TextString; }
                }
            }
            else if (e is AttributeDefinition ad)
            {
                // thuộc tính hằng (constant) nằm trong định nghĩa block: chữ hiện là giá trị TextString
                s.Tag = ad.Tag;
                s.Contents = s.Plain = ad.TextString;
                if (ad.IsMTextAttributeDefinition)
                {
                    try
                    {
                        using (var mt = ad.MTextAttributeDefinition)
                        {
                            s.IsMText = true;
                            s.Contents = mt.Contents;
                            s.Plain = OneLine(mt.Text);
                        }
                    }
                    catch { s.IsMText = false; s.Contents = s.Plain = ad.TextString; }
                }
            }
            else if (e is DBText t)
            {
                s.Contents = s.Plain = t.TextString;
            }
            else return null;
            s.HighlightId = e is AttributeReference || IsTopLevel(tr, e) ? id : ObjectId.Null;
            return s;
        }

        /// <summary>Gán cho 1 chữ bấm trúng. Trả về câu báo (null = đã đổi).</summary>
        static string ApplyPicked(Transaction tr, Database db, ObjectId id, ObjectId[] containers, SrcText src, CopyStat st)
        {
            var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
            if (e == null) return "Không đọc được đối tượng.";
            if (id == src.Id) return "Đây là chữ nguồn - bấm chữ khác.";
            if (!(e is DBText) && !(e is MText)) return "Đối tượng này không phải chữ (Text / MText / thuộc tính) - bấm lại.";
            if (e is AttributeDefinition) return "Đây là định nghĩa thuộc tính (ATTDEF) / chữ trong block - không sửa (sẽ đổi mọi block cùng tên).";
            if (e is AttributeReference)
            {
                var owner = tr.GetObject(e.OwnerId, OpenMode.ForRead) as BlockReference;
                if (owner == null || !IsTopLevel(tr, owner)) return "Thuộc tính của block lồng trong block khác - không sửa được ở đây.";
            }
            else if (!IsTopLevel(tr, e))
            {
                foreach (var c in containers)
                    if (!c.IsNull && tr.GetObject(c, OpenMode.ForRead) is Dimension) return "Chữ của đường kích thước (Dimension) - không sửa được ở đây.";
                return "Chữ nằm trong định nghĩa block - không sửa (sẽ đổi mọi block cùng tên).";
            }

            int k = WriteText(tr, db, e, src, LockedLayers(tr, db));
            st.Count(k);
            if (k == 1) return null;
            if (k == 0) return "Chữ này đã giống nội dung nguồn.";
            if (k == -1) return "Chữ nằm trên layer khoá - bỏ qua.";
            return "Không gán được nội dung cho đối tượng này.";
        }

        /// <summary>Gán cho các đối tượng quét chọn (Text, MText, block có thuộc tính).</summary>
        static void ApplyMany(Transaction tr, Database db, ObjectId[] ids, SrcText src, CopyStat st)
        {
            var locked = LockedLayers(tr, db);
            foreach (var id in ids)
            {
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e == null) continue;
                if (e is BlockReference br)
                {
                    if (br is Table) continue;
                    var atts = new List<AttributeReference>();
                    foreach (ObjectId aid in br.AttributeCollection)
                    {
                        var a = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                        if (a != null) atts.Add(a);
                    }
                    List<AttributeReference> targets;
                    if (src.Tag != null) targets = atts.Where(a => string.Equals(a.Tag, src.Tag, StringComparison.OrdinalIgnoreCase)).ToList();
                    else
                    {
                        var visible = atts.Where(a => !a.Invisible).ToList();
                        targets = visible.Count == 1 ? visible : new List<AttributeReference>();
                    }
                    if (targets.Count == 0) { st.NoAtt++; continue; }
                    foreach (var a in targets)
                    {
                        if (a.ObjectId == src.Id) { st.Same++; continue; }
                        st.Count(WriteText(tr, db, a, src, locked));
                    }
                    continue;
                }
                if (id == src.Id) { st.Same++; continue; }
                st.Count(WriteText(tr, db, e, src, locked));
            }
        }

        /// <summary>Ghi nội dung nguồn vào chữ đích. 1 = đã đổi, 0 = đã giống, -1 = layer khoá, -2 = không phải chữ / lỗi.</summary>
        static int WriteText(Transaction tr, Database db, Entity e, SrcText s, HashSet<string> locked)
        {
            if (e is MText m)
            {
                if (locked.Contains(m.Layer)) return -1;
                string c = s.IsMText ? s.Contents : DbToMText(s.Contents);
                if (m.Contents == c) return 0;
                if (!m.IsWriteEnabled) m.UpgradeOpen();
                m.Contents = c;
                return 1;
            }
            if (e is AttributeReference ar)
            {
                var br = tr.GetObject(ar.OwnerId, OpenMode.ForRead) as BlockReference;
                if (locked.Contains(ar.Layer) || (br != null && locked.Contains(br.Layer))) return -1;
                if (ar.IsMTextAttribute)
                {
                    string c = s.IsMText ? s.Contents : DbToMText(s.Contents);
                    try
                    {
                        using (var mt = ar.MTextAttribute)
                        {
                            if (mt.Contents == c) return 0;
                            if (!ar.IsWriteEnabled) ar.UpgradeOpen();
                            mt.Contents = c;
                            ar.MTextAttribute = mt;
                        }
                        ar.UpdateMTextAttribute();
                        return 1;
                    }
                    catch (System.Exception ex)
                    {
                        Log.Error("XE_CHEPCHU MTextAttribute", ex); // thử ghi kiểu chữ thuần bên dưới
                    }
                }
                string v = s.IsMText ? s.Plain : s.Contents;
                if (ar.TextString == v) return 0;
                if (!ar.IsWriteEnabled) ar.UpgradeOpen();
                ar.TextString = v;
                Realign(ar, db);
                return 1;
            }
            if (e is DBText t && !(e is AttributeDefinition))
            {
                if (locked.Contains(t.Layer)) return -1;
                string v = s.IsMText ? s.Plain : s.Contents;
                if (t.TextString == v) return 0;
                if (!t.IsWriteEnabled) t.UpgradeOpen();
                t.TextString = v;
                Realign(t, db);
                return 1;
            }
            return -2;
        }

        static void Realign(DBText t, Database db)
        {
            if (t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase) return;
            try { t.AdjustAlignment(db); } catch { }
        }

        static readonly Regex PctRx = new Regex("%%(\\d{3}|[cCdDpPuUoOkK%])");

        /// <summary>Chữ của Text (có mã %%c %%d %%p...) -> nội dung MText: đổi mã thành ký tự, bỏ mã gạch chân/trên, thoát \ { }.</summary>
        static string DbToMText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string plain = s.IndexOf("%%", StringComparison.Ordinal) < 0 ? s : PctRx.Replace(s, mm =>
            {
                string g = mm.Groups[1].Value;
                switch (char.ToLowerInvariant(g[0]))
                {
                    case 'c': return "Ø";
                    case 'd': return "°";
                    case 'p': return "±";
                    case '%': return "%";
                    case 'u':
                    case 'o':
                    case 'k': return "";
                }
                int code;
                return int.TryParse(g, NumberStyles.Integer, IC, out code) && code > 0 && code < 65536 ? ((char)code).ToString() : mm.Value;
            });
            return plain.Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}");
        }

        static string OneLine(string s)
        {
            if (s == null) return "";
            var parts = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            return string.Join(" ", parts.Select(x => x.Trim()).Where(x => x.Length > 0));
        }

        static string Brief(string s)
        {
            s = OneLine(s);
            return s.Length > 60 ? s.Substring(0, 57) + "..." : s;
        }

        static void HighlightSafe(ObjectId id, bool on)
        {
            if (id.IsNull) return;
            try
            {
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e != null)
                    {
                        if (on) e.Highlight();
                        else e.Unhighlight();
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        // ================================================================== 720 ĐỔI BLOCK

        [CommandMethod("XE_DOIBLOCK", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 720, "Sua", "Đổi block",
            Help = "Chọn các block cần đổi, rồi bấm 1 block MẪU (hoặc gõ T = nhập tên block có trong bản vẽ). "
                 + "Mỗi block được thay bằng block mẫu cùng điểm chèn, góc xoay, tỷ lệ, layer, màu; thuộc tính trùng TAG giữ nguyên giá trị, "
                 + "block động chép các thuộc tính động trùng tên (nếu giá trị hợp lệ). MINSERT giữ hàng × cột; xref và block trên layer khoá được bỏ qua.")]
        public static void DoiBlock() => Cad.Run("XE_DOIBLOCK", () =>
        {
            var ids = Ask.Select("Chọn các block cần đổi", Ask.TypeFilter("INSERT"));
            if (ids.Length == 0) { Cad.Msg("Không chọn block nào."); return; }
            var tpl = PickTemplate();
            if (tpl == null) { Cad.Msg("Chưa chọn block mẫu - không đổi gì."); return; }
            Settings.Set(KeyBlockName, tpl.Name);

            int changed = 0, same = 0, locked = 0, xref = 0, attCopied = 0, dynCopied = 0;
            Cad.Tx((tr, db, space) =>
            {
                var lk = LockedLayers(tr, db);
                var newBtr = (BlockTableRecord)tr.GetObject(tpl.BtrId, OpenMode.ForRead);
                foreach (var id in ids)
                {
                    var old = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (old == null || old is Table || old.IsErased) continue;
                    var oldBtr = (BlockTableRecord)tr.GetObject(old.BlockTableRecord, OpenMode.ForRead);
                    if (oldBtr.IsFromExternalReference || oldBtr.IsFromOverlayReference) { xref++; continue; }
                    var effId = old.IsDynamicBlock ? old.DynamicBlockTableRecord : old.BlockTableRecord;
                    if (effId == tpl.BtrId || id == tpl.RefId) { same++; continue; }
                    if (lk.Contains(old.Layer)) { locked++; continue; }

                    var owner = (BlockTableRecord)tr.GetObject(old.OwnerId, OpenMode.ForWrite);
                    BlockReference nb;
                    var mi = old as MInsertBlock;
                    if (mi != null) nb = new MInsertBlock(old.Position, tpl.BtrId, mi.Columns, mi.Rows, mi.ColumnSpacing, mi.RowSpacing);
                    else nb = new BlockReference(old.Position, tpl.BtrId);
                    nb.SetDatabaseDefaults(db);
                    nb.Normal = old.Normal;
                    nb.Position = old.Position;
                    nb.Rotation = old.Rotation;
                    try { nb.ScaleFactors = old.ScaleFactors; }
                    catch { nb.ScaleFactors = new Scale3d(old.ScaleFactors.X); } // block chỉ cho tỷ lệ đều
                    nb.Layer = old.Layer;
                    nb.Color = old.Color;
                    nb.Linetype = old.Linetype;
                    nb.LinetypeScale = old.LinetypeScale;
                    nb.LineWeight = old.LineWeight;
                    try { nb.Transparency = old.Transparency; } catch { }
                    owner.AppendEntity(nb);
                    tr.AddNewlyCreatedDBObject(nb, true);

                    attCopied += AddAttributes(tr, db, nb, newBtr, ReadAttValues(tr, old));
                    if (nb.IsDynamicBlock)
                    {
                        int n = ApplyDyn(nb, tpl.Dyn);
                        if (old.IsDynamicBlock) n += ApplyDyn(nb, ReadDyn(old));
                        if (n > 0) dynCopied++;
                    }
#if DEBUG
                    DebugDyn("cũ " + old.Handle, old);
                    DebugDyn("mới " + nb.Handle, nb);
#endif
                    old.UpgradeOpen();
                    old.Erase();
                    changed++;
                }
            });
            if (changed == 0) Cad.Msg("Không có block nào được đổi.");
            else
                Cad.Msg("Đã đổi " + changed + " block thành \"" + tpl.Name + "\"."
                        + (attCopied > 0 ? " Giữ " + attCopied + " giá trị thuộc tính trùng TAG." : "")
                        + (dynCopied > 0 ? " Chép thuộc tính động cho " + dynCopied + " block." : ""));
            if (same > 0) Cad.Msg("Bỏ qua " + same + " block đã là block mẫu.");
            if (locked > 0) Cad.Msg("Bỏ qua " + locked + " block trên layer khoá.");
            if (xref > 0) Cad.Msg("Bỏ qua " + xref + " xref.");
        });

        const string KeyBlockName = "nho.home.doiblock.ten";

        sealed class Tpl
        {
            public ObjectId BtrId, RefId;
            public string Name;
            public Dictionary<string, object> Dyn;
        }

        static Tpl PickTemplate()
        {
            int miss = 0;
            while (true)
            {
                var o = new PromptEntityOptions("\nBấm 1 block MẪU (block mới) hoặc") { AppendKeywordsToMessage = true, AllowNone = true };
                o.SetRejectMessage("\nChỉ chọn block.");
                o.AddAllowedClass(typeof(BlockReference), false);
                o.Keywords.Add("Ten");
                var r = Ed.GetEntity(o);
                if (r.Status == PromptStatus.Cancel) throw new CancelException();
                if (r.Status == PromptStatus.None) return null;
                if (r.Status == PromptStatus.Keyword)
                {
                    var name = Ask.Text("Tên block mẫu", Settings.Get(KeyBlockName, "")).Trim();
                    if (name.Length == 0) { Cad.Msg("Chưa nhập tên block."); continue; }
                    using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                    {
                        var bt = (BlockTable)tr.GetObject(Cad.Db.BlockTableId, OpenMode.ForRead);
                        bool has;
                        try { has = bt.Has(name); } catch { has = false; }
                        if (!has) { tr.Commit(); Cad.Msg("Bản vẽ không có block \"" + name + "\"."); continue; }
                        var btr = (BlockTableRecord)tr.GetObject(bt[name], OpenMode.ForRead);
                        var why = BadTemplate(btr);
                        tr.Commit();
                        if (why != null) { Cad.Msg(why); continue; }
                        return new Tpl { BtrId = btr.ObjectId, RefId = ObjectId.Null, Name = btr.Name };
                    }
                }
                if (r.Status != PromptStatus.OK)
                {
                    if (++miss > MaxMiss) throw new CancelException();
                    Cad.Msg("Không trúng block nào - bấm lại.");
                    continue;
                }
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var br = tr.GetObject(r.ObjectId, OpenMode.ForRead) as BlockReference;
                    if (br == null || br is Table) { tr.Commit(); Cad.Msg("Đây không phải block - bấm lại."); continue; }
                    var effId = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
                    var btr = (BlockTableRecord)tr.GetObject(effId, OpenMode.ForRead);
                    var why = BadTemplate(btr);
                    var res = new Tpl { BtrId = effId, RefId = r.ObjectId, Name = btr.Name, Dyn = ReadDyn(br) };
                    tr.Commit();
                    if (why != null) { Cad.Msg(why); continue; }
                    return res;
                }
            }
        }

        static string BadTemplate(BlockTableRecord btr)
        {
            if (btr.IsLayout) return "\"" + btr.Name + "\" là không gian vẽ, không phải block.";
            if (btr.IsFromExternalReference || btr.IsFromOverlayReference) return "Block mẫu là xref - không dùng được.";
            if (btr.IsDependent) return "Block mẫu thuộc xref (" + btr.Name + ") - không dùng được.";
            if (btr.IsAnonymous) return "Block mẫu là block vô danh (mảng ARRAY, nhóm...) - không dùng được.";
            return null;
        }

        sealed class AttVal
        {
            public string Text, Contents;
            public bool IsMText;
        }

        static Dictionary<string, AttVal> ReadAttValues(Transaction tr, BlockReference br)
        {
            var d = new Dictionary<string, AttVal>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId id in br.AttributeCollection)
            {
                var ar = tr.GetObject(id, OpenMode.ForRead) as AttributeReference;
                if (ar == null || d.ContainsKey(ar.Tag)) continue;
                var v = new AttVal { Text = ar.TextString };
                if (ar.IsMTextAttribute)
                {
                    try
                    {
                        using (var m = ar.MTextAttribute)
                        {
                            v.IsMText = true;
                            v.Contents = m.Contents;
                            v.Text = OneLine(m.Text);
                        }
                    }
                    catch { v.IsMText = false; }
                }
                d[ar.Tag] = v;
            }
            return d;
        }

        /// <summary>Tạo thuộc tính cho block mới theo định nghĩa; TAG trùng với block cũ thì lấy giá trị cũ. Trả về số giá trị đã giữ.</summary>
        static int AddAttributes(Transaction tr, Database db, BlockReference nb, BlockTableRecord btr, Dictionary<string, AttVal> old)
        {
            if (!btr.HasAttributeDefinitions) return 0;
            int kept = 0;
            foreach (ObjectId id in btr)
            {
                var ad = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                if (ad == null || ad.Constant) continue;
                var ar = new AttributeReference();
                ar.SetAttributeFromBlock(ad, nb.BlockTransform);
                AttVal v;
                bool has = old.TryGetValue(ad.Tag, out v);
                bool mtext = has && v.IsMText && ad.IsMTextAttributeDefinition;
                if (has && !mtext) ar.TextString = v.Text ?? "";
                nb.AttributeCollection.AppendAttribute(ar);
                tr.AddNewlyCreatedDBObject(ar, true);
                if (mtext)
                {
                    try
                    {
                        using (var m = ar.MTextAttribute)
                        {
                            m.Contents = v.Contents;
                            ar.MTextAttribute = m;
                        }
                        ar.UpdateMTextAttribute();
                    }
                    catch { ar.TextString = v.Text ?? ""; }
                }
                if (ar.HorizontalMode != TextHorizontalMode.TextLeft || ar.VerticalMode != TextVerticalMode.TextBase)
                {
                    try { ar.AdjustAlignment(db); } catch { }
                }
                if (has) kept++;
            }
            return kept;
        }

        /// <summary>Thuộc tính động có thể đặt được (bỏ qua chỉ đọc và Origin).</summary>
        static Dictionary<string, object> ReadDyn(BlockReference br)
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal);
            if (!br.IsDynamicBlock) return d;
            try
            {
                foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                {
                    if (p.ReadOnly || p.PropertyName == "Origin" || d.ContainsKey(p.PropertyName)) continue;
                    d[p.PropertyName] = p.Value;
                }
            }
            catch { }
            return d;
        }

        /// <summary>Đặt thuộc tính động trùng tên; giá trị không hợp lệ thì bỏ qua. Trả về số thuộc tính đã đặt.</summary>
        static int ApplyDyn(BlockReference br, Dictionary<string, object> vals)
        {
            if (vals == null || vals.Count == 0 || !br.IsDynamicBlock) return 0;
            var names = new List<string>();
            try
            {
                foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                    if (!p.ReadOnly && vals.ContainsKey(p.PropertyName) && !names.Contains(p.PropertyName)) names.Add(p.PropertyName);
            }
            catch { return 0; }
            int n = 0;
            // đặt lần lượt theo tên, mỗi lần đọc lại bộ thuộc tính (đổi trạng thái hiển thị có thể làm bộ thuộc tính thay đổi)
            foreach (var name in names)
            {
                try
                {
                    foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                    {
                        if (p.PropertyName != name || p.ReadOnly) continue;
                        object v = vals[name];
                        if (v == null || SameValue(p.Value, v)) break;
                        var allowed = p.GetAllowedValues();
                        if (allowed != null && allowed.Length > 0 && !allowed.Any(a => SameValue(a, v))) break;
                        object cur = p.Value;
                        p.Value = cur != null && cur.GetType() != v.GetType() && v is IConvertible ? Convert.ChangeType(v, cur.GetType(), IC) : v;
                        n++;
                        break;
                    }
                }
                catch { /* giá trị không hợp lệ cho block mới -> bỏ qua */ }
            }
            return n;
        }

#if DEBUG
        /// <summary>Chỉ bản Debug: in các thuộc tính động (để soát khi chạy thử accoreconsole).</summary>
        static void DebugDyn(string tag, BlockReference br)
        {
            if (!br.IsDynamicBlock) return;
            try
            {
                var parts = new List<string>();
                foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                    parts.Add(p.PropertyName + (p.ReadOnly ? "(ro)" : "") + "=" + Report.Fmt(p.Value));
                Cad.Msg("  [dyn " + tag + "] " + string.Join("; ", parts));
            }
            catch (System.Exception ex) { Cad.Msg("  [dyn " + tag + "] lỗi " + ex.Message); }
        }
#endif

        static bool SameValue(object a, object b)
        {
            if (a == null || b == null) return a == b;
            if (a.Equals(b)) return true;
            if (IsNumber(a) && IsNumber(b))
                return Math.Abs(Convert.ToDouble(a, IC) - Convert.ToDouble(b, IC)) < 1e-9;
            return false;
        }

        static bool IsNumber(object o) => o is double || o is float || o is int || o is short || o is long || o is decimal || o is byte;

        // ================================================================== 730 CHÉP + XOAY / 740 DỜI + XOAY / 750 DỜI THEO TRUNG ĐIỂM

        [CommandMethod("XE_CHEPXOAY", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 730, "Sua", "Chép + xoay",
            Help = "Chọn đối tượng, bấm điểm gốc, rồi lặp: bấm điểm đặt bản sao → bấm hoặc gõ góc xoay quanh điểm đặt (Enter = góc lần trước); "
                 + "có hình xem trước khi rê chuột. Enter ở câu hỏi điểm đặt = xong. Góc đo theo UCS hiện hành; đối tượng trên layer khoá được bỏ qua.")]
        public static void ChepXoay() => Cad.Run("XE_CHEPXOAY", () =>
        {
            var ids = SelectEditable("Chọn đối tượng cần chép");
            if (ids.Length == 0) return;
            var basePt = Ask.Point("Điểm gốc");
            const string key = "nho.home.chepxoay.goc";
            double defRad = Settings.GetDouble(key, 0) * Math.PI / 180;
            var preview = MakePreview(ids);
            int copies = 0;
            try
            {
                while (true)
                {
                    var pr = AskPlace("Điểm đặt bản sao (Enter = xong)", basePt, preview, null);
                    if (!pr.Point.HasValue) break;
                    var place = pr.Point.Value;
                    double ang = AskAngle("Góc xoay quanh điểm đặt", basePt, place, preview, defRad);
                    defRad = ang;
                    Settings.Set(key, Deg(ang));
                    int n = CopyTransformed(ids, Xform(basePt, place, ang, UcsZ));
                    copies++;
                    Cad.Msg("Bản sao " + copies + ": " + n + " đối tượng, xoay " + Report.Fmt(Deg(ang)) + "°.");
                }
            }
            finally
            {
                DisposeAll(preview);
            }
            Cad.Msg("Đã chép " + copies + " lần.");
        });

        [CommandMethod("XE_DOIXOAY", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 740, "Sua", "Dời + xoay",
            Help = "Chọn đối tượng, bấm điểm gốc, bấm điểm đến rồi bấm hoặc gõ góc xoay quanh điểm đến (Enter = góc lần trước); có hình xem trước khi rê chuột. "
                 + "Góc đo theo UCS hiện hành; đối tượng trên layer khoá được bỏ qua.")]
        public static void DoiXoay() => Cad.Run("XE_DOIXOAY", () =>
        {
            var ids = SelectEditable("Chọn đối tượng cần dời");
            if (ids.Length == 0) return;
            var basePt = Ask.Point("Điểm gốc");
            const string key = "nho.home.doixoay.goc";
            double defRad = Settings.GetDouble(key, 0) * Math.PI / 180;
            var preview = MakePreview(ids);
            Point3d place;
            double ang;
            try
            {
                var pr = AskPlace("Điểm đến (Enter = không dời)", basePt, preview, null);
                if (!pr.Point.HasValue) { Cad.Msg("Không dời."); return; }
                place = pr.Point.Value;
                ang = AskAngle("Góc xoay quanh điểm đến", basePt, place, preview, defRad);
            }
            finally
            {
                DisposeAll(preview);
            }
            Settings.Set(key, Deg(ang));
            int moved = MoveTransformed(ids, Xform(basePt, place, ang, UcsZ));
            Cad.Msg("Đã dời " + moved + " đối tượng, xoay " + Report.Fmt(Deg(ang)) + "°.");
        });

        [CommandMethod("XE_DOIGIUA", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 750, "Sua", "Dời theo trung điểm",
            Help = "Chọn đối tượng, bấm 2 điểm - điểm gốc là trung điểm của 2 điểm đó; rồi bấm điểm đến, hoặc gõ H (HaiDiem) để lấy trung điểm của 2 điểm đích "
                 + "(VD đưa thiết bị vào giữa 2 tường). Có hình xem trước; đối tượng trên layer khoá được bỏ qua.")]
        public static void DoiGiua() => Cad.Run("XE_DOIGIUA", () =>
        {
            var ids = SelectEditable("Chọn đối tượng cần dời");
            if (ids.Length == 0) return;
            var p1 = Ask.Point("Điểm thứ nhất (điểm gốc = trung điểm của 2 điểm)");
            var p2 = Ask.Point("Điểm thứ hai", p1);
            var basePt = Geo.Mid(p1, p2);
            var preview = MakePreview(ids);
            Point3d dest;
            try
            {
                var pr = AskPlace("Điểm đến (Enter = không dời)", basePt, preview, new[] { "HaiDiem" });
                if (pr.Keyword == "HaiDiem")
                {
                    var q1 = Ask.Point("Điểm thứ nhất của đích");
                    var q2 = Ask.Point("Điểm thứ hai của đích", q1);
                    dest = Geo.Mid(q1, q2);
                }
                else if (pr.Point.HasValue) dest = pr.Point.Value;
                else { Cad.Msg("Không dời."); return; }
            }
            finally
            {
                DisposeAll(preview);
            }
            int moved = MoveTransformed(ids, Matrix3d.Displacement(dest - basePt));
            Cad.Msg("Đã dời " + moved + " đối tượng theo trung điểm, khoảng dời " + Report.Fmt(Math.Round(dest.DistanceTo(basePt), 3)) + ".");
        });

        /// <summary>Số đối tượng tối đa vẽ trong hình xem trước (nhiều hơn thì chỉ xem trước 1 phần).</summary>
        const int PreviewMax = 3000;

        /// <summary>Jig không chạy được ở lần trước -> dùng câu hỏi điểm/góc thường.</summary>
        static bool _noJig;

        static Vector3d UcsZ => Ed.CurrentUserCoordinateSystem.CoordinateSystem3d.Zaxis;

        static double Deg(double rad)
        {
            double d = rad * 180 / Math.PI;
            d %= 360;
            if (d < 0) d += 360;
            if (d > 360 - 1e-9) d = 0;
            return Math.Round(d, 9);
        }

        /// <summary>Dời from -> to rồi xoay góc ang (radian) quanh 'to' theo trục 'axis'.</summary>
        static Matrix3d Xform(Point3d from, Point3d to, double ang, Vector3d axis)
        {
            var m = Matrix3d.Displacement(to - from);
            if (Math.Abs(ang) > 1e-12) m = Matrix3d.Rotation(ang, axis, to) * m;
            return m;
        }

        /// <summary>Chọn đối tượng, bỏ đối tượng trên layer khoá (báo số lượng).</summary>
        static ObjectId[] SelectEditable(string msg)
        {
            var ids = Ask.Select(msg);
            if (ids.Length == 0) { Cad.Msg("Không chọn đối tượng nào."); return ids; }
            var keep = new List<ObjectId>();
            int locked = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                var lk = LockedLayers(tr, Cad.Db);
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (lk.Contains(e.Layer)) { locked++; continue; }
                    keep.Add(id);
                }
                tr.Commit();
            }
            if (locked > 0) Cad.Msg("Bỏ qua " + locked + " đối tượng trên layer khoá.");
            if (keep.Count == 0) Cad.Msg("Không còn đối tượng nào sửa được.");
            return keep.ToArray();
        }

        static List<Entity> MakePreview(ObjectId[] ids)
        {
            var list = new List<Entity>();
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    if (list.Count >= PreviewMax) break;
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    try
                    {
                        var c = e.Clone() as Entity;
                        if (c != null) list.Add(c);
                    }
                    catch { }
                }
                tr.Commit();
            }
            return list;
        }

        static void DisposeAll(List<Entity> list)
        {
            if (list == null) return;
            foreach (var e in list)
            {
                try { e.Dispose(); } catch { }
            }
            list.Clear();
        }

        /// <summary>Chép các đối tượng (kể cả thuộc tính block, từ điển mở rộng) rồi biến đổi bản sao. Trả về số bản sao.</summary>
        static int CopyTransformed(ObjectId[] ids, Matrix3d m)
        {
            return Cad.Tx((tr, db, space) =>
            {
                var byOwner = new Dictionary<ObjectId, ObjectIdCollection>();
                foreach (var id in ids)
                {
                    if (id.IsErased) continue;
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    ObjectIdCollection col;
                    if (!byOwner.TryGetValue(e.OwnerId, out col)) byOwner[e.OwnerId] = col = new ObjectIdCollection();
                    col.Add(id);
                }
                int n = 0;
                foreach (var kv in byOwner)
                {
                    using (var map = new IdMapping())
                    {
                        db.DeepCloneObjects(kv.Value, kv.Key, map, false);
                        foreach (IdPair p in map)
                        {
                            if (!p.IsPrimary || !p.IsCloned) continue;
                            var e = tr.GetObject(p.Value, OpenMode.ForWrite) as Entity;
                            if (e == null) continue;
                            e.TransformBy(m);
                            n++;
                        }
                    }
                }
                return n;
            });
        }

        static int MoveTransformed(ObjectId[] ids, Matrix3d m)
        {
            int failed = 0;
            int n = Cad.Tx((tr, db, space) =>
            {
                int k = 0;
                foreach (var id in ids)
                {
                    if (id.IsErased) continue;
                    var e = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                    if (e == null) continue;
                    try
                    {
                        e.TransformBy(m);
                        k++;
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { failed++; }
                }
                return k;
            });
            if (failed > 0) Cad.Msg("Không dời được " + failed + " đối tượng.");
            return n;
        }

        /// <summary>Kết quả hỏi điểm: Point = điểm WCS; cả hai null = Enter.</summary>
        sealed class PlaceRes
        {
            public Point3d? Point;
            public string Keyword;
        }

        /// <summary>Hỏi điểm đặt có xem trước (jig); jig hỏng thì hỏi điểm thường có dây chun.</summary>
        static PlaceRes AskPlace(string msg, Point3d baseWcs, List<Entity> preview, string[] kws)
        {
            if (!_noJig && preview != null && preview.Count > 0)
            {
                try { return DragPlace(msg, baseWcs, preview, kws); }
                catch (CancelException) { throw; }
                catch (System.Exception ex) { JigFailed(ex); }
            }
            var o = new PromptPointOptions("\n" + msg) { AllowNone = true, UseBasePoint = true, BasePoint = Ask.ToUcs(baseWcs), UseDashedLine = true };
            if (kws != null && kws.Length > 0)
            {
                foreach (var k in kws) o.Keywords.Add(k);
                o.AppendKeywordsToMessage = true;
            }
            var r = Ed.GetPoint(o);
            if (r.Status == PromptStatus.None) return new PlaceRes();
            if (r.Status == PromptStatus.Keyword) return new PlaceRes { Keyword = r.StringResult };
            if (r.Status != PromptStatus.OK) throw new CancelException();
            return new PlaceRes { Point = Ask.ToWcs(r.Value) };
        }

        /// <summary>Hỏi góc xoay (radian) quanh điểm đặt có xem trước; Enter = defRad.</summary>
        static double AskAngle(string msg, Point3d baseWcs, Point3d placeWcs, List<Entity> preview, double defRad)
        {
            if (!_noJig && preview != null && preview.Count > 0)
            {
                try { return DragAngle(msg, baseWcs, placeWcs, preview, defRad); }
                catch (CancelException) { throw; }
                catch (System.Exception ex) { JigFailed(ex); }
            }
            var o = new PromptAngleOptions("\n" + msg)
            {
                AllowNone = true,
                AllowZero = true,
                UseBasePoint = true,
                BasePoint = Ask.ToUcs(placeWcs),
                UseDashedLine = true,
                DefaultValue = defRad,
                UseDefaultValue = true,
            };
            var r = Ed.GetAngle(o);
            if (r.Status == PromptStatus.None) return defRad;
            if (r.Status != PromptStatus.OK) throw new CancelException();
            return r.Value;
        }

        static void JigFailed(System.Exception ex)
        {
            _noJig = true;
            Log.Error("HomeSua jig", ex);
            Cad.Msg("(Không xem trước được - chuyển sang hỏi điểm/góc thường.)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static PlaceRes DragPlace(string msg, Point3d baseWcs, List<Entity> preview, string[] kws)
        {
            var jig = new MoveRotateJig(preview, baseWcs) { Message = msg, Keywords = kws };
            var r = Ed.Drag(jig);
            if (r.Status == PromptStatus.None) return new PlaceRes();
            if (r.Status == PromptStatus.Keyword) return new PlaceRes { Keyword = r.StringResult };
            if (r.Status != PromptStatus.OK) throw new CancelException();
            return new PlaceRes { Point = jig.Place };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static double DragAngle(string msg, Point3d baseWcs, Point3d placeWcs, List<Entity> preview, double defRad)
        {
            var jig = new MoveRotateJig(preview, baseWcs)
            {
                Message = msg, // AutoCAD tự thêm <mặc định> theo DefaultValue
                Place = placeWcs,
                AnglePhase = true,
                Angle = defRad,
                DefAngle = defRad,
            };
            var r = Ed.Drag(jig);
            if (r.Status == PromptStatus.None) return defRad;
            if (r.Status != PromptStatus.OK) throw new CancelException();
            return jig.Angle;
        }

        /// <summary>
        /// Xem trước khi dời/chép + xoay: vẽ bản tạm (không thuộc bản vẽ) của các đối tượng đã chọn theo vị trí chuột.
        /// Pha 1 (AnglePhase = false): lấy điểm đặt; pha 2: lấy góc xoay quanh điểm đặt (trục Z của UCS).
        /// </summary>
        sealed class MoveRotateJig : DrawJig
        {
            readonly List<Entity> _ents;
            readonly Point3d _base;
            readonly Vector3d _axis;
            public Point3d Place;
            public double Angle, DefAngle;
            public bool AnglePhase;
            public string Message;
            public string[] Keywords;

            public MoveRotateJig(List<Entity> ents, Point3d baseWcs)
            {
                _ents = ents;
                _base = baseWcs;
                Place = baseWcs;
                _axis = UcsZ;
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                if (!AnglePhase)
                {
                    var o = new JigPromptPointOptions("\n" + Message)
                    {
                        UseBasePoint = true,
                        BasePoint = _base,
                        Cursor = CursorType.RubberBand,
                        UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted | UserInputControls.GovernedByOrthoMode,
                    };
                    if (Keywords != null && Keywords.Length > 0)
                    {
                        foreach (var k in Keywords) o.Keywords.Add(k);
                        o.AppendKeywordsToMessage = true;
                    }
                    var r = prompts.AcquirePoint(o);
                    if (r.Status == PromptStatus.Cancel || r.Status == PromptStatus.Error) return SamplerStatus.Cancel;
                    if (r.Status != PromptStatus.OK) return SamplerStatus.OK;
                    if (r.Value.DistanceTo(Place) < 1e-10) return SamplerStatus.NoChange;
                    Place = r.Value;
                    return SamplerStatus.OK;
                }
                var a = new JigPromptAngleOptions("\n" + Message)
                {
                    UseBasePoint = true,
                    BasePoint = Place,
                    Cursor = CursorType.RubberBand,
                    DefaultValue = DefAngle,
                    UserInputControls = UserInputControls.NullResponseAccepted | UserInputControls.GovernedByOrthoMode,
                };
                var ra = prompts.AcquireAngle(a);
                if (ra.Status == PromptStatus.Cancel || ra.Status == PromptStatus.Error) return SamplerStatus.Cancel;
                if (ra.Status != PromptStatus.OK) return SamplerStatus.OK;
                if (Math.Abs(ra.Value - Angle) < 1e-12) return SamplerStatus.NoChange;
                Angle = ra.Value;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                var g = draw.Geometry;
                if (g == null) return true;
                g.PushModelTransform(Xform(_base, Place, AnglePhase ? Angle : 0, _axis));
                try
                {
                    foreach (var e in _ents) g.Draw(e);
                }
                finally
                {
                    g.PopModelTransform();
                }
                return true;
            }
        }

        // ================================================================== 760 LINE → PLINE + ĐỔI LAYER

        [CommandMethod("XE_NOIPLINE", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 760, "Sua", "Line → Pline + đổi layer",
            Help = "Chọn Line / Arc / Polyline; các đoạn có đầu mút trùng nhau (lệch ≤ dung sai mm, nhớ cho lần sau) được nối thành polyline - cung giữ độ cong, "
                 + "chiều theo đa số đoạn gốc, giữ cao độ; đoạn đứng lẻ (kể cả polyline kiểu cũ 2D/3D phẳng) cũng thành polyline, đối tượng gốc đã nối bị xoá. "
                 + "Layer đích: gõ tên (chưa có thì tạo), T = nhập tên có dấu cách, M (Mau) = bấm 1 đối tượng lấy layer, G (Giu) = giữ layer cũ (khi đó chỉ nối các đoạn cùng layer).")]
        public static void NoiPline() => Cad.Run("XE_NOIPLINE", () =>
        {
            var ids = Ask.Select("Chọn Line / Arc / Polyline cần nối", Ask.TypeFilter("LINE,ARC,LWPOLYLINE,POLYLINE"));
            if (ids.Length == 0) { Cad.Msg("Không chọn đường nào."); return; }
            // theo thứ tự vẽ (handle) - chuỗi bắt đầu từ đoạn vẽ trước, kết quả không phụ thuộc cách quét chọn
            ids = ids.OrderBy(id => id.Handle.Value).ToArray();
            double tolMm = Ask.Double("Dung sai nối đầu mút (mm)", 1, allowZero: true, remember: "home.noipline.dungsai");
            double tol = Math.Max(Settings.Mm(tolMm), 1e-6);
            bool create;
            string target = AskTargetLayer(out create);

            int created = 0, joined = 0, relayer = 0, locked = 0, notFlat = 0, degenerate = 0, curved = 0, other = 0, mixed = 0, mixedEnts = 0, slopes = 0;
            Cad.Tx((tr, db, space) =>
            {
                if (target != null && create) Draw.EnsureLayer(tr, db, target, 7);
                var lk = LockedLayers(tr, db);
                var pieces = new List<Piece>();
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (lk.Contains(e.Layer)) { locked++; continue; }
                    string why;
                    var pc = ReadPiece(tr, e, out why);
                    if (pc == null)
                    {
                        if (why == "flat") notFlat++;
                        else if (why == "curve") curved++;
                        else if (why == "other") other++;
                        else degenerate++;
                        continue;
                    }
                    pc.Id = id;
                    pc.Layer = e.Layer;
                    pc.Owner = e.OwnerId;
                    pieces.Add(pc);
                }

                // Giu layer: chỉ nối các đoạn cùng layer; có layer đích: nối tất cả
                var groups = target == null
                    ? pieces.GroupBy(p => p.Layer, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList()
                    : new List<List<Piece>> { pieces };
                foreach (var grp in groups)
                {
                    foreach (var ch in BuildChains(grp, tol))
                    {
                        if (ch.Pieces.Count == 1 && ch.Pieces[0].IsPline)
                        {
                            // polyline có sẵn đứng lẻ: giữ nguyên, chỉ đổi layer
                            if (target != null && !string.Equals(ch.Pieces[0].Layer, target, StringComparison.OrdinalIgnoreCase))
                            {
                                var e = (Entity)tr.GetObject(ch.Pieces[0].Id, OpenMode.ForWrite);
                                e.Layer = target;
                                relayer++;
                            }
                            continue;
                        }
                        // ống XE_CTN: dữ liệu hệ, DN phải còn trên polyline mới; lẫn hệ hoặc DN thì để nguyên cả chuỗi
                        var sources = ch.Pieces.Select(p => (Entity)tr.GetObject(p.Id, OpenMode.ForRead)).ToList();
                        var pipes = sources.Select(Ctn.DocThongTin).ToList();
                        ThongTinOng pipe;
                        if (GopOng.Xet(pipes, out pipe) == CachGop.KhacOng)
                        {
                            mixed++;
                            mixedEnts += ch.Pieces.Count;
                            continue;
                        }
                        var seed = (Entity)tr.GetObject(ch.Seed.Id, OpenMode.ForRead);
                        var pl = MakePolyline(ch);
                        pl.SetDatabaseDefaults(db);
                        pl.Layer = target ?? seed.Layer;
                        pl.Color = seed.Color;
                        pl.Linetype = seed.Linetype;
                        pl.LinetypeScale = seed.LinetypeScale;
                        pl.LineWeight = seed.LineWeight;
                        try { pl.Transparency = seed.Transparency; } catch { }
                        var sp = seed as Polyline;
                        if (sp != null) pl.Plinegen = sp.Plinegen;
                        var owner = (BlockTableRecord)tr.GetObject(ch.Seed.Owner, OpenMode.ForWrite);
                        owner.AppendEntity(pl);
                        tr.AddNewlyCreatedDBObject(pl, true);
                        if (pipe != null)
                        {
                            Ctn.GhiThongTin(tr, db, pl, pipe, sources);
                            if (pipes.Any(p => Math.Abs(p.Doc - pipe.Doc) > 1e-9)) slopes++;
                        }
                        foreach (var pc in ch.Pieces)
                        {
                            var e = tr.GetObject(pc.Id, OpenMode.ForWrite);
                            e.Erase();
                            joined++;
                        }
                        created++;
                    }
                }
            });
            Cad.Msg("Đã tạo " + created + " polyline từ " + joined + " đối tượng" + (target != null ? " trên layer " + target : " (giữ layer)") + ".");
            if (mixed > 0) Cad.Msg("Không nối " + mixed + " chuỗi (" + mixedEnts + " đối tượng) vì lẫn hệ, DN ống hoặc lẫn đường thường - chọn riêng từng hệ và DN rồi chạy lại.");
            if (slopes > 0) Cad.Msg(slopes + " polyline nối từ ống khác độ dốc nên chưa ghi độ dốc - kiểm và ghi lại.");
            if (relayer > 0) Cad.Msg("Đổi layer " + relayer + " polyline có sẵn (không nối với đoạn nào).");
            if (locked > 0) Cad.Msg("Bỏ qua " + locked + " đối tượng trên layer khoá.");
            if (notFlat > 0) Cad.Msg("Bỏ qua " + notFlat + " đối tượng không nằm trên mặt phẳng song song XY (line nghiêng theo Z, cung/polyline 3D).");
            if (degenerate > 0) Cad.Msg("Bỏ qua " + degenerate + " đối tượng dài bằng 0.");
            if (curved > 0) Cad.Msg("Bỏ qua " + curved + " polyline đã làm trơn (spline / fit) - dùng PEDIT Decurve trước nếu cần nối.");
            if (other > 0) Cad.Msg("Bỏ qua " + other + " lưới đa giác (polyface / mesh).");
        });

        const string KeyLayer = "nho.home.noipline.layer";
        const string KeyLayerName = "nho.home.noipline.tenlayer";

        /// <summary>Hỏi layer đích. null = giữ layer cũ. create = layer chưa có, cần tạo.</summary>
        static string AskTargetLayer(out bool create)
        {
            create = false;
            string def = Settings.Get(KeyLayer, "Giu");
            if (!IsLayerKw(def) && !LayerExists(def)) def = "Giu";
            while (true)
            {
                var o = new PromptKeywordOptions("\nLayer đích - gõ tên layer hoặc [Ten/Mau/Giu] <" + def + ">: ")
                {
                    AllowNone = true,
                    AllowArbitraryInput = true,
                    AppendKeywordsToMessage = false,
                };
                o.Keywords.Add("Ten");
                o.Keywords.Add("Mau");
                o.Keywords.Add("Giu");
                var r = Ed.GetKeywords(o);
                if (r.Status != PromptStatus.OK && r.Status != PromptStatus.None) throw new CancelException();
                string v = r.Status == PromptStatus.None || string.IsNullOrWhiteSpace(r.StringResult) ? def : r.StringResult.Trim();

                if (string.Equals(v, "Giu", StringComparison.OrdinalIgnoreCase))
                {
                    Settings.Set(KeyLayer, "Giu");
                    return null;
                }
                if (string.Equals(v, "Mau", StringComparison.OrdinalIgnoreCase))
                {
                    var lay = PickLayerOfEntity();
                    if (lay == null) continue; // Enter -> hỏi lại layer đích
                    Settings.Set(KeyLayer, "Mau");
                    Cad.Msg("Layer đích: " + lay);
                    return lay;
                }
                if (string.Equals(v, "Ten", StringComparison.OrdinalIgnoreCase))
                {
                    v = Ask.Text("Tên layer đích", Settings.Get(KeyLayerName, "")).Trim();
                    if (v.Length == 0) { Cad.Msg("Chưa nhập tên layer."); continue; }
                }
                try { SymbolUtilityServices.ValidateSymbolName(v, false); }
                catch { Cad.Msg("Tên layer không hợp lệ: \"" + v + "\"."); continue; }
                string real = LayerRealName(v);
                if (real == null)
                {
                    if (!Ask.YesNo("Layer \"" + v + "\" chưa có trong bản vẽ - tạo mới", true)) continue;
                    create = true;
                    real = v;
                }
                Settings.Set(KeyLayer, real);
                Settings.Set(KeyLayerName, real);
                return real;
            }
        }

        /// <summary>Bấm 1 đối tượng, trả về layer của nó. Enter -> null.</summary>
        static string PickLayerOfEntity()
        {
            int miss = 0;
            while (true)
            {
                var o = new PromptEntityOptions("\nBấm 1 đối tượng để lấy layer (Enter = quay lại)") { AllowNone = true };
                var r = Ed.GetEntity(o);
                if (r.Status == PromptStatus.Cancel) throw new CancelException();
                if (r.Status == PromptStatus.None) return null;
                if (r.Status != PromptStatus.OK)
                {
                    if (++miss > MaxMiss) throw new CancelException();
                    Cad.Msg("Không trúng đối tượng nào - bấm lại.");
                    continue;
                }
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var lay = ((Entity)tr.GetObject(r.ObjectId, OpenMode.ForRead)).Layer;
                    tr.Commit();
                    return lay;
                }
            }
        }

        static bool IsLayerKw(string s) => s == "Giu" || s == "Mau";

        static bool LayerExists(string name) => LayerRealName(name) != null;

        /// <summary>Tên layer đúng như trong bản vẽ (không phân biệt hoa thường); không có -> null.</summary>
        static string LayerRealName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var lt = (LayerTable)tr.GetObject(Cad.Db.LayerTableId, OpenMode.ForRead);
                    string res = null;
                    if (lt.Has(name)) res = ((LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForRead)).Name;
                    tr.Commit();
                    return res;
                }
            }
            catch { return null; }
        }

        /// <summary>1 đoạn của polyline sẽ tạo (WCS).</summary>
        sealed class Seg
        {
            public Point3d A, B;
            public double Bulge, W0, W1;

            public Seg Rev() => new Seg { A = B, B = A, Bulge = -Bulge, W0 = W1, W1 = W0 };
        }

        /// <summary>1 đối tượng gốc (Line/Arc/Polyline) đã đổi thành chuỗi đoạn.</summary>
        sealed class Piece
        {
            public ObjectId Id, Owner;
            public string Layer;
            public bool IsPline, Closed;
            public List<Seg> Segs = new List<Seg>();
            public Point3d S => Segs[0].A;
            public Point3d E => Segs[Segs.Count - 1].B;
        }

        sealed class Chain
        {
            public readonly List<Seg> Segs = new List<Seg>();
            public readonly List<Piece> Pieces = new List<Piece>();
            public Piece Seed;
            public bool Closed;
            public int Reversed;
        }

        /// <summary>
        /// Đọc Line/Arc/Polyline (kể cả polyline kiểu cũ 2D/3D phẳng) thành chuỗi đoạn WCS.
        /// why = "flat" (không song song XY) / "zero" (dài bằng 0) / "curve" (polyline spline/fit) / "other" (lưới).
        /// </summary>
        static Piece ReadPiece(Transaction tr, Entity e, out string why)
        {
            why = null;
            if (e is Line l)
            {
                if (Math.Abs(l.StartPoint.Z - l.EndPoint.Z) > 1e-6) { why = "flat"; return null; }
                if (l.StartPoint.DistanceTo(l.EndPoint) < 1e-9) { why = "zero"; return null; }
                var pc = new Piece();
                pc.Segs.Add(new Seg { A = l.StartPoint, B = l.EndPoint });
                return pc;
            }
            if (e is Arc a)
            {
                if (Math.Abs(Math.Abs(a.Normal.Z) - 1) > 1e-9) { why = "flat"; return null; }
                double sweep = a.EndAngle - a.StartAngle;
                while (sweep <= 0) sweep += Math.PI * 2;
                if (a.Radius < 1e-9 || a.StartPoint.DistanceTo(a.EndPoint) < 1e-9) { why = "zero"; return null; }
                var pc = new Piece();
                pc.Segs.Add(new Seg { A = a.StartPoint, B = a.EndPoint, Bulge = Math.Tan(sweep / 4) * (a.Normal.Z < 0 ? -1 : 1) });
                return pc;
            }
            if (e is Polyline p)
            {
                if (Math.Abs(Math.Abs(p.Normal.Z) - 1) > 1e-9) { why = "flat"; return null; }
                double sg = p.Normal.Z < 0 ? -1 : 1;
                int n = p.NumberOfVertices;
                int segs = p.Closed ? n : n - 1;
                var pc = new Piece { IsPline = true, Closed = p.Closed };
                for (int i = 0; i < segs; i++)
                {
                    var A = p.GetPoint3dAt(i);
                    var B = p.GetPoint3dAt((i + 1) % n);
                    if (A.DistanceTo(B) < 1e-9) continue; // đỉnh trùng
                    pc.Segs.Add(new Seg { A = A, B = B, Bulge = p.GetBulgeAt(i) * sg, W0 = p.GetStartWidthAt(i), W1 = p.GetEndWidthAt(i) });
                }
                if (pc.Segs.Count == 0) { why = "zero"; return null; }
                return pc;
            }
            if (e is Polyline2d p2)
            {
                if (p2.PolyType != Poly2dType.SimplePoly) { why = "curve"; return null; }
                if (Math.Abs(Math.Abs(p2.Normal.Z) - 1) > 1e-9) { why = "flat"; return null; }
                double sg = p2.Normal.Z < 0 ? -1 : 1;
                var verts = new List<Vertex2d>();
                foreach (ObjectId vid in p2)
                {
                    var v = tr.GetObject(vid, OpenMode.ForRead) as Vertex2d;
                    if (v != null && v.VertexType != Vertex2dType.SplineControlVertex) verts.Add(v);
                }
                int n = verts.Count;
                int segs = p2.Closed ? n : n - 1;
                var pc = new Piece { Closed = p2.Closed };
                for (int i = 0; i < segs; i++)
                {
                    var A = p2.VertexPosition(verts[i]);
                    var B = p2.VertexPosition(verts[(i + 1) % n]);
                    if (A.DistanceTo(B) < 1e-9) continue;
                    pc.Segs.Add(new Seg { A = A, B = B, Bulge = verts[i].Bulge * sg, W0 = verts[i].StartWidth, W1 = verts[i].EndWidth });
                }
                if (pc.Segs.Count == 0) { why = "zero"; return null; }
                return pc;
            }
            if (e is Polyline3d p3)
            {
                if (p3.PolyType != Poly3dType.SimplePoly) { why = "curve"; return null; }
                var pts = new List<Point3d>();
                foreach (ObjectId vid in p3)
                {
                    var v = tr.GetObject(vid, OpenMode.ForRead) as PolylineVertex3d;
                    if (v != null && v.VertexType != Vertex3dType.ControlVertex) pts.Add(v.Position);
                }
                if (pts.Count < 2) { why = "zero"; return null; }
                if (pts.Any(q => Math.Abs(q.Z - pts[0].Z) > 1e-6)) { why = "flat"; return null; }
                int n = pts.Count;
                int segs = p3.Closed ? n : n - 1;
                var pc = new Piece { Closed = p3.Closed };
                for (int i = 0; i < segs; i++)
                {
                    var A = pts[i];
                    var B = pts[(i + 1) % n];
                    if (A.DistanceTo(B) < 1e-9) continue;
                    pc.Segs.Add(new Seg { A = A, B = B });
                }
                if (pc.Segs.Count == 0) { why = "zero"; return null; }
                return pc;
            }
            why = e is PolyFaceMesh || e is PolygonMesh ? "other" : "zero";
            return null;
        }

        /// <summary>
        /// Gom các đoạn có đầu mút trùng nhau (≤ tol, tính cả Z) thành chuỗi. Bắt đầu từ các đoạn có đầu tự do (đầu mút không nối với gì),
        /// nối tiếp về 2 phía, đoạn ngược chiều thì đảo; cuối cùng chuỗi theo chiều của đa số đoạn gốc. Polyline kín đứng riêng.
        /// </summary>
        static List<Chain> BuildChains(List<Piece> pcs, double tol)
        {
            int n = pcs.Count;
            var used = new bool[n];
            double cell = Math.Max(tol, 1e-6);
            var grid = new Dictionary<(long, long), List<int>>();
            Func<Point3d, (long, long)> keyOf = p => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell));
            for (int i = 0; i < n; i++)
            {
                if (pcs[i].Closed) continue;
                for (int end = 0; end < 2; end++)
                {
                    var k = keyOf(end == 0 ? pcs[i].S : pcs[i].E);
                    List<int> lst;
                    if (!grid.TryGetValue(k, out lst)) grid[k] = lst = new List<int>();
                    lst.Add(i * 2 + end);
                }
            }

            // đầu mút gần p nhất (≤ tol) của đoạn chưa dùng; skip = đoạn bỏ qua (-1: không bỏ). Trả về mã i*2+end hoặc -1.
            Func<Point3d, int, int> find = (p, skip) =>
            {
                var c = keyOf(p);
                int best = -1;
                double bd = double.MaxValue;
                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        List<int> lst;
                        if (!grid.TryGetValue((c.Item1 + dx, c.Item2 + dy), out lst)) continue;
                        foreach (int code in lst)
                        {
                            int j = code / 2;
                            if (used[j] || j == skip) continue;
                            double d = (code % 2 == 0 ? pcs[j].S : pcs[j].E).DistanceTo(p);
                            if (d <= tol && d < bd) { bd = d; best = code; }
                        }
                    }
                }
                return best;
            };

            // thứ tự gieo: đoạn có đầu tự do trước (để chuỗi bắt đầu từ đầu hở), rồi các đoạn còn lại (vòng kín)
            var order = new List<int>();
            for (int i = 0; i < n; i++)
                if (!pcs[i].Closed && (find(pcs[i].S, i) < 0 || find(pcs[i].E, i) < 0)) order.Add(i);
            for (int i = 0; i < n; i++)
                if (!order.Contains(i)) order.Add(i);

            var chains = new List<Chain>();
            foreach (int s in order)
            {
                if (used[s]) continue;
                used[s] = true;
                var ch = new Chain { Seed = pcs[s] };
                ch.Pieces.Add(pcs[s]);
                ch.Segs.AddRange(pcs[s].Segs);
                if (pcs[s].Closed) { ch.Closed = true; chains.Add(ch); continue; }
                Grow(ch, true, pcs, used, find, tol);
                if (!ch.Closed) Grow(ch, false, pcs, used, find, tol);
                if (ch.Reversed * 2 > ch.Pieces.Count)
                {
                    // đa số đoạn gốc ngược chiều chuỗi -> đảo cả chuỗi
                    var rev = ch.Segs.Select(x => x.Rev()).Reverse().ToList();
                    ch.Segs.Clear();
                    ch.Segs.AddRange(rev);
                }
                chains.Add(ch);
            }
            return chains;
        }

        static void Grow(Chain ch, bool forward, List<Piece> pcs, bool[] used, Func<Point3d, int, int> find, double tol)
        {
            while (true)
            {
                var head = ch.Segs[0].A;
                var tail = ch.Segs[ch.Segs.Count - 1].B;
                if (ch.Pieces.Count >= 2 && head.DistanceTo(tail) <= tol) { ch.Closed = true; return; }
                int code = find(forward ? tail : head, -1);
                if (code < 0) return;
                int j = code / 2;
                bool atStart = code % 2 == 0;
                used[j] = true;
                var pc = pcs[j];
                ch.Pieces.Add(pc);
                if (forward)
                {
                    // nối vào cuối: đoạn mới phải bắt đầu tại tail
                    if (atStart) ch.Segs.AddRange(pc.Segs);
                    else { ch.Segs.AddRange(pc.Segs.Select(x => x.Rev()).Reverse()); ch.Reversed++; }
                }
                else
                {
                    // nối vào đầu: đoạn mới phải kết thúc tại head
                    if (!atStart) ch.Segs.InsertRange(0, pc.Segs);
                    else { ch.Segs.InsertRange(0, pc.Segs.Select(x => x.Rev()).Reverse()); ch.Reversed++; }
                }
            }
        }

        /// <summary>Polyline (WCS, pháp tuyến Z, cao độ = Z điểm đầu) từ chuỗi đoạn. Đỉnh nối lấy theo đầu đoạn sau (hút khe hở ≤ dung sai).</summary>
        static Polyline MakePolyline(Chain ch)
        {
            var pl = new Polyline(ch.Segs.Count + 1);
            for (int i = 0; i < ch.Segs.Count; i++)
            {
                var s = ch.Segs[i];
                pl.AddVertexAt(i, new Point2d(s.A.X, s.A.Y), s.Bulge, s.W0, s.W1);
            }
            if (!ch.Closed)
            {
                var last = ch.Segs[ch.Segs.Count - 1];
                pl.AddVertexAt(ch.Segs.Count, new Point2d(last.B.X, last.B.Y), 0, 0, 0);
            }
            pl.Closed = ch.Closed;
            pl.Elevation = ch.Segs[0].A.Z;
            return pl;
        }

        // ================================================================== HÀM PHỤ CHUNG

        static bool IsTopLevel(Transaction tr, Entity e)
        {
            var owner = tr.GetObject(e.OwnerId, OpenMode.ForRead) as BlockTableRecord;
            return owner != null && owner.IsLayout;
        }

        static HashSet<string> LockedLayers(Transaction tr, Database db)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (ObjectId id in lt)
            {
                var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (l.IsLocked) set.Add(l.Name);
            }
            return set;
        }
    }
}
