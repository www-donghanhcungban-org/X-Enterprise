using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Lenh
{
    internal sealed class CadCanTuyen
    {
        internal sealed class Net
        {
            public string Id, Layer, VienKhep;
            public XYZ A, B;
        }

        internal sealed class Nhan
        {
            public string Id, Layer, NoiDung;
            public XYZ ViTri, Huong;
            public double BanKinh;
        }

        public readonly List<Net> NetThang = new List<Net>();
        public readonly List<Net> BienKhep = new List<Net>();
        public readonly List<Nhan> NhanCad = new List<Nhan>();
        public readonly List<Nhan> BlockCad = new List<Nhan>();
        public readonly List<string> NetChuaHoTro = new List<string>();

        internal static CadCanTuyen Doc(ImportInstance link)
        {
            var doc = link.Document;
            var cad = new CadCanTuyen();
            var geometry = link.get_Geometry(new Options { IncludeNonVisibleObjects = true });
            if (geometry == null) return cad;
            int index = 0, vien = 0;
            void DocHinh(GeometryElement hinh, int cap)
            {
                foreach (var obj in hinh)
                {
                    if (obj is GeometryInstance instance)
                    {
                        // Khung ngoài đặt link vào mô hình; khối lồng không phải đường tim tuyến.
                        if (cap == 0) DocHinh(instance.GetInstanceGeometry(), cap + 1);
                        else
                        {
#if R24PLUS
                            var symbol = doc.GetElement(instance.GetSymbolGeometryId().SymbolId)?.Name;
#else
                            var symbol = instance.Symbol?.Name;
#endif
                            var style = (doc.GetElement(instance.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
                            if (DatThietBiGioCad.NhanDang(symbol) != DatThietBiGioCad.Nhom.KhongRo ||
                                DatThietBiGioCad.NhanDang(style) != DatThietBiGioCad.Nhom.KhongRo)
                                cad.BlockCad.Add(new Nhan { Id = "TB" + (cad.BlockCad.Count + 1), Layer = style,
                                    NoiDung = DatThietBiGioCad.NhanDang(symbol) != DatThietBiGioCad.Nhom.KhongRo ? symbol : style,
                                    ViTri = instance.Transform.Origin, Huong = instance.Transform.BasisX });
                        }
                        continue;
                    }
                    var layer = (doc.GetElement(obj.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
                    if (string.IsNullOrWhiteSpace(layer)) continue;
                    void Them(XYZ a, XYZ b)
                    {
                        if (a.DistanceTo(b) > doc.Application.ShortCurveTolerance)
                            cad.NetThang.Add(new Net { Id = (++index).ToString(CultureInfo.InvariantCulture), Layer = layer, A = a, B = b });
                    }
                    if (obj is Line line && line.IsBound) Them(line.GetEndPoint(0), line.GetEndPoint(1));
                    else if (obj is PolyLine poly)
                    {
                        var points = poly.GetCoordinates();
                        if (points.Count < 2) continue;
                        if (points[0].DistanceTo(points[points.Count - 1]) <= doc.Application.ShortCurveTolerance)
                        {
                            cad.NetChuaHoTro.Add(layer);
                            if (DatThietBiGioCad.NhanDang(layer) == DatThietBiGioCad.Nhom.Mieng &&
                                DatThietBiGioCad.KhungMieng(points, out var tam, out var banKinh))
                                cad.BlockCad.Add(new Nhan { Id = "MG" + (cad.BlockCad.Count + 1), Layer = layer,
                                    NoiDung = layer, ViTri = tam, BanKinh = banKinh });
                            var ma = QuyCachOngGioCad.MaHe(layer);
                            if (ma != null && ma != "?" && !QuyCachOngGioCad.Co(layer).HasValue && !QuyCachOngGioCad.LayerTim(layer))
                            {
                                string id = "CL" + (++vien).ToString(CultureInfo.InvariantCulture);
                                for (int i = 1; i < points.Count; i++)
                                {
                                    if (points[i - 1].DistanceTo(points[i]) <= doc.Application.ShortCurveTolerance) continue;
                                    cad.BienKhep.Add(new Net { Id = id + "." + i.ToString(CultureInfo.InvariantCulture),
                                        Layer = layer, VienKhep = id, A = points[i - 1], B = points[i] });
                                }
                            }
                            continue;
                        }
                        for (int i = 1; i < points.Count; i++) Them(points[i - 1], points[i]);
                    }
                    else if (obj is Curve) cad.NetChuaHoTro.Add(layer);
                }
            }
            DocHinh(geometry, 0);
            return cad;
        }
    }
}
