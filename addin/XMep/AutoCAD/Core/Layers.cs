using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Định nghĩa 1 layer chuẩn X-MEP. Khai báo dạng public static readonly LayerDef ở bất kỳ lớp nào
    /// thì lệnh XE_TAOLAYER sẽ tự tạo layer đó.</summary>
    public sealed class LayerDef
    {
        public LayerDef(string name, short color, string linetype = null, string description = null)
        {
            Name = name; Color = color; Linetype = linetype; Description = description;
        }

        public string Name { get; }
        public short Color { get; }
        public string Linetype { get; }
        public string Description { get; }

        /// <summary>Tạo layer nếu chưa có, trả về tên layer.</summary>
        public string Ensure(Transaction tr, Database db) => Draw.EnsureLayer(tr, db, Name, Color, Linetype, Description);

        public override string ToString() => Name;

        /// <summary>Mọi LayerDef khai báo static trong XEnterprise.Mep.AutoCAD.dll.</summary>
        public static List<LayerDef> All()
        {
            var res = new List<LayerDef>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Type[] types;
            try { types = typeof(LayerDef).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
            foreach (var t in types)
            {
                FieldInfo[] fields;
                try { fields = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static); }
                catch { continue; }
                foreach (var f in fields)
                {
                    if (f.FieldType != typeof(LayerDef)) continue;
                    LayerDef d;
                    try { d = f.GetValue(null) as LayerDef; } catch { continue; }
                    if (d != null && seen.Add(d.Name)) res.Add(d);
                }
            }
            return res.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>Bộ layer chuẩn dùng chung cho 4 hệ. Quy tắc tên: XE-&lt;HỆ&gt;-&lt;THÀNH PHẦN&gt;.</summary>
    public static class Layers
    {
        // ---- Chung
        public static readonly LayerDef GhiChu = new LayerDef("XE-GHICHU", 2, null, "Ghi chú chung");
        /// <summary>Dấu kiểm TẠM (vòng khoanh kết quả tìm kiếm, đầu ống hở, trùng...). XE_XOADAU xoá hết layer này.</summary>
        public static readonly LayerDef DanhDau = new LayerDef("XE-DANHDAU", 1, null, "Dấu kiểm tạm - XE_XOADAU xoá");
        public static readonly LayerDef Bang = new LayerDef("XE-BANG", 7, null, "Bảng thống kê");

        // ---- ĐHKK - thông gió
        public static readonly LayerDef DhkkOngGio = new LayerDef("XE-DHKK-ONGGIO", 4, null, "Ống gió");
        public static readonly LayerDef DhkkTamOng = new LayerDef("XE-DHKK-TAMONG", 8, "CENTER", "Đường tâm ống gió");
        public static readonly LayerDef DhkkMiengGio = new LayerDef("XE-DHKK-MIENGGIO", 3, null, "Miệng gió");
        public static readonly LayerDef DhkkOngDong = new LayerDef("XE-DHKK-ONGDONG", 6, null, "Ống đồng gas");
        public static readonly LayerDef DhkkNuocNgung = new LayerDef("XE-DHKK-NUOCNGUNG", 5, "DASHED", "Ống nước ngưng");
        public static readonly LayerDef DhkkThietBi = new LayerDef("XE-DHKK-THIETBI", 30, null, "Thiết bị ĐHKK");
        public static readonly LayerDef DhkkGhiChu = new LayerDef("XE-DHKK-GHICHU", 2, null, "Ghi chú ĐHKK");

        // ---- Cấp thoát nước
        public static readonly LayerDef CtnCapLanh = new LayerDef("XE-CTN-CAPLANH", 5, null, "Ống cấp nước lạnh");
        public static readonly LayerDef CtnCapNong = new LayerDef("XE-CTN-CAPNONG", 1, "DASHED", "Ống cấp nước nóng");
        public static readonly LayerDef CtnThoatXi = new LayerDef("XE-CTN-THOATXI", 6, null, "Ống thoát xí");
        public static readonly LayerDef CtnThoatRua = new LayerDef("XE-CTN-THOATRUA", 3, null, "Ống thoát rửa");
        public static readonly LayerDef CtnThongHoi = new LayerDef("XE-CTN-THONGHOI", 8, "HIDDEN", "Ống thông hơi");
        public static readonly LayerDef CtnNuocMua = new LayerDef("XE-CTN-NUOCMUA", 140, null, "Ống thoát nước mưa");
        public static readonly LayerDef CtnThietBi = new LayerDef("XE-CTN-THIETBI", 30, null, "Thiết bị, phụ kiện CTN");
        public static readonly LayerDef CtnGhiChu = new LayerDef("XE-CTN-GHICHU", 2, null, "Ghi chú CTN");

        // ---- PCCC
        public static readonly LayerDef PcccOng = new LayerDef("XE-PCCC-ONG", 1, null, "Ống chữa cháy");
        public static readonly LayerDef PcccDauPhun = new LayerDef("XE-PCCC-DAUPHUN", 1, null, "Đầu phun sprinkler");
        public static readonly LayerDef PcccBaoChay = new LayerDef("XE-PCCC-BAOCHAY", 6, null, "Thiết bị báo cháy");
        public static readonly LayerDef PcccBanKinh = new LayerDef("XE-PCCC-BANKINH", 8, "HIDDEN", "Vòng bán kính bảo vệ");
        public static readonly LayerDef PcccThietBi = new LayerDef("XE-PCCC-THIETBI", 1, null, "Thiết bị chữa cháy");
        public static readonly LayerDef PcccGhiChu = new LayerDef("XE-PCCC-GHICHU", 2, null, "Ghi chú PCCC");

        // ---- Điện
        public static readonly LayerDef DienDen = new LayerDef("XE-DIEN-DEN", 2, null, "Đèn chiếu sáng");
        public static readonly LayerDef DienOCam = new LayerDef("XE-DIEN-OCAM", 3, null, "Ổ cắm, công tắc");
        public static readonly LayerDef DienDay = new LayerDef("XE-DIEN-DAY", 30, null, "Dây dẫn");
        public static readonly LayerDef DienMangCap = new LayerDef("XE-DIEN-MANGCAP", 4, null, "Máng, thang cáp");
        public static readonly LayerDef DienTu = new LayerDef("XE-DIEN-TU", 1, null, "Tủ, bảng điện");
        public static readonly LayerDef DienGhiChu = new LayerDef("XE-DIEN-GHICHU", 2, null, "Ghi chú điện");
    }
}
