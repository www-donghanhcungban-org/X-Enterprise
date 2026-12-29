using System;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using AcCore = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Người dùng bấm Esc / huỷ lệnh.</summary>
    public sealed class CancelException : OperationCanceledException
    {
        public CancelException() : base("Huỷ") { }
    }

    /// <summary>Lỗi do người dùng nhập/chọn sai - chỉ báo trên dòng lệnh, không ghi log.</summary>
    public sealed class UserException : Exception
    {
        public UserException(string message) : base(message) { }
    }

    /// <summary>Truy cập bản vẽ hiện hành + khung chạy lệnh an toàn.</summary>
    public static class Cad
    {
        public static Document Doc => AcCore.DocumentManager.MdiActiveDocument;
        public static Editor Ed => Doc.Editor;
        public static Database Db => Doc.Database;

        /// <summary>In 1 dòng ra dòng lệnh.</summary>
        public static void Msg(string s) => Ed.WriteMessage("\n" + s);

        /// <summary>
        /// Bọc thân lệnh: Esc -> "*Huỷ*"; UserException -> báo lỗi nhập; lỗi khác -> ghi log + báo.
        /// Mọi lệnh X-MEP đều nên gọi qua đây.
        /// </summary>
        public static void Run(string cmd, Action body)
        {
            try
            {
                body();
            }
            catch (CancelException)
            {
                TryMsg("*Huỷ*");
            }
            catch (UserException ex)
            {
                TryMsg("[X-MEP] " + ex.Message);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus == Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)
            {
                TryMsg("*Huỷ*");
            }
            catch (System.Exception ex)
            {
                Log.Error(cmd, ex);
                TryMsg("[X-MEP] Lỗi " + cmd + ": " + ex.Message + "  (chi tiết: " + Log.FilePath + ")");
            }
        }

        static void TryMsg(string s)
        {
            try { Msg(s); } catch { }
        }

        /// <summary>Chạy trong 1 transaction; space = không gian hiện hành (Model/Layout) mở ForWrite.</summary>
        public static void Tx(Action<Transaction, Database, BlockTableRecord> body)
        {
            var db = Db;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                body(tr, db, space);
                tr.Commit();
            }
        }

        public static T Tx<T>(Func<Transaction, Database, BlockTableRecord, T> body)
        {
            var db = Db;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                var r = body(tr, db, space);
                tr.Commit();
                return r;
            }
        }

        /// <summary>Tên bản vẽ không đuôi (Drawing1 nếu chưa lưu).</summary>
        public static string DrawingName
        {
            get
            {
                try { return Path.GetFileNameWithoutExtension(Doc.Name); } catch { return "BanVe"; }
            }
        }

        /// <summary>
        /// Đường dẫn file xuất: thư mục bản vẽ (nếu đã lưu) hoặc Documents\X-MEP.
        /// tag: tên ngắn của kết quả; ext: ".xlsx"/".csv"...
        /// </summary>
        public static string OutputPath(string tag, string ext)
        {
            string dir = null;
            try
            {
                if (Doc.IsNamedDrawing && !string.IsNullOrEmpty(Db.Filename)) dir = Path.GetDirectoryName(Db.Filename);
            }
            catch { }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "X-MEP");
            Directory.CreateDirectory(dir);
            var basePath = Path.Combine(dir, Safe(DrawingName) + "_" + Safe(tag) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            var p = basePath + ext;
            // xuất 2 lần trong cùng 1 giây -> thêm _2, _3... (không ghi đè file trước)
            for (int k = 2; File.Exists(p); k++) p = basePath + "_" + k + ext;
            return p;
        }

        static string Safe(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }
    }
}
