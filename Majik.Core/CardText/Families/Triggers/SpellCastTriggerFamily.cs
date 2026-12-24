using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Casts by a player or an opponent, including supported type filters (CR 601.2i, 603.2).</summary>
public sealed class SpellCastTriggerFamily : INodeFamily<TriggerDef.SpellCast>
{
    private const string Prefix = "Whenever you cast ";
    private const string Suffix = " spell";
    private const string OpponentInstantOrSorcery = "an opponent casts an instant or sorcery spell";

    public string Id => "trigger.spell-cast";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SpellCast);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 601.2i", "CR 603.2", "CR 603.3a", "CR 707.10");

    public TriggerDef.SpellCast? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == "Whenever you cast a spell") return new(TriggerPlayer.You, null);
        if (text == "Whenever an opponent casts a spell") return new(TriggerPlayer.AnOpponent, null);
        if (text == "Whenever " + OpponentInstantOrSorcery
            && CostModifierFamily.ReadFilterWords("instant or sorcery", eachSpell: false) is { } instantOrSorcery)
            return new(TriggerPlayer.AnOpponent, instantOrSorcery);
        if (text == "Whenever a player casts a spell") return new(TriggerPlayer.APlayer, null);
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal))
            return null;
        var subject = text[Prefix.Length..^Suffix.Length];
        var space = subject.IndexOf(' ');
        if (space < 0) return null;
        var words = subject[(space + 1)..];
        // One spelling for one filter: the article and the words are the ones it prints.
        return ReadKind(words) is { } filter && subject[..space] == LineText.Article(words) && PrintKind(filter) == words
            ? new(TriggerPlayer.You, filter)
            : null;
    }

    // "X", "X Y", "X or Y" and "X, Y, or Z". In a list each entry is one word: "Beast or Bird creature" does not say
    // whether "creature" qualifies both.
    internal static CostSpellFilter? ReadKind(string words)
    {
        var list = words.Split(", ");
        if (list.Length == 1) list = words.Split(" or ");
        else if (list.Length == 2 || !list[^1].StartsWith("or ", StringComparison.Ordinal)) return null;
        else list[^1] = list[^1]["or ".Length..];
        if (list.Length == 1) return ReadAll(list[0].Split(' '));
        CostSpellFilter? filter = null;
        for (var i = list.Length - 1; i >= 0; i--)
        {
            if (list[i].Contains(' ') || ReadWord(list[i]) is not { } entry) return null;
            filter = filter is null ? entry : new CostSpellFilter.Either(entry, filter, UsesAnd: false);
        }

        return filter;
    }

    private static CostSpellFilter? ReadAll(string[] words)
    {
        CostSpellFilter? filter = null;
        foreach (var word in words)
        {
            if (ReadWord(word) is not { } next) return null;
            filter = filter is null ? next : new CostSpellFilter.Both(filter, next);
        }

        return filter;
    }

    private static CostSpellFilter? ReadWord(string word) => word switch
    {
        "multicolored" => new CostSpellFilter.Multicolored(),
        "monocolored" => new CostSpellFilter.Monocolored(),
        "historic" => new CostSpellFilter.Historic(),
        "legendary" => new CostSpellFilter.Supertype(CardSupertype.Legendary),
        "nonlegendary" => new CostSpellFilter.Except(new CostSpellFilter.Supertype(CardSupertype.Legendary)),
        "permanent" => new CostSpellFilter.PermanentCard(),
        _ => CostModifierFamily.ReadFilterWords(word, eachSpell: false),
    };

    internal static string PrintKind(CostSpellFilter filter)
    {
        var list = new List<CostSpellFilter>();
        for (var at = filter; ; )
        {
            if (at is not CostSpellFilter.Either { UsesAnd: false } either)
            {
                list.Add(at);
                break;
            }

            list.Add(either.Left);
            at = either.Right;
        }

        return list.Count < 3
            ? CostModifierFamily.Print(filter)
            : $"{string.Join(", ", list.SkipLast(1).Select(CostModifierFamily.Print))}, or {CostModifierFamily.Print(list[^1])}";
    }

    public string Render(TriggerDef.SpellCast node, IRenderer renderer) => $"Whenever {WordsOf(node)}";

    internal static string WordsOf(TriggerDef.SpellCast node)
    {
        if (node.Who == TriggerPlayer.AnOpponent)
            return node.IsInstantOrSorcery ? OpponentInstantOrSorcery : "an opponent casts a spell";
        if (node.Who == TriggerPlayer.APlayer) return "a player casts a spell";
        if (node.Spell is null) return "you cast a spell";
        var words = PrintKind(node.Spell);
        return $"you cast {LineText.Article(words)} {words}{Suffix}";
    }
}
