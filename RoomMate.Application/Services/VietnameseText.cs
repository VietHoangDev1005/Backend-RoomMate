using System.Globalization;
using System.Text;

namespace RoomMate.Application.Services;

public static class VietnameseText
{
    private static readonly HashSet<char> ToneMarks = ['̀', '́', '̃', '̉', '̣'];

    /// <summary>
    /// Chuẩn hóa NFC, gộp khoảng trắng và đặt dấu thanh kiểu mới như văn bản hành chính: "Hoà" -> "Hòa", "Thuỷ" -> "Thủy", "Khoẻ" -> "Khỏe".
    /// Chỉ đổi âm tiết kết thúc bằng oa, oe, uy (không có phụ âm cuối, không phải "qu"), là chỗ hai kiểu bỏ dấu khác nhau.
    /// </summary>
    public static string Normalize(string? value) =>
        string.Join(' ', (value ?? "").Normalize(NormalizationForm.FormC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(ModernizeWord));

    private static string ModernizeWord(string word)
    {
        if (word.Length < 2) return word;
        var last = Decompose(word[^1]);
        var prev = Decompose(word[^2]);
        if (last.Tone is null || prev.Tone is not null) return word;

        var pair = $"{char.ToLowerInvariant(prev.Base)}{char.ToLowerInvariant(last.Base)}";
        if (pair is not ("oa" or "oe" or "uy")) return word;
        if (pair == "uy" && word.Length >= 3 && char.ToLowerInvariant(word[^3]) == 'q') return word;

        return word[..^2] + Compose(prev.Base, last.Tone) + last.Base;
    }

    private static (char Base, char? Tone) Decompose(char c)
    {
        var parts = c.ToString().Normalize(NormalizationForm.FormD);
        var tone = parts.FirstOrDefault(ToneMarks.Contains);
        var rest = new string(parts.Where(ch => !ToneMarks.Contains(ch)).ToArray()).Normalize(NormalizationForm.FormC);
        // Chỉ xử lý nguyên âm không có dấu phụ khác (o, a, e, u, y trơn).
        return rest.Length == 1 && CharUnicodeInfo.GetUnicodeCategory(rest[0]) is UnicodeCategory.LowercaseLetter or UnicodeCategory.UppercaseLetter
            ? (rest[0], tone == default ? null : tone)
            : ('\0', null);
    }

    private static string Compose(char letter, char? tone) => (letter.ToString() + tone).Normalize(NormalizationForm.FormC);
}
