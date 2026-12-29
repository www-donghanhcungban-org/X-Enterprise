using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using UiWindow = System.Windows.Window;

namespace XMEP.Revit.Lenh
{
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class DungNhanhSad : IExternalCommand
    {
        internal const string Ten = "Dựng nhánh SAD theo cụm";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application;
            var ui = app.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument) return Result.Cancelled;
            var doc = ui.Document;
            try
            {
                var thietBi = doc.GetElement(ui.Selection.PickObject(ObjectType.Element,
                    new LocChon(TuyenSadRevit.LaThietBi), "Chọn thiết bị AHU.").ElementId);
                var cap = ChonCong(app, thietBi, TuyenSadRevit.LaCongCapThietBi, "Chọn đầu cấp AHU");
                if (cap == null) return Result.Cancelled;
                var ids = ui.Selection.PickObjects(ObjectType.Element,
                    new LocChon(e => TuyenSadRevit.LaOngChinh(e as Duct)), "Chọn ống chính SAD thẳng, ngang, chữ nhật.")
                    .Select(r => r.ElementId).Distinct().ToArray();
                if (ids.Length == 0) return Result.Cancelled;
                var duyet = new HashSet<ElementId>();
                var rows = new List<Dong>();
                foreach (var id in ids)
                {
                    var dau = doc.GetElement(id);
                    var vet = TuyenSadRevit.Truy(TuyenSadRevit.Cong(dau), cap, new HashSet<ElementId> { id });
                    if (vet.HopLe) duyet.Add(id);
                    rows.Add(new Dong { Id = id, Nhom = "Ống chính", TenPhanTu = dau.Name, KetQua = vet.HopLe ? "Đúng đầu cấp" : "Chưa xác nhận",
                        GhiChu = vet.SoCongCapKhac > 0 ? $"Có thêm {vet.SoCongCapKhac} đầu cấp nối vật lý." :
                            vet.HopLe ? $"Đầu cấp AHU #{cap.Id} · qua {vet.SoPhanTu} phần tử." : "Không lần được kết nối vật lý đến đầu cấp đã chọn." });
                }
                if (duyet.Count == 0)
                {
                    HienBang(app, ui, rows);
                    return Result.Succeeded;
                }
                var mieng = ui.Selection.PickElementsByRectangle(new LocChon(TuyenSadRevit.LaMieng),
                    "Quét vùng có miệng cấp cần kiểm tra.").GroupBy(x => x.Id).Select(g => g.First());
                foreach (var m in mieng)
                {
                    var c = ChonCong(app, m, TuyenSadRevit.LaCongMieng, "Chọn cổng miệng gió " + m.Id);
                    var row = new Dong { Id = m.Id, Nhom = "Miệng gió", TenPhanTu = m.Name };
                    if (c == null)
                    {
                        row.KetQua = "Không hợp lệ";
                        row.GhiChu = "Chưa có cổng cấp phù hợp được xác nhận.";
                    }
                    else if (!TuyenSadRevit.NoiVatLy(c))
                    {
                        row.KetQua = "Hở";
                        row.GhiChu = $"Cổng #{c.Id} còn hở. Có thể lập phương án sau khi xác nhận bộ phụ kiện.";
                    }
                    else
                    {
                        var vet = TuyenSadRevit.Truy(new[] { c }, cap, duyet);
                        row.KetQua = vet.HopLe ? "Đã nối đúng" : "Đã nối · cần xác nhận AHU";
                        row.GhiChu = vet.HopLe ? $"Cổng #{c.Id} qua ống chính đã duyệt về đầu cấp #{cap.Id}." :
                            vet.SoCongCapKhac > 0 ? "Có đường vật lý đến đầu cấp khác." : "Chưa chứng minh đi qua ống chính được duyệt về đúng cổng AHU.";
                    }
                    rows.Add(row);
                }
                HienBang(app, ui, rows);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        }

        sealed class LocChon : ISelectionFilter
        {
            readonly Func<Element, bool> _loc;
            public LocChon(Func<Element, bool> loc) { _loc = loc; }
            public bool AllowElement(Element e) => _loc(e);
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        static Connector ChonCong(UIApplication app, Element e, Func<Connector, bool> dung, string title)
        {
            var ports = TuyenSadRevit.Cong(e).Where(dung).OrderBy(c => c.Id).ToArray();
            if (ports.Length < 2) return ports.FirstOrDefault();
            var window = CuaSo(app, title, 680, 310);
            var root = new DockPanel { Margin = new Thickness(14) };
            var list = new ListBox();
            foreach (var c in ports)
            {
                var p = c.Origin * 304.8;
                var v = c.CoordinateSystem.BasisZ;
                string size = c.Shape == ConnectorProfileType.Rectangular ? $"{c.Width * 304.8:0.#} × {c.Height * 304.8:0.#}" :
                    c.Shape == ConnectorProfileType.Round ? $"Ø{c.Radius * 609.6:0.#}" : c.Shape.ToString();
                list.Items.Add($"#{c.Id} · {size} mm · XYZ {p.X:0.#}, {p.Y:0.#}, {p.Z:0.#} · hướng {v.X:0.##}, {v.Y:0.##}, {v.Z:0.##}" +
                    (TuyenSadRevit.NoiVatLy(c) ? " · Đã nối" : " · Hở"));
            }
            var ok = new Button { Content = "Xác nhận cổng", IsEnabled = false, Height = 33, Margin = new Thickness(0, 8, 0, 0) };
            list.SelectionChanged += (_, __) => ok.IsEnabled = list.SelectedIndex >= 0;
            ok.Click += (_, __) => window.DialogResult = true;
            DockPanel.SetDock(ok, Dock.Bottom);
            root.Children.Add(ok);
            root.Children.Add(list);
            window.Content = root;
            return window.ShowDialog() == true ? ports[list.SelectedIndex] : null;
        }

        sealed class Dong
        {
            public ElementId Id { get; set; }
            public string Ma => Id.ToString();
            public string Nhom { get; set; }
            public string TenPhanTu { get; set; }
            public string KetQua { get; set; }
            public string GhiChu { get; set; }
        }

        static UiWindow CuaSo(UIApplication app, string title, int width, int height)
        {
            var w = new UiWindow { Title = title, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false, MinWidth = 520, MinHeight = 210 };
            new WindowInteropHelper(w) { Owner = app.MainWindowHandle };
            return w;
        }

        static void HienBang(UIApplication app, UIDocument ui, List<Dong> rows)
        {
            var w = CuaSo(app, Ten + " · Kiểm tra kết nối", 1010, 540);
            var root = new DockPanel { Margin = new Thickness(14) };
            var status = new TextBlock
            {
                Text = $"{rows.Count(r => r.Nhom == "Ống chính" && r.KetQua == "Đúng đầu cấp")} ống chính đúng đầu cấp · " +
                       $"{rows.Count(r => r.KetQua == "Hở")} miệng còn hở",
                Margin = new Thickness(0, 0, 0, 9)
            };
            DockPanel.SetDock(status, Dock.Top);
            root.Children.Add(status);
            var grid = new DataGrid { ItemsSource = rows, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false };
            foreach (var c in new[] { ("ID Revit", "Ma"), ("Nhóm", "Nhom"), ("Phần tử", "TenPhanTu"), ("Kết quả", "KetQua"), ("Ghi chú", "GhiChu") })
                grid.Columns.Add(new DataGridTextColumn { Header = c.Item1, Binding = new System.Windows.Data.Binding(c.Item2) });
            grid.SelectionChanged += (_, __) =>
            {
                if (grid.SelectedItem is Dong row) ui.Selection.SetElementIds(new[] { row.Id });
            };
            root.Children.Add(grid);
            w.Content = root;
            w.ShowDialog();
        }
    }
}
