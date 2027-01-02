using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using Autodesk.Revit.DB;
using XMEP.Core.Luat;

namespace XMEP.Revit.Lenh
{
    internal sealed class QuyCachDaChot
    {
        public string DienGiai, VatLieu, HoanThien;
        public decimal? ChieuDay;

        public static string KhoaMoHinh(Document doc)
        {
            if (doc.IsModelInCloud)
            {
                var cloud=doc.GetCloudModelPath();
                return Bam("cloud|"+cloud.GetProjectGUID()+"|"+cloud.GetModelGUID());
            }
            if (string.IsNullOrWhiteSpace(doc.PathName)) return null;
            string Theo(string tep) => Bam("file|"+tep.Trim().ToUpperInvariant()+"|"+doc.ProjectInformation?.UniqueId);
            string theoLocal=Theo(doc.PathName),goc=null;
            if(doc.IsWorkshared)
            {
                var mp=doc.GetWorksharingCentralModelPath();
                if(mp!=null)goc=ModelPathUtils.ConvertModelPathToUserVisiblePath(mp);
            }
            if(string.IsNullOrWhiteSpace(goc))return theoLocal;
            var khoa=Theo(goc);
            if(khoa!=theoLocal)ChuyenKhoa(theoLocal,khoa);
            return khoa;
        }

        // Bản trước lưu theo đường dẫn tệp local. Gộp một lần sang khóa theo central để không mất quy cách đã chốt.
        static void ChuyenKhoa(string cu,string moi)
        {
            if(!File.Exists(Tep(cu)))return;
            TrongKhoa(moi,()=>
            {
                if(!File.Exists(Tep(cu)))return;
                var x=Doc(moi);
                if(KhoXml.Gop(x.Root,Doc(cu).Root)>0)KhoXml.Luu(x,Tep(moi));
                File.Move(Tep(cu),Tep(cu)+"."+Guid.NewGuid().ToString("N")+".dachuyen");
            });
        }

        static void TrongKhoa(string khoa,Action viec)
        {
            using(var m=new Mutex(false,@"Local\XMEP_QuyCach_"+khoa))
            {
                bool coKhoa=false;
                try
                {
                    try{coKhoa=m.WaitOne(TimeSpan.FromSeconds(5));}
                    catch(AbandonedMutexException){coKhoa=true;}
                    if(!coKhoa)throw new IOException("Một phiên Revit khác đang lưu quy cách. Bấm Lưu lại.");
                    viec();
                }
                finally{if(coKhoa)m.ReleaseMutex();}
            }
        }

        static string Bam(string text)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
        }

        static string ThuMuc => Path.Combine(ProfessionalPaths.Data,"QuyCach");
        static string Tep(string khoa) => Path.Combine(ThuMuc,khoa+".xml");

        static XDocument Doc(string khoa)
        {
            var x=khoa==null?null:KhoXml.Doc(Tep(khoa));
            if(x==null)return new XDocument(new XElement("QuyCach",new XAttribute("version",1)));
            if(x.Root?.Name!="QuyCach" || (string)x.Root.Attribute("version")!="1")
                throw new InvalidDataException("Tệp quy cách đã chốt không đọc được.");
            return x;
        }

        public static void Nap(string khoa,IEnumerable<DongOngMang> rows)
        {
            if(khoa==null)return;
            var maps=Doc(khoa).Root.Elements("PhuKien").ToDictionary(x=>(string)x.Attribute("uid"));
            foreach(var r in rows.Where(x=>x.ChotDuoc))
            {
                if(!maps.TryGetValue(r.UidRevit,out var e) || (long?)e.Attribute("id")!=r.Id)continue;
                if((string)e.Element("DauVet")!=r.DauVet)
                {
                    r.CanKiem=Ghep(r.CanKiem,"Mô hình đã đổi quy cách. Chốt lại phụ kiện này.");
                    continue;
                }
                var data=new QuyCachDaChot{DienGiai=(string)e.Element("DienGiai"),VatLieu=(string)e.Element("VatLieu"),
                    HoanThien=(string)e.Element("HoanThien"),ChieuDay=(decimal?)e.Element("ChieuDay")};
                if(!data.HopLe(r,out _))
                {
                    r.CanKiem=Ghep(r.CanKiem,"Quy cách đã lưu thiếu thông tin. Chốt lại phụ kiện này.");
                    continue;
                }
                data.ApDung(r);
            }
        }

        public bool HopLe(DongOngMang r,out string loi)
        {
            loi=null;
            if(!r.ChotDuoc)loi="Chọn một phụ kiện có ID Revit.";
            else if(string.IsNullOrWhiteSpace(DienGiai))loi="Nhập mô tả đặt hàng.";
            else if(r.LaPhuKienMang && (!(ChieuDay>0)||string.IsNullOrWhiteSpace(VatLieu)||string.IsNullOrWhiteSpace(HoanThien)))
                loi="Nhập chiều dày lớn hơn 0, vật liệu và hoàn thiện.";
            return loi==null;
        }

        public static void Luu(string khoa,DongOngMang r,QuyCachDaChot data)
        {
            if(khoa==null)throw new InvalidOperationException("Lưu mô hình Revit trước khi chốt quy cách.");
            if(data!=null&&!data.HopLe(r,out var loi))throw new InvalidOperationException(loi);
            TrongKhoa(khoa,()=>
            {
                var x=Doc(khoa);
                x.Root.Elements("PhuKien").Where(e=>(string)e.Attribute("uid")==r.UidRevit).Remove();
                if(data!=null)x.Root.Add(new XElement("PhuKien",new XAttribute("uid",r.UidRevit),new XAttribute("id",r.Id),
                    new XElement("DauVet",r.DauVet),new XElement("DienGiai",data.DienGiai.Trim()),
                    new XElement("VatLieu",data.VatLieu?.Trim()),new XElement("HoanThien",data.HoanThien?.Trim()),
                    data.ChieuDay.HasValue?new XElement("ChieuDay",data.ChieuDay.Value):null));
                KhoXml.Luu(x,Tep(khoa));
            });
        }

        public void ApDung(DongOngMang r)
        {
            r.DaChot=this;
            r.DienGiai=DienGiai.Trim();
            if(r.LaPhuKienMang)
            {
                r.VatLieuDat=VatLieu.Trim();
                r.DienGiai+=" · T"+ChieuDay.Value.ToString("0.###",CultureInfo.InvariantCulture)+" mm · "+VatLieu.Trim()+" · "+HoanThien.Trim();
            }
            r.CanKiem=null;
            r.GhiChuDat=null;
        }

        public static void PhucHoi(DongOngMang r)
        {
            r.DaChot=null;
            r.DienGiai=r.DienGiaiGoc;
            r.VatLieuDat=r.VatLieuGoc;
            r.GhiChuDat=r.GhiChuGoc;
            r.CanKiem=r.CanKiemGoc;
        }

        static string Ghep(string a,string b) => string.IsNullOrWhiteSpace(a)?b:a+" · "+b;
}
}
