using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Cài đặt chung, lưu ở %APPDATA%\X-Enterprise\MEP\settings.txt (dạng khoa=giatri, số dùng dấu chấm).
    /// Quy ước: bản vẽ vẽ theo tỷ lệ 1:1 thật; ký hiệu và chữ vẽ theo mm trên giấy rồi nhân tỷ lệ.
    /// </summary>
    public static class Settings
    {
        static readonly object Sync = new object();
        static Dictionary<string, string> _map;
        static DateTime _docLai = DateTime.MaxValue;
        /// <summary>Giá trị đặt trong phiên nhưng chưa ghi được ra tệp.</summary>
        static readonly Dictionary<string, string> _chuaGhi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static string FilePath => Path.Combine(Env.DataDir, "settings.txt");

        /// <summary>Giá trị đã nhớ. Lần đọc đầu bị lỗi thì tạm dùng mặc định và đọc lại sau vài giây.</summary>
        static Dictionary<string, string> Map
        {
            get
            {
                lock (Sync)
                {
                    if (_map != null && DateTime.UtcNow < _docLai) return _map;
                    try
                    {
                        _map = ThemChuaGhi(KhoCaiDat.Doc(FilePath));
                        _docLai = DateTime.MaxValue;
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Settings.Load", ex);
                        if (_map == null) _map = ThemChuaGhi(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                        _docLai = DateTime.UtcNow.AddSeconds(5);
                    }
                    return _map;
                }
            }
        }

        static Dictionary<string, string> ThemChuaGhi(Dictionary<string, string> map)
        {
            foreach (var kv in _chuaGhi) map[kv.Key] = kv.Value;
            return map;
        }

        public static string Get(string key, string def)
        {
            string v;
            return Map.TryGetValue(key, out v) ? v : def;
        }

        public static double GetDouble(string key, double def)
        {
            string v; double d;
            return Map.TryGetValue(key, out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : def;
        }

        public static int GetInt(string key, int def)
        {
            string v; int d;
            return Map.TryGetValue(key, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out d) ? d : def;
        }

        public static bool GetBool(string key, bool def)
        {
            string v;
            if (!Map.TryGetValue(key, out v)) return def;
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public static void Set(string key, object value)
        {
            string s = value is bool b ? (b ? "1" : "0") : Convert.ToString(value, CultureInfo.InvariantCulture);
            lock (Sync)
            {
                // KhoCaiDat đọc lại tệp trong khoá liên tiến trình rồi mới ghi: các phiên AutoCAD không xoá giá trị của nhau.
                // Đọc hoặc ghi lỗi thì tệp giữ nguyên, giá trị mới chỉ dùng trong phiên này.
                try
                {
                    var moi = KhoCaiDat.Sua(FilePath, key, s);
                    _chuaGhi.Remove(key);
                    _map = ThemChuaGhi(moi);
                    _docLai = DateTime.MaxValue;
                }
                catch (Exception ex)
                {
                    Log.Error("Settings.Save", ex);
                    _chuaGhi[key] = s ?? "";
                    Map[key] = s ?? "";
                }
            }
        }

        // ------------------------------------------------------------------ cài đặt chung

        /// <summary>Mẫu số tỷ lệ bản vẽ (100 = 1/100). Ký hiệu, chữ được nhân hệ số này.</summary>
        public static double Scale
        {
            get { var s = GetDouble("TyLe", 100); return s > 0 ? s : 100; }
            set { Set("TyLe", value); }
        }

        /// <summary>Chiều cao chữ trên giấy (mm).</summary>
        public static double TextPaperHeight
        {
            get { var h = GetDouble("CaoChu", 2.5); return h > 0 ? h : 2.5; }
            set { Set("CaoChu", value); }
        }

        /// <summary>Đơn vị bản vẽ: "mm" (mặc định), "cm" hoặc "m".</summary>
        public static string Unit
        {
            get { var u = Get("DonVi", "mm"); return u == "m" || u == "cm" ? u : "mm"; }
            set { Set("DonVi", value); }
        }

        /// <summary>1 đơn vị bản vẽ = ? mét.</summary>
        public static double UnitToMeter => Unit == "m" ? 1.0 : Unit == "cm" ? 0.01 : 0.001;

        /// <summary>1 mm thật = ? đơn vị bản vẽ.</summary>
        public static double MmToUnit => 0.001 / UnitToMeter;

        /// <summary>Đổi kích thước thật (mm) sang đơn vị bản vẽ. VD ống gió rộng 500 mm.</summary>
        public static double Mm(double mm) => mm * MmToUnit;

        /// <summary>Đổi chiều dài bản vẽ sang mét (để tính khối lượng).</summary>
        public static double ToMeter(double drawingLength) => drawingLength * UnitToMeter;

        /// <summary>Hệ số chèn block ký hiệu (ký hiệu vẽ theo mm giấy).</summary>
        public static double SymbolScale => Scale * MmToUnit;

        /// <summary>Chiều cao chữ trong bản vẽ (đơn vị bản vẽ).</summary>
        public static double TextHeight => TextPaperHeight * Scale * MmToUnit;

        /// <summary>Đổi số đo trên giấy (mm) sang đơn vị bản vẽ theo tỷ lệ hiện tại.</summary>
        public static double Paper(double paperMm) => paperMm * Scale * MmToUnit;
    }
}
