using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using XMEP.Core;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// PHỤ KIỆN ỐNG GIÓ THEO KIỂU NỐI (anh 21/11: vẽ ống TDC rồi vẽ size nhỏ quên đổi C → cút / tê / côn / mặt bích sinh theo type sai,
    /// chia ống, nối cũng sai theo). Mỗi phụ kiện xét theo CẠNH LỚN của chính nó (max W, H trên các đầu nối chữ nhật) → dòng bảng
    /// → Duct Type của kiểu đó → phụ kiện đúng loại trong ROUTING PREFERENCE của Duct Type ấy (đúng như Revit tự sinh khi vẽ bằng type đúng).
    /// Mặt bích (union) ưu tiên cột "Mặt bích" của bảng. Chỉ đổi sang family CÙNG LOẠI (cút → cút, tê → tê, côn → côn…), không thay loại.
    /// </summary>
    internal static class PhuKienTheoKieu
    {
        /// <summary>Lý do giữ nguyên cổ lấy gió (tap) — lệnh ghi thành dòng CẦN KIỂM (bỏ qua đúng luật), không phải Không làm được.</summary>
        public const string KHONG_DOI_TAP = "Giữ nguyên — đổi dễ rời ống";

        /// <summary>Đầu lý do "Duct Type thiếu luật cho loại phụ kiện" — lệnh gắn nút Sửa (thêm luật) theo câu này.</summary>
        const string THIEU_LUAT_DAU = "Routing Preferences \"";
        const string THIEU_LUAT_GIUA = "\" thiếu ";

        public static bool LaThieuLuat(string lyDo)
            => lyDo != null && lyDo.StartsWith(THIEU_LUAT_DAU, StringComparison.Ordinal) && lyDo.IndexOf(THIEU_LUAT_GIUA, StringComparison.Ordinal) > 0;

        /// <summary>Đầu nối vật lý (đầu ống / mặt ống). Đầu nối logic (thiết bị, miệng gió…) hỏi IsConnected là Revit ném lỗi — thấy thật 21/11.</summary>
        public static bool LaVatLy(Connector k) => (k.ConnectorType & ConnectorType.Physical) != 0;

        public static bool LaTap(PartType loai)
            => loai == PartType.TapPerpendicular || loai == PartType.TapAdjustable || loai == PartType.SpudPerpendicular || loai == PartType.SpudAdjustable;

        public static bool LaPhuKienOngGio(Element e)
            => e is FamilyInstance fi && fi.Category != null && fi.Category.Id.Equals(new ElementId(BuiltInCategory.OST_DuctFitting)) && fi.MEPModel is MechanicalFitting;

        public static PartType? Loai(FamilyInstance fi) => (fi.MEPModel as MechanicalFitting)?.PartType;

        public static PartType? LoaiCuaType(FamilySymbol s)
        {
            var p = s?.Family?.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
            return p != null && p.HasValue ? (PartType)p.AsInteger() : (PartType?)null;
        }

        /// <summary>Nhóm luật routing preference chứa loại phụ kiện này; null = loại chưa hỗ trợ (van, miệng gió…).</summary>
        public static RoutingPreferenceRuleGroupType? Nhom(PartType loai)
        {
            switch (loai)
            {
                case PartType.Elbow: return RoutingPreferenceRuleGroupType.Elbows;
                case PartType.Tee:
                case PartType.Wye:
                case PartType.LateralTee:
                case PartType.TapPerpendicular:
                case PartType.TapAdjustable:
                case PartType.SpudPerpendicular:
                case PartType.SpudAdjustable: return RoutingPreferenceRuleGroupType.Junctions;
                case PartType.Cross:
                case PartType.LateralCross: return RoutingPreferenceRuleGroupType.Crosses;
                case PartType.Transition: return RoutingPreferenceRuleGroupType.Transitions;
                case PartType.Union: return RoutingPreferenceRuleGroupType.Unions;
                case PartType.Cap: return RoutingPreferenceRuleGroupType.Caps;
                default: return null;
            }
        }

        public static string TenLoai(PartType loai)
        {
            switch (loai)
            {
                case PartType.Elbow: return "cút";
                case PartType.Tee: case PartType.Wye: case PartType.LateralTee: return "tê";
                case PartType.TapPerpendicular: case PartType.TapAdjustable: case PartType.SpudPerpendicular: case PartType.SpudAdjustable: return "tap";
                case PartType.Cross: case PartType.LateralCross: return "thập";
                case PartType.Transition: return "côn";
                case PartType.Union: return "mặt bích";
                case PartType.Cap: return "nắp bịt";
                default: return loai.ToString();
            }
        }

        /// <summary>Cạnh lớn (mm) = max(W, H) trên các đầu nối CHỮ NHẬT; null + lý do khi có đầu tròn / oval hoặc không có đầu nối.</summary>
        public static double? CanhLonMm(FamilyInstance fi, out string lyDo)
        {
            lyDo = null;
            var cm = fi.MEPModel?.ConnectorManager;
            if (cm == null) { lyDo = "Không có đầu nối"; return null; }
            double max = 0;
            int dem = 0;
            foreach (Connector k in cm.Connectors)
            {
                if (k.ConnectorType != ConnectorType.End) continue;
                if (k.Shape != ConnectorProfileType.Rectangular) { lyDo = "Đầu tròn / oval — chỉ xét ống chữ nhật"; return null; }
                max = Math.Max(max, Math.Max(k.Width, k.Height));
                dem++;
            }
            if (dem == 0) { lyDo = "Không có đầu nối ống"; return null; }
            return DonVi.FtSangMm(max);
        }

        public static int SoDauNoi(FamilyInstance fi)
        {
            var cm = fi?.MEPModel?.ConnectorManager;
            if (cm == null) return 0;
            int n = 0;
            foreach (Connector k in cm.Connectors) if (k.ConnectorType == ConnectorType.End && k.IsConnected) n++;
            return n;
        }

        /// <summary>Số đầu nối ĐANG NỐI mọi loại (đầu ống + chỗ tap gắn vào mặt ống) — kiểm phụ kiện / tap còn dính sau khi đổi type.</summary>
        public static int SoNoiTatCa(FamilyInstance fi)
        {
            var cm = fi?.MEPModel?.ConnectorManager;
            if (cm == null) return 0;
            int n = 0;
            foreach (Connector k in cm.Connectors) if (LaVatLy(k) && k.IsConnected) n++;
            return n;
        }

        /// <summary>
        /// Type phụ kiện ĐÚNG cho <paramref name="fi"/> theo dòng bảng: union → cột "Mặt bích" nếu có; còn lại (và union khi cột trống) →
        /// luật routing preference của Duct Type dòng đó, lấy luật đầu tiên có family CÙNG LOẠI với phụ kiện. null + lý do nếu không xác định được.
        /// </summary>
        /// <param name="choTap">Cho đổi cả tap (chỉ khi anh bấm "Sửa" trên bảng kết quả — có kiểm tap còn dính ống, rời thì hoàn tác tap đó).</param>
        public static ElementId TypeDung(Document doc, FamilyInstance fi, PartType loai, DongKieuOng dong, DuctType dt, IDictionary<string, FamilySymbol> phuKienTheoTen, out string lyDo,
                                         bool choTap = false)
        {
            lyDo = null;
            if (loai == PartType.Union && !string.IsNullOrWhiteSpace(dong.MoiNoi))
            {
                if (phuKienTheoTen.TryGetValue(dong.MoiNoi.Trim(), out var s) && LoaiCuaType(s) == PartType.Union) return s.Id;
                lyDo = "Dự án không có mặt bích \"" + dong.MoiNoi + "\"";
                return null;
            }
            if (LaTap(loai) && !choTap)
            {
                // thử thật 21/11 trên file dự án: đổi family tap → Revit "Changing the family for a MEP fitting might cause unexpected results"
                // + "The Tap must be attached to duct" (tap rời mặt ống) → KHÔNG đổi, báo để anh kiểm tay
                lyDo = KHONG_DOI_TAP;
                return null;
            }
            var nhom = Nhom(loai);
            if (nhom == null) { lyDo = "Loại " + loai + " chưa hỗ trợ"; return null; }
            if (dt == null) { lyDo = "Kiểu " + dong.Kieu + " chưa chọn Duct Type"; return null; }
            var rpm = dt.RoutingPreferenceManager;
            int n = rpm.GetNumberOfRules(nhom.Value);
            for (int i = 0; i < n; i++)
            {
                var id = rpm.GetRule(nhom.Value, i).MEPPartId;
                if (doc.GetElement(id) is FamilySymbol s && LoaiCuaType(s) == loai) return s.Id;
            }
            lyDo = THIEU_LUAT_DAU + dt.Name + THIEU_LUAT_GIUA + TenLoai(loai);   // vd Routing Preferences "Tap_TDC Flanged" thiếu tê
            return null;
        }

        /// <summary>Phụ kiện ống gió đang nối trực tiếp với các ống (1 bước) — để "tự chọn ống" cũng sửa cút / tê / côn của chúng.</summary>
        public static IEnumerable<FamilyInstance> NoiVoi(IEnumerable<Element> ongs)
        {
            var da = new HashSet<long>();
            foreach (var e in ongs)
            {
                if (!(e is MEPCurve c) || c.ConnectorManager == null) continue;
                foreach (Connector k in c.ConnectorManager.Connectors)
                {
                    if (!k.IsConnected) continue;
                    foreach (Connector r in k.AllRefs)
                        if (r.Owner is FamilyInstance fi && LaPhuKienOngGio(fi) && da.Add(Compat.Id(fi.Id))) yield return fi;
                }
            }
        }

        /// <summary>"Family : Type" → FamilySymbol của mọi phụ kiện ống gió trong dự án (tên hiện ở cột Mặt bích).</summary>
        public static Dictionary<string, FamilySymbol> TheoTen(Document doc)
        {
            var d = new Dictionary<string, FamilySymbol>(StringComparer.Ordinal);
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DuctFitting).Cast<FamilySymbol>())
            {
                var ten = s.FamilyName + " : " + s.Name;
                if (!d.ContainsKey(ten)) d[ten] = s;
            }
            return d;
        }
    }
}
