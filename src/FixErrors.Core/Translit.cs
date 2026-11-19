using System.Text;

namespace FixErrors.Core;

/// <summary>Keyboard layout fixer (UA ↔ EN). Runs locally; no AI call.</summary>
public static class Translit
{
    private const string UaLower = "йцукенгшщзхїфівапролджєячсмитьбю";
    private const string EnLower = "qwertyuiop[]asdfghjkl;'zxcvbnm,.";
    private const string UaUpper = "ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ";
    private const string EnUpper = "QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>";

    private static readonly Dictionary<char, char> UaToEn = BuildUaToEn();
    private static readonly Dictionary<char, char> EnToUa = BuildEnToUa();

    private static Dictionary<char, char> BuildUaToEn()
    {
        var map = new Dictionary<char, char>();
        for (var i = 0; i < UaLower.Length; i++) map[UaLower[i]] = EnLower[i];
        for (var i = 0; i < UaUpper.Length; i++) map[UaUpper[i]] = EnUpper[i];
        return map;
    }

    // Letters only: punctuation typed in the English layout stays as it is.
    private static Dictionary<char, char> BuildEnToUa()
    {
        var map = new Dictionary<char, char>();
        for (var i = 0; i < EnLower.Length; i++)
        {
            if (char.IsAsciiLetter(EnLower[i])) map[EnLower[i]] = UaLower[i];
            if (char.IsAsciiLetter(EnUpper[i])) map[EnUpper[i]] = UaUpper[i];
        }
        return map;
    }

    private static bool IsCyrillic(char ch) =>
        ch is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'і' or 'І' or 'ї' or 'Ї' or 'є' or 'Є';

    public static string Convert(string text)
    {
        int cyrillic = 0, latin = 0;
        foreach (var ch in text)
        {
            if (IsCyrillic(ch)) cyrillic++;
            else if (char.IsAsciiLetter(ch)) latin++;
        }
        if (cyrillic == 0 && latin == 0) return text;
        var map = cyrillic >= latin ? UaToEn : EnToUa;
        var result = new StringBuilder(text.Length);
        foreach (var ch in text) result.Append(map.TryGetValue(ch, out var mapped) ? mapped : ch);
        return result.ToString();
    }
}
