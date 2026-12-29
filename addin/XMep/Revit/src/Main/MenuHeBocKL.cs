using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shell;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal sealed class MenuHeBocKL : DockPanel
    {
        internal const string OngGio="Ống gió";
        internal const string CapNuoc="Cấp nước";
        internal const string ThoatNuoc="Thoát nước";
        internal const string Pccc="PCCC";
        internal const string Chiller="Chiller";
        internal const string Mang="Thang máng cáp";
        internal const string ThangCap = "Thang cáp";
        internal const string MangCap = "Máng cáp";
        internal const string KhayCap = "Khay cáp đột lỗ";
        internal const string PhuKienCap = "Phụ kiện cáp chưa rõ loại";
        internal static string NhanHe(string he) => he == Mang ? "Hệ điện" : he;
        internal const string Khac="Hệ khác";
        static readonly string[] CacHe={OngGio,CapNuoc,ThoatNuoc,Pccc,Chiller,Mang,Khac};
        internal static IEnumerable<string> CacTabOngMang => CacHe.Skip(1);
        internal static string TabCuaHe(string he) => CacHe.FirstOrDefault(tab => Chua(tab, he));
        readonly BangMau _m;
        readonly bool _danhDauDangDung;
        readonly UniformGrid _cacNut=new UniformGrid{Rows=1};

        public MenuHeBocKL(Window w,BangMau m,string hien,Action<string> chon,string[] cacHe=null,string goiY="Bốc ")
        {
            _m=m;
            _danhDauDangDung = w is CuaSoKL;
            Margin=new Thickness(10,0,7,0);
            VerticalAlignment=VerticalAlignment.Center;
            WindowChrome.SetIsHitTestVisibleInChrome(this,true);
            foreach(var he in cacHe ?? CacHe)
            {
                var nut=GiaoDien.Nut(w,NhanHe(he),null,"NutNho");
                nut.Tag=he;
                nut.Padding=new Thickness(3,2,3,2);
                nut.MinWidth=0;
                nut.Height=29;
                nut.FontSize=13;
                nut.Margin=new Thickness(3,2,3,2);
                nut.ToolTip=goiY+NhanHe(he)+" trong view hiện tại";
                WindowChrome.SetIsHitTestVisibleInChrome(nut,true);
                nut.Click+=(s,e)=>chon(he);
                _cacNut.Children.Add(nut);
            }
            Children.Add(_cacNut);
            DanhDau(hien);
        }

        public void DanhDau(string he)
        {
            foreach(var b in _cacNut.Children.OfType<Button>())
            {
                bool chon=Equals(b.Tag,he);
                b.FontWeight=FontWeights.SemiBold;
                if (_danhDauDangDung)
                {
                    DatMauNutDau(b);
                    NutSangKL.Dat(b, chon);
                }
                else
                {
                    b.BorderBrush=BangMau.Co(BangMau.Mau(chon?(_m.Toi?0xADC9FF:0x537BAE):(_m.Toi?0x59637E:0xA9B8D5)));
                    b.Background=BangMau.Co(BangMau.Mau(chon?(_m.Toi?0x465984:0xD5E7FF):(_m.Toi?0x354259:0xF3F7FD)));
                }
            }
        }

        void DatMauNutDau(Button nut)
        {
            nut.Background = _m.NenThan;
            nut.BorderBrush = BangMau.VienNutDauKL;
            nut.Foreground = BangMau.ChuPhuDauKL;
        }

        public void DatNutXem(params Button[] nut)
        {
            var rail=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(12,0,0,0)};
            foreach(var b in nut)
            {
                b.Height=29;
                b.Margin=new Thickness(3,2,0,2);
                b.Padding=new Thickness(8,2,8,2);
                b.FontSize=13;
                if (_danhDauDangDung) DatMauNutDau(b);
                WindowChrome.SetIsHitTestVisibleInChrome(b,true);
                rail.Children.Add(b);
            }
            DockPanel.SetDock(rail,Dock.Right);
            Children.Insert(0,rail);
        }

        public static bool Chua(string menu,string he)
        {
            if(menu==null)return true;
            if(he==null)return menu==Khac;
            switch(menu)
            {
                case CapNuoc: return he==CapNuoc||he=="Cấp nước nóng";
                case ThoatNuoc: return he.StartsWith("Thoát",StringComparison.Ordinal)||he=="Nước ngưng"||he=="Thông hơi";
                case Pccc: case Chiller: return he==menu;
                case Mang: return he == Mang || he == ThangCap || he == MangCap || he == KhayCap || he == PhuKienCap;
                case Khac: return !CacHe.Take(6).Any(x=>Chua(x,he));
                default: return false;
            }
        }
    }
}
