using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Casts by a player or an opponent, including supported type filters (CR 601.2i, 603.2).</summary>
public sealed class SpellCastTriggerFamily : INodeFamily<TriggerDef.SpellCast>
{
    private const string Whenever = "Whenever ";
    private const string Yours = "you cast ";
    private const string Opponents = "an opponent casts ";
    private const string AnyPlayer = "a player casts ";
    private const string Suffix = " spell";
    private const string WithTargets = " with one or more targets";
    private const string EachTurn = " each turn";
    private static readonly string[] Ordinals = ["first", "second", "third", "fourth"];

    public string Id => "trigger.spell-cast";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SpellCast);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 601.2i", "CR 603.2", "CR 603.3a", "CR 707.10");

    public TriggerDef.SpellCast? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        var ordinal = text.EndsWith(EachTurn, StringComparison.Ordinal);
        if (ordinal) text = text[..^EachTurn.Length];
        var targets = text.EndsWith(WithTargets, StringComparison.Ordinal)
            ? TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount : TriggerDef.SpellCast.AnnouncedTargetTest.None;
        if (targets != TriggerDef.SpellCast.AnnouncedTargetTest.None) text = text[..^WithTargets.Length];
        if (text.Length < Whenever.Length + Suffix.Length || !text.StartsWith(Whenever, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var head = text[Whenever.Length..^Suffix.Length];
        if (head.StartsWith(Yours, StringComparison.Ordinal)) return ReadSubject(TriggerPlayer.You, head[Yours.Length..], ordinal, targets);
        if (head.StartsWith(Opponents, StringComparison.Ordinal)) return ReadSubject(TriggerPlayer.AnOpponent, head[Opponents.Length..], ordinal, targets);
        if (head.StartsWith(AnyPlayer, StringComparison.Ordinal)) return ReadSubject(TriggerPlayer.APlayer, head[AnyPlayer.Length..], ordinal, targets);
        return null;
    }

    private static TriggerDef.SpellCast? ReadSubject(TriggerPlayer who, ReadOnlySpan<char> subject, bool ordinal,
        TriggerDef.SpellCast.AnnouncedTargetTest targets)
    {
        if (targets != TriggerDef.SpellCast.AnnouncedTargetTest.None)
            return !ordinal && subject.SequenceEqual("a") ? new(who, null, null, targets) : null;
        if (ordinal) return ReadOrdinal(who, subject);
        if (subject.SequenceEqual("a")) return new(who, null);
        var space = subject.IndexOf(' ');
        if (space < 0) return null;
        var words = subject[(space + 1)..].ToString();
        // One spelling for one filter: the article and the words are the ones it prints.
        return ReadKind(words) is { } filter && subject[..space].SequenceEqual(LineText.Article(words)) && PrintKind(filter) == words
            ? new(who, filter)
            : null;
    }

    private static string Possessive(TriggerPlayer who) => who == TriggerPlayer.You ? "your " : "their ";

    private static TriggerDef.SpellCast? ReadOrdinal(TriggerPlayer who, ReadOnlySpan<char> subject)
    {
        var possessive = Possessive(who);
        if (!subject.StartsWith(possessive, StringComparison.Ordinal)) return null;
        var rest = subject[possessive.Length..];
        var space = rest.IndexOf(' ');
        var number = (space < 0 ? rest : rest[..space]) switch
        {
            "first" => 1,
            "second" => 2,
            "third" => 3,
            "fourth" => 4,
            _ => 0,
        };
        if (number == 0) return null;
        if (space < 0) return new(who, null, number);

        var kind = rest[(space + 1)..].ToString();
        return ReadKind(kind) is { } filter && TriggerDef.SpellCast.HasOrdinalTally(filter) && PrintKind(filter) == kind
            ? new(who, filter, number) : null;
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
        HistoricNoun.Word => new CostSpellFilter.Historic(),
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
        var caster = node.Who switch
        {
            TriggerPlayer.AnOpponent => Opponents,
            TriggerPlayer.APlayer => AnyPlayer,
            _ => Yours,
        };
        if (node.Nth is { } nth)
        {
            var kind = node.Spell is { } filter ? " " + PrintKind(filter) : "";
            return $"{caster}{Possessive(node.Who)}{Ordinals[nth - 1]}{kind}{Suffix}{EachTurn}";
        }

        var targetWords = node.TargetsAtCast == TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount ? WithTargets : "";
        if (node.Spell is null) return $"{caster}a{Suffix}{targetWords}";
        var words = PrintKind(node.Spell);
        return $"{caster}{LineText.Article(words)} {words}{Suffix}{targetWords}";
    }
}
