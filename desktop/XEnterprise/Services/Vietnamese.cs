using System.Globalization;
using System.Text;

namespace XEnterprise.Services;

internal static class Vietnamese
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Bỏ dấu và hoa thường để tìm “bao on” ra “Bảo ôn”.</summary>
    public static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (char c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                result.Append(c == 'đ' ? 'd' : c);
        return result.ToString();
    }

    public static string DayGroup(DateTimeOffset moment, DateTimeOffset now)
    {
        int days = (now.LocalDateTime.Date - moment.LocalDateTime.Date).Days;
        return days <= 0 ? "Hôm nay" : days == 1 ? "Hôm qua" : days < 7 ? "7 ngày qua" : days < 30 ? "30 ngày qua" : "Cũ hơn";
    }
}
