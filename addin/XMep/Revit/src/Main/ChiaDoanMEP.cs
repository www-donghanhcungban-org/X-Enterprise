using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Plumbing;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    public enum LoaiChiaMEP { Upvc, Thep, MangCap }

    internal static class ChiaDoanMEP
    {
        internal const string TenLenh = "Chia Pipe và thang máng cáp";
        internal const int DaiToiThieu = 100, DaiToiDa = 12000;
        const double Mm = 304.8;
        const double SaiSo = 0.5 / Mm;
        const double DuNhoNhat = 100 / Mm;
        static readonly Guid Khoa = new Guid("f3518086-218b-41e9-bbc7-a161ea4b72ed");

        internal sealed class KetQua
        {
            public readonly List<ElementId> Doan = new List<ElementId>();
            public readonly List<ElementId> Noi = new List<ElementId>();
            public int DauNong;
        }

        internal static string TenLoai(LoaiChiaMEP loai)
        {
            switch (loai)
            {
                case LoaiChiaMEP.Upvc: return "Ống uPVC";
                case LoaiChiaMEP.Thep: return "Ống thép";
                default: return "Thang máng cáp";
            }
        }

        internal static IReadOnlyList<(long Id, string Ten)> PhuKienMang(Document doc)
            => new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol))
                .OfCategory(BuiltInCategory.OST_CableTrayFitting).Cast<FamilySymbol>()
                .Where(s => LaNoiMang(s))
                .OrderBy(s => s.FamilyName).ThenBy(s => s.Name)
                .Select(s => (Compat.Id(s.Id), s.FamilyName + " · " + s.Name)).ToList();

        static bool LaNoiMang(FamilySymbol symbol)
        {
            string ten = (symbol.FamilyName + " " + symbol.Name).ToUpperInvariant();
            var part = symbol.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
            return part?.StorageType == StorageType.Integer && part.AsInteger() == (int)PartType.Union ||
                ten.Contains("UNION") || ten.Contains("COUPLING") || ten.Contains("NỐI");
        }

        static bool HopLoai(Element e, LoaiChiaMEP loai)
        {
            if (loai == LoaiChiaMEP.MangCap) return e is CableTray;
            if (!(e is Pipe p)) return false;
            var nhom = DocKLOngMang.NhomChiaOng(p.Document, p);
            return loai == LoaiChiaMEP.Upvc ? nhom == "uPVC" : nhom.StartsWith("Thép", StringComparison.Ordinal);
        }

        internal static void Chay(NguCanh nc, TuyChonDoiKieu tc)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            var view = nc.UiDoc.ActiveView;
            string ten = TenLoai(tc.LoaiChia);
            bc.PhamVi = (tc.CaView ? "Cả view " + view?.Name : "Tự chọn") + " · " + ten + " · L" + tc.DaiDoanMm;
            if (tc.DaiDoanMm < DaiToiThieu || tc.DaiDoanMm > DaiToiDa)
            {
                bc.KhongCoGiDeLam("Chiều dài đoạn nằm ngoài khoảng cho phép.");
                return;
            }
            List<Element> ds;
            if (tc.CaView)
            {
                if (view == null || !FilteredElementCollector.IsViewValidForElementIteration(doc, view.Id))
                {
                    bc.KhongCoGiDeLam("Mở view mô hình trước khi chia.");
                    return;
                }
                ds = new FilteredElementCollector(doc, view.Id)
                    .OfClass(tc.LoaiChia == LoaiChiaMEP.MangCap ? typeof(CableTray) : typeof(Pipe))
                    .WhereElementIsNotElementType().Where(e => HopLoai(e, tc.LoaiChia)).ToList();
            }
            else ds = nc.DangChonHoacQuet(e => HopLoai(e, tc.LoaiChia), "Chọn " + ten + " cần chia.", out _).ToList();
            if (ds.Count == 0)
            {
                bc.KhongCoGiDeLam("Không có " + ten + " trong phạm vi chọn.");
                return;
            }

            bc.DauVao(ds.Select(e => Compat.Id(e.Id)));
            var dai = tc.DaiDoanMm / Mm;
            var viec = ds.Where(e => (e.Location as LocationCurve)?.Curve is Line l &&
                l.IsBound && l.Length > dai + SaiSo).Select(e => e.Id).Distinct().ToList();
            var boQua = ds.Select(e => e.Id).Except(viec).Select(Compat.Id).ToList();
            if (boQua.Count > 0) bc.Xong("Đoạn đã đủ ngắn hoặc ngoài phạm vi chia thẳng", boQua);
            var ketQua = new Dictionary<ElementId, KetQua>();
            if (viec.Count == 0) return;
            var ok = GiaoDich.TungPhanTuRieng(nc, TenLenh, viec, id =>
            {
                var kq = ChiaMot((MEPCurve)doc.GetElement(id), tc.DaiDoanMm,
                    tc.LoaiChia == LoaiChiaMEP.Upvc && tc.DungDauNong, tc.PhuKienMangId);
                ketQua[id] = kq;
            }, id => ten, canhBaoLaLoi: _ => true, loToiDa: 20);

            if (ok.Count > 0)
            {
                var sau = ok.Select(id => ketQua[id]).ToList();
                bc.Xong($"Chia {ok.Count} đoạn · {sau.Sum(k => k.Doan.Count)} đoạn sau chia · {sau.Sum(k => k.Noi.Count)} phụ kiện · {sau.Sum(k => k.DauNong)} đầu nong",
                    ok.Select(Compat.Id), sau.SelectMany(k => k.Doan.Concat(k.Noi)).Select(Compat.Id));
            }
        }

        internal static IReadOnlyList<double> KeHoach(double dai, double chuan)
        {
            int so = (int)Math.Ceiling((dai - SaiSo) / chuan);
            if (so <= 1) return new[] { dai };
            if (so > 500) throw new InvalidOperationException("Một phần tử cần quá 500 đoạn. Chọn chiều dài lớn hơn.");
            var ds = Enumerable.Repeat(chuan, so).ToArray();
            ds[so - 1] = dai - (so - 1) * chuan;
            if (ds[so - 1] < DuNhoNhat)
                ds[so - 2] = ds[so - 1] = (ds[so - 2] + ds[so - 1]) / 2;
            return ds;
        }

        static IEnumerable<Connector> Dau(MEPCurve e)
            => e.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End);

        static Connector Gan(MEPCurve e, XYZ p)
            => Dau(e).OrderBy(c => c.Origin.DistanceTo(p)).First();

        static IEnumerable<Connector> Doi(Connector c)
            => c.IsConnected ? c.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != c.Owner.Id &&
                r.Domain == c.Domain && r.ConnectorType != ConnectorType.Logical && c.IsConnectedTo(r)) : Enumerable.Empty<Connector>();

        static Connector[] DauDoi(MEPCurve e) => Dau(e).SelectMany(Doi).ToArray();

        static Connector DauNoiCuaDoc(Document doc, (ElementId Id, int Cong) key)
        {
            var e = doc.GetElement(key.Id);
            var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            return cm?.Lookup(key.Cong);
        }

        static CableTray CatMang(CableTray tray, XYZ p)
        {
            var doc = tray.Document;
            var line = (Line)((LocationCurve)tray.Location).Curve;
            var a = line.GetEndPoint(0);
            var b = line.GetEndPoint(1);
            var cuoi = Gan(tray, b);
            var doi = Doi(cuoi).Select(c => (c.Owner.Id, c.Id)).ToList();
            foreach (var key in doi) cuoi.DisconnectFrom(DauNoiCuaDoc(doc, key));
            var copyId = ElementTransformUtils.CopyElement(doc, tray.Id, XYZ.Zero).Single();
            var copy = (CableTray)doc.GetElement(copyId);
            ((LocationCurve)tray.Location).Curve = Line.CreateBound(a, p);
            ((LocationCurve)copy.Location).Curve = Line.CreateBound(p, b);
            doc.Regenerate();
            foreach (var key in doi) Gan(copy, b).ConnectTo(DauNoiCuaDoc(doc, key));
            return copy;
        }

        static FamilyInstance DatNoi(Document doc, MEPCurve e, Connector a, Connector b, long phuKienMangId)
        {
            if (!(e is CableTray)) return doc.Create.NewUnionFitting(a, b);
            var kieu = doc.GetElement(e.GetTypeId());
            var quyTac = kieu.get_Parameter(BuiltInParameter.RBS_CURVETYPE_DEFAULT_UNION_PARAM);
            var cu = quyTac?.AsElementId() ?? ElementId.InvalidElementId;
            var moi = phuKienMangId > 0 ? Compat.Id(phuKienMangId) : cu;
            if (!(doc.GetElement(moi) is FamilySymbol symbol) || !LaNoiMang(symbol) ||
                (symbol.Category == null || Compat.Id(symbol.Category.Id) != (long)BuiltInCategory.OST_CableTrayFitting))
                throw new InvalidOperationException("Máng chưa có phụ kiện nối. Chọn family nối phù hợp trong hộp thoại.");
            if (moi == cu) return doc.Create.NewUnionFitting(a, b);
            if (quyTac == null || quyTac.IsReadOnly || !quyTac.Set(moi))
                throw new InvalidOperationException("Type máng không nhận phụ kiện nối đã chọn.");
            try
            {
                var x = doc.Create.NewUnionFitting(a, b);
                if (x?.GetTypeId() != moi) throw new InvalidOperationException("Revit đặt khác phụ kiện đã chọn.");
                return x;
            }
            finally
            {
                if (!quyTac.Set(cu)) throw new InvalidOperationException("Không khôi phục được cấu hình phụ kiện của type máng.");
            }
        }

        internal static KetQua ChiaMot(MEPCurve ong, int daiMm, bool dauNong, long phuKienMang)
        {
            if (daiMm < DaiToiThieu || daiMm > DaiToiDa) throw new ArgumentOutOfRangeException(nameof(daiMm));
            if (!(ong is Pipe) && !(ong is CableTray)) throw new ArgumentException("Chọn Pipe hoặc Cable Tray.");
            if (ong.Pinned || ong.GroupId != ElementId.InvalidElementId)
                throw new InvalidOperationException("Phần tử bị ghim hoặc thuộc Group.");
            if (!((ong.Location as LocationCurve)?.Curve is Line line) || !line.IsBound)
                throw new InvalidOperationException("Chỉ chia đoạn thẳng.");
            if (ong.ConnectorManager.Connectors.Cast<Connector>().Any(c =>
                c.ConnectorType == ConnectorType.Curve && Doi(c).Any()))
                throw new InvalidOperationException("Đoạn có nối nhánh trên thân. Cần xác định chỗ chia tránh nhánh.");
            var doc = ong.Document;
            var heOng = ong is Pipe ? HeOngDaBiet(ong) : ElementId.InvalidElementId;
            var dau = line.GetEndPoint(0);
            var cuoi = line.GetEndPoint(1);
            var dx = (cuoi - dau).Normalize();
            var chuan = daiMm / Mm;
            var keHoach = KeHoach(line.Length, chuan);
            var kq = new KetQua();
            kq.Doan.Add(ong.Id);
            if (keHoach.Count <= 1) return kq;

            var peersDau = Doi(Gan(ong, dau)).Select(c => (c.Owner.Id, c.Id)).ToList();
            var peersCuoi = Doi(Gan(ong, cuoi)).Select(c => (c.Owner.Id, c.Id)).ToList();
            var phanConLai = ong;
            var mocNong = new List<XYZ>();
            if (LaDauNong(ong, dau)) mocNong.Add(dau);
            if (LaDauNong(ong, cuoi)) mocNong.Add(cuoi);
            double s = 0;
            for (int i = 0; i + 1 < keHoach.Count; i++)
            {
                s += keHoach[i];
                var p = dau + dx * s;
                MEPCurve moi;
                if (phanConLai is Pipe)
                    moi = doc.GetElement(PlumbingUtils.BreakCurve(doc, phanConLai.Id, p)) as MEPCurve;
                else moi = CatMang((CableTray)phanConLai, p);
                if (moi == null) throw new InvalidOperationException("Revit không cắt được tại một điểm chia.");
                doc.Regenerate();
                kq.Doan.Add(moi.Id);
                var a = Gan(phanConLai, p);
                var b = Gan(moi, p);
                if (dauNong && ong is Pipe && Math.Abs(keHoach[i] - chuan) <= SaiSo &&
                    Math.Abs(keHoach[i + 1] - chuan) <= SaiSo)
                {
                    a.ConnectTo(b);
                    doc.Regenerate();
                    if (!Gan(phanConLai, p).IsConnectedTo(Gan(moi, p)))
                        throw new InvalidOperationException("Revit không tạo được mối đầu nong trực tiếp.");
                    mocNong.Add(p);
                    kq.DauNong++;
                }
                else
                {
                    var noi = DatNoi(doc, ong, a, b, phuKienMang);
                    if (noi == null) throw new InvalidOperationException("Thiếu phụ kiện nối theo quy tắc định tuyến.");
                    doc.Regenerate();
                    if (!DauDoi(phanConLai).Any(r => r.Owner.Id == noi.Id) || !DauDoi(moi).Any(r => r.Owner.Id == noi.Id))
                        throw new InvalidOperationException("Phụ kiện chưa nối đủ hai phía.");
                    Luu(noi, daiMm, 0, heOng);
                    kq.Noi.Add(noi.Id);
                }
                if (Dau(moi).Any(c => c.Origin.DistanceTo(cuoi) < SaiSo)) phanConLai = moi;
            }

            var doan = kq.Doan.Select(id => (MEPCurve)doc.GetElement(id)).ToArray();
            // Revit có thể trả System Type rỗng trên một số đoạn mới của mạng hở.
            // Lưu hệ gốc cùng dữ liệu chia để bảng KL vẫn tra được hệ khi tham số trên đoạn chưa có.
            var kieuGoc = ong.GetTypeId();
            if (doan.Any(e => e.GetTypeId() != kieuGoc))
                throw new InvalidOperationException("Type đoạn mới khác type đoạn gốc.");
            foreach (var e in doan)
            {
                var curve = ((LocationCurve)e.Location).Curve;
                if (curve.Length > chuan + SaiSo || curve.Length < doc.Application.ShortCurveTolerance)
                    throw new InvalidOperationException("Sau khi chèn phụ kiện, chiều dài đoạn không đạt L đã nhập.");
                int flags = (mocNong.Any(x => x.DistanceTo(curve.GetEndPoint(0)) <= SaiSo) ? 1 : 0) |
                            (mocNong.Any(x => x.DistanceTo(curve.GetEndPoint(1)) <= SaiSo) ? 2 : 0);
                Luu(e, daiMm, flags, heOng);
            }
            void KiemDau(XYZ p, List<(ElementId Id, int Cong)> doi)
            {
                var c = doan.Select(e => Gan(e, p)).OrderBy(x => x.Origin.DistanceTo(p)).First();
                if (c.Origin.DistanceTo(p) > SaiSo ||
                    !new HashSet<(ElementId, int)>(Doi(c).Select(x => (x.Owner.Id, x.Id))).SetEquals(doi))
                    throw new InvalidOperationException("Kết nối hoặc vị trí hai đầu đoạn gốc thay đổi.");
            }
            KiemDau(dau, peersDau);
            KiemDau(cuoi, peersCuoi);
            return kq;
        }

        static Schema SchemaDoan()
        {
            var schema = Schema.Lookup(Khoa);
            if (schema != null) return schema;
            var b = new SchemaBuilder(Khoa);
            b.SetSchemaName("XMEPChiaDoanMEP");
            b.AddSimpleField("DaiCayMm", typeof(int));
            b.AddSimpleField("DauNong", typeof(int));
            b.AddSimpleField("HeOng", typeof(ElementId));
            return b.Finish();
        }

        static void Luu(Element e, int daiMm, int dauNong, ElementId heOng)
        {
            var s = SchemaDoan();
            var data = new Entity(s);
            data.Set(s.GetField("DaiCayMm"), daiMm);
            data.Set(s.GetField("DauNong"), dauNong);
            data.Set(s.GetField("HeOng"), heOng ?? ElementId.InvalidElementId);
            e.SetEntity(data);
        }

        internal static ElementId HeOngDaBiet(Element e)
        {
            var he = e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            var id = he?.StorageType == StorageType.ElementId ? he.AsElementId() : ElementId.InvalidElementId;
            return id != ElementId.InvalidElementId && e.Document.GetElement(id) is PipingSystemType
                ? id : HeOngDaLuu(e);
        }

        internal static ElementId HeOngDaLuu(Element e)
        {
            var s = Schema.Lookup(Khoa);
            if (s == null) return ElementId.InvalidElementId;
            var data = e.GetEntity(s);
            return data.IsValid() ? data.Get<ElementId>(s.GetField("HeOng")) : ElementId.InvalidElementId;
        }

        internal static bool PhuKienDaDat(Element e)
        {
            var s = Schema.Lookup(Khoa);
            return s != null && e is FamilyInstance && e.GetEntity(s).IsValid();
        }

        internal static int DaiCay(Element e)
        {
            var s = Schema.Lookup(Khoa);
            if (s == null) return 0;
            var data = e.GetEntity(s);
            return data.IsValid() ? data.Get<int>(s.GetField("DaiCayMm")) : 0;
        }

        internal static bool LaDauNong(Element e, XYZ p)
        {
            var s = Schema.Lookup(Khoa);
            if (s == null || !(e is Pipe) || !((e.Location as LocationCurve)?.Curve is Line l)) return false;
            var data = e.GetEntity(s);
            if (!data.IsValid()) return false;
            int flags = data.Get<int>(s.GetField("DauNong"));
            return (flags & 1) != 0 && l.GetEndPoint(0).DistanceTo(p) <= SaiSo ||
                   (flags & 2) != 0 && l.GetEndPoint(1).DistanceTo(p) <= SaiSo;
        }
    }
}
