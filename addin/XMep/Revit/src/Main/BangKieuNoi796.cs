using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using XMEP.Core.KetQua;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;

namespace XMEP.Revit.Lenh
{
    /// <summary>Một mục trong ô chọn Duct Type / mặt bích. PUBLIC vì DataTemplate của WPF đọc thuộc tính qua phản chiếu.</summary>
    public sealed class MucChon
    {
        public MucChon(string ten, string hien, bool thieu, bool trong)
        {
            Ten = ten ?? "";
            Hien = hien;
            Thieu = thieu;
            Trong = trong;
        }

        /// <summary>Giá trị ghi vào bảng ("" = trống).</summary>
        public string Ten { get; }
        public string Hien { get; }
        /// <summary>Bảng ghi tên này nhưng dự án không có.</summary>
        public bool Thieu { get; }
        /// <summary>Mục "Chưa chọn" / "Không chèn".</summary>
        public bool Trong { get; }

        public override string ToString() => Hien;
    }

    /// <summary>
    /// Bảng kiểu nối SỬA NGAY TRONG hộp thoại Đổi kiểu ống gió (anh 21/11: "đưa bảng quy định vào hộp thoại đầu tiên", gọn, ít chữ).
    /// Mỗi mốc cạnh lớn nhập MỘT lần, dùng chung cho 2 dòng liền nhau (<see cref="BangKieuOng.NoiLienMoc"/>) → không thể hở / chồng như bảng
    /// 0–600 / 601–2500 cũ của anh. Chỉ các cột lệnh dùng: cạnh lớn, kiểu, Duct Type, mặt bích (dài đốt giữ nguyên trong bảng cho việc chia ống).
    /// Lỗi hiện ngay trong ô (đỏ = dự án không có / lỗi chặn, vàng = chưa chọn) + vài chữ tóm tắt dưới bảng.
    /// </summary>
    internal sealed class BangKieuNoiSua
    {
        sealed class Hang
        {
            public DongKieuOng Dong;
            public TextBlock NhanTu, VoHan;
            public TextBox ODen;
            public ComboBox Kieu, Type, Bich;
            /// <summary>Ô dài đốt (chỉ hiện ở vùng Chia đốt, cùng cột với Duct Type).</summary>
            public TextBox ODaiDot;
            /// <summary>Chữ lỗi khi ô mốc gõ không đọc được (null = không lỗi).</summary>
            public string LoiNhap, LoiDaiDot;
        }

        bool _cheDoChia;
        TextBlock _nhanCot2;

        /// <summary>
        /// Vùng Chia đốt (anh 21/11: một hộp thoại, 2 vùng ở đỉnh): cột thứ 3 là DÀI ĐỐT thay cho Duct Type, kiểm dài đốt + mặt bích;
        /// vùng Đổi kiểu: Duct Type + mặt bích. Cùng MỘT bảng — sửa ở vùng nào cũng lưu chung.
        /// </summary>
        public bool CheDoChia
        {
            get => _cheDoChia;
            set
            {
                if (_cheDoChia == value) return;
                _cheDoChia = value;
                ApCheDo();
                KiemLai();
            }
        }

        void ApCheDo()
        {
            if (_nhanCot2 != null) _nhanCot2.Text = _cheDoChia ? "Dài đốt" : "Duct Type";
            foreach (var h in _hang)
            {
                h.Type.Visibility = _cheDoChia ? Visibility.Collapsed : Visibility.Visible;
                h.ODaiDot.Visibility = _cheDoChia ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        const string KhThemNua = "";   // ⋯
        static readonly Regex RxNghin = new Regex(@"^\d{1,3}([.,]\d{3})+$", RegexOptions.CultureInvariant);

        readonly FrameworkElement _chua;
        readonly BangMau _m;
        readonly List<string> _types, _bich;
        readonly HashSet<string> _coType, _coBich;
        readonly Func<BangKieuOng, string> _luuMacDinh;
        readonly List<DongKieuOng> _dong;
        readonly double _daiDotTron;
        readonly string _moiNoiTron, _goc;
        readonly List<Hang> _hang = new List<Hang>();
        readonly Grid _luoi = new Grid();
        readonly DataTemplate _mauMuc, _mauKieu;
        readonly DockPanel _dongChan, _dongKiem, _dongGhi;
        readonly TextBlock _chuChan, _chuKiem, _chuGhi;
        readonly StackPanel _nutThem;
        readonly List<string> _ghiChu = new List<string>();
        bool _ghiChuLoi;
        List<string> _chan = new List<string>(), _kiem = new List<string>();

        /// <summary>Sau mọi thay đổi (cửa sổ vẽ lại ánh màu, dòng cảm xúc, chữ nút chạy).</summary>
        public event Action DaDoi;

        /// <summary>Tiêu đề mục + nút, thẻ bảng, các dòng báo.</summary>
        public FrameworkElement Goc { get; }

        public Muc TrangThai { get; private set; } = Muc.Xong;
        public bool CoLoiChan => _chan.Count > 0;
        public int SoCanSua => _kiem.Count;

        /// <summary>Bảng đang hiện khác bảng đã lưu (kể cả do nối liền mốc / tự gợi ý lúc mở) → bấm chạy phải lưu.</summary>
        public bool DaSua => ChuoiBang(_dong) != _goc;

        public string CamXuc => TrangThai == Muc.KhongLam ? "Bảng có lỗi chặn — sửa ô đỏ rồi chạy"
                              : TrangThai == Muc.CanKiem ? "Có " + _kiem.Count + " lưu ý · vẫn chạy được"
                              : "Bảng kiểu nối ổn — sẵn sàng chạy";

        /// <summary>Bộ thử: ô dài đốt dòng i.</summary>
        internal TextBox ODaiDot(int i) => _hang[i].ODaiDot;

        /// <summary>Bộ thử: mọi chữ báo đang hiện.</summary>
        internal string VanDeChu => string.Join(" | ", _chan.Concat(_kiem).Concat(_ghiChu));

        /// <param name="ghiChuDau">Câu ghi chú lúc mở (nguồn bảng chưa lưu cho dự án, tệp hỏng…).</param>
        /// <param name="tuGoiY">Bảng chưa phải của dự án → tự điền type đoán theo tên (chỉ khi đúng 1 type hợp).</param>
        public BangKieuNoiSua(FrameworkElement chua, BangMau m, BangKieuOng bang, List<string> types, List<string> bich,
                              Func<BangKieuOng, string> luuMacDinh, IEnumerable<string> ghiChuDau, bool tuGoiY)
        {
            _chua = chua;
            _m = m;
            _luuMacDinh = luuMacDinh;
            _types = Gon(types);
            _bich = Gon(bich);
            _coType = new HashSet<string>(_types, StringComparer.Ordinal);
            _coBich = new HashSet<string>(_bich, StringComparer.Ordinal);

            var b = Sao(bang ?? BangKieuOng.MacDinh());
            _goc = ChuoiBang(b.Dong);
            _daiDotTron = b.DaiDotOngTron;
            _moiNoiTron = b.MoiNoiOngTron;
            b.ChuanHoa();
            var noi = b.NoiLienMoc();
            _dong = b.Dong;
            if (ghiChuDau != null) _ghiChu.AddRange(ghiChuDau.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (noi.Count > 0) _ghiChu.Add("Đã nối liền mốc: " + string.Join(" ", noi));
            if (tuGoiY)
            {
                var g = GoiYType();
                if (g != null) _ghiChu.Add(g);
            }

            _mauMuc = TaoMauMuc();
            _mauKieu = TaoMauKieu();

            // tiêu đề mục + nút (ít dùng cất sau "⋯")
            var tieuDe = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var nut = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _nutThem = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
            _nutThem.Children.Add(NutVien("Mặc định X-MEP", GiaoDien.KhLamMoi, "Đưa bảng về mặc định X-MEP: < 600 C · 600–2500 TDC · ≥ 2500 V (type đoán theo tên).", MacDinh));
            _nutThem.Children.Add(NutVien("Lưu làm mặc định", GiaoDien.KhLuu, "Lưu bảng này làm mặc định cho MỌI dự án (dự án chưa có bảng riêng sẽ mở bảng này).", LuuMacDinh));
            nut.Children.Add(_nutThem);
            nut.Children.Add(NutVien("Thêm", GiaoDien.KhThem, "Thêm dòng cuối — sửa mốc vừa tạo ngay sau đó.", Them));
            nut.Children.Add(NutVien("Gợi ý type", GiaoDien.KhGoiY, "Điền Duct Type còn trống / dự án không có, đoán theo tên (chỉ điền khi có đúng 1 type hợp).", BamGoiY));
            nut.Children.Add(NutVien(null, KhThemNua, "Thêm: mặc định X-MEP, lưu làm mặc định cho mọi dự án.",
                () => _nutThem.Visibility = _nutThem.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible));
            DockPanel.SetDock(nut, Dock.Right);
            tieuDe.Children.Add(nut);
            var tenMuc = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tenMuc.Children.Add(GiaoDien.Chu("Bảng kiểu nối", 13.5, _m.Chu, dam: true, xuongDong: false));
            var phu = GiaoDien.Chu("theo cạnh lớn, mm", 12, _m.ChuMo, xuongDong: false);
            phu.Margin = new Thickness(8, 1, 0, 0);
            phu.VerticalAlignment = VerticalAlignment.Center;
            tenMuc.Children.Add(phu);
            tieuDe.Children.Add(tenMuc);

            // lưới: cạnh lớn | kiểu | Duct Type | mặt bích | xoá
            foreach (var w in new[] { new GridLength(138), new GridLength(92), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(34) })
                _luoi.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var the = GiaoDien.The(_m, _luoi, new Thickness(14, 6, 8, 8));
            the.CornerRadius = new CornerRadius(14);

            var (_, chuDo, _) = _m.TheoMuc(Muc.KhongLam);
            var (_, chuVang, _) = _m.TheoMuc(Muc.CanKiem);
            _dongChan = DongBao(GiaoDien.KhCam, chuDo, out _chuChan);
            _dongKiem = DongBao(GiaoDien.KhCanhBao, chuVang, out _chuKiem);
            _dongGhi = DongBao(GiaoDien.KhThongTin, _m.ChuPhu, out _chuGhi);

            var goc = new StackPanel();
            goc.Children.Add(tieuDe);
            goc.Children.Add(the);
            goc.Children.Add(_dongChan);
            goc.Children.Add(_dongKiem);
            goc.Children.Add(_dongGhi);
            Goc = goc;

            DungLai();
            KiemLai(false);
        }

        // ================= dữ liệu =================

        static List<string> Gon(List<string> ds) => (ds ?? new List<string>()).Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToList();

        static DongKieuOng SaoDong(DongKieuOng d) => new DongKieuOng { Tu = d.Tu, Den = d.Den, Kieu = d.Kieu, DuctType = d.DuctType, MoiNoi = d.MoiNoi, DaiDot = d.DaiDot };

        static BangKieuOng Sao(BangKieuOng b)
        {
            var s = new BangKieuOng { DaiDotOngTron = b.DaiDotOngTron, MoiNoiOngTron = b.MoiNoiOngTron };
            s.Dong.AddRange((b.Dong ?? new List<DongKieuOng>()).Select(SaoDong));
            return s;
        }

        static string ChuoiBang(IEnumerable<DongKieuOng> ds)
            => string.Join("|", ds.Select(d => So(d.Tu) + ";" + So(d.Den) + ";" + d.Kieu + ";" + d.DuctType + ";" + d.MoiNoi + ";" + So(d.DaiDot)));

        static string So(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Bảng đang hiện (bản sao — dài đốt / ống tròn giữ nguyên như bảng gốc).</summary>
        public BangKieuOng Tao()
        {
            var b = new BangKieuOng { DaiDotOngTron = _daiDotTron, MoiNoiOngTron = _moiNoiTron };
            b.Dong.AddRange(_dong.Select(SaoDong));
            return b;
        }

        /// <summary>Đọc "1.180" / "1,180" kiểu Việt là 1180 (mốc mm không ai gõ lẻ 3 chữ số); "600,5" là 600.5.</summary>
        internal static bool DocSo(string s, out double v)
        {
            s = (s ?? "").Trim().Replace(" ", "");
            s = RxNghin.IsMatch(s) ? s.Replace(".", "").Replace(",", "") : s.Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        // ================= dựng lưới =================

        void DungLai()
        {
            _luoi.Children.Clear();
            _luoi.RowDefinitions.Clear();
            _hang.Clear();
            _luoi.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            var nhanCanh = Nhan("Cạnh lớn", 0);
            nhanCanh.ToolTip = "Cạnh lớn max(W, H). Mỗi mốc dùng chung cho 2 dòng liền nhau: dòng trên tới DƯỚI mốc, dòng dưới từ mốc trở lên.";
            Nhan("Kiểu", 1);
            _nhanCot2 = Nhan(_cheDoChia ? "Dài đốt" : "Duct Type", 2);
            Nhan("Mặt bích", 3);

            for (int i = 0; i < _dong.Count; i++)
            {
                _luoi.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
                var h = new Hang { Dong = _dong[i] };
                int hang = i + 1;

                // cạnh lớn: nhãn mốc dưới (lấy từ dòng trên) + ô mốc trên
                var canh = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                h.NhanTu = GiaoDien.Chu("", 12.5, _m.Chu, xuongDong: false);
                h.NhanTu.VerticalAlignment = VerticalAlignment.Center;
                h.NhanTu.Margin = new Thickness(0, 0, 6, 0);
                var o = new Grid { Width = 66 };
                h.ODen = new TextBox { Text = h.Dong.Den > 0 ? So(h.Dong.Den) : "", HorizontalContentAlignment = HorizontalAlignment.Center, FontSize = 12.5 };
                h.VoHan = new TextBlock { Text = "∞", Foreground = _m.ChuMo, FontSize = 14, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                o.Children.Add(h.ODen);
                o.Children.Add(h.VoHan);
                canh.Children.Add(h.NhanTu);
                canh.Children.Add(o);
                var hh = h;
                h.ODen.LostKeyboardFocus += (s, e) => AnToan("nhập mốc", () => GhiMoc(hh));
                h.ODen.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; AnToan("nhập mốc", () => GhiMoc(hh)); } };
                h.ODen.TextChanged += (s, e) => hh.VoHan.Visibility = LaCuoi(hh) && hh.ODen.Text.Trim().Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Dat(canh, hang, 0);

                // kiểu: chip màu (C xanh ngọc · TDC cam · V tím), viền chỉ hiện khi rê chuột
                var cacKieu = BangKieuOng.CacKieu.ToList();
                if (!cacKieu.Contains(h.Dong.Kieu)) cacKieu.Add(h.Dong.Kieu);
                h.Kieu = new ComboBox
                {
                    ItemsSource = cacKieu, ItemTemplate = _mauKieu, Width = 84, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                };
                h.Kieu.SelectedItem = h.Dong.Kieu;
                h.Kieu.SelectionChanged += (s, e) => AnToan("đổi kiểu", () => DoiKieu(hh));
                Dat(h.Kieu, hang, 1);

                h.Type = OChon(MucType(h.Dong.DuctType), h.Dong.DuctType);
                h.Type.SelectionChanged += (s, e) => AnToan("chọn type", () => { hh.Dong.DuctType = (hh.Type.SelectedItem as MucChon)?.Ten ?? ""; KiemLai(); });
                Dat(h.Type, hang, 2);
                // dài đốt: cùng cột với Duct Type, chỉ hiện ở vùng Chia đốt
                h.ODaiDot = new TextBox
                {
                    Text = h.Dong.DaiDot > 0 ? So(h.Dong.DaiDot) : "", Width = 96, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Center, FontSize = 12.5,
                    ToolTip = "C và TDC: phủ bì tính đến tâm mối nối. V: dài thân ống.",
                };
                h.ODaiDot.LostKeyboardFocus += (s, e) => AnToan("nhập dài đốt", () => GhiDaiDot(hh));
                h.ODaiDot.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; AnToan("nhập dài đốt", () => GhiDaiDot(hh)); } };
                Dat(h.ODaiDot, hang, 2);
                h.Type.Visibility = _cheDoChia ? Visibility.Collapsed : Visibility.Visible;
                h.ODaiDot.Visibility = _cheDoChia ? Visibility.Visible : Visibility.Collapsed;
                h.Bich = OChon(MucBich(h.Dong.MoiNoi), h.Dong.MoiNoi);
                h.Bich.SelectionChanged += (s, e) => AnToan("chọn mặt bích", () => { hh.Dong.MoiNoi = (hh.Bich.SelectedItem as MucChon)?.Ten ?? ""; KiemLai(); });
                Dat(h.Bich, hang, 3);

                var xoa = new Button { Style = (Style)_chua.FindResource("NutKhung"), Content = GiaoDien.KhXoa, ToolTip = "Xoá dòng (dòng trên nhận phần cỡ của nó)", Width = 28, Height = 28, FontSize = 12 };
                xoa.Visibility = _dong.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                int chiSo = i;
                xoa.Click += (s, e) => AnToan("xoá dòng", () => Xoa(chiSo));
                Dat(xoa, hang, 4);
                _hang.Add(h);
            }
            CapNhatNhan();
        }

        TextBlock Nhan(string chu, int cot)
        {
            var t = GiaoDien.Chu(chu, 11.5, _m.ChuMo, xuongDong: false);
            t.VerticalAlignment = VerticalAlignment.Center;
            Dat(t, 0, cot);
            return t;
        }

        void Dat(UIElement e, int hang, int cot)
        {
            Grid.SetRow(e, hang);
            Grid.SetColumn(e, cot);
            _luoi.Children.Add(e);
        }

        bool LaCuoi(Hang h) => _hang.Count > 0 && ReferenceEquals(_hang[_hang.Count - 1], h);

        ComboBox OChon(List<MucChon> ds, string ten)
        {
            var cb = new ComboBox { ItemsSource = ds, ItemTemplate = _mauMuc, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            cb.SelectedItem = ds.FirstOrDefault(x => x.Ten == (ten ?? "")) ?? ds[0];
            return cb;
        }

        List<MucChon> MucType(string dangCo)
        {
            var ds = new List<MucChon> { new MucChon("", "Chưa chọn", false, true) };
            if (!string.IsNullOrWhiteSpace(dangCo) && !_coType.Contains(dangCo)) ds.Add(new MucChon(dangCo, dangCo + " (không có)", true, false));
            ds.AddRange(_types.Select(t => new MucChon(t, t, false, false)));
            return ds;
        }

        List<MucChon> MucBich(string dangCo)
        {
            var ds = new List<MucChon> { new MucChon("", "Không chèn", false, true) };
            if (!string.IsNullOrWhiteSpace(dangCo) && !_coBich.Contains(dangCo)) ds.Add(new MucChon(dangCo, dangCo + " (không có)", true, false));
            ds.AddRange(_bich.Select(t => new MucChon(t, t, false, false)));
            return ds;
        }

        /// <summary>Nhãn mốc dưới: dòng đầu "&lt;", dòng giữa "600 –", dòng cuối trống mốc "≥ 2500" (+ ∞ trong ô).</summary>
        void CapNhatNhan()
        {
            int n = _hang.Count;
            for (int i = 0; i < n; i++)
            {
                var h = _hang[i];
                bool cuoi = i == n - 1, trong = h.ODen.Text.Trim().Length == 0;
                h.NhanTu.Text = i == 0 ? (cuoi && trong ? "Mọi cỡ" : "<") : (cuoi && trong ? "≥ " + So(h.Dong.Tu) : So(h.Dong.Tu) + " –");
                h.VoHan.Visibility = cuoi && trong ? Visibility.Visible : Visibility.Collapsed;
                h.ODen.ToolTip = cuoi ? "Mốc trên của dòng cuối (không tính mốc này). Để trống = không giới hạn."
                                      : "Mốc chuyển sang dòng dưới: dòng này tới DƯỚI mốc, dòng dưới từ mốc trở lên.";
            }
        }

        // ================= sửa =================

        /// <summary>Đọc ô mốc vào bảng (không vẽ lại). Mốc dòng này cũng là mốc dưới của dòng sau.</summary>
        void DocMoc(Hang h)
        {
            int i = _hang.IndexOf(h);
            if (i < 0) return;
            bool cuoi = i == _hang.Count - 1;
            var s = h.ODen.Text.Trim();
            h.LoiNhap = null;
            if (s.Length == 0)
            {
                if (cuoi) h.Dong.Den = 0;
                else h.LoiNhap = "nhập mốc";
            }
            else if (!DocSo(s, out var v)) h.LoiNhap = "mốc \"" + s + "\" không phải số";
            else
            {
                h.Dong.Den = v;
                if (!cuoi) _hang[i + 1].Dong.Tu = v;
                var chuan = So(v);
                if (h.ODen.Text != chuan) h.ODen.Text = chuan;   // "1.180" → "1180"
            }
        }

        void GhiMoc(Hang h)
        {
            DocMoc(h);
            CapNhatNhan();
            KiemLai();
        }

        /// <summary>Đọc ô dài đốt vào bảng (không vẽ lại).</summary>
        void DocDaiDot(Hang h)
        {
            var s = h.ODaiDot.Text.Trim();
            h.LoiDaiDot = null;
            if (s.Length == 0) { h.LoiDaiDot = "nhập dài đốt"; return; }
            if (!DocSo(s, out var v) || v <= 0) { h.LoiDaiDot = "dài đốt \"" + s + "\" không hợp lệ"; return; }
            h.Dong.DaiDot = v;
            var chuan = So(v);
            if (h.ODaiDot.Text != chuan) h.ODaiDot.Text = chuan;
        }

        void GhiDaiDot(Hang h)
        {
            DocDaiDot(h);
            KiemLai();
        }

        /// <summary>Đọc hết các ô mốc + dài đốt (trước khi chạy / lưu / thêm / xoá — ô đang gõ chưa mất tiêu điểm).</summary>
        internal void GhiHet()
        {
            foreach (var h in _hang.ToList()) { DocMoc(h); DocDaiDot(h); }
            CapNhatNhan();
            KiemLai();
        }

        void DoiKieu(Hang h)
        {
            var k = h.Kieu.SelectedItem as string;
            if (k == null || k == h.Dong.Kieu) return;
            // dài đốt đang là giá trị ban đầu của kiểu cũ thì theo kiểu mới (cột dài đốt không hiện ở đây — cho việc chia ống)
            if (h.Dong.DaiDot == BangKieuOng.DaiDotBanDau(h.Dong.Kieu))
            {
                h.Dong.DaiDot = BangKieuOng.DaiDotBanDau(k);
                h.ODaiDot.Text = So(h.Dong.DaiDot);
            }
            h.Dong.Kieu = k;
            KiemLai();
        }

        void Them()
        {
            GhiHet();
            if (_dong.Count == 0) _dong.Add(new DongKieuOng { Tu = 0, Den = 0, Kieu = "C", DaiDot = BangKieuOng.DaiDotBanDau("C") });
            else
            {
                var cuoi = _dong[_dong.Count - 1];
                double moc = cuoi.Den > cuoi.Tu ? cuoi.Den : (cuoi.Tu > 0 ? cuoi.Tu + 1000 : 600);
                cuoi.Den = moc;
                var k = cuoi.Kieu == "C" ? "TDC" : "V";
                var uv = DoiKieuOngLuat.UngVienTheoKieu(k, _types);
                _dong.Add(new DongKieuOng { Tu = moc, Den = 0, Kieu = k, DaiDot = BangKieuOng.DaiDotBanDau(k), DuctType = uv.Count == 1 ? uv[0] : "" });
            }
            NhanGhi("Đã thêm dòng — sửa mốc vừa tạo nếu cần.");
            DungLai();
            KiemLai();
            if (_hang.Count >= 2)
            {
                var o = _hang[_hang.Count - 2].ODen;
                o.Focus();
                o.SelectAll();
                // hộp thoại có thân cuộn (soát 23/11 #23): dòng mới / ô vừa nhảy tới cuộn vào tầm nhìn
                o.BringIntoView();
            }
        }

        void Xoa(int i)
        {
            GhiHet();
            if (i < 0 || i >= _dong.Count) return;
            var bo = _dong[i];
            if (i > 0) _dong[i - 1].Den = bo.Den;          // dòng trên nhận phần cỡ của dòng bị xoá
            else if (_dong.Count > 1) _dong[1].Tu = 0;
            _dong.RemoveAt(i);
            NhanGhi("Đã xoá dòng " + bo.Kieu + (i > 0 ? " — dòng " + _dong[i - 1].Kieu + " nhận phần cỡ của nó." : "."));
            DungLai();
            KiemLai();
        }

        void BamGoiY()
        {
            GhiHet();
            NhanGhi(GoiYType() ?? "Không có gợi ý mới (type đang chọn đều có trong dự án, hoặc tên không đoán được kiểu).");
            DungLai();
            KiemLai();
        }

        /// <summary>Điền type theo tên (luật lõi: chỉ khi đúng 1 ứng viên). Trả câu ngắn đã làm gì; null = không có gì mới.</summary>
        string GoiYType()
        {
            var b = Tao();
            DoiKieuOngLuat.GoiYChoDongTrong(b, _types);
            var dien = new List<string>();
            var nhieu = new List<string>();
            for (int i = 0; i < _dong.Count && i < b.Dong.Count; i++)
            {
                var moi = b.Dong[i].DuctType ?? "";
                if (moi != _dong[i].DuctType)
                {
                    _dong[i].DuctType = moi;
                    dien.Add(_dong[i].Kieu + " → " + moi);
                }
                else if (string.IsNullOrWhiteSpace(moi) || !_coType.Contains(moi))
                {
                    int uv = DoiKieuOngLuat.UngVienTheoKieu(_dong[i].Kieu, _types).Count;
                    if (uv > 1) nhieu.Add(_dong[i].Kieu + ": " + uv + " type hợp, chọn tay");
                }
            }
            if (dien.Count == 0 && nhieu.Count == 0) return null;
            return (dien.Count > 0 ? "Đã điền type theo tên: " + string.Join(", ", dien) + "." : "")
                   + (nhieu.Count > 0 ? (dien.Count > 0 ? " " : "") + string.Join("; ", nhieu) + "." : "");
        }

        void MacDinh()
        {
            GhiHet();
            var b = BangKieuOng.MacDinh();
            b.ChuanHoa();
            _dong.Clear();
            _dong.AddRange(b.Dong);
            var g = GoiYType();
            NhanGhi("Đã đưa về mặc định X-MEP" + (g != null ? ". " + g : "."));
            DungLai();
            KiemLai();
        }

        void LuuMacDinh()
        {
            GhiHet();
            if (CoLoiChan) { NhanGhi("Bảng còn lỗi chặn — sửa rồi mới lưu làm mặc định.", true); KiemLai(); return; }
            if (_luuMacDinh == null) return;
            var b = Tao();
            b.ChuanHoa();
            try
            {
                var tep = _luuMacDinh(b);
                NhanGhi("Đã lưu làm mặc định cho mọi dự án (" + System.IO.Path.GetFileName(tep ?? "") + ").");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                NhatKy.Loi("Lưu bảng kiểu nối làm mặc định", ex);
                NhanGhi("Không lưu được: " + ex.Message, true);
            }
            KiemLai();
        }

        /// <summary>Thay dòng ghi chú (thông tin / lỗi lưu) dưới bảng.</summary>
        internal void NhanGhi(string chu, bool loi = false)
        {
            _ghiChu.Clear();
            if (!string.IsNullOrWhiteSpace(chu)) _ghiChu.Add(chu);
            _ghiChuLoi = loi;
        }

        /// <summary>Bấm chạy khi còn lỗi chặn: đưa con trỏ tới ô lỗi đầu tiên + nháy dòng lỗi.</summary>
        internal void NhayLoi()
        {
            var h = _hang.FirstOrDefault(x => x.LoiNhap != null || (x.Dong.Den > 0 && x.Dong.Den <= x.Dong.Tu));
            if (h != null) { h.ODen.Focus(); h.ODen.SelectAll(); h.ODen.BringIntoView(); }
            _dongChan.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(240)) { RepeatBehavior = new RepeatBehavior(3) });
        }

        // ================= kiểm + tô ô =================

        void KiemLai(bool baoDoi = true)
        {
            var chan = new List<string>();
            var kiem = new List<string>();
            int n = _hang.Count;
            if (n == 0) chan.Add("Bảng trống — bấm Thêm");
            var demKieu = _dong.GroupBy(d => d.Kieu ?? "").ToDictionary(g => g.Key, g => g.Count());
            for (int i = 0; i < n; i++)
            {
                var h = _hang[i];
                var d = h.Dong;
                var ten = TenDong(i, demKieu);
                bool loiMoc = false;
                if (h.LoiNhap != null) { chan.Add(ten + ": " + h.LoiNhap); loiMoc = true; }
                else if (d.Den > 0 && d.Den <= d.Tu) { chan.Add(ten + ": mốc phải lớn hơn " + So(d.Tu)); loiMoc = true; }
                if (Array.IndexOf(BangKieuOng.CacKieu, d.Kieu) < 0) chan.Add(ten + ": kiểu \"" + d.Kieu + "\" lạ — chọn C / TDC / V");
                bool typeTrong = string.IsNullOrWhiteSpace(d.DuctType), typeThieu = !typeTrong && !_coType.Contains(d.DuctType);
                bool bichTrong = string.IsNullOrWhiteSpace(d.MoiNoi), bichThieu = !bichTrong && !_coBich.Contains(d.MoiNoi);
                bool loiDot = false, dotLa = false;
                if (_cheDoChia)
                {
                    // vùng Chia đốt: dài đốt + mặt bích mới là thứ lệnh dùng (Duct Type chỉ để lấy bích khi cột Mặt bích trống)
                    if (h.LoiDaiDot != null) { chan.Add(ten + ": " + h.LoiDaiDot); loiDot = true; }
                    else if (d.DaiDot <= 0) { chan.Add(ten + ": nhập dài đốt"); loiDot = true; }
                    else if (d.DaiDot < BangKieuOng.DaiDotNhoNhat || d.DaiDot > BangKieuOng.DaiDotLonNhat) { kiem.Add(ten + ": dài đốt " + So(d.DaiDot) + " bất thường"); dotLa = true; }
                    if (bichThieu) kiem.Add(ten + ": dự án không có mặt bích này");
                    else if (bichTrong && (typeTrong || typeThieu)) kiem.Add(ten + ": chưa chọn mặt bích");
                }
                else
                {
                    if (typeTrong) kiem.Add(ten + ": chưa chọn type");
                    else if (typeThieu) kiem.Add(ten + ": dự án không có type này");
                    if (bichThieu) kiem.Add(ten + ": dự án không có mặt bích này");
                }
                To(h.ODen, loiMoc ? Muc.KhongLam : (Muc?)null);
                To(h.Type, typeThieu ? Muc.KhongLam : typeTrong ? Muc.CanKiem : (Muc?)null);
                To(h.ODaiDot, loiDot ? Muc.KhongLam : dotLa ? Muc.CanKiem : (Muc?)null);
                To(h.Bich, bichThieu ? Muc.KhongLam : _cheDoChia && bichTrong && (typeTrong || typeThieu) ? Muc.CanKiem : (Muc?)null, mo: bichTrong);
            }
            if (n > 0)
            {
                var cuoi = _dong[n - 1];
                if (cuoi.Den > cuoi.Tu && _hang[n - 1].LoiNhap == null) kiem.Add("Trên " + So(cuoi.Den) + " mm giữ nguyên kiểu hiện tại");
            }
            // lưới an toàn: lõi còn thấy lỗi chặn mà các dòng trên chưa nêu → hiện nguyên câu của lõi
            if (chan.Count == 0) chan.AddRange(Tao().KiemTraDayDu().Where(v => v.Chan).Select(v => v.MoTa));
            _chan = chan;
            _kiem = kiem;
            TrangThai = chan.Count > 0 ? Muc.KhongLam : kiem.Count > 0 ? Muc.CanKiem : Muc.Xong;
            HienDong(_dongChan, _chuChan, chan);
            HienDong(_dongKiem, _chuKiem, kiem);
            HienDong(_dongGhi, _chuGhi, _ghiChu);
            var (_, chuDo, _) = _m.TheoMuc(Muc.KhongLam);
            _chuGhi.Foreground = _ghiChuLoi ? chuDo : _m.ChuPhu;
            if (baoDoi) DaDoi?.Invoke();
        }

        /// <summary>"Dòng TDC" khi kiểu là duy nhất trong bảng, ngược lại "Dòng 2 (TDC)".</summary>
        string TenDong(int i, Dictionary<string, int> demKieu)
        {
            var k = _dong[i].Kieu ?? "";
            return k.Length > 0 && demKieu.TryGetValue(k, out var c) && c == 1 ? "Dòng " + k : "Dòng " + (i + 1) + " (" + k + ")";
        }

        static void HienDong(DockPanel dong, TextBlock chu, List<string> ds)
        {
            chu.Text = string.Join(" · ", ds);
            dong.Visibility = ds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Tô ô theo mức: đỏ dịu = lỗi / dự án không có, vàng dịu = chưa chọn; null = kiểu thường (mo = chữ mờ cho "Không chèn").</summary>
        void To(Control c, Muc? muc, bool mo = false)
        {
            if (muc == null)
            {
                c.ClearValue(Control.BackgroundProperty);
                c.ClearValue(Control.BorderBrushProperty);
                if (mo) c.Foreground = _m.ChuMo;
                else c.ClearValue(Control.ForegroundProperty);
                return;
            }
            var (nen, chu, vach) = _m.TheoMuc(muc.Value);
            c.Background = nen;
            c.BorderBrush = vach;
            c.Foreground = chu;
        }

        DockPanel DongBao(string kh, Brush mau, out TextBlock chu)
        {
            var dp = new DockPanel { Margin = new Thickness(4, 8, 0, 0), Visibility = Visibility.Collapsed };
            var k = GiaoDien.KyHieu(kh, 12.5, mau);
            k.Margin = new Thickness(0, 1, 8, 0);
            k.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(k, Dock.Left);
            dp.Children.Add(k);
            chu = GiaoDien.Chu("", 12.5, mau);
            dp.Children.Add(chu);
            return dp;
        }

        Button NutVien(string chu, string kh, string goiY, Action bam)
        {
            Button b;
            if (chu == null)
                b = new Button { Style = (Style)_chua.FindResource("NutMem"), Content = new TextBlock { Text = kh, FontFamily = GiaoDien.ChuKyHieu, FontSize = 12, VerticalAlignment = VerticalAlignment.Center } };
            else b = GiaoDien.Nut(_chua, chu, kh, "NutMem");
            b.Padding = chu == null ? new Thickness(10, 4, 10, 4) : new Thickness(11, 3, 13, 3);
            b.FontSize = 12;
            b.Margin = new Thickness(6, 0, 0, 0);
            b.ToolTip = goiY;
            b.Click += (s, e) => AnToan(chu ?? "thêm lựa chọn", bam);
            return b;
        }

        /// <summary>Lỗi trong sự kiện giao diện không lọt ra dispatcher của Revit: ghi nhật ký + hiện ở dòng ghi chú.</summary>
        void AnToan(string viec, Action lam)
        {
            try { lam(); }
            catch (Exception ex)
            {
                NhatKy.Loi("Bảng kiểu nối: " + viec, ex);
                try { NhanGhi("Lỗi khi " + viec + ": " + ex.Message + " (chi tiết: " + NhatKy.TepLoi + ")", true); KiemLai(); }
                catch (Exception ex2) { NhatKy.Loi("Bảng kiểu nối: hiện lỗi", ex2); }
            }
        }

        // ================= mẫu hiện mục =================

        DataTemplate TaoMauMuc()
        {
            var (_, chuDo, _) = _m.TheoMuc(Muc.KhongLam);
            var x = "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
                  + "<TextBlock x:Name='t' Text='{Binding Hien}' TextTrimming='CharacterEllipsis'/>"
                  + "<DataTemplate.Triggers>"
                  + "<DataTrigger Binding='{Binding Thieu}' Value='True'><Setter TargetName='t' Property='Foreground' Value='" + Hex(chuDo) + "'/></DataTrigger>"
                  + "<DataTrigger Binding='{Binding Trong}' Value='True'><Setter TargetName='t' Property='FontStyle' Value='Italic'/></DataTrigger>"
                  + "</DataTemplate.Triggers></DataTemplate>";
            return (DataTemplate)XamlReader.Parse(x);
        }

        DataTemplate TaoMauKieu()
        {
            bool t = _m.Toi;
            string cNen = t ? "#2634D399" : "#2610B981", cChu = t ? "#7EE2B8" : "#0F7A55";
            string tNen = t ? "#2EF08A2E" : "#26E07A1F", tChu = t ? "#FDBA74" : "#9A4A0B";
            string vNen = t ? "#2EA78BFA" : "#268B5CF6", vChu = t ? "#C4B5FD" : "#5B3FC4";
            var x = "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
                  + "<Border x:Name='b' CornerRadius='6' Padding='9,1,9,2' HorizontalAlignment='Left' Background='" + cNen + "'>"
                  + "<TextBlock x:Name='t' Text='{Binding}' FontWeight='SemiBold' Foreground='" + cChu + "'/></Border>"
                  + "<DataTemplate.Triggers>"
                  + "<DataTrigger Binding='{Binding}' Value='TDC'><Setter TargetName='b' Property='Background' Value='" + tNen + "'/><Setter TargetName='t' Property='Foreground' Value='" + tChu + "'/></DataTrigger>"
                  + "<DataTrigger Binding='{Binding}' Value='V'><Setter TargetName='b' Property='Background' Value='" + vNen + "'/><Setter TargetName='t' Property='Foreground' Value='" + vChu + "'/></DataTrigger>"
                  + "</DataTemplate.Triggers></DataTemplate>";
            return (DataTemplate)XamlReader.Parse(x);
        }

        static string Hex(Brush b) => b is SolidColorBrush s ? BangMau.Hex(s.Color) : "#FF77A8";

        // ================= móc cho bộ thử =================

        internal int SoDong => _hang.Count;
        internal ComboBox OType(int i) => _hang[i].Type;
        internal ComboBox OKieu(int i) => _hang[i].Kieu;
        internal string NhanCanh(int i) => _hang[i].NhanTu.Text + " " + (_hang[i].ODen.Text.Length > 0 ? _hang[i].ODen.Text : "∞");

        internal void ChonType(int i, string ten)
        {
            var cb = _hang[i].Type;
            cb.SelectedItem = ((IEnumerable<MucChon>)cb.ItemsSource).First(x => x.Ten == ten);
        }

        internal void NhapMoc(int i, string chu)
        {
            _hang[i].ODen.Text = chu;
            GhiMoc(_hang[i]);
        }

        internal void BamGoiYThu() => BamGoiY();
        internal void BamThemThu() => Them();
        internal void BamXoaThu(int i) => Xoa(i);
    }
}
