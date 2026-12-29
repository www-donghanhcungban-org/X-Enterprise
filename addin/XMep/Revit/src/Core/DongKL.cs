using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using XMEP.Core.HinhHoc;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>
    /// Một dòng KL đúng khuôn sheet tuyến của file KL tổng (cột B, D–L, N, R, T, U — các cột tool được ghi). Cột A (STT), C (diễn giải), M, O–Q, S
    /// là công thức tràn của file mẫu: lõi chỉ TÍNH lại để hiện trong hộp thoại (<see cref="MoTa"/>) và để soát sau khi xuất (đọc lại phải trùng).
    /// </summary>
    public sealed class DongKL
    {
        /// <summary>Cột B: T, B, G, G1, G2, G3, C, C1, Z, CB, D, D1, D2, D3, D4 — "?" = chưa nhận ra (Excel báo "Dữ liệu không đúng").</summary>
        public string Ma { get; set; }
        public double? D { get; set; }
        public double? E { get; set; }
        public double? F { get; set; }
        public double? G { get; set; }
        public double? H { get; set; }
        public double? I { get; set; }
        public double? J { get; set; }
        public double? K { get; set; }
        public double? L { get; set; }
        public double N { get; set; } = 1;
        /// <summary>Cột R: lớp bọc / phụ kiện.</summary>
        public string R { get; set; }
        /// <summary>Cột T: kiểu lệch (đúng chữ bảng ĐK BỐC KL).</summary>
        public string T { get; set; }
        /// <summary>Cột U: ghi chú tay (nội bộ — chỉ hiện ở S với G / cút thu / C1).</summary>
        public string U { get; set; }
        /// <summary>Lý do Cần kiểm (null = không): dòng tô hồng 13551615, lý do ghi kèm U.</summary>
        public string CanKiem { get; set; }
        /// <summary>Id phần tử Revit của dòng (bấm dòng → chọn / zoom).</summary>
        public List<long> Ids { get; } = new List<long>();
        /// <summary>1 = trục chính, 2 = khối nhánh (kể cả nhánh con).</summary>
        public int Cap { get; set; } = 1;
        /// <summary>Khối nhánh cấp 2 (0 = trục chính) — hộp thoại tô dải màu theo khối.</summary>
        public int Khoi { get; set; }
        /// <summary>Đường nối liên tục trong bảng, kể cả các nhánh con dùng chung số khối.</summary>
        internal int DuongDi { get; set; }
        /// <summary>Dòng gom cuối mục (G3 cùng cỡ, nối ống tròn – ống mềm).</summary>
        public bool Gom { get; set; }
        public int Stt { get; set; }
        /// <summary>
        /// Ống cổ dừng sát mặt ống / hộp (nối ảo): số miệng đã trừ vào J — chữ nhật mỗi miệng <see cref="TuyChonKL.JTapAoMm"/> (G1), tròn mỗi miệng
        /// <see cref="TuyChonKL.JG3Mm"/> (G3). 0 = ống thường. Bộ thử soát J theo số này (không dò chữ trong U).
        /// </summary>
        public int SoMiengAo { get; set; }

        // ---- nội bộ cho hậu xử lý (gộp Zét, ống bù) ----
        internal LoaiNutKL? NguonLoai;
        internal bool CoTap;
        internal double DaiThatMm;
        internal Diem3 VaoGoc, VaoDong, RaGoc, RaHuong, PhapMatUon;
        internal double GocDo;

        public string MoTa => MoTaKL.MoTa(this);

        /// <summary>Diện tích cả dòng theo công thức O của mẫu bốc KL, gồm số lượng.</summary>
        public double? DienTichM2
        {
            get
            {
                double d = D ?? 0, e = E ?? 0, f = F ?? 0, g = G ?? 0, h = H ?? 0, i = I ?? 0, j = J ?? 0, k = K ?? 0, l = L ?? 0;
                double pi = Math.PI, a = f == 0 ? d : f, b = g == 0 ? e : g;
                double ngangTron = pi * k / 4;
                double Sq(double x) => x * x;
                double Thanh(double x, double y, double z) => (x + y) * Math.Sqrt(Sq(j) + Sq(z / 2));
                double Nhanh(double w, double cao) => (pi * (3 * w + d / 2) * (w + d / 2 + cao + e) - (cao + e) * (pi * 1.5 * w)) / 8;
                double? mm2;
                switch (Ma)
                {
                    case "T": mm2 = 2 * (d + e) * j; break;
                    case "B": mm2 = 2 * (d + e) * j + d * e; break;
                    case "G": case "G1": mm2 = Thanh(d, f, e - g) + Thanh(e, g, d - f); break;
                    case "G2": case "G3": mm2 = Thanh(d, ngangTron, e - ngangTron) + Thanh(e, ngangTron, d - ngangTron); break;
                    case "C": mm2 = pi * (4 * k + d + a) / 8 * (d + e + a + b) * l / 90; break;
                    case "C1": mm2 = (2 * ((h + a) * d + a * i) + e * (2 * h + a) + b * (2 * i + d)) * l / 90; break;
                    case "Z": mm2 = 2 * (d + e) * (e / 2 + 100 + Math.Sqrt(Sq(j - e / 2 - 100) + Sq(l))); break;
                    case "B1": mm2 = 2 * (d + e) * j + d * e + pi * 2 * k * 60; break;
                    case "CB": mm2 = 2 * (d + e) * (j - 1.5 * f) + Nhanh(f, g) + Nhanh(h, i); break;
                    case "B2": mm2 = (d + e) * j * 2 + d + e * 2 + 3.14 * k * 70 * l + (f + g) * 2 * 70 - f * g; break;
                    case "D": mm2 = pi * k * j; break;
                    case "D1": mm2 = 2 * pi * pi * d * k * l / 360 + pi * d * 60; break;
                    case "D2": mm2 = pi * (k / 2 + l / 2) * Math.Sqrt(Sq(j) + Sq((k - l) / 2)) + pi * k * 60; break;
                    case "D3": mm2 = pi * (k / 2 + l / 2) * Math.Sqrt(Sq(j) + Sq(k / 2)) + pi * l * 200 + pi * k * 60; break;
                    case "D4": mm2 = k * pi * Math.Sqrt(Sq(j) + Sq(l)) + pi * k * 60; break;
                    default: return null;
                }
                return mm2 * N / 1000000;
            }
        }

        public DongKL Them(long id)
        {
            if (!Ids.Contains(id)) Ids.Add(id);
            return this;
        }

        public void ThemCanKiem(string lyDo)
        {
            if (string.IsNullOrWhiteSpace(lyDo)) return;
            CanKiem = string.IsNullOrEmpty(CanKiem) ? lyDo : CanKiem.Contains(lyDo) ? CanKiem : CanKiem + "; " + lyDo;
        }

        public void ThemGhiChu(string ghi)
        {
            if (string.IsNullOrWhiteSpace(ghi)) return;
            U = string.IsNullOrEmpty(U) ? ghi : U.Contains(ghi) ? U : U + "; " + ghi;
        }

        public override string ToString() => (Stt > 0 ? Stt + ". " : "") + MoTa + (N != 1 ? " ×" + N.ToString(CultureInfo.InvariantCulture) : "") + (CanKiem != null ? " [CẦN KIỂM: " + CanKiem + "]" : "");
    }

    /// <summary>Khối dòng (trục chính / một nhánh cấp 2) — cây bên trái hộp thoại.</summary>
    public sealed class KhoiKL
    {
        public int So { get; set; }
        public int Cap { get; set; }
        public string Ten { get; set; }
        public int DongDau { get; set; }
        public int DongCuoi { get; set; }
    }

    /// <summary>Một mục (tuyến / hệ) — một dòng tiêu đề vàng trong sheet, STT đánh lại từ 1.</summary>
    public sealed class MucKL
    {
        public string Ten { get; set; }
        /// <summary>Khoá ổn định của mục (UniqueId phần tử gốc) — nhớ tên anh sửa.</summary>
        public string Khoa { get; set; }
        public List<DongKL> Dong { get; } = new List<DongKL>();
        public List<KhoiKL> Khoi { get; } = new List<KhoiKL>();
        /// <summary>Phần tử đã duyệt của tuyến, gồm cả phần tử không có dòng KL riêng.</summary>
        public List<long> IdTuyen { get; } = new List<long>();
        public override string ToString() => Ten + " (" + Dong.Count + " dòng)";
    }

    public sealed class KetQuaKL
    {
        public List<MucKL> Muc { get; } = new List<MucKL>();
        /// <summary>Ghi chú chung (không gắn dòng): mạng tách rời, mạch vòng…</summary>
        public List<string> ThongTin { get; } = new List<string>();
        public int SoDong => Muc.Sum(m => m.Dong.Count);
        public int SoCanKiem => Muc.Sum(m => m.Dong.Count(d => d.CanKiem != null));
    }

    /// <summary>
    /// Diễn giải dòng (cột C) — chép ĐÚNG công thức LET của file KL tổng (IFS theo mã). Số ghép như Excel ghép số (số nguyên → không phần thập phân).
    /// </summary>
    public static class MoTaKL
    {
        public static string So(double? x)
        {
            if (x == null) return "";
            double v = x.Value;
            if (Math.Abs(v - Math.Round(v)) < 1e-9) return Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
            // Excel ghép số lẻ theo dấu thập phân máy (vi-VN: phẩy)
            return v.ToString("0.##########", CultureInfo.InvariantCulture).Replace('.', ',');
        }

        public static string MoTa(DongKL d)
        {
            string D = So(d.D), E = So(d.E), F = So(d.F), G = So(d.G), H = So(d.H), I = So(d.I), J = So(d.J), K = So(d.K), L = So(d.L);
            switch (d.Ma)
            {
                case "T": return "Ống thẳng " + D + "x" + E + "/L" + J;
                case "B": return "Ống thẳng " + D + "x" + E + "/L" + J + " bịt đầu ";
                case "G": return "Côn thu " + D + "x" + E + "/" + F + "x" + G + "/L" + J;
                case "G1": return "Chân rẽ " + D + "x" + E + "/" + F + "x" + G + "/L" + J;
                case "G2": return "Côn vuông tròn " + D + "x" + E + "/D" + K + " L" + J;
                case "G3": return "Chân rẽ tròn " + D + "x" + E + "/D" + K + " L" + J;
                case "C": return "Cút " + L + " độ " + D + "x" + E + (d.F == null && d.G == null ? "" : "/" + F + "x" + G) + "/R" + K;
                case "C1": return "Co vuông " + L + " độ " + D + "x" + E + "/" + F + "x" + G + "/R" + H + "x" + I;
                case "Z": return "Zét " + D + "x" + E + "/L" + J + "/E" + L;
                case "B1": return "Hộp cửa gió " + D + "x" + E + "/L" + J + "/D" + K;
                case "CB": return "Chạc ba " + D + "x" + E + "/" + F + "x" + G + "/" + H + "x" + I + "/L" + J;
                case "B2": return "Hộp đầu máy " + D + "x" + E + "/" + F + "x" + G + "/L" + J + " trổ " + L + "D" + K + " đỉnh";
                case "D": return "Ống gió tròn D" + K + ", L" + J;
                case "D1": return "Cút tròn " + L + " độ, D" + D + " R" + K;
                case "D2": return "Côn tròn D" + K + "/D" + L + ", L" + J;
                case "D3": return "Tee tròn KT D" + K + "/D" + L + "/D" + L + ", L" + J;
                case "D4": return "Zet tròn D" + K + "/L" + J + "/H" + L;
                default: return "Dữ liệu không đúng";
            }
        }

        /// <summary>Cột M (đơn vị) như công thức mẫu: "ống" cho T / B / D, "cái" cho mã còn lại.</summary>
        public static string DonVi(string ma) => ma == "T" || ma == "B" || ma == "D" ? "ống" : "cái";
    }
}
