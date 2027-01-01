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

    private static Dictionary<char, char> BuildEnToUa()
    {
        var map = new Dictionary<char, char>();
        for (var i = 0; i < EnLower.Length; i++)
        {
            map[EnLower[i]] = UaLower[i];
            map[EnUpper[i]] = UaUpper[i];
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
        var result = new StringBuilder(text.Length);
        if (cyrillic >= latin)
        {
            foreach (var ch in text) result.Append(UaToEn.GetValueOrDefault(ch, ch));
            return result.ToString();
        }
        for (var i = 0; i < text.Length;)
        {
            var end = i;
            while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
            if (end > i) AppendUkrainian(result, text.AsSpan(i, end - i));
            for (i = end; i < text.Length && char.IsWhiteSpace(text[i]); i++) result.Append(text[i]);
        }
        return result.ToString();
    }

    // How many letters' worth of doubt it takes to read a sign as itself. Measured on Tatoeba sentences:
    // "ghbdsn," stays a word with a comma, and 99.6% of words that start or end with such a letter keep it.
    private const double SignCost = 6;

    /// <summary>
    /// х ї ж є б ю are on the keys [ ] ; ' , . of the English layout. Inside a word such a sign is
    /// always the letter; at its edges it is whichever makes the more likely word.
    /// </summary>
    private static void AppendUkrainian(StringBuilder result, ReadOnlySpan<char> word)
    {
        static bool IsSign(char ch) => !char.IsAsciiLetter(ch) && EnToUa.ContainsKey(ch);

        var mapped = new char[word.Length];
        for (var i = 0; i < word.Length; i++) mapped[i] = EnToUa.GetValueOrDefault(word[i], word[i]);
        // Signs behind other punctuation, as in "k.,k.!" or "(cghfdf;", count as the edge of the word too.
        int first = 0, last = word.Length;
        while (first < last && !EnToUa.ContainsKey(word[first])) first++;
        while (last > first && !EnToUa.ContainsKey(word[last - 1])) last--;
        int left = 0, right = 0;
        while (first + left < last && IsSign(word[first + left])) left++;
        while (last - right > first + left && IsSign(word[last - 1 - right])) right++;

        var best = double.MaxValue;
        int from = first, to = last;
        for (var l = 0; l <= left; l++)
        for (var r = 0; r <= right; r++)
        {
            var cost = Letters.UkrainianCost(mapped.AsSpan(first + l, last - r - first - l)) + SignCost * (l + r);
            if (cost < best) (best, from, to) = (cost, first + l, last - r);
        }
        result.Append(word[..from]).Append(mapped, from, to - from).Append(word[to..]);
    }
}
