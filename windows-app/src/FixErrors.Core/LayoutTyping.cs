namespace FixErrors.Core;

/// <summary>Text to take back with Backspace and what to type instead.</summary>
/// <param name="ToUkrainian">The layout to go on typing in.</param>
public sealed record LayoutFix(string Original, string Text, bool ToUkrainian)
{
    /// <summary>What brings the typed text back, with the second space that was held back.</summary>
    public LayoutFix Undo() => new(Text, Original + " ", !ToUkrainian);
}

/// <summary>
/// Remembers what was typed since the last click, Enter or window change, and says what a second
/// space in a row should fix. Kept in memory only and never saved. Not thread-safe.
/// </summary>
public sealed class LayoutTyping
{
    private const int MaxKeys = 300;
    // How much likelier the other layout must be, as natural logarithms. Measured on Tatoeba sentences:
    // at 2 nearly no real word is taken for a mistake, and few mistakes are missed.
    private const double WantedTotal = 2, WordIsFine = -3;
    private const int UndoGraceMs = 1000;

    /// <param name="Other">What the same key gives in the other layout; '\0' when nothing.</param>
    private readonly record struct Key(char Typed, char Other, bool ToUkrainian);

    private readonly List<Key> _keys = new();
    private bool _partOfWord;
    private LayoutFix? _applied;
    private long _shortcutAt;

    /// <summary>A character reached the app in front.</summary>
    public void Type(char typed, char other, bool toUkrainian)
    {
        _applied = null;
        // The start of this word was not seen: wait for the next one.
        if (_partOfWord)
        {
            if (typed == ' ') _partOfWord = false;
            return;
        }
        if (_keys.Count >= MaxKeys) _keys.RemoveRange(0, MaxKeys / 2);
        _keys.Add(new Key(typed, other, toUkrainian));
    }

    public void Backspace()
    {
        _applied = null;
        if (_keys.Count > 0) _keys.RemoveAt(_keys.Count - 1);
        else _partOfWord = true;
    }

    /// <summary>The cursor or the text may have changed in a way that is not known.</summary>
    /// <param name="partOfWord">What is typed next continues a word.</param>
    public void Clear(bool partOfWord = false)
    {
        _applied = null;
        _keys.Clear();
        _partOfWord = partOfWord;
    }

    /// <summary>A shortcut was pressed. It may be the one that asks for undo, so a fix can be taken back for one more moment.</summary>
    public void Shortcut(long now)
    {
        var applied = _shortcutAt == 0 ? _applied : null;
        Clear();
        _applied = applied;
        _shortcutAt = now;
    }

    /// <summary>What a second space would fix now, or null when the text looks right.</summary>
    public LayoutFix? Find()
    {
        var end = _keys.Count - 1;
        if (end < 1 || _keys[end].Typed != ' ' || _keys[end - 1].Typed == ' ') return null;
        var toUkrainian = _keys[end - 1].ToUkrainian;
        double total = 0, best = WantedTotal;
        var start = -1;
        // Word by word from the cursor back, for as long as the words look wrong.
        for (var stop = end; stop > 0;)
        {
            var from = stop;
            while (from > 0 && _keys[from - 1].Typed != ' ') from--;
            if (from < stop)
            {
                var word = _keys.GetRange(from, stop - from);
                if (word.Any(key => key.ToUkrainian != toUkrainian || key.Other == '\0')) break;
                var gain = Gain(word, toUkrainian);
                if (gain < WordIsFine) break;
                total += gain;
                if (total > best) { best = total; start = from; }
            }
            stop = from - 1;
        }
        if (start < 0) return null;
        var keys = _keys.GetRange(start, end - start);
        return new LayoutFix(string.Concat(keys.Select(key => key.Typed)) + " ", string.Concat(keys.Select(key => key.Other)) + " ", toUkrainian);
    }

    private static double Gain(List<Key> word, bool toUkrainian)
    {
        var typed = string.Concat(word.Select(key => key.Typed));
        var other = string.Concat(word.Select(key => key.Other));
        return toUkrainian
            ? Letters.LatinCost(typed) - Letters.UkrainianCost(other)
            : Letters.UkrainianCost(typed) - Letters.LatinCost(other);
    }

    /// <summary>The fix from <see cref="Find"/> was typed.</summary>
    public void Applied(LayoutFix fix)
    {
        var start = _keys.Count - fix.Original.Length;
        for (var i = start; i < _keys.Count; i++)
            _keys[i] = new Key(_keys[i].Other, _keys[i].Typed, !_keys[i].ToUkrainian);
        _applied = fix;
        _shortcutAt = 0;
    }

    /// <summary>The last fix, when no key at all was pressed since. It is given out once.</summary>
    public LayoutFix? TakeUntouched()
    {
        var fix = _shortcutAt == 0 ? _applied : null;
        if (fix != null) Clear();
        return fix;
    }

    /// <summary>The last fix, when nothing was typed since. It is given out once.</summary>
    public LayoutFix? TakeApplied(long now)
    {
        var fix = _shortcutAt != 0 && now - _shortcutAt > UndoGraceMs ? null : _applied;
        Clear();
        return fix;
    }
}
