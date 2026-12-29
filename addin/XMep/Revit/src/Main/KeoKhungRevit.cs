using System;
using System.Runtime.InteropServices;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Lenh
{
    // Theo dõi khung trên luồng giao diện Revit. Khi cửa sổ KL che một phần view,
    // trong lúc chọn mới để lượt bấm trên phần đó đến bộ chọn gốc.
    internal sealed class KeoKhungRevit : IDisposable
    {
        const int WH_GETMESSAGE = 3;
        const int WM_LBUTTONDOWN = 0x0201;
        const int WM_LBUTTONUP = 0x0202;
        const int WM_NCHITTEST = 0x0084;
        static readonly UIntPtr IdBangKL = new UIntPtr(1);

        [StructLayout(LayoutKind.Sequential)]
        struct Diem
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ThongDiep
        {
            public IntPtr Hwnd;
            public uint Ma;
            public IntPtr WParam, LParam;
            public uint ThoiGian;
            public Diem ViTri;
        }

        [DllImport("user32.dll")]
        static extern bool ClientToScreen(IntPtr hwnd, ref Diem diem);

        [StructLayout(LayoutKind.Sequential)]
        struct BienCuaSo { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd, out BienCuaSo rect);

        delegate IntPtr Hook(int code, IntPtr wParam, IntPtr lParam);
        delegate IntPtr HookCuaSo(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

        [DllImport("comctl32.dll")]
        static extern bool SetWindowSubclass(IntPtr hwnd, HookCuaSo hook, UIntPtr id, UIntPtr data);

        [DllImport("comctl32.dll")]
        static extern bool RemoveWindowSubclass(IntPtr hwnd, HookCuaSo hook, UIntPtr id);

        [DllImport("comctl32.dll")]
        static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        readonly Hook _ham;
        readonly HookCuaSo _hamBang;
        readonly Rectangle _view;
        readonly IntPtr _bang;
        readonly bool _daGanBang;
        IntPtr _hook;
        int _x1, _y1, _x2, _y2;
        bool _dangKeo, _xong;
        internal bool BamBang { get; private set; }

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int id, Hook callback, IntPtr module, uint thread);

        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

        internal KeoKhungRevit(Rectangle view, IntPtr bang)
        {
            _view = view;
            _bang = bang;
            _hamBang = NhanBang;
            _ham = Nhan;
            _hook = SetWindowsHookEx(WH_GETMESSAGE, _ham, IntPtr.Zero, GetCurrentThreadId());
            if (_hook == IntPtr.Zero)
                throw new InvalidOperationException("Không mở được bộ đọc khung chọn của Revit.");
            if (_bang != IntPtr.Zero)
                _daGanBang = SetWindowSubclass(_bang, _hamBang, IdBangKL, UIntPtr.Zero);
        }

        bool TrongView(int x, int y)
            => x >= _view.Left && x < _view.Right && y >= _view.Top && y < _view.Bottom;

        bool TrongBang(int x, int y)
            => _bang != IntPtr.Zero && GetWindowRect(_bang, out var r) &&
                x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;

        static Diem DocDiem(IntPtr value)
        {
            long toaDo = value.ToInt64();
            return new Diem { X = unchecked((short)toaDo), Y = unchecked((short)(toaDo >> 16)) };
        }

        IntPtr NhanBang(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
        {
            if (msg == WM_NCHITTEST)
            {
                var diem = DocDiem(lParam);
                if (TrongView(diem.X, diem.Y)) return new IntPtr(-1); // HTTRANSPARENT
            }
            return DefSubclassProc(hwnd, msg, wParam, lParam);
        }

        IntPtr Nhan(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == 0 && wParam == new IntPtr(1))
            {
                var msg = Marshal.PtrToStructure<ThongDiep>(lParam);
                if (msg.Ma == WM_LBUTTONDOWN || msg.Ma == WM_LBUTTONUP)
                {
                    var diem = DocDiem(msg.LParam);
                    if (ClientToScreen(msg.Hwnd, ref diem))
                    {
                        GhiDiem(msg.Ma == WM_LBUTTONDOWN, diem.X, diem.Y);
                    }
                }
            }
            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        void GhiDiem(bool batDau, int x, int y)
        {
            if (batDau)
            {
                BamBang = TrongBang(x, y);
                _x1 = x;
                _y1 = y;
                _dangKeo = !BamBang && TrongView(x, y);
                _xong = false;
            }
            else if (_dangKeo)
            {
                _x2 = x;
                _y2 = y;
                _xong = true;
                _dangKeo = false;
            }
        }

        internal bool LayKhung(out (int X1, int Y1, int X2, int Y2) toaDo)
        {
            toaDo = (_x1, _y1, _x2, _y2);
            return _xong && Math.Abs(_x1 - _x2) >= 3 && Math.Abs(_y1 - _y2) >= 3;
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            if (_daGanBang) RemoveWindowSubclass(_bang, _hamBang, IdBangKL);
            GC.KeepAlive(_hamBang);
            GC.KeepAlive(_ham);
        }
    }
}
