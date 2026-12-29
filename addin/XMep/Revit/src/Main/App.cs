using System;
using System.Windows.Media;
using Autodesk.Revit.UI;
using XMEP.Revit.Khung;

namespace XMEP.Revit
{
    /// <summary>
    /// Điểm vào X-MEP. Một tab "X-MEP", các panel xếp theo THỨ TỰ CÔNG VIỆC (dựng / đổi kiểu → chia → giá đỡ → kiểm → ghi chú → khối lượng).
    /// Chỉ lệnh đã chạy được mới lên ribbon — không có nút "chờ viết".
    /// Khởi động không ghi log vụn; lỗi khởi động ghi vào loi.txt.
    /// </summary>
    public sealed class App : IExternalApplication
    {
        public const string TenTab = "X-MEP";

        public Result OnStartup(UIControlledApplication app)
        {
            try { ChonPhanTu.TaoSuKien(); }
            catch (Exception ex) { NhatKy.Loi("Khởi động: tạo ExternalEvent", ex); }
            // nút "Sửa" trên bảng kết quả (anh 21/11: Chọn → Sửa / Bỏ qua): ExternalEvent + các cách sửa lệnh đăng ký
            try { SuaTuKetQua.TaoSuKien(); Lenh.DoiKieuOng.DangKySua(); }
            catch (Exception ex) { NhatKy.Loi("Khởi động: tạo ExternalEvent sửa từ bảng kết quả", ex); }
            // nút "Xong" trên bảng kết quả chạy bước tiếp (anh 21/11: Đổi kiểu xong → trở lại hộp thoại ở vùng Chia đốt)
            try { ChayBuocTiep.TaoSuKien(); }
            catch (Exception ex) { NhatKy.Loi("Khởi động: tạo ExternalEvent bước tiếp", ex); }
            // cửa sổ Bốc KL (không chặn): nút "Làm mới" đọc lại mô hình qua ExternalEvent
            try { Lenh.ViecRevitKL.TaoSuKien(); }
            catch (Exception ex) { NhatKy.Loi("Khởi động: tạo ExternalEvent Bốc KL", ex); }
            try { XemKLBaChieu.TaoSuKien(); }
            catch (Exception ex) { NhatKy.Loi("Khởi động: tạo ExternalEvent Xem KL 3D", ex); }
            try { app.ControlledApplication.DocumentChanged += HinhHocMoHinh.KhiDoiMoHinh; }
            catch (Exception ex) { NhatKy.Loi("Khởi động: theo dõi thay đổi mô hình", ex); }
            try { TaoRibbon(app); }
            catch (Exception ex) { NhatKy.Loi("Khởi động: tạo ribbon X-MEP", ex); }
            return Result.Succeeded;
        }

        // Đường nạp trực tiếp cũng đăng ký như khởi động Revit, nhưng không tạo lại kênh đã có.
        internal static void KhoiTaoLenhBocKL()
        {
            Lenh.ViecRevitKL.TaoSuKien();
            ChonPhanTu.TaoSuKien();
            XemKLBaChieu.TaoSuKien();
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            Lenh.CuaSoKL.DongPhien();
            app.ControlledApplication.DocumentChanged -= HinhHocMoHinh.KhiDoiMoHinh;
            return Result.Succeeded;
        }

        static void TaoRibbon(UIControlledApplication app)
        {
            try { app.CreateRibbonTab(TenTab); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { /* tab đã có (add-in nạp lại trong cùng phiên Revit) — dùng lại */ }

            var dll = typeof(App).Assembly.Location;

            // icon theo TÍNH NĂNG lệnh: Icons\gan_lenh.txt quyết định (anh chốt icon bên phiên vẽ icon → tools\nhan-icon.ps1);
            // tên icon ghi ở đây chỉ là dự phòng khi tệp gắn không có dòng của lệnh
            var dung = app.CreateRibbonPanel(TenTab, "Dựng & đổi kiểu");
            Nut(dung, dll, typeof(Lenh.DungOngGioCad), "Dựng hình\n3D", "hvac_ong_gio", "3D", BieuTuong.Hvac, true,
                "Đọc trực tiếp layer đường tim của CAD link đang nạp trong Revit. Chọn kích thước, cao độ và xem trước tuyến trước khi dựng.", null);
            // MỘT nút, hộp thoại 2 vùng ở đỉnh (anh 21/11): Đổi kiểu ống | Chia đốt — bảng kiểu nối nằm ngay trong hộp thoại, dùng chung 2 vùng
            Nut(dung, dll, typeof(Lenh.DoiKieuOng), "Đổi kiểu\n& chia đốt", "hvac_ong_gio", "ĐK", BieuTuong.Hvac, true,
                "Ống gió chữ nhật theo bảng kiểu nối: đổi Duct Type + phụ kiện cho đúng kiểu C / TDC / V, hoặc chia đốt theo dài đốt và chèn mặt bích đúng kiểu.",
                "Bấm → hộp thoại có 2 vùng ở đỉnh (Đổi kiểu ống | Chia đốt) và bảng kiểu nối sửa ngay tại chỗ; chọn Cả view hoặc Tự chọn rồi chạy. Chỗ không làm được giữ nguyên kèm lý do; phần tử người khác giữ trên central được bỏ qua. Một lần chạy = một bước Undo.");
            // bảng kết quả nhận ra lệnh theo TÊN trong báo cáo: vùng Chia đốt mang tên riêng → icon chia ống (hvac_dim)
            BieuTuong.GhiIconLenh(Lenh.DoiKieuOng.TenChia, "hvac_dim");

            // giá đỡ (anh 22/11): MỘT nút, hộp thoại 3 vùng ở đỉnh — Ống gió | Ống nước | Máng cáp; ty đo tới sàn / dầm (cả link), giá thuộc phụ kiện của hệ
            var gd = app.CreateRibbonPanel(TenTab, "Giá đỡ");
            Nut(gd, dll, typeof(Lenh.DatGiaDo), "Đặt\ngiá đỡ", null, "GĐ", BieuTuong.Hvac, true,
                "Giá đỡ theo 3 vùng: Ống gió (giá V / đai treo) · Ống nước (quang treo, giá V chung nhiều ống cùng hệ — nước lạnh / GN, cấp, thoát nước có dốc, PCCC) · Máng cáp (giá V). Ty đo tới mặt dưới sàn / dầm. Ống / máng đứng: khung V trên mặt sàn mỗi tầng ống xuyên qua.",
                "Bấm → chọn vùng ở đỉnh hộp thoại, Cả view hoặc Tự chọn, sửa bảng giá của vùng rồi Chạy. Giá là phụ kiện của hệ (Duct / Pipe Accessories, Cable Tray Fittings), theo level + workset của ống, ghi hệ và ống được đỡ → tắt hệ là giá tắt theo. Chạy lại không đặt trùng. Ê ke giữa 2 sàn, ống xiên dài, ống luồn dây báo làm ở bước sau.");
            // bảng kết quả nhận ra lệnh theo TÊN: vùng ống nước / máng cáp mang tên riêng → cùng icon giá đỡ
            var iconGd = BieuTuong.IconChoLenh(typeof(Lenh.DatGiaDo));
            if (iconGd != null)
            {
                BieuTuong.GhiIconLenh(Lenh.DatGiaDo.TenOngNuoc, iconGd);
                BieuTuong.GhiIconLenh(Lenh.DatGiaDo.TenMangCap, iconGd);
            }

            // khối lượng (anh 23/11): bốc KL ống gió sau Chia đốt — danh sách 2 cấp, bấm dòng tới ống, xuất Excel đúng khuôn file KL tổng
            var kl = app.CreateRibbonPanel(TenTab, "Khối lượng");
            Nut(kl, dll, typeof(Lenh.BocKLOngGio), "Bốc KL\nMEP", "hvac_kl_excel", "KL", BieuTuong.Hvac, true,
                "Bốc khối lượng ống gió, ống cấp thoát nước, PCCC, Chiller và thang máng cáp.",
                "Chọn hệ trên dải đầu bảng để bốc view hiện tại. Dùng Chọn tuyến hoặc Quét vùng để giới hạn phạm vi.");

            // icon hệ thống he_ket_qua / he_nhat_ky (anh duyệt 21/11) gắn qua Icons\gan_lenh.txt; thiếu thì icon chữ KQ / NK
            var panel = app.CreateRibbonPanel(TenTab, "X-MEP");
            Nut(panel, dll, typeof(Lenh.KetQuaLanTruoc), "Kết quả\nlần trước", null, "KQ", BieuTuong.Chung, false,
                "Mở lại bảng kết quả của lệnh X-MEP vừa chạy.", null);
            Nut(panel, dll, typeof(Lenh.MoNhatKy), "Nhật ký", null, "NK", BieuTuong.Chung, false,
                "Mở thư mục nhật ký + cài đặt X-MEP (%LOCALAPPDATA%\\X-Enterprise\\MEP\\Professional).", null);
        }

        /// <param name="iconDuPhong">Icon khi Icons\gan_lenh.txt không có dòng của lệnh; null = icon chữ <paramref name="vietTat"/>.</param>
        static void Nut(RibbonPanel panel, string dll, Type lenh, string chu, string iconDuPhong, string vietTat, Color mau, bool canDuAn, string goiY, string moTa)
        {
            var icon = BieuTuong.IconChoLenh(lenh) ?? iconDuPhong;
            var d = new PushButtonData(lenh.FullName, chu, dll, lenh.FullName) { ToolTip = goiY };
            if (icon != null)
            {
                BieuTuong.Gan(d, icon, vietTat, mau);
                // cửa sổ kết quả nhận ra lệnh theo TÊN trong báo cáo → ghi icon theo LenhHT.Ten
                if (typeof(LenhHT).IsAssignableFrom(lenh))
                {
                    try { BieuTuong.GhiIconLenh(((LenhHT)Activator.CreateInstance(lenh)).Ten, icon); }
                    catch (Exception ex) when (ex is MissingMethodException || ex is System.Reflection.TargetInvocationException)
                    { NhatKy.Loi("Khởi động: icon cửa sổ kết quả cho " + lenh.Name, ex); }
                }
            }
            else
            {
                d.LargeImage = BieuTuong.Tao(vietTat, mau, 32);
                d.Image = BieuTuong.Tao(vietTat, mau, 16);
            }
            if (!string.IsNullOrEmpty(moTa)) d.LongDescription = moTa;
            if (canDuAn) d.AvailabilityClassName = typeof(CoDuAn).FullName;
            panel.AddItem(d);
        }
    }

    /// <summary>Nút chỉ bấm được khi đang mở một dự án (không phải Family).</summary>
    public sealed class CoDuAn : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication app, Autodesk.Revit.DB.CategorySet selected)
            => app.ActiveUIDocument != null && !app.ActiveUIDocument.Document.IsFamilyDocument;
    }
}
