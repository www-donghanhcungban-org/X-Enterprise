using Autodesk.Revit.DB;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Mọi chỗ khác nhau giữa các bản Revit gom về đây (không rải #if khắp mã lệnh).
    /// 2022: ElementId 32-bit (IntegerValue). 2024+: ElementId 64-bit (Value); IntegerValue bị bỏ dần (2026 không còn).
    /// </summary>
    public static class Compat
    {
        internal static bool CungTaiLieu(Document a, Document b)
            => a?.IsValidObject == true && b?.IsValidObject == true && a.Equals(b);

        internal static bool DocDuocTrongView(Document doc, View view)
            => view?.IsValidObject == true && !view.IsTemplate && !(view is ViewSheet) && !(view is ViewSchedule) &&
                CungTaiLieu(doc, view.Document) && FilteredElementCollector.IsViewValidForElementIteration(doc, view.Id);

        public static long Id(ElementId id)
        {
#if R24PLUS
            return id.Value;
#else
            return id.IntegerValue;
#endif
        }

        public static ElementId Id(long v)
        {
#if R24PLUS
            return new ElementId(v);
#else
            return new ElementId((int)v);
#endif
        }

        /// <summary>Tên bản Revit đang chạy, vd "2024".</summary>
        public static string BanRevit(Autodesk.Revit.ApplicationServices.Application app) => app.VersionNumber;

        /// <summary>
        /// Cửa sổ X-MEP dùng màu TỐI khi giao diện Revit tối HOẶC nền vùng vẽ tối (Revit 2024+). Anh 21/11: ribbon sáng nhưng vùng vẽ tối,
        /// cửa sổ sáng nổi lên giữa vùng vẽ tối thì chói mắt và các phần tử bên trong không nổi → theo nền vùng vẽ.
        /// </summary>
        public static bool GiaoDienToi()
        {
#if R24PLUS
            return Autodesk.Revit.UI.UIThemeManager.CurrentTheme == Autodesk.Revit.UI.UITheme.Dark
                || Autodesk.Revit.UI.UIThemeManager.CurrentCanvasTheme == Autodesk.Revit.UI.UITheme.Dark;
#else
            return false;
#endif
        }
    }
}
