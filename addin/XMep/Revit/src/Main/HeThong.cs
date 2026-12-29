using System;
using System.Diagnostics;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>Mở lại bảng kết quả của lần chạy gần nhất.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class KetQuaLanTruoc : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if (Runner.LanTruoc == null)
            {
                TaskDialog.Show("X-MEP", "Chưa chạy lệnh X-MEP nào trong phiên Revit này.");
                return Result.Cancelled;
            }
            CuaSoKetQua.Hien(Runner.LanTruoc, Runner.DocLanTruoc, data.Application.MainWindowHandle);
            return Result.Succeeded;
        }
    }

    /// <summary>Mở thư mục nhật ký + cài đặt.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class MoNhatKy : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                Directory.CreateDirectory(NhatKy.ThuMuc);
                Process.Start(new ProcessStartInfo { FileName = NhatKy.ThuMuc, UseShellExecute = true });
                return Result.Succeeded;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                TaskDialog.Show("X-MEP", "Không mở được " + NhatKy.ThuMuc + ": " + ex.Message);
                return Result.Cancelled;
            }
        }
    }
}
