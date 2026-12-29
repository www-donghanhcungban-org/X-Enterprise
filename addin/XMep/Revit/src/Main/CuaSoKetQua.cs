using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using XMEP.Core.KetQua;
using Grid = System.Windows.Controls.Grid;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Cửa sổ kết quả (không khoá Revit) — phong cách cực quang anh chọn 21/11: đầu cửa sổ pastel có đốm màu trôi + DÒNG CẢM XÚC theo kết quả,
    /// 3 ô tổng chuyển sắc có số đếm chạy (bấm ô = lọc), nhãn lọc chuyển sắc, dòng hiện lần lượt (ký hiệu mức trong vòng tròn dịu),
    /// thông báo nổi dịu ở chân. Một cửa sổ dùng lại cho mọi lệnh.
    /// GỌN (anh 21/11 "mấy vị trí này có cần không"): dưới tên lệnh chỉ còn PHẠM VI; số nhận vào / thời gian / bước Undo vào gợi ý khi rê chuột;
    /// tên tệp bảng chỉ ghi nhật ký; bỏ nút Nhật ký (trùng nút ribbon); Chép sang Excel thu thành nút biểu tượng.
    /// LUỒNG XEM LỖI (anh 21/11): dòng cần xử lý bấm "Chọn" → tool đưa tới vị trí → nút thành "Sửa" (khi lệnh có cách sửa an toàn) + "Bỏ qua";
    /// Sửa xong dòng tách thành "Đã sửa" (Xong) / phần chưa sửa được kèm lý do; Bỏ qua thì dòng mờ đi, có "Hoàn lại". Dòng cảm xúc
    /// "Còn N việc cần xem" giảm dần theo từng lần Sửa / Bỏ qua.
    /// </summary>
    internal sealed class CuaSoKetQua : Window
    {
        static CuaSoKetQua _mo;

        readonly BangMau _m;
        readonly Border _oAnh, _thongBao;
        readonly Button _nutXong, _nutChonHet;
        BuocTiep _tiepTheo;
        readonly TextBlock _ten, _phu, _camXuc, _trangThai;
        readonly StackPanel _thongTin = new StackPanel(), _baoDong = new StackPanel(), _ds = new StackPanel(), _loc = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Grid _oTong = new Grid();
        readonly ScrollViewer _cuon;
        readonly SoDem[] _so = new SoDem[3];
        // trạng thái nút từng dòng: đã bấm Chọn (hiện Sửa / Bỏ qua), đang sửa; dòng → khung dòng đang vẽ (thay tại chỗ, không vẽ lại cả danh sách)
        readonly HashSet<Dong> _daChon = new HashSet<Dong>(), _dangSua = new HashSet<Dong>();
        readonly Dictionary<Dong, Border> _hangCua = new Dictionary<Dong, Border>();
        BaoCao _bc;
        Autodesk.Revit.DB.Document _doc;
        int _cheDo;   // 0 cần xử lý, 1 không làm được, 2 xong, 3 tất cả
        List<Dong> _dangHien = new List<Dong>();

        /// <summary>Bộ thử: cửa sổ đang hiện không, tên lệnh ở tiêu đề, số dòng đang hiện (theo bộ lọc).</summary>
        internal static bool DangHien => _mo != null && _mo.IsVisible;
        internal static string TieuDeDangHien => _mo?._ten.Text;
        internal static int SoDongDangHien => _mo?._dangHien.Count ?? -1;
        internal static void DongNeuMo() => _mo?.Close();

        /// <summary>Bộ thử: dựng cửa sổ RIÊNG (không đụng cửa sổ đang dùng) với màu cho trước — để chụp ảnh giao diện sáng / tối.</summary>
        internal static Window TaoChoThu(BaoCao bc, Autodesk.Revit.DB.Document doc, BangMau m)
        {
            var w = new CuaSoKetQua(m);
            w.Nap(bc, doc);
            return w;
        }

        /// <param name="tiep">Bước tiếp khi anh bấm "Xong" (vd Đổi kiểu → mở lại hộp thoại ở vùng Chia đốt); null = Xong chỉ đóng.</param>
        public static void Hien(BaoCao bc, Autodesk.Revit.DB.Document doc, IntPtr revit) => Hien(bc, doc, revit, null);

        internal static void Hien(BaoCao bc, Autodesk.Revit.DB.Document doc, IntPtr revit, BuocTiep tiep)
        {
            if (_mo == null)
            {
                _mo = new CuaSoKetQua(BangMau.TheoRevit());
                new WindowInteropHelper(_mo).Owner = revit;
                // cỡ thiết kế 840 × 700, giữa màn có Revit, co / giãn theo tỷ lệ chung (bản cũ cố định 840 × 700 → tràn màn 1366 × 768 ở 125 %)
                ViTriCuaSo.CanGiuaLon(_mo, (FrameworkElement)_mo.Content, revit, 840, 700);
                _mo.Closed += (s, e) => _mo = null;
            }
            _mo.Nap(bc, doc);
            _mo.DatTiepTheo(tiep);
            if (!_mo.IsVisible) _mo.Show();
            if (_mo.WindowState == WindowState.Minimized) _mo.WindowState = WindowState.Normal;
            _mo.Activate();
        }

        CuaSoKetQua(BangMau m)
        {
            _m = m;
            Title = "X-MEP – Kết quả";
            Width = 840; Height = 700; MinWidth = 520; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;   // lệnh thật: ViTriCuaSo.CanGiuaLon đặt lại (giữa màn có Revit + tỷ lệ)
            ShowInTaskbar = false;
            GiaoDien.ApDung(this, m);
            Background = m.NenThan;

            var dau = GiaoDien.DauCucQuang(this, m, null, GiaoDien.KhThongTin, "", true, out _ten, out _phu, out _camXuc, out _oAnh);

            for (int i = 0; i < 3; i++) _oTong.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _oTong.Margin = new Thickness(0, 4, 0, 14);
            _thongTin.Margin = new Thickness(2, 0, 0, 10);
            _baoDong.Margin = new Thickness(0, 0, 0, 4);
            _loc.Margin = new Thickness(0, 0, 0, 10);

            _cuon = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _ds, Padding = new Thickness(6) };
            var the = GiaoDien.The(m, _cuon);

            // chân (anh 21/11): TRÁI = Chọn tất cả đang hiện + chép Excel · GIỮA = thông báo nổi dịu · PHẢI = "Xong" đóng hộp thoại (nút chính chuyển sắc).
            // Nhật ký có nút trên ribbon — không lặp ở đây.
            _trangThai = GiaoDien.Chu("", 12.5, m.ChuPhu);
            _thongBao = new Border { CornerRadius = new CornerRadius(14), Background = m.HoverMem, Padding = new Thickness(12, 6, 12, 6), Child = _trangThai, Opacity = 0, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            var nutTrai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _nutChonHet = NutAnToan("Chọn tất cả đang hiện", GiaoDien.KhChon, ChonTatCa, "NutMem");
            _nutChonHet.Margin = new Thickness(0);
            nutTrai.Children.Add(_nutChonHet);
            var chep = new Button
            {
                Style = (Style)FindResource("NutMem"), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(8, 0, 0, 0),
                // ký hiệu KHÔNG gán màu riêng: theo màu chữ của nút (gán null là mất hẳn ký hiệu — ảnh thử 21/11)
                Content = new TextBlock { Text = GiaoDien.KhSaoChep, FontFamily = GiaoDien.ChuKyHieu, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
                ToolTip = "Chép bảng sang Excel (dán vào Excel được) — để gửi danh sách lỗi cho người khác",
            };
            chep.Click += (s, e) => AnToan(SaoChep);
            nutTrai.Children.Add(chep);
            _nutXong = NutAnToan("Xong", GiaoDien.KhXong, BamXong, "NutRuc");
            _nutXong.ToolTip = "Đóng bảng kết quả (Esc)";
            _nutXong.VerticalAlignment = VerticalAlignment.Center;
            var duoi = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            duoi.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            duoi.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            duoi.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _thongBao.Margin = new Thickness(12, 0, 12, 0);
            Grid.SetColumn(_thongBao, 1);
            Grid.SetColumn(_nutXong, 2);
            duoi.Children.Add(nutTrai);
            duoi.Children.Add(_thongBao);
            duoi.Children.Add(_nutXong);

            var than = new Grid { Margin = new Thickness(22, 16, 22, 18) };
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
                than.RowDefinitions.Add(new RowDefinition { Height = h });
            Dat(than, _thongTin, 0); Dat(than, _baoDong, 1); Dat(than, _oTong, 2); Dat(than, _loc, 3); Dat(than, the, 4); Dat(than, duoi, 5);

            var goc = new Grid();
            goc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            goc.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Dat(goc, dau, 0); Dat(goc, than, 1);
            Content = goc;
            GiaoDien.KhungMem(this, goc);
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
        }

        static void Dat(Grid g, UIElement e, int hang) { Grid.SetRow(e, hang); g.Children.Add(e); }

        void Nap(BaoCao bc, Autodesk.Revit.DB.Document doc)
        {
            _bc = bc; _doc = doc;
            _daChon.Clear(); _dangSua.Clear();
            GiaoDien.DatAnh(_oAnh, BieuTuong.AnhLenh(bc.TenLenh), GiaoDien.KhThongTin, _m);
            _ten.Text = bc.TenLenh;
            // dưới tên lệnh CHỈ phạm vi; chi tiết kỹ thuật (số nhận vào, thời gian, bước Undo…) vào gợi ý khi rê chuột
            _phu.Text = bc.PhamVi ?? "";
            _phu.Visibility = string.IsNullOrEmpty(bc.PhamVi) ? Visibility.Collapsed : Visibility.Visible;
            var chiTiet = new List<string>();
            if (bc.SoDauVao > 0) chiTiet.Add("Nhận " + bc.SoDauVao + " đối tượng");
            chiTiet.Add("chạy " + BaoCao.Giay(bc.ThoiGian));
            int chung = bc.SoDongChung(Muc.CanKiem) + bc.SoDongChung(Muc.KhongLam);
            if (chung > 0) chiTiet.Add(chung + " ghi chú chung");
            if (bc.SoLienQuan > 0) chiTiet.Add(bc.SoLienQuan + " phần tử liên quan");
            if (!bc.LaXemTruoc && !bc.DaHuy && bc.Dongs.Any(d => d.Muc == Muc.Xong)) chiTiet.Add("Ctrl+Z một lần = hoàn tác cả lần chạy (1 bước Undo)");
            _phu.ToolTip = _camXuc.ToolTip = string.Join(" · ", chiTiet);
            DatCamXuc(bc);

            _thongTin.Children.Clear();
            foreach (var t in bc.ThongTin) _thongTin.Children.Add(DongThongTin(t));
            if (bc.Dongs.Count == 0 && !string.IsNullOrEmpty(bc.LyDoRong)) _thongTin.Children.Add(DongThongTin(bc.LyDoRong));

            _baoDong.Children.Clear();
            if (bc.DaHuy)
                ThemBao(GiaoDien.DaiBao(_m, Muc.CanKiem, GiaoDien.KhHoanTac, "Đã hoàn tác — mô hình giữ nguyên. " + (bc.LyDoHuy ?? "")));
            // lỗi tool và lỗi ghi nhật ký hiện CÙNG LÚC, không cái nào che cái nào (bản chụp của chính lần chạy này)
            var loi = new List<string>();
            if (bc.LoiTool.Count > 0) loi.Add("LỖI TOOL (báo lại cho người viết tool): " + string.Join("; ", bc.LoiTool));
            if (bc.LoiNhatKy.Count > 0) loi.Add("Nhật ký: " + string.Join("; ", bc.LoiNhatKy));
            if (loi.Count > 0) ThemBao(GiaoDien.DaiBao(_m, Muc.KhongLam, GiaoDien.KhLoi, string.Join(Environment.NewLine, loi)));

            _oTong.Children.Clear();
            var cacMuc = new[] { Muc.Xong, Muc.CanKiem, Muc.KhongLam };
            for (int i = 0; i < 3; i++)
            {
                var o = OTong(cacMuc[i], bc.SoLuong(cacMuc[i]), i * 70, out _so[i]);
                Grid.SetColumn(o, i);
                _oTong.Children.Add(o);
            }

            _cheDo = bc.Dongs.Any(d => d.Muc != Muc.Xong) ? 0 : 3;
            VeLoc();
            VeDanhSach();
            _trangThai.Text = "";
            _thongBao.Opacity = 0;
        }

        /// <summary>
        /// Dòng cảm xúc (chữ chuyển sắc) theo kết quả: "Còn N việc cần xem" (số Xong đã có ở ô tổng) — giảm dần khi anh Sửa / Bỏ qua từng dòng.
        /// </summary>
        void DatCamXuc(BaoCao bc, bool hieuUng = true)
        {
            int xong = bc.SoLuong(Muc.Xong), con = bc.SoViecConLai(), boQua = bc.SoBoQua;
            string chu;
            Brush mau;
            var xanh = GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, _m.CXanhNgoc, BangMau.Mau(0x14B8A6));
            if (bc.LoiTool.Count > 0) { chu = "Có lỗi tool — anh báo lại người viết tool nhé"; mau = GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, BangMau.Mau(0xEF4444), _m.CHong); }
            else if (bc.DaHuy) { chu = "Đã hoàn tác — mô hình giữ nguyên như trước khi chạy"; mau = GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, BangMau.Mau(0xF59E0B), _m.CNhanMau); }
            else if (bc.Dongs.Count == 0) { chu = bc.LyDoRong ?? "Không có gì cần làm"; mau = GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, _m.CTim, _m.CHong); }
            else if (con == 0 && boQua > 0) { chu = "Đã xem hết — " + boQua + " việc anh bỏ qua"; mau = xanh; }
            else if (con == 0) { chu = "Tuyệt vời! Xong hết " + xong + " đối tượng"; mau = xanh; }
            else if (xong > 0) { chu = "Còn " + con + " việc cần xem"; mau = _m.CauVongNgang; }
            else { chu = "Chưa làm được gì — xem lý do từng dòng bên dưới"; mau = GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, _m.CHong, _m.CTim); }
            bool doi = _camXuc.Text != chu;
            _camXuc.Text = chu;
            _camXuc.Foreground = mau;
            if (hieuUng) GiaoDien.HienVao(_camXuc, 120, 6);
            else if (doi) _camXuc.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(280)));
        }

        /// <summary>Sau Sửa / Bỏ qua: số ô tổng trượt tới số mới, dòng cảm xúc, nhãn lọc — không vẽ lại cả cửa sổ.</summary>
        void CapNhatSo()
        {
            var cacMuc = new[] { Muc.Xong, Muc.CanKiem, Muc.KhongLam };
            for (int i = 0; i < 3; i++) _so[i]?.DoiToi(_bc.SoLuong(cacMuc[i]));
            DatCamXuc(_bc, false);
            VeLoc();
        }

        DockPanel DongThongTin(string t)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var k = GiaoDien.KyHieu(GiaoDien.KhThongTin, 12, _m.ChuMo);
            k.Margin = new Thickness(0, 1, 8, 0);
            k.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(k, Dock.Left);
            dp.Children.Add(k);
            dp.Children.Add(GiaoDien.Chu(t, 12, _m.ChuMo));
            return dp;
        }

        void ThemBao(Border b) { b.Margin = new Thickness(0, 0, 0, 8); _baoDong.Children.Add(b); GiaoDien.HienVao(b, 60); }

        /// <summary>Ô tổng: nền chuyển sắc pastel theo mức, số đếm chạy lên, rê chuột nổi nhẹ, bấm = lọc theo mức đó.</summary>
        Border OTong(Muc muc, int so, int treMs, out SoDem soRa)
        {
            var (_, chu, vach) = _m.TheoMuc(muc);
            var tron = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(_m.Toi ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(200, 255, 255, 255)), Margin = new Thickness(0, 0, 8, 0) };
            var kh = GiaoDien.KyHieu(GiaoDien.KyHieuMuc(muc), 12, vach);
            kh.HorizontalAlignment = HorizontalAlignment.Center;
            tron.Child = kh;
            var nhan = new StackPanel { Orientation = Orientation.Horizontal };
            nhan.Children.Add(tron);
            var tenMuc = GiaoDien.Chu(TenMuc(muc), 12.5, chu, dam: true, xuongDong: false);
            tenMuc.VerticalAlignment = VerticalAlignment.Center;
            nhan.Children.Add(tenMuc);
            var so1 = new SoDem { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = chu, Margin = new Thickness(2, 6, 0, 0) };
            so1.DemToi(so, 800, treMs + 150);
            soRa = so1;
            var cot = new StackPanel();
            cot.Children.Add(nhan);
            cot.Children.Add(so1);
            cot.Children.Add(GiaoDien.Chu(muc == Muc.Xong ? "đối tượng đã làm" : muc == Muc.CanKiem ? "đối tượng anh nên xem" : "đối tượng chưa làm được", 11.5, chu));

            int cheDo = muc == Muc.Xong ? 2 : muc == Muc.KhongLam ? 1 : 0;
            var dich = new TranslateTransform();
            var o = new Border
            {
                Background = _m.NenMuc(muc), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(muc == Muc.Xong ? 0 : 6, 0, muc == Muc.KhongLam ? 0 : 6, 0), Child = cot, Cursor = Cursors.Hand,
                ToolTip = "Bấm để lọc các dòng " + TenMuc(muc).ToLowerInvariant(),
            };
            var bong = new DropShadowEffect { Color = ((SolidColorBrush)vach).Color, BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0 };
            o.Effect = bong;
            o.MouseEnter += (s, e) =>
            {
                dich.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-3, TimeSpan.FromMilliseconds(160)));
                bong.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(_m.Toi ? 0.35 : 0.25, TimeSpan.FromMilliseconds(160)));
            };
            o.MouseLeave += (s, e) =>
            {
                dich.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
                bong.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
            };
            o.MouseLeftButtonUp += (s, e) => AnToan(() => { _cheDo = cheDo; VeLoc(); VeDanhSach(); });
            GiaoDien.HienVao(o, treMs, 10);
            // HienVao đặt RenderTransform riêng → gói dịch rê chuột vào lớp con để không đè hiệu ứng hiện vào
            cot.RenderTransform = dich;
            return o;
        }

        void VeLoc()
        {
            _loc.Children.Clear();
            // CÙNG ĐƠN VỊ với ô tổng + dòng cảm xúc: số ĐỐI TƯỢNG, không phải số dòng (anh 21/11: ô "Không làm được 104" mà nhãn lọc
            // "Không làm được 19" — không khớp). "Cần xử lý" = "Còn N việc cần xem" (không tính dòng đã bỏ qua).
            int xong = _bc.SoLuong(Muc.Xong), kiem = _bc.SoLuong(Muc.CanKiem), khong = _bc.SoLuong(Muc.KhongLam);
            ThemLoc("Cần xử lý  " + _bc.SoViecConLai(), 0);
            ThemLoc("Không làm được  " + khong, 1);
            ThemLoc("Xong  " + xong, 2);
            ThemLoc("Tất cả  " + (xong + kiem + khong), 3);
        }

        void ThemLoc(string chu, int cheDo)
        {
            var r = new RadioButton { Content = chu, GroupName = "loc_ket_qua", Style = (Style)FindResource("Loc"), IsChecked = _cheDo == cheDo };
            r.Checked += (s, e) => AnToan(() => { _cheDo = cheDo; VeDanhSach(); });
            _loc.Children.Add(r);
        }

        /// <param name="hieuUng">false = vẽ lại sau Sửa (giữ chỗ cuộn, không cho dòng hiện lần lượt lại).</param>
        void VeDanhSach(bool hieuUng = true)
        {
            if (_bc == null) return;
            IEnumerable<Dong> ds = _bc.Dongs;
            switch (_cheDo)
            {
                case 0: ds = ds.Where(d => d.Muc != Muc.Xong && !d.DaBoQua); break;
                case 1: ds = ds.Where(d => d.Muc == Muc.KhongLam); break;   // gồm cả dòng đã bỏ qua (mờ, cuối) — số trên nhãn = số ô tổng
                case 2: ds = ds.Where(d => d.Muc == Muc.Xong); break;
            }
            // Không làm được → Cần kiểm → Xong; dòng đã bỏ qua xuống cuối (mục Tất cả). OrderBy ổn định: giữ thứ tự báo cáo trong cùng mức
            _dangHien = ds.OrderBy(d => d.DaBoQua).ThenByDescending(d => d.Muc).ToList();
            double cuon = _cuon.VerticalOffset;
            _ds.Children.Clear();
            _hangCua.Clear();
            if (_dangHien.Count == 0) { _ds.Children.Add(TrangRong()); return; }
            for (int i = 0; i < _dangHien.Count; i++)
            {
                var h = Hang(_dangHien[i]);
                if (hieuUng && i < 16) GiaoDien.HienVao(h, i * 35);   // hiện lần lượt (dòng sau 16 hiện ngay, không bắt chờ)
                _ds.Children.Add(h);
            }
            if (!hieuUng) Dispatcher.BeginInvoke(new Action(() => _cuon.ScrollToVerticalOffset(cuon)), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>Vẽ lại MỘT dòng tại chỗ (đổi nút Chọn → Sửa / Bỏ qua → Hoàn lại) — không vẽ lại cả danh sách.</summary>
        void ThayHang(Dong d)
        {
            if (!_hangCua.TryGetValue(d, out var cu)) return;
            int i = _ds.Children.IndexOf(cu);
            if (i < 0) return;
            var moi = Hang(d);
            _ds.Children.RemoveAt(i);
            _ds.Children.Insert(i, moi);
        }

        /// <summary>Mục trống: không có việc cần xử lý thì mừng, còn lại báo nhẹ nhàng.</summary>
        UIElement TrangRong()
        {
            bool sach = _bc.Dongs.All(d => d.Muc == Muc.Xong) && _bc.Dongs.Count > 0;
            var (nen, chu, vach) = _m.TheoMuc(sach ? Muc.Xong : Muc.CanKiem);
            var tron = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Background = nen, HorizontalAlignment = HorizontalAlignment.Center };
            var kh = GiaoDien.KyHieu(sach ? GiaoDien.KhXong : GiaoDien.KhThongTin, 22, vach);
            kh.HorizontalAlignment = HorizontalAlignment.Center;
            tron.Child = kh;
            var sp = new StackPanel { Margin = new Thickness(16, 26, 16, 26), HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(tron);
            var c1 = GiaoDien.Chu(sach ? "Không còn việc nào cần xử lý" : "Không có dòng nào ở mục này", 14, _m.Chu, dam: true);
            c1.HorizontalAlignment = HorizontalAlignment.Center;
            c1.Margin = new Thickness(0, 10, 0, 2);
            sp.Children.Add(c1);
            var c2 = GiaoDien.Chu(sach ? "Mọi đối tượng đều đã xong — xem mục Xong để chọn lại chúng." : "Chọn mục khác ở thanh lọc phía trên.", 12.5, _m.ChuPhu);
            c2.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(c2);
            GiaoDien.HienVao(sp, 0);
            return sp;
        }

        /// <summary>Một dòng: ký hiệu mức trong vòng tròn dịu, nội dung đậm + lý do, số phần tử, nút lệnh đăng ký / Chọn. Bấm đúp dòng = Chọn.</summary>
        Border Hang(Dong d)
        {
            var (nen, _, vach) = _m.TheoMuc(d.Muc);
            var g = new Grid { MinHeight = 46 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tron = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = nen, Margin = new Thickness(4, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var kh = GiaoDien.KyHieu(GiaoDien.KyHieuMuc(d.Muc), 13, vach);
            kh.HorizontalAlignment = HorizontalAlignment.Center;
            tron.Child = kh;
            var chu = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 10, 6) };
            chu.Children.Add(GiaoDien.Chu(d.NoiDung, 13.5, _m.Chu, dam: true));
            if (!string.IsNullOrWhiteSpace(d.LyDo))
            {
                var ly = GiaoDien.Chu(d.LyDo, 12.5, _m.ChuPhu);
                ly.Margin = new Thickness(0, 2, 0, 0);
                chu.Children.Add(ly);
            }
            Grid.SetColumn(chu, 1);
            g.Children.Add(tron); g.Children.Add(chu);

            var ids = d.Ids.Concat(d.IdsLienQuan).Distinct().ToList();
            if (ids.Count > 0)
            {
                var so = new Border { Background = _m.HoverMem, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Số phần tử của dòng" };
                so.Child = GiaoDien.Chu(ids.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 12, _m.ChuPhu, dam: true, xuongDong: false);
                Grid.SetColumn(so, 2);
                g.Children.Add(so);
            }
            var nut = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            bool canXuLy = d.Muc != Muc.Xong;
            var cach = canXuLy ? SuaTuKetQua.Cach(d.MaSua) : null;
            if (d.DaBoQua)
            {
                // đã bỏ qua: dòng mờ, chỉ còn "Hoàn lại"
                nut.Children.Add(NutDong("Hoàn lại", "Bỏ đánh dấu bỏ qua — dòng lại tính vào việc cần xem", () => { _bc.BoQua(d, false); ThayHang(d); CapNhatSo(); }));
            }
            else if (_dangSua.Contains(d))
            {
                var dang = NutDong("Đang sửa…", null, () => { });
                dang.IsEnabled = false;
                nut.Children.Add(dang);
            }
            else if (canXuLy && _daChon.Contains(d))
            {
                // đã xem chỗ lỗi: nút Chọn thành Sửa (khi lệnh có cách sửa an toàn) + Bỏ qua (anh 21/11)
                if (cach != null) nut.Children.Add(NutDong("Sửa", cach.MoTa, () => Sua(d), "NutRuc", GiaoDien.KhSua));
                nut.Children.Add(NutDong("Bỏ qua", "Đánh dấu đã xem — không tính vào \"còn N việc cần xem\" (Hoàn lại được)", () => { _bc.BoQua(d, true); _daChon.Remove(d); ThayHang(d); CapNhatSo(); }));
            }
            else
            {
                foreach (var them in _nutThem)
                {
                    bool khop;
                    try { khop = them.khop(d); }
                    catch (Exception ex) { NhatKy.Loi("Cửa sổ kết quả: kiểm nút \"" + them.chu + "\"", ex); khop = false; }
                    if (!khop) continue;
                    var lam = them.lam;
                    nut.Children.Add(NutDong(them.chu, null, () => lam(BaoTrangThai)));
                }
                if (ids.Count > 0)
                    nut.Children.Add(NutDong("Chọn", canXuLy ? "Chọn + đưa tới vị trí trong view; sau đó nút thành " + (cach != null ? "Sửa / Bỏ qua" : "Bỏ qua") : "Chọn + đưa tới vị trí trong view",
                        () => ChonDong(d, ids)));
            }
            Grid.SetColumn(nut, 3);
            g.Children.Add(nut);

            var hang = new Border { Child = g, Background = Brushes.Transparent, CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 1, 0, 1) };
            if (d.DaBoQua) chu.Opacity = tron.Opacity = 0.5;
            hang.MouseEnter += (s, e) => hang.Background = _m.HoverMem;
            hang.MouseLeave += (s, e) => hang.Background = Brushes.Transparent;
            if (ids.Count > 0)
                hang.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) AnToan(() => ChonDong(d, ids)); };
            _hangCua[d] = hang;
            return hang;
        }

        Button NutDong(string chu, string goiY, Action bam, string kieu = "NutMem", string kh = null)
        {
            var b = GiaoDien.Nut(this, chu, kh, kieu);
            b.Margin = new Thickness(6, 0, 0, 0);
            if (goiY != null) b.ToolTip = goiY;
            b.Click += (s, e) => AnToan(bam);
            return b;
        }

        /// <summary>Chọn + zoom; dòng cần xử lý thì nút chuyển sang Sửa / Bỏ qua.</summary>
        void ChonDong(Dong d, List<long> ids)
        {
            Chon(ids);
            if (d.Muc != Muc.Xong && !d.DaBoQua && _daChon.Add(d)) ThayHang(d);
        }

        /// <summary>Bấm Sửa: dòng hiện "Đang sửa…", việc sửa chạy qua ExternalEvent (một bước Undo), xong thì cập nhật dòng + số tại chỗ.</summary>
        void Sua(Dong d)
        {
            if (_dangSua.Contains(d)) return;
            _dangSua.Add(d);
            ThayHang(d);
            BaoTrangThai("Đang sửa " + d.Ids.Count + " phần tử…");
            SuaTuKetQua.Yeu(_doc, _bc, d, kq =>
            {
                if (Dispatcher.CheckAccess()) SuaXong(d, kq);
                else Dispatcher.BeginInvoke(new Action(() => SuaXong(d, kq)));
            });
        }

        /// <summary>Kết quả sửa về: báo cáo đã được áp (dòng tách Xong / chưa sửa) → vẽ lại danh sách giữ chỗ cuộn + số + dòng cảm xúc.</summary>
        void SuaXong(Dong d, KetQuaSua kq)
        {
            AnToan(() =>
            {
                _dangSua.Remove(d);
                if (kq.DaAp)
                {
                    _daChon.Remove(d);
                    CapNhatSo();
                    VeDanhSach(false);
                }
                else ThayHang(d);
                BaoTrangThai(kq.TomTat);
            });
        }

        // ---- móc cho bộ thử (không qua ExternalEvent) ----
        internal Dong DongThu(Func<Dong, bool> loc) => _bc.Dongs.FirstOrDefault(loc);
        internal string NutThu(Dong d) => _hangCua.TryGetValue(d, out var h) ? string.Join(" | ", ((Grid)h.Child).Children.OfType<StackPanel>().Last().Children.OfType<Button>().Select(b => ChuNut(b) + (b.IsEnabled ? "" : " (tắt)"))) : "(không hiện)";
        internal string CamXucThu => _camXuc.Text;
        /// <summary>Bộ thử: chân cửa sổ (anh 21/11: Chọn tất cả sang TRÁI, PHẢI là Xong đóng hộp thoại).</summary>
        internal string ChanThu => "trái " + ChuNut(_nutChonHet) + " (cột " + Grid.GetColumn((UIElement)_nutChonHet.Parent) + ") · phải " + ChuNut(_nutXong) + " (cột " + Grid.GetColumn(_nutXong) + ")";
        internal string TiepTheoThu => _tiepTheo?.Ten;
        internal void DatTiepTheoThu(BuocTiep b) => DatTiepTheo(b);
        internal void BamXongThu() => BamXong();
        internal string PhuThu => _phu.Visibility == Visibility.Visible ? _phu.Text : "";
        internal void BamChonThu(Dong d) { if (d.Muc != Muc.Xong && !d.DaBoQua && _daChon.Add(d)) ThayHang(d); }
        internal void BamBoQuaThu(Dong d) { _bc.BoQua(d, true); _daChon.Remove(d); ThayHang(d); CapNhatSo(); }
        internal void SuaXongThu(Dong d, KetQuaSua kq) => SuaXong(d, kq);
        internal void LocThu(int cheDo) { _cheDo = cheDo; VeLoc(); VeDanhSach(false); }
        internal string NhanLocThu => string.Join(" | ", _loc.Children.OfType<RadioButton>().Select(r => (r.Content as string ?? "").Replace("  ", " ")));

        static string ChuNut(Button b)
            => b.Content is string s ? s : b.Content is StackPanel sp ? string.Join("", sp.Children.OfType<TextBlock>().Where(t => t.FontFamily != GiaoDien.ChuKyHieu).Select(t => t.Text)) : "?";

        static readonly List<(Func<Dong, bool> khop, string chu, Action<Action<string>> lam)> _nutThem = new List<(Func<Dong, bool>, string, Action<Action<string>>)>();

        /// <summary>
        /// Lệnh đăng ký nút hành động trên dòng kết quả (vd mở lại một cửa sổ cài đặt cho dòng nói về nó) — gọi lúc khởi động.
        /// <paramref name="lam"/> nhận hàm báo chữ ra thông báo của cửa sổ. Khung không phụ thuộc lệnh cụ thể.
        /// </summary>
        internal static void DangKyNutDong(Func<Dong, bool> khop, string chu, Action<Action<string>> lam) => _nutThem.Add((khop, chu, lam));

        /// <summary>Thông báo nổi dịu ở chân cửa sổ (hiện mờ vào mỗi lần đổi).</summary>
        void BaoTrangThai(string t)
        {
            _trangThai.Text = t ?? "";
            if (string.IsNullOrEmpty(t)) { _thongBao.Opacity = 0; return; }
            _thongBao.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260)));
        }

        void Chon(List<long> ids)
        {
            if (ids.Count == 0) { BaoTrangThai("Dòng này không gắn với phần tử nào trong mô hình."); return; }
            BaoTrangThai("Đang chọn " + ids.Count + " phần tử…");
            ChonPhanTu.Yeu(_doc, ids, BaoTrangThai);
        }

        void ChonTatCa() => Chon(_dangHien.SelectMany(d => d.Ids.Concat(d.IdsLienQuan)).Distinct().ToList());

        void SaoChep()
        {
            if (_bc == null) return;
            var sb = new StringBuilder();
            sb.AppendLine(_bc.TenLenh + " — " + _bc.TomTat());
            foreach (var d in _bc.Dongs)
                sb.AppendLine(TenMuc(d.Muc) + "\t" + d.NoiDung + "\t" + (d.LyDo ?? "") + "\t" + string.Join(",", d.Ids));
            Clipboard.SetText(sb.ToString());
            BaoTrangThai("Đã chép " + _bc.Dongs.Count + " dòng vào clipboard — dán được vào Excel.");
        }

        /// <summary>Bước tiếp của kết quả đang hiện: có thì nút Xong nói rõ sẽ làm gì tiếp.</summary>
        void DatTiepTheo(BuocTiep tiep)
        {
            _tiepTheo = tiep;
            if (_nutXong.Content is StackPanel p && p.Children[1] is TextBlock chu)
                chu.Text = tiep?.NhanNut ?? "Xong";
            _nutXong.ToolTip = tiep?.GoiY ?? (tiep == null ? "Đóng bảng kết quả (Esc)" : "Đóng bảng kết quả, mở lại hộp thoại ở vùng " + tiep.Ten + " để làm tiếp (Esc: chỉ đóng)");
        }

        /// <summary>Xong: đóng bảng; có bước tiếp (vd Đổi kiểu → Chia đốt) thì gửi Revit chạy tiếp khi rảnh. Esc / nút X: chỉ đóng.</summary>
        void BamXong()
        {
            var tiep = _tiepTheo;
            if (tiep != null && !ChayBuocTiep.Yeu(tiep, _doc))
            {
                BaoTrangThai("Revit chưa nhận yêu cầu. Chờ lệnh đang chạy kết thúc rồi thử lại.");
                return;
            }
            _tiepTheo = null;
            Close();
        }

        Button NutAnToan(string chu, string kh, Action viec, string kieu)
        {
            var b = GiaoDien.Nut(this, chu, kh, kieu);
            b.Margin = new Thickness(8, 0, 0, 0);
            b.Click += (s, e) => AnToan(viec);
            return b;
        }

        /// <summary>Lỗi trong sự kiện giao diện không được lọt ra dispatcher của Revit (có thể làm sập Revit): ghi nhật ký + báo ở chân cửa sổ.</summary>
        void AnToan(Action viec)
        {
            try { viec(); }
            catch (Exception ex)
            {
                NhatKy.Loi("Cửa sổ kết quả", ex);
                BaoTrangThai("Lỗi: " + ex.Message + " (chi tiết: " + NhatKy.TepLoi + ")");
            }
        }

        internal static string TenMuc(Muc m) => m == Muc.Xong ? "Xong" : m == Muc.CanKiem ? "Cần kiểm" : "Không làm được";
    }
}
