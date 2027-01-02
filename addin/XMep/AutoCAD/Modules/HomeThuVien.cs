using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// X-MEP - thư viện block CỦA NGƯỜI DÙNG: chọn file DWG trong thư mục thư viện, lấy 1 block (hoặc cả file làm 1 block)
    /// rồi chèn liên tục. Bản vẽ thư viện chỉ đọc (mở ngầm, chia sẻ), không bao giờ bị sửa.
    /// </summary>
    public static class HomeThuVien
    {
        const string KeyDir = "nho.home.thuvien.thumuc";
        const string KeyFile = "nho.home.thuvien.file";
        const string KeyCach = "nho.home.thuvien.cach";
        const string KeyBlock = "nho.home.thuvien.block";
        const string KeyGoc = "nho.home.thuvien.goc";
        const string RememberScale = "home.thuvien.tyle"; // Ask.Double tự thêm "nho."

        /// <summary>Số dòng tối đa in ra dòng lệnh mỗi lần (nhiều hơn thì gợi ý Loc).</summary>
        const int MaxShow = 60;
        const int MaxFiles = 3000;
        const int MaxDepth = 6;

        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [CommandMethod("XE_THUVIEN", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 610, "TienIch", "Thư viện block của tôi",
            Help = "Nhập thư mục chứa các file DWG thư viện (nhớ cho lần sau, DoiThuMuc để đổi), chọn file theo số; "
                 + "ChonBlock = lấy 1 block trong file (Loc để lọc theo tên), CaFile = chèn cả file thành 1 block tên = tên file. "
                 + "Bản vẽ đã có block cùng tên thì dùng cái có sẵn (không ghi đè); block con trùng tên block của bản vẽ thì so nội dung: giống hệt thì nạp, khác thì dừng và nêu tên, không so hết được thì hỏi. Sau đó bấm điểm chèn liên tục (Enter = xong), mỗi lần hỏi tỷ lệ và góc xoay.")]
        public static void ThuVien() => Cad.Run("XE_THUVIEN", () =>
        {
            string dir = Settings.Get(KeyDir, "");
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                if (!string.IsNullOrWhiteSpace(dir)) Cad.Msg("Thư mục thư viện đã nhớ không còn: " + dir);
                dir = AskDir("");
            }
            else Cad.Msg("Thư mục thư viện: " + dir);

            // 1) chọn file
            string file = null;
            while (file == null)
            {
                var files = ListDwg(dir);
                if (files.Count == 0)
                {
                    Cad.Msg("Thư mục không có file DWG nào: " + dir);
                    dir = AskDir(dir);
                    continue;
                }
                var rel = files.Select(f => Rel(dir, f)).ToList();
                int def = IndexOf(files, Settings.Get(KeyFile, ""));
                var ch = Choose("file", rel, rel, def, "DoiThuMuc");
                if (ch.Keyword == "DoiThuMuc") { dir = AskDir(dir); continue; }
                file = files[ch.Index];
            }

            // 2) lấy block
            string cach = Kw("Lấy từ file", KeyCach, "ChonBlock", "ChonBlock", "CaFile");
            string name;
            ObjectId btrId = cach == "CaFile" ? ImportWholeFile(file, out name) : ImportOneBlock(file, out name);
            if (btrId.IsNull) return;
            Settings.Set(KeyFile, file); // chỉ nhớ file đọc được (file hỏng không thành mặc định lần sau)

            // 3) chèn
            InsertLoop(btrId, name);
        });

        // ------------------------------------------------------------------ thư mục, file

        static string AskDir(string cur)
        {
            while (true)
            {
                string v = Ask.Text("Đường dẫn thư mục thư viện block (VD D:\\ThuVienBlock)", cur ?? "");
                v = (v ?? "").Trim().Trim('"').Trim();
                if (v.Length == 0) { Cad.Msg("Chưa nhập đường dẫn."); continue; }
                try { v = Environment.ExpandEnvironmentVariables(v); } catch { }
                if (!Path.IsPathRooted(v)) { Cad.Msg("Cần đường dẫn đầy đủ (VD D:\\ThuVienBlock)."); cur = ""; continue; }
                try { v = Path.GetFullPath(v); } catch { }
                if (Directory.Exists(v))
                {
                    Settings.Set(KeyDir, v);
                    return v;
                }
                Cad.Msg("Không thấy thư mục: " + v);
                cur = "";
            }
        }

        /// <summary>File .dwg trong thư mục và thư mục con (bỏ qua thư mục không đọc được), sắp tự nhiên theo đường dẫn tương đối.</summary>
        static List<string> ListDwg(string dir)
        {
            var res = new List<string>();
            Walk(dir, 0, res);
            if (res.Count >= MaxFiles) Cad.Msg("Thư mục có quá nhiều file - chỉ lấy " + MaxFiles + " file đầu.");
            return res.OrderBy(f => Rel(dir, f), NaturalCmp.Instance).ToList();
        }

        static void Walk(string dir, int depth, List<string> res)
        {
            if (res.Count >= MaxFiles) return;
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*.dwg"))
                {
                    // "*.dwg" của Windows khớp cả đuôi dài hơn (.dwgx...) -> lọc lại đúng đuôi
                    if (!string.Equals(Path.GetExtension(f), ".dwg", StringComparison.OrdinalIgnoreCase)) continue;
                    var attr = File.GetAttributes(f);
                    if ((attr & FileAttributes.Hidden) != 0) continue;
                    res.Add(f);
                    if (res.Count >= MaxFiles) return;
                }
            }
            catch (System.Exception) { return; }
            if (depth >= MaxDepth) return;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch (System.Exception) { return; }
            foreach (var d in subs)
            {
                try { if ((File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue; } catch { continue; }
                Walk(d, depth + 1, res);
            }
        }

        static string Rel(string dir, string file)
        {
            string d = dir.TrimEnd('\\', '/') + "\\";
            return file.StartsWith(d, StringComparison.OrdinalIgnoreCase) ? file.Substring(d.Length) : file;
        }

        static int IndexOf(IList<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // ------------------------------------------------------------------ chọn trong danh sách

        struct Choice
        {
            public int Index;
            public string Keyword;
        }

        /// <summary>
        /// In danh sách đánh số (số giữ nguyên khi lọc) rồi hỏi số. Loc = lọc theo chuỗi trong keys; extra = từ khoá thêm (trả về Keyword).
        /// Enter = mục mặc định (defIndex, nếu có).
        /// </summary>
        static Choice Choose(string what, IList<string> display, IList<string> keys, int defIndex, params string[] extra)
        {
            string filter = "";
            bool print = true;
            while (true)
            {
                if (print)
                {
                    var shown = new List<int>();
                    for (int i = 0; i < display.Count; i++)
                        if (filter.Length == 0 || keys[i].IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) shown.Add(i);
                    if (shown.Count == 0)
                    {
                        Cad.Msg("Không có " + what + " nào chứa \"" + filter + "\" - bỏ lọc.");
                        filter = "";
                        continue;
                    }
                    Cad.Msg("Danh sách " + what + (filter.Length > 0 ? " chứa \"" + filter + "\"" : "") + " (" + shown.Count + "/" + display.Count + "):");
                    foreach (var i in shown.Take(MaxShow)) Cad.Msg("  " + (i + 1).ToString(IC).PadLeft(4) + ". " + display[i]);
                    if (shown.Count > MaxShow) Cad.Msg("  ... còn " + (shown.Count - MaxShow) + " mục - gõ Loc để lọc theo tên.");
                    print = false;
                }
                var o = new PromptIntegerOptions("\nChọn số " + what + " (1-" + display.Count + ")")
                {
                    AllowNone = true,
                    AllowZero = false,
                    AllowNegative = false,
                    LowerLimit = 1,
                    UpperLimit = display.Count,
                    AppendKeywordsToMessage = true,
                };
                o.Keywords.Add("Loc");
                foreach (var k in extra) o.Keywords.Add(k);
                if (defIndex >= 0 && defIndex < display.Count) { o.DefaultValue = defIndex + 1; o.UseDefaultValue = true; }
                var r = Cad.Ed.GetInteger(o);
                if (r.Status == PromptStatus.OK) return new Choice { Index = r.Value - 1 };
                if (r.Status == PromptStatus.None)
                {
                    if (defIndex >= 0 && defIndex < display.Count) return new Choice { Index = defIndex };
                    Cad.Msg("Gõ số thứ tự trong danh sách.");
                    continue;
                }
                if (r.Status == PromptStatus.Keyword)
                {
                    if (r.StringResult == "Loc")
                    {
                        filter = (Ask.Text("Lọc theo tên (chứa chuỗi; Enter = bỏ lọc)", "") ?? "").Trim();
                        print = true;
                        continue;
                    }
                    return new Choice { Index = -1, Keyword = r.StringResult };
                }
                throw new CancelException();
            }
        }

        // ------------------------------------------------------------------ đọc bản vẽ thư viện

        /// <summary>Mở bản vẽ phụ chỉ đọc, chia sẻ (đọc được cả file người khác đang mở). Lỗi -> UserException gọn.</summary>
        static Database OpenSide(string file)
        {
            if (!File.Exists(file)) throw new UserException("Không còn file: " + file);
            var src = new Database(false, true);
            try
            {
                src.ReadDwgFile(file, FileOpenMode.OpenForReadAndAllShare, true, "");
                src.CloseInput(true);
                return src;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                src.Dispose();
                throw new UserException("Không đọc được \"" + Path.GetFileName(file) + "\" (" + ex.ErrorStatus + "): file hỏng, phiên bản mới hơn AutoCAD này, hoặc đang bị khoá.");
            }
            catch (System.Exception ex)
            {
                src.Dispose();
                throw new UserException("Không đọc được \"" + Path.GetFileName(file) + "\": " + ex.Message);
            }
        }

        /// <summary>Định nghĩa block cùng tên đã có trong bản vẽ hiện hành (chưa xoá) -> id, không có -> Null.</summary>
        static ObjectId Existing(Database db, string name)
        {
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var id = bt.Has(name) ? bt[name] : ObjectId.Null;
                tr.Commit();
                return id.IsNull || id.IsErased ? ObjectId.Null : id;
            }
        }

        /// <summary>Tên mọi block mà định nghĩa <paramref name="root"/> chèn, kể cả lồng ở mọi cấp (cùng cách FlatBlocks.NestedNames của bridge).</summary>
        static List<string> NestedNames(Database src, ObjectId root)
        {
            var names = new List<string>();
            var seen = new HashSet<ObjectId> { root };
            var defs = new Queue<ObjectId>();
            defs.Enqueue(root);
            using (var tr = src.TransactionManager.StartOpenCloseTransaction())
            {
                void Visit(ObjectId id)
                {
                    if (id.IsNull || !seen.Add(id)) return;
                    names.Add(((BlockTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name);
                    defs.Enqueue(id);
                }
                while (defs.Count > 0)
                    foreach (ObjectId id in (BlockTableRecord)tr.GetObject(defs.Dequeue(), OpenMode.ForRead))
                    {
                        var e = tr.GetObject(id, OpenMode.ForRead);
                        if (e is BlockReference br)
                        {
                            Visit(br.BlockTableRecord);
                            if (br.IsDynamicBlock) Visit(br.DynamicBlockTableRecord);
                        }
                        else if (e is MLeader ml && ml.ContentType == ContentType.BlockContent) Visit(ml.BlockContentId);
                    }
                tr.Commit();
            }
            return names;
        }

        /// <summary>
        /// Block con trùng tên với bản vẽ (hoặc với chính tên sắp nạp) thì AutoCAD giữ định nghĩa của bản vẽ. Hai định nghĩa giống hệt
        /// thì nạp tiếp, khác thì từ chối vì hình sẽ sai, không so hết được thì người dùng quyết định (mặc định Không).
        /// </summary>
        static void KiemTrungBlockCon(Database src, ObjectId root, Database db, string name)
        {
            var trung = BlockCon.TrungTen(NestedNames(src, root), n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || !Existing(db, n).IsNull);
            if (trung.Count == 0) return;
            string Ten(IEnumerable<string> ds) => string.Join(", ", ds.Select(n => "\"" + n + "\""));
            var so = trung.ToLookup(n =>
            {
                var co = Existing(db, n);
                return co.IsNull ? false : DauBlock.Giong(src, Existing(src, n), db, co);
            });
            if (so[false].Any())
                throw new UserException("Không nạp block \"" + name + "\": bản vẽ đã có block con " + Ten(so[false])
                    + " khác với file thư viện, định nghĩa trong file sẽ bị bỏ qua và hình sai. Đổi tên block con ở một bên rồi chạy lại.");
            if (so[null].Any() && !Ask.YesNo("Bản vẽ đã có block con " + Ten(so[null])
                    + ", không so hết được với file thư viện. Nạp \"" + name + "\" và dùng định nghĩa của bản vẽ", false))
                throw new CancelException();
            Cad.Msg("Block con " + Ten(trung) + " dùng định nghĩa có sẵn của bản vẽ.");
        }

        /// <summary>ChonBlock: liệt kê block có tên trong file, chọn 1, sao định nghĩa sang bản vẽ hiện hành.</summary>
        static ObjectId ImportOneBlock(string file, out string name)
        {
            name = null;
            var db = Cad.Db;
            using (var src = OpenSide(file))
            {
                var names = new List<string>();
                var ids = new List<ObjectId>();
                var notes = new List<string>();
                using (var tr = src.TransactionManager.StartOpenCloseTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(src.BlockTableId, OpenMode.ForRead);
                    foreach (ObjectId id in bt)
                    {
                        var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                        if (b.IsLayout || b.IsAnonymous || b.IsFromExternalReference || b.IsFromOverlayReference || b.IsDependent) continue;
                        if (b.Name.StartsWith("*", StringComparison.Ordinal)) continue;
                        var tags = new List<string>();
                        if (b.IsDynamicBlock) tags.Add("động");
                        if (b.HasAttributeDefinitions) tags.Add("có thuộc tính");
                        if (!Existing(db, b.Name).IsNull) tags.Add("bản vẽ đã có");
                        names.Add(b.Name);
                        ids.Add(id);
                        notes.Add(tags.Count > 0 ? "  [" + string.Join(", ", tags) + "]" : "");
                    }
                    tr.Commit();
                }
                if (names.Count == 0)
                    throw new UserException("File \"" + Path.GetFileName(file) + "\" không có block nào có tên - chọn CaFile để chèn cả file.");

                var order = Enumerable.Range(0, names.Count).OrderBy(i => names[i], NaturalCmp.Instance).ToList();
                var sNames = order.Select(i => names[i]).ToList();
                var display = order.Select(i => names[i] + notes[i]).ToList();
                int def = IndexOf(sNames, Settings.Get(KeyBlock, ""));
                var ch = Choose("block", display, sNames, def);
                int pick = order[ch.Index];
                name = names[pick];
                Settings.Set(KeyBlock, name);
                NoteUnits(src, db);

                var have = Existing(db, name);
                if (!have.IsNull)
                {
                    Cad.Msg("Bản vẽ đã có block \"" + name + "\" - dùng định nghĩa có sẵn (không ghi đè).");
                    return have;
                }
                KiemTrungBlockCon(src, ids[pick], db, name);
                var col = new ObjectIdCollection(new[] { ids[pick] });
                var map = new IdMapping();
                try
                {
                    src.WblockCloneObjects(col, db.BlockTableId, map, DuplicateRecordCloning.Ignore, false);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception ex)
                {
                    throw new UserException("Không sao được block \"" + name + "\" (" + ex.ErrorStatus + ").");
                }
                var newId = map.Contains(ids[pick]) ? map[ids[pick]].Value : Existing(db, name);
                if (newId.IsNull) throw new UserException("Không sao được block \"" + name + "\".");
                Cad.Msg("Đã nạp block \"" + name + "\" từ " + Path.GetFileName(file) + ".");
                return newId;
            }
        }

        /// <summary>CaFile: chèn cả bản vẽ thư viện thành 1 định nghĩa block, tên = tên file (đã bỏ ký tự cấm).</summary>
        static ObjectId ImportWholeFile(string file, out string name)
        {
            var db = Cad.Db;
            name = SafeBlockName(Path.GetFileNameWithoutExtension(file));
            var have = Existing(db, name);
            if (!have.IsNull)
            {
                Cad.Msg("Bản vẽ đã có block \"" + name + "\" - dùng định nghĩa có sẵn (không nạp lại file).");
                return have;
            }
            using (var src = OpenSide(file))
            {
                NoteUnits(src, db);
                KiemTrungBlockCon(src, SymbolUtilityServices.GetBlockModelSpaceId(src), db, name);
                ObjectId id;
                try
                {
                    id = db.Insert(name, src, true);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception ex)
                {
                    throw new UserException("Không chèn được file \"" + Path.GetFileName(file) + "\" thành block (" + ex.ErrorStatus + ").");
                }
                Cad.Msg("Đã nạp cả file \"" + Path.GetFileName(file) + "\" thành block \"" + name + "\".");
                return id;
            }
        }

        static string SafeBlockName(string s)
        {
            var bad = "<>/\\\":;?*|,=`";
            var chars = (s ?? "").Trim().Select(c => bad.IndexOf(c) >= 0 || char.IsControl(c) ? '_' : c).ToArray();
            string n = new string(chars).Trim();
            if (n.Length == 0) n = "TV_BLOCK";
            if (n.Length > 250) n = n.Substring(0, 250);
            try { SymbolUtilityServices.ValidateSymbolName(n, false); }
            catch { n = "TV_" + DateTime.Now.ToString("yyyyMMddHHmmss", IC); }
            return n;
        }

        /// <summary>Báo khi đơn vị bản vẽ thư viện khác bản vẽ hiện hành (người dùng tự nhập tỷ lệ quy đổi).</summary>
        static void NoteUnits(Database src, Database db)
        {
            try
            {
                var a = src.Insunits; var b = db.Insunits;
                if (a == UnitsValue.Undefined || b == UnitsValue.Undefined || a == b) return;
                double k = UnitsConverter.GetConversionFactor(a, b);
                Cad.Msg("Lưu ý: file thư viện đơn vị " + a + ", bản vẽ đơn vị " + b + " - tỷ lệ quy đổi = " + k.ToString("0.######", IC) + ".");
            }
            catch { }
        }

        // ------------------------------------------------------------------ chèn

        static void InsertLoop(ObjectId btrId, string name)
        {
            int n = 0;
            double ucsAng = UcsAngle();
            while (true)
            {
                var p = Ask.PointOrEnter("Điểm chèn \"" + name + "\" (Enter = xong)");
                if (!p.HasValue) break;
                double sc = Ask.Double("Tỷ lệ chèn", 1, false, false, RememberScale);
                double goc = Ask.AngleDeg("Góc xoay", Settings.GetDouble(KeyGoc, 0));
                Settings.Set(KeyGoc, goc);
                var pos = p.Value;
                Cad.Tx((tr, db, space) =>
                {
                    string layer = ((LayerTableRecord)tr.GetObject(db.Clayer, OpenMode.ForRead)).Name;
                    Blocks.Insert(tr, db, space, btrId, pos, sc, goc * Math.PI / 180 + ucsAng, layer);
                });
                n++;
            }
            Cad.Msg("Đã chèn " + n + " block \"" + name + "\".");
        }

        /// <summary>Góc trục X của UCS hiện hành trên mặt phẳng XY (radian).</summary>
        static double UcsAngle()
        {
            var x = Vector3d.XAxis.TransformBy(Cad.Ed.CurrentUserCoordinateSystem);
            return Math.Atan2(x.Y, x.X);
        }

        /// <summary>Hỏi từ khoá có nhớ lần trước (key đầy đủ trong Settings).</summary>
        static string Kw(string msg, string key, string def, params string[] kws)
        {
            var d = Settings.Get(key, def);
            int i = Array.FindIndex(kws, x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase));
            d = i >= 0 ? kws[i] : def;
            var v = Ask.Keyword(msg, d, kws);
            Settings.Set(key, v);
            return v;
        }

        /// <summary>So sánh tự nhiên không phân biệt hoa thường: A2 &lt; A10.</summary>
        sealed class NaturalCmp : IComparer<string>
        {
            public static readonly NaturalCmp Instance = new NaturalCmp();

            static bool Dg(char c) => c >= '0' && c <= '9';

            public int Compare(string a, string b)
            {
                a = a ?? ""; b = b ?? "";
                int i = 0, j = 0;
                while (i < a.Length && j < b.Length)
                {
                    if (Dg(a[i]) && Dg(b[j]))
                    {
                        int si = i, sj = j;
                        while (i < a.Length && Dg(a[i])) i++;
                        while (j < b.Length && Dg(b[j])) j++;
                        string da = a.Substring(si, i - si).TrimStart('0'), dbs = b.Substring(sj, j - sj).TrimStart('0');
                        if (da.Length != dbs.Length) return da.Length.CompareTo(dbs.Length);
                        int c = string.CompareOrdinal(da, dbs);
                        if (c != 0) return c;
                    }
                    else
                    {
                        int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                        if (c != 0) return c;
                        i++; j++;
                    }
                }
                return (a.Length - i).CompareTo(b.Length - j);
            }
        }
    }
}
