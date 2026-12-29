using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;

namespace XMEP.Revit.Lenh
{
    internal static partial class ExcelKLOngMang
    {
        internal sealed class CotKL
        {
            public string Ten, Nhan;
            public double Rong;
            public Func<DongOngMang,object> GiaTri;
            public bool SoLe, An;
            public CotKL(string ten,string nhan,double rong,Func<DongOngMang,object> lay,bool an=false,bool soLe=false)
            { Ten=ten; Nhan=nhan; Rong=rong; GiaTri=lay; An=an; SoLe=soLe; }
        }

        static readonly CotKL[] CotCachNhiet =
        {
            new CotKL(nameof(DongOngMang.LopCachNhiet),"Bọc cách nhiệt",130,r=>r.LopCachNhiet),
            new CotKL(nameof(DongOngMang.DienTichCachNhiet),"Cách nhiệt (m²)",115,r=>r.DienTichCachNhiet,false,true),
            new CotKL(nameof(DongOngMang.SoPhuKienBoc),"PK bọc (cái)",100,r=>r.SoPhuKienBoc)
        };
        internal static bool LaCotCachNhiet(CotKL cot) => CotCachNhiet.Contains(cot);

        static readonly CotKL CotTenRevit = new CotKL(nameof(DongOngMang.TenRevit),"Tên trong Revit",250,r=>r.TenRevit);

        internal static readonly CotKL[] Cot = new[]
        {
            new CotKL(nameof(DongOngMang.Stt),"STT",49,r=>r.Stt),
            new CotKL(nameof(DongOngMang.Ma),"Mã",104,r=>r.Ma),
            new CotKL(nameof(DongOngMang.DienGiai),"Diễn giải",305,r=>r.DienGiai),
            CotTenRevit,
            new CotKL(nameof(DongOngMang.Tuyen),"Tuyến / nhánh",108,r=>r.Tuyen),
            new CotKL(nameof(DongOngMang.Nhom),"Nhóm",123,r=>r.Nhom),
            new CotKL(nameof(DongOngMang.He),"Hệ",130,r=>r.He),
            new CotKL(nameof(DongOngMang.VatLieuDat),"Vật liệu",109,r=>r.VatLieuDat,true),
            new CotKL(nameof(DongOngMang.Co),"Cỡ (mm)",127,r=>r.Co,true),
            new CotKL(nameof(DongOngMang.Tang),"Tầng",84,r=>r.Tang,true),
            new CotKL(nameof(DongOngMang.CaoDo),"Cốt mô hình (m)",106,r=>r.CaoDo,true,true),
            new CotKL(nameof(DongOngMang.Dai),"Dài (m)",71,r=>r.Dai,true,true),
            new CotKL(nameof(DongOngMang.SL),"SL",78,r=>r.SL,false,true),
            new CotKL(nameof(DongOngMang.Dvt),"ĐVT",67,r=>r.Dvt),
            new CotKL(nameof(DongOngMang.SoDoan),"Số đoạn",73,r=>r.SoDoan,true),
            new CotKL(nameof(DongOngMang.QuyCach),"Quy cách chia",105,r=>r.QuyCach,true),
            new CotKL(nameof(DongOngMang.Nguon),"Nguồn",130,r=>r.Nguon,true),
            new CotKL(nameof(DongOngMang.KiemTra),"Cần kiểm",240,r=>r.KiemTra),
            new CotKL(nameof(DongOngMang.IdsRevit),"ID Revit",108,r=>r.IdsRevit),
            new CotKL(nameof(DongOngMang.DoanHien),"Đoạn",64,r=>r.DoanHien,true),
            new CotKL(nameof(DongOngMang.HeDat),"Hệ đặt hàng",130,r=>r.HeDat),
            new CotKL(nameof(DongOngMang.MaDoiChieu),"Đối chiếu",95,r=>r.MaDoiChieu)
        }.SelectMany(c => c.Ten == nameof(DongOngMang.Dvt) ? new[] { c }.Concat(CotCachNhiet) : new[] { c }).ToArray();
        static CotKL TimCot(string ten) => Cot.First(c => c.Ten == ten);
        internal static readonly CotKL[] CotDat = new[]
        {
            TimCot(nameof(DongOngMang.Stt)), TimCot(nameof(DongOngMang.HeDat)), TimCot(nameof(DongOngMang.DienGiai)),
            CotTenRevit, TimCot(nameof(DongOngMang.He)), TimCot(nameof(DongOngMang.SL)), TimCot(nameof(DongOngMang.Dvt)),
        }.Concat(CotCachNhiet).Concat(new[]
        {
            TimCot(nameof(DongOngMang.MaDoiChieu)), new CotKL(nameof(DongOngMang.GhiChuDat),"Ghi chú",195,r=>r.GhiChuDat)
        }).ToArray();
        const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string P = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string C = "http://schemas.openxmlformats.org/package/2006/content-types";

        internal static void Ghi(string path, List<DongOngMang> chiTiet, List<DongOngMang> tongHop, Action<int,string> bao)
        {
            var phieu = tongHop.GroupBy(r=>r.HeDat??"Đặt hàng").ToDictionary(g=>g.Key,g=>g.ToList());
            if(phieu.Count==0)phieu.Add("Đặt hàng",new List<DongOngMang>());
            var ten = phieu.Keys.OrderBy(ThuTuHe).ThenBy(n=>n).Concat(new[]{"Theo vị trí","Cần kiểm"}).ToArray();
            var canKiem=chiTiet.Where(x=>x.CanRasoat).ToList();
            if (chiTiet.Count>=1048576 || phieu.Any(x=>x.Value.Count>=1048568))
                throw new InvalidOperationException("Bảng vượt giới hạn dòng của Excel.");
            string thuMuc = Path.GetDirectoryName(Path.GetFullPath(path));
            string temp = Path.Combine(thuMuc,".X-MEP-"+Guid.NewGuid().ToString("N")+".xlsx");
            try
            {
                using (var f = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using (var zip = new ZipArchive(f,ZipArchiveMode.Create))
                {
                    GhiCauTruc(zip, ten);
                    int xong = 0, total = tongHop.Count+chiTiet.Count+canKiem.Count+ten.Length;
                    for (int i=0;i<ten.Length;i++)
                    {
                        var idx = i;
                        bao(10+80*xong/total,"Đang ghi sheet "+ten[idx]+"…");
                        using (var x = Mo(zip,$"xl/worksheets/sheet{i+1}.xml"))
                        {
                            Action them=() =>
                            {
                                xong++;
                                if(xong%200==0) bao(10+80*xong/total,"Đang ghi sheet "+ten[idx]+"…");
                            };
                            if (phieu.TryGetValue(ten[i],out var nhom)) SheetDat(x,ten[i],nhom,them);
                            else Sheet(x,i==ten.Length-2?chiTiet:canKiem,
                                chiTiet.Any(r=>r.LopCachNhiet!=null) ? Cot : Cot.Where(c=>!LaCotCachNhiet(c)).ToArray(),them);
                        }
                    }
                }
                bao(95,"Đang lưu tệp Excel…");
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        static void GhiCauTruc(ZipArchive zip, string[] ten, string vungIn = null)
        {
            using (var x = Mo(zip,"[Content_Types].xml"))
            {
                x.WriteStartElement("Types",C);
                Muc(x,C,"Default","Extension","rels","ContentType","application/vnd.openxmlformats-package.relationships+xml");
                Muc(x,C,"Default","Extension","xml","ContentType","application/xml");
                GhiLoai(x,"/xl/workbook.xml","sheet.main");
                GhiLoai(x,"/xl/styles.xml","styles");
                for (int i=1;i<=ten.Length;i++) GhiLoai(x,$"/xl/worksheets/sheet{i}.xml","worksheet");
                x.WriteEndElement();
            }
            using (var x = Mo(zip,"_rels/.rels"))
            {
                x.WriteStartElement("Relationships",P);
                LienKet(x,1,"officeDocument","xl/workbook.xml"); x.WriteEndElement();
            }
            using (var x = Mo(zip,"xl/_rels/workbook.xml.rels"))
            {
                x.WriteStartElement("Relationships",P);
                for (int i=1;i<=ten.Length;i++) LienKet(x,i,"worksheet",$"worksheets/sheet{i}.xml");
                LienKet(x,ten.Length+1,"styles","styles.xml");
                x.WriteEndElement();
            }
            using (var x = Mo(zip,"xl/styles.xml")) DinhDang(x, vungIn != null);
            using (var x = Mo(zip,"xl/workbook.xml"))
            {
                x.WriteStartElement("workbook",S);
                x.WriteStartElement("bookViews",S);
                Muc(x,S,"workbookView");
                x.WriteEndElement();
                x.WriteStartElement("sheets",S);
                for (int i=0;i<ten.Length;i++)
                {
                    x.WriteStartElement("sheet",S);
                    x.WriteAttributeString("name",ten[i]);
                    x.WriteAttributeString("sheetId",So(i+1));
                    x.WriteAttributeString("r","id",R,"rId"+(i+1)); x.WriteEndElement();
                }
                x.WriteEndElement();
                if (vungIn != null)
                {
                    string thamChieu = "'" + ten[0].Replace("'", "''") + "'!";
                    x.WriteStartElement("definedNames", S);
                    x.WriteStartElement("definedName", S);
                    x.WriteAttributeString("name", "_xlnm.Print_Area");
                    x.WriteAttributeString("localSheetId", "0");
                    x.WriteString(thamChieu + vungIn);
                    x.WriteEndElement();
                    x.WriteEndElement();
                }
                Muc(x,S,"calcPr","calcMode","auto","fullCalcOnLoad","1");
                x.WriteEndElement();
            }
        }

        internal const int MauDongTong = 5;
        internal const int MauHe = 6, MauTuyen = 7;
        internal static bool LaDauMuc(int mau) => mau == MauHe || mau == MauTuyen;
        internal sealed class DauMucViTri
        {
            string he, tuyen;
            internal void Them(List<(object[] GiaTri, int MauDong)> rows, int n, string system, string route)
            {
                if (n == 0) return;
                void Add(string text, int style)
                {
                    var cells = new object[n];
                    cells[0] = text;
                    rows.Add((cells, style));
                }
                if (he != system)
                {
                    Add(system, MauHe);
                    he = system;
                    tuyen = null;
                }
                if (tuyen != route)
                {
                    Add(route, MauTuyen);
                    tuyen = route;
                }
            }
        }

        internal static void GhiBangDangXem(string tep, string sheet, string[] tieuDe, double[] rong,
            IReadOnlyList<(object[] GiaTri, int MauDong)> dong)
        {
            if (tieuDe.Length == 0 || tieuDe.Length > 26 || dong.Count > 1048574)
                throw new InvalidOperationException("Kích thước bảng vượt phạm vi xuất Excel.");

            var chieuRong = tieuDe.Select((ten, i) =>
            {
                if (ten.StartsWith("Ghi chú", StringComparison.Ordinal)) return 30.914;
                switch (ten)
                {
                    case "STT": return 5.25;
                    case "Diễn giải": return 34.582;
                    case "W": case "H": case "W'": case "H'": case "W''": case "H''":
                    case "L": case "R/Ø": return 6.164;
                    case "E/góc": return 10.75;
                    case "ĐVT": case "SL": return 8;
                    case "Kiểu mối ghép": return 11.664;
                    default: return Math.Max(8, Math.Min(25, Math.Max(ten.Length + 2, rong[i] / 7)));
                }
            }).ToArray();
            var cotCuoi = (char)('A' + tieuDe.Length - 1);
            using (var f = new FileStream(tep, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(f, ZipArchiveMode.Create))
            {
                GhiCauTruc(zip, new[] { sheet }, "$A$1:$" + cotCuoi + "$" + So(dong.Count + 2));
                using (var x = Mo(zip, "xl/worksheets/sheet1.xml"))
                {
                    x.WriteStartElement("worksheet", S);
                    x.WriteStartElement("sheetPr", S);
                    Muc(x, S, "pageSetUpPr", "fitToPage", "1");
                    x.WriteEndElement();
                    x.WriteStartElement("sheetViews", S);
                    x.WriteStartElement("sheetView", S);
                    x.WriteAttributeString("workbookViewId", "0");
                    x.WriteAttributeString("showGridLines", "0");
                    x.WriteAttributeString("zoomScale", "85");
                    x.WriteEndElement();
                    x.WriteEndElement();

                    x.WriteStartElement("cols", S);
                    for (int c = 0; c < chieuRong.Length; c++)
                        Muc(x, S, "col", "min", So(c + 1), "max", So(c + 1), "width", So(chieuRong[c]), "customWidth", "1");
                    x.WriteEndElement();
                    x.WriteStartElement("sheetData", S);
                    x.WriteStartElement("row", S);
                    x.WriteAttributeString("r", "1");
                    x.WriteAttributeString("ht", "22.5");
                    x.WriteAttributeString("customHeight", "1");
                    for (int c = 0; c < tieuDe.Length; c++)
                        O(x, TocDo(c, 1), c == 0 ? sheet.ToUpper(CultureInfo.GetCultureInfo("vi-VN")) : null, 11);
                    x.WriteEndElement();
                    foreach (int i in Enumerable.Range(-1, dong.Count + 1))
                    {
                        bool header = i < 0;
                        bool group = !header && LaDauMuc(dong[i].MauDong); double height = header ? 38 : 25.5;
                        if (!header)
                            for (int c = 0; c < tieuDe.Length; c++)
                                if (dong[i].GiaTri[c] is string t)
                                    height = Math.Max(height, CaoDongKL(t, group ? chieuRong.Sum() : chieuRong[c]));
                        int style = header || dong[i].MauDong == MauDongTong ? 12 :
                            group ? (dong[i].MauDong == MauHe ? 25 : 26) : dong[i].MauDong == 3 ? 15 : dong[i].MauDong == 4 ? 16 : 13;
                        x.WriteStartElement("row", S);
                        x.WriteAttributeString("r", So(i + 3));
                        x.WriteAttributeString("ht", So(height));
                        x.WriteAttributeString("customHeight", "1");
                        for (int c = 0; c < tieuDe.Length; c++)
                        {
                            var value = header ? tieuDe[c] : dong[i].GiaTri[c];
                            int kieu = style;
                            if (!group && style != 12 && style != 15)
                            {
                                int nen = style == 16 ? 2 : style - 13;
                                if (tieuDe[c] == "STT") kieu = style == 16 ? 24 : 23;
                                else if (value is double so && so != Math.Truncate(so)) kieu = 17 + nen;
                                else if (!(tieuDe[c] == "Diễn giải" || tieuDe[c].StartsWith("Ghi chú", StringComparison.Ordinal)) && (value is double || value is int || tieuDe[c] == "ĐVT" || tieuDe[c] == "Mã" || tieuDe[c] == "Kiểu mối ghép"))
                                    kieu = 20 + nen;
                            }
                            O(x, TocDo(c, i + 3), value, kieu);
                        }
                        x.WriteEndElement();
                    }
                    x.WriteEndElement();
                    if (tieuDe.Length > 1)
                    {
                        x.WriteStartElement("mergeCells", S);
                        Muc(x, S, "mergeCell", "ref", "A1:" + cotCuoi + "1");
                        for (int i = 0; i < dong.Count; i++)
                            if (LaDauMuc(dong[i].MauDong))
                                Muc(x, S, "mergeCell", "ref", "A" + (i+3) + ":" + cotCuoi + (i+3));
                        x.WriteEndElement();
                    }
                    Muc(x, S, "pageMargins", "left", "0.25", "right", "0.25", "top", "0.3", "bottom", "0.3", "header", "0.15", "footer", "0.15");
                    Muc(x, S, "pageSetup", "paperSize", "9", "orientation", "portrait", "fitToWidth", "1", "fitToHeight", "0");
                    x.WriteEndElement();
                }
            }
        }

        static int CaoDongKL(string text, double width)
        {
            // Excel đo chiều rộng bằng ký tự số. Chừa đệm cho ký tự rộng và ngắt dòng theo từ.
            double max = Math.Max(4, width - 2);
            int lines = 0;
            foreach (var paragraph in text.Replace("\r", "").Split('\n'))
            {
                lines++;
                double line = 0;
                foreach (var word in paragraph.Split(' '))
                {
                    double size = word.Sum(c => "MWmw@%".Contains(c) ? 1.35 : "il.,:|'".Contains(c) ? 0.48 : 1.0);
                    if (line > 0 && line + size + 1 > max) { lines++; line = 0; }
                    while (size > max) { lines++; size -= max; }
                    line += size + 1;
                }
            }
            return Math.Min(405, 8 + 16 * lines);
        }

        static void Sheet(XmlWriter x,List<DongOngMang> ds,CotKL[] cot,Action them)
        {
            x.WriteStartElement("worksheet",S);
            x.WriteStartElement("sheetViews",S); x.WriteStartElement("sheetView",S);
            x.WriteAttributeString("workbookViewId","0");
            Muc(x,S,"pane","ySplit","1","topLeftCell","A2","activePane","bottomLeft","state","frozen");
            x.WriteEndElement();x.WriteEndElement();
            x.WriteStartElement("cols",S);
            for(int i=0;i<cot.Length;i++) Muc(x,S,"col","min",So(i+1),"max",So(i+1),"width",So(Math.Max(8,cot[i].Rong/6.5)),
                "customWidth","1","hidden",cot[i].An?"1":"0");
            x.WriteEndElement();
            x.WriteStartElement("sheetData",S);
            for(int i=0;i<=ds.Count;i++)
            {
                x.WriteStartElement("row",S); x.WriteAttributeString("r",So(i+1));
                for(int c=0;c<cot.Length;c++)
                {
                    var value=i==0?cot[c].Nhan:cot[c].GiaTri(ds[i-1]);
                    O(x,TocDo(c,i+1),value,i==0?1:cot[c].SoLe && value is double d && d!=Math.Truncate(d)?2:0);
                }
                x.WriteEndElement(); them();
            }
            var cotBaoOn = Array.FindIndex(cot, c => c.Ten == nameof(DongOngMang.DienTichCachNhiet));
            if (cotBaoOn >= 0) GhiTongCachNhiet(x, ds, ds.Count+1, 2, cotBaoOn);
            x.WriteEndElement();
            if(ds.Count>0) Muc(x,S,"autoFilter","ref","A1:"+TocDo(cot.Length-1,ds.Count+1));
            x.WriteEndElement();
        }

        static void GhiTongCachNhiet(XmlWriter x, List<DongOngMang> rows, int cuoi, int dau, int cot)
        {
            if (!rows.Any(r => r.LopCachNhiet != null)) return;
            int thieu = rows.Count(r => r.LopCachNhiet != null && !r.DienTichCachNhiet.HasValue);
            int dong = cuoi + 1;
            DongPhieu(x, dong, 25);
            O(x, "C"+dong, thieu == 0 ? "Tổng cách nhiệt (m²)" : "Tổng cách nhiệt đã tính (m²)", 3);
            x.WriteStartElement("c", S);
            x.WriteAttributeString("r", TocDo(cot,dong));
            x.WriteAttributeString("s", "9");
            x.WriteElementString("f", S, $"SUBTOTAL(109,{TocDo(cot,dau)}:{TocDo(cot,cuoi)})");
            x.WriteElementString("v", S, Convert.ToString(rows.Sum(r => r.DienTichCachNhiet ?? 0), CultureInfo.InvariantCulture));
            x.WriteEndElement();
            if (thieu > 0) O(x, TocDo(cot+1,dong), $"{thieu} dòng thiếu diện tích", 5);
            x.WriteEndElement();
        }

        static void DinhDang(XmlWriter x, bool bangXuat)
        {
            x.WriteStartElement("styleSheet",S);
            x.WriteStartElement("numFmts",S); x.WriteAttributeString("count","1");
            Muc(x,S,"numFmt","numFmtId","164","formatCode","0.###"); x.WriteEndElement();
            x.WriteStartElement("fonts",S); x.WriteAttributeString("count",bangXuat?"5":"3"); for(int i=0;i<(bangXuat?5:3);i++)
            {
                x.WriteStartElement("font",S);
                if(i==1){Muc(x,S,"b");Muc(x,S,"color","rgb","FFFFFFFF");}
                if(i>=2){Muc(x,S,"b");Muc(x,S,"color","rgb",bangXuat ? (i==3?"FF000000":"FFFF0000") : "FF174B67");}
                Muc(x,S,"sz","val",i==3?"14":i==4?"12":"11");Muc(x,S,"name","val",bangXuat?"Times New Roman":"Calibri");x.WriteEndElement();
            }
            x.WriteEndElement();
            x.WriteStartElement("fills",S); x.WriteAttributeString("count",bangXuat?"9":"6");
            foreach(var color in  (bangXuat ? new[]{"none","gray125","FFFF0000","FFFFFF00","FFFFC7CE","FFFFF3D1","FF00B0F0","FF174B67","FFDBEDF5"} : new[]{"none","gray125","FF245575","FFCFEAF3","FFFCE0D1","FFFFF3D1"}))
            {
                bool solid=color.StartsWith("FF",StringComparison.Ordinal);
                x.WriteStartElement("fill",S);x.WriteStartElement("patternFill",S);x.WriteAttributeString("patternType",solid?"solid":color);
                if(solid){Muc(x,S,"fgColor","rgb",color);Muc(x,S,"bgColor","indexed","64");}
                x.WriteEndElement();x.WriteEndElement();
            }
            x.WriteEndElement();
            x.WriteStartElement("borders",S); x.WriteAttributeString("count",bangXuat?"4":"2");x.WriteStartElement("border",S);
            foreach(var edge in new[]{"left","right","top","bottom","diagonal"}) Muc(x,S,edge);
            x.WriteEndElement();x.WriteStartElement("border",S);
            foreach(var edge in new[]{"left","right","top","bottom"})
            {
                x.WriteStartElement(edge,S);x.WriteAttributeString("style","thin");
                Muc(x,S,"color","rgb","FF9EC2D3");x.WriteEndElement();
            }
            Muc(x,S,"diagonal");x.WriteEndElement();
            if (bangXuat)
            {
                foreach (bool header in new[] { false, true })
                {
                    x.WriteStartElement("border", S);
                    foreach (var edge in new[] { "left", "right", "top", "bottom" })
                    {
                        x.WriteStartElement(edge, S);
                        x.WriteAttributeString("style", header || edge == "left" || edge == "right" ? "thin" : "hair");
                        Muc(x, S, "color", "auto", "1");
                        x.WriteEndElement();
                    }
                    Muc(x, S, "diagonal");
                    x.WriteEndElement();
                }
            }
            x.WriteEndElement();
            x.WriteStartElement("cellStyleXfs",S); x.WriteAttributeString("count","1");
            Muc(x,S,"xf","numFmtId","0","fontId","0","fillId","0","borderId","0"); x.WriteEndElement();
            x.WriteStartElement("cellXfs",S); x.WriteAttributeString("count",bangXuat?"27":"11");
            Muc(x,S,"xf","numFmtId","0","fontId","0","fillId","0","borderId","0","xfId","0");
            Muc(x,S,"xf","numFmtId","0","fontId","1","fillId","2","borderId","0","xfId","0","applyFill","1","applyFont","1");
            Muc(x,S,"xf","numFmtId","164","fontId","0","fillId","0","borderId","0","xfId","0","applyNumberFormat","1");
            FormStyle(x,0,3,true);
            FormStyle(x,0,4,true);
            FormStyle(x,0,5);
            FormStyle(x,0,0);
            FormStyle(x,164,0);
            FormStyle(x,10,0);
            FormStyle(x,164,5);
            FormStyle(x,10,5);
            if (bangXuat)
            {
                KieuBangXuat(x, 3, 6, true, false, 3);
                KieuBangXuat(x, 1, 2, true, false, 3);
                KieuBangXuat(x, 0, 0, false, false);
                KieuBangXuat(x, 0, 0, false, false);
                KieuBangXuat(x, 2, 3, false, false);
                KieuBangXuat(x, 0, 4, false, false);
                foreach (int nen in new[] { 0, 0, 4 }) KieuBangXuat(x, 0, nen, false, true);
                foreach (int nen in new[] { 0, 0, 4 }) KieuBangXuat(x, 0, nen, true, false);
                KieuBangXuat(x, 4, 0, true, false);
                KieuBangXuat(x, 4, 4, true, false);
                KieuBangXuat(x, 1, 7, false, false);
                KieuBangXuat(x, 3, 8, false, false);
            }
            x.WriteEndElement();
            x.WriteStartElement("cellStyles",S); x.WriteAttributeString("count","1");
            Muc(x,S,"cellStyle","name","Normal","xfId","0","builtinId","0");x.WriteEndElement();x.WriteEndElement();
        }

        static void KieuBangXuat(XmlWriter x, int font, int fill, bool giua, bool so, int vien = 2)
        {
            x.WriteStartElement("xf", S);
            x.WriteAttributeString("numFmtId", so ? "164" : "0");
            x.WriteAttributeString("fontId", So(font));
            x.WriteAttributeString("fillId", So(fill));
            x.WriteAttributeString("borderId", So(vien));
            x.WriteAttributeString("applyBorder", "1");
            x.WriteAttributeString("xfId", "0");
            x.WriteAttributeString("applyNumberFormat", so ? "1" : "0");
            x.WriteAttributeString("applyFill", "1");
            x.WriteAttributeString("applyFont", "1");
            x.WriteAttributeString("applyAlignment", "1");
            x.WriteStartElement("alignment", S);
            x.WriteAttributeString("vertical", "center");
            x.WriteAttributeString("wrapText", "1");
            if (giua) x.WriteAttributeString("horizontal", "center");
            x.WriteEndElement();
            x.WriteEndElement();
        }

        static void O(XmlWriter x,string toa,object v,int dinhDang)
        {
            if(v==null&&dinhDang==0)return;
            x.WriteStartElement("c",S); x.WriteAttributeString("r",toa);
            if(dinhDang!=0)x.WriteAttributeString("s",So(dinhDang));
            if(v is string t)
            {
                x.WriteAttributeString("t","inlineStr");
                x.WriteStartElement("is",S); x.WriteStartElement("t",S);
                x.WriteAttributeString("xml","space",null,"preserve");
                x.WriteString(new string(t.Where(XmlConvert.IsXmlChar).Take(32767).ToArray()));
                x.WriteEndElement(); x.WriteEndElement();
            }
            else if(v!=null)x.WriteElementString("v",S,Convert.ToString(v,CultureInfo.InvariantCulture));
            x.WriteEndElement();
        }

        static string TocDo(int cot,int dong) => ((char)('A'+cot)).ToString()+So(dong);
        static string So(double x) => x.ToString("0.###",CultureInfo.InvariantCulture);
        static XmlWriter Mo(ZipArchive zip,string ten) => XmlWriter.Create(zip.CreateEntry(ten).Open(),new XmlWriterSettings{CloseOutput=true});
        static void GhiLoai(XmlWriter x,string ten,string loai)
            => Muc(x,C,"Override","PartName",ten,"ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml."+loai+"+xml");
        static void LienKet(XmlWriter x,int id,string loai,string tep)
            => Muc(x,P,"Relationship","Id","rId"+id,"Type",R+"/"+loai,"Target",tep);
        static void Muc(XmlWriter x,string ns,string ten,params string[] props)
        {
            x.WriteStartElement(ten,ns);
            for(int i=0;i<props.Length;i+=2)x.WriteAttributeString(props[i],props[i+1]);
            x.WriteEndElement();
        }
    }
}
