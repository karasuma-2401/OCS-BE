using System.Globalization;
using System.Text;

namespace OCS.Api.Authorization;

public static class RoleCode
{
    private const int MaxLength = 50;

    /// <summary>Tạo mã vai trò từ tên hiển thị, ví dụ "Quản lý kho" thành "QuanLyKho".</summary>
    public static string FromName(string name)
    {
        var code = new StringBuilder();
        var startOfWord = true;
        foreach (var character in name.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (!char.IsAsciiLetterOrDigit(character))
            {
                startOfWord = true;
                continue;
            }

            code.Append(startOfWord ? char.ToUpperInvariant(character) : char.ToLowerInvariant(character));
            startOfWord = false;
            if (code.Length == MaxLength) break;
        }

        return code.ToString();
    }
}
