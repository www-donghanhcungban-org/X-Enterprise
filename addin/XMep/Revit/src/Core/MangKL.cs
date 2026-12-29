using System;
using System.Collections.Generic;
using XMEP.Core.HinhHoc;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>Hình tiết diện của một đầu nối / ống.</summary>
    public enum HinhCong { ChuNhat, Tron, Oval }

    /// <summary>
    /// Loại phần tử trong mạng ống gió để bốc KL (Revit → lõi ở ranh giới XMEP.Revit). Ống / phụ kiện đi tiếp; ống mềm, miệng gió, thiết bị là ĐIỂM
    /// DỪNG (không thành dòng tôn); mặt bích, nắp, phụ kiện ống (van, FD, tiêu âm, nối mềm) đi xuyên không ra dòng riêng.
    /// </summary>
    public enum LoaiNutKL
    {
        Ong,
        OngMem,
        Cut,
        Con,
        Tap,
        Te,
        Thap,
        Chac,
        Bich,
        Nap,
        LechTam,
        PhuKienKhac,
        PhuKienOng,
        MiengGio,
        ThietBi,
    }

    /// <summary>
    /// Một đầu nối vật lý (mm, toạ độ dự án). <see cref="Huong"/> hướng RA khỏi phần tử (BasisZ Revit); <see cref="TrucRong"/> = hướng cạnh
    /// <see cref="RongMm"/> (BasisX) — đầu nối chữ nhật. <see cref="LaThan"/>: đầu nối trên THÂN ống (chỗ tap gắn).
    /// </summary>
    public sealed class CongKL
    {
        public NutKL Chu { get; internal set; }
        public int So { get; internal set; }
        public Diem3 Goc { get; set; }
        public Diem3 Huong { get; set; }
        public Diem3 TrucRong { get; set; }
        public HinhCong Hinh { get; set; }
        public double RongMm { get; set; }
        public double CaoMm { get; set; }
        public double DuongKinhMm { get; set; }
        public bool LaThan { get; set; }
        /// <summary>Tiết diện ống chính mà cổng tap nối vào thân, kể cả khi ống nằm ngoài phạm vi bốc.</summary>
        public HinhCong? HinhOngChinh { get; set; }
        public double DuongKinhOngChinhMm { get; set; }
        /// <summary>Đầu nối đối tác trong mạng; null = hở hoặc nối ra phần tử ngoài phạm vi (<see cref="NgoaiPhamVi"/>).</summary>
        public CongKL Doi { get; set; }
        public bool NgoaiPhamVi { get; set; }
        // Nullable so a cropped graph with no physical evidence is not mistaken for an open end.
        public bool? HoVatLy { get; set; }
        public bool NapNgoaiPhamVi { get; set; }
        /// <summary>Nối ẢO (lõi tự dựng): cổ nhánh vẽ dừng sát mặt ống / hộp, không có tap — luật anh: vẫn G1 L200, trừ 200 ống cổ.</summary>
        public bool Ao { get; internal set; }
        /// <summary>Cổ nhánh ảo: ống cổ vẽ lấn vào trong hộp bao nhiêu mm (tính từ mặt hộp).</summary>
        public double LanMm { get; internal set; }
        /// <summary>
        /// Đầu chính của TAP RỜI ống (nằm sát mặt ống, chưa nối) mà lõi đã nối lại — cờ nằm trên mạng như <see cref="Ao"/> / <see cref="LanMm"/> để
        /// xếp lại bao nhiêu lần (bấm "Dọc trục" / "Lớn trước") vẫn còn Cần kiểm "Tap chưa nối vào ống" (soát 23/11 #14).
        /// </summary>
        public bool TapRoi { get; internal set; }

        public double DienTich => Hinh == HinhCong.Tron ? Math.PI * DuongKinhMm * DuongKinhMm / 4 : RongMm * CaoMm;
        public double CanhLon => Hinh == HinhCong.Tron ? DuongKinhMm : Math.Max(RongMm, CaoMm);
        public override string ToString() => (Chu?.Id.ToString() ?? "?") + "#" + So + (Hinh == HinhCong.Tron ? " Ø" + DuongKinhMm : " " + RongMm + "x" + CaoMm);
    }

    /// <summary>Một phần tử (ống / phụ kiện / điểm dừng) của mạng bốc KL.</summary>
    public sealed class NutKL
    {
        public long Id { get; set; }
        public string UniqueId { get; set; }
        public LoaiNutKL Loai { get; set; }
        public string Ho { get; set; }
        public string Kieu { get; set; }
        public List<CongKL> Cong { get; } = new List<CongKL>();
        /// <summary>Lớp bọc ghi cột R ("Cách nhiệt 25mm", "Tiêu âm 50mm", "EI60" — nhiều loại cách ", ").</summary>
        public string LopBoc { get; set; }
        public string TenHe { get; set; }
        public string VietTatHe { get; set; }
        public string VietTatLoaiHe { get; set; }
        /// <summary>Thiết bị: tên ghi tiêu đề mục (Mark / tên).</summary>
        public string TenThietBi { get; set; }
        /// <summary>Ống: hình + cỡ Revit (Width / Height / Diameter).</summary>
        public HinhCong HinhOng { get; set; }
        public double RongMm { get; set; }
        public double CaoMm { get; set; }
        public double DuongKinhMm { get; set; }

        public CongKL Them(CongKL c)
        {
            c.Chu = this;
            c.So = Cong.Count;
            Cong.Add(c);
            return c;
        }

        /// <summary>Chiều dài ống thực trong Revit, mm. 0 khi thiếu thông số.</summary>
        public double DaiOngMm { get; set; }
        /// <summary>Tổng nửa bề dày các mặt bích C/TDC ở hai đầu ống, đo theo đầu nối Revit.</summary>
        public double BuMatBichMm { get; set; }
        public double? DaiThanConMm { get; set; }
        public bool NgoaiPhamViVatTu { get; set; }
        public bool LaDung => Loai == LoaiNutKL.OngMem || Loai == LoaiNutKL.MiengGio || Loai == LoaiNutKL.ThietBi;
        public override string ToString() => Loai + " " + Id;
    }

    /// <summary>Nối 2 đầu nối (hai chiều).</summary>
    public static class NoiKL
    {
        public static void Noi(CongKL a, CongKL b)
        {
            a.Doi = b;
            b.Doi = a;
        }
    }
}
