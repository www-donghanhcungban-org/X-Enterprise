using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace XMEP.Revit.Lenh
{
    internal sealed class NutSangKL
    {
        internal const string DangDung = "Đang dùng";
        static readonly ConditionalWeakTable<Button, NutSangKL> CacNut =
            new ConditionalWeakTable<Button, NutSangKL>();
        readonly Button _nut;
        readonly DispatcherTimer _hen;
        bool _dangBat;

        NutSangKL(Button nut)
        {
            _nut = nut;
            _hen = new DispatcherTimer(DispatcherPriority.Background, nut.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            _hen.Tick += (s, e) =>
            {
                _hen.Stop();
                CapNhat();
            };
        }

        internal static void TheoDoiBam(Window cuaSo)
        {
            cuaSo.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                if (e.OriginalSource is Button nut)
                    CacNut.GetValue(nut, b => new NutSangKL(b)).Nhay();
            }), true);
        }

        internal static void Dat(Button nut, bool bat)
        {
            if (nut == null) return;
            if (!bat && !CacNut.TryGetValue(nut, out _)) return;
            var sang = CacNut.GetValue(nut, b => new NutSangKL(b));
            sang._dangBat = bat;
            sang._hen.Stop();
            sang.CapNhat();
        }

        void Nhay()
        {
            if (_dangBat) return;
            _hen.Stop();
            _hen.Start();
            CapNhat();
        }

        void CapNhat()
        {
            if (_dangBat || _hen.IsEnabled)
                AutomationProperties.SetItemStatus(_nut, DangDung);
            else
                _nut.ClearValue(AutomationProperties.ItemStatusProperty);
        }
    }
}
