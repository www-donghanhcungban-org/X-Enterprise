using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using XMEP.Revit.Khung;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;

namespace XMEP.Revit.Lenh
{
    public sealed class TuyChonNoiCadPccc
    {
        public int NoiNhanh { get; set; }
        public int NoiDauPhun { get; set; }
        public string FamilyDauPhun { get; set; }
        public string ChenhCao { get; set; }
    }

    internal sealed class BangDungTuyenCad : DockPanel
    {
        const string KhoaNoiPccc = "dung_cad_pccc_noi";
        sealed class Muc
        {
            public Element Element;
            public string Nhan;
            public string[] Layers;
            public override string ToString() => Nhan;
        }

        readonly UIDocument _ui;
        readonly DungTuyenCad.Nhom _nhom;
        readonly Action<int> _xong;
        readonly ComboBox _link, _layer, _tang, _kieu, _he;
        readonly ComboBox _noiNhanh, _noiDauPhun, _loaiDauPhun;
        readonly ComboBox _loaiVan, _loaiThietBi;
        readonly TextBox _tim, _lechDauPhun;
        readonly ListBox _bang;
        readonly Button _dung;
        readonly TextBlock _bao;
        CadCanTuyen _cad;
        DungTuyenCad.PhanTich _plan;
        double _cao;
        double _lech;

        internal BangDungTuyenCad(Window window, UIDocument ui, BangMau mau, DungTuyenCad.Nhom nhom, Action<int> xong)
        {
            _ui = ui;
            _nhom = nhom;
            _xong = xong;
            bool mang = nhom == DungTuyenCad.Nhom.Mang;
            var doc = ui.Document;
            var view = ui.ActiveView;
            var form = new UniformGrid { Columns = 2 };
            DockPanel.SetDock(form,Dock.Top);
            Children.Add(form);
            void Cot(string text, System.Windows.Controls.Control item)
            {
                var col = new StackPanel { Margin = new Thickness(0,0,10,8) };
                col.Children.Add(GiaoDien.Chu(text,12,mau.ChuPhu));
                item.Margin = new Thickness(0,4,0,0);
                item.MinHeight = 28;
                col.Children.Add(item);
                form.Children.Add(col);
            }
            ComboBox Chon(string title, IEnumerable<Element> elements, ElementId selected = null)
            {
                var items = elements.Select(e => new Muc { Element = e, Nhan = e is ImportInstance ?
                    $"{doc.GetElement(e.GetTypeId())?.Name ?? e.Name} · ID {Compat.Id(e.Id)}" : e.Name })
                    .OrderBy(m => m.Nhan).ToArray();
                var box = new ComboBox { ItemsSource = items,
                    SelectedItem = items.FirstOrDefault(m => m.Element.Id == selected) ?? (items.Length == 1 ? items[0] : null) };
                Cot(title,box);
                return box;
            }
            _link = Chon("CAD link của hệ",new FilteredElementCollector(doc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>()
                .Where(x => x.IsLinked && (!x.ViewSpecific || x.OwnerViewId == view.Id)),ui.Selection.GetElementIds().FirstOrDefault());
            _layer = new ComboBox();
            Cot("Layer chứa đường tim",_layer);
            _tang = Chon("Tầng dựng",new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>(),view.GenLevel?.Id);
            _tim = new TextBox { Style = (Style)window.FindResource("ONhap") };
            Cot("Cao độ tim chung so với tầng (mm)",_tim);
            _kieu = Chon(mang ? "Loại thang máng cáp Revit" : "Loại ống Revit",
                new FilteredElementCollector(doc).OfClass(mang ? typeof(CableTrayType) : typeof(PipeType)).ToElements());
            if (!mang)
                _he = Chon("Hệ ống Revit",new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType))
                    .Cast<PipingSystemType>().Where(t => DungTuyenCad.HePhuHop(nhom,t)));
            if (nhom == DungTuyenCad.Nhom.Pccc)
            {
                var truoc = CaiDat.Doc<TuyChonNoiCadPccc>(KhoaNoiPccc,doc,out _,out _);
                _noiNhanh = new ComboBox { ItemsSource = new[] { "Tê tại nút nhánh", "Khởi thủy trên ống chính liên tục" },
                    SelectedIndex = truoc.NoiNhanh >= 0 && truoc.NoiNhanh <= 1 ? truoc.NoiNhanh : 0 };
                Cot("Kiểu nối nhánh vào ống chính",_noiNhanh);
                _noiDauPhun = new ComboBox { ItemsSource = new[] { "Chỉ dựng ống", "Nối trực tiếp ở đầu nhánh", "Nối qua ống đứng" },
                    SelectedIndex = truoc.NoiDauPhun >= 0 && truoc.NoiDauPhun <= 2 ? truoc.NoiDauPhun : 0 };
                Cot("Kiểu nối đầu phun",_noiDauPhun);
                _loaiDauPhun = Chon("Family đầu phun Revit",new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol))
                    .OfCategory(BuiltInCategory.OST_Sprinklers).ToElements());
                if (!string.IsNullOrWhiteSpace(truoc.FamilyDauPhun))
                    _loaiDauPhun.SelectedItem = _loaiDauPhun.Items.Cast<Muc>()
                        .FirstOrDefault(x => x.Element.UniqueId == truoc.FamilyDauPhun);
                _lechDauPhun = new TextBox { Style = (Style)window.FindResource("ONhap"), Text = truoc.ChenhCao ?? "" };
                Cot("Chênh tim ống đứng (mm, dương lên, âm xuống)",_lechDauPhun);
                void CapNhatDauPhun()
                {
                    _loaiDauPhun.IsEnabled = _noiDauPhun.SelectedIndex > 0;
                    _lechDauPhun.IsEnabled = _noiDauPhun.SelectedIndex == (int)DungTuyenCad.NoiDauPhun.OngDung;
                }
                CapNhatDauPhun();
                _noiDauPhun.SelectionChanged += (s,e) => CapNhatDauPhun();
                _lechDauPhun.TextChanged += (s,e) => Xoa();
            }
            IEnumerable<FamilySymbol> Kieu(params BuiltInCategory[] ds) =>
                new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Where(x =>
                    x.Category != null && ds.Any(c => (long)c == Compat.Id(x.Category.Id)) &&
                    x.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased);
            if (!mang)
            {
                _loaiVan = Chon("Family van · ký hiệu VAN trong CAD",Kieu(BuiltInCategory.OST_PipeAccessory));
                _loaiVan.SelectedItem = null;
            }
            _loaiThietBi = Chon("Family thiết bị · ký hiệu TB trong CAD",mang ?
                Kieu(BuiltInCategory.OST_ElectricalEquipment,BuiltInCategory.OST_CableTrayFitting) :
                Kieu(BuiltInCategory.OST_MechanicalEquipment,BuiltInCategory.OST_PlumbingFixtures));
            _loaiThietBi.SelectedItem = null;

            var info = GiaoDien.Chu(mang ?
                "Đọc rộng × cao trên layer hoặc chữ gần tim. Chọn CAD link dành cho thang máng cáp." :
                "Đọc DN, D hoặc Ø trên layer hoặc chữ gần tim. Chọn hệ Revit tương ứng với lớp được dựng.",12,mau.ChuPhu);
            DockPanel.SetDock(info,Dock.Top);
            Children.Add(info);
            var footer = new DockPanel { Margin = new Thickness(0,10,0,0) };
            DockPanel.SetDock(footer,Dock.Bottom);
            Children.Add(footer);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons,Dock.Right);
            footer.Children.Add(buttons);
            var phanTich = GiaoDien.Nut(window,"Phân tích CAD",null,"NutPhu");
            _dung = GiaoDien.Nut(window,"Dựng 3D",null,"NutRuc");
            _dung.Margin = new Thickness(6,0,0,0);
            buttons.Children.Add(phanTich);
            buttons.Children.Add(_dung);
            _bao = GiaoDien.Chu("",13,mau.ChuPhu);
            footer.Children.Add(_bao);
            _bang = new ListBox { Margin = new Thickness(0,8,0,0), Background = mau.OMoNhap,
                Foreground = mau.Chu, BorderBrush = mau.VienMem, Padding = new Thickness(6) };
            Children.Add(_bang);
            _link.SelectionChanged += (s,e) => DocLayer();
            foreach (var box in new[] { _layer,_tang,_kieu,_he,_noiNhanh,_noiDauPhun,_loaiDauPhun,_loaiVan,_loaiThietBi }.Where(x => x != null))
                box.SelectionChanged += (s,e) => Xoa();
            _tim.TextChanged += (s,e) => Xoa();
            phanTich.Click += (s,e) => PhanTich();
            _dung.Click += (s,e) => Dung();
            DocLayer();
        }

        void LuuNoiPccc()
        {
            if (_noiNhanh == null) return;
            try
            {
                CaiDat.Luu(KhoaNoiPccc,new TuyChonNoiCadPccc
                {
                    NoiNhanh = _noiNhanh.SelectedIndex,
                    NoiDauPhun = _noiDauPhun.SelectedIndex,
                    FamilyDauPhun = Chon<FamilySymbol>(_loaiDauPhun)?.UniqueId,
                    ChenhCao = _lechDauPhun.Text
                },_ui.Document,true);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                NhatKy.Loi("Lưu kiểu nối dựng CAD PCCC",ex);
                _bao.Text += " · Chưa lưu được lựa chọn PCCC.";
            }
        }

        static T Chon<T>(ComboBox box) where T : Element => (box?.SelectedItem as Muc)?.Element as T;

        void Xoa()
        {
            _plan = null;
            _dung.IsEnabled = false;
            _bang.ItemsSource = null;
            _bao.Text = "Chọn link, layer, loại Revit và nhập cao độ tim.";
        }

        void DocLayer()
        {
            Xoa();
            _cad = null;
            _layer.ItemsSource = null;
            var link = Chon<ImportInstance>(_link);
            if (link == null) return;
            try
            {
                _cad = CadCanTuyen.Doc(link);
                var items = _cad.NetThang.GroupBy(n => n.Layer,StringComparer.OrdinalIgnoreCase)
                    .OrderBy(g => g.Key).Select(g => new Muc { Nhan = $"{g.Key} · {g.Count()} nét",
                        Layers = new[] { g.Key } }).ToList();
                var tim = items.Where(m => DungTuyenCad.LayerTim(m.Layers[0])).SelectMany(m => m.Layers).ToArray();
                if (tim.Length > 0) items.Insert(0,new Muc { Nhan = $"Các layer ghi rõ đường tim ({tim.Length})", Layers = tim });
                _layer.ItemsSource = items;
                if (tim.Length > 0) _layer.SelectedIndex = 0;
            }
            catch (Exception ex) { _bao.Text = ex.GetBaseException().Message; }
        }

        void PhanTich()
        {
            var layers = (_layer.SelectedItem as Muc)?.Layers;
            Xoa();
            var link = Chon<ImportInstance>(_link);
            if (link == null || _cad == null || layers == null || Chon<Level>(_tang) == null ||
                Chon<Element>(_kieu) == null || (_he != null && Chon<PipingSystemType>(_he) == null)) return;
            if (!double.TryParse(_tim.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out _cao) ||
                double.IsNaN(_cao) || double.IsInfinity(_cao))
            {
                _bao.Text = "Nhập cao độ tim chung so với tầng, đơn vị mm.";
                return;
            }
            if (_noiDauPhun?.SelectedIndex > 0 && Chon<FamilySymbol>(_loaiDauPhun) == null)
            {
                _bao.Text = "Chọn family đầu phun tương ứng với kiểu nối.";
                return;
            }
            if (_noiDauPhun?.SelectedIndex == (int)DungTuyenCad.NoiDauPhun.OngDung &&
                (!double.TryParse(_lechDauPhun.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out _lech) ||
                    double.IsNaN(_lech) || double.IsInfinity(_lech) ||
                    Math.Abs(_lech)/304.8 <= _ui.Document.Application.ShortCurveTolerance))
            {
                _bao.Text = "Nhập chênh cao đủ dài để dựng ống đứng, đơn vị mm.";
                return;
            }
            try
            {
                // Đọc lại hình và chữ từ CAD link hiện tại cho mỗi lượt.
                _cad = CadCanTuyen.Doc(link);
                var chu = ChuCadRevit.Doc(link,_ui.ActiveView);
                _plan = DungTuyenCad.Lap(_cad,chu,layers,_nhom,_ui.Document.Application.ShortCurveTolerance);
                if (_noiDauPhun?.SelectedIndex > 0 && _plan.DauPhun.Count == 0)
                    _plan.CanKiem.Add("Chưa thấy ký hiệu đầu phun có thể đọc từ chữ CAD.");
                _bang.ItemsSource = _plan.Doan.Select(d => $"{d.Layer} · nét {d.Id} · {d.Co} mm · tim {_cao:+0.##;-0.##;0} mm")
                    .Concat(_plan.CanKiem.Select(s => "Cần kiểm · "+s)).ToArray();
                _bao.Text = $"{_plan.Doan.Count} đoạn sẵn sàng · {_plan.CanKiem.Count} cần kiểm";
                if (_noiDauPhun?.SelectedIndex > 0)
                    _bao.Text += $" · {_plan.DauPhun.Count} ký hiệu đầu phun đọc từ chữ CAD";
                if (_plan.Van.Count + _plan.ThietBi.Count > 0)
                    _bao.Text += $" · {_plan.Van.Count} ký hiệu van · {_plan.ThietBi.Count} ký hiệu thiết bị";
                _dung.IsEnabled = _plan.Doan.Count > 0;
            }
            catch (Exception ex) { _bao.Text = ex.GetBaseException().Message; }
        }

        void Dung()
        {
            if (_plan == null || _plan.Doan.Count == 0) return;
            _dung.IsEnabled = false;
            try
            {
                var kq = DungTuyenCad.Dung(_ui.Document,Chon<Level>(_tang),_nhom,Chon<Element>(_kieu).Id,
                    Chon<PipingSystemType>(_he)?.Id,_plan,_cao,
                    (DungTuyenCad.NoiNhanhPccc)(_noiNhanh?.SelectedIndex ?? 0),
                    (DungTuyenCad.NoiDauPhun)(_noiDauPhun?.SelectedIndex ?? 0),
                    Chon<FamilySymbol>(_loaiDauPhun),_lech,Chon<FamilySymbol>(_loaiVan),Chon<FamilySymbol>(_loaiThietBi));
                _xong(kq.Ong.Count);
                _bao.Text = $"Đã dựng {kq.Ong.Count} đoạn · {kq.PhuKien} phụ kiện · {kq.Trung} đoạn đã có";
                if (_noiDauPhun?.SelectedIndex > 0) _bao.Text += $" · {kq.DauPhun} đầu phun";
                if (kq.ThietBi.Count > 0) _bao.Text += $" · {kq.ThietBi.Count} van/thiết bị";
                _bang.ItemsSource = kq.Ong.Select(x => $"Đã dựng · ID {Compat.Id(x.Id)}")
                    .Concat(kq.ThietBi.Select(x => $"Đã đặt van/thiết bị · ID {Compat.Id(x.Id)}"))
                    .Concat(_plan.CanKiem.Concat(kq.CanKiem).Select(s => "Cần kiểm · "+s)).ToArray();
                LuuNoiPccc();
            }
            catch (Exception ex) { _bao.Text = ex.GetBaseException().Message; }
        }
    }
}
