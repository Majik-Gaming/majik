using System.Collections.Frozen;
using Majik.Core.Counters;

namespace Majik.Core.CardText.Families;

/// <summary>What a counter means under the rules (CR 122.1).</summary>
internal enum CounterWordKind
{
    /// <summary>A name with no rules meaning of its own: cards ask about it and spend it (CR 122.1).</summary>
    Marker,

    /// <summary>A +1/+1 or -1/-1 counter (CR 122.1a).</summary>
    Size,

    /// <summary>A keyword counter (CR 122.1b).</summary>
    Keyword,

    /// <summary>A counter the rules give a meaning of its own, such as a stun counter.</summary>
    Rule,
}

/// <summary>One printed counter word, the counter it names and what the counter means.</summary>
internal sealed record CounterWord(string Word, CounterType Counter, CounterWordKind Kind);

/// <summary>
/// The one table of the counter words card text is read with. A word outside it is not read. Time, fade and age counters
/// (their keywords count them), lore, level, loyalty, defense and the counters players have are not in it, nor are the
/// keyword counters the engine does not run. A marker that no engine code gives a meaning is one row.
/// </summary>
internal static class CounterWords
{
    private static readonly CounterWord[] Rows =
    [
        new("+1/+1", CounterType.PlusOnePlusOne, CounterWordKind.Size),
        new("-1/-1", CounterType.MinusOneMinusOne, CounterWordKind.Size),

        new("flying", CounterType.Flying, CounterWordKind.Keyword),
        new("first strike", CounterType.FirstStrike, CounterWordKind.Keyword),
        new("double strike", CounterType.DoubleStrike, CounterWordKind.Keyword),
        new("deathtouch", CounterType.Deathtouch, CounterWordKind.Keyword),
        new("haste", CounterType.Haste, CounterWordKind.Keyword),
        new("hexproof", CounterType.Hexproof, CounterWordKind.Keyword),
        new("indestructible", CounterType.Indestructible, CounterWordKind.Keyword),
        new("lifelink", CounterType.Lifelink, CounterWordKind.Keyword),
        new("menace", CounterType.Menace, CounterWordKind.Keyword),
        new("reach", CounterType.Reach, CounterWordKind.Keyword),
        new("shadow", CounterType.Shadow, CounterWordKind.Keyword),
        new("trample", CounterType.Trample, CounterWordKind.Keyword),
        new("vigilance", CounterType.Vigilance, CounterWordKind.Keyword),

        new("stun", CounterType.Stun, CounterWordKind.Rule),

        Marker(CounterType.Acorn), Marker(CounterType.Blaze), Marker(CounterType.Blessing), Marker(CounterType.Blood),
        Marker(CounterType.Book), Marker(CounterType.Brick), Marker(CounterType.Burden), Marker(CounterType.Carrion),
        Marker(CounterType.Charge), Marker(CounterType.Component), Marker(CounterType.Corpse),
        Marker(CounterType.Credit), Marker(CounterType.Currency), Marker(CounterType.Depletion),
        Marker(CounterType.Devotion), Marker(CounterType.Doom), Marker(CounterType.Dream),
        Marker(CounterType.Eyeball), Marker(CounterType.Fate), Marker(CounterType.Feather),
        Marker(CounterType.Feeding), Marker(CounterType.Fellowship), Marker(CounterType.Foreshadow),
        Marker(CounterType.Fuse), Marker(CounterType.Gold), Marker(CounterType.Growth), Marker(CounterType.Hour),
        Marker(CounterType.Hourglass), Marker(CounterType.Infection), Marker(CounterType.Ingenuity),
        Marker(CounterType.Ki), Marker(CounterType.Luck), Marker(CounterType.Mining), Marker(CounterType.Muster), Marker(CounterType.Nest),
        Marker(CounterType.Oil), Marker(CounterType.Page), Marker(CounterType.Pain), Marker(CounterType.Palliation),
        Marker(CounterType.Pin), Marker(CounterType.Plague), Marker(CounterType.Point),
        Marker(CounterType.Possession), Marker(CounterType.Pressure), Marker(CounterType.Quest), Marker(CounterType.Rally),
        Marker(CounterType.Soul), Marker(CounterType.Spore), Marker(CounterType.Stash), Marker(CounterType.Stasis),
        Marker(CounterType.Storage), Marker(CounterType.Story), Marker(CounterType.Strife), Marker(CounterType.Study),
        Marker(CounterType.Supply), Marker(CounterType.Tide), Marker(CounterType.Unity), Marker(CounterType.Verse),
        Marker(CounterType.Void), Marker(CounterType.Wind),
    ];

    private static readonly FrozenDictionary<string, CounterWord> ByWord =
        Rows.ToFrozenDictionary(row => row.Word, StringComparer.Ordinal);

    private static readonly FrozenDictionary<CounterType, CounterWord> ByCounter =
        Rows.ToFrozenDictionary(row => row.Counter);

    internal static IReadOnlyList<CounterWord> All => Rows;

    internal static CounterWord? Of(string word) => ByWord.GetValueOrDefault(word);

    internal static CounterWord? Of(CounterType counter) => ByCounter.GetValueOrDefault(counter);

    /// <summary>The article a counter word is printed with. It follows the sound: "an hour counter", "a unity counter".</summary>
    internal static string Article(string word) =>
        word is "hour" or "hourglass" || (word != "unity" && word[0] is 'a' or 'e' or 'i' or 'o' or 'u') ? "an" : "a";

    // A marker's printed word is its counter's name in lower case.
    private static CounterWord Marker(CounterType counter) =>
        new(counter.Name.ToLowerInvariant(), counter, CounterWordKind.Marker);
}
