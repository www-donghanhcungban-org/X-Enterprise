using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    [Autodesk.Revit.Attributes.Transaction(Autodesk.Revit.Attributes.TransactionMode.ReadOnly)]
    public sealed class BocKLOngMang : LenhHT
    {
        public override string Ten => "Bốc KL ống, thang cáp và máng cáp";

        protected override void Chay(NguCanh nc)
        {
            nc.TuMoCuaSo = true;
            CuaSoKL.MoTuMenu(nc.UiApp,nc.Doc,MenuHeBocKL.CapNuoc);
            nc.BaoCao.KhongCoGiDeLam("Đang chờ chọn hệ và phạm vi bốc khối lượng.");
        }
    }

    internal sealed class DongOngMang
    {
        public int Stt { get; set; }
        public string Ma { get; set; }
        public string DienGiai { get; set; }
        public string He { get; set; }
        public string HeDat { get; set; }
        public string MaBOQ { get; set; }
        public string MaVatLieuDat { get; set; }
        public string KhuVucDat { get; set; }
        public string GhiChuDat { get; set; }
        public string MaDoiChieu { get; set; }
        public string PhanDat => Ma == "THIẾT BỊ" ? "Thiết bị" : Ma == "VAN" ? "Van" : Ma == "ỐNG" ? "Ống" :
            LaDoanCap ? MenuHeBocKL.NhanHe(HeDat) : "Phụ kiện";
        internal bool LaDoanCap => Ma == "THANG/MÁNG" || Ma == "THANG CÁP" || Ma == "MÁNG CÁP" || Ma == "KHAY CÁP";
        public string Tuyen { get; set; }
        public string DauTuyen { get; set; }
        internal long? IdDauTuyen;
        internal string TuyenDaiDien;
        public string GocTuyen => TuyenDaiDien ?? (string.IsNullOrWhiteSpace(Tuyen) ? "" : Tuyen.Split(' ')[0]);
        public string TuyenHien => TuyenDaiDien == null || Tuyen == null ? Tuyen :
            TuyenDaiDien + Tuyen.Substring(Tuyen.IndexOf(' ') < 0 ? Tuyen.Length : Tuyen.IndexOf(' '));
        internal string KhoaTuyenHien => NhomHe + "\n" + NhomTuyen;
        public string NhomHe => CuaSoKL.NhanNhomHe(He);
        public string NhomDauTuyen => DauTuyen ?? DocMangKL.ChuaRoDauTuyen;
        public string NhomTuyen => CuaSoKL.NhanTuyen(
            string.IsNullOrWhiteSpace(GocTuyen) ? "Chưa xác định tuyến" : "Tuyến " + GocTuyen, NhomDauTuyen);
        public string Nhom { get; set; }
        public string VatLieuDat { get; set; }
        public string Co { get; set; }
        public string Tang { get; set; }
        public double? CaoDo { get; set; }
        public double? Dai { get; set; }
        public string LopCachNhiet { get; set; }
        public double? DienTichCachNhiet { get; set; }
        public int? SoPhuKienBoc { get; set; }
        public double? SL { get; set; }
        public int? SoDoan { get; set; }
        public string QuyCach { get; set; }
        public string Nguon { get; set; }
        public string Dvt { get; set; }
        public string CanKiem { get; set; }
        public string Kieu { get; set; }
        public string TenNguonRevit { get; set; }
        public string TenRevit => Nguon == "Tính theo chiều dài" || Dvt == "vị trí" ? null : TenNguonRevit ?? Kieu;
        public long Id { get; set; }
        public int Doan { get; set; }
        public XYZ Dau, Cuoi;
        public List<long> Ids;
        internal string UidRevit, DienGiaiGoc, DienGiaiNen, CanKiemGoc, GhiChuGoc, VatLieuGoc;
        internal QuyCachDaChot DaChot;
        internal bool ChotDuoc => Nguon=="Mô hình" && Dvt=="cái" && !string.IsNullOrWhiteSpace(UidRevit);
        internal bool LaPhuKienMang => MenuHeBocKL.Chua(MenuHeBocKL.Mang, HeDat) || Nhom == MenuHeBocKL.Mang;
        internal string DauVet => string.Join("\n",Ma,Co,Kieu,DienGiaiGoc);
        public string IdsRevit => Ids == null ? null : string.Join(", ", Ids);
        public int? DoanHien => Doan == 0 ? (int?)null : Doan;
        public bool CoCanKiem => !string.IsNullOrWhiteSpace(CanKiem);
        public string KiemTra
        {
            get
            {
                if (DaChot != null) return "Đã chốt quy cách";
                if (Ma == "KIỂM NỐI") return CanKiem;
                string moHinh = CoCanKiem ? "Kiểm tra mô hình: " + CanKiem : null;
                string datHang = (Dvt == "m" || Dvt == "cái") && !string.IsNullOrWhiteSpace(GhiChuDat)
                    ? GhiChuDat : null;
                return string.Join(" · ", new[] { moHinh, datHang }.Where(s => s != null));
            }
        }
        public bool CanRasoat => DaChot==null && !string.IsNullOrWhiteSpace(KiemTra);
        public string Tim => string.Join(" ", Nhom, Ma, DienGiai, He, HeDat, DauTuyen, Tuyen, VatLieuDat, Co, Tang, Kieu, IdsRevit, QuyCach, MaDoiChieu);
        public bool DatDuoc => (Dvt == "m" || Dvt == "cái") && SL.HasValue && SL > 0 && !CoCanKiem;
    }

    internal static class DocKLOngMang
    {
        internal const string TatCa = "Tất cả";
        internal static readonly string[] NhomChon =
        {
            TatCa, "uPVC", "PPR", "Thép chữa cháy", "Thép Chiller", MenuHeBocKL.ThangCap, MenuHeBocKL.MangCap,
            MenuHeBocKL.KhayCap, MenuHeBocKL.PhuKienCap, "Chưa phân loại",
        };
        static readonly BuiltInCategory[] LoaiThietBi =
        {
            BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures,
            BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures,
            BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_FireAlarmDevices,
        };
        internal static readonly BuiltInCategory[] Loai = new BuiltInCategory[]
        {
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory,
            BuiltInCategory.OST_Sprinklers, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting,
        }.Concat(LoaiThietBi).ToArray();
        const double Met = 0.3048;
        const double Eps = 0.0005;

        sealed class Nut
        {
            public Element E;
            public long Id;
            public int Tuyen;
            public long? Nhanh;
            public List<long> Noi = new List<long>();
            public List<long> GanVoi = new List<long>();
            public string Nhom, He, LoaiHe, VatLieu, Co, Kieu, Ma, Tang, Loi, TenNguonRevit;
            public Element KieuRevit;
            Connector[] _cong;
            public Connector[] DauNoi => _cong ?? (_cong = Cong(E).ToArray());
            public string DienGiai, DienGiaiNen, VatLieuDat;
            public string HeDat, MaBOQ, MaVatLieuDat, KhuVucDat, GhiChuDat, KieuMang;
            public double? Z, Dai;
            public int DaiCayDaChia;
            public Curve Duong;
            public bool Ong => E is Pipe;
            public bool DoanThang => E is Pipe || E is CableTray;
            public List<DongOngMang> Doan = new List<DongOngMang>();
        }

        static BuiltInCategory Cat(Element e) => (BuiltInCategory)(e.Category == null ? 0 : Compat.Id(e.Category.Id));
        internal static bool HopLe(Element e)
        {
            if (e == null) return false;
            var cat = Cat(e);
            if (!Loai.Contains(cat)) return false;
            if (e is MEPCurve) return true;
            if (!(e is FamilyInstance fi)) return false;
            var ho = fi.Symbol?.FamilyName ?? "";
            return !ho.StartsWith("XMEP_GD_", StringComparison.OrdinalIgnoreCase) &&
                !ho.StartsWith("HT_GD_", StringComparison.OrdinalIgnoreCase) &&
                (cat != BuiltInCategory.OST_MechanicalEquipment || !Cong(e).Any(c => c.Domain == Domain.DomainHvac));
        }
        internal sealed class Loc : ISelectionFilter
        {
            readonly string _heMenu;
            public Loc() { }
            readonly bool _chonTuyen;
            public Loc(string heMenu, bool chonTuyen = false) { _heMenu=heMenu; _chonTuyen=chonTuyen; }
            public bool AllowElement(Element e)
            {
                if (_chonTuyen && _heMenu == MenuHeBocKL.Chiller && e is PipeInsulation insulation)
                    e = e.Document.GetElement(insulation.HostElementId);
                return HopLe(e) && TheoLoaiMenu(e,_heMenu);
            }
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        static bool TheoLoaiMenu(Element e,string heMenu)
        {
            if(heMenu==null)return true;
            bool mang=Cat(e)==BuiltInCategory.OST_CableTray||Cat(e)==BuiltInCategory.OST_CableTrayFitting;
            return mang==(heMenu==MenuHeBocKL.Mang);
        }

        static IEnumerable<Connector> Cong(Element e)
        {
            var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            if (cm == null) yield break;
            foreach (Connector c in cm.Connectors)
                if (c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve ||
                    c.ConnectorType == ConnectorType.Physical)
                    yield return c;
        }

        static IEnumerable<(Connector C, Connector R, Element Chu, ElementId Id)> KetNoi(Element e,
            IEnumerable<Connector> cong = null, Dictionary<ElementId, bool> hopLe = null)
        {
            var idGoc = e.Id;
            foreach (var c in cong ?? Cong(e))
            {
                if (!c.IsConnected) continue;
                var domain = c.Domain;
                foreach (Connector r in c.AllRefs)
                {
                    var loai = r.ConnectorType;
                    if (r.Domain != domain || (loai != ConnectorType.End && loai != ConnectorType.Curve &&
                        loai != ConnectorType.Physical)) continue;
                    var chu = r.Owner;
                    if (chu == null) continue;
                    var id = chu.Id;
                    if (id == idGoc || !HopLeTrongLuot(chu, id) || !c.IsConnectedTo(r)) continue;
                    yield return (c, r, chu, id);
                }
            }

            bool HopLeTrongLuot(Element chu, ElementId id)
            {
                if (hopLe == null) return HopLe(chu);
                if (!hopLe.TryGetValue(id, out bool co)) hopLe[id] = co = HopLe(chu);
                return co;
            }
        }

        internal static Func<UIDocument, ISelectionFilter, List<Element>> ChonTuyenThu { get; set; }

        internal static List<Element> ChonDiemTuyen(UIDocument ui, string heMenu)
        {
            var loc = new Loc(heMenu, chonTuyen: true);
            return ChonTuyenThu?.Invoke(ui, loc) ?? ui.Selection
                .PickObjects(ObjectType.Element, loc, "Chọn phần tử đại diện của các tuyến cần thêm rồi bấm Finish.")
                .Select(r => ui.Document.GetElement(r)).ToList();
        }

        internal static List<DongOngMang> Doc(UIDocument ui, string phamVi, double? doanChuan, Action<int,string> bao,
            string heMenu=null, List<Element> vung=null, View viewDaBoc=null, Action<List<Element>> luuDiemChon=null)
        {
            var doc = ui.Document;
            var view = viewDaBoc ?? ui.ActiveView;
            if (!Compat.DocDuocTrongView(doc, view))
                throw new InvalidOperationException("Mở mặt bằng, mặt cắt hoặc view 3D trước khi bốc.");
            var hopLe = new Dictionary<ElementId, bool>();
            List<Element> hat;
            if (phamVi == "Quét vùng")
                hat = vung ?? throw new ArgumentNullException(nameof(vung));
            else if (phamVi == "Chọn tuyến")
                hat = vung ?? ChonDiemTuyen(ui, heMenu);
            else
            {
                var tang = PhamViTangKL.Tao(view);
                hat = new FilteredElementCollector(doc, view.Id).WherePasses(new ElementMulticategoryFilter(Loai))
                    .WhereElementIsNotElementType().Where(e => tang?.Chua(e) != false && (hopLe[e.Id] = HopLe(e))).ToList();
                // Các đoạn nhìn thấy vẫn cần tính phụ kiện nối do X-MEP vừa đặt, kể cả khi view đang ẩn ký hiệu nối.
                var idTrongView = new HashSet<long>(hat.Select(e => Compat.Id(e.Id)));
                var noi = hat.Where(e => e is MEPCurve && ChiaDoanMEP.DaiCay(e) > 0)
                    .SelectMany(e => KetNoi(e, hopLe: hopLe)).Select(x => x.Chu)
                    .Where(ChiaDoanMEP.PhuKienDaDat).GroupBy(e => e.Id).Select(g => g.First())
                    .Where(e => tang?.Chua(e) != false && !idTrongView.Contains(Compat.Id(e.Id)) && KetNoi(e, hopLe: hopLe).All(x => idTrongView.Contains(Compat.Id(x.Id))))
                    .ToList();
                hat.AddRange(noi);
            }

            if (phamVi == "Chọn tuyến" && heMenu == MenuHeBocKL.Chiller)
                hat = hat.Select(e => e is PipeInsulation ins ? doc.GetElement(ins.HostElementId) : e).ToList();
            luuDiemChon?.Invoke(hat);
            bao(25, "Đang đọc kích cỡ, vật liệu và đầu nối…");
            var ds = new Dictionary<long,Nut>();
            var da = new HashSet<long>();
            var hang = new Queue<Element>();
            void Them(Element e)
            {
                if (e == null) return;
                var id = e.Id;
                if (!hopLe.TryGetValue(id, out bool co)) hopLe[id] = co = HopLe(e);
                if (co && TheoLoaiMenu(e, heMenu) && da.Add(Compat.Id(id))) hang.Enqueue(e);
            }
            foreach (var e in hat) Them(e);
            bool moRong = phamVi == "Chọn tuyến";
            // Type, vật liệu và tầng thường được nhiều phần tử dùng chung trong cùng lượt đọc.
            var traPhanTu = new Dictionary<ElementId, Element>();
            while (hang.Count > 0)
            {
                var e = hang.Dequeue();
                var n = DocMot(doc, e, traPhanTu);
                ds.Add(n.Id, n);
                foreach (var pair in KetNoi(e, n.DauNoi, hopLe))
                {
                    n.Noi.Add(Compat.Id(pair.Id));
                    if (moRong) Them(pair.Chu);
                }
            }
            if (ds.Count == 0) return new List<DongOngMang>();

            if (moRong && heMenu == MenuHeBocKL.Chiller)
                ThemVatTuChillerTheoTuyen(doc, ds);

            bao(48, "Đang xếp tuyến và nhánh…");
            int tuyen = 0;
            var order = new List<Nut>();
            foreach (var goc in ds.Values.OrderByDescending(n => n.DoanThang).ThenBy(n => n.Noi.Count).ThenBy(n => n.Id))
            {
                if (goc.Tuyen != 0) continue;
                goc.Tuyen = ++tuyen;
                var pending = new Stack<Nut>();
                pending.Push(goc);
                while (pending.Count > 0)
                {
                    var n = pending.Pop();
                    order.Add(n);
                    var next = n.Noi.Distinct().Where(ds.ContainsKey).Select(id => ds[id]).Where(v => v.Tuyen == 0)
                        .OrderByDescending(x => x.DoanThang).ThenByDescending(x => x.Dai).ThenBy(x => x.Id).ToList();
                    for (int i = next.Count - 1; i >= 0; i--)
                    {
                        next[i].Tuyen = tuyen;
                        next[i].Nhanh = n.Nhanh ?? (i > 0 ? (long?)next[i].Id : null);
                        pending.Push(next[i]);
                    }
                }
            }

            foreach (var n in order.Where(n => !n.DoanThang))
            {
                var gan = TimDoanKe(n, ds);
                var he = gan.Select(x=>x.He).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
                var vl = gan.Select(x=>x.VatLieu).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
                var nhom = gan.Select(x=>x.Nhom).Distinct().ToArray();
                var heDat = gan.Select(x=>x.HeDat).Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct().ToArray();
                if (Cat(n.E) == BuiltInCategory.OST_CableTrayFitting)
                    n.KieuMang = LoaiPhuKienCap(n, gan);
                if (string.IsNullOrWhiteSpace(n.He)) n.He = string.Join(" / ",he);
                if (string.IsNullOrWhiteSpace(n.LoaiHe))
                    n.LoaiHe = DocMangKL.NoiTenRevit(gan.Select(x => x.LoaiHe));
                if (string.IsNullOrWhiteSpace(n.VatLieu)) n.VatLieu = string.Join(" / ",vl);
                if (n.Nhom == "Chưa phân loại" && nhom.Length == 1) n.Nhom = nhom[0];
                if (string.IsNullOrWhiteSpace(n.HeDat) && heDat.Length==1) n.HeDat=heDat[0];
                if (nhom.Length > 1 || nhom.Length == 1 && n.Nhom != nhom[0])
                    n.Loi = Ghep(n.Loi, "Đối chiếu nhóm phụ kiện với đoạn nối: " + string.Join(" / ", nhom));
                if (heDat.Length>1)
                    n.Loi=Ghep(n.Loi,"Chốt hệ đặt hàng: "+string.Join(" / ",heDat));
            }
            bao(60, "Đang đọc quy cách vật tư…");
            var cacheKieu = new Dictionary<(ElementId Id, string Ten), string>();
            foreach (var n in order)
            {
                if(string.IsNullOrEmpty(n.HeDat))
                {
                    n.HeDat = "Chưa xác định hệ";
                    n.Loi=Ghep(n.Loi,"Chưa xác định hệ đặt hàng");
                }
                if (n.Nhom == "uPVC" && n.Ma == "NỐI" && ChiaDoanMEP.PhuKienDaDat(n.E) &&
                    !CoChu(TuKhoa(n.Kieu), "RAC CO|THREADED|REN"))
                    n.Ma = "MĂNG SÔNG";
                if (n.HeDat == MenuHeBocKL.Mang)
                    n.Nhom = n.HeDat = n.KieuMang ?? MenuHeBocKL.PhuKienCap;
                GanQuyCach(n, cacheKieu);
            }

            bao(72, "Đang tính đoạn chia và mối nối…");
            var rows = new List<DongOngMang>();
            foreach (var n in order)
            {
                var lCat = doanChuan;
                if (n.Ong && lCat.HasValue && n.Dai.HasValue && n.DaiCayDaChia == 0)
                    CatOng(n, lCat.Value, rows);
                else
                {
                    var d = Dong(n);
                    d.Dai = n.Dai;
                    d.Dvt = n.DoanThang ? "m" : "cái";
                    d.SL = n.DoanThang ? n.Dai : 1;
                    if (n.DoanThang) d.SoDoan = 1;
                    if (n.DaiCayDaChia > 0) d.QuyCach = "Đã chia trong Revit · L" + n.DaiCayDaChia + " mm";
                    n.Doan.Add(d);
                    rows.Add(d);
                }
            }
            foreach (var n in order.Where(x => x.HeDat == MenuHeBocKL.Chiller))
                GanCachNhiet(doc, n);
            if (doanChuan.HasValue)
            {
                bao(82, "Đang đối soát các mối nối giữa hai phần tử…");
                var daGhi = new HashSet<(long,int,long,int)>();
                foreach (var n in order.Where(x => x.Ong && x.Doan.Count > 0))
                {
                    var lCat = doanChuan;
                    if (!lCat.HasValue) continue;
                    foreach (var p in KetNoi(n.E, n.DauNoi, hopLe))
                    {
                        long id = Compat.Id(p.Id);
                        if (id < n.Id || !ds.TryGetValue(id, out var next) || !next.Ong || next.Doan.Count == 0 ||
                            p.C.ConnectorType != ConnectorType.End || p.R.ConnectorType != ConnectorType.End ||
                            !daGhi.Add((n.Id,p.C.Id,id,p.R.Id))) continue;
                        if (n.DaiCayDaChia > 0 || next.DaiCayDaChia > 0)
                        {
                            var d = Dong(n);
                            d.Ids.Add(next.Id);
                            d.Dau = d.Cuoi = p.C.Origin;
                            d.Dvt = "vị trí";
                            d.SL = 1;
                            d.Nguon = "Mô hình";
                            if (n.Nhom == "uPVC" && next.Nhom == n.Nhom && next.Co == n.Co &&
                                ChiaDoanMEP.LaDauNong(n.E, p.C.Origin) && ChiaDoanMEP.LaDauNong(next.E, p.R.Origin))
                            {
                                d.Ma = "ĐẦU NONG";
                                d.DienGiai = "Đầu nong " + CoGon(n);
                            }
                            else
                            {
                                d.Ma = "KIỂM NỐI";
                                d.DienGiai = "Mối nối trực tiếp " + CoGon(n);
                                d.CanKiem = Ghep(d.CanKiem, "Hai đoạn nối trực tiếp. Kiểm tra đầu nong hoặc phụ kiện tại vị trí này.");
                            }
                            rows.Add(d);
                            continue;
                        }
                        if (n.Nhom != next.Nhom || n.Co != next.Co || !string.Equals(n.VatLieu,next.VatLieu,StringComparison.OrdinalIgnoreCase) ||
                            string.IsNullOrWhiteSpace(n.VatLieu) || string.IsNullOrWhiteSpace(n.Co))
                        {
                            var d = Dong(n);
                            d.Ma = "KIỂM NỐI"; d.DienGiai = "Mối nối trực tiếp khác hoặc chưa rõ vật liệu/cỡ"; d.Dvt = "vị trí"; d.SL = 1;
                            d.Nguon = "Tính theo chiều dài";
                            d.CanKiem = Ghep(d.CanKiem, "Kiểm tra đầu chuyển tại vị trí"); d.Ids.Add(next.Id); d.Dau = d.Cuoi = p.C.Origin;
                            rows.Add(d);
                            continue;
                        }
                        rows.Add(Moi(n, DoanGan(n,p.C.Origin), DoanGan(next,p.R.Origin), lCat.Value, p.C.Origin, next.Id));
                    }
                }
            }
            // Đánh STT duy nhất cho toàn bảng để tra từ Excel về Revit.
            var sorted = rows.Where(x=>MenuHeBocKL.Chua(heMenu,x.HeDat)).ToList();
            bao(85, "Đang đối chiếu thiết bị đầu tuyến…");
            GanDauTuyen(doc, sorted);
            // Lệnh xuất toàn bộ vẫn dùng STT duy nhất khi không chia kết quả vào các tab.
            for (int i = 0; i < sorted.Count; i++) sorted[i].Stt = i + 1;
            foreach (var r in sorted.Where(r => r.ChotDuoc))
            {
                r.DienGiaiGoc=r.DienGiai;r.CanKiemGoc=r.CanKiem;
                r.GhiChuGoc=r.GhiChuDat;r.VatLieuGoc=r.VatLieuDat;
            }
            if (!moRong)
                XMEP.Core.KhoiLuong.KiemNguonKL.KiemTra(new HashSet<long>(hat.Select(e => Compat.Id(e.Id))),
                    sorted.Select(d => d.Ids));
            QuyCachDaChot.Nap(QuyCachDaChot.KhoaMoHinh(doc),sorted);
            return sorted;
        }


        static void GanCachNhiet(Document doc, Nut n)
        {
            var cat = Cat(n.E);
            if (!n.Ong && cat != BuiltInCategory.OST_PipeFitting && cat != BuiltInCategory.OST_PipeAccessory) return;
            var layers = InsulationLiningBase.GetInsulationIds(doc, n.E.Id)
                .Select(doc.GetElement).OfType<PipeInsulation>().ToList();
            if (layers.Count == 0) return;
            string lop = string.Join(" / ", layers.Select(x =>
                (doc.GetElement(x.GetTypeId())?.Name ?? "Cách nhiệt") + " " + So(x.Thickness * 304.8) + " mm").Distinct());
            var areas = layers.Select(layer =>
            {
                var p = layer.get_Parameter(BuiltInParameter.RBS_CURVE_SURFACE_AREA);
                if (p?.HasValue == true && p.StorageType == StorageType.Double && p.AsDouble() > 0)
                    return (double?)(p.AsDouble() * Met * Met);
                return n.Ong ? null : DienTichBocPhuKien(layer, n.E);
            }).ToArray();
            double? area = areas.All(a => a.HasValue) ? areas.Sum() : null;
            foreach (var r in n.Doan)
            {
                r.LopCachNhiet = lop;
                r.DienTichCachNhiet = r.Dvt == "m" && n.Dai > 0 && r.Dai.HasValue ? area * (r.Dai / n.Dai) : area;
                if (!n.Ong) r.SoPhuKienBoc = 1;
                if (!area.HasValue)
                    r.GhiChuDat = Ghep(r.GhiChuDat, "Chưa đủ dữ liệu hình học để tính diện tích lớp bọc.");
            }
        }



        static IEnumerable<Solid> KhoiCachNhiet(GeometryElement geometry)
        {
            if (geometry == null) yield break;
            foreach (var g in geometry)
            {
                if (g is Solid solid && solid.Faces.Size > 0 && solid.Volume > 1e-9)
                    yield return solid;
                else if (g is GeometryInstance instance)
                    foreach (var nested in KhoiCachNhiet(instance.GetInstanceGeometry()))
                        yield return nested;
            }
        }

        static double? DienTichBocPhuKien(PipeInsulation lop, Element chu)
        {
            try
            {
                var dau = Cong(chu).Where(c => c.Domain == Domain.DomainPiping && c.ConnectorType == ConnectorType.End)
                    .Select(c => (ViTri: c.Origin, Truc: c.CoordinateSystem.BasisZ)).ToArray();
                if (dau.Length < 2) return null;
                using (var options = new Options { DetailLevel = ViewDetailLevel.Fine })
                {
                    var khoi = KhoiCachNhiet(lop.get_Geometry(options)).Take(2).ToArray();
                    if (khoi.Length != 1) return null;
                    // Revit biểu diễn lớp bọc bằng một khối đặc. Các mặt bịt trùng mặt phẳng đầu nối được trừ khỏi diện tích.
                    var mat = khoi[0].Faces.Cast<Face>().OfType<PlanarFace>().ToArray();
                    var matBit = new HashSet<PlanarFace>();
                    const double saiSo = 0.5 / 304.8;
                    foreach (var c in dau)
                    {
                        var khop = mat.Where(f => Math.Abs(f.FaceNormal.DotProduct(c.Truc)) > .9999 &&
                            Math.Abs((c.ViTri - f.Origin).DotProduct(f.FaceNormal)) <= saiSo).ToArray();
                        // Mặt đầu hình vành khuyên có thể kèm mặt trong, cần đối chiếu riêng.
                        if (khop.Length != 1 || khop[0].EdgeLoops.Size != 1 || !matBit.Add(khop[0]))
                            return null;
                    }
                    var area = khoi[0].SurfaceArea - matBit.Sum(f => f.Area);
                    return area > 0 && !double.IsInfinity(area) ? (double?)(area * Met * Met) : null;
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                return null;
            }
        }


        internal static void GanDauTuyen(Document doc, List<DongOngMang> rows)
        {
            var mang = new Dictionary<long, long?>();
            var dau = DocMangKL.DocThietBiDauTuyen(doc, rows.SelectMany(r => r.Ids), mang);
            GanNhomTuyen(rows, dau, mang);
        }

        internal static void GanNhomTuyen(List<DongOngMang> rows,
            IReadOnlyDictionary<long, (long? Id, string Ten)> dau,
            IReadOnlyDictionary<long, long?> mang)
        {
            foreach (var r in rows)
            {
                r.TuyenDaiDien = null;
                r.IdDauTuyen = null;
                if (dau.TryGetValue(r.Id, out var tb))
                {
                    r.DauTuyen = tb.Ten;
                    r.IdDauTuyen = tb.Id;
                }
            }
            var phan = rows.GroupBy(r => (Tab: MenuHeBocKL.TabCuaHe(r.HeDat), r.NhomHe, r.GocTuyen, r.IdDauTuyen))
                .Where(g => g.Key.IdDauTuyen.HasValue && g.Key.NhomHe != CuaSoKL.NhanNhomHe(null))
                .Select(g => new { Dong = g.ToList(), g.Key,
                    Mang = g.Select(r => mang.TryGetValue(r.Id, out var id) ? id : null)
                        .Where(id => id.HasValue).Distinct().Take(2).ToArray() })
                .Where(p => p.Mang.Length == 1);
            foreach (var gop in phan.GroupBy(p => (p.Key.Tab, p.Key.NhomHe, p.Key.IdDauTuyen, Mang: p.Mang[0])))
            {
                var ds = gop.OrderByDescending(p => p.Dong.Count).ToArray();
                if (ds.Length < 2) continue;
                foreach (var p in ds)
                    foreach (var r in p.Dong) r.TuyenDaiDien = ds[0].Key.GocTuyen;
            }
            var sorted = rows.GroupBy(r => (r.NhomHe, r.NhomTuyen)).SelectMany(g =>
                g.GroupBy(r => r.Tuyen?.Split(' ')[0]).OrderByDescending(p => p.Count()).SelectMany(p => p)).ToList();
            rows.Clear();
            rows.AddRange(sorted);
            var sttTheoTab = new Dictionary<string, int>();
            foreach (var r in rows)
            {
                string tab = MenuHeBocKL.TabCuaHe(r.HeDat);
                sttTheoTab.TryGetValue(tab, out int stt);
                r.Stt = sttTheoTab[tab] = stt + 1;
            }
        }

        static List<Nut> TimDoanKe(Nut n, Dictionary<long,Nut> ds)
        {
            var pending = new Queue<(long Id,int Sau)>(n.Noi.Select(x=>(x,1)));
            var seen = new HashSet<long>{n.Id};
            var ketQua = new List<Nut>();
            int muc = 0;
            while(pending.Count>0)
            {
                var (id,sau) = pending.Dequeue();
                if (muc != 0 && sau > muc) break;
                if (sau > 12 || !seen.Add(id) || !ds.TryGetValue(id,out var x)) continue;
                if (x.DoanThang) { muc=sau; ketQua.Add(x); }
                else foreach(var y in x.Noi) pending.Enqueue((y,sau+1));
            }
            return ketQua;
        }

        static DongOngMang DoanGan(Nut n, XYZ p)
            => n.Duong==null || n.Duong.GetEndPoint(0).DistanceTo(p)<=n.Duong.GetEndPoint(1).DistanceTo(p) ? n.Doan[0] : n.Doan[n.Doan.Count-1];

        static void CatOng(Nut n, double l, List<DongOngMang> rows)
        {
            double dai = n.Dai.Value;
            int so = Math.Max(1, (int)Math.Ceiling((dai-Eps)/l));
            double truoc = 0;
            for (int i=0;i<so;i++)
            {
                double cuoi = i==so-1 ? dai : (i+1)*l;
                var d = Dong(n);
                d.Dvt="m"; d.Dai=d.SL=cuoi-truoc;
                d.SoDoan = 1;
                d.QuyCach = Math.Abs(d.Dai.Value-l)<=Eps ? $"Đủ {So(l)} m" : $"Cắt dưới {So(l)} m";
                d.Doan=i+1;
                if(so>1)
                {
                    d.Nguon = "Chia từ mô hình";
                    if(n.Duong!=null)
                    {
                        // Pipe trong mô hình là đoạn thẳng, các điểm định vị có cùng tỷ lệ theo chiều dài.
                        d.Dau=n.Duong.Evaluate(truoc/dai,true);
                        d.Cuoi=n.Duong.Evaluate(cuoi/dai,true);
                    }
                }
                if(i>0) rows.Add(Moi(n,n.Doan[i-1],d,l,d.Dau,null));
                n.Doan.Add(d);
                rows.Add(d); truoc=cuoi;
            }
        }

        static DongOngMang Moi(Nut n, DongOngMang a, DongOngMang b, double l, XYZ p, long? id2)
        {
            bool? Day(DongOngMang d) => d.Dai.HasValue ? Math.Abs(d.Dai.Value-l)<=Eps : (bool?)null;
            var dayA=Day(a);var dayB=Day(b);
            var d=Dong(n);d.Dau=d.Cuoi=p;
            d.Nguon="Tính theo chiều dài";
            d.MaBOQ=null; d.MaVatLieuDat=null;
            d.Dvt="vị trí";d.SL=1;
            if(id2.HasValue)d.Ids.Add(id2.Value);
            string co = CoGon(n);
            if(dayA==true&&dayB==true)
            {
                d.Ma="ĐẦU NONG";
                d.DienGiai=(n.Nhom.StartsWith("Thép",StringComparison.Ordinal) ? "Mối nối đủ–đủ " : "Đầu nong ")+co;
            }
            else if(dayA==false&&dayB==false)
            {
                d.Ma="MĂNG SÔNG";d.DienGiai="Măng sông "+(n.Nhom=="uPVC"||n.Nhom=="PPR"?n.Nhom+" ":"")+co;d.Dvt="cái";
                d.GhiChuDat = n.Nhom == "uPVC" || n.Nhom == "PPR"
                    ? "Đã tính 1 măng sông. Xác nhận PN theo quy cách vật tư."
                    : "Đã tính 1 măng sông. Xác nhận kiểu nối theo hồ sơ.";
            }
            else
            {
                d.Ma = "KIỂM NỐI";
                bool thieuDai = !dayA.HasValue || !dayB.HasValue;
                d.DienGiai = (thieuDai ? "Mối nối " : "Nối đủ–ngắn ") + co;
                d.CanKiem = Ghep(d.CanKiem, thieuDai
                    ? "Thiếu chiều dài một đoạn. Kiểm tra hai đầu ống để xác định có cần măng sông."
                    : $"Một đoạn đủ {So(l)} m nối với đoạn cắt ngắn. Kiểm tra đầu nong thực tế để quyết định có cần măng sông.");
            }
            return d;
        }

        static DongOngMang Dong(Nut n)
        {
            return new DongOngMang{ Id=n.Id,Ids=new List<long>{n.Id},Ma=n.Ma,
                DienGiai=n.DienGiai, Kieu=n.Kieu, TenNguonRevit=n.TenNguonRevit, He=n.LoaiHe,Tuyen="T"+n.Tuyen.ToString("D2",CultureInfo.InvariantCulture)+(n.Nhanh.HasValue?" · N"+n.Nhanh:""),
                Nhom=n.Nhom,VatLieuDat=n.VatLieuDat,Co=n.Co,Tang=n.Tang,CaoDo=n.Z,CanKiem=n.Loi,Nguon="Mô hình",
                HeDat=n.HeDat,MaBOQ=n.MaBOQ,MaVatLieuDat=n.MaVatLieuDat,KhuVucDat=n.KhuVucDat,GhiChuDat=n.GhiChuDat,
                UidRevit=n.E.UniqueId,DienGiaiNen=n.DienGiaiNen };
        }

        static string CoGon(Nut n)
        {
            var co = (n.Co ?? "").Split('/')[0].Trim();
            return n.Nhom == "uPVC" || n.Nhom == "PPR" ? co.Replace("DN","D") : co;
        }

        sealed class DauQuyCach
        {
            public XYZ Huong;
            public double KichCo;
            public string Chu;
            public double Rong, Cao;
            public bool TheoMang;
        }

        static void GanQuyCach(Nut n, Dictionary<(ElementId Id, string Ten), string> cacheKieu)
        {
            var ten = TuKhoa(n.Kieu);
            var vatLieu = TuKhoa(n.VatLieu);
            bool nhua = n.Nhom == "uPVC" || n.Nhom == "PPR";
            bool thep = n.Nhom.StartsWith("Thép", StringComparison.Ordinal);
            bool mang = MenuHeBocKL.Chua(MenuHeBocKL.Mang, n.HeDat);
            string nen = nhua ? n.Nhom : thep ? "Thép" : "Chưa rõ vật liệu";
            if (thep && CoChu(ten+" "+vatLieu,"GALVANIZED|MA KEM")) nen="Thép mạ kẽm";
            else if (thep && CoChu(ten+" "+vatLieu,"INOX|STAINLESS")) nen="Inox";
            else if (thep && CoChu(ten+" "+vatLieu,"BLACK STEEL|BLACKSTEEL|THEP DEN")) nen="Thép đen";
            if (mang) nen = CoChu(ten+" "+vatLieu,"INOX|STAINLESS") ? "Inox" :
                CoChu(ten+" "+vatLieu,"GALVANIZED|MA KEM") ? "Thép mạ kẽm" : "";
            var spec = MaVatLieu(n.Kieu);
            if (!spec.Success && n.DoanThang) spec = MaVatLieu(n.VatLieu);
            var kieu=n.KieuRevit;
            // Tra tên trên bản đồ trước, giữ LookupParameter cho tên có thật để giữ cách đọc cũ khi trùng tên.
            using var thamSo = n.E.ParametersMap;
            string ThongSo(params string[] ten) => GiaTri(n.E, thamSo, kieu, cacheKieu, ten);
            string cap = spec.Success ? spec.Groups[1].Value.ToUpperInvariant()+spec.Groups[2].Value.Replace(',','.') : "";
            if(nhua && cap.Length==0)
            {
                var pn=ThongSo("PN","Cấp áp lực","Pressure Rating","Pressure Class");
                if(Regex.IsMatch(pn,"^\\d+(?:[.,]\\d+)?$")) cap="PN"+pn.Replace(',','.');
                else
                {
                    var ma=MaVatLieu(pn);
                    if(ma.Success) cap=ma.Groups[1].Value.ToUpperInvariant()+ma.Groups[2].Value.Replace(',','.');
                }
            }
            n.MaBOQ=ThongSo("Mã BOQ","BOQ Code","BOQ");
            n.MaVatLieuDat=ThongSo("Mã vật liệu","Material Code","SKU","Part Number","Mã nhà cung cấp");
            n.KhuVucDat=GiaTri(n.E,thamSo,null,cacheKieu,"Khu vực thi công","Khu vực","Construction Area");
            if (n.Ma == "THIẾT BỊ")
            {
                n.DienGiai = LaBeQuanTinh((n.E as FamilyInstance)?.Symbol.FamilyName) ? "Bệ quán tính · " + n.E.Name : n.Kieu;
                n.DienGiaiNen = n.DienGiai;
                n.VatLieuDat = n.VatLieu ?? "";
                return;
            }
            string doDay=mang?DoDay(n.E,thamSo,kieu):"";
            string hoanThien=mang?ThongSo("Hoàn thiện","Surface Finish","Finish","Coating"):"";
            string mau=mang?ThongSo("Màu sơn","Paint Color","RAL"):"";
            string nap=mang?ThongSo("Nắp máng","Cover Specification","Cover Type"):"";
            if(mang)
            {
                var thieu = new List<string>();
                if(doDay.Length==0)thieu.Add("chiều dày");
                if(hoanThien.Length==0 && nen.Length==0)thieu.Add("hoàn thiện");
                if(nap.Length==0&&n.DoanThang)thieu.Add("nắp");
                if (thieu.Count > 0)
                    n.GhiChuDat = "Revit thiếu " + string.Join(", ", thieu) + ". Xác nhận theo hồ sơ vật tư.";
            }
            if (n.HeDat == MenuHeBocKL.PhuKienCap)
                n.GhiChuDat = Ghep("Xác nhận phụ kiện thuộc thang cáp hay máng cáp.", n.GhiChuDat);
            if (nhua && cap.Length == 0)
                n.GhiChuDat = "Thiếu cấp áp lực (PN). Xem hồ sơ vật tư.";
            n.VatLieuDat = (nen+(cap.Length>0?" "+cap:"")).Trim();
            if (n.DoanThang)
            {
                string loai = n.Ong ? (nhua ? "Ống "+n.Nhom : thep ? "Ống "+char.ToLowerInvariant(nen[0])+nen.Substring(1) : "Ống") :
                    n.KieuMang??"Máng cáp";
                n.DienGiai = (loai+" "+CoGon(n)+(cap.Length>0?" "+cap:"")).Trim();
                if(mang)n.DienGiai=GhiThongSoMang(n.DienGiai,doDay,hoanThien,mau,nap);
                return;
            }

            string d = nhua ? "D" : thep ? "DN" : "Ø";
            var daus = n.DauNoi.Where(c=>c.ConnectorType==ConnectorType.End).Select(c=>
            {
                if(c.Shape==ConnectorProfileType.Round && c.Radius>0)
                {
                    var mm = c.Radius*609.6;
                    return new DauQuyCach{Huong=c.CoordinateSystem.BasisZ,KichCo=mm,Chu=d+So(mm)};
                }
                if(c.Shape==ConnectorProfileType.Rectangular && c.Width>0 && c.Height>0)
                {
                    double rong=c.Width*304.8,cao=c.Height*304.8;
                    var lien=c.IsConnected?c.AllRefs.Cast<Connector>().FirstOrDefault(r=>r.Owner is CableTray&&
                        r.ConnectorType==ConnectorType.End&&c.IsConnectedTo(r)):null;
                    bool coMang=false;
                    if(lien!=null)
                    {
                        var w=Mm(lien.Owner,BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM);
                        var h=Mm(lien.Owner,BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM);
                        if(w>0 && h>0){rong=w;cao=h;coMang=true;}
                    }
                    return new DauQuyCach {Huong=c.CoordinateSystem.BasisZ,KichCo=rong*cao,Chu=So(rong)+"×"+So(cao),
                        Rong=rong,Cao=cao,TheoMang=coMang};
                }
                return null;
            }).Where(x=>x!=null).ToArray();
            if(mang)
            {
                foreach(var dau in daus.Where(c=>c.Rong>0&&!c.TheoMang))
                {
                    var coDinh = daus.Where(c=>c.TheoMang && Math.Abs(c.Rong-dau.Cao)<.1 && Math.Abs(c.Cao-dau.Rong)<.1)
                        .Select(c=>c.Chu).Distinct().ToArray();
                    if(coDinh.Length==1)dau.Chu=coDinh[0];
                }
            }
            var kich = daus.OrderByDescending(c=>c.KichCo).Select(c=>c.Chu).Distinct().ToArray();
            string co = kich.Length == 0 && n.Ma == "MẶT BÍCH" ? n.Co : string.Join(" × ",kich);
            string loaiPk;
            switch(n.Ma)
            {
                case "CO":
                    var goc = daus.Length==2 ? 180-Goc(daus[0],daus[1]) : double.NaN;
                    var coGoc = !double.IsNaN(goc) && goc>=1 && goc<=179;
                    if (!coGoc) n.Loi=Ghep(n.Loi,"Revit thiếu góc co. Kiểm tra góc trên phụ kiện.");
                    else
                    {
                        var chuan = new[]{22.5,30,45,60,90}.OrderBy(g=>Math.Abs(g-goc)).First();
                        if (Math.Abs(chuan-goc)<=1.0) goc=chuan;
                        else n.Loi=Ghep(n.Loi,"Chốt góc đặt hàng "+So(goc)+"°");
                    }
                    string matPhang = mang && CoChu(ten,"OUTSIDE") ? " đứng ngoài" : mang && CoChu(ten,"INSIDE") ? " đứng trong" :
                        mang && CoChu(ten,"HORIZONTAL") ? " ngang" : "";
                    loaiPk="Co"+matPhang+(kich.Length>1?" giảm":"")+(coGoc?" "+So(goc)+"°":"");
                    break;
                case "TÊ":
                case "Y":
                    bool laY = n.Ma=="Y";
                    if(daus.Length==3)
                    {
                        var trucChinh = new[]{(A:0,B:1,C:2), (A:0,B:2,C:1), (A:1,B:2,C:0)}.OrderByDescending(x=>Goc(daus[x.A],daus[x.B])).First();
                        if(Goc(daus[trucChinh.A],daus[trucChinh.B]) >= 165)
                        {
                            var truc = new[]{daus[trucChinh.A],daus[trucChinh.B]}.OrderByDescending(x=>x.KichCo).Select(x=>x.Chu);
                            var nhanh=daus[trucChinh.C];
                            var gocNhanh=Math.Min(Goc(daus[trucChinh.A],nhanh),Goc(daus[trucChinh.B],nhanh));
                            if(gocNhanh>15 && gocNhanh<80) laY=true;
                            co=string.Join(" × ",truc.Distinct().Concat(kich.Length==1?Array.Empty<string>():new[]{nhanh.Chu}));
                        }
                        else if (kich.Length>1) n.Loi=Ghep(n.Loi,"Chưa xác định đầu trục và đầu nhánh");
                    }
                    else n.Loi=Ghep(n.Loi,"Thiếu cỡ đầu trục hoặc đầu nhánh");
                    n.Ma=laY?"Y":"TÊ"; loaiPk=(laY?"Y":"Tê")+(kich.Length==1?" đều":kich.Length>1?" giảm":"");
                    break;
                case "CÔN":
                    var kieuCon = CoChu(ten,"ECCENTRIC|LECH TAM") ? " lệch tâm" : CoChu(ten,"CONCENTRIC|DONG TAM") ? " đồng tâm" : "";
                    loaiPk="Nối giảm"+kieuCon;
                    if(kich.Length==2 && daus.Length==2) co=string.Join(" → ",kich);
                    else
                    {
                        loaiPk="Nối chuyển";
                        n.Loi=Ghep(n.Loi,"Chưa xác định được cỡ của cả hai đầu nối giảm. Kiểm tra cỡ đầu lớn và đầu nhỏ.");
                    }
                    break;
                case "CHÂN RẼ": loaiPk="Chân rẽ"; break;
                case "CHỮ THẬP":
                    loaiPk=mang && CoChu(ten,"HORIZONTAL|NGANG") ? "Ngã tư ngang" : "Chữ thập";
                    break;
                case "ĐỒNG HỒ NƯỚC": loaiPk="Đồng hồ nước"; break;
                case "LỌC Y": loaiPk="Lọc Y"; break;
                case "NỐI MỀM": loaiPk="Nối mềm"; break;
                case "MĂNG SÔNG": loaiPk="Măng sông"; break;
                case "XI PHÔNG": loaiPk="Xi phông"; break;
                case "ĐẦU PHUN": loaiPk=CoChu(ten,"HEAD UP|UPRIGHT") ? "Đầu phun hướng lên" :
                    CoChu(ten,"HEAD DOWN|PENDENT") ? "Đầu phun hướng xuống" : "Đầu phun"; break;
                case "VAN":
                    loaiPk=CoChu(ten,"ZW209|ZW209FP|PRESSURE REDUCING|VAN GIAM AP") ? "Van giảm áp" :
                        CoChu(ten,"ALARM CHECK VALVE|VAN BAO DONG") ? "Van báo động" :
                        CoChu(ten,"MOTOR CONTROL VALVE|MOTORIZED CONTROL VALVE|VAN DIEU KHIEN") ? "Van điều khiển điện" :
                        CoChu(ten,"BUTTERFLY|VAN BUOM") ? "Van bướm" :
                        CoChu(ten,"CHECK VALVE|VAN MOT CHIEU") ? "Van một chiều" :
                        CoChu(ten,"GATE VALVE|VAN CONG") ? "Van cổng" :
                        CoChu(ten,"BALL VALVE|VAN BI") ? "Van bi" :
                        CoChu(ten,"BALANCING|CAN BANG") ? "Van cân bằng" : "Van";
                    if(loaiPk=="Van") n.Loi=Ghep(n.Loi,"Chưa rõ kiểu van");
                    break;
                case "NẮP": loaiPk="Nắp bịt"; break;
                case "MẶT BÍCH": loaiPk="Mặt bích"; break;
                case "NỐI":
                    loaiPk=mang && ChiaDoanMEP.PhuKienDaDat(n.E) ? "Nối thẳng" :
                        CoChu(ten,"NIPPLE") ? "Kép" : CoChu(ten,"RAC CO|UNION") ? "Nối tháo lắp" : "Đầu nối";
                    if(loaiPk=="Đầu nối") n.Loi=Ghep(n.Loi,"Chưa rõ kiểu đầu nối");
                    break;
                default: loaiPk="Phụ kiện cần xác định"; break;
            }
            if(daus.Length==0 && string.IsNullOrWhiteSpace(co)) n.Loi=Ghep(n.Loi,"Thiếu cỡ đầu nối");
            var chiTiet = new List<string>();
            if(!mang)
            {
                if(CoChu(ten,"THREADED|REN")) chiTiet.Add("ren");
                else if(CoChu(ten,"WELDED|WELD|HAN")) chiTiet.Add("hàn");
                else if(CoChu(ten,"GROOVED|RANH")) chiTiet.Add("rãnh");
            }
            if(n.Ma=="CO" && CoChu(ten,"LONG RADIUS|BAN KINH DAI")) chiTiet.Add("R dài");
            else if(n.Ma=="CO" && CoChu(ten,"SHORT RADIUS|BAN KINH NGAN")) chiTiet.Add("R ngắn");
            n.Co=co;
            var loaiVatTu = nhua ? " " + n.Nhom : n.KieuMang == null ? "" : " " + n.KieuMang.ToLowerInvariant();
            n.DienGiai=(loaiPk+loaiVatTu+" "+co+(cap.Length>0?" "+cap:"")).Trim()+
                (chiTiet.Count>0?" · "+string.Join(", ",chiTiet):"");
            n.DienGiaiNen=n.DienGiai;
            if(mang)n.DienGiai=GhiThongSoMang(n.DienGiai,doDay,hoanThien,mau,nap);
        }

        static string GhiThongSoMang(string ten,string day,string hoanThien,string mau,string nap)
        {
            if(day.Length>0)ten+=" × T"+day;
            return string.Join(" · ",new[]{ten,hoanThien,mau,nap}.Where(s=>s.Length>0));
        }

        static string DoDay(Element e, ParameterMap thamSo, Element kieu)
        {
            foreach(var source in new[]{e,kieu})
                foreach(var name in new[]{"Chiều dày","Độ dày tôn","Tray Thickness","Sheet Thickness"})
                {
                    if (source == e && !thamSo.Contains(name)) continue;
                    var p=source?.LookupParameter(name);
                    if(p?.HasValue!=true)continue;
                    if(p.StorageType==StorageType.Double&&p.Definition.GetDataType()==SpecTypeId.Length)
                        return So(p.AsDouble()*304.8)+" mm";
                    var v=p.StorageType==StorageType.String?p.AsString():p.AsValueString();
                    if(!string.IsNullOrWhiteSpace(v))return v.Trim();
                }
            return "";
        }

        static string GiaTri(Element e, ParameterMap thamSo, Element kieu, Dictionary<(ElementId Id, string Ten), string> cacheKieu,
            params string[] names)
        {
            string Doc(Element phanTu, string ten)
            {
                var p = phanTu.LookupParameter(ten);
                if (p?.HasValue != true) return "";
                var v = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                return string.IsNullOrWhiteSpace(v) ? "" : v.Trim();
            }

            foreach (var ten in names)
            {
                if (!thamSo.Contains(ten)) continue;
                var v = Doc(e, ten);
                if (v.Length > 0) return v;
            }
            if (kieu == null) return "";
            foreach (var ten in names)
            {
                var key = (kieu.Id, ten);
                if (!cacheKieu.TryGetValue(key, out var v)) cacheKieu[key] = v = Doc(kieu, ten);
                if (v.Length > 0) return v;
            }
            return "";
        }

        static double Goc(DauQuyCach a,DauQuyCach b)
            => Math.Acos(Math.Max(-1,Math.Min(1,a.Huong.DotProduct(b.Huong))))*180/Math.PI;

        static Match MaVatLieu(string s) => Regex.Match(s??"", @"(?<![A-Z0-9])(PN|SCH)[\s_-]*(\d+(?:[.,]\d+)?)(?![A-Z0-9])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        static Nut DocMot(Document doc, Element e, Dictionary<ElementId, Element> traPhanTu = null)
        {
            Element Lay(ElementId id)
            {
                if (id == ElementId.InvalidElementId) return null;
                if (traPhanTu == null) return doc.GetElement(id);
                if (!traPhanTu.TryGetValue(id, out var phanTu)) traPhanTu[id] = phanTu = doc.GetElement(id);
                return phanTu;
            }

            var type = Lay(e.GetTypeId());
            var family = (e as FamilyInstance)?.Symbol?.FamilyName;
            var tenKieu = type?.Name ?? e.Name;
            var n = new Nut
            {
                E = e,
                Id = Compat.Id(e.Id),
                KieuRevit = type,
                Kieu = string.Join(" · ", new[] { family, tenKieu }.Where(x => !string.IsNullOrWhiteSpace(x))),
                TenNguonRevit = DocMangKL.TenFamilyVaType(family ?? (type as ElementType)?.FamilyName, tenKieu)
            };
            var cat=Cat(e);
            bool cap=cat==BuiltInCategory.OST_CableTray||cat==BuiltInCategory.OST_CableTrayFitting;
            n.Nhom=cap?"Thang máng cáp":"Chưa phân loại";
            bool thietBi = LoaiThietBi.Contains(cat);
            var heTrucTiep = cap ? null : e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            var kieuHe = heTrucTiep?.StorageType == StorageType.ElementId ? Lay(heTrucTiep.AsElementId()) as MEPSystemType : null;
            var ht = kieuHe as PipingSystemType;
            if (!cap && ht == null) ht = Lay(ChiaDoanMEP.HeOngDaLuu(e)) as PipingSystemType;
            if (thietBi && ht == null)
                ht = n.DauNoi.Where(c => c.Domain == Domain.DomainPiping)
                    .Select(c => c.MEPSystem).OfType<PipingSystem>()
                    .Select(sys => doc.GetElement(sys.GetTypeId()) as PipingSystemType).Where(x => x != null)
                    .OrderBy(x => x.SystemClassification == MEPSystemClassification.DomesticColdWater ? 0 :
                        x.SystemClassification == MEPSystemClassification.DomesticHotWater ? 1 : 2)
                    .ThenBy(x => Compat.Id(x.Id)).FirstOrDefault();
            n.He=cap?Chu(e,BuiltInParameter.RBS_CTC_SERVICE_TYPE):Chu(e,BuiltInParameter.RBS_SYSTEM_NAME_PARAM);
            n.LoaiHe = cap ? n.He : kieuHe != null ? kieuHe.Name : DocMangKL.TenLoaiHeTuDauNoi(e, ongGio: false);
            if (!cap && string.IsNullOrWhiteSpace(n.LoaiHe)) n.LoaiHe = ht?.Name;
            if(string.IsNullOrWhiteSpace(n.He)) n.He=ht?.Name;
            n.HeDat=HeDatHang(cap,ht,n.He,cat==BuiltInCategory.OST_Sprinklers || cat==BuiltInCategory.OST_FireAlarmDevices);
            if (cat == BuiltInCategory.OST_MechanicalEquipment && LaThapGiaiNhiet(n.Kieu))
                n.HeDat = MenuHeBocKL.Chiller;
            else if (cat == BuiltInCategory.OST_MechanicalEquipment && string.IsNullOrEmpty(n.HeDat) &&
                CoChu(TuKhoa(n.Kieu), "SEWAGE PUMP|BOM NUOC THAI"))
                n.HeDat = "Thoát nước thải";
            else if (cat == BuiltInCategory.OST_MechanicalEquipment && LaBeQuanTinh(family))
            {
                if (string.IsNullOrEmpty(n.HeDat)) GanHeBeQuanTinh(doc, n);
                if (string.IsNullOrEmpty(n.HeDat))
                {
                    n.HeDat = MenuHeBocKL.Khac;
                    n.Loi = Ghep(n.Loi, "Chưa xác định được thiết bị đặt trên bệ quán tính");
                }
            }
            else if (thietBi && string.IsNullOrEmpty(n.HeDat))
            {
                n.HeDat = MenuHeBocKL.Khac;
                if (cat == BuiltInCategory.OST_MechanicalEquipment)
                {
                    var tenHo = TuKhoa(family);
                    var dauOng = n.DauNoi.Where(c => c.Domain == Domain.DomainPiping &&
                        c.ConnectorType == ConnectorType.End).ToArray();
                    if (CoChu(tenHo, "BON INOX") && dauOng.Length > 0 &&
                        dauOng.All(c => c.PipeSystemType == PipeSystemType.DomesticColdWater))
                    {
                        n.HeDat = MenuHeBocKL.CapNuoc;
                        if (!dauOng.Any(c => c.IsConnected))
                            n.GhiChuDat = "Đầu nối khai báo cấp nước lạnh, chưa nối vào tuyến ống.";
                    }
                    else
                    {
                        n.Loi = Ghep(n.Loi, dauOng.Length == 0 && CoChu(tenHo, "SAND FILTER[0-9]*|LOC CAT")
                            ? "Bộ lọc cát thiếu đầu nối ống. Xác nhận hệ theo sơ đồ đường ống."
                            : "Thiết bị chưa xác định hệ");
                    }
                }
            }
            var vl=e.get_Parameter(BuiltInParameter.RBS_PIPE_MATERIAL_PARAM);
            n.VatLieu=vl?.StorageType==StorageType.ElementId?(Lay(vl.AsElementId()) as Material)?.Name:vl?.AsValueString();
            if (!cap)
            {
                var ten=TuKhoa(n.VatLieu);
                if(!LaVl(ten)) ten=TuKhoa(n.Kieu);
                n.Nhom = cat==BuiltInCategory.OST_Sprinklers ? "Thép chữa cháy" : NhomOng(ten,
                    ht?.SystemClassification.ToString(), n.He, ht?.Name, ht?.Abbreviation);
            }
            if(e is Pipe)
            {
                if(string.IsNullOrWhiteSpace(n.VatLieu) && n.Nhom!="Chưa phân loại")n.VatLieu=n.Nhom.StartsWith("Thép")?"Thép":n.Nhom;
            }

            string[] co;
            if(e is Pipe)
            {
                double dn=Mm(e,BuiltInParameter.RBS_PIPE_DIAMETER_PARAM),od=Mm(e,BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
                co=dn>0?new[]{"DN"+So(dn)+(od>0&&Math.Abs(dn-od)>0.1?" / Ø ngoài "+So(od):"")}:Array.Empty<string>();
                n.Ma="ỐNG";
            }
            else if(e is CableTray)
            {
                n.KieuMang = LoaiDoanCap(e);
                double w = Mm(e, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM), h0 = Mm(e, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM);
                co = w > 0 && h0 > 0 ? new[] { So(w) + "×" + So(h0) } : Array.Empty<string>();
                n.Ma = n.KieuMang == MenuHeBocKL.KhayCap ? "KHAY CÁP" : n.KieuMang.ToUpperInvariant();
            }
            else
            {
                co=n.DauNoi.Select(c=>
                {
                    if(c.Shape==ConnectorProfileType.Round&&c.Radius>0)return "Ø"+So(2*c.Radius*304.8);
                    if(c.Shape==ConnectorProfileType.Rectangular&&c.Width>0&&c.Height>0)return So(c.Width*304.8)+"×"+So(c.Height*304.8);
                    return null;
                }).Where(x=>x!=null).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                n.Ma=thietBi ? "THIẾT BỊ" : MaPhuKien(e,cat);
            }
            n.Co=string.Join(" → ",co);
            if (n.Ma == "MẶT BÍCH" && e is FamilyInstance fi && co.Length == 0)
            {
                var dn = DnMatBich(e, type);
                if (dn > 0) n.Co = "DN" + So(dn);
                GanHeMatBich(n, fi, dn);
            }
            var vitri = e.Location;
            if(n.DoanThang)
            {
                var v=Mm(e,BuiltInParameter.CURVE_ELEM_LENGTH)/1000;
                n.Duong=(vitri as LocationCurve)?.Curve;
                n.Dai=v>0?v:n.Duong?.Length*Met;
                n.DaiCayDaChia = ChiaDoanMEP.DaiCay(e);
            }
            var point=(vitri as LocationPoint)?.Point??n.Duong?.Evaluate(0.5,true);
            if (point == null && e.get_BoundingBox(null) is BoundingBoxXYZ bb)
                point = (bb.Min + bb.Max) / 2;
            n.Z=point?.Z*Met;
            n.Tang=(Lay(e.LevelId) as Level)?.Name;
            if(!thietBi && string.IsNullOrWhiteSpace(n.Co)) n.Loi=Ghep(n.Loi,"Thiếu cỡ");
            if(n.DoanThang && (!n.Dai.HasValue||n.Dai<=0)){n.Dai=null;n.Loi=Ghep(n.Loi,"Thiếu chiều dài");}
            if(n.Ong&&n.Nhom=="Chưa phân loại") n.Loi=Ghep(n.Loi,"Kiểm tra vật liệu / hệ");
            if(n.Ma=="PK") n.Loi=Ghep(n.Loi,"Chưa nhận diện được loại phụ kiện. Đối chiếu hình dạng và quy cách.");
            return n;
        }



        static string LoaiCapTheoTen(string ten)
        {
            var kieu = TuKhoa(ten);
            if (CoChu(kieu, "LADDER|THANG CAP")) return MenuHeBocKL.ThangCap;
            if (CoChu(kieu, "PERFORATED|DOT LO")) return MenuHeBocKL.KhayCap;
            if (CoChu(kieu, "CABLE TRAY|MANG CAP")) return MenuHeBocKL.MangCap;
            return null;
        }

        static string LoaiDoanCap(Element e) =>
            LoaiCapTheoTen(e.Document.GetElement(e.GetTypeId())?.Name) ?? MenuHeBocKL.MangCap;

        static string LoaiPhuKienCap(Nut n, List<Nut> gan)
        {
            var theoTen = LoaiCapTheoTen(n.Kieu);
            if (theoTen == MenuHeBocKL.ThangCap || theoTen == MenuHeBocKL.KhayCap) return theoTen;
            var ke = KetNoi(n.E, n.DauNoi).Select(x => x.Chu).OfType<CableTray>().Select(LoaiDoanCap).Distinct().ToArray();
            if (ke.Length == 0)
                ke = gan.Select(x => x.KieuMang).Where(s => s != null).Distinct().ToArray();
            return ke.Length == 1 ? ke[0] : ke.Length == 0 ? theoTen : null;
        }

        static bool LaBeQuanTinh(string family) => CoChu(TuKhoa(family), "BE QUAN TINH|INERTIA BASE");

        static void GanHeBeQuanTinh(Document doc, Nut n)
        {
            var b = n.E.get_BoundingBox(null);
            if (b == null) return;
            const double saiSo = 25.0 / 304.8;
            var min = new XYZ(b.Min.X, b.Min.Y, b.Max.Z - saiSo);
            var max = new XYZ(b.Max.X, b.Max.Y, b.Max.Z + saiSo);
            double area = (b.Max.X - b.Min.X) * (b.Max.Y - b.Min.Y);
            if (area <= 0) return;
            using (var col = new FilteredElementCollector(doc))
            {
                var matches = col.OfCategory(BuiltInCategory.OST_MechanicalEquipment).WhereElementIsNotElementType()
                    .WherePasses(new BoundingBoxIntersectsFilter(new Outline(min, max))).OfType<FamilyInstance>()
                    .Where(x => x.Id != n.E.Id && !LaBeQuanTinh(x.Symbol.FamilyName) &&
                        Cong(x).Any(c => c.Domain == Domain.DomainPiping && c.ConnectorType == ConnectorType.End && c.IsConnected))
                    .Where(x =>
                    {
                        var a = x.get_BoundingBox(null);
                        if (a == null || Math.Abs(a.Min.Z - b.Max.Z) > saiSo) return false;
                        double w = Math.Max(0, Math.Min(a.Max.X, b.Max.X) - Math.Max(a.Min.X, b.Min.X));
                        double h = Math.Max(0, Math.Min(a.Max.Y, b.Max.Y) - Math.Max(a.Min.Y, b.Min.Y));
                        return w * h >= .7 * area;
                    }).Take(2).ToList();
                if (matches.Count != 1) return;
                var equipment = DocMot(doc, matches[0]);
                if (equipment.HeDat != MenuHeBocKL.Chiller) return;
                n.HeDat = equipment.HeDat;
                n.He = equipment.He;
                n.LoaiHe = equipment.LoaiHe;
                n.GanVoi.Add(equipment.Id);
            }
        }

        static void ThemVatTuChillerTheoTuyen(Document doc, Dictionary<long, Nut> ds)
        {
            using (var col = new FilteredElementCollector(doc))
            {
                var cats = new[] { BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_MechanicalEquipment };
                var candidates = col.WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType()
                    .OfType<FamilyInstance>().Where(e => !ds.ContainsKey(Compat.Id(e.Id)) &&
                        (LaBeQuanTinh(e.Symbol.FamilyName) ||
                         CoChu(TuKhoa(e.Symbol.FamilyName), "SLIPONFLANGE|SLIP ON FLANGE")));
                foreach (var e in candidates)
                {
                    var n = DocMot(doc, e);
                    if (n.HeDat == MenuHeBocKL.Chiller && n.GanVoi.Any(ds.ContainsKey))
                        ds.Add(n.Id, n);
                }
            }
            foreach (var n in ds.Values.Where(n => n.GanVoi.Count > 0))
            {
                var owner = n.GanVoi.FirstOrDefault(ds.ContainsKey);
                if (owner == 0) continue;
                n.Noi.Add(owner);
                ds[owner].Noi.Add(n.Id);
            }
        }


        static double DnMatBich(Element e, Element type)
        {
            foreach (var name in new[] { "SlipOnFlange_Nominal Diameter", "Conector_Nominal Diameter",
                "Connector_Nominal Diameter", "Nominal Diameter", "Đường kính danh nghĩa", "DN" })
            {
                foreach (var source in new[] { e, type })
                {
                    var p = source?.LookupParameter(name);
                    if (p?.HasValue != true) continue;
                    if (p.StorageType == StorageType.Double && p.Definition.GetDataType() == SpecTypeId.Length && p.AsDouble() > 0)
                        return p.AsDouble() * 304.8;
                }
            }
            return 0;
        }

        static void GanHeMatBich(Nut n, FamilyInstance fi, double dn)
        {
            if (!CoChu(TuKhoa(n.Kieu), "SLIPONFLANGE|SLIP ON FLANGE")) return;
            var box = fi.get_BoundingBox(null);
            if (box == null) return;
            var center = (box.Min + box.Max) / 2;
            var transform = fi.GetTransform();
            var axes = new[] { transform.BasisX, transform.BasisY, transform.BasisZ };
            const double gan = 65.0 / 304.8;
            var pad = new XYZ(gan, gan, gan);
            using (var pipes = new FilteredElementCollector(fi.Document))
            {
                var nearby = pipes.OfClass(typeof(Pipe))
                    .WherePasses(new BoundingBoxIntersectsFilter(new Outline(center - pad, center + pad)))
                    .Cast<Pipe>()
                    .SelectMany(pipe => Cong(pipe).Where(c => c.ConnectorType == ConnectorType.End &&
                        c.Shape == ConnectorProfileType.Round && c.Radius > 0 && c.IsConnected)
                        .Select(c => new { Pipe = pipe, Port = c, Offset = center - c.Origin,
                            Axis = c.CoordinateSystem.BasisZ, Dn = Mm(pipe, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM) }))
                    .Where(x => x.Offset.GetLength() <= gan && x.Offset.CrossProduct(x.Axis).GetLength() <= 1.0 / 304.8 &&
                        axes.Any(axis => Math.Abs(axis.DotProduct(x.Axis)) > .999) && x.Dn > 0)
                    .ToList();
                if (nearby.Count == 0) return;
                if (dn <= 0) dn = nearby[0].Dn;
                if (nearby.Any(x => Math.Abs(x.Dn - dn) > .5))
                {
                    n.Loi = Ghep(n.Loi, "DN mặt bích hoặc các ống kề không trùng nhau");
                    return;
                }
                n.Co = "DN" + So(dn);
                var heOng = nearby.Select(x => DocMot(fi.Document, x.Pipe)).Where(x => !string.IsNullOrEmpty(x.HeDat)).ToList();
                var he = heOng.Select(x => x.HeDat).Distinct().ToArray();
                if (he.Length != 1)
                {
                    if (he.Length > 1) n.Loi = Ghep(n.Loi, "Có nhiều hệ ống kề mặt bích");
                    return;
                }
                var adjacent = heOng[0];
                n.HeDat = n.HeDat ?? adjacent.HeDat;
                if (n.HeDat == adjacent.HeDat)
                    n.GanVoi.AddRange(heOng.Select(x => x.Id).Distinct());
                if (string.IsNullOrWhiteSpace(n.He))
                    n.He = string.Join(" / ", heOng.Select(x => x.He).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
                if (n.Nhom == "Chưa phân loại" && heOng.Select(x => x.Nhom).Distinct().Count() == 1) n.Nhom = adjacent.Nhom;
                if (string.IsNullOrWhiteSpace(n.VatLieu) && heOng.Select(x => x.VatLieu).Distinct().Count() == 1) n.VatLieu = adjacent.VatLieu;
            }
        }


        static string HeDatHang(bool cap,PipingSystemType ht,string he,bool sprinkler)
        {
            if(cap)return MenuHeBocKL.Mang;
            if(sprinkler)return "PCCC";
            var ten=TuKhoa(ht?.Name);
            var abbr=TuKhoa(ht?.Abbreviation).Trim();
            if(abbr.Length==0&&ht==null)abbr=TuKhoa(he).Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"";
            var phanLoai=ht?.SystemClassification.ToString()??"";
            if(CoChu(ten,"CONDENSATE|NUOC NGUNG")||phanLoai=="CondensateDrain"||abbr=="CDP")return "Nước ngưng";
            if(phanLoai.StartsWith("FireProtect",StringComparison.Ordinal)||CoChu(abbr,"FSP|FP|PCCC"))return "PCCC";
            if(LaHeChiller(ten,abbr))return MenuHeBocKL.Chiller;
            if(phanLoai=="DomesticHotWater"||CoChu(abbr,"HW|DHW|HWC"))return "Cấp nước nóng";
            if(phanLoai=="DomesticColdWater"||CoChu(abbr,"CW|DCW|WS"))return "Cấp nước";
            if(CoChu(abbr,"RWP|RW")||phanLoai=="Storm")return "Thoát nước mưa";
            if(CoChu(abbr,"VP")||phanLoai=="Vent")return "Thông hơi";
            if(abbr=="SP")return "Thoát phân";
            if(abbr=="WP")return "Thoát nước thải";
            if(abbr=="DP")return "Thoát nước DP";
            if(abbr=="RO")return "Nước RO";
            if(abbr=="MP")return "Hệ MP";
            if(phanLoai=="Sanitary")return "Thoát nước";
            if(phanLoai=="SupplyHydronic"||phanLoai=="ReturnHydronic")return "Nước tuần hoàn";
            return null;
        }

        internal static bool LaThapGiaiNhiet(string ten)
            => CoChu(TuKhoa(ten), "COOLING TOWER|THAP GIAI NHIET");

        internal static bool LaHeChiller(string ten, string vietTat)
            => CoChu(TuKhoa(ten), "CHILLER|CHILEER|CONDENSER WATER|NUOC GIAI NHIET") ||
               CoChu(TuKhoa(vietTat), "CHWS|CHWR|CHW|CHS|CHR|CWS|CWR");

        internal static string HeThietBiOng(Document doc, Element e)
        {
            if (!HopLe(e) || Cat(e) != BuiltInCategory.OST_MechanicalEquipment) return null;
            return DocMot(doc, e).HeDat;
        }

        const string NhuaUpvc = "UPVC|U PVC|PVC U|PVCU|PVC";
        const string NhuaPpr = "PPR|PP R";
        const string KimLoai = "STEEL|BLACKSTEEL|THEP|STAINLESS|INOX|GALVANIZED";
        internal static string NhomChiaOng(Document doc, Pipe pipe)
        {
            var n = DocMot(doc, pipe);
            return n.Nhom == "Chưa phân loại" && CoChu(TuKhoa(n.VatLieu + " " + n.Kieu), KimLoai) ? "Thép" : n.Nhom;
        }

        static string NhomOng(string ten, string loaiHe, params string[] he)
        {
            if (CoChu(ten,NhuaUpvc)) return "uPVC";
            if (CoChu(ten,NhuaPpr)) return "PPR";
            if (CoChu(ten,KimLoai))
            {
                var nh=NhomHe.NhanDien(loaiHe,he);
                if(nh==LoaiGiaDo.OngPCCC)return "Thép chữa cháy";
                if(nh==LoaiGiaDo.OngChiller || he.Any(x => LaHeChiller(x, x)))return "Thép Chiller";
            }
            return "Chưa phân loại";
        }
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> MauTu =
            new System.Collections.Concurrent.ConcurrentDictionary<string, Regex>(StringComparer.Ordinal);
        static bool CoChu(string ten, string tu) => MauTu.GetOrAdd(tu,
            mau => new Regex(@"(^|[^A-Z0-9])(" + mau + @")([^A-Z0-9]|$)")).IsMatch(ten ?? "");
        static bool LaVl(string ten)=>CoChu(ten,NhuaUpvc+"|"+NhuaPpr+"|"+KimLoai);
        static string TuKhoa(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char c in s.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark) continue;
                char x = c == 'đ' || c == 'Đ' ? 'D' : char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ';
                if (x != ' ' || sb.Length == 0 || sb[sb.Length - 1] != ' ') sb.Append(x);
            }
            return sb.ToString();
        }
        static string Ghep(string a,string b)=>string.IsNullOrEmpty(a)?b:a+" · "+b;
        static string So(double d)=>d.ToString("0.#",CultureInfo.InvariantCulture);
        static double Mm(Element e,BuiltInParameter p)=>(e.get_Parameter(p)?.AsDouble()??0)*304.8;
        static string Chu(Element e,BuiltInParameter p)
        {
            var q=e.get_Parameter(p);return q?.StorageType==StorageType.String?q.AsString():q?.AsValueString();
        }

        static string MaPhuKien(Element e,BuiltInCategory cat)
        {
            if(cat==BuiltInCategory.OST_Sprinklers)return "ĐẦU PHUN";
            var fi=e as FamilyInstance;
            var pv=fi?.Symbol?.Family?.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
            string part=(fi?.MEPModel as MechanicalFitting)?.PartType.ToString()??
                (pv?.StorageType==StorageType.Integer?((PartType)pv.AsInteger()).ToString():"");
            string ten=TuKhoa((fi?.Symbol?.FamilyName??"")+" "+e.Name);
            if(CoChu(ten,"VAN|VALVE|ZW209|ZW209FP"))return "VAN";
            if (cat == BuiltInCategory.OST_PipeAccessory && CoChu(ten,"WATER METER|WATER METERS|DONG HO NUOC"))
                return "ĐỒNG HỒ NƯỚC";
            if (cat == BuiltInCategory.OST_CableTrayFitting && CoChu(ten,"CROSS|NGA TU|CHU THAP"))
                return "CHỮ THẬP";
            if (cat == BuiltInCategory.OST_PipeAccessory && MaPhuKienTheoTen(ten) is string ma) return ma;
            switch(part)
            {
                case "Elbow": return "CO";
                case "Tee": case "TapAdjustable": case "TapPerpendicular": return "TÊ";
                case "Wye": case "LateralTee": return "Y";
                case "Cross": return "CHỮ THẬP";
                case "Transition": return "CÔN";
                case "Union": return CoChu(ten,"MANG SONG|COUPLING|SOCKET")?"MĂNG SÔNG":"NỐI";
                case "Cap": return "NẮP";
                case "Flange": return "MẶT BÍCH";
                case "Valve": return "VAN";
            }
            if (cat == BuiltInCategory.OST_PipeFitting && !CoChu(ten,"BLIND FLANGE|MAT BICH MU") &&
                MaPhuKienTheoTen(ten) == "MẶT BÍCH") return "MẶT BÍCH";
            if(CoChu(ten,"BEND|ELBOW|CO")) return "CO";
            if(CoChu(ten,"TEE|TE")) return "TÊ";
            if(CoChu(ten,"REDUCER|TRANSITION|CON THU")) return "CÔN";
            if(CoChu(ten,"TAKEOFF|BRANCH CONNECTOR")) return "CHÂN RẼ";
            if(CoChu(ten,"SIPHON|SINFON|SINPHON|P TRAP")) return "XI PHÔNG";
            if(CoChu(ten,"MANG SONG|COUPLING|SOCKET")) return "MĂNG SÔNG";
            if(CoChu(ten,"UNION")) return "NỐI";
            return "PK";
        }

        internal static string MaPhuKienTheoTen(string ten)
        {
            ten = TuKhoa(ten);
            if (CoChu(ten, "Y STRAINER|YSTRAINER|LOC Y|Y LOC")) return "LỌC Y";
            if (CoChu(ten, "FLEXIBLE|BELLOWS|NOI MEM")) return "NỐI MỀM";
            if (CoChu(ten, "FLANGE|SLIPONFLANGE|MAT BICH")) return "MẶT BÍCH";
            return null;
        }
    }
}
