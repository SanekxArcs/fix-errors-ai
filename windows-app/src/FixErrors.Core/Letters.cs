namespace FixErrors.Core;

/// <summary>
/// Tells text typed in the wrong keyboard layout from real words by how likely its letters follow
/// each other in Ukrainian, English and Polish. The numbers are in Letters.bin, made by tools/letter-model.
/// </summary>
internal static class Letters
{
    private const string Ukrainian = "абвгґдеєжзиіїйклмнопрстуфхцчшщьюя'";
    private const string Latin = "abcdefghijklmnopqrstuvwxyz";
    // A sign in the middle of a word is unusual in both languages.
    private const double SignCost = 5;

    private static readonly byte[] Table = Load();
    private static readonly int LatinSize = Cube(Latin), UkrainianSize = Cube(Ukrainian);

    private static int Cube(string alphabet) => (alphabet.Length + 1) * (alphabet.Length + 1) * (alphabet.Length + 1);

    private static byte[] Load()
    {
        using var stream = typeof(Letters).Assembly.GetManifestResourceStream("FixErrors.Core.Letters.bin")!;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    /// <summary>How unusual a text is in Ukrainian: 0 is certain, higher is less likely.</summary>
    public static double UkrainianCost(ReadOnlySpan<char> text) => Cost(text, Ukrainian, 0);

    /// <summary>How unusual a text is in English or Polish, whichever fits better.</summary>
    public static double LatinCost(ReadOnlySpan<char> text) =>
        Math.Min(Cost(text, Latin, UkrainianSize), Cost(text, Latin, UkrainianSize + LatinSize));

    private static double Cost(ReadOnlySpan<char> text, string alphabet, int offset)
    {
        var size = alphabet.Length + 1;
        double cost = 0;
        int a = 0, b = 0;
        void Step(int c)
        {
            cost += Table[offset + (a * size + b) * size + c] / 16.0;
            (a, b) = (b, c);
        }
        foreach (var ch in text)
        {
            var letter = alphabet.IndexOf(char.ToLowerInvariant(ch)) + 1;
            if (letter > 0) { Step(letter); continue; }
            if (b != 0) Step(0);
            a = b = 0;
            if (!char.IsDigit(ch) && ch != '-') cost += SignCost;
        }
        if (b != 0) Step(0);
        return cost;
    }
}
