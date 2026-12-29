using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal static class DatThietBiGioCad
    {
        const double Ft = TuyenOngGioCad.Ft;
        const double Bat = 2 / Ft;
        static readonly Guid MaDat = new Guid("1A236DE7-E1F1-4D64-A4D5-7333070D13BF");
        internal enum Nhom { KhongRo, Van, Mieng, ThietBi }

        internal static Nhom NhanDang(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Nhom.KhongRo;
            var ten = Chuan(raw);
            if (Regex.IsMatch(ten, @"\b(VAN\s+GIO|VCD|OBD|FSD|MFD|NRD|DAMPER)\b")) return Nhom.Van;
            if (Regex.IsMatch(ten, @"\b(MIENG\s+GIO|AIR\s+TERMINAL|GRILLE|DIFFUSER|SAG|RAG|EAG)\b")) return Nhom.Mieng;
            return Regex.IsMatch(ten, @"\b(AHU|FCU|PAU|QUAT|FAN)\b") ? Nhom.ThietBi : Nhom.KhongRo;
        }

        internal sealed class ThietBi
        {
            public string Id, Ten, Loi, LoiHinhHoc;
            public bool LaVan;
            public Nhom Loai;
            public XYZ ViTri, Huong, DauTuyen;
            public TuyenOngGioCad.Doan Tuyen;
            public FamilySymbol Kieu;
        }

        static string Chuan(string s) => string.Concat(s.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .Replace('Đ','D').Replace('đ','d').Replace('_',' ').Replace('-',' ').ToUpperInvariant();

        static XYZ Phang(XYZ p) => new XYZ(p.X, p.Y, 0);

        internal static string HeMieng(string ten)
        {
            var layer = QuyCachOngGioCad.Chuan(ten);
            return layer.EndsWith("SAG", StringComparison.Ordinal) ? "SAD" :
                layer.EndsWith("RAG", StringComparison.Ordinal) ? "RAD" :
                layer.EndsWith("EAG", StringComparison.Ordinal) ? "EAD" : null;
        }
        internal static bool KhungMieng(IList<XYZ> points, out XYZ tam, out double banKinh)
        {
            tam = null;
            banKinh = 0;
            if (points.Count != 5 || Phang(points[0]).DistanceTo(Phang(points[4])) > Bat) return false;
            var goc = points.Take(4).Select(Phang).ToArray();
            var canh = Enumerable.Range(0, 4).Select(i => goc[(i + 1) % 4] - goc[i]).ToArray();
            if (canh.Any(v => v.GetLength() < 150 / Ft || v.GetLength() > 1500 / Ft)) return false;
            if (Enumerable.Range(0, 4).Any(i => Math.Abs(canh[i].Normalize().DotProduct(canh[(i + 1) % 4].Normalize())) > 0.005))
                return false;
            if (Math.Abs(canh[0].GetLength() - canh[2].GetLength()) > Bat ||
                Math.Abs(canh[1].GetLength() - canh[3].GetLength()) > Bat) return false;
            tam = (points[0] + points[2]) / 2;
            banKinh = Math.Max(canh[0].GetLength(), canh[1].GetLength()) / 2 + 100 / Ft;
            return true;
        }

        internal static List<ThietBi> LapTuLink(CadCanTuyen cad, IReadOnlyList<ChuCadRevit.Nhan> labels,
            IReadOnlyList<TuyenOngGioCad.Doan> ds)
        {
            var dauVao = new CadCanTuyen();
            foreach (var item in cad.BlockCad.OrderByDescending(b => b.BanKinh))
            {
                var nhom = NhanDang(item.NoiDung);
                if (dauVao.BlockCad.Any(b => NhanDang(b.NoiDung) == nhom &&
                    Chuan(b.NoiDung) == Chuan(item.NoiDung) && Phang(b.ViTri).DistanceTo(Phang(item.ViTri)) <= 20 / Ft))
                    continue;
                dauVao.BlockCad.Add(item);
            }
            foreach (var label in labels.Where(x => Regex.IsMatch(Chuan(x.Chu),
                @"^\s*(?:VCD|OBD|FSD|MFD|NRD|AHU|FCU|PAU)(?:[\s.:0-9A-Z-]{0,24})\s*$")))
            {
                if (dauVao.BlockCad.Any(b => Chuan(b.NoiDung) == Chuan(label.Chu) &&
                    Phang(b.ViTri).DistanceTo(Phang(label.ViTri)) <= 20 / Ft)) continue;
                dauVao.BlockCad.Add(new CadCanTuyen.Nhan
                {
                    Id = "CH" + (dauVao.BlockCad.Count + 1), NoiDung = label.Chu, ViTri = label.ViTri
                });
            }
            return Lap(dauVao, ds);
        }
        static List<ThietBi> Lap(CadCanTuyen cad, IReadOnlyList<TuyenOngGioCad.Doan> ds)
        {
            var ketQua = new List<ThietBi>();
            var ngang = ds.Where(d => d.LyDo == null && !d.TimCuoiMm.HasValue).ToArray();
            foreach (var block in cad.BlockCad)
            {
                var nhom = NhanDang(block.NoiDung);
                if (nhom == Nhom.KhongRo) continue;
                bool laVan = nhom == Nhom.Van;
                var maMieng = nhom == Nhom.Mieng ? HeMieng(block.Layer) : null;

                var p = Phang(block.ViTri);
                var huong = block.Huong == null ? XYZ.Zero : Phang(block.Huong);
                var item = new ThietBi { Id = block.Id, Ten = block.NoiDung, LaVan = laVan, Loai = nhom, ViTri = p };
                ketQua.Add(item);
                item.Huong = huong.GetLength() < 1e-8 ? null : huong.Normalize();



                var candidates = ngang.Where(d =>
                {
                    if (maMieng != null && (QuyCachOngGioCad.MaHe(d.HeRevit?.Abbreviation) ??
                        QuyCachOngGioCad.MaHe(d.Layer)) != maMieng) return false;
                    if (laVan)
                    {
                        var v = d.B - d.A;
                        var t = (p - d.A).DotProduct(v) / v.DotProduct(v);
                        return t > 0 && t < 1 && p.DistanceTo(d.A + v * t) <= Bat
                            && (item.Huong == null || Math.Abs(item.Huong.DotProduct(v.Normalize())) >= 0.9999);
                    }
                    if (block.BanKinh > Bat && (laVan || d.Tron)) return false;
                    if (block.BanKinh > Bat)
                    {
                        var u = (d.B - d.A).Normalize();
                        if (Math.Abs((p - d.A).CrossProduct(u).Z) > Bat) return false;
                        return (p.DistanceTo(d.A) <= block.BanKinh && (p - d.A).DotProduct(u) <= Bat) ||
                            (p.DistanceTo(d.B) <= block.BanKinh && (p - d.B).DotProduct(u) >= -Bat);
                    }
                    if (p.DistanceTo(d.A) <= Bat)
                        return item.Huong == null || item.Huong.DotProduct((d.A - d.B).Normalize()) >= 0.9999;
                    if (p.DistanceTo(d.B) <= Bat)
                        return item.Huong == null || item.Huong.DotProduct((d.B - d.A).Normalize()) >= 0.9999;
                    return false;
                }).Take(2).ToArray();
                if (candidates.Length == 1)
                {
                    item.Tuyen = candidates[0];
                    item.DauTuyen = laVan ? p : p.DistanceTo(item.Tuyen.A) < p.DistanceTo(item.Tuyen.B) ? item.Tuyen.A : item.Tuyen.B;
                    if (item.Huong == null)
                        item.Huong = (laVan || p.DistanceTo(item.Tuyen.B) <= p.DistanceTo(item.Tuyen.A) ? item.Tuyen.B - item.Tuyen.A : item.Tuyen.A - item.Tuyen.B).Normalize();
                    if (ketQua.Any(x => x != item && x.LoiHinhHoc == null && x.Tuyen == item.Tuyen && x.ViTri.DistanceTo(p) <= Bat))
                        item.Loi = "Block trùng một vị trí đã nhận";
                }
                else item.Loi = candidates.Length == 0 ? "Chưa thấy đầu ống hoặc tim nhánh khớp ký hiệu."
                    : "Ký hiệu khớp nhiều đoạn. Cần xác định tuyến.";
                item.LoiHinhHoc = item.Loi;
                GanFamily(item, null);
            }
            return ketQua;
        }

        internal static BuiltInCategory DanhMuc(Nhom loai) =>
            loai == Nhom.Van ? BuiltInCategory.OST_DuctAccessory :
            loai == Nhom.Mieng ? BuiltInCategory.OST_DuctTerminal : BuiltInCategory.OST_MechanicalEquipment;

        static string MaVan(string text) =>
            Regex.Match(QuyCachOngGioCad.Chuan(text), @"\b(VCD|OBD|FSD|MFD|NRD)\b").Value;

        internal static bool FamilyDungNhom(ThietBi item, FamilySymbol family)
        {
            if (family?.Category == null || Compat.Id(family.Category.Id) != (long)DanhMuc(item.Loai)) return false;
            if (item.Loai != Nhom.Van) return true;
            string cad = MaVan(item.Ten);
            string revit = MaVan(family.FamilyName + " " + family.Name);
            return cad.Length == 0 || revit.Length == 0 || cad == revit;
        }

        internal static void GanFamily(ThietBi item, FamilySymbol family)
        {
            item.Kieu = FamilyDungNhom(item, family) ? family : null;
            item.Loi = item.LoiHinhHoc ?? (item.Kieu == null ? "Chưa gán family cho ký hiệu này." : null);
        }
        internal static void Dat(Document doc, Level muc, IReadOnlyList<ThietBi> ds, DungOngGioCad.KetQua kq, IReadOnlyList<Duct> ongCoSan = null, double haMiengMm = 0, DuctType kieuTron = null)
        {
            if (!ds.Any(x => x.Loi == null)) return;
            var schema = Schema.Lookup(MaDat);
            if (schema == null)
            {
                var tao = new SchemaBuilder(MaDat);
                tao.SetSchemaName("XMEP_CadHvacDevice");
                tao.AddSimpleField("CadKey", typeof(string));
                schema = tao.Finish();
            }
            var field = schema.GetField("CadKey");
            var daDat = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Select(f => (f, e: f.GetEntity(schema))).Where(x => x.e.IsValid())
                .GroupBy(x => x.e.Get<string>(field)).ToDictionary(g => g.Key, g => g.First().f);
            foreach (var x in ds.Where(d => d.Loi == null).OrderByDescending(d => d.LaVan))
            {
                var d = x.Tuyen;
                var cao = muc.ProjectElevation + d.TimMm / Ft;
                var viTri = new XYZ(x.ViTri.X, x.ViTri.Y, cao);
                var gan = x.DauTuyen == null ? viTri : new XYZ(x.DauTuyen.X, x.DauTuyen.Y, cao);
                string diem = FormattableString.Invariant($"{viTri.X * Ft:0.###}|{viTri.Y * Ft:0.###}|{viTri.Z * Ft:0.###}");
                string key = $"{x.Loai}|{diem}";
                if (daDat.TryGetValue(key, out var coSan) ||
                    (coSan = daDat.FirstOrDefault(k => k.Key.EndsWith("|" + diem, StringComparison.Ordinal) &&
                        k.Value.Category?.Id == x.Kieu.Category.Id).Value) != null)
                {
                    kq.ThietBiDaCo.Add(x.Id);
                    if (coSan.GetTypeId() != x.Kieu.Id)
                        kq.CanKiem.Add(x.Ten + " · " + x.Id + " · Vị trí đã có family khác. Kiểm tra phần tử đã đặt trước khi đổi.");
                    BaoNhanhChuaThong(x, coSan, kq);
                    continue;
                }
                using (var sub = new Transaction(doc, "Đặt và nối thiết bị ống gió"))
                {
                    sub.Start();
                    var batLoi = new BatLoiRevit();
                    var xuLy = sub.GetFailureHandlingOptions();
                    xuLy.SetFailuresPreprocessor(batLoi);
                    xuLy.SetClearAfterRollback(true);
                    sub.SetFailureHandlingOptions(xuLy);
                    try
                    {
                        var ducts = kq.Ong.Concat(ongCoSan ?? Array.Empty<Duct>()).GroupBy(o => o.Id).Select(g => g.First())
                            .Where(o => DungDoan(o, gan, x.LaVan) &&
                                (d.HeRevit == null || o.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() == d.HeRevit.Id))
                            .Take(2).ToArray();
                        if (ducts.Length != 1) throw new InvalidOperationException("Chưa xác định được một đoạn ống Revit để đặt và nối thiết bị.");
                        var duct = ducts[0];
                        if (!x.Kieu.IsActive) x.Kieu.Activate();
                        var chen = new XYZ(viTri.X, viTri.Y, d.TimMm / Ft);
                        var fam = doc.Create.NewFamilyInstance(chen, x.Kieu, muc, StructuralType.NonStructural);
                        doc.Regenerate();

                        int soCong = x.LaVan ? 2 : 1;
                        var ports = Cong(fam);
                        if (ports.Length != soCong)
                            throw new InvalidOperationException($"Family cần có {soCong} cổng ống gió phù hợp.");
                        bool dung = x.Loai == Nhom.Mieng && ports[0].CoordinateSystem.BasisZ.Z >= 0.9999;
                        if (dung && haMiengMm / Ft <= doc.Application.ShortCurveTolerance)
                            throw new InvalidOperationException("Nhập độ hạ miệng gió để nối cổng đứng.");
                        if (!dung && ports.Any(p => Math.Abs(p.CoordinateSystem.BasisZ.Z) > 0.001))
                            throw new InvalidOperationException("Family cần cổng ngang hoặc miệng gió có cổng quay lên.");
                        if (x.LaVan && ports[0].CoordinateSystem.BasisZ.DotProduct(ports[1].CoordinateSystem.BasisZ) > -0.9999)
                            throw new InvalidOperationException("Hai cổng van không cùng trục.");

                        foreach (var port in ports)
                        {
                            if (d.HeRevit != null && new[] { "SupplyAir", "ReturnAir", "ExhaustAir" }.Contains(port.DuctSystemType.ToString()) &&
                                d.HeRevit.SystemClassification.ToString() != port.DuctSystemType.ToString())
                                throw new InvalidOperationException("Family thuộc hệ gió khác với tuyến CAD.");
                            if (x.Loai != Nhom.Mieng || (d.Tron ? port.Shape == ConnectorProfileType.Round : port.Shape == ConnectorProfileType.Rectangular))
                                DatCo(port, d);
                        }
                        doc.Regenerate();
                        ports = Cong(fam);

                        // +X CAD theo hướng tuyến; cổng duy nhất của miệng quay về phía ống.
                        var truc = dung ? Phang(fam.GetTransform().BasisX).Normalize() :
                            x.LaVan ? HuongVan(fam, ports) : -ports[0].CoordinateSystem.BasisZ;
                        var goc = Math.Atan2(XYZ.BasisZ.DotProduct(truc.CrossProduct(x.Huong)), truc.DotProduct(x.Huong));
                        if (Math.Abs(goc) > 1e-8)
                            ElementTransformUtils.RotateElement(doc, fam.Id, Line.CreateBound(viTri, viTri + XYZ.BasisZ), goc);
                        doc.Regenerate();
                        ports = Cong(fam);
                        double zPort = cao - (dung ? haMiengMm / Ft : 0);
                        var dz = zPort - ports[0].Origin.Z;
                        if (Math.Abs(dz) > 1e-8) ElementTransformUtils.MoveElement(doc, fam.Id, XYZ.BasisZ * dz);
                        doc.Regenerate();
                        ports = Cong(fam);

                        if (x.Loai != Nhom.Mieng && ports.Any(c => !CungCo(c, d)))
                            throw new InvalidOperationException("Cỡ cổng family không khớp cỡ tuyến.");
                        if (ports.Any(c => Math.Abs(c.Origin.Z - zPort) > Bat))
                            throw new InvalidOperationException($"Cao độ cổng lệch tim ống {ports.Max(c => Math.Abs(c.Origin.Z - zPort)) * Ft:0.##} mm.");

                        Duct tach = null;
                        if (x.LaVan)
                        {
                            var id = MechanicalUtils.BreakCurve(doc, duct.Id, viTri);
                            tach = doc.GetElement(id) as Duct;
                            if (tach == null) throw new InvalidOperationException("Revit không tách được ống tại van.");
                            doc.Regenerate();
                            var p = ports.OrderBy(c => (c.Origin - viTri).DotProduct(x.Huong)).ToArray();
                            var hai = new[] { duct, tach }.OrderBy(o => (Tim(o) - viTri).DotProduct(x.Huong)).ToArray();
                            if ((p[0].Origin - viTri).DotProduct(x.Huong) >= 0 || (p[1].Origin - viTri).DotProduct(x.Huong) <= 0)
                                throw new InvalidOperationException("Điểm chèn van phải nằm giữa hai cổng.");
                            Noi(hai[0], viTri, p[0]);
                            Noi(hai[1], viTri, p[1]);
                        }
                        else if (dung) NoiMiengDung(doc, duct, muc, gan, viTri, ports[0], d, kieuTron);
                        else if (!CungCo(ports[0], d)) NoiMiengNgang(doc, duct, muc, gan, ports[0], kieuTron);
                        else Noi(duct, gan, ports[0]);

                        var dau = new Entity(schema);
                        dau.Set<string>(field, key);
                        fam.SetEntity(dau);
                        if (sub.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException(CauRevit.Dau + CauRevit.Ngan(batLoi.Loi.Select(l => l.NoiDung)));
                        daDat.Add(key, fam);
                        kq.ThietBi.Add(fam);
                        kq.ThietBiVuaDat[x.Id] = fam;
                        if (tach != null) kq.Ong.Add(tach);
                        BaoNhanhChuaThong(x, fam, kq);
                    }
                    catch (Exception ex) when (!(ex is OutOfMemoryException))
                    {
                        if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                        kq.CanKiem.Add(x.Ten + " · " + x.Id + " · " + ex.Message);
                    }
                }
            }
        }

        static void BaoNhanhChuaThong(ThietBi x, FamilyInstance fam, DungOngGioCad.KetQua kq)
        {
            if (x.Loai != Nhom.Mieng || x.Tuyen.Tron) return;
            var daQua = new HashSet<ElementId>();
            var cho = new Queue<Element>();
            cho.Enqueue(fam);
            double rongNhanh = x.Tuyen.W / Ft;
            while (cho.Count > 0)
            {
                var e = cho.Dequeue();
                if (!daQua.Add(e.Id)) continue;
                if (e is Duct duct && duct.DuctType.Shape == ConnectorProfileType.Rectangular &&
                    (duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0) > rongNhanh + Bat)
                    return;
                var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
                if (cm == null) continue;
                foreach (var dau in cm.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End && c.IsConnected))
                    foreach (var noi in dau.AllRefs.Cast<Connector>().Where(n => n.Owner.Id != e.Id &&
                        !daQua.Contains(n.Owner.Id) && n.ConnectorType != ConnectorType.Logical && dau.IsConnectedTo(n)))
                        cho.Enqueue(noi.Owner);
            }
            kq.CanKiem.Add(x.Ten + " · " + x.Id + " · Đã nối vào nhánh, chưa thấy nhánh thông với ống lớn.");
        }
        static void NoiMiengNgang(Document doc, Duct ong, Level muc, XYZ gan, Connector mieng, DuctType kieuTron)
        {
            if (mieng.Shape != ConnectorProfileType.Round || kieuTron == null)
                throw new InvalidOperationException("Chọn loại ống tròn để nối cổng miệng khác tiết diện nhánh.");
            var loc = (LocationCurve)ong.Location;
            var a = loc.Curve.GetEndPoint(0);
            var b = loc.Curve.GetEndPoint(1);
            var xa = a.DistanceTo(gan) < b.DistanceTo(gan) ? b : a;
            var truc = (gan - xa).Normalize();
            if (Line.CreateUnbound(xa, truc).Distance(mieng.Origin) > Bat ||
                (mieng.Origin - gan).DotProduct(truc) <= doc.Application.ShortCurveTolerance)
                throw new InvalidOperationException("Cổng tròn không cùng trục hoặc khoảng nối ngang quá ngắn.");
            var he = ong.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM).AsElementId();
            var dauTron = Duct.Create(doc, he, kieuTron.Id, muc.Id, gan, mieng.Origin);
            if (!dauTron.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(mieng.Radius * 2))
                throw new InvalidOperationException("Không đặt được đường kính đoạn nối miệng gió.");
            doc.Regenerate();
            Connector Gan(Duct d, XYZ p) => d.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End).OrderBy(c => c.Origin.DistanceTo(p)).First();
            Gan(dauTron, mieng.Origin).ConnectTo(mieng);
            var con = doc.Create.NewTransitionFitting(Gan(ong, gan), Gan(dauTron, gan));
            doc.Regenerate();
            bool Noi(Duct d) => d.ConnectorManager.Connectors.Cast<Connector>()
                .Any(c => c.ConnectorType == ConnectorType.End && c.IsConnected &&
                    c.AllRefs.Cast<Connector>().Any(p => p.Owner.Id == con.Id && c.IsConnectedTo(p)));
            if (!Gan(dauTron, mieng.Origin).IsConnectedTo(mieng) || !Noi(ong) || !Noi(dauTron) ||
                !DungOngGioCad.KhopDiemCad(ong, new[] { xa }))
                throw new InvalidOperationException("Côn ngang không giữ được đầu nhánh hoặc kết nối vật lý.");
        }
        static void NoiMiengDung(Document doc, Duct ong, Level muc, XYZ gan, XYZ tim, Connector mieng, TuyenOngGioCad.Doan quyCach, DuctType kieuTron)
        {
            if (Phang(mieng.Origin).DistanceTo(Phang(tim)) > Bat)
                throw new InvalidOperationException("Tâm cổng đứng của family lệch tâm ký hiệu CAD.");
            var loc = (LocationCurve)ong.Location;
            var a = loc.Curve.GetEndPoint(0);
            var b = loc.Curve.GetEndPoint(1);
            bool dauA = a.DistanceTo(gan) <= b.DistanceTo(gan);
            var xa = dauA ? b : a;
            if (Line.CreateUnbound(xa, (gan - xa).Normalize()).Distance(tim) > Bat)
                throw new InvalidOperationException("Tâm miệng gió nằm ngoài trục nhánh CAD.");
            var he = ong.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM).AsElementId();
            bool doiTietDien = !CungCo(mieng, quyCach);
            if (doiTietDien && (mieng.Shape != ConnectorProfileType.Round || kieuTron == null))
                throw new InvalidOperationException("Chọn loại ống tròn trong Quy cách ống để nối cổng miệng tròn.");
            var moc = doiTietDien ? mieng.Origin + (tim - mieng.Origin) * 0.42 : mieng.Origin;
            var dung = Duct.Create(doc, he, ong.GetTypeId(), muc.Id, moc, tim);
            Duct duoi = dung;
            if (doiTietDien)
            {
                duoi = Duct.Create(doc, he, kieuTron.Id, muc.Id, mieng.Origin, moc);
                if (!duoi.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(mieng.Radius * 2))
                    throw new InvalidOperationException("Không đặt được cỡ ống đứng tròn theo cổng miệng gió.");
            }

            var p = quyCach.Tron ? BuiltInParameter.RBS_CURVE_DIAMETER_PARAM : BuiltInParameter.RBS_CURVE_WIDTH_PARAM;
            if (!dung.get_Parameter(p).Set(quyCach.W / Ft) ||
                (!quyCach.Tron && !dung.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(quyCach.H / Ft)))
                throw new InvalidOperationException("Không đặt được quy cách ống đứng của miệng gió.");
            loc.Curve = dauA ? Line.CreateBound(tim, xa) : Line.CreateBound(xa, tim);
            doc.Regenerate();
            Connector Gan(Duct d, XYZ at) => d.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End).OrderBy(c => c.Origin.DistanceTo(at)).First();
            var cot = Gan(duoi, mieng.Origin);
            cot.ConnectTo(mieng);
            if (doiTietDien) doc.Create.NewTransitionFitting(Gan(dung, moc), Gan(duoi, moc));
            var cut = doc.Create.NewElbowFitting(Gan(ong, tim), Gan(dung, tim));
            doc.Regenerate();
            bool Noi(Duct d) => d.ConnectorManager.Connectors.Cast<Connector>()
                .Any(c => c.ConnectorType == ConnectorType.End && c.IsConnected &&
                    c.AllRefs.Cast<Connector>().Any(p0 => p0.Owner.Id == cut.Id && c.IsConnectedTo(p0)));
            if (!Gan(duoi, mieng.Origin).IsConnectedTo(mieng) || !Noi(ong) || !Noi(dung) ||
                !DungOngGioCad.KhopDiemCad(ong, new[] { xa }))
                throw new InvalidOperationException("Mối nối miệng đứng không giữ được tim nhánh hoặc cổng nối.");
        }
        static XYZ Tim(Duct duct) => ((LocationCurve)duct.Location).Curve.Evaluate(0.5, true);

        static bool DungDoan(Duct duct, XYZ p, bool noiGiua)
        {
            var c = ((LocationCurve)duct.Location).Curve;
            var a = c.GetEndPoint(0);
            var b = c.GetEndPoint(1);
            if (!noiGiua) return a.DistanceTo(p) <= Bat || b.DistanceTo(p) <= Bat;
            return c.Distance(p) <= Bat && a.DistanceTo(p) > Bat && b.DistanceTo(p) > Bat;
        }

        static Connector[] Cong(FamilyInstance f) => f.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
            .Where(c => c.Domain == Domain.DomainHvac && c.ConnectorType == ConnectorType.End).ToArray() ?? Array.Empty<Connector>();

        static XYZ HuongVan(FamilyInstance f, Connector[] ports)
        {
            var tx = f.GetTransform();
            var v = ports[0].CoordinateSystem.BasisZ;
            var thamChieu = Math.Abs(v.DotProduct(tx.BasisX)) >= Math.Abs(v.DotProduct(tx.BasisY)) ? tx.BasisX : tx.BasisY;
            return v.DotProduct(thamChieu) >= 0 ? v : -v;
        }

        static void DatCo(Connector c, TuyenOngGioCad.Doan d)
        {
            var shape = d.Tron ? ConnectorProfileType.Round : ConnectorProfileType.Rectangular;
            if (c.Shape != shape) throw new InvalidOperationException("Hình dạng cổng family không khớp tuyến.");
            if (CungCo(c, d)) return;

            var cu = d.Tron ? $"Ø{2 * c.Radius * Ft:0.##}" : $"{c.Width * Ft:0.##}×{c.Height * Ft:0.##}";
            var moi = d.Tron ? $"Ø{d.W:0.##}" : $"{d.W:0.##}×{d.H:0.##}";
            if (d.Tron)
            {
                if (DatThamSoCong(c, BuiltInParameter.CONNECTOR_RADIUS, d.W / (2 * Ft)) ||
                    DatThamSoCong(c, BuiltInParameter.CONNECTOR_DIAMETER, d.W / Ft)) return;
            }
            else
            {
                bool rong = Math.Abs(c.Width * Ft - d.W) < 0.5 ||
                    DatThamSoCong(c, BuiltInParameter.CONNECTOR_WIDTH, d.W / Ft);
                bool cao = Math.Abs(c.Height * Ft - d.H) < 0.5 ||
                    DatThamSoCong(c, BuiltInParameter.CONNECTOR_HEIGHT, d.H / Ft);
                if (rong && cao) return;
            }

            throw new InvalidOperationException($"Cổng family {cu} mm không chỉnh được về cỡ tuyến {moi} mm.");
        }

        static bool DatThamSoCong(Connector c, BuiltInParameter prop, double value)
        {
            if (!(c.GetMEPConnectorInfo() is MEPFamilyConnectorInfo info)) return false;
            var id = info.GetAssociateFamilyParameterId(new ElementId(prop));
            if (id == null || id == ElementId.InvalidElementId) return false;
            var param = c.Owner.Parameters.Cast<Parameter>().FirstOrDefault(p => p.Id == id);
            return param != null && !param.IsReadOnly && param.StorageType == StorageType.Double
                && (Math.Abs(param.AsDouble() - value) < 1e-8 || param.Set(value));
        }

        static bool CungCo(Connector c, TuyenOngGioCad.Doan d) => d.Tron
            ? c.Shape == ConnectorProfileType.Round && Math.Abs(2 * c.Radius * Ft - d.W) < 0.5
            : c.Shape == ConnectorProfileType.Rectangular && Math.Abs(c.Width * Ft - d.W) < 0.5 && Math.Abs(c.Height * Ft - d.H) < 0.5;

        static void Noi(Duct duct, XYZ gan, Connector c)
        {
            var doc = duct.Document;
            var loc = (LocationCurve)duct.Location;
            var a = loc.Curve.GetEndPoint(0);
            var b = loc.Curve.GetEndPoint(1);
            int i = a.DistanceTo(gan) <= b.DistanceTo(gan) ? 0 : 1;
            var xa = i == 0 ? b : a;
            var dau = i == 0 ? a : b;
            var axis = Line.CreateUnbound(xa, (dau - xa).Normalize());
            if (axis.Distance(c.Origin) > Bat || c.Origin.DistanceTo(gan) > 1500 / Ft ||
                (c.Origin - xa).DotProduct(dau - xa) <= 0 || c.Origin.DistanceTo(xa) <= doc.Application.ShortCurveTolerance)
                throw new InvalidOperationException("Đầu nối family nằm ngoài tim ống hoặc quá xa vị trí block.");
            loc.Curve = i == 0 ? Line.CreateBound(c.Origin, xa) : Line.CreateBound(xa, c.Origin);
            doc.Regenerate();
            var port = duct.ConnectorManager.Connectors.Cast<Connector>()
                .Where(k => k.ConnectorType == ConnectorType.End).OrderBy(k => k.Origin.DistanceTo(c.Origin)).First();
            if (port.IsConnected || c.IsConnected || port.Origin.DistanceTo(c.Origin) > Bat ||
                port.CoordinateSystem.BasisZ.DotProduct(c.CoordinateSystem.BasisZ) > -0.9999)
                throw new InvalidOperationException("Hướng hoặc điểm nối của family không khớp đầu ống.");
            port.ConnectTo(c);
            if (!port.IsConnectedTo(c)) throw new InvalidOperationException("Không tạo được kết nối trực tiếp.");
        }
    }
}
