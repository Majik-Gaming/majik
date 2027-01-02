using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Casts by a player or an opponent, including supported type filters (CR 601.2i, 603.2).</summary>
public sealed class SpellCastTriggerFamily : INodeFamily<TriggerDef.SpellCast>
{
    private const string Whenever = "Whenever ";
    private const string When = "When ";
    private const string Yours = "you cast ";
    private const string Opponents = "an opponent casts ";
    private const string AnyPlayer = "a player casts ";
    private const string Suffix = " spell";
    private const string WithFlying = " with flying";
    private const string BothColors = "a spell that's both ";
    private const string WithTargets = " with one or more targets";
    private const string Targets = " that targets ";
    private static readonly TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount CountTargets = new();
    private const string EachTurn = " each turn";
    private const string WithManaValue = " spell with mana value ";
    private const string OrGreater = " or greater";
    private const string OrLess = " or less";
    private const string EqualToCounters = "equal to the number of ";
    private const string CountersOn = " counters on ";
    private static readonly string[] Ordinals = ["first", "second", "third", "fourth"];

    public string Id => "trigger.spell-cast";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SpellCast);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 601.2i", "CR 603.2", "CR 603.3a", "CR 707.10");

    public TriggerDef.SpellCast? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        if (text.SequenceEqual("Whenever you cast a kicked spell"))
            return new(TriggerPlayer.You, null) { KickedOnly = true };
        if (text.SequenceEqual("Whenever you cast a spell using teamwork"))
            return new(TriggerPlayer.You, null) { PaidPrice = OptionalPriceKind.Teamwork };
        var bodyAt = saysWhen ? When.Length : Whenever.Length;
        if (saysWhen && !text[bodyAt..].StartsWith(Yours, StringComparison.Ordinal)
            && !text[bodyAt..].StartsWith(Opponents, StringComparison.Ordinal)
            && !text[bodyAt..].StartsWith(AnyPlayer, StringComparison.Ordinal)) return null;
        var yours = text[bodyAt..];
        if (!saysWhen && yours.StartsWith(Yours + BothColors, StringComparison.Ordinal))
        {
            var colors = yours[(Yours.Length + BothColors.Length)..].ToString().Split(" and ");
            return colors is [var left, var right] && ReadWord(left) is CostSpellFilter.Color first
                && ReadWord(right) is CostSpellFilter.Color second && first != second
                && PrintKind(first) == left && PrintKind(second) == right
                    ? new(TriggerPlayer.You, new CostSpellFilter.Both(first, second)) { SaysBothColors = true } : null;
        }
        var ordinal = text.EndsWith(EachTurn, StringComparison.Ordinal);
        if (ordinal) text = text[..^EachTurn.Length];
        TriggerDef.SpellCast.AnnouncedTargetTest? targets = null;
        if (text.IndexOf(WithManaValue, StringComparison.Ordinal) is >= 0 and var bound)
        {
            if (saysWhen) return null;
            // CR 202.3, 601.2i. The test stands after "spell"; no line adds an ordinal or a target test to it.
            var test = ReadManaValue(text[(bound + WithManaValue.Length)..].ToString(), phrase);
            var untested = text[..(bound + Suffix.Length)].ToString();
            return !ordinal && test is not null && Read(phrase with { Text = untested }, grammar) is { Nth: null, KickedOnly: false, PaidPrice: null } cast
                && cast.TargetsAtCast is TriggerDef.SpellCast.AnnouncedTargetTest.None
                    ? cast with { ManaValue = test } : null;
        }
        if (text.EndsWith(WithTargets, StringComparison.Ordinal))
        {
            if (saysWhen) return null;
            targets = CountTargets;
            text = text[..^WithTargets.Length];
        }
        else if (text.IndexOf(Targets, StringComparison.Ordinal) is >= 0 and var at)
        {
            if (saysWhen) return null;
            var noun = text[(at + Targets.Length)..].ToString();
            targets = CastTargetPhrase.Read(noun, phrase, grammar);
            if (targets is null) return null;
            text = text[..at];
        }
        // CR 702.9a: "a creature spell with flying" asks the spell itself for the keyword.
        var flying = targets is null && !ordinal && text.EndsWith(WithFlying, StringComparison.Ordinal);
        if (flying) text = text[..^WithFlying.Length];
        if (saysWhen && ordinal || text.Length < bodyAt + Suffix.Length || !text.EndsWith(Suffix, StringComparison.Ordinal))
            return null;
        var head = text[bodyAt..^Suffix.Length];
        var result = head.StartsWith(Yours, StringComparison.Ordinal) ? ReadSubject(TriggerPlayer.You, head[Yours.Length..], ordinal, targets)
            : head.StartsWith(Opponents, StringComparison.Ordinal) ? ReadSubject(TriggerPlayer.AnOpponent, head[Opponents.Length..], ordinal, targets)
            : head.StartsWith(AnyPlayer, StringComparison.Ordinal) ? ReadSubject(TriggerPlayer.APlayer, head[AnyPlayer.Length..], ordinal, targets)
            : null;
        if (flying)
            result = result is { Spell: { } kind }
                ? new(result.Who, new CostSpellFilter.Both(kind,
                    new CostSpellFilter.Keyword((ObjectFilter.WithKeyword)ObjectFilter.HasKeyword("Flying"))))
                : null;
        return saysWhen && result is not null ? result with { SaysWhen = true } : result;
    }

    private static TriggerDef.SpellCast? ReadSubject(TriggerPlayer who, ReadOnlySpan<char> subject, bool ordinal,
        TriggerDef.SpellCast.AnnouncedTargetTest? targets)
    {
        if (ordinal) return targets is null ? ReadOrdinal(who, subject) : null;
        if (subject.SequenceEqual("a")) return targets is null ? new(who, null) : new(who, null, null, targets);
        if (targets is TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount) return null;
        var space = subject.IndexOf(' ');
        if (space < 0) return null;
        var words = subject[(space + 1)..].ToString();
        // One spelling for one filter: the article and the words are the ones it prints.
        return ReadKind(words) is { } filter && subject[..space].SequenceEqual(LineText.Article(words)) && PrintKind(filter) == words
            ? targets is null ? new(who, filter) : new(who, filter, null, targets)
            : null;
    }

    private static TriggerDef.SpellCast.ManaValueTest? ReadManaValue(string words, Phrase phrase)
    {
        if (words.StartsWith(EqualToCounters, StringComparison.Ordinal))
        {
            var at = words.IndexOf(CountersOn, StringComparison.Ordinal);
            if (at < EqualToCounters.Length) return null;
            var self = words[(at + CountersOn.Length)..];
            return CounterWords.Of(words[EqualToCounters.Length..at]) is { } counter
                && SelfReference.IsWholeReference(self, phrase.Card)
                    ? new TriggerDef.SpellCast.ManaValueTest.EqualsCounters(counter.Counter, self) : null;
        }

        var greater = words.EndsWith(OrGreater, StringComparison.Ordinal);
        if (!greater && !words.EndsWith(OrLess, StringComparison.Ordinal)) return null;
        var number = words.AsSpan()[..^(greater ? OrGreater : OrLess).Length];
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || !number.SequenceEqual(value.ToString(CultureInfo.InvariantCulture))) return null;
        return greater ? new TriggerDef.SpellCast.ManaValueTest.AtLeast(value) : new TriggerDef.SpellCast.ManaValueTest.AtMost(value);
    }

    private static string PrintManaValue(TriggerDef.SpellCast.ManaValueTest? test) => test switch
    {
        null => "",
        TriggerDef.SpellCast.ManaValueTest.AtLeast least => $" with mana value {least.Value}{OrGreater}",
        TriggerDef.SpellCast.ManaValueTest.AtMost most => $" with mana value {most.Value}{OrLess}",
        TriggerDef.SpellCast.ManaValueTest.EqualsCounters counters =>
            $" with mana value {EqualToCounters}{CounterWords.Of(counters.Counter)!.Word}{CountersOn}{counters.PrintedReference}",
        _ => throw new InvalidOperationException($"No words for the mana value test {test}."),
    };

    private static string? SourceOf(TriggerDef.SpellCast.ManaValueTest test, DefinitionSourceWriter writer) => test switch
    {
        TriggerDef.SpellCast.ManaValueTest.AtLeast least => $"new TriggerDef.SpellCast.ManaValueTest.AtLeast({least.Value})",
        TriggerDef.SpellCast.ManaValueTest.AtMost most => $"new TriggerDef.SpellCast.ManaValueTest.AtMost({most.Value})",
        TriggerDef.SpellCast.ManaValueTest.EqualsCounters counters =>
            "new TriggerDef.SpellCast.ManaValueTest.EqualsCounters("
                + writer.Using("Majik.Core.Counters", $"new CounterType({DefinitionLiterals.Literal(counters.Counter.Name)})")
                + $", {writer.Self(counters.PrintedReference)})",
        _ => null,
    };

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

    public string Render(TriggerDef.SpellCast node, IRenderer renderer) =>
        (node.SaysWhen ? When : Whenever) + WordsOf(node);

    internal static string? SourceOf(TriggerDef.SpellCast cast, DefinitionSourceWriter writer)
    {
        var filter = cast.Spell is { } spell ? SpellCostReductionFamily.SourceOf(spell, writer.Namespaces) : "null";
        if (filter is null) return null;
        if (cast.TargetsAtCast is TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount)
            return $"new TriggerDef.SpellCast(TriggerPlayer.{cast.Who}, {filter}, null, new TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount())";
        if (cast.TargetsAtCast is TriggerDef.SpellCast.AnnouncedTargetTest.Matching matching)
        {
            var source = matching.Source?.SourceIn(writer) ?? "null";
            var permanent = matching.Permanent is { } noun ? writer.Filter(noun) : "null";
            if (permanent is null) return null;
            var player = matching.Player is { } who ? $"TriggerPlayer.{who}" : "null";
            return $"new TriggerDef.SpellCast(TriggerPlayer.{cast.Who}, {filter}, null, "
                + $"new TriggerDef.SpellCast.AnnouncedTargetTest.Matching({permanent}, {player}, "
                + $"TriggerDef.SpellCast.TargetCardinality.{matching.Cardinality}, {source}))";
        }
        var nth = cast.Nth is { } n ? $", {n}" : "";
        var made = $"new TriggerDef.SpellCast(TriggerPlayer.{cast.Who}, {filter}{nth})";
        if (cast.KickedOnly) return made + " { KickedOnly = true }";
        if (cast.PaidPrice is { } price) return made + $" {{ PaidPrice = OptionalPriceKind.{price} }}";
        if (cast.ManaValue is not { } test) return made + (cast.SaysWhen ? " { SaysWhen = true }"
            : cast.SaysBothColors ? " { SaysBothColors = true }" : "");
        return SourceOf(test, writer) is { } bound ? $"{made} {{ ManaValue = {bound} }}" : null;
    }

    internal static string WordsOf(TriggerDef.SpellCast node)
    {
        var caster = node.Who switch
        {
            TriggerPlayer.AnOpponent => Opponents,
            TriggerPlayer.APlayer => AnyPlayer,
            _ => Yours,
        };
        if (node.KickedOnly) return caster + "a kicked spell";
        if (node.PaidPrice == OptionalPriceKind.Teamwork) return caster + "a spell using teamwork";
        if (node.SaysBothColors && node.Spell is CostSpellFilter.Both { Left: CostSpellFilter.Color first, Right: CostSpellFilter.Color second })
            return caster + BothColors + PrintKind(first) + " and " + PrintKind(second);
        if (node.Nth is { } nth)
        {
            var kind = node.Spell is { } filter ? " " + PrintKind(filter) : "";
            return $"{caster}{Possessive(node.Who)}{Ordinals[nth - 1]}{kind}{Suffix}{EachTurn}";
        }

        var targetWords = node.TargetsAtCast switch
        {
            TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount => WithTargets,
            TriggerDef.SpellCast.AnnouncedTargetTest.Matching matching => Targets + CastTargetPhrase.Print(matching),
            _ => "",
        };
        var tail = targetWords + PrintManaValue(node.ManaValue);
        if (node.Spell is null) return $"{caster}a{Suffix}{tail}";
        var (spell, having) = node.Spell is CostSpellFilter.Both { Right: CostSpellFilter.Keyword } both
            ? (both.Left, WithFlying) : (node.Spell, "");
        var words = PrintKind(spell);
        return $"{caster}{LineText.Article(words)} {words}{Suffix}{having}{tail}";
    }
}
