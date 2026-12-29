using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace XMEP.Revit.Lenh
{
    internal static partial class ExcelKLOngMang
    {
        static int ThuTuHe(string ten)
        {
            switch(ten)
            {
                case "Cấp nước": return 0;
                case "Cấp nước nóng": return 1;
                case "Nước ngưng": return 2;
                case "PCCC": return 3;
                case "Chiller": return 4;
                case MenuHeBocKL.Mang:
                case MenuHeBocKL.ThangCap:
                case MenuHeBocKL.MangCap:
                case MenuHeBocKL.KhayCap:
                case MenuHeBocKL.PhuKienCap: return 5;
                default: return 6;
            }
        }

        static void FormStyle(XmlWriter x,int so,int mau,bool tieuDe=false)
        {
            x.WriteStartElement("xf",S);
            x.WriteAttributeString("numFmtId",So(so));x.WriteAttributeString("fontId",tieuDe?"2":"0");
            x.WriteAttributeString("fillId",So(mau));x.WriteAttributeString("borderId","1");
            x.WriteAttributeString("xfId","0");x.WriteAttributeString("applyFill","1");
            x.WriteAttributeString("applyBorder","1");x.WriteAttributeString("applyAlignment","1");
            if(tieuDe)x.WriteAttributeString("applyFont","1");
            if(so!=0)x.WriteAttributeString("applyNumberFormat","1");
            Muc(x,S,"alignment","vertical","center","wrapText","1");
            x.WriteEndElement();
        }

        static void SheetDat(XmlWriter x,string he,List<DongOngMang> rows,Action them)
        {
            string[] cot={"BOQ","STT","Mô tả","Mã vật liệu","ĐVT","KL bốc","KL hạn mức","KL đã đặt","KL đặt hàng",
                "KL còn lại","% Đặt hàng","% Tiến độ","Khu vực thi công","Ghi chú","Đối chiếu"};
            int[] rong={13,6,46,19,7,13,14,13,14,13,11,11,17,23,12};
            bool coCachNhiet = rows.Any(r => r.LopCachNhiet != null);
            if (coCachNhiet)
            {
                cot = cot.Concat(CotCachNhiet.Select(c => c.Nhan)).ToArray();
                rong = rong.Concat(new[] { 22, 16, 14 }).ToArray();
            }
            cot = cot.Concat(new[] { CotTenRevit.Nhan, "Hệ" }).ToArray();
            rong = rong.Concat(new[] { 38, 25 }).ToArray();
            string cuoi = ((char)('A' + cot.Length - 1)).ToString();
            x.WriteStartElement("worksheet",S);
            x.WriteStartElement("sheetPr",S);Muc(x,S,"pageSetUpPr","fitToPage","1");x.WriteEndElement();
            x.WriteStartElement("sheetViews",S);x.WriteStartElement("sheetView",S);
            x.WriteAttributeString("workbookViewId","0");x.WriteAttributeString("showGridLines","0");
            Muc(x,S,"pane","ySplit","3","topLeftCell","A4","activePane","bottomLeft","state","frozen");
            x.WriteEndElement();x.WriteEndElement();
            x.WriteStartElement("cols",S);
            for(int i=0;i<rong.Length;i++)
                Muc(x,S,"col","min",So(i+1),"max",So(i+1),"width",So(rong[i]),"customWidth","1");
            x.WriteEndElement();
            x.WriteStartElement("sheetData",S);
            var merges=new List<string>{"A1:"+cuoi+"1","A2:"+cuoi+"2"};
            DongPhieu(x,1,25);O(x,"A1","CHI TIẾT ĐƠN HÀNG – "+he.ToUpperInvariant(),1);x.WriteEndElement();
            DongPhieu(x,2,20);
            O(x,"A2","Ô vàng dùng để nhập. Tra mã Đối chiếu trong sheet Theo vị trí.",0);x.WriteEndElement();
            DongPhieu(x,3,30);
            for(int c=0;c<cot.Length;c++)O(x,TocDo(c,3),cot[c],3);
            x.WriteEndElement();them();
            int dong=3,stt=0;
            if(rows.Count==0)
            {
                DongPhieu(x,++dong,20);
                O(x,"A"+dong,"Xem các vật tư cần chốt trong sheet Cần kiểm.",4);x.WriteEndElement();
                merges.Add("A"+dong+":"+cuoi+dong);
            }
            foreach(var part in rows.GroupBy(r=>r.PhanDat).OrderBy(g=>g.Key=="Phụ kiện"?1:g.Key=="Van"?2:0))
            {
                DongPhieu(x,++dong,22);
                O(x,"A"+dong,part.Key.ToUpperInvariant(),4);
                x.WriteEndElement();merges.Add("A"+dong+":"+cuoi+dong);
                foreach(var item in part)
                {
                    bool canChot=!string.IsNullOrWhiteSpace(item.GhiChuDat);
                    bool met=item.Dvt=="m";
                    DongPhieu(x,++dong,item.DienGiai.Length>50||item.GhiChuDat?.Length>30||
                        item.MaVatLieuDat?.Length>22||item.KhuVucDat?.Length>19||item.MaBOQ?.Length>14?38:23);
                    object[] values={item.MaBOQ,++stt,item.DienGiai,item.MaVatLieuDat,item.Dvt=="m"?"Mét":"Cái",item.SL,
                        null,null,canChot?null:item.SL,null,null,null,item.KhuVucDat,item.GhiChuDat,item.MaDoiChieu};
                    int[] styles={5,6,6,5,6,met?7:6,met?9:5,met?9:5,met?9:5,met?7:6,8,10,5,5,6};
                    if(coCachNhiet)
                    {
                        values=values.Concat(CotCachNhiet.Select(c=>c.GiaTri(item))).ToArray();
                        styles=styles.Concat(new[]{5,7,6}).ToArray();
                    }
                    values = values.Concat(new object[] { item.TenRevit, item.He }).ToArray();
                    styles = styles.Concat(new[] { 5, 5 }).ToArray();
                    for(int c=0;c<values.Length;c++)
                    {
                        string toa=TocDo(c,dong);
                        if(c==9)OCongThuc(x,toa,$"IF(COUNT(G{dong}:I{dong})=3,G{dong}-H{dong}-I{dong},\"\")",styles[c]);
                        else if(c==10)OCongThuc(x,toa,$"IF(AND(ISNUMBER(I{dong}),G{dong}>0),I{dong}/G{dong},\"\")",8);
                        else O(x,toa,values[c],styles[c]);
                    }
                    x.WriteEndElement();them();
                }
            }
            if (coCachNhiet) GhiTongCachNhiet(x, rows, dong, 4, Array.IndexOf(cot, "Cách nhiệt (m²)"));
            x.WriteEndElement();
            x.WriteStartElement("mergeCells",S);x.WriteAttributeString("count",So(merges.Count));
            foreach(var merge in merges)Muc(x,S,"mergeCell","ref",merge);
            x.WriteEndElement();
            Muc(x,S,"pageMargins","left","0.25","right","0.25","top","0.4","bottom","0.4","header","0.15","footer","0.15");
            Muc(x,S,"pageSetup","orientation","landscape","fitToWidth","1","fitToHeight","0");
            x.WriteEndElement();
        }

        static void DongPhieu(XmlWriter x,int dong,int cao)
        {
            x.WriteStartElement("row",S);x.WriteAttributeString("r",So(dong));
            x.WriteAttributeString("ht",So(cao));x.WriteAttributeString("customHeight","1");
        }

        static void OCongThuc(XmlWriter x,string toa,string congThuc,int style)
        {
            x.WriteStartElement("c",S);x.WriteAttributeString("r",toa);
            x.WriteAttributeString("s",So(style));x.WriteAttributeString("t","str");
            x.WriteElementString("f",S,congThuc);x.WriteElementString("v",S,"");x.WriteEndElement();
        }
    }
}
