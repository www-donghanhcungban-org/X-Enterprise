using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XMEP.Revit.Khung
{
    /// <summary>Người dùng dừng lệnh (Esc / nút Dừng). Khung chạy lệnh bắt và hoàn tác toàn bộ.</summary>
    public sealed class HuyLenhException : Exception
    {
        public HuyLenhException(string lyDo) : base(lyDo) { }

        /// <param name="lucChon">true = huỷ ở bước chọn / cửa sổ chạy lệnh, CHƯA sửa gì (như Esc lúc quét chọn): không bật cửa sổ kết quả,
        /// giữ "Kết quả lần trước" của lần chạy trước.</param>
        public HuyLenhException(string lyDo, bool lucChon) : base(lyDo) { LucChon = lucChon; }

        public bool LucChon { get; }
    }

    /// <summary>
    /// Phát hiện phím Esc trong lúc lệnh chạy trên luồng Revit — KHÔNG bơm hàng đợi thông điệp (v1 bơm dispatcher +
    /// chặn chuột, dễ vỡ). Chỉ tính Esc khi cửa sổ đang nổi thuộc tiến trình Revit (tránh bắt Esc gõ ở phần mềm khác).
    /// </summary>
    internal static class PhimEsc
    {
        const int VkEscape = 0x1B;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        static readonly uint PidRevit = (uint)Process.GetCurrentProcess().Id;

        /// <summary>Gọi một lần lúc bắt đầu lệnh: xoá cờ "đã bấm" còn sót từ trước.</summary>
        public static void XoaCo() => GetAsyncKeyState(VkEscape);

        public static bool DangBam()
        {
            // LUÔN đọc phím trước (tiêu bit 0x0001 "đã bấm từ lần gọi trước" — bit này dùng chung toàn hệ thống):
            // nếu return sớm khi Revit không nổi, Esc gõ ở AutoCAD / Excel sẽ còn bit và bị tính khi quay lại Revit.
            var s = GetAsyncKeyState(VkEscape);
            var w = GetForegroundWindow();
            if (w == IntPtr.Zero) return false;
            GetWindowThreadProcessId(w, out var pid);
            return pid == PidRevit && (s & 0x8001) != 0;
        }
    }
}
