using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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
        public int DonVi;

        static double So(string s)
        {
            if (s.StartsWith(".", StringComparison.Ordinal)) s = "0" + s;
            return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static XYZ Diem(string[] s, int i) => new XYZ(So(s[i]), So(s[i + 1]), So(s[i + 2]));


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

        public static CadCanTuyen Doc(string dwg)
        {
            if (!File.Exists(dwg) || !string.Equals(Path.GetExtension(dwg), ".dwg", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Không tìm thấy DWG gốc của CAD link. Kiểm tra lại đường dẫn trong Manage Links.");
            var acad = TimAutoCad();
            var script = Path.Combine(Path.GetDirectoryName(typeof(CadCanTuyen).Assembly.Location), "XMEP_DocCad.scr");
            if (!File.Exists(script)) throw new InvalidOperationException("Thiếu tệp XMEP_DocCad.scr trong bộ cài XMEP.");

            var psi = new ProcessStartInfo(acad, "/i \"" + dwg + "\" /s \"" + script + "\" /l en-US")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(script)
            };
            var workspace = Path.Combine(ProfessionalPaths.Data, "CAD");
            Directory.CreateDirectory(workspace);
            var readme = Path.Combine(workspace, "00_DOC_TRUOC.txt");
            if (!File.Exists(readme)) File.WriteAllText(readme, "Tệp tạm do AutoCAD tạo khi X-MEP đọc CAD. Quy tắc nhận diện không được lưu.");
            psi.WorkingDirectory = workspace;
            psi.EnvironmentVariables["TEMP"] = workspace;
            psi.EnvironmentVariables["TMP"] = workspace;
            using (var p = Process.Start(psi))
            using (var buffer = new MemoryStream())
            {
                Task read = p.StandardOutput.BaseStream.CopyToAsync(buffer);
                Task<string> errors = p.StandardError.ReadToEndAsync();
                try
                {
                    if (!p.WaitForExit(45000))
                    {
                        p.Kill();
                        throw new InvalidOperationException("AutoCAD đọc DWG quá 45 giây. Kiểm tra quyền đọc và khả năng mở file CAD gốc.");
                    }
                    Task.WaitAll(new Task[] { read, errors }, 5000);
                    if (!read.IsCompleted) throw new InvalidOperationException("AutoCAD chưa trả xong dữ liệu DWG.");
                }
                finally
                {
                    if (!p.HasExited) p.Kill();
                }
                var bytes = buffer.ToArray();
                var unicode = bytes.Length > 3 && (bytes[1] == 0 || (bytes[0] == 255 && bytes[1] == 254));
                var text = (unicode ? Encoding.Unicode : Encoding.UTF8).GetString(bytes);
                return PhanTich(text);
            }
        }

        internal static CadCanTuyen PhanTich(string text)
        {
            var r = new CadCanTuyen();
            bool xong = false;
            foreach (var line in text.Split('\n'))
            {
                var s = line.Trim('\r', ' ', '\uFEFF');
                const string tienTo = "XMEPCAD:";
                if (!s.StartsWith(tienTo, StringComparison.Ordinal)) continue;
                var c = s.Substring(tienTo.Length).Split('|');
                if (c[0] == "END") xong = true;
                if (c[0] == "U" && c.Length == 2) r.DonVi = int.Parse(c[1], CultureInfo.InvariantCulture);
                if (c[0] == "L" && c.Length == 9) r.NetThang.Add(new Net { Id = c[1], Layer = c[2], A = Diem(c, 3), B = Diem(c, 6) });
                if (c[0] == "T" && c.Length == 7) r.NhanCad.Add(new Nhan { Id = c[1], Layer = c[2], ViTri = Diem(c, 3), NoiDung = c[6] });
                if (c[0] == "I" && c.Length == 10) r.BlockCad.Add(new Nhan { Id = c[1], Layer = c[2], ViTri = Diem(c, 3), NoiDung = c[6], Huong = Diem(c, 7) });
                if (c[0] == "S" && c.Length >= 3) r.NetChuaHoTro.Add(c[2] + " · " + c[1]);
            }
            if (!xong || r.NetThang.Count == 0)
                throw new InvalidOperationException("Không đọc được nét thẳng từ DWG. Kiểm tra AutoCAD và các nét LINE hoặc polyline hở trong Model Space.");
            return r;
        }

        static string TimAutoCad()
        {
            var exe = Environment.GetEnvironmentVariable("XMEP_ACCORECONSOLE");
            if (File.Exists(exe)) return exe;
            var autodesk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk");
            var installs = Directory.Exists(autodesk) ? Directory.GetDirectories(autodesk, "AutoCAD*") : Array.Empty<string>();
            exe = installs.OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => Path.Combine(p, "accoreconsole.exe")).FirstOrDefault(File.Exists);
            if (exe != null) return exe;
            throw new InvalidOperationException("Cần AutoCAD có Core Console để đọc chữ và đường tim từ DWG gốc.");
        }
    }
}
