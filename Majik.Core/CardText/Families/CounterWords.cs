using System.Collections.Frozen;
using Majik.Core.Abilities;
using Majik.Core.Cards;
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

/// <summary>One printed counter word, the counter it names and what the counter means. <paramref name="HolderValue"/> is what
/// one more is worth to the permanent's controller: 1, -1, or 0 when more of them change nothing or cost as much as they give.</summary>
internal sealed record CounterWord(string Word, CounterType Counter, CounterWordKind Kind, int HolderValue = 1);

/// <summary>
/// The counter words read by card text. Named doubling also reads counters used by other rules.
/// </summary>
internal static class CounterWords
{
    private static readonly CounterWord[] Rows =
    [
        new("+1/+1", CounterType.PlusOnePlusOne, CounterWordKind.Size),
        new("-1/-1", CounterType.MinusOneMinusOne, CounterWordKind.Size, -1),
        new("-0/-2", CounterType.MinusZeroMinusTwo, CounterWordKind.Size, -2),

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

        new("shield", CounterType.Shield, CounterWordKind.Rule),
        new("stun", CounterType.Stun, CounterWordKind.Rule, -1),

        Marker(CounterType.Acorn), Marker(CounterType.Blaze), Marker(CounterType.Blessing), Marker(CounterType.Blood),
        Marker(CounterType.Book), Marker(CounterType.Brick), Marker(CounterType.Burden, 0), Marker(CounterType.Carrion),
        Marker(CounterType.Charge), Marker(CounterType.Component), Marker(CounterType.Corpse),
        Marker(CounterType.Credit), Marker(CounterType.Currency), Marker(CounterType.Depletion),
        Marker(CounterType.Devotion), Marker(CounterType.Doom, -1), Marker(CounterType.Dream),
        Marker(CounterType.Eyeball), Marker(CounterType.Fate), Marker(CounterType.Feather),
        Marker(CounterType.Feeding), Marker(CounterType.Fellowship), Marker(CounterType.Foreshadow),
        Marker(CounterType.Fuse, -1), Marker(CounterType.Gold), Marker(CounterType.Growth), Marker(CounterType.Hour),
        Marker(CounterType.Hourglass, 0), Marker(CounterType.Infection, -1), Marker(CounterType.Ingenuity),
        Marker(CounterType.Ki), Marker(CounterType.Luck), Marker(CounterType.Mining), Marker(CounterType.Muster), Marker(CounterType.Nest),
        Marker(CounterType.Oil), Marker(CounterType.Page), Marker(CounterType.Pain, 0), Marker(CounterType.Palliation),
        Marker(CounterType.Pin, 0), Marker(CounterType.Plague, -1), Marker(CounterType.Point),
        Marker(CounterType.Possession), Marker(CounterType.Pressure), Marker(CounterType.Quest), Marker(CounterType.Rally),
        Marker(CounterType.Soul), Marker(CounterType.Spore), Marker(CounterType.Stash), Marker(CounterType.Stasis),
        Marker(CounterType.Storage), Marker(CounterType.Story), Marker(CounterType.Strife), Marker(CounterType.Study),
        Marker(CounterType.Supply), Marker(CounterType.Tide, 0), Marker(CounterType.Unity), Marker(CounterType.Verse),
        Marker(CounterType.Void), Marker(CounterType.Wind, 0), Marker(CounterType.Wish),
    ];

    private static readonly CounterWord[] OtherRules =
    [
        new("-0/-1", CounterType.MinusZeroMinusOne, CounterWordKind.Size, -1),
        new("age", new CounterType("Age"), CounterWordKind.Rule, -1),
        // CR 310.11. Removing the last defense counter advances a Siege for its controller.
        new("defense", CounterType.Defense, CounterWordKind.Rule, -1),
        new("fade", new CounterType("Fade"), CounterWordKind.Rule),
        new("finality", CounterType.Finality, CounterWordKind.Rule, 0),
        new("level", CounterType.Level, CounterWordKind.Rule),
        new("lore", CounterType.Lore, CounterWordKind.Rule, 0),
        new("loyalty", CounterType.Loyalty, CounterWordKind.Rule),
        new("time", CounterType.Time, CounterWordKind.Rule, 0),
    ];

    private static readonly FrozenDictionary<string, CounterWord> ByWord =
        Rows.ToFrozenDictionary(row => row.Word, StringComparer.Ordinal);

    private static readonly FrozenDictionary<CounterType, CounterWord> ByCounter =
        Rows.ToFrozenDictionary(row => row.Counter);

    private static readonly FrozenDictionary<string, CounterWord> DoublingWords =
        Rows.Concat(OtherRules).ToFrozenDictionary(row => row.Word, StringComparer.Ordinal);

    private static readonly FrozenDictionary<CounterType, CounterWord> DoublingCounters =
        Rows.Concat(OtherRules).ToFrozenDictionary(row => row.Counter);

    internal static IReadOnlyList<CounterWord> All => Rows;

    internal static CounterWord? Of(string word) => ByWord.GetValueOrDefault(word);

    internal static CounterWord? Of(CounterType counter) => ByCounter.GetValueOrDefault(counter);

    internal static CounterWord? ForDoubling(string word) => DoublingWords.GetValueOrDefault(word);

    internal static CounterWord? ForDoubling(CounterType counter) => DoublingCounters.GetValueOrDefault(counter);

    /// <summary>Added counters extend vanishing. Depletion counters are resources on lands that spend them for mana. A second
    /// counter of one keyword adds nothing (CR 122.1b).</summary>
    internal static int HolderValue(Permanent permanent, CounterType counter)
    {
        if (counter == CounterType.Time && permanent.EffectiveAbilities.OfType<KeywordAbility>()
            .Any(ability => ability.Keyword.Equals("Vanishing", StringComparison.OrdinalIgnoreCase))) return 1;
        if (counter == CounterType.Depletion)
            return permanent.EffectiveAbilities.OfType<ManaAbility>()
                .Any(ability => ability.ExtraCost?.RemovedCounter == counter) ? 1 : -1;
        return ForDoubling(counter) is { } word ? word.Kind == CounterWordKind.Keyword ? 0 : word.HolderValue : 1;
    }

    /// <summary>The article a counter word is printed with. It follows the sound: "an hour counter", "a unity counter".</summary>
    internal static string Article(string word) =>
        word is "hour" or "hourglass" || (word != "unity" && word[0] is 'a' or 'e' or 'i' or 'o' or 'u') ? "an" : "a";

    // A marker's printed word is its counter's name in lower case.
    private static CounterWord Marker(CounterType counter, int holderValue = 1) =>
        new(counter.Name.ToLowerInvariant(), counter, CounterWordKind.Marker, holderValue);
}
