// File: QuizApp/Services/OptionKey.cs

using System.Collections.Generic;

namespace QuizApp.Services;

/// <summary>
/// Chuẩn hoá nhãn phương án về A–H.
/// Dùng CHUNG cho TextQuestionParser và AnswerKeyParser để hai file luôn khớp nhau.
/// </summary>
public static class OptionKey
{
    // Chữ Cyrillic trông giống hệt chữ Latin (hay lọt vào khi gõ/copy tài liệu tiếng Nga).
    // Dùng mã \u để không nhầm với chữ Latin.
    private static readonly Dictionary<char, char> Homoglyphs = new()
    {
        ['\u0410'] = 'A', // А
        ['\u0412'] = 'B', // В
        ['\u0421'] = 'C', // С
        ['\u0415'] = 'E', // Е
        ['\u041D'] = 'H', // Н
        ['\u0430'] = 'A', // а
        ['\u0432'] = 'B', // в
        ['\u0441'] = 'C', // с
        ['\u0435'] = 'E', // е
        ['\u043D'] = 'H', // н
    };

    public static bool TryNormalize(char c, out string key)
    {
        char upper = Homoglyphs.TryGetValue(c, out char latin)
            ? latin
            : char.ToUpperInvariant(c);

        if (upper is >= 'A' and <= 'H')
        {
            key = upper.ToString();
            return true;
        }

        key = string.Empty;
        return false;
    }
}
