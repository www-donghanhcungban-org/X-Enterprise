using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal sealed partial class CuaSoKLOngMang
    {
        string _khoaChot;
        Button _nutChot, _nutBoChot, _nutBoKL;
        CheckBox _hienDaChot, _hienDaBo;
        CuaSoNhapQuyCach _nhapQuyCach;

        void TaoNutKiem()
        {
            _nutChot=Nut("Chốt quy cách",MoNhapQuyCach,"NutRuc");
            _nutBoChot=Nut("Bỏ chốt",BoChot);
            _nutChot.IsEnabled = _nutBoChot.IsEnabled = false;
            _hienDaChot=new CheckBox{Content="Hiện mục đã chốt",Foreground=_m.Chu,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0)};
            _hienDaChot.Checked+=(s,e)=>Loc();
            _hienDaChot.Unchecked+=(s,e)=>Loc();
        }

        void TaoNutBoKL()
        {
            _nutBoKL = Nut("Loại dòng đang chọn", DoiBoKL);
            CuaSoKL.DatNhanNutLoaiKL(_nutBoKL, false, false);
            _nutBoKL.IsEnabled = false;
            _hienDaBo = new CheckBox { Content = "Hiện dòng đã bỏ (0)", Foreground = _m.Chu,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            _hienDaBo.Checked += (s, e) => DanhDauBang();
            _hienDaBo.Unchecked += (s, e) => DanhDauBang();
            _nutCapNhatKL = _host.NutCapNhatKL(nut => Chay(_phamViDaBoc, capNhat: true, nut: nut));
            _nutCapNhatKL.IsEnabled = false;
        }

        DockPanel TaoBangKiem()
        {
            var root = new DockPanel();
            var lyDo = Nhan("Chọn một dòng để xem lý do cần kiểm.");
            lyDo.Margin = new Thickness(10, 1, 10, 7);
            lyDo.TextWrapping = TextWrapping.Wrap;
            _canKiem.SelectionChanged += (s, e) =>
            {
                var row = _canKiem.SelectedItem as DongOngMang;
                lyDo.Text = row == null ? "Chọn một dòng để xem lý do cần kiểm." : row.KiemTra;
            };
            DockPanel.SetDock(lyDo, Dock.Top);
            root.Children.Add(lyDo);
            root.Children.Add(_canKiem);
            return root;
        }

        void CapNhatNutChot()
        {
            if(_nutChot==null)return;
            var r = _canKiem.SelectedItem as DongOngMang;
            bool xemDaBo = _hienDaBo.IsChecked == true;
            bool nhom = !xemDaBo && _bangDangXem == 1;
            _nutChot.IsEnabled = !_ban && !xemDaBo && r?.ChotDuoc == true;
            _nutBoChot.IsEnabled = !_ban && !xemDaBo && r?.DaChot != null;
            _hienDaBo.IsEnabled = !_ban;
            CuaSoKL.DatNhanNutLoaiKL(_nutBoKL, xemDaBo, nhom);
            _nutBoKL.IsEnabled = !_ban && DongChonBoKL() != null;
        }

        DongOngMang DongChonBoKL()
        {
            var luoi = _hienDaBo.IsChecked == true ? _daBo :
                _bangDangXem == 1 ? _tongHop : _bangDangXem == 2 ? _canKiem : _chiTiet;
            return luoi.SelectedItem as DongOngMang;
        }

        void DoiBoKL()
        {
            var r = DongChonBoKL();
            if (DangBan || r == null) return;
            bool phucHoi = _hienDaBo.IsChecked == true;
            var dong = !phucHoi && _bangDangXem == 1
                ? _visible.FindAll(x => x.DatDuoc && Khoa(x).Equals(Khoa(r)))
                : new List<DongOngMang> { r };
            HuyDinhVi();
            foreach (var item in dong)
            {
                var khoa = KhoaBoKL(item);
                if (phucHoi) _dongBoKL.Remove(khoa);
                else _dongBoKL.Add(khoa);
            }
            CapNhatMaDoiChieu();
            Loc();
            _bao.Text = (phucHoi ? "Đã khôi phục" : "Đã bỏ khỏi KL và Excel") + $" {dong.Count} dòng · " + r.DienGiai;
        }

        void MoNhapQuyCach()
        {
            if(_ban||!(_canKiem.SelectedItem is DongOngMang r)||!r.ChotDuoc)return;
            if(_khoaChot==null){_bao.Text="Lưu mô hình Revit trước khi chốt quy cách.";return;}
            if(_nhapQuyCach!=null){_nhapQuyCach.Activate();return;}
            var hop=new CuaSoNhapQuyCach(_m,r,data=>LuuQuyCach(r,data)){Owner=_host};
            _nhapQuyCach=hop;
            hop.Closed+=(s,e)=>_nhapQuyCach=null;
            hop.Show();
        }

        void LuuQuyCach(DongOngMang r,QuyCachDaChot data)
        {
            if(_ban||!_rows.Contains(r))throw new InvalidOperationException("Bảng KL đã đổi. Chọn lại phụ kiện cần chốt.");
            QuyCachDaChot.Luu(_khoaChot,r,data);
            if(data==null)QuyCachDaChot.PhucHoi(r);
            else data.ApDung(r);
            CapNhatMaDoiChieu();
            Loc();
            _bao.Text=(data==null?"Đã bỏ chốt quy cách · ID ":"Đã lưu quy cách · ID ")+r.Id;
        }

        void BoChot()
        {
            if(_ban||!(_canKiem.SelectedItem is DongOngMang r)||r.DaChot==null)return;
            try{LuuQuyCach(r,null);}
            catch(Exception ex){_bao.Text=ex.Message;}
        }
    }

    internal sealed class CuaSoNhapQuyCach : Window
    {
        readonly TextBox _dienGiai, _chieuDay, _vatLieu, _hoanThien;
        readonly TextBlock _loi;
        readonly Button _luu;
        readonly DongOngMang _row;
        readonly Action<QuyCachDaChot> _save;

        public CuaSoNhapQuyCach(BangMau m,DongOngMang row,Action<QuyCachDaChot> save)
        {
            _row=row;_save=save;
            Title="Chốt quy cách đặt hàng";
            Width=510;SizeToContent=SizeToContent.Height;
            ResizeMode=ResizeMode.NoResize;
            ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            GiaoDien.ApDung(this,m);
            var g=new StackPanel{Margin=new Thickness(19),Background=m.NenThan};
            Background=m.NenThan;Content=g;
            g.Children.Add(GiaoDien.Chu("ID "+row.Id+" · "+row.Tuyen,13,m.ChuPhu,xuongDong:false));
            g.Children.Add(GiaoDien.Chu(row.KiemTra,12.5,m.ChuPhu));
            var da=row.DaChot;
            TextBox O(string nhan,string val)
            {
                var text=GiaoDien.Chu(nhan,13,m.Chu,xuongDong:false);
                text.Margin=new Thickness(0,9,0,3);g.Children.Add(text);
                var box=new TextBox{Text=val??"",MinHeight=30,VerticalContentAlignment=VerticalAlignment.Center};
                g.Children.Add(box);
                return box;
            }
            _dienGiai=O("Mô tả đặt hàng",da?.DienGiai??row.DienGiaiNen??row.DienGiaiGoc);
            if(row.LaPhuKienMang)
            {
                _chieuDay=O("Chiều dày tôn (mm)",da?.ChieuDay?.ToString(CultureInfo.CurrentCulture));
                _vatLieu=O("Vật liệu",da?.VatLieu);
                _hoanThien=O("Hoàn thiện bề mặt",da?.HoanThien);
            }
            _loi=GiaoDien.Chu("",12,m.ChuPhu);
            _loi.Margin=new Thickness(0,7,0,3);g.Children.Add(_loi);
            var nut=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var huy=GiaoDien.Nut(this,"Hủy",null,"NutPhu");
            huy.Click+=(s,e)=>Close();huy.Margin=new Thickness(0,0,7,0);nut.Children.Add(huy);
            _luu=GiaoDien.Nut(this,"Lưu quy cách",null,"NutRuc");
            _luu.IsDefault=true;
            _luu.Click+=(s,e)=>Luu();
            nut.Children.Add(_luu);g.Children.Add(nut);
        }

        void Luu()
        {
            var x=new QuyCachDaChot{DienGiai=_dienGiai.Text.Trim(),VatLieu=_vatLieu?.Text.Trim(),HoanThien=_hoanThien?.Text.Trim()};
            if(_chieuDay!=null && decimal.TryParse(_chieuDay.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out var mm))x.ChieuDay=mm;
            if(!x.HopLe(_row,out var loi)){_loi.Text=loi;return;}
            try{_save(x);Close();}
            catch(Exception ex){_loi.Text=ex.Message;}
        }
    }
}
